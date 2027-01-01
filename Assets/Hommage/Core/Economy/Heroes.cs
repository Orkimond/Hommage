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
        /// <summary>Smaug: each extra copy bought gives the one unit this much attack / health; its building costs this much more.</summary>
        public int SingleUnitAttack = 2, SingleUnitHealth = 3, SingleUnitBuildingExtra;
        /// <summary>Smaug (user, 29 Dec): each extra copy bought also gives the one unit this much more Burn (Applies Burn).</summary>
        public int SingleUnitBurn;
        /// <summary>Dracula: the buildings of this tier cost more (base +x, upgrade +y).</summary>
        public int SurchargeTier, SurchargeBase, SurchargeUpgrade;
        /// <summary>Bob: upgrade buildings -1 per lower-tier upgrade building owned; unique building -1 per upgrade building owned.</summary>
        public bool UpgradeDiscount;
        /// <summary>Bob: upgrade buildings cost this much less per lower-tier upgraded building owned.</summary>
        public int UpgradeDiscountPerBuilding = 2;
        /// <summary>Edric (23 Dec): building the upgrade building of these tiers upgrades one of your base units of that tier free.</summary>
        public int[] MusterTiers = Array.Empty<int>();
        /// <summary>Thalia: buying a unit of these tiers makes that bank tick 1 round sooner (once per tier per round).</summary>
        public int[] WaystoneTiers = Array.Empty<int>();
        /// <summary>Oluk: your units deal this much more damage to enemies that are already injured.</summary>
        public int InjuredDamageBonus;
        /// <summary>The Grafter: this unit gains a keyword for each upgraded building you own (tier -> keyword).</summary>
        public string GraftUnit;
        public Dictionary<int, string> GraftKeywords = new Dictionary<int, string>();
        public List<UnitMod> UnitMods = new List<UnitMod>();
        /// <summary>Unit price changes by unit name (The Grafter: Abomination -1).</summary>
        public Dictionary<string, int> UnitCostDelta = new Dictionary<string, int>();
        /// <summary>Building price changes by the unit it unlocks (The Grafter: Abomination building -2).</summary>
        public Dictionary<string, int> BuildingCostDelta = new Dictionary<string, int>();
        /// <summary>Faction building price changes (1 = Pairing I, 2 = Pairing II, 3 = unique): Witch King Pairing II +1.</summary>
        public Dictionary<int, int> FactionBuildingCostDelta = new Dictionary<int, int>();
        /// <summary>Extra building price changes by name (Archmagus: the Mages Guild's levels).</summary>
        public Dictionary<string, int> ExtraCostDelta = new Dictionary<string, int>();
        /// <summary>Brewmaster: the numbers on buffs your units give are this much higher.</summary>
        public int BuffBonus;
        /// <summary>Hexblade: at the start of each fight, this many of the enemy's first cards get Weak 1 and Vulnerable 1.</summary>
        public int HexStart;
        /// <summary>Inferno heroes (draft, 30 Dec): Wildfire, Gate opener, Conductor (see FightBonus).</summary>
        public bool Wildfire, GateOpener, Conductor;
        /// <summary>Dungeon and Fortress heroes (design draft 31 Dec, built 1 Jan): see FightBonus.</summary>
        public bool FirstBlood, MazeMinotaurs, BloodFrenzy, SuckingMud, FlyCloud;
        /// <summary>Not offered (a candidate set that is switched off: Mages placeholders vs concepts).</summary>
        public bool Disabled;
        /// <summary>
        /// A concept the user didn't approve (24 Dec: Tinker Brix, Golem Warden Orsk). Never offered, but kept in the list
        /// so the position judge's hero inputs keep their places.
        /// </summary>
        public bool Retired;

        /// <summary>Rules text with the current tunable numbers filled in.</summary>
        public string Text => Description
            .Replace("{gold}", GoldDelta >= 0 ? "+" + GoldDelta : GoldDelta.ToString())
            .Replace("{building}", SingleUnitBuildingExtra < 0 ? $"{-SingleUnitBuildingExtra} less" : $"{SingleUnitBuildingExtra} more").Replace("{t5}", SurchargeBase < 0 ? $"{-SurchargeBase} less" : $"{SurchargeBase} more").Replace("{t55}", SurchargeUpgrade < 0 ? $"{-SurchargeUpgrade} less" : $"{SurchargeUpgrade} more").Replace("{atk}", SingleUnitAttack.ToString()).Replace("{hp}", SingleUnitHealth.ToString()).Replace("{burn}", SingleUnitBurn.ToString());

        public override string ToString() => Name;
    }

    public static class Heroes
    {
        public static readonly IReadOnlyList<HeroDef> All = new List<HeroDef>
        {
            new HeroDef
            {
                Name = "Gwendalyn", Faction = "Humans", GoldDelta = -2, StartUnits = new[] { "Spearman", "Crossbowman" },
                EarlyGrowthUnits = new[] { "Priest" },
                Description = "Start with a Spearman and a Crossbowman (not the building) and {gold} gold. Priests' pool grows from the start of the game.",
            },
            new HeroDef
            {
                Name = "Arthur", Faction = "Humans", GoldDelta = 5,   // 1 Jan (user, b8): was 6
                EarlyGrowthUnits = new[] { "Knight", "Swordsman" }, BuildingsInOrder = true,
                Description = "Start with {gold} gold. Knights' and Swordsmen's pools grow from the start of the game. Buildings must be bought in tier order.",
            },
            new HeroDef
            {
                Name = "Marshal Edric", Faction = "Humans", GoldDelta = 0, MusterTiers = new[] { 1, 2, 3, 4 },
                Description = "Muster: whenever you build a T1, T2, T3 or T4 upgrade building, one of your units of that tier is upgraded free. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Thalia the Warden", Faction = "Elves", GoldDelta = 2,   // 1 Jan (user, b6): was 1
                WaystoneTiers = new[] { 3, 4 },
                Description = "Waystones: each round you buy a T3 or T4 unit, that pool ticks a round sooner (once per tier per round). Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Galadriel", Faction = "Elves", GoldDelta = 1, UpgradeBuildingAddsUnit = true,   // 29 Dec (user): -1; 31 Dec (user, run 89 n2): 0; 1 Jan (b6): 1
                Description = "Buying an upgraded building adds 1 unit to that tier's pool. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Smaug", Faction = "Elves", GoldDelta = 1,   // 31 Dec (user, run 89 n2): was -1; 1 Jan (b6): was 0
                SingleUnit = "Dragon", SingleUnitBuildingExtra = -2, SingleUnitBurn = 1,   // 29 Dec (user): +1 Burn per extra Dragon   // user, 26 Dec: 1 dearer (was -4), then 1 more that night
                UnitMods = { new UnitMod { Unit = "Dragon", Add = new[] { "Super Cleave" } } },
                Description = "Only ever 1 Dragon, and no Dragon upgrade building; the Dragon building costs {building}. Your Dragon has Super Cleave (keeps cleaving while it kills); buying another Dragon gives it +{atk} attack, +{hp} health and +{burn} Burn instead. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Grog", Faction = "Orcs", GoldDelta = 2, EarlyGrowthUnits = new[] { "Ogre", "Cave Troll" },
                UnitMods = { new UnitMod { Unit = "Ogre Rockthrower", Health = 1 }, new UnitMod { Unit = "Mountain Troll", Health = 1 } },
                Description = "Ogres' and Trolls' pools grow from the start of the game. Ogre Rockthrowers and Mountain Trolls +1 health. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Bob", Faction = "Orcs", GoldDelta = -2, UpgradeDiscount = true, EarlyGrowthUnits = new[] { "Warg Rider" },   // 29 Dec (user): -1
                UnitMods = { new UnitMod { Unit = "Warg Rider", Health = 1 } },
                Description = "Warg Riders +1 health, and their pool grows from the start of the game. Upgraded buildings cost 2 less for each lower-tier upgraded building you own. Pairing buildings and the unique building cost 1 less for each upgraded building you own. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Oluk the Bloodshaman", Faction = "Orcs", GoldDelta = -2, InjuredDamageBonus = 1,
                Description = "Bloodlust: your units deal +1 damage to enemies that are already injured. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "The Grafter", Faction = "Undead", GoldDelta = 2, GraftUnit = "Abomination",
                GraftKeywords = { [1] = "Shield", [3] = "Heavy 1", [4] = "Giant Slayer 1", [5] = "Reap" },
                UnitCostDelta = { ["Abomination"] = -1 }, BuildingCostDelta = { ["Abomination"] = -2 },
                Description = "Abominations cost 1 less and their building 2 less. Your Abominations gain a keyword for each upgraded building you own: T1.5 Shield, T3.5 Heavy 1, T4.5 Giant Slayer 1, T5.5 Reap. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Witch King", Faction = "Undead", GoldDelta = -1,
                UnitMods = { new UnitMod { Unit = "Wight", Add = new[] { "Horde" } }, new UnitMod { Unit = "Banshee", Add = new[] { "Horde" } } },
                FactionBuildingCostDelta = { [2] = 1 },   // 1 Jan (user, b7): Wights and Banshees no longer cost 1 more
                Description = "Wights and Banshees have Horde, and Pairing II costs 1 more. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Dracula", Faction = "Undead", GoldDelta = 2, EarlyGrowthUnits = new[] { "Reaper" }, SurchargeTier = 5, SurchargeBase = -1, SurchargeUpgrade = 9,   // tuned 23 Dec (overnight, measured with the Hard AI)
                UnitMods =
                {
                    new UnitMod { Unit = "Grim", Add = new[] { "Leech 1" }, Remove = new[] { "Revive" } },
                },
                Description = "Grims gain Leech 1 (heal themselves 1 after each attack) but lose Revive. Reapers' pool grows from the start of the game. The T5 building costs {t5} and the T5.5 building {t55}. Start with {gold} gold.",
            },
            // ---- Mages (24 Dec). Placeholders for tuning the faction first (no ability), then five concepts for the user to pick 3. ----
            new HeroDef { Name = "Apprentice Aldo", Faction = "Mages", Description = "Placeholder hero: no ability." },
            new HeroDef { Name = "Apprentice Bryn", Faction = "Mages", Description = "Placeholder hero: no ability." },
            new HeroDef { Name = "Apprentice Cato", Faction = "Mages", Description = "Placeholder hero: no ability." },
            new HeroDef
            {
                Name = "Archmagus Solenne", Faction = "Mages", GoldDelta = 2,   // 31 Dec (user, run 89 n4): was 3
                ExtraCostDelta = { ["Mages Guild"] = -2, ["Mages Guild II"] = -2, ["Mages Guild III"] = -2, ["Mages Guild IV"] = -2, ["Mages Guild V"] = -2 },
                Description = "Guild scholar: every level of the Mages Guild costs 2 less. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Tinker Brix", Faction = "Mages", Retired = true, GoldDelta = 1, StartUnits = new[] { "Gremlin" },
                UnitCostDelta = { ["Gremlin"] = -1, ["Master Gremlin"] = -1 },
                Description = "Gremlin swarm: start with a Gremlin; Gremlins and Master Gremlins cost 1 less. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Golem Warden Orsk", Faction = "Mages", Retired = true, GoldDelta = -3, MusterTiers = new[] { 2 },
                UnitMods = { new UnitMod { Unit = "Stone Golem", Health = 1 }, new UnitMod { Unit = "Iron Golem", Health = 1 } },
                Description = "Wall of stone: Stone and Iron Golems +1 health; building the Iron Golem building upgrades a Stone Golem free. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Hexblade Mirena", Faction = "Mages", GoldDelta = -1, HexStart = 2,   // 29 Dec (user): +1
                Description = "Hex: at the start of each fight, the enemy's first 2 cards get Weak 1 and Vulnerable 1. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Brewmaster Kael", Faction = "Mages", GoldDelta = 0, BuffBonus = 1,
                Description = "Potent brews: the buffs your units give are 1 stronger (Strengthen, Toughen, Haste and Sunder). Start with {gold} gold.",
            },
            // Inferno (user's design draft, 30 Dec): three of its four hero ideas; names are placeholders
            new HeroDef
            {
                Name = "Pyromancer Vesh", Faction = "Inferno", GoldDelta = -2, Wildfire = true,   // user, 30 Dec evening: -1 (runs 3-4: wins 62%), then -3 (packages: 65-72%); 31 Dec: -5 with Magog Sweep (300-game check: 54-56%), then -4 when Wildfire passed only Burn 1 (Vesh 36% at -5, 39% at -4), then -2 (user, 31 Dec ~10:40)
                Description = "Wildfire: when a burning enemy dies, another random enemy gets Burn 1. Start with {gold} gold.",
            },
            new HeroDef
            {
                // user, 31 Dec: the Pit line summons instead of shielding (was Gate opener: the first summon each fight went to the front)
                Name = "Gatewarden Azkal", Faction = "Inferno", GoldDelta = 0,
                UnitMods =
                {
                    new UnitMod { Unit = "Pit Fiend", Add = new[] { "Summons Imp" }, Remove = new[] { "Shield", "Fire Shield" } },
                    new UnitMod { Unit = "Pit Lord", Add = new[] { "Summons Familiar" }, Remove = new[] { "Shield", "Fire Shield" } },
                },
                Description = "Hellgates: your Pit Fiends summon Imps and your Pit Lords summon Familiars, but they lose Shield and Fire Shield. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Conductor Maleth", Faction = "Inferno", GoldDelta = 0, Conductor = true,
                Description = "Conductor: your first summoner of each tier skips its first cooldown. Start with {gold} gold.",
            },
            // Dungeon and Fortress (design draft, 31 Dec; built 1 Jan). Last, so the other heroes keep their places.
            new HeroDef
            {
                Name = "Nightblade Ysra", Faction = "Dungeon", GoldDelta = 2, FirstBlood = true,   // 1 Jan (user, h1): gold was 0
                Description = "First blood: your units' First Strike hits apply Vulnerable 1. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Mazewarden Torvak", Faction = "Dungeon", GoldDelta = 0, MazeMinotaurs = true,
                Description = "Lost in the maze: while a unit that retreated is waiting in your deck, your Minotaurs, Evil Eyes and Dread Eyes have +1 attack. Start with {gold} gold.",   // 1 Jan (user): the T3 line too, gold stays +0
            },
            new HeroDef
            {
                Name = "Tunneller Grix", Faction = "Dungeon", GoldDelta = -3,   // 1 Jan (user, h1): was 0
                UnitMods = { new UnitMod { Unit = "Troglodyte", Add = new[] { "Retreat" } }, new UnitMod { Unit = "Deep Troglodyte", Add = new[] { "Retreat" } } },
                Description = "Sappers: your Troglodytes have Retreat. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Warlord Gorrak", Faction = "Fortress", GoldDelta = 1, BloodFrenzy = true,   // 1 Jan (user, h2): gold was 0
                Description = "Blood frenzy: the first time one of your units enrages each fight, all your other Enrage units on the table do too. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Bogwitch Tazma", Faction = "Fortress", GoldDelta = -1, SuckingMud = true,   // 1 Jan (user, h2): gold was 0
                Description = "Sucking mud: an enemy that attacks one of your Taunt units gets Weak 1. Start with {gold} gold.",
            },
            new HeroDef
            {
                Name = "Flykeeper Ossa", Faction = "Fortress", GoldDelta = -1, FlyCloud = true,   // 1 Jan (user, h2): gold was 0
                Description = "Cloud of flies: when one of your Flies applies Weak, one other random enemy gets Weak 1 too. Start with {gold} gold.",
            },
        };

        public static IEnumerable<HeroDef> For(string faction) => All.Where(h => h.Faction == faction && !h.Disabled && !h.Retired);

        /// <summary>
        /// The Mages' heroes in play (24 Dec): "trivial" = three placeholders with no ability (for tuning the faction before
        /// heroes), "concepts" = the five hero ideas being tested, for the user to choose three.
        /// </summary>
        public static void UseMagesHeroes(string set)
        {
            foreach (var h in All.Where(h => h.Faction == "Mages"))
                h.Disabled = set == "trivial" ? !h.Name.StartsWith("Apprentice") : h.Name.StartsWith("Apprentice");
        }

        static Heroes() => UseMagesHeroes("concepts");
        public static HeroDef Named(string name) => All.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Tuning: "Arthur.gold=3", "Gwendalyn.gold=-4", "Smaug.building=2", "Smaug.atk=2", "Smaug.hp=3".</summary>
        public static void Set(string setting)
        {
            var parts = setting.Split('=');
            var key = parts[0].Trim().Split('.');
            var hero = Named(key[0]) ?? throw new ArgumentException("No hero " + key[0]);
            int v = int.Parse(parts[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
            switch (key[1].ToLowerInvariant())
            {
                case "gold": hero.GoldDelta = v; break;
                case "building": hero.SingleUnitBuildingExtra = v; break;
                case "atk": hero.SingleUnitAttack = v; break;
                case "hp": hero.SingleUnitHealth = v; break;
                case "burn": hero.SingleUnitBurn = v; break;
                case "base": hero.SurchargeBase = v; break;        // Dracula.base = x (T5 building)
                case "upgrade": hero.SurchargeUpgrade = v; break;  // Dracula.upgrade = y (T5.5 building)
                case "order": hero.BuildingsInOrder = v != 0; break; // Arthur.order=0: experiment without the build-order rule
                case "guild": foreach (var g in Extras.GuildLevels) hero.ExtraCostDelta[g] = v; break;   // Archmagus: each Guild level +v
                case "buff": hero.BuffBonus = v; break;
                case "hex": hero.HexStart = v; break;
                default: throw new ArgumentException("Unknown hero setting " + setting);
            }
        }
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
        public bool MysticWatch, Compass, ScrollOfAttack, HolyWater, Shroud, TowerShield;
        /// <summary>Prototypes (27 Dec): what the item does to its owner's fights (start-of-fight debuffs and the like).</summary>
        public Action<Hommage.Core.Combat.FightBonus> FightEffect;
        public List<UnitMod> UnitMods = new List<UnitMod>();
        /// <summary>Graveyard upgrades (28 Dec): the price in corpses (0 for items).</summary>
        public int Corpses;

        public override string ToString() => Name;
    }

    /// <summary>
    /// The Graveyard's permanent upgrades (user, 28 Dec), bought with corpses, one of each. They are owned like items (so
    /// fights, the AI's values and the judge treat them alike) but never offered in item rounds or by the merchant.
    /// Every one (35-60 corpses since 29 Dec) needs both corpse buildings: each holds 30.
    /// </summary>
    public static class GraveyardUpgrades
    {
        static UnitMod U(string unit, int attack = 0, int health = 0, params string[] add) => new UnitMod { Unit = unit, Attack = attack, Health = health, Add = add };

        public static readonly IReadOnlyList<ItemDef> All = new List<ItemDef>
        {
            new ItemDef { Name = "Thick Bones", Corpses = 35, UnitMods = { U("Skeleton", 0, 1), U("Skeleton Warrior", 0, 1) }, Description = "Skeletons and Skeleton Warriors +1 health." },
            new ItemDef { Name = "Bone Blades", Corpses = 45, UnitMods = { U("Skeleton", 0, 0, "First Strike 1"), U("Skeleton Warrior", 0, 0, "First Strike 1") }, Description = "Skeletons and Skeleton Warriors gain First Strike 1." },
            new ItemDef { Name = "Stitched Flesh", Corpses = 45, UnitMods = { U("Zombie", 0, 1), U("Abomination", 0, 1) }, Description = "Zombies and Abominations +1 health." },
            new ItemDef { Name = "Dark Rites", Corpses = 45, UnitMods = { U("Lich", 1), U("Demilich", 1) }, Description = "Liches and Demiliches +1 attack." },
            new ItemDef { Name = "Dead Eyes", Corpses = 50, UnitMods = { U("Wight", 0, 0, "Hunter", "Giant Slayer 1"), U("Banshee", 0, 0, "Hunter", "Giant Slayer 1") }, Description = "Wights and Banshees gain Hunter and Giant Slayer 1." },
            new ItemDef { Name = "Honed Scythes", Corpses = 60, UnitMods = { U("Reaper", 1, 1), U("Grim", 1, 1) }, Description = "Reapers and Grims +1 attack and +1 health." },
        };

        public static ItemDef Named(string name) => All.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public static class Items
    {
        static UnitMod T(int tier, int attack = 0, int health = 0, params string[] add) => new UnitMod { Tier = tier, Attack = attack, Health = health, Add = add };

        public static readonly IReadOnlyList<ItemDef> All = new List<ItemDef>
        {
            // T1 (round 4)
            new ItemDef { Name = "Golden Goose", Tier = 1, IncomeBonus = 1, Description = "+1 gold per turn." },
            new ItemDef { Name = "Whetstone", Tier = 1, UnitMods = { T(1, 0, 0, "Pierce", "Rally 1") }, Description = "Your T1 units gain Pierce, and +1 attack on their next attack once your deck runs out." },
            new ItemDef { Name = "Tree of Plenty", Tier = 1, Cycle = { [2] = 2 }, PoolNow = { [2] = 1 }, Description = "Your T2 pool grows every 2 rounds instead of 3, and gains 1 now." },
            // debuffs and Immune outside the Mages (user, 27 Dec: S211, S212, S248)
            new ItemDef { Name = "Hexing Charm", Tier = 1, UnitMods = { T(1, 0, 0, "Applies Weak 1") }, Description = "Your T1 units gain Applies Weak 1." },
            new ItemDef { Name = "Smoke Bombs", Tier = 1, FightEffect = b => b.Cast(3, 2, 3, RangedCard), Description = "At the start of each fight, the enemy's first 3 Ranged or Half-Ranged cards get Blind 2 (not ranged for their next 2 turns)." },   // user, 30 Dec: Blind 2
            new ItemDef { Name = "Talisman of Resolve", Tier = 1, FightEffect = b => b.FirstCardImmune = true, Description = "The first card you play each fight has Immune 1." },
            new ItemDef { Name = "Golden Compass", Tier = 1, Compass = true, Description = "Buildings other than unit and economy buildings cost 1 less. Upgrade buildings cost 1 less for each of those you own (the Mages Guild counts once)." },   // user, 28 Dec
            // T2 (round 8)
            new ItemDef { Name = "Elven Bread", Tier = 2, Cycle = { [3] = 3 }, PoolNow = { [3] = 2 }, Description = "Your T3 pool grows every 3 rounds instead of 4, and gains 2 now." },
            new ItemDef { Name = "Mystic Watch", Tier = 2, MysticWatch = true, Description = "Tick all your pools by 1, by 1 more where the upgraded building is built; otherwise tick 1 when you build it." },
            new ItemDef { Name = "Scroll of Attack", Tier = 2, ScrollOfAttack = true, Description = "When your deck runs out, your first 3 units gain +1 attack for their next attack." },   // S258: was all units
            new ItemDef { Name = "Gold Pile", Tier = 2, GoldNow = 8, Description = "Gain 8 gold." },
            new ItemDef { Name = "Caltrops", Tier = 2, FightEffect = b => b.Cast(4, 2, 3, FastCard), Description = "At the start of each fight, the enemy's first 3 Flying or Mounted cards get Slow 2 (not flying or mounted for their next 2 turns)." },   // S213; user, 30 Dec: Slow 2
            new ItemDef { Name = "Dragonbane", Tier = 2, UnitMods = { T(2, 0, 0, "Giant Slayer 1"), T(3, 0, 0, "Giant Slayer 1") }, Description = "Your T2 and T3 units gain Giant Slayer 1 (+1 attack against tier 5 units)." },
            // T3 (round 12)
            new ItemDef { Name = "Cornucopia", Tier = 3, Cycle = { [4] = 4, [5] = 5 }, PoolNow = { [4] = 1 }, Description = "Your T4 pool gains 1 now, and your T4 and T5 pools grow every 4 and 5 rounds instead of 5 and 6." },   // S260
            new ItemDef { Name = "Holy Water", Tier = 3, HolyWater = true, Description = "When you play the last card of your deck, heal all your units 1." },
            new ItemDef { Name = "Golden Fleece", Tier = 3, FightEffect = b => b.Buff(1, 1, 99, d => d.Tier == 2), Description = "Your T2 units start each fight with Toughen 1 (1 more armor against the next hit)." },   // S259: was +1 health
            new ItemDef { Name = "Gold Pouch", Tier = 3, IncomeBonus = 3, Description = "+3 gold per turn." },
            new ItemDef { Name = "Amulet of Warding", Tier = 3, ExcludedFaction = "Orcs", UnitMods = { T(4, 0, 0, "Immune 1") }, Description = "Your T4 units gain Immune 1." },   // S218
            new ItemDef { Name = "Sun Banner", Tier = 3, ExcludedFaction = "Elves", UnitMods = { T(5, 0, 0, "Immune 1") }, Description = "Your T5 units gain Immune 1." },   // S245
            new ItemDef { Name = "Watchtower", Tier = 3, Cycle = { [3] = 3, [4] = 4 }, PoolNow = { [3] = 1, [4] = 1 }, Description = "Your T3 and T4 pools gain 1 now and grow a round sooner (every 3 and 4 rounds)." },
            // T4 (round 16)
            new ItemDef { Name = "Getafixian Potion", Tier = 4, UnitMods = { T(1, 1, 0) }, Description = "Your T1 units gain +1 attack." },   // S256: was +1 health and First Strike 1
            new ItemDef { Name = "Golden Helm", Tier = 4, ExcludedFaction = "Humans", UnitMods = { T(4, 0, 0, "Spear"), T(5, 0, 0, "Spear") }, Description = "Your T4 and T5 units gain Spear." },   // S257 option A (B: --golden-helm-b)
            new ItemDef { Name = "Arcane Focus", Tier = 4, ExcludedFaction = "Mages", UnitMods = { T(4, 0, 0, "Advanced Magical Attack") }, Description = "Your T4 units gain Advanced Magical Attack." },   // S278
            new ItemDef { Name = "Great Attractor", Tier = 4, ExcludedFaction = "Undead", UnitMods = { T(3, 0, 0, "Horde") }, Description = "Your T3 units gain Horde." },
            new ItemDef { Name = "Big Axe", Tier = 4, ExcludedFaction = "Orcs", UnitMods = { T(1, 0, 0, "Heavy 1"), T(2, 0, 0, "Wound"), T(3, 0, 0, "Sweep"), T(4, 0, 0, "Cleave") }, Description = "Your T1 units gain Heavy 1, T2 units Wound, T3 units Sweep, T4 units Cleave." },
            new ItemDef { Name = "Tower Shield", Tier = 4, TowerShield = true, Description = "Your T1-T4 units take 1 less damage from tier 5 attackers." },
            new ItemDef { Name = "Ironshield", Tier = 4, ExcludedFaction = "Elves", UnitMods = { T(2, 0, 2) }, Description = "Your T2 units gain +2 health." },
            // T5 (round 20)
            new ItemDef { Name = "Terracotta Army", Tier = 5, PoolNow = { [1] = 4, [2] = 3, [3] = 2, [4] = 1 }, Description = "Your pools gain T1 +4, T2 +3, T3 +2, T4 +1." },
            new ItemDef { Name = "Gold Mountain", Tier = 5, GoldNow = 30, Description = "Gain 30 gold." },   // S263: was 25
            new ItemDef { Name = "Shroud of Turin", Tier = 5, Shroud = true, Description = "When you play the last card of your deck, Revive 2 all your units." },
            new ItemDef { Name = "Spear of Damocles", Tier = 5, UnitMods = { T(2, 0, 0, "Spear"), T(3, 0, 0, "Spear") }, Description = "Your T2 and T3 units gain Spear." },
        };

        public static IEnumerable<ItemDef> Offerable(int tier, string faction) => Pool.Where(i => i.Tier == tier && i.ExcludedFaction != faction);
        public static ItemDef Named(string name) => Pool.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Simulator test --golden-helm-b (S257, 27 Dec): option B, your T5 units gain Spear and +1 health (in the game: T4 and T5 Spear).</summary>
        public static void GoldenHelmOptionB()
        {
            var g = Named("Golden Helm");
            g.UnitMods.Clear();
            g.UnitMods.Add(T(5, 0, 1, "Spear"));
            g.Description = "Your T5 units gain Spear and +1 health.";
        }

        /// <summary>Simulator switch --proto-items (27 Dec): the prototype items offered too ("all" or a list of names).</summary>
        public static HashSet<string> PrototypesOn;
        /// <summary>Every item that can be offered: All, plus the prototypes switched on.</summary>
        public static IEnumerable<ItemDef> Pool => PrototypesOn == null ? All
            : All.Concat(Prototypes.Where(i => PrototypesOn.Contains("all") || PrototypesOn.Contains(i.Name)));

        static bool RangedCard(UnitDef d) => d.Ranged || d.HalfRanged;
        static bool FastCard(UnitDef d) => d.Flying || d.Mounted;

        /// <summary>Prototype items (simulator only, --proto-items): none at the moment. Not in All, so the Hard AI's judge inputs keep their places.</summary>
        public static readonly IReadOnlyList<ItemDef> Prototypes = new List<ItemDef>
        {
        };
    }
}
