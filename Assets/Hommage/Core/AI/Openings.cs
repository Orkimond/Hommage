using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.AI
{
    /// <summary>
    /// Round-1 openings (the first turn's purchases) and the opening book of the Hard AI: for each hero-vs-hero matchup,
    /// the top 3 distinct first turns by win rate, picked between at random.
    /// </summary>
    public static class Openings
    {
        // Action codes: "B2" build T2, "U2" build T2.5, "F1" faction building 1, "Y:Spearman" buy, "P:Spearman" upgrade.
        public static string Encode(TurnAction a)
        {
            switch (a.Kind)
            {
                case TurnActionKind.Build: return "B" + a.Tier;
                case TurnActionKind.BuildUpgrade: return "U" + a.Tier;
                case TurnActionKind.BuildFaction: return "F" + a.Tier;
                case TurnActionKind.Buy: return "Y:" + a.Unit.Name;
                case TurnActionKind.Hire: return "H:" + a.Unit.Name;
                case TurnActionKind.BuyItem: return "I:" + a.Item.Name;
                case TurnActionKind.BuildExtra: return "X:" + a.Extra;
                case TurnActionKind.MapAction: return "Q:" + a.Extra;
                case TurnActionKind.CorpseBuy: return "C:" + a.Unit.Name;
                case TurnActionKind.CorpseUpgrade: return "D:" + a.Unit.Name;
                case TurnActionKind.Sell: return "S:" + a.Unit.Name;
                case TurnActionKind.Loan: return "L:loan";
                case TurnActionKind.Deposit: return "K:" + a.Tier.ToString(CultureInfo.InvariantCulture);
                case TurnActionKind.Invest: return "V:" + a.Tier.ToString(CultureInfo.InvariantCulture);
                case TurnActionKind.GraveUpgrade: return "G:" + a.Item.Name;
                case TurnActionKind.GuildHire: return "M:" + a.Tier.ToString(CultureInfo.InvariantCulture) + ":" + a.Unit.Name;
                case TurnActionKind.CorpsePay: return "Z:" + a.Tier.ToString(CultureInfo.InvariantCulture);
                default: return "P:" + a.Unit.Name;
            }
        }

        public static TurnAction Decode(FactionDef f, string s)
        {
            if (s.StartsWith("G:")) { var g = GraveyardUpgrades.Named(s.Substring(2)); return g == null ? null : TurnAction.GraveUpgrade(g); }   // 28 Dec
            if (s.StartsWith("Z:")) return TurnAction.CorpsePay(s.Substring(2) != "0");
            if (s.StartsWith("M:"))
            {
                var parts = s.Substring(2).Split(new[] { ':' }, 2);
                if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot)) return null;
                var m = Mercenaries.Named(parts[1]);
                return m == null ? null : TurnAction.GuildHire(slot, m);
            }
            if (s.Length > 2 && s[1] == ':' && "LKV".IndexOf(s[0]) >= 0)   // economy buildings (26 Dec)
            {
                if (s[0] == 'L') return TurnAction.Loan();
                if (!int.TryParse(s.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 1) return null;
                return s[0] == 'K' ? TurnAction.Deposit(n) : TurnAction.Invest(n);
            }
            if (s.Length > 2 && s[1] == ':' && "HIXCDS".IndexOf(s[0]) >= 0)
            {
                string name = s.Substring(2);
                switch (s[0])
                {
                    case 'H': { var m = Mercenaries.Named(name); return m == null ? null : TurnAction.Hire(m); }
                    case 'I': { var i = Items.Named(name); return i == null ? null : TurnAction.BuyItem(i); }
                    case 'X': return Extras.Named(name) == null ? null : TurnAction.BuildExtra(name);
                    case 'S': { var u = f.Units.FirstOrDefault(x => x.Name == name) ?? Mercenaries.Named(name); return u == null ? null : TurnAction.Sell(u); }
                    default:
                    {
                        var u = f.Units.FirstOrDefault(x => x.Name == name);
                        return u == null ? null : s[0] == 'C' ? TurnAction.CorpseBuy(u) : TurnAction.CorpseUpgrade(u);
                    }
                }
            }
            if (s.StartsWith("Q:")) return TurnAction.Map(s.Substring(2));   // a campaign map's own purchase (2 Jan)
            if (s.StartsWith("Y:") || s.StartsWith("P:"))
            {
                var u = f.Units.FirstOrDefault(x => x.Name == s.Substring(2));
                if (u == null) return null;
                return s[0] == 'Y' ? TurnAction.Buy(u) : TurnAction.Upgrade(u);
            }
            int t = int.Parse(s.Substring(1), CultureInfo.InvariantCulture);
            return s[0] == 'B' ? TurnAction.Build(t) : s[0] == 'U' ? TurnAction.BuildUpgrade(t) : TurnAction.BuildFaction(t);
        }

        /// <summary>Readable form, e.g. "build T2, buy Crossbowman, buy Spearman" (or "save all gold").</summary>
        public static string Describe(IReadOnlyList<string> opening) =>
            opening.Count == 0 ? "save all gold" : string.Join(", ", opening.Select(s =>
                s.StartsWith("Y:") ? "buy " + s.Substring(2) : s.StartsWith("P:") ? "upgrade " + s.Substring(2)
                : s.StartsWith("H:") ? "hire " + s.Substring(2) : s.StartsWith("I:") ? "buy item " + s.Substring(2) : s.StartsWith("X:") ? "build " + s.Substring(2)
                : s.StartsWith("L:") ? "take a loan" : s.StartsWith("K:") ? "deposit " + s.Substring(2) + " gold" : s.StartsWith("V:") ? "buy a crystal for " + s.Substring(2) + " gold"
                : s.StartsWith("C:") ? "raise " + s.Substring(2) + " with corpses" : s.StartsWith("D:") ? "upgrade " + s.Substring(2) + " with corpses"
                : s.StartsWith("G:") ? "buy " + s.Substring(2) + " with corpses" : s.StartsWith("M:") ? "hire " + s.Substring(s.IndexOf(':', 2) + 1) + " from the Guild"
                : s.StartsWith("Z:") ? (s.EndsWith("0") ? "keep corpses" : "pay for buildings with corpses")
                : s[0] == 'B' ? "build T" + s.Substring(1) : s[0] == 'U' ? "build T" + s.Substring(1) + ".5" : "faction building " + s.Substring(1)));

        static int Order(TurnAction a) => (int)OrderKind(a.Kind) * 1000 + a.Tier * 10 + (a.Unit != null && a.Unit.IsUpgrade ? 1 : 0);
        static int OrderKind(TurnActionKind k) => k == TurnActionKind.Build ? 0 : k == TurnActionKind.BuildUpgrade ? 1 : k == TurnActionKind.BuildFaction ? 2 : k == TurnActionKind.Buy ? 3 : k == TurnActionKind.Upgrade ? 4 : 5 + (int)k;

        /// <summary>
        /// Every distinct first turn for this faction and hero (distinct = different buildings and army afterwards),
        /// found by trying every legal action sequence in a canonical order on a fresh round-1 game.
        /// </summary>
        public static List<List<string>> Enumerate(FactionDef f, HeroDef hero, FactionDef opponent, ulong seed = 1, int max = 400)
        {
            var found = new Dictionary<string, List<string>>();
            void Visit(List<string> prefix, int lastOrder)
            {
                if (found.Count >= max) return;
                var turn = Fresh(f, hero, opponent, seed, out var g);
                foreach (var s in prefix) turn.TryApply(Decode(f, s));
                string sig = Signature(g.Players[0]);
                if (!found.ContainsKey(sig)) found[sig] = new List<string>(prefix);
                else if (prefix.Count > 0) return;   // already reached this position by another order
                var options = turn.LegalActions().Where(a => Order(a) >= lastOrder).GroupBy(Encode).Select(x => x.First())
                    .OrderBy(Order).ToList();
                foreach (var a in options)
                {
                    prefix.Add(Encode(a));
                    Visit(prefix, Order(a));
                    prefix.RemoveAt(prefix.Count - 1);
                }
            }
            Visit(new List<string>(), int.MinValue);
            return found.Values.ToList();
        }

        static TurnContext Fresh(FactionDef f, HeroDef hero, FactionDef opponent, ulong seed, out Game g)
        {
            var rules = GameRules.Simulation();
            g = new Game(f, opponent, new PassController(), new PassController(), rules, new SeededRng(seed), hero, null);
            g.BeginRound();
            return g.BuyTurn(0);
        }

        static string Signature(PlayerState p)
        {
            var sb = new StringBuilder();
            foreach (var l in p.Faction.Lines)
                sb.Append(p.HasBuilding(l.Tier) ? 'b' : '-').Append(p.HasUpgradeBuilding(l.Tier) ? 'u' : '-')
                  .Append(p.Count(l.Base)).Append('/').Append(p.Count(l.Upgrade)).Append(' ');
            for (int k = 1; k <= FactionBuildings.Count; k++) sb.Append(p.HasFactionBuilding(k) ? 'F' : '-');
            return sb.ToString();
        }

        /// <summary>Applies an opening; actions that are not legal (e.g. less gold this game) are skipped.</summary>
        public static void Play(TurnContext turn, IReadOnlyList<string> opening)
        {
            foreach (var s in opening)
            {
                var a = Decode(turn.Player.Faction, s);
                if (a != null) turn.TryApply(a);
            }
        }
    }

    /// <summary>Hero-vs-hero opening choices: "My Hero|Their Hero" -> up to 3 openings (each a list of action codes).</summary>
    /// <summary>
    /// The Expert's game plans (user, 29 Dec): Early tries to win the early fights and still win the game, Late builds up its
    /// economy to win later, Mid is in between (the main network). Each plan has its own network per faction; the Expert keeps
    /// one plan for a whole game, picked together with its first turn from the <see cref="StrategyBook"/>. Build (29 Dec) is a
    /// hero's hand-written build (<see cref="Doctrine"/>), played with the Late network; only heroes with one have it.
    /// </summary>
    public enum StrategyKind { Mid, Early, Late, Build }

    public static class Strategies
    {
        public static readonly StrategyKind[] All = { StrategyKind.Early, StrategyKind.Mid, StrategyKind.Late };
        static readonly StrategyKind[] WithBuild = { StrategyKind.Early, StrategyKind.Mid, StrategyKind.Late, StrategyKind.Build };
        /// <summary>This hero's plans: the three, and Build when the hero has a <see cref="Doctrine"/>.</summary>
        public static StrategyKind[] For(string hero) => Doctrine.For(hero) != null ? WithBuild : All;
        /// <summary>The network a plan plays with (Build: the Late one).</summary>
        public static StrategyKind Network(StrategyKind s) => s == StrategyKind.Build ? StrategyKind.Late : s;
        public static string Name(StrategyKind s) => s == StrategyKind.Early ? "early" : s == StrategyKind.Late ? "late" : s == StrategyKind.Build ? "build" : "mid";
        public static StrategyKind Parse(string s) => s == "early" ? StrategyKind.Early : s == "late" ? StrategyKind.Late : s == "build" ? StrategyKind.Build : StrategyKind.Mid;
        /// <summary>Training: how much a plan's own goal (0-1) counts next to winning (1).</summary>
        public static double FitnessWeight = 0.3;
        /// <summary>Early's fights are rounds 1..EarlyUntil; Late's goals are its economy building by EconomyBy and the fights from LateFrom.</summary>
        public static int EarlyUntil = 7, EconomyBy = 6, LateFrom = 12;
        /// <summary>The search's lean, added to a play-out's judged win chance: Early, per point won in the play-out (until
        /// round EarlyUntil + 1); Late, per unit of economy grown (until LateLeanUntil; see <see cref="Economy"/>).</summary>
        public static double EarlyLean = 0.05, LateLean = 0.05;
        public static int LateLeanUntil = 10;

        /// <summary>Gold and gold on its way per 20, and half a unit per economy building.</summary>
        public static double Economy(PlayerState p) => (p.Gold + p.PendingGold) / 20.0 + 0.5 * p.EconomyBuildingsBuilt;

        /// <summary>A finished game's training bonus for seat <paramref name="seat"/>: the plan's own goal (0-1) times FitnessWeight.
        /// Early: share of fights won up to EarlyUntil. Late: half for an economy building by EconomyBy, half for the share of
        /// fights won from LateFrom. Mid: 0 (winning only).</summary>
        public static double Bonus(StrategyKind s, Game g, int seat)
        {
            if (s == StrategyKind.Mid) return 0;
            s = Network(s);   // Build's goal is Late's
            int won = 0, fought = 0, wonLate = 0, foughtLate = 0, prev = 0;
            bool econ = false;
            foreach (var r in g.History)
            {
                bool win = r.PointsAfter[seat] > prev;
                prev = r.PointsAfter[seat];
                if (r.Round <= EarlyUntil) { fought++; if (win) won++; }
                if (r.Round >= LateFrom) { foughtLate++; if (win) wonLate++; }
                if (r.Round <= EconomyBy && r.Actions[seat] != null
                    && r.Actions[seat].Any(a => a.Kind == TurnActionKind.BuildExtra && (Extras.Named(a.Extra)?.FactionEconomy ?? false))) econ = true;
            }
            double goal = s == StrategyKind.Early ? (fought == 0 ? 0 : won / (double)fought)
                : 0.5 * (econ ? 1 : 0) + 0.5 * (foughtLate == 0 ? 0 : wonLate / (double)foughtLate);
            return FitnessWeight * goal;
        }
    }

    /// <summary>
    /// The Expert's strategy book (user, 29 Dec): for each "my hero|their hero", six (first turn, plan) pairs: the opening
    /// book's 3 first turns, each with the 2 plans that did best with it, and every plan at least once. The Expert picks one
    /// at random in round 1 and keeps the plan all game. Built by HommageSim --strategies (rebuild after balance changes).
    /// </summary>
    public sealed class StrategyBook
    {
        public sealed class Entry
        {
            public List<string> Opening;
            public StrategyKind Strategy;
            public double Rate;
        }

        public Dictionary<string, List<Entry>> Entries = new Dictionary<string, List<Entry>>();

        public List<Entry> For(string myHero, string theirHero) =>
            Entries.TryGetValue(OpeningBook.Key(myHero, theirHero), out var e) ? e : null;

        /// <summary>
        /// The user's rule: for each opening (row) the 2 plans (columns, in <see cref="Strategies.All"/> order) with the best win
        /// rates; then each plan missing from the picks replaces the pick that loses least, among picks whose plan is chosen more
        /// than once (so no plan drops out) and whose opening doesn't have the missing plan yet.
        /// </summary>
        public static List<(int opening, StrategyKind strategy)> Pick(double[,] rates, StrategyKind[] kinds = null)
        {
            kinds = kinds ?? Strategies.All;
            int nO = rates.GetLength(0), nS = rates.GetLength(1);
            var picks = new List<(int o, int s)>();
            for (int o = 0; o < nO; o++)
                foreach (int s in Enumerable.Range(0, nS).OrderByDescending(s => rates[o, s]).ThenBy(s => s).Take(Math.Min(2, nS))) picks.Add((o, s));
            for (int s = 0; s < nS; s++)
            {
                if (picks.Any(p => p.s == s)) continue;
                var cands = picks.Select((p, i) => (p, i)).Where(x => picks.Count(q => q.s == x.p.s) > 1 && !picks.Contains((x.p.o, s))).ToList();
                if (cands.Count == 0) continue;
                var c = cands.OrderBy(x => rates[x.p.o, x.p.s] - rates[x.p.o, s]).First();
                picks[c.i] = (c.p.o, s);
            }
            return picks.Select(p => (p.o, kinds[p.s])).ToList();
        }

        public string ToJson()
        {
            string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            var sb = new StringBuilder("{\n  \"_comment\": \"Expert strategy book: for each 'my hero|their hero', six (first turn, plan) pairs - the opening book's 3 first turns, each with the 2 plans (early, mid, late) that did best with it, every plan at least once. Built by HommageSim --strategies.\",\n  \"entries\": {\n");
            var list = Entries.OrderBy(k => k.Key, StringComparer.Ordinal).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                sb.Append("    ").Append(Q(list[i].Key)).Append(": [")
                  .Append(string.Join(", ", list[i].Value.Select(e => "{ \"opening\": [" + string.Join(", ", e.Opening.Select(Q)) + "], \"strategy\": "
                      + Q(Strategies.Name(e.Strategy)) + ", \"rate\": " + e.Rate.ToString("0.###", CultureInfo.InvariantCulture) + " }")))
                  .Append("]").Append(i < list.Count - 1 ? ",\n" : "\n");
            }
            return sb.Append("  }\n}\n").ToString();
        }

        public static StrategyBook FromJson(string json)
        {
            var book = new StrategyBook();
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            foreach (var kv in (Dictionary<string, object>)root["entries"])
                book.Entries[kv.Key] = ((List<object>)kv.Value).Select(x =>
                {
                    var o = (Dictionary<string, object>)x;
                    return new Entry
                    {
                        Opening = ((List<object>)o["opening"]).Select(s => (string)s).ToList(),
                        Strategy = Strategies.Parse((string)o["strategy"]),
                        Rate = o.TryGetValue("rate", out var r) ? (double)r : 0,
                    };
                }).ToList();
            return book;
        }
    }

    public sealed class OpeningBook
    {
        public Dictionary<string, List<List<string>>> Entries = new Dictionary<string, List<List<string>>>();
        /// <summary>Win rate of each entry's openings (for the report; not used in play).</summary>
        public Dictionary<string, List<double>> Rates = new Dictionary<string, List<double>>();

        public static string Key(string myHero, string theirHero) => (myHero ?? "-") + "|" + (theirHero ?? "-");

        public List<List<string>> For(string myHero, string theirHero) =>
            Entries.TryGetValue(Key(myHero, theirHero), out var e) ? e : null;

        public string ToJson()
        {
            string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            var sb = new StringBuilder("{\n  \"_comment\": \"Hard AI opening book: for each 'my hero|their hero', the top 3 distinct first turns by win rate (picked at random in play). Built by HommageSim --opening-book.\",\n  \"entries\": {\n");
            var list = Entries.OrderBy(k => k.Key, StringComparer.Ordinal).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var rates = Rates.TryGetValue(list[i].Key, out var r) ? r : new List<double>();
                sb.Append("    ").Append(Q(list[i].Key)).Append(": { \"openings\": [")
                  .Append(string.Join(", ", list[i].Value.Select(o => "[" + string.Join(", ", o.Select(Q)) + "]")))
                  .Append("], \"rates\": [").Append(string.Join(", ", rates.Select(x => x.ToString("0.###", CultureInfo.InvariantCulture))))
                  .Append("] }").Append(i < list.Count - 1 ? ",\n" : "\n");
            }
            return sb.Append("  }\n}\n").ToString();
        }

        public static OpeningBook FromJson(string json)
        {
            var book = new OpeningBook();
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            foreach (var kv in (Dictionary<string, object>)root["entries"])
            {
                var o = (Dictionary<string, object>)kv.Value;
                book.Entries[kv.Key] = ((List<object>)o["openings"]).Select(x => ((List<object>)x).Select(s => (string)s).ToList()).ToList();
                if (o.TryGetValue("rates", out var r)) book.Rates[kv.Key] = ((List<object>)r).Select(x => (double)x).ToList();
            }
            return book;
        }
    }

    /// <summary>
    /// The difficulties offered against the computer (user, 27 Dec): the old Medium (the value AI) became Hard, the old Hard
    /// (Hard v2, search + position judge) became Expert. Easy and Medium play like Hard (the value AI) but know less: their
    /// values lie part of the way from plain prices to the trained values (<see cref="ValueTable.Blend"/>), so they judge
    /// units and buildings more by what they cost and react less to counters and synergies. Medium sits halfway (in strength)
    /// between Easy and Hard; the knowledge levels are calibrated in the simulator.
    /// </summary>
    public static class Difficulty
    {
        public const string Easy = "Easy", Medium = "Medium", Hard = "Hard", Expert = "Expert";
        public static readonly string[] All = { Easy, Medium, Hard, Expert };

        /// <summary>
        /// How far each difficulty's values are from plain prices toward the trained values (0 = prices only, 1 = Hard).
        /// Recalibrated 28 Dec for even steps (user: Trivial -> Easy -> Medium -> Hard; TestResults/q48-ladder.txt, 4,000 full
        /// games per step). Morning: 72.5% / 73.4% / 74.2%. Evening, after the Undead/Orc economy rework, Immune N and tune 61:
        /// Easy beats Trivial 67.5%, Medium beats Easy 65.0%, Hard beats Medium 63.9% (the span is narrower now). Luck caps the
        /// span, so 75% per step is out of reach with Trivial and Hard as they are.
        /// </summary>
        public const double EasyKnowledge = 0.0, MediumKnowledge = 0.062;
        /// <summary>Share of turns played with the value plan; the rest are the Trivial AI's (1 = never careless).</summary>
        public const double EasyValueShare = 1.0, MediumValueShare = 1.0;

        public static double Knowledge(string id) => id == Easy ? EasyKnowledge : id == Medium ? MediumKnowledge : 1;

        /// <summary>A difficulty saved before 27 Dec ("ai|" line) under its new name: Medium (or "Value AI") is now Hard, Hard is now Expert.</summary>
        public static string FromOldSave(string id) => id == "Value AI" || id == Medium ? Hard : id == Hard ? Expert : id;
    }

    /// <summary>
    /// The Easy AI before 27 Dec: each turn it plays the value AI's plan with probability <see cref="ValueShare"/>,
    /// otherwise the Trivial AI's simple rules; items are chosen at random. Kept for the simulator's ladder and training pools.
    /// </summary>
    public sealed class EasyAI : IPlayerController
    {
        public const double EasyShare = 0.8;

        readonly ValueAI value;
        readonly TrivialAI trivial = new TrivialAI();
        public double ValueShare { get; }
        public string Name { get; }

        public EasyAI(ValueTable table, double valueShare = EasyShare, string name = "Easy AI")
        {
            value = new ValueAI(table);
            ValueShare = valueShare;
            Name = name;
        }

        public void TakeTurn(TurnContext turn)
        {
            if (turn.Rng.Next(1000) < ValueShare * 1000) value.TakeTurn(turn);
            else trivial.TakeTurn(turn);
        }
    }
}
