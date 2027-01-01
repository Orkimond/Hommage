using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.AI
{
    /// <summary>
    /// A small neural network (one hidden tanh layer) per faction. Each turn it reads the game state and outputs a multiplier
    /// for every unit, building and gold value; the exact value planner then makes the purchases. Trained by evolution
    /// strategies against the strategy league and itself (no gradients needed).
    /// </summary>
    public sealed class NeuralNet
    {
        public const int Hidden = 16;
        public int Inputs, Outputs;
        public double[] W;   // [Inputs+1 x Hidden] then [Hidden+1 x Outputs]

        public NeuralNet(int inputs, int outputs) { Inputs = inputs; Outputs = outputs; W = new double[(inputs + 1) * Hidden + (Hidden + 1) * outputs]; }
        public int Size => W.Length;
        public NeuralNet Clone() => new NeuralNet(Inputs, Outputs) { W = (double[])W.Clone() };
        /// <summary>1 Jan: the same network with more inputs, their weights 0 (it plays exactly as before until trained).</summary>
        public NeuralNet Widened(int inputs)
        {
            if (inputs <= Inputs) return this;
            var n = new NeuralNet(inputs, Outputs);
            int k = 0, m = 0;
            for (int j = 0; j < Hidden; j++)
            {
                n.W[m++] = W[k++];                                  // bias
                for (int i = 0; i < Inputs; i++) n.W[m++] = W[k++];  // the old inputs
                m += inputs - Inputs;                                // the new ones: 0
            }
            Array.Copy(W, k, n.W, m, W.Length - k);                 // the output layer as it was
            return n;
        }

        public double[] Forward(double[] x)
        {
            var h = new double[Hidden];
            int k = 0;
            for (int j = 0; j < Hidden; j++)
            {
                double s = W[k++];
                for (int i = 0; i < Inputs; i++) s += W[k++] * x[i];
                h[j] = Math.Tanh(s);
            }
            var o = new double[Outputs];
            for (int j = 0; j < Outputs; j++)
            {
                double s = W[k++];
                for (int i = 0; i < Hidden; i++) s += W[k++] * h[i];
                o[j] = s;
            }
            return o;
        }
    }

    public sealed class NeuralBrain
    {
        /// <summary>Faction -> network. Outputs: units (faction order), buildings (T1.5, T2, T2.5 ...), gold.</summary>
        public Dictionary<string, NeuralNet> Nets = new Dictionary<string, NeuralNet>(StringComparer.OrdinalIgnoreCase);

        public static int InputCount => 4 + 10 + FactionValues.Features.Length + 1 + (SynergyInputs ? SynergyInputCount : 0);
        /// <summary>1 Jan (user: can the AI see synergies?): 4 more inputs - tiers in the army (Fellowship), mercenaries, the
        /// Mercenary Guild's level, faction buildings. Off (sim --no-synergy-inputs) for the with/without check.</summary>
        public static bool SynergyInputs = true;
        public const int SynergyInputCount = 4;

        public static List<string> OutputKeys(FactionDef f)
        {
            var keys = f.Units.Select(u => u.Name).ToList();
            foreach (var l in f.Lines)
            {
                if (l.Tier != f.Lines[0].Tier) keys.Add(FactionValues.Key(l.Tier, false));
                keys.Add(FactionValues.Key(l.Tier, true));
            }
            keys.Add("gold");
            return keys;
        }

        public static NeuralBrain Zero(GameData data)
        {
            var b = new NeuralBrain();
            foreach (var f in data.Factions) b.Nets[f.Name] = new NeuralNet(InputCount, OutputKeys(f).Count);
            return b;
        }

        public NeuralBrain Clone()
        {
            var b = new NeuralBrain();
            foreach (var kv in Nets) b.Nets[kv.Key] = kv.Value.Clone();
            return b;
        }

        public static double[] Features(PlayerState me, PlayerState opp, int round, IReadOnlyList<UnitDef> enemyArmy)
        {
            var x = new List<double> { round / 20.0, me.Gold / 40.0, me.Points / 10.0, opp.Points / 10.0 };
            foreach (var l in me.Faction.Lines) { x.Add(me.Count(l.Base) / 5.0); x.Add(me.Count(l.Upgrade) / 5.0); }
            while (x.Count < 14) x.Add(0);
            foreach (var feat in FactionValues.Features)
                x.Add(enemyArmy.Count == 0 ? 0 : enemyArmy.Count(u => FactionValues.Has(u, feat)) / (double)enemyArmy.Count);
            x.Add(enemyArmy.Count / 20.0);
            if (SynergyInputs)
            {
                int tiers = 0, mercs = 0, mask = 0;
                foreach (var u in me.Army) { if (u.Tier >= 1 && u.Tier <= 5) mask |= 1 << u.Tier; if (u.IsMercenary) mercs++; }
                for (int t = 1; t <= 5; t++) if ((mask & (1 << t)) != 0) tiers++;
                x.Add(tiers / 5.0);
                x.Add(mercs / 5.0);
                x.Add(me.MercGuildLevel / 3.0);
                x.Add(((me.HasFactionBuilding(1) ? 1 : 0) + (me.HasFactionBuilding(2) ? 1 : 0) + (me.HasFactionBuilding(3) ? 1 : 0)) / 3.0);
            }
            return x.ToArray();
        }

        public string ToJson()
        {
            var sb = new StringBuilder("{\n  \"_comment\": \"Neural AI weights (one hidden layer of 16, tanh). Trained by evolution strategies; see NeuralAI.cs.\",\n  \"nets\": {\n");
            var list = Nets.ToList();
            for (int i = 0; i < list.Count; i++)
                sb.Append($"    \"{list[i].Key}\": {{ \"inputs\": {list[i].Value.Inputs}, \"outputs\": {list[i].Value.Outputs}, \"w\": [")
                  .Append(string.Join(",", list[i].Value.W.Select(w => w.ToString("0.#####", CultureInfo.InvariantCulture))))
                  .Append("] }").Append(i < list.Count - 1 ? ",\n" : "\n");
            return sb.Append("  }\n}\n").ToString();
        }

        public static NeuralBrain FromJson(string json)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            var b = new NeuralBrain();
            foreach (var kv in (Dictionary<string, object>)root["nets"])
            {
                var o = (Dictionary<string, object>)kv.Value;
                var net = new NeuralNet((int)(double)o["inputs"], (int)(double)o["outputs"]);
                var w = (List<object>)o["w"];
                for (int i = 0; i < net.W.Length && i < w.Count; i++) net.W[i] = (double)w[i];
                b.Nets[kv.Key] = net.Widened(InputCount);   // 1 Jan: saved before the synergy inputs -> zero weights for them
            }
            return b;
        }
    }

    /// <summary>
    /// The neural AI. With an opening book it is the Hard AI: in round 1 it plays one of the top 3 first turns for this
    /// hero matchup (at random). In training it can practise a random opening from the full list for its hero, or a fixed one.
    /// </summary>
    public sealed class NeuralAI : IPlayerController, IItemChooser
    {
        readonly NeuralBrain brain;
        readonly ValueTable baseValues;
        readonly ValueAI itemChooser;
        public string Name { get; }

        /// <summary>Hard AI: hero matchup -> top openings.</summary>
        public OpeningBook Book;
        /// <summary>Training: hero -> every distinct opening; one is picked at random each game.</summary>
        public Dictionary<string, List<List<string>>> Practice;
        /// <summary>Evaluation: always open with this.</summary>
        public List<string> Forced;
        /// <summary>A hero's hand-written build (29 Dec): values reshaped, skipped units never bought.</summary>
        public Doctrine Doctrine;

        /// <summary>
        /// Look-ahead (Hard AI): rounds simulated for each candidate plan, this one included (0 = off, 1 = this round's fight, 2 = this and the next). Each candidate is played
        /// out <see cref="Rollouts"/> times on a copy of the game (the opponent modelled by the value AI, from its state at the
        /// start of the round, so this turn's purchases are not seen), and the plan with the best average outcome is taken.
        /// </summary>
        public int Lookahead;
        public int Rollouts = 12;
        /// <summary>Extra candidate plans from randomly varied unit values.</summary>
        public int Variations = 4;
        /// <summary>Values the opponent is modelled with in the look-ahead (default: this AI's own base values).</summary>
        public ValueTable OpponentModel;

        public NeuralAI(NeuralBrain brain, ValueTable baseValues, string name = "Neural AI")
        {
            this.brain = brain;
            this.baseValues = baseValues;
            itemChooser = new ValueAI(baseValues);
            Name = name;
        }

        public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, SeededRng rng) =>
            itemChooser.ChooseItem(me, opponent, offer, round, rng);

        List<string> OpeningFor(TurnContext turn)
        {
            if (turn.Round != 1) return null;
            if (Forced != null) return Forced;
            string mine = turn.Player.Hero?.Name, theirs = turn.Opponent.Hero?.Name;
            var options = Book?.For(mine, theirs);
            if ((options == null || options.Count == 0) && Practice != null && mine != null) Practice.TryGetValue(mine, out options);
            return options == null || options.Count == 0 ? null : options[turn.Rng.Next(options.Count)];
        }

        /// <summary>This turn's values: the base table scaled by the network's outputs.</summary>
        public FactionValues ModulatedValues(TurnContext turn) => Modulated(turn);

        FactionValues Modulated(TurnContext turn)
        {
            var f = turn.Player.Faction;
            var v = baseValues.For(f).TurnCopy();   // 30 Dec: only units, buildings and gold change
            if (brain.Nets.TryGetValue(f.Name, out var net))
            {
                var outs = net.Forward(NeuralBrain.Features(turn.Player, turn.Opponent, turn.Round, turn.OpponentLastArmy));
                var keys = NeuralBrain.OutputKeys(f);
                for (int i = 0; i < keys.Count && i < outs.Length; i++)
                {
                    double m = Math.Exp(Math.Max(-3, Math.Min(3, outs[i])));
                    if (keys[i] == "gold") v.Gold = new Ramp(v.Gold.Start * m, v.Gold.End * m, v.Gold.From, v.Gold.To);
                    else if (v.Units.TryGetValue(keys[i], out var r)) v.Units[keys[i]] = new Ramp(r.Start * m, r.End * m, r.From, r.To);
                    else if (v.Buildings.TryGetValue(keys[i], out var rb)) v.Buildings[keys[i]] = new Ramp(rb.Start * m, rb.End * m, rb.From, rb.To);
                }
            }
            return Doctrine == null ? v : Doctrine.Apply(v, turn.Player, turn.Opponent, turn.Round);
        }

        public void TakeTurn(TurnContext turn)
        {
            var opening = OpeningFor(turn);
            if (opening != null && Doctrine != null) { Doctrine.PlayOpening(turn, opening, Modulated(turn)); return; }
            if (opening != null) { Openings.Play(turn, opening); return; }
            var v = Modulated(turn);
            var plan = ValueAI.PlanTurn(turn.Player, turn.Round, turn.Rules, v).Actions.ToList();
            if (Lookahead > 0) plan = Choose(turn, v, plan);
            foreach (var a in plan) if (Doctrine == null || Doctrine.Allows(a, turn.Player, turn.Opponent, turn.Round)) turn.TryApply(a);
        }

        /// <summary>Candidate plans: the network's, the base values', spend-more and save-more variants, and saving everything.</summary>
        List<TurnAction> Choose(TurnContext turn, FactionValues v, List<TurnAction> networkPlan)
        {
            var candidates = new List<List<TurnAction>> { networkPlan };
            void Add(FactionValues values) => candidates.Add(ValueAI.PlanTurn(turn.Player, turn.Round, turn.Rules, values).Actions.ToList());
            Add(baseValues.For(turn.Player.Faction));
            foreach (double k in new[] { 0.5, 2.0 })
            {
                var w = v.TurnCopy();
                w.Gold = new Ramp(v.Gold.Start * k, v.Gold.End * k, v.Gold.From, v.Gold.To);
                Add(w);
            }
            candidates.Add(new List<TurnAction>());
            int me = turn.PlayerIndex, opp = 1 - me;
            ulong seed = turn.Rng.NextULong();   // from the game's random numbers, so a replayed game decides the same way
            var vr = new SeededRng(seed ^ 0x5DEECE66DUL);
            for (int k = 0; k < Variations; k++)
            {
                var w = v.TurnCopy();
                foreach (var key in w.Units.Keys.ToList())
                {
                    var r0 = w.Units[key];
                    double m = Math.Exp(0.35 * Sim.GrandTraining.Gauss(vr));
                    w.Units[key] = new Ramp(r0.Start * m, r0.End * m, r0.From, r0.To);
                }
                Add(w);
            }
            candidates = candidates.GroupBy(c => string.Join(",", c.Select(Openings.Encode))).Select(g => g.First()).ToList();
            if (candidates.Count == 1) return networkPlan;

            var oppValues = OpponentModel ?? baseValues;
            var best = networkPlan;
            double bestScore = double.NegativeInfinity;
            foreach (var cand in candidates)
            {
                double total = 0;
                for (int r = 0; r < Rollouts; r++)
                {
                    // Same random numbers for every candidate (common random numbers): differences come from the plans.
                    var g = turn.Game.ForLookahead(me, new NeuralAI(brain, baseValues), new ValueAI(oppValues), seed ^ ((ulong)(r + 1) * 0x9E3779B97F4A7C15UL));
                    var t = g.BuyTurn(me);
                    foreach (var a in cand) t.TryApply(a);
                    g.RunController(opp);
                    g.BeginFight().Run();
                    g.EndRound();
                    for (int h = 1; h < Lookahead && g.PlayRound(); h++) { }
                    total += Outcome(g, me);
                }
                if (total > bestScore) { bestScore = total; best = cand; }
            }
            return best;
        }

        /// <summary>Points first, then army cost and gold. (Scoring positions by the value tables was tried and made it much weaker.)</summary>
        static double Outcome(Game g, int me)
        {
            if (g.IsOver) return g.Winner == me ? 1000 : g.Winner < 0 ? 0 : -1000;
            var a = g.Players[me];
            var b = g.Players[1 - me];
            return 10.0 * (a.Points - b.Points) + 0.25 * (a.ArmyValue - b.ArmyValue) + 0.1 * (a.Gold - b.Gold);
        }

    }
}
