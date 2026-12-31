using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using Hommage.Core.Sim;
using NUnit.Framework;
using static Hommage.Core.Tests.T;

namespace Hommage.Core.Tests
{
    /// <summary>Variety mechanics from the user's round 5-6 answers (23 Dec 2026): keywords, battlefields, machines.</summary>
    public class VarietyFightTests
    {
        static Fight WithBonus(UnitDef[] a, UnitDef[] b, FightBonus bonusA, FightBonus bonusB = null, int first = 0) =>
            new Fight(a, b, first, bonuses: new[] { bonusA, bonusB });

        [Test]
        public void Taunt_RangedAndFlyingMustTargetIt_MeleeDoesNot()
        {
            foreach (var kw in new[] { "Ranged", "Flying" })
            {
                var f = F(new[] { U("Shooter", 1, 5, kw) }, new[] { U("Weak", 1, 1), U("Golem", 1, 9, "Taunt") });
                LayOut(f, 0); LayOut(f, 1);
                Assert.That(f.ChooseTarget(f.A.Queue[0]).Def.Name, Is.EqualTo("Golem"), kw);
            }
            var m = F(new[] { U("Foot", 1, 5) }, new[] { U("Weak", 1, 1), U("Golem", 1, 9, "Taunt") });
            LayOut(m, 0); LayOut(m, 1);
            Assert.That(m.ChooseTarget(m.A.Queue[0]).Def.Name, Is.EqualTo("Weak"));
        }

        [Test]
        public void Skyhunter_AddsAttackAgainstFlying()
        {
            var f = F(new[] { U("Ballista", 2, 5, "Skyhunter 2") }, new[] { U("Bird", 1, 4, "Flying") });
            f.Run();
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.AWins), "2 + 2 kills the 4-health flyer in one hit");
            var g = F(new[] { U("Ballista", 2, 5, "Skyhunter 2") }, new[] { U("Wall", 0, 4) });
            LayOut(g, 1);
            g.Step();
            Assert.That(T.Find(g, "Wall").Health, Is.EqualTo(2), "no bonus against a non-flyer");
        }

        [Test]
        public void Breaker_StripsOneArmorPerHit()
        {
            var target = U("Knight", 0, 20, "Armor 2");
            Assert.That(CombatMath.Damage(U("B", 2, 1), target, 2, armorLoss: 0), Is.EqualTo(0));
            Assert.That(CombatMath.Damage(U("B", 2, 1), target, 2, armorLoss: 1), Is.EqualTo(1));
            Assert.That(CombatMath.Damage(U("B", 2, 1), target, 2, armorLoss: 5), Is.EqualTo(2), "armor can't go below 0");
            var f = F(new[] { U("Breaker", 2, 50, "Breaker") }, new[] { target });
            for (int i = 0; i < 6; i++) f.Step();
            var k = T.Find(f, "Knight");
            Assert.That(k.ArmorLoss, Is.EqualTo(2), "two hits strip both points of armor, then it stops");
            Assert.That(k.Health, Is.EqualTo(20 - 0 - 1 - 2));
        }

        [Test]
        public void Breaker_StripsHeavyArmorToo_OnceTheArmorIsGone()
        {
            // user, 29 Dec: the Siege Breaker's Breaker removes Heavy Armor too
            var target = U("Swordsman", 0, 20, "Armor 1", "Heavy Armor 1");
            var b = U("B", 2, 1);
            Assert.That(CombatMath.Damage(b, target, 3, armorLoss: 0), Is.EqualTo(1));
            Assert.That(CombatMath.Damage(b, target, 3, armorLoss: 1), Is.EqualTo(2), "Armor goes first");
            Assert.That(CombatMath.Damage(b, target, 3, armorLoss: 2), Is.EqualTo(3), "then Heavy Armor");
            Assert.That(CombatMath.Damage(b, target, 3, armorLoss: -1), Is.EqualTo(0), "Toughen (a negative loss) still adds Armor");
            var f = F(new[] { U("Breaker", 2, 50, "Breaker") }, new[] { target });
            for (int i = 0; i < 8; i++) f.Step();
            var s = T.Find(f, "Swordsman");
            Assert.That(s.ArmorLoss, Is.EqualTo(2), "both points go, then it stops");
            Assert.That(s.Health, Is.EqualTo(20 - 0 - 1 - 2 - 2));
            Assert.That(Mercenaries.Named("Siege Breaker").Breaker, Is.True);
        }

        [Test]
        public void Harass_SecondAttackHitsADifferentEnemy()
        {
            var f = F(new[] { U("Wyvern", 1, 9, "Attacks 2", "Harass") }, new[] { U("E1", 0, 5), U("E2", 0, 5) });
            LayOut(f, 1);
            f.Step();   // A plays the Wyvern: two attacks
            Assert.That(T.Find(f, "E1").Health, Is.EqualTo(4));
            Assert.That(T.Find(f, "E2").Health, Is.EqualTo(4));
            var lone = F(new[] { U("Wyvern", 1, 9, "Attacks 2", "Harass") }, new[] { U("E1", 0, 5) });
            LayOut(lone, 1);
            lone.Step();
            Assert.That(T.Find(lone, "E1").Health, Is.EqualTo(3), "only one enemy: both attacks hit it");
        }

        [Test]
        public void Battlefields_ChangeHealthAndAttack()
        {
            // Old Forest: Ranged +1 health. River Ford: the first card +2 health.
            var f = WithBonus(new[] { U("Bow", 1, 2, "Ranged"), U("Foot", 1, 2) }, new[] { U("X", 1, 1) }, new FightBonus { OldForest = true, RiverFord = true });
            Assert.That(f.A.Deck[0].MaxHealth, Is.EqualTo(2 + 1 + 2));
            Assert.That(f.A.Deck[1].MaxHealth, Is.EqualTo(2));
            // Marsh: Mounted -1 attack. Open Plains: Mounted and Flying +1 on the first attack.
            var marsh = WithBonus(new[] { U("Rider", 2, 9, "Mounted") }, new[] { U("T", 0, 9) }, new FightBonus { Marsh = true });
            LayOut(marsh, 1);
            marsh.Step();
            Assert.That(T.Find(marsh, "T").Health, Is.EqualTo(8));
            var plains = WithBonus(new[] { U("Bird", 2, 9, "Flying") }, new[] { U("T", 0, 9) }, new FightBonus { OpenPlains = true });
            LayOut(plains, 1);
            plains.Step();
            Assert.That(T.Find(plains, "T").Health, Is.EqualTo(6));
        }

        [Test]
        public void Ballista_FinishesTheFirstEnemyLeftOnOneHealth_OncePerFight()
        {
            var f = WithBonus(new[] { U("Hitter", 2, 9) }, new[] { U("T", 0, 3), U("T2", 0, 3) }, new FightBonus { Ballistas = 1 });
            LayOut(f, 1);
            f.Step();
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Machine && e.Actor.Def.Name == "Ballista"));
            Assert.That(f.B.Queue.Select(u => u.Def.Name), Is.EqualTo(new[] { "T2" }), "T was left on 1 and shot");
            Assert.That(f.Deaths[1], Is.EqualTo(1));
        }

        [Test]
        public void FirstAidTent_HealsTheFirstInjuredUnitOnce()
        {
            var f = WithBonus(new[] { U("Hitter", 1, 9) }, new[] { U("T", 0, 5) }, null, new FightBonus { Tents = 1 });
            LayOut(f, 1);
            f.Step();
            Assert.That(T.Find(f, "T").Health, Is.EqualTo(5), "hit for 1, healed 1");
            f.Step(); f.Step();
            Assert.That(T.Find(f, "T").Health, Is.EqualTo(4), "the tent works once per fight");
        }

        // ---- user, 30 Dec: machines can be bought again; the Catapult is a Fast, One Use card ----

        [Test]
        public void Ballistas_EachShootOneEnemyAFight()
        {
            foreach (int n in new[] { 1, 2 })
            {
                var f = WithBonus(new[] { U("Hitter", 2, 9, "Attacks 2") }, new[] { U("T", 0, 3), U("T2", 0, 3), U("T3", 0, 3) }, new FightBonus { Ballistas = n });
                LayOut(f, 1);
                f.Step();   // two hits, each leaves its target on 1
                Assert.That(f.Deaths[1], Is.EqualTo(n), $"{n} Ballista(s)");
            }
        }

        [Test]
        public void FirstAidTents_EachHealOneUnitAFight()
        {
            var f = WithBonus(new[] { U("Hitter", 1, 9) }, new[] { U("T", 0, 5) }, null, new FightBonus { Tents = 2 });
            LayOut(f, 1);
            f.Step(); f.Step(); f.Step();
            Assert.That(T.Find(f, "T").Health, Is.EqualTo(5), "two hits, both healed");
            f.Step(); f.Step();
            Assert.That(T.Find(f, "T").Health, Is.EqualTo(4), "no tent left");
        }

        [Test]
        public void Catapults_FromTheWorkshop_AreCardsInTheDeck()
        {
            var f = WithBonus(new[] { U("Foot", 1, 9) }, new[] { U("T", 0, 5) }, new FightBonus { Catapults = 2 });
            Assert.That(f.A.Deck.Count(u => u.Def.OneUse && u.Def.Fast && u.Def.Sweep), Is.EqualTo(2));
            Assert.That(f.A.Deck.Count, Is.EqualTo(3));
        }

        [Test]
        public void Catapult_FiresAtTheFront_LeavesTheFight_AndTheNextCardPlaysInTheSameTurn()
        {
            var f = F(new[] { Fight.CatapultDef, U("Foot", 1, 9) }, new[] { U("T", 0, 5) });
            LayOut(f, 1);
            f.Step();
            Assert.That(T.Find(f, "T").Health, Is.EqualTo(3), "Catapult 1, then Foot 1, in one turn");
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Foot" }), "the Catapult left the fight");
            Assert.That(f.A.Deck, Is.Empty);
            Assert.That(f.ActiveSide, Is.EqualTo(1), "one turn used");
            var kinds = f.Events.Where(e => e.Actor != null && e.Actor.Def == Fight.CatapultDef).Select(e => e.Type).ToArray();
            Assert.That(kinds, Is.EqualTo(new[] { FightEventType.Played, FightEventType.Machine, FightEventType.Spent }));
        }

        [Test]
        public void Catapult_SweepsAPair()
        {
            var pair = U("Pair", 0, 5);
            var f = new Fight(new[] { Fight.CatapultDef, U("Foot", 0, 9) }, new[] { pair, pair }, 1, stackSize: d => d == pair ? 2 : 1);
            f.Step();   // B plays a pair (nothing to hit: it waits)
            f.Step();   // A's Catapult hits the pair's top for 1, +1 Sweep
            Assert.That(f.Events.First(e => e.Type == FightEventType.Machine).Amount, Is.EqualTo(2));
        }

        [Test]
        public void Catapult_WithNothingToHit_GoesToTheBottomOfTheDeck()
        {
            var f = F(new[] { Fight.CatapultDef, U("Foot", 1, 9) }, new[] { U("T", 0, 5) });
            f.Step();   // B's table is empty: the Catapult goes under, Foot plays (and waits)
            Assert.That(f.A.Deck.Select(u => u.Def.Name), Is.EqualTo(new[] { "Catapult" }));
            Assert.That(QueueNames(f, 0), Is.EqualTo(new[] { "Foot" }));
            f.Step();   // B plays T; the waiting Foot strikes it (5 -> 4)
            f.Step();   // A: the Catapult fires (4 -> 3), then Foot attacks from the back (3 -> 2)
            Assert.That(f.A.Deck, Is.Empty);
            Assert.That(T.Find(f, "T").Health, Is.EqualTo(2));
        }

        [Test]
        public void Catapult_CannotFightOnItsOwn()
        {
            var f = F(new[] { U("Foot", 1, 1), Fight.CatapultDef }, new[] { U("Killer", 5, 9) }, 1);
            LayOut(f, 1);
            f.Run();   // Killer waits, kills Foot as it is played; A has only the Catapult left
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.BWins));
            Assert.That(f.A.IsOut);
        }

        [Test]
        public void PotionsAndTree_AddHealthAndGiantSlayer()
        {
            var t5 = UT("Dragon", 5, false, 0, 9);
            var f = WithBonus(new[] { UT("Grunt", 1, false, 1, 2), UT("Troll", 4, false, 1, 4) }, new[] { t5 },
                new FightBonus { PotionHealth = 1, LowTierHealthUpTo = 2, MinGiantSlayer = 1 });
            Assert.That(f.A.Deck[0].MaxHealth, Is.EqualTo(2 + 1 + 1), "Bigness and Tree of Life (T1)");
            Assert.That(f.A.Deck[1].MaxHealth, Is.EqualTo(4 + 1), "Bigness only (T4 is above the tree's level)");
            LayOut(f, 1);
            f.Step();
            Assert.That(T.Find(f, "Dragon").Health, Is.EqualTo(9 - 2), "Bravery: Giant Slayer 1 against the T5");
            Assert.That(Extras.TreeLevel(5, 5), Is.EqualTo(1));
            Assert.That(Extras.TreeLevel(5, 8), Is.EqualTo(2));
            Assert.That(Extras.TreeLevel(5, 11), Is.EqualTo(3));
            Assert.That(Extras.TreeLevel(5, 14), Is.EqualTo(4), "user, 27 Dec: a 4th level, the Longbowman line (T4)");
            Assert.That(Extras.TreeLevel(5, 30), Is.EqualTo(4));
            Assert.That(Extras.TreeLevel(0, 9), Is.EqualTo(0));
        }
    }

    public class VarietyEconomyTests
    {
        static GameRules Rules(int gold = 100)
        {
            var r = new GameRules { StartingGold = gold, UseItems = true, UseModifiers = true, UseEvents = true, UseBattlefields = true,
                UseExtraBuildings = true, UseFactionBuildings = true, KeepFights = false };
            return r;
        }

        static Game NewGame(string a, string b, GameRules rules, ulong seed = 7) =>
            new Game(T.Data.Faction(a), T.Data.Faction(b), new PassController(), new PassController(), rules, new SeededRng(seed));

        /// <summary>Plays rounds up to the start of <paramref name="round"/> (its buy phase open).</summary>
        static void ToBuyPhase(Game g, int round)
        {
            while (g.Round < round - 1) g.PlayRound();
            g.BeginRound();
        }

        static void FinishRound(Game g)
        {
            g.BeginFight().Run();
            g.EndRound();
        }

        [Test]
        public void Calendar_CampsMerchantAndItems()
        {
            var r = Rules();
            var events = Enumerable.Range(1, 20).Select(n => Calendar.EventAt(n, r)).ToList();
            Assert.That(events[2 - 1], Is.EqualTo(RoundEvent.Camp));
            Assert.That(events[4 - 1], Is.EqualTo(RoundEvent.Item));
            Assert.That(events[6 - 1], Is.EqualTo(RoundEvent.Merchant));
            Assert.That(events[10 - 1], Is.EqualTo(RoundEvent.Camp));
            Assert.That(events[14 - 1], Is.EqualTo(RoundEvent.Merchant));
            Assert.That(events[18 - 1], Is.EqualTo(RoundEvent.Camp));
            Assert.That(events[20 - 1], Is.EqualTo(RoundEvent.Item));
            Assert.That(events.Count(e => e == RoundEvent.None), Is.EqualTo(10), "odd rounds");
            r.UseEvents = false;
            Assert.That(Calendar.EventAt(2, r), Is.EqualTo(RoundEvent.None));
        }

        [Test]
        public void Camp_OffersTwoOfTheTierAndAllowsOneHire()
        {
            var g = NewGame("Humans", "Orcs", Rules());
            ToBuyPhase(g, 2);
            var p = g.Players[0];
            Assert.That(p.CampOffer.Length, Is.EqualTo(2));
            Assert.That(p.CampOffer.All(m => m.IsMercenary && m.Tier == 1));
            var turn = g.BuyTurn(0);
            int gold = p.Gold;
            var merc = p.CampOffer[0];
            var other = p.CampOffer[1];
            Assert.That(turn.TryApply(TurnAction.Hire(merc)));
            Assert.That(p.Army, Does.Contain(merc));
            Assert.That(p.Gold, Is.EqualTo(gold - merc.Cost));
            Assert.That(turn.CanApply(TurnAction.Hire(other)), Is.False, "at most one hire per camp");
            Assert.That(turn.TryApply(TurnAction.BuildFaction(1)));
            Assert.That(Game.StackSizeFor(p, merc), Is.EqualTo(1), "Pairing I doesn't pair a T1.5 mercenary");
            FinishRound(g);
            Assert.That(g.Players[1].CampOffer, Is.Null, "the camp leaves after the buy phase");
        }

        [Test]
        public void CrystalCavern_FreezesASkippedCamp_OneGoldCheaperEachRound()
        {
            // user, 28 Dec: skip a camp or the merchant with the Cavern built and its offer waits there, 1 gold cheaper per round
            var g = NewGame("Mages", "Orcs", Rules());
            ToBuyPhase(g, 2);
            var p = g.Players[0];
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.CrystalCavern)));
            var offer = p.CampOffer;
            Assert.That(offer, Is.Not.Null);
            FinishRound(g);   // the camp leaves; skipped, it is frozen in the Cavern
            Assert.That(p.CampOffer, Is.Null);
            Assert.That(p.FrozenCamp, Is.EqualTo(offer));
            Assert.That(g.Players[1].FrozenCamp, Is.Null, "no Cavern, nothing frozen");
            var m = offer.OrderByDescending(x => x.Cost).First();
            g.BeginRound();   // round 3
            Assert.That(p.CostOf(TurnAction.Hire(m)), Is.EqualTo(System.Math.Max(1, m.Cost - 1)));
            Assert.That(p.LegalActions().Count(a => a.Kind == TurnActionKind.Hire), Is.EqualTo(2));
            FinishRound(g);
            g.BeginRound();   // round 4
            Assert.That(p.CostOf(TurnAction.Hire(m)), Is.EqualTo(System.Math.Max(1, m.Cost - 2)));
            int gold = p.Gold;
            var turn = g.BuyTurn(0);
            Assert.That(turn.TryApply(TurnAction.Hire(m)));
            Assert.That(p.Gold, Is.EqualTo(gold - System.Math.Max(1, m.Cost - 2)));
            Assert.That(p.Army, Does.Contain(m));
            Assert.That(p.FrozenCamp, Is.Null, "one hire from a frozen camp");
            Assert.That(turn.CanApply(TurnAction.Hire(offer.First(x => x != m))), Is.False);
        }

        [Test]
        public void CrystalCavern_FreezesASkippedMerchant()
        {
            var g = NewGame("Mages", "Orcs", Rules());
            ToBuyPhase(g, 2);
            var p = g.Players[0];
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.CrystalCavern)));
            FinishRound(g);
            ToBuyPhase(g, 6);
            var offer = p.MerchantOffer;
            Assert.That(offer, Is.Not.Null);
            FinishRound(g);
            Assert.That(p.FrozenMerchant, Is.EqualTo(offer));
            Assert.That(p.FrozenMerchantRound, Is.EqualTo(6));
            g.BeginRound();   // round 7
            var o = offer.First(x => !p.Items.Contains(x.Item));
            Assert.That(p.CostOf(TurnAction.BuyItem(o.Item)), Is.EqualTo(System.Math.Max(1, o.Price - 1)));
            var turn = g.BuyTurn(0);
            Assert.That(turn.TryApply(TurnAction.BuyItem(o.Item)));
            Assert.That(p.Items, Does.Contain(o.Item));
            Assert.That(p.FrozenMerchant, Is.Null, "one item from a frozen merchant");
            Assert.That(p.FrozenCamp, Is.Not.Null, "the round-2 camp still waits");
        }

        [Test]
        public void Round2_EveryoneCanAffordAMercenary_EvenAfterSpendingEverything()
        {
            foreach (var faction in T.Data.Factions)
                for (ulong seed = 1; seed <= 12; seed++)
                {
                    var rules = Rules(10);
                    rules.Income = IncomeMode.RandomShared;
                    var g = new Game(faction, T.Data.Faction("Orcs"), new RandomController(), new PassController(), rules, new SeededRng(seed));
                    g.BeginRound();
                    var p = g.Players[0];
                    p.Gold = 0;   // spent everything in round 1
                    FinishRound(g);
                    g.BeginRound();
                    Assert.That(p.CampOffer, Is.Not.Null);
                    Assert.That(p.CampOffer.All(m => m.Cost <= p.Gold), $"{faction.Name} seed {seed}: {p.Gold} gold, offer {string.Join(", ", p.CampOffer.Select(m => m.Name + " " + m.Cost))}");
                }
            Assert.That(Rules().IncomeRange(2).min, Is.GreaterThanOrEqualTo(Mercenaries.ForTier(1).Max(m => m.Cost)));
            var off = Rules(); off.UseEvents = false;
            Assert.That(off.IncomeRange(2), Is.EqualTo(new GameRules().IncomeRange(2)), "without the camp, round 2 income is unchanged");
        }

        [Test]
        public void Merchant_OffersThreeUsableItems_OneShortSupplyOneOnSale()
        {
            var g = NewGame("Elves", "Undead", Rules());
            ToBuyPhase(g, 6);
            foreach (var p in g.Players)
            {
                var offer = p.MerchantOffer;
                Assert.That(offer.Length, Is.EqualTo(3));
                Assert.That(offer.All(o => o.Item.Tier <= 2), "round 6: up to the next item round's tier (2)");
                Assert.That(offer.All(o => o.Item.ExcludedFaction != p.Faction.Name && !p.Items.Contains(o.Item)));
                Assert.That(offer.Count(o => o.Adjustment == 1), Is.EqualTo(1));
                Assert.That(offer.Count(o => o.Adjustment == -1), Is.EqualTo(1));
                foreach (var o in offer) Assert.That(o.Price, Is.EqualTo(Merchant.BasePrice(g.Rules, o.Item.Tier) + o.Adjustment));
            }
            var me = g.Players[0];
            var buy = me.MerchantOffer[0];
            int gold = me.Gold;
            var turn = g.BuyTurn(0);
            Assert.That(turn.TryApply(TurnAction.BuyItem(buy.Item)));
            Assert.That(me.Items, Does.Contain(buy.Item));
            Assert.That(me.Gold, Is.EqualTo(gold - buy.Price + buy.Item.GoldNow));
            Assert.That(me.MerchantOffer, Is.Null, "buy at most one");
        }

        [Test]
        public void Battlefields_LastThreeRounds_NoRepeats_DailyModifiersEconomyOnly()
        {
            var g = NewGame("Humans", "Elves", Rules(), seed: 11);
            var names = new string[20];
            for (int r = 1; r <= 17; r++)
            {
                g.PlayRound();
                names[r] = g.History.Last().Battlefield;
            }
            Assert.That(names[1], Is.Null);
            Assert.That(names[2], Is.Null);
            foreach (int start in Battlefields.StartRounds)
            {
                Assert.That(names[start], Is.Not.Null);
                Assert.That(names[start + 1], Is.EqualTo(names[start]));
                Assert.That(names[start + 2], Is.EqualTo(names[start]));
            }
            Assert.That(names[6], Is.Null);
            Assert.That(Battlefields.StartRounds.Select(s => names[s]).Distinct().Count(), Is.EqualTo(4));
            var fightModifiers = new[] { "Drill", "Fresh Recruits", "War Drums", "Narrow Pass" };
            Assert.That(g.History.Where(h => h.Modifier != null).All(h => !fightModifiers.Any(f => h.Modifier.StartsWith(f))));
            Assert.That(g.History.Where(h => Battlefields.StartRounds.Contains(h.Round)).All(h => h.Modifier == null), "a new battlefield replaces the daily modifier");
        }

        [Test]
        public void RecruitingHall_TwoRandomTicks_OneAlwaysOnABuiltTier()
        {
            // user, 29 Dec: a random tier; if built, a random other tier (wasted if unbuilt); if not, a random built tier
            var tiers = new[] { 1, 2, 3, 4, 5 };
            var built = new HashSet<int> { 1, 2 };
            var rng = new SeededRng(7);
            int two = 0, one = 0;
            for (int i = 0; i < 2000; i++)
            {
                var picks = PlayerState.HallPicks(tiers, built.Contains, rng);
                Assert.That(picks.Count, Is.InRange(1, 2), "one tick always lands");
                Assert.That(picks.All(built.Contains), "ticks on unbuilt tiers are wasted");
                Assert.That(picks.Distinct().Count(), Is.EqualTo(picks.Count), "two different tiers");
                if (picks.Count == 2) two++; else one++;
            }
            // two land when the first pick is built (2/5) and the other one too (1/4): 1 in 10
            Assert.That(two, Is.InRange(120, 280));
            Assert.That(PlayerState.HallPicks(tiers, t => true, rng).Count, Is.EqualTo(2), "everything built: both land");
            Assert.That(PlayerState.HallPicks(tiers, t => false, rng).Count, Is.EqualTo(0));
        }

        [Test]
        public void RecruitingHall_MoreUnitsThanWithout()
        {
            int Units(bool hall)
            {
                var rules = Rules();
                rules.UseEvents = false; rules.UseBattlefields = false; rules.UseModifiers = false; rules.UseItems = false;
                var g = NewGame("Humans", "Orcs", rules);
                g.BeginRound();
                var p = g.Players[0];
                p.Gold = 100;
                var t = g.BuyTurn(0);
                Assert.That(t.TryApply(TurnAction.Build(2)));
                if (hall) Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.RecruitingHall)));
                FinishRound(g);
                for (int r = 0; r < 12; r++) { g.BeginRound(); FinishRound(g); }
                return p.Pool(1) + p.Pool(2);
            }
            Assert.That(Units(true), Is.GreaterThan(Units(false) + 1), "a tick lands every round");
        }

        [Test]
        public void RecruitingHall_OldRule_TicksTheNextBuiltTierEachRound()
        {
            var rules = Rules();
            rules.HallRandom = false;   // the 28 Dec rule
            rules.UseEvents = false; rules.UseBattlefields = false; rules.UseModifiers = false; rules.UseItems = false;
            var g = NewGame("Humans", "Orcs", rules);
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.TryApply(TurnAction.Build(2)));
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.RecruitingHall)));
            int t1 = p.Pool(1), t2 = p.Pool(2);
            FinishRound(g);
            // 28 Dec (user): the hall ticks timers, it does not add units. T1: cycle 2 from round 1 (due in rounds 3, 5 ...).
            g.BeginRound();   // round 2: the hall ticks T1: due in round 2 instead of 3, so +1 now
            Assert.That(p.Pool(1), Is.EqualTo(t1 + 1));
            Assert.That(p.Pool(2), Is.EqualTo(t2));
            FinishRound(g);
            g.BeginRound();   // round 3: the hall ticks T2 (cycle 3, due in round 4): +1 now; T1's growth came early, so nothing
            Assert.That(p.Pool(2), Is.EqualTo(t2 + 1));
            Assert.That(p.Pool(1), Is.EqualTo(t1 + 1));
            FinishRound(g);
            g.BeginRound();   // round 4: T1 grows on its own; T3-T5 unbuilt, so the hall ticks T1 (next due in round 5, not 6)
            Assert.That(p.Pool(1), Is.EqualTo(t1 + 2));
            FinishRound(g);
            g.BeginRound();   // round 5: T1's ticked growth
            Assert.That(p.Pool(1), Is.EqualTo(t1 + 3), "two units from the hall's ticks in four rounds, not four");
        }

        [Test]
        public void Graveyard_CollectsCorpses_AndBuysPermanentUpgrades()
        {
            var rules = Rules();
            rules.UseEvents = false; rules.UseBattlefields = false; rules.UseModifiers = false; rules.UseItems = false; rules.KeepFights = true;
            var g = new Game(T.Data.Faction("Undead"), T.Data.Faction("Humans"),
                new ScriptedController(t => { t.TryApply(TurnAction.BuildExtra(Extras.Graveyard)); foreach (var a in t.LegalActions().Where(a => a.Kind == TurnActionKind.Buy)) t.TryApply(a); }),
                new ScriptedController(t => { foreach (var a in t.LegalActions().Where(a => a.Kind == TurnActionKind.Buy)) t.TryApply(a); }),
                rules, new SeededRng(3));
            g.PlayRound();
            var p = g.Players[0];
            Assert.That(p.HasExtra(Extras.Graveyard));
            Assert.That(p.CorpseCap, Is.EqualTo(30), "the Graveyard holds 30 (28 Dec)");
            var fight = g.History.Last().Fight;
            Assert.That(p.Corpses, Is.EqualTo(System.Math.Min(30, fight.Deaths[1])), "only the enemy's deaths give corpses (25 Dec)");
            p.Corpses = 30;
            g.BeginRound();
            var turn = g.BuyTurn(0);
            var bones = GraveyardUpgrades.Named("Thick Bones");
            var skeleton = T.Data.Unit("Skeleton");
            int hp = p.FightDef(skeleton).Health;
            Assert.That(turn.CanApply(TurnAction.GraveUpgrade(bones)), Is.False, "35 corpses (29 Dec): more than the Graveyard holds alone");
            p.Gold += 50;
            Assert.That(turn.TryApply(TurnAction.BuildExtra(Extras.BoneMasonry)));
            Assert.That(p.CorpseCap, Is.EqualTo(60), "Bone Masonry holds 30 more");
            p.Corpses = 35;
            Assert.That(turn.TryApply(TurnAction.GraveUpgrade(bones)));
            Assert.That(p.Corpses, Is.EqualTo(0));
            Assert.That(p.Items, Does.Contain(bones));
            Assert.That(p.FightDef(skeleton).Health, Is.EqualTo(hp + 1));
            Assert.That(p.FightDef(T.Data.Unit("Skeleton Warrior")).Health, Is.EqualTo(T.Data.Unit("Skeleton Warrior").Health + 1));
            Assert.That(p.FightDef(T.Data.Unit("Zombie")).Health, Is.EqualTo(T.Data.Unit("Zombie").Health), "only its own line");
            p.Corpses = 60;
            Assert.That(turn.CanApply(TurnAction.GraveUpgrade(bones)), Is.False, "one of each");
            Assert.That(turn.CanApply(TurnAction.CorpseBuy(skeleton)), Is.False, "the Graveyard no longer raises units");
            Assert.That(GraveyardUpgrades.Named("Dark Rites").UnitMods.All(m => m.Attack == 1), "the Lich line gets +1 attack, not Revive (user)");
            // user, 29 Dec: 35 / 45 / 45 / 45 / 50 / 60 corpses; Honed Scythes +1 health too
            Assert.That(GraveyardUpgrades.All.Select(u => u.Corpses), Is.EqualTo(new[] { 35, 45, 45, 45, 50, 60 }));
            Assert.That(GraveyardUpgrades.Named("Honed Scythes").UnitMods.All(m => m.Attack == 1 && m.Health == 1));
        }

        [Test]
        public void Potions_OncePerRound_ForThatFightOnly()
        {
            var rules = Rules();
            rules.UseEvents = false; rules.UseBattlefields = false; rules.UseModifiers = false; rules.UseItems = false;
            var g = NewGame("Orcs", "Humans", rules);
            g.BeginRound();
            var p = g.Players[0];
            var t = g.BuyTurn(0);
            Assert.That(t.CanApply(TurnAction.BuildExtra(Extras.Bigness)), Is.False, "needs the Potion Tent");
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.PotionTent)));
            Assert.That(t.TryApply(TurnAction.BuildExtra(Extras.Bigness)));
            Assert.That(t.CanApply(TurnAction.BuildExtra(Extras.Bigness)), Is.False, "once per round");
            Assert.That(Game.BonusFor(p).PotionHealth, Is.EqualTo(1));
            FinishRound(g);
            Assert.That(p.HasPotion(Extras.Bigness), Is.False, "used up in the fight");
            g.BeginRound();
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.BuildExtra(Extras.Bigness)), "can buy again next round");
            Assert.That(g.BuyTurn(1).CanApply(TurnAction.BuildExtra(Extras.PotionTent)), Is.False, "Orcs only");
            Assert.That(g.BuyTurn(1).CanApply(TurnAction.BuildExtra(Extras.Workshop)), "Humans have the Workshop");
        }

        [Test]
        public void MarketAndTreasury_OnlyWhenTested()
        {
            var rules = Rules();
            var g = NewGame("Humans", "Orcs", rules);
            g.BeginRound();
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.BuildExtra(Extras.Market)), Is.False);
            rules.UseEconomyBuildings = true;
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.Market)));
            Assert.That(g.BuyTurn(0).TryApply(TurnAction.BuildExtra(Extras.Treasury)));
            var p = g.Players[0];
            Assert.That(p.IncomeBonus, Is.EqualTo(rules.MarketIncome));
            int gold = p.Gold;
            FinishRound(g);
            Assert.That(p.Gold, Is.EqualTo(gold + System.Math.Min(rules.TreasuryMax, gold / rules.TreasuryPer)));
        }

        [Test]
        public void WholeGames_WithEverythingOn_RunToTheEnd()
        {
            var rules = Rules(10);
            rules.UseHeroes = true; rules.UseEconomyBuildings = true; rules.Income = IncomeMode.RandomShared;
            var factions = T.Data.Factions;
            for (int i = 0; i < 24; i++)
            {
                var g = new Game(factions[i % 4], factions[(i / 4) % 4], new RandomController(), new RandomController(), rules, new SeededRng((ulong)(500 + i)));
                g.Run();
                Assert.That(g.IsOver);
            }
        }

        [Test]
        public void Mercenaries_AreTunable()
        {
            var before = Mercenaries.Named("Hill Giant");
            try
            {
                Mercenaries.Set("Hill Giant.cost=21");
                Assert.That(Mercenaries.Named("Hill Giant").Cost, Is.EqualTo(21));
                Assert.That(Mercenaries.ForTier(1).Count(), Is.EqualTo(7));   // + Flail Swinger (25 Dec); + Hedge Witch, Fire Mephit (27 Dec)
                Assert.That(Mercenaries.ForTier(3).Count(), Is.EqualTo(8));   // + Witch Doctor, Basilisk, Inquisitor, Plague Bearer
                Assert.That(Mercenaries.ForTier(5).Count(), Is.EqualTo(7));   // + Chimera (was the Hydra), Fire Elemental, Medusa
                // user, 30 Dec evening (run 79): Steel Golem 16, Fire Elemental 11
                Assert.That((Mercenaries.Named("Steel Golem").Cost, Mercenaries.Named("Fire Elemental").Cost), Is.EqualTo((16, 11)));
            }
            finally { Mercenaries.Set("Hill Giant.cost=" + before.Cost); }
        }
    }

    public class VarietyAITests
    {
        static GameRules Rules()
        {
            var r = GameRules.Simulation();
            r.UseHeroes = true; r.UseItems = true; r.UseFactionBuildings = true; r.UseModifiers = true;
            r.UseEvents = true; r.UseBattlefields = true; r.UseExtraBuildings = true; r.UseEconomyBuildings = true;
            r.RoundLimit = 120;
            return r;
        }

        [Test]
        public void ValueAI_HiresShopsAndBuilds()
        {
            var values = ValueTable.Default(T.Data);
            var kinds = new HashSet<TurnActionKind>();
            var extras = new HashSet<string>();
            var f = T.Data.Factions;
            for (int i = 0; i < 16; i++)
            {
                var g = new Game(f[i % 4], f[(i + 1 + i / 4) % 4], new ValueAI(values), new ValueAI(values), Rules(), new SeededRng((ulong)(40 + i))).Run();
                Assert.That(g.IsOver);
                foreach (var a in g.History.SelectMany(h => h.Actions.SelectMany(x => x)))
                {
                    kinds.Add(a.Kind);
                    if (a.Kind == TurnActionKind.BuildExtra) extras.Add(a.Extra);
                }
            }
            Assert.That(kinds, Does.Contain(TurnActionKind.Hire));
            Assert.That(kinds, Does.Contain(TurnActionKind.BuyItem));
            Assert.That(kinds, Does.Contain(TurnActionKind.BuildExtra));
            Assert.That(extras.Count, Is.GreaterThanOrEqualTo(3), string.Join(", ", extras));
        }

        [Test]
        public void ValueAI_BuysAGraveyardUpgradeWithCorpses()
        {
            var values = ValueTable.Default(T.Data);
            var undead = T.Data.Faction("Undead");
            var rules = Rules();
            rules.StartingGold = 50;
            var g = new Game(undead, T.Data.Faction("Orcs"), new ValueAI(values), new ValueAI(values), rules, new SeededRng(5));
            g.BeginRound();
            var p = g.Players[0];
            g.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.Graveyard));
            g.BuyTurn(0).Apply(TurnAction.BuildExtra(Extras.BoneMasonry));   // 29 Dec: every upgrade costs over 30 corpses
            p.Corpses = 35;
            var plan = ValueAI.PlanTurn(p, g.Round, rules, values.For(undead));
            Assert.That(plan.Actions.Any(a => a.Kind == TurnActionKind.GraveUpgrade), "35 corpses buy Thick Bones: " + string.Join(", ", plan.Actions));
        }

        [Test]
        public void HardAIs_PlayWholeGamesWithTheNewMechanics()
        {
            var values = ValueTable.Default(T.Data);
            var feats = new PositionFeatures(T.Data);
            var judge = new ValueNet(feats.Count, 8, 2);
            var styles = new List<(string, ValueTable)> { ("default", ValueTable.Default(T.Data)) };
            var search = new SearchAI(T.Data, NeuralBrain.Zero(T.Data), values, judge, styles) { Rollouts = 2 };
            var g = new Game(T.Data.Faction("Humans"), T.Data.Faction("Undead"), search, new NeuralAI(NeuralBrain.Zero(T.Data), values), Rules(), new SeededRng(12)).Run();
            Assert.That(g.IsOver);
        }

        [Test]
        public void ValueTables_KeepVarietyKeysWhenSaved()
        {
            var table = ValueTable.Default(T.Data);
            var orcs = T.Data.Faction("Orcs");
            table.Factions["Orcs"].EnsureVarietyKeys(orcs);
            table.Factions["Orcs"].Units["Wyvern"] = Ramp.Flat(23);
            table.Factions["Orcs"].Buildings["X:" + Extras.Bigness] = Ramp.Flat(0.1);
            var back = ValueTable.FromJson(table.ToJson(T.Data));
            Assert.That(back.Factions["Orcs"].Units["Wyvern"].Start, Is.EqualTo(23));
            Assert.That(back.Factions["Orcs"].Buildings["X:" + Extras.Bigness].Start, Is.EqualTo(0.1).Within(1e-9));
            Assert.That(back.Factions["Orcs"].Buildings.ContainsKey("X:" + Extras.Workshop), Is.False, "Humans' Workshop isn't an Orc key");
        }
    }

    public class VarietySessionTests
    {
        [Test]
        public void Journal_ReplaysHiresExtrasAndItems()
        {
            var values = ValueTable.Default(T.Data);
            var s = new GameSession(T.Data, new ValueAI(values));
            s.StartGame("Humans", "Undead", 99, yourHero: "Arthur");
            Assert.That(s.Apply(TurnAction.BuildExtra(Extras.Workshop)), s.Message);
            s.EndTurn(); s.SkipFight(); s.NextRound();   // round 2: the mercenary camp
            var you = s.Player(GameSession.You);
            Assert.That(you.CampOffer, Is.Not.Null);
            var merc = you.CampOffer.OrderBy(m => m.Cost).First();
            Assert.That(s.Apply(TurnAction.Hire(merc)), s.Message);
            s.Apply(TurnAction.BuildExtra(Extras.Ballista));
            s.EndTurn(); s.SkipFight();
            string summary = you.Summary();

            var again = new GameSession(T.Data, new ValueAI(values));
            Assert.That(again.Replay(s.Journal.ToList(), new ValueAI(values)), Is.True);
            Assert.That(again.Player(GameSession.You).Summary(), Is.EqualTo(summary));
            Assert.That(again.Player(GameSession.You).Army, Does.Contain(merc));
        }

        // ---- the shop's Undo (user, 30 Dec) ----

        [Test]
        public void Undo_TakesBackTheLastAction()
        {
            var values = ValueTable.Default(T.Data);
            var s = new GameSession(T.Data, new ValueAI(values));
            s.StartGame("Humans", "Orcs", 77, yourHero: "Arthur");
            var you = s.Player(GameSession.You);
            string before = you.Summary();
            int gold = you.Gold, journal = s.Journal.Count;
            Assert.That(s.CanUndo, Is.False);
            Assert.That(s.Apply(TurnAction.BuildExtra(Extras.Workshop)), s.Message);
            Assert.That(s.UndoLabel, Is.EqualTo("build the Workshop"));
            Assert.That(s.Undo());
            Assert.That(you.Gold, Is.EqualTo(gold));
            Assert.That(you.HasExtra(Extras.Workshop), Is.False);
            Assert.That(you.Summary(), Is.EqualTo(before));
            Assert.That(s.TakenThisTurn, Is.Empty);
            Assert.That(s.Journal.Count, Is.EqualTo(journal), "a saved game resumes without it");
            Assert.That(s.CanUndo, Is.False);
            Assert.That(s.Apply(TurnAction.BuildExtra(Extras.Workshop)), s.Message);
            Assert.That(s.Apply(TurnAction.BuildExtra(Extras.Catapult)), s.Message);
            Assert.That(s.Undo() && s.Undo(), "two steps back");
            Assert.That(you.Gold, Is.EqualTo(gold));
            Assert.That(s.Apply(TurnAction.BuildExtra(Extras.Workshop)), s.Message);
            s.EndTurn();
            Assert.That(s.CanUndo, Is.False, "not once the turn has ended");
        }

        [Test]
        public void Undo_ThenReplay_GivesTheSameGame()
        {
            var values = ValueTable.Default(T.Data);
            foreach (var faction in new[] { "Humans", "Elves", "Orcs", "Undead", "Mages" })
            {
                var s = new GameSession(T.Data, new ValueAI(values));
                s.StartGame(faction, "Elves", 300 + (ulong)faction.Length);
                var rng = new SeededRng(5 + (ulong)faction.Length);
                int undone = 0;
                for (int round = 0; round < 9 && s.Phase == SessionPhase.Buying; round++)
                {
                    var you = s.Player(s.Me);
                    if (you.PendingOffer != null) s.ChooseItem(0);
                    for (int k = 0; k < 10; k++)
                    {
                        var legal = you.LegalActions().Where(a => you.CanApply(a, out _)).ToList();
                        if (legal.Count > 0) s.Apply(legal[rng.Next(legal.Count)]);
                        if (rng.Next(3) == 0 && s.Undo()) undone++;
                    }
                    if (rng.Next(2) == 0) { s.AutoBuy(); if (rng.Next(2) == 0 && s.Undo()) undone++; }
                    s.EndTurn();
                    if (s.Phase == SessionPhase.Fighting) s.SkipFight();
                    if (s.Phase == SessionPhase.FightOver) s.NextRound();
                }
                Assert.That(undone, Is.GreaterThan(5), faction);
                var again = new GameSession(T.Data, new ValueAI(values));
                Assert.That(again.Replay(s.Journal.ToList(), new ValueAI(values)), Is.True, faction);
                Assert.That(again.StateHash(), Is.EqualTo(s.StateHash()), faction);
                for (int seat = 0; seat < 2; seat++) AssertSameState(s.Player(seat), again.Player(seat), faction + " seat " + seat);
            }
        }

        /// <summary>Every field of two players' states equal (game data by reference, the rest by value), so Undo's
        /// snapshot misses nothing.</summary>
        static void AssertSameState(PlayerState a, PlayerState b, string label)
        {
            foreach (var f in typeof(PlayerState).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.Name == "fightDefs" || f.Name == "rules" || f.Name.Contains("Rival")) continue;   // Rival: the other player's object (1 Jan)   // a cache; each game's own rules object
                Assert.That(Same(f.GetValue(a), f.GetValue(b), 0), Is.True, $"{label}: {f.Name}");
            }
        }

        static readonly System.Type[] DataTypes = { typeof(UnitDef), typeof(FactionDef), typeof(HeroDef), typeof(ItemDef), typeof(BattlefieldDef), typeof(ExtraDef), typeof(RoundModifier) };

        static bool Same(object x, object y, int depth)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || depth > 8) return false;
            var t = x.GetType();
            if (t != y.GetType()) return false;
            if (t.IsPrimitive || t.IsEnum || x is string) return x.Equals(y);
            if (DataTypes.Contains(t)) return false;   // game data: the same objects in both games
            if (x is IDictionary dx)
            {
                var dy = (IDictionary)y;
                if (dx.Count != dy.Count) return false;
                foreach (DictionaryEntry e in dx) if (!dy.Contains(e.Key) || !Same(e.Value, dy[e.Key], depth + 1)) return false;
                return true;
            }
            if (x is IEnumerable ex)
            {
                var lx = ex.Cast<object>().ToList();
                var ly = ((IEnumerable)y).Cast<object>().ToList();
                if (lx.Count != ly.Count) return false;
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HashSet<>)) return lx.All(i => ly.Any(j => Same(i, j, depth + 1)));
                for (int i = 0; i < lx.Count; i++) if (!Same(lx[i], ly[i], depth + 1)) return false;
                return true;
            }
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (!Same(f.GetValue(x), f.GetValue(y), depth + 1)) return false;
            return true;
        }
    }

    public class VarietyReportTests
    {
        [Test]
        public void BatchStats_CountMercenariesExtrasAndBattlefields()
        {
            var config = new BatchConfig().UseAllPairings(T.Data);
            var stats = new BatchStats(T.Data, config);
            var values = ValueTable.Default(T.Data);
            var rules = GameRules.Simulation();
            rules.UseHeroes = true; rules.UseItems = true; rules.UseFactionBuildings = true; rules.UseModifiers = true;
            rules.UseEvents = true; rules.UseBattlefields = true; rules.UseExtraBuildings = true; rules.KeepFights = true;
            var f = T.Data.Factions;
            for (int i = 0; i < 8; i++)
                stats.Add(new Game(f[i % 4], f[(i + 1) % 4], new ValueAI(values), new ValueAI(values), rules, new SeededRng((ulong)(70 + i))).Run());
            var csvs = Report.Csvs(stats);
            Assert.That(csvs.Keys, Does.Contain("variety.csv"));
            Assert.That(stats.Variety.Any(v => v.Kind == "mercenary" && v.Offered > 0));
            Assert.That(stats.Variety.Any(v => v.Kind == "battlefield" && v.Fights > 0));
            Assert.That(stats.Units.All(u => !u.Def.IsMercenary), "faction units only in units.csv");
            if (stats.Mercenaries.Any(m => m.Fielded > 0)) Assert.That(csvs.Keys, Does.Contain("mercenaries.csv"));
        }
    }
}
