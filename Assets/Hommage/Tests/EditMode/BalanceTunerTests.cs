using System.IO;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class BalanceTunerTests
    {
        const string Sample =
            "{ \"name\": \"Alpha\",  \"cost\": 2, \"building\": 3, \"attack\": 1 },\n" +
            "{ \"name\": \"Alpha Prime\", \"cost\": 5,  \"building\": 6, \"attack\": 1 }";

        [Test]
        public void UnitsJson_GetAndSet_TouchOnlyTheNamedUnitAndField()
        {
            Assert.That(UnitsJson.Get(Sample, "Alpha", "cost"), Is.EqualTo(2));
            Assert.That(UnitsJson.Get(Sample, "Alpha", "building"), Is.EqualTo(3));
            Assert.That(UnitsJson.Get(Sample, "Alpha Prime", "building"), Is.EqualTo(6));

            string s = UnitsJson.Set(Sample, "Alpha", "building", 4);
            Assert.That(UnitsJson.Get(s, "Alpha", "building"), Is.EqualTo(4));
            Assert.That(UnitsJson.Get(s, "Alpha", "cost"), Is.EqualTo(2));
            Assert.That(UnitsJson.Get(s, "Alpha Prime", "building"), Is.EqualTo(6), "a name that starts the same is untouched");
            Assert.That(s.Replace("\"building\": 4", "\"building\": 3"), Is.EqualTo(Sample), "nothing else changes");

            Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => UnitsJson.Get(Sample, "Beta", "cost"));
        }

        [Test]
        public void Critique_GivesOneSafeVerdictPerUnit()
        {
            string json = File.ReadAllText(FindUnits());
            var stats = BalanceTuner.Run(json, 5, 1);
            var verdicts = BalanceTuner.Critique(stats, json);
            Assert.That(verdicts.Count, Is.EqualTo(GameData.FromJson(json).Factions.Sum(f => f.Units.Count())));
            foreach (var v in verdicts.Where(v => v.Actionable))
            {
                Assert.That(System.Math.Abs(v.To - v.From), Is.EqualTo(1), v.Change);
                Assert.That(v.To, Is.GreaterThanOrEqualTo(1), v.Change);
                if (v.Lever == "building") Assert.That(v.Unit.Tier == 1 && !v.Unit.IsUpgrade, Is.False, "T1 base building is free: " + v.Change);
                // Applying it must keep the data valid.
                var data = GameData.FromJson(UnitsJson.Set(json, v.Unit.Name, v.Lever, v.To));
                foreach (var line in data.Factions.SelectMany(f => f.Lines))
                    Assert.That(line.Upgrade.Cost, Is.GreaterThan(line.Base.Cost), v.Change);
            }
            // Massive verdicts use the cost lever, moderate ones the building lever.
            foreach (var v in verdicts.Where(v => v.Actionable))
                Assert.That(v.Lever, Is.EqualTo(v.Adjusted >= 1.5 || v.Adjusted < 0.67 ? "cost" : "building"), v.Change);
        }

        [Test]
        public void ObjectiveIsTheWorstCrossFactionMatchup()
        {
            string json = File.ReadAllText(FindUnits());
            var stats = BalanceTuner.Run(json, 10, 3);
            var (worst, spread) = BalanceTuner.Objective(stats);
            var rates = BalanceTuner.CrossMatchups(stats).ToList();
            int nf = GameData.FromJson(json).Factions.Count;
            Assert.That(rates.Count, Is.EqualTo(nf * (nf - 1) / 2));
            Assert.That(worst, Is.EqualTo(rates.Max(r => System.Math.Max(r.rate, 1 - r.rate))));
            Assert.That(worst, Is.InRange(0.5, 1.0));
            Assert.That(spread, Is.InRange(0.0, 0.5));
        }

        static string FindUnits()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), System.AppContext.BaseDirectory })
                for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                {
                    string p = Path.Combine(d.FullName, "Assets/Hommage/Data/units.json");
                    if (File.Exists(p)) return p;
                }
            throw new FileNotFoundException("units.json");
        }
    }

    public class TuningRulesTests
    {
        static string Json() => File.ReadAllText(FindUnitsJson());

        static string FindUnitsJson()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), System.AppContext.BaseDirectory })
                for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                {
                    string p = Path.Combine(d.FullName, "Assets/Hommage/Tests/EditMode/Fixtures/units-rules.json");
                    if (File.Exists(p)) return p;
                }
            throw new FileNotFoundException("units-rules.json");
        }

        static string WithBuildings(string json)
        {
            // The frozen fixture has no "building" fields; give every unit building = cost so the tuner can edit it.
            return System.Text.RegularExpressions.Regex.Replace(json, "(\"cost\":\\s*(\\d+))", "$1, \"building\": $2");
        }

        [Test]
        public void Strict_UpgradeCanBeCheaperOnlyDownToBasePlusTier()
        {
            var rules = TuningRules.Strict;
            string json = rules.Normalize(WithBuildings(Json())).json;
            // Pikeman 5 vs Spearman 3: may drop to 4, not to 3.
            Assert.That(rules.Violations(UnitsJson.Set(json, "Pikeman", "cost", 4)), Is.Empty);
            Assert.That(rules.Violations(UnitsJson.Set(json, "Pikeman", "cost", 3)), Is.Not.Empty);
        }

        [Test]
        public void Strict_CostsMustRiseWithTier()
        {
            var rules = TuningRules.Strict;
            string json = rules.Normalize(WithBuildings(Json())).json;
            Assert.That(rules.Violations(json), Is.Empty);
            // Ogre 5 -> Cave Troll 6 in the frozen list: making the Cave Troll 5 breaks the base-unit chain.
            var broken = rules.Violations(UnitsJson.Set(json, "Cave Troll", "cost", UnitsJson.Get(json, "Ogre", "cost")));
            Assert.That(broken, Has.Some.Contains("Cave Troll must cost more than Ogre"));
            // Normalize repairs it by raising the later unit.
            var (fixedJson, changes) = rules.Normalize(UnitsJson.Set(json, "Cave Troll", "cost", UnitsJson.Get(json, "Ogre", "cost")));
            Assert.That(rules.Violations(fixedJson), Is.Empty);
            Assert.That(changes, Has.Some.StartsWith("Cave Troll cost"));
        }

        [Test]
        public void UnitsJson_TryGetReportsMissingFields()
        {
            const string s = "{ \"name\": \"Spearman\", \"cost\": 3, \"attack\": 1, \"health\": 2 }";
            Assert.That(UnitsJson.TryGet(s, "Spearman", "building", out _), Is.False);
            Assert.That(UnitsJson.TryGet(s, "Spearman", "cost", out int c) && c == 3, Is.True);
        }

        [Test]
        public void UnitsJson_EditsAnyFieldOfTheRightUnitOnly()
        {
            string json = WithBuildings(Json());
            string s = UnitsJson.Set(json, "Pikeman", "health", 7);
            Assert.That(UnitsJson.Get(s, "Pikeman", "health"), Is.EqualTo(7));
            Assert.That(UnitsJson.Get(s, "Spearman", "health"), Is.EqualTo(2));
            Assert.That(GameData.FromJson(s).Unit("Pikeman").Health, Is.EqualTo(7));
        }

        [Test]
        public void Strict_NormalizeEnforcesEveryRule()
        {
            var rules = TuningRules.Strict;
            string json = WithBuildings(Json());
            Assert.That(rules.Violations(json), Is.Not.Empty);
            var (fixedJson, changes) = rules.Normalize(json);
            Assert.That(rules.Violations(fixedJson), Is.Empty, string.Join("; ", rules.Violations(fixedJson)));
            var d = GameData.FromJson(fixedJson);
            Assert.That(d.Unit("Spearman").Cost, Is.EqualTo(3));
            Assert.That(d.Unit("Woodsman").Cost, Is.EqualTo(2));
            Assert.That(d.Unit("Grunt").Cost, Is.EqualTo(3));
            Assert.That(d.Unit("Pikeman").Cost, Is.EqualTo(5));         // 5 >= 3 + 1 already: "at least", so unchanged
            Assert.That(d.Unit("Paladin").Cost, Is.EqualTo(15));        // 15 >= 9 + 5
            foreach (var line in d.Factions.SelectMany(f => f.Lines))
                Assert.That(line.Upgrade.Cost - line.Base.Cost, Is.GreaterThanOrEqualTo(line.Tier), line.Upgrade.Name);
            Assert.That(d.Faction("Humans").LineForTier(2).UpgradeBuildingCost, Is.GreaterThanOrEqualTo(3));
            Assert.That(changes, Is.Not.Empty);
        }

        [Test]
        public void Strict_VerdictsRespectTheRules()
        {
            var rules = TuningRules.Strict;
            string json = rules.Normalize(WithBuildings(Json())).json;
            var stats = BalanceTuner.Run(json, 5, 1);
            var verdicts = BalanceTuner.Critique(stats, json, rules);
            foreach (var v in verdicts.Where(v => v.Actionable))
            {
                string after = v.Apply(json);
                Assert.That(rules.Violations(after), Is.Empty, v.Change + ": " + string.Join("; ", rules.Violations(after)));
                Assert.That(v.Edits.All(e => System.Math.Abs(e.to - e.from) == 1), Is.True, v.Change);
                Assert.That(v.Edits.Any(e => e.field == "cost" && rules.LockedCosts.ContainsKey(e.unit)), Is.False, "locked costs never change: " + v.Change);
            }
        }

        [Test]
        public void Strict_BlockedChangesFallBackToHealth()
        {
            // Force every verdict to "massive" by judging a tiny run; locked and upgrade units must use health.
            var rules = TuningRules.Strict;
            string json = rules.Normalize(WithBuildings(Json())).json;
            var verdicts = BalanceTuner.Critique(BalanceTuner.Run(json, 5, 2), json, rules);
            foreach (var v in verdicts.Where(v => v.Actionable && rules.LockedCosts.ContainsKey(v.Unit.Name)))
                Assert.That(v.Lever, Is.Not.EqualTo("cost"), v.Change);
        }
    }
}
