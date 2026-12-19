using System;
using Hommage.Core.Combat;

namespace Hommage.Core.Economy
{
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
        public int StartingGold { get; set; } = 10;
        public int PointsToWin { get; set; } = 10;
        public IncomeMode Income { get; set; } = IncomeMode.Fixed;
        /// <summary>
        /// RandomShared income range as multiples of the round number. 18 Dec 2026: 2.5 -> 2.0 (too much late gold),
        /// then 1.9 (income search: worst matchup 53% across seeds, vs 72% at 2.0).
        /// </summary>
        public const double DefaultRandomIncomeMin = 1.5, DefaultRandomIncomeMax = 1.9;
        public double RandomIncomeMin { get; set; } = DefaultRandomIncomeMin;
        public double RandomIncomeMax { get; set; } = DefaultRandomIncomeMax;
        public int Tier1StartingPool { get; set; } = 2;
        public int NewBuildingPool { get; set; } = 1;
        /// <summary>Safety net: a game still going after this many rounds ends as a draw.</summary>
        public int RoundLimit { get; set; } = 300;
        public int FightActivationCap { get; set; } = Fight.DefaultActivationCap;
        /// <summary>Keep every Fight (with its event log) in the history. Off for big batch runs.</summary>
        public bool KeepFights { get; set; } = true;
        /// <summary>M6: a random round modifier at the start of every buy phase (economy modifiers; pairing not yet).</summary>
        public bool UseModifiers { get; set; }
        /// <summary>M6 pairing: T1 units fight in pairs from a random round 11-15, T2 from 16-20 (same for both players; takes that round's modifier slot).</summary>
        public bool UsePairing { get; set; }
        /// <summary>When true, simulations (Simulation() and batch runs) include modifiers and pairing: the full game.</summary>
        public static bool SimulateFullGame;

        public static GameRules Simulation() => new GameRules { Income = IncomeMode.RandomShared, KeepFights = false, UseModifiers = SimulateFullGame, UsePairing = SimulateFullGame };

        /// <summary>Lowest and highest income possible in a round (round 1 gives nothing).</summary>
        public (int min, int max) IncomeRange(int round)
        {
            if (round <= 1) return (0, 0);
            if (Income == IncomeMode.Fixed) return (2 * round, 2 * round);
            int min = (int)Math.Ceiling(RandomIncomeMin * round), max = (int)Math.Floor(RandomIncomeMax * round);
            if (min <= max) return (min, max);
            // A narrow range can contain no whole number (e.g. exactly 1.7 x round 3 = 5.1): pay the rounded midpoint.
            int mid = (int)Math.Round((RandomIncomeMin + RandomIncomeMax) / 2 * round, MidpointRounding.AwayFromZero);
            return (mid, mid);
        }
    }
}
