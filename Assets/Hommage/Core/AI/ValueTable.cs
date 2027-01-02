using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.AI
{
    /// <summary>
    /// A value that changes linearly with the round: <see cref="Start"/> up to round <see cref="From"/>,
    /// then a straight line to <see cref="End"/> at round <see cref="To"/>, then flat.
    /// Written in ai-values.json as [start, end, fromRound, toRound].
    /// </summary>
    public struct Ramp
    {
        public double Start, End;
        public int From, To;

        public Ramp(double start, double end, int from, int to)
        {
            Start = start;
            End = end;
            From = from;
            To = Math.Max(to, from);
        }

        public static Ramp Flat(double v) => new Ramp(v, v, 1, 1);

        public double At(int round)
        {
            if (To <= From) return round < From ? Start : End;   // a step (or a flat value when Start == End)
            if (round <= From) return Start;
            if (round >= To) return End;
            return Start + (End - Start) * (round - From) / (To - From);
        }

        public override string ToString() =>
            string.Format(CultureInfo.InvariantCulture, "[{0:0.###}, {1:0.###}, {2}, {3}]", Start, End, From, To);
    }

    /// <summary>One faction's values for the value-based AI.</summary>
    public sealed class FactionValues
    {
        public string Faction;
        /// <summary>Value of one unspent gold at the end of the turn.</summary>
        public Ramp Gold;
        /// <summary>Unit name -> value of owning one.</summary>
        public Dictionary<string, Ramp> Units = new Dictionary<string, Ramp>(StringComparer.OrdinalIgnoreCase);
        /// <summary>"T2", "T2.5" ... -> value of owning that building.</summary>
        public Dictionary<string, Ramp> Buildings = new Dictionary<string, Ramp>(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// Exploration: at the start of each game every unit/building value is multiplied by exp(Explore x N(0,1)),
        /// so the AI tries different strategies. The tuner can shrink it once a strong plan is found.
        /// </summary>
        public double Explore = 0.15;
        /// <summary>
        /// Counters: my unit -> (enemy feature -> weight). A unit's value is multiplied by 1 + sum(share of the enemy's last
        /// army with that feature x weight). Features: Armor, Flying, Ranged, Mounted, Spear, Cleave, Heavy, Tough (health 5+).
        /// </summary>
        public Dictionary<string, Dictionary<string, double>> Counters = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);

        public static readonly string[] Features = { "Armor", "Flying", "Ranged", "Mounted", "Spear", "Cleave", "Heavy", "Tough" };

        /// <summary>
        /// Context modifiers: "hero:Name", "item:Name", "enemyhero:Name", "enemyitem:Name" -> (unit / building / "gold" -> multiplier).
        /// Applied when that hero or item is in play (own or the opponent's).
        /// </summary>
        public Dictionary<string, Dictionary<string, double>> Context = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Floor and ceiling on the combined multiplier of all adjustments (tilt, counters, context): stops runaway values.</summary>
        public const double MinMultiplier = 0.33, MaxMultiplier = 3.0;

        /// <summary>Item name -> preference (learned). Between two offered items the chance of the first is
        /// logistic(prefA - prefB), clamped to 25%-75%.</summary>
        public Dictionary<string, double> ItemPrefs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public double ItemPref(string item) => ItemPrefs.TryGetValue(item, out var v) ? v : 0;

        public static bool Has(UnitDef u, string feature)
        {
            switch (feature)
            {
                case "Armor": return u.Armor > 0;
                case "Flying": return u.Flying;
                case "Ranged": return u.Ranged || u.HalfRanged;
                case "Mounted": return u.Mounted;
                case "Spear": return u.Spear;
                case "Cleave": return u.Cleave;
                case "Heavy": return u.Heavy > 0;
                case "Tough": return u.Health >= 5;
                default: return false;
            }
        }

        /// <summary>This game's values: random strategy tilt (per game) and counters against what the enemy fielded.</summary>
        public FactionValues Adjusted(IReadOnlyList<UnitDef> enemyArmy, Dictionary<string, double> tilt, IEnumerable<string> contexts = null)
        {
            var c = TurnCopy();
            var share = new Dictionary<string, double>();
            if (enemyArmy != null && enemyArmy.Count > 0)
                foreach (var f in Features) share[f] = enemyArmy.Count(u => Has(u, f)) / (double)enemyArmy.Count;
            var active = (contexts ?? Enumerable.Empty<string>()).Select(k => Context.TryGetValue(k, out var d) ? d : null).Where(d => d != null).ToList();
            double ContextFactor(string key)
            {
                double m = 1;
                foreach (var d in active) if (d.TryGetValue(key, out var v)) m *= v;
                return m;
            }
            double Clamp(double m) => Math.Max(MinMultiplier, Math.Min(MaxMultiplier, m));
            foreach (var kv0 in Units)   // the copy changes, this one is only read (30 Dec: no key lists)
            {
                string key = kv0.Key;
                double m = tilt != null && tilt.TryGetValue(key, out var t) ? t : 1;
                if (share.Count > 0 && Counters.TryGetValue(key, out var w))
                {
                    double sum = 0;
                    foreach (var kv in w) sum += share.TryGetValue(kv.Key, out var s) ? s * kv.Value : 0;
                    m *= Math.Max(0, 1 + sum);
                }
                m = Clamp(m * ContextFactor(key));
                var r = kv0.Value;
                c.Units[key] = new Ramp(r.Start * m, r.End * m, r.From, r.To);
            }
            foreach (var kv0 in Buildings)
            {
                string key = kv0.Key;
                double m = Clamp((tilt != null && tilt.TryGetValue(key, out var t) ? t : 1) * ContextFactor(key));
                if (Math.Abs(m - 1) < 1e-9) continue;
                var r = kv0.Value;
                c.Buildings[key] = new Ramp(r.Start * m, r.End * m, r.From, r.To);
            }
            double gm = Clamp(ContextFactor("gold"));
            if (Math.Abs(gm - 1) > 1e-9) c.Gold = new Ramp(Gold.Start * gm, Gold.End * gm, Gold.From, Gold.To);
            return c;
        }

        /// <summary>Starting context modifiers for a faction's heroes and the items (the tuner refines them).</summary>
        public static Dictionary<string, Dictionary<string, double>> DefaultContext(FactionDef f)
        {
            var ctx = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, double> D(string key) { if (!ctx.TryGetValue(key, out var d)) ctx[key] = d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); return d; }
            IEnumerable<string> TierUnits(int tier) => f.Lines.Where(l => l.Tier == tier).SelectMany(l => new[] { l.Base.Name, l.Upgrade.Name });
            foreach (var h in Heroes.For(f.Name))
            {
                var d = D("hero:" + h.Name);
                foreach (var name in h.EarlyGrowthUnits)
                {
                    var u = f.Units.FirstOrDefault(x => x.Name == name);
                    if (u != null) foreach (var n in TierUnits(u.Tier)) d[n] = 1.2;
                }
                foreach (var m in h.UnitMods) d[m.Unit] = m.Remove.Length > 0 ? 0.9 : 1.3;
                if (h.SingleUnit != null)
                {
                    var line = f.Lines.FirstOrDefault(l => l.Base.Name == h.SingleUnit);
                    if (line != null) { d[line.Upgrade.Name] = MinMultiplier; d[Key(line.Tier, true)] = MinMultiplier; d[line.Base.Name] = 1.4; }
                }
                if (h.UpgradeBuildingAddsUnit || h.UpgradeDiscount)
                    foreach (var l in f.Lines) d[Key(l.Tier, true)] = 1.2;
                if (h.UpgradeDiscount) d[FactionBuildings.Key(3)] = 1.15;
            }
            foreach (var item in Items.All)
            {
                if (item.ExcludedFaction == f.Name) continue;
                var d = D("item:" + item.Name);
                foreach (var m in item.UnitMods) foreach (var n in TierUnits(m.Tier)) d[n] = Math.Min(1.5, (d.TryGetValue(n, out var old) ? old : 1) * 1.2);
                foreach (var kv in item.Cycle) foreach (var n in TierUnits(kv.Key)) d[n] = 1.1;
                if (item.Compass) for (int k = 1; k <= FactionBuildings.Count; k++) d[FactionBuildings.Key(k)] = 1.3;
                if (d.Count == 0) ctx.Remove("item:" + item.Name);
            }
            return ctx;
        }

        public double Unit(UnitDef u, int round) => Units.TryGetValue(u.Name, out var r) ? r.At(round) : u.Cost;
        public double Building(int tier, bool upgrade, int round) => Buildings.TryGetValue(Key(tier, upgrade), out var r) ? r.At(round) : 0;
        public static string Key(int tier, bool upgrade) => upgrade ? $"T{tier}.5" : $"T{tier}";
        /// <summary>Faction building k: value as a share of the value of the units it strengthens (see ValueAI.FactionBuildingValue).</summary>
        public double FactionBuilding(int k, int round) => Buildings.TryGetValue(FactionBuildings.Key(k), out var r) ? r.At(round) : DefaultFactionBuildingShare(k);
        public static double DefaultFactionBuildingShare(int k) => k == 3 ? 0.25 : 0.3;

        // ---------- variety mechanics (23 Dec): mercenaries, merchant items, extra buildings, potions, corpses ----------
        // Mercenaries are valued like units (Units[name], default: cost). The rest live in Buildings under prefixed keys:
        //   "I:<item>"  merchant item, in gold-equivalent value (default: its tier's merchant price)
        //   "X:<extra>" extra building or potion: machines, the Tree of Life and potions are a SHARE of the army's value
        //               (they strengthen every fight); the others are a flat gold-equivalent value
        //   "X:corpse"  value of keeping one Graveyard corpse
        public const string ItemPrefix = "I:", ExtraPrefix = "X:", CorpseKey = "X:corpse";
        //   "X:deposit" Bank, "X:crystal" Crystal Cavern: what a gold put in is worth, as a multiple of a gold's value when it
        //               comes back (default: the payout multiple, falling to 0 as the game nears its end)
        //   "X:loan"    Money Lender: weight of the gold paid back next round (default 1)
        public const string DepositKey = "deposit", CrystalKey = "crystal", LoanKey = "loan";

        public static bool IsShareExtra(string name) =>
            name == Extras.Ballista || name == Extras.FirstAidTent || name == Extras.Catapult || name == Extras.TreeOfLife
            || name == Extras.Bloodlust || name == Extras.Bigness || name == Extras.Bravery || name == Extras.Resistance || name.StartsWith(Extras.MagesGuild)
            || name.StartsWith(Extras.BrimstoneVents) || name.StartsWith(Extras.Tunnels) || name == Extras.ScarPit;   // Dungeon and Fortress (1 Jan)

        public static Ramp DefaultExtra(string name)
        {
            switch (name)
            {
                case Extras.Ballista: return Ramp.Flat(0.06);
                case Extras.FirstAidTent: return Ramp.Flat(0.05);
                case Extras.Catapult: return Ramp.Flat(0.05);
                case Extras.TreeOfLife: return Ramp.Flat(0.12);
                case Extras.Bloodlust: return Ramp.Flat(0.04);
                case Extras.Bigness: return Ramp.Flat(0.08);
                case Extras.Bravery: return Ramp.Flat(0.04);
                case Extras.Resistance: return Ramp.Flat(0.04);
                case Extras.MagesGuild: case Extras.MagesGuild + " II": case Extras.MagesGuild + " III": case Extras.MagesGuild + " IV": case Extras.MagesGuild + " V":
                    return Ramp.Flat(0.06);   // each level: a buff and a debuff every fight
                case Extras.BrimstoneVents: case Extras.BrimstoneVents + " II": case Extras.BrimstoneVents + " III":
                    return Ramp.Flat(0.04);   // each level: Burn 1 on an enemy every fight
                case Extras.Tunnels: case Extras.Tunnels + " II": return Ramp.Flat(0.04);   // Dungeon (1 Jan): starting guesses, training refines them
                case Extras.ScarPit: return Ramp.Flat(0.05);                                // Fortress
                case Extras.DenOfThieves: return new Ramp(12, 2, 2, 15);
                case Extras.TreeOfLearning: return new Ramp(10, 1, 2, 15);   // Elves (2 Jan; was Fortress's Toll Causeway)
                case Extras.Graveyard: return new Ramp(12, 4, 2, 14);
                case Extras.RecruitingHall: return new Ramp(8, 2, 2, 14);
                case Extras.Market: return new Ramp(16, 3, 2, 15);
                case Extras.Treasury: return new Ramp(9, 3, 2, 15);
                // economy buildings (26 Dec): +1 gold per turn for the rest of the game, plus their effect
                case Extras.MoneyLender: return new Ramp(9, 1, 2, 15);
                case Extras.Bank: return new Ramp(10, 1, 2, 15);
                case Extras.OrganHarvester: return new Ramp(11, 1, 2, 15);
                case Extras.Mine: return new Ramp(13, 2, 2, 15);
                case Extras.BoneMasonry: return new Ramp(11, 1, 2, 15);      // 28 Dec
                case Extras.MercenaryGuild: return new Ramp(13, 2, 2, 15);
                case Extras.MercenaryGuild + " II": return new Ramp(12, 2, 2, 15);    // 1 Jan: starting guesses, training refines them
                case Extras.MercenaryGuild + " III": return new Ramp(12, 2, 2, 16);
                case Extras.CrystalCavern: return new Ramp(11, 1, 2, 15);
                case DepositKey: return new Ramp(2.0, 0, 8, 17);
                case CrystalKey: return new Ramp(2.25, 0, 7, 16);
                case LoanKey: return Ramp.Flat(1.0);
                default: return Ramp.Flat(0);   // Workshop, Potion Tent: worth what they unlock
            }
        }

        public double ExtraRamp(string name, int round) => Buildings.TryGetValue(ExtraPrefix + name, out var r) ? r.At(round) : DefaultExtra(name).At(round);
        public double ItemValue(ItemDef item, int round) =>
            Buildings.TryGetValue(ItemPrefix + item.Name, out var r) ? r.At(round) : item.Corpses > 0 ? item.Corpses * 0.25 : Merchant.BasePrice(new GameRules(), item.Tier);
        public double CorpseValue(int round) => Buildings.TryGetValue(CorpseKey, out var r) ? r.At(round) : 0.15;

        internal bool HasVarietyKeys;

        /// <summary>Adds the variety keys this faction can use (so tilt and tuning reach them). Existing values are kept.</summary>
        public void EnsureVarietyKeys(FactionDef f)
        {
            foreach (var m in Mercenaries.All) if (!Units.ContainsKey(m.Name)) Units[m.Name] = Ramp.Flat(m.Cost);
            foreach (var e in Extras.All)
                if ((e.Faction == null || e.Faction == f.Name) && !Buildings.ContainsKey(ExtraPrefix + e.Name)) Buildings[ExtraPrefix + e.Name] = DefaultExtra(e.Name);
            foreach (var i in Items.All)
                if (i.ExcludedFaction != f.Name && !Buildings.ContainsKey(ItemPrefix + i.Name)) Buildings[ItemPrefix + i.Name] = Ramp.Flat(Merchant.BasePrice(new GameRules(), i.Tier));
            if (!Buildings.ContainsKey(CorpseKey) && f.Name == "Undead") Buildings[CorpseKey] = Ramp.Flat(0.15);
            if (f.Name == "Undead")   // the Graveyard's upgrades (28 Dec), valued like items
                foreach (var u in GraveyardUpgrades.All) if (!Buildings.ContainsKey(ItemPrefix + u.Name)) Buildings[ItemPrefix + u.Name] = Ramp.Flat(u.Corpses * 0.25);
            var econ = Extras.EconomyFor(f.Name)?.Name;
            string use = econ == Extras.Bank ? DepositKey : econ == Extras.CrystalCavern ? CrystalKey : econ == Extras.MoneyLender ? LoanKey : null;
            if (use != null && !Buildings.ContainsKey(ExtraPrefix + use)) Buildings[ExtraPrefix + use] = DefaultExtra(use);
        }

        /// <summary>Value range (23 Dec): a unit is worth 0.2x-5x what its cost in gold is worth at that round; buildings 0.1x-5x.</summary>
        public const double MinUnitRatio = 0.2, MaxUnitRatio = 5, MinBuildingRatio = 0.1, MaxBuildingRatio = 5, MinGoldShare = 0.05;
        bool sanitised;

        /// <summary>
        /// Keeps values in a sensible range (23 Dec fix). Tuning multiplies values, so over hundreds of generations they drifted
        /// to 0 (a unit never bought, and 0 can never grow back) or to thousands (always bought). Each ramp end is clamped
        /// against the value of the unit's cost in gold at that round; unspent gold keeps at least 5% of its peak value.
        /// Returns how many numbers changed.
        /// </summary>
        public int Sanitise(FactionDef f)
        {
            int changed = 0;
            double Clamp(double v, double lo, double hi)
            {
                double c = Math.Max(lo, Math.Min(hi, v));
                if (Math.Abs(c - v) > 0.005 * Math.Max(1e-3, Math.Abs(v))) changed++;   // ignore rounding in the saved files
                return Math.Round(c, 4);
            }
            double peak = Math.Max(Math.Max(Gold.Start, Gold.End), 0.05);   // a floor, so "gold is worth nothing" still leaves a scale
            Gold = new Ramp(Clamp(Gold.Start, MinGoldShare * peak, peak), Clamp(Gold.End, MinGoldShare * peak, peak), Gold.From, Gold.To);
            Ramp Fit(Ramp r, double cost, double lo, double hi)
            {
                double gs = Gold.At(r.From) * cost, ge = Gold.At(Math.Max(r.From, r.To)) * cost;
                return new Ramp(Clamp(r.Start, lo * gs, hi * gs), Clamp(r.End, lo * ge, hi * ge), r.From, r.To);
            }
            foreach (var u in f.Units.Concat(Mercenaries.All))
                if (Units.TryGetValue(u.Name, out var r)) Units[u.Name] = Fit(r, u.Cost, MinUnitRatio, MaxUnitRatio);
            foreach (var l in f.Lines)
            {
                if (l.Tier != f.Lines[0].Tier && Buildings.TryGetValue(Key(l.Tier, false), out var b))
                    Buildings[Key(l.Tier, false)] = Fit(b, l.BuildingCost, MinBuildingRatio, MaxBuildingRatio);
                if (Buildings.TryGetValue(Key(l.Tier, true), out var bu))
                    Buildings[Key(l.Tier, true)] = Fit(bu, l.UpgradeBuildingCost, MinBuildingRatio, MaxBuildingRatio);
            }
            sanitised = true;
            return changed;
        }

        internal bool IsSanitised => sanitised;

        /// <summary>
        /// A copy for one turn's planning (30 Dec, faster sims): its own units, buildings and gold (in the same order as
        /// <see cref="Clone"/>), but the counters, context and item preferences are this table's own dictionaries, which
        /// planning only reads. Use <see cref="Clone"/> for a copy whose counters, context or item preferences change.
        /// </summary>
        internal FactionValues TurnCopy()
        {
            var c = new FactionValues { Faction = Faction, Gold = Gold, Explore = Explore, ItemPrefs = ItemPrefs, Counters = Counters, Context = Context,
                Units = new Dictionary<string, Ramp>(Units.Count, StringComparer.OrdinalIgnoreCase),
                Buildings = new Dictionary<string, Ramp>(Buildings.Count, StringComparer.OrdinalIgnoreCase) };
            foreach (var kv in Units) c.Units[kv.Key] = kv.Value;
            foreach (var kv in Buildings) c.Buildings[kv.Key] = kv.Value;
            return c;
        }

        public FactionValues Clone()
        {
            var c = new FactionValues { Faction = Faction, Gold = Gold, Explore = Explore };
            foreach (var kv in ItemPrefs) c.ItemPrefs[kv.Key] = kv.Value;
            foreach (var kv in Units) c.Units[kv.Key] = kv.Value;
            foreach (var kv in Buildings) c.Buildings[kv.Key] = kv.Value;
            foreach (var kv in Counters) c.Counters[kv.Key] = new Dictionary<string, double>(kv.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in Context) c.Context[kv.Key] = new Dictionary<string, double>(kv.Value, StringComparer.OrdinalIgnoreCase);
            return c;
        }
    }

    /// <summary>All factions' values. Loaded from / saved to Assets/Hommage/Data/ai-values.json.</summary>
    public sealed class ValueTable
    {
        public Dictionary<string, FactionValues> Factions = new Dictionary<string, FactionValues>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Variety mechanics on (23 Dec): every faction's values get keys for mercenaries, merchant items and extra buildings
        /// the first time they are read, so exploration tilt and tuning reach them. Set it before any game starts (tables are shared
        /// between threads). Off, the tables and the AIs' random draws are exactly as before.
        /// </summary>
        public static bool IncludeVarietyKeys;

        public FactionValues For(string faction) =>
            Factions.TryGetValue(faction, out var f) ? f : throw new KeyNotFoundException($"No AI values for {faction}");

        /// <summary>Values for a faction; a faction the table has never seen (e.g. a new one) gets starting values.</summary>
        public FactionValues For(FactionDef faction)
        {
            lock (Factions)
            {
                if (!Factions.TryGetValue(faction.Name, out var f)) Factions[faction.Name] = f = DefaultFor(faction);
                if (f.Context.Count == 0) f.Context = FactionValues.DefaultContext(faction);   // tables saved before heroes and items
                if (IncludeVarietyKeys && !f.HasVarietyKeys) { f.EnsureVarietyKeys(faction); f.HasVarietyKeys = true; }
                if (!f.IsSanitised) f.Sanitise(faction);   // every AI that reads its values gets them in range
                return f;
            }
        }

        public ValueTable Clone()
        {
            var t = new ValueTable();
            foreach (var kv in Factions) t.Factions[kv.Key] = kv.Value.Clone();
            return t;
        }

        /// <summary>
        /// Starting values before any tuning: a unit is worth its cost; base buildings are worth their cost early
        /// (they start a unit line) fading to 40% by round 12; upgrade buildings are worth little (30% of cost);
        /// unspent gold is worth 0.85 early, falling to 0.5 by round 15.
        /// </summary>
        public static ValueTable Default(GameData data)
        {
            var t = new ValueTable();
            foreach (var f in data.Factions) t.Factions[f.Name] = DefaultFor(f);
            return t;
        }

        /// <summary>
        /// A table that knows part of what training learned (Easy and Medium, user, 27 Dec): every value lies
        /// <paramref name="knowledge"/> of the way from the starting table (<see cref="Default"/>: a unit worth its gold cost,
        /// buildings worth their cost early, no counters or synergies) to <paramref name="trained"/>. 1 = the trained table
        /// (Hard), 0 = prices only. Counter weights and item preferences scale by it; hero and item synergy multipliers move
        /// toward 1 (no effect). Only the trained table's keys are kept, so the AI's random draws match the trained table's.
        /// </summary>
        public static ValueTable Blend(ValueTable trained, GameData data, double knowledge)
        {
            double k = Math.Max(0, Math.Min(1, knowledge));
            var t = new ValueTable();
            foreach (var f in data.Factions)
            {
                var a = trained.For(f);   // the trained values, with their variety keys, in range
                var b = DefaultFor(f);
                b.EnsureVarietyKeys(f);   // starting values for mercenaries, items and extras (used only where the trained table has them)
                var c = new FactionValues { Faction = f.Name, Explore = a.Explore, Gold = Mix(a.Gold, b.Gold, k), HasVarietyKeys = a.HasVarietyKeys };
                foreach (var kv in a.Units) c.Units[kv.Key] = b.Units.TryGetValue(kv.Key, out var r) ? Mix(kv.Value, r, k) : kv.Value;
                foreach (var kv in a.Buildings) c.Buildings[kv.Key] = b.Buildings.TryGetValue(kv.Key, out var r) ? Mix(kv.Value, r, k) : kv.Value;
                foreach (var kv in a.Counters)
                    c.Counters[kv.Key] = kv.Value.ToDictionary(x => x.Key, x => x.Value * k, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in a.Context)
                    c.Context[kv.Key] = kv.Value.ToDictionary(x => x.Key, x => 1 + (x.Value - 1) * k, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in a.ItemPrefs) c.ItemPrefs[kv.Key] = kv.Value * k;
                t.Factions[f.Name] = c;
            }
            return t;
        }

        /// <summary>k of the way from <paramref name="start"/> to <paramref name="learned"/>: exact at both ends of the two ramps' span.</summary>
        static Ramp Mix(Ramp learned, Ramp start, double k)
        {
            int from = Math.Min(learned.From, start.From), to = Math.Max(learned.To, start.To);
            return new Ramp(k * learned.At(from) + (1 - k) * start.At(from), k * learned.At(to) + (1 - k) * start.At(to), from, to);
        }

        public static FactionValues DefaultFor(FactionDef f)
        {
            {
                var fv = new FactionValues { Faction = f.Name, Gold = new Ramp(0.85, 0.5, 1, 15) };
                foreach (var line in f.Lines)
                {
                    fv.Units[line.Base.Name] = Ramp.Flat(line.Base.Cost);
                    fv.Units[line.Upgrade.Name] = Ramp.Flat(line.Upgrade.Cost);
                    if (line.Tier != f.Lines[0].Tier)
                        fv.Buildings[FactionValues.Key(line.Tier, false)] = new Ramp(line.BuildingCost, 0.4 * line.BuildingCost, 3, 12);
                    fv.Buildings[FactionValues.Key(line.Tier, true)] = Ramp.Flat(0.3 * line.UpgradeBuildingCost);
                }
                for (int k = 1; k <= FactionBuildings.Count; k++) fv.Buildings[FactionBuildings.Key(k)] = Ramp.Flat(FactionValues.DefaultFactionBuildingShare(k));
                fv.Context = FactionValues.DefaultContext(f);
                return fv;
            }
        }

        // ---------------- JSON ----------------

        public static ValueTable FromJson(string json) =>
            FromParsed(MiniJson.Parse(json) as Dictionary<string, object> ?? throw new FormatException("ai-values: root must be an object"));

        /// <summary>Several named tables in one file: {"styles": {"rush": {table}, ...}} (the Hard AI's strategy portfolio).</summary>
        public static List<(string name, ValueTable table)> StylesFromJson(string json)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            return ((Dictionary<string, object>)root["styles"]).Select(kv => (kv.Key, FromParsed((Dictionary<string, object>)kv.Value))).ToList();
        }

        public static ValueTable FromParsed(Dictionary<string, object> root)
        {
            var factions = root.TryGetValue("factions", out var fo) ? fo as Dictionary<string, object> : null;
            if (factions == null) throw new FormatException("ai-values: missing \"factions\"");
            var t = new ValueTable();
            foreach (var kv in factions)
            {
                var f = kv.Value as Dictionary<string, object> ?? throw new FormatException($"ai-values: {kv.Key} must be an object");
                var fv = new FactionValues { Faction = kv.Key };
                if (f.TryGetValue("gold", out var g)) fv.Gold = ReadRamp(g, kv.Key + ".gold");
                if (f.TryGetValue("units", out var u) && u is Dictionary<string, object> units)
                    foreach (var e in units) fv.Units[e.Key] = ReadRamp(e.Value, e.Key);
                if (f.TryGetValue("buildings", out var b) && b is Dictionary<string, object> buildings)
                    foreach (var e in buildings) fv.Buildings[e.Key] = ReadRamp(e.Value, kv.Key + " " + e.Key);
                if (f.TryGetValue("explore", out var ex) && ex is double exd) fv.Explore = exd;
                if (f.TryGetValue("items", out var ip) && ip is Dictionary<string, object> prefs)
                    foreach (var e in prefs) if (e.Value is double pv) fv.ItemPrefs[e.Key] = pv;
                if (f.TryGetValue("counters", out var co) && co is Dictionary<string, object> counters)
                    foreach (var e in counters)
                        if (e.Value is Dictionary<string, object> w)
                            fv.Counters[e.Key] = w.Where(x => x.Value is double).ToDictionary(x => x.Key, x => (double)x.Value, StringComparer.OrdinalIgnoreCase);
                if (f.TryGetValue("context", out var cx) && cx is Dictionary<string, object> context)
                    foreach (var e in context)
                        if (e.Value is Dictionary<string, object> w)
                            fv.Context[e.Key] = w.Where(x => x.Value is double).ToDictionary(x => x.Key, x => (double)x.Value, StringComparer.OrdinalIgnoreCase);
                t.Factions[kv.Key] = fv;
            }
            return t;
        }

        static Ramp ReadRamp(object o, string what)
        {
            if (!(o is List<object> l) || l.Count != 4 || l.Any(x => !(x is double)))
                throw new FormatException($"ai-values: {what} must be [start, end, fromRound, toRound]");
            return new Ramp((double)l[0], (double)l[1], (int)Math.Round((double)l[2]), (int)Math.Round((double)l[3]));
        }

        /// <summary>Readable JSON: one value per line, in the units.json faction and tier order.</summary>
        public string ToJson(GameData data, IEnumerable<string> comment = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            var lines = (comment ?? DefaultComment).ToList();
            sb.AppendLine("  \"_comment\": [");
            for (int i = 0; i < lines.Count; i++)
                sb.AppendLine("    \"" + lines[i].Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" + (i < lines.Count - 1 ? "," : ""));
            sb.AppendLine("  ],");
            sb.AppendLine("  \"factions\": {");
            var factions = data.Factions.Where(f => Factions.ContainsKey(f.Name)).ToList();
            for (int fi = 0; fi < factions.Count; fi++)
            {
                var f = factions[fi];
                var fv = For(f);
                sb.AppendLine($"    \"{f.Name}\": {{");
                sb.AppendLine($"      \"gold\": {fv.Gold},");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "      \"explore\": {0:0.###},", fv.Explore));
                if (fv.ItemPrefs.Count > 0)
                    sb.AppendLine("      \"items\": { " + string.Join(", ", fv.ItemPrefs.OrderBy(k => k.Key, StringComparer.Ordinal)
                        .Select(k => string.Format(CultureInfo.InvariantCulture, "\"{0}\": {1:0.###}", k.Key, k.Value))) + " },");
                var counterLines = fv.Counters.Where(c => c.Value.Any(w => Math.Abs(w.Value) > 1e-9)).ToList();
                sb.AppendLine("      \"counters\": {" + (counterLines.Count == 0 ? "}," : ""));
                for (int i = 0; i < counterLines.Count; i++)
                {
                    var ws = string.Join(", ", counterLines[i].Value.Where(w => Math.Abs(w.Value) > 1e-9).Select(w => string.Format(CultureInfo.InvariantCulture, "\"{0}\": {1:0.###}", w.Key, w.Value)));
                    sb.AppendLine($"        {("\"" + counterLines[i].Key + "\":").PadRight(20)} {{ {ws} }}{(i < counterLines.Count - 1 ? "," : "")}");
                }
                if (counterLines.Count > 0) sb.AppendLine("      },");
                var contextLines = fv.Context.Where(c => c.Value.Count > 0).OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
                sb.AppendLine("      \"context\": {" + (contextLines.Count == 0 ? "}," : ""));
                for (int i = 0; i < contextLines.Count; i++)
                {
                    var ws = string.Join(", ", contextLines[i].Value.Select(w => string.Format(CultureInfo.InvariantCulture, "\"{0}\": {1:0.###}", w.Key, w.Value)));
                    sb.AppendLine($"        {("\"" + contextLines[i].Key + "\":").PadRight(28)} {{ {ws} }}{(i < contextLines.Count - 1 ? "," : "")}");
                }
                if (contextLines.Count > 0) sb.AppendLine("      },");
                sb.AppendLine("      \"units\": {");
                var units = f.Units.Select(u => (u.Name, fv.Units.TryGetValue(u.Name, out var ru) ? ru : Ramp.Flat(u.Cost)))
                    .Concat(fv.Units.Where(kv => f.Units.All(u => !string.Equals(u.Name, kv.Key, StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value))).ToList();   // mercenaries
                for (int i = 0; i < units.Count; i++)
                    sb.AppendLine($"        {("\"" + units[i].Item1 + "\":").PadRight(20)} {units[i].Item2}{(i < units.Count - 1 ? "," : "")}");
                sb.AppendLine("      },");
                sb.AppendLine("      \"buildings\": {");
                var keys = f.Lines.SelectMany(l => l.Tier == f.Lines[0].Tier
                    ? new[] { FactionValues.Key(l.Tier, true) }
                    : new[] { FactionValues.Key(l.Tier, false), FactionValues.Key(l.Tier, true) })
                    .Concat(Enumerable.Range(1, FactionBuildings.Count).Select(FactionBuildings.Key)).ToList();
                keys.AddRange(fv.Buildings.Keys.Where(k => !keys.Contains(k)).OrderBy(k => k, StringComparer.Ordinal));   // extras, items, corpses
                for (int i = 0; i < keys.Count; i++)
                {
                    var r = fv.Buildings.TryGetValue(keys[i], out var rb) ? rb
                        : keys[i].Length == 2 && keys[i].StartsWith("B") ? Ramp.Flat(FactionValues.DefaultFactionBuildingShare(keys[i][1] - '0')) : Ramp.Flat(0);
                    sb.AppendLine($"        {("\"" + keys[i] + "\":").PadRight(8)} {r}{(i < keys.Count - 1 ? "," : "")}");
                }
                sb.AppendLine("      }");
                sb.AppendLine("    }" + (fi < factions.Count - 1 ? "," : ""));
            }
            sb.AppendLine("  }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public static readonly string[] DefaultComment =
        {
            "Values for the value-based AI. Each turn it buys whatever leaves it with the most total value.",
            "Every value is a ramp: [start, end, fromRound, toRound] = start until fromRound, a straight line to end at toRound, then flat.",
            "  gold      = value of one unspent gold at the end of a turn (higher = saves more)",
            "  units     = value of owning one of that unit (upgrading is worth upgraded value - base value)",
            "  buildings = value of owning that building (T2 = Tier 2 building, T2.5 = its upgrade building; T1 is free)",
            "  explore   = how much each game's strategy is randomly tilted (0 = always the same plan)",
            "  counters  = my unit: { enemy feature: weight } - value x (1 + share of the enemy's last army with that feature x weight)",
            "  context   = hero:/item:/enemyhero:/enemyitem: name -> { unit or building or gold: multiplier } while that hero/item is in play",
            "  all adjustments together are clamped to 0.33x - 3x of the base value",
            "              features: Armor, Flying, Ranged, Mounted, Spear, Cleave, Heavy, Tough (health 5+)",
            "Edit by hand, or let the tuner improve them: Tools/Sim  dotnet run -c Release -- --tune-ai 20",
        };
    }
}
