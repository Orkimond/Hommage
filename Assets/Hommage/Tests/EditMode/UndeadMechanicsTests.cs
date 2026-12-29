using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    public class UndeadMechanicsTests
    {
        [Test]
        public void KeywordsParse()
        {
            var lich = U("Lich", 2, 3, "Ranged", "Revive 2");
            Assert.That(lich.Revive, Is.EqualTo(2));
            Assert.That(U("Skel", 1, 1, "Horde").Horde, Is.True);
            Assert.That(U("Reaper", 3, 6, "Heavy", "Reap").Reap, Is.True);
        }

        [Test]
        public void HordeStacksBySizeRule()
        {
            var skel = U("Skel", 1, 1, "Horde");
            var f = new Fight(new[] { skel, skel, skel }, new[] { U("Wall", 0, 20) }, 0, null, stackSize: d => d.Horde ? 3 : 1);
            f.Step();
            Assert.That(f.A.Queue.Count, Is.EqualTo(1));
            Assert.That(f.A.Queue[0].Stack().Count, Is.EqualTo(3), "a triple");
        }

        [Test]
        public void ReviveHealsTheStackThenBringsTheDeadBackWithTheOverheal()
        {
            // Your zombie example: one of a pair dies, Revive heals the survivor and the leftover raises the dead one.
            var z = U("Zombie", 2, 2, "Horde");
            var lich = U("Lich", 0, 3, "Ranged", "Revive 2");
            var f = new Fight(new[] { z, z, lich }, new[] { U("Brute", 3, 30) }, 0, null, stackSize: d => d.Horde ? 2 : 1);
            f.Step();   // A: zombie pair, waits
            f.Step();   // B: Brute arrives; both zombies hit it; Brute hits the top zombie for 3: it dies, 1 spills
            var stack = f.A.Queue.Single();
            Assert.That(stack.Health, Is.EqualTo(1));
            Assert.That(stack.Fallen.Count, Is.EqualTo(1));
            f.Step();   // A: Lich played to the front; Revive 2 heals the survivor +1, overheal 1 revives the dead zombie
            var zombies = f.A.Queue.First(u => u.Def.Name == "Zombie").Stack();
            Assert.That(zombies.Select(m => m.Health).ToArray(), Is.EqualTo(new[] { 2, 1 }));
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Revived), Is.EqualTo(1));
        }

        [Test]
        public void ReapAttacksAgainOncePerActivation()
        {
            var f = F(new[] { U("Reaper", 3, 6, "Heavy", "Reap") }, new[] { U("V1", 1, 1), U("V2", 1, 3), U("V3", 1, 1) });
            LayOut(f, 0);
            LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(QueueNames(f, 1), Is.EqualTo(new[] { "V2", "V3" }), "kills V1, reaps V2 once, stops");
            Assert.That(Find(f, "V2").Health, Is.EqualTo(1), "the Reap attack hits for 3 - 1 = 2");
        }

        [Test]
        public void ReviveNeverHealsTheCaster()
        {
            var grim = U("Grim", 4, 8, "Heavy", "Reap", "Revive 2");
            var f = F(new[] { grim, U("Ally", 1, 3) }, new[] { U("Wall", 0, 30) });
            LayOut(f, 0);
            LayOut(f, 1);
            var g = f.A.Queue.First(u => u.Def.Name == "Grim");
            var ally = f.A.Queue.First(u => u.Def.Name == "Ally");
            g.Health = 5;
            ally.Health = 2;
            f.Activate(g, false);
            Assert.That(g.Health, Is.EqualTo(5), "no self-heal");
            Assert.That(ally.Health, Is.EqualTo(3), "the ally is healed instead");
        }

        [Test]
        public void SimulatorStartItems_ArriveFreeInTheirRound()
        {
            var bones = GraveyardUpgrades.Named("Thick Bones");
            Game.StartItems = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<ItemDef>> { ["Undead"] = new System.Collections.Generic.List<ItemDef> { bones } };
            Game.StartItemsRound = 3;
            try
            {
                var g = new Game(T.Data.Faction("Undead"), T.Data.Faction("Humans"), new PassController(), new PassController(), GameRules.Simulation(), new SeededRng(4));
                for (int r = 1; r <= 2; r++) { g.PlayRound(); Assert.That(g.Players[0].Items, Has.No.Member(bones), "round " + r); }
                g.BeginRound();
                Assert.That(g.Players[0].Items.Count(i => i == bones), Is.EqualTo(1));
                Assert.That(g.Players[1].Items, Has.No.Member(bones), "only the named faction");
            }
            finally { Game.StartItems = null; Game.StartItemsRound = 1; }
        }
    }
}