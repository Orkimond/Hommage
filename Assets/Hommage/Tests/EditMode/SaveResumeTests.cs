using System.Linq;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class SaveResumeTests
    {
        [Test]
        public void ReplayingTheJournalRebuildsTheGame()
        {
            var a = new GameSession(T.Data);
            a.StartGame("Undead", "Elves", 77, yourHero: "Witch King");
            for (int round = 0; round < 9; round++)
            {
                if (a.Player(GameSession.You).PendingOffer != null) a.ChooseItem(1);
                a.AutoBuy();
                a.EndTurn();
                for (int i = 0; i < 3; i++) a.StepFight();
                a.SkipFight();
                if (a.Phase != SessionPhase.FightOver) break;
                a.NextRound();
            }
            a.Apply(TurnAction.Build(3));
            var b = new GameSession(T.Data);
            Assert.That(b.Replay(a.Journal.ToList(), new Hommage.Core.AI.TrivialAI()), Is.True);
            Assert.That(b.Round, Is.EqualTo(a.Round));
            Assert.That(b.Phase, Is.EqualTo(a.Phase));
            for (int s = 0; s < 2; s++)
            {
                Assert.That(b.Player(s).Gold, Is.EqualTo(a.Player(s).Gold), "gold " + s);
                Assert.That(b.Player(s).Points, Is.EqualTo(a.Player(s).Points), "points " + s);
                Assert.That(b.Player(s).Army.Select(u => u.Name), Is.EqualTo(a.Player(s).Army.Select(u => u.Name)), "army " + s);
                Assert.That(b.Player(s).Items.Select(i => i.Name), Is.EqualTo(a.Player(s).Items.Select(i => i.Name)), "items " + s);
            }
            Assert.That(b.Journal, Is.EqualTo(a.Journal));
        }

    }
}