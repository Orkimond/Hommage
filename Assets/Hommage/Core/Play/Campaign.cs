using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Play
{
    /// <summary>When a line of a map's story is shown.</summary>
    public enum StoryWhen { Intro, Round, FirstWin, FirstLoss, Victory, Defeat, Custom }

    /// <summary>One line of a map's story: who says it, and when (user, 2 Jan: dialogue for every map, to be rewritten later).</summary>
    public sealed class StoryLine
    {
        public string Id, Speaker, Text;
        public StoryWhen When;
        /// <summary>For <see cref="StoryWhen.Round"/>: the round whose buy phase shows it.</summary>
        public int Round;
        /// <summary>For <see cref="StoryWhen.Custom"/>: shown in the first buy phase where this holds (you, the enemy).</summary>
        public Func<PlayerState, PlayerState, bool> Show;
    }

    /// <summary>How a map's enemy plays: a scripted plan, or one of the game's AIs.</summary>
    public enum EnemyLevel { Scripted, Easy, Medium, Hard, Expert }

    /// <summary>What a side starts a map with, beyond its tier 1 building and gold (the campaign doc's Starting positions).</summary>
    public sealed class SideStart
    {
        public int[] Buildings = Array.Empty<int>();
        public int[] Upgrades = Array.Empty<int>();
        public string[] Extras = Array.Empty<string>();
        /// <summary>By name: the faction's units, mercenaries, or the map's own units.</summary>
        public string[] Units = Array.Empty<string>();
    }

    /// <summary>
    /// One campaign game (the user's Hommage campaign doc, 1-2 Jan 2027): who plays whom, the start, the set calendar, the
    /// map's own rules, the enemy's plan and the story. Maps not built yet are listed with <see cref="Built"/> false.
    /// </summary>
    public sealed class CampaignMap
    {
        public string Id, Campaign, Title, Blurb;
        public int Number;
        public string You, YourHero, Enemy, EnemyHero;
        public int PointsToWin = 8;
        public bool Built;
        /// <summary>User, 2 Jan: every enemy uses the Expert's position search, which adapts to the map's rules (scripted maps keep their script).</summary>
        public EnemyLevel Level = EnemyLevel.Expert;
        public Func<IPlayerController> Script;
        /// <summary>The enemy buys these first each turn, as far as its pools and gold allow.</summary>
        public string[] Prefer = Array.Empty<string>();
        /// <summary>The enemy's own step each turn, before its AI (Undead 3: an upgrade building every second round).</summary>
        public Action<TurnContext> EnemyStep;
        /// <summary>The share of its gold the enemy's AI may spend each turn (Dungeon 1: the Mages hoard about half).</summary>
        public double EnemySpend = 1;
        public SideStart YouStart = new SideStart(), EnemyStart = new SideStart();
        /// <summary>The normal round whose income this map's round 1 pays (campaign plan D6).</summary>
        public int StartRound = 1;
        /// <summary>The map's expected last round (user, 2 Jan): 0 means 2 x <see cref="PointsToWin"/> - 1 (15 for a first to 8 map).
        /// Income counts a round that climbs in a straight line from the start round to it.</summary>
        public int LastRound;
        /// <summary>A map's own gold: (counted round, seat) -> gold.</summary>
        public Func<double, int, int> SeatIncome;
        public readonly Dictionary<int, SetRound> Rounds = new Dictionary<int, SetRound>();
        /// <summary>The map's own rules (what may be built, round and fight effects, map actions).</summary>
        public Action<MapRules> Rules;
        /// <summary>Changes to a seat's faction for this map (Blood Priests, Raiders), or null.</summary>
        public Func<FactionDef, int, FactionDef> AlterFaction;
        /// <summary>The map's own units (the Wall), by name.</summary>
        public readonly Dictionary<string, UnitDef> Special = new Dictionary<string, UnitDef>();
        /// <summary>Card art for the map's altered and special units: unit name -> (picture to use, tint as #rrggbb or null).</summary>
        public readonly Dictionary<string, (string art, string tint)> Art = new Dictionary<string, (string, string)>();
        public readonly List<StoryLine> Story = new List<StoryLine>();

        /// <summary>Campaign, Inferno maps: another enemy beside the main one, with its own city, start and AI.</summary>
        public sealed class AllySpec
        {
            public string Faction, Hero;
            public SideStart Start = new SideStart();
            /// <summary>It buys these first each turn, as far as its pools and gold allow.</summary>
            public string[] Prefer = Array.Empty<string>();
        }

        /// <summary>The enemy's allies (the Inferno maps: Dungeon and the Undead together, and so on).</summary>
        public readonly List<AllySpec> Allies = new List<AllySpec>();

        /// <summary>The enemy seat's allies for a game, each around its own AI (with its preferred buys), or null if none.</summary>
        public IReadOnlyList<AllySeat>[] AllySeats(GameData data, Func<AllySpec, IPlayerController> ai) =>
            Allies.Count == 0 ? null : new IReadOnlyList<AllySeat>[]
            {
                null,
                Allies.Select(a => new AllySeat { Faction = data.Faction(a.Faction), Hero = Heroes.Named(a.Hero), Controller = new CampaignEnemy(ai(a), a.Prefer) }).ToList(),
            };

        public string Label => $"{Campaign} {Number}: {Title}";

        /// <summary>The last round a game on this map usually reaches (user, 2 Jan): a full game of first to N is 2N - 1 rounds.</summary>
        public int ExpectedLastRound => LastRound > 0 ? LastRound : 2 * PointsToWin - 1;

        /// <summary>The game's rules for this map: the normal game plus its <see cref="MapRules"/>.</summary>
        public GameRules GameRules()
        {
            var r = GameSession.DefaultRules();
            r.PointsToWin = PointsToWin;
            var m = new MapRules { Id = Id, StartRound = StartRound, LastRound = ExpectedLastRound, IncomeSeed = Seed(Id), SeatIncome = SeatIncome };
            foreach (var kv in Rounds) m.Rounds[kv.Key] = kv.Value;
            m.Setup = p => Start(p, p.Index == 0 ? YouStart : p.AllyNumber > 0 && p.AllyNumber <= Allies.Count ? Allies[p.AllyNumber - 1].Start : EnemyStart);
            Rules?.Invoke(m);
            r.Map = m;
            return r;
        }

        /// <summary>The faction a seat plays on this map (altered where the map says).</summary>
        public FactionDef FactionFor(GameData data, int seat)
        {
            var f = data.Faction(seat == 0 ? You : Enemy);
            return AlterFaction?.Invoke(f, seat) ?? f;
        }

        /// <summary>The enemy's controller around a game AI (or the script): it always takes its set mercenary and buys
        /// the map's preferred units first.</summary>
        public IPlayerController Opponent(IPlayerController ai) => new CampaignEnemy(Level == EnemyLevel.Scripted && Script != null ? Script() : ai, Prefer, EnemyStep, EnemySpend);

        void Start(PlayerState p, SideStart s)
        {
            foreach (int t in s.Buildings.OrderBy(x => x)) if (!p.HasBuilding(t)) p.ApplyFree(TurnAction.Build(t));
            foreach (int t in s.Upgrades) if (!p.HasUpgradeBuilding(t)) p.ApplyFree(TurnAction.BuildUpgrade(t));
            foreach (var e in s.Extras) if (!p.HasExtra(e)) p.ApplyFree(TurnAction.BuildExtra(e));
            foreach (var name in s.Units)
            {
                var u = p.Faction.Units.FirstOrDefault(x => x.Name == name);
                if (u != null) p.ApplyFree(TurnAction.Buy(u));
                else if (Special.TryGetValue(name, out var su)) p.AddToArmy(su);
                else if (Mercenaries.Named(name) is UnitDef merc) p.AddToArmy(merc);
            }
        }

        static ulong Seed(string id)
        {
            ulong h = 1469598103934665603UL;
            foreach (char c in id) { h ^= c; h *= 1099511628211UL; }
            return h;
        }

        /// <summary>A copy of a faction with some of its units changed (new UnitDefs throughout, so the game's data is untouched).</summary>
        public static FactionDef Altered(FactionDef f, Func<UnitDef, (string name, string[] keywords)?> change) =>
            AlteredStats(f, u => { var c = change(u); return c == null ? ((string, string[], int, int)?)null : (c.Value.name, c.Value.keywords, 0, 0); });

        /// <summary>As <see cref="Altered"/>, also changing attack and health by the given amounts (Humans 2's Blood Priests).</summary>
        public static FactionDef AlteredStats(FactionDef f, Func<UnitDef, (string name, string[] keywords, int attack, int health)?> change)
        {
            UnitDef Copy(UnitDef u)
            {
                var c = change(u);
                return new UnitDef(c?.name ?? u.Name, u.Faction, u.Tier, u.IsUpgrade, u.Cost, u.Attack + (c?.attack ?? 0), u.Health + (c?.health ?? 0), c?.keywords ?? u.Keywords.ToArray());
            }
            return new FactionDef(f.Name, f.Lines.Select(l => new UnitLine(l.Tier, Copy(l.Base), Copy(l.Upgrade), l.BuildingCost, l.UpgradeBuildingCost)).ToList());
        }
    }

    /// <summary>
    /// A campaign enemy (campaign doc, Set choices): it doesn't choose its mercenary, it hires the one the map sets it if it can;
    /// then it buys the map's preferred units; then its AI (or script) plays the rest of the turn.
    /// </summary>
    public sealed class CampaignEnemy : IPlayerController, IItemChooser
    {
        readonly IPlayerController inner;
        readonly string[] prefer;
        readonly Action<TurnContext> step;
        readonly double spend;
        public CampaignEnemy(IPlayerController inner, string[] prefer, Action<TurnContext> step = null, double spend = 1)
        {
            this.inner = inner;
            this.prefer = prefer ?? Array.Empty<string>();
            this.step = step;
            this.spend = spend;
        }
        public string Name => inner.Name;
        public IPlayerController Inner => inner;

        public void TakeTurn(TurnContext turn)
        {
            var p = turn.Player;
            if (p.CampOffer != null && p.CampOffer.Length == 1)
            {
                var hire = TurnAction.Hire(p.CampOffer[0]);
                if (turn.CanApply(hire)) turn.Apply(hire);
            }
            step?.Invoke(turn);
            foreach (var name in prefer)
            {
                var u = p.Faction.Units.FirstOrDefault(x => x.Name == name);
                if (u == null) continue;
                for (int k = 0; k < 12; k++)
                {
                    var buy = TurnAction.Buy(u);
                    if (!turn.CanApply(buy)) break;
                    turn.Apply(buy);
                }
            }
            int kept = spend < 1 ? (int)(p.Gold * (1 - spend)) : 0;   // gold its AI doesn't see this turn (a hoard)
            p.Gold -= kept;
            try { inner.TakeTurn(turn); }
            finally { p.Gold += kept; }
        }

        public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, Sim.SeededRng rng) =>
            offer.Count <= 1 ? 0 : inner is IItemChooser c ? c.ChooseItem(me, opponent, offer, round, rng) : 0;
    }

    /// <summary>The campaign: 24 maps in 8 campaigns, the order they open in, and each built map's contents.</summary>
    public static class Campaign
    {
        public static readonly string[] Order = { "Humans", "Elves", "Orcs", "Undead", "Mages", "Dungeon", "Fortress", "Inferno" };

        static List<CampaignMap> all;
        public static IReadOnlyList<CampaignMap> All => all ??= Build();
        public static CampaignMap Named(string id) => All.FirstOrDefault(m => m.Id == id);
        public static IEnumerable<CampaignMap> For(string campaign) => All.Where(m => m.Campaign == campaign).OrderBy(m => m.Number);

        /// <summary>The campaigns that must be finished before this one opens (campaign doc: Unlock order).</summary>
        public static string[] Needs(string campaign)
        {
            switch (campaign)
            {
                case "Humans": return Array.Empty<string>();
                case "Elves": case "Orcs": return new[] { "Humans" };
                case "Undead": return new[] { "Elves", "Orcs" };
                case "Mages": case "Dungeon": case "Fortress": return new[] { "Undead" };
                default: return new[] { "Mages", "Dungeon", "Fortress" };
            }
        }

        /// <summary>Whether a map can be played: its campaign is open and the map before it in the campaign is won.</summary>
        public static bool Open(CampaignMap m, Func<string, bool> won)
        {
            if (!Needs(m.Campaign).All(c => won(For(c).Last().Id))) return false;
            var before = For(m.Campaign).FirstOrDefault(x => x.Number == m.Number - 1);
            return before == null || won(before.Id);
        }

        /// <summary>The next map after a win (the next in its campaign, else the first of a campaign that just opened).</summary>
        public static CampaignMap NextAfter(CampaignMap m, Func<string, bool> won) =>
            For(m.Campaign).FirstOrDefault(x => x.Number == m.Number + 1)
            ?? All.FirstOrDefault(x => x.Number == 1 && !won(x.Id) && Open(x, won));

        // ---------------------------------------------------------------- helpers for the map data

        static SetRound Day(CampaignMap m, int round)
        {
            if (!m.Rounds.TryGetValue(round, out var s)) m.Rounds[round] = s = new SetRound();
            return s;
        }
        static void Camp(CampaignMap m, int round, string a, string b, string enemy) { var s = Day(m, round); s.Camp[0] = new[] { a, b }; s.Camp[1] = new[] { enemy }; }
        static void Items(CampaignMap m, int round, string a, string b, string enemy) { var s = Day(m, round); s.Items[0] = new[] { a, b }; s.Items[1] = new[] { enemy }; }
        static void Field(CampaignMap m, int round, string name) => Day(m, round).Battlefield = name;
        static void Event(CampaignMap m, int round, string start) => Day(m, round).DailyEvent = start;
        static void Merchant(CampaignMap m, int round, params string[] items) => Day(m, round).Merchant = items;
        /// <summary>Campaign, Inferno maps: what an ally (1, 2, ...) is offered at a camp and in an item round.</summary>
        static void AllyCamp(CampaignMap m, int round, int ally, string name) => Day(m, round).AllyCamp[ally] = new[] { name };
        static void AllyItems(CampaignMap m, int round, int ally, string name) => Day(m, round).AllyItems[ally] = new[] { name };
        static void Say(CampaignMap m, StoryWhen when, string speaker, string text, int round = 0) =>
            m.Story.Add(new StoryLine { Id = $"s{m.Story.Count}", Speaker = speaker, Text = text, When = when, Round = round });

        /// <summary>A story line shown in the first buy phase where the map's own condition holds (Orcs 2: the emptied vaults).</summary>
        static void SayWhen(CampaignMap m, string speaker, string text, Func<PlayerState, PlayerState, bool> show) =>
            m.Story.Add(new StoryLine { Id = $"s{m.Story.Count}", Speaker = speaker, Text = text, When = StoryWhen.Custom, Show = show });

        // the daily events, by the start of their names
        const string BonusGold = "Each player gains gold", AllTick = "All pool timers tick", ClearanceDay = "Clearance", MarketDay = "Market day", PlagueDay = "Plague";
        static string Sooner(int tier) => $"T{tier} pool's next +1";
        static string Loses(int tier) => $"Remove 1 from the T{tier} pool";

        static CampaignMap Map(string campaign, int number, string title, string you, string yourHero, string enemy, string enemyHero, string blurb) =>
            new CampaignMap { Id = campaign.ToLowerInvariant() + "-" + number, Campaign = campaign, Number = number, Title = title, You = you, YourHero = yourHero,
                Enemy = enemy, EnemyHero = enemyHero, Blurb = blurb };

        static List<CampaignMap> Build()
        {
            var list = new List<CampaignMap>
            {
                Humans1(), Humans2(), Humans3(),
                Elves1(), Elves2(), Elves3(),
                Orcs1(), Orcs2(),
                Orcs3(),
                Undead1(), Undead2(),
                Undead3(),
                Mages1(),
                Mages2(),
                Mages3(),
                Dungeon1(),
                Dungeon2(),
                Dungeon3(),
                Fortress1(),
                Fortress2(),
                Fortress3(),
                Inferno1(),
                Inferno2(),
                Map("Inferno", 3, "The grand finale", "Inferno", "Conductor Maleth", "Humans", "Arthur", "Civilisation itself: Humans, Elves and Mages together."),
            };
            return list;
        }

        // ================================================================ Humans: the new duke

        static bool LeftOutInTraining(int tier) => tier == 3 || tier == 5;

        static CampaignMap Humans1()
        {
            var m = Map("Humans", 1, "Training match", "Humans", "Arthur", "Humans", "Gwendalyn",
                "Arthur, the new duke, spars with Gwendalyn: tiers 1, 2 and 4 only, first to 5. The basics of Hommage.");
            m.Built = true;
            m.PointsToWin = 5;
            m.Level = EnemyLevel.Scripted;
            // campaign doc: buys one new thing at a time, so you can see it coming and answer it; no Swordsmen before round 5
            m.Script = () => new TutorialAI("Gwendalyn", 0.8,
                TutorialAI.Buy("Spearman", max: 1, until: 2, ownAtMost: 3),
                TutorialAI.Build(2, from: 2),
                TutorialAI.Buy("Crossbowman", max: 1, from: 3, ownAtMost: 3),
                TutorialAI.BuildUpgrade(1, from: 4),
                TutorialAI.Upgrade("Spearman", max: 1, from: 4),
                TutorialAI.Build(4, from: 5),
                TutorialAI.Buy("Swordsman", max: 1, from: 5, ownAtMost: 3),
                TutorialAI.Buy("Spearman", max: 1, from: 3, ownAtMost: 5),
                TutorialAI.Buy("Crossbowman", max: 1, from: 6, ownAtMost: 4));
            m.Rules = r =>
            {
                r.SeatBonus = (round, seat) => seat == 1 ? -2 : 0;   // user, 2 Jan: Gwendalyn gets 2 gold less a round (easy, but not easy enough)
                r.TierLeftOut = (p, tier) => LeftOutInTraining(tier);
                r.Forbid = (p, a) =>
                {
                    bool lineTier = a.Kind == TurnActionKind.Build || a.Kind == TurnActionKind.BuildUpgrade || a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Upgrade;
                    if (lineTier && LeftOutInTraining(a.Tier)) return "a training match: tiers 1, 2 and 4 only";
                    if (a.Kind == TurnActionKind.BuildUpgrade && a.Tier == 4) return "a training match: no tier 4 upgrade";
                    if (a.Kind == TurnActionKind.BuildFaction && a.Tier != 3) return "a training match: no Pairing buildings";
                    if (a.Kind == TurnActionKind.BuildExtra && a.Extra != Extras.MoneyLender && a.Extra != Extras.RecruitingHall) return "a training match: only the Money Lender and the Recruiting Hall";
                    return null;
                };
            };
            Camp(m, 2, "Shieldbearer", "Nomad Outriders", "Flail Swinger");
            Field(m, 3, "River Ford");
            Items(m, 4, "Golden Goose", "Whetstone", "Golden Goose");
            Event(m, 5, BonusGold);
            Merchant(m, 6, "Tree of Plenty", "Smoke Bombs", "Scroll of Attack");
            Field(m, 7, "Drill");
            Items(m, 8, "Gold Pile", "Mystic Watch", "Gold Pile");
            Event(m, 9, AllTick);

            Say(m, StoryWhen.Intro, "Gwendalyn", "So the old duke's heir finally picks up a sword. Your father's banners are yours now, Arthur. Let's see if you can hold them.");
            Say(m, StoryWhen.Intro, "Arthur", "I've read every manual in the keep, Gwendalyn.");
            Say(m, StoryWhen.Intro, "Gwendalyn", "Manuals don't bleed. Spears, crossbows and swords only today, and first to five. Show me you can build an army, not just lead one.");
            Say(m, StoryWhen.FirstWin, "Arthur", "Ha! Did you see that, Gwendalyn?");
            Say(m, StoryWhen.FirstWin, "Gwendalyn", "One fight. Wars are won over many. Again.");
            Say(m, StoryWhen.FirstLoss, "Gwendalyn", "Your line broke because it was thin. Build before you need it, Your Grace.");
            Say(m, StoryWhen.Round, "Gwendalyn", "Swordsmen now. I warned you they'd come. What will you answer them with?", 5);
            Say(m, StoryWhen.Victory, "Gwendalyn", "Well fought, Your Grace. The realm will need that. There is trouble in the eastern parishes, and I'd like to take it in hand.");
            Say(m, StoryWhen.Victory, "Arthur", "Then go, with my blessing, and take my Priests with you.");
            Say(m, StoryWhen.Defeat, "Gwendalyn", "Not yet, my duke. Again, and this time watch what I build.");
            return m;
        }

        static CampaignMap Humans2()
        {
            var m = Map("Humans", 2, "Blood priests", "Humans", "Gwendalyn", "Humans", "Marshal Edric",
                "Gwendalyn against Marshal Edric's blasphemous sect: their Blood Priests leech life instead of healing. First to 7.");
            m.Built = true;
            m.PointsToWin = 7;
            m.StartRound = 5;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Priest" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Blood Priest" } };
            // playtest (user, 2 Jan): the Blood Priests and Blood Archpriests +1 attack and +1 health; the sect 1 gold less a round
            m.AlterFaction = (f, seat) => seat == 1 ? CampaignMap.AlteredStats(f, u =>
                u.Name == "Priest" ? ("Blood Priest", new[] { "Ranged", "Leech 1", "Immune 1" }, 1, 1)
                : u.Name == "Archpriest" ? ("Blood Archpriest", new[] { "Ranged", "Leech 2", "Immune 1" }, 1, 1)
                : ((string, string[], int, int)?)null) : null;
            m.Art["Blood Priest"] = ("Priest", "#e06060");
            m.Art["Blood Archpriest"] = ("Archpriest", "#e06060");
            m.Level = EnemyLevel.Scripted;
            // campaign doc: Blood Priests first, with Spearmen in front of them; the Archpriest upgrade early, so Leech 2 by about round 6
            m.Script = () => new TutorialAI("Marshal Edric", 0.85,
                TutorialAI.Buy("Spearman", max: 2, ownAtMost: 2),
                TutorialAI.Buy("Blood Priest", max: 1, ownAtMost: 3),
                TutorialAI.BuildUpgrade(3, from: 3),
                TutorialAI.Upgrade("Blood Priest", max: 1, from: 4),
                TutorialAI.Buy("Spearman", max: 1, from: 3, ownAtMost: 4),
                TutorialAI.BuildUpgrade(1, from: 5),
                TutorialAI.Build(4, from: 6),
                TutorialAI.Buy("Swordsman", max: 1, from: 6, ownAtMost: 3),
                TutorialAI.Buy("Blood Priest", max: 1, from: 6, ownAtMost: 5),
                TutorialAI.Buy("Crossbowman", max: 1, from: 7, ownAtMost: 3));
            m.Rules = r =>
            {
                r.SeatBonus = (round, seat) => seat == 1 ? -2 : 0;   // playtest (user, 2 Jan): the price of the stronger Blood Priests (-1, then a further -1 in the evening)
                r.Forbid = (p, a) => a.Kind == TurnActionKind.BuildExtra && (a.Extra == Extras.Workshop || (Extras.Named(a.Extra)?.Requires == Extras.Workshop))
                    ? "no Workshop on this map" : null;
            };
            Camp(m, 2, "Field Surgeon", "Hedge Witch", "Shieldbearer");
            Field(m, 3, "Old Forest");
            Items(m, 4, "Smoke Bombs", "Golden Compass", "Golden Compass");
            Event(m, 5, AllTick);
            Merchant(m, 6, "Elven Bread", "Whetstone", "Talisman of Resolve");
            Field(m, 7, "Fog");
            Items(m, 8, "Scroll of Attack", "Mystic Watch", "Elven Bread");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Battle Mage", "Inquisitor", "Plague Bearer");
            Field(m, 11, "Cursed Ground");
            Items(m, 12, "Holy Water", "Watchtower", "Watchtower");
            Event(m, 13, BonusGold);

            Say(m, StoryWhen.Intro, "Arthur", "Gwendalyn, the eastern parishes have gone quiet. My tax collectors come back pale, or not at all.");
            Say(m, StoryWhen.Intro, "Gwendalyn", "Marshal Edric holds the east. He was a good soldier once.");
            Say(m, StoryWhen.Intro, "Marshal Edric", "I am still a soldier, priestess. My priests have found a truer rite. Why heal others, when blood can make us stronger?");
            Say(m, StoryWhen.Intro, "Gwendalyn", "That isn't a rite, Edric, it's blasphemy. Stand down, or I will end your sect myself.");
            Say(m, StoryWhen.Round, "Gwendalyn", "Their Blood Priests heal themselves with every blow they land (Leech). Kill them before they feed, or let my Priests outlast them.", 2);
            Say(m, StoryWhen.FirstWin, "Marshal Edric", "You patch your soldiers up. Mine drink their fill. We'll see who lasts.");
            Say(m, StoryWhen.FirstLoss, "Gwendalyn", "Wound stops their healing, and Immune shrugs off their curses. The camps and the merchant can give me both.");
            Say(m, StoryWhen.Victory, "Marshal Edric", "Enough. I... I see what we became. Take me to the duke.");
            Say(m, StoryWhen.Victory, "Gwendalyn", "You'll answer to him, Edric. He may yet have a use for a soldier who wants to atone.");
            Say(m, StoryWhen.Defeat, "Marshal Edric", "Your mercy is weakness, priestess. Come back when you have the stomach for it.");
            return m;
        }

        static readonly (string name, int health, int cost)[] WallLevels = { ("Wall", 5, 0), ("Stone Wall", 10, 5), ("Citadel Wall", 15, 10), ("Castle Wall", 20, 20) };

        static CampaignMap Humans3()
        {
            var m = Map("Humans", 3, "Border raid", "Humans", "Marshal Edric", "Orcs", "Bob",
                "Marshal Edric holds the border wall against Bob's raiders: spend your gold on the wall or the army. First to 10.");
            m.Built = true;
            m.PointsToWin = 10;
            // D2 (user, 1 Jan): the Orcs get 2 x round + 1, you 1.5 x round + 1 (rounded down); user, 2 Jan: counted from the map's
            // start round 8 (the start-round table), so the first round pays the Orcs 17 and you 13 (was 3 and 2)
            m.StartRound = 8;
            // playtest (user, 2 Jan): at the counted round, which climbs from 8 in round 1 to 19 in round 19 (first to 10)
            // user, 2 Jan evening: the Orcs 5 gold less every round
            m.SeatIncome = (c, seat) => seat == 1 ? (int)(2 * c + 1) - 5 : (int)(1.5 * c + 1);
            foreach (var (name, health, _) in WallLevels)
                m.Special[name] = new UnitDef(name, "Humans", 1, false, 0, 0, health, new[] { "Shield", "Taunt", "Wall" });
            // A7 (campaign plan): the Castle town's Fort, then Citadel, then Castle (private placeholder art in BuildingArt)
            m.Art["Wall"] = ("BuildingArt/Wall Fort", null);
            m.Art["Stone Wall"] = ("BuildingArt/Wall Fort", null);
            m.Art["Citadel Wall"] = ("BuildingArt/Wall Citadel", null);
            m.Art["Castle Wall"] = ("BuildingArt/Wall Castle", null);
            m.YouStart = new SideStart { Buildings = new[] { 2, 3, 4, 5 }, Extras = new[] { Extras.RecruitingHall, Extras.MoneyLender },
                Units = new[] { "Wall", "Spearman", "Spearman", "Crossbowman" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2 }, Upgrades = new[] { 1 }, Units = new[] { "Berserker", "Berserker", "Wolf Rider", "Wolf Rider" } };
            string[] raiders = { "Berserker", "Wolf Rider", "Warg Rider" };
            m.AlterFaction = (f, seat) => seat == 1 ? CampaignMap.Altered(f, u =>
                raiders.Contains(u.Name) ? (u.Name, u.Keywords.Concat(new[] { "Horde" }).ToArray()) : ((string, string[])?)null) : null;
            foreach (var r in raiders) m.Art[r] = (r, "#ff8a70");
            m.Prefer = new[] { "Berserker", "Wolf Rider" };   // D2: Berserkers and Wolf Riders first, the rest by its usual rules
            m.Rules = r =>
            {
                // D2: each round the Orcs get +1 tick, alternating between the Berserkers' and the Wolf Riders' pools, Berserkers first
                r.RoundStart = (p, round) => { if (p.Index == 1) p.ShiftPoolTimer(round % 2 == 1 ? 1 : 2, 1, round, "the raid"); };
                r.Forbid = (p, a) => a.Kind == TurnActionKind.Sell && a.Unit != null && a.Unit.Wall ? "the wall isn't for sale" : null;
                for (int level = 1; level < WallLevels.Length; level++)
                {
                    var (from, to) = (m.Special[WallLevels[level - 1].name], m.Special[WallLevels[level].name]);
                    int cost = WallLevels[level].cost;
                    r.Actions.Add(new MapAction
                    {
                        Id = "wall" + level, Seat = 0, Label = $"{to.Name} ({to.Health} health)", Art = to.Name,
                        Description = $"Strengthen the wall to {to.Health} health. While it stands, every Orc attack has to target it.",
                        Cost = _ => cost,
                        Blocked = p => p.Army.Contains(from) ? null : p.Army.Any(u => u.Wall && u.Health >= to.Health) ? "already built" : $"build the {from.Name} first",
                        Apply = (p, round) => p.ReplaceInArmy(from, to),
                    });
                }
            };
            Camp(m, 2, "Flail Swinger", "Field Surgeon", "Nomad Outriders");
            Field(m, 3, "Fresh Recruits");
            Items(m, 4, "Golden Goose", "Hexing Charm", "Tree of Plenty");
            Event(m, 5, BonusGold);
            Merchant(m, 6, "Caltrops", "Whetstone", "Tree of Plenty");
            Field(m, 7, "Open Plains");
            Items(m, 8, "Gold Pile", "Elven Bread", "Mystic Watch");
            Event(m, 9, Sooner(1));
            Camp(m, 10, "Dwarven Chain Shooter", "Basilisk", "Siege Breaker");
            Field(m, 11, "Mire");
            Items(m, 12, "Holy Water", "Gold Pouch", "Golden Fleece");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Dragonbane", "Ironshield", "Watchtower");
            Field(m, 15, "River Ford");
            Items(m, 16, "Big Axe", "Tower Shield", "Getafixian Potion");
            Event(m, 17, ClearanceDay);
            Camp(m, 18, "Steel Golem", "Oliphaunt", "Hill Giant");
            Event(m, 19, BonusGold);
            Items(m, 20, "Gold Mountain", "Shroud of Turin", "Terracotta Army");

            Say(m, StoryWhen.Intro, "Arthur", "Edric. You broke your oath, and my priestess broke your sect. Now you can mend one of them.");
            Say(m, StoryWhen.Intro, "Marshal Edric", "Name it, Your Grace.");
            Say(m, StoryWhen.Intro, "Arthur", "Orcs are over the northern border. Bob's warbands burn a village a night. Hold the wall at Greystone until the realm can muster.");
            Say(m, StoryWhen.Intro, "Bob", "Little wall, little men! My riders eat walls for breakfast. BRING THE TORCHES!");
            Say(m, StoryWhen.Intro, "Marshal Edric", "While the wall stands, every Orc has to hit it first. Every coin on the stones is a coin not spent on soldiers. Choose well.");
            Say(m, StoryWhen.FirstLoss, "Marshal Edric", "They come in packs: their raiders fight as Horde stacks. Sweep and Cleave cut through a stack, and a higher wall buys time.");
            Say(m, StoryWhen.FirstWin, "Bob", "Lucky! Bob has more riders. Bob always has more riders!");
            Say(m, StoryWhen.Round, "Bob", "More gold for Bob every day! The border is mine!", 10);
            Say(m, StoryWhen.Victory, "Bob", "Bah! Walls! Who builds walls?! Back, boys, BACK!");
            Say(m, StoryWhen.Victory, "Marshal Edric", "Tell the duke the border holds. And tell him... thank you.");
            Say(m, StoryWhen.Defeat, "Bob", "Told you! Walls burn!");
            return m;
        }

        /// <summary>Elves 3: how many turns (activations) a night lasts in a round. A first value, to be tuned against the
        /// typical Elves-Undead fight at that round plus 3 or 4 turns (campaign plan D8).</summary>
        public static int NightTurns(int round) => 26 + 3 * round;   // 2 Jan: was 12 + 2 x round (the sim: 100% for the Hard AI in your seat; this gives 59%)

        static CampaignMap Elves3()
        {
            var m = Map("Elves", 3, "Until dawn", "Elves", "Galadriel", "Undead", "Dracula",
                "The dead rise, and their horde never runs out. Each fight is a night: win it by still standing at dawn. First to 10.");
            m.Built = true;
            m.PointsToWin = 10;
            m.StartRound = 6;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3 }, Extras = new[] { Extras.TreeOfLife }, Units = new[] { "Dwarf", "Dwarf", "Dwarf", "Woodsman", "Woodsman" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Skeleton", "Skeleton", "Skeleton", "Skeleton", "Zombie", "Zombie", "Zombie", "Zombie" } };
            m.Prefer = new[] { "Skeleton", "Zombie" };   // campaign doc: numbers over quality, never saves
            m.Rules = r =>
            {
                r.Bonus = (p, b) => { if (p.Index == 0) b.DawnAt = NightTurns(p.Round); else b.Endless = true; };
                r.Forbid = (p, a) => p.Index == 1 && p.Round < 5 && a.Kind == TurnActionKind.Buy && (a.Unit?.Name == "Wight" || a.Unit?.Name == "Banshee") ? "no Wights before round 5" : null;
                r.CalendarNote = round => $"night: {NightTurns(round)} turns";
            };
            Camp(m, 2, "Shieldbearer", "Field Surgeon", "Gargoyle");
            Field(m, 3, "Old Forest");
            Items(m, 4, "Tree of Plenty", "Hexing Charm", "Tree of Plenty");
            Event(m, 5, Sooner(2));
            Merchant(m, 6, "Talisman of Resolve", "Caltrops", "Golden Goose");
            Field(m, 7, "Fog");
            Items(m, 8, "Gold Pile", "Mystic Watch", "Elven Bread");
            Event(m, 9, PlagueDay);
            Camp(m, 10, "Dwarven Chain Shooter", "Inquisitor", "Plague Bearer");
            Field(m, 11, "Cursed Ground");
            Items(m, 12, "Holy Water", "Golden Fleece", "Watchtower");
            Event(m, 13, AllTick);
            Merchant(m, 14, "Tower Shield", "Gold Pouch", "Dragonbane");
            Field(m, 15, "Drill");
            Items(m, 16, "Big Axe", "Golden Helm", "Getafixian Potion");
            Event(m, 17, BonusGold);
            Camp(m, 18, "Steel Golem", "Chimera", "Wyvern");
            Event(m, 19, AllTick);
            Items(m, 20, "Shroud of Turin", "Terracotta Army", "Terracotta Army");

            Say(m, StoryWhen.Intro, "Galadriel", "Smaug's warning was true. The dead walk in the Silverwood's shadow, and they do not stop.");
            Say(m, StoryWhen.Intro, "Dracula", "Stop? Why would we stop, my lady? The night is long, and my children are many.");
            Say(m, StoryWhen.Intro, "Galadriel", "The night is long, but it ends. Whoever still stands at sunrise wins the night. Dwarves to the front, and let the Tree of Life keep them standing.");
            Say(m, StoryWhen.Round, "Dracula", "Wights, my children. Fly.", 5);
            Say(m, StoryWhen.FirstWin, "Dracula", "Sunrise. How tiresome. Tomorrow night, then.");
            Say(m, StoryWhen.FirstLoss, "Galadriel", "Every one we cut down rises again. Don't chase kills: stay alive. Armour, health and healing win the night.");
            Say(m, StoryWhen.Victory, "Dracula", "Enough nights. The forest is yours, elf. But my brothers rise all over the world, and some of them don't fear the sun.");
            Say(m, StoryWhen.Victory, "Galadriel", "Then the Elves will warn the world. Send word to the duke, and to the Orc clans.");
            Say(m, StoryWhen.Defeat, "Dracula", "The forest sleeps. Forever. Good night, my lady.");
            return m;
        }

        // ================================================================ Undead: spreading and growing

        static CampaignMap Undead1()
        {
            var m = Map("Undead", 1, "Protect Dracula", "Undead", "Dracula", "Humans", "Gwendalyn",
                "Dracula fights on the table, always your last card. If he falls, the fight is lost. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 7;
            // Dracula as your one Grim, with his own rule: Leech 1 instead of Revive
            m.Special["Dracula"] = new UnitDef("Dracula", "Undead", 5, true, 0, 4, 7, new[] { "Heavy", "Reap", "Leech 1" });
            m.Art["Dracula"] = ("Vampire Lord", null);
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Dracula", "Skeleton", "Skeleton", "Skeleton", "Skeleton", "Zombie", "Zombie" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Spearman", "Spearman", "Crossbowman", "Crossbowman" } };
            // the Vampire Hunters: the Humans' Spearmen and Pikemen carry stakes (Leech doesn't heal Dracula when he hits them)
            m.AlterFaction = (f, seat) => seat == 1 ? CampaignMap.Altered(f, u =>
                u.Name == "Spearman" || u.Name == "Pikeman" ? (u.Name, u.Keywords.Concat(new[] { "Stakes" }).ToArray()) : ((string, string[])?)null) : null;
            m.Art["Spearman"] = ("Spearman", "#c8d8ff");
            m.Art["Pikeman"] = ("Pikeman", "#c8d8ff");
            m.Prefer = new[] { "Crossbowman", "Spearman" };   // campaign doc: built to kill Dracula, then saves for Knights
            m.Rules = r =>
            {
                r.Bonus = (p, b) => { if (p.Index == 0) { b.LastCard = "Dracula"; b.Vip = "Dracula"; } };
                r.Forbid = ForbidSellingSpecial((p, a) => p.Index == 0 && a.Tier == 5 && (a.Kind == TurnActionKind.Build || a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.BuildUpgrade)
                    ? "Dracula is your only tier 5 unit here" : null);
            };
            Camp(m, 2, "Shieldbearer", "Hedge Witch", "Nomad Outriders");
            Field(m, 3, "River Ford");
            Items(m, 4, "Smoke Bombs", "Hexing Charm", "Whetstone");
            Event(m, 5, Sooner(1));
            Merchant(m, 6, "Golden Goose", "Tree of Plenty", "Caltrops");
            Field(m, 7, "Fog");
            Items(m, 8, "Dragonbane", "Elven Bread", "Dragonbane");
            Event(m, 9, BonusGold);
            Camp(m, 10, "Inquisitor", "Basilisk", "Inquisitor");
            Field(m, 11, "Open Plains");
            Items(m, 12, "Holy Water", "Watchtower", "Holy Water");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Ironshield", "Golden Fleece", "Getafixian Potion");
            Field(m, 15, "Marsh");

            Say(m, StoryWhen.Intro, "Dracula", "The Silverwood was only a taste. Now the duke's lands: rich, warm, and so very full of blood.");
            Say(m, StoryWhen.Intro, "Gwendalyn", "Vampire. My hunters carry stakes. Your leech's kiss won't mend you when you bite them.");
            Say(m, StoryWhen.Intro, "Dracula", "Then my children will hold the line while I feed from the back of it. I come out last, and if I fall, the night is lost.");
            Say(m, StoryWhen.FirstWin, "Gwendalyn", "He's still standing. Crossbows, aim for the tall one!");
            Say(m, StoryWhen.FirstLoss, "Dracula", "They aim their bolts at me. Keep bodies in front of me, my children, and keep them standing.");
            Say(m, StoryWhen.Round, "Gwendalyn", "The Knights are saddled. Ride him down.", 11);
            Say(m, StoryWhen.Victory, "Gwendalyn", "Fall back to the chapel! He's too strong... someone warn the duke.");
            Say(m, StoryWhen.Victory, "Dracula", "Run, little priestess. Tell your duke the night has come to stay.");
            Say(m, StoryWhen.Defeat, "Gwendalyn", "Ashes, vampire. Back into the dark with you.");
            return m;
        }

        static CampaignMap Undead2()
        {
            var m = Map("Undead", 2, "The first graves", "Undead", "Witch King", "Elves", "Galadriel",
                "Every enemy you kill rises as a Skeleton on your side until the fight ends. Win on numbers. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;
            m.YouStart = new SideStart { Units = new[] { "Skeleton", "Skeleton", "Skeleton", "Skeleton", "Skeleton", "Skeleton" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Woodsman", "Woodsman", "Woodsman", "Woodsman", "Dwarf", "Dwarf" } };
            m.Prefer = new[] { "Woodsman", "Dwarf" };   // campaign doc: buys wide and cheap, empties its low pools first
            m.Rules = r =>
            {
                var start = r.Setup;
                r.Setup = p => { if (p.Index == 0) p.ApplyFree(TurnAction.BuildFaction(1)); start(p); };   // you start with Pairing I
                r.Bonus = (p, b) => { if (p.Index == 0) b.RaiseKills = true; };
                r.Forbid = (p, a) => p.Index == 1 && p.Round < 10 && a.Tier == 5 && (a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Build) ? "no Dragons before round 10" : null;
            };
            Camp(m, 2, "Nomad Outriders", "Fire Mephit", "Shieldbearer");
            Field(m, 3, "Fresh Recruits");
            Items(m, 4, "Whetstone", "Hexing Charm", "Tree of Plenty");
            Event(m, 5, Sooner(1));
            Merchant(m, 6, "Tree of Plenty", "Smoke Bombs", "Mystic Watch");
            Field(m, 7, "Narrow Pass");
            Items(m, 8, "Caltrops", "Scroll of Attack", "Elven Bread");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Siege Breaker", "Battle Mage", "Dwarven Chain Shooter");
            Field(m, 11, "Old Forest");
            Items(m, 12, "Golden Fleece", "Watchtower", "Watchtower");
            Event(m, 13, AllTick);
            Merchant(m, 14, "Getafixian Potion", "Ironshield", "Cornucopia");
            Field(m, 15, "Drill");

            Say(m, StoryWhen.Intro, "Witch King", "The Silverwood's dead belong to me now. Every elf who falls here stands up again, in my ranks.");
            Say(m, StoryWhen.Intro, "Galadriel", "Dracula was beaten back at dawn. Why do his kind keep coming?");
            Say(m, StoryWhen.Intro, "Witch King", "Dracula hunts the night. I serve the grave, and the grave is patient. Rise, my Skeletons. The more they lose, the more we become.");
            Say(m, StoryWhen.FirstWin, "Galadriel", "They use our own fallen against us. Hit hard, and don't let them have the first kill.");
            Say(m, StoryWhen.FirstLoss, "Witch King", "Their opening blows are sharp. Once the first of them falls, they are fighting their own dead.");
            Say(m, StoryWhen.Victory, "Galadriel", "The forest is lost... Fall back to the Tree of Life!");
            Say(m, StoryWhen.Victory, "Witch King", "Let them run. We march south, to the swamps. The Grafter wants new parts.");
            Say(m, StoryWhen.Defeat, "Galadriel", "Back to your graves, king of nothing.");
            return m;
        }

        /// <summary>Undead 3's parts: the first kill of each upgraded Fortress unit gives every Abomination a keyword (campaign doc).</summary>
        public static readonly (string unit, string part, string keyword)[] Parts =
        {
            ("Gnoll Marauder", "its rage", "Enrage"), ("Lizard Warrior", "its scales", "Armor 1"), ("Dragon Fly", "its venom", "Applies Weak 1"),
            ("Mighty Gorgon", "her stare", "Headshot"), ("Chaos Hydra", "its blood", "Regenerate 1"),
        };

        static CampaignMap Undead3()
        {
            var m = Map("Undead", 3, "Spare parts", "Undead", "The Grafter", "Fortress", "Warlord Gorrak",
                "Harvest parts from Fortress's upgraded beasts for your Abominations. Few units, slow pools, plenty of corpses. First to 10.");
            m.Built = true;
            m.PointsToWin = 10;
            m.StartRound = 7;
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Upgrades = new[] { 2 }, Extras = new[] { Extras.Graveyard, Extras.BoneMasonry }, Units = new[] { "Abomination", "Abomination" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3, 4, 5 }, Units = new[] { "Gnoll", "Lizardman", "Serpent Fly", "Gorgon" } };
            // campaign doc: buys every tier in a steady ratio; one upgrade building about every second round, from tier 1 up,
            // upgrading a unit straight away, so that every part turns up
            m.EnemyStep = turn =>
            {
                if (turn.Round % 2 != 0) return;
                var p = turn.Player;
                foreach (var line in p.Faction.Lines)
                {
                    if (!p.HasBuilding(line.Tier) || p.HasUpgradeBuilding(line.Tier)) continue;
                    var up = TurnAction.BuildUpgrade(line.Tier);
                    if (!turn.CanApply(up)) return;
                    turn.Apply(up);
                    var u = TurnAction.Upgrade(line.Base);
                    if (p.Count(line.Base) > 0 && turn.CanApply(u)) turn.Apply(u);
                    return;
                }
            };
            m.Rules = r =>
            {
                r.Corpses = (p, n) => p.Index == 0 ? 2 * n : n;        // two corpses per kill
                r.CycleDelta = (p, tier) => p.Index == 0 ? 1 : 0;     // your pools one round slower
                r.SeatBonus = (round, seat) => seat == 1 ? 5 : 0;     // Fortress +5 gold a round
                r.AfterFightSeen = (p, f) =>
                {
                    if (p.Index != 0) return;
                    int had = p.MapCounter;
                    foreach (var e in f.Events.Where(e => e.Type == Combat.FightEventType.Death && e.Actor != null && e.Actor.Side == 1))
                        for (int k = 0; k < Parts.Length; k++)
                            if (e.Actor.Def.Original.Name == Parts[k].unit) p.MapCounter |= 1 << k;
                    if (p.MapCounter != had) p.RefreshFightDefs();
                };
                r.AddKeywords = (p, d) => p.Index == 0 && d.Original.Name == "Abomination" && p.MapCounter != 0
                    ? Enumerable.Range(0, Parts.Length).Where(k => (p.MapCounter & (1 << k)) != 0).Select(k => Parts[k].keyword).ToArray() : null;
                r.CalendarNote = null;
            };
            Camp(m, 2, "Field Surgeon", "Hedge Witch", "Flail Swinger");
            Field(m, 3, "River Ford");
            Items(m, 4, "Tree of Plenty", "Golden Goose", "Hexing Charm");
            Event(m, 5, Sooner(2));
            Merchant(m, 6, "Dragonbane", "Golden Compass", "Whetstone");
            Field(m, 7, "Mire");
            Items(m, 8, "Gold Pile", "Scroll of Attack", "Mystic Watch");
            Event(m, 9, AllTick);
            Camp(m, 10, "Siege Breaker", "Plague Bearer", "Basilisk");
            Field(m, 11, "Cursed Ground");
            Items(m, 12, "Golden Fleece", "Gold Pouch", "Cornucopia");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Ironshield", "Cornucopia", "Talisman of Resolve");
            Field(m, 15, "Drill");
            Items(m, 16, "Tower Shield", "Golden Helm", "Big Axe");
            Event(m, 17, BonusGold);
            Camp(m, 18, "Chimera", "Hill Giant", "Chimera");
            Event(m, 19, ClearanceDay);
            Items(m, 20, "Spear of Damocles", "Shroud of Turin", "Terracotta Army");

            Say(m, StoryWhen.Intro, "The Grafter", "Swamp beasts! Scales, venom, stares that stop the heart. Such lovely parts, and all of them still walking around.");
            Say(m, StoryWhen.Intro, "Warlord Gorrak", "The dead came to the swamp? Then the swamp will eat them. Nothing leaves here in one piece.");
            Say(m, StoryWhen.Intro, "The Grafter", "Exactly my plan. The first time I bring down each of their upgraded beasts, every Abomination I own gets the part: rage, scales, venom, a stare, regenerating blood.");
            Say(m, StoryWhen.FirstWin, "Warlord Gorrak", "You took a piece of my pack. I'll take ten of yours.");
            Say(m, StoryWhen.FirstLoss, "The Grafter", "Few bodies, slow to grow... but corpses pay for everything here. Upgrade what I have.");
            Say(m, StoryWhen.Round, "Warlord Gorrak", "Hydras, awake. Let's see him stitch THAT.", 9);
            Say(m, StoryWhen.Victory, "Warlord Gorrak", "The swamp... belongs to the dead now. Something is digging up from the deep, under the swamp. Maybe it eats you next.");
            Say(m, StoryWhen.Victory, "The Grafter", "The living kingdoms can't stop us now. North, south, the forests and the swamps: the world is a graveyard waiting to be planted.");
            Say(m, StoryWhen.Defeat, "Warlord Gorrak", "Bones for the Hydras. Good eating.");
            return m;
        }

        // ================================================================ Mages, Dungeon, Fortress (Inferno invades in their last maps)

        static CampaignMap Mages2()
        {
            var m = Map("Mages", 2, "Unfading magic", "Mages", "Hexblade Mirena", "Fortress", "Flykeeper Ossa",
                "In the swamp, buffs and debuffs last the whole fight instead of being used up. Pile them on. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 6;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Units = new[] { "Gremlin", "Gremlin", "Alchemist", "Stone Golem" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 3, 5 }, Units = new[] { "Gnoll", "Gnoll", "Serpent Fly" } };
            m.Prefer = new[] { "Serpent Fly", "Hydra", "Lizardman" };   // campaign doc: Flies to pile on Weak, Hydras to shed yours, then Lizardmen
            m.Rules = r =>
            {
                r.Bonus = (p, b) => b.Unfading = true;
                r.Forbid = (p, a) => p.Index == 1 && a.Kind == TurnActionKind.Buy && (a.Unit?.Name == "Gorgon" || a.Unit?.Name == "Mighty Gorgon") ? "skips Gorgons" : null;
            };
            Camp(m, 2, "Hedge Witch", "Fire Mephit", "Hedge Witch");
            Field(m, 3, "Cursed Ground");
            Items(m, 4, "Talisman of Resolve", "Smoke Bombs", "Hexing Charm");
            Event(m, 5, AllTick);
            Merchant(m, 6, "Tree of Plenty", "Golden Goose", "Caltrops");
            Field(m, 7, "Mire");
            Items(m, 8, "Dragonbane", "Mystic Watch", "Elven Bread");
            Event(m, 9, Sooner(2));
            Camp(m, 10, "Basilisk", "Witch Doctor", "Plague Bearer");
            Field(m, 11, "Fog");
            Items(m, 12, "Amulet of Warding", "Golden Fleece", "Golden Fleece");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Sun Banner", "Tower Shield", "Elven Bread");
            Field(m, 15, "Old Forest");

            Say(m, StoryWhen.Intro, "Hexblade Mirena", "They say the swamp's magic never fades. Curses that stick for good... I have to have it.");
            Say(m, StoryWhen.Intro, "Flykeeper Ossa", "Stay out of my bogs, witch. My flies carry curses that never leave you.");
            Say(m, StoryWhen.Intro, "Hexblade Mirena", "Here every buff and debuff lasts the whole fight. Pile them on, and choose your targets: their Hydras shed a debuff every turn.");
            Say(m, StoryWhen.FirstWin, "Flykeeper Ossa", "Your hexes are sticky. So are mine.");
            Say(m, StoryWhen.FirstLoss, "Hexblade Mirena", "Their Weak never wears off. Immune units, and Toughen that stays, are worth their weight in gold here.");
            Say(m, StoryWhen.Victory, "Flykeeper Ossa", "Take your swamp magic. And tell your Archmagus the swamp has felt something burning underneath it.");
            Say(m, StoryWhen.Victory, "Hexblade Mirena", "Burning? Under a swamp? ...I'll tell her.");
            Say(m, StoryWhen.Defeat, "Flykeeper Ossa", "Stuck in the mud forever, witch.");
            return m;
        }

        /// <summary>Mages 1: the Golem's parts (campaign plan: pick 1 of 3 after each fight). Stat parts can repeat.</summary>
        public static readonly (string label, int attack, int health, string keyword)[] GolemParts =
        {
            ("+1 attack", 1, 0, null), ("+2 health", 0, 2, null), ("Armor 1", 0, 0, "Armor 1"), ("Taunt", 0, 0, "Taunt"),
            ("Immune 1", 0, 0, "Immune 1"), ("Regenerate 1", 0, 0, "Regenerate 1"), ("Cleave", 0, 0, "Cleave"), ("Leech 1", 0, 0, "Leech 1"),
        };
        const string GolemName = "Great Golem";

        static CampaignMap Mages1()
        {
            var m = Map("Mages", 1, "Build a Golem", "Mages", "Brewmaster Kael", "Elves", "Thalia the Warden",
                "A Great Golem of your own (it counts as tier 5): after every fight, choose one of three new parts for it. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 4;
            m.Special[GolemName] = new UnitDef(GolemName, "Mages", 5, false, 0, 2, 10, Array.Empty<string>());   // 2 Jan: was 2/8 (the sim: 26% for the Hard AI in your seat; 2/10 gives 76%)
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Extras = new[] { Extras.MagesGuild }, Units = new[] { GolemName, "Gremlin", "Gremlin" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Woodsman", "Woodsman", "Dwarf", "Dwarf", "Pegasus" } };
            m.Prefer = new[] { "Longbowman" };   // campaign doc: goes for Spotter, then mostly Longbowmen to shoot your Golem
            m.Rules = r =>
            {
                r.Forbid = ForbidSellingSpecial(null);
                // playtest (user, 2 Jan): you have to choose a part before the next fight can start
                r.BeforeFight = p => p.Index == 0 && (p.MapCounter >> 8) != 0 && p.Army.Any(u => u.Original.Name == GolemName)
                    ? "Choose a part for your Great Golem first: tap one of the three Golem parts in the Build screen." : null;
                // after each fight, 3 parts on offer (MapCounter: bits 0-7 keyword parts owned, bits 8-15 on offer)
                r.AfterFight = (p, outcome, round) =>
                {
                    if (p.Index != 0 || !p.Army.Any(u => u.Original.Name == GolemName)) return;
                    var open = Enumerable.Range(0, GolemParts.Length).Where(k => GolemParts[k].keyword == null || (p.MapCounter & (1 << k)) == 0)
                        .OrderBy(k => ((k + 1) * 7919 + round * 104729) % 97).Take(3);
                    int offer = 0;
                    foreach (int k in open) offer |= 1 << (8 + k);
                    p.MapCounter = (p.MapCounter & 0xFF) | offer;
                };
                for (int k = 0; k < GolemParts.Length; k++)
                {
                    int kk = k;
                    var part = GolemParts[k];
                    r.Actions.Add(new MapAction
                    {
                        Id = "part" + k, Seat = 0, Label = "Golem part: " + part.label, Art = GolemName,
                        Description = $"Bolt it onto your Great Golem for the rest of the game ({part.label}). You choose one of the three parts on offer after each fight.",
                        Blocked = p => (p.MapCounter & (1 << (8 + kk))) != 0 && p.Army.Any(u => u.Original.Name == GolemName) ? null : "not on offer",
                        Apply = (p, round) =>
                        {
                            var golem = p.Army.First(u => u.Original.Name == GolemName);
                            p.ReplaceInArmy(golem, golem.Derive(part.attack, part.health, part.keyword != null ? new[] { part.keyword } : null));
                            int owned = p.MapCounter & 0xFF;
                            if (part.keyword != null) owned |= 1 << kk;
                            p.MapCounter = owned;   // the other offers go
                        },
                    });
                }
            };
            m.Art[GolemName] = (GolemName, null);
            Camp(m, 2, "Field Surgeon", "Shieldbearer", "Hedge Witch");
            Field(m, 3, "Fresh Recruits");
            Items(m, 4, "Tree of Plenty", "Golden Compass", "Golden Goose");
            Event(m, 5, Sooner(2));
            Merchant(m, 6, "Smoke Bombs", "Talisman of Resolve", "Elven Bread");
            Field(m, 7, "Old Forest");
            Items(m, 8, "Caltrops", "Mystic Watch", "Elven Bread");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Inquisitor", "Battle Mage", "Siege Breaker");
            Field(m, 11, "Drill");
            Items(m, 12, "Holy Water", "Cornucopia", "Watchtower");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Great Attractor", "Gold Pouch", "Tower Shield");
            Field(m, 15, "Open Plains");

            Say(m, StoryWhen.Intro, "Brewmaster Kael", "Behold my masterpiece: a Great Golem. And every fight teaches me how to make it better.");
            Say(m, StoryWhen.Intro, "Thalia the Warden", "A walking mountain on the edge of my forest? My Longbowmen have brought down dragons, alchemist.");
            Say(m, StoryWhen.Intro, "Brewmaster Kael", "It counts as tier 5, so while she keeps a Pegasus aloft her archers aim straight for it. After every fight I bolt on a new part: choose well, and keep bodies in front of it.");
            Say(m, StoryWhen.FirstWin, "Thalia the Warden", "It still stands? Then we need more arrows.");
            Say(m, StoryWhen.FirstLoss, "Brewmaster Kael", "Her archers shoot past my front line. Taunt would draw them, or Armor would blunt them. Or kill her Pegasus first.");
            Say(m, StoryWhen.Victory, "Thalia the Warden", "Keep your mountain. But the Silverwood's scouts saw fire under the southern hills. Your Archmagus should know.");
            Say(m, StoryWhen.Victory, "Brewmaster Kael", "Fire under the hills? That's... not one of mine.");
            Say(m, StoryWhen.Defeat, "Thalia the Warden", "Scrap metal, alchemist. Try again.");
            return m;
        }

        /// <summary>Mages 3: the gold to save for the spell, and the lost fights that end it (campaign doc; Q10: re-measured later).</summary>
        public const int SpellGold = 120, SpellLosses = 6;   // 2 Jan: was 200 (the sim: 0% for the Hard AI in your seat; 140 gave 43%); after the counted-round gold 140 gave 12% / 48% (Expert), 120 gives 75% / 81%

        static CampaignMap Mages3()
        {
            var m = Map("Mages", 3, "The great spell", "Mages", "Archmagus Solenne", "Inferno", "Conductor Maleth",
                $"Inferno is rising. Save {SpellGold} gold for one great spell before you lose {SpellLosses} fights: the vault pays 10% a round.");
            m.Built = true;
            m.PointsToWin = 99;   // the spell or the losses end it
            m.LastRound = 15;     // user, 2 Jan: a map with its own victory runs about as long as a first to 8 map
            m.StartRound = 5;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3 }, Extras = new[] { Extras.CrystalCavern }, Units = new[] { "Gremlin", "Gremlin", "Stone Golem" } };
            m.EnemyStart = new SideStart { Units = new[] { "Imp", "Imp" } };
            m.Rules = r =>
            {
                r.Decide = (you, enemy) => you.MapCounter >= SpellGold ? 0 : enemy.Points >= SpellLosses ? 1 : -1;
                r.RoundStart = (p, round) =>
                {
                    if (p.Index == 0) { p.Gold += p.MapCounter / 10; return; }   // the vault's interest, as gold to spend
                    foreach (var line in p.Faction.Lines) p.ShiftPoolTimer(line.Tier, 1, round, "Inferno rises");   // Inferno's pools grow twice as fast
                };
                r.SeatBonus = (round, seat) => seat == 1 ? round : 0;   // Inferno: +1 gold a round on top of the last
                r.Forbid = (p, a) => p.Index == 1 && p.Round < 8 && a.Kind == TurnActionKind.Buy && a.Unit != null && a.Unit.Tier >= 4 ? "no Pit Fiends or Devils before round 8" : null;
                r.CalendarNote = round => null;
                foreach (var (id, amount) in new[] { ("save5", 5), ("save10", 10), ("saveall", 0) })
                {
                    int amt = amount;
                    r.Actions.Add(new MapAction
                    {
                        Id = id, Seat = 0, Art = "BuildingArt/Mages Mages Guild",
                        Label = amt > 0 ? $"Vault: save {amt} gold" : "Vault: save everything",
                        Description = $"Gold in the vault stays there and pays 10% a round. {SpellGold} gold casts the spell and wins the map.",
                        Cost = p => amt,   // "everything" moves the gold itself
                        Blocked = p => (amt > 0 ? p.Gold >= amt : p.Gold > 0) ? null : "not enough gold",
                        Apply = (p, round) => { if (amt > 0) p.MapCounter += amt; else { p.MapCounter += p.Gold; p.Gold = 0; } },
                    });
                }
            };
            Camp(m, 2, "Shieldbearer", "Flail Swinger", "Nomad Outriders");
            Field(m, 3, "Mire");
            Items(m, 4, "Golden Goose", "Talisman of Resolve", "Whetstone");
            Event(m, 5, BonusGold);
            Merchant(m, 6, "Golden Compass", "Tree of Plenty", "Mystic Watch");
            Field(m, 7, "Drill");
            Items(m, 8, "Gold Pile", "Caltrops", "Elven Bread");
            Event(m, 9, BonusGold);
            Camp(m, 10, "Dwarven Ballista", "Dwarven Chain Shooter", "Siege Breaker");
            Field(m, 11, "Cursed Ground");
            Items(m, 12, "Gold Pouch", "Amulet of Warding", "Cornucopia");
            Event(m, 13, ClearanceDay);
            Merchant(m, 14, "Cornucopia", "Sun Banner", "Golden Fleece");
            Field(m, 15, "Fresh Recruits");
            Items(m, 16, "Great Attractor", "Tower Shield", "Great Attractor");
            Event(m, 17, MarketDay);
            Camp(m, 18, "Steel Golem", "Fire Elemental", "Hill Giant");
            Event(m, 19, BonusGold);
            Items(m, 20, "Gold Mountain", "Shroud of Turin", "Terracotta Army");

            Say(m, StoryWhen.Intro, "Archmagus Solenne", "Fire under the hills, under the swamps, under the tunnels. Inferno is rising, and no army of ours can match it.");
            Say(m, StoryWhen.Intro, "Conductor Maleth", "Match us? Every round our gates open wider, and every round there are more of us. Stall all you like, mage.");
            Say(m, StoryWhen.Intro, "Archmagus Solenne", $"I don't need to beat you. I need {SpellGold} gold for one spell that seals the gates. Every coin in the vault earns 10% a round, if I can survive {SpellLosses} defeats first.");
            Say(m, StoryWhen.FirstWin, "Conductor Maleth", "One door held. We have thousands.");
            Say(m, StoryWhen.FirstLoss, "Archmagus Solenne", "They're weak early and strong late. Save while they're small, and sell what I don't need on the selling days.");
            Say(m, StoryWhen.Round, "Conductor Maleth", "The Pit Fiends are through. The Devils follow.", 8);
            Say(m, StoryWhen.Victory, "Archmagus Solenne", "The spell is cast! The gates are sealed... for now. Warn the other realms: this was only one of their doors.");
            Say(m, StoryWhen.Victory, "Conductor Maleth", "Sealed? Then we simply dig another door.");
            Say(m, StoryWhen.Defeat, "Conductor Maleth", "Six times broken, mage. Your vault will make a fine tribute.");
            return m;
        }

        static CampaignMap Dungeon1()
        {
            var m = Map("Dungeon", 1, "The heist", "Dungeon", "Tunneller Grix", "Mages", "Brewmaster Kael",
                "The Mages are rich: every time one of your units retreats, it steals 1 gold from them. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Extras = new[] { Extras.Tunnels }, Units = new[] { "Troglodyte", "Troglodyte", "Harpy" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Stone Golem", "Stone Golem" } };
            m.EnemySpend = 0.5;   // campaign doc: hoards, spending only about half of what it earns
            m.Prefer = new[] { "Stone Golem", "Alchemist" };
            m.Rules = r =>
            {
                var start = r.Setup;
                r.Setup = p => { start(p); if (p.Index == 1) p.Gold += 30; };   // 30 gold in the bank
                r.AfterFightSeen = (p, f) =>
                {
                    if (p.Index != 0 || p.Rival == null) return;
                    int retreats = f.Events.Count(e => e.Type == Combat.FightEventType.Retreated && e.Actor != null && e.Actor.Side == 0);
                    int stolen = Math.Min(retreats, p.Rival.Gold);
                    p.Gold += stolen;
                    p.Rival.Gold -= stolen;
                };
            };
            Camp(m, 2, "Shieldbearer", "Gargoyle", "Shieldbearer");
            Field(m, 3, "Open Plains");
            Items(m, 4, "Smoke Bombs", "Tree of Plenty", "Tree of Plenty");
            Event(m, 5, Sooner(2));
            Merchant(m, 6, "Talisman of Resolve", "Whetstone", "Mystic Watch");
            Field(m, 7, "Drill");
            Items(m, 8, "Gold Pile", "Dragonbane", "Gold Pile");
            Event(m, 9, MarketDay);
            Camp(m, 10, "Siege Breaker", "Inquisitor", "Battle Mage");
            Field(m, 11, "Cursed Ground");
            Items(m, 12, "Golden Fleece", "Sun Banner", "Gold Pouch");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Gold Pouch", "Ironshield", "Watchtower");
            Field(m, 15, "Narrow Pass");

            Say(m, StoryWhen.Intro, "Tunneller Grix", "The Mages sit on piles of gold up there. Every time one of my lads slips away from a fight, he takes a coin with him.");
            Say(m, StoryWhen.Intro, "Brewmaster Kael", "Thieves in my laboratory? My Golems will grind you into powder.");
            Say(m, StoryWhen.Intro, "Tunneller Grix", "A unit can only retreat while someone else holds the table. Keep a sturdy one up front and let the Troglodytes slip in and out.");
            Say(m, StoryWhen.FirstWin, "Brewmaster Kael", "My gold! Guards! More Golems!");
            Say(m, StoryWhen.FirstLoss, "Tunneller Grix", "Their buffs are strong. Steal those too: a Harpy Hag's Steal takes a buff for itself.");
            Say(m, StoryWhen.Victory, "Brewmaster Kael", "Take the gold and go! Something down below keeps shaking my shelves... not you, I hope.");
            Say(m, StoryWhen.Victory, "Tunneller Grix", "Not us. Something deeper. Back home, lads, and quickly.");
            Say(m, StoryWhen.Defeat, "Brewmaster Kael", "Pocket that, little thief: a Golem's fist.");
            return m;
        }

        static CampaignMap Dungeon2()
        {
            var m = Map("Dungeon", 2, "Tight tunnels", "Dungeon", "Nightblade Ysra", "Undead", "Witch King",
                "Only three cards fit on each side's table: when yours is full, your back card attacks instead of a new one coming in. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 6;
            m.YouStart = new SideStart { Buildings = new[] { 2, 4 }, Units = new[] { "Minotaur", "Harpy", "Harpy" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 3 }, Units = new[] { "Skeleton", "Skeleton", "Skeleton", "Wight", "Wight", "Wight", "Wight" } };
            m.Prefer = new[] { "Wight" };   // campaign doc: fewer, bigger cards; finishes each Horde stack
            m.Rules = r =>
            {
                var start = r.Setup;
                r.Setup = p => { if (p.Index == 1) p.ApplyFree(TurnAction.BuildFaction(1)); start(p); };   // Pairing I
                r.Bonus = (p, b) => b.TableLimit = 3;
            };
            Camp(m, 2, "Nomad Outriders", "Flail Swinger", "Flail Swinger");
            Field(m, 3, "Cursed Ground");
            Items(m, 4, "Whetstone", "Talisman of Resolve", "Whetstone");
            Event(m, 5, ClearanceDay);
            Merchant(m, 6, "Smoke Bombs", "Golden Goose", "Elven Bread");
            Field(m, 7, "Fog");
            Items(m, 8, "Dragonbane", "Scroll of Attack", "Elven Bread");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Plague Bearer", "Dwarven Chain Shooter", "Inquisitor");
            Field(m, 11, "Drill");
            Items(m, 12, "Cornucopia", "Golden Fleece", "Watchtower");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Big Axe", "Tower Shield", "Gold Pouch");
            Field(m, 15, "Mire");

            Say(m, StoryWhen.Intro, "Nightblade Ysra", "The dead have found our tunnels. Down here there's room for three on each side, and no more.");
            Say(m, StoryWhen.Intro, "Witch King", "Three cards? My hordes fit three to a card. You'll find the tunnels very crowded, dark elf.");
            Say(m, StoryWhen.Intro, "Nightblade Ysra", "When our table is full, the card at the back strikes instead of a new one coming in. Minotaurs hold the line; strikers slip in and out.");
            Say(m, StoryWhen.FirstWin, "Witch King", "A narrow victory, in a narrow place.");
            Say(m, StoryWhen.FirstLoss, "Nightblade Ysra", "Quality beats numbers here. A retreat frees a place for a fresh striker.");
            Say(m, StoryWhen.Victory, "Witch King", "The tunnels are yours. But listen: beneath even your deepest halls, something is knocking.");
            Say(m, StoryWhen.Victory, "Nightblade Ysra", "We hear it too. And it is getting louder.");
            Say(m, StoryWhen.Defeat, "Witch King", "The tunnels make such fine tombs.");
            return m;
        }

        static CampaignMap Dungeon3()
        {
            var m = Map("Dungeon", 3, "The maze", "Dungeon", "Mazewarden Torvak", "Inferno", "Pyromancer Vesh",
                "Inferno breaks in from the deep with a far bigger army, but the maze splits it into three groups: beat all three, with no healing between. First to 10.");
            m.Built = true;
            m.PointsToWin = 10;
            m.StartRound = 7;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Extras = new[] { Extras.Tunnels }, Units = new[] { "Troglodyte", "Troglodyte", "Harpy", "Harpy", "Minotaur" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Units = new[] { "Imp", "Imp", "Imp", "Imp", "Imp", "Imp", "Gog", "Gog", "Gog", "Houndmaster", "Houndmaster" } };
            m.Prefer = new[] { "Imp", "Gog" };   // campaign doc: as many units as it can buy, so no group is small
            m.Rules = r =>
            {
                r.Bonus = (p, b) => { if (p.Index == 1) b.Waves = 3; };
                r.Forbid = (p, a) => p.Index == 1 && p.Round < 10 && a.Kind == TurnActionKind.Buy && a.Unit != null && a.Unit.Tier == 5 ? "no saving for Devils before round 10" : null;
            };
            Camp(m, 2, "Flail Swinger", "Gargoyle", "Fire Mephit");
            Field(m, 3, "Narrow Pass");
            Items(m, 4, "Talisman of Resolve", "Golden Compass", "Tree of Plenty");
            Event(m, 5, AllTick);
            Merchant(m, 6, "Tree of Plenty", "Smoke Bombs", "Mystic Watch");
            Field(m, 7, "Drill");
            Items(m, 8, "Elven Bread", "Caltrops", "Mystic Watch");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Siege Breaker", "Dwarven Ballista", "Plague Bearer");
            Field(m, 11, "Cursed Ground");
            Items(m, 12, "Amulet of Warding", "Sun Banner", "Watchtower");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Tower Shield", "Ironshield", "Cornucopia");
            Field(m, 15, "Mire");
            Items(m, 16, "Big Axe", "Great Attractor", "Arcane Focus");
            Event(m, 17, BonusGold);
            Camp(m, 18, "Fire Elemental", "Medusa", "Fire Elemental");
            Event(m, 19, Sooner(5));
            Items(m, 20, "Gold Mountain", "Spear of Damocles", "Spear of Damocles");

            Say(m, StoryWhen.Intro, "Mazewarden Torvak", "The knocking has stopped. Now the deep tunnels are burning: Inferno has broken through beneath us.");
            Say(m, StoryWhen.Intro, "Pyromancer Vesh", "Your little maze is kindling, Mazewarden. We'll pour through it like fire through dry grass.");
            Say(m, StoryWhen.Intro, "Mazewarden Torvak", "Pour away. The maze splits any army into three, and we meet each group in turn, with no rest between. Save some strikers for the later groups.");
            Say(m, StoryWhen.FirstWin, "Pyromancer Vesh", "Three groups, and you beat them all? Then we'll send four.");
            Say(m, StoryWhen.FirstLoss, "Mazewarden Torvak", "We spent ourselves on the first group. Retreat keeps strikers fresh, and Burn carries from one group to the next: resist it.");
            Say(m, StoryWhen.Victory, "Pyromancer Vesh", "The maze swallowed us... Fine. We go up instead, through the swamps and the forests. Civilisation burns brighter anyway.");
            Say(m, StoryWhen.Victory, "Mazewarden Torvak", "Seal the deep gates. And send word up top: Inferno is coming for everyone.");
            Say(m, StoryWhen.Defeat, "Pyromancer Vesh", "Lost in your own maze, Mazewarden. How fitting.");
            return m;
        }

        /// <summary>Fortress 2: fights an egg must survive to hatch (campaign plan: a first value).</summary>
        public const int EggFights = 3;

        // ================================================================ Inferno: rising from the deep

        static CampaignMap Inferno1()
        {
            var m = Map("Inferno", 1, "Out of the earth", "Inferno", "Gatewarden Azkal", "Dungeon", "Tunneller Grix",
                "Rise from the deep through Dungeon and the Undead, both at once. Each round the swarm grows the pool you choose. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;   // head start 22, them 29 together (Starting positions)
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Extras = new[] { Extras.BrimstoneVents }, Units = new[] { "Imp", "Imp", "Imp", "Imp" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Troglodyte", "Troglodyte", "Harpy" } };
            // they share one plan: Dungeon buys the front, up to Minotaurs, and the Undead buy Wights and Liches to fight behind it
            m.Prefer = new[] { "Minotaur" };
            m.Allies.Add(new CampaignMap.AllySpec { Faction = "Undead", Hero = "The Grafter", Prefer = new[] { "Wight", "Lich" },
                Start = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Skeleton", "Skeleton", "Skeleton", "Skeleton" } } });
            m.Rules = r =>
            {
                r.SeatScale = seat => seat == 0 ? 1.75 : 1;            // you get 1.75 times the usual income (user, 2 Jan evening; was 1.5)
                r.CycleDelta = (p, tier) => p.Index == 0 ? 1000 : 0;   // your pools don't grow by themselves: the swarm's ticks replace it
                r.BeforeFight = p => p.Index == 0 && p.SwarmRound != p.Round ? "Choose a tier for the swarm first: tap one of the Swarm tiles in the Build screen." : null;
                for (int t = 1; t <= 5; t++)
                {
                    int tier = t;
                    r.Actions.Add(new MapAction
                    {
                        Id = "swarm" + tier, Seat = 0, Label = $"Swarm: tier {tier}", Art = "Imp",
                        Description = $"The swarm adds ticks to your tier {tier} pool: 5 at first, 1 fewer each time you choose it (at least 1). A tier {tier} unit is {tier + 1} ticks. One tier a round; your pools don't grow by themselves here.",
                        Blocked = p => p.SwarmRound == p.Round ? "the swarm has grown this round" : null,
                        Apply = (p, round) => p.FeedSwarm(tier, round),
                    });
                }
            };
            Camp(m, 2, "Fire Mephit", "Flail Swinger", "Shieldbearer");
            AllyCamp(m, 2, 1, "Field Surgeon");
            Field(m, 3, "Cursed Ground");
            Items(m, 4, "Tree of Plenty", "Whetstone", "Whetstone");
            AllyItems(m, 4, 1, "Tree of Plenty");
            Event(m, 5, BonusGold);
            Merchant(m, 6, "Golden Compass", "Mystic Watch", "Smoke Bombs");
            Field(m, 7, "Fog");
            Items(m, 8, "Elven Bread", "Dragonbane", "Mystic Watch");
            AllyItems(m, 8, 1, "Gold Pile");
            Event(m, 9, AllTick);
            Camp(m, 10, "Battle Mage", "Dwarven Chain Shooter", "Dwarven Ballista");
            AllyCamp(m, 10, 1, "Siege Breaker");
            Field(m, 11, "Drill");
            Items(m, 12, "Watchtower", "Cornucopia", "Golden Fleece");
            AllyItems(m, 12, 1, "Watchtower");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Great Attractor", "Getafixian Potion", "Golden Fleece");
            Field(m, 15, "River Ford");

            Say(m, StoryWhen.Intro, "Gatewarden Azkal", "Up. Always up. The deep has held the fire long enough, and only the tunnel folk and their dead stand between us and the sky.");
            Say(m, StoryWhen.Intro, "Tunneller Grix", "Demons in my tunnels! Grafter, your dead hold the back. My Minotaurs hold the front.");
            Say(m, StoryWhen.Intro, "The Grafter", "Fresh parts, climbing up to meet me. How very thoughtful.");
            Say(m, StoryWhen.Intro, "Gatewarden Azkal", "Two armies, one wall of bodies. Our broods don't grow by themselves down here: each round I choose which pool the swarm feeds.");
            Say(m, StoryWhen.FirstWin, "Tunneller Grix", "They're through the first gallery! Fall back to the bone halls!");
            Say(m, StoryWhen.FirstLoss, "Gatewarden Azkal", "Their Minotaurs hold while the dead strike from behind them. Burn the front, then the back.");
            Say(m, StoryWhen.Round, "The Grafter", "My Liches are awake. Let's see how demons take to a little necromancy.", 8);
            Say(m, StoryWhen.Victory, "Gatewarden Azkal", "The deep is ours. Now the surface: the swamp folk and the Orc clans live at its edge.");
            Say(m, StoryWhen.Victory, "Tunneller Grix", "Go, then. Go up. The sun will find you soon enough.");
            Say(m, StoryWhen.Defeat, "Tunneller Grix", "Back into the dark with you, and stay there.");
            return m;
        }

        static CampaignMap Inferno2()
        {
            var m = Map("Inferno", 2, "The outskirts", "Inferno", "Pyromancer Vesh", "Fortress", "Bogwitch Tazma",
                "Fortress and the Orcs together, at the edge of civilisation. After every fight you burn one of their buildings. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 6;   // head start 37, them 68 together (Starting positions)
            m.YouStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Imp", "Imp", "Imp", "Imp", "Gog", "Houndmaster" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Extras = new[] { Extras.ScarPit }, Units = new[] { "Gnoll", "Gnoll" } };
            m.Allies.Add(new CampaignMap.AllySpec { Faction = "Orcs", Hero = "Bob", Start = new SideStart { Buildings = new[] { 2, 3, 4 }, Units = new[] { "Grunt", "Grunt" } } });
            m.EnemySpend = 0.85;   // plenty of buildings and few units; each keeps a little gold back
            string[] enemies = { "Fortress", "Orcs" };
            PlayerState Target(PlayerState you, int k) => k == 0 ? you.Rival : k <= you.RivalAllies.Count ? you.RivalAllies[k - 1] : null;
            m.Rules = r =>
            {
                // scorched earth: after every fight, win or lose, you burn one of their buildings (MapInts[12]: a burn to make)
                r.AfterFight = (p, outcome, round) => { if (p.Index == 0 && p.AllyNumber == 0) p.MapInts[12] = 1; };
                r.BeforeFight = p => p.Index == 0 && p.MapInts[12] > 0 && Enumerable.Range(0, 2).Any(k => Target(p, k) is PlayerState t && t.Tiers.Any(t.HasBuilding))
                    ? "Burn one of their buildings first: tap one of the Burn tiles in the Build screen." : null;
                for (int k = 0; k < enemies.Length; k++)
                    for (int tier = 1; tier <= 5; tier++)
                    {
                        int kk = k, t = tier;
                        r.Actions.Add(new MapAction
                        {
                            Id = $"burn{kk}{t}", Seat = 0, Label = $"Burn: {enemies[kk]} tier {t}", Art = "BuildingArt/Inferno Unique",
                            Description = $"Burn down the {enemies[kk]} tier {t} building (and its upgrade building). They keep their units, and can rebuild it at full price; its pool stops growing until they do.",
                            Blocked = p => p.MapInts[12] <= 0 ? "burn one after each fight" : Target(p, kk) is PlayerState e && e.HasBuilding(t) ? null : "not built",
                            Apply = (p, round) => { Target(p, kk)?.BurnBuilding(t); p.MapInts[12] = 0; },
                        });
                    }
            };
            Camp(m, 2, "Fire Mephit", "Gargoyle", "Hedge Witch");
            AllyCamp(m, 2, 1, "Nomad Outriders");
            Field(m, 3, "Marsh");
            Items(m, 4, "Tree of Plenty", "Golden Compass", "Hexing Charm");
            AllyItems(m, 4, 1, "Golden Compass");
            Event(m, 5, Sooner(2));
            Merchant(m, 6, "Golden Goose", "Scroll of Attack", "Talisman of Resolve");
            Field(m, 7, "Old Forest");
            Items(m, 8, "Dragonbane", "Mystic Watch", "Elven Bread");
            AllyItems(m, 8, 1, "Gold Pile");
            Event(m, 9, Loses(3));
            Camp(m, 10, "Plague Bearer", "Witch Doctor", "Basilisk");
            AllyCamp(m, 10, 1, "Siege Breaker");
            Field(m, 11, "Open Plains");
            Items(m, 12, "Gold Pouch", "Cornucopia", "Amulet of Warding");
            AllyItems(m, 12, 1, "Gold Pouch");
            Event(m, 13, Loses(4));
            Merchant(m, 14, "Tower Shield", "Great Attractor", "Golden Fleece");
            Field(m, 15, "Narrow Pass");

            Say(m, StoryWhen.Intro, "Pyromancer Vesh", "The surface, at last. The swamp folk and the Orc clans live out here on the edges, where nobody will come to help them.");
            Say(m, StoryWhen.Intro, "Bogwitch Tazma", "Bob! The fire-witch is out of the ground. Your clans, my swamp: together, or we both burn.");
            Say(m, StoryWhen.Intro, "Bob", "Bob rebuilds anything! Burn it, Bob builds it again. Cheaper, too.");
            Say(m, StoryWhen.Intro, "Pyromancer Vesh", "Then I'll burn faster than he builds. After every fight, one of their buildings goes up in flames. Its pool stays, but it stops growing until they rebuild.");
            Say(m, StoryWhen.FirstWin, "Bogwitch Tazma", "The mud holds. Keep the gates shut, Bob!");
            Say(m, StoryWhen.FirstLoss, "Pyromancer Vesh", "Burn what they are about to use: a building whose pool is full, or the one their best units come from.");
            Say(m, StoryWhen.Round, "Bob", "Bob's riders don't need buildings! Bob's riders need something to hit!", 7);
            Say(m, StoryWhen.Victory, "Pyromancer Vesh", "The edges are ash. Now the heart of it: the duke, the Silverwood and the Mages' towers.");
            Say(m, StoryWhen.Victory, "Bogwitch Tazma", "Run, Bob. Warn the duke. The fire is coming for all of them.");
            Say(m, StoryWhen.Defeat, "Bob", "Told you! Bob always builds it back!");
            return m;
        }

        static CampaignMap Fortress3()
        {
            var m = Map("Fortress", 3, "Two fronts", "Fortress", "Warlord Gorrak", "Inferno", "Gatewarden Azkal",
                "Inferno attacks from two sides at once. Split your army in two even halves: hold both fronts to score. First to 10.");
            m.Built = true;
            m.PointsToWin = 10;
            m.StartRound = 7;   // head start 52 and 49 (Starting positions)
            m.YouStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Units = new[] { "Gnoll", "Gnoll", "Lizardman", "Lizardman", "Serpent Fly", "Serpent Fly" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3 }, Units = new[] { "Imp", "Imp", "Imp", "Imp", "Gog", "Gog", "Houndmaster", "Houndmaster" } };
            m.Rules = r =>
            {
                r.TwoFronts = true;
                // a first number (the sim, 2 Jan, 200 games): with even gold you won 100% (Hard AI and Expert in your seat); Inferno
                // +4 a round gave 65% / 93%, +6 gives 35% / 78%, +8 8% / 31%
                r.SeatBonus = (round, seat) => seat == 1 ? 6 : 0;
                r.BeforeFight = p => p.Index == 0 && p.SecondFront != null ? Fronts.Check(p.Army, p.SecondFront) : null;
            };
            Camp(m, 2, "Shieldbearer", "Flail Swinger", "Fire Mephit");
            Field(m, 3, "River Ford");
            Items(m, 4, "Talisman of Resolve", "Tree of Plenty", "Talisman of Resolve");
            Event(m, 5, AllTick);
            Merchant(m, 6, "Smoke Bombs", "Golden Goose", "Caltrops");
            Field(m, 7, "Cursed Ground");
            Items(m, 8, "Scroll of Attack", "Mystic Watch", "Caltrops");
            Event(m, 9, Sooner(2));
            Camp(m, 10, "Dwarven Ballista", "Siege Breaker", "Witch Doctor");
            Field(m, 11, "Open Plains");
            Items(m, 12, "Holy Water", "Sun Banner", "Cornucopia");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Ironshield", "Watchtower", "Dragonbane");
            Field(m, 15, "Mire");
            Items(m, 16, "Getafixian Potion", "Great Attractor", "Golden Helm");
            Event(m, 17, ClearanceDay);
            Camp(m, 18, "Steel Golem", "Wyvern", "Medusa");
            Event(m, 19, AllTick);
            Items(m, 20, "Terracotta Army", "Shroud of Turin", "Shroud of Turin");

            Say(m, StoryWhen.Intro, "Gatewarden Azkal", "The swamp folk guard one causeway well. How many do they guard at once, I wonder? My gates open east and west.");
            Say(m, StoryWhen.Intro, "Warlord Gorrak", "Fire on both banks. Split the warband: every fight, half of us holds the east causeway and half the west.");
            Say(m, StoryWhen.Intro, "Warlord Gorrak", "Hold both and they break. Lose both and the swamp is theirs. One each buys nobody anything. And keep the halves even: the Gatewarden hits the thin one.");
            Say(m, StoryWhen.FirstWin, "Gatewarden Azkal", "Both fronts held? Then I will open more gates.");
            Say(m, StoryWhen.FirstLoss, "Warlord Gorrak", "They broke through on both banks. Each front needs a wall and a blade: Gorgons in front, Flies and Hydras behind, on both sides.");
            Say(m, StoryWhen.Round, "Gatewarden Azkal", "My Pit Fiends are through. Each one calls an Imp out of the fire, on both fronts.", 8);
            Say(m, StoryWhen.Victory, "Gatewarden Azkal", "Keep your mud, then. The swamp was only the edge of it. The deep is rising everywhere.");
            Say(m, StoryWhen.Victory, "Warlord Gorrak", "Let it rise. Send word to the Mages and the tunnel folk: the fire came for us too.");
            Say(m, StoryWhen.Defeat, "Gatewarden Azkal", "Both banks burn. The swamp is ours, and the way north is open.");
            return m;
        }

        static CampaignMap Fortress2()
        {
            var m = Map("Fortress", 2, "Guard the nest", "Fortress", "Bogwitch Tazma", "Dungeon", "Nightblade Ysra",
                "Two Hydra eggs: each that survives 3 fights hatches into a free Hydra, and the Dungeon's Harpies go for them. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;
            var egg = new UnitDef("Hydra Egg", "Fortress", 1, false, 0, 0, 5, new[] { "Egg" });
            m.Special["Hydra Egg"] = egg;
            m.YouStart = new SideStart { Buildings = new[] { 4 }, Units = new[] { "Hydra Egg", "Hydra Egg", "Gnoll", "Gnoll", "Gorgon" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Harpy", "Harpy", "Troglodyte", "Troglodyte" } };
            m.AlterFaction = (f, seat) => seat == 1 ? CampaignMap.Altered(f, u =>
                u.Name == "Harpy" || u.Name == "Harpy Hag" ? (u.Name, u.Keywords.Concat(new[] { "Egg Thief" }).ToArray()) : ((string, string[])?)null) : null;
            m.Art["Harpy"] = ("Roc", null);          // A6: the Egg Thieves look like Rocs
            m.Art["Harpy Hag"] = ("Roc", "#d0b0ff");
            m.Prefer = new[] { "Harpy", "Harpy Hag" };   // campaign doc: fliers first, then saves for Manticores
            m.Rules = r =>
            {
                // eggs that survive a fight make progress; EggFights survived fights hatch one into a free Hydra (per egg, in MapCounter)
                r.AfterFightSeen = (p, f) =>
                {
                    if (p.Index != 0) return;
                    int eggs = p.Army.Count(u => u.Egg);
                    int died = f.Events.Count(e => e.Type == Combat.FightEventType.Death && e.Actor != null && e.Actor.Side == 0 && e.Actor.Def.Egg);
                    int first = p.MapCounter & 0xF, second = (p.MapCounter >> 4) & 0xF;
                    int surviving = Math.Max(0, eggs - died);
                    if (eggs >= 1 && surviving >= 1) first++;           // the nearer egg first
                    if (eggs >= 2 && surviving >= 2) second++;
                    var hydra = p.Faction.Units.FirstOrDefault(u => u.Name == "Hydra");
                    while (first >= EggFights && hydra != null && p.Army.Any(u => u.Egg)) { p.ReplaceInArmy(p.Army.First(u => u.Egg), hydra); first = second; second = 0; }
                    p.MapCounter = (first & 0xF) | ((second & 0xF) << 4);
                };
                r.Forbid = ForbidSellingSpecial(null);
                r.CalendarNote = null;
            };
            Camp(m, 2, "Shieldbearer", "Field Surgeon", "Gargoyle");
            Field(m, 3, "Mire");
            Items(m, 4, "Smoke Bombs", "Golden Goose", "Tree of Plenty");
            Event(m, 5, AllTick);
            Merchant(m, 6, "Caltrops", "Tree of Plenty", "Talisman of Resolve");
            Field(m, 7, "Fresh Recruits");
            Items(m, 8, "Elven Bread", "Gold Pile", "Dragonbane");
            Event(m, 9, MarketDay);
            Camp(m, 10, "Dwarven Ballista", "Witch Doctor", "Siege Breaker");
            Field(m, 11, "Open Plains");
            Items(m, 12, "Watchtower", "Amulet of Warding", "Sun Banner");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Tower Shield", "Holy Water", "Dragonbane");
            Field(m, 15, "Fog");

            Say(m, StoryWhen.Intro, "Bogwitch Tazma", "The Hydra eggs are close to hatching, and Dungeon fliers have been circling the nest all week.");
            Say(m, StoryWhen.Intro, "Nightblade Ysra", "A Hydra hatchling fetches a fortune below ground. My Harpies will take them, shells and all.");
            Say(m, StoryWhen.Intro, "Bogwitch Tazma", "Eggs can't fight, but they can survive. After three fights an egg hatches into a Hydra. Harpies go for the eggs first unless a Taunt unit draws them off: that's what Gorgons are for.");
            Say(m, StoryWhen.FirstWin, "Nightblade Ysra", "Tough little nest. We'll come back with more wings.");
            Say(m, StoryWhen.FirstLoss, "Bogwitch Tazma", "An egg that breaks isn't gone, it just doesn't grow this round. Keep a Taunt unit on the table, or shoot the Harpies down.");
            Say(m, StoryWhen.Victory, "Nightblade Ysra", "Empty talons... Back to the tunnels. And don't go deeper than the third level: something is down there.");
            Say(m, StoryWhen.Victory, "Bogwitch Tazma", "Whatever it is, it had better stay down there.");
            Say(m, StoryWhen.Defeat, "Nightblade Ysra", "An omelette for the Dungeon tonight.");
            return m;
        }

        static CampaignMap Fortress1()
        {
            var m = Map("Fortress", 1, "Holding the swamp", "Fortress", "Flykeeper Ossa", "Orcs", "Oluk the Bloodshaman",
                "Orcs start ahead and grow with every win. You earn much more: win one fight quickly, then outlast them. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;
            // 2 Jan: Fortress's economy building is the Den of Thieves now (the Toll Causeway became the Elves' Tree of Learning);
            // its 1 more gold after a loss stays on this map as the swamp's tolls
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Extras = new[] { Extras.DenOfThieves }, Units = new[] { "Gnoll", "Gnoll" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2 }, Upgrades = new[] { 1 }, Units = new[] { "Berserker", "Berserker", "Wolf Rider", "Wolf Rider" } };
            m.Prefer = new[] { "Berserker", "Wolf Rider" };   // campaign doc: everything into the army now
            m.Rules = r =>
            {
                r.SeatBonus = (round, seat) => seat == 0 ? 6 : -1;   // the Orcs 1 gold less a round (user, 2 Jan evening); your much higher income (a first value: 3, then 6 after the counted-round gold; the sim, 2 Jan: 3 gave 1% / 2%, 6 gives 69% / 47%)
                r.AfterFight = (p, outcome, round) =>
                {
                    if (p.Index == 1 && outcome > 0) p.Gold += 3;   // the Orcs grow with every win
                    if (p.Index == 0 && outcome < 0) p.Gold += 1;   // the swamp's tolls: 1 more after a fight you lose
                };
                r.Forbid = (p, a) => p.Index != 1 ? null
                    : a.Kind == TurnActionKind.BuildExtra && (Extras.Named(a.Extra)?.FactionEconomy ?? false) ? "no economy: everything into the army"
                    : p.Round < 10 && a.Kind == TurnActionKind.Buy && (a.Unit?.Name == "Cave Troll" || a.Unit?.Name == "Mountain Troll") ? "no Trolls before round 10" : null;
            };
            Camp(m, 2, "Hedge Witch", "Flail Swinger", "Nomad Outriders");
            Field(m, 3, "Marsh");
            Items(m, 4, "Hexing Charm", "Tree of Plenty", "Whetstone");
            Event(m, 5, BonusGold);
            Merchant(m, 6, "Elven Bread", "Golden Compass", "Whetstone");
            Field(m, 7, "Mire");
            Items(m, 8, "Caltrops", "Mystic Watch", "Scroll of Attack");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Inquisitor", "Basilisk", "Dwarven Chain Shooter");
            Field(m, 11, "Fresh Recruits");
            Items(m, 12, "Golden Fleece", "Watchtower", "Golden Fleece");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Tower Shield", "Ironshield", "Dragonbane");
            Field(m, 15, "Open Plains");

            Say(m, StoryWhen.Intro, "Oluk the Bloodshaman", "The swamp folk hide behind their mud. Hit them now, before they grow fat on their tolls!");
            Say(m, StoryWhen.Intro, "Flykeeper Ossa", "They come strong and fast, and every win makes them richer. Win one fight quickly, before they run away with it.");
            Say(m, StoryWhen.Intro, "Flykeeper Ossa", "The swamp is on our side: its tolls pay us more after a loss, and the Marsh and the Mire slow their riders. Hold on, and they fade.");
            Say(m, StoryWhen.FirstWin, "Oluk the Bloodshaman", "The mud bites back! Again, lads, harder!");
            Say(m, StoryWhen.FirstLoss, "Flykeeper Ossa", "Their Berserkers hit hard early. Weak takes the sting out: my flies, a Hedge Witch, a Hexing Charm.");
            Say(m, StoryWhen.Victory, "Oluk the Bloodshaman", "The swamp swallowed my warband... Back to the hills!");
            Say(m, StoryWhen.Victory, "Flykeeper Ossa", "Good riddance. Now, about those Dungeon raiders in the nesting grounds...");
            Say(m, StoryWhen.Defeat, "Oluk the Bloodshaman", "The swamp is ours. The toll is paid in blood!");
            return m;
        }

        // ================================================================ Orcs (they find the dead rising in their last map)

        static CampaignMap Orcs1()
        {
            var m = Map("Orcs", 1, "Hired blades", "Orcs", "Oluk the Bloodshaman", "Orcs", "Grog",
                "Two clans, one Mercenary Guild: whatever you don't hire, Grog can. Your own pools grow slowly. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;
            m.YouStart = new SideStart { Extras = new[] { Extras.MercenaryGuild }, Units = new[] { "Grunt", "Grunt", "Hedge Witch" } };
            m.EnemyStart = new SideStart { Extras = new[] { Extras.MercenaryGuild }, Units = new[] { "Grunt", "Grunt", "Hedge Witch" } };
            m.Prefer = new[] { "Ogre", "Cave Troll" };   // campaign doc: grows its own tiers first, Ogres and then Trolls
            // user, 2 Jan: if the AI doesn't already, it hires at least one mercenary from the Guild every turn (the dearest it can afford)
            m.EnemyStep = turn =>
            {
                if (!Orcs1HireEveryTurn) return;
                var hire = turn.LegalActions().Where(a => a.Kind == TurnActionKind.GuildHire && turn.CanApply(a)).OrderByDescending(a => a.Unit.Cost).FirstOrDefault();
                if (hire != null) turn.Apply(hire);
            };
            m.Rules = r =>
            {
                // campaign doc + R7: one Guild row for both clans (the same draws; a hire leaves both rows), no slot markup;
                // you choose first; at the camps the rival gets the mercenary you leave
                var start = r.Setup;
                r.Setup = p => { p.SeedGuild(0x0C5C0DE5UL); start(p); };
                r.GuildAtCost = true;
                r.SeatBonus = (round, seat) => seat == 0 ? 1 : 0;   // user, 2 Jan evening: you get 1 more gold a round
                r.AfterApply = (p, a) =>
                {
                    if (p.Rival == null) return;
                    if (a.Kind == TurnActionKind.GuildHire) p.Rival.TakeFromGuild(a.Tier, a.Unit);
                    if (a.Kind == TurnActionKind.Hire && p.Rival.CampOffer != null) p.Rival.CampOffer = p.Rival.CampOffer.Where(u => u != a.Unit).ToArray();
                };
                r.CycleDelta = (p, tier) => p.Index == 0 ? 1 : 0;   // your pools grow one round slower
            };
            void BothCamp(int round, string a, string b) { var d = Day(m, round); d.Camp[0] = new[] { a, b }; d.Camp[1] = new[] { a, b }; }
            BothCamp(2, "Nomad Outriders", "Flail Swinger");
            Field(m, 3, "Fresh Recruits");
            Items(m, 4, "Golden Compass", "Golden Goose", "Tree of Plenty");
            Event(m, 5, Loses(1));
            Merchant(m, 6, "Whetstone", "Talisman of Resolve", "Mystic Watch");
            Field(m, 7, "Open Plains");
            Items(m, 8, "Gold Pile", "Elven Bread", "Elven Bread");
            Event(m, 9, MarketDay);
            BothCamp(10, "Dwarven Chain Shooter", "Siege Breaker");
            Field(m, 11, "Drill");
            Items(m, 12, "Gold Pouch", "Watchtower", "Watchtower");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Dragonbane", "Ironshield", "Cornucopia");
            Field(m, 15, "Marsh");

            Say(m, StoryWhen.Intro, "Grog", "Bloodshaman! The Guild is mine this season. Whatever you leave, I take.");
            Say(m, StoryWhen.Intro, "Oluk the Bloodshaman", "Then I'll leave you nothing worth taking. Our own warriors grow slowly this year: the Guild will have to fill our ranks.");
            Say(m, StoryWhen.Intro, "Oluk the Bloodshaman", "One row of blades for both clans. I choose first, but every hire I skip can end up in Grog's army.");
            Say(m, StoryWhen.FirstWin, "Grog", "Lucky blades! Next time I hire better ones.");
            Say(m, StoryWhen.FirstLoss, "Oluk the Bloodshaman", "His Ogres and Trolls grow from his own pools. Hire what breaks armour, and hire it before he does.");
            Say(m, StoryWhen.Round, "Grog", "The camp is open. Take your pick, shaman. I'll have the other.", 2);
            Say(m, StoryWhen.Victory, "Grog", "Fine, fine! The clans ride together, then. Bob says there's plunder in the tunnels.");
            Say(m, StoryWhen.Victory, "Oluk the Bloodshaman", "Then we ride for plunder. Tell Bob to bring sacks.");
            Say(m, StoryWhen.Defeat, "Grog", "Go home, shaman. The Guild knows who pays best.");
            return m;
        }

        static CampaignMap Orcs2()
        {
            var m = Map("Orcs", 2, "Plunder", "Orcs", "Bob", "Dungeon", "Mazewarden Torvak",
                "Raid the Dungeon's tunnels: 1 gold for every win, 1 more for each win in a row (up to 5); a loss resets it. First to 8.");
            m.Built = true;
            m.PointsToWin = 8;
            m.StartRound = 5;
            m.YouStart = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Wolf Rider", "Wolf Rider", "Grunt", "Grunt" } };
            m.EnemyStart = new SideStart { Extras = new[] { Extras.Bank, Extras.Tunnels }, Units = new[] { "Troglodyte", "Troglodyte", "Troglodyte" } };   // 2 Jan: the Dungeon's economy building is the Bank
            // the Loot Runners: Dungeon's Troglodytes carry sacks (Runner), drawn as Leprechauns (A4)
            m.AlterFaction = (f, seat) => seat == 1 ? CampaignMap.Altered(f, u => u.Name == "Troglodyte" ? (u.Name, u.Keywords.Concat(new[] { "Runner" }).ToArray()) : ((string, string[])?)null) : null;
            m.Art["Troglodyte"] = ("Leprechaun", null);
            m.Prefer = new[] { "Minotaur" };   // campaign doc: greedy, gold and Minotaurs first, a thin army until about round 7
            m.EnemyStep = turn => { if (turn.Player.MapCounter2 == 1) { StrongestArmy(turn); turn.Player.MapCounter2 = 2; } };
            m.Rules = r =>
            {
                r.AfterFight = (p, outcome, round) =>
                {
                    if (p.Index != 0) return;
                    if (outcome > 0) { p.MapCounter++; p.Gold += Math.Min(5, p.MapCounter); }
                    else if (outcome < 0) p.MapCounter = 0;
                    // playtest (user, 2 Jan): the first time you reach 5 wins in a row, Torvak gets 10 gold and spends the whole next
                    // round on the strongest army he can (once a game)
                    if (p.MapCounter >= 5 && p.Rival != null && p.Rival.MapCounter2 == 0) { p.Rival.Gold += 10; p.Rival.MapCounter2 = 1; }
                };
                // the sacks (Dungeon's MapCounter): one per Troglodyte; the first kill of each pays you 2 gold
                var start = r.Setup;
                r.Setup = p => { start(p); if (p.Index == 1) p.MapCounter = p.Army.Count(u => u.Name == "Troglodyte"); };
                r.AfterApply = (p, a) => { if (p.Index == 1 && a.Kind == TurnActionKind.Buy && a.Unit?.Name == "Troglodyte") p.MapCounter++; };
                r.AfterFightSeen = (p, f) =>
                {
                    if (p.Index != 0 || p.Rival == null) return;
                    int kills = f.Events.Count(e => e.Type == Combat.FightEventType.Death && e.Actor != null && e.Actor.Side == 1 && e.Actor.Def.Name == "Troglodyte");
                    int looted = Math.Min(kills, p.Rival.MapCounter);
                    p.Gold += 2 * looted;
                    p.Rival.MapCounter -= looted;
                };
                r.Forbid = (p, a) => p.Index == 1 && p.Round < 7 && p.Army.Count >= 5 && (a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Hire) && a.Unit?.Name != "Minotaur"
                    ? "a thin army until round 7" : null;
            };
            Camp(m, 2, "Nomad Outriders", "Gargoyle", "Flail Swinger");
            Field(m, 3, "Open Plains");
            Items(m, 4, "Whetstone", "Tree of Plenty", "Hexing Charm");
            Event(m, 5, Sooner(2));
            Merchant(m, 6, "Golden Compass", "Smoke Bombs", "Scroll of Attack");
            Field(m, 7, "Marsh");
            Items(m, 8, "Caltrops", "Mystic Watch", "Caltrops");
            Event(m, 9, AllTick);
            Camp(m, 10, "Basilisk", "Battle Mage", "Basilisk");
            Field(m, 11, "Narrow Pass");
            Items(m, 12, "Golden Fleece", "Gold Pouch", "Watchtower");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Ironshield", "Tower Shield", "Watchtower");
            Field(m, 15, "Fresh Recruits");

            Say(m, StoryWhen.Intro, "Bob", "The humans had walls. WALLS! But the tunnel folk have gold, and gold doesn't build walls.");
            Say(m, StoryWhen.Intro, "Mazewarden Torvak", "Orcs in my maze. How quaint. Every corridor down here ends at a Minotaur, little raider.");
            Say(m, StoryWhen.Intro, "Bob", "Every win, Bob gets gold. Every win in a row, MORE gold. Lose once, and Bob starts again from nothing. So nobody loses!");
            Say(m, StoryWhen.Intro, "Bob", "And their little runners carry sacks of gold! Catch one before it runs: two gold a sack, and each sack only once.");
            Say(m, StoryWhen.FirstWin, "Mazewarden Torvak", "One lucky corridor. The maze is long.");
            Say(m, StoryWhen.FirstLoss, "Bob", "Streak's gone! Riders first next time: hit them before the Minotaurs wake up.");
            Say(m, StoryWhen.Round, "Mazewarden Torvak", "The treasury has paid for my guards. Now the Minotaurs come for you.", 7);
            SayWhen(m, "Mazewarden Torvak", "Five in a row? Enough. We've emptied our own vaults to beat you: every coin goes into the army for this fight.",
                (you, them) => them.MapCounter2 == 1);
            Say(m, StoryWhen.Victory, "Mazewarden Torvak", "Take your gold, then. Something is moving in the deep tunnels below us, and it isn't mine.");
            Say(m, StoryWhen.Victory, "Bob", "Deep tunnels? Bob doesn't go deeper. Bob goes home, rich.");
            Say(m, StoryWhen.Defeat, "Mazewarden Torvak", "Lost in the maze, like all the others.");
            return m;
        }

        static CampaignMap Orcs3()
        {
            var m = Map("Orcs", 3, "Smash the graves", "Orcs", "Grog", "Undead", "The Grafter",
                "Strange graves in the Orc hills: each gravestone raises Skeletons. Smash the graves, not just the bones. First to 10.");
            m.Built = true;
            m.PointsToWin = 10;
            m.StartRound = 6;
            // campaign doc: a gravestone summons a Skeleton when it comes round, rests a turn, and is Fast; it can be attacked (6 health)
            m.Special["Gravestone"] = new UnitDef("Gravestone", "Undead", 1, false, 0, 0, 6, new[] { "Kennel Skeleton", "Fast" });
            m.Art["Gravestone"] = ("BuildingArt/Undead T1", "#b0b0c0");
            m.YouStart = new SideStart { Buildings = new[] { 3, 4 }, Units = new[] { "Grunt", "Grunt", "Grunt" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2 }, Units = new[] { "Gravestone", "Gravestone", "Gravestone", "Skeleton", "Skeleton", "Skeleton", "Skeleton", "Zombie", "Zombie" } };
            m.Prefer = new[] { "Skeleton", "Zombie" };   // campaign doc: keeps the graves covered, bodies first
            m.Rules = r =>
            {
                r.Forbid = (p, a) => p.Index == 1 && p.Round < 8 && a.Kind == TurnActionKind.Buy && (a.Unit?.Name == "Lich" || a.Unit?.Name == "Demilich") ? "no Liches before round 8" : null;
                r.Forbid = ForbidSellingSpecial(r.Forbid);
                // playtest (user, 2 Jan): after the first 8 rounds the graves raise Skeleton Warriors; to make up for it (and for the
                // raised Skeletons pairing up), the Undead get 1 gold less a round after round 6 and 2 less after round 10 (to tune)
                r.Bonus = (p, b) => { if (p.Index == 1 && p.Round > 8) b.SummonAs = new Dictionary<string, string> { ["Skeleton"] = "Skeleton Warrior" }; };
                // user, 2 Jan evening: and a flat 1 gold less every round on top
                r.SeatBonus = (round, seat) => seat != 1 ? 0 : -1 + (round > 10 ? -Orcs3GoldCut.late : round > 6 ? -Orcs3GoldCut.early : 0);
            };
            Camp(m, 2, "Flail Swinger", "Hedge Witch", "Fire Mephit");
            Field(m, 3, "Cursed Ground");
            Items(m, 4, "Golden Compass", "Whetstone", "Hexing Charm");
            Event(m, 5, Sooner(1));
            Merchant(m, 6, "Smoke Bombs", "Mystic Watch", "Talisman of Resolve");
            Field(m, 7, "Fog");
            Items(m, 8, "Elven Bread", "Scroll of Attack", "Mystic Watch");
            Event(m, 9, ClearanceDay);
            Camp(m, 10, "Battle Mage", "Plague Bearer", "Witch Doctor");
            Field(m, 11, "Drill");
            Items(m, 12, "Watchtower", "Cornucopia", "Golden Fleece");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Great Attractor", "Ironshield", "Dragonbane");
            Field(m, 15, "Open Plains");
            Items(m, 16, "Getafixian Potion", "Golden Helm", "Ironshield");
            Event(m, 17, BonusGold);
            Camp(m, 18, "Oliphaunt", "Chimera", "Chimera");
            Event(m, 19, Sooner(5));
            Items(m, 20, "Terracotta Army", "Spear of Damocles", "Shroud of Turin");

            Say(m, StoryWhen.Intro, "Grog", "Graves? In MY hills? Who's been burying things in Orc country?");
            Say(m, StoryWhen.Intro, "The Grafter", "Burying? No, no, no. Planting. Every grave is a seed, and the harvest is coming.");
            Say(m, StoryWhen.Intro, "Grog", "Then we smash the seeds. Each stone keeps raising Skeletons: break the stones, not just the bones!");
            Say(m, StoryWhen.FirstWin, "The Grafter", "Tsk. So many good parts, wasted. I'll need more.");
            Say(m, StoryWhen.FirstLoss, "Grog", "They come in crowds. Cleave and Sweep cut crowds, and Ranged units reach the graves sooner.");
            Say(m, StoryWhen.Round, "The Grafter", "My Liches are awake now. What dies here, stands up again.", 8);
            Say(m, StoryWhen.Round, "Grog", "The stones are deeper now. Those aren't Skeletons climbing out any more, they're Skeleton Warriors.", 9);
            Say(m, StoryWhen.Victory, "The Grafter", "Smash my little garden, then. There are bigger ones. The Witch King's in the north... and Dracula stirs in the east.");
            Say(m, StoryWhen.Victory, "Grog", "The dead are rising everywhere. Send riders to the duke. Tell the elves too, even if they don't listen.");
            Say(m, StoryWhen.Defeat, "The Grafter", "Fertiliser. Lovely.");
            return m;
        }

        /// <summary>Orcs 1 (user, 2 Jan): Grog hires at least one Guild mercenary every turn. On: by himself he hired one in only
        /// about 40% of rounds (the sim, 200 games; 96% with this).</summary>
        public static bool Orcs1HireEveryTurn = true;

        /// <summary>Orcs 3: the Undead's gold cut after round 6 and after round 10 (playtest, user 2 Jan: 1 and 2, to tune in the sim).</summary>
        public static (int early, int late) Orcs3GoldCut = (8, 12);   // the sim (2 Jan, 200 games): 1/2 gave 0% (Hard AI as you) and 4% (Expert); 8/12 gives 44% and 48%

        /// <summary>
        /// Orcs 2 (playtest, user 2 Jan): the emptied vaults. The enemy spends the round on the strongest army it can: again and
        /// again the dearest unit, hire or upgrade it can still afford (price stands in for strength), then its AI plays the rest.
        /// </summary>
        static void StrongestArmy(TurnContext turn)
        {
            var p = turn.Player;
            int Gain(TurnAction a) => a.Kind == TurnActionKind.Upgrade ? a.Unit.Line.Upgrade.Cost - a.Unit.Cost : a.Unit.Cost;
            for (int guard = 0; guard < 60; guard++)
            {
                var best = turn.LegalActions()
                    .Where(a => (a.Kind == TurnActionKind.Buy || a.Kind == TurnActionKind.Hire || a.Kind == TurnActionKind.GuildHire || a.Kind == TurnActionKind.Upgrade)
                        && a.Unit != null && turn.CanApply(a))
                    .OrderByDescending(Gain).ThenByDescending(a => a.Unit.Tier).FirstOrDefault();
                if (best == null) return;
                turn.Apply(best);
            }
        }

        /// <summary>A map's own units can't be sold on a selling day.</summary>
        static Func<PlayerState, TurnAction, string> ForbidSellingSpecial(Func<PlayerState, TurnAction, string> inner) =>
            (p, a) => a.Kind == TurnActionKind.Sell && a.Unit != null && a.Unit.Cost == 0 ? "a map's own unit isn't for sale" : inner?.Invoke(p, a);

        // ================================================================ Elves (the undead threat grows by their last map)

        static CampaignMap Elves1()
        {
            var m = Map("Elves", 1, "Dragon hunt", "Elves", "Thalia the Warden", "Elves", "Smaug",
                "Kill Smaug's Dragon and you win the fight, but it comes back a level stronger each time. Bring it down with Spotters and bows. First to 6.");
            m.Built = true;
            m.PointsToWin = 6;   // playtest (user, 2 Jan): kill the Dragon 6 times
            m.StartRound = 6;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Units = new[] { "Woodsman", "Woodsman", "Pegasus" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 5 }, Units = new[] { "Woodsman", "Woodsman" } };   // Starting positions: he buys his Dragon on turn 1, so it starts unbuffed (was given it, then bought a second)
            m.Prefer = new[] { "Dragon" };   // he buys his Dragon on turn 1
            m.Rules = r =>
            {
                // playtest (user, 2 Jan): killing the Dragon ends the fight and wins it; it comes back a level stronger (+2 attack,
                // +3 health, +1 Burn, Smaug's growth); he can't buy levels for it; otherwise a normal game
                r.Bonus = (p, b) => { if (p.Index == 1) b.Vip = "Dragon"; };
                r.AfterFightSeen = (p, f) => { if (p.Index == 1 && f.VipFell(1)) p.GrowSingleUnit(); };
                // user, 2 Jan evening: Smaug's income grows more slowly, half a gold less per round number (round 2: -1, round 4: -2)
                r.SeatBonus = (round, seat) => seat == 1 ? -(round / 2) : 0;
                r.Forbid = (p, a) => p.Index == 1 && a.Kind == TurnActionKind.Buy && a.Unit?.Name == "Dragon" && p.Army.Any(u => u.Name == "Dragon")
                    ? "Smaug can't buy levels: his Dragon grows when it dies" : null;
            };
            Camp(m, 2, "Field Surgeon", "Gargoyle", "Fire Mephit");
            Field(m, 3, "Old Forest");
            Items(m, 4, "Golden Goose", "Tree of Plenty", "Golden Goose");
            Event(m, 5, BonusGold);
            Merchant(m, 6, "Elven Bread", "Talisman of Resolve", "Golden Compass");
            Field(m, 7, "Open Plains");
            Items(m, 8, "Dragonbane", "Caltrops", "Gold Pile");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Dwarven Ballista", "Battle Mage", "Plague Bearer");
            Field(m, 11, "Drill");
            Items(m, 12, "Watchtower", "Amulet of Warding", "Gold Pouch");
            Event(m, 13, Sooner(4));
            Merchant(m, 14, "Tower Shield", "Cornucopia", "Scroll of Attack");
            Field(m, 15, "River Ford");

            Say(m, StoryWhen.Intro, "Thalia the Warden", "Smoke over the Silverwood again. Smaug has woken, and he's hungry.");
            Say(m, StoryWhen.Intro, "Smaug", "Little wardens with little bows. Every tree you love is kindling to me.");
            Say(m, StoryWhen.Intro, "Thalia the Warden", "Then we shoot him down. Keep a Pegasus in the air: while one spots for them, my Longbowmen and Snipers aim straight for the dragon.");
            Say(m, StoryWhen.Round, "Thalia the Warden", "Each time we bring his dragon down, the fight is ours, but it rises again, bigger and hotter. Six times, and the forest is safe.", 4);
            Say(m, StoryWhen.FirstWin, "Smaug", "You sting, warden. Sting again, and I'll only grow angrier.");
            Say(m, StoryWhen.FirstLoss, "Thalia the Warden", "Longbowmen are tier 4. Keep a Pegasus or a Unicorn with them, or they shoot at whatever is in front.");
            Say(m, StoryWhen.Victory, "Smaug", "Enough! Enough... I yield, warden.");
            Say(m, StoryWhen.Victory, "Thalia the Warden", "Then yield to the forest. The Silverwood may yet have a use for a dragon.");
            Say(m, StoryWhen.Defeat, "Smaug", "Ashes to ashes, warden. Your forest was always going to burn.");
            return m;
        }

        static CampaignMap Elves2()
        {
            var m = Map("Elves", 2, "Wild magic", "Elves", "Smaug", "Mages", "Hexblade Mirena",
                "Smaug pays his debt to the forest at the Mages' rift: every unit starts each fight with a random buff and a random debuff. First to 9.");
            m.Built = true;
            m.PointsToWin = 9;
            m.StartRound = 6;
            m.YouStart = new SideStart { Buildings = new[] { 2, 3, 5 }, Units = new[] { "Woodsman", "Dwarf", "Pegasus" } };
            m.EnemyStart = new SideStart { Buildings = new[] { 2, 3, 4 }, Extras = new[] { Extras.MagesGuild }, Units = new[] { "Gremlin", "Gremlin", "Alchemist", "Stone Golem" } };
            m.Prefer = new[] { "Stone Golem" };   // campaign doc: likes Stone Golems, because they have Immune
            m.Rules = r =>
            {
                r.Bonus = (p, b) => b.WildMagic = true;
                // campaign doc: on this map Sun Banner works on tier 3, and the Elves can be offered it
                r.ItemOverrides["Sun Banner"] = new ItemDef { Name = "Sun Banner", Tier = 3, UnitMods = { new UnitMod { Tier = 3, Add = new[] { "Immune 1" } } },
                    Description = "On this map: your T3 units gain Immune 1." };
            };
            Camp(m, 2, "Gargoyle", "Hedge Witch", "Hedge Witch");
            Field(m, 3, "Cursed Ground");
            Items(m, 4, "Talisman of Resolve", "Hexing Charm", "Smoke Bombs");
            Event(m, 5, AllTick);
            Merchant(m, 6, "Smoke Bombs", "Golden Goose", "Elven Bread");
            Field(m, 7, "Mire");
            Items(m, 8, "Caltrops", "Gold Pile", "Caltrops");
            Event(m, 9, Sooner(3));
            Camp(m, 10, "Dwarven Ballista", "Inquisitor", "Witch Doctor");
            Field(m, 11, "Fog");
            Items(m, 12, "Amulet of Warding", "Sun Banner", "Amulet of Warding");
            Event(m, 13, BonusGold);
            Merchant(m, 14, "Watchtower", "Golden Fleece", "Cornucopia");
            Field(m, 15, "Open Plains");
            Items(m, 16, "Arcane Focus", "Tower Shield", "Tower Shield");
            Event(m, 17, Sooner(5));

            Say(m, StoryWhen.Intro, "Thalia the Warden", "Smaug. You owe the Silverwood a forest. The Mages have torn open a rift on our border, and wild magic is spilling out of it.");
            Say(m, StoryWhen.Intro, "Smaug", "Magic. How tiresome. Fine, warden. Point me at it.");
            Say(m, StoryWhen.Intro, "Hexblade Mirena", "A dragon on an elf's leash? Everything that walks into my rift comes out cursed, beast. Even you.");
            Say(m, StoryWhen.Intro, "Thalia the Warden", "Here every unit on both sides starts each fight with a random blessing and a random curse. Immune units shrug the curses off: look for them at the camps and the item rounds.");
            Say(m, StoryWhen.Round, "Smaug", "These curses itch. Stone doesn't itch. Steel doesn't itch. Find me things that are Immune.", 4);
            Say(m, StoryWhen.FirstWin, "Hexblade Mirena", "Lucky dice, lizard. The rift rolls again every fight.");
            Say(m, StoryWhen.FirstLoss, "Smaug", "Her Stone Golems shrug off the curses. I want some of that.");
            Say(m, StoryWhen.Victory, "Hexblade Mirena", "The rift is closing... but something else came through it. Something cold.");
            Say(m, StoryWhen.Victory, "Smaug", "I felt it too. Dead things, walking. Go and warn your wardens, elf.");
            Say(m, StoryWhen.Defeat, "Hexblade Mirena", "Cursed and clipped. Crawl back to your forest, lizard.");
            return m;
        }
    }
}
