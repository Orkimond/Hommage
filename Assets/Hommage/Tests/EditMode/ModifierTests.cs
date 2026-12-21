using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class ModifierTests
    {
        [Test]
        public void BankUnlocksByRound()
        {
            var bank = RoundModifier.Bank();
            Assert.That(bank.Count, Is.EqualTo(17));   // + Drill, Fresh Recruits, War Drums, Narrow Pass (21 Dec)
            Assert.That(bank.Where(m => m.AvailableFrom <= 2).Count(), Is.EqualTo(7));
            Assert.That(bank.Max(m => m.AvailableFrom), Is.EqualTo(16));
        }

        [Test]
        public void GamesWithModifiersFinish_AndRecordTheModifier()
        {
            foreach (var fa in T.RulesData.Factions)
            {
                var rules = GameRules.Simulation();
                rules.UseModifiers = true;
                var g = new Game(fa, T.RulesData.Faction("Orcs"), new ValueAI(ValueTable.Default(T.RulesData)), new TrivialAI(), rules, new SeededRng(3)).Run();
                Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
                Assert.That(g.History.Skip(1).All(r => r.Modifier != null), Is.True);
                Assert.That(g.History[0].Modifier, Is.Null, "nothing is available in round 1");
                Assert.That(g.History.All(r => r.GoldAfterTurn.All(x => x >= 0)), Is.True);
            }
        }

        [Test]
        public void ShiftingAPoolTimerFiresTicksThatAreNowDue()
        {
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new PassController(), new PassController(), new GameRules(), new SeededRng(1));
            g.PlayRound(); g.PlayRound();               // round 2: T1 pool 2, next tick round 3
            var p = g.Players[0];
            p.ShiftPoolTimer(1, 1, 2);                  // tick moves to round 2 -> fires now
            Assert.That(p.Pool(1), Is.EqualTo(3));
            g.PlayRound();                              // round 3: no tick any more (next is round 4)
            Assert.That(p.Pool(1), Is.EqualTo(3));
            g.PlayRound();
            Assert.That(p.Pool(1), Is.EqualTo(4));
        }
    }
}