using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class GameSessionTests
    {
        static GameSession Started(ulong seed = 5)
        {
            var s = new GameSession(T.RulesData);
            s.StartGame("Humans", "Orcs", seed, new GameRules());   // fixed income: hand-checked numbers below
            return s;
        }

        [Test]
        public void StartsInTheBuyPhaseOfRound1()
        {
            var s = Started();
            Assert.That(s.Phase, Is.EqualTo(SessionPhase.Buying));
            Assert.That(s.Round, Is.EqualTo(1));
            Assert.That(s.Player(GameSession.You).Gold, Is.EqualTo(10));
            Assert.That(s.Player(GameSession.Opponent).Faction.Name, Is.EqualTo("Orcs"));
        }

        [Test]
        public void IllegalActionsExplainWhy_LegalOnesApply()
        {
            var s = Started();
            var crossbow = T.RulesData.Unit("Crossbowman");
            Assert.That(s.Apply(TurnAction.Buy(crossbow)), Is.False);
            Assert.That(s.Message, Does.Contain("building"));
            Assert.That(s.Apply(TurnAction.Build(2)), Is.True);
            Assert.That(s.Apply(TurnAction.Buy(crossbow)), Is.True);
            Assert.That(s.Player(GameSession.You).Gold, Is.EqualTo(4));
            Assert.That(s.TakenThisTurn.Count, Is.EqualTo(2));
        }

        [Test]
        public void EndTurnLetsTheOpponentBuy_ThenTheFightCanBeSteppedToTheEnd()
        {
            var s = Started();
            s.AutoBuy();
            s.EndTurn();
            Assert.That(s.Phase, Is.EqualTo(SessionPhase.Fighting));
            Assert.That(s.Player(GameSession.Opponent).Army.Count, Is.GreaterThan(0), "the AI bought its army");
            int steps = 0;
            while (s.StepFight()) steps++;
            Assert.That(steps, Is.GreaterThan(0));
            Assert.That(s.Fight.IsOver, Is.True);
            Assert.That(s.Phase, Is.EqualTo(SessionPhase.FightOver));
            Assert.That(s.Player(0).Points + s.Player(1).Points, Is.InRange(1, 2));
            Assert.That(s.Message, Does.Contain("Score"));
        }

        [Test]
        public void NextRoundPaysIncomeAndOpensTheBuyPhase()
        {
            var s = Started();
            s.EndTurn();
            s.SkipFight();
            int gold = s.Player(0).Gold;
            s.NextRound();
            Assert.That(s.Phase, Is.EqualTo(SessionPhase.Buying));
            Assert.That(s.Round, Is.EqualTo(2));
            Assert.That(s.Player(0).Gold, Is.EqualTo(gold + 4));
        }

        [Test]
        public void ActionsOutsideTheBuyPhaseAreRefused()
        {
            var s = Started();
            s.EndTurn();
            Assert.That(s.Apply(TurnAction.Build(2)), Is.False);
            Assert.That(s.CanApply(TurnAction.Build(2)), Is.False);
        }

        [Test]
        public void ReplayingAFight_GivesTheSameFight_AndLeavesTheGameAlone()
        {
            var s = Started(11);
            for (int round = 0; round < 6; round++)
            {
                s.AutoBuy(); s.EndTurn();
                if (s.Phase == SessionPhase.Buying) { s.AutoBuy(); s.EndTurn(); }
                s.SkipFight();
                var live = s.Fight;
                string gold = string.Join(",", s.Game.Players.Select(p => p.Gold + "/" + p.Points + "/" + p.Army.Count));
                for (int k = 0; k < 2; k++)
                {
                    var again = s.ReplayLastFight();
                    Assert.That(again, Is.Not.SameAs(live));
                    again.Run();
                    Assert.That(again.LogText(), Is.EqualTo(live.LogText()), $"round {round + 1}, replay {k + 1}");
                    Assert.That(again.Result.Outcome, Is.EqualTo(live.Result.Outcome));
                }
                Assert.That(string.Join(",", s.Game.Players.Select(p => p.Gold + "/" + p.Points + "/" + p.Army.Count)), Is.EqualTo(gold));
                if (s.Phase == SessionPhase.GameOver) break;
                s.NextRound();
            }
        }

        [Test]
        public void PlayingToTheEndReachesGameOver()
        {
            var s = Started(9);
            int guard = 0;
            while (s.Phase != SessionPhase.GameOver && guard++ < 200)
            {
                if (s.Phase == SessionPhase.Buying) { s.AutoBuy(); s.EndTurn(); }
                if (s.Phase == SessionPhase.Fighting) s.SkipFight();
                if (s.Phase == SessionPhase.FightOver) s.NextRound();
            }
            Assert.That(s.Phase, Is.EqualTo(SessionPhase.GameOver));
            Assert.That(s.Game.Winner, Is.InRange(0, 1));
            Assert.That(s.Game.Players[s.Game.Winner].Points, Is.GreaterThanOrEqualTo(10));
        }

        [Test]
        public void StepByStepGivesTheSameGameAsPlayRound()
        {
            // You never buy: the session must replay exactly like Game.PlayRound with a passive seat A.
            var s = Started(21);
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new PassController(), new TrivialAI(),
                new GameRules(), new SeededRng(21));
            for (int i = 0; i < 6 && s.Phase != SessionPhase.GameOver; i++)
            {
                s.EndTurn();
                while (s.StepFight()) { }
                g.PlayRound();
                var a = s.LastRound; var b = g.History.Last();
                Assert.That(a.FightResult.ToString(), Is.EqualTo(b.FightResult.ToString()), "round " + a.Round);
                Assert.That(a.Armies[1].Select(u => u.Name), Is.EqualTo(b.Armies[1].Select(u => u.Name)));
                if (s.Phase == SessionPhase.FightOver) s.NextRound();
            }
        }

        [Test]
        public void PlayModeDefaultsToRandomSharedIncome()
        {
            var s = new GameSession(T.RulesData);
            s.StartGame("Humans", "Elves", 4);
            Assert.That(s.Game.Rules.Income, Is.EqualTo(IncomeMode.RandomShared));
            s.EndTurn(); s.SkipFight(); s.NextRound();
            var (min, max) = s.Game.Rules.IncomeRange(2);
            Assert.That(s.Game.CurrentIncome, Is.InRange(min, max));
            Assert.That(s.Message, Does.Contain("+" + s.Game.CurrentIncome));
        }

        [Test]
        public void ChosenOpponentAIIsUsed()
        {
            var s = new GameSession(T.RulesData);
            s.StartGame("Humans", "Elves", 4, opponent: new ValueAI(ValueTable.Default(T.RulesData)));
            Assert.That(s.OpponentController.Name, Is.EqualTo("Value AI"));
            s.EndTurn();
            Assert.That(s.Player(GameSession.Opponent).Gold, Is.LessThan(10), "the value AI spent gold: " + s.Player(GameSession.Opponent).Summary());
        }

        [Test]
        public void ChangedIsRaisedOnEveryStep()
        {
            var s = new GameSession(T.RulesData);
            int calls = 0;
            s.Changed += () => calls++;
            s.StartGame("Elves", "Humans", 3);
            s.Apply(TurnAction.Build(9));   // refused, but still reported
            s.AutoBuy();
            s.EndTurn();
            s.StepFight();
            Assert.That(calls, Is.EqualTo(5));
        }

        [Test]
        public void EmptyArmyFightIsDecidedImmediately()
        {
            var s = new GameSession(T.RulesData);
            s.StartGame("Elves", "Humans", 3);
            s.EndTurn();   // you bought nothing; the AI did
            Assert.That(s.Phase, Is.EqualTo(SessionPhase.FightOver));
            Assert.That(s.Fight.Result.Outcome, Is.EqualTo(FightOutcome.BWins));
            Assert.That(s.StepFight(), Is.False);
        }
    }
}
