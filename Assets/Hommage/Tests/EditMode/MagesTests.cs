using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>The Mages faction (the user's Tower-inspired design, 24 Dec 2026): statuses, the Guild, the University.</summary>
    public class MagesStatusTests
    {
        static Fight WithBonus(UnitDef[] a, UnitDef[] b, FightBonus bonusA = null, FightBonus bonusB = null) =>
            new Fight(a, b, 0, bonuses: new[] { bonusA, bonusB });

        [Test]
        public void Weak_LowersTheNextAttackOnly()
        {
            var f = F(new[] { U("Gremlin", 1, 5, "Applies Weak 1") }, new[] { U("Brute", 3, 9) });
            LayOut(f, 1);
            f.Step();   // A's Gremlin hits the Brute and weakens it
            Assert.That(Find(f, "Brute").Weak, Is.EqualTo(1));
            f.Step();   // B: nothing left to play; the Brute rotates and hits for 3 - 1
            Assert.That(Find(f, "Gremlin").Health, Is.EqualTo(5 - 2));
            Assert.That(Find(f, "Brute").Weak, Is.EqualTo(0), "used up");
        }

        [Test]
        public void Vulnerable_AddsToTheNextDamage_ThenIsUsedUp()
        {
            var f = F(new[] { U("Golem", 1, 9, "Applies Vulnerable 2"), U("Hitter", 1, 9) }, new[] { U("Target", 0, 20) });
            LayOut(f, 1);
            f.Step();   // Golem: 1 damage, then Vulnerable 2
            Assert.That(Find(f, "Target").Health, Is.EqualTo(19));
            f.Step();
            f.Step();   // Hitter: 1 + 2
            Assert.That(Find(f, "Target").Health, Is.EqualTo(16));
            Assert.That(Find(f, "Target").Vulnerable, Is.EqualTo(0));
        }

        [Test]
        public void Vulnerable_IsAddedBeforeArmor()
        {
            // user, 26 Dec: a 1-attack unit gets through 1 armor on a Vulnerable target, and uses the Vulnerable up
            var f = F(new[] { U("Golem", 1, 9, "Applies Vulnerable 2", "Heavy 1"), U("Hitter", 1, 9) }, new[] { U("Target", 0, 20, "Armor 1") });
            LayOut(f, 1);
            f.Step();   // Golem: Heavy gets through the armor for 1, then Vulnerable 2
            Assert.That(Find(f, "Target").Health, Is.EqualTo(19));
            Assert.That(Find(f, "Target").Vulnerable, Is.EqualTo(2));
            f.Step();
            f.Step();   // Hitter: 1 + 2 - 1 armor
            Assert.That(Find(f, "Target").Health, Is.EqualTo(17));
            Assert.That(Find(f, "Target").Vulnerable, Is.EqualTo(0));
        }

        [Test]
        public void Burn_DamagesAfterTheUnitsNextActivation_IgnoringArmor()
        {
            var f = F(new[] { U("Djinn", 1, 9, "Applies Burn 1") }, new[] { U("Knight", 0, 5, "Armor 3") });
            LayOut(f, 1);
            f.Step();   // the hit is blocked by armour, but Burn 1 is applied
            Assert.That(Find(f, "Knight").Burn, Is.EqualTo(1));
            f.Step();   // the Knight activates, then burns
            Assert.That(Find(f, "Knight").Health, Is.EqualTo(4));
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Machine && e.Actor.Def.Name == "Burn"));
        }

        [Test]
        public void StrengthenAlly_BuffsAnotherUnit_UsedOnItsNextAttack()
        {
            var f = F(new[] { U("Front", 1, 9), U("Alchemist", 0, 9, "Strengthen Ally 1") }, new[] { U("Target", 0, 30) });
            LayOut(f, 1);
            f.Step();   // Front hits for 1
            f.Step();
            f.Step();   // Alchemist played: Front gets Strengthen 1
            Assert.That(Find(f, "Front").Strengthen, Is.EqualTo(1));
            f.Step();
            f.Step();   // A rotates Front: 1 + 1
            Assert.That(Find(f, "Target").Health, Is.EqualTo(30 - 1 - 2));
        }

        [Test]
        public void Toughen_IsArmorAgainstTheNextHit()
        {
            var f = F(new[] { U("Hitter", 3, 9) }, new[] { U("Wall", 0, 9) });
            LayOut(f, 1);
            Find(f, "Wall").Toughen = 2;
            f.Step();
            Assert.That(Find(f, "Wall").Health, Is.EqualTo(9 - 1));
            Assert.That(Find(f, "Wall").Toughen, Is.EqualTo(0));
        }

        [Test]
        public void Blind_Slow_Haste_ChangeTheNextAttacksTargeting()
        {
            // An archer normally picks the enemy it can kill; blinded it hits like melee (the front, respecting protection).
            var f = F(new[] { U("Archer", 1, 5, "Ranged") }, new[] { U("Front", 0, 9), U("Weakling", 0, 1) });
            LayOut(f, 0); LayOut(f, 1);
            Assert.That(f.ChooseTarget(f.A.Queue[0]).Def.Name, Is.EqualTo("Weakling"));
            f.A.Queue[0].Blind = 1;
            Assert.That(f.ChooseTarget(f.A.Queue[0]).Def.Name, Is.EqualTo("Front"));
            // A melee unit behind a protected archer: Haste lets it ignore the protection.
            var g = F(new[] { U("Foot", 1, 5) }, new[] { U("Bow", 0, 3, "Ranged"), U("Back", 0, 3) });
            LayOut(g, 0); LayOut(g, 1);
            Assert.That(g.ChooseTarget(g.A.Queue[0]).Def.Name, Is.EqualTo("Back"));
            g.A.Queue[0].Haste = 1;
            Assert.That(g.ChooseTarget(g.A.Queue[0]).Def.Name, Is.EqualTo("Bow"));
        }

        static string FirstStatus(UnitDef attacker, UnitDef target)
        {
            var f = F(new[] { attacker }, new[] { target });
            LayOut(f, 1);
            f.Step();
            return f.Events.Where(e => e.Type == FightEventType.Status).Select(e => e.Note).FirstOrDefault();
        }

        [Test]
        public void MagicalAttacks_PickADebuffThatSuitsTheTarget()
        {
            // targets that suit exactly one debuff (health 2 and attack 0-1, so neither Vulnerable nor Weak suits)
            var cases = new (UnitDef target, string magic, string advanced)[]
            {
                (U("Bow", 0, 2, "Ranged"), "Blind 1", "Blind 2"), (U("Bird", 0, 2, "Flying"), "Slow 1", "Slow 2"), (U("Knight", 0, 2, "Armor 1"), "Burn 1", "Burn 2"),
                (U("Brute", 3, 2), "Weak 1", "Weak 2"), (U("Big", 1, 9), "Vulnerable 1", "Vulnerable 2"),
            };
            foreach (var (target, magic, advanced) in cases)
            {
                Assert.That(FirstStatus(U("Mage", 1, 5, "Ranged", "Magical Attack"), target), Does.StartWith(magic), target.Name);
                Assert.That(FirstStatus(U("Archmage", 1, 5, "Ranged", "Advanced Magical Attack"), target), Does.StartWith(advanced), target.Name);
            }
            // a target nothing suits gets Weak, Vulnerable or Burn
            for (int seed = 0; seed < 6; seed++)
                Assert.That(FirstStatus(U("Mage", 1, 5, "Ranged", "Magical Attack"), U("Tiny" + seed, 1, 2)), Does.StartWith("Weak 1").Or.StartWith("Vulnerable 1").Or.StartWith("Burn 1"));
            // a ranged flyer with 3+ health can get any of Blind, Slow or Vulnerable, never Weak or Burn
            for (int k = 0; k < 6; k++)
                Assert.That(FirstStatus(U("Mage", 1, 5, "Ranged", "Magical Attack"), U("Harpy" + k, 1, 5, "Ranged", "Flying")), Does.StartWith("Blind").Or.StartWith("Slow").Or.StartWith("Vulnerable"));
        }

        [Test]
        public void Guild_GivesBlindOnlyToRanged_AndSlowOnlyToFlyingOrMounted()
        {
            var g = WithBonus(new[] { U("Mine", 1, 3) }, new[] { U("Foot", 0, 9) }, new FightBonus { GuildLevel = 9 });
            var debuffs = g.Events.Where(e => e.Type == FightEventType.Status && e.Turn == 0 && e.Target.Side == 1).Select(e => e.Note).ToList();
            Assert.That(debuffs.Count, Is.GreaterThan(0));
            Assert.That(debuffs.Any(n => n.StartsWith("Blind") || n.StartsWith("Slow")), Is.False);
        }

        [Test]
        public void Weak_OnlyTheFirstAttack()
        {
            // user, 27 Dec: Weak only applies to the first attack (before: all of that turn's attacks)
            var f = F(new[] { U("Gremlin", 1, 9, "Applies Weak 1") }, new[] { U("Djinn", 3, 9, "Attacks 2") });
            LayOut(f, 1);
            f.Step();   // the Gremlin weakens the Djinn
            f.Step();   // the Djinn hits twice: 3 - 1, then 3
            Assert.That(Find(f, "Gremlin").Health, Is.EqualTo(9 - 2 - 3));
            Assert.That(Find(f, "Djinn").Weak, Is.EqualTo(0), "used up by the first attack");
        }

        [Test]
        public void Strengthen_AddsAttack_HasteBringsSweep()
        {
            // user, 31 Dec evening: Strengthen is +attack only; Haste brings Sweep (not on top of the unit's own)
            var skel = U("Skel", 0, 9, "Horde");
            var f = new Fight(new[] { U("Hitter", 2, 30) }, new[] { skel, skel, skel }, 0, null, stackSize: d => d.Horde ? 3 : 1);
            f.A.Deck[0].Strengthen = 2;   // e.g. Strengthen 1 + University
            f.Step();
            f.Step();   // the triple arrives; the hitter strikes: 2 + 2 attack, no Sweep
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(9 - 4));
            Assert.That(Find(f, "Hitter").Strengthen, Is.EqualTo(0), "used up");
            var g = new Fight(new[] { U("Hitter", 2, 30) }, new[] { skel, skel, skel }, 0, null, stackSize: d => d.Horde ? 3 : 1);
            g.A.Deck[0].Haste = 1;   // Haste 1: Sweep against the triple, +2
            g.Step();
            g.Step();
            Assert.That(g.B.Queue[0].Health, Is.EqualTo(9 - (2 + 2)));
            Assert.That(Find(g, "Hitter").Haste, Is.EqualTo(0), "one turn");
            var h = new Fight(new[] { U("Troll", 2, 30, "Sweep") }, new[] { skel, skel, skel }, 0, null, stackSize: d => d.Horde ? 3 : 1);
            h.A.Deck[0].Haste = 1;   // its own Sweep: Haste adds no more
            h.Step();
            h.Step();
            Assert.That(h.B.Queue[0].Health, Is.EqualTo(9 - (2 + 2)));
        }

        [Test]
        public void Sunder_GivesCleaveAndHeavy_ForOneTurn()
        {
            // user, 31 Dec evening: Sunder X = Cleave and Heavy 1 on its attacks for its next X turns
            var f = F(new[] { U("Hitter", 3, 30) }, new[] { U("Front", 0, 1, "Armor 2"), U("Back", 0, 9, "Armor 1") });
            LayOut(f, 0); LayOut(f, 1);
            var hitter = Find(f, "Hitter");
            var front = Find(f, "Front");
            var back = Find(f, "Back");
            hitter.Sunder = 1;
            f.Activate(hitter, false);   // 3 - (2 - 1) = 2 on Front (1 health): dies, 1 left over cleaves into Back through Armor 1 - Heavy 1
            Assert.That(front.IsDead, Is.True);
            Assert.That(back.Health, Is.EqualTo(9 - 1));
            Assert.That(hitter.Sunder, Is.EqualTo(0), "used up");
            var g = F(new[] { U("Hitter", 3, 30) }, new[] { U("Front", 0, 1, "Armor 2"), U("Back", 0, 9, "Armor 1") });
            LayOut(g, 0); LayOut(g, 1);
            var back2 = Find(g, "Back");
            g.Activate(Find(g, "Hitter"), false);   // without it: 3 - 2 = 1 kills Front, nothing carries on
            Assert.That(back2.Health, Is.EqualTo(9));
            // Sunder 2: Heavy stays 1 (3 - (3 - 1) = 1 just kills Front, nothing left over) and one turn of it is left
            var h = F(new[] { U("Hitter", 3, 30) }, new[] { U("Front", 0, 1, "Armor 3"), U("Back", 0, 9) });
            LayOut(h, 0); LayOut(h, 1);
            var hit3 = Find(h, "Hitter"); var back3 = Find(h, "Back");
            hit3.Sunder = 2;
            h.Activate(hit3, false);
            Assert.That(back3.Health, Is.EqualTo(9));
            Assert.That(hit3.Sunder, Is.EqualTo(1), "a turn used");
        }

        [Test]
        public void BuffAlly_GivesOneRandomBuffAtItsNumber()
        {
            var seen = new System.Collections.Generic.HashSet<string>();
            for (int seed = 1; seed < 60; seed++)
            {
                var f = new Fight(new[] { U("Front", 1, 9), U("Potion Master", 0, 9, "Buff Ally 2") }, new[] { U("Target", 0, 99) }, 0, new SeededRng((ulong)seed));
                for (int i = 0; i < 4; i++) f.Step();
                var notes = f.Events.Where(e => e.Type == FightEventType.Status).Select(e => e.Note).ToList();
                Assert.That(notes.Count, Is.LessThanOrEqualTo(2));
                foreach (var n in notes) { Assert.That(n, Does.EndWith(" 2")); seen.Add(n.Split(' ')[0]); }
            }
            Assert.That(seen, Is.EquivalentTo(new[] { "Strengthen", "Toughen", "Haste", "Sunder" }));
        }

        [Test]
        public void RandomBuffs_AreStrengthenToughenHasteOrSunder()
        {
            var seen = new System.Collections.Generic.HashSet<string>();
            for (int seed = 1; seed < 60; seed++)
            {
                var f = new Fight(new[] { U("Front", 1, 9), U("Genie", 0, 9, "Random Buff 1") }, new[] { U("Target", 0, 99) }, 0, new SeededRng((ulong)seed));
                for (int i = 0; i < 4; i++) f.Step();
                foreach (var e in f.Events.Where(e => e.Type == FightEventType.Status)) seen.Add(e.Note.Split(' ')[0]);
            }
            Assert.That(seen, Is.EquivalentTo(new[] { "Strengthen", "Toughen", "Haste", "Sunder" }));
        }

        [Test]
        public void Burn_IsPutOutByAHeal_InsteadOfHealing()
        {
            var f = F(new[] { U("Patient", 0, 9), U("Healer", 0, 9, "Heal 2") }, new[] { U("Wall", 0, 30) });   // the last card rotates in first
            LayOut(f, 0); LayOut(f, 1);
            var patient = Find(f, "Patient");
            patient.Health = 5;
            patient.Burn = 1;
            f.Step();   // the Healer: the heal puts the burn out instead of healing
            Assert.That(patient.Burn, Is.EqualTo(0));
            Assert.That(patient.Health, Is.EqualTo(5));
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Status && e.Note == "Burn put out"));
            f.Step();   // B
            f.Step();   // the Patient activates: nothing burns
            Assert.That(patient.Health, Is.EqualTo(5));
            f.Step();   // B
            f.Step();   // the Healer again: a normal heal
            Assert.That(patient.Health, Is.EqualTo(7));
        }

        [Test]
        public void Burn_IsPutOutByARevive_InsteadOfHealing()
        {
            var f = F(new[] { U("Patient", 0, 9), U("Lich", 0, 9, "Revive 2") }, new[] { U("Wall", 0, 30) });
            LayOut(f, 0); LayOut(f, 1);
            var patient = Find(f, "Patient");
            patient.Health = 5;
            patient.Burn = 2;
            f.Step();   // the Lich's revive reaches the burning Patient: the burn goes out, no healing
            Assert.That((patient.Burn, patient.Health), Is.EqualTo((0, 5)));
        }

        [Test]
        public void Immune_IgnoresDebuffs_AndTheGuildAimsElsewhere()
        {
            var f = F(new[] { U("Gremlin", 1, 9, "Applies Weak 1", "Magical Attack") }, new[] { U("Priest", 0, 20, "Immune") });
            LayOut(f, 1);
            f.Step();
            var priest = Find(f, "Priest");
            Assert.That(priest.Weak + priest.Vulnerable + priest.Burn, Is.EqualTo(0));
            Assert.That(priest.Blind + priest.Slow, Is.EqualTo(0));
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Status && e.Note == "Immune"));
            // the Guild's random debuffs skip an Immune enemy when there's another
            var g = WithBonus(new[] { U("Mine", 1, 3) }, new[] { U("Wall", 0, 9, "Immune"), U("Soft", 0, 9) }, new FightBonus { GuildLevel = 3 });
            var debuffs = g.Events.Where(e => e.Type == FightEventType.Status && e.Turn == 0 && e.Target.Side == 1).ToList();
            Assert.That(debuffs.Count, Is.EqualTo(3));
            Assert.That(debuffs.All(e => e.Target.Def.Name == "Soft"));
        }

        [Test]
        public void ImmuneOne_ShrinksDebuffsByOne_UniversityCountersIt()
        {
            // user, 28 Dec: Immune 1 makes each debuff 1 smaller (Vulnerable 2 lands as 1); 30 Dec: Blind and Slow too, now
            // that they have a number (Slow 1 is blocked, Slow 2 lands as 1); the Mages' University (+1 to debuffs) gets through it
            Assert.That(U("Plain", 1, 1, "Immune").Immune, Is.EqualTo(1), "Immune alone is Immune 1");
            var f = F(new[] { U("Hexer", 1, 9, "Applies Vulnerable 2", "Applies Weak 1", "Applies Slow") }, new[] { U("Troll", 0, 20, "Immune 1") });
            LayOut(f, 1);
            f.Step();
            var troll = Find(f, "Troll");
            Assert.That(troll.Vulnerable, Is.EqualTo(1), "Vulnerable 2 lands as 1");
            Assert.That(troll.Weak, Is.EqualTo(0), "Weak 1 is blocked");
            Assert.That(troll.Slow, Is.EqualTo(0), "Slow 1 is blocked");
            var f3 = F(new[] { U("Gorgon", 1, 9, "Applies Slow 2") }, new[] { U("Ogre", 0, 20, "Immune 1") });
            LayOut(f3, 1);
            f3.Step();
            Assert.That(Find(f3, "Ogre").Slow, Is.EqualTo(1), "Slow 2 lands as 1");
            var f2 = F(new[] { U("Hexer", 1, 9, "Applies Vulnerable 2") }, new[] { U("Wall", 0, 20, "Immune 2") });
            LayOut(f2, 1);
            f2.Step();
            Assert.That(Find(f2, "Wall").Vulnerable, Is.EqualTo(0), "Immune 2 blocks Vulnerable 2");
            var amp = WithBonus(new[] { U("Hexer", 1, 9, "Applies Weak 1") }, new[] { U("Troll", 0, 20, "Immune 1") }, new FightBonus { Amplify = 1 });
            LayOut(amp, 1);
            amp.Step();
            Assert.That(Find(amp, "Troll").Weak, Is.EqualTo(1), "University: Weak 1 + 1, less Immune 1");
        }

        [Test]
        public void ImmuneUnits_AreTheOnesTheUserNamed()
        {
            foreach (var n in new[] { "Priest", "Archpriest", "Dragon", "Elder Dragon", "Cave Troll", "Mountain Troll", "Wight", "Banshee" })
                Assert.That(T.Data.Factions.SelectMany(fa => fa.Units).First(u => u.Name == n).Immune, Is.EqualTo(1), n + ": Immune 1 (28 Dec)");
            foreach (var n in new[] { "Gargoyle", "Dwarven Ballista", "Steel Golem", "Inquisitor", "Fire Elemental" })
                Assert.That(Mercenaries.Named(n).Immune, Is.EqualTo(1), n);
        }

        [Test]
        public void University_AddsOneToUnitStatuses()
        {
            var f = WithBonus(new[] { U("Gremlin", 1, 5, "Applies Weak 1") }, new[] { U("Brute", 3, 9) }, new FightBonus { Amplify = 1 });
            LayOut(f, 1);
            f.Step();
            Assert.That(Find(f, "Brute").Weak, Is.EqualTo(2));
        }

        [Test]
        public void MagesGuild_CastsOneBuffAndOneDebuffPerLevel_AtTheStart()
        {
            var f = WithBonus(Enumerable.Range(0, 6).Select(i => U("Mine" + i, 1, 3)).ToArray(), Enumerable.Range(0, 6).Select(i => U("Theirs" + i, 1, 3)).ToArray(),
                new FightBonus { GuildLevel = 3 });
            var casts = f.Events.Where(e => e.Type == FightEventType.Status && e.Turn == 0).ToList();
            Assert.That(casts.Count(e => e.Target.Side == 0), Is.EqualTo(3));
            Assert.That(casts.Count(e => e.Target.Side == 1), Is.EqualTo(3));
        }

        [Test]
        public void Hexblade_HexesTheEnemysFirstCards()
        {
            var f = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("E1", 1, 3), U("E2", 1, 3), U("E3", 1, 3) }, new FightBonus { HexStart = 2 });
            Assert.That(f.B.Deck.Take(2).All(u => u.Weak == 1 && u.Vulnerable == 1));
            Assert.That(f.B.Deck[2].Weak, Is.EqualTo(0));
        }
    }

    public class MagesEconomyTests
    {
        [Test]
        public void Faction_LoadsWithItsBuildingsAtUnitCost()
        {
            var m = T.Data.Faction("Mages");
            Assert.That(m.Units.Count(), Is.EqualTo(10));
            Assert.That(FactionBuildings.Name(m, 3), Is.EqualTo("University"));
            Assert.That(Extras.For("Mages", new GameRules { UseExtraBuildings = true }).Count(e => e.Name.StartsWith("Mages Guild")), Is.EqualTo(5));
        }

        [Test]
        public void MagesGuild_LevelsInOrder_AndCostsRiseArithmetically()
        {
            var rules = new GameRules { StartingGold = 100, UseExtraBuildings = true };
            var g = new Game(T.Data.Faction("Mages"), T.Data.Faction("Orcs"), new PassController(), new PassController(), rules, new SeededRng(1));
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.CanApply(TurnAction.BuildExtra("Mages Guild II")), Is.False, "level 2 needs level 1");
            var costs = Extras.GuildLevels.Select(p.ExtraCost).ToList();
            Assert.That(costs.Zip(costs.Skip(1), (a, b) => b - a).Distinct().Count(), Is.EqualTo(1), "an arithmetic progression");
            foreach (var level in Extras.GuildLevels) Assert.That(t.TryApply(TurnAction.BuildExtra(level)), level);
            Assert.That(p.GuildLevel, Is.EqualTo(5));
            Assert.That(Game.BonusFor(p).GuildLevel, Is.EqualTo(5));
        }

        [Test]
        public void HeroSets_PlaceholdersOrConcepts()
        {
            try
            {
                Heroes.UseMagesHeroes("trivial");
                Assert.That(Heroes.For("Mages").Select(h => h.Name), Is.All.StartWith("Apprentice"));
                Heroes.UseMagesHeroes("concepts");
                Assert.That(Heroes.For("Mages").Select(h => h.Name), Is.EquivalentTo(new[] { "Archmagus Solenne", "Hexblade Mirena", "Brewmaster Kael" }));
            }
            finally { Heroes.UseMagesHeroes("concepts"); }
        }

        [Test]
        public void WholeGames_WithMages_RunToTheEnd()
        {
            var values = ValueTable.Default(T.Data);
            var rules = GameRules.Simulation();
            rules.UseHeroes = true; rules.UseItems = true; rules.UseFactionBuildings = true; rules.UseModifiers = true;
            rules.UseEvents = true; rules.UseBattlefields = true; rules.UseExtraBuildings = true; rules.RoundLimit = 120;
            var mages = T.Data.Faction("Mages");
            foreach (var other in T.Data.Factions)
            {
                var g = new Game(mages, other, new ValueAI(values), new ValueAI(values), rules, new SeededRng(3)).Run();
                Assert.That(g.IsOver, other.Name);
            }
            var r = new Game(mages, T.Data.Faction("Elves"), new RandomController(), new RandomController(), rules, new SeededRng(4)).Run();
            Assert.That(r.IsOver);
        }
    }
}
