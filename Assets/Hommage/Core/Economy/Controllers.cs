using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Sim;

namespace Hommage.Core.Economy
{
    /// <summary>Decides a player's buy phase: an AI, a test script, or (M5) the Unity UI for a human.</summary>
    public interface IPlayerController
    {
        string Name { get; }
        void TakeTurn(TurnContext turn);
    }

    /// <summary>A controller that chooses its items (others take one at random).</summary>
    public interface IItemChooser
    {
        /// <returns>Index of the item taken from <paramref name="offer"/>.</returns>
        int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, Sim.SeededRng rng);
    }

    /// <summary>Probabilistic item choice (user rule, 21 Dec): the preferred item at most 3:1 (75% / 25%).</summary>
    public static class ItemChoice
    {
        public const double MaxOdds = 0.75;

        /// <summary>Chance of taking the first of two items: logistic in the preference difference, clamped to 25%-75%.</summary>
        public static double ChanceFirst(double prefA, double prefB) =>
            Math.Max(1 - MaxOdds, Math.Min(MaxOdds, 1 / (1 + Math.Exp(-(prefA - prefB)))));

        public static int Pick(IReadOnlyList<double> prefs, Sim.SeededRng rng)
        {
            if (prefs.Count < 2) return 0;
            double roll = rng.Next(1 << 30) / (double)(1 << 30);
            return roll < ChanceFirst(prefs[0], prefs[1]) ? 0 : 1;
        }
    }

    /// <summary>What a controller can see and do during its buy phase.</summary>
    public sealed class TurnContext
    {
        public const int MaxActionsPerTurn = 1000;

        readonly Game game;
        readonly List<TurnAction> taken = new List<TurnAction>();

        internal TurnContext(Game game, int playerIndex)
        {
            this.game = game;
            PlayerIndex = playerIndex;
        }

        /// <summary>An ally's buy phase (campaign, Inferno maps): its own player, on its seat.</summary>
        internal TurnContext(Game game, PlayerState ally)
        {
            this.game = game;
            this.ally = ally;
            PlayerIndex = ally.Index;
        }

        readonly PlayerState ally;
        public int PlayerIndex { get; }
        public int Round => game.Round;
        public GameRules Rules => game.Rules;
        public PlayerState Player => ally ?? game.Players[PlayerIndex];
        public PlayerState Opponent => game.Players[1 - PlayerIndex];
        public SeededRng Rng => game.Rng;
        /// <summary>The game (for look-ahead copies; see <see cref="Economy.Game.ForLookahead"/>).</summary>
        public Game Game => game;
        public IReadOnlyList<TurnAction> Taken => taken;
        /// <summary>The army the opponent fought with last round (what you have seen; empty in round 1).</summary>
        public IReadOnlyList<Data.UnitDef> OpponentLastArmy =>
            game.History.Count == 0 ? (IReadOnlyList<Data.UnitDef>)Array.Empty<Data.UnitDef>() : game.History[game.History.Count - 1].Armies[1 - PlayerIndex];

        public List<TurnAction> LegalActions() => Player.LegalActions().ToList();

        public bool CanApply(TurnAction a) => Player.CanApply(a, out _);

        /// <summary>Applies the action; throws if it is illegal.</summary>
        public void Apply(TurnAction a)
        {
            if (taken.Count >= MaxActionsPerTurn) throw new InvalidOperationException("Too many actions in one turn");
            Player.Apply(a, Round);
            taken.Add(a);
            Player.Rules?.Map?.AfterApply?.Invoke(Player, a);   // a campaign map (Orcs 1: the shared Guild row)
        }

        /// <summary>The shop's Undo (user, 30 Dec): forget the actions after the first <paramref name="count"/> (the player's
        /// state is put back separately).</summary>
        internal void UndoTo(int count)
        {
            if (count >= 0 && count < taken.Count) taken.RemoveRange(count, taken.Count - count);
        }

        /// <summary>Applies the action if legal; returns whether it did.</summary>
        public bool TryApply(TurnAction a)
        {
            if (!CanApply(a)) return false;
            Apply(a);
            return true;
        }
    }

    /// <summary>Buys nothing.</summary>
    public sealed class PassController : IPlayerController
    {
        public string Name => "Pass";
        public void TakeTurn(TurnContext turn) { }
    }

    /// <summary>Takes random legal actions, stopping at random. For soak tests, not for balance.</summary>
    public sealed class RandomController : IPlayerController
    {
        public string Name => "Random";

        public void TakeTurn(TurnContext turn)
        {
            while (true)
            {
                var legal = turn.LegalActions();
                if (legal.Count == 0 || turn.Rng.Next(6) == 0) return;
                turn.Apply(legal[turn.Rng.Next(legal.Count)]);
            }
        }
    }

    /// <summary>Runs a delegate each turn (handy for tests and quick experiments).</summary>
    public sealed class ScriptedController : IPlayerController
    {
        readonly Action<TurnContext> script;
        public string Name { get; }

        public ScriptedController(Action<TurnContext> script, string name = "Scripted")
        {
            this.script = script;
            Name = name;
        }

        public void TakeTurn(TurnContext turn) => script(turn);
    }
}
