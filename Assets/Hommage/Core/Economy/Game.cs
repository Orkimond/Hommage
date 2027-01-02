using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Sim;

namespace Hommage.Core.Economy
{
    public enum GameEndReason { None, PointsReached, RoundLimit }

    /// <summary>Everything that happened in one round, for logs and stats.</summary>
    public sealed class RoundRecord
    {
        public int Round { get; internal set; }
        /// <summary>Gold both players received at the start of the round (shared roll).</summary>
        public int Income { get; internal set; }
        /// <summary>The round modifier revealed this round (M6), or null.</summary>
        public string Modifier { get; internal set; }
        /// <summary>The battlefield in effect this round (23 Dec), or null.</summary>
        public string Battlefield { get; internal set; }
        /// <summary>This round's calendar event.</summary>
        public RoundEvent Event { get; internal set; }
        /// <summary>Each player's mercenary camp and merchant offers this round (null if none), for statistics.</summary>
        public UnitDef[][] CampOffers { get; } = new UnitDef[2][];
        public MerchantOffer[][] MerchantOffers { get; } = new MerchantOffer[2][];
        public int FirstSide { get; internal set; }
        public IReadOnlyList<TurnAction>[] Actions { get; } = new IReadOnlyList<TurnAction>[2];
        /// <summary>Gold left after each player's buy phase.</summary>
        public int[] GoldAfterTurn { get; } = new int[2];
        /// <summary>Armies as they fought this round.</summary>
        public IReadOnlyList<UnitDef>[] Armies { get; } = new IReadOnlyList<UnitDef>[2];
        public FightResult FightResult { get; internal set; }
        /// <summary>The fight itself (event log); null when GameRules.KeepFights is off.</summary>
        public Fight Fight { get; internal set; }
        /// <summary>Fortress 3: the second front's fight, when GameRules.KeepFights is on.</summary>
        public Fight SecondFight { get; internal set; }
        public int[] PointsAfter { get; } = new int[2];
    }

    /// <summary>An ally on a seat (campaign, Inferno maps): its faction, hero and controller.</summary>
    public sealed class AllySeat
    {
        public FactionDef Faction;
        public HeroDef Hero;
        public IPlayerController Controller;
    }

    /// <summary>
    /// The game loop: rounds of income → buy phases → fight, until someone reaches the points target
    /// strictly ahead of the other player.
    /// </summary>
    public sealed class Game
    {
        public GameRules Rules { get; }
        public SeededRng Rng { get; }
        public IReadOnlyList<PlayerState> Players => players;
        public IReadOnlyList<IPlayerController> Controllers => controllers;
        public int Round { get; private set; }
        public IReadOnlyList<RoundRecord> History => history;
        public bool IsOver => EndReason != GameEndReason.None;
        /// <summary>0 or 1, or -1 for a draw (only when the round limit is hit).</summary>
        public int Winner { get; private set; } = -1;
        public GameEndReason EndReason { get; private set; }
        /// <summary>Side that activates first in the next fight (coin flip, then alternates).</summary>
        public int NextFirstSide { get; private set; }

        readonly PlayerState[] players;
        readonly IPlayerController[] controllers;
        /// <summary>Campaign, Inferno maps: each seat's allies and their controllers (empty in every other game).</summary>
        readonly List<PlayerState>[] allies = { new List<PlayerState>(), new List<PlayerState>() };
        readonly List<IPlayerController>[] allyControllers = { new List<IPlayerController>(), new List<IPlayerController>() };
        TurnContext[][] allyTurns = { Array.Empty<TurnContext>(), Array.Empty<TurnContext>() };

        /// <summary>A seat's allies (campaign, Inferno maps): each its own player, fighting in the seat's army.</summary>
        public IReadOnlyList<PlayerState> AlliesOf(int seat) => allies[seat];
        /// <summary>Both seats' players and all their allies.</summary>
        public IEnumerable<PlayerState> Everyone => players.Concat(allies[0]).Concat(allies[1]);
        readonly List<RoundRecord> history = new List<RoundRecord>();

        public Game(FactionDef factionA, FactionDef factionB, IPlayerController controllerA, IPlayerController controllerB,
            GameRules rules, SeededRng rng, HeroDef heroA = null, HeroDef heroB = null, IReadOnlyList<AllySeat>[] alliesOf = null)
        {
            Rules = rules ?? new GameRules();
            Rng = rng ?? throw new ArgumentNullException(nameof(rng));
            players = new[] { new PlayerState(0, factionA, Rules), new PlayerState(1, factionB, Rules) };
            players[0].Rival = players[1]; players[1].Rival = players[0];   // Den of Thieves (Fortress) looks at the rival's buildings
            for (int i = 0; i < 2; i++) players[i].SeedGuild(Rng.Seed * 0x9E3779B97F4A7C15UL + (ulong)i + 1);   // the Guild's own draws (28 Dec)
            for (int i = 0; i < 2; i++) players[i].SeedHall(Rng.Seed * 0xD6E8FEB86659FD93UL + (ulong)i + 7);    // the Recruiting Hall's (29 Dec)
            controllers = new[]
            {
                controllerA ?? throw new ArgumentNullException(nameof(controllerA)),
                controllerB ?? throw new ArgumentNullException(nameof(controllerB)),
            };
            NextFirstSide = Rng.CoinFlip() ? 0 : 1;
            if (Rules.UseHeroes)
                for (int i = 0; i < 2; i++)
                {
                    var hero = i == 0 ? heroA : heroB;
                    var choices = Heroes.For(players[i].Faction.Name).ToList();
                    if (hero == null && choices.Count > 0) hero = choices[Rng.Next(choices.Count)];   // random hero
                    players[i].SetHero(hero);
                }
            for (int seat = 0; seat < 2 && alliesOf != null && seat < alliesOf.Length; seat++)   // campaign, Inferno maps
                for (int k = 0; alliesOf[seat] != null && k < alliesOf[seat].Count; k++)
                {
                    var spec = alliesOf[seat][k];
                    var ally = new PlayerState(seat, spec.Faction, Rules) { AllyNumber = k + 1 };
                    ally.Rival = players[1 - seat];
                    ally.SeedGuild(Rng.Seed * 0x9E3779B97F4A7C15UL + (ulong)(seat + 1) * 100 + (ulong)k);
                    ally.SeedHall(Rng.Seed * 0xD6E8FEB86659FD93UL + (ulong)(seat + 1) * 100 + (ulong)k);
                    if (Rules.UseHeroes) ally.SetHero(spec.Hero);
                    allies[seat].Add(ally);
                    allyControllers[seat].Add(spec.Controller ?? throw new ArgumentNullException(nameof(alliesOf)));
                }
            foreach (var p in Everyone) p.RivalAllies = allies[1 - p.Index];   // Inferno 2 burns either enemy's buildings
            if (StartItemsRound <= 1) GiveStartItems();
            if (Rules.Map?.Setup != null) foreach (var p in Everyone) Rules.Map.Setup(p);   // a campaign map's starting positions
        }

        /// <summary>Simulator experiments (29 Dec): items a faction gets free at the start of round StartItemsRound
        /// (e.g. a Graveyard upgrade, to measure what it is worth).</summary>
        public static Dictionary<string, List<ItemDef>> StartItems;
        public static int StartItemsRound = 1;

        void GiveStartItems()
        {
            if (StartItems == null) return;
            foreach (var p in Everyone)
                if (StartItems.TryGetValue(p.Faction.Name, out var free))
                    foreach (var item in free) if (!p.Items.Contains(item)) p.AddItem(item, Math.Max(1, Round));
        }

        /// <summary>Each player's state at the start of the current round (after income, growth and the modifier),
        /// before anyone bought: what a look-ahead may assume about the opponent without peeking at this turn's purchases.</summary>
        PlayerState[] roundStart;

        Game(Game from, int me, IPlayerController myController, IPlayerController opponentController, SeededRng rng)
        {
            lookahead = true;
            curseLeft = (int[])from.curseLeft.Clone();
            Rules = from.Rules.Clone();
            Rules.KeepFights = false;
            Rng = rng;
            int opp = 1 - me;
            players = new PlayerState[2];
            players[me] = from.players[me].Clone(Rules);
            players[opp] = (from.roundStart?[opp] ?? from.players[opp]).Clone(Rules);
            players[me].Rival = players[opp]; players[opp].Rival = players[me];
            for (int seat = 0; seat < 2; seat++)   // campaign, Inferno maps: the allies, as they are now, with their own controllers
                for (int k = 0; k < from.allies[seat].Count; k++)
                {
                    var c = from.allies[seat][k].Clone(Rules);
                    c.Rival = players[1 - seat];
                    allies[seat].Add(c);
                    allyControllers[seat].Add(from.allyControllers[seat][k]);
                }
            foreach (var p in Everyone) p.RivalAllies = allies[1 - p.Index];
            controllers = new IPlayerController[2];
            controllers[me] = myController;
            controllers[opp] = opponentController;
            Round = from.Round;
            NextFirstSide = from.NextFirstSide;
            Winner = from.Winner;
            EndReason = from.EndReason;
            history.AddRange(from.history);
            ActiveModifier = from.ActiveModifier;
            ActiveBattlefield = from.ActiveBattlefield;
            BattlefieldLastRound = from.BattlefieldLastRound;
            usedBattlefields.AddRange(from.usedBattlefields);
            if (from.current != null)
            {
                current = new RoundRecord { Round = from.current.Round, Income = from.current.Income, Modifier = from.current.Modifier, Battlefield = from.current.Battlefield, Event = from.current.Event };
                turns = new[] { new TurnContext(this, 0), new TurnContext(this, 1) };
                allyTurns = new[] { allies[0].Select(a => new TurnContext(this, a)).ToArray(), allies[1].Select(a => new TurnContext(this, a)).ToArray() };
            }
        }

        /// <summary>
        /// A copy of a game in a buy phase, for the Hard AI's look-ahead: player <paramref name="me"/> as now (before its
        /// purchases), the opponent as at the start of this round (its purchases this turn are not visible), new controllers,
        /// and its own random numbers (the real game's are untouched).
        /// </summary>
        public Game ForLookahead(int me, IPlayerController myController, IPlayerController opponentController, ulong seed) =>
            new Game(this, me, myController, opponentController, new SeededRng(seed));

        public Game Run()
        {
            while (!IsOver) PlayRound();
            return this;
        }

        /// <summary>Plays one full round. Returns false once the game is over.</summary>
        public bool PlayRound()
        {
            if (IsOver) return false;
            BeginRound();
            RunController(0);
            RunController(1);
            RunAllies();
            BeginFight().Run();
            EndRound();
            return !IsOver;
        }

        // ---------- Step-by-step rounds (for a human player): BeginRound -> BuyTurn / RunController -> BeginFight -> EndRound ----------

        /// <summary>The round modifiers, one list for every game (30 Dec, faster sims: each of the AI's look-ahead copies built
        /// its own). A modifier is a name, a first round and fixed effects, never changed once made.</summary>
        static readonly List<RoundModifier> modifierBank = RoundModifier.Bank();
        /// <summary>1 = alone, 2 = pair, 3 = triple: Horde units always pair, and make triples once their tier's pairing building is built.</summary>
        public static int StackSizeFor(PlayerState p, UnitDef u)
        {
            if (u.IsMercenary) return p.MercenaryPaired(u) ? 2 : 1;   // mercenaries pair only through the Mercenary Guild's levels II and III (1 Jan)
            bool tierPaired = IsPaired(p, u);
            return u.Horde ? (tierPaired ? 3 : 2) : (tierPaired ? 2 : 1);
        }

        public static bool IsPaired(PlayerState p, UnitDef u) =>
            (u.Tier == 1 && p.HasFactionBuilding(1)) || (u.Tier == 2 && p.HasFactionBuilding(2))
            || (u.Tier == 3 && p.HasFactionBuilding(3) && FactionBuildings.Unique(p.Faction) == UniqueEffect.PairTier3);

        /// <summary>A player's fight bonuses from faction buildings.</summary>
        /// <summary>Fresh Recruits: count this round's purchases per fight card.</summary>
        /// <summary>An ally's Fresh Recruits (what it bought this round).</summary>
        FightBonus WithFresh(PlayerState p, TurnContext turn, FightBonus b)
        {
            if (!b.FreshRecruits || turn == null) return b;
            b.FreshCounts = turn.Taken.Where(a => a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Hire || a.Kind == TurnActionKind.CorpseBuy).GroupBy(a => p.FightDef(a.Unit)).ToDictionary(g => g.Key, g => g.Count());
            return b;
        }

        FightBonus WithFresh(int i, FightBonus b)
        {
            if (!b.FreshRecruits || turns == null) return b;
            b.FreshCounts = turns[i].Taken.Where(a => a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Hire || a.Kind == TurnActionKind.CorpseBuy).GroupBy(a => players[i].FightDef(a.Unit)).ToDictionary(g => g.Key, g => g.Count());
            return b;
        }

        /// <summary>Simulator switch --force-modifier (27 Dec): round -> start of the daily modifier's name, used in that round when it is a daily one.</summary>
        public static Dictionary<int, string> ForcedModifiers;
        /// <summary>
        /// Simulator test --witch-hut (S252, 27 Dec; not in the game): in this round, instead of the daily event, each player pays
        /// WitchHutPrice with a 50% chance (if it can) to curse the opponent: its first 3 cards start the next 3 fights Weak 1.
        /// </summary>
        public static int WitchHutRound, WitchHutPrice = 3;
        /// <summary>What the curses bought in real games (not look-aheads): [0] games with one curser, [1] the curser won, [2] cursed fights, [3] the curser won them, [4] games where both cursed.</summary>
        public static readonly long[] WitchHutStats = new long[5];
        readonly int[] curseLeft = new int[2];
        readonly bool lookahead;
        int cursers;

        /// <summary>Simulator switch --no-modifier (27 Dec): daily modifiers left out of the bank (by the start of their name).</summary>
        public static List<string> RemovedModifiers;

        /// <summary>The round modifier in effect this round (null if none).</summary>
        public RoundModifier ActiveModifier { get; private set; }

        public static FightBonus BonusFor(PlayerState p, RoundModifier modifier, BattlefieldDef battlefield = null)
        {
            var fb = BonusFor(p);
            modifier?.FightEffect?.Invoke(fb);
            battlefield?.FightEffect?.Invoke(fb);
            return fb;
        }

        /// <summary>The battlefield in effect (null if none) and the last round it lasts.</summary>
        public BattlefieldDef ActiveBattlefield { get; private set; }
        public int BattlefieldLastRound { get; private set; }
        /// <summary>Rounds the battlefield still lasts, this one included (0 if none).</summary>
        public int BattlefieldRoundsLeft => ActiveBattlefield == null ? 0 : Math.Max(0, BattlefieldLastRound - Round + 1);
        readonly List<string> usedBattlefields = new List<string>();

        public static FightBonus BonusFor(PlayerState p)
        {
            var b = new FightBonus
            {
                StackSize = d => StackSizeFor(p, d),
                ScrollOfAttack = p.HasItem(i => i.ScrollOfAttack),
                HolyWater = p.HasItem(i => i.HolyWater),
                T5DamageReduction = p.HasItem(i => i.TowerShield) ? 1 : 0,
                InjuredTargetBonus = (p.Hero?.InjuredDamageBonus ?? 0) + (p.HasPotion(Extras.Bloodlust) ? 1 : 0),
                ShroudRevive = p.HasItem(i => i.Shroud) ? 2 : 0,
                Ballistas = p.ExtraCount(Extras.Ballista),
                Tents = p.ExtraCount(Extras.FirstAidTent),
                Catapults = p.ExtraCount(Extras.Catapult),
                LowTierHealthUpTo = p.TreeLevel,
                PotionHealth = p.HasPotion(Extras.Bigness) ? 1 : 0,
                MinGiantSlayer = p.HasPotion(Extras.Bravery) ? 1 : 0,
                FirstCardsImmune = p.HasPotion(Extras.Resistance) ? (p.Rules?.ResistancePotionUnits ?? 4) : 0,
                GuildLevel = p.GuildLevel,
                BuffBonus = p.Hero?.BuffBonus ?? 0,
                HexStart = p.Hero?.HexStart ?? 0,
                VentLevel = p.VentLevel,
                Wildfire = p.Hero?.Wildfire ?? false,
                FirstSummonFront = p.Hero?.GateOpener ?? false,
                SkipFirstCooldownPerTier = p.Hero?.Conductor ?? false,
                Tunnels = p.TunnelsLevel,                                   // Dungeon and Fortress (1 Jan)
                FirstBlood = p.Hero?.FirstBlood ?? false,
                MazeMinotaurs = p.Hero?.MazeMinotaurs ?? false,
                BloodFrenzy = p.Hero?.BloodFrenzy ?? false,
                SuckingMud = p.Hero?.SuckingMud ?? false,
                FlyCloud = p.Hero?.FlyCloud ?? false,
                ScarCounts = p.ScarCounts.Count > 0 ? new Dictionary<string, int>(p.ScarCounts) : null,
            };
            foreach (var it in p.Items) it.FightEffect?.Invoke(b);   // items that act in fights (27 Dec: Smoke Bombs, Caltrops, Talisman, Golden Fleece)
            if (p.HasFactionBuilding(3))
                switch (FactionBuildings.Unique(p.Faction))
                {
                    case UniqueEffect.ExtraHealth: b.ExtraHealth = 1; break;
                    case UniqueEffect.FirstStrike: b.FirstAttackBonus = 1; break;
                    case UniqueEffect.Rage: b.InjuredAttackBonus = 1; break;
                    case UniqueEffect.RangedPower: b.RangedAttackBonus = 1; break;
                    case UniqueEffect.FirstStrike2: b.FirstAttackBonus = 2; break;
                    case UniqueEffect.Wound: b.Wounding = true; break;
                    case UniqueEffect.Bloodthirst: b.KillAttackBonusCap = 2; break;
                    case UniqueEffect.Bloodthirst3: b.KillAttackBonusCap = 3; break;
                    case UniqueEffect.Undying: b.ExtraHealth = 1; b.ExtraHealthHordeOnly = true; break;
                    case UniqueEffect.ReviveBoost: b.ReviveBonus = 1; break;
                    case UniqueEffect.Amplify: b.Amplify = 1; break;
                    case UniqueEffect.LongBurn: b.LongBurn = true; break;
                    case UniqueEffect.HotBurn: b.HotBurn = true; break;
                    case UniqueEffect.Labyrinth: b.Labyrinth = true; break;
                    case UniqueEffect.BloodObelisk: b.BloodObelisk = true; break;
                    case UniqueEffect.CouncilOak: b.CouncilOak = true; break;
                }
            p.Rules?.Map?.Bonus?.Invoke(p, b);   // a campaign map's fight effects
            return b;
        }
        /// <summary>Sim: fights, activations and fights that hit the activation cap, by pairing ("Inferno-Orcs").</summary>
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long[]> FightLengths = new System.Collections.Concurrent.ConcurrentDictionary<string, long[]>();
        RoundRecord current;
        TurnContext[] turns;
        Fight currentFight;

        /// <summary>Gold each player received at the start of the round in progress (0 outside a round).</summary>
        public int CurrentIncome => current?.Income ?? 0;
        /// <summary>The modifier revealed this round, if any.</summary>
        public string CurrentModifier => current?.Modifier;

        /// <summary>True between BeginRound and EndRound.</summary>
        public bool InRound => current != null;
        /// <summary>The fight of the round in progress, once BeginFight has been called.</summary>
        public Fight CurrentFight => currentFight;

        /// <summary>Start of round: round number, shared income, pool growth. Opens both buy phases.</summary>
        public void BeginRound()
        {
            if (IsOver) throw new InvalidOperationException("The game is over");
            if (current != null) throw new InvalidOperationException("A round is already in progress");
            Round++;
            current = new RoundRecord { Round = Round };
            var map = Rules.Map;
            if (map != null) current.Income = map.Income(Rules, Round, 0);   // a campaign map: its own draws from its start round
            else
            {
                var (min, max) = Rules.IncomeRange(Round);
                current.Income = min == max ? min : Rng.Range(min, max);
            }
            foreach (var p in Everyone)
            {
                p.Round = Round;
                p.SecondFront = null;   // Fortress 3: each round starts from the even split
                int income = map != null ? map.Income(Rules, Round, p.Index) : current.Income;
                p.RoundIncome = income;
                p.OpenSelling(SellEvent.None);
                p.Gold += income + p.IncomeBonus;
                p.EconomyAtRoundStart(Round, Rng);   // loan repaid, deposits and crystals due (26 Dec)
                p.GrowPools(Round);
                p.GuildRoundStart(Round);   // Mercenary Guild (28 Dec): the cheapest offer leaves, a new one arrives
                map?.RoundStart?.Invoke(p, Round);
            }
            if (StartItems != null && Round == StartItemsRound && Round > 1) GiveStartItems();
            int interval = Math.Max(1, Rules.ItemInterval);
            int itemTier = Round % interval == 0 ? Round / interval : 0;
            ActiveModifier = null;
            // Battlefields (23 Dec): one starts in rounds 3, 7, 11, 15 and lasts 3 rounds; drawn without repeats.
            bool battlefieldStarts = false;
            if (Rules.UseBattlefields)
            {
                if (ActiveBattlefield != null && Round > BattlefieldLastRound) ActiveBattlefield = null;
                if (ActiveBattlefield == null && Battlefields.StartRounds.Contains(Round))
                {
                    var left = Battlefields.Pool.Where(b => !usedBattlefields.Contains(b.Name)).ToList();
                    var setField = map?.SetFor(Round)?.Battlefield is string bf ? Battlefields.Named(bf) : null;   // a campaign map's
                    if (setField != null || left.Count > 0)
                    {
                        ActiveBattlefield = setField ?? left[Rng.Next(left.Count)];
                        usedBattlefields.Add(ActiveBattlefield.Name);
                        BattlefieldLastRound = Round + Battlefields.Duration - 1;
                        battlefieldStarts = true;
                    }
                }
                current.Battlefield = ActiveBattlefield?.Name;
                foreach (var p in Everyone) { p.Battlefield = ActiveBattlefield; p.BattlefieldLastRound = BattlefieldLastRound; }
            }
            current.Event = Calendar.EventAt(Round, Rules);
            if (current.Event == RoundEvent.Camp)
            {
                int tier = Calendar.CampTier(Round);
                foreach (var p in Everyone)
                {
                    var pool = Mercenaries.ForTier(tier).ToList();
                    var offer = new List<UnitDef>();
                    while (offer.Count < 2 && pool.Count > 0) { int k = Rng.Next(pool.Count); offer.Add(pool[k]); pool.RemoveAt(k); }
                    if (SetCamp(map, p) is string[] setCamp) offer = setCamp.Select(Mercenaries.Named).Where(u => u != null).ToList();
                    p.CampOffer = offer.ToArray();
                    if (p.AllyNumber == 0) current.CampOffers[p.Index] = p.CampOffer;
                }
                current.Modifier = $"Mercenary Camp: hire a T{tier}.5 mercenary";
            }
            else if (current.Event == RoundEvent.Merchant)
            {
                foreach (var p in Everyone)
                {
                    p.MerchantOffer = map?.SetFor(Round)?.Merchant is string[] setItems ? Merchant.SetOffer(p, setItems, Rules) : Merchant.Offer(p, Round, Rules, Rng);
                    if (p.AllyNumber == 0) current.MerchantOffers[p.Index] = p.MerchantOffer;
                }
                current.Modifier = "Travelling Merchant: buy an item";
            }
            else if (battlefieldStarts) { }   // a new battlefield replaces this round's daily modifier
            else if (Rules.UseItems && itemTier >= 1 && itemTier <= 5)
            {
                // Item round: each player is offered two items of this tier, instead of the usual modifier.
                foreach (var p in Everyone)
                {
                    var pool = Items.Offerable(itemTier, p.Faction.Name).Where(i => !p.Items.Contains(i)).ToList();   // never one you own (user, 26 Dec)
                    var offer = new List<ItemDef>();
                    while (offer.Count < 2 && pool.Count > 0) { int k = Rng.Next(pool.Count); offer.Add(pool[k]); pool.RemoveAt(k); }
                    if (SetItems(map, p) is string[] setOffer) offer = setOffer.Select(map.Item).Where(i => i != null).ToList();
                    p.PendingOffer = offer.ToArray();
                }
                current.Modifier = $"Item round: choose a T{itemTier} item";
            }
            else if (Rules.UseModifiers && WitchHutRound > 0 && Round == WitchHutRound)
            {
                foreach (var p in players)
                    if (Rng.Next(2) == 0 && p.Gold >= WitchHutPrice) { p.Gold -= WitchHutPrice; curseLeft[p.Index] = 3; cursers |= 1 << p.Index; }
                current.Modifier = "Witch's Hut (test): pay to curse the opponent";
            }
            else if (Rules.UseModifiers)
            {
                // With battlefields the fight modifiers live there, so the daily bank is economy-only.
                var available = modifierBank.Where(m => m.AvailableFrom <= Round && !(Rules.UseBattlefields && m.FightEffect != null)
                    && (RemovedModifiers == null || !RemovedModifiers.Any(r => m.Name.StartsWith(r, StringComparison.OrdinalIgnoreCase)))).ToList();
                if (available.Count > 0)
                {
                    var m = available[Rng.Next(available.Count)];
                    if (ForcedModifiers != null && ForcedModifiers.TryGetValue(Round, out var forced))   // simulator test (27 Dec)
                        m = available.FirstOrDefault(x => x.Name.StartsWith(forced, StringComparison.OrdinalIgnoreCase)) ?? m;
                    if (map?.SetFor(Round)?.DailyEvent is string setEvent)   // a campaign map's set daily event
                        m = modifierBank.FirstOrDefault(x => x.Name.StartsWith(setEvent, StringComparison.OrdinalIgnoreCase)) ?? m;
                    m.Apply(this);
                    current.Modifier = m.Name;
                    ActiveModifier = m;
                }
            }
            foreach (var p in Everyone) p.OpenSoulMarket();   // Inferno's Soul Exchange (user, 30 Dec): after the day's selling event, if any
            turns = new[] { new TurnContext(this, 0), new TurnContext(this, 1) };
            allyTurns = new[] { allies[0].Select(a => new TurnContext(this, a)).ToArray(), allies[1].Select(a => new TurnContext(this, a)).ToArray() };
            roundStart = new[] { players[0].Clone(Rules), players[1].Clone(Rules) };
        }

        /// <summary>A player's set camp on a campaign map: the seat's own, or an ally's.</summary>
        static string[] SetCamp(MapRules map, PlayerState p)
        {
            var set = map?.SetFor(p.Round);
            if (set == null) return null;
            if (p.AllyNumber == 0) return set.Camp[p.Index];
            return set.AllyCamp.TryGetValue(p.AllyNumber, out var c) ? c : null;
        }

        static string[] SetItems(MapRules map, PlayerState p)
        {
            var set = map?.SetFor(p.Round);
            if (set == null) return null;
            if (p.AllyNumber == 0) return set.Items[p.Index];
            return set.AllyItems.TryGetValue(p.AllyNumber, out var c) ? c : null;
        }

        /// <summary>Campaign, Inferno maps: an ally's buy phase this round.</summary>
        public TurnContext AllyTurn(int seat, int k)
        {
            if (current == null || currentFight != null) throw new InvalidOperationException("No buy phase is open");
            return allyTurns[seat][k];
        }

        /// <summary>Campaign, Inferno maps: every ally takes its buy phase (its item first, at random unless its AI chooses).</summary>
        public void RunAllies()
        {
            for (int seat = 0; seat < 2; seat++)
                for (int k = 0; k < allies[seat].Count; k++)
                {
                    var p = allies[seat][k];
                    var ctl = allyControllers[seat][k];
                    if (p.PendingOffer is ItemDef[] offer && offer.Length > 0)
                        TakeItem(p, ctl is IItemChooser chooser ? Math.Max(0, Math.Min(offer.Length - 1, chooser.ChooseItem(p, players[1 - seat], offer, Round, Rng))) : Rng.Next(offer.Length));
                    ctl.TakeTurn(allyTurns[seat][k]);
                }
        }

        void TakeItem(PlayerState p, int index)
        {
            var offer = p.PendingOffer;
            if (offer == null || offer.Length == 0 || index < 0 || index >= offer.Length) return;
            p.PendingOffer = null;
            p.ItemHistory.Add(new ItemPick { Round = Round, Tier = offer[index].Tier, Offered = offer, Picked = offer[index] });
            p.AddItem(offer[index], Round);
        }

        /// <summary>The buy phase of <paramref name="player"/> in the current round (apply actions through it).</summary>
        public TurnContext BuyTurn(int player)
        {
            if (current == null || currentFight != null) throw new InvalidOperationException("No buy phase is open");
            return turns[player];
        }

        /// <summary>Lets the player's controller take its buy phase. Players decide independently; nothing is shared.
        /// AIs pick their item at random (user rule, 20 Dec).</summary>
        public void RunController(int player)
        {
            var offer = players[player].PendingOffer;
            if (offer != null)
                ChooseItem(player, controllers[player] is IItemChooser chooser
                    ? Math.Max(0, Math.Min(offer.Length - 1, chooser.ChooseItem(players[player], players[1 - player], offer, Round, Rng)))
                    : Rng.Next(offer.Length));
            controllers[player].TakeTurn(BuyTurn(player));
        }

        /// <summary>Take item <paramref name="index"/> of the player's current offer. False if there is no offer.</summary>
        public bool ChooseItem(int player, int index)
        {
            var p = players[player];
            var offer = p.PendingOffer;
            if (offer == null || offer.Length == 0 || index < 0 || index >= offer.Length) return false;
            p.PendingOffer = null;
            p.ItemHistory.Add(new ItemPick { Round = Round, Tier = offer[index].Tier, Offered = offer, Picked = offer[index] });
            p.AddItem(offer[index], Round);
            return true;
        }

        /// <summary>Closes both buy phases and sets up the round's fight (not yet run: call Run or Step on it).</summary>
        public Fight BeginFight()
        {
            if (current == null) throw new InvalidOperationException("No round in progress");
            if (currentFight != null) return currentFight;
            for (int i = 0; i < 2; i++)
            {
                if (players[i].PendingOffer != null) ChooseItem(i, Rng.Next(players[i].PendingOffer.Length));   // no choice made: random
                players[i].FreezeSkipped(Round);   // Crystal Cavern (user, 28 Dec): an untaken camp or merchant is frozen there
                players[i].CampOffer = null;       // the camp and the merchant leave at the end of the buy phase
                players[i].MerchantOffer = null;
                players[i].OpenSelling(SellEvent.None);
                current.Actions[i] = turns[i].Taken.ToList();
                current.GoldAfterTurn[i] = players[i].Gold;
                current.Armies[i] = players[i].Army.Concat(allies[i].SelectMany(a => a.Army)).ToList();
            }
            foreach (var a in allies[0].Concat(allies[1]))
            {
                if (a.PendingOffer != null) TakeItem(a, Rng.Next(a.PendingOffer.Length));
                a.FreezeSkipped(Round);
                a.CampOffer = null;
                a.MerchantOffer = null;
                a.OpenSelling(SellEvent.None);
            }
            current.FirstSide = NextFirstSide;
            NextFirstSide = 1 - NextFirstSide;
            var armyA = players[0].FightArmy();
            var armyB = players[1].FightArmy();
            var bonuses = new[] { WithFresh(0, BonusFor(players[0], ActiveModifier, ActiveBattlefield)), WithFresh(1, BonusFor(players[1], ActiveModifier, ActiveBattlefield)) };
            // campaign, Inferno maps: the allies' decks join their seat's; each card keeps its owner, whose bonus counts for it
            FightBonus[][] allyBonuses = null;
            List<int>[] owners = null;
            if (allies[0].Count + allies[1].Count > 0)
            {
                allyBonuses = new FightBonus[2][];
                owners = new List<int>[2];
                var armies = new[] { armyA, armyB };
                for (int seat = 0; seat < 2; seat++)
                {
                    owners[seat] = Enumerable.Repeat(0, armies[seat].Count).ToList();
                    allyBonuses[seat] = allies[seat].Select(a => WithFresh(a, allyTurns[seat][a.AllyNumber - 1], BonusFor(a, ActiveModifier, ActiveBattlefield))).ToArray();
                    foreach (var a in allies[seat])
                    {
                        var army = a.FightArmy();
                        armies[seat].AddRange(army);
                        owners[seat].AddRange(Enumerable.Repeat(a.AllyNumber, army.Count));
                    }
                }
            }
            for (int i = 0; i < 2; i++) if (curseLeft[i] > 0) bonuses[i].Cast(0, 1, 3);   // Witch's Hut test
            secondFront = null;
            replay2 = null;
            if (Rules.Map?.TwoFronts ?? false)   // Fortress 3: each half fights its own battle, the first front and then the second
            {
                var halves = new (List<UnitDef> one, List<UnitDef> two)[2];
                for (int i = 0; i < 2; i++)
                {
                    var p = players[i];
                    var (one, two) = Fronts.Split(p.Army, p.SecondFront);
                    halves[i] = (one.Select(p.FightDef).ToList(), two.Select(p.FightDef).ToList());
                }
                armyA = halves[0].one;
                armyB = halves[1].one;
                var bonuses2 = bonuses.Select(b => b?.Clone()).ToArray();
                ulong seed2 = Rng.NextULong();
                int first2 = current.FirstSide, cap2 = Rules.FightActivationCap;
                var a2 = halves[0].two;
                var b2 = halves[1].two;
                if (!lookahead) { var rb = bonuses2.Select(b => b?.Clone()).ToArray(); replay2 = () => new Fight(a2.ToList(), b2.ToList(), first2, new SeededRng(seed2), cap2, bonuses: rb.Select(b => b?.Clone()).ToArray()); }
                secondFront = new Fight(a2, b2, first2, new SeededRng(seed2), cap2, bonuses: bonuses2, recordEvents: !lookahead);
            }
            if (!lookahead)   // 30 Dec: an AI's look-ahead is never replayed, and nobody reads its fights' logs
            {
                // what a replay needs, taken before the fight uses any of it
                var replayBonuses = bonuses.Select(b => b?.Clone()).ToArray();
                var replayRng = Rng.Copy();
                int first = current.FirstSide, cap = Rules.FightActivationCap;
                var replayAllies = allyBonuses?.Select(side => side.Select(b => b?.Clone()).ToArray()).ToArray();
                var replayOwners = owners;
                replay = () => new Fight(armyA.ToList(), armyB.ToList(), first, replayRng.Copy(), cap, bonuses: replayBonuses.Select(b => b?.Clone()).ToArray(),
                    allies: replayAllies?.Select(side => side.Select(b => b?.Clone()).ToArray()).ToArray(), owners: replayOwners);
            }
            currentFight = new Fight(armyA, armyB, current.FirstSide, Rng, Rules.FightActivationCap, bonuses: bonuses, recordEvents: !lookahead, allies: allyBonuses, owners: owners);
            return currentFight;
        }

        Func<Fight> replay, replay2;
        Fight secondFront;

        /// <summary>Fortress 3: this round's second front (played after the first), or null.</summary>
        public Fight SecondFront => secondFront;

        /// <summary>Fortress 3: the latest second front again from its start (null if the round had one front).</summary>
        public Fight ReplaySecondFront() => replay2?.Invoke();

        /// <summary>
        /// The latest fight again from its start, identical (user, 26 Dec: Replay fight): same cards, order, bonuses and
        /// random numbers. A new Fight each call; null before the first fight. It never touches the game.
        /// </summary>
        public Fight ReplayLastFight() => replay?.Invoke();

        public bool HasReplay => replay != null;

        /// <summary>After the fight has finished: score it, record the round and check for a winner.</summary>
        public void EndRound()
        {
            if (currentFight == null || !currentFight.IsOver) throw new InvalidOperationException("The fight is not finished");
            var rec = current;
            var fight = currentFight;
            var front2 = secondFront;
            if (front2 != null && !front2.IsOver) front2.Run();   // the sim plays the second front straight after the first
            current = null;
            currentFight = null;
            secondFront = null;
            turns = null;
            roundStart = null;

            rec.FightResult = front2 == null ? fight.Result : Fronts.Combine(fight.Result, front2.Result);
            var fights = front2 == null ? new[] { fight } : new[] { fight, front2 };
            {   // Inferno (30 Dec): fight lengths by pairing, to see whether summons make fights run long
                var key = string.CompareOrdinal(players[0].Faction.Name, players[1].Faction.Name) <= 0
                    ? players[0].Faction.Name + "-" + players[1].Faction.Name : players[1].Faction.Name + "-" + players[0].Faction.Name;
                var arr = FightLengths.GetOrAdd(key, _ => new long[3]);
                System.Threading.Interlocked.Increment(ref arr[0]);
                System.Threading.Interlocked.Add(ref arr[1], fight.Result.Activations);
                if (fight.Result.Reason == FightEndReason.ActivationCap) System.Threading.Interlocked.Increment(ref arr[2]);
            }
            if (Rules.KeepFights) { rec.Fight = fight; rec.SecondFight = front2; }
            for (int i = 0; i < players.Length; i++)
            {
                foreach (var f in fights)   // Fortress 3: each front is a fight of its own for these
                {
                    int deaths = f.Deaths[0] + f.Deaths[1];
                    int corpses = Rules.Corpses == CorpseSource.Enemy ? f.Deaths[1 - i] : Rules.Corpses == CorpseSource.All ? deaths : f.Deaths[i];
                    players[i].AddCorpses(Rules.Map?.Corpses?.Invoke(players[i], corpses) ?? corpses);   // a campaign map may change it (Undead 3)
                    Rules.Map?.AfterFightSeen?.Invoke(players[i], f);
                    players[i].AddHarvest(f.Deaths[1 - i]);   // Organ Harvester (26 Dec)
                    players[i].AfterFight(f, Rng);            // the Tree of Learning (Elves), the Scar Pit (Fortress)
                }
                if (Rules.Map?.AfterFight != null)   // a campaign map (Orcs 2: gold for wins)
                {
                    var res = rec.FightResult;
                    int outcome = res.Outcome == Combat.FightOutcome.Draw ? 0 : (res.Outcome == Combat.FightOutcome.AWins) == (i == 0) ? 1 : -1;
                    Rules.Map.AfterFight(players[i], outcome, Round);
                }
                players[i].EndOfRound();
                foreach (var ally in allies[i])   // campaign, Inferno maps: each ally as its seat
                {
                    foreach (var f in fights)
                    {
                        ally.AddCorpses(Rules.Map?.Corpses?.Invoke(ally, f.Deaths[1 - i]) ?? f.Deaths[1 - i]);
                        Rules.Map?.AfterFightSeen?.Invoke(ally, f);
                        ally.AddHarvest(f.Deaths[1 - i]);
                        ally.AfterFight(f, Rng);
                    }
                    if (Rules.Map?.AfterFight != null)
                    {
                        var res = rec.FightResult;
                        Rules.Map.AfterFight(ally, res.Outcome == Combat.FightOutcome.Draw ? 0 : (res.Outcome == Combat.FightOutcome.AWins) == (i == 0) ? 1 : -1, Round);
                    }
                    ally.EndOfRound();
                }
            }
            for (int i = 0; i < 2; i++)
                if (curseLeft[i] > 0)
                {
                    curseLeft[i]--;
                    if (lookahead || cursers == 3) continue;
                    System.Threading.Interlocked.Increment(ref WitchHutStats[2]);
                    if ((i == 0 ? rec.FightResult.PointsA : rec.FightResult.PointsB) > (i == 0 ? rec.FightResult.PointsB : rec.FightResult.PointsA))
                        System.Threading.Interlocked.Increment(ref WitchHutStats[3]);
                }
            players[0].Points += rec.FightResult.PointsA;
            players[1].Points += rec.FightResult.PointsB;
            rec.PointsAfter[0] = players[0].Points;
            rec.PointsAfter[1] = players[1].Points;
            history.Add(rec);

            // Win check: reach the target and be strictly ahead; a tie at or above it plays on.
            int a = players[0].Points, b = players[1].Points;
            int decided = Rules.Map?.Decide?.Invoke(players[0], players[1]) ?? -1;   // a campaign map's own end (Mages 3)
            if (decided >= 0)
            {
                Winner = decided;
                EndReason = GameEndReason.PointsReached;
            }
            else if (Math.Max(a, b) >= Rules.PointsToWin && a != b)
            {
                Winner = a > b ? 0 : 1;
                EndReason = GameEndReason.PointsReached;
                if (!lookahead && cursers == 3) System.Threading.Interlocked.Increment(ref WitchHutStats[4]);
                if (!lookahead && (cursers == 1 || cursers == 2))
                {
                    System.Threading.Interlocked.Increment(ref WitchHutStats[0]);
                    if (cursers == 1 << Winner) System.Threading.Interlocked.Increment(ref WitchHutStats[1]);
                }
            }
            else if (Round >= Rules.RoundLimit)
            {
                Winner = -1;
                EndReason = GameEndReason.RoundLimit;
            }
        }

        public string LogText(bool includeFights = false)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"A = {players[0].Faction.Name} ({controllers[0].Name}), B = {players[1].Faction.Name} ({controllers[1].Name}), seed {Rng.Seed}");
            foreach (var r in history)
            {
                sb.AppendLine($"Round {r.Round}: income +{r.Income}" + (r.Modifier != null ? $" · modifier: {r.Modifier}" : "") + (r.Battlefield != null ? $" · battlefield: {r.Battlefield}" : ""));
                for (int i = 0; i < 2; i++)
                {
                    string acts = r.Actions[i].Count == 0 ? "nothing" : string.Join(", ", r.Actions[i]);
                    sb.AppendLine($"  {Fight.SideLabel(i)} {acts}  ({r.GoldAfterTurn[i]}g left, army of {r.Armies[i].Count})");
                }
                sb.AppendLine($"  Fight ({Fight.SideLabel(r.FirstSide)} first): {r.FightResult}. Score {r.PointsAfter[0]}-{r.PointsAfter[1]}");
                if (includeFights && r.Fight != null)
                    foreach (var line in r.Fight.LogText().Split('\n'))
                        if (line.Trim().Length > 0) sb.AppendLine("    " + line.TrimEnd());
            }
            sb.AppendLine(EndReason == GameEndReason.PointsReached
                ? $"{Fight.SideLabel(Winner)} ({players[Winner].Faction.Name}) wins {players[0].Points}-{players[1].Points} after {Round} rounds"
                : $"Draw: round limit reached at {players[0].Points}-{players[1].Points}");
            for (int i = 0; i < 2; i++) sb.AppendLine($"  {Fight.SideLabel(i)}: {players[i].Summary()}");
            return sb.ToString();
        }
    }
}
