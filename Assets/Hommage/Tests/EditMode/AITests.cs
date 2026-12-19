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
    public class SpendPlannerTests
    {
        static TrivialAI.PurchaseOption O(int cost, int max, int tier = 1) =>
            new TrivialAI.PurchaseOption(T.UT("C" + cost + "t" + tier, tier, false, 1, 1).WithCost(cost), max);

        static int[] Plan(int gold, params TrivialAI.PurchaseOption[] options) =>
            TrivialAI.PlanPurchases(options, gold).Select(u => u.Cost).ToArray();

        [Test] public void PrefersOneExpensiveOverTwoCheap() => Assert.That(Plan(6, O(6, 1), O(3, 2)), Is.EqualTo(new[] { 6 }));
        [Test] public void SpendsTheMostPossible() => Assert.That(Plan(7, O(5, 1), O(3, 2), O(2, 1)), Is.EqualTo(new[] { 5, 2 }));
        [Test] public void TieOnTotal_PicksHigherCostList() => Assert.That(Plan(9, O(5, 1), O(3, 2), O(2, 1)), Is.EqualTo(new[] { 5, 3 }));
        [Test] public void RespectsPoolLimits() => Assert.That(Plan(20, O(2, 2)), Is.EqualTo(new[] { 2, 2 }));
        [Test] public void NothingAffordable() => Assert.That(Plan(1, O(2, 3)), Is.Empty);
        [Test] public void ZeroGold() => Assert.That(Plan(0, O(2, 3)), Is.Empty);
        [Test] public void ExactFitBeatsGreedy() => Assert.That(Plan(10, O(6, 1), O(5, 2)), Is.EqualTo(new[] { 5, 5 }));

        [Test]
        public void EqualCostsPreferHigherTier()
        {
            var plan = TrivialAI.PlanPurchases(new[] { O(5, 1, tier: 2), O(5, 1, tier: 3) }, 5);
            Assert.That(plan.Single().Tier, Is.EqualTo(3));
        }

        [Test]
        public void LargeGoldStaysFast()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plan = TrivialAI.PlanPurchases(new[] { O(17, 30), O(12, 30), O(10, 30), O(7, 30), O(4, 30) }, 2000);
            Assert.That(plan.Sum(u => u.Cost), Is.EqualTo(2000).Or.LessThan(2000));
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(500));
        }
    }

    /// <summary>Hand-worked turns for the 4 AI steps (Humans, fixed income).</summary>
    public class TrivialAITests
    {
        static readonly TrivialAI Ai = new TrivialAI();

        /// <summary>Runs <paramref name="setup"/> on round 1 (and optionally more rounds), the AI afterwards.</summary>
        static Game G(Action<TurnContext> setup = null, int setupRounds = 1) =>
            new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Humans"),
                new ScriptedController(t => { if (setup != null && t.Round <= setupRounds) setup(t); else Ai.TakeTurn(t); }),
                new PassController(), new GameRules(), new SeededRng(1));

        static string[] Acts(Game g, int round) => g.History[round - 1].Actions[0].Select(a => a.ToString()).ToArray();
        static UnitDef Humans(string name) => T.RulesData.Unit(name);

        [Test]
        public void Round1_ExpandsToT2_ThenSpendsTheRest()
        {
            var g = G();
            g.PlayRound();
            Assert.That(Acts(g, 1), Is.EqualTo(new[] { "build T2", "buy Crossbowman", "buy Spearman", "buy Spearman" }));
            Assert.That(g.Players[0].Gold, Is.EqualTo(0));
        }

        [Test]
        public void Rounds2And3_WaitsThenExpandsInOrder()
        {
            var g = G();
            g.PlayRound(); g.PlayRound();
            Assert.That(Acts(g, 2), Is.Empty, "4 gold: T1.5 + 2 upgrades = 11, T3 + Priest = 8, pools empty");
            Assert.That(g.Players[0].Gold, Is.EqualTo(4));
            g.PlayRound();
            Assert.That(Acts(g, 3), Is.EqualTo(new[] { "build T3", "buy Priest", "buy Spearman" }));
            Assert.That(g.Players[0].Gold, Is.EqualTo(0));
        }

        [Test]
        public void NeverSkipsATier()
        {
            var g = G();
            for (int i = 0; i < 12; i++)
            {
                g.PlayRound();
                var p = g.Players[0];
                for (int t = 2; t <= 5; t++)
                    if (p.HasBuilding(t)) Assert.That(p.HasBuilding(t - 1), Is.True, $"round {g.Round}: T{t} before T{t - 1}");
            }
        }

        [Test]
        public void Step1_BigUpgrade_UpgradesAsManyAsAffordable_ThenBuysOnlyTheUpgradedUnit()
        {
            // Setup round 1: 2 Spearmen (6 gold left). Round 2: nothing (10). Round 3 AI: 16 gold, T1 pool 1.
            var g = G(t => { if (t.Round == 1) { t.Apply(TurnAction.Buy(Humans("Spearman"))); t.Apply(TurnAction.Buy(Humans("Spearman"))); } }, setupRounds: 2);
            g.PlayRound(); g.PlayRound(); g.PlayRound();
            // 16 - 5 (T1.5) - 3 - 3 = 5; T2 + Crossbowman (6) unaffordable; Pikeman (5) from the shared pool.
            Assert.That(Acts(g, 3), Is.EqualTo(new[] { "build T1.5", "upgrade Spearman -> Pikeman", "upgrade Spearman -> Pikeman", "buy Pikeman" }));
            Assert.That(g.Players[0].Army.Select(u => u.Name).ToArray(), Is.EqualTo(new[] { "Pikeman", "Pikeman", "Pikeman" }));
        }

        [Test]
        public void Step1_NeedsTwoUnits()
        {
            // One Spearman and lots of gold: step 1 must not fire, step 2 expands instead.
            var g = G(t => { if (t.Round == 1) t.Apply(TurnAction.Buy(Humans("Spearman"))); }, setupRounds: 2);
            g.PlayRound(); g.PlayRound(); g.PlayRound();
            Assert.That(Acts(g, 3)[0], Is.EqualTo("build T2"));
        }

        [Test]
        public void Step4_UpgradesLeftoversWithGoldLeftAfterSpending()
        {
            // Setup: 2 Spearmen + T1.5 building (1 gold left, T1 pool 0). Round 2 AI: 5 gold.
            // Step 1 needs 6 (2 upgrades), T2 + Crossbowman needs 6, pools are empty -> step 4 upgrades one (3).
            var g = G(t =>
            {
                t.Apply(TurnAction.Buy(Humans("Spearman")));
                t.Apply(TurnAction.Buy(Humans("Spearman")));
                t.Apply(TurnAction.BuildUpgrade(1));
            });
            g.PlayRound(); g.PlayRound();
            Assert.That(Acts(g, 2), Is.EqualTo(new[] { "upgrade Spearman -> Pikeman" }));
            Assert.That(g.Players[0].Gold, Is.EqualTo(2));
            Assert.That(g.Players[0].Army.Select(u => u.Name).OrderBy(n => n).ToArray(), Is.EqualTo(new[] { "Pikeman", "Spearman" }));
        }

        [Test]
        public void Step3_SkipsLineWhenUpgradedUnitUnaffordable()
        {
            // Setup: T1.5 built, nothing bought (5 gold, T1 pool 2). Round 2 AI: 9 gold.
            // Expand T2 (6) -> 3 gold; T1 line only sells Pikemen (5) -> skipped even though a Spearman (2) would fit.
            var g = G(t => t.Apply(TurnAction.BuildUpgrade(1)));
            g.PlayRound(); g.PlayRound();
            Assert.That(Acts(g, 2), Is.EqualTo(new[] { "build T2", "buy Crossbowman" }));
            Assert.That(g.Players[0].Gold, Is.EqualTo(3));
        }
    }

    public class AIGameTests
    {
        [Test]
        public void AIvsAI_AllPairingsFinish_WithFixedAndRandomIncome()
        {
            var lines = new List<string>();
            foreach (bool sim in new[] { false, true })
            foreach (var fa in T.Data.Factions)
            foreach (var fb in T.Data.Factions)
            {
                int winsA = 0, winsB = 0, rounds = 0, games = sim ? 40 : 1;
                for (int i = 0; i < games; i++)
                {
                    var rules = sim ? GameRules.Simulation() : new GameRules { KeepFights = false };
                    var g = new Game(fa, fb, new TrivialAI(), new TrivialAI(), rules, new SeededRng((ulong)(1000 + i))).Run();
                    Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached), $"{fa} vs {fb} seed {1000 + i}");
                    if (g.Winner == 0) winsA++; else winsB++;
                    rounds += g.Round;
                    foreach (var r in g.History) Assert.That(r.GoldAfterTurn.All(x => x >= 0), Is.True);
                }
                lines.Add($"{(sim ? "random" : "fixed ")} {fa.Name,-6} vs {fb.Name,-6}: A {winsA,2} - {winsB,2} B, avg {rounds / (double)games:0.0} rounds");
            }
            TestContext.Out.WriteLine(string.Join("\n", lines));
        }

        [Test]
        public void AIGameReplaysFromSeed()
        {
            string Play() => new Game(T.Data.Faction("Orcs"), T.Data.Faction("Elves"), new TrivialAI(), new TrivialAI(),
                GameRules.Simulation(), new SeededRng(77)).Run().LogText();
            Assert.That(Play(), Is.EqualTo(Play()));
        }
    }

    internal static class UnitDefTestExtensions
    {
        /// <summary>Copy of a test unit with a different cost.</summary>
        public static UnitDef WithCost(this UnitDef u, int cost) =>
            new UnitDef(u.Name, u.Faction, u.Tier, u.IsUpgrade, cost, u.Attack, u.Health, u.Keywords);
    }
}
