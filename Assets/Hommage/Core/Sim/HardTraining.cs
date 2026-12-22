using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>
    /// Hard AI training (22 Dec): the neural AI practises every distinct opening of its hero, then an opening book keeps,
    /// for each hero-vs-hero matchup, the top 3 distinct first turns by win rate. Also the difficulty ladder
    /// (Trivial / Easy / Medium / Hard head to head).
    /// </summary>
    public static class HardTraining
    {
        /// <summary>Hero name -> every distinct opening for that hero.</summary>
        public static Dictionary<string, List<List<string>>> AllOpenings(GameData data)
        {
            var result = new Dictionary<string, List<List<string>>>();
            foreach (var f in data.Factions)
                foreach (var h in Heroes.For(f.Name))
                    result[h.Name] = Openings.Enumerate(f, h, data.Factions.First(x => x != f));
            return result;
        }

        /// <summary>A brain whose nets match the current factions (missing or reshaped nets start at zero).</summary>
        public static NeuralBrain Fit(NeuralBrain loaded, GameData data)
        {
            var zero = NeuralBrain.Zero(data);
            if (loaded == null) return zero;
            foreach (var f in data.Factions)
                if (loaded.Nets.TryGetValue(f.Name, out var net) && net.Inputs == NeuralBrain.InputCount && net.Outputs == NeuralBrain.OutputKeys(f).Count)
                    zero.Nets[f.Name] = net.Clone();
            return zero;
        }

        /// <summary>
        /// Evolution strategies (as <see cref="GrandTraining.TrainNeural"/>), but every game starts from a random opening
        /// of the hero, and each generation plays a random handful of bank AIs plus itself.
        /// </summary>
        public static NeuralBrain Train(GameData data, ValueTable baseValues, NeuralBrain start, List<GrandTraining.Member> bank,
            Dictionary<string, List<List<string>>> practice, int generations, int pairs, double sigma, double alpha,
            int opponentsPerGen, int gamesPerMatch, ulong seed, Action<string> log,
            IList<Func<IPlayerController>> always = null, OpeningBook book = null, string[] onlyFactions = null)
        {
            var brain = start.Clone();
            var rng = new SeededRng(seed);
            for (int gen = 1; gen <= generations; gen++)
            {
                foreach (var f in data.Factions)
                {
                    if (onlyFactions != null && !onlyFactions.Contains(f.Name)) continue;
                    var net = brain.Nets[f.Name];
                    int d = net.Size;
                    var eps = new double[pairs][];
                    for (int i = 0; i < pairs; i++) { eps[i] = new double[d]; for (int j = 0; j < d; j++) eps[i][j] = GrandTraining.Gauss(rng); }
                    var current = brain.Clone();
                    var pool = bank.ToList();
                    var opponents = new List<Func<IPlayerController>>();
                    for (int k = 0; k < opponentsPerGen && pool.Count > 0; k++) { int r = rng.Next(pool.Count); opponents.Add(pool[r].Make); pool.RemoveAt(r); }
                    if (always != null) opponents.AddRange(always);
                    opponents.Add(() => new NeuralAI(current, baseValues, "hard (self)") { Practice = practice, Book = book });
                    ulong genSeed = rng.NextULong();
                    var fit = new double[2 * pairs];
                    Parallel.For(0, 2 * pairs, c =>
                    {
                        var b = brain.Clone();
                        var w = b.Nets[f.Name].W;
                        double sign = c % 2 == 0 ? 1 : -1;
                        for (int j = 0; j < d; j++) w[j] += sign * sigma * eps[c / 2][j];
                        fit[c] = GrandTraining.Score(data, f, () => new NeuralAI(b, baseValues) { Practice = practice, Book = book }, opponents, genSeed, gamesPerMatch);
                    });
                    var order = Enumerable.Range(0, fit.Length).OrderBy(i => fit[i]).ToArray();
                    var rank = new double[fit.Length];
                    for (int r = 0; r < order.Length; r++) rank[order[r]] = r / (double)(order.Length - 1) - 0.5;
                    for (int j = 0; j < d; j++)
                    {
                        double g = 0;
                        for (int i = 0; i < pairs; i++) g += (rank[2 * i] - rank[2 * i + 1]) * eps[i][j];
                        net.W[j] += alpha * g / (pairs * sigma);
                    }
                    if (gen % 5 == 0 || gen == 1) log?.Invoke($"   gen {gen} {f.Name,-6}: candidates {fit.Min():P0}..{fit.Max():P0} (mean {fit.Average():P0})");
                }
            }
            return brain;
        }

        /// <summary>
        /// For every hero-vs-hero matchup, each opening of the first hero is played against the neural AI (no book) with the
        /// second hero; openings are screened with <paramref name="screenGames"/> games, the best <paramref name="finalists"/>
        /// get <paramref name="finalGames"/> more, and the top 3 by win rate go into the book.
        /// </summary>
        public static OpeningBook BuildBook(GameData data, NeuralBrain brain, ValueTable baseValues,
            Dictionary<string, List<List<string>>> openings, int screenGames, int finalGames, int finalists, ulong seed, Action<string> log)
        {
            var heroes = data.Factions.SelectMany(f => Heroes.For(f.Name).Select(h => (f, h))).ToList();
            var book = new OpeningBook();
            var matchups = (from a in heroes from b in heroes select (a, b)).ToList();
            int done = 0;
            foreach (var (a, b) in matchups)
            {
                var list = openings[a.h.Name];
                var wins = new double[list.Count];
                var games = new int[list.Count];
                void Play(IEnumerable<int> which, int n, ulong salt)
                {
                    var jobs = which.SelectMany(o => Enumerable.Range(0, n).Select(g => (o, g))).ToList();
                    var res = new ConcurrentBag<(int o, double pts)>();
                    Parallel.ForEach(jobs, job =>
                    {
                        var rules = GameRules.Simulation();
                        rules.RoundLimit = 120;
                        var rng = new SeededRng(new SeededRng(seed ^ salt ^ ((ulong)(job.o * 7919 + job.g + 1) * 0x9E3779B97F4A7C15UL)).NextULong());
                        var me = new NeuralAI(brain, baseValues) { Forced = list[job.o] };
                        var them = new NeuralAI(brain, baseValues);
                        bool first = job.g % 2 == 0;
                        var game = first ? new Game(a.f, b.f, me, them, rules, rng, a.h, b.h) : new Game(b.f, a.f, them, me, rules, rng, b.h, a.h);
                        game.Run();
                        int seat = first ? 0 : 1;
                        res.Add((job.o, game.Winner == seat ? 1 : game.Winner < 0 ? 0.5 : 0));
                    });
                    foreach (var (o, pts) in res) { wins[o] += pts; games[o]++; }
                }
                ulong mSalt = (ulong)(heroes.IndexOf(a) * 64 + heroes.IndexOf(b) + 1) * 0xD1B54A32D192ED03UL;
                Play(Enumerable.Range(0, list.Count), screenGames, mSalt);
                var best = Enumerable.Range(0, list.Count).OrderByDescending(o => wins[o] / Math.Max(1, games[o])).Take(finalists).ToList();
                Play(best, finalGames, mSalt ^ 0xABCDEFUL);
                var top = best.OrderByDescending(o => wins[o] / Math.Max(1, games[o])).Take(3).ToList();
                string key = OpeningBook.Key(a.h.Name, b.h.Name);
                book.Entries[key] = top.Select(o => list[o]).ToList();
                book.Rates[key] = top.Select(o => wins[o] / Math.Max(1, games[o])).ToList();
                done++;
                if (done % 12 == 0) log?.Invoke($"   {done}/{matchups.Count} matchups ({a.h.Name}: best {book.Rates[key][0]:P0} with {Openings.Describe(book.Entries[key][0])})");
            }
            return book;
        }

        /// <summary>One opening of one hero matchup, played out by the network on both sides (the opponent uses the book).</summary>
        public sealed class StrategyStats
        {
            public string Hero, Opponent;
            public List<string> Opening;
            public int Games;
            public double Points;
            /// <summary>Unit -> games in which it was bought at least once; and copies owned at the end.</summary>
            public Dictionary<string, int> BoughtIn = new Dictionary<string, int>();
            public Dictionary<string, int> FinalCopies = new Dictionary<string, int>();
            public int T5Games;
            public double T5RoundSum;
            public double RoundsSum;
            public double WinRate => Games == 0 ? 0 : Points / Games;
        }

        /// <summary>Every hero-vs-hero matchup: each of the first hero's book openings, <paramref name="games"/> games each.</summary>
        public static List<StrategyStats> HeroReport(GameData data, NeuralBrain brain, ValueTable baseValues, OpeningBook book, int games, ulong seed)
        {
            var heroes = data.Factions.SelectMany(f => Heroes.For(f.Name).Select(h => (f, h))).ToList();
            var jobs = new List<StrategyStats>();
            foreach (var a in heroes)
                foreach (var b in heroes)
                    foreach (var o in book.For(a.h.Name, b.h.Name) ?? new List<List<string>>())
                        jobs.Add(new StrategyStats { Hero = a.h.Name, Opponent = b.h.Name, Opening = o });
            var byHero = heroes.ToDictionary(x => x.h.Name, x => x);
            Parallel.For(0, jobs.Count, j =>
            {
                var st = jobs[j];
                var (fa, ha) = byHero[st.Hero];
                var (fb, hb) = byHero[st.Opponent];
                for (int g = 0; g < games; g++)
                {
                    var rules = GameRules.Simulation();
                    rules.RoundLimit = 120;
                    var rng = new SeededRng(new SeededRng(seed ^ ((ulong)(j * 1009 + g + 1) * 0x9E3779B97F4A7C15UL)).NextULong());
                    var me = new NeuralAI(brain, baseValues) { Forced = st.Opening };
                    var them = new NeuralAI(brain, baseValues) { Book = book };
                    bool first = g % 2 == 0;
                    var game = first ? new Game(fa, fb, me, them, rules, rng, ha, hb) : new Game(fb, fa, them, me, rules, rng, hb, ha);
                    game.Run();
                    int seat = first ? 0 : 1;
                    st.Games++;
                    st.Points += game.Winner == seat ? 1 : game.Winner < 0 ? 0.5 : 0;
                    st.RoundsSum += game.Round;
                    var bought = new HashSet<string>();
                    int t5 = 0;
                    foreach (var r in game.History)
                        foreach (var act in r.Actions[seat])
                        {
                            if (act.Kind == TurnActionKind.Buy) bought.Add(act.Unit.Name);
                            if (act.Kind == TurnActionKind.Upgrade) bought.Add(act.Unit.Line.Upgrade.Name);
                            if (act.Kind == TurnActionKind.Build && act.Tier == 5 && t5 == 0) t5 = r.Round;
                        }
                    foreach (var u in bought) st.BoughtIn[u] = st.BoughtIn.TryGetValue(u, out int c) ? c + 1 : 1;
                    foreach (var u in game.Players[seat].Army) st.FinalCopies[u.Name] = st.FinalCopies.TryGetValue(u.Name, out int c) ? c + 1 : 1;
                    if (t5 > 0) { st.T5Games++; st.T5RoundSum += t5; }
                }
            });
            return jobs;
        }

        /// <summary>Win rate of row vs column over every faction pairing and both seats (random heroes).</summary>
        public static double[,] Ladder(GameData data, IList<(string name, Func<IPlayerController> make)> ais, int gamesPerPairing, ulong seed)
        {
            int n = ais.Count;
            var m = new double[n, n];
            var pairs = new List<(int, int)>();
            for (int i = 0; i < n; i++) for (int j = i + 1; j < n; j++) pairs.Add((i, j));
            Parallel.ForEach(pairs, pr =>
            {
                var (i, j) = pr;
                double pts = 0; int games = 0, k = 0;
                foreach (var fa in data.Factions)
                    foreach (var fb in data.Factions)
                        for (int g = 0; g < gamesPerPairing; g++)
                        {
                            var rules = GameRules.Simulation();
                            rules.RoundLimit = 120;
                            var rng = new SeededRng(new SeededRng(seed ^ ((ulong)(i * 100 + j) * 0x9E3779B97F4A7C15UL) ^ ((ulong)(++k) * 0xD1B54A32D192ED03UL)).NextULong());
                            bool iFirst = g % 2 == 0;
                            var game = iFirst ? new Game(fa, fb, ais[i].make(), ais[j].make(), rules, rng) : new Game(fb, fa, ais[j].make(), ais[i].make(), rules, rng);
                            game.Run();
                            games++;
                            int seat = iFirst ? 0 : 1;
                            if (game.Winner == seat) pts += 1; else if (game.Winner < 0) pts += 0.5;
                        }
                m[i, j] = pts / games;
                m[j, i] = 1 - m[i, j];
            });
            for (int i = 0; i < n; i++) m[i, i] = 0.5;
            return m;
        }
    }
}
