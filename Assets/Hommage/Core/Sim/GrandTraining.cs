using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>
    /// Long-running "grand" training: builds a league of distinct strategies that beat each other, trains a main AI and a
    /// neural AI against the whole league, maps who beats whom, and runs balance passes against the league.
    /// </summary>
    public static class GrandTraining
    {
        public sealed class Member
        {
            public string Name, Style;
            public Func<IPlayerController> Make;
        }

        public static readonly string[] Archetypes = { "rush", "tech", "swarm", "saver", "balanced", "random" };

        /// <summary>A starting value table with a strategic bias, so trained exploiters explore different parts of the space.</summary>
        public static ValueTable Archetype(GameData data, ValueTable start, string style, SeededRng rng)
        {
            var t = start.Clone();
            foreach (var f in data.Factions)
            {
                var v = t.For(f);
                Ramp Scale(Ramp r, double m) => new Ramp(r.Start * m, r.End * m, r.From, r.To);
                foreach (var l in f.Lines)
                {
                    foreach (var u in new[] { l.Base, l.Upgrade })
                    {
                        double m = 1;
                        switch (style)
                        {
                            case "rush": m = u.Tier >= 4 ? 1.5 : u.Tier <= 2 ? 0.7 : 1; break;
                            case "tech": m = u.IsUpgrade ? 1.35 : 0.9; break;
                            case "swarm": m = u.Tier <= 2 ? 1.5 : u.Tier >= 4 ? 0.7 : 1; break;
                            case "saver": m = u.Tier >= 3 ? 1.3 : 0.9; break;
                            case "random": m = Math.Exp(0.5 * Gauss(rng)); break;
                            case "midtier": m = u.Tier >= 2 && u.Tier <= 4 ? 1.5 : u.Tier == 5 ? 0.6 : 1; break;   // Plan Advanced: a mid-tier plan
                        }
                        if (v.Units.TryGetValue(u.Name, out var r)) v.Units[u.Name] = Scale(r, m);
                    }
                    foreach (var key in new[] { FactionValues.Key(l.Tier, false), FactionValues.Key(l.Tier, true) })
                    {
                        if (!v.Buildings.TryGetValue(key, out var b)) continue;
                        bool up = key.EndsWith(".5");
                        double m = 1;
                        switch (style)
                        {
                            case "rush": m = !up && l.Tier >= 4 ? 2.0 : up ? 0.5 : 0.8; break;
                            case "tech": m = up ? 3.0 : 1; break;
                            case "swarm": m = l.Tier >= 4 ? 0.5 : 1.2; break;
                            case "random": m = Math.Exp(0.5 * Gauss(rng)); break;
                            case "midtier": m = l.Tier == 5 ? 0.5 : l.Tier >= 2 && l.Tier <= 4 ? 1.5 : 1; break;
                        }
                        v.Buildings[key] = Scale(b, m);
                    }
                }
                if (style == "saver") v.Gold = Scale(v.Gold, 1.35);
                if (style == "rush" || style == "swarm") v.Gold = Scale(v.Gold, 0.7);
                v.Explore = 0.1;
            }
            return t;
        }

        public static double Gauss(SeededRng rng)
        {
            double u1 = 1.0 - rng.Next(1 << 30) / (double)(1 << 30), u2 = rng.Next(1 << 30) / (double)(1 << 30);
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        /// <summary>
        /// <see cref="Score"/> for several candidates on the same games, every game of every candidate in parallel (29 Dec:
        /// scored one candidate per core, the cores waited for the slowest candidate). Same results as calling Score for each:
        /// the same seeds, and each candidate's points added up in the same order.
        /// </summary>
        public static double[] ScoreAll(GameData data, FactionDef faction, IList<Func<IPlayerController>> candidates, IList<Func<IPlayerController>> opponents,
            ulong seed, int gamesPerMatch, Func<Game, int, double> bonus = null)
        {
            var games = new List<(FactionDef other, Func<IPlayerController> opp, int seat, ulong seed)>();
            int k = 0;
            foreach (var other in data.Factions)
                foreach (var opp in opponents)
                    for (int seat = 0; seat < 2; seat++)
                        for (int i = 0; i < gamesPerMatch; i++)
                            games.Add((other, opp, seat, new SeededRng(seed ^ ((ulong)(++k) * 0x9E3779B97F4A7C15UL)).NextULong()));
            int n = games.Count;
            var won = new double[candidates.Count * n];
            var extra = new double[candidates.Count * n];
            Parallel.For(0, won.Length, j =>
            {
                var (other, opp, seat, gs) = games[j % n];
                var me = candidates[j / n];
                var rules = GameRules.Simulation();
                rules.RoundLimit = 120;
                var rng = new SeededRng(gs);
                var g = seat == 0 ? new Game(faction, other, me(), opp(), rules, rng) : new Game(other, faction, opp(), me(), rules, rng);
                g.Run();
                won[j] = g.Winner == seat ? 1 : g.Winner < 0 ? 0.5 : 0;
                if (bonus != null) extra[j] = bonus(g, seat);
            });
            var result = new double[candidates.Count];
            for (int c = 0; c < candidates.Count; c++)
            {
                double points = 0;
                for (int i = 0; i < n; i++)
                {
                    points += won[c * n + i];
                    if (bonus != null) points += extra[c * n + i];
                }
                result[c] = n == 0 ? 0 : points / n;
            }
            return result;
        }

        /// <summary>Win share of <paramref name="me"/> playing <paramref name="faction"/> against every opponent, every faction, both seats.</summary>
        public static double Score(GameData data, FactionDef faction, Func<IPlayerController> me, IList<Func<IPlayerController>> opponents, ulong seed, int gamesPerMatch,
            Func<Game, int, double> bonus = null)
        {
            double points = 0;
            int games = 0, k = 0;
            foreach (var other in data.Factions)
                foreach (var opp in opponents)
                    for (int seat = 0; seat < 2; seat++)
                        for (int i = 0; i < gamesPerMatch; i++)
                        {
                            var rules = GameRules.Simulation();
                            rules.RoundLimit = 120;
                            var rng = new SeededRng(new SeededRng(seed ^ ((ulong)(++k) * 0x9E3779B97F4A7C15UL)).NextULong());
                            var g = seat == 0 ? new Game(faction, other, me(), opp(), rules, rng) : new Game(other, faction, opp(), me(), rules, rng);
                            g.Run();
                            games++;
                            if (g.Winner == seat) points += 1;
                            else if (g.Winner < 0) points += 0.5;
                            if (bonus != null) points += bonus(g, seat);   // 29 Dec: a game plan's own goal (Strategies.Bonus)
                        }
            return games == 0 ? 0 : points / games;
        }

        /// <summary>Evolution strategies (antithetic, rank-normalised) on the neural AI, against the league and itself.</summary>
        public static NeuralBrain TrainNeural(GameData data, ValueTable baseValues, NeuralBrain start, List<Member> league,
            int generations, int pairs, double sigma, double alpha, int gamesPerMatch, ulong seed, Action<string> log)
        {
            var brain = start.Clone();
            var rng = new SeededRng(seed);
            for (int gen = 1; gen <= generations; gen++)
            {
                foreach (var f in data.Factions)
                {
                    var net = brain.Nets[f.Name];
                    int d = net.Size;
                    var eps = new double[pairs][];
                    for (int i = 0; i < pairs; i++) { eps[i] = new double[d]; for (int j = 0; j < d; j++) eps[i][j] = Gauss(rng); }
                    var current = brain.Clone();
                    var opponents = league.Select(m => m.Make).ToList();
                    opponents.Add(() => new NeuralAI(current, baseValues, "neural (self)"));
                    ulong genSeed = rng.NextULong();
                    var makers = new List<Func<IPlayerController>>();
                    for (int c = 0; c < 2 * pairs; c++)
                    {
                        var b = brain.Clone();
                        var w = b.Nets[f.Name].W;
                        double sign = c % 2 == 0 ? 1 : -1;
                        for (int j = 0; j < d; j++) w[j] += sign * sigma * eps[c / 2][j];
                        makers.Add(() => new NeuralAI(b, baseValues));
                    }
                    var fit = ScoreAll(data, f, makers, opponents, genSeed, gamesPerMatch);   // every game in parallel (29 Dec)
                    // Rank-normalise fitness to [-0.5, 0.5], then step along the antithetic differences.
                    var order = Enumerable.Range(0, fit.Length).OrderBy(i => fit[i]).ToArray();
                    var rank = new double[fit.Length];
                    for (int r = 0; r < order.Length; r++) rank[order[r]] = r / (double)(order.Length - 1) - 0.5;
                    for (int j = 0; j < d; j++)
                    {
                        double g = 0;
                        for (int i = 0; i < pairs; i++) g += (rank[2 * i] - rank[2 * i + 1]) * eps[i][j];
                        net.W[j] += alpha * g / (pairs * sigma);
                    }
                    if (gen % 10 == 0 || gen == 1) log?.Invoke($"   neural gen {gen} {f.Name,-6}: candidate scores {fit.Min():P0}..{fit.Max():P0} (mean {fit.Average():P0})");
                }
            }
            return brain;
        }

        /// <summary>Who beats whom: row member's win share vs column member over all 9 faction pairings and both seats.</summary>
        public static double[,] Payoff(GameData data, List<Member> members, int gamesPerPairing, ulong seed,
            Dictionary<string, Fingerprint> prints)
        {
            int n = members.Count;
            var p = new double[n, n];
            var pairsList = new List<(int, int)>();
            for (int i = 0; i < n; i++) for (int j = i; j < n; j++) pairsList.Add((i, j));
            var gathered = new System.Collections.Concurrent.ConcurrentBag<(string member, string faction, int t4, int t5, int armyAt10, double lowShare, bool won)>();
            Parallel.ForEach(pairsList, pr =>
            {
                var (i, j) = pr;
                double pts = 0;
                int games = 0, k = 0;
                foreach (var fa in data.Factions)
                    foreach (var fb in data.Factions)
                        for (int g = 0; g < gamesPerPairing; g++)
                        {
                            var rules = GameRules.Simulation();
                            rules.RoundLimit = 120;
                            var rng = new SeededRng(new SeededRng(seed ^ ((ulong)(i * 1000 + j) * 0x9E3779B97F4A7C15UL) ^ ((ulong)(++k) * 0xD1B54A32D192ED03UL)).NextULong());
                            var game = new Game(fa, fb, members[i].Make(), members[j].Make(), rules, rng).Run();
                            games++;
                            if (game.Winner == 0) pts += 1; else if (game.Winner < 0) pts += 0.5;
                            for (int side = 0; side < 2; side++)
                            {
                                var pl = game.Players[side];
                                var lines = pl.Faction.Lines;
                                var r10 = game.History.Count >= 10 ? game.History[9].Armies[side] : game.History.Last().Armies[side];
                                var all = game.History.SelectMany(h => h.Actions[side]).Where(a => a.Kind == TurnActionKind.Buy).ToList();
                                double low = all.Count == 0 ? 0 : all.Count(a => a.Tier <= 2) / (double)all.Count;
                                gathered.Add((members[side == 0 ? i : j].Name, pl.Faction.Name, pl.BuiltRound(4), pl.BuiltRound(5), r10.Count, low, game.Winner == side));
                            }
                        }
                double s = games == 0 ? 0.5 : pts / games;
                p[i, j] = s;
                p[j, i] = 1 - s;
            });
            foreach (var grp in gathered.GroupBy(x => x.member + "|" + x.faction))
            {
                var xs = grp.ToList();
                prints[grp.Key] = new Fingerprint
                {
                    Member = xs[0].member, Faction = xs[0].faction, Games = xs.Count,
                    T4Round = xs.Where(x => x.t4 > 0).Select(x => (double)x.t4).DefaultIfEmpty(0).Average(),
                    T5Round = xs.Where(x => x.t5 > 0).Select(x => (double)x.t5).DefaultIfEmpty(0).Average(),
                    ArmyAt10 = xs.Average(x => x.armyAt10),
                    LowTierShare = xs.Average(x => x.lowShare),
                    WinRate = xs.Count(x => x.won) / (double)xs.Count,
                };
            }
            return p;
        }

        /// <summary>
        /// Per-matchup payoff for the cycle check (brief 3): p[a, b][i, j] = win rate of member i playing faction a
        /// against member j playing faction b (seat-balanced).
        /// </summary>
        public static Dictionary<(string, string), double[,]> MatchupPayoff(GameData data, List<Member> members, int games, ulong seed)
        {
            int n = members.Count;
            var result = new System.Collections.Concurrent.ConcurrentDictionary<(string, string), double[,]>();
            var jobs = new List<(FactionDef a, FactionDef b)>();
            foreach (var a in data.Factions) foreach (var b in data.Factions) if (a != b) jobs.Add((a, b));
            Parallel.ForEach(jobs, job =>
            {
                var p = new double[n, n];
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        int wins = 0;
                        for (int g = 0; g < games; g++)
                        {
                            var rng = new SeededRng(seed ^ ((ulong)(job.a.Name.GetHashCode() * 31 + job.b.Name.GetHashCode()) * 0x9E3779B97F4A7C15UL) ^ ((ulong)((i * n + j) * 1000 + g) * 0xD1B54A32D192ED03UL));
                            bool aFirst = g % 2 == 0;   // alternate seats
                            var game = aFirst
                                ? new Game(job.a, job.b, members[i].Make(), members[j].Make(), GameRules.Simulation(), rng).Run()
                                : new Game(job.b, job.a, members[j].Make(), members[i].Make(), GameRules.Simulation(), rng).Run();
                            if (game.Winner == (aFirst ? 0 : 1)) wins++;
                        }
                        p[i, j] = wins / (double)games;
                    }
                result[(job.a.Name, job.b.Name)] = p;
            });
            return new Dictionary<(string, string), double[,]>(result);
        }

        public sealed class Fingerprint
        {
            public string Member, Faction;
            public int Games;
            public double T4Round, T5Round, ArmyAt10, LowTierShare, WinRate;
            public string Style => T4Round > 0 && T4Round <= 4 ? "rush" : LowTierShare >= 0.55 ? "swarm" : T5Round >= 10 || T5Round == 0 ? "slow tech" : "mid";
        }

        public static void WritePayoff(string dir, string label, List<Member> members, double[,] p, Dictionary<string, Fingerprint> prints, Action<string> say)
        {
            int n = members.Count;
            var csv = new StringBuilder("row \\ column," + string.Join(",", members.Select(m => m.Name)) + "\n");
            for (int i = 0; i < n; i++)
                csv.Append(members[i].Name + "," + string.Join(",", Enumerable.Range(0, n).Select(j => p[i, j].ToString("0.000", CultureInfo.InvariantCulture)))).Append('\n');
            File.WriteAllText(Path.Combine(dir, label + "-payoff.csv"), csv.ToString());
            var fp = new StringBuilder("member,faction,games,win_rate,style,t4_round,t5_round,army_at_round10,low_tier_buy_share\n");
            foreach (var f in prints.Values.OrderBy(x => x.Faction).ThenByDescending(x => x.WinRate))
                fp.Append(string.Join(",", f.Member, f.Faction, f.Games, f.WinRate.ToString("0.000", CultureInfo.InvariantCulture), f.Style,
                    f.T4Round.ToString("0.0", CultureInfo.InvariantCulture), f.T5Round.ToString("0.0", CultureInfo.InvariantCulture),
                    f.ArmyAt10.ToString("0.0", CultureInfo.InvariantCulture), f.LowTierShare.ToString("0.00", CultureInfo.InvariantCulture))).Append('\n');
            File.WriteAllText(Path.Combine(dir, label + "-fingerprints.csv"), fp.ToString());

            say($"\n### {label}: who beats whom (average win share vs the league; beats = over 60%, loses to = under 40%)");
            var avg = Enumerable.Range(0, n).Select(i => Enumerable.Range(0, n).Where(j => j != i).Average(j => p[i, j])).ToArray();
            foreach (int i in Enumerable.Range(0, n).OrderByDescending(i => avg[i]))
            {
                var beats = Enumerable.Range(0, n).Where(j => j != i && p[i, j] > 0.6).Select(j => members[j].Name);
                var loses = Enumerable.Range(0, n).Where(j => j != i && p[i, j] < 0.4).Select(j => members[j].Name);
                say($"- {members[i].Name} ({members[i].Style}): {avg[i]:P0} · beats [{string.Join(", ", beats)}] · loses to [{string.Join(", ", loses)}]");
            }
            int cycles = 0;
            for (int a = 0; a < n; a++) for (int b = 0; b < n; b++) for (int c = 0; c < n; c++)
                if (a < b && a < c && b != c && p[a, b] > 0.55 && p[b, c] > 0.55 && p[c, a] > 0.55) cycles++;
            say($"non-transitive triangles (A>B>C>A, each over 55%): {cycles}");
            say($"\n### {label}: play styles per faction (style from build timing; win rate vs the league)");
            foreach (var g in prints.Values.GroupBy(x => x.Faction))
                say($"- {g.Key}: " + string.Join("; ", g.GroupBy(x => x.Style).Select(s => $"{s.Key} x{s.Count()} avg win {s.Average(x => x.WinRate):P0} (best {s.Max(x => x.WinRate):P0})")));
        }
    }
}
