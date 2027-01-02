using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using UnityEngine;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>
    /// The campaign (user, 2 Jan 2027): 24 maps in 8 campaigns, replacing the tutorials (the Humans campaign is the new
    /// tutorial). A map plays like a tutorial game: its story lines pop up as the speaker's tips, then its lesson tips; the
    /// result opens the next map. Progress is kept on the device, like the tutorials'.
    /// </summary>
    public sealed partial class HommageApp
    {
        /// <summary>The first map: starting a skirmish before it asks whether to skip it (campaign doc).</summary>
        const string FirstMap = "humans-1";
        const string AllOpenKey = "hommage.campaign.allopen";

        bool campaignWindow;
        float campaignScroll = 1;

        CampaignMap CurrentMap => tutorialOn ? Campaign.Named(tutorialId) : null;
        bool MapWon(string id) => Progress(id) == 1;
        /// <summary>Playtest switch: every built map open, whatever is won.</summary>
        bool AllMapsOpen => PlayerPrefs.GetInt(AllOpenKey, 0) == 1;
        bool MapOpen(CampaignMap m) => m.Built && (AllMapsOpen || Campaign.Open(m, MapWon));

        void StartCampaignMap(CampaignMap m)
        {
            if (m == null || !m.Built) return;
            tutorialOn = true;
            tipsHidden = false;
            tutorialId = m.Id;
            tutorialSeen.Clear();
            campaignWindow = tutorialsWindow = false;
            gate = null;
            heroIntro = false;
            autoPlay = false;
            session.AllyAi = a => new ValueAI(valueTable, a.Hero);   // campaign, Inferno maps: the enemy's allies play the Hard AI
            session.StartCampaign(m, (ulong)DateTime.Now.Ticks, CampaignOpponent(m));
        }

        /// <summary>The map's enemy: its script, or the game AI of its level, inside the campaign wrapper.</summary>
        IPlayerController CampaignOpponent(CampaignMap m)
        {
            IPlayerController ai;
            switch (m.Level)
            {
                case EnemyLevel.Easy: ai = Level(Difficulty.EasyKnowledge, Difficulty.EasyValueShare, m.EnemyHero); break;
                case EnemyLevel.Medium: ai = Level(Difficulty.MediumKnowledge, Difficulty.MediumValueShare, m.EnemyHero); break;
                case EnemyLevel.Expert: ai = MakeExpert(m.EnemyHero) ?? new ValueAI(valueTable, m.EnemyHero); break;   // every campaign enemy (user, 2 Jan)
                case EnemyLevel.Scripted: ai = null; break;
                default: ai = new ValueAI(valueTable, m.EnemyHero); break;
            }
            return m.Opponent(ai ?? new TrivialAI());
        }

        // ------------------------------------------------------------ the campaign screen

        void CampaignWindow()
        {
            void Close() { campaignWindow = false; Render(); }
            var col = Modal("Campaign", portrait ? 880 : 1040, portrait ? 1400 : 820, Close);
            col.spacing = 10;
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            Ui.Layout(Ui.Title(head.transform, "Campaign", 28, Ui.Accent), flexW: 1);
            var all = Ui.Btn(head.transform, AllMapsOpen ? "Playtest: all open ✓" : "Playtest: open all",
                () => { PlayerPrefs.SetInt(AllOpenKey, AllMapsOpen ? 0 : 1); PlayerPrefs.Save(); Render(); }, Ui.Raised, 14);
            Ui.Layout(all, prefW: 200, prefH: 44);
            Ui.Layout(Ui.Btn(head.transform, "Close", Close, Ui.Raised, 16, sound: "close"), prefW: 96, prefH: 44);
            Ui.Label(col.transform, "Eight campaigns of three maps each, starting with the Humans: the Humans campaign teaches the game. Each map has its own start, calendar and story. Progress is kept on this device.", 14, Ui.Muted);
            var area = Ui.Node("List", col.transform);
            Ui.Layout(area, flexH: 1, flexW: 1);
            var list = ScrollColumn(area, 10, ref campaignScroll);
            foreach (var c in Campaign.Order)
            {
                var maps = Campaign.For(c).ToList();
                int won = maps.Count(m => MapWon(m.Id));
                bool open = Campaign.Needs(c).All(n => MapWon(Campaign.For(n).Last().Id)) || AllMapsOpen;
                var panel = Panel(list.transform, Color.Lerp(Ui.Panel2, Ui.FactionColor(c), 0.12f), 12, 6, "Campaign " + c);
                string needs = Campaign.Needs(c).Length == 0 ? "" : $"  <size=13><color={Ui.MutedHex}>opens after {string.Join(" and ", Campaign.Needs(c))}</color></size>";
                Ui.Label(panel.transform, $"<b>{c}</b>  <size=14>{won}/3 won</size>{(open ? "" : needs)}", 20, Ui.FactionColor(c));
                foreach (var m in maps)
                {
                    var row = Ui.Row(panel.transform, 10);
                    row.childForceExpandWidth = false;
                    Ui.Layout(row, prefH: portrait ? 120 : 84, flexH: 0);   // the blurb wraps onto two or three lines
                    string status = MapWon(m.Id) ? $"<color={Ui.AccentHex}>✓ Won</color>" : !m.Built ? $"<color={Ui.MutedHex}>Coming soon</color>"
                        : MapOpen(m) ? "<color=#e8c46a>Open</color>" : $"<color={Ui.MutedHex}>Locked</color>";
                    var text = Ui.Label(row.transform, $"<b>{m.Number}. {m.Title}</b>  <size=13>{status}</size>\n<size=13>{m.YourHero} against {m.EnemyHero} ({m.Enemy}). {m.Blurb}</size>", 15, Ui.Ink);
                    Ui.Layout(text, flexW: 1);
                    if (MapOpen(m))
                    {
                        var mm = m;
                        var play = Ui.Btn(row.transform, MapWon(m.Id) ? "Play again" : "Play", () => StartCampaignMap(mm), MapWon(m.Id) ? Ui.Raised : Ui.Accent, 16, sound: "confirm");
                        if (!MapWon(m.Id)) play.GetComponentInChildren<Text>().color = Ui.Page;
                        Ui.Layout(play, prefW: 130, prefH: 44);
                    }
                }
            }
        }

        // ------------------------------------------------------------ story and lessons

        /// <summary>The map's story lines as tips (the speaker's portrait beside them), then its lesson tips.</summary>
        List<Tip> CampaignTips(CampaignMap m)
        {
            var tips = new List<Tip>();
            var you = session.Player(session.Me);
            var them = session.Player(session.Them);
            int round = session.Round;
            bool over = session.Phase == SessionPhase.FightOver;
            foreach (var l in m.Story)
            {
                Func<bool> when;
                switch (l.When)
                {
                    case StoryWhen.Intro: when = () => Buying && round == 1; break;
                    case StoryWhen.Round: int r = l.Round; when = () => Buying && round == r; break;
                    case StoryWhen.FirstWin: when = () => over && you.Points >= 1; break;
                    case StoryWhen.FirstLoss: when = () => over && them.Points >= 1; break;
                    case StoryWhen.Custom: var show = l.Show; when = () => Buying && show != null && show(you, them); break;   // a map's own moment (Orcs 2: the vaults)
                    default: continue;   // victory and defeat lines come with the result
                }
                tips.Add(new Tip("st:" + l.Id, l.Speaker, l.Text, when));
            }
            return tips;
        }

        /// <summary>What each map teaches (the Humans campaign is the tutorial), shown after the story, unless tips are hidden.</summary>
        List<Tip> LessonTips(CampaignMap m)
        {
            var lessons = new List<Tip>();
            var strategy = TipsFor(Tutorials.Strategy).Where(t => new[] { "calendar", "camp", "battlefield", "items", "daily", "merchant" }.Contains(t.Id))
                .Select(t => new Tip("l:" + t.Id, t.Title, t.Text, t.When)).ToList();
            switch (m.Id)
            {
                case "humans-1":
                    lessons.AddRange(TipsFor(Tutorials.Basics).Where(t => t.Id != "goal").Select(t => new Tip("b:" + t.Id, t.Title, t.Text, t.When)));
                    lessons.Add(new Tip("l:training", "A training match", "Only tiers 1, 2 and 4 today, and no Pairing buildings. Arthur normally builds in tier order; here he can go from tier 2 straight to tier 4.", () => Buying && session.Round == 2));
                    break;
                case "humans-2":
                    lessons.Add(new Tip("l:leech", "Leech", "The Blood Priests have Leech: after each of their attacks they heal themselves. They are also 1 attack and 1 health stronger than your Priests, and the sect gets 1 gold less a round to pay for it. Kill them fast, or out-heal them: your own Priests heal your front line every turn.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "humans-3":
                    lessons.Add(new Tip("l:wall", "The Wall", "Your Wall waits beside your deck and comes onto the table behind your first card (Shield). While it stands, every Orc attack has to target it. Strengthen it in the Build screen: 10 health for 5 gold, 15 for 10 more, 20 for 20 more.", () => Buying && session.Round == 1));
                    lessons.Add(new Tip("l:horde", "Raiders: Horde", "Bob's Berserkers, Wolf Riders and Warg Riders have Horde: copies fight stacked as one card. Sweep and Cleave hit several units of a stack at once.", () => Buying && session.Round >= 2));
                    lessons.Add(new Tip("l:gold", "Gold on this map", "This map starts as round 8 of a game, and counts up more slowly than a normal game: round 19 here pays as round 19 would. The Orcs get 2 × that counted round + 1 gold each round (17 in the first), you 1.5 × it + 1 (13 in the first). The Calendar shows each round's gold. Your Money Lender and Recruiting Hall are already built.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "elves-1":
                    lessons.Add(new Tip("l:spotter", "Spotter", "While a Pegasus or Unicorn is on your table, your Longbowmen and Snipers have Hunter: they shoot tier 5 enemies first, wherever they stand. Smaug's Dragon is tier 5.", () => Buying && session.Round == 1));
                    lessons.Add(new Tip("l:dragon", "The Dragon", "Kill Smaug's Dragon and you win the fight at once, whatever else is still on his table. It comes back for the next fight a level stronger: +2 attack, +3 health and +1 Burn. He can't buy it levels, so it only grows when you kill it. First to 6.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "elves-3":
                    lessons.Add(new Tip("l:dawn", "Until dawn", $"Each fight is a night: it lasts a set number of turns ({Campaign.NightTurns(session.Round)} this round; the Calendar shows the coming nights). If any of your units is still standing at dawn, you win the fight. The Undead horde never runs out: wipe it out and it comes again. Stay alive rather than chase kills.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "inferno-1":
                    lessons.Add(new Tip("l:allies", "Two enemies, one fight", "Dungeon and the Undead each build their own army from their own city. At the fight their decks are shuffled together into one, which plays one card a turn against yours. Each one's buildings, hero and items only help its own units.", () => Buying && session.Round == 1));
                    lessons.Add(new Tip("l:swarm", "The swarm", "Your pools don't grow by themselves here. Each round, choose one tier in the Build screen: the swarm adds ticks to its pool, 5 at first and 1 fewer each time you choose that tier (at least 1). A unit is 2 ticks at tier 1, 3 at tier 2, up to 6 at tier 5, and it waits in the pool until you have the building. You also get 1.5 times the usual gold.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "inferno-2":
                    lessons.Add(new Tip("l:allies", "Two enemies, one fight", "Fortress and the Orcs each build their own army from their own city. At the fight their decks are shuffled together into one, which plays one card a turn against yours. Each one's buildings, hero and items only help its own units.", () => Buying && session.Round == 1));
                    lessons.Add(new Tip("l:burn", "Scorched earth", "After every fight, win or lose, burn one of their buildings: tap a Burn tile in the Build screen (the fight waits for it). They keep their units and can rebuild it at full price, but its pool stops growing until they do.", () => Buying && session.Round == 2));
                    lessons.AddRange(strategy);
                    break;
                case "fortress-3":
                    lessons.Add(new Tip("l:fronts", "Two fronts", "Before each fight your army is split in two halves, and each half fights its own battle against half of Inferno's. Hold both fronts (lose neither) and you score; lose both and Inferno scores; one each is a draw. The halves start even by gold value. Open Your army to move units between the fronts: they must stay within the price of your cheapest unit of each other. Inferno gets 6 more gold a round than you.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "orcs-1":
                    lessons.Add(new Tip("l:guild", "One Guild, two clans", "Both clans hire from the same Mercenary Guild row: you choose first, and whatever you hire is gone from Grog's row too. On this map the Guild's places cost no extra. At the camps, Grog gets the mercenary you leave, and he hires at least one from the Guild every turn. Your own pools grow a round slower than usual.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "orcs-2":
                    lessons.Add(new Tip("l:streak", "Plunder", "Each fight you win gives you 1 gold, and 1 more for each win in a row (up to 5). A loss resets the streak, and the first time you reach 5 in a row, Torvak empties his vaults to stop you. Dungeon's Troglodytes are Loot Runners: the first time you kill each one, its sack pays you 2 gold, and a runner still standing after its first attack runs from the fight. Strike early, with your riders.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "orcs-3":
                    lessons.Add(new Tip("l:graves", "The gravestones", "Each gravestone summons a Skeleton when it comes round, then rests a turn (Kennel); it is Fast, so the next Undead card still plays. A raised Skeleton joins a single Skeleton as a Horde pair, and after round 8 the graves raise Skeleton Warriors. A grave can be attacked like any unit (6 health): Ranged units and Cleave reach them sooner.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "undead-1":
                    lessons.Add(new Tip("l:dracula", "Protect Dracula", "Dracula fights on your table: he is always your last card, and if he dies, you lose that fight even if everything else stands. He has Leech 1, but the Humans' Spearmen and Pikemen carry stakes: Leech doesn't heal him when he hits them. You can't build any other tier 5 units.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "undead-2":
                    lessons.Add(new Tip("l:rise", "The first graves", "Every enemy you kill rises as a Skeleton on your side, at the back of your table, until the fight ends. The first kill starts the flood: Horde and numbers win here.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "undead-3":
                    lessons.Add(new Tip("l:parts", "Spare parts", "The first time you kill each upgraded Fortress unit, every Abomination you own gains its part for the rest of the game: Gnoll Marauder Enrage, Lizard Warrior Armor 1, Dragon Fly Applies Weak 1, Mighty Gorgon Headshot, Chaos Hydra Regenerate 1. Every kill leaves two corpses; your pools grow a round slower, and Fortress gets 5 more gold a round.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "mages-2":
                    lessons.Add(new Tip("l:unfading", "Unfading magic", "Here buffs and debuffs last the whole fight instead of being used up: Weak, Vulnerable, Strengthen and Toughen stay on, and Blind, Slow, Haste and Sunder don't wear off. Healing and Regenerate still remove debuffs, so Fortress's Hydras shed theirs every turn.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "dungeon-1":
                    lessons.Add(new Tip("l:heist", "The heist", "Every time one of your units retreats in a fight, it steals 1 gold from the Mages (after the fight). A unit can only retreat while another of yours is on the table, so keep a sturdy one up front. The Mages start with 30 gold and spend only about half.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "fortress-1":
                    lessons.Add(new Tip("l:swamp", "Holding the swamp", "You get 6 more gold every round than they do, and the swamp's tolls pay you 1 more after a fight you lose. The Orcs get 3 gold after every fight they win. Win one quickly, then outlast them.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "dungeon-2":
                    lessons.Add(new Tip("l:tunnels", "Tight tunnels", "Each side can have only three cards on its table. When yours is full, your back card attacks instead of a new card coming in. Summons and Shield units count toward the three; a summon with no room goes to the bottom of the deck; a retreat frees a place.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "fortress-2":
                    lessons.Add(new Tip("l:eggs", "The Hydra eggs", $"Your two eggs can't fight. Each fight an egg survives brings it closer: after {Campaign.EggFights} it hatches into a free Hydra. A broken egg isn't lost, it just makes no progress that round. The Dungeon's Harpies go for the eggs first, unless a Taunt unit (your Gorgons) draws them off.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "mages-1":
                    lessons.Add(new Tip("l:golem", "Your Great Golem", "Your Golem counts as tier 5, so while Thalia keeps a Pegasus or Unicorn on her table, her Longbowmen and Snipers shoot straight at it. After every fight you choose 1 of 3 new parts for it in the Build screen: +1 attack, +2 health, Armor 1, Taunt, Immune 1, Regenerate 1, Cleave or Leech 1. The next fight waits until you have chosen.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "mages-3":
                    lessons.Add(new Tip("l:spell", "The great spell", $"You don't need to win fights here: save {Campaign.SpellGold} gold in the vault (Build screen) for the spell, and you win. Each round the vault pays 10% of what's in it (rounded down) as gold to spend. Gold in the vault can't come back out. If you lose {Campaign.SpellLosses} fights first, you lose. Inferno gets more gold and faster pools every round.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "dungeon-3":
                    lessons.Add(new Tip("l:maze", "The maze", "Inferno's army is far bigger than yours, but in each fight it comes at you in three groups, one after another. Your units keep their damage between groups (no healing), and you win the fight only by beating all three.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                case "elves-2":
                    lessons.Add(new Tip("l:wild", "Wild magic", "Every unit on both sides starts each fight with one random buff (Strengthen, Toughen, Haste or Sunder) and one random debuff (Weak, Vulnerable, Burn, Blind or Slow). Immune units resist the debuff.", () => Buying && session.Round == 1));
                    lessons.AddRange(strategy);
                    break;
                default:
                    lessons.AddRange(strategy);
                    break;
            }
            return lessons;
        }

        /// <summary>The campaign's tip for now: a story line, a lesson, a new keyword, or at the end the result.</summary>
        void CampaignTip(CampaignMap m)
        {
            if (session.Phase == SessionPhase.Setup) return;
            if (session.Phase == SessionPhase.GameOver)
            {
                bool won = session.Game.Winner == session.Me;
                foreach (var l in m.Story.Where(x => x.When == (won ? StoryWhen.Victory : StoryWhen.Defeat)))
                    if (!tutorialSeen.Contains("st:" + l.Id)) { ShowTip("st:" + l.Id, l.Speaker, l.Text, "story", speaker: l.Speaker); return; }
                CampaignResult(m, won);
                return;
            }
            foreach (var tip in CampaignTips(m))
                if (!tutorialSeen.Contains(tip.Id) && tip.When()) { ShowTip(tip.Id, tip.Title, tip.Text, "story", speaker: tip.Title); return; }
            if (tipsHidden) return;
            var lessons = LessonTips(m);
            int index = 0;
            foreach (var tip in lessons)
            {
                index++;
                if (tutorialSeen.Contains(tip.Id) || !tip.When()) continue;
                ShowTip(tip.Id, tip.Title, tip.Text, $"tip {index} of {lessons.Count}");
                return;
            }
            if (m.Id != FirstMap && Buying) KeywordTip();
        }

        void CampaignResult(CampaignMap m, bool won)
        {
            if (won) SetProgress(m.Id, 1);
            var next = won ? Campaign.NextAfter(m, MapWon) : null;
            string text = won
                ? $"{m.Label} is won." + (next != null && next.Built ? $" Next: {next.Label}." : next != null ? $" {next.Label} is coming soon." : " That's the whole campaign!")
                : "Not this time. Try again: watch what they build, and listen to your hero.";
            ShowTip("result", won ? "Victory" : "Defeat", text, won ? "won" : "lost", result: true);
        }

        void CampaignResultButtons(Transform row)
        {
            var m = CurrentMap;
            bool won = session.Game.Winner == session.Me;
            var next = won ? Campaign.NextAfter(m, MapWon) : m;
            var back = Ui.Btn(row, "Campaign", () => { tutorialOn = false; NewGameClicked(); campaignWindow = true; Render(); }, Ui.Raised, 15);
            Ui.Layout(back, flexW: 1, prefH: 40 * Ui.TextScale);
            if (next != null && next.Built)
            {
                var go = Ui.Btn(row, won ? $"Next: {next.Title}" : "Try again", () => StartCampaignMap(next), Ui.Accent, 16, sound: "confirm");
                go.GetComponentInChildren<Text>().color = Ui.Page;
                Ui.Layout(go, flexW: 2, prefH: 40 * Ui.TextScale);
            }
        }

        // ------------------------------------------------------------ the map's own purchases (the Wall)

        /// <summary>One of the map's own purchases open now (the Wall's next level, a Golem part on offer, the vault).</summary>
        void MapTile(Transform parent, PlayerState you, MapAction act)
        {
            int cost = act.Cost(you);
            BuildingTile(parent, $"<b>{act.Label}</b>", act.Description, CardView.ArtFor(act.Art ?? act.Label), true, act.Label.Substring(0, 1), false,
                TurnAction.Map(act.Id), cost > 0 ? "Buy" : "Take", "Done", $"<b>{act.Label}</b>: {act.Description}" + (cost > 0 ? $" ({cost} gold)" : ""));
        }

        // ------------------------------------------------------------ card art for a map's units

        Game artGame;

        /// <summary>Card pictures for this game: a map's altered and special units (tinted), and Dracula's Reapers and Grims
        /// as the Vampire and Vampire Lord (campaign plan Q9).</summary>
        void ApplyArtAliases()
        {
            if (session.Game == artGame) return;
            artGame = session.Game;
            CardView.Aliases.Clear();
            if (session.Game == null) return;
            if (session.Map != null)
                foreach (var kv in session.Map.Art)
                    CardView.Aliases[kv.Key] = (kv.Value.art, kv.Value.tint != null && ColorUtility.TryParseHtmlString(kv.Value.tint, out var c) ? c : Color.white);
            if (session.Game.Players.Any(p => p.Hero?.Name == "Dracula"))
            {
                CardView.Aliases["Reaper"] = ("Vampire", Color.white);
                CardView.Aliases["Grim"] = ("Vampire Lord", Color.white);
            }
        }
    }
}
