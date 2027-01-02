using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    /// <summary>
    /// The faction economy buildings (user, 26 Dec night): +1 gold per turn each, and Money Lender loans, Bank deposits,
    /// the Organ Harvester, the Mine's discount and Crystal Cavern crystals. Also the cheaper Workshop and item rounds that
    /// never offer an item you own.
    /// </summary>
    public class EconomyBuildingTests
    {
        static GameRules Rules(int gold = 100)
        {
            return new GameRules { StartingGold = gold, UseExtraBuildings = true, UseFactionBuildings = true, KeepFights = false };
        }

        static Game NewGame(string a, string b = "Orcs", GameRules rules = null, ulong seed = 7) =>
            new Game(T.Data.Faction(a), T.Data.Faction(b), new PassController(), new PassController(), rules ?? Rules(), new SeededRng(seed));

        static void FinishRound(Game g)
        {
            g.BeginFight().Run();
            g.EndRound();
        }

        [Test]
        public void EachFactionHasOne_NearTheUsersPrices_AndOnlyWithTheSwitchOn()
        {
            var prices = new Dictionary<string, (string name, int cost)>
            {
                ["Humans"] = (Extras.MoneyLender, 8), ["Elves"] = (Extras.TreeOfLearning, 9), ["Undead"] = (Extras.BoneMasonry, 10),
                ["Dungeon"] = (Extras.Bank, 10), ["Fortress"] = (Extras.DenOfThieves, 10),   // rotated (user, 2 Jan)
                ["Orcs"] = (Extras.MercenaryGuild, 16), ["Mages"] = (Extras.CrystalCavern, 6),
            };
            foreach (var kv in prices)
            {
                var e = Extras.EconomyFor(kv.Key);
                Assert.That(e.Name, Is.EqualTo(kv.Value.name));
                Assert.That(Extras.Cost(new GameRules(), e), Is.InRange(kv.Value.cost - 2, kv.Value.cost + 2), e.Name + ": the user's price, tuned by at most 2");
                Assert.That(Extras.For(kv.Key, Rules()).Contains(e), Is.True);
                Assert.That(Extras.For(kv.Key, new GameRules { UseExtraBuildings = true, UseFactionEconomy = false }).Contains(e), Is.False);
                Assert.That(Extras.For(kv.Key, new GameRules { UseExtraBuildings = false }).Contains(e), Is.False);
            }
        }

        [TestCase("Humans")]
        [TestCase("Elves")]
        [TestCase("Orcs")]
        [TestCase("Undead")]
        [TestCase("Mages")]
        [TestCase("Dungeon")]
        [TestCase("Fortress")]
        public void GivesOneGoldPerTurn(string faction)
        {
            var g = NewGame(faction);
            g.BeginRound();
            var p = g.Players[0];
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.EconomyFor(faction).Name)));
            FinishRound(g);
            int before = p.Gold;
            g.BeginRound();
            Assert.That(p.Gold, Is.EqualTo(before + g.CurrentIncome + 1));
            Assert.That(g.Players[1].Gold, Is.EqualTo(100 + g.CurrentIncome), "the other player has none");
        }

        [Test]
        public void MoneyLender_LoanOfTheRoundNumber_PaidBackWithThatRoundsNumberTwoRoundsLater()
        {
            // user, 29 Dec: the loan is the round number; two rounds later the new round's number comes off
            var g = NewGame("Humans");
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.MoneyLender)));
            Assert.That(p.LoanAmount, Is.EqualTo(1), "round 1: a loan of 1");
            FinishRound(g);
            g.BeginRound();
            FinishRound(g);
            g.BeginRound();   // round 3
            t = g.BuyTurn(0);
            int gold = p.Gold;
            Assert.That(t.TryApply(TurnAction.Loan()));
            Assert.That(p.Gold, Is.EqualTo(gold + 3), "+3 in round 3");
            Assert.That(p.LoanDue, Is.EqualTo(5), "5 comes off in round 5");
            Assert.That(p.NextLoan.due, Is.EqualTo(5));
            Assert.That(t.CanApply(TurnAction.Loan()), Is.False, "one loan a round");
            FinishRound(g);
            int after = p.Gold;
            g.BeginRound();   // round 4
            Assert.That(p.Gold, Is.EqualTo(after + g.CurrentIncome + 1), "nothing comes off the next round");
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Loan()), Is.False, "one loan at a time");
            FinishRound(g);
            after = p.Gold;
            g.BeginRound();   // round 5
            Assert.That(p.Gold, Is.EqualTo(after + g.CurrentIncome + 1 - 5), "round 5: its number comes off");
            Assert.That(p.LoanDue, Is.EqualTo(0));
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Loan()), "paid back: a new loan");
            Assert.That(p.LoanAmount, Is.EqualTo(5));
        }

        [Test]
        public void MoneyLender_OldRule_LoanOfTheRoundsIncome_PaidBackWithTwoMoreTwoRoundsLater()
        {
            var oldRules = Rules();
            oldRules.LoanByRound = false;   // the 28 Dec rule
            var g = NewGame("Humans", rules: oldRules);
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.MoneyLender)));
            Assert.That(t.CanApply(TurnAction.Loan()), Is.False, "round 1 has no income to borrow");
            FinishRound(g);
            g.BeginRound();
            t = g.BuyTurn(0);
            int income = g.CurrentIncome, gold = p.Gold;
            Assert.That(income, Is.GreaterThan(0));
            Assert.That(t.TryApply(TurnAction.Loan()));
            Assert.That(p.Gold, Is.EqualTo(gold + income));
            Assert.That(p.LoanDue, Is.EqualTo(income + 2));
            Assert.That(t.CanApply(TurnAction.Loan()), Is.False, "one loan a round");
            Assert.That(p.NextLoan.due, Is.EqualTo(g.Round + 2), "paid back two rounds later (user, 28 Dec)");
            FinishRound(g);
            int after = p.Gold;
            g.BeginRound();
            Assert.That(p.Gold, Is.EqualTo(after + g.CurrentIncome + 1), "nothing comes off the next round");
            Assert.That(p.LoanDue, Is.EqualTo(income + 2));
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Loan()), Is.False, "one loan at a time (user, 28 Dec night)");
            FinishRound(g);
            after = p.Gold;
            g.BeginRound();
            Assert.That(p.Gold, Is.EqualTo(after + g.CurrentIncome + 1 - (income + 2)), "two rounds later it comes off");
            Assert.That(p.LoanDue, Is.EqualTo(0));
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Loan()), "paid back: a new loan");
        }

        [Test]
        public void MoneyLender_WhatYouCantPayComesOffTheRoundAfter()
        {
            var rules = Rules();
            rules.LoanByRound = false;      // the income loan, so the interest can be set
            rules.LoanInterest = 20;   // more than a round's gold: there is always something left owed
            var g = NewGame("Humans", rules: rules);
            g.BeginRound();
            var p = g.Players[0];
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.MoneyLender)));
            FinishRound(g);
            g.BeginRound();   // round 2: borrow
            int owed = g.CurrentIncome + 20;
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.Loan()));
            FinishRound(g);
            g.BeginRound();   // round 3
            FinishRound(g);
            p.Gold = 0;   // spent everything before round 4's income
            g.BeginRound();   // round 4: the loan is due
            int short_ = owed - (g.CurrentIncome + 1);
            Assert.That(short_, Is.GreaterThan(0));
            Assert.That(p.Gold, Is.EqualTo(0), "all it had went to the loan");
            Assert.That(p.LoanDue, Is.EqualTo(short_), "what you could not pay is still owed");
            Assert.That(p.NextLoan.due, Is.EqualTo(g.Round + 1), "and comes off the round after");
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Loan()), Is.False, "not while you still owe");
        }

        [Test]
        public void Bank_DepositUpToFive_BackDoubledFourRoundsLater_OneAtATime()
        {
            var g = NewGame("Dungeon");   // the Dungeon's since 2 Jan (user)
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.CanApply(TurnAction.Deposit(5)), Is.False, "needs the Bank");
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.Bank)));
            Assert.That(t.CanApply(TurnAction.Deposit(6)), Is.False, "at most 5");
            int gold = p.Gold;
            Assert.That(t.TryApply(TurnAction.Deposit(5)));
            Assert.That(p.Gold, Is.EqualTo(gold - 5));
            Assert.That(t.CanApply(TurnAction.Deposit(1)), Is.False, "one deposit at a time");
            Assert.That(p.PendingGold, Is.EqualTo(10));
            for (int r = 2; r <= 4; r++)   // 1 Jan (user): a whole extra round to pay back (it was 3 rounds)
            {
                FinishRound(g);
                int before = p.Gold;
                g.BeginRound();
                Assert.That(p.Gold, Is.EqualTo(before + g.CurrentIncome + 1), $"round {r}: not back yet");
                Assert.That(g.BuyTurn(0).CanApply(TurnAction.Deposit(1)), Is.False);
            }
            FinishRound(g);
            int b4 = p.Gold;
            g.BeginRound();   // round 5 = deposited in round 1 + 4
            Assert.That(p.Gold, Is.EqualTo(b4 + g.CurrentIncome + 1 + 10));
            Assert.That(p.Deposits, Is.Empty);
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Deposit(5)), "the Bank is free again");
        }

        [Test]
        public void BoneMasonry_HoldsCorpses_AndTheyPayForBuildings()
        {
            // user, 28 Dec: no corpses without a corpse building; Bone Masonry holds 30 and pays any building, 5 corpses a gold
            var g = NewGame("Undead");
            g.BeginRound();
            var p = g.Players[0];
            p.AddCorpses(12);
            Assert.That(p.Corpses, Is.EqualTo(0), "nowhere to keep them");
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.BoneMasonry)));
            p.AddCorpses(50);
            Assert.That(p.Corpses, Is.EqualTo(30), "Bone Masonry holds 30");
            p.Corpses = 23;   // 4 gold's worth, 3 left over
            var build = TurnAction.Build(2);
            int price = p.BaseCostOf(build), gold = p.Gold;
            Assert.That(p.CostOf(build), Is.EqualTo(price - 4));
            Assert.That(p.CorpseCostOf(build), Is.EqualTo(20));
            Assert.That(t.TryApply(build));
            Assert.That(p.Gold, Is.EqualTo(gold - (price - 4)));
            Assert.That(p.Corpses, Is.EqualTo(3));
            // switched off, corpses are kept
            p.Corpses = 20;
            Assert.That(t.TryApply(TurnAction.CorpsePay(false)));
            var up = TurnAction.BuildUpgrade(2);
            Assert.That(p.CostOf(up), Is.EqualTo(p.BaseCostOf(up)));
            Assert.That(p.CorpseCostOf(up), Is.EqualTo(0));
            Assert.That(t.TryApply(TurnAction.CorpsePay(true)));
            Assert.That(p.CostOf(up), Is.EqualTo(System.Math.Max(0, p.BaseCostOf(up) - 4)));
            // with the Graveyard as well: 60
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.Graveyard)));
            p.AddCorpses(100);
            Assert.That(p.Corpses, Is.EqualTo(60));
            Assert.That(PlayerState.IsBuilding(TurnAction.BuildExtra(Extras.Bigness)), Is.False, "potions are not buildings");
        }

        [Test]
        public void BoneMasonry_CountsTheEnemysDeathsInTheFight()
        {
            int fightsWithDeaths = 0;
            for (ulong seed = 1; seed <= 8; seed++)   // 30 Dec: against Elves (Spearmen 1/2 outlast round-1 Skeletons)
            {
                var rules = Rules();
                rules.KeepFights = true;
                var g = new Game(T.Data.Faction("Undead"), T.Data.Faction("Elves"),
                    new ScriptedController(t => { t.TryApply(TurnAction.BuildExtra(Extras.BoneMasonry)); foreach (var a in t.LegalActions().Where(a => a.Kind == TurnActionKind.Buy)) t.TryApply(a); }),
                    new ScriptedController(t => { foreach (var a in t.LegalActions().Where(a => a.Kind == TurnActionKind.Buy)) t.TryApply(a); }),
                    rules, new SeededRng(seed));
                g.BeginRound();
                g.RunController(0); g.RunController(1);
                var p = g.Players[0];
                var fight = g.BeginFight();
                fight.Run();
                g.EndRound();
                int deaths = fight.Deaths[1];
                if (deaths > 0) fightsWithDeaths++;
                Assert.That(p.Corpses, Is.EqualTo(System.Math.Min(30, deaths)), "a corpse for each enemy unit that died");
            }
            Assert.That(fightsWithDeaths, Is.GreaterThan(0));
        }

        [Test]
        public void MercenaryGuild_TwoOffers_PlusOneForTheNewer_OneHireARound()
        {
            // user, 28 Dec: two offers, the older at its price and the newer at +1 (the -2/-1/full discounts and unlimited hires put
            // Orcs at 84%); each round the older leaves, the newer moves down, a new one arrives; one hire a round
            var old = Rules();
            old.GuildInLevels = false;   // 1 Jan: the Guild has three levels now; this is the 28 Dec Guild
            old.GuildHiresPerRound = 1;
            var g = NewGame("Orcs", "Humans", old);
            g.BeginRound();
            var p = g.Players[0];
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.MercenaryGuild)));
            var offer = p.GuildSlots.ToList();
            Assert.That(offer.Take(2).All(m => m != null && m.IsMercenary && m.Tier == 1), "T1.5 mercenaries at first");
            Assert.That(p.GuildOffers, Is.EqualTo(2));
            Assert.That(offer[2], Is.Null, "two offers");
            Assert.That(offer[0], Is.Not.EqualTo(offer[1]));
            Assert.That(p.GuildPrice(0), Is.EqualTo(offer[0].Cost), "the older at its price");
            Assert.That(p.GuildPrice(1), Is.EqualTo(offer[1].Cost + 1), "the newer at +1");
            FinishRound(g);
            g.BeginRound();
            Assert.That(p.GuildSlots[0], Is.EqualTo(offer[1]), "the newer moved down");
            Assert.That(p.GuildPrice(0), Is.EqualTo(offer[1].Cost), "and is at its price now");
            Assert.That(p.GuildSlots[1], Is.Not.Null.And.Not.EqualTo(offer[0]), "the older left, a new one arrived");
            var t = g.BuyTurn(0);
            int gold = p.Gold, n = p.Army.Count, cost = p.GuildPrice(1);
            var hired = p.GuildSlots[1];
            Assert.That(t.TryApply(TurnAction.GuildHire(1, hired)));
            Assert.That(t.CanApply(TurnAction.GuildHire(0, p.GuildSlots[0])), Is.False, "one hire a round");
            Assert.That(p.Gold, Is.EqualTo(gold - cost));
            Assert.That(p.Army, Does.Contain(hired));
            Assert.That(p.Army.Count, Is.EqualTo(n + 1));
            FinishRound(g);
            g.BeginRound();
            Assert.That(p.GuildSlots[0], Is.Null, "the hired one's place moved down empty");
            Assert.That(p.GuildSlots[1], Is.Not.Null, "one arrives each round");
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.GuildHire(1, p.GuildSlots[1])), "a new round, a new hire");
        }

        [Test]
        public void MercenaryGuild_ShowsT3FromRound6_AndT5FromRound14()
        {
            var r = new GameRules();
            Assert.That(PlayerState.GuildPool(5, r).All(m => m.Tier == 1));
            Assert.That(PlayerState.GuildPool(6, r).Any(m => m.Tier == 3));
            Assert.That(PlayerState.GuildPool(13, r).All(m => m.Tier <= 3));
            Assert.That(PlayerState.GuildPool(14, r).Any(m => m.Tier == 5));
            Assert.That(Extras.Named(Extras.Mine), Is.Null, "the Guild replaced the Mine");
            Assert.That(Extras.Named(Extras.OrganHarvester), Is.Null, "Bone Masonry replaced the Organ Harvester");
        }

        [Test]
        public void OldCrystals_SellWithinOneToFiveRounds_ForOneAndAHalfToThreeTimes()
        {
            GameRules.Overrides["CrystalsAtOnce"] = "1";   // the old crystals, off since 28 Dec (sim: --rule CrystalsAtOnce=1)
            try { OldCrystals_SellWithinOneToFiveRounds_ForOneAndAHalfToThreeTimesBody(); }
            finally { GameRules.Overrides.Clear(); }
        }

        static void OldCrystals_SellWithinOneToFiveRounds_ForOneAndAHalfToThreeTimesBody()
        {
            var delays = new HashSet<int>();
            var payouts = new HashSet<int>();
            for (ulong seed = 1; seed <= 60; seed++)
            {
                var g = NewGame("Mages", seed: seed);
                g.BeginRound();
                var p = g.Players[0];
                var t = g.BuyTurn(0);
                Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.CrystalCavern)));
                int gold = p.Gold;
                Assert.That(t.TryApply(TurnAction.Invest(10)));
                Assert.That(p.Gold, Is.EqualTo(gold - 10));
                Assert.That(t.CanApply(TurnAction.Invest(1)), Is.False, "one crystal at a time");
                Assert.That(p.PendingGold, Is.EqualTo(22.5).Within(1e-9), "its average until drawn");
                int arrived = 0;
                for (int r = 2; r <= 7 && arrived == 0; r++)
                {
                    FinishRound(g);
                    int before = p.Gold;
                    g.BeginRound();
                    int extra = p.Gold - before - g.CurrentIncome - 1;
                    if (extra > 0) { arrived = r; payouts.Add(extra); delays.Add(r - 1); }
                    else Assert.That(p.Crystals.Count, Is.EqualTo(1));
                }
                Assert.That(arrived, Is.InRange(2, 6), $"seed {seed}");
                Assert.That(p.Crystals, Is.Empty);
            }
            Assert.That(delays.Min(), Is.EqualTo(1));
            Assert.That(delays.Max(), Is.EqualTo(5));
            Assert.That(payouts.Min(), Is.GreaterThanOrEqualTo(15));
            Assert.That(payouts.Max(), Is.LessThanOrEqualTo(30));
            Assert.That(payouts.Count, Is.GreaterThan(5), "the price varies");
        }

        [Test]
        public void Workshop_AndMachines_AtTheUsersPrices()
        {
            var r = new GameRules();
            Assert.That(Extras.Cost(r, Extras.Named(Extras.Workshop)), Is.EqualTo(6), "29 Dec: 1 less");
            // user, 30 Dec: every machine starts at 2 (then 1 more for each of its kind you have)
            Assert.That(Extras.Cost(r, Extras.Named(Extras.Ballista)), Is.EqualTo(2));
            Assert.That(Extras.Cost(r, Extras.Named(Extras.FirstAidTent)), Is.EqualTo(2));
            Assert.That(Extras.Cost(r, Extras.Named(Extras.Catapult)), Is.EqualTo(2));
            Assert.That(T.Data.Unit("Swordsman").Health, Is.EqualTo(4), "user, 30 Dec: +1 health instead of cheaper machines");
        }

        [Test]
        public void PotionOfResistance_TheFirstUnitsPlayedAreImmune()
        {
            // user, 30 Dec: an Orc potion; the first n units played are Immune 1 that fight (runs 78/78b: n 4, 2 gold)
            var e = Extras.Named(Extras.Resistance);
            Assert.That((e.Faction, e.Potion, e.Requires, Extras.Cost(new GameRules(), e)), Is.EqualTo(("Orcs", true, Extras.PotionTent, 2)));
            var f = new Combat.Fight(new[] { T.U("A", 1, 3), T.U("B", 1, 3), T.U("C", 1, 3) }, new[] { T.U("X", 1, 3) }, 0,
                bonuses: new[] { new Combat.FightBonus { FirstCardsImmune = 2 }, null });
            Assert.That(f.A.Deck.Select(u => u.IsImmune), Is.EqualTo(new[] { true, true, false }));
            Assert.That(new GameRules().ResistancePotionUnits, Is.EqualTo(4));
        }

        [Test]
        public void Machines_CanBeBoughtAgain_EachOneDearer()
        {
            var g = NewGame("Humans");
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.Workshop)));
            foreach (int price in new[] { 2, 3, 4 })
            {
                Assert.That(p.CostOf(TurnAction.BuildExtra(Extras.Catapult)), Is.EqualTo(price));
                int gold = p.Gold;
                Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.Catapult)));
                Assert.That(gold - p.Gold, Is.EqualTo(price));
            }
            Assert.That(p.ExtraCount(Extras.Catapult), Is.EqualTo(3));
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.Ballista)) && t.TryApply(TurnAction.BuildExtra(Extras.Ballista)));
            Assert.That(p.CostOf(TurnAction.BuildExtra(Extras.Ballista)), Is.EqualTo(4), "2, 3, then 4");
            Assert.That(p.CostOf(TurnAction.BuildExtra(Extras.FirstAidTent)), Is.EqualTo(2), "each kind counts on its own");
            var fb = Game.BonusFor(p);
            Assert.That((fb.Catapults, fb.Ballistas, fb.Tents), Is.EqualTo((3, 2, 0)));
            Assert.That(t.CanApply(TurnAction.BuildExtra(Extras.Workshop)), Is.False, "the Workshop itself only once");
        }

        [Test]
        public void ItemRound_NeverOffersAnItemYouOwn()
        {
            var rules = new GameRules { StartingGold = 10, UseItems = true, KeepFights = false };
            var t1 = Items.All.Where(i => i.Tier == 1 && i.ExcludedFaction != "Humans").ToList();
            Assert.That(t1.Count, Is.GreaterThanOrEqualTo(3));
            for (ulong seed = 1; seed <= 10; seed++)
            {
                var g = NewGame("Humans", rules: rules, seed: seed);
                var p = g.Players[0];
                foreach (var item in t1.Skip(1)) p.AddItem(item, 1);   // owns all T1 items but one (bought from the merchant)
                while (g.Round < 3) g.PlayRound();
                g.BeginRound();   // round 4: the T1 item round
                Assert.That(p.PendingOffer, Is.Not.Null);
                Assert.That(p.PendingOffer.Select(i => i.Name), Is.EqualTo(new[] { t1[0].Name }), $"seed {seed}");
                Assert.That(g.Players[1].PendingOffer.Length, Is.EqualTo(2), "the other player still gets two");
            }
        }

        [Test]
        public void Journal_CodesRoundTrip()
        {
            var f = T.Data.Faction("Humans");
            foreach (var a in new[] { TurnAction.Loan(), TurnAction.Deposit(4), TurnAction.Invest(17) })
            {
                var back = Openings.Decode(f, Openings.Encode(a));
                Assert.That(back.Kind, Is.EqualTo(a.Kind));
                Assert.That(back.Tier, Is.EqualTo(a.Tier));
            }
        }

        [Test]
        public void Journal_ReplaysLoansDepositsAndOldCrystals()
        {
            GameRules.Overrides["CrystalsAtOnce"] = "1";   // the old crystals, off since 28 Dec (sim: --rule CrystalsAtOnce=1)
            try { Journal_ReplaysLoansDepositsAndOldCrystalsBody(); }
            finally { GameRules.Overrides.Clear(); }
        }

        static void Journal_ReplaysLoansDepositsAndOldCrystalsBody()
        {
            var values = ValueTable.Default(T.Data);
            foreach (var (faction, building, use) in new[] { ("Humans", Extras.MoneyLender, TurnAction.Loan()), ("Dungeon", Extras.Bank, TurnAction.Deposit(1)), ("Mages", Extras.CrystalCavern, TurnAction.Invest(1)) })
            {
                var s = new GameSession(T.Data, new ValueAI(values));
                s.StartGame(faction, "Orcs", 41);
                s.EndTurn(); s.SkipFight(); s.NextRound();
                var you = s.Player(GameSession.You);
                if (!s.Apply(TurnAction.BuildExtra(building))) { s.EndTurn(); s.SkipFight(); s.NextRound(); Assert.That(s.Apply(TurnAction.BuildExtra(building)), s.Message); }
                Assert.That(s.Apply(use), faction + ": " + s.Message);
                s.EndTurn(); s.SkipFight(); s.NextRound();
                string summary = you.Summary();
                double pending = you.PendingGold;
                var again = new GameSession(T.Data, new ValueAI(values));
                Assert.That(again.Replay(s.Journal.ToList(), new ValueAI(values)), Is.True, faction);
                Assert.That(again.Player(GameSession.You).Summary(), Is.EqualTo(summary), faction);
                Assert.That(again.Player(GameSession.You).PendingGold, Is.EqualTo(pending), faction);
                Assert.That(again.StateHash(), Is.EqualTo(s.StateHash()), faction);
            }
        }

        [Test]
        public void Clone_CopiesLoansDepositsAndOldCrystals()
        {
            GameRules.Overrides["CrystalsAtOnce"] = "1";   // the old crystals, off since 28 Dec (sim: --rule CrystalsAtOnce=1)
            try { Clone_CopiesLoansDepositsAndOldCrystalsBody(); }
            finally { GameRules.Overrides.Clear(); }
        }

        static void Clone_CopiesLoansDepositsAndOldCrystalsBody()
        {
            var g = NewGame("Mages");
            g.BeginRound();
            var p = g.Players[0];
            g.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.CrystalCavern));
            g.BuyTurn(0).Apply(TurnAction.Invest(6));
            var c = p.Clone(p.Rules);
            Assert.That(c.PendingGold, Is.EqualTo(p.PendingGold));
            FinishRound(g);
            g.BeginRound();   // the original's crystal is drawn; the copy's must not change with it
            Assert.That(c.Crystals[0].Due, Is.EqualTo(0));
        }

        [Test]
        public void ValueAI_DepositsInvestsAndBorrows_OldCrystals()
        {
            GameRules.Overrides["CrystalsAtOnce"] = "1";   // the old crystals, off since 28 Dec (sim: --rule CrystalsAtOnce=1)
            try { ValueAI_DepositsInvestsAndBorrows_OldCrystalsBody(); }
            finally { GameRules.Overrides.Clear(); }
        }

        static void ValueAI_DepositsInvestsAndBorrows_OldCrystalsBody()
        {
            var values = ValueTable.Default(T.Data);
            var rules = Rules(30);
            ValueTable.IncludeVarietyKeys = true;
            try
            {
                var dungeon = NewGame("Dungeon", rules: rules);
                dungeon.BeginRound();
                dungeon.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.Bank));
                var plan = ValueAI.PlanTurn(dungeon.Players[0], 3, rules, values.For(T.Data.Faction("Dungeon")));
                Assert.That(plan.Actions.Any(a => a.Kind == TurnActionKind.Deposit), string.Join(", ", plan.Actions));

                var mages = NewGame("Mages", rules: rules);
                mages.BeginRound();
                mages.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.CrystalCavern));
                plan = ValueAI.PlanTurn(mages.Players[0], 3, rules, values.For(T.Data.Faction("Mages")));
                Assert.That(plan.Actions.Any(a => a.Kind == TurnActionKind.Invest), string.Join(", ", plan.Actions));

                // Humans: a loan when the extra gold buys something worth more than paying it back with interest.
                var poor = Rules(0);
                var humans = NewGame("Humans", rules: poor);
                while (humans.Round < 5) humans.PlayRound();
                humans.BeginRound();
                var h = humans.Players[0];
                h.Gold = h.ExtraCost(Extras.MoneyLender);   // just enough to build it (the price is tuned)
                humans.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.MoneyLender));
                var hv = values.For(T.Data.Faction("Humans"));
                hv.Buildings["X:" + FactionValues.LoanKey] = Ramp.Flat(0.01);   // repaying is almost free: always borrow
                plan = ValueAI.PlanTurn(h, humans.Round, poor, hv);
                Assert.That(plan.Actions.FirstOrDefault()?.Kind, Is.EqualTo(TurnActionKind.Loan), string.Join(", ", plan.Actions));
                hv.Buildings["X:" + FactionValues.LoanKey] = Ramp.Flat(100);   // repaying is ruinous: never
                plan = ValueAI.PlanTurn(h, humans.Round, poor, hv);
                Assert.That(plan.Actions.Any(a => a.Kind == TurnActionKind.Loan), Is.False);
            }
            finally { ValueTable.IncludeVarietyKeys = false; }
        }

        [Test]
        public void RuleOverrides_SetEveryNewGameRules()
        {
            GameRules.Overrides["CrystalsAtOnce"] = "2";
            GameRules.Overrides["CrystalMaxMultiplier"] = "2.5";
            try
            {
                var r = new GameRules { StartingGold = 3 };
                Assert.That(r.CrystalsAtOnce, Is.EqualTo(2));
                Assert.That(r.CrystalMaxMultiplier, Is.EqualTo(2.5));
                Assert.That(r.StartingGold, Is.EqualTo(3), "an initializer still wins");
            }
            finally { GameRules.Overrides.Clear(); }
            Assert.That(new GameRules().CrystalsAtOnce, Is.EqualTo(0), "no crystals since 28 Dec");
        }

        [Test]
        public void ValueAI_WithoutEconomy_LeavesItOut()
        {
            var values = ValueTable.Default(T.Data);
            var rules = Rules(30);
            ValueTable.IncludeVarietyKeys = true;
            try
            {
                var dungeon = NewGame("Dungeon", rules: rules);
                dungeon.BeginRound();
                var fv = values.For(T.Data.Faction("Dungeon")); fv.Buildings["X:" + Extras.Bank] = Ramp.Flat(40);   // worth building at any tuned price
                Assert.That(ValueAI.PlanTurn(dungeon.Players[0], 3, rules, fv).Actions.Any(ValueAI.IsEconomy), "with: builds the Bank");
                Assert.That(ValueAI.PlanTurnWithoutEconomy(dungeon.Players[0], 3, rules, fv).Actions.Any(ValueAI.IsEconomy), Is.False);
                dungeon.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.Bank));
                Assert.That(ValueAI.PlanTurnWithoutEconomy(dungeon.Players[0], 3, rules, fv).Actions.Any(ValueAI.IsEconomy), Is.False, "no deposit either");
                Assert.That(ValueAI.PlanTurn(dungeon.Players[0], 3, rules, fv).Actions.Any(a => a.Kind == TurnActionKind.Deposit), "and back to normal after");
            }
            finally { ValueTable.IncludeVarietyKeys = false; }
        }

        [Test]
        public void HardAI_PlaysWholeGamesWithEconomyBuildings()
        {
            var values = ValueTable.Default(T.Data);
            var rules = GameRules.Simulation();
            rules.UseHeroes = true; rules.UseItems = true; rules.UseFactionBuildings = true; rules.UseEvents = true; rules.UseExtraBuildings = true;
            rules.RoundLimit = 60;
            var judge = new ValueNet(new PositionFeatures(T.Data).Count, 8, 3);
            foreach (var (a, b) in new[] { ("Humans", "Elves"), ("Mages", "Orcs"), ("Undead", "Humans") })
            {
                var search = new SearchAI(T.Data, NeuralBrain.Zero(T.Data), values, judge, null) { Rollouts = 1, Variations = 1 };
                var g = new Game(T.Data.Faction(a), T.Data.Faction(b), search, new ValueAI(values), rules, new SeededRng(21)).Run();
                Assert.That(g.IsOver, $"{a} v {b}");
            }
        }
    }
}
