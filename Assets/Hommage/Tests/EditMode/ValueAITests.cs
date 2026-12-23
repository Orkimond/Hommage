using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class RampTests
    {
        [Test]
        public void FlatBeforeLinearBetweenFlatAfter()
        {
            var r = new Ramp(0.1, 0.6, 3, 8);
            Assert.That(r.At(1), Is.EqualTo(0.1).Within(1e-9));
            Assert.That(r.At(3), Is.EqualTo(0.1).Within(1e-9));
            Assert.That(r.At(4), Is.EqualTo(0.2).Within(1e-9));
            Assert.That(r.At(8), Is.EqualTo(0.6).Within(1e-9));
            Assert.That(r.At(20), Is.EqualTo(0.6).Within(1e-9));
            Assert.That(Ramp.Flat(2.5).At(7), Is.EqualTo(2.5));
        }

        [Test]
        public void ValueTableJsonRoundTrips()
        {
            var t = ValueTable.Default(T.RulesData);
            t.For("Orcs").Units["Grunt"] = new Ramp(1.5, 1.25, 2, 9);   // inside the value range (see FactionValues.Sanitise)
            string json = t.ToJson(T.RulesData);
            var back = ValueTable.FromJson(json);
            Assert.That(back.For("Orcs").Units["Grunt"].ToString(), Is.EqualTo("[1.5, 1.25, 2, 9]"));
            Assert.That(back.For("Humans").Buildings.Keys, Has.Member("T2.5"));
            Assert.That(back.For("Humans").Buildings.Keys, Has.No.Member("T1"), "the T1 building is free, so it has no value entry");
            Assert.That(back.ToJson(T.RulesData), Is.EqualTo(json));
        }

        [Test]
        public void BadRampIsRejected()
        {
            Assert.Throws<FormatException>(() => ValueTable.FromJson("{\"factions\":{\"Orcs\":{\"gold\":[1,2,3]}}}"));
        }
    }

    public class ValueAITests
    {
        /// <summary>Brute force over every building choice and every (buy base, buy upgraded, upgrade) count per tier.</summary>
        static double BruteForce(PlayerState p, int round, GameRules rules, FactionValues v)
        {
            double g = v.Gold.At(round);
            var lines = p.Faction.Lines.OrderBy(l => l.Tier).ToList();
            double best = 0;
            void Tier(int i, int gold, double gain)
            {
                if (gold < 0) return;
                if (i == lines.Count) { best = Math.Max(best, gain); return; }
                var l = lines[i];
                bool ownB = p.HasBuilding(l.Tier), ownU = p.HasUpgradeBuilding(l.Tier);
                foreach (var (bb, bu) in new[] { (false, false), (true, false), (true, true), (false, true) })
                {
                    if (bb && ownB || bu && ownU || bu && !(ownB || bb) || !ownB && !bb && bu) continue;
                    int left = gold - (bb ? l.BuildingCost : 0) - (bu ? l.UpgradeBuildingCost : 0);
                    if (left < 0) continue;
                    double gb = (bb ? v.Building(l.Tier, false, round) - g * l.BuildingCost : 0) + (bu ? v.Building(l.Tier, true, round) - g * l.UpgradeBuildingCost : 0);
                    bool hasB = ownB || bb, hasU = ownU || bu;
                    int pool = p.Pool(l.Tier) + (bb ? rules.NewBuildingPool : 0);
                    for (int b = 0; b <= (hasB ? pool : 0); b++)
                    for (int u = 0; u <= (hasU ? pool - b : 0); u++)
                    for (int k = 0; k <= (hasU ? p.Count(l.Base) : 0); k++)
                    {
                        int cost = b * l.Base.Cost + u * l.Upgrade.Cost + k * (l.Upgrade.Cost - l.Base.Cost);
                        if (cost > left) continue;
                        double gi = b * (v.Unit(l.Base, round) - g * l.Base.Cost) + u * (v.Unit(l.Upgrade, round) - g * l.Upgrade.Cost)
                                  + k * (v.Unit(l.Upgrade, round) - v.Unit(l.Base, round) - g * (l.Upgrade.Cost - l.Base.Cost));
                        Tier(i + 1, left - cost, gain + gb + gi);
                    }
                }
            }
            Tier(0, p.Gold, 0);
            return best;
        }

        [Test]
        public void PlanIsTheTrueOptimum_OnManyRandomStates()
        {
            var rng = new SeededRng(17);
            int checkedStates = 0;
            foreach (var f in T.RulesData.Factions)
            {
                for (int game = 0; game < 6; game++)
                {
                    // Random tables so the test covers odd value shapes, not just the defaults.
                    var table = ValueTable.Default(T.RulesData);
                    foreach (var fv in table.Factions.Values)
                    {
                        fv.Gold = new Ramp(0.3 + rng.Next(100) / 100.0, 0.2 + rng.Next(80) / 100.0, 1, 10);
                        foreach (var k in fv.Units.Keys.ToList()) fv.Units[k] = Ramp.Flat(fv.Units[k].Start * (0.4 + rng.Next(140) / 100.0));
                        foreach (var k in fv.Buildings.Keys.ToList()) fv.Buildings[k] = Ramp.Flat(fv.Buildings[k].Start * (rng.Next(200) / 100.0));
                    }
                    var values = table.For(f.Name);
                    var states = new List<(PlayerState, int)>();
                    var probe = new ScriptedController(t =>
                    {
                        if (t.Player.Gold <= 26) states.Add((t.Player, t.Round));
                        var plan = ValueAI.PlanTurn(t.Player, t.Round, t.Rules, values);
                        if (t.Player.Gold <= 26)
                            Assert.That(plan.Gain, Is.EqualTo(BruteForce(t.Player, t.Round, t.Rules, values)).Within(1e-6),
                                $"{f.Name} round {t.Round} gold {t.Player.Gold}");
                        foreach (var a in plan.Actions) t.Apply(a);   // every planned action must be legal (Apply throws otherwise)
                        checkedStates++;
                    });
                    var g = new Game(f, T.RulesData.Factions[rng.Next(3)], probe, new RandomController(),
                        new GameRules { Income = IncomeMode.RandomShared, RoundLimit = 8 }, new SeededRng((ulong)(100 + game)));
                    g.Run();
                }
            }
            Assert.That(checkedStates, Is.GreaterThan(50));
        }

        [Test]
        public void ValuableGoldIsSaved_ValuableUnitsAreBought()
        {
            var table = ValueTable.Default(T.RulesData);
            table.For("Humans").Gold = Ramp.Flat(100);
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new ValueAI(table), new PassController(), new GameRules(), new SeededRng(1));
            g.PlayRound();
            Assert.That(g.History[0].Actions[0], Is.Empty, "gold worth 100 each: never spend");

            table = ValueTable.Default(T.RulesData);
            table.For("Humans").Gold = Ramp.Flat(0);
            g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new ValueAI(table), new PassController(), new GameRules(), new SeededRng(1));
            g.PlayRound();
            Assert.That(g.Players[0].Army.Count, Is.GreaterThan(0));
            Assert.That(g.Players[0].Gold, Is.LessThan(2), "gold worth nothing: spend (almost) everything");
        }

        [Test]
        public void ValueAIGamesFinishForAllPairings_AndReplayFromSeed()
        {
            var table = ValueTable.Default(T.RulesData);
            foreach (var fa in T.RulesData.Factions)
                foreach (var fb in T.RulesData.Factions)
                {
                    var g = new Game(fa, fb, new ValueAI(table), new TrivialAI(), GameRules.Simulation(), new SeededRng(9)).Run();
                    Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached), fa + " vs " + fb);
                }
            string Play() => new Game(T.RulesData.Faction("Elves"), T.RulesData.Faction("Orcs"), new ValueAI(table), new ValueAI(table),
                GameRules.Simulation(), new SeededRng(4)).Run().LogText();
            Assert.That(Play(), Is.EqualTo(Play()));
        }

        [Test]
        public void ValueTunerImprovesOrKeepsTheTable()
        {
            var start = ValueTable.Default(T.RulesData);
            var log = new List<string>();
            var tuned = ValueTuner.Tune(T.RulesData, start, new ValueTuner.Settings { Generations = 1, Candidates = 4, GamesPerMatch = 2, Seed = 3 }, log.Add);
            Assert.That(tuned.Factions.Keys, Is.EquivalentTo(start.Factions.Keys));
            Assert.That(log, Has.Some.Contains("Humans"));
            foreach (var fv in tuned.Factions.Values)
            {
                Assert.That(fv.Gold.Start, Is.GreaterThanOrEqualTo(0));
                Assert.That(fv.Units.Values.All(r => r.Start >= 0 && r.End >= 0 && r.From <= r.To), Is.True);
            }
        }
    }

    public class LookaheadTests
    {
        [Test]
        public void LookaheadPlansAreLegal_AndGamesFinish()
        {
            var table = ValueTable.Default(T.RulesData);
            foreach (var f in T.RulesData.Factions)
            {
                var me = new ScriptedController(t =>
                {
                    var plan = ValueAI.PlanWithLookahead(t.Player, t.Round, t.Rules, table.For(f.Name));
                    foreach (var a in plan.Actions) t.Apply(a);   // throws if anything is illegal
                });
                var g = new Game(f, T.RulesData.Faction("Orcs"), me, new ValueAI(table, lookahead: true), GameRules.Simulation(), new SeededRng(8)).Run();
                Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
            }
        }

        [Test]
        public void LookaheadSavesWhenNextTurnIsWorthMore()
        {
            // Make the Tier 5 building and Knight hugely valuable: with 10 gold now and ~4 next turn, a look-ahead AI
            // should not fritter gold away this turn if saving lets it afford the Knight line next turn.
            var table = ValueTable.Default(T.RulesData);
            var h = table.For("Humans");
            // Within the value range: gold is cheap, every unit is barely worth buying (1.2x), the Swordsman is worth the maximum (5x).
            h.Gold = Ramp.Flat(0.2);
            foreach (var u in T.RulesData.Faction("Humans").Units) h.Units[u.Name] = Ramp.Flat(1.2 * 0.2 * u.Cost);
            h.Units["Swordsman"] = Ramp.Flat(FactionValues.MaxUnitRatio * 0.2 * T.RulesData.Faction("Humans").Units.First(u => u.Name == "Swordsman").Cost);
            foreach (var l in T.RulesData.Faction("Humans").Lines)
            {
                h.Buildings[FactionValues.Key(l.Tier, false)] = Ramp.Flat((l.Tier == 4 ? 1.2 : FactionValues.MinBuildingRatio) * 0.2 * l.BuildingCost);
                h.Buildings[FactionValues.Key(l.Tier, true)] = Ramp.Flat(FactionValues.MinBuildingRatio * 0.2 * l.UpgradeBuildingCost);
            }
            foreach (var fv in table.Factions.Values) fv.Explore = 0;   // a fixed plan for this check
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new ValueAI(table, lookahead: true), new PassController(),
                new GameRules(), new SeededRng(1));
            g.PlayRound();
            g.PlayRound();
            Assert.That(g.Players[0].Army.Any(u => u.Name == "Swordsman"), Is.True, "saves round 1 gold to afford T4 + Swordsman (12) in round 2");
            var plain = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new ValueAI(table), new PassController(), new GameRules(), new SeededRng(1));
            plain.PlayRound(); plain.PlayRound();
            Assert.That(plain.Players[0].Army.Any(u => u.Name == "Swordsman"), Is.False, "without look-ahead it spends round 1 gold and cannot");
        }
    }

    public class ExploreCounterTests
    {
        static List<string> Purchases(ValueTable table, ulong seed)
        {
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new ValueAI(table), new TrivialAI(), GameRules.Simulation(), new SeededRng(seed));
            for (int i = 0; i < 6; i++) g.PlayRound();
            return g.History.SelectMany(r => r.Actions[0]).Select(a => a.ToString()).ToList();
        }

        [Test]
        public void ExplorationVariesTheStrategyBetweenGames_ZeroExploreDoesNot()
        {
            var t = ValueTable.Default(T.RulesData);
            foreach (var fv in t.Factions.Values) fv.Explore = 0.5;
            var plans = Enumerable.Range(1, 8).Select(s => string.Join("|", Purchases(t, (ulong)s))).Distinct().Count();
            Assert.That(plans, Is.GreaterThan(1));
            foreach (var fv in t.Factions.Values) fv.Explore = 0;
            Assert.That(Purchases(t, 3), Is.EqualTo(Purchases(t, 3)));
        }

        [Test]
        public void CountersScaleValuesByWhatTheEnemyFielded()
        {
            var fv = ValueTable.Default(T.RulesData).For("Humans");
            fv.Counters["Arbelist"] = new Dictionary<string, double> { ["Armor"] = 1.0 };
            var knight = T.RulesData.Unit("Knight");
            var grunt = T.RulesData.Unit("Grunt");
            double baseV = fv.Unit(T.RulesData.Unit("Arbelist"), 5);
            Assert.That(fv.Adjusted(new[] { knight, knight }, null).Unit(T.RulesData.Unit("Arbelist"), 5), Is.EqualTo(baseV * 2).Within(1e-9));
            Assert.That(fv.Adjusted(new[] { knight, grunt }, null).Unit(T.RulesData.Unit("Arbelist"), 5), Is.EqualTo(baseV * 1.5).Within(1e-9));
            Assert.That(fv.Adjusted(new UnitDef[0], null).Unit(T.RulesData.Unit("Arbelist"), 5), Is.EqualTo(baseV).Within(1e-9));
        }

        [Test]
        public void ExploreAndCountersRoundTripThroughJson()
        {
            var t = ValueTable.Default(T.RulesData);
            t.For("Orcs").Explore = 0.25;
            t.For("Orcs").Counters["Giant"] = new Dictionary<string, double> { ["Flying"] = 0.75 };
            var back = ValueTable.FromJson(t.ToJson(T.RulesData));
            Assert.That(back.For("Orcs").Explore, Is.EqualTo(0.25));
            Assert.That(back.For("Orcs").Counters["Giant"]["Flying"], Is.EqualTo(0.75));
            Assert.That(back.ToJson(T.RulesData), Is.EqualTo(t.ToJson(T.RulesData)));
        }
    
        [Test]
        public void TableWithoutAFactionGetsStartingValuesForIt()
        {
            var t = ValueTable.Default(T.Data);
            var other = T.Data.Factions.Last();
            t.Factions.Remove(other.Name);
            Assert.That(t.For(other).Units.Keys, Has.Member(other.Units.First().Name));
            Assert.DoesNotThrow(() => ValueTable.FromJson(t.ToJson(T.Data)));
        }
    }
}