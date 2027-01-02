using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>Dungeon and Fortress (the design draft of 31 Dec, built 1 Jan 2027): Retreat, Rearguard, Steal, Regenerate, the
    /// reworded First Strike and Enrage, their buildings and heroes.</summary>
    public class DungeonFortressTests
    {
        static Fight WithBonus(UnitDef[] a, UnitDef[] b, FightBonus bonusA = null, FightBonus bonusB = null) =>
            new Fight(a, b, 0, bonuses: new[] { bonusA, bonusB });

        [Test]
        public void BothFactionsAreInTheGame_TenUnits_ThreeHeroes_Buildings()
        {
            foreach (var (name, unique, cost) in new[] { ("Dungeon", "Labyrinth", 28), ("Fortress", "Blood Obelisk", 30) })
            {
                var f = T.Data.Faction(name);
                Assert.That(f.Units.Count, Is.EqualTo(10), name);
                Assert.That(Heroes.For(name).Count(), Is.EqualTo(3), name);
                Assert.That(FactionBuildings.Name(f, 3), Is.EqualTo(unique));
                Assert.That(FactionBuildings.Cost(new GameRules(), f, 3), Is.EqualTo(cost));
                Assert.That((FactionBuildings.Cost(new GameRules(), f, 1), FactionBuildings.Cost(new GameRules(), f, 2)), Is.EqualTo((f.Name == "Fortress" ? 11 : 10, 16)));   // 2 Jan (user): Fortress Pairing I 11
            }
            var rules = new GameRules { UseExtraBuildings = true, UseFactionEconomy = true };
            Assert.That(Extras.For("Dungeon", rules).Select(e => e.Name), Is.SupersetOf(new[] { "Tunnels", "Tunnels II", "Bank" }));   // 2 Jan (user): the Bank
            Assert.That(Extras.For("Fortress", rules).Select(e => e.Name), Is.SupersetOf(new[] { "Scar Pit", "Den of Thieves" }));     // and the Den of Thieves
            Assert.That(T.Data.Unit("Harpy Hag").Steal, Is.EqualTo(1));
            Assert.That(T.Data.Unit("Chaos Hydra").Regenerate, Is.EqualTo(1));
            Assert.That(T.Data.Unit("Minotaur King").Rearguard, Is.EqualTo(2));
            Assert.That(T.Data.Unit("Minotaur").Shield && T.Data.Unit("Minotaur King").Shield, Is.True, "user, 1 Jan: the Minotaurs hold the table for the strikers");
            Assert.That(T.Data.Unit("Scorpicore").Retreat, Is.True);
            Assert.That(Mercenaries.Named("Chimera").Enrage, Is.True, "the Hydra mercenary is the Chimera now");
        }

        [Test]
        public void DenOfThieves_StolenPlans_TwoLessIfTheRivalHasIt_AlsoInTheAIsTrialCopies()
        {
            // 1 Jan: the AI plans on clones of the player; a clone without the rival priced the T5 building at 14 instead of 12
            var g = new Game(T.Data.Faction("Fortress"), T.Data.Faction("Orcs"), new PassController(), new PassController(),   // Fortress's since 2 Jan
                new GameRules { StartingGold = 100, UseExtraBuildings = true, UseFactionBuildings = true, KeepFights = false }, new SeededRng(7));
            g.BeginRound();
            var fortress = g.Players[0];
            var orcs = g.Players[1];
            int full = fortress.BuildCost(2, false);
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.DenOfThieves)), Is.True);
            Assert.That(fortress.BuildCost(2, false), Is.EqualTo(full), "the rival has no T2 building yet");
            orcs.Apply(TurnAction.Build(2), 1);
            Assert.That(fortress.BuildCost(2, false), Is.EqualTo(full - 2));
            Assert.That(fortress.Clone(g.Rules).BuildCost(2, false), Is.EqualTo(full - 2), "a trial copy prices it the same");
        }

        [Test]
        public void EconomyBuildings_Rotated_DungeonBank_FortressDenOfThieves_ElvesTreeOfLearning()
        {
            // user, 2 Jan: Fortress had one building that rewards winning (the Scar Pit) and one that rewards losing (the Toll
            // Causeway); the Toll Causeway is the Elves' Tree of Learning now, the Den of Thieves Fortress's, the Bank the Dungeon's
            var prices = new GameRules();
            Assert.That(new[] { "Elves", "Dungeon", "Fortress" }.Select(f => (Extras.EconomyFor(f).Name, Extras.Cost(prices, Extras.EconomyFor(f)))),
                Is.EqualTo(new[] { (Extras.TreeOfLearning, 9), (Extras.Bank, 10), (Extras.DenOfThieves, 10) }), "each keeps its price");
            Assert.That(Extras.EconomyBuildings.Select(e => e.Faction), Is.EqualTo(new[] { "Humans", "Elves", "Undead", "Orcs", "Mages", "Inferno", "Dungeon", "Fortress" }),
                "the judge's inputs keep their places");
            var g = new Game(T.Data.Faction("Elves"), T.Data.Faction("Orcs"), new PassController(), new PassController(),
                new GameRules { StartingGold = 100, UseExtraBuildings = true, UseFactionBuildings = true, KeepFights = false }, new SeededRng(7));
            g.BeginRound();
            var elves = g.Players[0];
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.TreeOfLearning)), Is.True);
            Assert.That(g.BuyTurn(1).TryApply(TurnAction.Buy(g.Players[1].Faction.Lines[0].Base)), Is.True);   // the Orcs field a unit, the Elves none
            g.BeginFight().Run();
            int gold = elves.Gold;
            g.EndRound();
            Assert.That(elves.Gold, Is.EqualTo(gold + 1), "1 more gold after a fight you lose");
        }

        [Test]
        public void Gorgons_HaveHeavy1_AndCostOneMore()
        {
            // user, 2 Jan
            Assert.That((T.Data.Unit("Gorgon").Heavy, T.Data.Unit("Mighty Gorgon").Heavy), Is.EqualTo((1, 1)));
            Assert.That((T.Data.Unit("Gorgon").Cost, T.Data.Unit("Mighty Gorgon").Cost), Is.EqualTo((8, 15)));
        }

        [Test]
        public void Retreat_AfterAttacking_GoesToTheBottomOfTheDeck_OncePerFight()
        {
            var f = F(new[] { U("Harpy", 1, 3, "Retreat", "First Strike 2"), U("Wall", 0, 9), U("Reserve", 0, 9) }, new[] { U("Dummy", 0, 30) });
            LayOut(f, 0, 2); LayOut(f, 1);
            var harpy = Find(f, "Harpy");
            var dummy = Find(f, "Dummy");
            harpy.Health = 2; harpy.Blind = 2; harpy.Slow = 3; harpy.Burn = 0;
            f.Activate(harpy, false);
            Assert.That(dummy.Health, Is.EqualTo(30 - 3), "First Strike 2");
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Wall" }));
            Assert.That(f.Sides[0].Deck.Select(u => u.Def.Name), Is.EqualTo(new[] { "Reserve", "Harpy" }), "to the bottom");
            Assert.That((harpy.Health, harpy.Blind, harpy.Slow, harpy.Retreated, harpy.FreshFromDeck), Is.EqualTo((2, 0, 0, true, true)));
            // back on the table: First Strike again, but no second retreat
            f.Sides[0].Deck.Remove(harpy); f.Sides[0].Queue.Insert(0, harpy);
            f.Activate(harpy, false);
            Assert.That(dummy.Health, Is.EqualTo(27 - 3), "First Strike is ready again after coming up from the deck");
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Harpy", "Wall" }), "once per fight");
        }

        [Test]
        public void Retreat_NeedsAnotherUnitOnTheTable()
        {
            var f = F(new[] { U("Harpy", 1, 3, "Retreat"), U("Reserve", 0, 9) }, new[] { U("Dummy", 0, 30) });
            LayOut(f, 0, 1); LayOut(f, 1);
            f.Activate(Find(f, "Harpy"), false);
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Harpy" }));
            Assert.That(Find(f, "Harpy").Retreated, Is.False);
        }

        [Test]
        public void Rearguard_GivesToughen_OnARetreat()
        {
            var f = WithBonus(new[] { U("Harpy", 1, 3, "Retreat"), U("Mino", 0, 9, "Rearguard 2") }, new[] { U("Dummy", 0, 30) });
            LayOut(f, 0); LayOut(f, 1);
            var harpy = Find(f, "Harpy");
            var mino = Find(f, "Mino");
            f.Activate(harpy, false);
            Assert.That(mino.Toughen, Is.EqualTo(2), "Rearguard 2");
            Assert.That(harpy.Toughen, Is.EqualTo(0), "the retreating unit itself gets none");
        }

        [Test]
        public void Retreat_AfterAWaitingStrike_BeforeTheNewCardActs()   // user, 1 Jan
        {
            // Dungeon plays first: the Harpy (on top by Tunnels) has no target and waits, with the Shield Minotaur behind it
            var f = new Fight(new[] { U("Harpy", 1, 3, "Retreat"), U("Mino", 0, 9, "Shield") }, new[] { U("Hitter", 3, 30) }, 0, new SeededRng(1),
                bonuses: new[] { new FightBonus { Tunnels = 1 }, null });
            f.Step();
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Harpy", "Mino" }));
            f.Step();   // the enemy's first card: the waiting Harpy strikes it and retreats, then the new card hits the Minotaur
            Assert.That(Find(f, "Hitter").Health, Is.EqualTo(30 - 1));
            Assert.That(f.Sides[0].Deck.Select(u => u.Def.Name), Is.EqualTo(new[] { "Harpy" }), "it slipped back");
            Assert.That(Find(f, "Harpy").Health, Is.EqualTo(3), "untouched");
            Assert.That(Find(f, "Mino").Health, Is.EqualTo(9 - 3));
        }

        [Test]
        public void Labyrinth_RetreatTwice_AndFirstStrikeForTwoAttacks()   // user, 1 Jan: replaces Toughen 2 on a retreat
        {
            foreach (bool maze in new[] { false, true })
            {
                var f = WithBonus(new[] { U("Harpy", 1, 3, "Retreat"), U("Wall", 0, 9) }, new[] { U("Dummy", 0, 30) }, new FightBonus { Labyrinth = maze });
                LayOut(f, 0); LayOut(f, 1);
                var harpy = Find(f, "Harpy");
                int retreats = 0;
                for (int i = 0; i < 4; i++)
                {
                    f.Activate(harpy, false);
                    if (!f.Sides[0].Deck.Contains(harpy)) continue;
                    retreats++;
                    LayOut(f, 0);
                }
                Assert.That(retreats, Is.EqualTo(maze ? 2 : 1), "Retreat once a fight, twice with the Labyrinth");
                Assert.That(harpy.Toughen, Is.EqualTo(0), "no Toughen any more");

                var g = WithBonus(new[] { U("Trog", 2, 9, "First Strike 1") }, new[] { U("Dummy", 0, 30) }, new FightBonus { Labyrinth = maze });
                LayOut(g, 0); LayOut(g, 1);
                var dummy = Find(g, "Dummy");
                var trog = Find(g, "Trog");
                var hits = new System.Collections.Generic.List<int>();
                for (int i = 0; i < 3; i++) { int before = dummy.Health; g.Activate(trog, false); hits.Add(before - dummy.Health); }
                Assert.That(hits, Is.EqualTo(maze ? new[] { 3, 3, 2 } : new[] { 3, 2, 2 }), "First Strike 1 on its first attack; its first 2 with the Labyrinth");
            }
        }

        [Test]
        public void Toughen_LastsThroughItsOwnAttacks_AndGoesOnTheNextHitOnIt()   // user, 1 Jan
        {
            var f = WithBonus(new[] { U("Mino", 2, 9) }, new[] { U("Dummy", 0, 30), U("Hitter", 3, 30) });
            LayOut(f, 0); LayOut(f, 1);
            var mino = Find(f, "Mino");
            mino.Toughen = 2;
            f.Activate(mino, false);
            f.Activate(mino, false);
            Assert.That(mino.Toughen, Is.EqualTo(2), "its own attacks don't use it up");
            f.Activate(Find(f, "Hitter"), false);
            Assert.That(mino.Health, Is.EqualTo(9 - 1), "3 attack against 2 more armor");
            Assert.That(mino.Toughen, Is.EqualTo(0), "the hit on it used it up");
        }

        [Test]
        public void Tunnels_PutAStrikerOnTop_AndLevelTwoBringsTheFirstRetreatBackNext()
        {
            var seen = new System.Collections.Generic.HashSet<string>();
            for (ulong seed = 1; seed <= 12; seed++)
            {
                var f = new Fight(new[] { U("Small", 1, 1), U("Big", 1, 9), U("Harpy", 1, 3, "Retreat"), U("Mid", 1, 4), U("Hag", 1, 3, "Retreat") },
                    new[] { U("Dummy", 0, 30) }, 0, new SeededRng(seed), bonuses: new[] { new FightBonus { Tunnels = 1 }, null });
                Assert.That(f.Sides[0].Deck[0].Def.Retreat, Is.True, "seed " + seed + ": a Retreat unit starts on top");
                seen.Add(f.Sides[0].Deck[0].Def.Name);
            }
            Assert.That(seen, Is.EquivalentTo(new[] { "Harpy", "Hag" }), "one at random");
            var none = new Fight(new[] { U("Small", 1, 1), U("Big", 1, 9) }, new[] { U("Dummy", 0, 30) }, 0, new SeededRng(3),
                bonuses: new[] { new FightBonus { Tunnels = 1 }, null });
            Assert.That(none.Sides[0].Deck.Count, Is.EqualTo(2), "no Retreat unit: nothing moves");
            var g = WithBonus(new[] { U("Harpy", 1, 3, "Retreat"), U("Harpy2", 1, 3, "Retreat"), U("Wall", 0, 9), U("Reserve", 0, 9) }, new[] { U("Dummy", 0, 30) },
                new FightBonus { Tunnels = 2 });
            LayOut(g, 0, 3); LayOut(g, 1);
            g.Activate(Find(g, "Harpy"), false);
            g.Activate(Find(g, "Harpy2"), false);
            Assert.That(g.Sides[0].Deck.Select(u => u.Def.Name), Is.EqualTo(new[] { "Harpy", "Reserve", "Harpy2" }), "the first retreat comes back next; later ones go to the bottom");
        }

        [Test]
        public void Steal_TakesTheBuffsItRemoves()
        {
            var f = F(new[] { U("Thief", 1, 9, "Steal 1") }, new[] { U("Buffed", 0, 30) });
            LayOut(f, 0); LayOut(f, 1);
            var thief = Find(f, "Thief");
            var buffed = Find(f, "Buffed");
            buffed.Strengthen = 2; buffed.Toughen = 1; buffed.Haste = 1;
            f.Activate(thief, false);
            Assert.That((buffed.Strengthen, buffed.Toughen, buffed.Haste), Is.EqualTo((1, 0, 0)));
            Assert.That(thief.Haste, Is.EqualTo(0), "its Haste turn is used by its own attack");
            Assert.That(thief.Toughen, Is.EqualTo(1), "it keeps the stolen Toughen");
            Assert.That(buffed.Health, Is.EqualTo(30 - 2), "1 + the stolen Strengthen 1, with Sweep from the stolen Haste on a single unit: +0");
        }

        [Test]
        public void Regenerate_HealsAndShedsDebuffs_PutsBurnOut_AndWoundStopsIt()
        {
            var f = F(new[] { U("Regen", 0, 6, "Regenerate 1") }, new[] { U("Dummy", 0, 30) });
            LayOut(f, 0); LayOut(f, 1);
            var r = Find(f, "Regen");
            r.Health = 4; r.Weak = 2; r.Vulnerable = 1;
            f.Activate(r, false);
            Assert.That((r.Health, r.Weak, r.Vulnerable), Is.EqualTo((5, 1, 0)));
            r.Burn = 2;
            f.Activate(r, false);
            Assert.That((r.Health, r.Burn), Is.EqualTo((5, 0)), "a burning unit puts the Burn out instead of healing");
            r.Wounded = true;
            f.Activate(r, false);
            Assert.That(r.Health, Is.EqualTo(5), "Wound stops the healing");
        }

        [Test]
        public void Enrage_IsNotTriggeredByBurn()
        {
            var f = F(new[] { U("Rager", 0, 9, "Enrage") }, new[] { U("Dummy", 0, 30) });
            LayOut(f, 0); LayOut(f, 1);
            var r = Find(f, "Rager");
            r.Burn = 2;
            f.Activate(r, false);
            Assert.That((r.Health, r.Enraged), Is.EqualTo((7, 0)));
            var g = F(new[] { U("Hitter", 1, 9) }, new[] { U("Rager", 0, 9, "Enrage") });
            LayOut(g, 0); LayOut(g, 1);
            g.Activate(Find(g, "Hitter"), false);
            Assert.That(Find(g, "Rager").Enraged, Is.EqualTo(1));
        }

        [Test]
        public void BloodObelisk_EveryoneEnragesOnce_EnrageUnitsHealOnTheirFirst()
        {
            var f = WithBonus(new[] { U("Hitter", 2, 30) }, new[] { U("Plain", 0, 9), U("Rager", 0, 9, "Enrage") }, null, new FightBonus { BloodObelisk = true });
            LayOut(f, 0); LayOut(f, 1);
            var hitter = Find(f, "Hitter");
            var plain = Find(f, "Plain");
            var rager = Find(f, "Rager");
            f.Activate(hitter, false); f.Activate(hitter, false);
            Assert.That(plain.Enraged, Is.EqualTo(1), "+1 at most without Enrage");
            plain.Health = 0; plain.IsDead = true; f.Sides[1].Queue.Remove(plain);
            f.Activate(hitter, false);
            Assert.That((rager.Enraged, rager.Health), Is.EqualTo((1, 8)), "2 damage, then the first enrage heals 1");
            f.Activate(hitter, false);
            Assert.That((rager.Enraged, rager.Health), Is.EqualTo((2, 6)), "no heal after the first");
        }

        [Test]
        public void WarlordGorrak_TheFirstEnrageEnragesTheOthers()
        {
            var f = WithBonus(new[] { U("Hitter", 1, 30) }, new[] { U("Rager1", 0, 9, "Enrage"), U("Rager2", 0, 9, "Enrage"), U("Plain", 0, 9) }, null, new FightBonus { BloodFrenzy = true });
            LayOut(f, 0); LayOut(f, 1);
            var hitter = Find(f, "Hitter");
            f.Activate(hitter, false);
            Assert.That((Find(f, "Rager1").Enraged, Find(f, "Rager2").Enraged, Find(f, "Plain").Enraged), Is.EqualTo((1, 1, 0)));
            f.Activate(hitter, false);
            Assert.That((Find(f, "Rager1").Enraged, Find(f, "Rager2").Enraged), Is.EqualTo((2, 1)), "only the first enrage each fight");
        }

        [Test]
        public void NightbladeYsra_FirstStrikeHitsApplyVulnerable_AndTazmaWeakensTauntAttackers()
        {
            var f = WithBonus(new[] { U("Striker", 1, 9, "First Strike 1") }, new[] { U("Dummy", 0, 30) }, new FightBonus { FirstBlood = true });
            LayOut(f, 0); LayOut(f, 1);
            var striker = Find(f, "Striker");
            f.Activate(striker, false);
            Assert.That(Find(f, "Dummy").Vulnerable, Is.EqualTo(1));
            var g = WithBonus(new[] { U("Hitter", 2, 9) }, new[] { U("Gorgon", 0, 30, "Taunt") }, null, new FightBonus { SuckingMud = true });
            LayOut(g, 0); LayOut(g, 1);
            g.Activate(Find(g, "Hitter"), false);
            Assert.That(Find(g, "Hitter").Weak, Is.EqualTo(1));
        }
    }
}
