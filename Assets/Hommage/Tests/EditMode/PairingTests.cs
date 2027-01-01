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
        public void APairWhoseTopIsKilledByAWaitingUnit_StillAttacksWithBoth()
        {
            // user, 26 Dec (bug): the waiting unit's strike killed the top, which split the pair, so the one underneath never attacked
            var pike = U("Pikeman", 1, 1);
            var f = new Fight(new[] { U("Waiter", 1, 20) }, new[] { pike, pike }, 0, null, stackSize: d => d.Name == "Pikeman" ? 2 : 1);
            f.Step();   // A plays the Waiter: no target, it waits
            Assert.That(f.A.Waiting?.Def.Name, Is.EqualTo("Waiter"));
            f.Step();   // B plays the pair: the Waiter kills the top (no spill), then both Pikemen strike
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Attack && e.Actor.Def.Name == "Pikeman"), Is.EqualTo(2));
            Assert.That(Find(f, "Waiter").Health, Is.EqualTo(18));
        }

        static Game NewGame(string a, string b, int gold = 200)
        {
            var rules = GameRules.Simulation();
            rules.UseFactionBuildings = true;
            rules.StartingGold = gold;
            var g = new Game(RulesData.Faction(a), RulesData.Faction(b), new PassController(), new PassController(), rules, new SeededRng(3));
            g.BeginRound();
            return g;
        }

        [Test]
        public void PairingBuildingsPairTheirTiersAndTripleHorde()
        {
            var g = NewGame("Humans", "Orcs");
            var p = g.Players[0];
            var skel = U("Skel", 1, 1, "Horde");
            Assert.That(Game.StackSizeFor(p, RulesData.Unit("Spearman")), Is.EqualTo(1));
            Assert.That(Game.StackSizeFor(p, skel), Is.EqualTo(2), "Horde always pairs");
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildFaction(1)), Is.True);
            Assert.That(p.Gold, Is.EqualTo(200 - FactionBuildings.Cost(p.Rules, p.Faction, 1)));
            Assert.That(Game.StackSizeFor(p, RulesData.Unit("Spearman")), Is.EqualTo(2));
            Assert.That(Game.StackSizeFor(p, RulesData.Unit("Pikeman")), Is.EqualTo(2), "T1.5 too");
            Assert.That(Game.StackSizeFor(p, skel), Is.EqualTo(3), "Horde makes triples");
            Assert.That(Game.StackSizeFor(p, RulesData.Faction("Humans").LineForTier(2).Base), Is.EqualTo(1), "T2 needs Pairing II");
            Assert.That(Game.StackSizeFor(g.Players[1], RulesData.Unit("Grunt")), Is.EqualTo(1), "only the builder pairs");
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildFaction(1)), Is.False, "only once");
        }

        [Test]
        public void UniqueBuildings()
        {
            var g = NewGame("Humans", "Elves");
            g.BuyTurn(0).TryApply(TurnAction.BuildFaction(3));
            g.BuyTurn(1).TryApply(TurnAction.BuildFaction(3));
            Assert.That(Game.BonusFor(g.Players[0]).ExtraHealth, Is.EqualTo(1));
            Assert.That(Game.BonusFor(g.Players[1]).CouncilOak, Is.True, "1 Jan (user): the Council Oak replaced the Ambush Grove");
            Assert.That(Game.BonusFor(g.Players[1]).FirstAttackBonus, Is.EqualTo(0));
            var rules = GameRules.Simulation();
            rules.UseFactionBuildings = true;
            rules.StartingGold = 200;
            var o = new Game(T.Data.Factions.First(f => f.Name == "Orcs"), T.Data.Factions.First(f => f.Name == "Undead"), new PassController(), new PassController(), rules, new SeededRng(3));
            o.BeginRound();
            o.BuyTurn(0).TryApply(TurnAction.BuildFaction(3));
            o.BuyTurn(1).TryApply(TurnAction.BuildFaction(3));
            Assert.That(Game.BonusFor(o.Players[0]).KillAttackBonusCap, Is.EqualTo(2), "Orcs: Bloodthirst");
            Assert.That(Game.IsPaired(o.Players[1], o.Players[1].Faction.LineForTier(3).Base), Is.True, "Undead: Pairing III pairs T3");
            Assert.That(Game.IsPaired(o.Players[1], o.Players[1].Faction.LineForTier(4).Base), Is.False);
        }

        [Test]
        public void FightBonusesApply()
        {
            // Humans +1 health, Elves +1 on the first attack, Orcs +1 while injured.
            var hp = new Fight(new[] { U("Man", 1, 2) }, new UnitDef[0], 0, null, bonuses: new[] { new FightBonus { ExtraHealth = 1 }, null });
            Assert.That(hp.A.Deck[0].MaxHealth, Is.EqualTo(3));
            Assert.That(hp.A.Deck[0].Health, Is.EqualTo(3));

            var fe = new Fight(new[] { U("Elf", 2, 9) }, new[] { U("Wall", 0, 20) }, 0, null, bonuses: new[] { new FightBonus { FirstAttackBonus = 1 }, null });
            LayOut(fe, 0); LayOut(fe, 1);
            fe.Activate(fe.A.Queue[0], false);
            fe.Activate(fe.A.Queue[0], false);
            Assert.That(fe.B.Queue[0].Health, Is.EqualTo(20 - 3 - 2), "3 on the first attack, then 2");

            var fo = new Fight(new[] { U("Orc", 2, 4) }, new[] { U("Wall", 0, 20) }, 0, null, bonuses: new[] { new FightBonus { InjuredAttackBonus = 1 }, null });
            LayOut(fo, 0); LayOut(fo, 1);
            fo.Activate(fo.A.Queue[0], false);
            fo.A.Queue[0].Health = 3;
            fo.Activate(fo.A.Queue[0], false);
            Assert.That(fo.B.Queue[0].Health, Is.EqualTo(20 - 2 - 3), "2 while healthy, 3 while injured");
        }

        [Test]
        public void BloodthirstAndWound()
        {
            var fb = new Fight(new[] { U("Orc", 2, 30) }, new[] { U("V1", 0, 2), U("V2", 0, 9) }, 0, null, bonuses: new[] { new FightBonus { KillAttackBonusCap = 2 }, null });
            LayOut(fb, 0); LayOut(fb, 1);
            fb.Activate(fb.A.Queue[0], false);   // kills V1 (2 damage)
            Assert.That(fb.A.Queue[0].Bloodthirst, Is.EqualTo(1), "shown on the card");
            Assert.That(fb.Events.Any(e => e.Type == FightEventType.Status && e.Note == "Bloodthirst +1"));
            fb.Activate(fb.A.Queue[0], false);   // now 3 attack
            Assert.That(fb.B.Queue[0].Health, Is.EqualTo(9 - 3));

            var fw = new Fight(new[] { U("Orc", 1, 30, "Wound") }, new[] { U("Hurt", 0, 5), U("Priest", 0, 5, "Heal 2") }, 0, null);
            LayOut(fw, 0); LayOut(fw, 1);
            fw.Activate(fw.A.Queue[0], false);
            var hurt = fw.B.Queue.First(u => u.Def.Name == "Hurt");
            Assert.That(hurt.Wounded, Is.True);
            fw.Activate(fw.B.Queue.First(u => u.Def.Name == "Priest"), false);
            Assert.That(hurt.Health, Is.EqualTo(4), "a wounded unit can't be healed");
        }

        static FightBonus Bonus(int size) => new FightBonus { StackSize = d => d.Horde ? size : 1 };

        [Test]
        public void HordeWithPairingMakesTriples()
        {
            var skel = U("Skel", 1, 1, "Horde");
            var f = new Fight(new[] { skel, skel, skel, skel, skel, skel }, new[] { U("Wall", 0, 50) }, 0, null, bonuses: new[] { Bonus(3), null });
            f.Step();
            Assert.That(f.A.Queue[0].Stack().Count, Is.EqualTo(3));
        }

        [Test]
        public void ShieldUnitIsStackedWhenPlaced()
        {
            // 6 Skeleton Warriors with Pairing I: one is set aside as the Shield, the first card played takes two copies,
            // and the Shield unit takes the other two when it comes out at the back.
            var sw = U("SkW", 2, 2, "Horde", "Shield");
            var f = new Fight(new[] { sw, sw, sw, sw, sw, sw }, new[] { U("Wall", 0, 50) }, 0, null, bonuses: new[] { Bonus(3), null });
            f.Step();
            Assert.That(f.A.Queue.Select(u => u.Stack().Count).ToArray(), Is.EqualTo(new[] { 3, 3 }));
            Assert.That(f.A.Deck.Count, Is.EqualTo(0));
        }

        [Test]
        public void SweepHitsStacksHarder()
        {
            var troll = U("Troll", 2, 30, "Sweep");
            var skel = U("Skel", 0, 9, "Horde");
            var f = new Fight(new[] { troll }, new[] { skel, skel, skel }, 0, null, stackSize: d => d.Horde ? 3 : 1);
            f.Step();   // A: troll
            f.Step();   // B: triple of skeletons arrives; the waiting troll strikes: 2 + 2
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(9 - 4));
        }

        [Test]
        public void FullGameWithFactionBuildingsFinishesAndTheAiBuysThem()
        {
            var rules = GameRules.Simulation();
            rules.UseFactionBuildings = true;
            var table = Hommage.Core.AI.ValueTable.Default(T.Data);
            int built = 0;
            foreach (var f in T.Data.Factions)
            {
                var g = new Game(f, T.Data.Factions[0], new ValueAI(table), new ValueAI(table), rules, new SeededRng(11)).Run();
                Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached), f.Name);
                for (int k = 1; k <= FactionBuildings.Count; k++) if (g.Players[0].HasFactionBuilding(k)) built++;
            }
            Assert.That(built, Is.GreaterThan(0), "the value AI buys faction buildings");
        }

        // ---------- Pack Hunters (Wolf and Warg Riders, user 29 Dec) ----------

        static readonly UnitDef PackWolf = U("Wolf", 2, 3, "Mounted", "Pack Hunters"), PackWarg = U("Warg", 3, 9, "Mounted", "Pack Hunters");
        static int PackPairs(UnitDef d) => d.PackHunters ? 2 : 1;

        [Test]
        public void PackHunters_LeftAloneWhenItsPartnerDies_JoinsAnotherSingleOne()
        {
            // B first. A: the Warg comes alone, then two Wolves pair up; the Brute kills the top Wolf, and the one underneath joins the Warg.
            var f = new Fight(new[] { PackWarg, PackWolf, PackWolf }, new[] { U("Brute", 3, 12) }, 1, null, stackSize: PackPairs);
            f.Step();   // B plays the Brute (no target: waits)
            f.Step();   // A plays the Warg alone; the Brute strikes it, it hits back; no other single Pack Hunters yet
            Assert.That(f.A.Queue.Count, Is.EqualTo(1));
            Assert.That(f.Events.Any(e => e.Type == FightEventType.PackJoined), Is.False);
            f.Step();   // the Brute hits the Warg
            f.Step();   // A plays a Wolf, its twin on top: [Wolf pair, Warg]
            Assert.That(f.A.Queue.Count, Is.EqualTo(2));
            f.Step();   // the Brute kills the top Wolf (3 damage, nothing spills)
            var joined = f.Events.Single(e => e.Type == FightEventType.PackJoined);
            Assert.That(joined.Actor.Def.Name, Is.EqualTo("Wolf"));
            Assert.That(joined.Target.Def.Name, Is.EqualTo("Warg"));
            Assert.That(f.A.Queue.Count, Is.EqualTo(1), "the lone Wolf left its place and joined the Warg");
            Assert.That(f.A.Queue[0].Stack().Select(u => u.Def.Name), Is.EqualTo(new[] { "Wolf", "Warg" }), "on top, like a pair from the deck");
        }

        [Test]
        public void PackHunters_PlayedAlone_JoinsASingleOneAfterAttacking()
        {
            // A first: two Wolves pair up and the Brute kills the top one; then the Warg comes alone, attacks, and joins the lone Wolf.
            var f = new Fight(new[] { PackWolf, PackWolf, PackWarg }, new[] { U("Brute", 3, 30) }, 0, null, stackSize: PackPairs);
            f.Step();   // A: the Wolf pair (waits: no enemy yet)
            f.Step();   // B plays the Brute: the pair strikes it, then it kills the top Wolf
            Assert.That(f.A.Queue.Count, Is.EqualTo(1));
            Assert.That(f.A.Queue[0].Partner, Is.Null, "one lone Wolf left, and no other single Pack Hunters to join");
            int brute = Find(f, "Brute").Health;
            f.Step();   // A plays the Warg alone: it attacks first, then joins the Wolf
            Assert.That(Find(f, "Brute").Health, Is.EqualTo(brute - 3), "it attacks before it joins");
            Assert.That(f.A.Queue.Count, Is.EqualTo(1));
            Assert.That(f.A.Queue[0].Stack().Select(u => u.Def.Name), Is.EqualTo(new[] { "Warg", "Wolf" }));
            Assert.That(f.Events.Last(e => e.Type == FightEventType.PackJoined).Actor.Def.Name, Is.EqualTo("Warg"));
        }

        [Test]
        public void PackHunters_NeedPairingActive()
        {
            var f = new Fight(new[] { PackWolf, PackWolf, PackWarg }, new[] { U("Brute", 3, 30) }, 0, null, stackSize: null);
            f.Run();
            Assert.That(f.Events.Any(e => e.Type == FightEventType.PackJoined), Is.False, "no pairing for their tier: they stay single");
        }

        [Test]
        public void PackHunters_RandomFights_NeverMoreThanAPair_AndAlwaysEnd()
        {
            var rng = new SeededRng(29);
            int joins = 0;
            for (int n = 0; n < 300; n++)
            {
                var a = Enumerable.Range(0, 2 + rng.Next(6)).Select(_ => rng.Next(2) == 0 ? PackWolf : PackWarg).ToArray();
                var b = Enumerable.Range(0, 1 + rng.Next(5)).Select(i => U("E" + i, 1 + rng.Next(4), 2 + rng.Next(8), rng.Next(3) == 0 ? "Cleave" : "Mounted")).ToArray();
                var f = new Fight(a, b, rng.Next(2), new SeededRng((ulong)n + 1), stackSize: PackPairs);
                while (f.Step())
                    foreach (var top in f.A.Queue)
                        Assert.That(top.Stack().Count, Is.LessThanOrEqualTo(2), "Pack Hunters only ever make pairs");
                Assert.That(f.IsOver);
                joins += f.Events.Count(e => e.Type == FightEventType.PackJoined);
            }
            Assert.That(joins, Is.GreaterThan(0), "and they do regroup");
        }
    }
}