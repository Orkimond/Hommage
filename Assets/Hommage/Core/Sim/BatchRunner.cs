using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>What to simulate.</summary>
    public sealed class BatchConfig
    {
        /// <summary>Ordered (seat A, seat B) pairings. Empty = every faction against every faction, both seats.</summary>
        public List<(FactionDef a, FactionDef b)> Pairings { get; } = new List<(FactionDef, FactionDef)>();
        public int GamesPerPairing { get; set; } = 200;
        public ulong Seed { get; set; } = 1;
        public IncomeMode Income { get; set; } = IncomeMode.RandomShared;
        public double IncomeMin { get; set; } = GameRules.DefaultRandomIncomeMin;
        public double IncomeMax { get; set; } = GameRules.DefaultRandomIncomeMax;
        public int RoundLimit { get; set; } = 300;
        public bool UseModifiers { get; set; }
        public Func<IPlayerController> ControllerA { get; set; } = () => new TrivialAI();
        public Func<IPlayerController> ControllerB { get; set; } = () => new TrivialAI();

        /// <summary>Tuning one faction (Mages, 24 Dec): batch runs play only the pairings that include it.</summary>
        public static string OnlyFaction;

        public BatchConfig UseAllPairings(GameData data)
        {
            Pairings.Clear();
            foreach (var a in data.Factions)
                foreach (var b in data.Factions)
                    if (OnlyFaction == null || a.Name == OnlyFaction || b.Name == OnlyFaction
                        || (OnlyFaction.Contains("+") && a != b && OnlyFaction.Split('+').Contains(a.Name) && OnlyFaction.Split('+').Contains(b.Name)))
                        Pairings.Add((a, b));
            return this;
        }

        internal GameRules MakeRules() => new GameRules
        {
            Income = Income,
            RandomIncomeMin = IncomeMin,
            RandomIncomeMax = IncomeMax,
            RoundLimit = RoundLimit,
            UseModifiers = UseModifiers || GameRules.SimulateFullGame,
            UseFactionBuildings = UseModifiers || GameRules.SimulateFullGame,
            UseHeroes = UseModifiers || GameRules.SimulateFullGame,
            UseItems = UseModifiers || GameRules.SimulateFullGame,
            UseEvents = GameRules.SimulateVariety,
            UseBattlefields = GameRules.SimulateVariety,
            UseExtraBuildings = GameRules.SimulateVariety,
            UseEconomyBuildings = GameRules.SimulateEconomyBuildings,
            KeepFights = true, // stats read every fight's events; each game is dropped after it is counted
        };

        /// <summary>Per-game seed: distinct, reproducible, independent of how many games run before it.</summary>
        internal ulong GameSeed(int pairingIndex, int gameIndex) =>
            new SeededRng(Seed ^ ((ulong)(pairingIndex + 1) * 0x9E3779B97F4A7C15UL) ^ ((ulong)(gameIndex + 1) * 0xD1B54A32D192ED03UL)).NextULong();
    }

    /// <summary>Runs many games and accumulates <see cref="BatchStats"/>.</summary>
    public static class BatchRunner
    {
        /// <param name="progress">Called with (games done, games total); return false to cancel.</param>
        public static BatchStats Run(GameData data, BatchConfig config, Func<int, int, bool> progress = null)
        {
            if (config.Pairings.Count == 0) config.UseAllPairings(data);
            var stats = new BatchStats(data, config);
            int total = config.Pairings.Count * config.GamesPerPairing, done = 0;
            for (int p = 0; p < config.Pairings.Count; p++)
            {
                var (fa, fb) = config.Pairings[p];
                for (int i = 0; i < config.GamesPerPairing; i++)
                {
                    var game = new Game(fa, fb, config.ControllerA(), config.ControllerB(), config.MakeRules(),
                        new SeededRng(config.GameSeed(p, i)));
                    game.Run();
                    stats.Add(game);
                    done++;
                    if (progress != null && (done % 10 == 0 || done == total) && !progress(done, total))
                    {
                        stats.Cancelled = true;
                        return stats;
                    }
                }
            }
            return stats;
        }
    }
}
