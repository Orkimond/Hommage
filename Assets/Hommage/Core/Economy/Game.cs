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
        public int FirstSide { get; internal set; }
        public IReadOnlyList<TurnAction>[] Actions { get; } = new IReadOnlyList<TurnAction>[2];
        /// <summary>Gold left after each player's buy phase.</summary>
        public int[] GoldAfterTurn { get; } = new int[2];
        /// <summary>Armies as they fought this round.</summary>
        public IReadOnlyList<UnitDef>[] Armies { get; } = new IReadOnlyList<UnitDef>[2];
        public FightResult FightResult { get; internal set; }
        /// <summary>The fight itself (event log); null when GameRules.KeepFights is off.</summary>
        public Fight Fight { get; internal set; }
        public int[] PointsAfter { get; } = new int[2];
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
        readonly List<RoundRecord> history = new List<RoundRecord>();

        public Game(FactionDef factionA, FactionDef factionB, IPlayerController controllerA, IPlayerController controllerB,
            GameRules rules, SeededRng rng, HeroDef heroA = null, HeroDef heroB = null)
        {
            Rules = rules ?? new GameRules();
            Rng = rng ?? throw new ArgumentNullException(nameof(rng));
            players = new[] { new PlayerState(0, factionA, Rules), new PlayerState(1, factionB, Rules) };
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
        }

        /// <summary>Each player's state at the start of the current round (after income, growth and the modifier),
        /// before anyone bought: what a look-ahead may assume about the opponent without peeking at this turn's purchases.</summary>
        PlayerState[] roundStart;

        Game(Game from, int me, IPlayerController myController, IPlayerController opponentController, SeededRng rng)
        {
            Rules = from.Rules.Clone();
            Rules.KeepFights = false;
            Rng = rng;
            int opp = 1 - me;
            players = new PlayerState[2];
            players[me] = from.players[me].Clone(Rules);
            players[opp] = (from.roundStart?[opp] ?? from.players[opp]).Clone(Rules);
            controllers = new IPlayerController[2];
            controllers[me] = myController;
            controllers[opp] = opponentController;
            Round = from.Round;
            NextFirstSide = from.NextFirstSide;
            Winner = from.Winner;
            EndReason = from.EndReason;
            history.AddRange(from.history);
            ActiveModifier = from.ActiveModifier;
            if (from.current != null)
            {
                current = new RoundRecord { Round = from.current.Round, Income = from.current.Income, Modifier = from.current.Modifier };
                turns = new[] { new TurnContext(this, 0), new TurnContext(this, 1) };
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
            BeginFight().Run();
            EndRound();
            return !IsOver;
        }

        // ---------- Step-by-step rounds (for a human player): BeginRound -> BuyTurn / RunController -> BeginFight -> EndRound ----------

        readonly List<RoundModifier> modifierBank = RoundModifier.Bank();
        /// <summary>1 = alone, 2 = pair, 3 = triple: Horde units always pair, and make triples once their tier's pairing building is built.</summary>
        public static int StackSizeFor(PlayerState p, UnitDef u)
        {
            bool tierPaired = IsPaired(p, u);
            return u.Horde ? (tierPaired ? 3 : 2) : (tierPaired ? 2 : 1);
        }

        public static bool IsPaired(PlayerState p, UnitDef u) =>
            (u.Tier == 1 && p.HasFactionBuilding(1)) || (u.Tier == 2 && p.HasFactionBuilding(2))
            || (u.Tier == 3 && p.HasFactionBuilding(3) && FactionBuildings.Unique(p.Faction) == UniqueEffect.PairTier3);

        /// <summary>A player's fight bonuses from faction buildings.</summary>
        /// <summary>Fresh Recruits: count this round's purchases per fight card.</summary>
        FightBonus WithFresh(int i, FightBonus b)
        {
            if (!b.FreshRecruits || turns == null) return b;
            b.FreshCounts = turns[i].Taken.Where(a => a.Kind == TurnActionKind.Buy).GroupBy(a => players[i].FightDef(a.Unit)).ToDictionary(g => g.Key, g => g.Count());
            return b;
        }

        /// <summary>The round modifier in effect this round (null if none).</summary>
        public RoundModifier ActiveModifier { get; private set; }

        public static FightBonus BonusFor(PlayerState p, RoundModifier modifier)
        {
            var fb = BonusFor(p);
            modifier?.FightEffect?.Invoke(fb);
            return fb;
        }

        public static FightBonus BonusFor(PlayerState p)
        {
            var b = new FightBonus
            {
                StackSize = d => StackSizeFor(p, d),
                ScrollOfAttack = p.HasItem(i => i.ScrollOfAttack),
                HolyWater = p.HasItem(i => i.HolyWater),
                T5DamageReduction = p.HasItem(i => i.TowerShield) ? 1 : 0,
                InjuredTargetBonus = p.Hero?.InjuredDamageBonus ?? 0,
                ShroudRevive = p.HasItem(i => i.Shroud) ? 2 : 0,
            };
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
                }
            return b;
        }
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
            var (min, max) = Rules.IncomeRange(Round);
            current.Income = min == max ? min : Rng.Range(min, max);
            foreach (var p in players)
            {
                p.Gold += current.Income + p.IncomeBonus;
                p.GrowPools(Round);
            }
            int interval = Math.Max(1, Rules.ItemInterval);
            int itemTier = Round % interval == 0 ? Round / interval : 0;
            ActiveModifier = null;
            if (Rules.UseItems && itemTier >= 1 && itemTier <= 5)
            {
                // Item round: each player is offered two items of this tier, instead of the usual modifier.
                foreach (var p in players)
                {
                    var pool = Items.Offerable(itemTier, p.Faction.Name).ToList();
                    var offer = new List<ItemDef>();
                    while (offer.Count < 2 && pool.Count > 0) { int k = Rng.Next(pool.Count); offer.Add(pool[k]); pool.RemoveAt(k); }
                    p.PendingOffer = offer.ToArray();
                }
                current.Modifier = $"Item round: choose a T{itemTier} item";
            }
            else if (Rules.UseModifiers)
            {
                var available = modifierBank.Where(m => m.AvailableFrom <= Round).ToList();
                if (available.Count > 0)
                {
                    var m = available[Rng.Next(available.Count)];
                    m.Apply(this);
                    current.Modifier = m.Name;
                    ActiveModifier = m;
                }
            }
            turns = new[] { new TurnContext(this, 0), new TurnContext(this, 1) };
            roundStart = new[] { players[0].Clone(Rules), players[1].Clone(Rules) };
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
                current.Actions[i] = turns[i].Taken.ToList();
                current.GoldAfterTurn[i] = players[i].Gold;
                current.Armies[i] = players[i].Army.ToList();
            }
            current.FirstSide = NextFirstSide;
            NextFirstSide = 1 - NextFirstSide;
            currentFight = new Fight(players[0].FightArmy(), players[1].FightArmy(), current.FirstSide, Rng, Rules.FightActivationCap,
                bonuses: new[] { WithFresh(0, BonusFor(players[0], ActiveModifier)), WithFresh(1, BonusFor(players[1], ActiveModifier)) });
            return currentFight;
        }

        /// <summary>After the fight has finished: score it, record the round and check for a winner.</summary>
        public void EndRound()
        {
            if (currentFight == null || !currentFight.IsOver) throw new InvalidOperationException("The fight is not finished");
            var rec = current;
            var fight = currentFight;
            current = null;
            currentFight = null;
            turns = null;
            roundStart = null;

            rec.FightResult = fight.Result;
            if (Rules.KeepFights) rec.Fight = fight;
            players[0].Points += rec.FightResult.PointsA;
            players[1].Points += rec.FightResult.PointsB;
            rec.PointsAfter[0] = players[0].Points;
            rec.PointsAfter[1] = players[1].Points;
            history.Add(rec);

            // Win check: reach the target and be strictly ahead; a tie at or above it plays on.
            int a = players[0].Points, b = players[1].Points;
            if (Math.Max(a, b) >= Rules.PointsToWin && a != b)
            {
                Winner = a > b ? 0 : 1;
                EndReason = GameEndReason.PointsReached;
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
                sb.AppendLine($"Round {r.Round}: income +{r.Income}" + (r.Modifier != null ? $" · modifier: {r.Modifier}" : ""));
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
