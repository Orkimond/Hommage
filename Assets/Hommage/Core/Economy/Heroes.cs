using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    /// <summary>A stat/keyword change to some units: by unit name, or (Tier &gt; 0) to both units of a tier.</summary>
    public sealed class UnitMod
    {
        public string Unit;
        public int Tier;
        public int Attack, Health;
        public string[] Add = Array.Empty<string>(), Remove = Array.Empty<string>();

        public bool Applies(UnitDef d) => Tier > 0 ? d.Tier == Tier : string.Equals(d.Original.Name, Unit, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A hero (user design, 20 Dec 2026). Chosen at the start of the game; one per player.</summary>
    public sealed class HeroDef
    {
        public string Name, Faction, Description;
        public int GoldDelta;
        public string[] StartUnits = Array.Empty<string>();
        /// <summary>These units' banks grow from the start of the game, not from when their building is bought.</summary>
        public string[] EarlyGrowthUnits = Array.Empty<string>();
        /// <summary>Arthur: base buildings must be bought in tier order.</summary>
        public bool BuildingsInOrder;
        /// <summary>Galadriel: buying an upgrade building adds 1 to that tier's bank.</summary>
        public bool UpgradeBuildingAddsUnit;
        /// <summary>Smaug: one Dragon at most, no upgrade building for it; further Dragons buff it instead.</summary>
        public string SingleUnit;
        /// <summary>Bob: upgrade buildings -1 per lower-tier upgrade building owned; unique building -1 per upgrade building owned.</summary>
        public bool UpgradeDiscount;
        public List<UnitMod> UnitMods = new List<UnitMod>();

        public override string ToString() => Name;
    }

    public static class Heroes
    {
        public static readonly IReadOnlyList<HeroDef> All = new List<HeroDef>
        {
            new HeroDef
            {
                Name = "Gwendalyn", Faction = "Humans", GoldDelta = -5, StartUnits = new[] { "Spearman", "Crossbowman" },
                EarlyGrowthUnits = new[] { "Priest" },
                Description = "Start with a Spearman and a Crossbowman (not the building) and 5 less gold. Priests' bank grows from the start of the game.",
            },
            new HeroDef
            {
                Name = "Arthur", Faction = "Humans", EarlyGrowthUnits = new[] { "Knight", "Swordsman" }, BuildingsInOrder = true,
                Description = "Knights' and Swordsmen's banks grow from the start of the game. Buildings must be bought in tier order.",
            },
            new HeroDef
            {
                Name = "Galadriel", Faction = "Elves", UpgradeBuildingAddsUnit = true,
                Description = "Buying an upgraded building adds 1 unit to that tier's bank.",
            },
            new HeroDef
            {
                Name = "Smaug", Faction = "Elves", SingleUnit = "Dragon",
                UnitMods = { new UnitMod { Unit = "Dragon", Add = new[] { "Cleave" } } },
                Description = "Only ever 1 Dragon, and no Dragon upgrade building. Your Dragon has Cleave; buying another Dragon gives it +1 attack and +2 health instead.",
            },
            new HeroDef
            {
                Name = "Grog", Faction = "Orcs", EarlyGrowthUnits = new[] { "Ogre", "Cave Troll" },
                UnitMods = { new UnitMod { Unit = "Ogre Rockthrower", Attack = 1 }, new UnitMod { Unit = "Mountain Troll", Health = 1 } },
                Description = "Ogres' and Trolls' banks grow from the start of the game. Ogre Rockthrowers +1 attack, Mountain Trolls +1 health.",
            },
            new HeroDef
            {
                Name = "Bob", Faction = "Orcs", UpgradeDiscount = true,
                Description = "Upgraded buildings cost 1 less for each lower-tier upgraded building you own. The unique building costs 1 less for each upgraded building you own.",
            },
            new HeroDef
            {
                Name = "Witch King", Faction = "Undead",
                UnitMods = { new UnitMod { Unit = "Wight", Add = new[] { "Horde" } }, new UnitMod { Unit = "Banshee", Add = new[] { "Horde" } } },
                Description = "Wights and Banshees have Horde.",
            },
            new HeroDef
            {
                Name = "Dracula", Faction = "Undead", EarlyGrowthUnits = new[] { "Reaper" },
                UnitMods =
                {
                    new UnitMod { Unit = "Reaper", Add = new[] { "Leech 1" } },
                    new UnitMod { Unit = "Grim", Add = new[] { "Leech 2" }, Remove = new[] { "Revive" } },
                },
                Description = "Reapers gain Leech 1 and Grims Leech 2 (heal themselves after each attack), but Grims lose Revive. Reapers' bank grows from the start of the game.",
            },
        };

        public static IEnumerable<HeroDef> For(string faction) => All.Where(h => h.Faction == faction);
        public static HeroDef Named(string name) => All.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>An item (user design, 20 Dec 2026). Offered two at a time every 4th round: T1 in round 4 ... T5 in round 20.</summary>
    public sealed class ItemDef
    {
        public string Name, Description;
        public int Tier;
        /// <summary>Never offered to this faction.</summary>
        public string ExcludedFaction;
        public int GoldNow, IncomeBonus;
        /// <summary>Tier -> new bank cycle (rounds per +1 unit).</summary>
        public Dictionary<int, int> Cycle = new Dictionary<int, int>();
        /// <summary>Tier -> units added to the bank when the item is taken.</summary>
        public Dictionary<int, int> PoolNow = new Dictionary<int, int>();
        public bool MysticWatch, Compass, ScrollOfAttack, HolyWater, Shroud;
        public List<UnitMod> UnitMods = new List<UnitMod>();

        public override string ToString() => Name;
    }

    public static class Items
    {
        static UnitMod T(int tier, int attack = 0, int health = 0, params string[] add) => new UnitMod { Tier = tier, Attack = attack, Health = health, Add = add };

        public static readonly IReadOnlyList<ItemDef> All = new List<ItemDef>
        {
            // T1 (round 4)
            new ItemDef { Name = "Golden Goose", Tier = 1, IncomeBonus = 1, Description = "+1 gold per turn." },
            new ItemDef { Name = "Whetstone", Tier = 1, UnitMods = { T(1, 0, 0, "Pierce", "First Strike 1") }, Description = "Your T1 units gain Pierce and +1 attack on their first attack of the fight." },
            new ItemDef { Name = "Tree of Plenty", Tier = 1, Cycle = { [2] = 2 }, Description = "Your T2 bank grows every 2 rounds instead of 3." },
            new ItemDef { Name = "Golden Compass", Tier = 1, Compass = true, Description = "Pairing I, Pairing II and the unique building cost 2, 3 and 4 less. Upgrade buildings cost 1 less for each Pairing or unique building you own." },
            // T2 (round 8)
            new ItemDef { Name = "Elven Bread", Tier = 2, Cycle = { [3] = 3 }, PoolNow = { [3] = 1 }, Description = "Your T3 bank grows every 3 rounds instead of 4, and gains 1 now." },
            new ItemDef { Name = "Mystic Watch", Tier = 2, MysticWatch = true, Description = "Tick all your banks by 1, by 1 more where the upgraded building is built; otherwise tick 1 when you build it." },
            new ItemDef { Name = "Scroll of Attack", Tier = 2, ScrollOfAttack = true, Description = "When your deck runs out, all your units gain +1 attack for their next attack." },
            new ItemDef { Name = "Gold Pile", Tier = 2, GoldNow = 8, Description = "Gain 8 gold." },
            // T3 (round 12)
            new ItemDef { Name = "Cornucopia", Tier = 3, Cycle = { [4] = 4, [5] = 5 }, Description = "Your T4 and T5 banks grow every 4 and 5 rounds instead of 5 and 6." },
            new ItemDef { Name = "Holy Water", Tier = 3, HolyWater = true, Description = "When you play the last card of your deck, heal all your units 1." },
            new ItemDef { Name = "Golden Fleece", Tier = 3, UnitMods = { T(2, 0, 1) }, Description = "Your T2 units gain +1 health." },
            new ItemDef { Name = "Gold Pouch", Tier = 3, IncomeBonus = 3, Description = "+3 gold per turn." },
            // T4 (round 16)
            new ItemDef { Name = "Getafixian Potion", Tier = 4, UnitMods = { T(1, 1, 1) }, Description = "Your T1 units gain +1 attack and +1 health." },
            new ItemDef { Name = "Golden Helm", Tier = 4, ExcludedFaction = "Humans", UnitMods = { T(5, 0, 0, "Spear") }, Description = "Your T5 units gain Spear." },
            new ItemDef { Name = "Great Attractor", Tier = 4, ExcludedFaction = "Undead", UnitMods = { T(3, 0, 0, "Horde") }, Description = "Your T3 units gain Horde." },
            new ItemDef { Name = "Big Axe", Tier = 4, ExcludedFaction = "Orcs", UnitMods = { T(1, 0, 0, "Heavy 1"), T(2, 0, 0, "Wound"), T(3, 0, 0, "Cleave") }, Description = "Your T1 units gain Heavy 1, T2 units Wound, T3 units Cleave." },
            new ItemDef { Name = "Ironshield", Tier = 4, ExcludedFaction = "Elves", UnitMods = { T(2, 0, 2) }, Description = "Your T2 units gain +2 health." },
            // T5 (round 20)
            new ItemDef { Name = "Terracotta Army", Tier = 5, PoolNow = { [1] = 4, [2] = 3, [3] = 2, [4] = 1 }, Description = "Your banks gain T1 +4, T2 +3, T3 +2, T4 +1." },
            new ItemDef { Name = "Gold Mountain", Tier = 5, GoldNow = 25, Description = "Gain 25 gold." },
            new ItemDef { Name = "Shroud of Turin", Tier = 5, Shroud = true, Description = "When you play the last card of your deck, Revive 2 all your units." },
            new ItemDef { Name = "Spear of Damocles", Tier = 5, UnitMods = { T(2, 0, 0, "Spear"), T(3, 0, 0, "Spear") }, Description = "Your T2 and T3 units gain Spear." },
        };

        public static IEnumerable<ItemDef> Offerable(int tier, string faction) => All.Where(i => i.Tier == tier && i.ExcludedFaction != faction);
        public static ItemDef Named(string name) => All.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
