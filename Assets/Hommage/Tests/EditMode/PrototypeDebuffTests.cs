using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>Prototypes (27 Dec, simulator only): debuffs, Wound and Immune outside the Mages.</summary>
    public class PrototypeDebuffTests
    {
        static Fight WithBonus(UnitDef[] a, UnitDef[] b, FightBonus bonusA = null, FightBonus bonusB = null) =>
            new Fight(a, b, 0, bonuses: new[] { bonusA, bonusB });

        [Test]
        public void StartCasts_HitTheFirstMatchingCards_ImmuneResists()
        {
            var f = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("Foot", 1, 3), U("Bow", 1, 3, "Ranged"), U("Ward", 1, 3, "Ranged", "Immune"), U("Bow2", 1, 3, "Ranged") },
                new FightBonus().Cast(3, 1, 2, d => d.Ranged));
            Assert.That(f.B.Deck[0].Blind, Is.False, "not ranged");
            Assert.That(f.B.Deck[1].Blind, Is.True);
            Assert.That(f.B.Deck[2].Blind, Is.False, "Immune resists (and uses up the cast)");
            Assert.That(f.B.Deck[3].Blind, Is.False, "only the first 2 ranged cards");
        }

        [Test]
        public void PierceImmune_DebuffsReachImmuneUnits()
        {
            var b = new FightBonus { PierceImmune = true }.Cast(0, 1, 9);
            var f = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("Ward", 1, 3, "Immune") }, b);
            Assert.That(f.B.Deck[0].Weak, Is.EqualTo(1));
        }

        [Test]
        public void HallowedGround_NoDebuffs()
        {
            var f = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("E", 1, 3) }, new FightBonus().Cast(0, 1, 9), new FightBonus { NoDebuffs = true });
            Assert.That(f.B.Deck[0].Weak, Is.EqualTo(0));
        }

        [Test]
        public void AppliesSlow_AndImmuneBlocksWoundSwitch()
        {
            var d = U("Gorgon", 1, 3, "Applies Slow", "Applies Blind");
            Assert.That(d.AppliesSlow && d.AppliesBlind && d.UsesStatuses);
            try
            {
                Fight.ImmuneBlocksWound = true;
                var f = new Fight(new[] { U("Biter", 1, 9, "Wound") }, new[] { U("Ward", 0, 9, "Immune") }, 0);
                LayOut(f, 1);
                f.Step();
                Assert.That(Find(f, "Ward").Health, Is.EqualTo(8), "hit");
                Assert.That(Find(f, "Ward").Wounded, Is.False);
            }
            finally { Fight.ImmuneBlocksWound = false; }
        }

        [Test]
        public void PrototypesStayOutOfTheGameUnlessSwitchedOn()
        {
            Assert.That(Items.Pool.Count(), Is.EqualTo(Items.All.Count));
            Assert.That(Battlefields.Pool.Count(), Is.EqualTo(Battlefields.All.Count));
            Assert.That(Mercenaries.All.Any(m => m.Name == "Hydra"), Is.False);
            Assert.That(Items.Prototypes.Where(i => i.Tier == 4).All(i => i.ExcludedFaction == "Mages"));
        }
    }
}
