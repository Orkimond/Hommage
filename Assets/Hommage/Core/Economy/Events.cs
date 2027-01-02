using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    /// <summary>What happens at the start of a round besides income (user's round 5-6 answers, 23 Dec 2026).</summary>
    public enum RoundEvent { None, Item, Merchant, Camp }

    /// <summary>What a round of the calendar holds (the in-game calendar, user 26 Dec). One per round, in Game.BeginRound's order.</summary>
    public enum CalendarSlot { Nothing, Camp, Merchant, Battlefield, Items, Daily }

    /// <summary>
    /// The event calendar (user, 23 Dec): mercenary camps in rounds 2, 10 and 18 (T1.5, T3.5 and T5.5 strength),
    /// the Travelling Merchant in rounds 6 and 14, items every 4th round as before. An event replaces the daily modifier.
    /// </summary>
    public static class Calendar
    {
        public static readonly IReadOnlyDictionary<int, int> CampRounds = new Dictionary<int, int> { [2] = 1, [10] = 3, [18] = 5 };
        public static readonly IReadOnlyList<int> MerchantRounds = new[] { 6, 14 };

        public static RoundEvent EventAt(int round, GameRules rules)
        {
            int interval = Math.Max(1, rules.ItemInterval);
            if (rules.UseItems && round % interval == 0 && round / interval >= 1 && round / interval <= 5) return RoundEvent.Item;
            if (!rules.UseEvents) return RoundEvent.None;
            if (CampRounds.ContainsKey(round)) return RoundEvent.Camp;
            if (MerchantRounds.Contains(round)) return RoundEvent.Merchant;
            return RoundEvent.None;
        }

        /// <summary>Tier of the mercenaries at a camp round (1, 3 or 5: shown as T1.5, T3.5, T5.5), or 0.</summary>
        public static int CampTier(int round) => CampRounds.TryGetValue(round, out int t) ? t : 0;

        /// <summary>
        /// What round <paramref name="round"/> holds, as Game.BeginRound decides it: a camp or the merchant, else a new
        /// battlefield (which replaces the daily event), else an item offer, else a random daily event (none in round 1).
        /// </summary>
        public static CalendarSlot Slot(int round, GameRules rules)
        {
            var e = EventAt(round, rules);
            if (e == RoundEvent.Camp) return CalendarSlot.Camp;
            if (e == RoundEvent.Merchant) return CalendarSlot.Merchant;
            if (rules.UseBattlefields && Battlefields.StartRounds.Contains(round)) return CalendarSlot.Battlefield;
            if (e == RoundEvent.Item) return CalendarSlot.Items;
            return rules.UseModifiers && round >= 2 ? CalendarSlot.Daily : CalendarSlot.Nothing;
        }

        /// <summary>Item tier offered in an item round (1-5), or 0.</summary>
        public static int ItemTier(int round, GameRules rules)
        {
            int interval = Math.Max(1, rules.ItemInterval);
            return round % interval == 0 && round / interval >= 1 && round / interval <= 5 ? round / interval : 0;
        }
    }

    /// <summary>A fight modifier that lasts several rounds (user, 23 Dec).</summary>
    public sealed class BattlefieldDef
    {
        public string Name { get; }
        public string Description { get; }
        public Action<FightBonus> FightEffect { get; }
        public BattlefieldDef(string name, string description, Action<FightBonus> effect) { Name = name; Description = description; FightEffect = effect; }
        public override string ToString() => Name;
    }

    /// <summary>
    /// Battlefields (user, 23 Dec): one starts in rounds 3, 7, 11 and 15 and lasts 3 rounds, drawn at random without repeats.
    /// The fight modifiers move here from the daily bank, so daily modifiers become economy-only.
    /// </summary>
    public static class Battlefields
    {
        public static readonly IReadOnlyList<int> StartRounds = new[] { 3, 7, 11, 15 };
        public const int Duration = 3;

        public static readonly IReadOnlyList<BattlefieldDef> All = new List<BattlefieldDef>
        {
            new BattlefieldDef("Drill", "T3-T4 units +1 health", b => { b.TierHealth = 1; b.TierHealthMin = 3; b.TierHealthMax = 4; }),   // S269: was T2-T4
            new BattlefieldDef("Fresh Recruits", "units bought this round +1 health", b => b.FreshRecruits = true),
            new BattlefieldDef("Narrow Pass", "Ranged units can only target the front 3 enemies, like Flying units", b => b.NarrowPass = true),
            new BattlefieldDef("Open Plains", "Mounted and Flying units +1 attack on their first attack", b => b.OpenPlains = true),
            new BattlefieldDef("Old Forest", "Ranged units +1 health", b => b.OldForest = true),
            new BattlefieldDef("Marsh", "Mounted units -1 attack", b => b.Marsh = true),
            new BattlefieldDef("River Ford", "each side's first card +2 health", b => b.RiverFord = true),
            // user, 27 Dec (S235, S237, S238): debuffs for both sides; Immune units resist them. War Drums removed (S268).
            new BattlefieldDef("Cursed Ground", "each side's first 3 cards start the fight Weak 1", b => b.Cast(0, 1, 3)),
            new BattlefieldDef("Fog", "each side's first 3 Ranged or Half-Ranged cards start the fight with Blind 1", b => b.Cast(3, 1, 3, d => d.Ranged || d.HalfRanged)),
            new BattlefieldDef("Mire", "each side's first 3 Flying or Mounted cards start the fight with Slow 1", b => b.Cast(4, 1, 3, d => d.Flying || d.Mounted)),
        };

        public static BattlefieldDef Named(string name) => Pool.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Simulator switch --proto-fields (27 Dec): the prototype battlefields drawn too ("all" or a list of names).</summary>
        public static HashSet<string> PrototypesOn;
        public static IEnumerable<BattlefieldDef> Pool => PrototypesOn == null ? All
            : All.Concat(Prototypes.Where(b => PrototypesOn.Contains("all") || PrototypesOn.Contains(b.Name)));

        /// <summary>Prototype battlefields (simulator only, --proto-fields): none at the moment. Not in All (the judge's inputs).</summary>
        public static readonly IReadOnlyList<BattlefieldDef> Prototypes = new List<BattlefieldDef>
        {
        };
    }

    /// <summary>
    /// Neutral mercenaries (user's round 6 list, 23 Dec). Four per camp tier; a camp offers each player 2 of its 4, and a player
    /// hires at most one. Mercenaries have no building and no bank, are never paired or upgraded, and count as their tier
    /// (T1.5 = tier 1) for tier effects such as items and Drill. Prices and stats are tunable (see <see cref="Set"/>).
    /// </summary>
    public static class Mercenaries
    {
        sealed class Spec { public string Name; public int Tier, Cost, Attack, Health; public string[] Keywords; }

        // user, 30 Dec (run 77's mercenary report, approved in the reports doc): Nomad Outriders 4, Shieldbearer 5, Hedge Witch 3,
        // Fire Mephit 3 health, Dwarven Ballista 5, Siege Breaker 7, Witch Doctor 5, Hill Giant 11, Steel Golem 15, Hydra 12, Medusa 11;
        // that evening (run 79's report): Steel Golem 16, Fire Elemental 11
        static readonly List<Spec> specs = new List<Spec>
        {
            // Round 2 camp (T1.5); user, 23 Dec: each 1 cheaper so a hire is always affordable (see GameRules.IncomeRange, round 2)
            new Spec { Name = "Nomad Outriders", Tier = 1, Cost = 4, Attack = 2, Health = 3, Keywords = new[] { "Mounted", "First Strike 1" } },
            new Spec { Name = "Shieldbearer", Tier = 1, Cost = 5, Attack = 1, Health = 4, Keywords = new[] { "Armor 1", "Taunt" } },   // S264: was 1/5
            new Spec { Name = "Field Surgeon", Tier = 1, Cost = 3, Attack = 0, Health = 3, Keywords = new[] { "Ranged", "Heal 2" } },
            new Spec { Name = "Gargoyle", Tier = 1, Cost = 4, Attack = 2, Health = 2, Keywords = new[] { "Flying", "Armor 1", "Immune 1" } },
            new Spec { Name = "Flail Swinger", Tier = 1, Cost = 3, Attack = 1, Health = 4, Keywords = new[] { "Sweep" } },   // user, 25 Dec (S183); 27 Dec (S266): was 4 gold, 1/3
            // debuffs, Wound and Immune for everyone (user, 27 Dec: S224-S233)
            new Spec { Name = "Hedge Witch", Tier = 1, Cost = 3, Attack = 1, Health = 3, Keywords = new[] { "Ranged", "Applies Weak 1" } },
            new Spec { Name = "Fire Mephit", Tier = 1, Cost = 3, Attack = 1, Health = 3, Keywords = new[] { "Flying", "Applies Burn 1" } },
            // Round 10 camp (T3.5)
            new Spec { Name = "Dwarven Ballista", Tier = 3, Cost = 5, Attack = 2, Health = 4, Keywords = new[] { "Ranged", "Pierce", "Skyhunter 2", "Immune 1" } },
            new Spec { Name = "Siege Breaker", Tier = 3, Cost = 7, Attack = 3, Health = 5, Keywords = new[] { "Heavy 1", "Breaker" } },
            new Spec { Name = "Battle Mage", Tier = 3, Cost = 7, Attack = 3, Health = 4, Keywords = new[] { "Ranged", "Sweep" } },
            new Spec { Name = "Dwarven Chain Shooter", Tier = 3, Cost = 6, Attack = 1, Health = 5, Keywords = new[] { "Ranged", "Attacks 2", "Pierce", "Sweep" } },
            new Spec { Name = "Witch Doctor", Tier = 3, Cost = 5, Attack = 2, Health = 4, Keywords = new[] { "Ranged", "Magical Attack" } },
            new Spec { Name = "Basilisk", Tier = 3, Cost = 6, Attack = 2, Health = 6, Keywords = new[] { "Applies Slow 2", "Applies Vulnerable 1" } },   // user, 30 Dec: Slow 2
            new Spec { Name = "Inquisitor", Tier = 3, Cost = 7, Attack = 3, Health = 5, Keywords = new[] { "Immune 1", "Applies Weak 1" } },
            new Spec { Name = "Plague Bearer", Tier = 3, Cost = 6, Attack = 2, Health = 4, Keywords = new[] { "Wound", "Applies Burn 1" } },
            // Round 18 camp (T5.5)
            new Spec { Name = "Hill Giant", Tier = 5, Cost = 11, Attack = 5, Health = 10, Keywords = new[] { "Heavy" } },   // S267: was 5/8
            new Spec { Name = "Wyvern", Tier = 5, Cost = 13, Attack = 3, Health = 6, Keywords = new[] { "Flying", "Attacks 2", "Harass", "Wound" } },
            new Spec { Name = "Steel Golem", Tier = 5, Cost = 16, Attack = 3, Health = 9, Keywords = new[] { "Armor 2", "Taunt", "Immune 1" } },
            new Spec { Name = "Oliphaunt", Tier = 5, Cost = 12, Attack = 4, Health = 7, Keywords = new[] { "Half-Ranged", "Sweep" } },
            new Spec { Name = "Chimera", Tier = 5, Cost = 12, Attack = 3, Health = 8, Keywords = new[] { "Cleave", "Wound", "Enrage" } },
            new Spec { Name = "Fire Elemental", Tier = 5, Cost = 11, Attack = 4, Health = 6, Keywords = new[] { "Immune 1", "Applies Burn 2" } },
            new Spec { Name = "Medusa", Tier = 5, Cost = 11, Attack = 3, Health = 6, Keywords = new[] { "Ranged", "Applies Slow 2", "Applies Vulnerable 2" } },   // user, 30 Dec: Slow 2
        };

        /// <summary>Prototype mercenaries (simulator only, --proto-mercs "all" or names): none at the moment.</summary>
        static readonly List<Spec> prototypes = new List<Spec>
        {
        };
        public static HashSet<string> PrototypesOn;

        static List<UnitDef> all;

        /// <summary>Every mercenary card (Faction "Mercenary", tier 1/3/5 shown as T1.5/T3.5/T5.5).</summary>
        public static IReadOnlyList<UnitDef> All => all ??= specs.Concat(prototypes.Where(s => PrototypesOn != null && (PrototypesOn.Contains("all") || PrototypesOn.Contains(s.Name)))).Select(s =>
            new UnitDef(s.Name, UnitDef.MercenaryFaction, s.Tier, true, s.Cost, s.Attack, s.Health, s.Keywords)).ToList();

        public static IEnumerable<UnitDef> ForTier(int tier) => All.Where(u => u.Tier == tier);
        public static UnitDef Named(string name) => All.FirstOrDefault(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Tuning: "Hill Giant.cost=19", "Wyvern.hp=7", "Gargoyle.atk=3". Rebuilds the cards (do it before games start).</summary>
        public static void Set(string setting)
        {
            int eq = setting.IndexOf('='), dot = setting.LastIndexOf('.', eq < 0 ? setting.Length - 1 : eq);
            if (eq < 0 || dot < 0) throw new FormatException($"mercenary setting '{setting}' should look like Name.cost=9");
            string name = setting.Substring(0, dot).Trim(), field = setting.Substring(dot + 1, eq - dot - 1).Trim().ToLowerInvariant();
            int value = int.Parse(setting.Substring(eq + 1).Trim(), CultureInfo.InvariantCulture);
            var s = specs.Concat(prototypes).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new FormatException($"no mercenary '{name}'");
            switch (field)
            {
                case "cost": s.Cost = value; break;
                case "atk": case "attack": s.Attack = value; break;
                case "hp": case "health": s.Health = value; break;
                default: throw new FormatException($"mercenary field '{field}' (use cost, atk or hp)");
            }
            all = null;
        }
    }

    /// <summary>One item on the Travelling Merchant's table for one player.</summary>
    public sealed class MerchantOffer
    {
        public ItemDef Item;
        public int Price;
        /// <summary>+1 = short supply, -1 = on sale, 0 = normal price.</summary>
        public int Adjustment;
        public string Label => Adjustment > 0 ? "short supply" : Adjustment < 0 ? "on sale" : null;
    }

    /// <summary>
    /// The Travelling Merchant (user, 23 Dec): 3 items each player may use and doesn't own, of tiers up to the next item
    /// round's tier; one at +1 (short supply), one at -1 (on sale). Buy at most one. Prices per tier in GameRules.MerchantPrices.
    /// </summary>
    public static class Merchant
    {
        public const int OfferSize = 3;

        /// <summary>The highest item tier on sale in this round: the tier of the next item round.</summary>
        public static int MaxTier(int round, GameRules rules)
        {
            int interval = Math.Max(1, rules.ItemInterval);
            return Math.Min(5, round / interval + 1);
        }

        public static int BasePrice(GameRules rules, int tier) =>
            rules.MerchantPrices.TryGetValue(tier, out int p) ? p : 6 + 4 * (tier - 1);

        /// <summary>A campaign map's set merchant (2 Jan): its items that this side's faction can have and doesn't own; the
        /// first on sale, the second in short supply.</summary>
        public static MerchantOffer[] SetOffer(PlayerState p, IEnumerable<string> names, GameRules rules)
        {
            var offer = names.Select(n => rules.Map?.Item(n) ?? Items.Named(n))
                .Where(i => i != null && (i.ExcludedFaction != p.Faction.Name || (rules.Map?.ItemOverrides.ContainsKey(i.Name) ?? false)) && !p.Items.Any(x => x.Name == i.Name))
                .Select(i => new MerchantOffer { Item = i }).ToList();
            if (offer.Count > 0) offer[0].Adjustment = -1;
            if (offer.Count > 1) offer[1].Adjustment = 1;
            foreach (var o in offer) o.Price = Math.Max(1, BasePrice(rules, o.Item.Tier) + o.Adjustment);
            return offer.ToArray();
        }

        public static MerchantOffer[] Offer(PlayerState p, int round, GameRules rules, Sim.SeededRng rng)
        {
            int max = MaxTier(round, rules);
            var pool = Items.Pool.Where(i => i.Tier <= max && i.ExcludedFaction != p.Faction.Name && !p.Items.Contains(i)).ToList();
            var offer = new List<MerchantOffer>();
            while (offer.Count < OfferSize && pool.Count > 0)
            {
                int k = rng.Next(pool.Count);
                offer.Add(new MerchantOffer { Item = pool[k] });
                pool.RemoveAt(k);
            }
            // One random item is short supply (+1), another on sale (-1).
            var order = Enumerable.Range(0, offer.Count).ToList();
            rng.Shuffle(order);
            if (order.Count > 0) offer[order[0]].Adjustment = 1;
            if (order.Count > 1) offer[order[1]].Adjustment = -1;
            foreach (var o in offer) o.Price = Math.Max(1, BasePrice(rules, o.Item.Tier) + o.Adjustment);
            return offer.ToArray();
        }
    }

    /// <summary>A building outside the unit lines and the Pairing/unique buildings (user's round 6 answers, 23 Dec).</summary>
    public sealed class ExtraDef
    {
        public string Name, Description;
        /// <summary>Only this faction can build it (null: everyone).</summary>
        public string Faction;
        /// <summary>Needs this extra building first (Workshop machines, potions).</summary>
        public string Requires;
        public int DefaultCost;
        /// <summary>A potion: bought for one fight, again each round.</summary>
        public bool Potion;
        /// <summary>A Workshop machine (user, 30 Dec): can be bought again and again, each one 1 gold dearer than the last for
        /// every one of its kind you already have.</summary>
        public bool Machine;
        /// <summary>Economy buildings on test (Market, Treasury): only with GameRules.UseEconomyBuildings.</summary>
        public bool EconomyTest;
        /// <summary>
        /// A faction's economy building (user, 26 Dec): +1 gold per turn and a unique effect (Money Lender, Bank, Organ Harvester,
        /// Mine, Crystal Cavern). With the extra buildings, unless GameRules.UseFactionEconomy is off.
        /// </summary>
        public bool FactionEconomy;
        public override string ToString() => Name;
    }

    /// <summary>
    /// Humans' Workshop (Ballista, First Aid Tent, Catapult), Elves' Tree of Life, Orcs' Potion Tent and potions,
    /// Undead's Graveyard, everyone's Recruiting Hall, and the Market and Treasury on test. Prices: GameRules.ExtraCosts.
    /// </summary>
    public static class Extras
    {
        public const string Workshop = "Workshop", Ballista = "Ballista", FirstAidTent = "First Aid Tent", Catapult = "Catapult",
            TreeOfLife = "Tree of Life", PotionTent = "Potion Tent", Bloodlust = "Potion of Bloodlust", Bigness = "Potion of Bigness",
            Bravery = "Potion of Bravery", Resistance = "Potion of Resistance", Graveyard = "Graveyard", RecruitingHall = "Recruiting Hall", Market = "Market", Treasury = "Treasury",
            MagesGuild = "Mages Guild",
            MoneyLender = "Money Lender", Bank = "Bank", OrganHarvester = "Organ Harvester", Mine = "Mine", CrystalCavern = "Crystal Cavern",
            BoneMasonry = "Bone Masonry", MercenaryGuild = "Mercenary Guild",
            BrimstoneVents = "Brimstone Vents",   // Inferno (draft, 30 Dec)
            SoulExchange = "Soul Exchange",       // Inferno's economy building, for testing (user, 30 Dec)
            Tunnels = "Tunnels", DenOfThieves = "Den of Thieves",   // Dungeon (design draft 31 Dec, built 1 Jan); the Den is Fortress's since 2 Jan
            ScarPit = "Scar Pit",                                   // Fortress
            TreeOfLearning = "Tree of Learning";                    // Elves (user, 2 Jan): was Fortress's Toll Causeway

        /// <summary>Inferno's Brimstone Vents levels in order (each needs the one before).</summary>
        public static readonly string[] VentLevels = { BrimstoneVents, BrimstoneVents + " II", BrimstoneVents + " III" };   // 28 Dec: Bone Masonry and the Guild replace the Organ Harvester and the Mine

        /// <summary>The Mages Guild's levels in order (each needs the one before).</summary>
        public static readonly string[] GuildLevels = { MagesGuild, MagesGuild + " II", MagesGuild + " III", MagesGuild + " IV", MagesGuild + " V" };

        /// <summary>
        /// Tuning: the Guild's prices as an arithmetic progression (user, 24 Dec): level 1 costs <paramref name="first"/>,
        /// each further level <paramref name="step"/> more (5/6/7/8/9 = first 5, step 1).
        /// </summary>
        public static void SetGuildCosts(int first, int step)
        {
            for (int i = 0; i < GuildLevels.Length; i++) GameRules.DefaultExtraCosts[GuildLevels[i]] = first + i * step;
        }

        public static readonly IReadOnlyList<ExtraDef> All = new List<ExtraDef>
        {
            // Workshop and machines (user, 26 Dec night): building 9 -> 7, each machine 1 cheaper. 29 Dec (user): Workshop 6, Catapult 1.
            // 30 Dec (user): any number of each machine, each 1 dearer for every one of its kind you have; the Catapult is a card.
            new ExtraDef { Name = Workshop, Faction = "Humans", DefaultCost = 6, Description = "Lets you buy Ballistas, First Aid Tents and Catapults, as many as you like: each costs 1 more for every one of its kind you already have." },
            new ExtraDef { Name = Ballista, Faction = "Humans", Requires = Workshop, Machine = true, DefaultCost = 2 /* user, 30 Dec: every machine starts at 2 */, Description = "Each fight, the first enemy left on 1 health after being attacked is shot and killed (one enemy for each Ballista you have)." },
            new ExtraDef { Name = FirstAidTent, Faction = "Humans", Requires = Workshop, Machine = true, DefaultCost = 2 /* user, 30 Dec */, Description = "Each fight, the first of your units injured but not killed by an attack is healed 1 (one unit for each Tent you have)." },
            new ExtraDef { Name = Catapult, Faction = "Humans", Requires = Workshop, Machine = true, DefaultCost = 2 /* user, 30 Dec: every machine starts at 2 (then 3, 4 ...) */, Description = "A card shuffled into your deck. When it comes up it hits the enemy's front unit for 1 with Sweep, then leaves the fight (One Use). Fast: your next card plays straight after it, in the same turn." },
            new ExtraDef { Name = TreeOfLife, Faction = "Elves", DefaultCost = 8 /* 1 Jan (user): was 7 */, Description = "Grows: T1 units +1 health; 3 rounds later T1-T2; 3 rounds after that T1-T3; 3 rounds after that the Longbowman line too (T1-T4)." },
            new ExtraDef { Name = PotionTent, Faction = "Orcs", DefaultCost = 12 /* 1 Jan (user): was 14 */, Description = "Lets you buy potions for each fight." },
            new ExtraDef { Name = Bloodlust, Faction = "Orcs", Requires = PotionTent, Potion = true, DefaultCost = 5, Description = "This fight: all your units +1 attack against injured enemies." },
            new ExtraDef { Name = Bigness, Faction = "Orcs", Requires = PotionTent, Potion = true, DefaultCost = 8, Description = "This fight: all your units +1 health." },
            new ExtraDef { Name = Bravery, Faction = "Orcs", Requires = PotionTent, Potion = true, DefaultCost = 3, Description = "This fight: all your units have Giant Slayer 1." },
            // user, 30 Dec: the Orcs' answer to the Mages' debuffs (n = GameRules.ResistancePotionUnits)
            new ExtraDef { Name = Resistance, Faction = "Orcs", Requires = PotionTent, Potion = true, DefaultCost = 2, Description = "This fight: the first 4 units you play are Immune 1 (debuffs on them are 1 smaller)." },   // runs 78/78b: n 4, 2 gold
            // Graveyard (user, 28 Dec): holds 30 corpses; corpses buy permanent upgrades (GraveyardUpgrades), no longer units.
            new ExtraDef { Name = Graveyard, Faction = "Undead", DefaultCost = 14, Description = "Holds up to 30 corpses (1 for each enemy unit that dies in your fights). Spend corpses on permanent upgrades for your units." },
            new ExtraDef { Name = MagesGuild, Faction = "Mages", DefaultCost = 4, Description = "Level 1: at the start of each fight, a random buff on one of your units, and a random enemy gets a debuff that suits it (as Magical Attack)." },
            new ExtraDef { Name = MagesGuild + " II", Faction = "Mages", Requires = MagesGuild, DefaultCost = 5, Description = "Level 2: two buffs and two debuffs at the start of each fight." },
            new ExtraDef { Name = MagesGuild + " III", Faction = "Mages", Requires = MagesGuild + " II", DefaultCost = 6, Description = "Level 3: three buffs and three debuffs at the start of each fight." },
            new ExtraDef { Name = MagesGuild + " IV", Faction = "Mages", Requires = MagesGuild + " III", DefaultCost = 7, Description = "Level 4: four buffs and four debuffs at the start of each fight." },
            new ExtraDef { Name = MagesGuild + " V", Faction = "Mages", Requires = MagesGuild + " IV", DefaultCost = 8, Description = "Level 5: five buffs and five debuffs at the start of each fight." },
            // Inferno (user's draft, 30 Dec): 4 gold a level, 12 in all
            new ExtraDef { Name = BrimstoneVents, Faction = "Inferno", DefaultCost = 4, Description = "Level 1: at the start of each fight, a random enemy gets Burn 1." },
            new ExtraDef { Name = BrimstoneVents + " II", Faction = "Inferno", Requires = BrimstoneVents, DefaultCost = 4, Description = "Level 2: two different enemies get Burn 1 at the start of each fight." },
            new ExtraDef { Name = BrimstoneVents + " III", Faction = "Inferno", Requires = BrimstoneVents + " II", DefaultCost = 4, Description = "Level 3: three different enemies get Burn 1 at the start of each fight." },
            // Recruiting Hall (user, 28 Dec): ticks pool timers rather than adding units (T5 + Hall was too strong), 8 -> 6 gold.
            new ExtraDef { Name = RecruitingHall, DefaultCost = 7,   // user, 29 Dec: two random ticks, 7 (+1)
                Description = "Each round, two random tiers' pool timers tick a round sooner. One is always a tier whose building you have; the other is wasted if you don't have its building." },
            new ExtraDef { Name = Market, EconomyTest = true, DefaultCost = 10, Description = "+2 income per round." },
            new ExtraDef { Name = Treasury, EconomyTest = true, DefaultCost = 8, Description = "At the end of each round, +1 gold per 5 unspent gold (max +3)." },
            // Faction economy buildings (user, 26 Dec night): +1 gold per turn each, and a unique effect. Prices are the user's.
            new ExtraDef { Name = MoneyLender, Faction = "Humans", FactionEconomy = true, DefaultCost = 8,   // user, 28 Dec: 8, repaid 2 rounds later
                Description = "+1 gold per turn. Take a loan of gold equal to the round number (one at a time): two rounds later you lose gold equal to that round's number; what you can't pay then comes off the round after." },
            // Economy buildings rotated (user, 2 Jan): the Elves' is the Tree of Learning (was Fortress's Toll Causeway, 9), here
            // where the Elves' Bank was so the judge's inputs keep their places; the Bank is the Dungeon's, the Den of Thieves the Fortress's.
            new ExtraDef { Name = TreeOfLearning, Faction = "Elves", FactionEconomy = true, DefaultCost = 9, Description = "+1 gold per turn, and 1 more after a fight you lose." },
            // Bone Masonry (user, 28 Dec; was the Organ Harvester): corpses, and they pay for buildings.
            new ExtraDef { Name = BoneMasonry, Faction = "Undead", FactionEconomy = true, DefaultCost = 11,
                Description = "+1 gold per turn. Holds up to 30 corpses (1 for each enemy unit that dies in your fights). Corpses pay for any building: 5 corpses = 1 gold." },
            // Mercenary Guild (user, 28 Dec; was the Mine): three mercenaries on offer, rotating down in price.
            // 28 Dec (user, after measuring: unlimited hires at -2/-1 put Orcs at 84%): full price, one a round, 16 gold.
            // 1 Jan (user): three levels (15/20/25, each 1 less for every other building you own); II and III come last in this list
            new ExtraDef { Name = MercenaryGuild, Faction = "Orcs", FactionEconomy = true, DefaultCost = 15,   // 29 Dec (user): 14; 1 Jan: 15
                Description = "Level 1: +1 gold per turn. Offers 2 T1.5 mercenaries, the older at its price and the newer at 1 gold more; hire as many as you like. Each round the oldest leaves, the rest move down, and new ones fill the empty places. Costs 1 less for every other building you own." },
            // Crystal Cavern (user, 28 Dec): no more crystals; skipped camps and merchants are frozen here. 9 gold.
            new ExtraDef { Name = CrystalCavern, Faction = "Mages", FactionEconomy = true, DefaultCost = 6,   // user, 28 Dec: 9 -> 7 -> 6
                Description = "+1 gold per turn. Skip a mercenary camp or the merchant and its offer is frozen here: choose from it later, 1 gold cheaper for each round it has been frozen." },
            // Inferno (user, 30 Dec): a plain economy building for testing, last so the others keep their places
            new ExtraDef { Name = SoulExchange, Faction = "Inferno", FactionEconomy = true, DefaultCost = 8,   // user, 30 Dec: 5 -> 7 -> 8; the Soul market that evening
                Description = "+1 gold per turn. Soul market: on a round without a selling day, sell one unit for half its price (rounded down, at least 1)." },
            // Dungeon and Fortress (design draft 31 Dec, built 1 Jan): last, so the others keep their places
            new ExtraDef { Name = Tunnels, Faction = "Dungeon", DefaultCost = 5, Description = "At the start of each fight, one of your Retreat units (at random) goes to the top of your deck, so a striker opens the fight." },
            new ExtraDef { Name = Tunnels + " II", Faction = "Dungeon", Requires = Tunnels, DefaultCost = 5, Description = "Level 2: the first of your units to retreat each fight comes back as your next card." },
            new ExtraDef { Name = Bank, Faction = "Dungeon", FactionEconomy = true, DefaultCost = 10,   // user, 28 Dec: 10 (the Elves'); 2 Jan: the Dungeon's
                Description = "+1 gold per turn. Deposit up to 5 gold (one deposit at a time): 4 rounds later you get it back doubled." },   // 1 Jan (user): 4 rounds (was 3)
            new ExtraDef { Name = ScarPit, Faction = "Fortress", DefaultCost = 8, Description = "After each fight, one random unit of yours that was damaged and survived gains 1 health for the rest of the game, and keeps it if you upgrade it. Each unit can gain this once." },
            new ExtraDef { Name = DenOfThieves, Faction = "Fortress", FactionEconomy = true, DefaultCost = 10,   // the Dungeon's until 2 Jan (user)
                Description = "+1 gold per turn. Stolen plans: your unit building or upgrade building for a tier costs 2 less if your opponent already has theirs." },
            // Orcs (user, 1 Jan): the Mercenary Guild's levels II and III, last so the others keep their places
            new ExtraDef { Name = MercenaryGuild + " II", Faction = "Orcs", Requires = MercenaryGuild, DefaultCost = 20,
                Description = "Level 2: a third offer (at 2 gold more), T3.5 mercenaries join the offers, and your T1.5 mercenaries fight in pairs. Costs 1 less for every other building you own." },
            new ExtraDef { Name = MercenaryGuild + " III", Faction = "Orcs", Requires = MercenaryGuild + " II", DefaultCost = 25,
                Description = "Level 3: a fourth offer (at 3 gold more), T5.5 mercenaries join the offers, and your T3.5 mercenaries fight in pairs. Costs 1 less for every other building you own." },
        };
        /// <summary>The Mercenary Guild's levels in order (Orcs, user 1 Jan).</summary>
        public static readonly string[] MercGuildLevels = { MercenaryGuild, MercenaryGuild + " II", MercenaryGuild + " III" };
        /// <summary>The factions whose extras the judge reads in its tails, not its main inputs.</summary>
        static readonly HashSet<string> TailFactionNames = new HashSet<string> { "Inferno", "Dungeon", "Fortress" };

        /// <summary>The extras the Hard AI's judge reads in its original inputs block (all but the economy buildings, which come last).</summary>
        // the Potion of Resistance (30 Dec) is left out, so the judge keeps its inputs (a potion lasts one fight; the judge sees between rounds);
        // Inferno's extras are read in the judge's tail
        // the Mercenary Guild's levels II and III (1 Jan) are left out too, so the judge keeps its inputs
        public static readonly IReadOnlyList<ExtraDef> JudgeOrder = All.Where(e => !e.FactionEconomy && e.Name != Resistance && !e.Name.StartsWith(MercenaryGuild + " ")
            && !TailFactionNames.Contains(e.Faction ?? "")).ToList();
        /// <summary>The faction economy buildings, in order.</summary>
        public static readonly IReadOnlyList<ExtraDef> EconomyBuildings = All.Where(e => e.FactionEconomy).ToList();
        /// <summary>This faction's economy building (null if none).</summary>
        public static ExtraDef EconomyFor(string faction) => EconomyBuildings.FirstOrDefault(e => e.Faction == faction);

        public static ExtraDef Named(string name) => All.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The extras this faction can ever buy under these rules.</summary>
        public static IEnumerable<ExtraDef> For(string faction, GameRules rules) =>
            All.Where(e => (e.Faction == null || e.Faction == faction)
                && (e.EconomyTest ? rules.UseEconomyBuildings : e.FactionEconomy ? rules.UseExtraBuildings && rules.UseFactionEconomy : rules.UseExtraBuildings));

        public static int Cost(GameRules rules, ExtraDef e) => rules.ExtraCosts.TryGetValue(e.Name, out int c) ? c : e.DefaultCost;

        /// <summary>Tree of Life level in a round: 1 when built, +1 every 3 rounds, at most 4 (0 if not built). Units of tier 1..level
        /// get +1 health; level 4 (user, 27 Dec) adds tier 4, the Elves' Longbowman line (mercenaries are tiers 1, 3 and 5).</summary>
        public static int TreeLevel(int builtRound, int round) => builtRound <= 0 || round < builtRound ? 0 : Math.Min(4, 1 + (round - builtRound) / 3);
    }
}
