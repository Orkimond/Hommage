using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    public class PairingTests
    {
        [Test]
        public void TwoPikemenPairUp_BothAttack_DamageSpillsAndOnlyTheTopSpears()
        {
            // Your example: 2 Pikemen take 3 -> one dies, the other takes 1, the attacker takes 2 from Spear.
            var pike = U("Pikeman", 2, 2, "Spear");
            var f = new Fight(new[] { pike, pike }, new[] { U("Wall", 0, 20), U("Brute", 3, 9) }, 0, null, stackSize: d => d.Name == "Pikeman" ? 2 : 1);
            f.Step();                                   // A plays a Pikeman; its twin stacks on top
            Assert.That(f.A.Queue.Count, Is.EqualTo(1));
            Assert.That(f.A.Queue[0].Partner, Is.Not.Null);
            Assert.That(f.A.Deck.Count, Is.EqualTo(0));
            f.Step();                                   // B plays Wall: the waiting pair... top waited; both Pikemen hit
            var wall = Find(f, "Wall");
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Attack && e.Actor.Def.Name == "Pikeman"), Is.EqualTo(2), "both units of the pair attack");
            f.Step();                                   // A rotates the pair: both hit again
            f.Step();                                   // B plays Brute (3 attack): hits the top Pikeman
            var spill = f.Events.FirstOrDefault(e => e.Type == FightEventType.PairSpill);
            Assert.That(spill, Is.Not.Null, "1 leftover damage spills into the Pikeman underneath");
            Assert.That(spill.Amount, Is.EqualTo(1));
            Assert.That(f.A.Queue.Single().Health, Is.EqualTo(1));
            Assert.That(f.Events.Count(e => e.Type == FightEventType.SpearStrike), Is.EqualTo(1), "only the top Pikeman's death triggers Spear");
            Assert.That(Find(f, "Brute").Health, Is.EqualTo(7));
        }

        [Test]
        public void PairingSwitchesOnInItsRound_TakingTheModifierSlot()
        {
            var rules = GameRules.Simulation();
            rules.UseModifiers = true;
            rules.UsePairing = true;
            var g = new Game(RulesData.Faction("Humans"), RulesData.Faction("Orcs"), new TrivialAI(), new TrivialAI(), rules, new SeededRng(6)).Run();
            int t1 = g.PairingRound[1];
            Assert.That(t1, Is.InRange(11, 15));
            Assert.That(g.PairingRound[2], Is.InRange(16, 20));
            if (g.Round >= t1) Assert.That(g.History[t1 - 1].Modifier, Does.StartWith("Pairing"));
            Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
        }
    }
}