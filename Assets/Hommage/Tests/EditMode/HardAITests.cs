using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class HardAITests
    {
        static FactionDef Fac(string name) => T.Data.Factions.First(f => f.Name == name);

        static GameRules FullRules()
        {
            var rules = GameRules.Simulation();
            rules.UseHeroes = true;
            rules.UseItems = true;
            rules.UseFactionBuildings = true;
            rules.UseModifiers = true;
            rules.RoundLimit = 120;
            return rules;
        }

        [Test]
        public void ValuesAreKeptInRange()
        {
            var f = Fac("Humans");
            var table = ValueTable.Default(T.Data);
            var fv = table.Factions["Humans"];
            fv.Gold = new Ramp(1, 1, 1, 1);
            fv.Units["Heavy Swordsman"] = new Ramp(0, 0, 1, 1);
            fv.Units["Knight"] = new Ramp(10000, 10000, 1, 1);
            var got = table.For(f);   // looked up: clamped
            var hs = f.Units.First(u => u.Name == "Heavy Swordsman");
            var kn = f.Units.First(u => u.Name == "Knight");
            Assert.That(got.Units["Heavy Swordsman"].Start, Is.EqualTo(FactionValues.MinUnitRatio * hs.Cost).Within(1e-6), "0 is raised to the floor, so it can grow back");
            Assert.That(got.Units["Knight"].Start, Is.EqualTo(FactionValues.MaxUnitRatio * kn.Cost).Within(1e-6), "runaway values are capped");
            Assert.That(got.Sanitise(f), Is.EqualTo(0), "already in range");
        }

        [Test]
        public void OpeningsAreDistinctAndIncludeSaving()
        {
            var hero = Heroes.Named("Arthur");
            var list = Openings.Enumerate(Fac("Humans"), hero, Fac("Orcs"));
            Assert.That(list.Count, Is.GreaterThan(3));
            Assert.That(list.Any(o => o.Count == 0), Is.True, "saving all gold is an opening");
            Assert.That(list.Select(o => string.Join(",", o)).Distinct().Count(), Is.EqualTo(list.Count));
            foreach (var o in list)
                foreach (var code in o)
                    Assert.That(Openings.Encode(Openings.Decode(Fac("Humans"), code)), Is.EqualTo(code));
        }

        [Test]
        public void ForcedOpeningIsPlayedInRoundOne()
        {
            var opening = new List<string> { "B2", "Y:Crossbowman" };
            var ai = new NeuralAI(NeuralBrain.Zero(T.Data), ValueTable.Default(T.Data)) { Forced = opening };
            var g = new Game(Fac("Humans"), Fac("Orcs"), ai, new PassController(), FullRules(), new SeededRng(3), Heroes.Named("Arthur"), null);
            g.BeginRound();
            g.RunController(0);
            var p = g.Players[0];
            Assert.That(p.HasBuilding(2), Is.True);
            Assert.That(p.Count(Fac("Humans").Units.First(u => u.Name == "Crossbowman")), Is.EqualTo(1));
            Assert.That(p.HasBuilding(3), Is.False, "nothing beyond the opening");
        }

        [Test]
        public void BookRoundTripsAndIsUsed()
        {
            var book = new OpeningBook();
            string key = OpeningBook.Key("Arthur", "Grog");
            book.Entries[key] = new List<List<string>> { new List<string> { "B2" } };
            book.Rates[key] = new List<double> { 0.6 };
            var back = OpeningBook.FromJson(book.ToJson());
            Assert.That(back.For("Arthur", "Grog")[0], Is.EqualTo(new List<string> { "B2" }));
            Assert.That(back.Rates[key][0], Is.EqualTo(0.6).Within(1e-9));

            var ai = new NeuralAI(NeuralBrain.Zero(T.Data), ValueTable.Default(T.Data)) { Book = back };
            var g = new Game(Fac("Humans"), Fac("Orcs"), ai, new PassController(), FullRules(), new SeededRng(4), Heroes.Named("Arthur"), Heroes.Named("Grog"));
            g.BeginRound();
            g.RunController(0);
            Assert.That(g.Players[0].HasBuilding(2), Is.True);
            Assert.That(g.Players[0].Army.Count, Is.EqualTo(0), "the book's opening only builds T2");
        }

        [Test]
        public void LookaheadCopiesLeaveTheRealGameAlone()
        {
            var values = ValueTable.Default(T.Data);
            var g = new Game(Fac("Humans"), Fac("Orcs"), new ValueAI(values), new ValueAI(values), FullRules(), new SeededRng(21));
            for (int i = 0; i < 4; i++) g.PlayRound();
            g.BeginRound();
            g.RunController(0);   // the opponent (seat 0) buys first
            var before = (g.Players[0].Gold, g.Players[0].Army.Count, g.Players[1].Gold, g.Players[1].Army.Count, g.Players[0].Points, g.Players[1].Points);
            var copy = g.ForLookahead(1, new ValueAI(values), new ValueAI(values), 99);
            Assert.That(copy.Players[0].Army.Count, Is.LessThanOrEqualTo(g.Players[0].Army.Count), "the copy sees the opponent as at the start of the round");
            copy.RunController(1);
            copy.RunController(0);
            copy.BeginFight().Run();
            copy.EndRound();
            copy.PlayRound();
            Assert.That((g.Players[0].Gold, g.Players[0].Army.Count, g.Players[1].Gold, g.Players[1].Army.Count, g.Players[0].Points, g.Players[1].Points), Is.EqualTo(before));
            Assert.That(g.Round, Is.EqualTo(5));
        }

        [Test]
        public void HardWithLookaheadPlaysAWholeGame()
        {
            var values = ValueTable.Default(T.Data);
            var hard = new NeuralAI(NeuralBrain.Zero(T.Data), values, "Hard AI") { Lookahead = 1, Rollouts = 2 };
            var g = new Game(Fac("Undead"), Fac("Elves"), hard, new ValueAI(values), FullRules(), new SeededRng(5)).Run();
            Assert.That(g.IsOver, Is.True);
        }

        [Test]
        public void ValueNetLearnsAndRoundTrips()
        {
            // A toy task: the first feature decides the winner.
            var rng = new SeededRng(3);
            var xs = new List<double[]>(); var ys = new List<double>();
            for (int i = 0; i < 2000; i++) { double a = rng.Next(1000) / 500.0 - 1; xs.Add(new[] { a, rng.Next(1000) / 1000.0 }); ys.Add(a > 0 ? 1 : 0); }
            var net = new ValueNet(2, 8, 5);
            net.Train(xs.Take(1600).ToList(), ys.Take(1600).ToList(), 20, 0.01, 7, null, xs.Skip(1600).ToList(), ys.Skip(1600).ToList());
            Assert.That(net.Predict(new[] { 0.8, 0.5 }), Is.GreaterThan(0.8));
            Assert.That(net.Predict(new[] { -0.8, 0.5 }), Is.LessThan(0.2));
            var back = ValueNet.FromJson(net.ToJson());
            Assert.That(back.Predict(new[] { 0.3, 0.2 }), Is.EqualTo(net.Predict(new[] { 0.3, 0.2 })).Within(1e-4));
        }

        [Test]
        public void ValueNet_IgnoresFeaturesNeverSeenInTraining()
        {
            // The third feature is always 0 in training (a unit nobody bought); when it appears, the verdict must not jump.
            var rng = new SeededRng(4);
            var xs = new List<double[]>(); var ys = new List<double>();
            for (int i = 0; i < 1000; i++) { double a = rng.Next(1000) / 500.0 - 1; xs.Add(new[] { a, rng.Next(1000) / 1000.0, 0 }); ys.Add(a > 0 ? 1 : 0); }
            var net = new ValueNet(3, 8, 6);
            net.Train(xs, ys, 10, 0.01, 8, null);
            Assert.That(net.Predict(new[] { 0.5, 0.5, 3 }), Is.EqualTo(net.Predict(new[] { 0.5, 0.5, 0 })).Within(1e-9));
            // and a feature far outside its training spread is clipped, not multiplied through
            Assert.That(net.Predict(new[] { 50, 0.5, 0 }), Is.EqualTo(net.Predict(new[] { 500, 0.5, 0 })).Within(1e-9));
        }

        [Test]
        public void SearchAIPlaysWholeGamesAndChoosesItems()
        {
            var values = ValueTable.Default(T.Data);
            var feats = new PositionFeatures(T.Data);
            var judge = new ValueNet(feats.Count, 8, 2);
            var styles = new List<(string, ValueTable)> { ("default", ValueTable.Default(T.Data)) };
            var hard = new SearchAI(T.Data, NeuralBrain.Zero(T.Data), values, judge, styles) { Rollouts = 2 };
            var g = new Game(Fac("Orcs"), Fac("Humans"), hard, new ValueAI(values), FullRules(), new SeededRng(8)).Run();
            Assert.That(g.IsOver, Is.True);
            Assert.That(g.Players[0].ItemHistory.Count, Is.GreaterThan(0), "items chosen through the judge");
        }

        [Test]
        public void StrategyBook_TwoPlansPerFirstTurn_EveryPlanAtLeastOnce()
        {
            // user, 29 Dec: early did best everywhere, then mid; late must still get a place, where it loses least
            var rates = new double[3, 3] { { 0.7, 0.6, 0.1 }, { 0.8, 0.5, 0.2 }, { 0.9, 0.4, 0.3 } };   // columns: early, mid, late
            var picks = StrategyBook.Pick(rates);
            Assert.That(picks.Count, Is.EqualTo(6));
            foreach (var s in Strategies.All) Assert.That(picks.Any(p => p.strategy == s), s.ToString());
            for (int o = 0; o < 3; o++) Assert.That(picks.Count(p => p.opening == o), Is.EqualTo(2));
            Assert.That(picks.Distinct().Count(), Is.EqualTo(6), "no first turn has the same plan twice");
            Assert.That(picks, Does.Contain((2, StrategyKind.Late)), "late replaces mid on the third first turn (0.4 -> 0.3)");
        }

        [Test]
        public void StrategyBook_RoundTrips_AndTheExpertKeepsItsPlanAllGame()
        {
            var values = ValueTable.Default(T.Data);
            var judge = new ValueNet(new PositionFeatures(T.Data).Count, 8, 2);
            var hero = Heroes.For("Orcs").First();
            var other = Heroes.For("Humans").First();
            var book = new StrategyBook();
            book.Entries[OpeningBook.Key(hero.Name, other.Name)] = new List<StrategyBook.Entry>
                { new StrategyBook.Entry { Opening = new List<string> { "B2" }, Strategy = StrategyKind.Late, Rate = 0.5 } };
            var back = StrategyBook.FromJson(book.ToJson());
            Assert.That(back.For(hero.Name, other.Name).Single().Strategy, Is.EqualTo(StrategyKind.Late));
            Assert.That(back.For(hero.Name, other.Name).Single().Opening, Is.EqualTo(new List<string> { "B2" }));
            var brains = new Dictionary<StrategyKind, NeuralBrain> { [StrategyKind.Mid] = NeuralBrain.Zero(T.Data), [StrategyKind.Late] = NeuralBrain.Zero(T.Data) };
            var hard = new SearchAI(T.Data, NeuralBrain.Zero(T.Data), values, judge, null) { Rollouts = 1, Variations = 1, StrategyBook = back, StrategyBrains = brains };
            var rules = FullRules();
            rules.UseHeroes = true;
            var g = new Game(Fac("Orcs"), Fac("Humans"), hard, new ValueAI(values), rules, new SeededRng(8), hero, other);
            g.PlayRound();
            g.PlayRound();
            Assert.That(hard.Strategy, Is.EqualTo(StrategyKind.Late));
            Assert.That(g.Players[0].StrategyNote, Is.EqualTo("late"));
            Assert.That(g.Players[0].HasBuilding(2), "its book first turn: build T2");
        }

        [Test]
        public void StrategyBonus_EarlyCountsEarlyFights_LateCountsEconomyAndLateFights()
        {
            var values = ValueTable.Default(T.Data);
            var g = new Game(Fac("Orcs"), Fac("Humans"), new ValueAI(values), new ValueAI(values), FullRules(), new SeededRng(3)).Run();
            for (int seat = 0; seat < 2; seat++)
            {
                Assert.That(Strategies.Bonus(StrategyKind.Mid, g, seat), Is.EqualTo(0));
                Assert.That(Strategies.Bonus(StrategyKind.Early, g, seat), Is.InRange(0, Strategies.FitnessWeight));
                Assert.That(Strategies.Bonus(StrategyKind.Late, g, seat), Is.InRange(0, Strategies.FitnessWeight));
            }
            int w0 = 0, w1 = 0, p0 = 0, p1 = 0;
            foreach (var r in g.History.Where(r => r.Round <= Strategies.EarlyUntil))
            {
                if (r.PointsAfter[0] > p0) w0++;
                if (r.PointsAfter[1] > p1) w1++;
                p0 = r.PointsAfter[0]; p1 = r.PointsAfter[1];
            }
            Assert.That(Strategies.Bonus(StrategyKind.Early, g, 0).CompareTo(Strategies.Bonus(StrategyKind.Early, g, 1)), Is.EqualTo(w0.CompareTo(w1)),
                "more early fights won, more early bonus");
        }

        [Test]
        public void EasyAndHardPlayWholeGames()
        {
            var values = ValueTable.Default(T.Data);
            var g = new Game(Fac("Elves"), Fac("Undead"), new EasyAI(values), new NeuralAI(NeuralBrain.Zero(T.Data), values),
                FullRules(), new SeededRng(9)).Run();
            Assert.That(g.Round, Is.GreaterThan(1));
        }
    }
}
