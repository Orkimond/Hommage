using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class SimulatorTests
    {
        static BatchStats Run(int games, ulong seed = 3) =>
            BatchRunner.Run(T.Data, new BatchConfig { GamesPerPairing = games, Seed = seed });

        [Test]
        public void CountsAddUp()
        {
            var s = Run(4);
            int nf = T.Data.Factions.Count;
            Assert.That(s.Games, Is.EqualTo(nf * nf * 4));
            Assert.That(s.Matchups.Count, Is.EqualTo(nf * nf));
            Assert.That(s.Matchups.Sum(m => m.WinsA + m.WinsB + m.RoundLimitDraws), Is.EqualTo(nf * nf * 4));
            foreach (var f in s.Factions.Values)
            {
                Assert.That(f.Games, Is.EqualTo(2 * nf * 4), f.Name);     // nf opponents x 2 seats x 4, mirror counted twice
                Assert.That(f.GamesVsOthers, Is.EqualTo(2 * (nf - 1) * 4), f.Name);
            }
            Assert.That(s.Fights, Is.EqualTo(s.Matchups.Sum(m => m.Rounds)));
            Assert.That(s.FightEnds.Values.Sum(), Is.EqualTo(s.Fights));
            Assert.That(s.FightsWonByFirst, Is.LessThanOrEqualTo(s.FightsDecisive));
            foreach (var u in s.Units)
            {
                Assert.That(u.Survived, Is.LessThanOrEqualTo(u.Fielded), u.Def.Name);
                Assert.That(u.GamesAcquired, Is.LessThanOrEqualTo(u.GamesOfFaction), u.Def.Name);
            }
            foreach (var b in s.Buildings)
                Assert.That(b.ByRound.Values.Sum(c => c[0]), Is.EqualTo(b.Games), b.Faction + " " + b.Key);
        }

        [Test]
        public void SameSeedGivesTheSameReport()
        {
            var when = new DateTime(2026, 12, 18);
            Assert.That(Report.ToJson(Run(3, 9), when), Is.EqualTo(Report.ToJson(Run(3, 9), when)));
        }

        [Test]
        public void KillsAndDamageMatchTheFightEvents()
        {
            var config = new BatchConfig { GamesPerPairing = 1 };
            config.UseAllPairings(T.Data);
            var stats = new BatchStats(T.Data, config);
            var game = new Game(T.Data.Faction("Humans"), T.Data.Faction("Orcs"), new TrivialAI(), new TrivialAI(),
                new GameRules { Income = IncomeMode.RandomShared }, new SeededRng(11)).Run();
            stats.Add(game);

            var events = game.History.SelectMany(r => r.Fight.Events).ToList();
            Assert.That(stats.Units.Sum(u => u.Kills), Is.EqualTo(events.Count(e => e.Type == FightEventType.Death)));
            long effective = events.Where(e => e.Type == FightEventType.Attack || e.Type == FightEventType.Cleave || e.Type == FightEventType.SpearStrike || e.Type == FightEventType.PairSpill)
                .Sum(e => (long)(e.Amount - Math.Max(0, -e.HealthAfter)));
            Assert.That(stats.Units.Sum(u => u.Damage), Is.EqualTo(effective));
            Assert.That(stats.Units.Sum(u => u.DamageTaken), Is.EqualTo(effective), "every point dealt is a point absorbed");
            Assert.That(stats.UnitsVs.Sum(u => u.Damage), Is.EqualTo(effective), "per-opponent split adds up");
            Assert.That(stats.UnitsVs.Sum(u => u.Kills), Is.EqualTo(stats.Units.Sum(u => u.Kills)));
            Assert.That(stats.UnitsVs.Where(u => u.Def.Faction == "Humans").All(u => u.Opponent == "Orcs"), Is.True);
            Assert.That(stats.Units.Sum(u => u.Healing), Is.EqualTo(events.Where(e => e.Type == FightEventType.Heal).Sum(e => (long)e.Amount)));
            long fielded = game.History.Sum(r => (long)(r.Armies[0].Count + r.Armies[1].Count));
            Assert.That(stats.Units.Sum(u => u.Fielded), Is.EqualTo(fielded));
        }

        [Test]
        public void BuyAndUpgradeCountsMatchActions()
        {
            var config = new BatchConfig().UseAllPairings(T.Data);
            var stats = new BatchStats(T.Data, config);
            var game = new Game(T.Data.Faction("Elves"), T.Data.Faction("Elves"), new TrivialAI(), new TrivialAI(),
                GameRules.Simulation(), new SeededRng(4)).Run();
            stats.Add(game);
            var actions = game.History.SelectMany(r => r.Actions[0].Concat(r.Actions[1])).ToList();
            Assert.That(stats.Units.Sum(u => u.Bought), Is.EqualTo(actions.Count(a => a.Kind == TurnActionKind.Buy)));
            Assert.That(stats.Units.Sum(u => u.UpgradedInto), Is.EqualTo(actions.Count(a => a.Kind == TurnActionKind.Upgrade)));
        }

        [TestCase(0, "never")]
        [TestCase(1, "1–3")]
        [TestCase(3, "1–3")]
        [TestCase(4, "4–5")]
        [TestCase(11, "10–11")]
        [TestCase(14, "12–14")]
        [TestCase(30, "15+")]
        public void RoundBuckets(int round, string bucket) => Assert.That(BatchStats.Bucket(round), Is.EqualTo(bucket));

        [Test]
        public void ReportJsonParsesAndCsvsHaveHeaders()
        {
            var s = Run(2);
            var json = Report.ToJson(s, new DateTime(2026, 12, 18));
            var root = (Dictionary<string, object>)Hommage.Core.Data.MiniJson.Parse(json);
            int nf = T.Data.Factions.Count, nu = T.Data.Factions.Sum(f => f.Units.Count());
            Assert.That(((List<object>)root["units"]).Count, Is.EqualTo(nu));
            Assert.That(((List<object>)root["matchups"]).Count, Is.EqualTo(nf * nf));
            var csvs = Report.Csvs(s);
            Assert.That(csvs.Keys, Is.EquivalentTo(new[] { "matchups.csv", "factions.csv", "rounds.csv", "buildings.csv", "units.csv", "units_by_opponent.csv" }));
            Assert.That(csvs["units.csv"].Split('\n')[0], Does.StartWith("faction,tier,unit"));
            Assert.That(csvs["units.csv"].Trim().Split('\n').Length, Is.EqualTo(nu + 1));
        }

        [Test]
        public void CancellingStopsEarly()
        {
            var s = BatchRunner.Run(T.Data, new BatchConfig { GamesPerPairing = 50 }, (done, total) => done < 20);
            Assert.That(s.Cancelled, Is.True);
            Assert.That(s.Games, Is.EqualTo(20));
        }

        // 29 Dec (faster sims): the parallel versions must give exactly the old numbers.
        [Test]
        public void BatchRunner_ParallelGivesTheSameStats()
        {
            BatchStats RunWith(int threads)
            {
                var cfg = new BatchConfig { GamesPerPairing = 2, Seed = 11, Threads = threads, ControllerA = () => new TrivialAI(), ControllerB = () => new TrivialAI() };
                return BatchRunner.Run(T.Data, cfg);
            }
            var one = RunWith(1);
            var many = RunWith(4);
            Assert.That(many.Games, Is.EqualTo(one.Games));
            Assert.That(many.Matchups.Select(m => (m.WinsA, m.WinsB, m.RoundLimitDraws, m.Rounds, m.FightActivations)),
                Is.EqualTo(one.Matchups.Select(m => (m.WinsA, m.WinsB, m.RoundLimitDraws, m.Rounds, m.FightActivations))));
        }

        [Test]
        public void TrainingScores_AllAtOnceEqualOneByOne()
        {
            var values = ValueTable.Default(T.Data);
            var f = T.Data.Factions[0];
            var opponents = new List<Func<IPlayerController>> { () => new TrivialAI(), () => new ValueAI(values) };
            var makers = new List<Func<IPlayerController>> { () => new ValueAI(values), () => new TrivialAI() };
            var all = GrandTraining.ScoreAll(T.Data, f, makers, opponents, 77, 1, (g, seat) => 0.1 * g.Round);
            for (int c = 0; c < makers.Count; c++)
                Assert.That(all[c], Is.EqualTo(GrandTraining.Score(T.Data, f, makers[c], opponents, 77, 1, (g, seat) => 0.1 * g.Round)), "candidate " + c);
            var s = new ValueTuner.Settings { GamesPerMatch = 1, Candidates = 2 };
            var cands = new List<FactionValues> { values.For(f), values.For(f).Clone() };
            var tuned = ValueTuner.ScoreAll(T.Data, values, f, cands, 5, s);
            for (int c = 0; c < cands.Count; c++)
                Assert.That(tuned[c], Is.EqualTo(ValueTuner.Score(T.Data, values, f, cands[c], 5, s)), "value candidate " + c);
        }
    }
}
