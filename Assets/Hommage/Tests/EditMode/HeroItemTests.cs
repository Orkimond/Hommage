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
    public class HeroItemTests
    {
        static FactionDef Fac(string name) => T.Data.Factions.First(f => f.Name == name);
        static UnitDef Unit(string faction, string name) => Fac(faction).Units.First(u => u.Name == name);

        static Game NewGame(string a, string heroA, string b = "Orcs", int gold = 200)
        {
            var rules = GameRules.Simulation();
            rules.UseHeroes = true;
            rules.UseItems = true;
            rules.UseFactionBuildings = true;
            rules.StartingGold = gold;
            var g = new Game(Fac(a), Fac(b), new PassController(), new PassController(), rules, new SeededRng(5), Heroes.Named(heroA));
            g.BeginRound();
            return g;
        }

        [Test]
        public void DeriveKeepsTheStrongerKeyword()
        {
            var u = U("X", 2, 3, "Heavy", "Armor 1");
            var d = u.Derive(1, 2, new[] { "Heavy 1", "Pierce", "Armor 2" });
            Assert.That(d.Heavy, Is.EqualTo(UnitDef.HeavyAll), "full Heavy beats Heavy 1");
            Assert.That(d.Armor, Is.EqualTo(2));
            Assert.That(d.Pierce, Is.True);
            Assert.That((d.Attack, d.Health), Is.EqualTo((3, 5)));
            Assert.That(d.Original, Is.SameAs(u));
            Assert.That(u.Derive(0, 0, null, new[] { "Heavy" }).Heavy, Is.EqualTo(0));
        }

        [Test]
        public void Gwendalyn_StartUnitsLessGoldAndPriestsGrowEarly()
        {
            var g = NewGame("Humans", "Gwendalyn", gold: 10);
            var p = g.Players[0];
            Assert.That(p.Army.Select(u => u.Name), Is.EquivalentTo(new[] { "Spearman", "Crossbowman" }));
            Assert.That(p.HasBuilding(2), Is.False, "not the Crossbowman building");
            Assert.That(p.Gold, Is.EqualTo(10 + Heroes.Named("Gwendalyn").GoldDelta));   // round 1 has no income
            int priestTier = Unit("Humans", "Priest").Tier;
            for (int r = 0; r < priestTier + 1; r++) { g.BeginFight().Run(); g.EndRound(); g.BeginRound(); }
            Assert.That(p.Pool(priestTier), Is.GreaterThan(0), "the Priest bank grew without its building");
        }

        [Test]
        public void BankGains_SayWhyEachBankGrew_AndUnbuiltBanksStartAt1()
        {
            var g = NewGame("Humans", "Gwendalyn", gold: 50);
            var p = g.Players[0];
            int priest = Unit("Humans", "Priest").Tier;
            Assert.That(p.BankOnceBuilt(4), Is.EqualTo(1), "an unbuilt, untouched bank starts at 1");
            Assert.That(p.GrowsBeforeBuilt(priest), "Gwendalyn: Priests grow before their building");
            p.AddItem(Items.Named("Elven Bread"), 1);   // T3 +2 now, every 3 rounds
            Assert.That(p.BankGains.Any(b => b.Tier == 3 && b.Amount == 2 && b.Why == "Elven Bread"));
            Assert.That(p.CycleItems(3).Select(i => i.Name), Is.EqualTo(new[] { "Elven Bread" }));
            g.BuyTurn(0).TryApply(TurnAction.Build(2));
            Assert.That(p.BankGains.Any(b => b.Tier == 2 && b.Why == "new building"));
            for (int r = 0; r < 3; r++) { g.BeginFight().Run(); g.EndRound(); g.BeginRound(); }
            Assert.That(p.BankGains.All(b => b.Why != "Elven Bread"), "cleared as banks grow each round");
            Assert.That(p.BankGains.Any(b => b.Tier == priest && b.Why.Contains("Gwendalyn")), "the early growth names the hero");
        }

        [Test]
        public void Arthur_BuildsInOrder()
        {
            var g = NewGame("Humans", "Arthur");
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.Build(3)), Is.False);
            Assert.That(t.TryApply(TurnAction.Build(2)), Is.True);
            Assert.That(t.TryApply(TurnAction.Build(3)), Is.True);
        }

        [Test]
        public void Smaug_OneDragonThatGrows()
        {
            var g = NewGame("Elves", "Smaug");
            var p = g.Players[0];
            var dragon = Unit("Elves", "Dragon");
            var t = g.BuyTurn(0);
            for (int tier = 2; tier <= dragon.Tier; tier++) t.TryApply(TurnAction.Build(tier));
            Assert.That(t.TryApply(TurnAction.BuildUpgrade(dragon.Tier)), Is.False, "no Elder Dragon building");
            p.AddPool(dragon.Tier, 3);
            Assert.That(t.TryApply(TurnAction.Buy(dragon)), Is.True);
            Assert.That(p.FightDef(dragon).AppliesBurn, Is.EqualTo(dragon.AppliesBurn), "one Dragon: its own Burn");
            Assert.That(t.TryApply(TurnAction.Buy(dragon)), Is.True);
            Assert.That(p.Count(dragon), Is.EqualTo(1));
            var fd = p.FightDef(dragon);
            Assert.That(fd.SuperCleave, Is.True);
            Assert.That((fd.Attack, fd.Health), Is.EqualTo((dragon.Attack + 2, dragon.Health + 3)));
            Assert.That(fd.AppliesBurn, Is.EqualTo(dragon.AppliesBurn + 1), "29 Dec (user): +1 Burn for each extra Dragon");
            Assert.That(t.TryApply(TurnAction.Buy(dragon)), Is.True);
            Assert.That(p.FightDef(dragon).AppliesBurn, Is.EqualTo(dragon.AppliesBurn + 2));
            Assert.That(p.Hero.Text, Does.Contain("+1 Burn"));
            Assert.That(p.BuildCost(dragon.Tier, false), Is.EqualTo(dragon.Line.BuildingCost + p.Hero.SingleUnitBuildingExtra), "Smaug's Dragon building costs +x");
        }

        [Test]
        public void ArthurBuild_SkipsSpearmenAndCrossbowmen_ArbelistsOnlyLateAgainstElvesAndMages()
        {
            var d = Doctrine.For("Arthur");
            Assert.That(d, Is.Not.Null);
            Assert.That(Doctrine.For("Bob"), Is.Null);
            Assert.That(Strategies.For("Arthur"), Has.Member(StrategyKind.Build));
            Assert.That(Strategies.For("Bob"), Has.No.Member(StrategyKind.Build));
            Assert.That(Strategies.Network(StrategyKind.Build), Is.EqualTo(StrategyKind.Late));
            Assert.That(Strategies.Parse(Strategies.Name(StrategyKind.Build)), Is.EqualTo(StrategyKind.Build));
            var me = NewGame("Humans", "Arthur", "Elves").Players[0];
            var elves = NewGame("Humans", "Arthur", "Elves").Players[1];
            var orcs = NewGame("Humans", "Arthur", "Orcs").Players[1];
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Spearman")), me, elves, 3), Is.False);
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Crossbowman")), me, elves, 3), Is.False);
            Assert.That(d.Allows(TurnAction.Upgrade(Unit("Humans", "Spearman")), me, elves, 3), Is.False, "no Pikemen without a T1 buff");
            Assert.That(d.Allows(TurnAction.BuildUpgrade(1), me, elves, 3), Is.False, "nor their building");
            var buffed = NewGame("Humans", "Arthur", "Elves");   // user, later on 29 Dec: Pikemen with a T1 buff
            var bp = buffed.Players[0];
            Assert.That(Doctrine.T1BuffAvailable(bp), Is.False);
            bp.AddItem(Items.Named("Whetstone"), 3);
            Assert.That(Doctrine.T1BuffAvailable(bp), Is.True, "an owned T1 item");
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Pikeman")), bp, elves, 3), Is.True);
            Assert.That(d.Allows(TurnAction.BuildUpgrade(1), bp, elves, 3), Is.True);
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Spearman")), bp, elves, 3), Is.False, "Spearmen still not");
            var paired = NewGame("Humans", "Arthur", "Elves");
            Assert.That(paired.BuyTurn(0).TryApply(TurnAction.BuildFaction(1)), Is.True);
            Assert.That(Doctrine.T1BuffAvailable(paired.Players[0]), Is.True, "Pairing I: T1 units fight in pairs");
            Assert.That(d.Allows(TurnAction.Build(2), me, elves, 1), Is.True, "the Crossbowmen's building (tier order)");
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Priest")), me, elves, 1), Is.True);
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Arbelist")), me, elves, 9), Is.False, "not yet");
            Assert.That(d.Allows(TurnAction.Buy(Unit("Humans", "Arbelist")), me, elves, 10), Is.True, "late, against Elves");
            Assert.That(d.Allows(TurnAction.Upgrade(Unit("Humans", "Crossbowman")), me, orcs, 12), Is.False, "never against Orcs");
            var v0 = ValueTable.Default(T.Data).For(me.Faction);
            var v = d.Apply(v0, me, elves, 3);
            Assert.That(v.Units["Spearman"].At(3), Is.EqualTo(0));
            Assert.That(v.Units["Priest"].At(3), Is.EqualTo(v0.Units["Priest"].At(3) * 1.5).Within(1e-9));
            Assert.That(v.Units["Paladin"].At(3), Is.EqualTo(v0.Units["Paladin"].At(3) * 1.3).Within(1e-9));
            Assert.That(d.Apply(v0, me, elves, 11).Units["Priest"].At(11), Is.EqualTo(v0.Units["Priest"].At(11)).Within(1e-9), "the Priest lean ends");
        }

        [Test]
        public void ArthurBuild_TheExpertKeepsToIt()
        {
            var values = ValueTable.Default(T.Data);
            var judge = new ValueNet(new PositionFeatures(T.Data).Count, 8, 2);
            var styles = new System.Collections.Generic.List<(string, ValueTable)> { ("default", ValueTable.Default(T.Data)) };
            var book = new StrategyBook();
            book.Entries["Arthur|Galadriel"] = new System.Collections.Generic.List<StrategyBook.Entry>
                { new StrategyBook.Entry { Opening = new System.Collections.Generic.List<string> { "B2", "B3", "Y:Spearman" }, Strategy = StrategyKind.Build } };
            var search = new SearchAI(T.Data, NeuralBrain.Zero(T.Data), values, judge, styles) { Rollouts = 1, Variations = 0, StrategyBook = book };
            var rules = GameRules.Simulation();
            rules.UseHeroes = true;
            rules.RoundLimit = 40;
            var g = new Game(Fac("Humans"), Fac("Elves"), search, new NeuralAI(NeuralBrain.Zero(T.Data), values), rules, new SeededRng(11),
                Heroes.Named("Arthur"), Heroes.Named("Galadriel"));
            for (int r = 0; r < 12 && g.PlayRound(); r++) { }   // 1 Jan: 12 rounds (was 8): with Arthur at 5 gold it builds until round 8
            Assert.That(search.Strategy, Is.EqualTo(StrategyKind.Build));
            var skipped = new[] { "Spearman", "Crossbowman" };   // Pikemen only with a T1 buff (tested above)
            var mine = g.History.SelectMany(r => r.Actions[0] ?? new TurnAction[0]).ToList();
            Assert.That(mine.Any(a => a.Kind == TurnActionKind.Buy), "it buys units");
            Assert.That(mine.Where(a => (a.Kind == TurnActionKind.Buy && skipped.Contains(a.Unit.Name))
                || (a.Kind == TurnActionKind.Upgrade && skipped.Contains(a.Unit.Line.Upgrade.Name))).Select(a => a.ToString()), Is.Empty);
            Assert.That(Openings.Encode(mine[0]), Is.EqualTo("B2"), "the opening, without its Spearman");
        }

        [Test]
        public void ArthurBuild_NetworkAIPlaysAWholeGame()
        {
            var values = ValueTable.Default(T.Data);
            var rules = GameRules.Simulation();
            rules.UseHeroes = true;
            rules.RoundLimit = 60;
            var me = new NeuralAI(NeuralBrain.Zero(T.Data), values) { Doctrine = Doctrine.For("Arthur") };
            var g = new Game(Fac("Humans"), Fac("Mages"), me, new ValueAI(values), rules, new SeededRng(7), Heroes.Named("Arthur")).Run();
            Assert.That(g.IsOver);
            var bought = g.History.SelectMany(r => r.Actions[0] ?? new TurnAction[0]).Where(a => a.Kind == TurnActionKind.Buy).Select(a => a.Unit.Name).ToList();
            Assert.That(bought, Has.No.Member("Spearman").And.No.Member("Crossbowman"));
        }

        [Test]
        public void Galadriel_UpgradeBuildingAddsAUnit()
        {
            var g = NewGame("Elves", "Galadriel");
            var p = g.Players[0];
            int before = p.Pool(1);
            g.BuyTurn(0).TryApply(TurnAction.BuildUpgrade(1));
            Assert.That(p.Pool(1), Is.EqualTo(before + 1));
        }

        [Test]
        public void Bob_DiscountsUpgradeBuildings()
        {
            var g = NewGame("Orcs", "Bob");
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            t.TryApply(TurnAction.Build(2));
            int full = p.BuildCost(2, true);
            t.TryApply(TurnAction.BuildUpgrade(1));
            Assert.That(p.BuildCost(2, true), Is.EqualTo(full - 2), "Bob: -2 per lower-tier upgraded building");
            Assert.That(p.FactionBuildingCost(3), Is.EqualTo(FactionBuildings.Cost(p.Rules, p.Faction, 3) - 1));
        }

        [Test]
        public void Gatewarden_PitLineSummons_WithoutShieldOrFireShield()
        {
            // user, 31 Dec: with Gatewarden Azkal the Pit Fiend summons Imps and the Pit Lord Familiars, at the cost of Shield and Fire Shield
            var az = NewGame("Inferno", "Gatewarden Azkal").Players[0];
            var fiend = az.FightDef(Unit("Inferno", "Pit Fiend"));
            var lord = az.FightDef(Unit("Inferno", "Pit Lord"));
            Assert.That((fiend.SummonUnit, fiend.Shield, fiend.FireShield, fiend.Sweep, fiend.Armor), Is.EqualTo(("Imp", false, 0, true, 1)));
            Assert.That((lord.SummonUnit, lord.Shield, lord.FireShield, lord.Sweep, lord.Armor), Is.EqualTo(("Familiar", false, 0, true, 1)));
            Assert.That(Heroes.Named("Gatewarden Azkal").GateOpener, Is.False, "the old Gate opener is replaced");
            var vesh = NewGame("Inferno", "Pyromancer Vesh").Players[0];
            var plain = vesh.FightDef(Unit("Inferno", "Pit Lord"));
            Assert.That((plain.SummonUnit, plain.Shield, plain.FireShield), Is.EqualTo(((string)null, true, 2)));
        }

        [Test]
        public void HeroUnitModsApplyInFights()
        {
            var wk = NewGame("Undead", "Witch King").Players[0];
            Assert.That(wk.FightDef(Unit("Undead", "Wight")).Horde, Is.True);
            var dr = NewGame("Undead", "Dracula").Players[0];
            var t5 = dr.Faction.LineForTier(5);
            Assert.That(dr.BuildCost(5, false), Is.EqualTo(t5.BuildingCost + dr.Hero.SurchargeBase), "Dracula: T5 building +x");
            Assert.That(dr.BuildCost(5, true), Is.EqualTo(t5.UpgradeBuildingCost + dr.Hero.SurchargeUpgrade), "Dracula: T5.5 building +y");
            var grim = dr.FightDef(Unit("Undead", "Grim"));
            Assert.That((grim.Leech, grim.Revive), Is.EqualTo((1, 0)));
            var grog = NewGame("Orcs", "Grog").Players[0];
            Assert.That(grog.FightDef(Unit("Orcs", "Ogre Rockthrower")).Health, Is.EqualTo(Unit("Orcs", "Ogre Rockthrower").Health + 1));
        }

        [Test]
        public void ItemRoundOffersTwoOfTheTierInsteadOfAModifier()
        {
            var rules = GameRules.Simulation();
            rules.UseItems = true;
            rules.UseModifiers = true;
            var g = new Game(Fac("Humans"), Fac("Orcs"), new PassController(), new PassController(), rules, new SeededRng(2));
            for (int r = 1; r < 4; r++) g.PlayRound();
            g.BeginRound();
            var offer = g.Players[0].PendingOffer;
            Assert.That(offer.Length, Is.EqualTo(2));
            Assert.That(offer.All(i => i.Tier == 1), Is.True);
            Assert.That(g.History.Count, Is.EqualTo(3));
            Assert.That(g.ChooseItem(0, 1), Is.True);
            Assert.That(g.Players[0].Items.Single(), Is.SameAs(offer[1]));
            Assert.That(g.Players[0].PendingOffer, Is.Null);
            g.BeginFight();   // player B never chose: it gets a random one
            Assert.That(g.Players[1].Items.Count, Is.EqualTo(1));
        }

        [Test]
        public void ExcludedItemsAreNotOffered()
        {
            Assert.That(Items.Offerable(4, "Humans").Select(i => i.Name), Has.No.Member("Golden Helm"));
            Assert.That(Items.Offerable(4, "Orcs").Select(i => i.Name), Has.No.Member("Big Axe"));
            Assert.That(Items.All.Count(i => i.Tier == 4), Is.EqualTo(7));   // + Tower Shield; + Arcane Focus (27 Dec)
            Assert.That(Items.Offerable(4, "Mages").Select(i => i.Name), Has.No.Member("Arcane Focus"));
            Assert.That(Items.Offerable(3, "Orcs").Select(i => i.Name), Has.No.Member("Amulet of Warding"), "the Orcs' T4 is Immune already");
            Assert.That(Items.Offerable(3, "Humans").Select(i => i.Name), Has.Member("Amulet of Warding"));
            Assert.That(Items.Offerable(3, "Elves").Select(i => i.Name), Has.No.Member("Sun Banner"), "the Elves' Dragons are Immune already");
            Assert.That(Items.Offerable(3, "Humans").Select(i => i.Name), Has.Member("Sun Banner"));
        }

        [Test]
        public void GoldenCompass_BuildingsOneLess_UpgradeBuildingsOneLessForEachOwned()
        {
            // user, 28 Dec: non-unit buildings but the economy building cost 1 less; upgraded unit buildings 1 less for each
            // non-unit, non-economy building owned (the Mages Guild counts once)
            var rules = GameRules.Simulation();
            rules.UseHeroes = true; rules.UseItems = true; rules.UseFactionBuildings = true; rules.UseExtraBuildings = true; rules.StartingGold = 300;
            var g = new Game(Fac("Mages"), Fac("Orcs"), new PassController(), new PassController(), rules, new SeededRng(5), Heroes.Named("Hexblade Mirena"));
            g.BeginRound();
            var p = g.Players[0];
            int top = p.Faction.Lines.Last().Tier;
            int pairing = p.FactionBuildingCost(1), guild = p.ExtraCost(Extras.MagesGuild), hall = p.ExtraCost(Extras.RecruitingHall),
                cavern = p.ExtraCost(Extras.CrystalCavern), up = p.BuildCost(top, true);
            p.AddItem(Items.Named("Golden Compass"), 1);
            Assert.That(p.FactionBuildingCost(1), Is.EqualTo(pairing - 1));
            Assert.That(p.ExtraCost(Extras.MagesGuild), Is.EqualTo(guild - 1));
            Assert.That(p.ExtraCost(Extras.RecruitingHall), Is.EqualTo(hall - 1));
            Assert.That(p.ExtraCost(Extras.CrystalCavern), Is.EqualTo(cavern), "not the economy building");
            Assert.That(p.BuildCost(top, true), Is.EqualTo(up), "nothing owned yet");
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.MagesGuild)));
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.GuildLevels[1])));
            Assert.That(t.TryApply(TurnAction.BuildFaction(1)));
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.CrystalCavern)));
            Assert.That(p.CompassCount, Is.EqualTo(2));
            Assert.That(p.BuildCost(top, true), Is.EqualTo(System.Math.Max(1, up - 2)), "the Guild (two levels, counted once) and Pairing I; not the Cavern");
        }

        [Test]
        public void GoldAndBankItems()
        {
            var g = NewGame("Humans", "Arthur", gold: 0);
            var p = g.Players[0];
            int gold = p.Gold;
            p.AddItem(Items.Named("Gold Pile"), 1);
            Assert.That(p.Gold, Is.EqualTo(gold + 8));
            p.AddItem(Items.Named("Golden Goose"), 1);
            Assert.That(p.IncomeBonus, Is.EqualTo(1));
            p.AddItem(Items.Named("Tree of Plenty"), 1);
            Assert.That(p.Cycle(2), Is.EqualTo(2));
            int t1 = p.Pool(1);
            p.AddItem(Items.Named("Terracotta Army"), 1);
            Assert.That(p.Pool(1), Is.EqualTo(t1 + 4));
            p.AddItem(Items.Named("Golden Compass"), 1);
            Assert.That(p.FactionBuildingCost(1), Is.EqualTo(FactionBuildings.Cost(p.Rules, p.Faction, 1) - 1));
        }

        [Test]
        public void WhetstoneFirstStrikeAndPierce()
        {
            var u = U("Spear", 1, 5).Derive(0, 0, new[] { "Pierce", "First Strike 1" });
            var f = F(new[] { u }, new[] { U("Wall", 0, 20, "Armor 2") });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(20 - 1), "1 + 1 first strike - 2 armor = 0 -> Pierce makes it 1");
        }

        [Test]
        public void LeechHealsAfterAttacking()
        {
            var f = F(new[] { U("Leech", 2, 6, "Leech 2") }, new[] { U("Wall", 0, 20) });
            LayOut(f, 0); LayOut(f, 1);
            f.A.Queue[0].Health = 3;
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.A.Queue[0].Health, Is.EqualTo(5));
        }

        [Test]
        public void HolyWaterAndScrollTriggerOnTheLastCard()
        {
            var bonus = new FightBonus { HolyWater = true, ScrollOfAttack = true };
            var f = new Fight(new[] { U("A1", 1, 5), U("A2", 1, 5) }, new[] { U("Hitter", 2, 30) }, 1, null, bonuses: new[] { bonus, null });
            f.Step();   // B plays the Hitter (waits)
            f.Step();   // A plays A1: the waiting Hitter hits it for 2
            f.Step();   // B rotates the Hitter: hits A1 again
            f.Step();   // A plays A2, its last card: Holy Water heals A1 1, Scroll gives +1 next attack
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Heal && e.Amount == 1), Is.True);
            Assert.That(f.A.Queue.Any(u => u.NextAttackBonus == 1) || f.Events.Count(e => e.Type == FightEventType.Attack && e.Actor.Side == 0 && e.Amount == 2) > 0, Is.True);
        }

        [Test]
        public void ContextValuesAreClamped()
        {
            var fv = ValueTable.Default(T.Data).For(Fac("Elves"));
            var dragon = Unit("Elves", "Dragon");
            fv.Context["item:Test"] = new System.Collections.Generic.Dictionary<string, double> { ["Dragon"] = 50 };
            fv.Context["enemyitem:Test"] = new System.Collections.Generic.Dictionary<string, double> { ["Woodsman"] = 0.001 };
            var adj = fv.Adjusted(null, null, new[] { "item:Test", "enemyitem:Test" });
            Assert.That(adj.Unit(dragon, 5), Is.EqualTo(fv.Unit(dragon, 5) * FactionValues.MaxMultiplier).Within(1e-9));
            Assert.That(adj.Unit(Unit("Elves", "Woodsman"), 5), Is.EqualTo(fv.Unit(Unit("Elves", "Woodsman"), 5) * FactionValues.MinMultiplier).Within(1e-9));
            Assert.That(fv.Context.ContainsKey("hero:Smaug"), Is.True, "heroes get starting context values");
        }

        [Test]
        public void EveryHeroWorksWithTheTrivialAI()
        {
            var rules = GameRules.Simulation();
            rules.UseHeroes = rules.UseItems = rules.UseFactionBuildings = rules.UseModifiers = true;
            foreach (var hero in Heroes.All)
                for (ulong seed = 1; seed <= 3; seed++)
                    Assert.DoesNotThrow(() => new Game(Fac(hero.Faction), Fac("Orcs"), new TrivialAI(), new TrivialAI(), rules, new SeededRng(seed), hero).Run(), hero.Name);
        }

        [Test]
        public void ItemChoiceIsAtMostThreeToOne()
        {
            Assert.That(ItemChoice.ChanceFirst(10, -10), Is.EqualTo(0.75).Within(1e-9));
            Assert.That(ItemChoice.ChanceFirst(-10, 10), Is.EqualTo(0.25).Within(1e-9));
            Assert.That(ItemChoice.ChanceFirst(1, 1), Is.EqualTo(0.5).Within(1e-9));
            var table = ValueTable.Default(T.Data);
            table.For(Fac("Humans")).ItemPrefs["Whetstone"] = 3;
            var ai = new ValueAI(table);
            var g = NewGame("Humans", "Arthur");
            var offer = new[] { Items.Named("Golden Goose"), Items.Named("Whetstone") };
            var rng = new SeededRng(9);
            int whetstone = 0;
            for (int i = 0; i < 4000; i++) if (ai.ChooseItem(g.Players[0], g.Players[1], offer, 4, rng) == 1) whetstone++;
            Assert.That(whetstone / 4000.0, Is.EqualTo(0.75).Within(0.03));
        }

        [Test]
        public void ItemPrefsRoundTripThroughJson()
        {
            var table = ValueTable.Default(T.Data);
            table.For(Fac("Orcs")).ItemPrefs["Gold Pile"] = -1.25;
            var back = ValueTable.FromJson(table.ToJson(T.Data));
            Assert.That(back.For(Fac("Orcs")).ItemPref("Gold Pile"), Is.EqualTo(-1.25));
        }

        [Test]
        public void HunterTargetsTier5PreferringKillable()
        {
            var t5big = new UnitDef("Big", "X", 5, false, 10, 1, 9, null);
            var t5weak = new UnitDef("Weak", "X", 5, false, 10, 1, 2, null);
            var f = F(new[] { U("Archer", 2, 3, "Ranged", "Hunter") }, new[] { U("Front", 0, 1), t5big, t5weak });
            LayOut(f, 0); LayOut(f, 1);
            Assert.That(f.ChooseTarget(f.A.Queue[0]).Def.Name, Is.EqualTo("Weak"), "the killable tier 5");
            var g = F(new[] { U("Archer", 2, 3, "Ranged", "Hunter") }, new[] { U("Front", 0, 1), t5big });
            LayOut(g, 0); LayOut(g, 1);
            Assert.That(g.ChooseTarget(g.A.Queue[0]).Def.Name, Is.EqualTo("Big"), "no killable tier 5: still a tier 5");
        }

        [Test]
        public void GiantSlayerHitsTier5Harder()
        {
            var t5 = new UnitDef("Dragon", "X", 5, false, 10, 0, 9, null);
            var f = F(new[] { U("Pike", 2, 3, "Giant Slayer 1") }, new[] { t5 });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(9 - 3));
        }

        [Test]
        public void TierSkipPenaltyAndNewHeroes()
        {
            var rules = GameRules.Simulation();
            rules.UseHeroes = true; rules.StartingGold = 200; rules.TierSkipPenalty = 1;
            var g = new Game(Fac("Humans"), Fac("Orcs"), new PassController(), new PassController(), rules, new SeededRng(4), Heroes.Named("Marshal Edric"));
            g.BeginRound();
            var p = g.Players[0];
            int t5 = p.Faction.LineForTier(5).BuildingCost;
            Assert.That(p.BuildCost(5, false), Is.EqualTo(t5 + 3), "T2, T3, T4 unbuilt");
            int before = p.Army.Count;
            g.BuyTurn(0).TryApply(TurnAction.Build(2));
            Assert.That(p.BuildCost(5, false), Is.EqualTo(t5 + 2));
            Assert.That(p.Army.Count, Is.EqualTo(before), "Edric: building T2 itself gives nothing");
            var line2 = p.Faction.LineForTier(2);
            g.BuyTurn(0).TryApply(TurnAction.Buy(line2.Base));
            g.BuyTurn(0).TryApply(TurnAction.BuildUpgrade(2));
            Assert.That(p.Count(line2.Upgrade), Is.EqualTo(1), "Edric: building T2.5 upgrades a T2 unit free");
            Assert.That(p.Count(line2.Base), Is.EqualTo(0));
            var line1 = p.Faction.LineForTier(1);
            g.BuyTurn(0).TryApply(TurnAction.Buy(line1.Base));
            g.BuyTurn(0).TryApply(TurnAction.BuildUpgrade(1));
            Assert.That(p.Count(line1.Upgrade), Is.GreaterThanOrEqualTo(1), "Edric: T1.5 counts too");
            var e = new Game(Fac("Elves"), Fac("Orcs"), new PassController(), new PassController(), rules, new SeededRng(4), Heroes.Named("Thalia the Warden"));
            e.BeginRound();
            var q = e.Players[0];
            e.BuyTurn(0).TryApply(TurnAction.Build(2));
            e.BuyTurn(0).TryApply(TurnAction.Build(3));
            int start2 = q.GrowthStart(2), start = q.GrowthStart(3);
            e.BuyTurn(0).TryApply(TurnAction.Buy(q.Faction.LineForTier(2).Base));
            Assert.That(q.GrowthStart(2), Is.EqualTo(start2), "Thalia: T2 no longer ticks");
            e.BuyTurn(0).TryApply(TurnAction.Buy(q.Faction.LineForTier(3).Base));
            Assert.That(q.GrowthStart(3), Is.EqualTo(start - 1), "Thalia: buying a T3 unit ticks the T3 bank");
            e.BuyTurn(0).TryApply(TurnAction.Buy(q.Faction.LineForTier(3).Base));
            Assert.That(q.GrowthStart(3), Is.EqualTo(start - 1), "once per tier per round");
        }

        [Test]
        public void TowerShieldAndDrill()
        {
            var t5 = new UnitDef("Dragon", "X", 5, false, 10, 3, 9, null);
            var f = new Fight(new[] { t5 }, new[] { U("Wall", 0, 9) }, 0, null, bonuses: new[] { null, new FightBonus { T5DamageReduction = 1 } });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.A.Queue[0], false);
            Assert.That(f.B.Queue[0].Health, Is.EqualTo(9 - 2));
            var d = new Fight(new[] { new UnitDef("Mid", "X", 3, false, 5, 1, 2, null), U("Low", 1, 2) }, new UnitDef[0], 0, null,
                bonuses: new[] { new FightBonus { TierHealth = 1, TierHealthMin = 2, TierHealthMax = 4 }, null });
            Assert.That(d.A.Deck.Single(u => u.Def.Name == "Mid").MaxHealth, Is.EqualTo(3));
        }

        [Test]
        public void TierEffectsIncludeTheUpgradedUnit()
        {
            var g = NewGame("Elves", "Galadriel");
            var p = g.Players[0];
            p.AddItem(Items.Named("Ironshield"), 1);   // "Your T2 units gain +2 health"
            var dwarf = Unit("Elves", "Dwarf");
            var ironkin = Unit("Elves", "Ironkin");
            Assert.That(dwarf.Tier, Is.EqualTo(ironkin.Tier), "T2 and T2.5 share the tier number");
            Assert.That(p.FightDef(dwarf).Health, Is.EqualTo(dwarf.Health + 2));
            Assert.That(p.FightDef(ironkin).Health, Is.EqualTo(ironkin.Health + 2), "T2 effects apply to T2.5 too");
        }

        [Test]
        public void WitchKingSurcharges_PairingIIOnly()
        {
            var p = NewGame("Undead", "Witch King").Players[0];
            var wight = Unit("Undead", "Wight");
            Assert.That(p.CostOf(TurnAction.Buy(wight)), Is.EqualTo(wight.Cost), "1 Jan (user, b7): no surcharge on Wights any more");
            Assert.That(p.FactionBuildingCost(2), Is.EqualTo(FactionBuildings.Cost(p.Rules, p.Faction, 2) + 1));
            Assert.That(p.FactionBuildingCost(1), Is.EqualTo(FactionBuildings.Cost(p.Rules, p.Faction, 1)));
        }

        [Test]
        public void GrafterPricesAndBobWargRiders()
        {
            var g = NewGame("Undead", "The Grafter");
            var p = g.Players[0];
            var line = p.Faction.LineForTier(2);
            Assert.That(p.CostOf(TurnAction.Buy(line.Upgrade)), Is.EqualTo(line.Upgrade.Cost - 1), "Grafter: Abomination -1");
            Assert.That(p.BuildCost(2, true), Is.EqualTo(line.UpgradeBuildingCost - 2), "Grafter: Abomination building -2");
            Assert.That(p.BuildCost(2, false), Is.EqualTo(line.BuildingCost), "Zombie building unchanged");
            Assert.That(p.CostOf(TurnAction.Upgrade(line.Base)), Is.EqualTo(line.Upgrade.Cost - 1 - line.Base.Cost), "upgrading pays the discounted difference");

            var bob = NewGame("Orcs", "Bob").Players[0];
            var warg = Unit("Orcs", "Warg Rider");
            Assert.That(bob.FightDef(warg).Health, Is.EqualTo(warg.Health + 1), "Bob: Warg Riders +1 health");
            Assert.That(bob.GrowthStart(warg.Tier), Is.EqualTo(1), "Bob: Warg Rider bank grows from the start");
        }

        [Test]
        public void OlukGrafterAndBob()
        {
            var g = NewGame("Undead", "The Grafter");
            var p = g.Players[0];
            var abom = Unit("Undead", "Abomination");
            Assert.That(p.FightDef(abom).Shield, Is.False);
            var t = g.BuyTurn(0);
            t.TryApply(TurnAction.BuildUpgrade(1));
            Assert.That(p.FightDef(abom).Shield, Is.True, "T1.5 building: Shield");
            for (int tier = 3; tier <= 5; tier++) { t.TryApply(TurnAction.Build(tier)); t.TryApply(TurnAction.BuildUpgrade(tier)); }
            var full = p.FightDef(abom);
            Assert.That((full.Heavy >= 1, full.GiantSlayer, full.Reap), Is.EqualTo((true, 1, true)));

            Assert.That(Game.BonusFor(NewGame("Orcs", "Oluk the Bloodshaman").Players[0]).InjuredTargetBonus, Is.EqualTo(1));
            var o = new Fight(new[] { U("Orc", 2, 9) }, new[] { U("Wall", 0, 9) }, 0, null, bonuses: new[] { new FightBonus { InjuredTargetBonus = 1 }, null });
            LayOut(o, 0); LayOut(o, 1);
            o.Activate(o.A.Queue[0], false);
            o.Activate(o.A.Queue[0], false);
            Assert.That(o.B.Queue[0].Health, Is.EqualTo(9 - 2 - 3), "2 on a healthy target, then 3 on an injured one");

            var b = NewGame("Orcs", "Bob");
            var bp = b.Players[0];
            int pair1 = bp.FactionBuildingCost(1);
            b.BuyTurn(0).TryApply(TurnAction.BuildUpgrade(1));
            Assert.That(bp.FactionBuildingCost(1), Is.EqualTo(pair1 - 1), "Bob: pairing buildings -1 per upgraded building");
        }

        [Test]
        public void Flying_ReachesOnlyTheFrontThreeEnemies()
        {
            // user, 31 Dec: Flying can only attack the front 3 enemies on the table (as Ranged on the Narrow Pass); among them it picks like Ranged
            UnitDef[] five(string soft) => new[] { U(soft == "E1" ? "Soft" : "E1", 0, soft == "E1" ? 1 : 5), U("E2", 0, 5), U("E3", 0, 5), U("E4", 0, 5), U(soft == "E5" ? "Soft" : "E5", 0, soft == "E5" ? 1 : 5) };
            Fight Lay(UnitDef attacker, UnitDef[] b, FightBonus bonus = null)
            {
                var f = new Fight(new[] { attacker }, b, 0, null, bonuses: new[] { bonus, null });
                LayOut(f, 0); LayOut(f, 1);
                return f;
            }
            var bird = U("Bird", 1, 9, "Flying");
            var f1 = Lay(bird, five("E5"));
            Assert.That(f1.ChooseTarget(f1.A.Queue[0]).Def.Name, Is.EqualTo("E1"), "the killable 5th enemy is out of reach: the front one");
            var f2 = Lay(bird, five("E1"));
            Assert.That(f2.ChooseTarget(f2.A.Queue[0]).Def.Name, Is.EqualTo("Soft"), "a kill among the front 3");
            var both = U("Gunship", 1, 9, "Flying", "Ranged");
            var f3 = Lay(both, five("E5"));
            Assert.That(f3.ChooseTarget(f3.A.Queue[0]).Def.Name, Is.EqualTo("Soft"), "Ranged too: full reach");
            var f4 = Lay(both, five("E5"), new FightBonus { NarrowPass = true });
            Assert.That(f4.ChooseTarget(f4.A.Queue[0]).Def.Name, Is.EqualTo("E1"), "Narrow Pass: Ranged reaches the front 3 too");
            var f5 = Lay(bird, new[] { U("Front", 0, 5), U("Soft", 0, 1) });
            Assert.That(f5.ChooseTarget(f5.A.Queue[0]).Def.Name, Is.EqualTo("Soft"), "3 or fewer enemies: all in reach");
        }

        [Test]
        public void WarDrumsNarrowPassFreshRecruits()
        {
            var twin = U("Twin", 1, 9);
            var w = new Fight(new[] { twin, twin }, new[] { U("Wall", 0, 30) }, 0, null, bonuses: new[] { new FightBonus { WarDrums = true }, null });
            LayOut(w, 0); LayOut(w, 1);
            w.Activate(w.A.Queue[0], false);
            Assert.That(w.B.Queue[0].Health, Is.EqualTo(30 - 2), "a copy on the table: +1 attack");
            var n = new Fight(new[] { U("Archer", 1, 3, "Ranged") }, new[] { U("E1", 0, 5), U("E2", 0, 5), U("E3", 0, 5), U("Weak", 0, 1) }, 0, null, bonuses: new[] { new FightBonus { NarrowPass = true }, null });
            LayOut(n, 0); LayOut(n, 1);
            Assert.That(n.ChooseTarget(n.A.Queue[0]).Def.Name, Is.Not.EqualTo("Weak"), "the 4th enemy is out of reach");
            var recruit = U("Recruit", 1, 2);
            var fr = new Fight(new[] { recruit, recruit }, new UnitDef[0], 0, null,
                bonuses: new[] { new FightBonus { FreshRecruits = true, FreshCounts = new System.Collections.Generic.Dictionary<UnitDef, int> { [recruit] = 1 } }, null });
            Assert.That(fr.A.Deck.Count(u => u.MaxHealth == 3), Is.EqualTo(1), "only the one bought this round");
        }

        [Test]
        public void FullGameWithHeroesAndItemsFinishes()
        {
            var rules = GameRules.Simulation();
            rules.UseHeroes = rules.UseItems = rules.UseFactionBuildings = rules.UseModifiers = true;
            var table = ValueTable.Default(T.Data);
            foreach (var f in T.Data.Factions)
                foreach (var hero in Heroes.For(f.Name))
                {
                    var g = new Game(f, T.Data.Factions[(T.Data.Factions.ToList().IndexOf(f) + 1) % T.Data.Factions.Count], new ValueAI(table), new ValueAI(table), rules, new SeededRng(7), hero).Run();
                    Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached), hero.Name);
                    Assert.That(g.Players[0].Hero, Is.SameAs(hero));
                    if (g.Round >= 8) Assert.That(g.Players[0].Items.Count, Is.GreaterThanOrEqualTo(2), hero.Name);
                }
        }
    }
}
