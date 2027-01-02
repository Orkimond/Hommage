using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>The Inferno faction (user's design draft, 30 Dec; branch faction-inferno): Summon, Kennel, Gate, Fireball,
    /// Fire Shield, Scorch, Brimstone Vents, Order of Fire and the three heroes.</summary>
    public class InfernoTests
    {
        static UnitDef D(string name) => T.Data.Unit(name);
        static Fight WithBonus(UnitDef[] a, UnitDef[] b, FightBonus bonusA = null, FightBonus bonusB = null) =>
            new Fight(a, b, 0, bonuses: new[] { bonusA, bonusB });
        static FightUnit[] Summoned(Fight f, int side) => f.Sides[side].Queue.SelectMany(q => q.Stack()).Where(x => x.Summoned && x.IsAlive).ToArray();
        static void Kill(Fight f, FightUnit u) { u.Health = 0; u.IsDead = true; f.Sides[u.Side].Queue.Remove(u); }

        [Test]
        public void TheFactionIsInTheGame_TenUnits_TwoSummonOnlyHounds_ThreeHeroes_Buildings()
        {
            var inf = T.Data.Faction("Inferno");
            Assert.That(inf.Units.Select(u => u.Name), Is.EqualTo(new[] { "Imp", "Familiar", "Gog", "Magog", "Houndmaster", "Kennel Master", "Pit Fiend", "Pit Lord", "Devil", "Arch Devil" }));
            // after the five factions, so their pairings keep their order and seeds; Dungeon and Fortress (1 Jan) come after it
            Assert.That(T.Data.Factions.Select(f => f.Name), Is.EqualTo(new[] { "Humans", "Elves", "Orcs", "Undead", "Mages", "Inferno", "Dungeon", "Fortress" }));
            Assert.That((Fight.SummonDefs["Hound"].Attack, Fight.SummonDefs["Hound"].Health, Fight.SummonDefs["Hound"].Mounted), Is.EqualTo((2, 2, true)), "user, 30 Dec: 2/2");
            Assert.That((Fight.SummonDefs["Cerberus"].Attack, Fight.SummonDefs["Cerberus"].Health), Is.EqualTo((3, 3)), "user, 30 Dec: 3/3");
            Assert.That(Heroes.For("Inferno").Count(), Is.EqualTo(3));
            Assert.That(FactionBuildings.Name(inf, 3), Is.EqualTo("Order of Fire"));
            Assert.That(FactionBuildings.Cost(new GameRules(), inf, 3), Is.EqualTo(30));
            Assert.That(Extras.For("Inferno", new GameRules { UseExtraBuildings = true }).Select(e => e.Name), Is.SupersetOf(Extras.VentLevels));
            Assert.That(D("Kennel Master").KennelUnit, Is.EqualTo("Cerberus"));
            // user, 31 Dec: the Pit Lord loses its Gate (no Inferno unit has one now)
            Assert.That(inf.Units.Where(u => u.GateUnit != null), Is.Empty);
            Assert.That((D("Arch Devil").SummonLimit, D("Arch Devil").Scorch), Is.EqualTo((0, 2)));
            Assert.That(D("Magog").Fireball, Is.EqualTo(1));
            // user, 30 Dec: roles (Arch Devil Immune 1, Cerberus Sweep), the Arch Devil summons a Familiar, an economy building
            Assert.That((D("Arch Devil").Immune, D("Arch Devil").SummonUnit), Is.EqualTo((0, "Familiar")));
            // user, 30 Dec 16:36: Immune 1 on the Gog line instead; the Pit line Sweeps too
            Assert.That((D("Gog").Immune, D("Magog").Immune, D("Pit Fiend").Sweep, D("Pit Lord").Sweep), Is.EqualTo((1, 1, true, true)));
            Assert.That(Fight.SummonDefs["Cerberus"].Sweep);
            // user, 31 Dec: the Magog Sweeps too (with Wildfire -5 gold: Inferno vs Undead 39% -> 50% on 300 games)
            Assert.That((D("Magog").Sweep, D("Gog").Sweep), Is.EqualTo((true, false)));
            // user, 30 Dec 16:50: the hounds (not their masters) have Pack Hunters and Horde
            Assert.That((Fight.SummonDefs["Hound"].Horde, Fight.SummonDefs["Hound"].PackHunters, Fight.SummonDefs["Cerberus"].Horde, Fight.SummonDefs["Cerberus"].PackHunters,
                D("Houndmaster").Horde, D("Kennel Master").PackHunters), Is.EqualTo((true, true, true, true, false, false)));
            var econ = Extras.EconomyFor("Inferno");
            Assert.That(econ, Is.Not.Null);
            Assert.That((econ.Name, econ.FactionEconomy, Extras.Cost(new GameRules(), econ)), Is.EqualTo((Extras.SoulExchange, true, 8)));   // user, 30 Dec: 7, then 8
            Assert.That((D("Arch Devil").Attack, D("Arch Devil").Health, D("Arch Devil").Cost), Is.EqualTo((4, 7, 18)), "user, 30 Dec");
            // user, 30 Dec evening: the hounds are Mounted, their masters not; the Devils Purge 1; Wildfire -1 gold
            Assert.That((Fight.SummonDefs["Hound"].Mounted, Fight.SummonDefs["Cerberus"].Mounted, D("Houndmaster").Mounted, D("Kennel Master").Mounted),
                Is.EqualTo((true, true, false, false)));
            Assert.That((D("Devil").Purge, D("Arch Devil").Purge), Is.EqualTo((1, 1)));
            Assert.That(Heroes.For("Inferno").Single(h => h.Wildfire).GoldDelta, Is.EqualTo(-2));   // -1, then 2 more (30 Dec ~21:50), then 2 more with Magog Sweep, then 1 back for Wildfire Burn 1, then 2 more back (31 Dec)
            // user, 30 Dec ~21:50 (after the what-if round): Devil Sweep (not the Arch Devil)
            Assert.That((D("Devil").Sweep, D("Arch Devil").Sweep), Is.EqualTo((false, false)), "31 Dec: the Devil loses Sweep (the Pit line has it)");
            // user, 31 Dec: the Pit Fiend shouldn't have more Fire Shield than the Pit Lord: Fiend 1 (cost 9 -> 8), Lord 2; both Shield
            Assert.That((D("Pit Fiend").FireShield, D("Pit Lord").FireShield, D("Pit Fiend").Cost, D("Pit Lord").Cost), Is.EqualTo((1, 2, 9, 14)));   // 31 Dec ~10:40: 9 and 14
            Assert.That(D("Magog").Cost, Is.EqualTo(9), "31 Dec ~10:40");
            Assert.That((D("Pit Fiend").Shield, D("Pit Lord").Shield), Is.EqualTo((true, true)));
        }

        [Test]
        public void TheMainJudge_ReadsTheMainInputsOrAll()
        {
            // the five factions' judge read only the main part until run 91 (31 Dec), which retrained it on six factions and
            // so on all the inputs; Inferno is a tail after the main part either way
            var judge = ValueNet.FromJson(System.IO.File.ReadAllText(DataFile("value-net.json")));
            var pf = new PositionFeatures(T.Data);
            Assert.That(judge.Inputs, Is.EqualTo(pf.MainCount).Or.EqualTo(pf.Tail1Count).Or.EqualTo(pf.Count));   // 1 Jan: + Dungeon and Fortress's tail
            Assert.That(pf.Count, Is.GreaterThan(pf.MainCount));
            Assert.That(pf.Accepts(judge.Inputs));
        }

        static string DataFile(string name)
        {
            foreach (var start in new[] { System.AppContext.BaseDirectory, System.IO.Directory.GetCurrentDirectory() })   // Unity: the project folder
                for (var dir = new System.IO.DirectoryInfo(start); dir != null; dir = dir.Parent)
                    if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "Assets/Hommage/Data", name)))
                        return System.IO.Path.Combine(dir.FullName, "Assets/Hommage/Data", name);
            throw new System.IO.FileNotFoundException(name);
        }

        [Test]
        public void Houndmaster_Summons_ThenAttacks_ThenSummonsAgainWhenItsHoundIsGone()
        {
            var f = F(new[] { D("Houndmaster") }, new[] { U("Wall", 0, 99) });
            LayOut(f, 0); LayOut(f, 1);
            var master = f.A.Queue[0];
            f.Activate(master, false);   // ready, pool short: a Hound, and it attacks too (user, 30 Dec)
            Assert.That((Summoned(f, 0).Length, f.B.Queue[0].Health), Is.EqualTo((1, 98)));
            Assert.That(f.A.Queue.Last().Def.Name, Is.EqualTo("Hound"), "to the back of the table");
            f.Activate(master, false);   // its pool is full (one Hound per Houndmaster): it only attacks
            Assert.That((Summoned(f, 0).Length, f.B.Queue[0].Health), Is.EqualTo((1, 97)));
            Kill(f, Summoned(f, 0)[0]);
            f.Activate(master, false);   // the Hound is gone and the summon is ready again
            Assert.That(Summoned(f, 0).Length, Is.EqualTo(1));
            Assert.That(f.Deaths[0], Is.EqualTo(0), "a summoned unit's death gives no corpse");
        }

        [Test]
        public void Kennel_CooldownMeansEveryOtherTurn_AndPoolsAreSeparate()
        {
            // two Houndmasters (pool 2) and a Kennel Master (pool 1 Cerberus)
            var f = F(new[] { D("Houndmaster"), D("Houndmaster"), D("Kennel Master") }, new[] { U("Wall", 0, 99) });
            LayOut(f, 0); LayOut(f, 1);
            var m1 = f.A.Queue[0];
            f.Activate(m1, false);   // Hound 1
            f.Activate(m1, false);   // cooldown: it attacks although the pool has room
            Assert.That(Summoned(f, 0).Length, Is.EqualTo(1));
            f.Activate(m1, false);   // Hound 2
            f.Activate(m1, false);
            f.Activate(m1, false);   // the Hound pool is full (2): it attacks
            Assert.That(Summoned(f, 0).Count(x => x.Def.Name == "Hound"), Is.EqualTo(2));
            f.Activate(f.A.Queue.First(x => x.Def.Name == "Kennel Master"), false);
            Assert.That(Summoned(f, 0).Count(x => x.Def.Name == "Cerberus"), Is.EqualTo(1));
        }

        [Test]
        public void Devil_SummonsAnImpAfterEveryOtherAttack_AndScorchHitsBurningEnemiesHarder()
        {
            var f = F(new[] { D("Devil") }, new[] { U("Wall", 0, 99) });
            LayOut(f, 0); LayOut(f, 1);
            var devil = f.A.Queue[0];
            for (int i = 0; i < 3; i++) f.Activate(devil, false);   // Imps after its 1st and 3rd attacks; no cap
            Assert.That(Summoned(f, 0).Count(x => x.Def.Name == "Imp"), Is.EqualTo(2));
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(99 - 3 * 3));
            f.B.Queue[0].Burn = 1;
            f.Activate(devil, false);   // Scorch 1 against a burning enemy
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(99 - 9 - 4));
        }

        [Test]
        public void Devils_Fly_AndScorchPicksTheBurningEnemyItHurtsMost()
        {
            // user, 2 Jan: the Devil line's Scorch counts when it looks for a kill, and when it can't kill it attacks the enemy it
            // would deal the most damage to; the line was Half-Ranged at midday and flies again since the evening (within the front 3)
            Assert.That((D("Devil").HalfRanged, D("Devil").Flying, D("Arch Devil").HalfRanged, D("Arch Devil").Flying), Is.EqualTo((false, true, false, true)));
            var f = F(new[] { D("Devil") }, new[] { U("Front", 0, 20), U("Archer", 0, 20, "Ranged"), U("Back", 0, 20), U("Far", 0, 20) });
            LayOut(f, 0); LayOut(f, 1);
            var (front, archer, back, far) = (f.B.Queue[0], f.B.Queue[1], f.B.Queue[2], f.B.Queue[3]);
            back.Burn = 1; far.Burn = 1;
            f.Activate(f.A.Queue[0], false);
            Assert.That((front.Health, archer.Health, back.Health, far.Health), Is.EqualTo((20, 20, 16, 20)), "no kill: the burning enemy in reach takes 3 + 1 (the 4th is out of a flyer's reach)");
            f = F(new[] { D("Devil") }, new[] { U("Big", 0, 20), U("Small", 0, 4) });
            LayOut(f, 0); LayOut(f, 1);
            var (big, small) = (f.B.Queue[0], f.B.Queue[1]);
            big.Burn = 1; small.Burn = 1;
            f.Activate(f.A.Queue[0], false);
            Assert.That((big.Health, small.IsAlive), Is.EqualTo((20, false)), "a kill that only Scorch makes comes first");
        }

        [Test]
        public void Purge_TakesAStackOfEveryBuffFromTheMostBuffedEnemy()
        {
            var f = F(new[] { U("Purger", 1, 9, "Purge 1") }, new[] { U("Wall", 0, 99), U("Buffed", 0, 9), U("Haste", 0, 9) });
            LayOut(f, 0); LayOut(f, 1);
            var (wall, buffed, haste) = (f.B.Queue[0], f.B.Queue[1], f.B.Queue[2]);
            buffed.Strengthen = 2; buffed.Toughen = 1;   // two kinds
            haste.Haste = 3;                             // one kind, more stacks
            f.Activate(f.A.Queue[0], false);
            Assert.That((buffed.Strengthen, buffed.Toughen, haste.Haste), Is.EqualTo((1, 0, 3)), "the enemy with the most different buffs");
            f.Activate(f.A.Queue[0], false);   // a tie (one kind each): one of the two, at random
            Assert.That(buffed.Strengthen + haste.Haste, Is.EqualTo(3));
            f.Activate(f.A.Queue[0], false);
            f.Activate(f.A.Queue[0], false);
            f.Activate(f.A.Queue[0], false);
            Assert.That((buffed.Strengthen, haste.Haste, wall.Health), Is.EqualTo((0, 0, 99 - 5)), "every buff gone; it still attacks");
            f.Activate(f.A.Queue[0], false);   // nothing to purge
            Assert.That(wall.Health, Is.EqualTo(99 - 6));
        }

        [Test]
        public void SoulExchange_SoulMarket_OneUnitAtHalfPrice_EachRoundWithoutASellingDay()
        {
            var g = new Game(T.Data.Faction("Inferno"), T.Data.Faction("Orcs"), new PassController(), new PassController(),
                new GameRules { StartingGold = 100, UseExtraBuildings = true, UseFactionBuildings = true, KeepFights = false }, new Hommage.Core.Sim.SeededRng(7));
            g.BeginRound();
            var p = g.Players[0];
            var imp = p.Faction.Lines[0].Base;
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.Buy(imp)) && t.TryApply(TurnAction.Buy(imp)), Is.True);
            Assert.That(t.CanApply(TurnAction.Sell(imp)), Is.False, "no market without the Soul Exchange");
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.SoulExchange)), Is.True);
            Assert.That((p.Selling, p.SellsLeft), Is.EqualTo((SellEvent.SoulMarket, 1)), "it opens the round it is built");
            int gold = p.Gold, bank = p.Pool(imp.Tier);
            Assert.That(t.TryApply(TurnAction.Sell(imp)), Is.True);
            Assert.That((p.Gold, p.Pool(imp.Tier), p.Count(imp)), Is.EqualTo((gold + System.Math.Max(1, p.UnitPrice(imp) / 2), bank + 1, 1)), "half price, back to its pool");
            Assert.That(t.CanApply(TurnAction.Sell(imp)), Is.False, "one a round");
            g.BeginFight().Run();
            g.EndRound();
            g.BeginRound();
            Assert.That((p.Selling, p.SellsLeft), Is.EqualTo((SellEvent.SoulMarket, 1)), "open again the next round");
            Assert.That(g.Players[1].Selling, Is.Not.EqualTo(SellEvent.SoulMarket), "only with the Soul Exchange");
        }

        [Test]
        public void SummonedImps_PairUpAsPackHunters()
        {
            var f = new Fight(new[] { D("Devil") }, new[] { U("Wall", 0, 99) }, 0, null, stackSize: d => d.Horde ? 2 : 1);   // Horde: pairs
            LayOut(f, 0); LayOut(f, 1);
            for (int i = 0; i < 3; i++) f.Activate(f.A.Queue[0], false);
            var imps = Summoned(f, 0);
            Assert.That(imps.Length, Is.EqualTo(2));
            Assert.That(imps.Any(x => x.Partner != null), "the second Imp joins the first as a pair");
        }

        [Test]
        public void Gate_SummonsAnImpWhenAnotherAllyDies_OncePerFight()
        {
            // no Inferno unit has a Gate since 31 Dec (the Pit Lord lost it); the rule stays, tested on a test unit
            var f = F(new[] { U("Gatekeeper", 3, 6, "Gate Imp"), U("Fodder", 0, 1), U("Fodder2", 0, 1) }, new[] { U("Archer", 5, 9, "Ranged") });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.B.Queue[0], false);   // the archer kills a Fodder: the Gate opens
            Assert.That(Summoned(f, 0).Select(x => x.Def.Name), Is.EqualTo(new[] { "Imp" }));
            f.Activate(f.B.Queue[0], false);   // another death: the Gate is used up
            f.Activate(f.B.Queue[0], false);
            Assert.That(f.A.Queue.SelectMany(q => q.Stack()).Count(x => x.Summoned), Is.LessThanOrEqualTo(1));
            Assert.That(f.A.Queue.Select(q => q).First(x => x.Def.Name == "Gatekeeper").GateUsed, Is.EqualTo(1));
        }

        [Test]
        public void FireShield_BurnsMeleeAttackers_NotRangedOnes_EvenWhenTheHitKills()
        {
            var f = F(new[] { D("Pit Lord") }, new[] { U("Brute", 2, 9), U("Archer", 2, 9, "Ranged") });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(Find(f, "Brute"), false);
            f.Activate(Find(f, "Archer"), false);
            // the Pit Lord has Fire Shield 2 (user, 31 Dec; the Pit Fiend 1)
            Assert.That((Find(f, "Brute").Burn, Find(f, "Archer").Burn), Is.EqualTo((2, 0)), "still burning after its own turn");
            f.Activate(Find(f, "Brute"), false);   // its next turn: the first burn ticks; this hit's burn waits
            Assert.That((Find(f, "Brute").Burn, Find(f, "Brute").Health), Is.EqualTo((2, 9 - 2)));
            var g = F(new[] { D("Pit Lord") }, new[] { U("Smasher", 20, 9) });
            LayOut(g, 0); LayOut(g, 1);
            g.Activate(Find(g, "Smasher"), false);   // the Pit Lord dies, and still burns it
            Assert.That(Find(g, "Smasher").Burn, Is.EqualTo(2));
        }

        [Test]
        public void OrderOfFire_ImmuneCantDropYourUnitsBurnBelowOne()
        {
            // user, 31 Dec: with the Order of Fire, Immune 1 turns a unit's Burn 1 into Burn 1 (not 0) and Burn 2 into Burn 1
            var f = WithBonus(new[] { U("Torch", 1, 9, "Applies Burn 1"), U("Brand", 1, 9, "Applies Burn 2") }, new[] { U("Golem", 0, 50, "Immune 1"), U("Golem2", 0, 50, "Immune 1") },
                new FightBonus { LongBurn = true });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(Find(f, "Torch"), false);
            Assert.That(f.B.Queue.Sum(x => x.Burn), Is.EqualTo(1), "Burn 1 gets through Immune 1");
            f.Activate(Find(f, "Brand"), false);
            Assert.That(f.B.Queue.Sum(x => x.Burn), Is.EqualTo(2), "Burn 2 is still 1 smaller");
            // without the Order of Fire, Immune 1 blocks Burn 1
            var g = F(new[] { U("Torch", 1, 9, "Applies Burn 1") }, new[] { U("Golem", 0, 50, "Immune 1") });
            LayOut(g, 0); LayOut(g, 1);
            g.Activate(Find(g, "Torch"), false);
            Assert.That(Find(g, "Golem").Burn, Is.EqualTo(0));
            // user, 31 Dec: the Brimstone Vents' and Wildfire's Burn too; with it the Vents pick Immune enemies
            var v = WithBonus(new[] { U("A", 0, 9) }, new[] { U("Golem", 0, 50, "Immune 1"), U("Golem2", 0, 50, "Immune 1") }, new FightBonus { VentLevel = 2, LongBurn = true });
            Assert.That(v.B.Deck.Concat(v.B.Queue).Sum(x => x.Burn), Is.EqualTo(2), "Vents II: two Immune enemies get Burn 1");
            var nv = WithBonus(new[] { U("A", 0, 9) }, new[] { U("Golem", 0, 50, "Immune 1") }, new FightBonus { VentLevel = 1 });
            Assert.That(nv.B.Deck.Concat(nv.B.Queue).Sum(x => x.Burn), Is.EqualTo(0), "without the Order of Fire the Vents pass Immune enemies by");
            var w = WithBonus(new[] { U("Killer", 9, 9) }, new[] { U("Burning", 0, 2), U("Next", 0, 9, "Immune 1") }, new FightBonus { Wildfire = true, LongBurn = true });
            LayOut(w, 0); LayOut(w, 1);
            w.B.Queue[0].Burn = 2;
            w.Activate(w.A.Queue[0], false);
            Assert.That(Find(w, "Next").Burn, Is.EqualTo(1), "Wildfire's Burn 1 gets through Immune 1");
        }

        [Test]
        public void Fireball_BurnsAnotherEnemyToo()
        {
            var f = F(new[] { D("Magog") }, new[] { U("Front", 0, 9), U("Back", 0, 9) });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(new[] { Find(f, "Front").Burn, Find(f, "Back").Burn }.OrderBy(x => x), Is.EqualTo(new[] { 1, 2 }), "the target Burn 2 (user, 30 Dec), the other Burn 1 by Fireball");
        }

        [Test]
        public void BrimstoneVents_BurnDifferentEnemies_AndOrderOfFire_BurnsTwice()
        {
            var f = WithBonus(new[] { D("Imp") }, Enumerable.Range(0, 5).Select(i => U("E" + i, 0, 9)).ToArray(), new FightBonus { VentLevel = 3 });
            Assert.That(f.B.Deck.Count(u => u.Burn == 1), Is.EqualTo(3));
            foreach (var (longBurn, expected) in new[] { (false, 9 - 2), (true, 9 - 4) })
            {
                var g = WithBonus(new[] { U("Mine", 0, 9) }, new[] { U("Burning", 0, 9) }, new FightBonus { LongBurn = longBurn });
                LayOut(g, 0); LayOut(g, 1);
                var t = g.B.Queue[0];
                t.Burn = 2;
                g.Activate(t, false);
                g.Activate(t, false);
                Assert.That(t.Health, Is.EqualTo(expected), longBurn ? "Order of Fire: it burns twice" : "it burns once");
            }
        }

        [Test]
        public void Heroes_Wildfire_GateOpener_Conductor()
        {
            // Wildfire: a burning enemy that dies gives another enemy Burn 1, however much it had (user, 31 Dec: only 1)
            var w = WithBonus(new[] { U("Killer", 9, 9) }, new[] { U("Burning", 0, 2), U("Next", 0, 9) }, new FightBonus { Wildfire = true });
            LayOut(w, 0); LayOut(w, 1);
            w.B.Queue[0].Burn = 3;
            w.Activate(w.A.Queue[0], false);
            Assert.That(Find(w, "Next").Burn, Is.EqualTo(1));
            // Gate opener: the first summon goes to the front of the table
            var g = WithBonus(new[] { D("Houndmaster"), U("Other", 0, 9) }, new[] { U("Wall", 0, 99) }, new FightBonus { FirstSummonFront = true });
            LayOut(g, 0); LayOut(g, 1);
            g.Activate(g.A.Queue.First(x => x.Def.Name == "Houndmaster"), false);
            Assert.That(g.A.Queue[0].Def.Name, Is.EqualTo("Hound"));
            // Conductor: the first summoner of a tier skips its first cooldown (two Houndmasters: two Hounds on two turns)
            var c = WithBonus(new[] { D("Houndmaster"), D("Houndmaster") }, new[] { U("Wall", 0, 99) }, new FightBonus { SkipFirstCooldownPerTier = true });
            LayOut(c, 0); LayOut(c, 1);
            var m = c.A.Queue[0];
            c.Activate(m, false);
            c.Activate(m, false);
            Assert.That(Summoned(c, 0).Length, Is.EqualTo(2));
        }
    }
}
