using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Hommage.Core.Sim
{
    /// <summary>Writes a batch run as report.html (from a template) plus CSV files.</summary>
    public static class Report
    {
        public const string DataPlaceholder = "/*__REPORT_DATA__*/null";

        /// <summary>Writes report.html, data.json and the CSVs into <paramref name="folder"/>. Returns the report path.</summary>
        public static string WriteAll(BatchStats stats, string template, string folder, DateTime when)
        {
            Directory.CreateDirectory(folder);
            string json = ToJson(stats, when);
            File.WriteAllText(Path.Combine(folder, "data.json"), json);
            if (!template.Contains(DataPlaceholder)) throw new ArgumentException("Report template is missing " + DataPlaceholder);
            string html = template.Replace(DataPlaceholder, json.Replace("</", "<\\/"));
            string reportPath = Path.Combine(folder, "report.html");
            File.WriteAllText(reportPath, html);
            foreach (var kv in Csvs(stats)) File.WriteAllText(Path.Combine(folder, kv.Key), kv.Value);
            return reportPath;
        }

        // ---------------- JSON ----------------

        public static string ToJson(BatchStats s, DateTime when)
        {
            var root = new Dictionary<string, object>
            {
                ["generated"] = when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                ["config"] = new Dictionary<string, object>
                {
                    ["gamesPerPairing"] = s.Config.GamesPerPairing,
                    ["seed"] = s.Config.Seed.ToString(CultureInfo.InvariantCulture),
                    ["income"] = s.Config.Income.ToString(),
                    ["incomeMin"] = s.Config.IncomeMin,  // shown in the report header
                    ["incomeMax"] = s.Config.IncomeMax,
                    ["controllerA"] = s.Config.ControllerA().Name,
                    ["controllerB"] = s.Config.ControllerB().Name,
                    ["cancelled"] = s.Cancelled,
                },
                ["factions"] = s.FactionNames.ToList<object>(),
                ["games"] = s.Games,
                ["fights"] = s.Fights,
                ["fightsDecisive"] = s.FightsDecisive,
                ["fightsWonByFirst"] = s.FightsWonByFirst,
                ["fightEnds"] = s.FightEnds.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value),
                ["gameEnds"] = s.GameEnds.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value),
                ["matchups"] = s.Matchups.Select(m => (object)new Dictionary<string, object>
                {
                    ["a"] = m.A, ["b"] = m.B, ["games"] = m.Games, ["winsA"] = m.WinsA, ["winsB"] = m.WinsB,
                    ["draws"] = m.RoundLimitDraws, ["rounds"] = m.Rounds,
                    ["minRounds"] = m.Games > 0 ? m.MinRounds : 0, ["maxRounds"] = m.MaxRounds,
                    ["fights"] = m.Fights, ["activations"] = m.FightActivations,
                }).ToList(),
                ["factionStats"] = s.Factions.Values.Select(f => (object)new Dictionary<string, object>
                {
                    ["name"] = f.Name, ["games"] = f.Games, ["gamesVsOthers"] = f.GamesVsOthers, ["winsVsOthers"] = f.WinsVsOthers,
                    ["fights"] = f.Fights, ["fightWins"] = f.FightWins, ["fightDraws"] = f.FightDraws,
                    ["fightsFirst"] = f.FightsFirst, ["fightsFirstDecisive"] = f.FightsFirstDecisive, ["fightsFirstWon"] = f.FightsFirstWon,
                    ["rounds"] = f.Rounds,
                }).ToList(),
                ["curves"] = s.Curves.ToDictionary(kv => kv.Key, kv => (object)kv.Value.Select((p, round) => (object)new Dictionary<string, object>
                {
                    ["round"] = round, ["n"] = p.Samples,
                    ["gold"] = Avg(p.Gold, p.Samples), ["armyValue"] = Avg(p.ArmyValue, p.Samples),
                    ["armySize"] = Avg(p.ArmySize, p.Samples), ["points"] = Avg(p.Points, p.Samples),
                }).Skip(1).ToList()),
                ["buildings"] = s.Buildings.Select(b => (object)new Dictionary<string, object>
                {
                    ["faction"] = b.Faction, ["key"] = b.Key, ["name"] = b.Name, ["tier"] = b.Tier, ["upgrade"] = b.Upgrade,
                    ["games"] = b.Games, ["built"] = b.Built, ["avgRound"] = Avg(b.BuiltRoundSum, b.Built),
                    ["byRound"] = BatchStats.RoundBuckets.Select(k => (object)new Dictionary<string, object>
                    {
                        ["bucket"] = k, ["games"] = b.ByRound[k][0], ["wins"] = b.ByRound[k][1],
                    }).ToList(),
                }).ToList(),
                ["units"] = s.Units.Select(u => (object)new Dictionary<string, object>
                {
                    ["name"] = u.Def.Name, ["faction"] = u.Def.Faction, ["tier"] = u.Def.TierLabel, ["cost"] = u.Def.Cost,
                    ["stats"] = u.Def.StatText,
                    ["gamesOfFaction"] = u.GamesOfFaction, ["gamesAcquired"] = u.GamesAcquired,
                    ["avgAcquiredRound"] = Avg(u.AcquiredRoundSum, u.GamesAcquired),
                    ["bought"] = u.Bought, ["upgradedInto"] = u.UpgradedInto,
                    ["fielded"] = u.Fielded, ["survived"] = u.Survived, ["kills"] = u.Kills, ["damage"] = u.Damage, ["damageTaken"] = u.DamageTaken, ["healing"] = u.Healing,
                    ["fieldedScore"] = u.FieldedFightScore,
                    ["afterScore"] = u.AfterScore, ["afterFights"] = u.AfterFights,
                    ["beforeScore"] = u.BeforeScore, ["beforeFights"] = u.BeforeFights,
                }).ToList(),
            };
            var sb = new StringBuilder();
            WriteJson(sb, root);
            return sb.ToString();
        }

        static double Avg(long sum, long n) => n == 0 ? 0 : Math.Round((double)sum / n, 3);

        static void WriteJson(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string str: WriteString(sb, str); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object> dict:
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, kv.Key);
                        sb.Append(':');
                        WriteJson(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                case IEnumerable list:
                    sb.Append('[');
                    bool firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        WriteJson(sb, item);
                    }
                    sb.Append(']');
                    break;
                default: WriteString(sb, Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            }
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------------- CSV ----------------

        public static Dictionary<string, string> Csvs(BatchStats s)
        {
            var files = new Dictionary<string, string>();

            var m = new Csv("faction_a", "faction_b", "games", "wins_a", "wins_b", "round_limit_draws", "win_rate_a", "avg_rounds", "min_rounds", "max_rounds", "avg_fight_activations");
            foreach (var x in s.Matchups)
                m.Row(x.A, x.B, x.Games, x.WinsA, x.WinsB, x.RoundLimitDraws, Rate(x.WinsA, x.Games), Ratio(x.Rounds, x.Games),
                    x.Games > 0 ? x.MinRounds : 0, x.MaxRounds, Ratio(x.FightActivations, x.Fights));
            files["matchups.csv"] = m.ToString();

            var f = new Csv("faction", "games", "games_vs_others", "win_rate_vs_others", "fight_win_rate", "fight_draw_rate", "first_player_fight_win_rate", "avg_rounds");
            foreach (var x in s.Factions.Values)
                f.Row(x.Name, x.Games, x.GamesVsOthers, Rate(x.WinsVsOthers, x.GamesVsOthers), Rate(x.FightWins, x.Fights),
                    Rate(x.FightDraws, x.Fights), Rate(x.FightsFirstWon, x.FightsFirstDecisive), Ratio(x.Rounds, x.Games));
            files["factions.csv"] = f.ToString();

            var c = new Csv("faction", "round", "samples", "avg_unspent_gold", "avg_army_value", "avg_army_size", "avg_points");
            foreach (var kv in s.Curves)
                for (int r = 1; r < kv.Value.Count; r++)
                {
                    var p = kv.Value[r];
                    c.Row(kv.Key, r, p.Samples, Ratio(p.Gold, p.Samples), Ratio(p.ArmyValue, p.Samples), Ratio(p.ArmySize, p.Samples), Ratio(p.Points, p.Samples));
                }
            files["rounds.csv"] = c.ToString();

            var bh = new List<string> { "faction", "building", "unit", "games", "built_rate", "avg_round_built" };
            foreach (var bucket in BatchStats.RoundBuckets) { bh.Add("games_" + bucket); bh.Add("win_rate_" + bucket); }
            var b = new Csv(bh.ToArray());
            foreach (var x in s.Buildings)
            {
                var row = new List<object> { x.Faction, x.Key, x.Name, x.Games, Rate(x.Built, x.Games), Ratio(x.BuiltRoundSum, x.Built) };
                foreach (var bucket in BatchStats.RoundBuckets) { row.Add(x.ByRound[bucket][0]); row.Add(Rate(x.ByRound[bucket][1], x.ByRound[bucket][0])); }
                b.Row(row.ToArray());
            }
            files["buildings.csv"] = b.ToString();

            var u = new Csv("faction", "tier", "unit", "cost", "acquired_rate", "avg_round_acquired", "bought", "upgraded_into",
                "fielded", "kills_per_fight", "damage_per_fight", "damage_taken_per_fight", "healing_per_fight", "revives_per_fight", "survival_rate", "fight_score_when_fielded",
                "score_3_fights_before", "score_3_fights_after");
            foreach (var x in s.Units)
                u.Row(x.Def.Faction, x.Def.TierLabel, x.Def.Name, x.Def.Cost, Rate(x.GamesAcquired, x.GamesOfFaction), Ratio(x.AcquiredRoundSum, x.GamesAcquired),
                    x.Bought, x.UpgradedInto, x.Fielded, Ratio(x.Kills, x.Fielded), Ratio(x.Damage, x.Fielded), Ratio(x.DamageTaken, x.Fielded), Ratio(x.Healing, x.Fielded), Ratio(x.Revives, x.Fielded), Rate(x.Survived, x.Fielded),
                    Rate(x.FieldedFightScore, x.Fielded), Rate(x.BeforeScore, x.BeforeFights), Rate(x.AfterScore, x.AfterFights));
            files["units.csv"] = u.ToString();
            if (s.Mercenaries.Any(x => x.Fielded > 0))
            {
                var mc = new Csv("tier", "mercenary", "cost", "fielded", "kills_per_fight", "damage_per_fight", "damage_taken_per_fight", "healing_per_fight", "survival_rate", "fight_score_when_fielded");
                foreach (var x in s.Mercenaries)
                    mc.Row(x.Def.TierLabel, x.Def.Name, x.Def.Cost, x.Fielded, Ratio(x.Kills, x.Fielded), Ratio(x.Damage, x.Fielded), Ratio(x.DamageTaken, x.Fielded), Ratio(x.Healing, x.Fielded), Rate(x.Survived, x.Fielded), Rate(x.FieldedFightScore, x.Fielded));
                files["mercenaries.csv"] = mc.ToString();
            }

            var uv = new Csv("faction", "tier", "unit", "cost", "opponent", "fielded", "kills_per_fight", "damage_per_fight",
                "damage_taken_per_fight", "healing_per_fight", "survival_rate", "fight_score_when_fielded");
            foreach (var x in s.UnitsVs.OrderBy(x => x.Def.Faction).ThenBy(x => x.Def.TierRank).ThenBy(x => x.Opponent))
                uv.Row(x.Def.Faction, x.Def.TierLabel, x.Def.Name, x.Def.Cost, x.Opponent, x.Fielded, Ratio(x.Kills, x.Fielded),
                    Ratio(x.Damage, x.Fielded), Ratio(x.DamageTaken, x.Fielded), Ratio(x.Healing, x.Fielded),
                    Rate(x.Survived, x.Fielded), Rate(x.FieldedFightScore, x.Fielded));
            files["units_by_opponent.csv"] = uv.ToString();

            // Heroes and items (only when the games used them). Items: picks are random, so taken vs passed is a crude effect.
            if (s.Heroes.Count > 0)
            {
                var h = new Csv("faction", "hero", "games_vs_others", "win_rate_vs_others");
                foreach (var x in s.Heroes.OrderBy(x => x.Faction).ThenBy(x => x.Hero)) h.Row(x.Faction, x.Hero, x.Games, Rate(x.Wins, x.Games));
                files["heroes.csv"] = h.ToString();
                var hv = new Csv("hero", "opponent", "games", "win_rate");
                foreach (var x in s.HeroesVs.OrderBy(x => x.Hero).ThenBy(x => x.Faction)) hv.Row(x.Hero, x.Faction, x.Games, Rate(x.Wins, x.Games));
                files["heroes_vs.csv"] = hv.ToString();
                var hh = new Csv("hero", "opponent_hero", "games", "win_rate");
                foreach (var x in s.HeroesVsHeroes.OrderBy(x => x.Hero).ThenBy(x => x.Faction)) hh.Row(x.Hero, x.Faction, x.Games, Rate(x.Wins, x.Games));
                files["heroes_vs_heroes.csv"] = hh.ToString();
            }
            if (s.ItemStats.Count > 0)
            {
                var it = new Csv("faction", "tier", "item", "offered", "taken", "win_rate_taken", "win_rate_passed", "effect");
                foreach (var x in s.ItemStats.OrderBy(x => x.Faction != "All").ThenBy(x => x.Faction).ThenBy(x => x.Tier).ThenBy(x => x.Item))
                    it.Row(x.Faction, x.Tier, x.Item, x.Offered, x.Picked, Rate(x.PickedWins, x.Picked), Rate(x.PassedWins, x.Passed),
                        x.Picked > 0 && x.Passed > 0 ? (x.PickedWins / (double)x.Picked - x.PassedWins / (double)x.Passed).ToString("0.000", CultureInfo.InvariantCulture) : "");
                files["items.csv"] = it.ToString();
            }
            if (s.Variety.Count > 0)
            {
                // Variety mechanics: offered/taken, win rate in games where it was taken vs not; battlefields by fight score.
                var vc = new Csv("kind", "faction", "name", "offered", "taken", "take_rate", "games_taken", "share_of_games", "win_rate_taken", "win_rate_not_taken", "battlefield_fights", "battlefield_fight_score", "t1_value_before");
                foreach (var x in s.Variety.OrderBy(x => x.Kind).ThenBy(x => x.Faction != "All").ThenBy(x => x.Faction).ThenBy(x => x.Name))
                {
                    var gw = s.VarietyGames.TryGetValue(x.Faction, out var t) ? t : new int[2];
                    vc.Row(x.Kind, x.Faction, x.Name, x.Offered, x.Taken, Rate(x.Taken, x.Offered), x.GamesTaken, Rate(x.GamesTaken, gw[0]),
                        Rate(x.WinsTaken, x.GamesTaken), Rate(gw[1] - x.WinsTaken, gw[0] - x.GamesTaken), x.Fights, Rate(x.FightScore, x.Fights), x.Amount > 0 ? Ratio(x.Amount, x.Fights) : "");
                }
                files["variety.csv"] = vc.ToString();
            }
            return files;
        }

        static string Rate(double num, double den) => den == 0 ? "" : (num / den).ToString("0.0000", CultureInfo.InvariantCulture);
        static string Ratio(double num, double den) => den == 0 ? "" : (num / den).ToString("0.###", CultureInfo.InvariantCulture);

        sealed class Csv
        {
            readonly StringBuilder sb = new StringBuilder();
            public Csv(params string[] header) => Row(header.Cast<object>().ToArray());
            public void Row(params object[] cells)
            {
                sb.AppendLine(string.Join(",", cells.Select(c =>
                {
                    string s = Convert.ToString(c, CultureInfo.InvariantCulture) ?? "";
                    return s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
                })));
            }
            public override string ToString() => sb.ToString();
        }
    }
}
