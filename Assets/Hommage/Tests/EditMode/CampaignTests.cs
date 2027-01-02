using System.Linq;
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
    /// <summary>The campaign (user, 2 Jan 2027): maps, their starts, set calendars, gold, rules and story.</summary>
    public class CampaignTests
    {
        static Game NewGame(CampaignMap m, ulong seed = 7, IPlayerController you = null) =>
            new Game(m.FactionFor(T.Data, 0), m.FactionFor(T.Data, 1), you ?? new TrivialAI(), m.Opponent(new TrivialAI()), m.GameRules(),
                new SeededRng(seed), Heroes.Named(m.YourHero), Heroes.Named(m.EnemyHero), m.AllySeats(T.Data, a => new TrivialAI()));

        [Test]
        public void TheCampaign_Has24Maps_InEightCampaigns_AndItsHeroesAndNamesExist()
        {
            Assert.That(Campaign.All.Count, Is.EqualTo(24));
            Assert.That(Campaign.Order.Select(c => Campaign.For(c).Count()), Is.All.EqualTo(3));
            foreach (var m in Campaign.All)
            {
                Assert.That(Heroes.Named(m.YourHero)?.Faction, Is.EqualTo(m.You), m.Id);
                Assert.That(Heroes.Named(m.EnemyHero)?.Faction, Is.EqualTo(m.Enemy), m.Id);
                foreach (var s in m.Rounds.Values)
                {
                    foreach (var side in s.Camp.Where(c => c != null)) Assert.That(side.All(n => Mercenaries.Named(n) != null), m.Id + " camp");
                    foreach (var side in s.Items.Where(c => c != null)) Assert.That(side.All(n => m.GameRules().Map.Item(n) != null), m.Id + " items");
                    if (s.Merchant != null) Assert.That(s.Merchant.All(n => Items.Named(n) != null), m.Id + " merchant");
                    if (s.Battlefield != null) Assert.That(Battlefields.Named(s.Battlefield), Is.Not.Null, m.Id + " battlefield");
                }
                foreach (var l in m.Story) Assert.That(l.Speaker, Is.Not.Empty, m.Id);
            }
        }

        [Test]
        public void EveryBuiltMap_PlaysToTheEnd()
        {
            foreach (var m in Campaign.All.Where(x => x.Built))
                for (ulong seed = 1; seed <= 3; seed++)
                {
                    var g = NewGame(m, seed);
                    for (int guard = 0; !g.IsOver && guard < 60; guard++) g.PlayRound();
                    Assert.That(g.Round, Is.GreaterThanOrEqualTo(System.Math.Min(m.PointsToWin, Campaign.SpellLosses)), m.Id);
                }
        }

        [Test]
        public void EveryBuiltMap_HasAStory_WithAnIntroAVictoryAndADefeat()
        {
            foreach (var m in Campaign.All.Where(x => x.Built))
                Assert.That(new[] { StoryWhen.Intro, StoryWhen.Victory, StoryWhen.Defeat }.All(w => m.Story.Any(l => l.When == w)), m.Id);
        }

        [Test]
        public void BorderRaid_StartsAsTheDocSays_AndItsRaidersHaveHorde()
        {
            var g = NewGame(Campaign.Named("humans-3"));
            var you = g.Players[0];
            var orcs = g.Players[1];
            Assert.That(new[] { 1, 2, 3, 4, 5 }.All(you.HasBuilding), Is.True);
            Assert.That(you.HasExtra(Extras.RecruitingHall) && you.HasExtra(Extras.MoneyLender), Is.True, "D2");
            Assert.That(you.Army.Select(u => u.Name), Is.EquivalentTo(new[] { "Wall", "Spearman", "Spearman", "Crossbowman" }));
            Assert.That(you.Gold, Is.EqualTo(10 + Heroes.Named("Marshal Edric").GoldDelta), "a free start");
            Assert.That(orcs.HasUpgradeBuilding(1) && orcs.HasBuilding(2), Is.True);
            Assert.That(orcs.Army.Count(u => u.Name == "Berserker"), Is.EqualTo(2));
            Assert.That(orcs.Army.First(u => u.Name == "Berserker").Horde, Is.True, "Raiders");
            Assert.That(T.Data.Unit("Berserker").Horde, Is.False, "the game's own Berserker is untouched");
            g.BeginRound();
            Assert.That((you.RoundIncome, orcs.RoundIncome), Is.EqualTo((13, 12)), "D2 from the start round 8 (user, 2 Jan): 1.5 x 8 + 1 and 2 x 8 + 1 - 5 (the Orcs 5 less since the evening)");
        }

        [Test]
        public void MapGold_CountsARoundThatClimbsFromTheStartRoundToTheLastRound_TheSameEveryTime()
        {
            // playtest (user, 2 Jan): a head start begins richer than a normal game but grows more slowly; the counted round climbs
            // in a straight line from the start round to the expected last round, 2 x points - 1
            var m = Campaign.Named("humans-2");
            Assert.That((m.StartRound, m.ExpectedLastRound), Is.EqualTo((5, 13)), "first to 7");
            var r = m.GameRules();
            var again = m.GameRules();
            Assert.That((r.Map.Counted(1), r.Map.Counted(13)), Is.EqualTo((5.0, 13.0)));
            for (int round = 1; round <= 14; round++)
            {
                var (min, max) = r.IncomeRangeAt(r.Map.Counted(round));
                int gold = r.Map.Income(r, round, 0);
                Assert.That(gold, Is.InRange(min, max), $"round {round}");
                Assert.That((r.Map.Income(r, round, 1), again.Map.Income(again, round, 0)), Is.EqualTo((gold - 2, gold)), "the sect 2 less (user, 2 Jan evening); every replay the same");
            }
            // the doc's example: a first to 8 map from round 5 counts 5, 10 and 15 in rounds 1, 8 and 15 (was 5, 12 and 19)
            var plunder = Campaign.Named("orcs-2").GameRules().Map;
            Assert.That((plunder.Counted(1), plunder.Counted(8), plunder.Counted(15)), Is.EqualTo((5.0, 10.0, 15.0)));
            // a map that starts at round 1 is a normal game's gold
            var training = Campaign.Named("humans-1").GameRules().Map;
            Assert.That(Enumerable.Range(1, 9).Select(training.Counted), Is.EqualTo(Enumerable.Range(1, 9).Select(x => (double)x)));
            // Humans 3's own gold at the counted round: 8 in round 1, 19 in round 19 (first to 10)
            var raid = Campaign.Named("humans-3").GameRules();
            Assert.That((raid.Map.Income(raid, 1, 0), raid.Map.Income(raid, 1, 1), raid.Map.Income(raid, 19, 0), raid.Map.Income(raid, 19, 1)), Is.EqualTo((13, 12, 29, 34)), "the Orcs 5 less (user, 2 Jan evening)");
            Assert.That(new GameRules().Map, Is.Null, "other games have no map");
        }

        [Test]
        public void TheSetCalendar_IsUsed_AndTheEnemyHiresItsMercenary()
        {
            var g = NewGame(Campaign.Named("humans-1"));
            g.PlayRound();
            g.BeginRound();
            Assert.That(g.Players[0].CampOffer.Select(u => u.Name), Is.EqualTo(new[] { "Shieldbearer", "Nomad Outriders" }));
            Assert.That(g.Players[1].CampOffer.Select(u => u.Name), Is.EqualTo(new[] { "Flail Swinger" }));
            g.RunController(0);
            g.RunController(1);
            Assert.That(g.Players[1].Army.Any(u => u.Name == "Flail Swinger"), Is.True);
            g.BeginFight().Run();
            g.EndRound();
            g.BeginRound();
            Assert.That(g.ActiveBattlefield?.Name, Is.EqualTo("River Ford"));
        }

        [Test]
        public void TrainingMatch_HasNoTier3Or5_AndArthurSkipsTier3()
        {
            var g = NewGame(Campaign.Named("humans-1"));
            g.BeginRound();
            var you = g.Players[0];
            you.Gold = 100;
            Assert.That(you.CanApply(TurnAction.Build(3), out _, false), Is.False);
            Assert.That(you.CanApply(TurnAction.Build(4), out _, false), Is.False, "Arthur: tier 2 first");
            Assert.That(you.CanApply(TurnAction.BuildExtra(Extras.Workshop), out _, false), Is.False);
            g.BuyTurn(0).Apply(TurnAction.Build(2));
            Assert.That(you.CanApply(TurnAction.Build(4), out var why, false), Is.True, why);
            Assert.That(you.CanApply(TurnAction.BuildExtra(Extras.RecruitingHall), out why, false), Is.True, why);
        }

        [Test]
        public void TheWall_TakesEveryAttack_WhileItStands()
        {
            var wall = Campaign.Named("humans-3").Special["Wall"];
            var archer = U("Archer", 0, 9, "Ranged");
            var f = new Fight(new[] { archer, wall }, new[] { U("Orc", 1, 20), U("Orc", 1, 20) }, 1);
            int checkedSteps = 0;
            for (int i = 0; i < 12 && !f.IsOver; i++)
            {
                // once the wall stands on the table, nothing else of yours is hit while it stands (the first card can take a
                // waiting attacker's hit as it comes in, before the Shield places the wall behind it)
                bool wallUp = f.A.Queue.Any(u => u.Def.Wall && u.IsAlive);
                var before = f.A.Queue.Where(u => !u.Def.Wall).ToDictionary(u => u, u => u.Health);
                f.Step();
                if (!wallUp || !f.A.Queue.Any(u => u.Def.Wall && u.IsAlive)) continue;
                checkedSteps++;
                Assert.That(before.All(kv => kv.Key.Health == kv.Value), Is.True, $"step {i}: the wall stands, so nobody else is hit");
            }
            Assert.That(checkedSteps, Is.GreaterThan(2));
        }

        [Test]
        public void TheWallsUpgrades_CostGold_AndComeInOrder()
        {
            var m = Campaign.Named("humans-3");
            var g = NewGame(m);
            g.BeginRound();
            var you = g.Players[0];
            you.Gold = 50;
            var turn = g.BuyTurn(0);
            Assert.That(turn.CanApply(TurnAction.Map("wall2")), Is.False, "in order");
            turn.Apply(TurnAction.Map("wall1"));
            Assert.That(you.Gold, Is.EqualTo(45));
            Assert.That(you.Army.Single(u => u.Wall).Health, Is.EqualTo(10));
            Assert.That(turn.CanApply(TurnAction.Map("wall1")), Is.False);
            Assert.That(g.Players[1].CanApply(TurnAction.Map("wall1"), out _, false), Is.False, "the Orcs can't build your wall");
            Assert.That(Openings.Decode(you.Faction, Openings.Encode(TurnAction.Map("wall2"))).Extra, Is.EqualTo("wall2"));
        }

        [Test]
        public void BloodPriests_LeechInsteadOfHealing_OnlyForTheEnemy()
        {
            var m = Campaign.Named("humans-2");
            var g = NewGame(m);
            var blood = g.Players[1].Faction.Units.Single(u => u.Name == "Blood Priest");
            Assert.That((blood.Leech, blood.Heal), Is.EqualTo((1, 0)));
            var (priest, arch, bloodArch) = (T.Data.Unit("Priest"), T.Data.Unit("Archpriest"), g.Players[1].Faction.Units.Single(u => u.Name == "Blood Archpriest"));
            Assert.That((blood.Attack, blood.Health, bloodArch.Attack, bloodArch.Health), Is.EqualTo((priest.Attack + 1, priest.Health + 1, arch.Attack + 1, arch.Health + 1)),
                "playtest (user, 2 Jan): +1 attack and +1 health");
            Assert.That(g.Players[1].Army.Any(u => u.Name == "Blood Priest"), Is.True);
            Assert.That(g.Players[0].Faction.Units.Any(u => u.Name == "Priest"), Is.True, "yours still heal");
            g.BeginRound();
            Assert.That(g.Players[0].CanApply(TurnAction.BuildExtra(Extras.Workshop), out _, true), Is.False, "no Workshop");
        }

        [Test]
        public void DragonHunt_KillingTheDragonWinsTheFight_AndItComesBackALevelStronger()
        {
            // playtest (user, 2 Jan): first to 6; the Dragon's death wins you the fight at once; each death gives it a level
            // (+2 attack, +3 health, +1 Burn); Smaug can't buy levels; otherwise a normal game (tier 4 too)
            var m = Campaign.Named("elves-1");
            Assert.That((m.PointsToWin, m.ExpectedLastRound), Is.EqualTo((6, 11)));
            var g = NewGame(m);
            var smaug = g.Players[1];
            Assert.That(smaug.Army.Count(u => u.Name == "Dragon"), Is.EqualTo(0), "Starting positions: no Dragon yet");
            g.PlayRound();
            Assert.That(smaug.Army.Count(u => u.Name == "Dragon"), Is.EqualTo(1), "he buys his Dragon on turn 1, unbuffed");
            var dragon = smaug.Army.Single(u => u.Name == "Dragon");
            g.BeginRound();
            Assert.That(smaug.CanApply(TurnAction.Buy(dragon), out _, true), Is.False, "no levels for sale");
            Assert.That(smaug.CanApply(TurnAction.Build(4), out _, true), Is.True, "a normal game otherwise");
            var b = new FightBonus();
            g.Rules.Map.Bonus(smaug, b);
            var before = smaug.FightDef(dragon);
            var f = new Fight(new[] { U("Archer", 20, 20, "Ranged") }, new[] { U("Wall", 0, 99), before }, 0, bonuses: new[] { null, b });
            f.Run();
            Assert.That((f.Result.Outcome, f.VipFell(1), f.Sides[1].Queue.Any(u => u.Def.Name == "Wall" && u.IsAlive)), Is.EqualTo((FightOutcome.AWins, true, true)),
                "won the moment the Dragon died, with his Wall still standing");
            g.Rules.Map.AfterFightSeen(smaug, f);
            var after = smaug.FightDef(dragon);
            Assert.That((after.Attack - before.Attack, after.Health - before.Health, after.AppliesBurn - before.AppliesBurn), Is.EqualTo((2, 3, 1)));
        }

        [Test]
        public void SummonedHorde_JoinsASingleOfItsKindThatWasNeverStacked()
        {
            // playtest (user, 2 Jan), a general fight rule: a summoned Horde unit joins a single unit of its kind that has never
            // been part of a stack; one that lost its stack-mates is left alone (Revive could bring them back). Not Pack Hunters.
            var skeleton = T.Data.Unit("Skeleton");
            var f = new Fight(new[] { U("Grave", 0, 9, "Kennel Skeleton"), skeleton }, new[] { U("Wall", 0, 99) }, 0, null, stackSize: d => d.Horde ? 2 : 1);
            LayOut(f, 0); LayOut(f, 1);
            var single = f.A.Queue[1];
            f.Activate(f.A.Queue[0], false);
            var top = f.A.Queue.Single(u => u.Summoned);
            Assert.That((top.Partner, f.A.Queue.Count), Is.EqualTo((single, 2)), "the raised Skeleton joined the single one");
            Assert.That(top.Def.PackHunters, Is.False);
            var g = new Fight(new[] { U("Grave", 0, 9, "Kennel Skeleton"), skeleton }, new[] { U("Wall", 0, 99) }, 0, null, stackSize: d => d.Horde ? 2 : 1);
            LayOut(g, 0); LayOut(g, 1);
            var widow = g.A.Queue[1];
            widow.Partner = U2(g); widow.Partner = null;   // it was stacked once, and lost its partner
            g.Activate(g.A.Queue[0], false);
            Assert.That((widow.Partner, g.A.Queue.Count(u => u.Summoned && u.Partner == null)), Is.EqualTo(((FightUnit)null, 1)), "left alone; the new one stands single");
        }

        static FightUnit U2(Fight f) => f.B.Queue[0];

        [Test]
        public void SmashTheGraves_SkeletonWarriorsAfterRound8_AndLessEnemyGold()
        {
            // playtest (user, 2 Jan): from round 9 the graves raise Skeleton Warriors; the Undead get 1 gold less a round after
            // round 6 and 2 less after round 10 (first numbers, to tune)
            var m = Campaign.Named("orcs-3");
            var g = NewGame(m);
            var undead = g.Players[1];
            var early = new FightBonus(); undead.Round = 8; g.Rules.Map.Bonus(undead, early);
            var late = new FightBonus(); undead.Round = 9; g.Rules.Map.Bonus(undead, late);
            Assert.That((early.SummonAs == null, late.SummonAs?["Skeleton"]), Is.EqualTo((true, "Skeleton Warrior")));
            var f = new Fight(new[] { U("Wall", 0, 99) }, new[] { m.Special["Gravestone"] }, 0, bonuses: new[] { null, late });
            LayOut(f, 0); LayOut(f, 1);
            f.Activate(f.B.Queue[0], false);
            Assert.That(f.B.Queue.Where(u => u.Summoned).Select(u => u.Def.Name), Is.EqualTo(new[] { "Skeleton Warrior" }));
            int Gap(int round) => g.Rules.Map.Income(g.Rules, round, 0) - g.Rules.Map.Income(g.Rules, round, 1);
            var cut = Campaign.Orcs3GoldCut;   // tuned in the sim (2 Jan): 8 and 12
            Assert.That((Gap(6), Gap(7), Gap(10), Gap(11)), Is.EqualTo((1, cut.early + 1, cut.early + 1, cut.late + 1)), "and 1 less every round (user, 2 Jan evening)");
        }

        [Test]
        public void EveningGold_ElvesOneOrcsOneFortressOne()
        {
            // user, 2 Jan evening: Smaug half a gold less per round number; Orcs 1 you +1; Fortress 1 the Orcs -1
            int Gap(string id, int round)
            {
                var r = Campaign.Named(id).GameRules();
                return r.Map.Income(r, round, 0) - r.Map.Income(r, round, 1);
            }
            Assert.That((Gap("elves-1", 1), Gap("elves-1", 2), Gap("elves-1", 5), Gap("elves-1", 10)), Is.EqualTo((0, 1, 2, 5)));
            Assert.That((Gap("orcs-1", 1), Gap("orcs-1", 9)), Is.EqualTo((1, 1)));
            Assert.That((Gap("fortress-1", 1), Gap("fortress-1", 9)), Is.EqualTo((7, 7)));
        }

        [Test]
        public void Plunder_FiveInARow_EmptiesTorvaksVaults_OnceAGame()
        {
            // playtest (user, 2 Jan): the first time you reach 5 wins in a row, Torvak gets 10 gold and spends the next round on
            // the strongest army he can; a pop-up says so; once a game
            var m = Campaign.Named("orcs-2");
            var g = NewGame(m);
            var (you, torvak) = (g.Players[0], g.Players[1]);
            for (int i = 1; i <= 4; i++) g.Rules.Map.AfterFight(you, 1, i);
            Assert.That(torvak.MapCounter2, Is.EqualTo(0));
            int gold = torvak.Gold;
            g.Rules.Map.AfterFight(you, 1, 5);
            Assert.That((torvak.Gold - gold, torvak.MapCounter2), Is.EqualTo((10, 1)));
            var line = m.Story.Single(l => l.When == StoryWhen.Custom);
            Assert.That(line.Show(you, torvak), Is.True, "the pop-up");
            g.BeginRound();
            int army = torvak.Army.Count;
            m.EnemyStep(g.BuyTurn(1));
            Assert.That((torvak.MapCounter2, torvak.Army.Count > army), Is.EqualTo((2, true)), "spent on the army, once");
            gold = torvak.Gold;
            g.Rules.Map.AfterFight(you, -1, 6);
            for (int i = 7; i <= 11; i++) g.Rules.Map.AfterFight(you, 1, i);
            Assert.That(torvak.Gold, Is.EqualTo(gold), "once a game");
        }

        [Test]
        public void WildMagic_GivesEveryUnitABuffAndADebuff()
        {
            var g = NewGame(Campaign.Named("elves-2"));
            Assert.That(Game.BonusFor(g.Players[0]).WildMagic && Game.BonusFor(g.Players[1]).WildMagic, Is.True);
            var b = new FightBonus { WildMagic = true };
            var f = new Fight(new[] { U("A", 1, 5), U("B", 1, 5), U("C", 1, 5, "Immune 1") }, new[] { U("X", 1, 5) }, 0, bonuses: new[] { b, null });
            f.Step();
            var mine = f.A.Deck.Concat(f.A.Queue).ToList();
            Assert.That(mine.All(u => u.Strengthen + u.Toughen + u.Haste + u.Sunder > 0), Is.True, "a buff each");
            Assert.That(mine.Where(u => !u.IsImmune).All(u => u.Weak + u.Vulnerable + u.Burn + u.Blind + u.Slow > 0), Is.True, "a debuff each, unless Immune");
        }

        [Test]
        public void ACampaignGame_SavesAndResumes()
        {
            var m = Campaign.Named("humans-3");
            var s = new GameSession(T.Data);
            s.StartCampaign(m, 11, m.Opponent(new TrivialAI()));
            s.Apply(TurnAction.Map("wall1"));
            s.EndTurn();
            s.SkipFight();
            s.NextRound();
            string hash = s.StateHash();
            var again = new GameSession(T.Data);
            Assert.That(again.Replay(s.Journal.ToList(), m.Opponent(new TrivialAI())), Is.True);
            Assert.That(again.StateHash(), Is.EqualTo(hash));
            Assert.That(again.Map?.Id, Is.EqualTo("humans-3"));
        }

        [Test]
        public void Plunder_PaysForWins_MoreForAStreak_AndALossResetsIt()
        {
            var r = Campaign.Named("orcs-2").GameRules();
            var g = new Game(T.Data.Faction("Orcs"), T.Data.Faction("Dungeon"), new TrivialAI(), new TrivialAI(), r, new SeededRng(3));
            var you = g.Players[0];
            int gold = you.Gold;
            r.Map.AfterFight(you, 1, 1);
            r.Map.AfterFight(you, 1, 2);
            r.Map.AfterFight(you, 1, 3);
            Assert.That(you.Gold - gold, Is.EqualTo(1 + 2 + 3));
            r.Map.AfterFight(you, -1, 4);
            r.Map.AfterFight(you, 1, 5);
            Assert.That(you.Gold - gold, Is.EqualTo(6 + 1), "the loss reset the streak");
            int sacks = g.Players[1].MapCounter;
            r.Map.AfterFight(g.Players[1], 1, 5);
            Assert.That(g.Players[1].MapCounter, Is.EqualTo(sacks), "the streak is only yours");
        }

        [Test]
        public void HiredBlades_OneGuildRow_AHireLeavesBothRows_AndYourPoolsAreSlower()
        {
            var m = Campaign.Named("orcs-1");
            var g = NewGame(m);
            g.BeginRound();
            var (you, rival) = (g.Players[0], g.Players[1]);
            Assert.That(you.GuildSlot(0), Is.Not.Null);
            Assert.That(rival.GuildSlot(0), Is.SameAs(you.GuildSlot(0)), "the same offer");
            var unit = you.GuildSlot(0);
            Assert.That(you.GuildPrice(0), Is.EqualTo(unit.Cost), "no markup on this map");
            you.Gold = 50;
            g.BuyTurn(0).Apply(TurnAction.GuildHire(0, unit));
            Assert.That(rival.GuildSlot(0), Is.Null, "gone from the rival's row too");
            Assert.That(you.Cycle(1), Is.EqualTo(rival.Cycle(1) + 1), "your pools grow one round slower");
        }

        [Test]
        public void UntilDawn_YouWinIfStandingAtDawn_AndTheHordeComesAgain()
        {
            var dawn = new FightBonus { DawnAt = 20 };
            var endless = new FightBonus { Endless = true };
            var f = new Fight(new[] { U("Dwarf", 1, 40) }, new[] { U("Skeleton", 1, 2), U("Skeleton", 1, 2) }, 0, bonuses: new[] { dawn, endless });
            f.Run();
            Assert.That((f.Result.Outcome, f.Result.Reason), Is.EqualTo((FightOutcome.AWins, FightEndReason.Dawn)));
            Assert.That(f.Deaths[1], Is.GreaterThan(2), "the skeletons kept coming");
            var lost = new Fight(new[] { U("Elf", 0, 2) }, new[] { U("Skeleton", 3, 9) }, 1, bonuses: new[] { new FightBonus { DawnAt = 40 }, new FightBonus { Endless = true } });
            lost.Run();
            Assert.That(lost.Result.Outcome, Is.EqualTo(FightOutcome.BWins), "wiped out before dawn");
        }

        [Test]
        public void ProtectDracula_HeComesOutLast_AndIfHeFallsTheFightIsLost()
        {
            var dracula = Campaign.Named("undead-1").Special["Dracula"];
            var b = new FightBonus { LastCard = "Dracula", Vip = "Dracula" };
            var f = new Fight(new[] { dracula, U("Skeleton", 1, 3), U("Skeleton", 1, 3) }, new[] { U("Knight", 9, 30) }, 0, new SeededRng(5), bonuses: new[] { b, null });
            Assert.That(f.A.Deck.Last().Def.Name, Is.EqualTo("Dracula"));
            f.Run();
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.BWins));
            var stake = new Fight(new[] { U("Leecher", 2, 10, "Leech 2") }, new[] { U("Hunter", 0, 20, "Stakes"), U("Target", 0, 20) }, 0);
            for (int i = 0; i < 4; i++) stake.Step();
            Assert.That(stake.Events.Any(e => e.Type == FightEventType.Heal), Is.False, "no Leech off a unit with stakes");
        }

        [Test]
        public void FirstGraves_KillsRiseAsSkeletons_OnYourSide()
        {
            var f = new Fight(new[] { U("Reaper", 5, 30) }, new[] { U("Elf", 1, 2), U("Elf", 1, 2), U("Elf", 1, 2) }, 0, bonuses: new[] { new FightBonus { RaiseKills = true }, null });
            f.Run();
            Assert.That(f.Events.Count(e => e.Type == FightEventType.Summoned && e.Actor.Def.Name == "Skeleton"), Is.EqualTo(3));
        }

        [Test]
        public void SpareParts_AKilledUpgradedBeastGivesEveryAbominationItsPart()
        {
            var m = Campaign.Named("undead-3");
            var g = NewGame(m);
            var you = g.Players[0];
            var abom = you.Army.First(u => u.Name == "Abomination");
            Assert.That(you.FightDef(abom).Enrage, Is.False);
            var marauder = T.Data.Unit("Gnoll Marauder");
            var f = new Fight(new[] { U("Reaper", 9, 30) }, new[] { marauder }, 0);
            f.Run();
            g.Rules.Map.AfterFightSeen(you, f);
            Assert.That(you.FightDef(abom).Enrage, Is.True, "its rage");
            Assert.That(g.Rules.Map.Income(g.Rules, 3, 1) - g.Rules.Map.Income(g.Rules, 3, 0), Is.EqualTo(5), "Fortress +5 gold");
            Assert.That(g.Rules.Map.Corpses(you, 3), Is.EqualTo(6));
        }

        [Test]
        public void UnfadingMagic_WeakStaysOn()
        {
            var weak = new Fight(new[] { U("Witch", 1, 30, "Applies Weak 1") }, new[] { U("Brute", 1, 30) }, 0, bonuses: new[] { new FightBonus { Unfading = true }, new FightBonus { Unfading = true } });
            for (int i = 0; i < 8; i++) weak.Step();
            Assert.That(weak.B.Queue[0].Weak, Is.GreaterThanOrEqualTo(2), "Weak 1 on every hit, never used up");
            var normal = new Fight(new[] { U("Witch", 1, 30, "Applies Weak 1") }, new[] { U("Brute", 1, 30) }, 0);
            for (int i = 0; i < 8; i++) normal.Step();
            Assert.That(normal.B.Queue[0].Weak, Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void TheHeist_EachRetreatStealsAGold_AndTheHoardSpendsHalf()
        {
            var g = NewGame(Campaign.Named("dungeon-1"));
            Assert.That(g.Players[1].Gold, Is.EqualTo(10 + Heroes.Named("Brewmaster Kael").GoldDelta + 30));
            var f = new Fight(new[] { U("Rock", 0, 50), U("Thief", 1, 5, "Retreat") }, new[] { U("Golem", 1, 50) }, 0);
            for (int i = 0; i < 10; i++) f.Step();
            int retreats = f.Events.Count(e => e.Type == FightEventType.Retreated && e.Actor.Side == 0);
            Assert.That(retreats, Is.GreaterThan(0));
            int before = g.Players[0].Gold;
            g.Rules.Map.AfterFightSeen(g.Players[0], f);
            Assert.That(g.Players[0].Gold - before, Is.EqualTo(retreats));
        }

        [Test]
        public void TightTunnels_NeverMoreThanThreeCardsOnATable()
        {
            var b = new FightBonus { TableLimit = 3 };
            var f = new Fight(Enumerable.Range(0, 6).Select(i => U("Orc" + i, 1, 30)).ToArray(), Enumerable.Range(0, 6).Select(i => U("Elf" + i, 1, 30)).ToArray(), 0,
                bonuses: new[] { b, b });
            for (int i = 0; i < 30 && !f.IsOver; i++) { f.Step(); Assert.That(f.A.Queue.Count <= 3 && f.B.Queue.Count <= 3, Is.True, $"step {i}"); }
        }

        [Test]
        public void GuardTheNest_HarpiesGoForEggs_AndAnEggHatchesAfterThreeFights()
        {
            var m = Campaign.Named("fortress-2");
            var egg = m.Special["Hydra Egg"];
            var thief = U("Harpy", 1, 5, "Flying", "Egg Thief");
            var f = new Fight(new[] { U("Gnoll", 1, 9), egg }, new[] { thief }, 0);
            for (int i = 0; i < 6 && !f.IsOver; i++) f.Step();
            Assert.That(f.Events.Any(e => e.Type == FightEventType.Attack && e.Target?.Def.Egg == true), Is.True, "the Harpy went for the egg");
            var g = NewGame(m);
            var you = g.Players[0];
            var calm = new Fight(new[] { U("Rock", 1, 50) }, new[] { U("Rat", 0, 1) }, 0);
            calm.Run();
            for (int k = 0; k < Campaign.EggFights; k++) g.Rules.Map.AfterFightSeen(you, calm);
            Assert.That(you.Army.Count(u => u.Name == "Hydra"), Is.EqualTo(2), "both eggs survived three fights and hatched");
            Assert.That(you.Army.Any(u => u.Egg), Is.False);
        }

        [Test]
        public void BuildAGolem_ThreePartsOnOfferAfterAFight_TakeOne()
        {
            var g = NewGame(Campaign.Named("mages-1"));
            g.BeginRound();
            var you = g.Players[0];
            g.Rules.Map.AfterFight(you, 1, 1);
            var open = g.Rules.Map.Actions.Where(a => a.Blocked(you) == null).ToList();
            Assert.That(open.Count, Is.EqualTo(3));
            var turn = g.BuyTurn(0);
            var golem = you.Army.First(u => u.Original.Name == "Great Golem");
            Assert.That(g.Rules.Map.BeforeFight(you), Is.Not.Null, "playtest (user, 2 Jan): the fight waits for a part");
            turn.Apply(TurnAction.Map(open[0].Id));
            Assert.That(g.Rules.Map.BeforeFight(you), Is.Null);
            Assert.That(g.Rules.Map.Actions.Count(a => a.Blocked(you) == null), Is.EqualTo(0), "the other offers go");
            Assert.That(you.Army.Contains(golem), Is.False, "the Golem was rebuilt with its part");
        }

        [Test]
        public void TheGreatSpell_SavingWins_SixLossesLose_TheVaultPaysInterest()
        {
            var g = NewGame(Campaign.Named("mages-3"));
            g.BeginRound();
            var you = g.Players[0];
            you.Gold = 300;
            g.BuyTurn(0).Apply(TurnAction.Map("save10"));
            Assert.That(you.MapCounter, Is.EqualTo(10));
            g.BuyTurn(0).Apply(TurnAction.Map("saveall"));
            Assert.That((you.MapCounter, you.Gold), Is.EqualTo((300, 0)));
            Assert.That(g.Rules.Map.Decide(you, g.Players[1]), Is.EqualTo(0), "the spell is cast");
            you.MapCounter = 50;
            g.Rules.Map.RoundStart(you, 2);
            Assert.That(you.Gold, Is.EqualTo(5), "10% interest");
            g.Players[1].Points = 6;
            you.MapCounter = 0;
            Assert.That(g.Rules.Map.Decide(you, g.Players[1]), Is.EqualTo(1));
        }

        [Test]
        public void TheMaze_TheArmyComesInThreeGroups()
        {
            var b = new FightBonus { Waves = 3 };
            var f = new Fight(new[] { U("Minotaur", 3, 40) }, Enumerable.Range(0, 6).Select(i => U("Imp" + i, 1, 2)).ToArray(), 0, bonuses: new[] { null, b });
            Assert.That(f.B.Deck.Count + f.B.Queue.Count, Is.EqualTo(2), "the first group");
            f.Run();
            Assert.That(f.Result.Outcome, Is.EqualTo(FightOutcome.AWins));
            Assert.That(f.Deaths[1], Is.EqualTo(6), "all three groups beaten");
        }

        [Test]
        public void LootRunners_RunAfterOneAttack_AndEachSackPaysOnce()
        {
            var f = new Fight(new[] { U("Wall", 0, 50) }, new[] { U("Troglodyte", 1, 20, "Runner"), U("Orc", 1, 20) }, 1);
            for (int i = 0; i < 8; i++) f.Step();
            Assert.That(f.B.Queue.Any(u => u.Def.Name == "Troglodyte"), Is.False, "it ran");
            var g = NewGame(Campaign.Named("orcs-2"));
            var (you, dungeon) = (g.Players[0], g.Players[1]);
            Assert.That(dungeon.MapCounter, Is.EqualTo(3), "three sacks");
            var trogs = dungeon.Army.Where(u => u.Name == "Troglodyte").Take(2).ToArray();
            var kill = new Fight(new[] { U("Rider", 9, 30) }, trogs, 0);
            kill.Run();
            int before = you.Gold;
            g.Rules.Map.AfterFightSeen(you, kill);
            Assert.That((you.Gold - before, dungeon.MapCounter), Is.EqualTo((4, 1)));
        }

        [Test]
        public void Enemies_UseTheExpertsSearch_OrTheirScript_AndGwendalynGetsTwoGoldLess()
        {
            // user, 2 Jan: the search adapts to each map's rules; Humans 1 and 2 keep their teaching scripts
            Assert.That(Campaign.All.Where(m => m.Level != EnemyLevel.Scripted).Select(m => m.Level), Is.All.EqualTo(EnemyLevel.Expert));
            Assert.That(Campaign.All.Where(m => m.Level == EnemyLevel.Scripted).Select(m => m.Id), Is.EquivalentTo(new[] { "humans-1", "humans-2" }));
            var rules = Campaign.Named("humans-1").GameRules();
            for (int r = 1; r <= 8; r++) Assert.That(rules.Map.Income(rules, r, 1), Is.EqualTo(rules.Map.Income(rules, r, 0) - 2), "round " + r);
        }

        [Test]
        public void ScarPit_AScarredUnitKeepsItsHealthWhenUpgraded()
        {
            // user, 2 Jan: the Scar Pit's +1 health lasts through an upgrade
            var rules = new GameRules();
            var fortress = T.Data.Factions.First(f => f.Name == "Fortress");
            var p = new PlayerState(0, fortress, rules);
            var gnoll = fortress.Units.First(u => u.Name == "Gnoll");
            p.ApplyFree(TurnAction.Buy(gnoll));
            p.ApplyFree(TurnAction.Buy(gnoll));
            p.ScarCounts["Gnoll"] = 1;
            p.ApplyFree(TurnAction.BuildUpgrade(1));
            p.ApplyFree(TurnAction.Upgrade(gnoll));
            Assert.That((p.ScarCounts["Gnoll"], p.ScarCounts["Gnoll Marauder"]), Is.EqualTo((0, 1)));
            Assert.That(fortress.Units.First(u => u.Name == "Gnoll").Health, Is.EqualTo(2), "f5 (user, 2 Jan)");
            Assert.That(FactionBuildings.Cost(rules, fortress, 1), Is.EqualTo(11), "Fortress Pairing I (user, 2 Jan)");
        }

        [Test]
        public void TwoFronts_EvenHalves_EachFightsItsOwnBattle_HoldBothToScore()
        {
            // the campaign doc, Fortress 3: split in two even halves; hold both fronts (lose neither) and you score, lose both and
            // they score, anything else is a draw; the halves must be within the price of the cheapest unit
            var m = Campaign.Named("fortress-3");
            Assert.That(m.Built, Is.True);
            var army = new[] { T.Data.Unit("Gnoll"), T.Data.Unit("Gnoll"), T.Data.Unit("Lizardman"), T.Data.Unit("Lizardman"), T.Data.Unit("Serpent Fly"), T.Data.Unit("Serpent Fly") };
            var (one, two) = Fronts.Even(army);
            Assert.That((Fronts.Value(one), Fronts.Value(two)), Is.EqualTo((15, 15)), "your first split is even");
            Assert.That(Fronts.Check(army, new System.Collections.Generic.Dictionary<string, int> { ["Serpent Fly"] = 2, ["Lizardman"] = 2 }), Is.Not.Null, "24 against 6");
            Assert.That(Fronts.Check(army, new System.Collections.Generic.Dictionary<string, int> { ["Serpent Fly"] = 1, ["Lizardman"] = 1, ["Gnoll"] = 1 }), Is.Null);
            Assert.That(Fronts.Allowed(new[] { T.Data.Unit("Hydra"), T.Data.Unit("Gnoll") }), Is.EqualTo(11 - 3), "the closest split there is");
            FightResult R(FightOutcome o) { var f = new FightResult { Outcome = o }; return f; }
            var (w, l, d) = (FightOutcome.AWins, FightOutcome.BWins, FightOutcome.Draw);
            Assert.That(new[] { (w, w), (w, d), (w, l), (d, l), (l, l), (d, d) }.Select(x => Fronts.Combine(R(x.Item1), R(x.Item2)).Outcome),
                Is.EqualTo(new[] { w, w, d, d, l, w }), "you hold a front you don't lose");
            // a round: two fights, one point at most
            var g = NewGame(m);
            g.BeginRound();
            var fight = g.BeginFight();
            Assert.That(g.SecondFront, Is.Not.Null);
            fight.Run();
            g.EndRound();
            var rec = g.History.Last();
            Assert.That(rec.FightResult.FrontOutcomes.Length, Is.EqualTo(2));
            Assert.That(g.Players[0].Points + g.Players[1].Points, Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void TwoFronts_YourSplitIsJournaled_AndTheSessionPlaysBothFronts()
        {
            var s = new GameSession(T.Data, new TrivialAI());
            var m = Campaign.Named("fortress-3");
            s.StartCampaign(m, 5, m.Opponent(new TrivialAI()));
            s.MoveToFront(T.Data.Unit("Gnoll"), 2);
            var you = s.Player(GameSession.You);
            Assert.That(you.SecondFront, Is.Not.Null);
            s.EndTurn();
            Assert.That((s.Phase, s.Message), Is.EqualTo((SessionPhase.Buying, Fronts.Check(you.Army, you.SecondFront))), "too uneven to fight");
            s.SetFronts(new System.Collections.Generic.Dictionary<string, int> { ["Serpent Fly"] = 1, ["Lizardman"] = 1, ["Gnoll"] = 1 });
            s.EndTurn();
            s.SkipFight();
            Assert.That(s.Message, Does.StartWith("Front 1"));
            var again = new GameSession(T.Data, new TrivialAI());
            Assert.That(again.Replay(s.Journal.ToList(), m.Opponent(new TrivialAI())), Is.True);
            Assert.That(again.StateHash(), Is.EqualTo(s.StateHash()), "the replay split the same way");
        }

        [Test]
        public void OutOfTheEarth_TwoEnemiesOneDeck_AndTheSwarmFeedsThePoolYouChoose()
        {
            // campaign doc, Inferno 1: Dungeon and the Undead, each its own city; their decks join at the fight; you get 1.5 x the
            // gold; your pools grow only by the swarm: 5 ticks at first, 1 fewer each time, a unit is tier + 1 ticks
            var m = Campaign.Named("inferno-1");
            Assert.That(m.Built, Is.True);
            var g = NewGame(m);
            var (you, grix) = (g.Players[0], g.Players[1]);
            var grafter = g.AlliesOf(1).Single();
            Assert.That((grafter.Faction.Name, grafter.Hero?.Name, grafter.Army.Count(u => u.Name == "Skeleton")), Is.EqualTo(("Undead", "The Grafter", 4)));
            Assert.That(g.Rules.Map.Income(g.Rules, 3, 0), Is.EqualTo((int)(g.Rules.Map.Income(g.Rules, 3, 1) * 1.75)), "1.75 x (user, 2 Jan evening; was 1.5)");
            g.BeginRound();
            Assert.That(g.Rules.Map.BeforeFight(you), Is.Not.Null, "the swarm first");
            int pool = you.Pool(2);
            var turn = g.BuyTurn(0);
            turn.Apply(TurnAction.Map("swarm2"));
            Assert.That((you.Pool(2) - pool, you.SwarmProgress(2), you.SwarmTicks(2)), Is.EqualTo((1, 2, 4)), "5 ticks: one unit (3) and 2 over; 4 next time");
            Assert.That((g.Rules.Map.BeforeFight(you), turn.CanApply(TurnAction.Map("swarm3"))), Is.EqualTo(((string)null, false)), "one tier a round");
            g.RunController(1);
            g.RunAllies();
            var fight = g.BeginFight();
            var enemies = fight.B.Deck.Concat(fight.B.Queue.SelectMany(q => q.Stack())).Concat(fight.B.SetAsideShield != null ? new[] { fight.B.SetAsideShield } : new FightUnit[0]).ToList();
            Assert.That(enemies.Count(u => u.Owner == 1), Is.EqualTo(grafter.Army.Count), "the Undead fight in Dungeon's deck");
            Assert.That(enemies.Count(u => u.Owner == 0), Is.EqualTo(grix.Army.Count));
            fight.Run();
            g.EndRound();
            Assert.That(g.Players[1].Points + g.Players[0].Points, Is.LessThanOrEqualTo(1));
        }

        [Test]
        public void AnAllysBonus_CountsOnlyForItsOwnUnits()
        {
            // campaign doc: each enemy's buildings, heroes and items only affect its own faction's units, even in one deck
            var lead = new FightBonus();
            var ally = new FightBonus { ExtraHealth = 1 };
            var f = new Fight(new[] { U("Wall", 0, 99) }, new[] { U("Mine", 1, 5), U("Theirs", 1, 5) }, 0,
                bonuses: new[] { null, lead }, allies: new[] { null, new[] { ally } }, owners: new[] { null, new[] { 0, 1 } });
            var units = f.B.Deck.Concat(f.B.Queue.SelectMany(q => q.Stack())).ToList();
            Assert.That(units.Single(u => u.Def.Name == "Mine").MaxHealth, Is.EqualTo(5));
            Assert.That(units.Single(u => u.Def.Name == "Theirs").MaxHealth, Is.EqualTo(6));
        }

        [Test]
        public void TheOutskirts_AfterEveryFightYouBurnABuilding_ItsPoolWaitsForTheRebuild()
        {
            // campaign doc, Inferno 2: Fortress and the Orcs; after every fight you burn one building of either; they keep their
            // units and can rebuild it at full price; its pool is kept and grows again once it is rebuilt
            var m = Campaign.Named("inferno-2");
            var g = NewGame(m);
            var (you, tazma) = (g.Players[0], g.Players[1]);
            var bob = g.AlliesOf(1).Single();
            Assert.That((bob.Faction.Name, bob.HasBuilding(4), tazma.HasExtra(Extras.ScarPit)), Is.EqualTo(("Orcs", true, true)));
            g.BeginRound();
            Assert.That(g.Rules.Map.BeforeFight(you), Is.Null, "nothing to burn before the first fight");
            g.BeginFight().Run();
            g.EndRound();
            g.BeginRound();
            Assert.That(g.Rules.Map.BeforeFight(you), Is.Not.Null, "a building to burn first");
            int pool = bob.Pool(4), units = bob.Army.Count;
            g.BuyTurn(0).Apply(TurnAction.Map("burn14"));   // the Orcs' tier 4
            Assert.That((bob.HasBuilding(4), bob.Pool(4), bob.Army.Count, g.Rules.Map.BeforeFight(you)), Is.EqualTo((false, pool, units, (string)null)));
            Assert.That(g.BuyTurn(0).CanApply(TurnAction.Map("burn03")), Is.False, "one a fight");
            for (int r = 0; r < 6; r++) { g.RunController(1); g.BeginFight().Run(); g.EndRound(); g.BeginRound(); }   // Bob sits still (his AI would rebuild)
            Assert.That(bob.Pool(4), Is.EqualTo(pool), "no growth while it is burnt");
            bob.Gold += 100;
            bob.Apply(TurnAction.Build(4), g.Round);
            Assert.That((bob.HasBuilding(4), bob.Pool(4)), Is.EqualTo((true, pool)), "rebuilt: no new units, and it grows again from here");
        }

        [Test]
        public void MapsOpen_InTheDocsOrder()
        {
            var won = new System.Collections.Generic.HashSet<string>();
            bool Won(string id) => won.Contains(id);
            Assert.That(Campaign.Open(Campaign.Named("humans-1"), Won), Is.True);
            Assert.That(Campaign.Open(Campaign.Named("humans-2"), Won), Is.False);
            Assert.That(Campaign.Open(Campaign.Named("elves-1"), Won), Is.False);
            won.UnionWith(new[] { "humans-1", "humans-2", "humans-3" });
            Assert.That(Campaign.Open(Campaign.Named("elves-1"), Won) && Campaign.Open(Campaign.Named("orcs-1"), Won), Is.True);
            Assert.That(Campaign.Open(Campaign.Named("undead-1"), Won), Is.False);
            Assert.That(Campaign.NextAfter(Campaign.Named("humans-3"), Won).Id, Is.EqualTo("elves-1"));
        }
    }
}
