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
            IList<Func<IPlayerController>> always = null, OpeningBook book = null, string[] onlyFactions = null, Func<Game, int, double> bonus = null)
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
                    var makers = new List<Func<IPlayerController>>();
                    for (int c = 0; c < 2 * pairs; c++)
                    {
                        var b = brain.Clone();
                        var w = b.Nets[f.Name].W;
                        double sign = c % 2 == 0 ? 1 : -1;
                        for (int j = 0; j < d; j++) w[j] += sign * sigma * eps[c / 2][j];
                        makers.Add(() => new NeuralAI(b, baseValues) { Practice = practice, Book = book });
                    }
                    var fit = GrandTraining.ScoreAll(data, f, makers, opponents, genSeed, gamesPerMatch, bonus);   // every game in parallel (29 Dec)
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
        /// <summary>Inferno (30 Dec): when set, the books are built only for matchups whose first hero passes (one faction's own
        /// plans); the caller keeps the other entries.</summary>
        public static Func<string, bool> BookFirstHero;

        public static OpeningBook BuildBook(GameData data, NeuralBrain brain, ValueTable baseValues,
            Dictionary<string, List<List<string>>> openings, int screenGames, int finalGames, int finalists, ulong seed, Action<string> log)
        {
            var heroes = data.Factions.SelectMany(f => Heroes.For(f.Name).Select(h => (f, h))).ToList();
            var book = new OpeningBook();
            var matchups = (from a in heroes from b in heroes select (a, b)).ToList();
            int done = 0;
            foreach (var (a, b) in matchups)
            {
                if (BookFirstHero != null && !BookFirstHero(a.h.Name)) continue;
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

        /// <summary>
        /// The Expert's strategy book (user, 29 Dec): for every hero-vs-hero matchup, each of the opening book's first turns is
        /// played with each plan's network (<paramref name="games"/> games each, against the main network with the opening book),
        /// and <see cref="StrategyBook.Pick"/> keeps 2 plans per first turn, every plan at least once.
        /// </summary>
        public static StrategyBook BuildStrategyBook(GameData data, IReadOnlyDictionary<StrategyKind, NeuralBrain> brains, ValueTable baseValues,
            OpeningBook book, int games, ulong seed, Action<string> log)
        {
            var heroes = data.Factions.SelectMany(f => Heroes.For(f.Name).Select(h => (f, h))).ToList();
            var result = new StrategyBook();
            var main = brains[StrategyKind.Mid];
            int done = 0, missing = 0;
            var counts = new Dictionary<StrategyKind, int>();
            var planRates = new Dictionary<string, double[]>();
            foreach (var a in heroes)
                foreach (var b in heroes)
                {
                    if (BookFirstHero != null && !BookFirstHero(a.h.Name)) continue;
                    var openings = book.For(a.h.Name, b.h.Name);
                    if (openings == null || openings.Count == 0) { missing++; continue; }
                    var kinds = Strategies.For(a.h.Name);   // 29 Dec: Build too for a hero with a hand-written build
                    var doctrine = Doctrine.For(a.h.Name);
                    int nS = kinds.Length;
                    var wins = new double[openings.Count, nS];
                    var played = new int[openings.Count, nS];
                    var jobs = (from o in Enumerable.Range(0, openings.Count) from s in Enumerable.Range(0, nS) from g in Enumerable.Range(0, games) select (o, s, g)).ToList();
                    var res = new ConcurrentBag<(int o, int s, double pts)>();
                    ulong mSalt = (ulong)(heroes.IndexOf(a) * 64 + heroes.IndexOf(b) + 1) * 0xD1B54A32D192ED03UL;
                    Parallel.ForEach(jobs, job =>
                    {
                        var rules = GameRules.Simulation();
                        rules.RoundLimit = 120;
                        var rng = new SeededRng(new SeededRng(seed ^ mSalt ^ ((ulong)(job.o * 7919 + job.s * 104729 + job.g + 1) * 0x9E3779B97F4A7C15UL)).NextULong());
                        var me = new NeuralAI(brains.TryGetValue(Strategies.Network(kinds[job.s]), out var br) && br != null ? br : main, baseValues)
                            { Forced = openings[job.o], Doctrine = kinds[job.s] == StrategyKind.Build ? doctrine : null };
                        var them = new NeuralAI(main, baseValues) { Book = book };
                        bool first = job.g % 2 == 0;
                        var game = first ? new Game(a.f, b.f, me, them, rules, rng, a.h, b.h) : new Game(b.f, a.f, them, me, rules, rng, b.h, a.h);
                        game.Run();
                        int seat = first ? 0 : 1;
                        res.Add((job.o, job.s, game.Winner == seat ? 1 : game.Winner < 0 ? 0.5 : 0));
                    });
                    foreach (var (o, s, pts) in res) { wins[o, s] += pts; played[o, s]++; }
                    var rates = new double[openings.Count, nS];
                    for (int o = 0; o < openings.Count; o++) for (int s = 0; s < nS; s++) rates[o, s] = wins[o, s] / Math.Max(1, played[o, s]);
                    var picks = StrategyBook.Pick(rates, kinds);
                    result.Entries[OpeningBook.Key(a.h.Name, b.h.Name)] = picks.Select(p => new StrategyBook.Entry
                        { Opening = openings[p.opening], Strategy = p.strategy, Rate = rates[p.opening, Array.IndexOf(kinds, p.strategy)] }).ToList();
                    if (doctrine != null)   // how the hand-written build does next to the other plans, per hero
                    {
                        if (!planRates.TryGetValue(a.h.Name, out var pr)) planRates[a.h.Name] = pr = new double[nS + 1];
                        for (int s = 0; s < nS; s++) for (int o = 0; o < openings.Count; o++) pr[s] += rates[o, s] / openings.Count;
                        pr[nS]++;
                    }
                    foreach (var p in picks) counts[p.strategy] = counts.TryGetValue(p.strategy, out int c) ? c + 1 : 1;
                    done++;
                    if (done % 25 == 0) log?.Invoke($"   {done} matchups ({a.h.Name} v {b.h.Name}: " + string.Join(", ", picks.Select(p => $"{p.opening + 1}/{Strategies.Name(p.strategy)}")) + ")");
                }
            log?.Invoke($"   strategy book: {done} matchups ({missing} without book openings); picks " + string.Join(", ", counts.Select(kv => $"{Strategies.Name(kv.Key)} {kv.Value}")));
            foreach (var kv in planRates)
            {
                var kinds = Strategies.For(kv.Key);
                double n = Math.Max(1, kv.Value[kinds.Length]);
                log?.Invoke($"   {kv.Key}'s plans (mean win rate over {n} matchups): " + string.Join(", ", kinds.Select((k, s) => $"{Strategies.Name(k)} {100 * kv.Value[s] / n:0}%")));
            }
            return result;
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

        /// <summary>
        /// Positions for the position judge: games between AIs drawn from <paramref name="pool"/> (random factions and heroes);
        /// after every round, both players' view of the position, labelled with how that game ended for them.
        /// </summary>
        public static (List<double[]> xs, List<double> ys) ValueData(GameData data, IList<Func<IPlayerController>> pool, int games, ulong seed)
        {
            var feats = new PositionFeatures(data);
            var bag = new ConcurrentBag<(int game, List<double[]> xs, List<double> ys)>();
            Parallel.For(0, games, gi =>
            {
                var rng = new SeededRng(new SeededRng(seed ^ ((ulong)(gi + 1) * 0x9E3779B97F4A7C15UL)).NextULong());
                var fa = data.Factions[rng.Next(data.Factions.Count)];
                var fb = data.Factions[rng.Next(data.Factions.Count)];
                var rules = GameRules.Simulation();
                rules.RoundLimit = 60;
                var game = new Game(fa, fb, pool[rng.Next(pool.Count)](), pool[rng.Next(pool.Count)](), rules, rng);
                var xs = new List<double[]>();
                var marks = new List<int>();
                while (game.PlayRound())
                {
                    xs.Add(feats.Of(game.Players[0], game.Players[1], game.Round, (ulong)gi * 131 + (ulong)game.Round));
                    xs.Add(feats.Of(game.Players[1], game.Players[0], game.Round, (ulong)gi * 137 + (ulong)game.Round));
                }
                double r0 = game.Winner == 0 ? 1 : game.Winner < 0 ? 0.5 : 0;
                var ys = xs.Select((_, i) => i % 2 == 0 ? r0 : 1 - r0).ToList();
                bag.Add((gi, xs, ys));
            });
            var all = bag.OrderBy(b => b.game).ToList();
            return (all.SelectMany(b => b.xs).ToList(), all.SelectMany(b => b.ys).ToList());
        }

        /// <summary>
        /// How varied an AI's play is (its own games against itself, every faction pairing): per faction, the share of games using
        /// the most common set of units, the average difference between two games' unit sets (0 = identical, 1 = nothing shared),
        /// the T5 timing, and how much the buying mix changes between the first and second half of a game.
        /// </summary>
        public static List<string> Variety(GameData data, Func<IPlayerController> ai, int gamesPerPairing, ulong seed)
        {
            var bag = new ConcurrentBag<(string faction, HashSet<string> set, int t5, double shift)>();
            var jobs = (from fa in data.Factions from fb in data.Factions from g in Enumerable.Range(0, gamesPerPairing) select (fa, fb, g)).ToList();
            Parallel.For(0, jobs.Count, j =>
            {
                var (fa, fb, g) = jobs[j];
                var rules = GameRules.Simulation();
                rules.RoundLimit = 120;
                var game = new Game(fa, fb, ai(), ai(), rules, new SeededRng(new SeededRng(seed ^ ((ulong)(j + 1) * 0x9E3779B97F4A7C15UL)).NextULong())).Run();
                for (int side = 0; side < 2; side++)
                {
                    var buys = game.History.SelectMany(r => r.Actions[side].Where(a => a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Upgrade)
                        .Select(a => (r.Round, unit: a.Kind == TurnActionKind.Buy ? a.Unit.Name : a.Unit.Line.Upgrade.Name))).ToList();
                    int t5 = game.History.Where(r => r.Actions[side].Any(a => a.Kind == TurnActionKind.Build && a.Tier == 5)).Select(r => r.Round).DefaultIfEmpty(0).First();
                    int mid = Math.Max(1, game.Round / 2);
                    var early = buys.Where(b => b.Round <= mid).GroupBy(b => b.unit).ToDictionary(x => x.Key, x => (double)x.Count());
                    var late = buys.Where(b => b.Round > mid).GroupBy(b => b.unit).ToDictionary(x => x.Key, x => (double)x.Count());
                    double se = Math.Max(1, early.Values.Sum()), sl = Math.Max(1, late.Values.Sum());
                    double shift = late.Count == 0 || early.Count == 0 ? 0
                        : 0.5 * early.Keys.Union(late.Keys).Sum(k => Math.Abs((early.TryGetValue(k, out var a) ? a : 0) / se - (late.TryGetValue(k, out var b) ? b : 0) / sl));
                    bag.Add((game.Players[side].Faction.Name, new HashSet<string>(buys.Select(b => b.unit)), t5, shift));
                }
            });
            var lines = new List<string>();
            foreach (var f in data.Factions)
            {
                var rows = bag.Where(b => b.faction == f.Name).ToList();
                var sets = rows.Select(r => string.Join("+", r.set.OrderBy(s => s))).ToList();
                double top = sets.GroupBy(s => s).Max(gr => gr.Count()) / (double)sets.Count;
                double dist = 0; int pairs = 0;
                for (int i = 0; i < rows.Count && i < 300; i++)
                    for (int k = i + 1; k < rows.Count && k < 300; k++)
                    {
                        var a = rows[i].set; var b = rows[k].set;
                        int union = a.Union(b).Count();
                        dist += union == 0 ? 0 : 1 - a.Intersect(b).Count() / (double)union;
                        pairs++;
                    }
                var t5s = rows.Where(r => r.t5 > 0).Select(r => (double)r.t5).ToList();
                double mean = t5s.Count > 0 ? t5s.Average() : 0, sd = t5s.Count > 1 ? Math.Sqrt(t5s.Sum(v => (v - mean) * (v - mean)) / (t5s.Count - 1)) : 0;
                lines.Add($"{f.Name,-7} distinct unit sets {sets.Distinct().Count(),3} of {sets.Count}, most common {top:P0}, difference between games {dist / Math.Max(1, pairs):0.00}, " +
                          $"T5 built {t5s.Count / (double)rows.Count:P0} (round {mean:0.0} +/- {sd:0.0}), mix change through the game {rows.Average(r => r.shift):0.00}");
            }
            return lines;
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
