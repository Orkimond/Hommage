using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
        /// <summary>
        /// Games played at once (29 Dec): 1 = one after another (the default, e.g. in the editor); the simulator uses every
        /// core. The results are the same either way: each game has its own seed and is counted in order.
        /// </summary>
        public int Threads { get; set; } = 1;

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
            int per = config.GamesPerPairing, total = config.Pairings.Count * per, done = 0;
            Game Play(int j)
            {
                int p = j / per, i = j % per;
                var (fa, fb) = config.Pairings[p];
                var game = new Game(fa, fb, config.ControllerA(), config.ControllerB(), config.MakeRules(), new SeededRng(config.GameSeed(p, i)));
                game.Run();
                return game;
            }
            bool Count(Game game)   // in order; false to stop
            {
                stats.Add(game);
                done++;
                if (progress != null && (done % 10 == 0 || done == total) && !progress(done, total)) { stats.Cancelled = true; return false; }
                return true;
            }
            int threads = Game.WitchHutRound > 0 ? 1 : Math.Max(1, config.Threads);   // the Witch Hut's counters are shared
            if (threads == 1)
            {
                for (int j = 0; j < total; j++) if (!Count(Play(j))) return stats;
                return stats;
            }
            // Every core (29 Dec): games are handed out one at a time in order, and each is counted as soon as all the games
            // before it are, so the stats are added in the same order as above and only a few finished games wait.
            _ = Mercenaries.All;   // built once, before the games share it
            var finished = new Dictionary<int, Game>();
            int next = 0;
            bool stop = false;
            var gate = new object();
            System.Threading.Tasks.Parallel.ForEach(
                System.Collections.Concurrent.Partitioner.Create(Enumerable.Range(0, total), System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering),
                new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = threads },
                (j, loop) =>
                {
                    if (Volatile.Read(ref stop)) { loop.Stop(); return; }
                    var game = Play(j);
                    lock (gate)
                    {
                        finished[j] = game;
                        while (!stop && finished.TryGetValue(next, out var ready))
                        {
                            finished.Remove(next);
                            next++;
                            if (!Count(ready)) { stop = true; loop.Stop(); }
                        }
                    }
                });
            return stats;
        }
    }
}
