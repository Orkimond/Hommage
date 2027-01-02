using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using UnityEngine;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>
    /// The tutorials (user, 26 Dec): four guided games (the basics, strategy, the Undead, the Mages) with tips as each
    /// idea comes up, the gates they open (any game, Medium, Hard and Expert, playing the Undead or the Mages) and the progress,
    /// kept on the device (PlayerPrefs survive updates). A gate can always be skipped.
    /// </summary>
    public sealed partial class HommageApp
    {
        // ------------------------------------------------------------ progress (on the device)

        /// <summary>PlayerPrefs key prefix (the screenshot demo uses its own, so it never touches the player's).</summary>
        string progressPrefix = "hommage.tutorial.";

        /// <summary>0 not yet, 1 done, 2 skipped.</summary>
        int Progress(string id) => PlayerPrefs.GetInt(progressPrefix + id, 0);
        bool Cleared(string id) => Progress(id) > 0;

        void SetProgress(string id, int value)
        {
            if (Progress(id) == 1 && value == 2) return;   // done stays done
            PlayerPrefs.SetInt(progressPrefix + id, value);
            PlayerPrefs.Save();
        }

        /// <summary>A tutorial's name to put after "the": "basics", "Strategy", "Undead", "Mages".</summary>
        static string Plain(TutorialDef t)
        {
            string s = t.Title.Substring(3);
            return s.StartsWith("The ") ? s.Substring(4) : s;
        }

        // 2 Jan (campaign doc): the tutorials' locks go; skirmish has every faction and difficulty from the start
        bool FactionOpen(string faction) => true;
        bool DifficultyOpen(string difficulty) => true;

        /// <summary>A short note for a locked choice in the setup menus (null if open).</summary>
        string LockNote(string faction = null, string difficulty = null)
        {
            if (faction != null && !FactionOpen(faction)) return $"Locked: finish or skip the {faction} tutorial.";
            if (difficulty != null && !DifficultyOpen(difficulty)) return "Locked: finish or skip the Strategy tutorial.";
            return null;
        }

        // ------------------------------------------------------------ gates

        /// <summary>The tutorial standing in the way of what you pressed, and what to do once it's cleared.</summary>
        (string tutorial, string reason, Action proceed)? gate;
        bool tutorialsWindow;

        /// <summary>Starts a game (or opens online play) unless a tutorial is in the way; then asks: play it, or skip it.</summary>
        void TryPlay(bool online, Action go)
        {
            // 2 Jan (campaign doc): before Humans 1 is played (or skipped), a skirmish asks whether to skip it
            if (Progress(FirstMap) != 0) { gate = null; go(); return; }
            gate = (FirstMap, "Are you sure you want to skip the tutorial level of the campaign? We suggest you play it first.", go);
            Render();
        }

        void GateWindow()
        {
            var (id, reason, proceed) = gate.Value;
            if (Campaign.Named(id) is CampaignMap first)
            {
                void Shut() { gate = null; Render(); }
                var mc = Modal("Campaign first", portrait ? 820 : 720, portrait ? 520 : 360, Shut);
                mc.spacing = 12;
                Ui.Title(mc.transform, first.Label, 28, Ui.Accent);
                Ui.Layout(Ui.Label(mc.transform, reason, 18, Ui.Ink), flexH: 1);
                Ui.Label(mc.transform, first.Blurb, 15, Ui.Muted);
                var mrow = Ui.Row(mc.transform, 10);
                Ui.Layout(mrow, prefH: 52, flexH: 0);
                var mplay = Ui.Btn(mrow.transform, "Play it", () => StartCampaignMap(first), Ui.Accent, 18, sound: "confirm");
                mplay.GetComponentInChildren<Text>().color = Ui.Page;
                Ui.Layout(mplay, flexW: 2);
                Ui.Layout(Ui.Btn(mrow.transform, "Skip it", () => { SetProgress(id, 2); gate = null; proceed(); }, Ui.Raised, 16), flexW: 1);
                Ui.Layout(Ui.Btn(mrow.transform, "Cancel", Shut, Ui.Raised, 16, sound: "close"), flexW: 1);
                return;
            }
            var t = Tutorials.Named(id);
            void Close() { gate = null; Render(); }
            var col = Modal("Tutorial first", portrait ? 820 : 720, portrait ? 560 : 400, Close);
            col.spacing = 12;
            Ui.Title(col.transform, $"The {Plain(t)} tutorial", 28, Ui.Accent);
            Ui.Label(col.transform, reason, 18, Ui.Ink);
            Ui.Label(col.transform, t.Blurb, 15, Ui.Muted);
            Ui.Layout(Ui.Label(col.transform, $"Finishing it, or skipping it if you already know the game, unlocks {t.Unlocks}. Your progress is kept on this device.", 15, Ui.Muted), flexH: 1);
            var row = Ui.Row(col.transform, 10);
            Ui.Layout(row, prefH: 52, flexH: 0);
            var play = Ui.Btn(row.transform, "Play the tutorial", () => StartTutorial(id), Ui.Accent, 18, sound: "confirm");
            play.GetComponentInChildren<Text>().color = Ui.Page;
            Ui.Layout(play, flexW: 2);
            Ui.Layout(Ui.Btn(row.transform, "Skip it", () => { SetProgress(id, 2); gate = null; proceed(); }, Ui.Raised, 16), flexW: 1);
            Ui.Layout(Ui.Btn(row.transform, "Cancel", Close, Ui.Raised, 16, sound: "close"), flexW: 1);
        }

        /// <summary>Every tutorial: what it covers, what it unlocks, done / skipped, and Play or Skip.</summary>
        void TutorialsWindow()
        {
            void Close() { tutorialsWindow = false; Render(); }
            var col = Modal("Tutorials", portrait ? 860 : 980, portrait ? 1300 : 760, Close);
            col.spacing = 10;
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            Ui.Layout(Ui.Title(head.transform, "Tutorials", 28, Ui.Accent), flexW: 1);
            Ui.Layout(Ui.Btn(head.transform, "Close", Close, Ui.Raised, 16, sound: "close"), prefW: 96, prefH: 44);
            Ui.Label(col.transform, "Guided games against a scripted opponent. Each one unlocks something; you can skip any of them. Progress is kept on this device.", 14, Ui.Muted);
            var area = Ui.Node("List", col.transform);
            Ui.Layout(area, flexH: 1, flexW: 1);
            float scroll = 1;
            var list = ScrollColumn(area, 10, ref scroll);
            foreach (var t in Tutorials.All)
            {
                int p = Progress(t.Id);
                var panel = Panel(list.transform, p == 1 ? Color.Lerp(Ui.Panel2, Ui.Good, 0.18f) : Ui.Panel2, 14, 6, t.Id);
                string status = p == 1 ? $"<color={Ui.AccentHex}>✓ Done</color>" : p == 2 ? $"<color={Ui.MutedHex}>Skipped</color>" : "<color=#e8c46a>Not played yet</color>";
                Ui.Label(panel.transform, $"<b>{t.Title}</b>   <size=14>{status}</size>", 20, Ui.Ink);
                Ui.Label(panel.transform, t.Blurb, 14, Ui.Ink);
                Ui.Label(panel.transform, $"Unlocks {t.Unlocks}.", 13, Ui.Muted);
                var row = Ui.Row(panel.transform, 8);
                row.childForceExpandWidth = false;
                Ui.Layout(row, prefH: 42, flexH: 0);
                string id = t.Id;
                var play = Ui.Btn(row.transform, p == 1 ? "Play again" : "Play", () => StartTutorial(id), p == 0 ? Ui.Accent : Ui.Raised, 16, sound: "confirm");
                if (p == 0) play.GetComponentInChildren<Text>().color = Ui.Page;
                Ui.Layout(play, prefW: 160, prefH: 42);
                if (p == 0) Ui.Layout(Ui.Btn(row.transform, "Skip", () => { SetProgress(id, 2); Render(); }, Ui.Raised, 15), prefW: 110, prefH: 42);
            }
        }

        // ------------------------------------------------------------ a tutorial game

        bool tutorialOn, tipsHidden;
        string tutorialId;
        readonly HashSet<string> tutorialSeen = new HashSet<string>();
        GameObject tutorialPanel;

        TutorialDef CurrentTutorial => tutorialOn ? Tutorials.Named(tutorialId) : null;

        void StartTutorial(string id)
        {
            var t = Tutorials.Named(id);
            if (t == null) return;
            tutorialOn = true;
            tipsHidden = false;
            tutorialId = id;
            tutorialSeen.Clear();
            tutorialsWindow = false;
            gate = null;
            heroIntro = false;
            autoPlay = false;
            session.StartGame(t.You, t.Opponent, (ulong)DateTime.Now.Ticks, t.Rules(), t.NewOpponent(), t.YourHero, t.OpponentHero);
        }

        struct Tip
        {
            public string Id, Title, Text;
            public Func<bool> When;
            public Tip(string id, string title, string text, Func<bool> when) { Id = id; Title = title; Text = text; When = when; }
        }

        bool Buying => session.Phase == SessionPhase.Buying;
        bool TheyFielded(params string[] units) => session.Game != null && session.Game.History.Any(r => r.Armies[session.Them].Any(u => units.Contains(u.Name)));

        List<Tip> TipsFor(string id)
        {
            var you = session.Player(session.Me);
            int round = session.Round;
            var game = session.Game;
            string goal = $"first to {CurrentTutorial?.PointsToWin ?? CurrentMap?.PointsToWin}";
            switch (id)
            {
                case Tutorials.Basics:
                    return new List<Tip>
                    {
                        new Tip("welcome", "Welcome to Hommage", $"You and your opponent each build an army. Every round you both buy, then the two armies fight on their own. Win the fight to score a point. This tutorial is Humans against Humans, {goal} (and ahead) wins.", () => Buying && round == 1),
                        new Tip("gold", "Gold", "Your gold is the coin in the top bar. From round 2 both players get the same random income each round (1.6 to 2 times the round number). Gold you don't spend carries over.", () => Buying && round == 1),
                        new Tip("cards", "Unit cards", "Each card is a unit: the coin is its cost, the sword its attack, the heart its health and the shield its armour. Keywords sit under the stats: press and hold a card (or hover with a mouse) to read its rules.", () => Buying && round == 1),
                        new Tip("tiers", "Tiers, buildings and unit pools", "Units come in five tiers, one building each, and your Tier 1 building is free. Tap a building to open it: you see its two units and its Build buttons (the price button on the building builds it too). Each tier has a unit pool, shown on its building: buying a unit takes one from it, and it grows by 1 every few rounds (the bar shows when).", () => Buying && round == 1),
                        new Tip("locks", "Padlocks and red prices", "A padlock means a rule is in the way: the building isn't built, the pool is empty, or your hero forbids it. A red price only means you're short of gold.", () => Buying && round == 1),
                        new Tip("buy", "Your first turn", "Buy a Spearman (open Recruit, or tap the T1 building), or build the T2 building for Crossbowmen. Auto-buy shows what the AI would do. Press End turn when you're done.", () => Buying && round == 1),
                        new Tip("fight", "The fight", "Both armies line up and units attack in turn, front first. Ranged units hit past the front line; Flying units pick among the enemy's front 3. Step through it, auto-play it or fast forward (keys: Space, P, F). Hold a card for its rules.", () => session.Phase == SessionPhase.Fighting),
                        new Tip("points", "Scoring", $"The side with units left standing wins the fight and scores a point; a draw scores for neither. Replay fight shows it again. This tutorial is {goal}.", () => session.Phase == SessionPhase.FightOver),
                        new Tip("army", "Your army grows", "Every unit you own fights every round, so your army keeps growing. Your army shows it; the opponent's button shows what they fought with last round.", () => Buying && round >= 2),
                        new Tip("upgrade", "Upgrading", "Once a tier's upgrade building is built, Upgrade (in Recruit or the building's window) turns one of your base units into the upgraded unit, for the difference in price. Both come from the same pool.", () => Buying && round >= 2),
                        new Tip("items", "Items", "Every 4th round you choose one of two items, free. Items last for the rest of the game.", () => Buying && you.PendingOffer != null),
                        new Tip("faction", "Faction buildings", "After the tiers come your faction buildings. Pairing buildings make a tier's units fight in pairs (Horde units in threes); the unique building gives your faction a special bonus. They're expensive, so plan for them.", () => Buying && round >= 3),
                        new Tip("hero", "Your hero", $"Your hero changes your rules for the whole game. {you?.Hero?.Name}: {you?.Hero?.Text}", () => Buying && round >= 3),
                        new Tip("almanac", "The Almanac", "Every unit and keyword is explained in the Almanac (the top bar, or the menu on a phone).", () => Buying && round >= 4),
                        new Tip("goal", "Keep going", $"Win the game ({goal}) to finish the tutorial. That unlocks playing games on Easy; the Strategy tutorial unlocks Medium, Hard and Expert.", () => Buying && round >= 4),
                    };
                case Tutorials.Strategy:
                    return new List<Tip>
                    {
                        new Tip("welcome", "Strategy: Elves against Orcs", $"This one is about planning ahead: growing unit pools, keywords, countering what the Orcs build, and the calendar's events. {goal} wins.", () => Buying && round == 1),
                        new Tip("pools", "Build early, so pools grow", "A tier's pool only starts growing once its building is built (+1 every few rounds: the bar on the building). Build a tier a few rounds before you can afford its units and several will be waiting when you can. Galadriel also adds 1 to a tier's pool whenever you buy its upgrade building.", () => Buying && round == 1),
                        new Tip("calendar", "The calendar", "Every round brings something: a mercenary camp (rounds 2, 10, 18), a new battlefield for 3 rounds (3, 7, 11, 15), a free item (4, 8, 12...), a travelling merchant (6, 14), and a daily event in the other rounds. The Calendar button shows them all.", () => Buying && round == 1),
                        new Tip("camp", "Mercenary camp", "Hire 1 of 2 mercenaries (optional). They join for good, but have no pool and are never paired or upgraded.", () => Buying && you.CampOffer != null),
                        new Tip("scout", "Know your enemy", "The Orcs' army button shows what they fought with. Build what beats it: the next tips show how, as the Orcs bring their units.", () => session.Phase == SessionPhase.FightOver),
                        new Tip("armor", "Counter: armour", "The Orcs field Ogres: Armor 1 takes 1 off every hit, so a 1-attack unit without Pierce or Heavy can't hurt them. Woodsmen and Rangers have Pierce (a hit always deals at least 1); Ironkin, Unicorns and Dragons have Heavy 1 (ignores 1 armour). Units with more attack still get through, for 1 less.", () => Buying && TheyFielded("Ogre", "Ogre Rockthrower")),
                        new Tip("battlefield", "Battlefields", $"A battlefield changes every fight for 3 rounds, for both sides. {game?.ActiveBattlefield?.Name}: {game?.ActiveBattlefield?.Description}. Plan your buys around it.", () => Buying && game?.ActiveBattlefield != null),
                        new Tip("items", "Item rounds", "Choose 1 of 2 items, free. They last all game.", () => Buying && you.PendingOffer != null),
                        new Tip("daily", "Daily events", $"Today: {game?.ActiveModifier?.Name}. Daily events change the economy (gold, the pools) or open a selling day: Market day sells 1 unit for its full price, Clearance any number for half.", () => Buying && game?.ActiveModifier != null),
                        new Tip("ahead", "Think ahead", "Orcs who stop adding to their army are saving for something big: a tier 5 unit. Longbowmen (T4) shoot tier 5 enemies first (Hunter) while a Pegasus or Unicorn is on your table (Spotter). Building the T4 building now lets its pool grow before you need it.", () => Buying && round >= 5),
                        new Tip("giant", "Counter: tier 5", "The Orcs brought a Giant (tier 5). Longbowmen and Snipers target tier 5 enemies first, wherever they stand, while a Pegasus or Unicorn is on your table (Spotter gives them Hunter). Recruit Longbowmen and keep a Pegasus with them; Dragons and Ironkin hit it hard too.", () => Buying && TheyFielded("Giant", "Giant Warrior")),
                        new Tip("merchant", "Travelling merchant", "Buy 1 of 3 items (optional); one is on sale, one in short supply.", () => Buying && you.MerchantOffer != null),
                        new Tip("bank", "Economy buildings: the Bank", "Every faction has one economy building: +1 gold per turn, and its own twist. The Elves' Bank (10 gold) takes a deposit of up to 5 gold and gives it back doubled 4 rounds later. Built early, it pays for itself many times over; tap it to deposit.", () => Buying && round >= 2),
                        new Tip("tree", "The Tree of Life", "The Elves' own building: T1 units +1 health, growing to T1-T2, then T1-T3, then the Longbowman line too over the rounds. Build it early so it grows.", () => Buying && round >= 3),
                        new Tip("goal", "Keep going", $"Win the game ({goal}) to finish. That unlocks the Medium, Hard and Expert AIs.", () => Buying && round >= 6),
                    };
                case Tutorials.Undead:
                    return new List<Tip>
                    {
                        new Tip("welcome", "The Undead", $"The Undead win by numbers: Horde stacks, raised corpses and Revive. Against Humans, {goal}.", () => Buying && round == 1),
                        new Tip("horde", "Horde", "Skeletons, Zombies and Abominations have Horde: copies always fight stacked as one card, a pair (a triple once you build the Pairing building for their tier). Hits land on the top unit and spill into the ones below, and every unit in the stack attacks.", () => Buying && round == 1),
                        new Tip("hero", "The Grafter", $"{you?.Hero?.Text}", () => Buying && round == 1),
                        new Tip("graveyard", "The Graveyard", "Your extra building (14 gold): it holds up to 30 corpses, 1 for each enemy unit that dies in your fights. Tap it to spend corpses on permanent upgrades, like +1 health for all your Skeletons.", () => Buying && round >= 2),
                        new Tip("masonry", "Bone Masonry", "The Undead's economy building (11 gold): +1 gold per turn, room for 30 more corpses, and corpses pay for your buildings (5 corpses = 1 gold). Tap it to keep them for the Graveyard instead.", () => Buying && round >= 3),
                        new Tip("corpses", "Corpses", $"You have {you?.Corpses} corpses (shown next to your gold): spend them at the Graveyard, or let Bone Masonry pay for buildings with them.", () => Buying && you.Corpses >= 5),
                        new Tip("wound", "Counter: healers", "The Humans brought Priests: Heal patches up their front units every turn. Wound stops it: an enemy damaged by a Wound unit can't be healed or revived for the rest of the fight. Abominations (T2.5) and Banshees (T3.5) have Wound.", () => Buying && TheyFielded("Priest", "Archpriest")),
                        new Tip("revive", "Revive", "Liches (T4) have Revive: before attacking they heal the first damaged stack, and healing beyond full health brings its dead members back. With Horde stacks, that's units back from the dead.", () => Buying && round >= 3),
                        new Tip("pairing", "Pairing and the unique building", "Pairing makes a tier's units fight in pairs and Horde units in threes. The Undead's unique building pairs tier 3 as well.", () => Buying && round >= 4),
                        new Tip("reap", "Reapers", "Reapers (T5) have Reap: once per turn, a kill earns another attack.", () => Buying && round >= 5),
                        new Tip("goal", "Keep going", $"Win the game ({goal}) to finish. That unlocks playing the Undead.", () => Buying && round >= 5),
                    };
                case Tutorials.Mages:
                    return new List<Tip>
                    {
                        new Tip("welcome", "The Mages", $"The Mages fight with spells: buffs on your units, debuffs on theirs. Against Orcs, {goal}.", () => Buying && round == 1),
                        new Tip("statuses", "Buffs and debuffs", "Buffs: Strengthen (+attack), Toughen (+armour against the next hit), Haste (mounted and Sweep), Sunder (Cleave and Heavy). Debuffs: Weak (-attack on the next attack), Vulnerable (+damage on the next hit, before armour), Burn (damage after its turn, ignoring armour), Blind (not ranged), Slow (not flying or mounted). They show as icons on the cards and are used up.", () => Buying && round == 1),
                        new Tip("gremlins", "Gremlins", "Cheap, and every hit gives Weak 1: the target's next attack has 1 less attack. Best against hard hitters.", () => Buying && round == 1),
                        new Tip("guild", "The Mages Guild", "Five levels, each 2 gold cheaper for Archmagus Solenne. At the start of every fight each level casts a random buff on one of your units and a fitting debuff on an enemy.", () => Buying && round >= 2),
                        new Tip("berserkers", "Counter: hard hitters", "The Orcs field Berserkers: 2 attack with Heavy 1. Weak 1 halves that: Gremlins and Master Gremlins blunt them.", () => Buying && TheyFielded("Berserker")),
                        new Tip("golems", "Golems", "Armoured Shield units whose hits give Vulnerable: the next hit on the target deals more damage, added before armour, so even 1-attack units get through.", () => Buying && round >= 3),
                        new Tip("ogres", "Counter: armour", "Ogres have Armor 1. Burn ignores armour (the Djinn burns, and Magical Attack picks Burn against armoured targets), and Vulnerable gets through it.", () => Buying && TheyFielded("Ogre", "Ogre Rockthrower")),
                        new Tip("mage", "Magical Attack", "Mages and Archmages give each target the debuff that suits it: Blind if it's ranged, Slow if flying or mounted, Burn if armoured, Weak if 3+ attack, Vulnerable if 3+ health.", () => Buying && round >= 4),
                        new Tip("cavern", "The Crystal Cavern", "The Mages' economy building (6 gold): +1 gold per turn, and a mercenary camp or merchant you skip is frozen there. Tap the Cavern later to hire or buy from it, 1 gold cheaper for each round it has waited.", () => Buying && round >= 3),
                        new Tip("university", "The University", "Your unique building, Amplify: every buff and debuff your units give is 1 stronger.", () => Buying && round >= 5),
                        new Tip("trolls", "Counter: Immune", "Cave Trolls are Immune: they can't be given debuffs. Use buffs (Alchemists, Genies) and raw damage against them.", () => Buying && TheyFielded("Cave Troll", "Mountain Troll")),
                        new Tip("goal", "Keep going", $"Win the game ({goal}) to finish. That unlocks playing the Mages.", () => Buying && round >= 5),
                    };
                default: return new List<Tip>();
            }
        }

        /// <summary>Why a keyword matters (the keyword tips of the later tutorials).</summary>
        static readonly Dictionary<string, string> KeywordHint = new Dictionary<string, string>
        {
            ["Pierce"] = "Strong against armour.",
            ["Heavy"] = "Strong against armour.",
            ["Ranged"] = "Safe at the back: enemies attack past it while it picks its target.",
            ["Flying"] = "Picks its targets among the enemy's front 3 and is hard to reach.",
            ["Hunter"] = "The counter to tier 5 units.",
            ["Shield"] = "A free extra guard at the back of your line.",
            ["Spear"] = "Punishes melee attackers.",
            ["Mounted"] = "Ignores the enemy's protection.",
            ["Cleave"] = "Strong against many small units.",
            ["Sweep"] = "Strong against pairs and triples.",
            ["Wound"] = "The counter to healers.",
            ["Immune"] = "Debuffs don't stick to it.",
            ["Spotter"] = "Keep one on the table and your Longbowmen and Snipers go for tier 5 units.",
            ["Fellowship"] = "Field all five tiers at once to switch it on.",
        };

        static readonly Regex TrailingNumber = new Regex(@"\s+\d+$");

        void TutorialTip()
        {
            if (CurrentMap is CampaignMap map) { CampaignTip(map); return; }
            var t = CurrentTutorial;
            if (t == null || session.Phase == SessionPhase.Setup) return;
            if (session.Phase == SessionPhase.GameOver) { TutorialResult(t); return; }
            if (tipsHidden) return;
            var tips = TipsFor(t.Id);
            int index = 0;
            foreach (var tip in tips)
            {
                index++;
                if (tutorialSeen.Contains(tip.Id) || !tip.When()) continue;
                ShowTip(tip.Id, tip.Title, tip.Text, $"tip {index} of {tips.Count}");
                return;
            }
            // later tutorials: each new keyword in your army, explained the first time you own it
            if (t.Id != Tutorials.Basics && Buying) KeywordTip();
        }

        /// <summary>Playtest (user, 2 Jan): keywords the campaign has explained, across all its maps (saved on the device).</summary>
        const string CampaignKeywordsKey = "hommage.campaign.keywords";
        HashSet<string> campaignKeywords;

        HashSet<string> CampaignKeywords => campaignKeywords ??= new HashSet<string>(PlayerPrefs.GetString(CampaignKeywordsKey, "").Split('|').Where(x => x.Length > 0));
        bool CampaignKeywordSeen(string key) => CampaignKeywords.Contains(key);
        void MarkCampaignKeyword(string key)
        {
            if (!CampaignKeywords.Add(key)) return;
            PlayerPrefs.SetString(CampaignKeywordsKey, string.Join("|", CampaignKeywords));
            PlayerPrefs.Save();
        }

        void KeywordTip()
        {
                foreach (var u in session.Player(session.Me).Army.Distinct())
                    foreach (var k in u.Keywords)
                    {
                        string key = TrailingNumber.Replace(k, "");
                        if (tutorialSeen.Contains("kw:" + key) || (CurrentMap != null && CampaignKeywordSeen(key))) continue;   // playtest (user, 2 Jan): once per campaign
                        string word = key.StartsWith("Heavy Armor") ? "Heavy Armor" : key.Split(' ')[0];
                        string hint = KeywordHint.TryGetValue(word, out var h) ? "\n" + h : "";
                        ShowTip("kw:" + key, $"New keyword: {key}", $"Your {u.Name} has it.\n{CardView.ExplainBold(k)}{hint}", "keyword");
                        return;
                    }
        }

        void ShowTip(string id, string title, string text, string counter, bool result = false, string speaker = null)
        {
            var face = speaker != null ? HeroArt(speaker) : null;   // the campaign's story lines: the speaker's portrait
            var panel = Ui.Box(body, new Color(0.13f, 0.15f, 0.2f, 0.97f), "Tutorial");
            panel.raycastTarget = true;
            tutorialPanel = panel.gameObject;
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = Ui.Accent;
            outline.effectDistance = new Vector2(2, 2);
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 1);
            float w = Mathf.Min(portrait ? 700 : 680, body.rect.width - 24);
            var col = Ui.Column(panel.transform, 8, 18);
            Ui.Stretch((RectTransform)col.transform, face != null ? 100 : 0, 0, 0, 0);
            if (face != null)
            {
                var pic = Ui.Node("Portrait", panel.transform).gameObject.AddComponent<RawImage>();
                pic.texture = face;
                pic.raycastTarget = false;
                var pr = pic.rectTransform;
                pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(0, 1);
                pr.sizeDelta = new Vector2(84, 84 * face.height / (float)Mathf.Max(1, face.width));
                pr.anchoredPosition = new Vector2(16, -18);
            }
            Ui.Label(col.transform, $"<b>{title}</b>  <size=13><color={Ui.MutedHex}>{CurrentTutorial?.Title ?? CurrentMap?.Label} · {counter}</color></size>", 20, Ui.Accent);
            var body2 = Ui.Label(col.transform, text, 15);
            Ui.Layout(body2, flexH: 1);
            var row = Ui.Row(col.transform, 10);
            row.childForceExpandHeight = false;
            Ui.Layout(row, prefH: 40 * Ui.TextScale, flexH: 0);
            if (result) TutorialResultButtons(row.transform);
            else
            {
                var hide = Ui.Btn(row.transform, "Hide tips", () => { tipsHidden = true; Render(); }, Ui.Raised, 14);
                Ui.Layout(hide, flexW: 1, prefH: 40 * Ui.TextScale);
                var next = Ui.Btn(row.transform, "Got it", () => { tutorialSeen.Add(id); if (CurrentMap != null && id.StartsWith("kw:")) MarkCampaignKeyword(id.Substring(3)); SaveGame(); Render(); }, Ui.Accent, 16);
                next.GetComponentInChildren<Text>().color = Ui.Page;
                Ui.Layout(next, flexW: 2, prefH: 40 * Ui.TextScale);
            }
            // as tall as its text
            float textH = body2.cachedTextGeneratorForLayout.GetPreferredHeight(body2.text, body2.GetGenerationSettings(new Vector2(w - 36 - (face != null ? 100 : 0), 0))) / body2.pixelsPerUnit;
            r.sizeDelta = new Vector2(w, Mathf.Max(face != null ? 130 : 0, 36 + 30 * Ui.TextScale + textH + 16 + 40 * Ui.TextScale + 12));
            r.anchoredPosition = new Vector2(0, -10);
        }

        string NextTutorialAfter(string id)
        {
            var all = Tutorials.All;
            for (int i = all.ToList().FindIndex(x => x.Id == id) + 1; i < all.Count; i++)
                if (!Cleared(all[i].Id)) return all[i].Id;
            return null;
        }

        /// <summary>The end of a tutorial game: done (and what it unlocked), or another try.</summary>
        void TutorialResult(TutorialDef t)
        {
            bool won = session.Game.Winner == session.Me;
            if (won) SetProgress(t.Id, 1);
            string next = NextTutorialAfter(t.Id);
            string text = won
                ? $"You've finished the {Plain(t)} tutorial and unlocked {t.Unlocks}." + (next != null ? $" Next: the {Plain(Tutorials.Named(next))} tutorial." : " That's every tutorial: enjoy the game.")
                : $"The opponent won this time. Try again: watch for the tips, and check what they build.";
            ShowTip("result", won ? "Tutorial complete" : "Not this time", text, won ? "done" : "lost", result: true);
        }

        void TutorialResultButtons(Transform row)
        {
            if (CurrentMap != null) { CampaignResultButtons(row); return; }
            var t = CurrentTutorial;
            bool won = session.Game.Winner == session.Me;
            string next = won ? NextTutorialAfter(t.Id) : t.Id;
            var back = Ui.Btn(row, "Start screen", () => { tutorialOn = false; NewGameClicked(); }, Ui.Raised, 15);
            Ui.Layout(back, flexW: 1, prefH: 40 * Ui.TextScale);
            if (next != null)
            {
                var go = Ui.Btn(row, won ? $"Next: {Tutorials.Named(next).Title.Substring(3)}" : "Try again", () => StartTutorial(next), Ui.Accent, 16, sound: "confirm");
                go.GetComponentInChildren<Text>().color = Ui.Page;
                Ui.Layout(go, flexW: 2, prefH: 40 * Ui.TextScale);
            }
        }
    }
}
