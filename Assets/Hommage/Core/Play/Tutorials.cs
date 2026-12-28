using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Play
{
    /// <summary>One tutorial game (user, 26 Dec): who plays whom, to how many points, and the scripted opponent.</summary>
    public sealed class TutorialDef
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string Blurb { get; internal set; }
        /// <summary>What finishing (or skipping) it unlocks, for the player.</summary>
        public string Unlocks { get; internal set; }
        public string You { get; internal set; }
        public string YourHero { get; internal set; }
        public string Opponent { get; internal set; }
        public string OpponentHero { get; internal set; }
        public int PointsToWin { get; internal set; }
        /// <summary>Fewer moving parts for the first tutorial: no daily events, camps, merchants, battlefields or extra buildings.</summary>
        public bool Simple { get; internal set; }
        internal Func<TutorialAI> MakeOpponent;

        public GameRules Rules()
        {
            var r = GameSession.DefaultRules();
            r.PointsToWin = PointsToWin;
            if (Simple) r.UseModifiers = r.UseEvents = r.UseBattlefields = r.UseExtraBuildings = false;
            return r;
        }

        /// <summary>A fresh scripted opponent for this tutorial.</summary>
        public IPlayerController NewOpponent() => MakeOpponent();
    }

    /// <summary>
    /// The tutorials (user, 26 Dec), in order: the basics (required before any other game, unless skipped), strategy
    /// (required before Medium, Hard and Expert), and one for each of the Undead and the Mages (required before playing them).
    /// Each opponent follows a fixed plan, so the lesson it sets up (armour, a tier 5 unit, healers...) really appears.
    /// </summary>
    public static class Tutorials
    {
        public const string Basics = "basics", Strategy = "strategy", Undead = "undead", Mages = "mages";

        public static readonly IReadOnlyList<TutorialDef> All = new List<TutorialDef>
        {
            new TutorialDef
            {
                Id = Basics, Title = "1. The basics", You = "Humans", YourHero = "Gwendalyn", Opponent = "Humans", OpponentHero = "Marshal Edric",
                PointsToWin = 5, Simple = true,
                Blurb = "Humans against Humans, first to 5 wins: gold, buildings, unit pools, recruiting and the fight.",
                Unlocks = "playing games (on Easy) and online",
                MakeOpponent = () => new TutorialAI("Tutorial: Sergeant", 0.7,
                    TutorialAI.Buy("Spearman", max: 3),
                    TutorialAI.Build(2, from: 2),
                    TutorialAI.Buy("Crossbowman", max: 2),
                    TutorialAI.Build(3, from: 4),
                    TutorialAI.Buy("Priest", max: 1),
                    TutorialAI.Buy("Spearman", max: 2)),
            },
            new TutorialDef
            {
                Id = Strategy, Title = "2. Strategy", You = "Elves", YourHero = "Galadriel", Opponent = "Orcs", OpponentHero = "Grog",
                PointsToWin = 7,
                Blurb = "Elves against Orcs, first to 7 wins: building early so pools grow, keywords, countering what the opponent builds, and the calendar's events.",
                Unlocks = "the Medium, Hard and Expert AIs",
                // Armoured Ogres first (Pierce and Heavy beat them), then a Giant (Hunter beats it)
                MakeOpponent = () => new TutorialAI("Tutorial: Warchief", 0.9,
                    TutorialAI.Buy("Grunt", max: 3, until: 1),
                    TutorialAI.Build(3, from: 2),
                    TutorialAI.Buy("Ogre", max: 2, ownAtMost: 4),
                    TutorialAI.Build(5, from: 5),
                    TutorialAI.Buy("Giant", max: 1, from: 5, ownAtMost: 1, save: true),
                    TutorialAI.Buy("Grunt", max: 2, ownAtMost: 6)),
            },
            new TutorialDef
            {
                Id = Undead, Title = "3. The Undead", You = "Undead", YourHero = "The Grafter", Opponent = "Humans", OpponentHero = "Gwendalyn",
                PointsToWin = 6,
                Blurb = "Undead against Humans, first to 6 wins: Horde stacks, the Graveyard's corpses, Revive, and Wound against healers.",
                Unlocks = "playing the Undead",
                // Healers early (Gwendalyn's Priests grow from the start): Wound beats them
                MakeOpponent = () => new TutorialAI("Tutorial: Abbess", 0.5,   // 27 Dec: 0.85 -> 0.8 after the tune (Zombie building 5); -> 0.6 once Heal removes debuffs; 29 Dec: 0.5 after tune 68
                    TutorialAI.Buy("Spearman", max: 2, until: 2),
                    TutorialAI.Build(3, from: 2),
                    TutorialAI.Buy("Priest", max: 2, ownAtMost: 3),
                    TutorialAI.BuildUpgrade(3, from: 5),
                    TutorialAI.Upgrade("Priest", max: 1, from: 5),
                    TutorialAI.Build(4, from: 4),
                    TutorialAI.Buy("Swordsman", max: 1, ownAtMost: 3),
                    TutorialAI.Buy("Spearman", max: 1, ownAtMost: 4)),
            },
            new TutorialDef
            {
                Id = Mages, Title = "4. The Mages", You = "Mages", YourHero = "Archmagus Solenne", Opponent = "Orcs", OpponentHero = "Grog",
                PointsToWin = 6,
                Blurb = "Mages against Orcs, first to 6 wins: buffs and debuffs, Magical Attack, Golems, the Mages Guild and the University.",
                Unlocks = "playing the Mages",
                // Hard hitters (Berserkers: Weak), Immune Cave Trolls (debuffs shrink), then armour (Ogres: Burn and Vulnerable).
                // 28 Dec: the Trolls before the Ogres, so they come before a short game ends at the tuned prices.
                MakeOpponent = () => new TutorialAI("Tutorial: Shaman", 0.9,
                    TutorialAI.Buy("Grunt", max: 2, until: 1),
                    TutorialAI.BuildUpgrade(1, from: 2),
                    TutorialAI.Buy("Berserker", max: 1, ownAtMost: 3),
                    TutorialAI.Build(4, from: 3),
                    TutorialAI.Buy("Cave Troll", max: 1, from: 3, ownAtMost: 2),
                    TutorialAI.Build(3, from: 4),
                    TutorialAI.Buy("Ogre", max: 1, ownAtMost: 3),
                    TutorialAI.Buy("Grunt", max: 1, ownAtMost: 4)),
            },
        };

        public static TutorialDef Named(string id) => All.FirstOrDefault(t => t.Id == id);

        /// <summary>The faction a tutorial unlocks for you (null for the basics and strategy).</summary>
        public static string FactionTutorial(string faction) => faction == "Undead" ? Undead : faction == "Mages" ? Mages : null;

        /// <summary>Whether you may play <paramref name="faction"/> (a faction with a tutorial needs it done or skipped).</summary>
        public static bool FactionOpen(Func<string, bool> cleared, string faction) => FactionTutorial(faction) is string t ? cleared(t) : true;

        /// <summary>The Medium, Hard and Expert AIs need the strategy tutorial done or skipped (only Easy is open).</summary>
        public static bool DifficultyOpen(Func<string, bool> cleared, string difficulty) =>
            difficulty == "Easy" || difficulty == "Trivial AI" || cleared(Strategy);

        /// <summary>
        /// The tutorial that stands in the way of a game (null: none), in the order a player meets them: the basics before
        /// any game, the faction's own tutorial before the Undead or the Mages, the strategy tutorial before Medium, Hard or Expert
        /// (not online: a person is no AI difficulty).
        /// </summary>
        public static string Blocker(Func<string, bool> cleared, string yourFaction, string difficulty, bool online)
        {
            if (!cleared(Basics)) return Basics;
            if (!FactionOpen(cleared, yourFaction)) return FactionTutorial(yourFaction);
            if (!online && !DifficultyOpen(cleared, difficulty)) return Strategy;
            return null;
        }
    }

    /// <summary>
    /// A tutorial opponent that follows a fixed plan, step by step: each step is tried in order every turn (repeatedly,
    /// up to its limit) while it is legal and within the share of gold the AI may spend. A saving step that can't be
    /// afforded yet ends the turn, so the gold is kept for it.
    /// </summary>
    public sealed class TutorialAI : IPlayerController
    {
        public sealed class Step
        {
            public int From = 1, Until = 999, Max = 99;
            public bool Save;
            /// <summary>The action to try now, or null when the step has nothing to do.</summary>
            public Func<PlayerState, TurnAction> Action;
        }

        readonly Step[] steps;
        /// <summary>The share of its gold it may spend each turn (a gentler opponent keeps some back).</summary>
        public double Spend { get; }
        public string Name { get; }

        public TutorialAI(string name, double spend, params Step[] steps)
        {
            Name = name;
            Spend = spend;
            this.steps = steps;
        }

        public void TakeTurn(TurnContext turn)
        {
            var p = turn.Player;
            int floor = p.Gold - (int)Math.Floor(p.Gold * Spend);
            foreach (var s in steps)
            {
                if (turn.Round < s.From || turn.Round > s.Until) continue;
                for (int k = 0; k < s.Max; k++)
                {
                    var a = s.Action(p);
                    if (a == null) break;
                    bool allowed = p.AllowedIgnoringGold(a, out _);
                    if (!allowed) break;
                    if (!turn.CanApply(a) || p.Gold - p.CostOf(a) < floor)
                    {
                        if (s.Save) return;   // keep the gold for it
                        break;
                    }
                    turn.Apply(a);
                }
            }
        }

        static UnitDef Unit(PlayerState p, string name) => p.Faction.Units.First(u => u.Name == name);

        /// <summary>Build a tier's building (saving for it from <paramref name="from"/>).</summary>
        public static Step Build(int tier, int from = 1, bool save = true) =>
            new Step { From = from, Save = save, Max = 1, Action = p => p.HasBuilding(tier) ? null : TurnAction.Build(tier) };

        /// <summary>Build a tier's upgrade building (saving for it).</summary>
        public static Step BuildUpgrade(int tier, int from = 1, bool save = true) =>
            new Step { From = from, Save = save, Max = 1, Action = p => p.HasUpgradeBuilding(tier) ? null : TurnAction.BuildUpgrade(tier) };

        /// <summary>Buy up to <paramref name="max"/> of a unit this turn, while owning at most <paramref name="ownAtMost"/>.</summary>
        public static Step Buy(string unit, int max, int from = 1, int until = 999, int ownAtMost = 99, bool save = false) =>
            new Step { From = from, Until = until, Max = max, Save = save, Action = p => { var u = Unit(p, unit); return p.Count(u) >= ownAtMost ? null : TurnAction.Buy(u); } };

        /// <summary>Upgrade a base unit (by name) to its upgraded unit.</summary>
        public static Step Upgrade(string baseUnit, int max, int from = 1) =>
            new Step { From = from, Max = max, Action = p => { var u = Unit(p, baseUnit); return p.Count(u) == 0 ? null : TurnAction.Upgrade(u); } };
    }
}
