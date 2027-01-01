using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.AI
{
    /// <summary>
    /// Hard AI v2 (23 Dec): search with a learned position judge.
    /// Each turn it builds candidate plans from several strategy styles (its network's plan, the strategy bank's styles, spend-more
    /// and save-more versions, random variations, saving everything), plays each out to the end of next round on copies of the
    /// game (the opponent modelled by the value AI, as it stood at the start of the round), scores where each play-out ends with
    /// the position judge, and picks at random among the plans close to the best. Items are chosen by the judge as well.
    /// Round 1 uses the opening book.
    /// </summary>
    public sealed class SearchAI : IPlayerController, IItemChooser
    {
        readonly NeuralBrain brain;
        readonly ValueTable baseValues;
        readonly ValueNet judge;
        readonly PositionFeatures features;
        readonly IReadOnlyList<(string name, ValueTable table)> styles;
        public string Name { get; }
        public OpeningBook Book;
        /// <summary>Values the opponent is modelled with (default: this AI's base values).</summary>
        public ValueTable OpponentModel;
        public int Rollouts = 8;
        /// <summary>Rounds simulated per play-out, this one included.</summary>
        public int Depth = 2;
        public int Variations = 3;
        /// <summary>Plans within this much win chance of the best are treated as equal; one is picked at random (variety).</summary>
        public double Margin = 0.015;
        /// <summary>Run candidates in parallel (on in the app; off in the simulator, which runs games in parallel already).</summary>
        public bool Parallel;
        /// <summary>1 Jan (user): synergy candidates - a Fellowship set, a Spotter for the bows, the next Mercenary Guild level.</summary>
        public bool SynergyPlans { get; set; } = DefaultSynergyPlans;
        public static bool DefaultSynergyPlans = false;   // off until the with/without check shows it helps (sim --synergy-plans)
        /// <summary>The style behind the last plan chosen (for reports).</summary>
        public string LastStyle { get; private set; }
        /// <summary>The game plans (user, 29 Dec): a network per plan (Mid: the main one), and the book of (first turn, plan)
        /// pairs per hero matchup. Without a book entry the Expert plays Mid with the opening book, as before.</summary>
        public IReadOnlyDictionary<StrategyKind, NeuralBrain> StrategyBrains;
        public StrategyBook StrategyBook;
        /// <summary>This game's plan (chosen with the first turn).</summary>
        public StrategyKind Strategy { get; private set; } = StrategyKind.Mid;
        /// <summary>The hero's hand-written build while the plan is Build (29 Dec), else null.</summary>
        Doctrine doctrine;
        NeuralBrain Brain => StrategyBrains != null && StrategyBrains.TryGetValue(Strategies.Network(Strategy), out var b) && b != null ? b : brain;

        public SearchAI(GameData data, NeuralBrain brain, ValueTable baseValues, ValueNet judge,
            IReadOnlyList<(string name, ValueTable table)> styles, string name = "Hard AI")
        {
            this.brain = brain;
            this.baseValues = baseValues;
            this.judge = judge;
            this.styles = styles ?? Array.Empty<(string, ValueTable)>();
            features = new PositionFeatures(data);
            Name = name;
        }

        /// <summary>Inferno branch (30 Dec): a judge for a tail faction's own turns (it sees Inferno's units); the frozen judge
        /// plays the other factions.</summary>
        public ValueNet TailJudge { get; set; }
        /// <summary>The judge that sees Inferno (TailJudge) in any game with a tail faction in it, for both sides (30 Dec evening:
        /// the five factions had judged Inferno games blind to its units); the frozen judge in games without one.</summary>
        ValueNet JudgeFor(PlayerState me, PlayerState opp) => TailJudge != null
            && (PositionFeatures.TailFactions.Contains(me.Faction.Name) || (opp != null && PositionFeatures.TailFactions.Contains(opp.Faction.Name))) ? TailJudge : judge;

        /// <summary>The judge's chance that <paramref name="me"/> wins from here.</summary>
        public double Judge(PlayerState me, PlayerState opp, int round, ulong seed) => JudgeFor(me, opp).Predict(features.Of(me, opp, round, seed));

        public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, SeededRng rng)
        {
            // Judge the position with each item added (on a copy); the better one is preferred, at most 3:1 (user rule).
            var prefs = offer.Select(item =>
            {
                var copy = me.Clone(me.Rules);
                copy.AddItem(item, round);
                return Judge(copy, opponent, round - 1, 17) * 20;   // a 5-point edge in win chance is a strong preference
            }).ToList();
            return ItemChoice.Pick(prefs, rng);
        }

        public void TakeTurn(TurnContext turn)
        {
            if (turn.Round == 1)
            {
                var plans = StrategyBook?.For(turn.Player.Hero?.Name, turn.Opponent.Hero?.Name);
                if (plans != null && plans.Count > 0)   // 29 Dec: a (first turn, plan) pair, the plan kept all game
                {
                    var e = plans[turn.Rng.Next(plans.Count)];
                    Strategy = e.Strategy;
                    doctrine = Strategy == StrategyKind.Build ? Doctrine.For(turn.Player.Hero?.Name) : null;
                    turn.Player.StrategyNote = Strategies.Name(Strategy);
                    if (doctrine != null) doctrine.PlayOpening(turn, e.Opening, new NeuralAI(Brain, baseValues) { Doctrine = doctrine }.ModulatedValues(turn));
                    else Openings.Play(turn, e.Opening);
                    LastStyle = "book " + Strategies.Name(Strategy);
                    return;
                }
                var options = Book?.For(turn.Player.Hero?.Name, turn.Opponent.Hero?.Name);
                if (options != null && options.Count > 0) { Openings.Play(turn, options[turn.Rng.Next(options.Count)]); LastStyle = "book"; return; }
            }
            ulong seed = turn.Rng.NextULong();   // from the game's random numbers, so a replayed game decides the same way
            var cands = Candidates(turn, seed);
            int me = turn.PlayerIndex, opp = 1 - me;
            var oppValues = OpponentModel ?? baseValues;
            var myBrain = Brain;
            int p0me = turn.Player.Points, p0opp = turn.Opponent.Points;
            double econ0 = Strategies.Economy(turn.Player);
            // The plan's lean (29 Dec): Early counts the points its play-outs win, Late the economy they grow, on top of winning.
            double Lean(Game g)
            {
                if (Strategy == StrategyKind.Early && turn.Round <= Strategies.EarlyUntil + 1)
                    return Strategies.EarlyLean * ((g.Players[me].Points - p0me) - (g.Players[opp].Points - p0opp));
                if (Strategies.Network(Strategy) == StrategyKind.Late && turn.Round <= Strategies.LateLeanUntil)
                    return Strategies.LateLean * (Strategies.Economy(g.Players[me]) - econ0);
                return 0;
            }
            var scores = new double[cands.Count];
            void Score(int c)
            {
                double total = 0;
                for (int r = 0; r < Rollouts; r++)
                {
                    ulong rs = seed ^ ((ulong)(r + 1) * 0x9E3779B97F4A7C15UL);
                    var g = turn.Game.ForLookahead(me, new NeuralAI(myBrain, baseValues) { Doctrine = doctrine }, new ValueAI(oppValues), rs);
                    var t = g.BuyTurn(me);
                    foreach (var a in cands[c].plan) t.TryApply(a);
                    g.RunController(opp);
                    g.BeginFight().Run();
                    g.EndRound();
                    for (int h = 1; h < Depth && g.PlayRound(); h++) { }
                    total += (g.IsOver ? (g.Winner == me ? 1 : g.Winner < 0 ? 0.5 : 0)
                        : JudgeFor(g.Players[me], g.Players[opp]).Predict(features.Of(g.Players[me], g.Players[opp], g.Round, rs))) + Lean(g);   // same point as the training data: after a round
                }
                scores[c] = total / Rollouts;
            }
            if (Parallel) System.Threading.Tasks.Parallel.For(0, cands.Count, Score);
            else for (int c = 0; c < cands.Count; c++) Score(c);
            double best = scores.Max();
            var near = Enumerable.Range(0, cands.Count).Where(c => scores[c] >= best - Margin).ToList();
            int pick = near[new SeededRng(seed ^ 0xA5A5A5A5UL).Next(near.Count)];
            LastStyle = cands[pick].style;
            foreach (var a in cands[pick].plan) turn.TryApply(a);
        }

        List<(string style, List<TurnAction> plan)> Candidates(TurnContext turn, ulong seed)
        {
            var list = new List<(string, List<TurnAction>)>();
            var f = turn.Player.Faction;
            List<TurnAction> Plan(FactionValues v) => ValueAI.PlanTurn(turn.Player, turn.Round, turn.Rules, v).Actions.ToList();
            FactionValues Shaped(FactionValues v) => doctrine == null ? v : doctrine.Apply(v, turn.Player, turn.Opponent, turn.Round);
            var net = new NeuralAI(Brain, baseValues) { Doctrine = doctrine }.ModulatedValues(turn);
            list.Add(("network", Plan(net)));
            if (list[0].Item2.Any(ValueAI.IsEconomy))   // 27 Dec: the same without the economy, so the play-outs can tell
                list.Add(("no economy", ValueAI.PlanTurnWithoutEconomy(turn.Player, turn.Round, turn.Rules, net).Actions.ToList()));
            foreach (var (name, table) in styles) list.Add((name, Plan(Shaped(table.For(f)))));
            foreach (double k in new[] { 0.5, 2.0 })
            {
                var w = net.TurnCopy();
                w.Gold = new Ramp(net.Gold.Start * k, net.Gold.End * k, net.Gold.From, net.Gold.To);
                list.Add((k < 1 ? "spend" : "save", Plan(w)));
            }
            var vr = new SeededRng(seed ^ 0x5DEECE66DUL);
            for (int i = 0; i < Variations; i++)
            {
                var w = net.TurnCopy();
                foreach (var key in w.Units.Keys.ToList())
                {
                    var r0 = w.Units[key];
                    double m = Math.Exp(0.4 * GrandTraining.Gauss(vr));
                    w.Units[key] = new Ramp(r0.Start * m, r0.End * m, r0.From, r0.To);
                }
                list.Add(("variation", Plan(w)));
            }
            list.Add(("save all", new List<TurnAction>()));
            if (turn.Player.SellsLeft > 0) list.Add(("keep", ValueAI.PlanTurn(turn.Player, turn.Round, turn.Rules, net, selling: false).Actions.ToList()));   // selling day: also try selling nothing
            // Every camp and merchant offer gets its own candidate ("take this, then plan the rest"), so the play-outs judge it
            // on results even when the learned values undervalue it: mercenaries and items are offered rarely, so their values
            // are learned from few, noisy samples (user's note, 23 Dec).
            var forced = new List<TurnAction>();
            if (turn.Player.CampOffer != null) forced.AddRange(turn.Player.CampOffer.Select(TurnAction.Hire));
            if (turn.Player.MerchantOffer != null) forced.AddRange(turn.Player.MerchantOffer.Select(o => TurnAction.BuyItem(o.Item)));
            if (turn.Player.FrozenCamp != null) forced.AddRange(turn.Player.FrozenCamp.Select(TurnAction.Hire));   // Crystal Cavern (28 Dec)
            if (turn.Player.FrozenMerchant != null) forced.AddRange(turn.Player.FrozenMerchant.Select(o => TurnAction.BuyItem(o.Item)));
            var me = turn.Player;   // 28 Dec: each Mercenary Guild offer, and each Graveyard upgrade it can pay for
            for (int i = 0; i < PlayerState.GuildSlotCount; i++) if (me.GuildSlots[i] != null) forced.Add(TurnAction.GuildHire(i, me.GuildSlots[i]));
            if (me.HasExtra(Extras.Graveyard)) foreach (var u in GraveyardUpgrades.All) if (!me.Items.Contains(u) && u.Corpses <= me.Corpses) forced.Add(TurnAction.GraveUpgrade(u));
            forced = forced.GroupBy(Openings.Encode).Select(x => x.First()).ToList();
            foreach (var take in forced)
            {
                if (!turn.Player.CanApply(take, out _)) continue;
                var after = turn.Player.Clone(turn.Rules);
                after.Apply(take, turn.Round);
                var rest = ValueAI.PlanTurn(after, turn.Round, turn.Rules, net).Actions;
                list.Add((take.Kind == TurnActionKind.Hire || take.Kind == TurnActionKind.GuildHire ? "hire" : take.Kind == TurnActionKind.GraveUpgrade ? "graveyard" : "merchant", new[] { take }.Concat(rest).ToList()));
            }
            // Each unit building it can afford and has not built gets a candidate too ("build it, buy or upgrade one unit
            // there, then plan the rest"), highest tiers first, at most 3: a line nobody plays has untrained values, so
            // without this the search never tries it (24 Dec: the Mages' tier 4-5 lines went unbuilt at any price).
            var p = turn.Player;
            var tech = new List<List<TurnAction>>();
            foreach (var line in p.Faction.Lines.OrderByDescending(l => l.Tier))
            {
                if (tech.Count >= 3) break;
                TurnAction build = null, use = null;
                if (!p.HasBuilding(line.Tier)) { build = TurnAction.Build(line.Tier); use = TurnAction.Buy(line.Base); }
                else if (!p.HasUpgradeBuilding(line.Tier)) { build = TurnAction.BuildUpgrade(line.Tier); use = TurnAction.Upgrade(line.Base); }
                if (build == null || !p.CanApply(build, out _)) continue;
                var after = p.Clone(turn.Rules);
                after.Apply(build, turn.Round);
                var plan = new List<TurnAction> { build };
                if (after.CanApply(use, out _)) { after.Apply(use, turn.Round); plan.Add(use); }
                plan.AddRange(ValueAI.PlanTurn(after, turn.Round, turn.Rules, net).Actions);
                tech.Add(plan);
            }
            foreach (var plan in tech) list.Add(("tech", plan));
            // Economy buildings (26 Dec): build this faction's, and use it (a loan, the biggest deposit, a crystal for half the
            // gold), each as its own candidate, so the play-outs try them while their learned values are new.
            var econ = Extras.EconomyFor(p.Faction.Name);
            if (econ != null && Extras.For(p.Faction.Name, turn.Rules).Contains(econ))
            {
                void With(string style, params TurnAction[] first)
                {
                    var after = p.Clone(turn.Rules);
                    var plan = new List<TurnAction>();
                    foreach (var a in first) { if (!after.CanApply(a, out _)) return; after.Apply(a, turn.Round); plan.Add(a); }
                    plan.AddRange(ValueAI.PlanTurn(after, turn.Round, turn.Rules, net).Actions);
                    list.Add((style, plan));
                }
                if (p.CanApply(TurnAction.BuildExtra(econ.Name), out _)) With("economy", TurnAction.BuildExtra(econ.Name));
                if (p.CanLoan) With("loan", TurnAction.Loan());
                if (p.MaxDeposit > 0) With("deposit", TurnAction.Deposit(p.MaxDeposit));
                if (p.MaxCrystal > 1) With("crystal", TurnAction.Invest(p.MaxCrystal / 2));
            }
            // Synergies (1 Jan, user): the values are added up unit by unit, so a buy that only pays off with others (a fifth tier
            // for Fellowship, a Spotter for the bows, a Guild level for pairs) gets its own "take this, then plan the rest" candidate
            if (SynergyPlans)
            {
                void Force(string style, IEnumerable<TurnAction> first)
                {
                    var after = p.Clone(turn.Rules);
                    var plan = new List<TurnAction>();
                    foreach (var a in first) { if (!after.CanApply(a, out _)) continue; after.Apply(a, turn.Round); plan.Add(a); }
                    if (plan.Count == 0) return;
                    plan.AddRange(ValueAI.PlanTurn(after, turn.Round, turn.Rules, net).Actions);
                    list.Add((style, plan));
                }
                IEnumerable<TurnAction> Get(UnitLine line) => p.HasBuilding(line.Tier)
                    ? new[] { TurnAction.Buy(line.Base) } : new[] { TurnAction.Build(line.Tier), TurnAction.Buy(line.Base) };
                if (f.Units.Any(u => u.FellowshipAttack > 0 || u.FellowshipArmor > 0))   // a unit of every tier it lacks, cheapest first
                    Force("set", f.Lines.Where(l => !p.Army.Any(u => u.Tier == l.Tier)).OrderBy(l => l.Base.Cost).SelectMany(Get));
                var spotter = f.Lines.FirstOrDefault(l => l.Base.Spotter || l.Upgrade.Spotter);
                if (spotter != null && !p.Army.Any(u => u.Spotter) && p.Army.Any(u => (u.Original ?? u).Name == "Longbowman" || (u.Original ?? u).Name == "Sniper"))
                    Force("spotter", Get(spotter));
                string nextLevel = Extras.MercGuildLevels.FirstOrDefault(n => !p.HasExtra(n));
                if (p.HasExtra(Extras.MercenaryGuild) && nextLevel != null) Force("guild level", new[] { TurnAction.BuildExtra(nextLevel) });
            }
            if (doctrine != null)   // the build's skipped units never go in a plan (29 Dec)
                list = list.Select(c => (c.Item1, c.Item2.Where(a => doctrine.Allows(a, turn.Player, turn.Opponent, turn.Round)).ToList())).ToList();
            return list.GroupBy(c => string.Join(",", c.Item2.Select(Openings.Encode))).Select(g => g.First()).ToList();
        }
    }
}
