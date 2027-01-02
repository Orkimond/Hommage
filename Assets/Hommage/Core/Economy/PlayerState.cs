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
        readonly List<BankGain> bankGains = new List<BankGain>();
        readonly List<ItemDef> items = new List<ItemDef>();
        readonly Dictionary<UnitDef, UnitDef> fightDefs = new Dictionary<UnitDef, UnitDef>();
        readonly GameRules rules;

        public HeroDef Hero { get; private set; }

        /// <summary>A bank gaining units, and why (for the Build screen, 24 Dec).</summary>
        public readonly struct BankGain
        {
            public readonly int Tier, Amount;
            public readonly string Why;
            public BankGain(int tier, int amount, string why) { Tier = tier; Amount = amount; Why = why; }
        }

        /// <summary>What has added to each bank this round: its own growth, an item, a hero, the Recruiting Hall, a new building... (cleared as banks grow at the start of each round).</summary>
        public IReadOnlyList<BankGain> BankGains => bankGains;
        void Gained(int tier, int amount, string why) { if (amount > 0) bankGains.Add(new BankGain(tier, amount, why)); }

        /// <summary>The bank you'd have once this tier's building is built (unbuilt banks start at 1, plus anything already added: an item, an early-growth hero).</summary>
        public int BankOnceBuilt(int tier) =>
            HasBuilding(tier) ? Pool(tier) : Pool(tier) + (tier == Faction.Lines[0].Tier ? rules.Tier1StartingPool : rules.NewBuildingPool);

        /// <summary>Is this bank growing even though its building isn't built (Arthur's early growth)?</summary>
        public bool GrowsBeforeBuilt(int tier) => InRange(tier) && earlyGrowth[tier] && !building[tier];

        /// <summary>Items that make this bank grow faster than every tier + 1 rounds.</summary>
        public IEnumerable<ItemDef> CycleItems(int tier) => items.Where(i => i.Cycle.TryGetValue(tier, out int v) && v < tier + 1);

        string GrowthReason(int tier)
        {
            int c = Cycle(tier);
            string why = $"grows every {c} round{(c == 1 ? "" : "s")}";
            var faster = CycleItems(tier).Select(i => i.Name).ToList();
            if (faster.Count > 0) why += $" ({string.Join(", ", faster)})";
            if (!building[tier] && earlyGrowth[tier]) why += $"; {Hero?.Name}: grows before it's built";
            return why;
        }
        public IReadOnlyList<ItemDef> Items => items;
        /// <summary>Every item offer this game (round, the two offered, the one taken).</summary>
        public List<ItemPick> ItemHistory { get; } = new List<ItemPick>();
        /// <summary>The current item offer waiting for a choice (null if none).</summary>
        public ItemDef[] PendingOffer { get; internal set; }
        /// <summary>Smaug: Dragons bought after the first, each +1 attack / +2 health on the one Dragon.</summary>
        public int SingleUnitBuffs { get; private set; }
        public int IncomeBonus => items.Sum(i => i.IncomeBonus) + (HasExtra(Extras.Market) ? rules.MarketIncome : 0) + rules.EconomyIncome * EconomyBuildingsBuilt;

        // ---------- faction economy buildings (user, 26 Dec night) ----------
        /// <summary>Economy buildings owned (each +1 gold per turn).</summary>
        public int EconomyBuildingsBuilt => Extras.EconomyBuildings.Count(e => extras.Contains(e.Name));
        /// <summary>This round's shared income (set by the game): the Money Lender lends this much.</summary>
        public int RoundIncome { get; internal set; }
        /// <summary>Money Lender: the loans still to pay back (amount, round), two rounds after each was taken (28 Dec).</summary>
        readonly List<(int amount, int due)> loans = new List<(int amount, int due)>();
        /// <summary>Money Lender: gold still owed on loans (0: none).</summary>
        public int LoanDue => loans.Sum(l => l.amount);
        /// <summary>The next loan repayment (amount, round), or (0, 0).</summary>
        public (int amount, int due) NextLoan => loans.Count == 0 ? (0, 0) : loans.OrderBy(l => l.due).First();
        int loanRound;
        /// <summary>Money Lender: what a loan gives now - the round number (29 Dec; before: this round's income).</summary>
        public int LoanAmount => rules.LoanByRound ? Round : RoundIncome;
        /// <summary>Money Lender: what a loan taken now costs when it is due - that round's number (29 Dec), or the loan + LoanInterest.</summary>
        public int LoanRepayment => rules.LoanByRound ? Round + Math.Max(1, rules.LoanDelay) : LoanAmount + rules.LoanInterest;
        /// <summary>A Bank deposit: Payout comes back at the start of round Due.</summary>
        public readonly struct BankDeposit
        {
            public readonly int Amount, Payout, Due;
            public BankDeposit(int amount, int payout, int due) { Amount = amount; Payout = payout; Due = due; }
        }
        readonly List<BankDeposit> deposits = new List<BankDeposit>();
        public IReadOnlyList<BankDeposit> Deposits => deposits;
        /// <summary>A Crystal Cavern crystal bought for Paid in round Bought. When it sells (Due) and for how much (Payout) are drawn
        /// at the start of the next round (0 until then).</summary>
        public sealed class Crystal
        {
            public int Paid, Bought, Due, Payout;
            public Crystal Copy() => (Crystal)MemberwiseClone();
        }
        readonly List<Crystal> crystals = new List<Crystal>();
        public IReadOnlyList<Crystal> Crystals => crystals;
        /// <summary>Organ Harvester: enemy deaths counted toward the next gold.</summary>
        public int HarvestDeaths { get; private set; }
        /// <summary>What the economy building did at the start of this round (for the round banner), or null.</summary>
        public string EconomyNews { get; private set; }
        /// <summary>Gold on its way (deposits; crystals, at their average until drawn) less the loan due.</summary>
        public double PendingGold => deposits.Sum(d => d.Payout)
            + crystals.Sum(c => c.Due > 0 ? c.Payout : c.Paid * (rules.CrystalMinMultiplier + rules.CrystalMaxMultiplier) / 2) - LoanDue;
        /// <summary>The most a Bank deposit can be now (0: no deposit possible).</summary>
        public int MaxDeposit => HasExtra(Extras.Bank) && deposits.Count < rules.BankDepositsAtOnce ? Math.Min(rules.BankMaxDeposit, Gold) : 0;
        /// <summary>The most a crystal can cost now (0: none possible).</summary>
        public int MaxCrystal => HasExtra(Extras.CrystalCavern) && crystals.Count < rules.CrystalsAtOnce ? Gold : 0;
        public bool CanLoan => HasExtra(Extras.MoneyLender) && loanRound != Round && LoanAmount > 0 && !(rules.LoanOneAtATime && loans.Count > 0);
        public GameRules Rules => rules;

        // ---------- variety mechanics (23 Dec) ----------
        /// <summary>The round in progress (or last played); set by the game at the start of each round.</summary>
        public int Round { get; internal set; }
        readonly HashSet<string> extras = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> extraBuiltRound = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> potions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Workshop machines owned, by name (user, 30 Dec: they can be bought more than once).</summary>
        readonly Dictionary<string, int> machineCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The battlefield this round (shared by both players; set by the game), and the last round it lasts.</summary>
        public BattlefieldDef Battlefield { get; internal set; }
        public int BattlefieldLastRound { get; internal set; }
        public int BattlefieldRoundsLeft => Battlefield == null ? 0 : Math.Max(0, BattlefieldLastRound - Round + 1);
        /// <summary>Graveyard corpses (3 per gold of price).</summary>
        public int Corpses { get; internal set; }
        /// <summary>Recruiting Hall: index (into the faction's lines) of the tier it ticks next.</summary>
        int hallNext;
        /// <summary>This round's mercenary camp offer (null outside camp rounds or once one is hired).</summary>
        public UnitDef[] CampOffer { get; internal set; }
        /// <summary>This round's Travelling Merchant offer (null outside merchant rounds or once an item is bought).</summary>
        public MerchantOffer[] MerchantOffer { get; internal set; }
        /// <summary>Crystal Cavern (user, 28 Dec): the last camp and merchant offers skipped with the Cavern built, and the rounds
        /// they were frozen in. Choose from one later (at most one from each), 1 gold cheaper per round frozen.</summary>
        // ---------- corpses (user, 28 Dec: Bone Masonry and the Graveyard's upgrades) ----------
        /// <summary>The most corpses you can hold: 30 with the Graveyard, 30 with Bone Masonry (0 without either).</summary>
        public int CorpseCap => (HasExtra(Extras.Graveyard) ? rules.GraveyardCap : 0) + (HasExtra(Extras.BoneMasonry) ? rules.MasonryCap : 0);
        /// <summary>Bone Masonry: corpses pay for buildings (5 = 1 gold) while this is on (the default); off keeps them.</summary>
        public bool CorpsesForBuildings { get; private set; } = true;
        /// <summary>A building of any kind (unit, upgrade, faction or extra building; not potions)?</summary>
        public static bool IsBuilding(TurnAction a) => a.Kind == TurnActionKind.Build || a.Kind == TurnActionKind.BuildUpgrade || a.Kind == TurnActionKind.BuildFaction
            || a.Kind == TurnActionKind.BuildExtra && !(Extras.Named(a.Extra)?.Potion ?? true);
        /// <summary>The gold of a building's price that corpses pay now (Bone Masonry with the switch on).</summary>
        int CorpseGold(TurnAction a, int price) => HasExtra(Extras.BoneMasonry) && CorpsesForBuildings && IsBuilding(a)
            ? Math.Max(0, Math.Min(price, Corpses / Math.Max(1, rules.MasonryCorpsesPerGold))) : 0;

        // ---------- Mercenary Guild (Orcs, user 28 Dec) ----------
        public const int GuildSlotCount = 4;   // 1 Jan: 4 with the Guild's level III
        readonly UnitDef[] guildSlots = new UnitDef[GuildSlotCount];
        /// <summary>The Guild's offers: [0] 2 gold off (it leaves next round), [1] 1 off, [2] full price (null: empty).</summary>
        public IReadOnlyList<UnitDef> GuildSlots => guildSlots;
        /// <summary>The Guild's own draws (seeded from the game's seed, so both players' clients agree in online games).</summary>
        Sim.SeededRng guildRng;
        internal void SeedGuild(ulong seed) => guildRng = new Sim.SeededRng(seed);
        /// <summary>The Recruiting Hall's own draws (29 Dec), seeded from the game's seed like the Guild's.</summary>
        Sim.SeededRng hallRng;
        internal void SeedHall(ulong seed) => hallRng = new Sim.SeededRng(seed);

        /// <summary>
        /// Recruiting Hall (user, 29 Dec): the tiers its two ticks land on this round, built ones only (a tick on an unbuilt tier
        /// is wasted). A random tier first; if you have its building, the second is a random other tier (maybe unbuilt);
        /// if not, the second is a random tier you have the building for - so one tick always lands.
        /// </summary>
        internal static List<int> HallPicks(IReadOnlyList<int> tiers, Func<int, bool> built, Sim.SeededRng rng)
        {
            var picks = new List<int>();
            if (tiers.Count == 0) return picks;
            int first = tiers[rng.Next(tiers.Count)];
            if (built(first))
            {
                picks.Add(first);
                var others = tiers.Where(t => t != first).ToList();
                if (others.Count > 0)
                {
                    int second = others[rng.Next(others.Count)];
                    if (built(second)) picks.Add(second);
                }
            }
            else
            {
                var have = tiers.Where(built).ToList();
                if (have.Count > 0) picks.Add(have[rng.Next(have.Count)]);
            }
            return picks;
        }
        /// <summary>A Guild slot's price: 2, 1 or 0 gold off (at least 1).</summary>
        public int GuildPrice(int slot) => slot < 0 || slot >= GuildOffers || guildSlots[slot] == null ? 0
            : (rules.Map?.GuildAtCost ?? false) ? guildSlots[slot].Cost
            : Math.Max(1, guildSlots[slot].Cost - rules.GuildDiscount * (GuildOffers - 1 - slot) + rules.GuildMarkup * slot);

        /// <summary>A campaign map's counter for this player (Orcs 2: the win streak; Undead 3: the parts, as bits).</summary>
        public int MapCounter { get; internal set; }
        /// <summary>A campaign map's own numbers for this player, copied with it (Inferno 1: the swarm's ticks).</summary>
        public int[] MapInts { get; } = new int[16];

        /// <summary>Inferno 1 (campaign doc): ticks the swarm adds to a tier when it is chosen (5, 1 fewer each time, at least 1).</summary>
        public int SwarmTicks(int tier) => Math.Max(1, 5 - MapInts[5 + tier]);
        /// <summary>Inferno 1: ticks towards the next unit in a tier's pool (a unit is tier + 1 ticks).</summary>
        public int SwarmProgress(int tier) => MapInts[tier];
        /// <summary>Inferno 1: the round the swarm last grew (one tier a round).</summary>
        public int SwarmRound => MapInts[11];

        /// <summary>Inferno 1: the swarm feeds a tier's pool (it needn't have its building yet; the units wait).</summary>
        internal void FeedSwarm(int tier, int round)
        {
            MapInts[tier] += SwarmTicks(tier);
            MapInts[5 + tier]++;
            MapInts[11] = round;
            int per = tier + 1, units = MapInts[tier] / per;
            MapInts[tier] -= units * per;
            if (units > 0) { pool[tier] += units; Gained(tier, units, "the swarm"); }
        }

        /// <summary>Campaign, Inferno maps: the rival seat's allies (set by the game), e.g. for Inferno 2's burning.</summary>
        public IReadOnlyList<PlayerState> RivalAllies { get; internal set; } = Array.Empty<PlayerState>();

        /// <summary>Inferno 2 (campaign doc): a tier's building (and its upgrade building) burns down. Units stay; the pool is
        /// kept and stops growing until it is rebuilt at full price, which brings no new units.</summary>
        internal void BurnBuilding(int tier)
        {
            if (!InRange(tier) || !building[tier]) return;
            building[tier] = false;
            upgradeBuilding[tier] = false;
            MapInts[13] |= 1 << tier;
            fightDefs.Clear();
        }

        /// <summary>Inferno 2: whether this tier's building was burnt and not yet rebuilt.</summary>
        public bool Burnt(int tier) => (MapInts[13] & (1 << tier)) != 0;

        /// <summary>Campaign, Inferno maps: 0 for a seat's own player, 1 and up for its allies (their own cities and AIs).</summary>
        public int AllyNumber { get; internal set; }

        /// <summary>Fortress 3, two fronts: the player's own split this round (unit name -> copies on the second front), or null
        /// for the even split. It goes back to the even split at the start of every round.</summary>
        public Dictionary<string, int> SecondFront { get; internal set; }

        /// <summary>A second campaign counter (Orcs 2: 1 = the vaults are emptied for this round's army, 2 = done).</summary>
        public int MapCounter2 { get; internal set; }

        /// <summary>Elves 1 (user, 2 Jan): Smaug's Dragon comes back a level stronger, as if he had bought another.</summary>
        internal void GrowSingleUnit() { SingleUnitBuffs++; fightDefs.Clear(); }

        /// <summary>A campaign map changed what the player's units fight with (Undead 3: a new part).</summary>
        internal void RefreshFightDefs() => fightDefs.Clear();

        /// <summary>The Guild's offer in a slot (null if empty).</summary>
        public Data.UnitDef GuildSlot(int slot) => slot >= 0 && slot < guildSlots.Length ? guildSlots[slot] : null;
        /// <summary>Orcs 1 (shared row): an offer hired by the rival leaves this row too.</summary>
        internal void TakeFromGuild(int slot, Data.UnitDef unit) { if (slot >= 0 && slot < guildSlots.Length && guildSlots[slot] == unit) guildSlots[slot] = null; }
        /// <summary>How many offers the Guild has (GameRules.GuildSlots, 1-3): [0] the oldest, leaving next round ... the newest.</summary>
        public int GuildOffers => rules.GuildInLevels ? Math.Max(1, Math.Min(GuildSlotCount, 1 + MercGuildLevel)) : Math.Max(1, Math.Min(GuildSlotCount, rules.GuildSlots));
        /// <summary>Mercenary Guild level (0-3; Orcs, user 1 Jan).</summary>
        public int MercGuildLevel => Extras.MercGuildLevels.Count(HasExtra);
        /// <summary>The Guild's levels II and III (user, 1 Jan): T1.5 mercenaries fight in pairs from level II, T3.5 from level III.</summary>
        public bool MercenaryPaired(UnitDef u) => rules != null && rules.GuildInLevels && u.IsMercenary && (u.Tier == 1 && MercGuildLevel >= 2 || u.Tier == 3 && MercGuildLevel >= 3);
        /// <summary>The Mercenary Guild's levels (user, 1 Jan): 1 gold less for every other building you own (unit, upgrade, faction and
        /// extra buildings; not the free tier 1 building, potions, machines or the Guild's own levels).</summary>
        public int OtherBuildingsOwned => Tiers.Count(t => t != Faction.Lines[0].Tier && building[t]) + Tiers.Count(t => upgradeBuilding[t])
            + Enumerable.Range(1, FactionBuildings.Count).Count(k => factionBuilding[k])
            + extras.Count(n => !Extras.MercGuildLevels.Contains(n) && Extras.Named(n) is ExtraDef e && !e.Potion && !e.Machine);
        /// <summary>The mercenaries the Guild can show in a round: T1.5, T3.5 from round 6, T5.5 from round 14.</summary>
        public static IEnumerable<UnitDef> GuildPool(int round, GameRules rules) => Mercenaries.ForTier(1)
            .Concat(round >= rules.GuildT3From ? Mercenaries.ForTier(3) : Enumerable.Empty<UnitDef>())
            .Concat(round >= rules.GuildT5From ? Mercenaries.ForTier(5) : Enumerable.Empty<UnitDef>());
        /// <summary>The Guild in levels (user, 1 Jan): T1.5 mercenaries from level I, T3.5 from level II, T5.5 from level III.</summary>
        public static IEnumerable<UnitDef> GuildPoolForLevel(int level) => Mercenaries.ForTier(1)
            .Concat(level >= 2 ? Mercenaries.ForTier(3) : Enumerable.Empty<UnitDef>())
            .Concat(level >= 3 ? Mercenaries.ForTier(5) : Enumerable.Empty<UnitDef>());
        UnitDef GuildDraw(int round)
        {
            var pool = (rules.GuildInLevels ? GuildPoolForLevel(MercGuildLevel) : GuildPool(round, rules)).Where(m => !guildSlots.Contains(m)).ToList();
            return pool.Count == 0 || guildRng == null ? null : pool[guildRng.Next(pool.Count)];
        }
        /// <summary>Built: all three offers at once.</summary>
        void FillGuild(int round) { for (int i = 0; i < GuildOffers; i++) if (guildSlots[i] == null) guildSlots[i] = GuildDraw(round); }
        /// <summary>Start of round: the cheapest leaves, the others move down a price, a new one arrives at full price.</summary>
        int guildHires;   // this round's Guild hires (GameRules.GuildHiresPerRound)
        internal void GuildRoundStart(int round)
        {
            guildHires = 0;
            if (!HasExtra(Extras.MercenaryGuild)) return;
            if (rules.GuildArrivalEvery > 1 && (round - ExtraBuiltRound(Extras.MercenaryGuild)) % rules.GuildArrivalEvery != 0) return;
            int n = GuildOffers;
            if (rules.GuildInLevels)
            {
                // user, 1 Jan: the left-most (oldest) leaves, the rest move down in order, and new ones fill every empty place
                var stay = guildSlots.Skip(1).Take(n - 1).Where(m => m != null).ToList();
                for (int i = 0; i < GuildSlotCount; i++) guildSlots[i] = i < stay.Count ? stay[i] : null;
                FillGuild(round);
                return;
            }
            for (int i = 0; i < n - 1; i++) guildSlots[i] = guildSlots[i + 1];
            guildSlots[n - 1] = null;
            guildSlots[n - 1] = GuildDraw(round);
        }

        /// <summary>Statistics only (29 Dec): the Expert's game plan for this player ("early", "mid", "late"), null for other AIs.</summary>
        public string StrategyNote { get; set; }
        public UnitDef[] FrozenCamp { get; internal set; }
        public int FrozenCampRound { get; internal set; }
        public MerchantOffer[] FrozenMerchant { get; internal set; }
        public int FrozenMerchantRound { get; internal set; }
        /// <summary>What a frozen offer costs now: its price less FrozenDiscount per round since it was frozen.</summary>
        public int FrozenPrice(int price, int frozenRound) => Math.Max(Math.Min(price, rules.FrozenMinPrice), price - rules.FrozenDiscount * Math.Max(0, Round - frozenRound));
        /// <summary>Is this hire taken from the frozen camp (cheaper than or not in this round's camp)?</summary>
        bool HireFromFrozen(UnitDef u) => FrozenCamp != null && FrozenCamp.Contains(u);
        MerchantOffer FrozenItem(ItemDef i) => FrozenMerchant?.FirstOrDefault(o => o.Item == i);
        /// <summary>Is this item bought from the frozen merchant offer (cheaper than or not in this round's)?</summary>
        bool BuyFromFrozen(ItemDef i)
        {
            var f = FrozenItem(i);
            if (f == null) return false;
            var now = MerchantOffer?.FirstOrDefault(o => o.Item == i);
            return now == null || FrozenPrice(f.Price, FrozenMerchantRound) <= now.Price;
        }

        /// <summary>End of the buy phase: with the Crystal Cavern, a camp or merchant offer left untaken is frozen there.</summary>
        internal void FreezeSkipped(int round)
        {
            if (!HasExtra(Extras.CrystalCavern)) return;
            if (CampOffer != null) { FrozenCamp = CampOffer; FrozenCampRound = round; }
            if (MerchantOffer != null) { FrozenMerchant = MerchantOffer; FrozenMerchantRound = round; }
        }
        /// <summary>Selling events (user, 26 Dec): what this round lets you sell, and how many sales are left.</summary>
        public SellEvent Selling { get; internal set; }
        public int SellsLeft { get; internal set; }
        /// <summary>What a unit sells for this round: its price (full) or half its price rounded down (at least 1).</summary>
        public int SellPrice(UnitDef unit) => Selling == SellEvent.AnyAtHalfPrice || Selling == SellEvent.SoulMarket ? Math.Max(1, UnitPrice(unit) / 2) : UnitPrice(unit);
        internal void OpenSelling(SellEvent kind) { Selling = kind; SellsLeft = kind == SellEvent.OneAtFullPrice || kind == SellEvent.SoulMarket ? 1 : kind == SellEvent.AnyAtHalfPrice ? int.MaxValue : 0; }
        /// <summary>Soul Exchange (Inferno, user 30 Dec): on a round without a selling day, sell one unit for half its price. Opens at
        /// the start of each round and the moment the Soul Exchange is built.</summary>
        internal void OpenSoulMarket() { if (Selling == SellEvent.None && rules.SoulMarket && HasExtra(Extras.SoulExchange)) OpenSelling(SellEvent.SoulMarket); }
        public bool HasExtra(string name) => extras.Contains(name);
        /// <summary>How many of this extra you have: a Workshop machine can be bought again (user, 30 Dec); anything else 0 or 1.</summary>
        public int ExtraCount(string name) => machineCount.TryGetValue(name, out int n) ? n : extras.Contains(name) ? 1 : 0;
        public int ExtraBuiltRound(string name) => extraBuiltRound.TryGetValue(name, out int r) ? r : 0;
        public IEnumerable<string> ExtrasBuilt => extras;
        /// <summary>Potions bought for this round's fight.</summary>
        public bool HasPotion(string name) => potions.Contains(name);
        public IEnumerable<string> PotionsBought => potions;
        /// <summary>Tree of Life level this round (0-3).</summary>
        public int TreeLevel => HasExtra(Extras.TreeOfLife) ? Extras.TreeLevel(ExtraBuiltRound(Extras.TreeOfLife), Round) : 0;
        public int ExtraCost(string name)
        {
            var e = Extras.Named(name);
            if (e == null) return 0;
            int c = Extras.Cost(rules, e);
            if (e.Machine) c += ExtraCount(name);   // each machine 1 dearer for every one of its kind you have (user, 30 Dec)
            if (Hero != null && Hero.ExtraCostDelta.TryGetValue(name, out int d)) c += d;   // e.g. Archmagus: Guild levels cheaper
            if (!e.Potion && HasExtra(Extras.Mine)) c -= rules.MineDiscount;   // Mine: buildings 1 less
            if (rules.GuildInLevels && Extras.MercGuildLevels.Contains(e.Name)) c -= OtherBuildingsOwned;   // Mercenary Guild (user, 1 Jan)
            if (CompassBuilding(e) && HasItem(i => i.Compass)) c -= 1;   // Golden Compass
            return Math.Max(1, c);
        }

        /// <summary>Golden Compass (user, 28 Dec): the buildings it makes 1 cheaper and counts for upgrade buildings: the faction
        /// buildings and the extra buildings, but not the economy buildings, potions or the Workshop's machines.</summary>
        public static bool CompassBuilding(ExtraDef e) => e != null && !e.Potion && !e.FactionEconomy && !e.EconomyTest && e.Requires != Extras.Workshop;
        /// <summary>Golden Compass: non-unit, non-economy buildings owned (Pairing I/II, the unique building, extras; the Guild once).</summary>
        public int CompassCount => Enumerable.Range(1, FactionBuildings.Count).Count(k => factionBuilding[k])
            + extras.Count(n => !Extras.GuildLevels.Contains(n) && !Extras.VentLevels.Contains(n) && CompassBuilding(Extras.Named(n)))
            + (GuildLevel > 0 ? 1 : 0) + (VentLevel > 0 ? 1 : 0);
        /// <summary>Dungeon (1 Jan): Tunnels level (0-2).</summary>
        public int TunnelsLevel => (HasExtra(Extras.Tunnels) ? 1 : 0) + (HasExtra(Extras.Tunnels + " II") ? 1 : 0);
        /// <summary>The other player (Den of Thieves reads their buildings); set by the game.</summary>
        public PlayerState Rival { get; internal set; }
        /// <summary>Scar Pit (Fortress, 1 Jan): unit name -> how many of those cards have gained +1 health for the rest of the game.</summary>
        public Dictionary<string, int> ScarCounts { get; } = new Dictionary<string, int>();

        /// <summary>After each fight (1 Jan): the Tree of Learning's gold for a lost fight (Elves since 2 Jan; was Fortress's Toll Causeway), and the Scar Pit's +1 health for one random
        /// damaged survivor (each card once).</summary>
        internal void AfterFight(Combat.Fight fight, Sim.SeededRng rng)
        {
            bool lost = fight.Result.Outcome == (Index == 0 ? Combat.FightOutcome.BWins : Combat.FightOutcome.AWins);
            if (lost && HasExtra(Extras.TreeOfLearning)) Gold += 1;
            if (!HasExtra(Extras.ScarPit)) return;
            var hurt = fight.Survivors(Index).Where(u => u.IsDamaged && !u.Summoned && !u.Def.OneUse
                && army.Count(a => a.Name == u.Def.Name) > (ScarCounts.TryGetValue(u.Def.Name, out int s) ? s : 0)).ToList();
            if (hurt.Count == 0) return;
            var pick = hurt[rng.Next(hurt.Count)];
            ScarCounts[pick.Def.Name] = (ScarCounts.TryGetValue(pick.Def.Name, out int had) ? had : 0) + 1;
        }

        /// <summary>Inferno's Brimstone Vents level (0-3).</summary>
        public int VentLevel => Extras.VentLevels.Count(HasExtra);
        /// <summary>Mages Guild level (0-5).</summary>
        public int GuildLevel => Extras.GuildLevels.Count(HasExtra);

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
            var c = new PlayerState(Index, Faction, withRules) { Gold = Gold, Points = Points, Hero = Hero, PendingOffer = PendingOffer, SingleUnitBuffs = SingleUnitBuffs,
                Round = Round, Corpses = Corpses, CampOffer = CampOffer, MerchantOffer = MerchantOffer, Battlefield = Battlefield, BattlefieldLastRound = BattlefieldLastRound,
                Selling = Selling, SellsLeft = SellsLeft, RoundIncome = RoundIncome, HarvestDeaths = HarvestDeaths, EconomyNews = EconomyNews,
                FrozenCamp = FrozenCamp, FrozenCampRound = FrozenCampRound, FrozenMerchant = FrozenMerchant, FrozenMerchantRound = FrozenMerchantRound };
            c.hallNext = hallNext;
            foreach (var kv in ScarCounts) c.ScarCounts[kv.Key] = kv.Value;
            c.Rival = Rival;   // the AI's trial copies price buildings as the real player does (Den of Thieves); a game copy resets it
            c.CorpsesForBuildings = CorpsesForBuildings;
            Array.Copy(guildSlots, c.guildSlots, GuildSlotCount);
            c.guildRng = guildRng?.Copy();
            c.hallRng = hallRng?.Copy();
            c.guildHires = guildHires;
            c.MapCounter = MapCounter;
            c.MapCounter2 = MapCounter2;
            c.AllyNumber = AllyNumber;
            Array.Copy(MapInts, c.MapInts, MapInts.Length);
            c.loanRound = loanRound;
            c.loans.AddRange(loans);
            c.deposits.AddRange(deposits);
            foreach (var x in crystals) c.crystals.Add(x.Copy());
            foreach (var e in extras) c.extras.Add(e);
            foreach (var kv in extraBuiltRound) c.extraBuiltRound[kv.Key] = kv.Value;
            foreach (var kv in machineCount) c.machineCount[kv.Key] = kv.Value;
            foreach (var e in potions) c.potions.Add(e);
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

        // ---------- the shop's Undo (user, 30 Dec) ----------

        /// <summary>An exact copy of this player's state, to put back with <see cref="RestoreFrom"/>: the look-ahead's
        /// <see cref="Clone"/> plus what only the screen uses (this round's pool gains, the AI's plan note).</summary>
        internal PlayerState Snapshot()
        {
            var c = Clone(rules);
            c.bankGains.AddRange(bankGains);
            c.StrategyNote = StrategyNote;
            return c;
        }

        /// <summary>
        /// Puts a <see cref="Snapshot"/> of this player back, in place (the screen and the game keep holding this object).
        /// Every field: a test compares them all by reflection, so a new field must be added here and in Clone.
        /// </summary>
        internal void RestoreFrom(PlayerState s)
        {
            if (s == null || s == this) return;
            if (s.Index != Index || s.Faction != Faction) throw new ArgumentException("not a snapshot of this player");
            Gold = s.Gold; Points = s.Points; Hero = s.Hero; PendingOffer = s.PendingOffer; SingleUnitBuffs = s.SingleUnitBuffs;
            Round = s.Round; Corpses = s.Corpses; CampOffer = s.CampOffer; MerchantOffer = s.MerchantOffer; Battlefield = s.Battlefield;
            BattlefieldLastRound = s.BattlefieldLastRound; Selling = s.Selling; SellsLeft = s.SellsLeft; RoundIncome = s.RoundIncome;
            HarvestDeaths = s.HarvestDeaths; EconomyNews = s.EconomyNews; StrategyNote = s.StrategyNote;
            FrozenCamp = s.FrozenCamp; FrozenCampRound = s.FrozenCampRound; FrozenMerchant = s.FrozenMerchant; FrozenMerchantRound = s.FrozenMerchantRound;
            hallNext = s.hallNext; CorpsesForBuildings = s.CorpsesForBuildings; guildHires = s.guildHires; loanRound = s.loanRound;
            MapCounter = s.MapCounter;
            MapCounter2 = s.MapCounter2;
            Array.Copy(s.MapInts, MapInts, MapInts.Length);
            Array.Copy(s.guildSlots, guildSlots, GuildSlotCount);
            guildRng = s.guildRng?.Copy();
            hallRng = s.hallRng?.Copy();
            Refill(army, s.army); Refill(items, s.items); Refill(ItemHistory, s.ItemHistory); Refill(bankGains, s.bankGains);
            Refill(loans, s.loans); Refill(deposits, s.deposits);
            crystals.Clear();
            foreach (var x in s.crystals) crystals.Add(x.Copy());
            extras.Clear(); extras.UnionWith(s.extras);
            potions.Clear(); potions.UnionWith(s.potions);
            waystoneTicked.Clear(); waystoneTicked.UnionWith(s.waystoneTicked);
            extraBuiltRound.Clear();
            foreach (var kv in s.extraBuiltRound) extraBuiltRound[kv.Key] = kv.Value;
            machineCount.Clear();
            foreach (var kv in s.machineCount) machineCount[kv.Key] = kv.Value;
            Array.Copy(s.building, building, building.Length);
            Array.Copy(s.upgradeBuilding, upgradeBuilding, upgradeBuilding.Length);
            Array.Copy(s.builtRound, builtRound, builtRound.Length);
            Array.Copy(s.upgradeBuiltRound, upgradeBuiltRound, upgradeBuiltRound.Length);
            Array.Copy(s.pool, pool, pool.Length);
            Array.Copy(s.factionBuilding, factionBuilding, factionBuilding.Length);
            Array.Copy(s.factionBuiltRound, factionBuiltRound, factionBuiltRound.Length);
            Array.Copy(s.growthStart, growthStart, growthStart.Length);
            Array.Copy(s.earlyGrowth, earlyGrowth, earlyGrowth.Length);
            Array.Copy(s.watchPending, watchPending, watchPending.Length);
            fightDefs.Clear();   // a cache of buffed unit cards: built again when needed
        }

        static void Refill<T>(List<T> to, List<T> from)
        {
            to.Clear();
            to.AddRange(from);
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
            foreach (var kv in item.PoolNow) { AddPool(kv.Key, kv.Value); Gained(kv.Key, kv.Value, item.Name); }
            if (item.MysticWatch)
                foreach (var t in Tiers)
                {
                    if (!Growing(t)) continue;
                    ShiftPoolTimer(t, 1, round, item.Name);
                    if (upgradeBuilding[t]) ShiftPoolTimer(t, 1, round, item.Name);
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
            return c + (rules.Map?.CycleDelta?.Invoke(this, tier) ?? 0);   // a campaign map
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
            var add = mods.SelectMany(m => m.Add).ToList();
            if (rules.Map?.AddKeywords?.Invoke(this, d) is string[] mapAdds && mapAdds.Length > 0)   // a campaign map (Undead 3: parts)
            {
                add.AddRange(mapAdds);
                mods.Add(new UnitMod { Unit = d.Name });   // so the card is derived even with no other change
            }
            if (Hero?.SingleUnit == d.Name)
            {
                atk += Hero.SingleUnitAttack * SingleUnitBuffs;
                hp += Hero.SingleUnitHealth * SingleUnitBuffs;
                if (Hero.SingleUnitBurn > 0 && SingleUnitBuffs > 0) add.Add("Applies Burn " + (d.AppliesBurn + Hero.SingleUnitBurn * SingleUnitBuffs));   // Smaug (29 Dec)
            }
            f = add.Count == 0 && mods.Count == 0 && atk == 0 && hp == 0 ? d : d.Derive(atk, hp, add, mods.SelectMany(m => m.Remove));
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
                if (HasItem(i => i.Compass)) cost -= CompassCount;   // Golden Compass (user, 28 Dec)
            }
            if (HasExtra(Extras.Mine)) cost -= rules.MineDiscount;
            // Den of Thieves (Dungeon, 1 Jan; Fortress since 2 Jan): stolen plans, 2 less if the rival already has theirs for this tier
            if (HasExtra(Extras.DenOfThieves) && Rival != null && (upgrade ? Rival.HasUpgradeBuilding(tier) : Rival.HasBuilding(tier))) cost -= 2;
            return Math.Max(1, cost);
        }

        public int FactionBuildingCost(int k)
        {
            int cost = FactionBuildings.Cost(rules, Faction, k);
            if (HasItem(i => i.Compass)) cost -= 1;   // Golden Compass (user, 28 Dec): every non-unit, non-economy building 1 less
            if (Hero?.UpgradeDiscount ?? false) cost -= Tiers.Count(t => upgradeBuilding[t]);   // Bob: pairing and unique buildings
            if (Hero != null && Hero.FactionBuildingCostDelta.TryGetValue(k, out int fd)) cost += fd;   // Witch King
            if (HasExtra(Extras.Mine)) cost -= rules.MineDiscount;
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
            bankGains.Clear();
            foreach (var tier in Tiers)
            {
                if (!Growing(tier)) continue;
                int since = round - growthStart[tier];
                if (since > 0 && since % Cycle(tier) == 0) { pool[tier]++; Gained(tier, 1, GrowthReason(tier)); }
            }
            // Recruiting Hall (user design, 23 Dec; 28 Dec: it ticks, as the user meant, rather than adding 1): from the round
            // after it is built, the next built tier's pool timer moves a round sooner each round (a unit comes when one falls due).
            if (HasExtra(Extras.RecruitingHall) && ExtraBuiltRound(Extras.RecruitingHall) < round && rules.HallRandom)
            {
                hallRng ??= new Sim.SeededRng(0x5EED0000UL + (ulong)Index);   // a game always seeds it; a bare player state in a test may not
                foreach (int t in HallPicks(Faction.Lines.Select(l => l.Tier).ToList(), t => building[t], hallRng))
                    ShiftPoolTimer(t, 1, round, Extras.RecruitingHall);
            }
            else if (HasExtra(Extras.RecruitingHall) && ExtraBuiltRound(Extras.RecruitingHall) < round)
            {
                var lines = Faction.Lines;
                for (int k = 0; k < lines.Count; k++)
                {
                    int i = (hallNext + k) % lines.Count;
                    if (!building[lines[i].Tier]) continue;
                    ShiftPoolTimer(lines[i].Tier, 1, round, Extras.RecruitingHall);
                    hallNext = (i + 1) % lines.Count;
                    break;
                }
            }
        }

        /// <summary>Graveyard: add corpses from a fight (up to the cap).</summary>
        internal void AddCorpses(int n)
        {
            if (CorpseCap > 0) Corpses = Math.Min(CorpseCap, Corpses + Math.Max(0, n));   // 28 Dec: the Graveyard and Bone Masonry hold 30 each
        }

        /// <summary>Start of round, after income: the loan is paid back, and deposits and crystals that are due pay out.</summary>
        internal void EconomyAtRoundStart(int round, Sim.SeededRng rng)
        {
            var news = new List<string>();
            for (int i = loans.Count - 1; i >= 0; i--)
                if (loans[i].due <= round)
                {
                    int owed = loans[i].amount, paid = Math.Min(Gold, owed);
                    news.Add($"loan repaid -{paid}");
                    Gold -= paid;
                    loans.RemoveAt(i);
                    if (rules.LoanCarryOver && owed > paid) loans.Add((owed - paid, round + 1));   // the rest comes off next round
                }
            for (int i = deposits.Count - 1; i >= 0; i--)
                if (deposits[i].Due <= round) { news.Add($"Bank +{deposits[i].Payout}"); Gold += deposits[i].Payout; deposits.RemoveAt(i); }
            foreach (var c in crystals)
                if (c.Due == 0)
                {
                    c.Due = c.Bought + rng.Range(Math.Max(1, rules.CrystalMinDelay), Math.Max(1, Math.Max(rules.CrystalMinDelay, rules.CrystalMaxDelay)));
                    int lo = (int)Math.Ceiling(c.Paid * rules.CrystalMinMultiplier), hi = Math.Max(lo, (int)Math.Floor(c.Paid * rules.CrystalMaxMultiplier));
                    c.Payout = rng.Range(lo, hi);
                }
            for (int i = crystals.Count - 1; i >= 0; i--)
                if (crystals[i].Due <= round) { news.Add($"crystal sold +{crystals[i].Payout}"); Gold += crystals[i].Payout; crystals.RemoveAt(i); }
            EconomyNews = news.Count > 0 ? string.Join(", ", news) : null;
        }

        /// <summary>Organ Harvester: count enemy deaths from a fight; +1 gold for each HarvestPer.</summary>
        internal void AddHarvest(int enemyDeaths)
        {
            if (!HasExtra(Extras.OrganHarvester) || enemyDeaths <= 0) return;
            int per = Math.Max(1, rules.HarvestPer);
            HarvestDeaths += enemyDeaths;
            Gold += HarvestDeaths / per;
            HarvestDeaths %= per;
        }

        /// <summary>After the fight: the Treasury pays interest and potions are used up.</summary>
        internal void EndOfRound()
        {
            OpenSelling(SellEvent.None);
            if (HasExtra(Extras.Treasury)) Gold += Math.Min(rules.TreasuryMax, Gold / Math.Max(1, rules.TreasuryPer));
            potions.Clear();
        }

        /// <summary>Corpses this action costs (Graveyard purchases; 0 for everything else).</summary>
        public int CorpseCostOf(TurnAction a)
        {
            if (IsBuilding(a)) return CorpseGold(a, BaseCostOf(a)) * Math.Max(1, rules.MasonryCorpsesPerGold);   // Bone Masonry (28 Dec)
            if (a.Kind == TurnActionKind.GraveUpgrade) return a.Item?.Corpses ?? 0;
            if (a.Kind == TurnActionKind.CorpseBuy) return rules.CorpsesPerGold * UnitPrice(a.Unit);
            if (a.Kind == TurnActionKind.CorpseUpgrade && a.Unit?.Line != null)
                return rules.CorpsesPerGold * Math.Max(0, UnitPrice(a.Unit.Line.Upgrade) - UnitPrice(a.Unit));
            return 0;
        }

        // ---------- modifiers (M6) ----------

        internal void AddPool(int tier, int delta) { if (InRange(tier)) pool[tier] = Math.Max(0, pool[tier] + delta); }
        internal void RemoveUnit(UnitDef u) { army.Remove(u); }

        /// <summary>Moves a built tier's pool timer <paramref name="rounds"/> earlier; ticks that become due by now happen now.</summary>
        internal void ShiftPoolTimer(int tier, int rounds, int currentRound, string why = "a timer moved forward")
        {
            if (!Growing(tier) || rounds <= 0) return;
            int cycle = Cycle(tier), oldStart = growthStart[tier], newStart = oldStart - rounds;
            for (int k = 1; newStart + k * cycle <= currentRound; k++)
                if (oldStart + k * cycle > currentRound) { pool[tier]++; Gained(tier, 1, why); }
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
            foreach (var a in VarietyActions()) if (CanApply(a, out _)) yield return a;
        }

        /// <summary>Every new-mechanic action that could apply this turn (legal or not): hires, merchant items, extras, corpse buys.</summary>
        public IEnumerable<TurnAction> VarietyActions()
        {
            if (CampOffer != null) foreach (var m in CampOffer) yield return TurnAction.Hire(m);
            if (MerchantOffer != null) foreach (var o in MerchantOffer) yield return TurnAction.BuyItem(o.Item);
            if (FrozenCamp != null) foreach (var m in FrozenCamp) if (CampOffer == null || !CampOffer.Contains(m)) yield return TurnAction.Hire(m);
            if (FrozenMerchant != null) foreach (var o in FrozenMerchant) if (MerchantOffer == null || MerchantOffer.All(x => x.Item != o.Item)) yield return TurnAction.BuyItem(o.Item);
            foreach (var e in Extras.For(Faction.Name, rules)) yield return TurnAction.BuildExtra(e.Name);
            if (HasExtra(Extras.Graveyard)) foreach (var g in GraveyardUpgrades.All) if (!items.Contains(g)) yield return TurnAction.GraveUpgrade(g);
            if (HasExtra(Extras.MercenaryGuild)) for (int i = 0; i < GuildSlotCount; i++) if (guildSlots[i] != null) yield return TurnAction.GuildHire(i, guildSlots[i]);
            if (HasExtra(Extras.Graveyard) && rules.GraveyardRaises)
                foreach (var line in Faction.Lines.Where(l => l.Tier <= 2))
                {
                    yield return TurnAction.CorpseBuy(line.Base);
                    yield return TurnAction.CorpseBuy(line.Upgrade);
                    yield return TurnAction.CorpseUpgrade(line.Base);
                }
            if (HasExtra(Extras.MoneyLender)) yield return TurnAction.Loan();
            if (HasExtra(Extras.Bank)) for (int x = 1; x <= rules.BankMaxDeposit; x++) yield return TurnAction.Deposit(x);
            if (HasExtra(Extras.CrystalCavern) && rules.CrystalsAtOnce > 0) foreach (int x in new[] { 1, 2, 3, 5, 8, 12, 20 }) yield return TurnAction.Invest(x);
        }

        /// <summary>Gold this action costs (whether or not it is currently legal); Bone Masonry's corpses pay part of a building.</summary>
        public int CostOf(TurnAction a)
        {
            int c = BaseCostOf(a);
            return c - CorpseGold(a, c);
        }

        /// <summary>The price in gold before corpses pay any of it.</summary>
        public int BaseCostOf(TurnAction a)
        {
            if (a.Kind == TurnActionKind.BuildFaction) return FactionBuildingCost(a.Tier);
            switch (a.Kind)
            {
                case TurnActionKind.GraveUpgrade: case TurnActionKind.CorpsePay: return 0;
                case TurnActionKind.GuildHire: return GuildPrice(a.Tier);
                case TurnActionKind.Hire: return HireFromFrozen(a.Unit) ? FrozenPrice(a.Unit.Cost, FrozenCampRound) : a.Unit.Cost;
                case TurnActionKind.BuyItem:
                    if (BuyFromFrozen(a.Item)) return FrozenPrice(FrozenItem(a.Item).Price, FrozenMerchantRound);
                    return MerchantOffer?.FirstOrDefault(o => o.Item == a.Item)?.Price ?? Merchant.BasePrice(rules, a.Item.Tier);
                case TurnActionKind.BuildExtra: return ExtraCost(a.Extra);
                case TurnActionKind.MapAction: return rules.Map?.Action(a.Extra, Index)?.Cost(this) ?? 0;   // a campaign map's own purchase
                case TurnActionKind.CorpseBuy: case TurnActionKind.CorpseUpgrade: case TurnActionKind.Sell: case TurnActionKind.Loan: return 0;
                case TurnActionKind.Deposit: case TurnActionKind.Invest: return a.Tier;
            }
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
            if (!mapSetup && rules.Map?.Forbid?.Invoke(this, a) is string no) { reason = no; return false; }   // a campaign map
            if (a.Kind == TurnActionKind.MapAction)
            {
                var m = rules.Map?.Action(a.Extra, Index);
                if (m == null) { reason = $"{a.Extra} is not on this map"; return false; }
                if (m.Blocked(this) is string why) { reason = why; return false; }
                int mc = m.Cost(this);
                if (!ignoreGold && mc > Gold) { reason = $"{m.Label} costs {mc}, only {Gold} gold"; return false; }
                return true;
            }
            if (!a.IsLineAction && a.Kind != TurnActionKind.BuildFaction) return CanApplyVariety(a, out reason, ignoreGold);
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
                        int i = Faction.Lines.ToList().IndexOf(line) - 1;
                        while (i >= 0 && (rules.Map?.TierLeftOut?.Invoke(this, Faction.Lines[i].Tier) ?? false)) i--;   // a campaign map's missing tiers
                        if (i >= 0 && !building[Faction.Lines[i].Tier]) { reason = $"{Hero.Name}: build T{Faction.Lines[i].Tier} first"; return false; }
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

        bool CanApplyVariety(TurnAction a, out string reason, bool ignoreGold)
        {
            reason = null;
            switch (a.Kind)
            {
                case TurnActionKind.Hire:
                    if ((CampOffer == null || !CampOffer.Contains(a.Unit)) && !HireFromFrozen(a.Unit)) { reason = $"{a.Unit?.Name} is not offered"; return false; }
                    break;
                case TurnActionKind.BuyItem:
                    if ((MerchantOffer == null || MerchantOffer.All(o => o.Item != a.Item)) && FrozenItem(a.Item) == null) { reason = $"{a.Item?.Name} is not for sale"; return false; }
                    if (items.Contains(a.Item)) { reason = $"you already have {a.Item.Name}"; return false; }
                    break;
                case TurnActionKind.BuildExtra:
                {
                    var e = Extras.Named(a.Extra);
                    if (e == null || !Extras.For(Faction.Name, rules).Contains(e)) { reason = $"{a.Extra} is not in this game for {Faction.Name}"; return false; }
                    if (e.Requires != null && !HasExtra(e.Requires)) { reason = $"{e.Name} needs the {e.Requires}"; return false; }
                    if (e.Potion ? potions.Contains(e.Name) : !e.Machine && extras.Contains(e.Name)) { reason = $"{e.Name} already {(e.Potion ? "bought this round" : "built")}"; return false; }
                    break;
                }
                case TurnActionKind.GraveUpgrade:
                {
                    if (!HasExtra(Extras.Graveyard)) { reason = "needs the Graveyard"; return false; }
                    if (a.Item == null || !GraveyardUpgrades.All.Contains(a.Item)) { reason = "not a Graveyard upgrade"; return false; }
                    if (items.Contains(a.Item)) { reason = $"{a.Item.Name} is already yours"; return false; }
                    if (!ignoreGold && a.Item.Corpses > Corpses) { reason = $"{a.Item.Name} needs {a.Item.Corpses} corpses, only {Corpses}"; return false; }
                    return true;
                }
                case TurnActionKind.GuildHire:
                    if (!HasExtra(Extras.MercenaryGuild)) { reason = "needs the Mercenary Guild"; return false; }
                    if (a.Tier < 0 || a.Tier >= GuildOffers || guildSlots[a.Tier] == null || guildSlots[a.Tier] != a.Unit) { reason = $"{a.Unit?.Name} is not on offer at the Guild"; return false; }
                    if (rules.GuildHiresPerRound > 0 && guildHires >= rules.GuildHiresPerRound) { reason = $"the Guild hires out {rules.GuildHiresPerRound} a round"; return false; }
                    break;
                case TurnActionKind.CorpsePay:
                    if (!HasExtra(Extras.BoneMasonry)) { reason = "needs Bone Masonry"; return false; }
                    return true;
                case TurnActionKind.CorpseBuy:
                case TurnActionKind.CorpseUpgrade:
                {
                    if (!rules.GraveyardRaises) { reason = "the Graveyard no longer raises units (28 Dec)"; return false; }
                    if (!HasExtra(Extras.Graveyard)) { reason = "needs the Graveyard"; return false; }
                    var line = a.Unit?.Line;
                    if (line == null || line.Faction != Faction || line.Tier > 2) { reason = "corpses only buy your T1-T2 units"; return false; }
                    if (a.Kind == TurnActionKind.CorpseBuy && (a.Unit.IsUpgrade ? !upgradeBuilding[line.Tier] : !building[line.Tier])) { reason = $"{a.Unit.Name} needs its building"; return false; }
                    if (a.Kind == TurnActionKind.CorpseUpgrade)
                    {
                        if (a.Unit.IsUpgrade) { reason = $"{a.Unit.Name} is already upgraded"; return false; }
                        if (!upgradeBuilding[line.Tier]) { reason = $"needs the T{line.Tier}.5 building"; return false; }
                        if (!army.Contains(a.Unit)) { reason = $"no {a.Unit.Name} to upgrade"; return false; }
                    }
                    int cc = CorpseCostOf(a);
                    if (!ignoreGold && cc > Corpses) { reason = $"{a} needs {cc} corpses, only {Corpses}"; return false; }
                    return true;
                }
                case TurnActionKind.Loan:
                    if (!HasExtra(Extras.MoneyLender)) { reason = "needs the Money Lender"; return false; }
                    if (loanRound == Round) { reason = "you have already taken a loan this round"; return false; }
                    if (rules.LoanOneAtATime && loans.Count > 0) { reason = "pay back your loan first"; return false; }
                    if (LoanAmount <= 0) { reason = "there is no income to borrow this round"; return false; }
                    return true;
                case TurnActionKind.Deposit:
                    if (!HasExtra(Extras.Bank)) { reason = "needs the Bank"; return false; }
                    if (deposits.Count >= rules.BankDepositsAtOnce) { reason = "you already have a deposit in the Bank"; return false; }
                    if (a.Tier < 1 || a.Tier > rules.BankMaxDeposit) { reason = $"deposit 1 to {rules.BankMaxDeposit} gold"; return false; }
                    break;
                case TurnActionKind.Invest:
                    if (!HasExtra(Extras.CrystalCavern)) { reason = "needs the Crystal Cavern"; return false; }
                    if (crystals.Count >= rules.CrystalsAtOnce) { reason = "you already have a crystal on its way"; return false; }
                    if (a.Tier < 1) { reason = "spend at least 1 gold"; return false; }
                    break;
                case TurnActionKind.Sell:
                    if (Selling == SellEvent.None) { reason = "you can only sell on a selling day"; return false; }
                    if (SellsLeft <= 0) { reason = "you have already sold a unit this round"; return false; }
                    if (a.Unit == null || !army.Contains(a.Unit)) { reason = $"no {a.Unit?.Name} to sell"; return false; }
                    return true;
                default: reason = $"unknown action {a.Kind}"; return false;
            }
            int cost = CostOf(a);
            if (!ignoreGold && cost > Gold) { reason = $"{a} costs {cost}, only {Gold} gold"; return false; }
            return true;
        }

        /// <summary>A campaign map is setting up its start (its Forbid rules don't apply).</summary>
        bool mapSetup;

        /// <summary>
        /// A campaign map's starting position (2 Jan): the action is applied free, before round 1. Starting units don't use up
        /// a pool; a starting building's pool begins as a new building's does.
        /// </summary>
        internal void ApplyFree(TurnAction a, int round = 0)
        {
            mapSetup = true;
            try
            {
                int poolBefore = InRange(a.Tier) ? pool[a.Tier] : 0;
                if (a.Kind == TurnActionKind.Buy && InRange(a.Tier)) pool[a.Tier] = Math.Max(1, pool[a.Tier]);
                Gold += CostOf(a);
                Apply(a, round);
                if (a.Kind == TurnActionKind.Buy && InRange(a.Tier)) pool[a.Tier] = poolBefore;
            }
            finally { mapSetup = false; }
        }

        /// <summary>A unit outside the lines and camps (the Wall, a map's special unit), added free.</summary>
        internal void AddToArmy(UnitDef u) { army.Add(u); fightDefs.Clear(); }

        /// <summary>Swaps one owned unit for another (the Wall's upgrades).</summary>
        internal void ReplaceInArmy(UnitDef from, UnitDef to)
        {
            int i = army.IndexOf(from);
            if (i >= 0) army[i] = to;
            fightDefs.Clear();
        }

        internal void Apply(TurnAction a, int round)
        {
            if (!CanApply(a, out string reason)) throw new InvalidOperationException($"Illegal action '{a}': {reason}");
            int corpsesPaid = IsBuilding(a) || a.Kind == TurnActionKind.GraveUpgrade ? CorpseCostOf(a) : 0;   // before the gold: both read Corpses
            Gold -= CostOf(a);
            Corpses -= corpsesPaid;
            switch (a.Kind)
            {
                case TurnActionKind.MapAction:
                    rules.Map?.Action(a.Extra, Index)?.Apply(this, round);
                    fightDefs.Clear();
                    return;
                case TurnActionKind.Hire:
                    army.Add(a.Unit);
                    if (HireFromFrozen(a.Unit)) FrozenCamp = null;   // at most one from the frozen camp
                    else CampOffer = null;   // hire at most one; the other leaves
                    return;
                case TurnActionKind.BuyItem:
                    bool frozen = BuyFromFrozen(a.Item);
                    AddItem(a.Item, round);
                    if (frozen) FrozenMerchant = null;
                    else MerchantOffer = null;   // buy at most one
                    return;
                case TurnActionKind.BuildExtra:
                    if (Extras.Named(a.Extra).Potion) potions.Add(a.Extra);
                    else
                    {
                        if (Extras.Named(a.Extra).Machine) machineCount[a.Extra] = (machineCount.TryGetValue(a.Extra, out int had) ? had : 0) + 1;
                        if (!extras.Contains(a.Extra)) extraBuiltRound[a.Extra] = round;   // the first one's round
                        extras.Add(a.Extra);
                        if (string.Equals(a.Extra, Extras.RecruitingHall, StringComparison.OrdinalIgnoreCase)) hallNext = 0;
                        if (Extras.MercGuildLevels.Contains(a.Extra))   // 1 Jan: each level opens another offer (hired places wait for the next round)
                        {
                            if (a.Extra == Extras.MercenaryGuild) FillGuild(round);
                            else if (guildSlots[GuildOffers - 1] == null) guildSlots[GuildOffers - 1] = GuildDraw(round);
                        }
                        if (string.Equals(a.Extra, Extras.SoulExchange, StringComparison.OrdinalIgnoreCase)) OpenSoulMarket();
                    }
                    return;
                case TurnActionKind.GraveUpgrade:
                    AddItem(a.Item, round);
                    return;
                case TurnActionKind.GuildHire:
                    army.Add(a.Unit);
                    guildSlots[a.Tier] = null;
                    guildHires++;
                    return;
                case TurnActionKind.CorpsePay:
                    CorpsesForBuildings = a.Tier != 0;
                    return;
                case TurnActionKind.CorpseBuy:
                    Corpses -= CorpseCostOf(a);
                    army.Add(a.Unit);
                    return;
                case TurnActionKind.CorpseUpgrade:
                    Corpses -= CorpseCostOf(a);
                    army[army.IndexOf(a.Unit)] = a.Unit.Line.Upgrade;
                    return;
                case TurnActionKind.Loan:
                    Gold += LoanAmount;
                    loans.Add((LoanRepayment, round + Math.Max(1, rules.LoanDelay)));
                    loanRound = round;
                    return;
                case TurnActionKind.Deposit:
                    deposits.Add(new BankDeposit(a.Tier, a.Tier * rules.BankMultiplier, round + rules.BankDelay));
                    return;
                case TurnActionKind.Invest:
                    crystals.Add(new Crystal { Paid = a.Tier, Bought = round });
                    return;
                case TurnActionKind.Sell:
                    Gold += SellPrice(a.Unit);
                    army.Remove(a.Unit);
                    if (a.Unit.Line != null && a.Unit.Line.Faction == Faction && InRange(a.Unit.Tier)) { pool[a.Unit.Tier]++; Gained(a.Unit.Tier, 1, "a unit sold"); }
                    SellsLeft--;
                    return;
                case TurnActionKind.Build:
                    building[a.Tier] = true;
                    builtRound[a.Tier] = round;
                    if (!earlyGrowth[a.Tier]) growthStart[a.Tier] = round;
                    int fresh = Burnt(a.Tier) ? 0 : a.Tier == Faction.Lines[0].Tier ? rules.Tier1StartingPool : rules.NewBuildingPool;   // Inferno 2: a rebuild brings none
                    MapInts[13] &= ~(1 << a.Tier);
                    pool[a.Tier] += fresh;
                    Gained(a.Tier, fresh, "new building");
                    break;
                case TurnActionKind.BuildUpgrade:
                    upgradeBuilding[a.Tier] = true;
                    upgradeBuiltRound[a.Tier] = round;
                    fightDefs.Clear();   // The Grafter
                    if (Hero?.UpgradeBuildingAddsUnit ?? false) { pool[a.Tier]++; Gained(a.Tier, 1, Hero.Name); }
                    if (Hero != null && Hero.MusterTiers.Contains(a.Tier))   // Edric: one base unit of this tier upgraded free
                    {
                        int i = army.IndexOf(Line(a.Tier).Base);
                        if (i >= 0) army[i] = Line(a.Tier).Upgrade;
                    }
                    if (watchPending[a.Tier]) { watchPending[a.Tier] = false; ShiftPoolTimer(a.Tier, 1, round, "Mystic Watch"); }
                    break;
                case TurnActionKind.Buy:
                    pool[a.Tier]--;
                    if (Hero != null && Hero.WaystoneTiers.Contains(a.Tier) && waystoneTicked.Add(a.Tier)) ShiftPoolTimer(a.Tier, 1, round, Hero.Name + "'s waystone");   // Thalia
                    if (Hero?.SingleUnit == a.Unit.Name && army.Contains(a.Unit)) { SingleUnitBuffs++; fightDefs.Clear(); }   // Smaug
                    else army.Add(a.Unit);
                    break;
                case TurnActionKind.Upgrade:
                    army[army.IndexOf(a.Unit)] = a.Unit.Line.Upgrade;
                    // Scar Pit (user, 2 Jan): the +1 health lasts through an upgrade. Scars are counted by unit name, so a
                    // scarred card is upgraded first and takes its scar along to the upgraded name.
                    if (ScarCounts.TryGetValue(a.Unit.Name, out int scars) && scars > 0)
                    {
                        ScarCounts[a.Unit.Name] = scars - 1;
                        string up = a.Unit.Line.Upgrade.Name;
                        ScarCounts[up] = (ScarCounts.TryGetValue(up, out int upScars) ? upScars : 0) + 1;
                    }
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
                .Concat(Enumerable.Range(1, FactionBuildings.Count).Where(k => factionBuilding[k]).Select(k => FactionBuildings.Name(Faction, k)))
                .Concat(extras));
            var units = string.Join(", ", army.GroupBy(u => u.Name).Select(g => g.Count() > 1 ? $"{g.Count()}x {g.Key}" : g.Key));
            return $"{Gold}g, buildings [{b}], army [{units}]";
        }
    }
}
