using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>One unit's balance critique.</summary>
    public sealed class UnitVerdict
    {
        public UnitDef Unit;
        public double Raw;       // value per gold vs median, all opponents
        public double Adjusted;  // per-matchup rating x sqrt(odds), averaged over the two other factions
        public string Lever;     // "cost", "building" or null (no change)
        public int Delta;        // +1 / -1
        public int From, To;
        public string Text;
        /// <summary>Every field this verdict changes (a base cost change also moves its upgrade's cost under the strict rules).</summary>
        public List<(string unit, string field, int from, int to)> Edits = new List<(string, string, int, int)>();
        public bool Actionable => Lever != null;
        public string Change => Actionable ? string.Join(" + ", Edits.Select(e => $"{e.unit} {e.field} {e.from}->{e.to}")) : "";
        public string Apply(string json)
        {
            foreach (var e in Edits) json = UnitsJson.Set(json, e.unit, e.field, e.to);
            return json;
        }
    }

    /// <summary>
    /// Balance critique and a guided tuner.
    ///
    /// Critique (per unit):
    ///   value       = (damage dealt + healing + 0.5 x damage absorbed) per fight / unit cost
    ///   rating_vs   = value against one opponent faction / median of all (unit, opponent) values
    ///   adjusted    = fight-weighted mean over the two other factions of rating_vs x sqrt(odds of winning that matchup),
    ///                 odds factor capped to 0.33..3
    ///   >= 1.5 massively over -> unit cost +1 | 1.2..1.5 over -> building +1 | 0.83..1.2 ok
    ///   0.67..0.83 under -> building -1 (not for T1 base units: that building is free) | &lt; 0.67 massively under -> unit cost -1
    ///
    /// Tuner (per round): every actionable verdict is a candidate; each is tried in a quick simulation and only the one
    /// that most lowers the worst matchup is applied.
    /// </summary>
    public static class BalanceTuner
    {
        public static readonly string[] FactionOrder = { "Humans", "Elves", "Orcs" };

        /// <summary>Smallest drop in the worst matchup (quick test) that counts as an improvement.</summary>
        public const double MinImprovement = 0.005;

        public static double MatchupRate(BatchStats s, string a, string b)
        {
            var ab = s.Matchups.FirstOrDefault(m => m.A == a && m.B == b);
            var ba = s.Matchups.FirstOrDefault(m => m.A == b && m.B == a);
            double wins = (ab?.WinsA ?? 0) + (ba?.WinsB ?? 0), games = (ab?.Games ?? 0) + (ba?.Games ?? 0);
            return games == 0 ? 0.5 : wins / games;
        }

        public static IEnumerable<(string a, string b, double rate)> CrossMatchups(BatchStats s)
        {
            var f = s.FactionNames;
            for (int i = 0; i < f.Count; i++)
                for (int j = i + 1; j < f.Count; j++)
                    yield return (f[i], f[j], MatchupRate(s, f[i], f[j]));
        }

        /// <summary>Worst cross-faction matchup (the larger side's win rate), and the mean distance from 50% as a tie-break.</summary>
        public static (double worst, double spread) Objective(BatchStats s)
        {
            var rates = CrossMatchups(s).Select(m => Math.Max(m.rate, 1 - m.rate)).ToList();
            return (rates.Max(), rates.Average() - 0.5);
        }

        public static List<UnitVerdict> Critique(BatchStats s, string unitsJson, TuningRules rules = null)
        {
            rules ??= TuningRules.Original;
            double Value(UnitDef u, double damage, double healing, double taken, double fielded) =>
                fielded <= 0 ? 0 : (damage + healing + 0.5 * taken) / fielded / u.Cost;

            var all = s.Units.Where(u => u.Fielded > 0).Select(u => Value(u.Def, u.Damage, u.Healing, u.DamageTaken, u.Fielded)).OrderBy(v => v).ToList();
            double median = all.Count == 0 ? 1 : all[all.Count / 2];
            var vsRows = s.UnitsVs.Where(v => v.Opponent != v.Def.Faction && v.Fielded > 0).ToList();
            var vsValues = vsRows.Select(v => Value(v.Def, v.Damage, v.Healing, v.DamageTaken, v.Fielded)).OrderBy(v => v).ToList();
            double vsMedian = vsValues.Count == 0 ? 1 : vsValues[vsValues.Count / 2];

            var result = new List<UnitVerdict>();
            foreach (var u in s.Units)
            {
                var v = new UnitVerdict { Unit = u.Def, Raw = Value(u.Def, u.Damage, u.Healing, u.DamageTaken, u.Fielded) / median };
                double num = 0, den = 0;
                foreach (var r in vsRows.Where(r => r.Def == u.Def))
                {
                    double w = MatchupRate(s, u.Def.Faction, r.Opponent);
                    double odds = Math.Min(3, Math.Max(0.33, Math.Sqrt(Math.Max(w, 0.001) / Math.Max(1 - w, 0.001))));
                    num += r.Fielded * Value(r.Def, r.Damage, r.Healing, r.DamageTaken, r.Fielded) / vsMedian * odds;
                    den += r.Fielded;
                }
                v.Adjusted = den > 0 ? num / den : 1;
                Decide(v, unitsJson, rules);
                result.Add(v);
            }
            return result;
        }

        static void Decide(UnitVerdict v, string json, TuningRules rules)
        {
            var u = v.Unit;
            var line = u.Line;
            int cost = UnitsJson.Get(json, u.Name, "cost"), health = UnitsJson.Get(json, u.Name, "health");
            int building = UnitsJson.TryGet(json, u.Name, "building", out int b) ? b : 0;   // T1 base units have no building entry
            bool t1Base = u.Tier == 1 && !u.IsUpgrade;
            bool locked = rules.LockedCosts.ContainsKey(u.Name);
            int baseCost = UnitsJson.Get(json, line.Base.Name, "cost");
            int upgradeCost = UnitsJson.Get(json, line.Upgrade.Name, "cost");

            void Edit(string unit, string field, int from, int to) => v.Edits.Add((unit, field, from, to));
            void Primary(string lever, int from, int to, string text) { v.Lever = lever; v.From = from; v.To = to; v.Delta = to - from; v.Text = text; }

            // Health lever: used when the cost levers are blocked by the rules. Over -> -1 health, under -> +1.
            void Health(int delta, string why)
            {
                if (!rules.HealthLever) { v.Text = why + " (no lever available)"; return; }
                int to = health + delta;
                if (to < 1) { v.Text = why + ", health already 1"; return; }
                Edit(u.Name, "health", health, to);
                Primary("health", health, to, why + " -> health");
            }

            void Cost(int delta, string why)
            {
                if (locked) { Health(-delta, why + " (cost locked)"); return; }
                int to = cost + delta;
                if (to < 1) { Health(-delta, why + " (cost already 1)"); return; }
                if (!rules.UpgradeCostAtLeastBasePlusTier)
                {
                    bool blocked = u.IsUpgrade ? to <= line.Base.Cost : to >= line.Upgrade.Cost;
                    if (blocked) { Health(-delta, why + (u.IsUpgrade ? " (would match its base's cost)" : " (would match its upgrade's cost)")); return; }
                    Edit(u.Name, "cost", cost, to);
                }
                else if (u.IsUpgrade)
                {
                    // An upgrade must cost at least its base + tier.
                    if (to < baseCost + u.Tier) { Health(-delta, why + $" (upgrade must cost at least {line.Base.Name} + {u.Tier})"); return; }
                    Edit(u.Name, "cost", cost, to);
                }
                else
                {
                    // Base unit: if raising it would squeeze the upgrade below base + tier, the upgrade goes up too.
                    Edit(u.Name, "cost", cost, to);
                    if (upgradeCost < to + u.Tier) Edit(line.Upgrade.Name, "cost", upgradeCost, to + u.Tier);
                }
                Primary("cost", cost, to, why);
            }

            void Building(int delta, string why)
            {
                if (t1Base) { Health(-delta, why + " (T1 building is free)"); return; }
                int to = building + delta;
                int min = rules.MinBuilding(u);
                if (to < min) { Health(-delta, why + $" (building already at its minimum {min})"); return; }
                Edit(u.Name, "building", building, to);
                Primary("building", building, to, why);
            }

            int direction = 0; // +1 = make the unit weaker (it is over), -1 = stronger
            if (v.Adjusted >= 1.5) { direction = 1; Cost(+1, "MASSIVE over"); }
            else if (v.Adjusted >= 1.2) { direction = 1; Building(+1, "over"); }
            else if (v.Adjusted < 0.67) { direction = -1; Cost(-1, "MASSIVE under"); }
            else if (v.Adjusted < 0.83) { direction = -1; Building(-1, "under"); }
            else v.Text = "ok";

            // Safety net: if a cost/building change would break any rule (e.g. cost ordering), use the health lever instead.
            if (v.Actionable && v.Lever != "health")
            {
                var problems = rules.Violations(v.Apply(json));
                if (problems.Count > 0)
                {
                    string why = v.Text + $" (blocked: {problems[0]})";
                    v.Edits.Clear();
                    v.Lever = null;
                    Health(-direction, why);
                }
            }
        }
        public sealed class RoundResult
        {
            public int Round;
            public BatchStats Baseline;
            public List<UnitVerdict> Verdicts;
            public List<(UnitVerdict verdict, double worst, double spread)> Tried = new List<(UnitVerdict, double, double)>();
            public double QuickWorst, QuickSpread;
            public UnitVerdict Applied;
            public string Json;
        }

        /// <summary>
        /// One tuning round on <paramref name="json"/>: benchmark, critique, try every actionable change, keep the best.
        /// Returns the (possibly unchanged) JSON in <see cref="RoundResult.Json"/>.
        /// </summary>
        public static RoundResult Round(string json, int round, int benchmarkGames, int quickGames, ulong seed, TuningRules rules = null)
        {
            var rr = new RoundResult { Round = round, Json = json };
            rr.Baseline = Run(json, benchmarkGames, seed);
            rr.Verdicts = Critique(rr.Baseline, json, rules);
            (rr.QuickWorst, rr.QuickSpread) = Objective(Run(json, quickGames, seed + 1));

            var candidates = rr.Verdicts.Where(v => v.Actionable).ToList();
            var results = new (UnitVerdict, double, double)[candidates.Count];
            Parallel.For(0, candidates.Count, i =>
            {
                var c = candidates[i];
                var (w, sp) = Objective(Run(c.Apply(json), quickGames, seed + 1));
                results[i] = (c, w, sp);
            });
            rr.Tried = results.OrderBy(r => r.Item2).ThenBy(r => r.Item3).ToList();
            if (rr.Tried.Count > 0)
            {
                var best = rr.Tried[0];
                // Require a real gain: quick runs have about +-1.5 point noise, so ties and tiny gains are ignored.
                bool better = best.worst < rr.QuickWorst - MinImprovement;
                if (better)
                {
                    rr.Applied = best.verdict;
                    rr.Json = best.verdict.Apply(json);
                }
            }
            return rr;
        }

        /// <summary>Income range used by the tuner (multiples of the round). Defaults follow BatchConfig.</summary>
        public static double IncomeMin = new BatchConfig().IncomeMin, IncomeMax = new BatchConfig().IncomeMax;
        /// <summary>AI used on both sides in tuner runs (Trivial AI unless the CLI says --ai value).</summary>
        public static Func<IPlayerController> Controller = () => new TrivialAI();

        public static BatchStats Run(string json, int gamesPerPairing, ulong seed) => Run(json, gamesPerPairing, seed, IncomeMin, IncomeMax);

        public static BatchStats Run(string json, int gamesPerPairing, ulong seed, double incomeMin, double incomeMax) =>
            BatchRunner.Run(GameData.FromJson(json), new BatchConfig { GamesPerPairing = gamesPerPairing, Seed = seed, IncomeMin = incomeMin, IncomeMax = incomeMax, ControllerA = Controller, ControllerB = Controller });

        /// <summary>
        /// Tries every uniform income range [a, b] x round with low &lt;= a &lt;= b &lt;= high in steps of <paramref name="step"/>
        /// (a = b is a fixed multiplier) and returns them best first (lowest worst matchup).
        /// </summary>
        public static List<(double min, double max, double worst, double spread)> IncomeSearch(string json, int gamesPerPairing, ulong seed,
            double low = 1.5, double high = 2.0, double step = 0.1)
        {
            var ranges = new List<(double, double)>();
            int n = (int)Math.Round((high - low) / step);
            for (int i = 0; i <= n; i++)
                for (int j = i; j <= n; j++)
                    ranges.Add((Math.Round(low + i * step, 3), Math.Round(low + j * step, 3)));
            var results = new (double, double, double, double)[ranges.Count];
            Parallel.For(0, ranges.Count, k =>
            {
                var (a, b) = ranges[k];
                var (w, sp) = Objective(Run(json, gamesPerPairing, seed, a, b));
                results[k] = (a, b, w, sp);
            });
            return results.OrderBy(r => r.Item3).ThenBy(r => r.Item4).ToList();
        }
    }

    /// <summary>Reads and edits a unit's numeric fields (cost, building, attack, health) in units.json text, keeping the layout.</summary>
    public static class UnitsJson
    {
        static Match Block(string json, string unit)
        {
            var m = Regex.Match(json, "\"name\":\\s*\"" + Regex.Escape(unit) + "\"[^}]*\\}");
            if (!m.Success) throw new KeyNotFoundException($"{unit} not found in units.json");
            return m;
        }

        static Regex Field(string field) => new Regex("(\"" + Regex.Escape(field) + "\":\\s*)(-?\\d+)");

        public static bool TryGet(string json, string unit, string field, out int value)
        {
            value = 0;
            var m = Field(field).Match(Block(json, unit).Value);
            if (!m.Success) return false;
            value = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return true;
        }

        public static int Get(string json, string unit, string field)
        {
            var m = Field(field).Match(Block(json, unit).Value);
            if (!m.Success) throw new KeyNotFoundException($"{unit} has no \"{field}\" in units.json");
            return int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        public static string Set(string json, string unit, string field, int value)
        {
            var b = Block(json, unit);
            var re = Field(field);
            if (!re.IsMatch(b.Value)) throw new KeyNotFoundException($"{unit} has no \"{field}\" in units.json");
            string block = re.Replace(b.Value, m => m.Groups[1].Value + value.ToString(CultureInfo.InvariantCulture), 1);
            return json.Substring(0, b.Index) + block + json.Substring(b.Index + b.Length);
        }
    }

    /// <summary>Limits on what the tuner may change.</summary>
    public sealed class TuningRules
    {
        /// <summary>Units whose cost must not change (name -> cost).</summary>
        public Dictionary<string, int> LockedCosts { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>An upgrade costs at least its base cost + its tier (18 Dec 2026: "at least", not "exactly").</summary>
        public bool UpgradeCostAtLeastBasePlusTier { get; set; }
        /// <summary>A building costs at least its tier (upgrade buildings round up: T2.5 >= 3).</summary>
        public bool BuildingAtLeastTier { get; set; }
        /// <summary>Within a faction, each base unit costs strictly more than the base unit a tier below; the same for upgrades.</summary>
        public bool StrictlyIncreasingCosts { get; set; }
        /// <summary>When the rules block a cost/building change, change health by 1 instead.</summary>
        public bool HealthLever { get; set; }
        public string Name { get; set; } = "original";

        /// <summary>The rules used up to balance change 5: costs and buildings only, building >= 1.</summary>
        public static TuningRules Original => new TuningRules();

        /// <summary>The user's rules of 18 Dec 2026 (after balance change 5).</summary>
        public static TuningRules Strict
        {
            get
            {
                var r = new TuningRules { Name = "strict", StrictlyIncreasingCosts = true, UpgradeCostAtLeastBasePlusTier = true, BuildingAtLeastTier = true, HealthLever = true };
                r.LockedCosts["Spearman"] = 3;
                r.LockedCosts["Woodsman"] = 2;
                r.LockedCosts["Grunt"] = 3;
                return r;
            }
        }

        public int MinBuilding(UnitDef u) => !BuildingAtLeastTier ? 1 : u.IsUpgrade ? u.Tier + 1 : u.Tier;

        /// <summary>Brings units.json in line with these rules. Returns the new JSON and a description of each change.</summary>
        public (string json, List<string> changes) Normalize(string json)
        {
            var changes = new List<string>();
            var data = GameData.FromJson(json);
            void Set(string unit, string field, int to)
            {
                int from = UnitsJson.Get(json, unit, field);
                if (from == to) return;
                json = UnitsJson.Set(json, unit, field, to);
                changes.Add($"{unit} {field} {from}->{to}");
            }
            foreach (var faction in data.Factions)
            {
                int prevBase = 0, prevUpgrade = 0;
                foreach (var line in faction.Lines.OrderBy(l => l.Tier))
                {
                    if (LockedCosts.TryGetValue(line.Base.Name, out int locked)) Set(line.Base.Name, "cost", locked);
                    if (LockedCosts.TryGetValue(line.Upgrade.Name, out int lockedUp)) Set(line.Upgrade.Name, "cost", lockedUp);
                    int baseCost = UnitsJson.Get(json, line.Base.Name, "cost");
                    if (StrictlyIncreasingCosts && baseCost <= prevBase) Set(line.Base.Name, "cost", baseCost = prevBase + 1);
                    int minUpgrade = UpgradeCostAtLeastBasePlusTier ? baseCost + line.Tier : baseCost + 1;
                    if (StrictlyIncreasingCosts) minUpgrade = Math.Max(minUpgrade, prevUpgrade + 1);
                    int upgradeCost = UnitsJson.Get(json, line.Upgrade.Name, "cost");
                    if (upgradeCost < minUpgrade) Set(line.Upgrade.Name, "cost", upgradeCost = minUpgrade);
                    prevBase = baseCost;
                    prevUpgrade = upgradeCost;
                }
            }
            foreach (var line in data.Factions.SelectMany(f => f.Lines))
            {
                if (BuildingAtLeastTier)
                {
                    foreach (var u in new[] { line.Base, line.Upgrade })
                    {
                        if (u.Tier == 1 && !u.IsUpgrade) continue; // owned from the start
                        int b = UnitsJson.Get(json, u.Name, "building");
                        if (b < MinBuilding(u)) Set(u.Name, "building", MinBuilding(u));
                    }
                }
            }
            return (json, changes);
        }

        /// <summary>Problems with <paramref name="json"/> under these rules (empty = valid).</summary>
        public List<string> Violations(string json)
        {
            var problems = new List<string>();
            var data = GameData.FromJson(json);
            foreach (var line in data.Factions.SelectMany(f => f.Lines))
            {
                foreach (var u in new[] { line.Base, line.Upgrade })
                {
                    if (LockedCosts.TryGetValue(u.Name, out int c) && u.Cost != c) problems.Add($"{u.Name} cost must be {c}");
                    if (u.Health < 1) problems.Add($"{u.Name} health below 1");
                    if (BuildingAtLeastTier && !(u.Tier == 1 && !u.IsUpgrade))
                    {
                        int b = u.IsUpgrade ? line.UpgradeBuildingCost : line.BuildingCost;
                        if (b < MinBuilding(u)) problems.Add($"{u.Name} building {b} < {MinBuilding(u)}");
                    }
                }
                if (UpgradeCostAtLeastBasePlusTier && line.Upgrade.Cost - line.Base.Cost < line.Tier)
                    problems.Add($"{line.Upgrade.Name} must cost at least {line.Base.Name} + {line.Tier}");
            }
            if (StrictlyIncreasingCosts)
                foreach (var f in data.Factions)
                {
                    var lines = f.Lines.OrderBy(l => l.Tier).ToList();
                    for (int i = 1; i < lines.Count; i++)
                    {
                        if (lines[i].Base.Cost <= lines[i - 1].Base.Cost) problems.Add($"{lines[i].Base.Name} must cost more than {lines[i - 1].Base.Name}");
                        if (lines[i].Upgrade.Cost <= lines[i - 1].Upgrade.Cost) problems.Add($"{lines[i].Upgrade.Name} must cost more than {lines[i - 1].Upgrade.Name}");
                    }
                }
            return problems;
        }
    }
}