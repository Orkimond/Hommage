using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>
    /// Improves the value AI's numbers automatically (round 5, I2). Per generation and faction: make several mutated copies
    /// of that faction's values, play each against every faction (both seats) with two kinds of opponent — the current value
    /// AI and the Trivial AI — and keep the best copy if it scores higher than the current values on the same games.
    /// </summary>
    static class ValueAITables
    {
        public static readonly string[] Features = FactionValues.Features;
    }

    public static class ValueTuner
    {
        public sealed class Settings
        {
            public int Generations = 10;
            /// <summary>Mutated copies tried per faction per generation (run in parallel).</summary>
            public int Candidates = 24;
            /// <summary>Games per (opponent faction, opponent AI, seat).</summary>
            public int GamesPerMatch = 20;
            /// <summary>Size of value mutations (log-normal).</summary>
            public double Sigma = 0.25;
            public ulong Seed = 1;
            /// <summary>Opponents to train against (e.g. a league). Null = the current value AI and the Trivial AI.</summary>
            public List<(string name, Func<IPlayerController> make)> Opponents;
            /// <summary>Train only these factions (null = all), e.g. an Elves-focused run.</summary>
            public string[] OnlyFactions;
            /// <summary>1 Jan (faster retrains): each faction-generation plays only this many of the Opponents, drawn at random from
            /// its seed, so the parent and every candidate meet the same ones (0 = all of them).</summary>
            public int OpponentSample;
            /// <summary>Opponent faction played <see cref="FocusGames"/> times as often (e.g. extra games against Elves).</summary>
            public string FocusOpponent;
            public int FocusGames = 3;
        }

        public static ValueTable Tune(GameData data, ValueTable start, Settings s, Action<string> log = null)
        {
            var current = start.Clone();
            var rng = new SeededRng(s.Seed);
            for (int gen = 1; gen <= s.Generations; gen++)
            {
                foreach (var f in data.Factions)
                {
                    if (s.OnlyFactions != null && !s.OnlyFactions.Contains(f.Name)) continue;
                    ulong seed = rng.NextULong();
                    var parent = current.For(f);
                    var candidates = new FactionValues[s.Candidates];
                    for (int i = 0; i < candidates.Length; i++) candidates[i] = Mutate(parent, new SeededRng(rng.NextULong()), s.Sigma);
                    // 29 Dec: the parent and every candidate on the same games, all of them in parallel (the parent was scored on
                    // one core first, then each candidate on one core): the same numbers as Score, much sooner.
                    var all = ScoreAll(data, current, f, new[] { parent }.Concat(candidates).ToList(), seed, s);
                    double parentScore = all[0];
                    var scores = all.Skip(1).ToArray();

                    int best = 0;
                    for (int i = 1; i < scores.Length; i++) if (scores[i] > scores[best]) best = i;
                    bool accept = scores.Length > 0 && scores[best] > parentScore;
                    if (accept) current.Factions[f.Name] = candidates[best];
                    log?.Invoke($"gen {gen} {f.Name,-6}: current {parentScore:P1}, best candidate {(scores.Length > 0 ? scores[best] : 0):P1} -> {(accept ? "accepted" : "kept current")}");
                }
            }
            return current;
        }

        /// <summary><see cref="Score"/> for several candidates, every game of every candidate in parallel (each game gets its
        /// own value AI: one keeps a game's strategy between turns). The same seeds and the same order of adding up.</summary>
        public static double[] ScoreAll(GameData data, ValueTable table, FactionDef faction, IList<FactionValues> candidates, ulong seed, Settings s)
        {
            var tables = candidates.Select(c => { var t = table.Clone(); t.Factions[faction.Name] = c; return t; }).ToList();
            var opponents = Sampled(s, seed) ?? new Func<IPlayerController>[] { () => new ValueAI(table), () => new TrivialAI() };
            var games = new List<(FactionDef other, Func<IPlayerController> opp, int seat, ulong seed)>();
            int k = 0;
            foreach (var other in data.Factions)
                foreach (var opp in opponents)
                    for (int seat = 0; seat < 2; seat++)
                        for (int i = 0; i < s.GamesPerMatch * (other.Name == s.FocusOpponent ? s.FocusGames : 1); i++)
                            games.Add((other, opp, seat, new SeededRng(seed ^ ((ulong)(++k) * 0x9E3779B97F4A7C15UL)).NextULong()));
            int n = games.Count;
            var won = new double[candidates.Count * n];
            Parallel.For(0, won.Length, j =>
            {
                var (other, opp, seat, gs) = games[j % n];
                var me = new ValueAI(tables[j / n], "candidate");
                var rules = GameRules.Simulation();
                rules.RoundLimit = 120;
                var g = seat == 0
                    ? new Game(faction, other, me, opp(), rules, new SeededRng(gs))
                    : new Game(other, faction, opp(), me, rules, new SeededRng(gs));
                g.Run();
                won[j] = g.Winner == seat ? 1 : g.Winner < 0 ? 0.5 : 0;
            });
            var result = new double[candidates.Count];
            for (int c = 0; c < candidates.Count; c++)
            {
                double points = 0;
                for (int i = 0; i < n; i++) points += won[c * n + i];
                result[c] = n == 0 ? 0 : points / n;
            }
            return result;
        }

        /// <summary>The opponents for one faction-generation: all of Settings.Opponents, or OpponentSample of them drawn from the seed
        /// (null without Opponents).</summary>
        static Func<IPlayerController>[] Sampled(Settings s, ulong seed)
        {
            if (s.Opponents == null) return null;
            var all = s.Opponents.Select(o => o.make).ToList();
            if (s.OpponentSample <= 0 || s.OpponentSample >= all.Count) return all.ToArray();
            var rng = new SeededRng(seed ^ 0x2545F4914F6CDD1DUL);
            for (int i = 0; i < s.OpponentSample; i++)   // partial Fisher-Yates: the first OpponentSample places
            {
                int j = i + rng.Next(all.Count - i);
                (all[i], all[j]) = (all[j], all[i]);
            }
            return all.Take(s.OpponentSample).ToArray();
        }

        /// <summary>Win share of <paramref name="candidate"/> (playing <paramref name="faction"/>) over a fixed set of games.</summary>
        public static double Score(GameData data, ValueTable table, FactionDef faction, FactionValues candidate, ulong seed, Settings s)
        {
            var mine = table.Clone();
            mine.Factions[faction.Name] = candidate;
            var me = new ValueAI(mine, "candidate");
            var opponents = Sampled(s, seed) ?? new Func<IPlayerController>[] { () => new ValueAI(table), () => new TrivialAI() };
            double points = 0;
            int games = 0;
            int k = 0;
            foreach (var other in data.Factions)
                foreach (var opp in opponents)
                    for (int seat = 0; seat < 2; seat++)
                        for (int i = 0; i < s.GamesPerMatch * (other.Name == s.FocusOpponent ? s.FocusGames : 1); i++)
                        {
                            var gameSeed = new SeededRng(seed ^ ((ulong)(++k) * 0x9E3779B97F4A7C15UL)).NextULong();
                            var rules = GameRules.Simulation();
                            rules.RoundLimit = 120;
                            var g = seat == 0
                                ? new Game(faction, other, me, opp(), rules, new SeededRng(gameSeed))
                                : new Game(other, faction, opp(), me, rules, new SeededRng(gameSeed));
                            g.Run();
                            games++;
                            if (g.Winner == seat) points += 1;
                            else if (g.Winner < 0) points += 0.5;
                        }
            return games == 0 ? 0 : points / games;
        }

        static FactionValues Mutate(FactionValues parent, SeededRng rng, double sigma)
        {
            var c = parent.Clone();
            double Gauss()
            {
                double u1 = 1.0 - rng.Next(1 << 30) / (double)(1 << 30), u2 = rng.Next(1 << 30) / (double)(1 << 30);
                return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }
            Ramp Jiggle(Ramp r)
            {
                if (rng.Next(100) < 35)
                {
                    r.Start = Math.Max(0, r.Start * Math.Exp(sigma * Gauss()) + (rng.Next(100) < 10 ? 0.2 * Gauss() : 0));
                    r.End = Math.Max(0, r.End * Math.Exp(sigma * Gauss()) + (rng.Next(100) < 10 ? 0.2 * Gauss() : 0));
                }
                if (rng.Next(100) < 10)
                {
                    r.From = Math.Max(1, Math.Min(30, r.From + rng.Range(-2, 2)));
                    r.To = Math.Max(r.From, Math.Min(30, r.To + rng.Range(-2, 2)));
                }
                r.Start = Math.Round(r.Start, 3);
                r.End = Math.Round(r.End, 3);
                return r;
            }
            c.Gold = Jiggle(c.Gold);
            if (rng.Next(100) < 25) c.Explore = Math.Round(Math.Max(0, Math.Min(0.6, c.Explore * Math.Exp(0.4 * Gauss()) + (rng.Next(100) < 10 ? 0.05 * Gauss() : 0))), 3);
            foreach (var unit in c.Units.Keys.ToList())
                if (rng.Next(100) < 8)
                {
                    if (!c.Counters.TryGetValue(unit, out var w)) c.Counters[unit] = w = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    string f = ValueAITables.Features[rng.Next(ValueAITables.Features.Length)];
                    w[f] = Math.Round(Math.Max(-0.9, Math.Min(2.0, (w.TryGetValue(f, out var old) ? old : 0) + 0.2 * Gauss())), 3);
                }
            // Item preferences (chosen at most 3:1 between the two offered).
            foreach (var item in Hommage.Core.Economy.Items.All)
                if (item.ExcludedFaction != c.Faction && rng.Next(100) < 20)
                    c.ItemPrefs[item.Name] = Math.Round(Math.Max(-3, Math.Min(3, c.ItemPref(item.Name) + 0.35 * Gauss())), 3);
            // Context (heroes and items): nudge existing multipliers; occasionally add one for an enemy hero/item.
            foreach (var ctx in c.Context.Values)
                foreach (var key in ctx.Keys.ToList())
                    if (rng.Next(100) < 15) ctx[key] = Math.Round(Math.Max(FactionValues.MinMultiplier, Math.Min(FactionValues.MaxMultiplier, ctx[key] * Math.Exp(0.15 * Gauss()))), 3);
            if (rng.Next(100) < 20)
            {
                var enemyKeys = Hommage.Core.Economy.Heroes.All.Select(h => "enemyhero:" + h.Name)
                    .Concat(Hommage.Core.Economy.Items.All.Select(i => "enemyitem:" + i.Name)).ToList();
                string ck = enemyKeys[rng.Next(enemyKeys.Count)];
                var units = c.Units.Keys.ToList();
                string uk = units[rng.Next(units.Count)];
                if (!c.Context.TryGetValue(ck, out var d)) c.Context[ck] = d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                d[uk] = Math.Round(Math.Max(FactionValues.MinMultiplier, Math.Min(FactionValues.MaxMultiplier, (d.TryGetValue(uk, out var o) ? o : 1) * Math.Exp(0.2 * Gauss()))), 3);
            }
            foreach (var key in c.Units.Keys.ToList()) c.Units[key] = Jiggle(c.Units[key]);
            foreach (var key in c.Buildings.Keys.ToList()) c.Buildings[key] = Jiggle(c.Buildings[key]);
            return c;
        }
    }
}
