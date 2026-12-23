using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.Play
{
    public enum SessionPhase { Setup, Buying, Fighting, FightOver, GameOver }

    /// <summary>
    /// A game of you (seat A) against an AI (seat B), driven one decision at a time.
    /// Setup → Buying → Fighting (step through the fight) → FightOver → Buying of the next round … → GameOver.
    /// The Unity front end only reads this and calls its methods, so the whole flow is testable without Unity.
    /// </summary>
    public sealed class GameSession
    {
        public const int You = 0;
        public const int Opponent = 1;

        public GameData Data { get; }
        public Game Game { get; private set; }
        public SessionPhase Phase { get; private set; } = SessionPhase.Setup;
        /// <summary>The fight being shown (current round while Fighting / FightOver, the last one at GameOver).</summary>
        public Fight Fight { get; private set; }
        public IPlayerController OpponentController { get; private set; }
        /// <summary>Feedback for the last thing you tried (e.g. why a purchase is not allowed).</summary>
        public string Message { get; private set; } = "";
        public ulong Seed { get; private set; }

        /// <summary>Raised after every change, so a view can redraw.</summary>
        public event Action Changed;

        /// <summary>
        /// Everything you did this game, one command per line (start settings, purchases, items, steps...). The game is
        /// deterministic, so replaying the journal with the same opponent AI rebuilds it exactly (mobile save/resume, M4).
        /// </summary>
        public List<string> Journal { get; } = new List<string>();
        bool replaying;
        void Record(string entry) { if (!replaying) Journal.Add(entry); }

        /// <summary>Rebuilds a game from <see cref="Journal"/> lines. False if the journal is empty or does not match.</summary>
        public bool Replay(IReadOnlyList<string> journal, IPlayerController opponent)
        {
            if (journal == null || journal.Count == 0 || !journal[0].StartsWith("start|")) return false;
            try
            {
                replaying = true;
                foreach (var line in journal)
                {
                    var p = line.Split('|');
                    switch (p[0])
                    {
                        case "start": StartGame(p[1], p[2], ulong.Parse(p[3]), opponent: opponent, yourHero: p[4].Length == 0 ? null : p[4]); break;
                        case "apply":
                            var kind = (TurnActionKind)Enum.Parse(typeof(TurnActionKind), p[1]);
                            int tier = int.Parse(p[2]);
                            var unit = p[3].Length == 0 ? null : Game.Players[You].Faction.Units.First(u => u.Name == p[3]);
                            Apply(kind == TurnActionKind.Build ? TurnAction.Build(tier) : kind == TurnActionKind.BuildUpgrade ? TurnAction.BuildUpgrade(tier)
                                : kind == TurnActionKind.BuildFaction ? TurnAction.BuildFaction(tier) : kind == TurnActionKind.Buy ? TurnAction.Buy(unit) : TurnAction.Upgrade(unit));
                            break;
                        case "act": Apply(Openings.Decode(Game.Players[You].Faction, line.Substring(4))); break;   // any action, by its opening-book code
                        case "auto": AutoBuy(); break;
                        case "item": ChooseItem(int.Parse(p[1])); break;
                        case "end": EndTurn(); break;
                        case "step": StepFight(); break;
                        case "skip": SkipFight(); break;
                        case "next": NextRound(); break;
                    }
                }
                Journal.Clear();
                Journal.AddRange(journal);
                return true;
            }
            catch (Exception) { Reset(); return false; }
            finally { replaying = false; Notify(); }
        }

        public GameSession(GameData data, IPlayerController opponent = null)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            OpponentController = opponent ?? new TrivialAI();
        }

        public PlayerState Player(int seat) => Game?.Players[seat];
        public int Round => Game?.Round ?? 0;
        public RoundRecord LastRound => Game == null || Game.History.Count == 0 ? null : Game.History[Game.History.Count - 1];

        /// <summary>Income at the start of the next round (fixed rules), for display.</summary>
        public int NextIncome => Game == null ? 0 : Game.Rules.IncomeRange(Game.Round + 1).max;

        /// <summary>Rules for a game against the AI: random shared income (the balance has only been tuned with it).</summary>
        public static GameRules DefaultRules() => new GameRules { Income = IncomeMode.RandomShared, UseModifiers = true, UseFactionBuildings = true, UseHeroes = true, UseItems = true,
            UseEvents = true, UseBattlefields = true, UseExtraBuildings = true };   // variety mechanics (Plan Advanced rounds 5-6)

        /// <param name="yourHero">Hero name, or null / "Random" for a random one. The opponent's hero is always random.</param>
        public void StartGame(string yourFaction, string opponentFaction, ulong seed, GameRules rules = null, IPlayerController opponent = null, string yourHero = null)
        {
            Seed = seed;
            if (opponent != null) OpponentController = opponent;
            if (!replaying) Journal.Clear();
            Record($"start|{yourFaction}|{opponentFaction}|{seed}|{yourHero ?? ""}");
            Game = new Game(Data.Faction(yourFaction), Data.Faction(opponentFaction), new HumanSeat(), OpponentController,
                rules ?? DefaultRules(), new SeededRng(seed), Heroes.Named(yourHero ?? ""));
            Fight = null;
            Message = $"Round 1: you start with {Game.Players[You].Gold} gold and your Tier 1 building.";
            Game.BeginRound();
            Phase = SessionPhase.Buying;
            Notify();
        }

        /// <summary>Back to the faction choice.</summary>
        public void Reset()
        {
            Game = null;
            Fight = null;
            Journal.Clear();
            Phase = SessionPhase.Setup;
            Message = "";
            Notify();
        }

        // ---------- buy phase ----------

        public bool CanApply(TurnAction action, out string reason)
        {
            if (Phase != SessionPhase.Buying) { reason = "Not your buy phase"; return false; }
            return Game.Players[You].CanApply(action, out reason);
        }

        public bool CanApply(TurnAction action) => CanApply(action, out _);

        /// <summary>Applies one of your actions; on failure <see cref="Message"/> says why.</summary>
        public bool Apply(TurnAction action)
        {
            if (!CanApply(action, out string reason))
            {
                Message = reason;
                Notify();
                return false;
            }
            int cost = Game.Players[You].CostOf(action), corpses = Game.Players[You].CorpseCostOf(action);
            Game.BuyTurn(You).Apply(action);
            Record("act|" + Openings.Encode(action));
            Message = corpses > 0 ? $"You {Describe(action)} for {corpses} corpses." : $"You {Describe(action)} for {cost} gold.";
            Notify();
            return true;
        }

        /// <summary>Your actions so far this buy phase.</summary>
        public IReadOnlyList<TurnAction> TakenThisTurn => Phase == SessionPhase.Buying ? Game.BuyTurn(You).Taken : Array.Empty<TurnAction>();

        /// <summary>Lets an AI make your purchases (a suggestion / quick play).</summary>
        public void AutoBuy(IPlayerController helper = null)
        {
            if (Phase != SessionPhase.Buying) return;
            Record("auto");
            int before = Game.BuyTurn(You).Taken.Count;
            (helper ?? new TrivialAI()).TakeTurn(Game.BuyTurn(You));
            var added = Game.BuyTurn(You).Taken.Skip(before).ToList();
            Message = added.Count == 0 ? "Auto-buy found nothing worth buying." : "Auto-buy: " + string.Join(", ", added.Select(Describe)) + ".";
            Notify();
        }

        /// <summary>Ends your buy phase: the opponent buys, then the fight is set up (step it, or skip).</summary>
        /// <summary>Take item <paramref name="index"/> of your current item offer.</summary>
        public void ChooseItem(int index)
        {
            if (Phase != SessionPhase.Buying) return;
            var offer = Game.Players[You].PendingOffer;
            if (offer != null) Record($"item|{index}");
            if (offer != null && Game.ChooseItem(You, index)) Message = $"You take the {offer[index].Name}: {offer[index].Description}";
            Notify();
        }

        public void EndTurn()
        {
            if (Phase != SessionPhase.Buying) return;
            Record("end");
            Game.RunController(Opponent);
            Fight = Game.BeginFight();
            Phase = SessionPhase.Fighting;
            Message = "";
            if (Fight.IsOver) FinishFight();
            Notify();
        }

        // ---------- fight ----------

        /// <summary>Plays one activation. Returns false when there is nothing left to play.</summary>
        public bool StepFight()
        {
            if (Phase != SessionPhase.Fighting) return false;
            Record("step");
            Fight.Step();
            if (Fight.IsOver) FinishFight();
            Notify();
            return true;
        }

        public void SkipFight()
        {
            if (Phase != SessionPhase.Fighting) return;
            Record("skip");
            while (!Fight.IsOver) Fight.Step();
            FinishFight();
            Notify();
        }

        void FinishFight()
        {
            Game.EndRound();
            var r = Fight.Result;
            string what = r.Outcome == FightOutcome.Draw ? "Draw: both players score a point"
                : r.Outcome == FightOutcome.AWins ? "You win the fight: +1 point" : "You lose the fight: the opponent scores";
            Message = $"{what}. Score {Game.Players[You].Points}–{Game.Players[Opponent].Points}.";
            Phase = Game.IsOver ? SessionPhase.GameOver : SessionPhase.FightOver;
        }

        public void NextRound()
        {
            if (Phase != SessionPhase.FightOver) return;
            Record("next");
            Game.BeginRound();
            Fight = null;
            Phase = SessionPhase.Buying;
            Message = $"Round {Game.Round}: both players get +{Game.CurrentIncome} gold." + (Game.CurrentModifier != null ? $" {Game.CurrentModifier}." : "")
                + (Game.ActiveBattlefield != null ? $" Battlefield: {Game.ActiveBattlefield.Name} ({Game.BattlefieldRoundsLeft} round{(Game.BattlefieldRoundsLeft == 1 ? "" : "s")} left)." : "");
            Notify();
        }

        /// <summary>Events of the most recent activation (what just happened).</summary>
        public IEnumerable<FightEvent> LastStepEvents =>
            Fight == null ? Enumerable.Empty<FightEvent>() : Fight.Events.Where(e => e.Turn == Fight.Activations || e.Type == FightEventType.FightEnd && e.Turn == Fight.Activations);

        public static string Describe(TurnAction a)
        {
            switch (a.Kind)
            {
                case TurnActionKind.Build: return $"build the T{a.Tier} building";
                case TurnActionKind.BuildUpgrade: return $"build the T{a.Tier}.5 building";
                case TurnActionKind.Buy: return $"buy a {a.Unit.Name}";
                case TurnActionKind.BuildFaction: return a.Tier == 3 ? "build your faction's unique building" : $"build Pairing {(a.Tier == 1 ? "I" : "II")}";
                case TurnActionKind.Hire: return $"hire the {a.Unit.Name}";
                case TurnActionKind.BuyItem: return $"buy the {a.Item.Name}";
                case TurnActionKind.BuildExtra: return Extras.Named(a.Extra)?.Potion ?? false ? $"brew a {a.Extra}" : $"build the {a.Extra}";
                case TurnActionKind.CorpseBuy: return $"raise a {a.Unit.Name}";
                case TurnActionKind.CorpseUpgrade: return $"upgrade a {a.Unit.Name} to {a.Unit.Line.Upgrade.Name} with corpses";
                default: return $"upgrade a {a.Unit.Name} to {a.Unit.Line.Upgrade.Name}";
            }
        }

        void Notify() => Changed?.Invoke();

        /// <summary>Your seat: decisions come from the UI, not from TakeTurn.</summary>
        sealed class HumanSeat : IPlayerController
        {
            public string Name => "You";
            public void TakeTurn(TurnContext turn) { }
        }
    }
}
