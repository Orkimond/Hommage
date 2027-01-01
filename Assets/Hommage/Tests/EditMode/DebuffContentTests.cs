using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>Debuffs, Wound and Immune outside the Mages (user's answers, 27 Dec): items, mercenaries, battlefields, Heal, Enrage, Plague.</summary>
    public class DebuffContentTests
    {
        static Fight WithBonus(UnitDef[] a, UnitDef[] b, FightBonus bonusA = null, FightBonus bonusB = null) =>
            new Fight(a, b, 0, bonuses: new[] { bonusA, bonusB });

        [Test]
        public void StartCasts_HitTheFirstMatchingCards_ImmuneResists()
        {
            var f = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("Foot", 1, 3), U("Bow", 1, 3, "Ranged"), U("Ward", 1, 3, "Ranged", "Immune"), U("Bow2", 1, 3, "Ranged") },
                new FightBonus().Cast(3, 1, 2, d => d.Ranged));
            Assert.That(f.B.Deck[0].Blind, Is.EqualTo(0), "not ranged");
            Assert.That(f.B.Deck[1].Blind, Is.EqualTo(1));
            Assert.That(f.B.Deck[2].Blind, Is.EqualTo(0), "Immune resists (and uses up the cast)");
            Assert.That(f.B.Deck[3].Blind, Is.EqualTo(0), "only the first 2 ranged cards");
        }

        [Test]
        public void AppliesSlowAndBlind_AreKeywords()
        {
            var d = U("Gorgon", 1, 3, "Applies Slow", "Applies Blind 2");
            Assert.That((d.AppliesSlow, d.AppliesBlind, d.UsesStatuses), Is.EqualTo((1, 2, true)), "\"Applies Slow\" alone is Slow 1");
            var f = new Fight(new[] { d }, new[] { U("Rider", 1, 9, "Mounted") }, 0);
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That((f.B.Queue[0].Slow, f.B.Queue[0].Blind), Is.EqualTo((1, 2)));
            // user, 30 Dec: the Basilisk and the Medusa give Slow 2
            Assert.That((Mercenaries.Named("Basilisk").AppliesSlow, Mercenaries.Named("Medusa").AppliesSlow), Is.EqualTo((2, 2)));
        }

        [Test]
        public void Blind_LastsItsNextNTurns_AllTheAttacksOfEach()
        {
            // user, 30 Dec: Blind N lasts the unit's next N turns (it was one attack); a turn is all of its attacks
            var f = F(new[] { U("Archer", 1, 50, "Ranged", "Attacks 2") }, new[] { U("Front", 0, 99), U("Weakling", 0, 1) });
            LayOut(f, 0); LayOut(f, 1);
            var archer = f.A.Queue[0];
            archer.Blind = 2;
            f.Activate(archer, false);   // blinded: both attacks go to the front, as melee
            Assert.That((Find(f, "Front").Health, archer.Blind), Is.EqualTo((97, 1)));
            f.Activate(archer, false);   // still blind
            Assert.That((Find(f, "Front").Health, archer.Blind), Is.EqualTo((95, 0)));
            f.Activate(archer, false);   // it sees again: it shoots the one it can kill
            Assert.That(f.B.Queue.Any(u => u.Def.Name == "Weakling"), Is.False);
        }

        [Test]
        public void Haste_And_Slow_LastNTurns()
        {
            // Haste 2: two turns of ignoring the protection of the archer, then back to the unit behind it
            var g = F(new[] { U("Foot", 1, 50) }, new[] { U("Bow", 0, 9, "Ranged"), U("Back", 0, 9) });
            LayOut(g, 0); LayOut(g, 1);
            var foot = g.A.Queue[0];
            foot.Haste = 2;
            for (int i = 0; i < 3; i++) g.Activate(foot, false);
            Assert.That((Find(g, "Bow").Health, Find(g, "Back").Health, foot.Haste), Is.EqualTo((7, 8, 0)));
            // Slow 1 on a flyer: one turn on the ground (it hits the front), then it flies over again
            var h = F(new[] { U("Bird", 1, 50, "Flying") }, new[] { U("Wall", 0, 9), U("Soft", 0, 9) });
            LayOut(h, 0); LayOut(h, 1);
            var bird = h.A.Queue[0];
            var first = h.ChooseTarget(bird).Def.Name;
            bird.Slow = 1;
            var slowed = h.ChooseTarget(bird).Def.Name;
            h.Activate(bird, false);
            Assert.That(bird.Slow, Is.EqualTo(0));
            Assert.That(h.ChooseTarget(bird).Def.Name, Is.EqualTo(first));
            Assert.That(slowed, Is.EqualTo("Wall"));
        }

        [Test]
        public void Blind_WaitingForATarget_LastsUntilTheWaitingStrike()
        {
            // a blinded unit that finds nothing to hit waits; its turn (and the Blind) ends when it strikes the next card
            var f = F(new[] { U("Archer", 1, 50, "Ranged") }, new[] { U("Late", 0, 9) }, 1);
            LayOut(f, 0);
            var archer = f.A.Queue[0];
            archer.Blind = 1;
            f.Activate(archer, false);
            Assert.That((f.A.Waiting, archer.Blind), Is.EqualTo((archer, 1)));
            f.Step();   // B goes first and plays its card: the waiting archer strikes it
            Assert.That(archer.Blind, Is.EqualTo(0));
        }

        [Test]
        public void BlindSlowHaste_AreRaisedByWhatRaisesTheOtherStatuses()
        {
            // University (+1 to your units' buffs and debuffs)
            var uni = WithBonus(new[] { U("Gorgon", 1, 9, "Applies Slow") }, new[] { U("Rider", 0, 20, "Mounted") }, new FightBonus { Amplify = 1 });
            LayOut(uni, 1);
            uni.Step();
            Assert.That(Find(uni, "Rider").Slow, Is.EqualTo(2), "Slow 1 + University");
            // Advanced Magical Attack: 2 instead of 1
            var adv = F(new[] { U("Archmage", 1, 5, "Ranged", "Advanced Magical Attack") }, new[] { U("Bow", 0, 2, "Ranged") });
            LayOut(adv, 1);
            adv.Step();
            Assert.That(Find(adv, "Bow").Blind, Is.EqualTo(2));
            // Brewmaster (buffs +1): Random Buff's Haste is Haste 2
            bool sawHaste = false;
            for (int seed = 1; seed < 60 && !sawHaste; seed++)
            {
                var f = new Fight(new[] { U("Front", 1, 9), U("Genie", 0, 9, "Random Buff 1") }, new[] { U("Target", 0, 99) }, 0, new SeededRng((ulong)seed),
                    bonuses: new[] { new FightBonus { BuffBonus = 1 }, null });
                for (int i = 0; i < 4; i++) f.Step();
                var notes = f.Events.Where(e => e.Type == FightEventType.Status).Select(e => e.Note).ToList();
                Assert.That(notes.All(n => n.EndsWith(" 2")), string.Join(", ", notes));
                sawHaste = notes.Contains("Haste 2");
            }
            Assert.That(sawHaste);
            // a second Blind adds to the first, and a heal takes one turn off
            var heal = F(new[] { U("Archer", 0, 9, "Ranged"), U("Healer", 0, 9, "Heal 1") }, new[] { U("Wall", 0, 30) });
            LayOut(heal, 0); LayOut(heal, 1);
            Find(heal, "Archer").Blind = 3;
            heal.Step();   // the Healer rotates to the front and heals: Blind 3 -> 2
            Assert.That(Find(heal, "Archer").Blind, Is.EqualTo(2));
        }

        [Test]
        public void SmokeBombs_AndCaltrops_GiveBlind2_AndSlow2()
        {
            // user, 30 Dec: the items that give Blind and Slow give 2 (the Fog and Mire battlefields stay at 1)
            var b = new FightBonus();
            Items.Named("Smoke Bombs").FightEffect(b);
            Items.Named("Caltrops").FightEffect(b);
            var f = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("Bow", 1, 3, "Ranged"), U("Bird", 1, 3, "Flying"), U("Foot", 1, 3) }, b);
            Assert.That((Find(f, "Bow").Blind, Find(f, "Bird").Slow, Find(f, "Foot").Blind + Find(f, "Foot").Slow), Is.EqualTo((2, 2, 0)));
            var fog = new FightBonus();
            Battlefields.All.First(x => x.Name == "Fog").FightEffect(fog);
            var g = WithBonus(new[] { U("Me", 1, 3) }, new[] { U("Bow", 1, 3, "Ranged") }, fog);
            Assert.That(Find(g, "Bow").Blind, Is.EqualTo(1));
        }

        [Test]
        public void Talisman_TheFirstCardIsImmune()
        {
            var f = WithBonus(new[] { U("First", 1, 3), U("Second", 1, 3) }, new[] { U("E", 1, 3) },
                new FightBonus { FirstCardImmune = true }, new FightBonus().Cast(0, 1, 9));
            Assert.That(f.A.Deck[0].IsImmune && f.A.Deck[0].Weak == 0);
            Assert.That(f.A.Deck[1].IsImmune, Is.False);
            Assert.That(f.A.Deck[1].Weak, Is.EqualTo(1));
        }

        [Test]
        public void GoldenFleece_T2UnitsStartWithToughen1()
        {
            var b = new FightBonus();
            Items.Named("Golden Fleece").FightEffect(b);
            var f = WithBonus(new[] { UT("Dwarf", 2, false, 1, 4), U("Low", 1, 2) }, new[] { U("E", 1, 3) }, b);
            Assert.That(f.A.Deck[0].Toughen, Is.EqualTo(1));
            Assert.That(f.A.Deck[1].Toughen, Is.EqualTo(0));
        }

        [Test]
        public void Heal_HealsAndRemovesOneDebuffStack()
        {
            var f = new Fight(new[] { U("Front", 1, 5), U("Medic", 0, 3, "Heal 1") }, new[] { U("Wall", 0, 30) }, 0);
            LayOut(f, 0); LayOut(f, 1);
            var front = f.A.Queue[0];
            var medic = f.A.Queue[1];
            front.Health = 4; front.Weak = 2;
            f.Activate(medic, false);
            Assert.That(front.Health, Is.EqualTo(5));
            Assert.That(front.Weak, Is.EqualTo(1), "one stack removed");
            front.Weak = 0; front.Vulnerable = 1;
            f.Activate(medic, false);
            Assert.That(front.Vulnerable, Is.EqualTo(0), "an undamaged but debuffed ally is cleansed too");
            front.Health = 3; front.Burn = 2;
            f.Activate(medic, false);
            Assert.That(front.Burn, Is.EqualTo(0));
            Assert.That(front.Health, Is.EqualTo(3), "on a burning ally the heal puts the fire out instead");
        }

        [Test]
        public void Enrage_PlusOneAttackPerTimeDamaged()
        {
            var f = new Fight(new[] { U("Hydra", 1, 9, "Enrage") }, new[] { U("Poker", 1, 20) }, 0);
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.B.Queue[0], false);
            Assert.That(f.A.Queue[0].Enraged, Is.EqualTo(1));
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(20 - 2));
            Assert.That(Mercenaries.Named("Chimera").Enrage, Is.True);
        }

        [Test]
        public void ScrollOfAttack_OnlyTheFirstThreeUnits()
        {
            var a = Enumerable.Range(1, 5).Select(i => U("A" + i, 0, 5)).ToArray();
            var f = new Fight(a, new[] { U("Wall", 0, 30) }, 0, bonuses: new[] { new FightBonus { ScrollOfAttack = true }, null });
            for (int i = 0; i < 40 && f.A.Deck.Count > 0 && !f.IsOver; i++) f.Step();
            Assert.That(f.A.Deck.Count, Is.EqualTo(0));
            Assert.That(f.A.Queue.SelectMany(s => s.Stack()).Count(u => u.NextAttackBonus == 1), Is.EqualTo(3));
        }

        [Test]
        public void Plague_TakesOneLowestTierUnit_HalfRefunded()
        {
            var rules = GameRules.Simulation();
            rules.StartingGold = 200;
            var g = new Game(T.Data.Faction("Humans"), T.Data.Faction("Orcs"), new PassController(), new PassController(), rules, new SeededRng(5));
            g.BeginRound();
            var p = g.Players[0];
            var t1 = p.Faction.LineForTier(1).Base;
            var t2 = p.Faction.LineForTier(2).Base;
            var turn = g.BuyTurn(0);
            Assert.That(turn.TryApply(TurnAction.Buy(t1)) && turn.TryApply(TurnAction.Buy(t1)));
            Assert.That(turn.TryApply(TurnAction.Build(2)) && turn.TryApply(TurnAction.Buy(t2)));
            int gold = p.Gold;
            RoundModifier.Bank().Single(m => m.Name == RoundModifier.PlagueName).Apply(g);
            Assert.That(p.Count(t1), Is.EqualTo(1));
            Assert.That(p.Count(t2), Is.EqualTo(1), "only the lowest tier");
            Assert.That(p.Gold, Is.EqualTo(gold + t1.Cost / 2));
        }

        [Test]
        public void NewContentIsInTheGame()
        {
            Assert.That(Items.Pool.Count(), Is.EqualTo(Items.All.Count), "no prototypes switched on");
            foreach (var name in new[] { "Hexing Charm", "Smoke Bombs", "Talisman of Resolve", "Caltrops", "Amulet of Warding", "Sun Banner", "Arcane Focus" })
                Assert.That(Items.All.Any(i => i.Name == name), name);
            Assert.That(Items.Named("Arcane Focus").ExcludedFaction, Is.EqualTo("Mages"));
            Assert.That(Battlefields.All.Select(b => b.Name), Has.No.Member("War Drums"));
            foreach (var name in new[] { "Cursed Ground", "Fog", "Mire" }) Assert.That(Battlefields.All.Any(b => b.Name == name), name);
            foreach (var name in new[] { "Hedge Witch", "Fire Mephit", "Witch Doctor", "Basilisk", "Inquisitor", "Plague Bearer", "Chimera", "Fire Elemental", "Medusa" })
                Assert.That(Mercenaries.Named(name), Is.Not.Null, name);
            Assert.That(T.Data.Unit("Stone Golem").Immune, Is.EqualTo(1));
            Assert.That(T.Data.Unit("Iron Golem").Immune, Is.EqualTo(1));
            Assert.That(T.Data.Unit("Dwarf").Heavy, Is.EqualTo(1));
            // user, 28 Dec evening: Dragons +1 health, no Heavy, Burn 1 / 2; Arbelists Skyhunter 1
            var dragon = T.Data.Unit("Dragon"); var elder = T.Data.Unit("Elder Dragon");
            Assert.That((dragon.Health, dragon.Heavy, dragon.AppliesBurn), Is.EqualTo((6, 0, 1)));
            Assert.That((elder.Health, elder.Heavy, elder.AppliesBurn), Is.EqualTo((8, 0, 2)));
            Assert.That(T.Data.Unit("Arbelist").Skyhunter, Is.EqualTo(1));
            Assert.That(RoundModifier.Bank().Any(m => m.Name.StartsWith("Destroy half")), Is.False);
            // user, 29 Dec: Orcs - Wolf Riders +1 health and Pack Hunters (Warg Riders too), Ogres Half-Ranged, Giant Warrior Armor 1
            Assert.That((T.Data.Unit("Wolf Rider").Health, T.Data.Unit("Wolf Rider").PackHunters, T.Data.Unit("Warg Rider").PackHunters), Is.EqualTo((3, true, true)));
            foreach (var ogre in new[] { "Ogre", "Ogre Rockthrower" })
                Assert.That((T.Data.Unit(ogre).HalfRanged, T.Data.Unit(ogre).Ranged), Is.EqualTo((true, false)), ogre);
            Assert.That(T.Data.Unit("Giant Warrior").Armor, Is.EqualTo(1));
            Assert.That(T.Data.Unit("Berserker").Cost, Is.EqualTo(8), "user, 31 Dec (run 84 package): 8 -> 7, its building 9 -> 11; run 89 n1: back to 8");
            // user, 31 Dec evening: Alchemist one random buff, Potion Master one random buff at 2 and 1 cheaper
            Assert.That((T.Data.Unit("Alchemist").BuffAlly, T.Data.Unit("Alchemist").StrengthenAlly), Is.EqualTo((1, 0)));
            Assert.That(T.Data.Factions.Single(f => f.Name == "Mages").Lines.Single(l => l.Base.Name == "Alchemist").BuildingCost, Is.EqualTo(4), "user, 31 Dec: 1 less");
            Assert.That((T.Data.Unit("Potion Master").BuffAlly, T.Data.Unit("Potion Master").ToughenAlly, T.Data.Unit("Potion Master").Cost), Is.EqualTo((2, 0, 8)));
            // run 89 n2 and n4 (user, 31 Dec): Smaug and Galadriel +1 gold, Archmagus Solenne -1
            Assert.That((Heroes.Named("Smaug").GoldDelta, Heroes.Named("Galadriel").GoldDelta, Heroes.Named("Archmagus Solenne").GoldDelta), Is.EqualTo((1, 1, 2)), "1 Jan (user, b6): Smaug and Galadriel +1 again");
            foreach (var h in Heroes.All.Where(h => !h.Name.StartsWith("Apprentice") && !h.Retired)) Assert.That(h.Description, Does.Contain("{gold} gold"), h.Name);   // every hero's text states its gold (n3)
            // user, 31 Dec (run 84 package): Sniper 13, Banshee 8, Iron Golem 11; Mage, Archmage, Genie and Djinn +1 health and +1 cost
            Assert.That((T.Data.Unit("Sniper").Cost, T.Data.Unit("Banshee").Cost, T.Data.Unit("Iron Golem").Cost), Is.EqualTo((13, 8, 11)));
            Assert.That(new[] { "Mage", "Archmage", "Genie", "Djinn" }.Select(n => (T.Data.Unit(n).Cost, T.Data.Unit(n).Health)),
                Is.EqualTo(new[] { (7, 4), (11, 6), (10, 6), (16, 8) }));
            // user, 29 Dec (second list): Giants Hunter and +1 attack, Giant Warriors Super Cleave; Trolls stronger and dearer;
            // Unicorn Sweep; Mages and Archmages Giant Slayer
            var giant = T.Data.Unit("Giant"); var gw = T.Data.Unit("Giant Warrior");
            Assert.That((giant.Attack, giant.Hunter, giant.Cost, giant.Line.BuildingCost), Is.EqualTo((4, true, 13, 17)));
            Assert.That((gw.Attack, gw.Hunter, gw.SuperCleave, gw.Cost, gw.Line.UpgradeBuildingCost), Is.EqualTo((5, true, true, 20, 22)));
            // 30 Dec (user): Cave Troll 10 / building 10, Mountain Troll 16 / building 18
            var ct = T.Data.Unit("Cave Troll"); var mt = T.Data.Unit("Mountain Troll");
            Assert.That((ct.Attack, ct.Health, ct.Cost, ct.Line.BuildingCost), Is.EqualTo((3, 5, 10, 10)));
            Assert.That((mt.Attack, mt.Health, mt.Cost, mt.Line.UpgradeBuildingCost), Is.EqualTo((4, 8, 16, 18)));
            // 30 Dec (user): Crossbowmen Pierce and Skyhunter 1; Knight 13, T5 building 12
            var xb = T.Data.Unit("Crossbowman");
            Assert.That((xb.Pierce, xb.Skyhunter), Is.EqualTo((true, 1)));
            Assert.That((T.Data.Unit("Knight").Cost, T.Data.Unit("Knight").Line.BuildingCost), Is.EqualTo((13, 12)));
            Assert.That(T.Data.Unit("Berserker").Line.UpgradeBuildingCost, Is.EqualTo(11), "9, then 11 with the Berserker at 7 (user, 31 Dec)");
            Assert.That(T.Data.Unit("Unicorn").Sweep, Is.True);
            Assert.That(T.Data.Unit("Mage").GiantSlayer + T.Data.Unit("Archmage").GiantSlayer, Is.EqualTo(2));
            Assert.That((T.Data.Unit("Lich").Line.BuildingCost, T.Data.Unit("Demilich").Line.UpgradeBuildingCost), Is.EqualTo((8, 16)));
            var r = new GameRules();
            Assert.That((r.FactionBuildingCosts["Orcs:1"], r.FactionBuildingCosts["Orcs:2"]), Is.EqualTo((10, 11)));
            Assert.That(Extras.Cost(r, Extras.Named(Extras.MercenaryGuild)), Is.EqualTo(15), "1 Jan (user): level I of three, 15");
        }
    }
}
