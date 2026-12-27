using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class EconomyTests
    {
        static readonly IPlayerController Pass = new PassController();

        static Game G(IPlayerController a = null, IPlayerController b = null, GameRules rules = null,
            string factionA = "Humans", string factionB = "Humans", ulong seed = 1) =>
            new Game(T.RulesData.Faction(factionA), T.RulesData.Faction(factionB), a ?? Pass, b ?? Pass, rules ?? new GameRules(), new SeededRng(seed));

        static ScriptedController Script(Action<TurnContext> s) => new ScriptedController(s);

        [Test]
        public void StartingState()
        {
            var p = G().Players[0];
            Assert.That(p.Gold, Is.EqualTo(10));
            Assert.That(p.Points, Is.EqualTo(0));
            Assert.That(p.HasBuilding(1), Is.True);
            Assert.That(p.BuiltRound(1), Is.EqualTo(1));
            Assert.That(p.Pool(1), Is.EqualTo(2));
            Assert.That(p.HasBuilding(2), Is.False);
            Assert.That(p.HasUpgradeBuilding(1), Is.False);
            Assert.That(p.Pool(2), Is.EqualTo(0));
            Assert.That(p.Army.Count, Is.EqualTo(0));
        }

        [Test]
        public void FixedIncome_NothingInRound1_Then2xRound()
        {
            var g = G();
            var gold = new List<int>();
            for (int i = 0; i < 4; i++) { g.PlayRound(); gold.Add(g.Players[0].Gold); }
            Assert.That(gold, Is.EqualTo(new[] { 10, 14, 20, 28 }));
            Assert.That(g.History.Select(r => r.Income).ToArray(), Is.EqualTo(new[] { 0, 4, 6, 8 }));
        }

        [Test]
        public void RandomSharedIncome_StaysInRange_AndIsTheSameForBothPlayers()
        {
            var g = G(rules: GameRules.Simulation());
            for (int i = 0; i < 40; i++)
            {
                g.PlayRound();
                var r = g.History.Last();
                if (r.Round == 1) Assert.That(r.Income, Is.EqualTo(0));
                else Assert.That(r.Income, Is.InRange((int)Math.Ceiling(1.5 * r.Round), 2 * r.Round + (r.Round >= 3 ? 1 : 0)), "round " + r.Round);   // +1 from round 3 (28 Dec)
                Assert.That(g.Players[0].Gold, Is.EqualTo(g.Players[1].Gold));
            }
            var incomes = g.History.Select(r => r.Income).ToArray();
            Assert.That(incomes.Skip(1).Zip(Enumerable.Range(2, 39), (inc, round) => inc != 2 * round).Any(x => x), Is.True,
                "income should not always equal the fixed 2 x round");
        }

        [TestCase(1.7, 1.7, 3, 5, 5)]   // 5.1: no whole number in [6, 5] -> rounded midpoint
        [TestCase(1.7, 1.7, 10, 17, 17)]
        [TestCase(1.5, 1.6, 3, 5, 5)]   // [4.5, 4.8] -> no whole number, midpoint 4.65 -> 5
        [TestCase(1.5, 2.0, 5, 8, 10)]
        public void IncomeRangeIsNeverEmpty(double a, double b, int round, int min, int max)
        {
            var rules = new GameRules { Income = IncomeMode.RandomShared, RandomIncomeMin = a, RandomIncomeMax = b, LateIncomeBonus = 0 };
            Assert.That(rules.IncomeRange(round), Is.EqualTo((min, max)));
        }

        [Test]
        public void IncomeGainsOneFromRoundThree()
        {
            var rules = new GameRules { Income = IncomeMode.RandomShared, RandomIncomeMin = 1.5, RandomIncomeMax = 2.0 };
            Assert.That(rules.IncomeRange(5), Is.EqualTo((9, 11)), "user, 28 Dec: +1 every round from round 3");
            Assert.That(rules.IncomeRange(3), Is.EqualTo((6, 7)));
            Assert.That(rules.IncomeRange(1), Is.EqualTo((0, 0)));
            Assert.That(new GameRules().IncomeRange(5), Is.EqualTo((10, 10)), "fixed income (tests) unchanged");
        }

        [Test]
        public void RandomIncomeIsReproducibleFromTheSeed()
        {
            int[] Incomes(ulong seed)
            {
                var g = G(rules: GameRules.Simulation(), seed: seed);
                for (int i = 0; i < 20; i++) g.PlayRound();
                return g.History.Select(r => r.Income).ToArray();
            }
            Assert.That(Incomes(5), Is.EqualTo(Incomes(5)));
        }

        [Test]
        public void Tier1PoolGrows_OnRounds3_5_7()
        {
            var g = G();
            var pools = new List<int>();
            for (int i = 0; i < 7; i++) { g.PlayRound(); pools.Add(g.Players[0].Pool(1)); }
            Assert.That(pools, Is.EqualTo(new[] { 2, 2, 3, 3, 4, 4, 5 }));
        }

        [Test]
        public void NewBuildingPoolStartsAt1_AndGrowsEveryTierPlus1RoundsFromWhenBuilt()
        {
            var g = G(Script(t => { if (t.Round == 2) t.Apply(TurnAction.Build(3)); }));
            var pools = new Dictionary<int, int>();
            for (int i = 0; i < 10; i++) { g.PlayRound(); pools[g.Round] = g.Players[0].Pool(3); }
            Assert.That(g.Players[0].BuiltRound(3), Is.EqualTo(2));
            Assert.That(pools[1], Is.EqualTo(0));
            Assert.That(pools[2], Is.EqualTo(1));
            Assert.That(pools[5], Is.EqualTo(1));
            Assert.That(pools[6], Is.EqualTo(2));  // 2 + (3+1)
            Assert.That(pools[9], Is.EqualTo(2));
            Assert.That(pools[10], Is.EqualTo(3)); // 2 + 2*(3+1)
        }

        [Test]
        public void BuyingNeedsBuildingPoolAndGold()
        {
            var g = G(Script(t =>
            {
                var humans = t.Player.Faction;
                var spearman = humans.LineForTier(1).Base;
                var crossbow = humans.LineForTier(2).Base;
                t.Apply(TurnAction.Buy(spearman));
                t.Apply(TurnAction.Buy(spearman));
                Assert.That(t.Player.Gold, Is.EqualTo(6));
                Assert.That(t.Player.Pool(1), Is.EqualTo(0));
                Assert.That(t.Player.CanApply(TurnAction.Buy(spearman), out var why), Is.False);
                Assert.That(why, Does.Contain("pool"));

                Assert.That(t.CanApply(TurnAction.Buy(crossbow)), Is.False, "needs the T2 building");
                t.Apply(TurnAction.Build(2));
                Assert.That(t.Player.Pool(2), Is.EqualTo(1));
                t.Apply(TurnAction.Buy(crossbow));
                Assert.That(t.Player.Gold, Is.EqualTo(0));
                Assert.That(t.Player.Pool(2), Is.EqualTo(0));
                Assert.That(t.CanApply(TurnAction.Buy(humans.LineForTier(1).Upgrade)), Is.False, "needs the T1.5 building");
            }));
            g.PlayRound();
            Assert.That(g.Players[0].Army.Select(u => u.Name).ToArray(), Is.EqualTo(new[] { "Spearman", "Spearman", "Crossbowman" }));
        }

        [Test]
        public void UpgradingCostsTheDifference_AndDoesNotUseThePool()
        {
            var g = G(Script(t =>
            {
                var line = t.Player.Faction.LineForTier(1);
                if (t.Round == 1)
                {
                    Assert.That(t.CanApply(TurnAction.Upgrade(line.Base)), Is.False, "nothing to upgrade yet");
                    t.Apply(TurnAction.Buy(line.Base));        // 10 -> 8, pool 2 -> 1
                    t.Apply(TurnAction.BuildUpgrade(1));        // 8 -> 3
                    t.Apply(TurnAction.Upgrade(line.Base));     // 3 -> 0 (Pikeman 5 - Spearman 2)
                    Assert.That(t.Player.Gold, Is.EqualTo(0));
                    Assert.That(t.Player.Pool(1), Is.EqualTo(1));
                }
                if (t.Round == 2) Assert.That(t.CanApply(TurnAction.Buy(line.Upgrade)), Is.False, "4 gold < 5");
                if (t.Round == 3)
                {
                    Assert.That(t.Player.Pool(1), Is.EqualTo(2)); // +1 growth on round 3
                    t.Apply(TurnAction.Buy(line.Upgrade));      // upgraded unit bought directly uses the shared pool
                    Assert.That(t.Player.Pool(1), Is.EqualTo(1));
                    Assert.That(t.Player.Gold, Is.EqualTo(5));  // 4 + 6 - 5
                }
            }));
            g.PlayRound(); g.PlayRound(); g.PlayRound();
            Assert.That(g.Players[0].Army.Select(u => u.Name).ToArray(), Is.EqualTo(new[] { "Pikeman", "Pikeman" }));
        }

        [Test]
        public void BuildingRules()
        {
            var g = G(Script(t =>
            {
                Assert.That(t.CanApply(TurnAction.BuildUpgrade(2)), Is.False, "upgrade building needs its base");
                Assert.That(t.CanApply(TurnAction.Build(1)), Is.False, "T1 is already built");
                t.Apply(TurnAction.Build(5));                  // tiers can be skipped: 10 -> 1
                Assert.That(t.Player.HasBuilding(5) && !t.Player.HasBuilding(2), Is.True);
                Assert.That(t.CanApply(TurnAction.Build(5)), Is.False, "already built");
            }));
            g.PlayRound();
        }

        [Test]
        public void LegalActionsAtTheStart()
        {
            var t = new List<string>();
            var g = G(Script(ctx => t.AddRange(ctx.LegalActions().Select(a => a.ToString()))));
            g.PlayRound();
            Assert.That(t, Is.EquivalentTo(new[] { "build T1.5", "buy Spearman", "build T2", "build T3", "build T4", "build T5" }));
        }

        [Test]
        public void IllegalActionsThrow_AndOtherFactionsUnitsAreRejected()
        {
            var grunt = T.RulesData.Unit("Grunt");
            var g = G(Script(t =>
            {
                Assert.That(t.CanApply(TurnAction.Buy(grunt)), Is.False);
                Assert.Throws<InvalidOperationException>(() => t.Apply(TurnAction.Build(9)));
                Assert.Throws<InvalidOperationException>(() => t.Apply(TurnAction.BuildUpgrade(3)));
            }));
            g.PlayRound();
        }

        [Test]
        public void FirstSideAlternatesEveryFight()
        {
            var g = G();
            for (int i = 0; i < 6; i++) g.PlayRound();
            var firsts = g.History.Select(r => r.FirstSide).ToArray();
            for (int i = 1; i < firsts.Length; i++) Assert.That(firsts[i], Is.EqualTo(1 - firsts[i - 1]));
        }

        [Test]
        public void FightWinnerScores_FirstTo10Wins()
        {
            var buyer = Script(t => { foreach (var a in t.LegalActions().Where(a => a.Kind == TurnActionKind.Buy)) t.TryApply(a); });
            var g = G(buyer).Run();
            Assert.That(g.Winner, Is.EqualTo(0));
            Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
            Assert.That(g.Round, Is.EqualTo(10));
            Assert.That(g.Players[0].Points, Is.EqualTo(10));
            Assert.That(g.Players[1].Points, Is.EqualTo(0));
        }

        [Test]
        public void Draws_ScoreForNeither()
        {
            // User, 24 Dec: a drawn fight scores nothing (it was +1 each, rule A6). Two empty armies draw.
            var rules = new GameRules { PointsToWin = 2 };
            var late = Script(t => { if (t.Round >= 3) t.TryApply(TurnAction.Buy(t.Player.Faction.LineForTier(1).Base)); });
            var g = G(late, rules: rules);
            g.PlayRound(); g.PlayRound();
            Assert.That((g.Players[0].Points, g.Players[1].Points), Is.EqualTo((0, 0)));
            Assert.That(g.IsOver, Is.False);
            g.PlayRound(); g.PlayRound();
            Assert.That(g.Winner, Is.EqualTo(0));
            Assert.That((g.Players[0].Points, g.Players[1].Points), Is.EqualTo((2, 0)));
        }

        [Test]
        public void RoundLimitEndsInADraw()
        {
            var g = G(rules: new GameRules { RoundLimit = 5 }).Run();
            Assert.That(g.EndReason, Is.EqualTo(GameEndReason.RoundLimit));
            Assert.That(g.Winner, Is.EqualTo(-1));
            Assert.That(g.Round, Is.EqualTo(5));
        }

        [Test]
        public void FightsAreKeptOnlyWhenAsked()
        {
            var kept = G(new RandomController(), new RandomController());
            kept.PlayRound();
            Assert.That(kept.History[0].Fight, Is.Not.Null);
            var dropped = G(new RandomController(), new RandomController(), GameRules.Simulation());
            dropped.PlayRound();
            Assert.That(dropped.History[0].Fight, Is.Null);
        }
    }

    public class GameSimulationTests
    {
        [Test]
        public void SameSeedReplaysTheWholeGame()
        {
            string Play(ulong seed) => new Game(T.Data.Faction("Elves"), T.Data.Faction("Orcs"),
                new RandomController(), new RandomController(), new GameRules(), new SeededRng(seed)).Run().LogText(includeFights: true);
            Assert.That(Play(99), Is.EqualTo(Play(99)));
        }

        [Test]
        public void RandomBuyersAcrossAllPairings_KeepEveryInvariant()
        {
            var ends = new Dictionary<GameEndReason, int>();
            ulong seed = 1;
            foreach (var fa in T.Data.Factions)
            foreach (var fb in T.Data.Factions)
            for (int i = 0; i < 25; i++)
            {
                var checker = new InvariantChecker();
                var rules = GameRules.Simulation();
                rules.RoundLimit = 150;
                var g = new Game(fa, fb, checker.Wrap(new RandomController()), checker.Wrap(new RandomController()), rules, new SeededRng(seed++));
                g.Run();
                ends[g.EndReason] = ends.TryGetValue(g.EndReason, out int c) ? c + 1 : 1;
                foreach (var r in g.History)
                {
                    Assert.That(r.GoldAfterTurn.All(x => x >= 0), Is.True);
                    Assert.That(r.FightResult.Reason, Is.Not.EqualTo(FightEndReason.ActivationCap));
                }
                if (g.EndReason == GameEndReason.PointsReached)
                    Assert.That(g.Players[g.Winner].Points, Is.GreaterThan(g.Players[1 - g.Winner].Points));
            }
            TestContext.Out.WriteLine(string.Join(", ", ends.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        /// <summary>Wraps a controller and checks state after every buy phase.</summary>
        sealed class InvariantChecker
        {
            public IPlayerController Wrap(IPlayerController inner) => new ScriptedController(t =>
            {
                inner.TakeTurn(t);
                var p = t.Player;
                Assert.That(p.Gold, Is.GreaterThanOrEqualTo(0));
                foreach (var tier in p.Tiers) Assert.That(p.Pool(tier), Is.GreaterThanOrEqualTo(0));
                foreach (var u in p.Army)
                {
                    Assert.That(u.Line.Faction, Is.SameAs(p.Faction));
                    Assert.That(u.IsUpgrade ? p.HasUpgradeBuilding(u.Tier) : p.HasBuilding(u.Tier), Is.True, u.Name);
                }
            }, inner.Name);
        }
    }
}
