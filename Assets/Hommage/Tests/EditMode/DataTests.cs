using System.Linq;
using Hommage.Core.Data;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class DataTests
    {
        [Test]
        public void LoadsThreeFactionsOfTenUnits()
        {
            var d = T.Data;
            Assert.That(d.Factions.Select(f => f.Name).Take(3).ToArray(), Is.EqualTo(new[] { "Humans", "Elves", "Orcs" }));
            foreach (var f in d.Factions)
            {
                Assert.That(f.Units.Count(), Is.EqualTo(10), f.Name);
                Assert.That(f.Lines.Select(l => l.Tier).ToArray(), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }), f.Name);
            }
        }

        [Test]
        public void ConfirmedRound2StatsParse()
        {
            var d = T.RulesData;
            Assert.That(d.Unit("Pikeman").Health, Is.EqualTo(2));
            Assert.That(d.Unit("Swordsman").Heavy, Is.EqualTo(1));
            Assert.That(d.Unit("Heavy Swordsman").Heavy, Is.EqualTo(1));
            var unicorn = d.Unit("Unicorn");
            Assert.That(unicorn.Cost, Is.EqualTo(10));
            Assert.That(unicorn.Spear && unicorn.Flying, Is.True);
            Assert.That(unicorn.Heavy, Is.EqualTo(1));
            var warg = d.Unit("Warg Rider");
            Assert.That(warg.Cost, Is.EqualTo(8));
            Assert.That(warg.Health, Is.EqualTo(3));
            Assert.That(d.Unit("Giant Warrior").Health, Is.EqualTo(8));
        }

        [Test]
        public void KeywordsParse()
        {
            var d = T.Data;
            Assert.That(d.Unit("Mountain Troll").Heavy, Is.EqualTo(1));   // Heavy 1 since 20 Dec
            Assert.That(d.Unit("Mountain Troll").Cleave, Is.True);
            Assert.That(d.Unit("Arbelist").AttackCount, Is.EqualTo(2));
            Assert.That(d.Unit("Archpriest").Heal, Is.EqualTo(2));
            Assert.That(d.Unit("Paladin").Armor, Is.EqualTo(2));
            Assert.That(d.Unit("Giant").HalfRanged, Is.True);
            Assert.That(d.Unit("Giant").Ranged, Is.False);
            Assert.That(d.Unit("Knight").Mounted && d.Unit("Knight").IgnoresProtection, Is.True);
            Assert.That(d.Unit("Dwarf").Shield, Is.True);
            Assert.That(d.Unit("Woodsman").Keywords, Is.EqualTo(new[] { "Pierce" }));   // user, 26 Dec
        }

        [Test]
        public void LinesAndBuildingCosts()
        {
            var humans = T.RulesData.Faction("Humans");
            var t2 = humans.LineForTier(2);
            Assert.That(t2.Base.Name, Is.EqualTo("Crossbowman"));
            Assert.That(t2.Upgrade.Name, Is.EqualTo("Arbelist"));
            Assert.That(t2.UpgradeCost, Is.EqualTo(4));
            Assert.That(t2.BuildingCost, Is.EqualTo(3));
            Assert.That(t2.UpgradeBuildingCost, Is.EqualTo(7));
            Assert.That(t2.Upgrade.Line, Is.SameAs(t2));
            Assert.That(t2.Upgrade.TierLabel, Is.EqualTo("2.5"));
        }

        [Test]
        public void LiveDataIsSane()
        {
            // units.json is being rebalanced, so only check what must always hold.
            foreach (var f in T.Data.Factions)
            foreach (var line in f.Lines)
            {
                Assert.That(line.Base.Cost, Is.GreaterThanOrEqualTo(1), line.Base.Name);
                Assert.That(line.Upgrade.Cost, Is.GreaterThan(line.Base.Cost), line.Upgrade.Name + " must cost more than its base");
                Assert.That(line.BuildingCost, Is.GreaterThanOrEqualTo(1), line.Base.Name + " building");
                Assert.That(line.UpgradeBuildingCost, Is.GreaterThanOrEqualTo(1), line.Upgrade.Name + " building");
                if (T.RulesData.Factions.Any(x => x.Name == f.Name))   // newer factions are not in the frozen list
                    Assert.That(line.Base.Name, Is.EqualTo(T.RulesData.Faction(f.Name).LineForTier(line.Tier).Base.Name), "unit roster unchanged");
            }
        }
        [Test]
        public void BuildingCostFallsBackToLineThenUnitCost()
        {
            const string json = "{\"factions\":[{\"name\":\"X\",\"lines\":[{\"tier\":1,\"upgradeBuildingCost\":9," +
                "\"base\":{\"name\":\"A\",\"cost\":2,\"attack\":1,\"health\":1}," +
                "\"upgrade\":{\"name\":\"B\",\"cost\":5,\"attack\":1,\"health\":1}}]}]}";
            var line = GameData.FromJson(json).Faction("X").LineForTier(1);
            Assert.That(line.BuildingCost, Is.EqualTo(2));
            Assert.That(line.UpgradeBuildingCost, Is.EqualTo(9));
        }

        [Test]
        public void UnknownKeywordIsRejected()
        {
            Assert.Throws<System.FormatException>(() => T.U("Bad", 1, 1, "Teleport"));
            Assert.Throws<System.FormatException>(() => T.U("Bad", 1, 1, "Armor"));
        }

        [Test]
        public void MalformedJsonIsRejected()
        {
            Assert.Throws<System.FormatException>(() => GameData.FromJson("{ \"factions\": [ }"));
        }
    }
}
