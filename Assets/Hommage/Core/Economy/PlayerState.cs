using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    /// <summary>What the value AI's planner needs to know about a player (real state or an imagined next turn).</summary>
    public interface IPlanState
    {
        FactionDef Faction { get; }
        int Gold { get; }
        bool HasBuilding(int tier);
        bool HasUpgradeBuilding(int tier);
        int Pool(int tier);
        int Count(UnitDef unit);
        bool HasFactionBuilding(int k);
        /// <summary>Cost of a tier's building (after hero and item discounts).</summary>
        int BuildCost(int tier, bool upgrade);
        int FactionBuildingCost(int k);
        /// <summary>Price of a unit for this player (after hero discounts).</summary>
        int UnitPrice(UnitDef unit);
        /// <summary>Arthur: base buildings in tier order.</summary>
        bool BuildingsInOrder { get; }
        /// <summary>Smaug: this tier's upgrade building can't be bought.</summary>
        bool UpgradeBuildingBlocked(int tier);
    }

    /// <summary>One item offer and what was taken (for statistics).</summary>
    public sealed class ItemPick
    {
        public int Round, Tier;
        public ItemDef[] Offered;
        public ItemDef Picked;
    }

    public sealed class PlayerState : IPlanState
    {
        public int Index { get; }
        public FactionDef Faction { get; }
        public int Gold { get; internal set; }
        public int Points { get; internal set; }

        /// <summary>Owned unit cards. Every one fights in every fight.</summary>
        public IReadOnlyList<UnitDef> Army => army;

        readonly List<UnitDef> army = new List<UnitDef>();
        readonly bool[] building;
        readonly bool[] upgradeBuilding;
        readonly int[] builtRound;
        readonly int[] upgradeBuiltRound;
        readonly int[] pool;
        readonly bool[] factionBuilding = new bool[FactionBuildings.Count + 1];
        readonly int[] factionBuiltRound = new int[FactionBuildings.Count + 1];
        /// <summary>Round each bank's growth timer counts from (built round, round 1 for early-growth heroes, shifted by ticks).</summary>
        readonly int[] growthStart;
        readonly bool[] earlyGrowth;
        readonly bool[] watchPending;
        readonly HashSet<int> waystoneTicked = new HashSet<int>();
        readonly List<ItemDef> items = new List<ItemDef>();
        readonly Dictionary<UnitDef, UnitDef> fightDefs = new Dictionary<UnitDef, UnitDef>();
        readonly GameRules rules;

        public HeroDef Hero { get; private set; }
        public IReadOnlyList<ItemDef> Items => items;
        /// <summary>Every item offer this game (round, the two offered, the one taken).</summary>
        public List<ItemPick> ItemHistory { get; } = new List<ItemPick>();
        /// <summary>The current item offer waiting for a choice (null if none).</summary>
        public ItemDef[] PendingOffer { get; internal set; }
        /// <summary>Smaug: Dragons bought after the first, each +1 attack / +2 health on the one Dragon.</summary>
        public int SingleUnitBuffs { get; private set; }
        public int IncomeBonus => items.Sum(i => i.IncomeBonus);
        public GameRules Rules => rules;

        internal PlayerState(int index, FactionDef faction, GameRules rules)
        {
            Index = index;
            Faction = faction ?? throw new ArgumentNullException(nameof(faction));
            this.rules = rules;
            int size = faction.Lines.Max(l => l.Tier) + 1;
            building = new bool[size];
            upgradeBuilding = new bool[size];
            builtRound = new int[size];
            upgradeBuiltRound = new int[size];
            pool = new int[size];
            growthStart = new int[size];
            earlyGrowth = new bool[size];
            watchPending = new bool[size];

            Gold = rules.StartingGold;
            int t1 = faction.Lines[0].Tier;
            building[t1] = true;
            builtRound[t1] = 1;
            growthStart[t1] = 1;
            pool[t1] = rules.Tier1StartingPool;
        }

        /// <summary>A deep copy for look-ahead simulation (Hard AI).</summary>
        internal PlayerState Clone(GameRules withRules)
        {
            var c = new PlayerState(Index, Faction, withRules) { Gold = Gold, Points = Points, Hero = Hero, PendingOffer = PendingOffer, SingleUnitBuffs = SingleUnitBuffs };
            c.army.AddRange(army);
            Array.Copy(building, c.building, building.Length);
            Array.Copy(upgradeBuilding, c.upgradeBuilding, upgradeBuilding.Length);
            Array.Copy(builtRound, c.builtRound, builtRound.Length);
            Array.Copy(upgradeBuiltRound, c.upgradeBuiltRound, upgradeBuiltRound.Length);
            Array.Copy(pool, c.pool, pool.Length);
            Array.Copy(factionBuilding, c.factionBuilding, factionBuilding.Length);
            Array.Copy(factionBuiltRound, c.factionBuiltRound, factionBuiltRound.Length);
            Array.Copy(growthStart, c.growthStart, growthStart.Length);
            Array.Copy(earlyGrowth, c.earlyGrowth, earlyGrowth.Length);
            Array.Copy(watchPending, c.watchPending, watchPending.Length);
            foreach (var t in waystoneTicked) c.waystoneTicked.Add(t);
            c.items.AddRange(items);
            c.ItemHistory.AddRange(ItemHistory);
            return c;
        }

        // ---------- heroes and items ----------

        internal void SetHero(HeroDef hero)
        {
            Hero = hero;
            if (hero == null) return;
            Gold = Math.Max(0, Gold + hero.GoldDelta);   // Arthur +x, Gwendalyn -x (tunable)
            foreach (var name in hero.StartUnits)
            {
                var u = Faction.Units.FirstOrDefault(x => x.Name == name);
                if (u != null) army.Add(u);
            }
            foreach (var name in hero.EarlyGrowthUnits)
            {
                var u = Faction.Units.FirstOrDefault(x => x.Name == name);
                if (u == null || !InRange(u.Tier)) continue;
                earlyGrowth[u.Tier] = true;
                if (!building[u.Tier]) growthStart[u.Tier] = 1;
            }
            fightDefs.Clear();
        }

        internal void AddItem(ItemDef item, int round)
        {
            items.Add(item);
            Gold += item.GoldNow;
            foreach (var kv in item.PoolNow) AddPool(kv.Key, kv.Value);
            if (item.MysticWatch)
                foreach (var t in Tiers)
                {
                    if (!Growing(t)) continue;
                    ShiftPoolTimer(t, 1, round);
                    if (upgradeBuilding[t]) ShiftPoolTimer(t, 1, round);
                    else watchPending[t] = true;
                }
            fightDefs.Clear();
        }

        bool Growing(int tier) => InRange(tier) && (building[tier] || earlyGrowth[tier]);

        /// <summary>Rounds per +1 unit in this tier's bank: tier + 1, or less with items.</summary>
        public int Cycle(int tier)
        {
            int c = tier + 1;
            foreach (var i in items) if (i.Cycle.TryGetValue(tier, out int v)) c = Math.Min(c, v);
            return c;
        }

        /// <summary>Round this tier's bank timer counts from (0 if it isn't growing yet).</summary>
        public int GrowthStart(int tier) => Growing(tier) ? growthStart[tier] : 0;
        public bool HasItem(Func<ItemDef, bool> what) => items.Any(what);

        /// <summary>The card as it fights for this player (hero and item effects applied).</summary>
        public UnitDef FightDef(UnitDef d)
        {
            if (fightDefs.TryGetValue(d, out var f)) return f;
            var mods = (Hero?.UnitMods ?? new List<UnitMod>()).Concat(items.SelectMany(i => i.UnitMods)).Where(m => m.Applies(d)).ToList();
            if (Hero?.GraftUnit == d.Original.Name)   // The Grafter
                foreach (var kv in Hero.GraftKeywords)
                    if (HasUpgradeBuilding(kv.Key)) mods.Add(new UnitMod { Unit = d.Name, Add = new[] { kv.Value } });
            int atk = mods.Sum(m => m.Attack), hp = mods.Sum(m => m.Health);
            if (Hero?.SingleUnit == d.Name) { atk += Hero.SingleUnitAttack * SingleUnitBuffs; hp += Hero.SingleUnitHealth * SingleUnitBuffs; }
            f = mods.Count == 0 && atk == 0 && hp == 0 ? d : d.Derive(atk, hp, mods.SelectMany(m => m.Add), mods.SelectMany(m => m.Remove));
            fightDefs[d] = f;
            return f;
        }

        public List<UnitDef> FightArmy() => army.Select(FightDef).ToList();

        public bool BuildingsInOrder => Hero?.BuildingsInOrder ?? false;
        public bool UpgradeBuildingBlocked(int tier) =>
            Hero?.SingleUnit != null && Faction.LineForTier(tier)?.Base.Name == Hero.SingleUnit;

        public int UnitPrice(UnitDef unit)
        {
            var u = unit.Original ?? unit;
            return Math.Max(1, u.Cost + (Hero != null && Hero.UnitCostDelta.TryGetValue(u.Name, out int d) ? d : 0));
        }

        public int BuildCost(int tier, bool upgrade)
        {
            var line = Line(tier);
            int cost = upgrade ? line.UpgradeBuildingCost : line.BuildingCost;
            if (Hero != null && Hero.BuildingCostDelta.TryGetValue((upgrade ? line.Upgrade : line.Base).Name, out int bd)) cost += bd;   // The Grafter
            if (!upgrade && rules.TierSkipPenalty > 0)   // brief 2a: +x per unbuilt lower-tier base building
                cost += rules.TierSkipPenalty * Tiers.Count(t => t < tier && t != Faction.Lines[0].Tier && !building[t]);
            if (!upgrade && Hero?.SingleUnit == line.Base.Name) cost += Hero.SingleUnitBuildingExtra;   // Smaug
            if (Hero != null && Hero.SurchargeTier == tier) cost += upgrade ? Hero.SurchargeUpgrade : Hero.SurchargeBase;   // Dracula
            if (upgrade)
            {
                if (Hero?.UpgradeDiscount ?? false) cost -= Hero.UpgradeDiscountPerBuilding * Tiers.Count(t => t < tier && upgradeBuilding[t]);
                if (HasItem(i => i.Compass)) cost -= Enumerable.Range(1, FactionBuildings.Count).Count(k => factionBuilding[k]);
            }
            return Math.Max(1, cost);
        }

        public int FactionBuildingCost(int k)
        {
            int cost = FactionBuildings.Cost(rules, Faction, k);
            if (HasItem(i => i.Compass)) cost -= k == 1 ? 3 : k == 2 ? 4 : 5;
            if (Hero?.UpgradeDiscount ?? false) cost -= Tiers.Count(t => upgradeBuilding[t]);   // Bob: pairing and unique buildings
            if (Hero != null && Hero.FactionBuildingCostDelta.TryGetValue(k, out int fd)) cost += fd;   // Witch King
            return Math.Max(1, cost);
        }

        public IEnumerable<int> Tiers => Faction.Lines.Select(l => l.Tier);
        public UnitLine Line(int tier) => Faction.LineForTier(tier) ?? throw new ArgumentOutOfRangeException(nameof(tier));
        public bool HasBuilding(int tier) => InRange(tier) && building[tier];
        public bool HasUpgradeBuilding(int tier) => InRange(tier) && upgradeBuilding[tier];
        /// <summary>Round the building was built (the Tier 1 building counts as round 1); 0 if not built.</summary>
        public int BuiltRound(int tier) => InRange(tier) ? builtRound[tier] : 0;
        public int UpgradeBuiltRound(int tier) => InRange(tier) ? upgradeBuiltRound[tier] : 0;
        /// <summary>Units left to buy in this tier's line (shared by base and upgrade).</summary>
        public int Pool(int tier) => InRange(tier) ? pool[tier] : 0;
        public int Count(UnitDef unit) => army.Count(u => u == unit);
        public bool HasFactionBuilding(int k) => k >= 1 && k <= FactionBuildings.Count && factionBuilding[k];
        public int FactionBuiltRound(int k) => k >= 1 && k <= FactionBuildings.Count ? factionBuiltRound[k] : 0;
        public int ArmyValue => army.Sum(u => u.Cost);

        bool InRange(int tier) => tier >= 0 && tier < building.Length;

        /// <summary>Start of round: +1 pool for each building whose (Tier+1)-round cycle comes up.</summary>
        internal void GrowPools(int round)
        {
            waystoneTicked.Clear();
            foreach (var tier in Tiers)
            {
                if (!Growing(tier)) continue;
                int since = round - growthStart[tier];
                if (since > 0 && since % Cycle(tier) == 0) pool[tier]++;
            }
        }

        // ---------- modifiers (M6) ----------

        internal void AddPool(int tier, int delta) { if (InRange(tier)) pool[tier] = Math.Max(0, pool[tier] + delta); }
        internal void RemoveUnit(UnitDef u) { army.Remove(u); }

        /// <summary>Moves a built tier's pool timer <paramref name="rounds"/> earlier; ticks that become due by now happen now.</summary>
        internal void ShiftPoolTimer(int tier, int rounds, int currentRound)
        {
            if (!Growing(tier) || rounds <= 0) return;
            int cycle = Cycle(tier), oldStart = growthStart[tier], newStart = oldStart - rounds;
            for (int k = 1; newStart + k * cycle <= currentRound; k++)
                if (oldStart + k * cycle > currentRound) pool[tier]++;
            growthStart[tier] = newStart;
        }

        // ---------- legal actions ----------

        public IEnumerable<TurnAction> LegalActions()
        {
            for (int k = 1; k <= FactionBuildings.Count; k++)
                if (CanApply(TurnAction.BuildFaction(k), out _)) yield return TurnAction.BuildFaction(k);
            foreach (var line in Faction.Lines)
            {
                int t = line.Tier;
                if (CanApply(TurnAction.Build(t), out _)) yield return TurnAction.Build(t);
                if (CanApply(TurnAction.BuildUpgrade(t), out _)) yield return TurnAction.BuildUpgrade(t);
                if (CanApply(TurnAction.Buy(line.Base), out _)) yield return TurnAction.Buy(line.Base);
                if (CanApply(TurnAction.Buy(line.Upgrade), out _)) yield return TurnAction.Buy(line.Upgrade);
                if (CanApply(TurnAction.Upgrade(line.Base), out _)) yield return TurnAction.Upgrade(line.Base);
            }
        }

        /// <summary>Gold this action costs (whether or not it is currently legal).</summary>
        public int CostOf(TurnAction a)
        {
            if (a.Kind == TurnActionKind.BuildFaction) return FactionBuildingCost(a.Tier);
            var line = Line(a.Tier);
            switch (a.Kind)
            {
                case TurnActionKind.Build: return BuildCost(a.Tier, false);
                case TurnActionKind.BuildUpgrade: return BuildCost(a.Tier, true);
                case TurnActionKind.Buy: return UnitPrice(a.Unit);
                default: return Math.Max(0, UnitPrice(line.Upgrade) - UnitPrice(line.Base));
            }
        }

        public bool CanApply(TurnAction a, out string reason) => CanApply(a, out reason, false);

        /// <summary>True if only gold stands in the way (or nothing does): the UI shows a lock only for the other constraints.</summary>
        public bool AllowedIgnoringGold(TurnAction a, out string reason) => CanApply(a, out reason, true);

        public bool CanApply(TurnAction a, out string reason, bool ignoreGold)
        {
            reason = null;
            if (a.Kind == TurnActionKind.BuildFaction)
            {
                if (!rules.UseFactionBuildings) { reason = "faction buildings are not in this game"; return false; }
                if (a.Tier < 1 || a.Tier > FactionBuildings.Count) { reason = $"no faction building {a.Tier}"; return false; }
                if (factionBuilding[a.Tier]) { reason = $"{FactionBuildings.Name(Faction, a.Tier)} already built"; return false; }
                int fc = CostOf(a);
                if (!ignoreGold && fc > Gold) { reason = $"{FactionBuildings.Name(Faction, a.Tier)} costs {fc}, only {Gold} gold"; return false; }
                return true;
            }
            var line = Faction.LineForTier(a.Tier);
            if (line == null) { reason = $"{Faction.Name} has no tier {a.Tier}"; return false; }
            if (a.Unit != null && a.Unit.Line != line) { reason = $"{a.Unit.Name} is not a {Faction.Name} T{a.Tier} unit"; return false; }

            switch (a.Kind)
            {
                case TurnActionKind.Build:
                    if (building[a.Tier]) { reason = $"T{a.Tier} building already built"; return false; }
                    if (BuildingsInOrder)
                    {
                        int i = Faction.Lines.ToList().IndexOf(line);
                        if (i > 0 && !building[Faction.Lines[i - 1].Tier]) { reason = $"{Hero.Name}: build T{Faction.Lines[i - 1].Tier} first"; return false; }
                    }
                    break;
                case TurnActionKind.BuildUpgrade:
                    if (UpgradeBuildingBlocked(a.Tier)) { reason = $"{Hero.Name}: no {line.Upgrade.Name} building"; return false; }
                    if (!building[a.Tier]) { reason = $"T{a.Tier}.5 needs the T{a.Tier} building first"; return false; }
                    if (upgradeBuilding[a.Tier]) { reason = $"T{a.Tier}.5 building already built"; return false; }
                    break;
                case TurnActionKind.Buy:
                    if (a.Unit.IsUpgrade ? !upgradeBuilding[a.Tier] : !building[a.Tier])
                    { reason = $"{a.Unit.Name} needs its building"; return false; }
                    if (pool[a.Tier] <= 0) { reason = $"T{a.Tier} pool is empty"; return false; }
                    break;
                case TurnActionKind.Upgrade:
                    if (a.Unit.IsUpgrade) { reason = $"{a.Unit.Name} is already upgraded"; return false; }
                    if (!upgradeBuilding[a.Tier]) { reason = $"needs the T{a.Tier}.5 building"; return false; }
                    if (!army.Contains(a.Unit)) { reason = $"no {a.Unit.Name} to upgrade"; return false; }
                    break;
            }

            int cost = CostOf(a);
            if (!ignoreGold && cost > Gold) { reason = $"{a} costs {cost}, only {Gold} gold"; return false; }
            return true;
        }

        internal void Apply(TurnAction a, int round)
        {
            if (!CanApply(a, out string reason)) throw new InvalidOperationException($"Illegal action '{a}': {reason}");
            Gold -= CostOf(a);
            switch (a.Kind)
            {
                case TurnActionKind.Build:
                    building[a.Tier] = true;
                    builtRound[a.Tier] = round;
                    if (!earlyGrowth[a.Tier]) growthStart[a.Tier] = round;
                    pool[a.Tier] += a.Tier == Faction.Lines[0].Tier ? rules.Tier1StartingPool : rules.NewBuildingPool;
                    break;
                case TurnActionKind.BuildUpgrade:
                    upgradeBuilding[a.Tier] = true;
                    upgradeBuiltRound[a.Tier] = round;
                    fightDefs.Clear();   // The Grafter
                    if (Hero?.UpgradeBuildingAddsUnit ?? false) pool[a.Tier]++;
                    if (Hero != null && Hero.MusterTiers.Contains(a.Tier))   // Edric: one base unit of this tier upgraded free
                    {
                        int i = army.IndexOf(Line(a.Tier).Base);
                        if (i >= 0) army[i] = Line(a.Tier).Upgrade;
                    }
                    if (watchPending[a.Tier]) { watchPending[a.Tier] = false; ShiftPoolTimer(a.Tier, 1, round); }
                    break;
                case TurnActionKind.Buy:
                    pool[a.Tier]--;
                    if (Hero != null && Hero.WaystoneTiers.Contains(a.Tier) && waystoneTicked.Add(a.Tier)) ShiftPoolTimer(a.Tier, 1, round);   // Thalia
                    if (Hero?.SingleUnit == a.Unit.Name && army.Contains(a.Unit)) { SingleUnitBuffs++; fightDefs.Clear(); }   // Smaug
                    else army.Add(a.Unit);
                    break;
                case TurnActionKind.Upgrade:
                    army[army.IndexOf(a.Unit)] = a.Unit.Line.Upgrade;
                    break;
                case TurnActionKind.BuildFaction:
                    factionBuilding[a.Tier] = true;
                    factionBuiltRound[a.Tier] = round;
                    break;
            }
        }

        public string Summary()
        {
            var b = string.Join(" ", Tiers.Where(t => building[t]).Select(t => upgradeBuilding[t] ? $"T{t}+" : $"T{t}")
                .Concat(Enumerable.Range(1, FactionBuildings.Count).Where(k => factionBuilding[k]).Select(k => FactionBuildings.Name(Faction, k))));
            var units = string.Join(", ", army.GroupBy(u => u.Name).Select(g => g.Count() > 1 ? $"{g.Count()}x {g.Key}" : g.Key));
            return $"{Gold}g, buildings [{b}], army [{units}]";
        }
    }
}
