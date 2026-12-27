using System;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class ModifierTests
    {
        [Test]
        public void BankUnlocksByRound()
        {
            var bank = RoundModifier.Bank();
            Assert.That(bank.Count, Is.EqualTo(18));   // + Drill, Fresh Recruits, War Drums, Narrow Pass (21 Dec); + the two selling days (26 Dec); - War Drums (27 Dec)
            Assert.That(bank.Where(m => m.AvailableFrom <= 2).Count(), Is.EqualTo(6));
            Assert.That(bank.Max(m => m.AvailableFrom), Is.EqualTo(16));
        }

        [Test]
        public void GamesWithModifiersFinish_AndRecordTheModifier()
        {
            foreach (var fa in T.RulesData.Factions)
            {
                var rules = GameRules.Simulation();
                rules.UseModifiers = true;
                var g = new Game(fa, T.RulesData.Faction("Orcs"), new ValueAI(ValueTable.Default(T.RulesData)), new TrivialAI(), rules, new SeededRng(3)).Run();
                Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
                Assert.That(g.History.Skip(1).All(r => r.Modifier != null), Is.True);
                Assert.That(g.History[0].Modifier, Is.Null, "nothing is available in round 1");
                Assert.That(g.History.All(r => r.GoldAfterTurn.All(x => x >= 0)), Is.True);
            }
        }

        [Test]
        public void SellingDays_OneAtFullPrice_AnyAtHalfPrice_BackToTheBank()
        {
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new PassController(), new PassController(), new GameRules(), new SeededRng(1));
            g.BeginRound();
            var p = g.Players[0];
            var t1 = p.Faction.Lines[0].Base;
            var turn = g.BuyTurn(0);
            Assert.That(turn.TryApply(TurnAction.Buy(t1)) && turn.TryApply(TurnAction.Buy(t1)), Is.True);
            Assert.That(p.CanApply(TurnAction.Sell(t1), out _), Is.False, "no selling without a selling day");

            p.OpenSelling(SellEvent.OneAtFullPrice);
            int gold = p.Gold, bank = p.Pool(t1.Tier);
            Assert.That(turn.TryApply(TurnAction.Sell(t1)), Is.True);
            Assert.That(p.Gold, Is.EqualTo(gold + p.UnitPrice(t1)), "full price back");
            Assert.That(p.Pool(t1.Tier), Is.EqualTo(bank + 1), "back to its bank");
            Assert.That(p.Count(t1), Is.EqualTo(1));
            Assert.That(p.CanApply(TurnAction.Sell(t1), out _), Is.False, "only one at full price");

            Assert.That(turn.TryApply(TurnAction.Buy(t1)), Is.True);
            p.OpenSelling(SellEvent.AnyAtHalfPrice);
            gold = p.Gold;
            Assert.That(turn.TryApply(TurnAction.Sell(t1)) && turn.TryApply(TurnAction.Sell(t1)), Is.True, "any number at half price");
            Assert.That(p.Gold, Is.EqualTo(gold + 2 * Math.Max(1, p.UnitPrice(t1) / 2)));
            Assert.That(p.Count(t1), Is.EqualTo(0));
            Assert.That(p.CanApply(TurnAction.Sell(t1), out _), Is.False, "nothing left to sell");
            Assert.That(Hommage.Core.AI.Openings.Decode(p.Faction, Hommage.Core.AI.Openings.Encode(TurnAction.Sell(t1))).Kind, Is.EqualTo(TurnActionKind.Sell));
            g.BeginFight().Run();
            g.EndRound();
            Assert.That(p.Selling, Is.EqualTo(SellEvent.None), "the selling day ends with the round");
        }

        [Test]
        public void CalendarSlots_MatchWhatTheRoundsHold()
        {
            var rules = Hommage.Core.Play.GameSession.DefaultRules();
            var expected = "N C B I D M B I D C B I D M B I D C D I D D";   // rounds 1-22
            var slots = string.Join(" ", Enumerable.Range(1, 22).Select(r => Calendar.Slot(r, rules).ToString().Substring(0, 1)));
            Assert.That(slots, Is.EqualTo(expected));
            Assert.That(Calendar.ItemTier(12, rules), Is.EqualTo(3));
            // and the game agrees: every daily round has a daily modifier, every camp round a camp
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new PassController(), new PassController(), rules, new SeededRng(5)).Run();
            foreach (var r in g.History.Take(22))
            {
                var s = Calendar.Slot(r.Round, rules);
                if (s == CalendarSlot.Camp) Assert.That(r.Event, Is.EqualTo(RoundEvent.Camp));
                if (s == CalendarSlot.Merchant) Assert.That(r.Event, Is.EqualTo(RoundEvent.Merchant));
                if (s == CalendarSlot.Items) Assert.That(r.Event, Is.EqualTo(RoundEvent.Item));
                if (s == CalendarSlot.Daily) Assert.That(r.Modifier, Is.Not.Null, $"round {r.Round}");
                if (s == CalendarSlot.Battlefield) Assert.That(r.Battlefield, Is.Not.Null, $"round {r.Round}");
            }
        }

        [Test]
        public void TheAISellsOnSomeSellingDays()
        {
            int sold = 0, days = 0;
            for (ulong seed = 1; seed <= 12; seed++)
            {
                var rules = GameRules.Simulation();
                rules.UseModifiers = true;
                var table = ValueTable.Default(T.RulesData);
                var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new ValueAI(table), new ValueAI(table), rules, new SeededRng(seed)).Run();
                foreach (var r in g.History)
                {
                    if (r.Modifier == RoundModifier.SellOneName || r.Modifier == RoundModifier.SellAnyName) days++;
                    sold += r.Actions.Sum(a => a?.Count(x => x.Kind == TurnActionKind.Sell) ?? 0);
                }
            }
            Assert.That(days, Is.GreaterThan(0));
            Assert.That(sold, Is.GreaterThan(0), $"{days} selling days, nothing sold");
        }

        [Test]
        public void ShiftingAPoolTimerFiresTicksThatAreNowDue()
        {
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Orcs"), new PassController(), new PassController(), new GameRules(), new SeededRng(1));
            g.PlayRound(); g.PlayRound();               // round 2: T1 pool 2, next tick round 3
            var p = g.Players[0];
            p.ShiftPoolTimer(1, 1, 2);                  // tick moves to round 2 -> fires now
            Assert.That(p.Pool(1), Is.EqualTo(3));
            g.PlayRound();                              // round 3: no tick any more (next is round 4)
            Assert.That(p.Pool(1), Is.EqualTo(3));
            g.PlayRound();
            Assert.That(p.Pool(1), Is.EqualTo(4));
        }
    }
}