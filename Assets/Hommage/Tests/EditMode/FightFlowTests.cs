using System.Linq;
using Hommage.Core.Combat;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>Turn order, queue orientation, waiting attackers, fight end and stalemates.</summary>
    public class FightFlowTests
    {
        [Test]
        public void FirstUnitWaits_ThenSimultaneousExchange_BothDie_IsMutualDraw()
        {
            var f = F(new[] { U("W1", 1, 1) }, new[] { U("W2", 1, 1) });

            f.Step();
            Assert.That(f.A.Waiting?.Def.Name, Is.EqualTo("W1"));

            f.Step();
            var types = f.Events.Select(e => e.Type).ToArray();
            Assert.That(types, Is.EqualTo(new[]
            {
                FightEventType.Played, FightEventType.Waiting,
                FightEventType.Played, FightEventType.WaitingStrikes,
                FightEventType.Attack, FightEventType.Death,      // W1 kills W2 first...
                FightEventType.Attack, FightEventType.Death,      // ...and W2 still attacks before dying
                FightEventType.FightEnd,
            }));
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.Draw));
            Assert.That(f.Result.Reason, Is.EqualTo(FightEndReason.MutualElimination));
            Assert.That(f.Result.PointsA, Is.EqualTo(0), "a draw scores for neither");
            Assert.That(f.Result.PointsB, Is.EqualTo(0));
        }

        [Test]
        public void NewestCardIsAtTheFront_AndRotationMovesBackToFront()
        {
            var f = F(new[] { U("X", 1, 9), U("Y", 1, 9) }, new[] { U("Wall", 0, 20) });
            f.Step(); // A plays X (waits)
            f.Step(); // B plays Wall (exchange)
            f.Step(); // A plays Y
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Y", "X" }));
            f.Step(); // B rotates Wall
            f.Step(); // A's deck is empty: X rotates from the back to the front
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "X", "Y" }));
            Assert.That(f.Events.Last().Type, Is.EqualTo(FightEventType.Attack));
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Rotated), Is.EqualTo(2));
            Assert.That(Find(f, "Wall").Health, Is.EqualTo(17));
        }

        [Test]
        public void OnlyTheActivatedUnitAttacks()
        {
            var f = F(new[] { U("X", 1, 9), U("Y", 1, 9) }, new[] { U("Wall", 0, 20) });
            f.Step(); f.Step(); f.Step();
            // Turn 3: only Y attacked; X stayed quiet behind it.
            var turn3Attacks = f.Events.Where(e => e.Turn == 3 && e.Type == FightEventType.Attack).ToList();
            Assert.That(turn3Attacks.Count, Is.EqualTo(1));
            Assert.That(turn3Attacks[0].Actor.Def.Name, Is.EqualTo("Y"));
        }

        [Test]
        public void SecondPlayerCanGoFirst()
        {
            var f = F(new[] { U("X", 1, 9) }, new[] { U("Z", 1, 9) }, first: 1);
            f.Step();
            Assert.That(QueueNames(f, 1), Is.EqualTo(new[] { "Z" }));
            Assert.That(f.A.Queue.Count, Is.EqualTo(0));
        }

        [Test]
        public void Elimination_WinnerGetsThePoint()
        {
            var f = F(new[] { U("Big", 5, 5) }, new[] { U("Small", 1, 1) });
            var r = f.Run();
            Assert.That(r.Outcome, Is.EqualTo(FightOutcome.AWins));
            Assert.That(r.Reason, Is.EqualTo(FightEndReason.Elimination));
            Assert.That((r.PointsA, r.PointsB), Is.EqualTo((1, 0)));
            Assert.That(Find(f, "Big").Health, Is.EqualTo(4), "Small still attacks as it dies in the exchange");
        }

        [Test]
        public void ArmorVsWeakAttack_RepeatsState_IsStalemateDraw()
        {
            var f = F(new[] { U("P", 1, 3, "Armor 1") }, new[] { U("Q", 1, 3, "Armor 1") });
            var r = f.Run();
            Assert.That(r.Outcome, Is.EqualTo(FightOutcome.Draw));
            Assert.That(r.Reason, Is.EqualTo(FightEndReason.Stalemate));
            Assert.That((r.PointsA, r.PointsB), Is.EqualTo((0, 0)));
            Assert.That(r.Activations, Is.EqualTo(4));
        }

        [Test]
        public void HealLoop_IsStalemateDraw()
        {
            // Each side's healer undoes the 1 damage it takes per cycle.
            var f = F(new[] { U("H1", 1, 3, "Heal 1") }, new[] { U("H2", 1, 3, "Heal 1") });
            var r = f.Run();
            Assert.That(r.Reason, Is.EqualTo(FightEndReason.Stalemate));
        }

        [Test]
        public void ActivationCapEndsFightAsDraw()
        {
            var f = new Fight(new[] { U("P", 1, 3, "Armor 1") }, new[] { U("Q", 1, 3, "Armor 1") }, 0, null, activationCap: 2);
            var r = f.Run();
            Assert.That(r.Reason, Is.EqualTo(FightEndReason.ActivationCap));
            Assert.That(r.Outcome, Is.EqualTo(FightOutcome.Draw));
        }

        [Test]
        public void EmptyArmyLosesImmediately()
        {
            var f = F(new[] { U("X", 1, 1) }, new Hommage.Core.Data.UnitDef[0]);
            Assert.That(f.IsOver, Is.True);
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.AWins));
            Assert.That(f.Result.Activations, Is.EqualTo(0));
        }

        [Test]
        public void WaitingUnitHitsTheNewCard_NotTheShieldPlacedWithIt()
        {
            // F1: B's first card arrives together with its set-aside Shield unit.
            var f = F(new[] { U("Archer", 1, 5, "Ranged") },
                      new[] { U("Front", 1, 3), U("Guard", 1, 1, "Shield") });
            f.Step(); // Archer waits
            f.Step(); // Front played, Guard placed at the back, Archer strikes Front
            Assert.That(QueueNames(f, 1), Is.EqualTo(new[] { "Front", "Guard" }));
            Assert.That(Find(f, "Guard").Health, Is.EqualTo(1), "Archer could have sniped Guard but must hit the new card");
            Assert.That(Find(f, "Front").Health, Is.EqualTo(2));
            Assert.That(Find(f, "Archer").Health, Is.EqualTo(4));
        }

        [Test]
        public void WaitingUnitKeepsItsRemainingAttacks()
        {
            var f = F(new[] { U("Twin", 1, 5, "Attacks 2") }, new[] { U("V1", 1, 1), U("V2", 1, 1) }, first: 1);
            f.Step(); // B plays V1, waits
            f.Step(); // A plays Twin: V1 (waiting) hits Twin; Twin kills V1, second attack has no target -> waits with 1
            Assert.That(f.A.Waiting?.Def.Name, Is.EqualTo("Twin"));
            Assert.That(f.A.WaitingAttacks, Is.EqualTo(1));
            f.Step(); // B plays V2: Twin uses its 1 remaining attack, V2 still swings back
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.AWins));
            Assert.That(Find(f, "Twin").Health, Is.EqualTo(3));
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Attack && e.Actor.Def.Name == "Twin"), Is.EqualTo(2));
        }
    }
}
