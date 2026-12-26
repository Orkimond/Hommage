using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    public class DamageTests
    {
        [TestCase(2, 0, "", 2)]
        [TestCase(2, 1, "", 1)]
        [TestCase(1, 1, "", 0)]          // Armor can reduce damage to 0
        [TestCase(2, 2, "Heavy 1", 1)]   // Heavy x ignores x armor
        [TestCase(2, 1, "Heavy 1", 2)]
        [TestCase(2, 1, "Heavy 3", 2)]   // excess Heavy does not add damage
        [TestCase(2, 5, "Heavy", 2)]     // plain Heavy ignores all armor
        [TestCase(1, 1, "Pierce", 1)]    // Pierce: always at least 1
        [TestCase(1, 5, "Pierce", 1)]
        [TestCase(3, 1, "Pierce", 2)]    // Pierce never adds damage when armor lets more through
        public void DamageAfterArmor(int attack, int armor, string heavy, int expected)
        {
            var attacker = heavy == "" ? U("Att", attack, 1) : U("Att", attack, 1, heavy);   // "heavy" also carries Pierce cases
            var target = armor == 0 ? U("Tgt", 1, 9) : U("Tgt", 1, 9, "Armor " + armor);
            Assert.That(CombatMath.Damage(attacker, target, attack), Is.EqualTo(expected));
        }

        [TestCase("Heavy 1", 2)]   // Heavy Armor 1 ignores Heavy 1
        [TestCase("Heavy", 2)]     // and plain Heavy
        [TestCase("Pierce", 2)]
        [TestCase("", 2)]
        public void HeavyArmor(string attackerKeyword, int expected)
        {
            var attacker = attackerKeyword == "" ? U("Att", 3, 1) : U("Att", 3, 1, attackerKeyword);
            Assert.That(CombatMath.Damage(attacker, U("Tgt", 1, 9, "Heavy Armor 1"), 3), Is.EqualTo(expected));
            Assert.That(CombatMath.Damage(U("P", 1, 1, "Pierce"), U("Tgt", 1, 9, "Heavy Armor 1"), 1), Is.EqualTo(1), "Pierce: still at least 1");
        }
    }

    public class TargetingTests
    {
        static FightUnit Target(UnitDef attacker, params UnitDef[] enemyQueueFrontToBack)
        {
            var f = F(new[] { attacker }, enemyQueueFrontToBack);
            LayOut(f, 0);
            LayOut(f, 1);
            return f.ChooseTarget(f.A.Queue[0]);
        }

        [Test]
        public void Normal_HitsFront()
        {
            Assert.That(Target(U("M", 1, 5), U("F1", 1, 5), U("F2", 1, 1)).Def.Name, Is.EqualTo("F1"));
        }

        [Test]
        public void Protection_RedirectsPastRangedAndFlying()
        {
            var t = Target(U("M", 1, 5), U("Bow", 1, 1, "Ranged"), U("Bird", 1, 1, "Flying"), U("Foot", 1, 1));
            Assert.That(t.Def.Name, Is.EqualTo("Foot"));
        }

        [Test]
        public void Protection_AllProtected_HitsFront()
        {
            Assert.That(Target(U("M", 1, 5), U("Bow", 1, 1, "Ranged"), U("Bird", 1, 1, "Flying")).Def.Name, Is.EqualTo("Bow"));
        }

        [Test]
        public void HalfRangedGivesNoProtection()
        {
            Assert.That(Target(U("M", 1, 5), U("Giant", 3, 6, "Half-Ranged"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Giant"));
        }

        [Test]
        public void Flying_IgnoresAllProtection()
        {
            // F6: Flying and Mounted ignore protection from Ranged AND Flying units.
            Assert.That(Target(U("Fly", 1, 5, "Flying"), U("Bow", 1, 1, "Ranged"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Bow"));
            Assert.That(Target(U("Fly", 1, 5, "Flying"), U("Bird", 1, 1, "Flying"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Bird"));
        }

        [Test]
        public void Mounted_IgnoresAllProtection()
        {
            Assert.That(Target(U("Rider", 1, 5, "Mounted"), U("Bow", 1, 1, "Ranged"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Bow"));
            Assert.That(Target(U("Rider", 1, 5, "Mounted"), U("Bird", 1, 1, "Flying"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Bird"));
        }

        [Test]
        public void Ranged_SnipesFirstKillableFromTheFront()
        {
            var t = Target(U("Archer", 2, 5, "Ranged"), U("Tough", 1, 5), U("Weak", 1, 2), U("Weaker", 1, 1));
            Assert.That(t.Def.Name, Is.EqualTo("Weak"));
        }

        [Test]
        public void Ranged_KillCheckAccountsForArmor()
        {
            var t = Target(U("Archer", 2, 5, "Ranged"), U("Tough", 1, 5), U("Plated", 1, 2, "Armor 1"), U("Weak", 1, 2));
            Assert.That(t.Def.Name, Is.EqualTo("Weak"));
        }

        [Test]
        public void Ranged_CanSnipeFlyingAndRanged()
        {
            Assert.That(Target(U("Archer", 2, 5, "Ranged"), U("Tough", 1, 5), U("Bird", 1, 2, "Flying")).Def.Name, Is.EqualTo("Bird"));
            Assert.That(Target(U("Archer", 2, 5, "Ranged"), U("Tough", 1, 5), U("Bow", 1, 2, "Ranged")).Def.Name, Is.EqualTo("Bow"));
        }

        [Test]
        public void Ranged_NothingKillable_HitsTheFrontUnit_EvenIfProtected()
        {
            // Balance change 2: the fallback is the front unit, not redirected by protection.
            var t = Target(U("Archer", 1, 5, "Ranged"), U("Bow", 1, 5, "Ranged"), U("Foot", 1, 5));
            Assert.That(t.Def.Name, Is.EqualTo("Bow"));
        }

        [Test]
        public void Ranged_PrefersTheKillWastingLeastDamage()
        {
            // Small (1 hp) is nearer the front but wastes 2; Exact (3 hp) wastes 0.
            var t = Target(U("Archer", 3, 5, "Ranged"), U("Tough", 1, 9), U("Small", 1, 1), U("Exact", 1, 3));
            Assert.That(t.Def.Name, Is.EqualTo("Exact"));
        }

        [Test]
        public void Ranged_EqualWaste_PrefersNearestTheFront()
        {
            var t = Target(U("Archer", 2, 5, "Ranged"), U("Tough", 1, 9), U("First", 1, 2), U("Second", 1, 2));
            Assert.That(t.Def.Name, Is.EqualTo("First"));
        }

        [Test]
        public void Ranged_WasteIsMeasuredAfterArmor()
        {
            // 3 attack: Plated (2 hp, Armor 1) takes 2 -> waste 0; Bare (2 hp) takes 3 -> waste 1.
            var t = Target(U("Archer", 3, 5, "Ranged"), U("Bare", 1, 2), U("Plated", 1, 2, "Armor 1"));
            Assert.That(t.Def.Name, Is.EqualTo("Plated"));
        }

        [Test]
        public void Flying_UsesTheSameKillRule()
        {
            Assert.That(Target(U("Fly", 2, 5, "Flying"), U("Tough", 1, 9), U("Weak", 1, 1), U("Exact", 1, 2)).Def.Name, Is.EqualTo("Exact"));
            Assert.That(Target(U("Fly", 2, 5, "Flying"), U("Tough", 1, 9), U("Tougher", 1, 9)).Def.Name, Is.EqualTo("Tough"));
        }

        [Test]
        public void Mounted_DoesNotSnipe()
        {
            Assert.That(Target(U("Rider", 2, 5, "Mounted"), U("Tough", 1, 9), U("Weak", 1, 1)).Def.Name, Is.EqualTo("Tough"));
        }

        [Test]
        public void HalfRanged_SkipsRanged_ButCanHitFlying()
        {
            var t = Target(U("Giant", 3, 6, "Half-Ranged"),
                U("Tough", 1, 9), U("Bow", 1, 1, "Ranged"), U("Bird", 1, 1, "Flying"), U("Foot", 1, 3));
            Assert.That(t.Def.Name, Is.EqualTo("Bird"));
            t = Target(U("Giant", 3, 6, "Half-Ranged"), U("Tough", 1, 9), U("Bow", 1, 1, "Ranged"), U("Foot", 1, 3));
            Assert.That(t.Def.Name, Is.EqualTo("Foot"));
        }

        [Test]
        public void HalfRanged_NothingKillable_HitsFront()
        {
            var t = Target(U("Giant", 3, 6, "Half-Ranged"), U("Tough", 1, 9), U("Bow", 1, 1, "Ranged"), U("Foot", 1, 4));
            Assert.That(t.Def.Name, Is.EqualTo("Tough"));
        }

        [Test]
        public void EmptyEnemyQueue_NoTarget()
        {
            var f = F(new[] { U("M", 1, 1) }, new[] { U("E", 1, 1) });
            LayOut(f, 0);
            Assert.That(f.ChooseTarget(f.A.Queue[0]), Is.Null);
        }
    }

    public class LongReachAndHeadshotTests
    {
        static FightUnit Target(UnitDef attacker, params UnitDef[] enemyQueueFrontToBack)
        {
            var f = F(new[] { attacker }, enemyQueueFrontToBack);
            LayOut(f, 0);
            LayOut(f, 1);
            return f.ChooseTarget(f.A.Queue[0]);
        }

        static Fight Shoot(UnitDef attacker, params UnitDef[] enemies)
        {
            var f = F(new[] { attacker }, enemies);
            LayOut(f, 0);
            LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            return f;
        }

        [Test]
        public void LongReach_HitsTheFlyerInFront()
        {
            // user, 27 Dec: Spearmen and Pikemen ignore flying protection
            Assert.That(Target(U("Pike", 1, 5), U("Bird", 1, 1, "Flying"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Foot"));
            Assert.That(Target(U("Pike", 1, 5, "Long Reach"), U("Bird", 1, 1, "Flying"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Bird"));
        }

        [Test]
        public void LongReach_RangedStillProtects()
        {
            Assert.That(Target(U("Pike", 1, 5, "Long Reach"), U("Bow", 1, 1, "Ranged"), U("Bird", 1, 1, "Flying"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Bird"));
            Assert.That(Target(U("Pike", 1, 5, "Long Reach"), U("Bow", 1, 1, "Ranged"), U("Foot", 1, 1)).Def.Name, Is.EqualTo("Foot"));
        }

        [TestCase(3, 3, true)]    // 2 attack into Armor 2 does 0; 2 + 1 ignoring armor kills 3 health
        [TestCase(4, 1, false)]   // 3 would not kill 4: a normal hit, 2 - 1 armor
        public void Headshot_KillsThroughArmorOrHitsNormally(int health, int expectedDamage, bool isHeadshot)
        {
            var f = Shoot(U("Sn", 2, 5, "Headshot"), U("Plated", 1, health, "Armor " + (isHeadshot ? 2 : 1)));
            var hit = f.Events.First(e => e.Type == FightEventType.Attack);
            Assert.That(hit.Amount, Is.EqualTo(expectedDamage));
            Assert.That(hit.Headshot, Is.EqualTo(isHeadshot));
            if (isHeadshot) Assert.That(hit.Blocked, Is.EqualTo(0));
        }

        [Test]
        public void Headshot_AddsOneEvenWithoutArmor()
        {
            var f = Shoot(U("Sn", 2, 5, "Headshot"), U("Bare", 1, 3));
            Assert.That(f.Events.First(e => e.Type == FightEventType.Attack).Amount, Is.EqualTo(3));
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Death && e.Actor.Def.Name == "Bare"), Is.True);
        }

        [Test]
        public void Headshot_CountsWhenARangedUnitLooksForAKill()
        {
            Assert.That(Target(U("Archer", 2, 5, "Ranged"), U("Tough", 1, 9), U("Plated", 1, 3, "Armor 2")).Def.Name, Is.EqualTo("Tough"));
            Assert.That(Target(U("Archer", 2, 5, "Ranged", "Headshot"), U("Tough", 1, 9), U("Plated", 1, 3, "Armor 2")).Def.Name, Is.EqualTo("Plated"));
        }
    }

    public class SpearTests
    {
        [Test]
        public void SpearStrikesItsKiller()
        {
            var f = F(new[] { U("Sp", 1, 1, "Spear") }, new[] { U("Hitter", 2, 3) });
            f.Run();
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.BWins));
            Assert.That(Find(f, "Hitter").Health, Is.EqualTo(1)); // 1 from the waiting hit, 1 from the Spear
            Assert.That(f.Events.Count(e => e.Type == FightEventType.SpearStrike), Is.EqualTo(1));
        }

        [TestCase(true, 2)]
        [TestCase(false, 1)]
        public void HeavyCountsInTheSpearStrike(bool heavy, int expected)
        {
            // user, 26 Dec: the Unicorn (Spear, Heavy 1) strikes its armoured killer through the armour
            var uni = heavy ? U("Uni", 2, 1, "Spear", "Heavy 1") : U("Uni", 2, 1, "Spear");
            var f = F(new[] { uni }, new[] { U("Knight", 3, 20, "Armor 1") });
            f.Run();
            Assert.That(f.Events.First(e => e.Type == FightEventType.SpearStrike).Amount, Is.EqualTo(expected));
        }

        [TestCase("Ranged")]
        [TestCase("Half-Ranged")]
        public void NoSpearStrikeAgainstRangedKillers(string keyword)
        {
            var f = F(new[] { U("Sp", 1, 1, "Spear") }, new[] { U("Shooter", 2, 3, keyword) });
            f.Run();
            Assert.That(Find(f, "Shooter").Health, Is.EqualTo(2));
            Assert.That(f.Events.Any(e => e.Type == FightEventType.SpearStrike), Is.False);
        }

        [Test]
        public void SpearUsesArmorRules()
        {
            var f = F(new[] { U("Sp", 1, 1, "Spear") }, new[] { U("Plated", 2, 3, "Armor 1") });
            f.Run();
            Assert.That(Find(f, "Plated").Health, Is.EqualTo(3));
        }

        [Test]
        public void SpearKilledInExchange_GetsSpearStrikeAndItsOwnAttack()
        {
            // F2: the new Pike dies to the waiting unit, strikes back with Spear, then still makes its own attack.
            var f = F(new[] { U("Waiter", 2, 5) }, new[] { U("Pike", 2, 2, "Spear") });
            f.Run();
            var types = f.Events.Select(e => e.Type).ToArray();
            Assert.That(types, Is.EqualTo(new[]
            {
                FightEventType.Played, FightEventType.Waiting,
                FightEventType.Played, FightEventType.WaitingStrikes,
                FightEventType.Attack, FightEventType.Death,
                FightEventType.SpearStrike, FightEventType.Attack,
                FightEventType.FightEnd,
            }));
            Assert.That(Find(f, "Waiter").Health, Is.EqualTo(1));
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.AWins));
        }
    }

    public class CleaveTests
    {
        static Fight Swing(UnitDef troll, params UnitDef[] enemies)
        {
            var f = F(new[] { troll }, enemies);
            LayOut(f, 0);
            LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            return f;
        }

        [Test]
        public void OverflowCarriesThroughArmor()
        {
            var f = Swing(U("Troll", 4, 5, "Cleave"), U("V1", 1, 1), U("V2", 1, 2, "Armor 1"), U("V3", 1, 1));
            // 4 into V1 (1 hp): overflow 3 -> V2 takes 3-1 = 2 and dies with no overflow left.
            Assert.That(QueueNames(f, 1), Is.EqualTo(new[] { "V3" }));
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(1));
        }

        [Test]
        public void CleaveCarriesOnceSuperCleaveChains()
        {
            // 20 Dec 2026: plain Cleave carries into one unit; Super Cleave keeps going while it kills.
            var f = Swing(U("Troll", 4, 5, "Cleave"), U("V1", 1, 1), U("V2", 1, 1, "Armor 1"), U("V3", 1, 1));
            Assert.That(f.B.Queue.Count, Is.EqualTo(1));
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Cleave), Is.EqualTo(1));
            var s = Swing(U("Dragon", 4, 5, "Super Cleave"), U("V1", 1, 1), U("V2", 1, 1, "Armor 1"), U("V3", 1, 1));
            Assert.That(s.B.Queue.Count, Is.EqualTo(0));
            Assert.That(s.Events.Count(e => e.Type == FightEventType.Cleave), Is.EqualTo(2));
        }

        [Test]
        public void NoSpearFromOverflowKills()
        {
            var f = Swing(U("Troll", 4, 5, "Cleave"), U("V1", 1, 1, "Spear"), U("V2", 3, 1, "Spear"));
            Assert.That(f.B.Queue.Count, Is.EqualTo(0));
            Assert.That(f.A.Queue[0].Health, Is.EqualTo(4), "only V1 (killed by the attack itself) strikes back");
            Assert.That(f.Events.Count(e => e.Type == FightEventType.SpearStrike), Is.EqualTo(1));
        }

        [Test]
        public void NoOverflowWithoutCleave()
        {
            var f = Swing(U("Brute", 4, 5), U("V1", 1, 1), U("V2", 1, 1));
            Assert.That(QueueNames(f, 1), Is.EqualTo(new[] { "V2" }));
        }
    }

    public class HealTests
    {
        [Test]
        public void HealsSelfBeforeAttacking()
        {
            var f = F(new[] { U("Priest", 1, 3, "Ranged", "Heal 1") }, new[] { U("Brute", 2, 9) });
            f.Step(); f.Step(); // Priest waits, Brute arrives: Priest 1 -> Brute, Brute 2 -> Priest (no one to hide behind)
            Assert.That(Find(f, "Priest").Health, Is.EqualTo(1));
            f.Step(); // Priest rotates: heals itself, then attacks
            Assert.That(Find(f, "Priest").Health, Is.EqualTo(2));
            Assert.That(Find(f, "Brute").Health, Is.EqualTo(7));
            var turn3 = f.Events.Where(e => e.Turn == 3).Select(e => e.Type).ToArray();
            Assert.That(turn3, Is.EqualTo(new[] { FightEventType.Rotated, FightEventType.Heal, FightEventType.Attack }));
        }

        [Test]
        public void HealIsCappedAtMaxHealth()
        {
            var f = F(new[] { U("Priest", 1, 3, "Ranged", "Heal 5") }, new[] { U("Brute", 2, 9) });
            f.Step(); f.Step(); f.Step();
            Assert.That(Find(f, "Priest").Health, Is.EqualTo(3));
            Assert.That(f.Events.First(e => e.Type == FightEventType.Heal).Amount, Is.EqualTo(2));
        }

        [Test]
        public void HealsTheDamagedAllyNearestTheFront()
        {
            var f = F(new[] { U("Healer", 0, 5, "Heal 2"), U("Hurt1", 1, 5), U("Hurt2", 1, 5) }, new[] { U("Dummy", 0, 50) });
            LayOut(f, 0);
            LayOut(f, 1);
            Find(f, "Hurt1").Health = 4;
            Find(f, "Hurt2").Health = 1;
            f.Activate(f.A.Queue[0], false);
            Assert.That(Find(f, "Hurt1").Health, Is.EqualTo(5));
            Assert.That(Find(f, "Hurt2").Health, Is.EqualTo(1));
        }
    }

    public class MultiAttackTests
    {
        [Test]
        public void TwoSeparateAttacksRetargetAfterAKill()
        {
            var f = F(new[] { U("Twin", 1, 5, "Attacks 2") }, new[] { U("V1", 1, 1), U("V2", 1, 1) });
            LayOut(f, 0);
            LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.B.Queue.Count, Is.EqualTo(0));
        }

        [Test]
        public void ArmorAppliesToEachAttack()
        {
            var f = F(new[] { U("Twin", 2, 5, "Attacks 2") }, new[] { U("Plated", 1, 5, "Armor 1") });
            LayOut(f, 0);
            LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(3));
        }

        [Test]
        public void SecondAttackLostIfSpearKillsAttacker()
        {
            var f = F(new[] { U("Twin", 1, 1, "Attacks 2") }, new[] { U("Sp", 1, 1, "Spear"), U("V2", 1, 1) });
            LayOut(f, 0);
            LayOut(f, 1);
            var twin = f.A.Queue[0];
            f.Activate(twin, false);
            Assert.That(twin.IsDead, Is.True);
            Assert.That(Find(f, "V2").Health, Is.EqualTo(1));
        }
    }

    public class ShieldTests
    {
        [Test]
        public void HighestTierShieldIsSetAside_AndPlacedAtTheBackWithTheFirstCard()
        {
            var b = new[] { UT("S1", 1, false, 1, 1, "Shield"), UT("S4", 4, false, 1, 3, "Shield"), U("X", 1, 1) };
            var f = F(new[] { U("Dummy", 0, 9) }, b, first: 1);
            Assert.That(f.B.SetAsideShield.Def.Name, Is.EqualTo("S4"));
            Assert.That(f.B.Deck.Select(u => u.Def.Name).ToArray(), Is.EqualTo(new[] { "S1", "X" }));

            f.Step();
            Assert.That(QueueNames(f, 1), Is.EqualTo(new[] { "S1", "S4" }));
            Assert.That(f.B.SetAsideShield, Is.Null);
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Attack && e.Actor.Def.Name == "S4"), Is.False,
                "the Shield unit does not attack when placed");
        }

        [Test]
        public void UpgradedShieldOutranksItsBase()
        {
            var b = new[] { UT("Spearman", 1, false, 1, 2, "Shield"), UT("Pikeman", 1, true, 2, 2, "Shield"), U("X", 1, 1) };
            var f = F(new[] { U("Dummy", 0, 9) }, b);
            Assert.That(f.B.SetAsideShield.Def.Name, Is.EqualTo("Pikeman"));
        }

        [Test]
        public void ShieldAsOnlyCardIsPlayedNormally()
        {
            var f = F(new[] { U("Dummy", 0, 9) }, new[] { U("S", 1, 1, "Shield") });
            Assert.That(f.B.SetAsideShield, Is.Null);
            Assert.That(f.B.Deck.Count, Is.EqualTo(1));
        }

        [Test]
        public void OnlyOneShieldIsSetAside()
        {
            var f = F(new[] { U("Dummy", 0, 9) }, new[] { U("S1", 1, 1, "Shield"), U("S2", 1, 1, "Shield"), U("S3", 1, 1, "Shield") });
            Assert.That(f.B.Deck.Count, Is.EqualTo(2));
        }
    }
}
