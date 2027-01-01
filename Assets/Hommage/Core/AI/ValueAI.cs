using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.AI
{
    /// <summary>
    /// M7 value-based AI. Every unit, building and unspent gold has a value that ramps with the round (see <see cref="ValueTable"/>).
    /// Each buy phase it takes the purchases that leave it with the highest total value at the end of the turn:
    ///   total = sum of values of what it owns + gold value x gold left.
    /// Search: every affordable set of new buildings (respecting prerequisites), and for each the exact best mix of
    /// unit purchases and upgrades within the remaining gold and the shared pools (a budget table per tier, combined exactly).
    /// </summary>
    public sealed class ValueAI : IPlayerController, IItemChooser
    {
        /// <summary>Items: learned preferences, at most 3:1 between the two offered.</summary>
        public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, Sim.SeededRng rng)
        {
            var v = Table.For(me.Faction);
            return ItemChoice.Pick(offer.Select(i => v.ItemPref(i.Name)).ToList(), rng);
        }

        public ValueTable Table { get; }
        public string Name { get; }

        /// <summary>Plan for the value expected at the end of NEXT turn (user suggestion, 19 Dec), not just this one.</summary>
        public bool Lookahead { get; }

        public ValueAI(ValueTable table, string name = null, bool lookahead = false)
        {
            Table = table ?? throw new ArgumentNullException(nameof(table));
            Lookahead = lookahead;
            Name = name ?? (lookahead ? "Value AI (look-ahead)" : "Value AI");
        }

        int lastRound = int.MaxValue;
        Dictionary<string, double> tilt;

        public void TakeTurn(TurnContext turn)
        {
            var baseValues = Table.For(turn.Player.Faction);
            if (turn.Round <= lastRound) tilt = DrawTilt(baseValues, turn.Rng);   // a new game: pick this game's strategy
            lastRound = turn.Round;
            var v = baseValues.Adjusted(turn.OpponentLastArmy, tilt, Contexts(turn.Player, turn.Opponent));
            var plan = Lookahead ? PlanWithLookahead(turn.Player, turn.Round, turn.Rules, v) : PlanTurn(turn.Player, turn.Round, turn.Rules, v);
            foreach (var a in plan.Actions) turn.TryApply(a);
        }

        /// <summary>The heroes and items in play, as value-table context keys (the AI knows both sides').</summary>
        public static IEnumerable<string> Contexts(PlayerState me, PlayerState opp)
        {
            if (me?.Hero != null) yield return "hero:" + me.Hero.Name;
            if (me != null) foreach (var i in me.Items) yield return "item:" + i.Name;
            if (opp?.Hero != null) yield return "enemyhero:" + opp.Hero.Name;
            if (opp != null) foreach (var i in opp.Items) yield return "enemyitem:" + i.Name;
        }

        /// <summary>Random strategy for one game: every unit and building value x exp(Explore x N(0,1)).</summary>
        static Dictionary<string, double> DrawTilt(FactionValues v, Sim.SeededRng rng)
        {
            if (v.Explore <= 0) return null;
            var t = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in v.Units.Keys.Concat(v.Buildings.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                double u1 = 1.0 - rng.Next(1 << 30) / (double)(1 << 30), u2 = rng.Next(1 << 30) / (double)(1 << 30);
                t[key] = Math.Exp(v.Explore * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
            }
            return t;
        }

        /// <summary>
        /// Two-turn plan: for several spending caps now, buy the most valuable things (valued at next round) within the cap,
        /// imagine next turn (expected income, pool growth, the new buildings) and plan it normally. Pick the cap whose
        /// end-of-next-turn value is highest. Only this turn's purchases are made; next turn is planned again for real.
        /// </summary>
        public static TurnPlan PlanWithLookahead(PlayerState p, int round, GameRules rules, FactionValues v)
        {
            var (imin, imax) = rules.IncomeRange(round + 1);
            int income = (imin + imax + 1) / 2;
            double g2 = v.Gold.At(round + 1);
            // 7 spending levels keeps it fast. Highest first: on a tie, spend now (otherwise it can defer purchases forever).
            var caps = Enumerable.Range(0, 7).Select(i => p.Gold * (6 - i) / 6).Distinct();
            TurnPlan best = null;
            double bestScore = double.NegativeInfinity;
            foreach (int cap in caps)
            {
                var now = PlanTurn(p, round + 1, rules, v, cap, 0);   // gold value 0: just the most value within the cap
                var next = new ImaginedState(p, now, round, rules, income);
                var later = PlanTurn(next, round + 1, rules, v);
                double score = now.Gain + g2 * next.Gold + later.Gain;
                if (score > bestScore + 1e-9) { bestScore = score; best = now; best.Gain = score; }
            }
            return best ?? new TurnPlan();
        }

        /// <summary>The player at the start of next turn if <paramref name="plan"/> is carried out now.</summary>
        sealed class ImaginedState : IPlanState
        {
            readonly PlayerState p;
            readonly Dictionary<int, (bool b, bool u, int pool)> tiers = new Dictionary<int, (bool, bool, int)>();
            readonly Dictionary<UnitDef, int> counts = new Dictionary<UnitDef, int>();
            readonly HashSet<int> factionBuilt = new HashSet<int>();
            public FactionDef Faction => p.Faction;
            public int Gold { get; }

            public ImaginedState(PlayerState p, TurnPlan plan, int round, GameRules rules, int income)
            {
                this.p = p;
                foreach (var l in p.Faction.Lines)
                {
                    tiers[l.Tier] = (p.HasBuilding(l.Tier), p.HasUpgradeBuilding(l.Tier), p.Pool(l.Tier));
                    counts[l.Base] = p.Count(l.Base);
                    counts[l.Upgrade] = p.Count(l.Upgrade);
                }
                var built = new Dictionary<int, int>();
                for (int k = 1; k <= FactionBuildings.Count; k++) if (p.HasFactionBuilding(k)) factionBuilt.Add(k);
                foreach (var a in plan.Actions)
                {
                    if (a.Kind == TurnActionKind.BuildFaction) { factionBuilt.Add(a.Tier); continue; }
                    if (!a.IsLineAction) continue;   // hires, items, extras, corpse buys: not modelled for next turn
                    var t = tiers[a.Tier];
                    switch (a.Kind)
                    {
                        case TurnActionKind.Build: tiers[a.Tier] = (true, t.u, t.pool + rules.NewBuildingPool); built[a.Tier] = round; break;
                        case TurnActionKind.BuildUpgrade: tiers[a.Tier] = (t.b, true, t.pool); break;
                        case TurnActionKind.Buy: tiers[a.Tier] = (t.b, t.u, t.pool - 1); counts[a.Unit]++; break;
                        case TurnActionKind.Upgrade: counts[a.Unit]--; counts[a.Unit.Line.Upgrade]++; break;
                    }
                }
                foreach (var l in p.Faction.Lines)   // next round's pool growth
                {
                    var t = tiers[l.Tier];
                    if (!t.b) continue;
                    int start = p.GrowthStart(l.Tier) > 0 ? p.GrowthStart(l.Tier) : built.TryGetValue(l.Tier, out int r) ? r : 0;
                    if (start == 0) continue;
                    int since = round + 1 - start;
                    if (since > 0 && since % p.Cycle(l.Tier) == 0) tiers[l.Tier] = (t.b, t.u, t.pool + 1);
                }
                Gold = p.Gold - plan.Spent + income;
            }

            public bool HasBuilding(int tier) => tiers.TryGetValue(tier, out var t) && t.b;
            public bool HasUpgradeBuilding(int tier) => tiers.TryGetValue(tier, out var t) && t.u;
            public int Pool(int tier) => tiers.TryGetValue(tier, out var t) ? Math.Max(0, t.pool) : 0;
            public int Count(UnitDef unit) => counts.TryGetValue(unit, out int c) ? c : 0;
            public bool HasFactionBuilding(int k) => factionBuilt.Contains(k);
            public int BuildCost(int tier, bool upgrade) => p.BuildCost(tier, upgrade);
            public int FactionBuildingCost(int k) => p.FactionBuildingCost(k);
            public bool BuildingsInOrder => p.BuildingsInOrder;
            public bool UpgradeBuildingBlocked(int tier) => p.UpgradeBuildingBlocked(tier);
            public int UnitPrice(UnitDef unit) => p.UnitPrice(unit);
        }

        public sealed class TurnPlan
        {
            public List<TurnAction> Actions = new List<TurnAction>();
            /// <summary>Value gained over doing nothing (gold value already subtracted for what is spent).</summary>
            public double Gain;
            public int Spent;
        }

        /// <summary>Per-tier choice: how many base units to buy, upgraded units to buy, owned base units to upgrade.</summary>
        struct TierChoice
        {
            public int BuyBase, BuyUpgraded, Upgrade, Cost;
            public double Gain;
        }

        public static TurnPlan PlanTurn(IPlanState p, int round, GameRules rules, FactionValues v) => PlanTurn(p, round, rules, v, selling: true);

        /// <param name="selling">On a selling day, also consider selling units first (<see cref="WithSelling"/>).</param>
        public static TurnPlan PlanTurn(IPlanState p, int round, GameRules rules, FactionValues v, bool selling)
        {
            var plan = !noEconomy && p is PlayerState cp && cp.HasExtra(Extras.BoneMasonry) ? PlanWithCorpses(cp, round, rules, v) : PlanTurn(p, round, rules, v, null, null);
            if (selling && p is PlayerState ps && ps.SellsLeft > 0 && ps.Army.Count > 0) plan = WithSelling(ps, round, rules, v, plan);
            return !noEconomy && p is PlayerState lp && lp.CanLoan ? WithLoan(lp, round, rules, v, plan) : plan;
        }

        [ThreadStatic] static bool noEconomy;
        /// <summary>Crystal Cavern: an offer kept frozen for a round is worth this share of its value then (the wait, the risk).</summary>
        public static double CavernKeep = 0.85;

        /// <summary>
        /// Bone Masonry (28 Dec): corpses pay for buildings (5 = 1 gold) while the switch is on. It goes off while a Graveyard
        /// upgrade is worth more per corpse than the gold a corpse pays; on, the plan counts the corpses as gold for its
        /// buildings (at most what it spends on buildings, after any upgrade it buys).
        /// </summary>
        static TurnPlan PlanWithCorpses(PlayerState p, int round, GameRules rules, FactionValues v)
        {
            int per = Math.Max(1, rules.MasonryCorpsesPerGold);
            double goldPerCorpse = v.Gold.At(round) / per;
            bool save = p.HasExtra(Extras.Graveyard) && GraveyardUpgrades.All.Any(u => !p.Items.Contains(u) && u.Corpses <= p.CorpseCap && v.ItemValue(u, round) / u.Corpses > goldPerCorpse);
            bool pay = !save;
            int credit = pay ? p.Corpses / per : 0;
            var plan = PlanTurn(p, round, rules, v, null, null, credit);
            if (credit > 0)
            {
                var up = plan.Actions.FirstOrDefault(a => a.Kind == TurnActionKind.GraveUpgrade);
                int left = up == null ? p.Corpses : p.Corpses - up.Item.Corpses;
                int built = plan.Actions.Where(PlayerState.IsBuilding).Sum(a => p.BaseCostOf(a));
                int fit = Math.Max(0, Math.Min(left / per, built));
                if (fit != credit) plan = PlanTurn(p, round, rules, v, null, null, fit);
            }
            if (pay != p.CorpsesForBuildings && p.Corpses >= per) plan.Actions.Insert(0, TurnAction.CorpsePay(pay));
            return plan;
        }

        /// <summary>
        /// The plan without the economy building and its loans, deposits and crystals (27 Dec): the search AI weighs both, so
        /// it can learn when the economy isn't worth the tempo.
        /// </summary>
        public static TurnPlan PlanTurnWithoutEconomy(IPlanState p, int round, GameRules rules, FactionValues v)
        {
            noEconomy = true;
            try { return PlanTurn(p, round, rules, v, selling: true); }
            finally { noEconomy = false; }
        }

        /// <summary>A loan, deposit, crystal, or building the economy building.</summary>
        public static bool IsEconomy(TurnAction a) =>
            a.Kind == TurnActionKind.Loan || a.Kind == TurnActionKind.Deposit || a.Kind == TurnActionKind.Invest
            || a.Kind == TurnActionKind.GuildHire || a.Kind == TurnActionKind.CorpsePay
            || a.Kind == TurnActionKind.BuildExtra && (Extras.Named(a.Extra)?.FactionEconomy ?? false);

        /// <summary>
        /// Money Lender (26 Dec): take the loan when what the extra gold buys now is worth more than paying it back with interest
        /// next round (that repayment weighted by the learned "X:loan").
        /// </summary>
        static TurnPlan WithLoan(PlayerState p, int round, GameRules rules, FactionValues v, TurnPlan plan)
        {
            int l = p.LoanAmount;
            var with = PlanTurn(p, round, rules, v, null, null, l);
            double gain = with.Gain + v.Gold.At(round) * l - v.ExtraRamp(FactionValues.LoanKey, round) * v.Gold.At(round + Math.Max(1, rules.LoanDelay)) * p.LoanRepayment;
            if (gain <= plan.Gain + 1e-9) return plan;
            return new TurnPlan { Gain = gain, Spent = with.Spent, Actions = new[] { TurnAction.Loan() }.Concat(with.Actions).ToList() };
        }

        /// <summary>Most units one plan sells, and how many kinds it considers each time (the ones worth least per gold back).</summary>
        const int MaxSells = 4, SellKinds = 5;

        /// <summary>
        /// The Soul market (Inferno, user 30 Dec evening: "teach the AI how to sell"): a sale there only when its gold goes on a
        /// better unit that turn: the plan after the sale buys a unit of a higher tier than the one sold, and spends more than the
        /// plan without the sale. (Run 6: without this the AI sold Pit Lords and Imps it needed, 3.6 points.)
        /// </summary>
        static bool FundsABetterUnit(UnitDef sold, TurnPlan withSale, TurnPlan without)
        {
            if (withSale.Spent <= without.Spent) return false;
            foreach (var a in withSale.Actions)
            {
                UnitDef got = a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Hire || a.Kind == TurnActionKind.GuildHire ? a.Unit
                    : a.Kind == TurnActionKind.Upgrade ? a.Unit?.Line?.Upgrade : null;
                if (got != null && got.TierRank > sold.TierRank) return true;
            }
            return false;
        }

        /// <summary>
        /// Selling events (user, 26 Dec): sell a unit when the gold it brings back (at the gold value) plus what that gold then
        /// buys is worth more than the unit. Greedy: the best single sale, then the next, while each one improves the plan.
        /// </summary>
        static TurnPlan WithSelling(PlayerState p, int round, GameRules rules, FactionValues v, TurnPlan plan)
        {
            var noSale = plan;
            double g = v.Gold.At(round), soldGain = 0;
            var sells = new List<TurnAction>();
            var cur = p;
            for (int n = 0; n < MaxSells && cur.SellsLeft > 0; n++)
            {
                TurnAction bestSell = null;
                TurnPlan bestRest = null;
                PlayerState bestAfter = null;
                double bestTotal = plan.Gain + 1e-6, bestSold = 0;
                var kinds = cur.Army.Distinct().OrderBy(u => v.Unit(u, round) / Math.Max(1, cur.SellPrice(u))).ThenBy(u => u.Name, StringComparer.Ordinal).Take(SellKinds);
                foreach (var u in kinds)
                {
                    var a = TurnAction.Sell(u);
                    if (!cur.CanApply(a, out _)) continue;
                    double sold = soldGain + g * cur.SellPrice(u) - v.Unit(u, round);
                    var after = cur.Clone(rules);
                    after.Apply(a, round);
                    var rest = PlanTurn(after, round, rules, v, null, null);
                    if (cur.Selling == SellEvent.SoulMarket && !FundsABetterUnit(u, rest, noSale)) continue;   // Inferno (30 Dec)
                    if (sold + rest.Gain > bestTotal) { bestTotal = sold + rest.Gain; bestSold = sold; bestSell = a; bestRest = rest; bestAfter = after; }
                }
                if (bestSell == null) break;
                sells.Add(bestSell);
                soldGain = bestSold;
                cur = bestAfter;
                plan = new TurnPlan { Gain = bestTotal, Spent = bestRest.Spent, Actions = sells.Concat(bestRest.Actions).ToList() };
            }
            return plan;
        }

        /// <param name="budgetCap">Spend at most this much (look-ahead keeps the rest).</param>
        /// <param name="goldValue">Override the value of unspent gold (look-ahead values gold through next turn instead).</param>
        /// <param name="extraGold">Gold on top of the player's own (a Money Lender loan being considered).</param>
        static TurnPlan PlanTurn(IPlanState p, int round, GameRules rules, FactionValues v, int? budgetCap, double? goldValue, int extraGold = 0)
        {
            double g = goldValue ?? v.Gold.At(round);
            int avail = p.Gold + extraGold;
            int gold = Math.Min(avail, budgetCap ?? avail);
            var lines = p.Faction.Lines.OrderBy(l => l.Tier).ToList();
            var best = new TurnPlan();
            bool found = false;

            // Building options per tier: (buy base building, buy upgrade building).
            var options = lines.Select(l =>
            {
                bool hasBase = p.HasBuilding(l.Tier), hasUp = p.HasUpgradeBuilding(l.Tier) || p.UpgradeBuildingBlocked(l.Tier)
                    || MapForbids(p, rules, TurnAction.BuildUpgrade(l.Tier));
                if (!hasBase && MapForbids(p, rules, TurnAction.Build(l.Tier))) return new[] { (false, false) };   // a campaign map's ban
                if (hasBase && hasUp) return new[] { (false, false) };
                if (hasBase) return new[] { (false, false), (false, true) };
                if (hasUp) return new[] { (false, false), (true, false) };
                return new[] { (false, false), (true, false), (true, true) };
            }).ToList();

            var pick = new (bool buyBase, bool buyUp)[lines.Count];

            // Faction buildings (Pairing I/II, unique): valued as a share of the value of the units they strengthen.
            var factionOptions = new List<int>();
            if (rules.UseFactionBuildings)
                for (int k = 1; k <= FactionBuildings.Count; k++)
                    if (!p.HasFactionBuilding(k)) factionOptions.Add(k);
            var factionPick = new bool[factionOptions.Count];
            // Variety mechanics (23 Dec): camp hire, merchant item, extra buildings and potions, as extra knapsack groups.
            var varietyGroups = VarietyGroups(p, round, rules, v, g, gold);
            var tierCache = new List<TierChoice>[lines.Count, 4];   // 30 Dec: each tier's options, once per plan (see BestUnits)

            void Recurse(int i, int buildingCost, double buildingGain)
            {
                if (buildingCost > gold) return;
                if (i >= lines.Count && i < lines.Count + factionOptions.Count)
                {
                    int j = i - lines.Count, k = factionOptions[j];
                    factionPick[j] = false;
                    Recurse(i + 1, buildingCost, buildingGain);
                    int fcost = p.FactionBuildingCost(k);
                    factionPick[j] = true;
                    Recurse(i + 1, buildingCost + fcost, buildingGain + FactionBuildingValue(p, k, round, v) - g * fcost);
                    factionPick[j] = false;
                    return;
                }
                if (i == lines.Count + factionOptions.Count)
                {
                    var (gain, spent, choices, extras) = BestUnits(p, lines, pick, gold - buildingCost, round, rules, v, g, varietyGroups, tierCache, gold);
                    double total = buildingGain + gain;
                    if (!found || total > best.Gain + 1e-9)
                    {
                        found = true;
                        best = new TurnPlan { Gain = total, Spent = buildingCost + spent };
                        foreach (var x in extras.Where(x => x != null)) foreach (var a in x.Actions) if (a.Kind == TurnActionKind.BuyItem) best.Actions.Add(a);   // items first: some lower later prices
                        for (int j = 0; j < factionOptions.Count; j++)
                            if (factionPick[j]) best.Actions.Add(TurnAction.BuildFaction(factionOptions[j]));
                        for (int k = 0; k < lines.Count; k++)
                        {
                            if (pick[k].buyBase) best.Actions.Add(TurnAction.Build(lines[k].Tier));
                            if (pick[k].buyUp) best.Actions.Add(TurnAction.BuildUpgrade(lines[k].Tier));
                        }
                        foreach (var x in extras.Where(x => x != null)) foreach (var a in x.Actions) if (a.Kind != TurnActionKind.BuyItem) best.Actions.Add(a);
                        for (int k = 0; k < lines.Count; k++)
                        {
                            var c = choices[k];
                            for (int n = 0; n < c.Upgrade; n++) best.Actions.Add(TurnAction.Upgrade(lines[k].Base));
                            for (int n = 0; n < c.BuyUpgraded; n++) best.Actions.Add(TurnAction.Buy(lines[k].Upgrade));
                            for (int n = 0; n < c.BuyBase; n++) best.Actions.Add(TurnAction.Buy(lines[k].Base));
                        }
                    }
                    return;
                }
                foreach (var (buyBase, buyUp) in options[i])
                {
                    var l = lines[i];
                    // Arthur: a base building needs the previous tier's building (owned or bought this turn).
                    if (buyBase && p.BuildingsInOrder && i > 0)
                    {
                        int before = i - 1;
                        while (before > 0 && MapLeavesOut(p, rules, lines[before].Tier)) before--;   // a campaign map's missing tier
                        if (!p.HasBuilding(lines[before].Tier) && !pick[before].buyBase) continue;
                    }
                    int cb = p.BuildCost(l.Tier, false), cu = p.BuildCost(l.Tier, true);
                    int cost = (buyBase ? cb : 0) + (buyUp ? cu : 0);
                    double gainB = (buyBase ? v.Building(l.Tier, false, round) - g * cb : 0)
                                 + (buyUp ? v.Building(l.Tier, true, round) - g * cu : 0);
                    pick[i] = (buyBase, buyUp);
                    Recurse(i + 1, buildingCost + cost, buildingGain + gainB);
                }
            }

            Recurse(0, 0, 0);
            if (p is PlayerState ps && ps.Corpses > 0 && rules.GraveyardRaises) best.Actions.AddRange(CorpsePlan(ps, best.Actions, round, rules, v));   // the old Graveyard
            return best;
        }

        /// <summary>One choice within a variety group (nothing, a hire, an item, an extra building with what it unlocks...).</summary>
        sealed class VarietyOption
        {
            public int Cost;
            public double Gain;
            public List<TurnAction> Actions = new List<TurnAction>();
        }

        /// <summary>
        /// Knapsack groups for the variety mechanics: each group is "nothing" plus mutually exclusive options.
        /// A Workshop or Potion Tent not yet owned is one group with every subset of what it unlocks.
        /// Only real players have offers and extras (the look-ahead's imagined next turn has none).
        /// </summary>
        static List<List<VarietyOption>> VarietyGroups(IPlanState ip, int round, GameRules rules, FactionValues v, double g, int gold)
        {
            var groups = new List<List<VarietyOption>>();
            if (!(ip is PlayerState p)) return groups;
            void AddGroup(IEnumerable<VarietyOption> options, double skipGain = 0)
            {
                var grp = new List<VarietyOption> { new VarietyOption { Gain = skipGain } };
                grp.AddRange(options.Where(o => o.Gain > 1e-9 && (rules.Map?.Forbid == null || !o.Actions.Any(a => MapForbids(p, rules, a)))));
                if (grp.Count > 1) groups.Add(grp);
            }
            // Crystal Cavern (user, 28 Dec: the AI should see the value of leaving an offer frozen): what an offer kept there is
            // worth next round at 1 gold less, discounted a little; skipping a camp or the merchant keeps its offers (replacing an
            // older frozen one), and a frozen offer left one more round gets cheaper.
            bool cavern = p.HasExtra(Extras.CrystalCavern) && rules.FrozenDiscount > 0;
            double Later(double valueNext, int priceNow) => Math.Max(0, CavernKeep * (valueNext - v.Gold.At(round + 1) * Math.Max(Math.Min(priceNow, rules.FrozenMinPrice), priceNow - rules.FrozenDiscount)));
            double KeepCamp(UnitDef[] offer, Func<UnitDef, int> price) => offer == null ? 0 : offer.Max(m => Later(v.Unit(m, round + 1), price(m)));
            double KeepItems(MerchantOffer[] offer, Func<MerchantOffer, int> price) => offer == null ? 0
                : offer.Where(o => !p.Items.Contains(o.Item)).Select(o => Later(v.ItemValue(o.Item, round + 1), price(o))).DefaultIfEmpty(0).Max();
            double oldCamp = cavern ? KeepCamp(p.FrozenCamp, m => p.CostOf(TurnAction.Hire(m))) : 0;
            double oldItems = cavern ? KeepItems(p.FrozenMerchant, o => p.CostOf(TurnAction.BuyItem(o.Item))) : 0;
            double skipCamp = cavern ? Math.Max(0, KeepCamp(p.CampOffer, m => m.Cost) - oldCamp) : 0;
            double skipItems = cavern ? Math.Max(0, KeepItems(p.MerchantOffer, o => o.Price) - oldItems) : 0;
            if (p.CampOffer != null)
                AddGroup(p.CampOffer.Select(m =>
                {
                    var a = TurnAction.Hire(m);
                    int c = p.CostOf(a);
                    return new VarietyOption { Cost = c, Gain = v.Unit(m, round) - g * c, Actions = { a } };
                }), skipCamp);
            if (p.MerchantOffer != null)
                AddGroup(p.MerchantOffer.Where(o => !p.Items.Contains(o.Item)).Select(o =>
                    new VarietyOption { Cost = o.Price, Gain = v.ItemValue(o.Item, round) - g * o.Price, Actions = { TurnAction.BuyItem(o.Item) } }), skipItems);
            // Crystal Cavern (28 Dec): the frozen camp and merchant offers, each a group of its own (one from each), at their prices now.
            if (p.FrozenCamp != null)
                AddGroup(p.FrozenCamp.Where(m => p.CampOffer == null || !p.CampOffer.Contains(m)).Select(m =>
                {
                    var a = TurnAction.Hire(m);
                    int c = p.CostOf(a);
                    return new VarietyOption { Cost = c, Gain = v.Unit(m, round) - g * c, Actions = { a } };
                }), p.CampOffer == null ? oldCamp : 0);   // left frozen one more round (unless today's camp would replace it)
            if (p.FrozenMerchant != null)
                AddGroup(p.FrozenMerchant.Where(o => !p.Items.Contains(o.Item) && (p.MerchantOffer == null || p.MerchantOffer.All(x => x.Item != o.Item))).Select(o =>
                {
                    var a = TurnAction.BuyItem(o.Item);
                    int c = p.CostOf(a);
                    return new VarietyOption { Cost = c, Gain = v.ItemValue(o.Item, round) - g * c, Actions = { a } };
                }), p.MerchantOffer == null ? oldItems : 0);

            // Mercenary Guild (28 Dec): one group when it hires out one a round (pick the best), else each offer on its own
            if (!noEconomy && rules.GuildHiresPerRound == 1)
                AddGroup(Enumerable.Range(0, PlayerState.GuildSlotCount).Where(i => p.GuildSlots[i] != null).Select(i =>
                {
                    var a = TurnAction.GuildHire(i, p.GuildSlots[i]);
                    int c = p.CostOf(a);
                    return new VarietyOption { Cost = c, Gain = v.Unit(p.GuildSlots[i], round) - g * c, Actions = { a } };
                }));
            else if (!noEconomy)
                for (int i = 0; i < PlayerState.GuildSlotCount; i++)
                {
                    var m = p.GuildSlots[i];
                    if (m == null) continue;
                    var a = TurnAction.GuildHire(i, m);
                    int c = p.CostOf(a);
                    AddGroup(new[] { new VarietyOption { Cost = c, Gain = v.Unit(m, round) - g * c, Actions = { a } } });
                }
            // Graveyard upgrades (28 Dec): one a turn, paid in corpses
            if (p.HasExtra(Extras.Graveyard))
            {
                double cv = v.CorpseValue(round);
                AddGroup(GraveyardUpgrades.All.Where(u => !p.Items.Contains(u) && u.Corpses <= p.Corpses)
                    .Select(u => new VarietyOption { Cost = 0, Gain = v.ItemValue(u, round) - cv * u.Corpses, Actions = { TurnAction.GraveUpgrade(u) } }));
            }

            // Economy buildings (26 Dec): a Bank deposit or a crystal, worth the gold that comes back later (learned multiples).
            if (!noEconomy && p.MaxDeposit > 0)
            {
                double per = v.ExtraRamp(FactionValues.DepositKey, round) * v.Gold.At(round + rules.BankDelay) - g;
                AddGroup(Enumerable.Range(1, Math.Min(p.MaxDeposit, gold)).Select(x => new VarietyOption { Cost = x, Gain = x * per, Actions = { TurnAction.Deposit(x) } }));
            }
            if (!noEconomy && p.MaxCrystal > 0)
            {
                double per = v.ExtraRamp(FactionValues.CrystalKey, round) * v.Gold.At(round + (rules.CrystalMinDelay + rules.CrystalMaxDelay) / 2) - g;
                AddGroup(new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 25, 30, 40, 50 }.Where(x => x <= Math.Min(p.MaxCrystal + (gold - p.Gold), gold))
                    .Select(x => new VarietyOption { Cost = x, Gain = x * per, Actions = { TurnAction.Invest(x) } }));
            }

            var extras = Extras.For(p.Faction.Name, rules).ToList();
            if (extras.Count == 0) return groups;
            double army = p.Army.Sum(u => v.Unit(u, round));
            double Value(ExtraDef e) => FactionValues.IsShareExtra(e.Name) ? v.ExtraRamp(e.Name, round) * army : v.ExtraRamp(e.Name, round);
            VarietyOption Option(IEnumerable<ExtraDef> es)
            {
                var o = new VarietyOption();
                foreach (var e in es)
                {
                    int c = p.ExtraCost(e.Name);   // after hero and Mine discounts (26 Dec)
                    o.Cost += c;
                    o.Gain += Value(e) - g * c;
                    o.Actions.Add(TurnAction.BuildExtra(e.Name));
                }
                return o;
            }
            bool Open(ExtraDef e) => e.Potion ? !p.HasPotion(e.Name) : e.Machine || !p.HasExtra(e.Name);   // machines: one more a turn at most
            // Anything buyable now (no requirement, or its requirement owned) is a group, together with every subset of what
            // it unlocks next (Workshop + machines, Potion Tent + potions, a Mages Guild level + the next level).
            foreach (var e in extras.Where(x => (x.Requires == null || p.HasExtra(x.Requires)) && Open(x) && !(noEconomy && x.FactionEconomy)))
            {
                var deps = extras.Where(d => d.Requires == e.Name && Open(d)).ToList();
                var subsets = new List<VarietyOption>();
                for (int mask = 0; mask < 1 << deps.Count; mask++)
                    subsets.Add(Option(new[] { e }.Concat(deps.Where((d, i) => (mask & (1 << i)) != 0))));
                AddGroup(subsets);
            }
            return groups;
        }

        /// <summary>
        /// Graveyard: spend corpses on T1-T2 units (outside the bank) where a unit is worth more than the corpses kept:
        /// an exact unbounded knapsack over the corpses, then upgrades of owned base units with what is left.
        /// </summary>
        static IEnumerable<TurnAction> CorpsePlan(PlayerState p, List<TurnAction> planned, int round, GameRules rules, FactionValues v)
        {
            if (!p.HasExtra(Extras.Graveyard) && !planned.Any(a => a.Kind == TurnActionKind.BuildExtra && a.Extra == Extras.Graveyard)) yield break;
            double cv = v.CorpseValue(round);
            bool Built(int t) => p.HasBuilding(t) || planned.Any(a => a.Kind == TurnActionKind.Build && a.Tier == t);
            bool UpBuilt(int t) => p.HasUpgradeBuilding(t) || planned.Any(a => a.Kind == TurnActionKind.BuildUpgrade && a.Tier == t);
            var opts = new List<(UnitDef u, int cost, double net)>();
            foreach (var l in p.Faction.Lines.Where(l => l.Tier <= 2))
            {
                if (Built(l.Tier)) { int c = rules.CorpsesPerGold * p.UnitPrice(l.Base); opts.Add((l.Base, c, v.Unit(l.Base, round) - cv * c)); }
                if (UpBuilt(l.Tier)) { int c = rules.CorpsesPerGold * p.UnitPrice(l.Upgrade); opts.Add((l.Upgrade, c, v.Unit(l.Upgrade, round) - cv * c)); }
            }
            opts.RemoveAll(o => o.net <= 0 || o.cost <= 0);
            int budget = p.Corpses;
            var best = new double[budget + 1];
            var take = new int[budget + 1];
            for (int c = 1; c <= budget; c++)
            {
                best[c] = best[c - 1];
                take[c] = -1;
                for (int k = 0; k < opts.Count; k++)
                    if (opts[k].cost <= c && best[c - opts[k].cost] + opts[k].net > best[c] + 1e-9) { best[c] = best[c - opts[k].cost] + opts[k].net; take[c] = k; }
            }
            int left = budget;
            for (int c = budget; c > 0;)
            {
                if (take[c] < 0) { c--; continue; }
                var o = opts[take[c]];
                yield return TurnAction.CorpseBuy(o.u);
                c -= o.cost;
                left -= o.cost;
            }
            // Upgrades with what is left (owned base units, cheapest first).
            foreach (var l in p.Faction.Lines.Where(l => l.Tier <= 2 && UpBuilt(l.Tier)))
            {
                int c = rules.CorpsesPerGold * Math.Max(0, p.UnitPrice(l.Upgrade) - p.UnitPrice(l.Base));
                double net = v.Unit(l.Upgrade, round) - v.Unit(l.Base, round) - cv * c;
                for (int n = p.Count(l.Base); n > 0 && c > 0 && c <= left && net > 0; n--) { yield return TurnAction.CorpseUpgrade(l.Base); left -= c; }
            }
        }

        /// <summary>Value of faction building k: its value share x the value of the owned units it strengthens.</summary>
        public static double FactionBuildingValue(IPlanState p, int k, int round, FactionValues v)
        {
            double share = v.FactionBuilding(k, round);
            if (share == 0) return 0;
            double affected = 0;
            foreach (var u in p.Faction.Units)
                if (FactionBuildings.Affects(p.Faction, k, u)) affected += p.Count(u) * v.Unit(u, round);
            return share * affected;
        }

        /// <summary>
        /// Exact best unit purchases/upgrades for a fixed set of buildings, plus the variety groups:
        /// a multiple-choice knapsack over gold (one option per tier and per group).
        /// </summary>
        /// <summary>
        /// The knapsack's arrays, reused (30 Dec, faster sims: they were new at every leaf of the building search). One set per
        /// thread; BestUnits never runs inside itself. Only cells written in the same call are read back.
        /// </summary>
        sealed class KnapsackScratch
        {
            public double[] A = new double[0], B = new double[0];
            public int[][] From = new int[0][], Chosen = new int[0][];

            public void Ensure(int groups, int size)
            {
                if (A.Length < size)
                {
                    int cap = Math.Max(size, 2 * A.Length);
                    A = new double[cap]; B = new double[cap];
                    for (int i = 0; i < From.Length; i++) { From[i] = new int[cap]; Chosen[i] = new int[cap]; }
                }
                if (From.Length < groups)
                {
                    int old = From.Length;
                    Array.Resize(ref From, groups);
                    Array.Resize(ref Chosen, groups);
                    for (int i = old; i < groups; i++) { From[i] = new int[A.Length]; Chosen[i] = new int[A.Length]; }
                }
            }
        }
        [ThreadStatic] static KnapsackScratch knapsack;

        /// <param name="tierCache">Each tier's options per building pick, worked out once for <paramref name="fullBudget"/>
        /// (the plan's whole gold): options costing more than this leaf's budget are never taken, and the rest are exactly
        /// the options for this budget, in the same order. Not cached when a unit is free (then the counts depend on the budget).</param>
        static (double gain, int spent, TierChoice[] choices, VarietyOption[] extras) BestUnits(IPlanState p, List<UnitLine> lines,
            (bool buyBase, bool buyUp)[] pick, int budget, int round, GameRules rules, FactionValues v, double g, List<List<VarietyOption>> groups,
            List<TierChoice>[,] tierCache = null, int fullBudget = 0)
        {
            int n = lines.Count, m = groups?.Count ?? 0;
            var scratch = knapsack ?? (knapsack = new KnapsackScratch());
            scratch.Ensure(n + m, budget + 1);
            var dp = scratch.A;
            var next = scratch.B;
            dp[0] = 0;
            for (int c = 1; c <= budget; c++) dp[c] = double.NegativeInfinity;
            var from = scratch.From;            // previous total cost for each reachable cost after group i
            var chosen = scratch.Chosen;        // option index taken in group i
            var tierOpts = new List<TierChoice>[n];

            for (int i = 0; i < n + m; i++)
            {
                int count;
                if (i < n)
                {
                    int slot = (pick[i].buyBase ? 1 : 0) + (pick[i].buyUp ? 2 : 0);
                    bool cacheable = tierCache != null && fullBudget >= budget && p.UnitPrice(lines[i].Base) > 0 && p.UnitPrice(lines[i].Upgrade) > 0;
                    var opts = cacheable ? tierCache[i, slot] : null;
                    if (opts == null)
                    {
                        opts = TierOptions(p, lines[i], pick[i], cacheable ? fullBudget : budget, round, rules, v, g);
                        if (cacheable) tierCache[i, slot] = opts;
                    }
                    tierOpts[i] = opts;
                    count = opts.Count;
                }
                else count = groups[i - n].Count;
                for (int c = 0; c <= budget; c++) next[c] = double.NegativeInfinity;
                var fromI = from[i];
                var chosenI = chosen[i];
                for (int c = 0; c <= budget; c++)
                {
                    if (double.IsNegativeInfinity(dp[c])) continue;
                    for (int k = 0; k < count; k++)
                    {
                        int oc = i < n ? tierOpts[i][k].Cost : groups[i - n][k].Cost;
                        double og = i < n ? tierOpts[i][k].Gain : groups[i - n][k].Gain;
                        int nc = c + oc;
                        if (nc > budget) continue;
                        double val = dp[c] + og;
                        if (val > next[nc] + 1e-9)
                        {
                            next[nc] = val;
                            fromI[nc] = c;
                            chosenI[nc] = k;
                        }
                    }
                }
                var swap = dp; dp = next; next = swap;
            }

            // Best total; on a tie keep the cheaper plan (saves gold).
            int bestC = 0;
            for (int c = 1; c <= budget; c++)
                if (dp[c] > dp[bestC] + 1e-9) bestC = c;

            var result = new TierChoice[n];
            var extras = new VarietyOption[m];
            int cur = bestC;
            for (int i = n + m - 1; i >= 0; i--)
            {
                int k = chosen[i][cur];
                if (i < n) result[i] = tierOpts[i][k];
                else extras[i - n] = groups[i - n][k];
                cur = from[i][cur];
            }
            return (dp[bestC], bestC, result, extras);
        }

        /// <summary>A campaign map forbids this action (2 Jan). Always false outside campaign maps (GameRules.Map is null).</summary>
        static bool MapForbids(IPlanState p, GameRules rules, TurnAction a) =>
            rules.Map?.Forbid != null && p is PlayerState ps && rules.Map.Forbid(ps, a) != null;

        /// <summary>A campaign map leaves this tier out of the building order (Humans 1: Arthur skips T3).</summary>
        static bool MapLeavesOut(IPlanState p, GameRules rules, int tier) =>
            rules.Map?.TierLeftOut != null && p is PlayerState ps && rules.Map.TierLeftOut(ps, tier);

        /// <summary>All worthwhile (buy base, buy upgraded, upgrade owned) combinations for one tier, best gain per cost.</summary>
        static List<TierChoice> TierOptions(IPlanState p, UnitLine line, (bool buyBase, bool buyUp) pick, int budget,
            int round, GameRules rules, FactionValues v, double g)
        {
            bool hasBase = p.HasBuilding(line.Tier) || pick.buyBase;
            bool hasUp = p.HasUpgradeBuilding(line.Tier) || pick.buyUp;
            int pool = p.Pool(line.Tier) + (pick.buyBase ? rules.NewBuildingPool : 0);
            int owned = p.Count(line.Base);
            int cb = p.UnitPrice(line.Base), cu = p.UnitPrice(line.Upgrade), cd = Math.Max(0, cu - cb);
            double vb = v.Unit(line.Base, round), vu = v.Unit(line.Upgrade, round);
            double netB = vb - g * cb, netU = vu - g * cu, netUpg = (vu - vb) - g * cd;

            // Never take something that loses value on its own: dropping it frees gold and raises the total.
            int maxB = hasBase && netB > 0 ? Math.Min(pool, budget / Math.Max(1, cb)) : 0;
            int maxU = hasUp && netU > 0 ? Math.Min(pool, budget / Math.Max(1, cu)) : 0;
            int maxK = hasUp && netUpg > 0 && cd > 0 ? Math.Min(owned, budget / cd) : 0;
            if (rules.Map?.Forbid != null)   // a campaign map's bans (2 Jan): never plan a buy it forbids
            {
                if (MapForbids(p, rules, TurnAction.Buy(line.Base))) maxB = 0;
                if (MapForbids(p, rules, TurnAction.Buy(line.Upgrade))) maxU = 0;
                if (MapForbids(p, rules, TurnAction.Upgrade(line.Base))) maxK = 0;
            }

            var bestAtCost = new Dictionary<int, TierChoice>();
            for (int b = 0; b <= maxB; b++)
                for (int u = 0; u <= Math.Min(maxU, pool - b); u++)
                {
                    int costBU = b * cb + u * cu;
                    if (costBU > budget) break;
                    for (int k = 0; k <= maxK; k++)
                    {
                        int cost = costBU + k * cd;
                        if (cost > budget) break;
                        double gain = b * netB + u * netU + k * netUpg;
                        if (!bestAtCost.TryGetValue(cost, out var cur) || gain > cur.Gain + 1e-9)
                            bestAtCost[cost] = new TierChoice { BuyBase = b, BuyUpgraded = u, Upgrade = k, Cost = cost, Gain = gain };
                    }
                }
            return bestAtCost.Values.ToList();
        }
    }
}
