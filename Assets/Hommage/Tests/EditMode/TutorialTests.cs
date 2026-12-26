using System.Linq;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    /// <summary>The tutorials (user, 26 Dec): each can be played through, its scripted opponent shows its lesson, and the gates.</summary>
    public class TutorialTests
    {
        static GameSession Start(TutorialDef t, ulong seed)
        {
            var s = new GameSession(T.Data);
            s.StartGame(t.You, t.Opponent, seed, t.Rules(), t.NewOpponent(), t.YourHero, t.OpponentHero);
            return s;
        }

        static void PlayOut(GameSession s)
        {
            for (int guard = 0; guard < 300 && s.Phase != SessionPhase.GameOver; guard++)
            {
                if (s.Phase == SessionPhase.Buying) { if (s.Player(s.Me).PendingOffer != null) s.ChooseItem(0); s.AutoBuy(); s.EndTurn(); }
                if (s.Phase == SessionPhase.Fighting) s.SkipFight();
                if (s.Phase == SessionPhase.FightOver) s.NextRound();
            }
        }

        [Test]
        public void EveryTutorial_PlaysToTheEnd_WithItsHeroesAndPoints()
        {
            foreach (var t in Tutorials.All)
                for (ulong seed = 1; seed <= 3; seed++)
                {
                    var s = Start(t, seed);
                    Assert.That(s.Player(0).Hero.Name, Is.EqualTo(t.YourHero), t.Id);
                    Assert.That(s.Player(1).Hero.Name, Is.EqualTo(t.OpponentHero), t.Id);
                    PlayOut(s);
                    Assert.That(s.Phase, Is.EqualTo(SessionPhase.GameOver), t.Id);
                    Assert.That(s.Game.Players.Max(p => p.Points), Is.GreaterThanOrEqualTo(t.PointsToWin), t.Id);
                }
        }

        [Test]
        public void TheAutoBuyingPlayerUsuallyBeatsTheTutorialOpponents()
        {
            foreach (var t in Tutorials.All)
            {
                int wins = 0;
                for (ulong seed = 1; seed <= 8; seed++) { var s = Start(t, seed); PlayOut(s); if (s.Game.Winner == 0) wins++; }
                Assert.That(wins, Is.GreaterThanOrEqualTo(5), $"{t.Id}: the auto-buying player won {wins} of 8");
            }
        }

        [Test]
        public void TheOpponentsShowTheirLessons()
        {
            bool Fielded(TutorialDef t, string unit)
            {
                for (ulong seed = 1; seed <= 4; seed++)
                {
                    var s = Start(t, seed);
                    PlayOut(s);
                    if (s.Game.History.Any(r => r.Armies[1].Any(u => u.Name == unit))) return true;
                }
                return false;
            }
            Assert.That(Fielded(Tutorials.Named(Tutorials.Strategy), "Ogre"), "strategy: armoured Ogres");
            Assert.That(Fielded(Tutorials.Named(Tutorials.Strategy), "Giant"), "strategy: a Giant (tier 5)");
            Assert.That(Fielded(Tutorials.Named(Tutorials.Undead), "Priest"), "undead: healers");
            Assert.That(Fielded(Tutorials.Named(Tutorials.Mages), "Berserker"), "mages: hard hitters");
            Assert.That(Fielded(Tutorials.Named(Tutorials.Mages), "Cave Troll"), "mages: Immune trolls");
        }

        [Test]
        public void TheBasicsHaveNoEventsBattlefieldsOrExtraBuildings()
        {
            var r = Tutorials.Named(Tutorials.Basics).Rules();
            Assert.That(r.PointsToWin, Is.EqualTo(5));
            Assert.That(r.UseEvents || r.UseBattlefields || r.UseModifiers || r.UseExtraBuildings, Is.False);
            Assert.That(Tutorials.Named(Tutorials.Strategy).Rules().UseEvents, Is.True);
            Assert.That(Tutorials.Named(Tutorials.Strategy).PointsToWin, Is.EqualTo(7));
        }

        [Test]
        public void ASavedTutorialGame_ResumesWithItsRulesAndHeroes()
        {
            var t = Tutorials.Named(Tutorials.Strategy);
            var s = Start(t, 5);
            for (int i = 0; i < 4; i++) { s.AutoBuy(); s.EndTurn(); s.SkipFight(); s.NextRound(); }
            var again = new GameSession(T.Data);
            Assert.That(again.Replay(s.Journal.ToList(), t.NewOpponent(), t.Rules()), Is.True);
            Assert.That(again.Game.Rules.PointsToWin, Is.EqualTo(7));
            Assert.That(again.Player(1).Hero.Name, Is.EqualTo("Grog"));
            Assert.That(again.Round, Is.EqualTo(s.Round));
            Assert.That(again.Player(0).Gold, Is.EqualTo(s.Player(0).Gold));
            Assert.That(again.Player(1).Army.Select(u => u.Name), Is.EqualTo(s.Player(1).Army.Select(u => u.Name)));
        }

        [Test]
        public void Gates_BasicsFirst_ThenFactions_ThenMediumAndHard()
        {
            var cleared = new System.Collections.Generic.HashSet<string>();
            bool C(string id) => cleared.Contains(id);
            Assert.That(Tutorials.Blocker(C, "Humans", "Easy", false), Is.EqualTo(Tutorials.Basics));
            Assert.That(Tutorials.Blocker(C, "Humans", "Easy", true), Is.EqualTo(Tutorials.Basics), "online too");
            cleared.Add(Tutorials.Basics);
            Assert.That(Tutorials.Blocker(C, "Humans", "Easy", false), Is.Null);
            Assert.That(Tutorials.Blocker(C, "Humans", "Medium", false), Is.EqualTo(Tutorials.Strategy));
            Assert.That(Tutorials.Blocker(C, "Humans", "Hard", true), Is.Null, "online has no AI difficulty");
            Assert.That(Tutorials.Blocker(C, "Undead", "Easy", false), Is.EqualTo(Tutorials.Undead));
            Assert.That(Tutorials.Blocker(C, "Mages", "Easy", true), Is.EqualTo(Tutorials.Mages));
            cleared.Add(Tutorials.Strategy); cleared.Add(Tutorials.Undead);
            Assert.That(Tutorials.Blocker(C, "Undead", "Hard", false), Is.Null);
            Assert.That(Tutorials.Blocker(C, "Mages", "Hard", false), Is.EqualTo(Tutorials.Mages));
        }

        [Test]
        public void Difficulties_OnlyEasyIsOpenBeforeTheStrategyTutorial()
        {
            // user, 27 Dec: four difficulties; the new Medium, Hard (the old Medium) and Expert (the old Hard) wait for Strategy
            Assert.That(Hommage.Core.AI.Difficulty.All, Is.EqualTo(new[] { "Easy", "Medium", "Hard", "Expert" }));
            foreach (var d in Hommage.Core.AI.Difficulty.All)
            {
                Assert.That(Tutorials.DifficultyOpen(id => false, d), Is.EqualTo(d == "Easy"), d);
                Assert.That(Tutorials.DifficultyOpen(id => id == Tutorials.Strategy, d), Is.True, d);
            }
        }

        [TestCase("Easy", "Easy")]
        [TestCase("Medium", "Hard")]      // the old Medium (value AI) is now called Hard
        [TestCase("Value AI", "Hard")]
        [TestCase("Hard", "Expert")]      // the old Hard (Hard v2) is now called Expert
        [TestCase("Trivial AI", "Trivial AI")]
        public void Difficulties_OldSavesKeepTheirAI(string saved, string now)
        {
            Assert.That(Hommage.Core.AI.Difficulty.FromOldSave(saved), Is.EqualTo(now));
        }

        [Test]
        public void Difficulties_MediumIsCarelessLessOftenThanEasy()
        {
            Assert.That(Hommage.Core.AI.EasyAI.MediumShare, Is.GreaterThan(Hommage.Core.AI.EasyAI.EasyShare));
            Assert.That(Hommage.Core.AI.EasyAI.MediumShare, Is.LessThan(1.0));
        }
    }
}
