using System;
using System.Collections.Generic;
using Hommage.Core.Combat;

namespace Hommage.Core.Economy
{
    /// <summary>Which deaths in a fight give the Graveyard corpses.</summary>
    public enum CorpseSource { Enemy, All, Own }

    public enum IncomeMode
    {
        /// <summary>2 × round from round 2 (the board-game rule).</summary>
        Fixed,
        /// <summary>Simulations: one roll per round, shared by both players, in [ceil(min x r), floor(max x r)] (default 1.5-2).</summary>
        RandomShared,
    }

    /// <summary>Tunable numbers for a game. Defaults are the locked rules.</summary>
    public sealed class GameRules
    {
        /// <summary>Simulator (--rule): rule values by property name ("CrystalsAtOnce" = "0"), set on every new GameRules.</summary>
        public static readonly Dictionary<string, string> Overrides = new Dictionary<string, string>();

        public GameRules()
        {
            foreach (var kv in Overrides)
            {
                var prop = typeof(GameRules).GetProperty(kv.Key) ?? throw new ArgumentException($"no rule '{kv.Key}'");
                prop.SetValue(this, Convert.ChangeType(kv.Value, prop.PropertyType, System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        /// <summary>A copy (look-ahead simulation). The cost dictionary is copied too.</summary>
        public GameRules Clone()
        {
            var c = (GameRules)MemberwiseClone();
            c.FactionBuildingCosts = new System.Collections.Generic.Dictionary<string, int>(FactionBuildingCosts);
            c.MerchantPrices = new Dictionary<int, int>(MerchantPrices);
            c.ExtraCosts = new Dictionary<string, int>(ExtraCosts);
            return c;
        }

        public int StartingGold { get; set; } = 10;
        /// <summary>Orcs' Potion of Resistance (user, 30 Dec): this many of the first units played are Immune 1 that fight.</summary>
        public int ResistancePotionUnits { get; set; } = 4;   // runs 78/78b (30 Dec): n 1-3 barely helped against the Mages
        public int PointsToWin { get; set; } = 10;
        public IncomeMode Income { get; set; } = IncomeMode.Fixed;
        /// <summary>
        /// RandomShared income range as multiples of the round number. 18 Dec 2026: 2.5 -> 2.0 (too much late gold),
        /// then 1.9 (income search: worst matchup 53% across seeds, vs 72% at 2.0); 26 Dec (user): 1.6-2.0.
        /// </summary>
        public const double DefaultRandomIncomeMin = 1.6, DefaultRandomIncomeMax = 2.0;
        public double RandomIncomeMin { get; set; } = DefaultRandomIncomeMin;
        public double RandomIncomeMax { get; set; } = DefaultRandomIncomeMax;
        /// <summary>User, 28 Dec: +1 gold every round from round 3 (round 2 already pays for the first camp). Random income only.</summary>
        public int LateIncomeBonus { get; set; } = 1;
        public int LateIncomeFrom { get; set; } = 3;
        public int Tier1StartingPool { get; set; } = 2;
        public int NewBuildingPool { get; set; } = 1;
        /// <summary>Safety net: a game still going after this many rounds ends as a draw.</summary>
        public int RoundLimit { get; set; } = 300;
        public int FightActivationCap { get; set; } = Fight.DefaultActivationCap;
        /// <summary>Keep every Fight (with its event log) in the history. Off for big batch runs.</summary>
        public bool KeepFights { get; set; } = true;
        /// <summary>M6: a random round modifier at the start of every buy phase (economy modifiers; pairing not yet).</summary>
        public bool UseModifiers { get; set; }
        /// <summary>
        /// Faction buildings (user design, 20 Dec 2026): Pairing I (T1), Pairing II (T2) and a unique building per faction.
        /// Replaces the random pairing rounds. See <see cref="FactionBuildings"/>.
        /// </summary>
        public bool UseFactionBuildings { get; set; }
        /// <summary>Heroes (one per player, random unless chosen) and items (a choice of two every 4th round, T1-T5 in rounds 4-20).</summary>
        public bool UseHeroes { get; set; }
        public bool UseItems { get; set; }
        /// <summary>Rounds between item offers (4: rounds 4, 8 ... 20). 3 is a test switch for checking T5 items.</summary>
        public int ItemInterval { get; set; } = DefaultItemInterval;
        public static int DefaultItemInterval = 4;
        /// <summary>Tier-skip penalty (brief 2a): each base building costs this much more per unbuilt lower-tier base building.</summary>
        public int TierSkipPenalty { get; set; } = DefaultTierSkipPenalty;
        public static int DefaultTierSkipPenalty = 0;
        /// <summary>Faction building costs: key "k" (all factions) or "Faction:k", k = 1..3. Missing: 10 x k.</summary>
        public Dictionary<string, int> FactionBuildingCosts { get; set; } = new Dictionary<string, int>(DefaultFactionBuildingCosts);
        public static Dictionary<string, int> DefaultFactionBuildingCosts = new Dictionary<string, int>
        {
            // Defaults, then per-faction prices from the 20 Dec cost search (TestResults/building-cost-search.txt).
            ["1"] = 10, ["2"] = 20, ["3"] = 30,
            // then the user's 20 Dec adjustments (Humans I 15, Orcs I 8 / II 15, Undead I 8 / unique 20).
            // overnight tuning 21 Dec (TestResults/overnight-tuning*.txt):
            ["Humans:1"] = 11, ["Humans:2"] = 20, ["Humans:3"] = 36,   // Pairing II 24: 22 Dec; 30 Dec (user): Pairing I 15 -> 11, II 24 -> 20
            ["Elves:1"] = 13, ["Elves:2"] = 19, ["Elves:3"] = 33,      // stage A search (21 Dec); Pairing II 15: 22 Dec
            ["Orcs:1"] = 10, ["Orcs:2"] = 11, ["Orcs:3"] = 30,      // Orc Pairing I >= 8 (user); stage C search 10; 29 Dec (user): Pairing I +1, then +1 and Pairing II +2
            ["Undead:1"] = 8, ["Undead:2"] = 13, ["Undead:3"] = 16,    // Undead II 9, III 16
            ["Mages:1"] = 9, ["Mages:2"] = 17, ["Mages:3"] = 28,
            ["Inferno:1"] = 10, ["Inferno:2"] = 16, ["Inferno:3"] = 30,
            ["Dungeon:1"] = 10, ["Dungeon:2"] = 16, ["Dungeon:3"] = 28, ["Fortress:1"] = 11, ["Fortress:2"] = 16, ["Fortress:3"] = 30,   // design draft (31 Dec), built 1 Jan; 2 Jan (user): Pairing I 10 -> 11   // Inferno draft (30 Dec): Order of Fire 30; pairings near the others' average      // Mages (24 Dec): tuned with Hard v2 from Pairing I 11, II 16, University 40
        };
        /// <summary>When true, simulations (Simulation() and batch runs) include modifiers and faction buildings: the full game.</summary>
        public static bool SimulateFullGame;

        // ---------- Variety mechanics (user's round 5-6 answers, 23 Dec 2026). Off unless switched on. ----------
        /// <summary>The event calendar: mercenary camps (rounds 2, 10, 18) and the Travelling Merchant (rounds 6, 14).</summary>
        public bool UseEvents { get; set; }
        /// <summary>Battlefields: 3-round fight modifiers from rounds 3, 7, 11 and 15; daily modifiers become economy-only.</summary>
        public bool UseBattlefields { get; set; }
        /// <summary>Workshop (Humans), Tree of Life (Elves), Potion Tent (Orcs), Graveyard (Undead) and the Recruiting Hall.</summary>
        public bool UseExtraBuildings { get; set; }
        /// <summary>Test only: the Market and Treasury.</summary>
        public bool UseEconomyBuildings { get; set; }
        /// <summary>Merchant price per item tier (user's starting prices, to be tuned); one item +1, one -1.</summary>
        public Dictionary<int, int> MerchantPrices { get; set; } = new Dictionary<int, int>(DefaultMerchantPrices);
        public static Dictionary<int, int> DefaultMerchantPrices = new Dictionary<int, int> { [1] = 4, [2] = 7, [3] = 9, [4] = 14, [5] = 25 };   // tuned overnight 23-24 Dec (Hard v2)
        /// <summary>Extra building and potion prices by name (missing: the ExtraDef default).</summary>
        public Dictionary<string, int> ExtraCosts { get; set; } = new Dictionary<string, int>(DefaultExtraCosts);
        public static Dictionary<string, int> DefaultExtraCosts = new Dictionary<string, int>();
        /// <summary>The old Graveyard (until 28 Dec): corpses per gold of a unit raised with corpses; GraveyardRaises turns it back on.</summary>
        public int CorpsesPerGold { get; set; } = 3;
        public bool GraveyardRaises { get; set; } = false;
        /// <summary>Corpses (user, 28 Dec): the Graveyard and Bone Masonry each hold this many (0 without either); Bone Masonry
        /// pays for buildings at this many corpses per gold.</summary>
        public int GraveyardCap { get; set; } = 30;
        public int MasonryCap { get; set; } = 30;
        /// <summary>Soul Exchange's Soul market (Inferno, user 30 Dec): off only to measure what it is worth (sim --rule SoulMarket=false).</summary>
        public bool SoulMarket { get; set; } = true;
        public int MasonryCorpsesPerGold { get; set; } = 5;
        /// <summary>Mercenary Guild (Orcs, user 28 Dec): gold off per slot toward the cheapest (-2/-1/0), and the rounds the
        /// T3.5 and T5.5 mercenaries join its offers.</summary>
        public int GuildDiscount { get; set; } = 0;   // user, 28 Dec: no discounts (it was -2/-1/full: Orcs 84%)
        public int GuildT3From { get; set; } = 6;
        public int GuildT5From { get; set; } = 14;
        /// <summary>Mercenary Guild hires a round (0 = as many as you like, the user's choice; sim: --rule GuildHiresPerRound=1).</summary>
        public int GuildHiresPerRound { get; set; } = 0;   // user, 28 Dec: one a round (it was unlimited); 1 Jan (user): as many as you like again
        /// <summary>Mercenary Guild in three levels (user, 1 Jan): I = 2 offers of T1.5 mercenaries and +1 gold a turn; II = a third offer,
        /// T3.5 mercenaries, T1.5 mercenaries fight in pairs; III = a fourth offer, T5.5, T3.5 pairs. Offers cost +0/+1/+2/+3. Each level
        /// costs 1 less for every other building you own. False: the 28 Dec Guild (one level, T3.5 from round 6, T5.5 from 14).</summary>
        public bool GuildInLevels { get; set; } = true;
        /// <summary>Mercenary Guild (user, 28 Dec): how many mercenaries it offers (at most 3), and the gold more each newer one
        /// costs (2 offers at +0 and +1).</summary>
        public int GuildSlots { get; set; } = 2;
        public int GuildMarkup { get; set; } = 1;
        /// <summary>Mercenary Guild: the offers move down and a new one arrives every this many rounds (1 = every round, the
        /// user's design; sim: --rule GuildArrivalEvery=2).</summary>
        public int GuildArrivalEvery { get; set; } = 1;
        /// <summary>
        /// Graveyard: which deaths in a fight give you corpses. Enemy (user, 25 Dec, S174: HoMM3's Necromancy; it was All, every
        /// death on both sides, until the AI learned to build the Graveyard every game); Own is a simulator experiment.
        /// </summary>
        public CorpseSource Corpses { get; set; } = DefaultCorpses;
        public static CorpseSource DefaultCorpses = CorpseSource.Enemy;
        public int MarketIncome { get; set; } = 2;

        // ---------- Faction economy buildings (user, 26 Dec night): +1 gold per turn each, and a unique effect ----------
        /// <summary>Money Lender, Bank, Organ Harvester, Mine and Crystal Cavern (with the extra buildings). Sim: --no-faction-economy.</summary>
        public bool UseFactionEconomy { get; set; } = DefaultUseFactionEconomy;
        public static bool DefaultUseFactionEconomy = true;
        /// <summary>Gold per turn from each economy building.</summary>
        public int EconomyIncome { get; set; } = 1;
        /// <summary>Money Lender: a loan of this round's income costs this much more next round.</summary>
        public int LoanInterest { get; set; } = 2;
        /// <summary>Money Lender (user, 28 Dec): a loan is paid back this many rounds later (it was 1).</summary>
        public int LoanDelay { get; set; } = 2;
        /// <summary>Money Lender: what you can't pay back stays owed and comes off the next round (false: it is forgiven, as
        /// until 28 Dec); and whether a new loan has to wait until the last one is paid. Sim: --rule LoanCarryOver=true.</summary>
        public bool LoanCarryOver { get; set; } = true;    // user, 28 Dec night: chained 2-round loans put Humans at 87%
        public bool LoanOneAtATime { get; set; } = true;
        /// <summary>Money Lender (user, 29 Dec): a loan is the round number in gold, and what comes off LoanDelay rounds later is that
        /// round's number (so LoanDelay more); false: this round's income, paid back with LoanInterest more.</summary>
        public bool LoanByRound { get; set; } = true;
        /// <summary>Recruiting Hall (user, 29 Dec): each round two random tier timers tick a round sooner - one always on a built tier,
        /// the other may land on an unbuilt one and be wasted. False: one tick a round, on the built tiers in turn (28 Dec).</summary>
        public bool HallRandom { get; set; } = true;
        /// <summary>A campaign map's rules (2 Jan), or null in every other game.</summary>
        public MapRules Map { get; set; }
        /// <summary>Bank: the most one deposit can be, the rounds until it comes back, what it is multiplied by, deposits at once.</summary>
        public int BankMaxDeposit { get; set; } = 5;
        public int BankDelay { get; set; } = 4;   // 1 Jan (user): a whole extra round to pay back (was 3)
        public int BankMultiplier { get; set; } = 2;
        public int BankDepositsAtOnce { get; set; } = 1;
        /// <summary>Organ Harvester: +1 gold for this many enemy deaths in your fights.</summary>
        public int HarvestPer { get; set; } = 5;
        /// <summary>Mine: buildings cost this much less.</summary>
        public int MineDiscount { get; set; } = 1;
        /// <summary>The old Crystal Cavern (26-28 Dec): a crystal sells within these rounds, for this multiple of its price (drawn
        /// evenly), so many at once. Off since 28 Dec (user: the Cavern freezes skipped offers instead); sim: --rule CrystalsAtOnce=1.</summary>
        public int CrystalMinDelay { get; set; } = 1;
        public int CrystalMaxDelay { get; set; } = 5;
        public double CrystalMinMultiplier { get; set; } = 1.5;
        public double CrystalMaxMultiplier { get; set; } = 3;
        public int CrystalsAtOnce { get; set; } = 0;
        /// <summary>Crystal Cavern (user, 28 Dec): a skipped camp or merchant offer is frozen there, this much cheaper per round
        /// frozen, never below FrozenMinPrice.</summary>
        public int FrozenDiscount { get; set; } = 1;
        public int FrozenMinPrice { get; set; } = 1;
        /// <summary>Treasury: +1 per this much unspent gold at the end of the round, at most TreasuryMax.</summary>
        public int TreasuryPer { get; set; } = 5;
        public int TreasuryMax { get; set; } = 3;
        /// <summary>When true, simulations also use the calendar events, battlefields and extra buildings.</summary>
        public static bool SimulateVariety;
        /// <summary>When true, simulations also test the Market and Treasury.</summary>
        public static bool SimulateEconomyBuildings;

        public static GameRules Simulation() => new GameRules { Income = IncomeMode.RandomShared, KeepFights = false, UseModifiers = SimulateFullGame, UseFactionBuildings = SimulateFullGame, UseHeroes = SimulateFullGame, UseItems = SimulateFullGame,
            UseEvents = SimulateVariety, UseBattlefields = SimulateVariety, UseExtraBuildings = SimulateVariety, UseEconomyBuildings = SimulateEconomyBuildings };

        /// <summary>Lowest and highest income possible in a round (round 1 gives nothing).</summary>
        public (int min, int max) IncomeRange(int round)
        {
            if (round <= 1) return (0, 0);
            var (lo, hi) = BaseIncomeRange(round);
            // Round 2 has the first mercenary camp (user, 23 Dec): its income is at least the dearest T1.5 mercenary's price,
            // so every player can hire one even after spending everything in round 1.
            if (UseEvents && Calendar.CampRounds.TryGetValue(round, out int campTier) && round == 2)
            {
                int dearest = 0;
                foreach (var m in Mercenaries.ForTier(campTier)) dearest = Math.Max(dearest, m.Cost);
                return (Math.Max(lo, dearest), Math.Max(hi, dearest));
            }
            if (Income == IncomeMode.RandomShared && round >= LateIncomeFrom) return (lo + LateIncomeBonus, hi + LateIncomeBonus);
            return (lo, hi);
        }

        /// <summary>A campaign map's income at its counted round (user, 2 Jan), which can fall between two whole rounds.</summary>
        public (int min, int max) IncomeRangeAt(double counted)
        {
            int whole = (int)Math.Round(counted);
            if (Math.Abs(counted - whole) < 1e-9) return IncomeRange(whole);
            if (counted <= 1) return (0, 0);
            var (lo, hi) = BaseIncomeRange(counted);
            if (Income == IncomeMode.RandomShared && counted >= LateIncomeFrom) return (lo + LateIncomeBonus, hi + LateIncomeBonus);
            return (lo, hi);
        }

        (int min, int max) BaseIncomeRange(double round)
        {
            if (Income == IncomeMode.Fixed) { int g = (int)Math.Round(2 * round); return (g, g); }
            int min = (int)Math.Ceiling(RandomIncomeMin * round), max = (int)Math.Floor(RandomIncomeMax * round);
            if (min <= max) return (min, max);
            // A narrow range can contain no whole number (e.g. exactly 1.7 x round 3 = 5.1): pay the rounded midpoint.
            int mid = (int)Math.Round((RandomIncomeMin + RandomIncomeMax) / 2 * round, MidpointRounding.AwayFromZero);
            return (mid, mid);
        }
    }
}
