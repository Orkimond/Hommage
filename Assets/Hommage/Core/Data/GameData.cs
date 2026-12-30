using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Hommage.Core.Data
{
    /// <summary>A base unit and its upgrade, gated by a building and an upgrade building.</summary>
    public sealed class UnitLine
    {
        public FactionDef Faction { get; internal set; }
        public int Tier { get; }
        public UnitDef Base { get; }
        public UnitDef Upgrade { get; }
        public int BuildingCost { get; }
        public int UpgradeBuildingCost { get; }

        /// <summary>Gold needed to upgrade one owned base unit.</summary>
        public int UpgradeCost => Upgrade.Cost - Base.Cost;

        public UnitLine(int tier, UnitDef baseUnit, UnitDef upgrade, int buildingCost, int upgradeBuildingCost)
        {
            Tier = tier;
            Base = baseUnit ?? throw new ArgumentNullException(nameof(baseUnit));
            Upgrade = upgrade ?? throw new ArgumentNullException(nameof(upgrade));
            BuildingCost = buildingCost;
            UpgradeBuildingCost = upgradeBuildingCost;
            Base.Line = this;
            Upgrade.Line = this;
        }
    }

    public sealed class FactionDef
    {
        public string Name { get; }
        public IReadOnlyList<UnitLine> Lines { get; }

        public FactionDef(string name, IReadOnlyList<UnitLine> lines)
        {
            Name = name;
            Lines = lines.OrderBy(l => l.Tier).ToList();
            foreach (var l in Lines) l.Faction = this;
        }

        public UnitLine LineForTier(int tier) => Lines.FirstOrDefault(l => l.Tier == tier);

        public IEnumerable<UnitDef> Units
        {
            get { foreach (var l in Lines) { yield return l.Base; yield return l.Upgrade; } }
        }

        public override string ToString() => Name;
    }

    /// <summary>All factions and units, loaded from units.json.</summary>
    public sealed class GameData
    {
        public IReadOnlyList<FactionDef> Factions { get; }

        readonly Dictionary<string, UnitDef> unitsByName;

        public GameData(IReadOnlyList<FactionDef> factions)
        {
            Factions = factions;
            unitsByName = new Dictionary<string, UnitDef>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in factions)
                foreach (var u in f.Units)
                {
                    if (unitsByName.ContainsKey(u.Name)) throw new FormatException($"Duplicate unit name '{u.Name}'");
                    unitsByName[u.Name] = u;
                }
        }

        public FactionDef Faction(string name) =>
            Factions.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"No faction '{name}'");

        public UnitDef Unit(string name) =>
            unitsByName.TryGetValue(name, out var u) ? u : throw new KeyNotFoundException($"No unit '{name}'");

        public IEnumerable<UnitDef> AllUnits => Factions.SelectMany(f => f.Units);

        public static GameData FromJson(string json)
        {
            var root = AsObject(MiniJson.Parse(json), "root");
            var factions = new List<FactionDef>();
            foreach (var fo in AsList(Get(root, "factions"), "factions"))
            {
                var f = AsObject(fo, "faction");
                string fname = AsString(Get(f, "name"), "faction.name");
                var lines = new List<UnitLine>();
                foreach (var lo in AsList(Get(f, "lines"), fname + ".lines"))
                {
                    var l = AsObject(lo, fname + " line");
                    int tier = AsInt(Get(l, "tier"), "tier");
                    var b = ReadUnit(AsObject(Get(l, "base"), "base"), fname, tier, false);
                    var u = ReadUnit(AsObject(Get(l, "upgrade"), "upgrade"), fname, tier, true);
                    // Building cost: the unit's own "building" stat; older files kept it on the line. Default = unit cost.
                    int bc = BuildingCost(AsObject(l["base"], "base"), l, "buildingCost", b);
                    int uc = BuildingCost(AsObject(l["upgrade"], "upgrade"), l, "upgradeBuildingCost", u);
                    lines.Add(new UnitLine(tier, b, u, bc, uc));
                }
                factions.Add(new FactionDef(fname, lines));
            }
            // Summons (Inferno, 30 Dec): any unit by name, and the summon-only units ("summons": Hound, Cerberus)
            // merged into what earlier loads registered (a test fixture without Inferno must not drop its summons)
            var summons = new Dictionary<string, UnitDef>(Hommage.Core.Combat.Fight.SummonDefs, StringComparer.OrdinalIgnoreCase);
            // a copy of each unit (same stats and keywords, its own identity), so the sim's unit stats count only bought units
            foreach (var f in factions) foreach (var u in f.Units)
                summons[u.Name] = new UnitDef(u.Name, u.Faction, u.Tier, u.IsUpgrade, u.Cost, u.Attack, u.Health, u.Keywords) { Line = u.Line };
            if (root.TryGetValue("summons", out var so) && so != null)
                foreach (var s in AsList(so, "summons"))
                {
                    var o = AsObject(s, "summon");
                    var d = ReadUnit(o, "Inferno", AsInt(Get(o, "tier"), "summon tier"), false);
                    summons[d.Name] = d;
                }
            Hommage.Core.Combat.Fight.SummonDefs = summons;
            return new GameData(factions);
        }

        static int BuildingCost(Dictionary<string, object> unit, Dictionary<string, object> line, string legacyKey, UnitDef def)
        {
            if (unit.TryGetValue("building", out var v)) return AsInt(v, def.Name + ".building");
            if (line.TryGetValue(legacyKey, out var legacy)) return AsInt(legacy, legacyKey);
            return def.Cost;
        }

        static UnitDef ReadUnit(Dictionary<string, object> o, string faction, int tier, bool upgrade)
        {
            string name = AsString(Get(o, "name"), "unit.name");
            var keywords = o.ContainsKey("keywords")
                ? AsList(o["keywords"], name + ".keywords").Select(k => AsString(k, name + " keyword")).ToList()
                : new List<string>();
            return new UnitDef(name, faction, tier, upgrade,
                AsInt(Get(o, "cost"), name + ".cost"),
                AsInt(Get(o, "attack"), name + ".attack"),
                AsInt(Get(o, "health"), name + ".health"),
                keywords);
        }

        static object Get(Dictionary<string, object> o, string key) =>
            o.TryGetValue(key, out var v) ? v : throw new FormatException($"Missing '{key}'");

        static Dictionary<string, object> AsObject(object v, string what) =>
            v as Dictionary<string, object> ?? throw new FormatException($"{what} should be an object");

        static List<object> AsList(object v, string what) =>
            v as List<object> ?? throw new FormatException($"{what} should be an array");

        static string AsString(object v, string what) =>
            v as string ?? throw new FormatException($"{what} should be a string");

        static int AsInt(object v, string what)
        {
            if (v is double d && Math.Abs(d - Math.Round(d)) < 1e-9) return (int)Math.Round(d);
            throw new FormatException($"{what} should be a whole number, got {Convert.ToString(v, CultureInfo.InvariantCulture)}");
        }
    }
}
