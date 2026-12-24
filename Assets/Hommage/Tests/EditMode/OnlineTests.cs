using System.Linq;
using Hommage.Core.Play;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    /// <summary>Online play (user, 24 Dec): two sessions linked in memory must play the same game to the end.</summary>
    public class OnlineTests
    {
        static string[] Factions => T.Data.Factions.Select(f => f.Name).ToArray();

        static (GameSession host, GameSession guest, OnlineMatch mh, OnlineMatch mg) Linked(string hostFaction, string guestFaction, string guestVersion = "v1")
        {
            var (a, b) = MemoryLink.Pair();
            var host = new GameSession(T.Data);
            var guest = new GameSession(T.Data);
            var mh = new OnlineMatch(host, a, true, "v1", "Ann", hostFaction, "Random", Factions, seed: 5);
            var mg = new OnlineMatch(guest, b, false, guestVersion, "Bob", guestFaction, "Random", Factions, seed: 6);
            mg.Poll(); mh.Poll(); mg.Poll();   // hello, then start
            return (host, guest, mh, mg);
        }

        [Test]
        public void HostAndGuest_GetTheirSeats_AndTheSameGame()
        {
            var (host, guest, _, _) = Linked("Humans", "Undead");
            Assert.That(host.Online && guest.Online);
            Assert.That((host.Me, guest.Me), Is.EqualTo((0, 1)));
            Assert.That(host.Player(0).Faction.Name, Is.EqualTo("Humans"));
            Assert.That(guest.Player(1).Faction.Name, Is.EqualTo("Undead"));
            Assert.That(host.Player(1).Hero?.Name, Is.EqualTo(guest.Player(1).Hero?.Name), "random heroes come from the shared seed");
            Assert.That(host.StateHash(), Is.EqualTo(guest.StateHash()));
            Assert.That(guest.OpponentName, Is.EqualTo("Ann"));
        }

        [Test]
        public void TwoPlayersStayInStep_ToTheEnd()
        {
            var (host, guest, mh, mg) = Linked("Mages", "Random");
            int guard = 0;
            while (host.Phase != SessionPhase.GameOver && guard++ < 400)
            {
                foreach (var s in new[] { guest, host })   // the guest often ends first: its turn waits for the host's
                {
                    if (s.Phase != SessionPhase.Buying || s.WaitingForOpponent) continue;
                    if (s.Player(s.Me).PendingOffer != null) s.ChooseItem(0);
                    s.AutoBuy();
                    s.EndTurn();
                }
                mh.Poll(); mg.Poll(); mh.Poll(); mg.Poll();
                foreach (var s in new[] { host, guest }) if (s.Phase == SessionPhase.Fighting) s.SkipFight();
                mh.Poll(); mg.Poll();
                Assert.That(host.Desync, Is.Null, host.Desync);
                Assert.That(guest.Desync, Is.Null, guest.Desync);
                if (host.Phase == SessionPhase.FightOver && guest.Phase == SessionPhase.FightOver)
                {
                    Assert.That(host.StateHash(), Is.EqualTo(guest.StateHash()), $"round {host.Round}");
                    host.NextRound();
                    guest.NextRound();
                }
            }
            Assert.That(host.Phase, Is.EqualTo(SessionPhase.GameOver));
            Assert.That(guest.Phase, Is.EqualTo(SessionPhase.GameOver));
            Assert.That(guest.Game.Winner, Is.EqualTo(host.Game.Winner));
            Assert.That(host.Outcome(host.Fight.Result), Is.EqualTo(-guest.Outcome(guest.Fight.Result)), "one side's win is the other's loss");
        }

        [Test]
        public void WaitingForTheOtherTurn_BlocksBuying()
        {
            var (host, guest, mh, mg) = Linked("Elves", "Orcs");
            host.EndTurn();
            Assert.That(host.WaitingForOpponent);
            Assert.That(host.CanApply(Hommage.Core.Economy.TurnAction.Buy(host.Player(0).Faction.Lines[0].Base)), Is.False);
            mg.Poll();
            guest.EndTurn();   // the host's turn is already here: the guest's fight starts at once
            Assert.That(guest.Phase, Is.EqualTo(SessionPhase.Fighting).Or.EqualTo(SessionPhase.FightOver));
            mh.Poll();
            Assert.That(host.Phase, Is.EqualTo(SessionPhase.Fighting).Or.EqualTo(SessionPhase.FightOver));
        }

        [Test]
        public void DifferentVersions_AreRefused()
        {
            var (host, guest, mh, mg) = Linked("Humans", "Elves", guestVersion: "v2");
            Assert.That(mh.Status, Is.EqualTo(OnlineMatch.State.Failed));
            mg.Poll();
            Assert.That(mg.Status, Is.EqualTo(OnlineMatch.State.Failed));
            Assert.That(host.Online || guest.Online, Is.False);
        }

        [Test]
        public void Leaving_TellsTheOtherPlayer()
        {
            var (_, _, mh, mg) = Linked("Humans", "Elves");
            mg.Leave();
            mh.Poll();
            Assert.That(mh.Status, Is.EqualTo(OnlineMatch.State.Ended));
            Assert.That(mh.Error, Does.Contain("Bob"));
        }
    }
}
