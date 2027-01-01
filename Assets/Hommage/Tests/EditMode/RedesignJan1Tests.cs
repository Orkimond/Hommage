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
    /// <summary>The user's changes of 1 Jan 2027 (evening): the Elves' Council Oak, Fellowship and Spotter, the Orcs' Mercenary
    /// Guild in three levels, Torvak's bonus on the Dungeon's T3 line, and the new prices.</summary>
    public class RedesignJan1Tests
    {
        static Fight Played(UnitDef[] a, UnitDef[] b, FightBonus bonusA = null) => new Fight(a, b, 0, bonuses: new[] { bonusA, null });

        [Test]
        public void TheData_IsTheUsers()
        {
            Assert.That((T.Data.Unit("Longbowman").Hunter, T.Data.Unit("Sniper").Hunter), Is.EqualTo((false, false)), "the bows lost Hunter");
            Assert.That((T.Data.Unit("Pegasus").Spotter, T.Data.Unit("Unicorn").Spotter), Is.EqualTo((true, true)));
            Assert.That((T.Data.Unit("Ranger").FellowshipAttack, T.Data.Unit("Woodsman").FellowshipAttack), Is.EqualTo((1, 0)));
            Assert.That((T.Data.Unit("Dwarf").FellowshipArmor, T.Data.Unit("Ironkin").FellowshipArmor), Is.EqualTo((1, 1)));
            var hydra = T.Data.Unit("Hydra");
            Assert.That((hydra.Cost, hydra.Line.BuildingCost, hydra.Health, T.Data.Unit("Chaos Hydra").Health), Is.EqualTo((11, 11, 7, 10)));
            Assert.That(T.Data.Unit("Dragon Fly").Line.UpgradeBuildingCost, Is.EqualTo(13), "row f8");
            var r = new GameRules();
            Assert.That((Extras.Cost(r, Extras.Named(Extras.TreeOfLife)), Extras.Cost(r, Extras.Named(Extras.PotionTent))), Is.EqualTo((8, 12)));
            Assert.That(r.BankDelay, Is.EqualTo(4));
            Assert.That(new[] { "Nightblade Ysra", "Mazewarden Torvak", "Tunneller Grix", "Warlord Gorrak", "Bogwitch Tazma", "Flykeeper Ossa" }.Select(n => Heroes.Named(n).GoldDelta),
                Is.EqualTo(new[] { 2, 0, -3, 1, -1, -1 }));
            Assert.That(FactionBuildings.Name(T.Data.Faction("Elves"), 3), Is.EqualTo("Council Oak"));
            Assert.That(RulesText.ExplainBold("Fellowship Armor 1", "", ""), Does.StartWith("Fellowship Armor 1: Armor 1 while you have units of all 5 tiers"));
        }

        [Test]
        public void CouncilOak_TheFirstCardOfEachTier_GetsPlusOneAttackAndHealth()
        {
            var f = Played(new[] { UT("Elf A", 1, false, 1, 3), UT("Elf B", 1, false, 1, 3), UT("Dwarf", 2, false, 1, 3) }, new[] { U("Wall", 0, 50) },
                new FightBonus { CouncilOak = true });
            var wall = Find(f, "Wall");
            f.Step();   // A plays Elf A: the first tier 1 card (nothing to hit yet: it waits)
            var a = Find(f, "Elf A");
            Assert.That((a.OakAttack, a.MaxHealth, a.Health), Is.EqualTo((1, 4, 4)));
            f.Step();   // B plays the Wall, and the waiting Elf A strikes it
            Assert.That(wall.Health, Is.EqualTo(48), "1 attack + 1");
            f.Step();   // A plays Elf B: tier 1 again, no bonus
            var b = Find(f, "Elf B");
            Assert.That((b.OakAttack, b.MaxHealth), Is.EqualTo((0, 3)));
            f.Step();
            f.Step();   // A plays the Dwarf: the first tier 2 card
            Assert.That((Find(f, "Dwarf").OakAttack, Find(f, "Dwarf").MaxHealth), Is.EqualTo((1, 4)));
            var plain = Played(new[] { UT("Elf A", 1, false, 1, 3) }, new[] { U("Wall", 0, 50) });
            plain.Step();
            Assert.That(Find(plain, "Elf A").MaxHealth, Is.EqualTo(3), "nothing without the Oak");
        }

        [Test]
        public void Fellowship_NeedsUnitsOfAllFiveTiersOnTheTable()
        {
            var f = F(new[] { UT("Ranger", 1, true, 1, 3, "Ranged", "Fellowship Attack 1"), UT("T2", 2, false, 0, 9), UT("T3", 3, false, 0, 9), UT("T4", 4, false, 0, 9), UT("T5", 5, false, 0, 9) },
                new[] { U("Wall", 0, 50) });
            LayOut(f, 0, 4); LayOut(f, 1);
            var wall = Find(f, "Wall");
            f.Activate(Find(f, "Ranger"), false);
            Assert.That(wall.Health, Is.EqualTo(49), "four tiers: no bonus");
            LayOut(f, 0);
            f.Activate(Find(f, "Ranger"), false);
            Assert.That(wall.Health, Is.EqualTo(47), "all five: +1 attack");

            var g = F(new[] { U("Hitter", 2, 9), U("Smasher", 2, 9, "Heavy 1") },
                new[] { UT("Dwarf", 2, false, 0, 20, "Fellowship Armor 1"), UT("T1", 1, false, 0, 9), UT("T3", 3, false, 0, 9), UT("T4", 4, false, 0, 9), UT("T5", 5, false, 0, 9) });
            LayOut(g, 0); LayOut(g, 1);
            var dwarf = Find(g, "Dwarf");
            g.Activate(Find(g, "Hitter"), false);
            Assert.That(dwarf.Health, Is.EqualTo(19), "Armor 1 with all five tiers out");
            g.Activate(Find(g, "Smasher"), false);
            Assert.That(dwarf.Health, Is.EqualTo(17), "Heavy 1 ignores it");
            Find(g, "T5").Health = 0; Find(g, "T5").IsDead = true;
            g.Activate(Find(g, "Hitter"), false);
            Assert.That(dwarf.Health, Is.EqualTo(15), "a tier gone: no armor");
        }

        [Test]
        public void Spotter_GivesLongbowmenHunter_OnlyWhileOnTheTable()
        {
            var f = F(new[] { UT("Longbowman", 4, false, 3, 3, "Ranged"), UT("Pegasus", 3, false, 0, 3, "Flying", "Spotter") },
                new[] { U("Front", 0, 9), UT("Big", 5, false, 0, 20) });
            LayOut(f, 0, 1); LayOut(f, 1);
            f.Activate(Find(f, "Longbowman"), false);
            Assert.That((Find(f, "Front").Health, Find(f, "Big").Health), Is.EqualTo((6, 20)), "no Spotter out: it shoots the front");
            LayOut(f, 0);
            f.Activate(Find(f, "Longbowman"), false);
            Assert.That(Find(f, "Big").Health, Is.EqualTo(17), "a Spotter out: Hunter goes for the tier 5");
        }

        [Test]
        public void Torvak_AlsoGivesTheT3LinePlusOne_WhileARetreatedUnitWaits()
        {
            var f = new Fight(new[] { UT("Evil Eye", 3, false, 2, 5, "Ranged"), UT("Harpy", 2, false, 1, 3) }, new[] { U("Wall", 0, 50) }, 0,
                bonuses: new[] { new FightBonus { MazeMinotaurs = true }, null });
            LayOut(f, 0, 1); LayOut(f, 1);
            f.Activate(Find(f, "Evil Eye"), false);
            Assert.That(Find(f, "Wall").Health, Is.EqualTo(48), "nobody has retreated");
            Find(f, "Harpy").Retreats = 1;
            f.Activate(Find(f, "Evil Eye"), false);
            Assert.That(Find(f, "Wall").Health, Is.EqualTo(45), "+1 while the Harpy waits in the deck");
        }

        [Test]
        public void MercenaryGuild_ThreeLevels_MoreOffers_Pairs_AnyNumberOfHires()
        {
            var rules = new GameRules { StartingGold = 200, UseExtraBuildings = true, UseFactionBuildings = true, KeepFights = false };
            var g = new Game(T.Data.Faction("Orcs"), T.Data.Faction("Humans"), new PassController(), new PassController(), rules, new SeededRng(7));
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(p.ExtraCost(Extras.MercenaryGuild), Is.EqualTo(15));
            Assert.That(t.TryApply(TurnAction.Build(2)));
            Assert.That(p.ExtraCost(Extras.MercenaryGuild), Is.EqualTo(14), "1 less for every other building you own");
            Assert.That(t.CanApply(TurnAction.BuildExtra(Extras.MercenaryGuild + " II")), Is.False, "level I first");
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.MercenaryGuild)));
            Assert.That(p.GuildOffers, Is.EqualTo(2));
            Assert.That(p.GuildSlots.Take(2).All(m => m != null && m.Tier == 1) && p.GuildSlots.Skip(2).All(m => m == null), "two T1.5 offers");
            Assert.That(p.GuildPrice(1), Is.EqualTo(p.GuildSlots[1].Cost + 1));
            var first = p.GuildSlots[0];
            Assert.That(t.TryApply(TurnAction.GuildHire(0, first)));
            Assert.That(t.TryApply(TurnAction.GuildHire(1, p.GuildSlots[1])), "more than one hire a round");
            Assert.That(Game.StackSizeFor(p, first), Is.EqualTo(1), "no pairs before level II");
            Assert.That(p.ExtraCost(Extras.MercenaryGuild + " II"), Is.EqualTo(19), "20, less the T2 building (the Guild's own level doesn't count)");
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.MercenaryGuild + " II")));
            Assert.That(p.GuildOffers, Is.EqualTo(3));
            var third = p.GuildSlots[2];
            Assert.That(third, Is.Not.Null, "a third offer at once");
            Assert.That((p.GuildSlots[0], p.GuildSlots[1]), Is.EqualTo(((UnitDef)null, (UnitDef)null)), "the hired places wait for the next round");
            Assert.That(p.GuildPrice(2), Is.EqualTo(third.Cost + 2));
            Assert.That(Game.StackSizeFor(p, first), Is.EqualTo(2), "level II: T1.5 mercenaries fight in pairs");
            Assert.That(Game.StackSizeFor(p, Mercenaries.ForTier(3).First()), Is.EqualTo(1));
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.MercenaryGuild + " III")));
            var fourth = p.GuildSlots[3];
            Assert.That((p.GuildOffers, p.MercGuildLevel, p.EconomyBuildingsBuilt), Is.EqualTo((4, 3, 1)), "only level I is an economy building (+1 gold)");
            Assert.That(p.GuildPrice(3), Is.EqualTo(fourth.Cost + 3));
            Assert.That(Game.StackSizeFor(p, Mercenaries.ForTier(3).First()), Is.EqualTo(2), "level III: T3.5 pairs");
            Assert.That(PlayerState.GuildPoolForLevel(1).All(m => m.Tier == 1) && PlayerState.GuildPoolForLevel(2).Any(m => m.Tier == 3) && PlayerState.GuildPoolForLevel(3).Any(m => m.Tier == 5));
            // next round: the left-most leaves, the rest move down in order, and every empty place is filled
            FinishRound(g);
            g.BeginRound();
            Assert.That((p.GuildSlots[0], p.GuildSlots[1]), Is.EqualTo((third, fourth)), "the hired places closed up");
            Assert.That(p.GuildSlots.All(m => m != null), "new ones fill the empty places");
            var before = p.GuildSlots.ToList();
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.GuildHire(1, before[1])));
            FinishRound(g);
            g.BeginRound();
            Assert.That((p.GuildSlots[0], p.GuildSlots[1]), Is.EqualTo((before[2], before[3])), "the oldest left, the hired one's place closed up");
            Assert.That(p.GuildSlots.All(m => m != null));
            Assert.That(Extras.JudgeOrder.Any(e => e.Name.StartsWith(Extras.MercenaryGuild)), Is.False, "the judge keeps its inputs");
        }

        static void FinishRound(Game g)
        {
            g.BeginFight().Run();
            g.EndRound();
        }
    }
}
