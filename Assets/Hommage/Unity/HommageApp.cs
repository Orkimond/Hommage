using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Play;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>
    /// M5 front end: you against the Trivial AI. All rules live in <see cref="GameSession"/> (Hommage.Core);
    /// this component only draws the current state and forwards clicks and keys.
    /// Keys: Space = step the fight, P = auto-play, S = skip the fight, Enter = end turn / next round.
    /// Command line: -hommageDemo &lt;folder&gt; plays a scripted game and saves screenshots there, then quits.
    /// </summary>
    public sealed class HommageApp : MonoBehaviour
    {
        [Tooltip("Assets/Hommage/Data/units.json")]
        public TextAsset unitsJson;

        [Tooltip("Assets/Hommage/Data/ai-values.json (values for the value-based AI)")]
        public TextAsset aiValues;

        [Tooltip("Hard AI: Data/ann-weights.json, Data/ann-base-values.json and Data/opening-book.json")]
        public TextAsset annWeights, annBaseValues, openingBook;

        [Tooltip("Hard AI v2: Data/value-net.json (position judge) and Data/hard-styles.json (strategy portfolio)")]
        public TextAsset valueNet, hardStyles;

        [Tooltip("Seconds between activations when auto-playing a fight")]
        public float autoPlayDelay = 0.2f;   // pause after the animations of one step finish

        static readonly string[] Factions = { "Humans", "Elves", "Orcs", "Undead", "Mages" };

        static readonly Dictionary<string, string> Blurb = new Dictionary<string, string>
        {
            ["Humans"] = "Spears, shields, armour\nand healing priests",
            ["Elves"] = "Cheap early units,\nflyers and dragons",
            ["Orcs"] = "Heavy hitters, riders\nand cleaving trolls",
            ["Undead"] = "Endless hordes,\nreviving liches and reapers",
            ["Mages"] = "Gremlins, golems and genies;\nweakening spells and potions",
        };

        GameSession session;
        RectTransform topBar, body, midArea;
        FightView fightView;
        string yourFaction = "Humans";
        string opponentChoice = "Orcs";
        string aiChoice = "Medium";
        string heroChoice = "Random";
        ValueTable valueTable;
        bool autoPlay;
        float autoTimer;
        int shotCount;

        public GameSession Session => session;

        // ------------------------------------------------------------ lifecycle

        void Awake()
        {
            Application.targetFrameRate = 60;
            EnsureCamera();
            BuildShell();
            var data = LoadData();
            gameData = data;
            valueTable = LoadValues(data);
            session = new GameSession(data);
            session.Changed += Render;
            session.Changed += SaveGame;
            Render();
        }

        void Start()
        {
            string dir = DemoFolder();
            if (dir != null) StartCoroutine(Demo(dir));
        }

        void OnDestroy()
        {
            if (session != null) session.Changed -= Render;
        }

        GameData LoadData()
        {
            string json = unitsJson != null ? unitsJson.text : null;
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(json))
            {
                var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/units.json");
                if (asset != null) json = asset.text;
            }
#endif
            if (string.IsNullOrEmpty(json)) throw new InvalidOperationException("HommageApp needs units.json assigned to 'Units Json'.");
            return GameData.FromJson(json);
        }

        ValueTable LoadValues(GameData data)
        {
            string json = aiValues != null ? aiValues.text : null;
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(json))
            {
                var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/ai-values.json");
                if (asset != null) json = asset.text;
            }
#endif
            ValueTable.IncludeVarietyKeys = true;   // the AIs value mercenaries, merchant items and extra buildings (variety mechanics)
            if (string.IsNullOrEmpty(json)) return ValueTable.Default(data);
            try { return ValueTable.FromJson(json); }
            catch (Exception e)
            {
                Debug.LogWarning("[Hommage] ai-values.json could not be read, using starting values: " + e.Message);
                return ValueTable.Default(data);
            }
        }

        // ---------- save / resume (mobile M4): the session journal, replayed on resume ----------

        static string SavePath => System.IO.Path.Combine(Application.persistentDataPath, "hommage-save.txt");

        void SaveGame()
        {
            try
            {
                bool live = session.Phase != SessionPhase.Setup && session.Phase != SessionPhase.GameOver && session.Journal.Count > 0;
                if (live) System.IO.File.WriteAllText(SavePath, "ai|" + aiChoice + "\n" + string.Join("\n", session.Journal));
                else if (System.IO.File.Exists(SavePath)) System.IO.File.Delete(SavePath);
            }
            catch (Exception e) { Debug.LogWarning("[Hommage] Could not save: " + e.Message); }
        }

        static string[] SavedLines()
        {
            try { return System.IO.File.Exists(SavePath) ? System.IO.File.ReadAllLines(SavePath) : null; }
            catch (Exception) { return null; }
        }

        void ResumeGame(string[] lines)
        {
            autoPlay = false;
            if (lines[0].StartsWith("ai|")) aiChoice = lines[0].Substring(3) == "Value AI" ? "Medium" : lines[0].Substring(3);
            if (!session.Replay(lines.Skip(1).ToList(), MakeOpponent()))
            {
                System.IO.File.Delete(SavePath);
                Render();
            }
        }

        IPlayerController MakeOpponent()
        {
            switch (aiChoice)
            {
                case "Easy": return new EasyAI(valueTable);
                case "Hard": return MakeHard() ?? new ValueAI(valueTable, "Medium AI");
                case "Trivial AI": return new TrivialAI();
                default: return new ValueAI(valueTable, "Medium AI");
            }
        }

        NeuralBrain hardBrain;
        ValueTable hardValues;
        OpeningBook hardBook;
        ValueNet hardJudge;
        List<(string name, ValueTable table)> hardStyleTables;
        GameData gameData;

        /// <summary>The Hard AI: the trained network on its own value table, with the opening book (null if the files are missing).</summary>
        IPlayerController MakeHard()
        {
            try
            {
                if (hardBrain == null)
                {
                    string Text(TextAsset t, string path)
                    {
                        if (t != null) return t.text;
#if UNITY_EDITOR
                        var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                        if (asset != null) return asset.text;
#endif
                        return null;
                    }
                    string w = Text(annWeights, "Assets/Hommage/Data/ann-weights.json");
                    if (string.IsNullOrEmpty(w)) return null;
                    hardBrain = NeuralBrain.FromJson(w);
                    string b = Text(annBaseValues, "Assets/Hommage/Data/ann-base-values.json");
                    hardValues = string.IsNullOrEmpty(b) ? valueTable : ValueTable.FromJson(b);
                    string ob = Text(openingBook, "Assets/Hommage/Data/opening-book.json");
                    hardBook = string.IsNullOrEmpty(ob) ? null : OpeningBook.FromJson(ob);
                    string vn = Text(valueNet, "Assets/Hommage/Data/value-net.json");
                    string hs = Text(hardStyles, "Assets/Hommage/Data/hard-styles.json");
                    if (!string.IsNullOrEmpty(vn) && !string.IsNullOrEmpty(hs)) { hardJudge = ValueNet.FromJson(vn); hardStyleTables = ValueTable.StylesFromJson(hs); }
                }
                Debug.Log(hardJudge != null ? $"[Hommage] Hard AI v2: search over {hardStyleTables.Count} styles with the position judge" : "[Hommage] Hard AI v1: network + opening book");
                if (hardJudge != null)   // Hard AI v2 (23 Dec): search over strategy styles, judged by the position network
                    return new SearchAI(gameData, hardBrain, hardValues, hardJudge, hardStyleTables) { Book = hardBook, OpponentModel = valueTable, Parallel = true };
                return new NeuralAI(hardBrain, hardValues, "Hard AI") { Book = hardBook, Lookahead = 2, Variations = 4, Rollouts = 12, OpponentModel = valueTable };   // look-ahead: +5-10 points (22 Dec)
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Hommage] Hard AI files could not be read, using the Medium AI: " + e.Message);
                return null;
            }
        }

        void EnsureCamera()
        {
            if (Camera.main != null) return;
            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Ui.Page;
            cam.orthographic = true;
        }

        void BuildShell()
        {
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            }

            var canvasGo = new GameObject("Hommage UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            portrait = Screen.height > Screen.width;
            ApplyScaler();

            var backdrop = Ui.Box(canvasGo.transform, Color.white, "Background");
            backdrop.sprite = Ui.BackgroundSprite();
            Ui.Stretch(backdrop.rectTransform);
            Music.Begin();
            var embers = Ui.Node("Embers", canvasGo.transform);
            Ui.Stretch(embers);
            embers.gameObject.AddComponent<Embers>();
            safeArea = Ui.Node("Safe area", canvasGo.transform);   // keeps the UI clear of notches / camera holes
            ApplySafeArea();
            topBar = Ui.Box(safeArea, new Color(Ui.Panel.r * 0.8f, Ui.Panel.g * 0.8f, Ui.Panel.b * 0.8f, 0.88f), "Top bar").rectTransform;
            topBar.anchorMin = new Vector2(0, 1);
            topBar.anchorMax = Vector2.one;
            topBar.pivot = new Vector2(0.5f, 1);
            topBar.offsetMin = new Vector2(0, -TopBarHeight);
            topBar.offsetMax = Vector2.zero;
            body = Ui.Node("Body", safeArea);
            Ui.Stretch(body, 0, TopBarHeight, 0, 0);
            Tooltip.Create(canvasGo.GetComponent<Canvas>());
        }

        RectTransform safeArea;
        Rect lastSafe;
        CanvasScaler scaler;
        /// <summary>Portrait layout (mobile M2): taller top bar, stacked panels. Switches when the screen rotates.</summary>
        bool portrait;
        float TopBarHeight => (portrait ? 112 : 64) * (Ui.Mobile ? 1.1f : 1f);

        void ApplyScaler()
        {
            // Landscape 1600x900; portrait 900x1600 sized by width. Phones in landscape size by height (wider screens get more width).
            // Phones: a smaller reference size, so everything is about 1.25x bigger (the shop and setup scroll when needed).
            scaler.referenceResolution = Ui.Mobile ? (portrait ? new Vector2(720, 1280) : new Vector2(1280, 720))
                                                   : (portrait ? new Vector2(900, 1600) : new Vector2(1600, 900));
            scaler.matchWidthOrHeight = portrait ? 0f : Ui.Mobile ? 1f : 0.5f;
        }

        void ApplySafeArea()
        {
            var s = Screen.safeArea;
            lastSafe = s;
            if (Screen.width <= 0 || Screen.height <= 0) { Ui.Stretch(safeArea); return; }
            safeArea.anchorMin = new Vector2(s.xMin / Screen.width, s.yMin / Screen.height);
            safeArea.anchorMax = new Vector2(s.xMax / Screen.width, s.yMax / Screen.height);
            safeArea.offsetMin = safeArea.offsetMax = Vector2.zero;
        }

        void Update()
        {
            if (safeArea != null && Screen.safeArea != lastSafe) ApplySafeArea();
            if (scaler != null && (Screen.height > Screen.width) != portrait)
            {
                portrait = !portrait;
                ApplyScaler();
                topBar.offsetMin = new Vector2(0, -TopBarHeight);
                Ui.Stretch(body, 0, TopBarHeight, 0, 0);
                fightView = null;   // rebuild every screen for the new layout
                Render();
            }
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame && session.Phase == SessionPhase.Fighting) { autoPlay = false; session.StepFight(); }
                if (kb.pKey.wasPressedThisFrame && session.Phase == SessionPhase.Fighting) ToggleAutoPlay();
                if ((kb.sKey.wasPressedThisFrame || kb.fKey.wasPressedThisFrame) && session.Phase == SessionPhase.Fighting) ToggleFastForward();
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Continue();
            }

            if (!autoPlay) return;
            if (session.Phase != SessionPhase.Fighting) { autoPlay = false; SetFast(false); Render(); return; }
            if (fightView != null && fightView.Busy) { autoTimer = 0; return; }   // let the animations finish
            autoTimer += Time.deltaTime;
            if (autoTimer < (fastForward ? 0f : autoPlayDelay)) return;
            autoTimer = 0;
            session.StepFight();
        }

        void Continue()
        {
            if (session.Phase == SessionPhase.Buying && session.Player(GameSession.You).PendingOffer == null)
            {
                if (session.Game.ActiveModifier != null && modifierSeenRound != session.Round) { modifierSeenRound = session.Round; Render(); }   // Enter closes the popup first
                else session.EndTurn();
            }
            else if (session.Phase == SessionPhase.FightOver) NextRound();
        }

        /// <summary>Next round, with the sound of the round's income.</summary>
        void NextRound()
        {
            Sfx.Play("income");
            session.NextRound();
        }

        bool fastForward;
        const float FastSpeed = 5f;

        void SetFast(bool on)
        {
            fastForward = on;
            if (fightView != null) fightView.SpeedBoost = on ? FastSpeed : 1f;
        }

        /// <summary>Fast forward (replaces Skip): plays the fight on auto at 5x speed, animations included; press again for normal speed.</summary>
        void ToggleFastForward()
        {
            SetFast(!fastForward);
            autoPlay = true;
            autoTimer = autoPlayDelay;
            Render();
        }

        void SkipFight()
        {
            autoPlay = false;
            if (fightView != null) fightView.SkipNext = true;
            session.SkipFight();
        }

        void ToggleAutoPlay()
        {
            autoPlay = !autoPlay;
            if (!autoPlay) SetFast(false);
            autoTimer = autoPlayDelay; // first step right away
            Render();
        }

        void StartGame()
        {
            string opponent = opponentChoice == "Random" ? Factions[UnityEngine.Random.Range(0, Factions.Length)] : opponentChoice;
            string mine = yourFaction == "Random" ? Factions[UnityEngine.Random.Range(0, Factions.Length)] : yourFaction;
            autoPlay = false;
            session.StartGame(mine, opponent, (ulong)DateTime.Now.Ticks, opponent: MakeOpponent(), yourHero: heroChoice == "Random" || yourFaction == "Random" ? null : heroChoice);
        }

        // ------------------------------------------------------------ drawing

        void Render()
        {
            Tooltip.Hide();
            if (tutorialPanel != null) { Destroy(tutorialPanel); tutorialPanel = null; }
            Ui.Clear(topBar);
            RenderTopBar();
            bool fightPhase = session.Phase == SessionPhase.Fighting || session.Phase == SessionPhase.FightOver || session.Phase == SessionPhase.GameOver;
            if (fightPhase && fightView != null && fightView.Fight == session.Fight && midArea != null)
            {
                // Same fight: keep the animated table, refresh the log and controls.
                Ui.Clear(midArea);
                Middle(midArea, session.Fight);
                fightView.Advance();
                TutorialTip();
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                return;
            }
            if (session.Phase == SessionPhase.Buying) { Remember(shopScrollArea, ref shopScroll); Remember(recruitAllArea, ref recruitAllScroll); }
            else { shopScroll = 1; armyPopup = 0; recruitTier = 0; recruitAll = false; recruitAllScroll = 1; }
            Remember(setupScrollArea, ref setupScroll);
            Ui.Clear(body);
            fightView = null;
            midArea = null;
            shopScrollArea = null;
            setupScrollArea = null;
            recruitAllArea = null;
            modalThisRender = null;
            switch (session.Phase)
            {
                case SessionPhase.Setup: RenderSetup(); break;
                case SessionPhase.Buying: RenderBuy(); break;
                default: RenderFight(); break;
            }
            modalLastRender = modalThisRender;
            bumpUnit = null;
            TutorialTip();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        // ------------------------------------------------------------ tutorial

        bool tutorialOn;
        readonly HashSet<string> tutorialSeen = new HashSet<string>();
        GameObject tutorialPanel;

        /// <summary>The guided first game: Humans (Gwendalyn) against the Easy AI's Orcs, with tips as each idea comes up.</summary>
        void StartTutorial()
        {
            tutorialOn = true;
            tutorialSeen.Clear();
            aiChoice = "Easy";
            autoPlay = false;
            session.StartGame("Humans", "Orcs", (ulong)DateTime.Now.Ticks, opponent: MakeOpponent(), yourHero: "Gwendalyn");
        }

        static readonly (string id, string title, string text)[] TutorialSteps =
        {
            ("welcome", "Welcome to Hommage", "You and the AI each build an army. Every round you both buy, then the two armies fight on their own. Win the fight to score a point. First to 10 points, and ahead, wins the game."),
            ("gold", "Gold", "Your gold is the coin in the top bar. You start with 10, and from round 2 both players get the same random income each round (1.5 to 1.9 times the round number). Gold you don't spend carries over."),
            ("cards", "Unit cards", "Each card is a unit: the coin is its cost, the sword its attack, the heart its health and the shield its armour. Keywords sit under the stats: press and hold one (or hover with a mouse) to read its rules."),
            ("tiers", "Tiers, buildings and banks", "Units come in five tiers, one row each. Your Tier 1 building is free. Build a tier's building to unlock its unit, and its upgrade building (T1.5, T2.5 ...) for the stronger one. A tier's two units share one bank: buying takes a unit from it, and the bar under the tier shows when it refills."),
            ("locks", "Padlocks and red prices", "A padlock means a rule is in the way: the building isn't built, the bank is empty, or your hero forbids it. A red price only means you're short of gold."),
            ("buy", "Your first turn", "Try it: buy a Spearman, or build T2 and buy a Crossbowman. Auto-buy shows what the AI would do. Press End turn when you're done."),
            ("fight", "The fight", "Both armies line up and units attack in turn, front first. Ranged and Flying units hit past the front line. Step through with Space, play it with P, or fast forward with F."),
            ("points", "Scoring", "The side with units left standing wins the round and scores a point; a draw scores for both. Every unit you own fights again next round, so your army keeps growing."),
            ("upgrade", "Upgrading", "Once a tier's upgrade building is built, Upgrade turns one of your base units into the upgraded unit, for the difference in price. Both come from the same bank."),
            ("modifier", "Round modifiers", "Most rounds have a modifier that changes the rules for that round only. It's shown when the round starts."),
            ("items", "Items", "Every 4th round you choose one of two items. Items last for the rest of the game."),
            ("faction", "Faction buildings", "The bottom row holds your faction buildings. Pairing buildings make a tier's units fight in pairs (Horde units in threes); the unique building gives your faction a special bonus. They're expensive, so plan for them."),
            ("hero", "Your hero", "Your hero changes your rules for the whole game (see Your army)."),
            ("end", "That's the basics", "Tutorial complete. Keep playing this game, or start a new one from the top bar. You can turn tips back on with the Tutorial button on the start screen."),
        };

        bool TutorialApplies(string id)
        {
            if (session.Game == null) return false;
            var ph = session.Phase;
            int round = session.Round;
            bool buying = ph == SessionPhase.Buying;
            var you = session.Player(GameSession.You);
            switch (id)
            {
                case "welcome": case "gold": case "cards": case "tiers": case "locks": case "buy": return buying && round == 1;
                case "fight": return ph == SessionPhase.Fighting;
                case "points": return ph == SessionPhase.FightOver;
                case "upgrade": return buying && round >= 2;
                case "modifier": return buying && session.Game.ActiveModifier != null;
                case "items": return buying && you.PendingOffer != null;
                case "faction": case "hero": return buying && round >= 3;
                case "end": return buying && round >= 5;
                default: return false;
            }
        }

        void TutorialTip()
        {
            if (!tutorialOn || session.Phase == SessionPhase.Setup || session.Phase == SessionPhase.GameOver) return;
            foreach (var step in TutorialSteps)
            {
                if (tutorialSeen.Contains(step.id) || !TutorialApplies(step.id)) continue;
                if (step.id == "end" && TutorialSteps.Any(s => s.id != "end" && !tutorialSeen.Contains(s.id))) continue;
                var hero = session.Player(GameSession.You).Hero;
                ShowTip(step.id, step.title, step.id == "hero" && hero != null
                    ? $"Your hero changes your rules for the whole game (see Your army). {hero.Name}: {hero.Text}" : step.text);
                return;
            }
        }

        void ShowTip(string id, string title, string text)
        {
            var panel = Ui.Box(body, new Color(0.13f, 0.15f, 0.2f, 0.97f), "Tutorial");
            panel.raycastTarget = true;
            tutorialPanel = panel.gameObject;
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = Ui.Accent;
            outline.effectDistance = new Vector2(2, 2);
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 1);
            float w = Mathf.Min(portrait ? 680 : 640, body.rect.width - 24);
            r.sizeDelta = new Vector2(w, (portrait ? 250 : 200) * Ui.TextScale);
            r.anchoredPosition = new Vector2(0, -10);
            var col = Ui.Column(panel.transform, 10, 20);
            Ui.Stretch((RectTransform)col.transform);
            int index = Array.FindIndex(TutorialSteps, s => s.id == id) + 1;
            Ui.Label(col.transform, $"<b>{title}</b>  <size=13><color={Ui.MutedHex}>tip {index} of {TutorialSteps.Length}</color></size>", 20, Ui.Accent);
            Ui.Layout(Ui.Label(col.transform, text, 15), flexH: 1);
            var row = Ui.Row(col.transform, 10);
            Ui.Layout(row, prefH: 40 * Ui.TextScale);
            var skip = Ui.Btn(row.transform, "Skip tutorial", () => { tutorialOn = false; Render(); }, Ui.Raised, 14);
            Ui.Layout(skip, flexW: 1, prefH: 40 * Ui.TextScale);
            var next = Ui.Btn(row.transform, id == "end" ? "Finish" : "Got it", () => { tutorialSeen.Add(id); if (id == "end") tutorialOn = false; Render(); }, Ui.Accent, 16);
            next.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(next, flexW: 2, prefH: 40 * Ui.TextScale);
            row.childForceExpandHeight = false;
        }

        static string Stat(string label, string value) =>
            $"<size=12><color={Ui.MutedHex}>{label}</color></size>\n<b>{value}</b>";

        void RenderTopBar()
        {
            RectTransform host = topBar;
            if (portrait)
            {
                var rows = Ui.Column(topBar, 2, 0, "Top rows");
                Ui.Stretch((RectTransform)rows.transform, 14, 4, 10, 4);
                host = (RectTransform)rows.transform;
            }
            var row = Ui.Row(host, portrait ? 16 : 28, 0, "Top row");
            if (portrait) Ui.Layout(row, prefH: 50); else Ui.Stretch((RectTransform)row.transform, 22, 6, 16, 6);
            var trim = Ui.Box(topBar, new Color(Ui.Accent.r, Ui.Accent.g, Ui.Accent.b, 0.45f), "Trim");
            trim.rectTransform.anchorMin = Vector2.zero; trim.rectTransform.anchorMax = new Vector2(1, 0);
            trim.rectTransform.pivot = new Vector2(0.5f, 0); trim.rectTransform.sizeDelta = new Vector2(0, 2);
            if (!(portrait && session.Game != null))   // portrait in a game: no room for the title
            {
                var logo = Ui.Label(row.transform, "Hommage", 28, Ui.Accent);
                logo.font = Ui.LogoFont;
                logo.horizontalOverflow = HorizontalWrapMode.Overflow;
                var glow = logo.gameObject.AddComponent<Shadow>();
                glow.effectColor = new Color(0, 0, 0, 0.7f);
                glow.effectDistance = new Vector2(2, -2);
                Ui.Layout(logo, prefW: 190 * Ui.TextScale);
            }
            if (session.Game == null)
            {
                Ui.Layout(Ui.Label(row.transform, "Auto-battler prototype · you against an AI", 16, Ui.Muted), flexW: 1);
                SoundToggle(row.transform);
                return;
            }
            var you = session.Player(GameSession.You);
            var opp = session.Player(GameSession.Opponent);
            Ui.Layout(Ui.Label(row.transform, Stat("ROUND", session.Round.ToString()), 20), prefW: 70 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("YOU", $"<color={Ui.FactionHex(you.Faction.Name)}>{you.Faction.Name}</color>"), 20), prefW: 100 * Ui.TextScale);
            var gold = Ui.Label(row.transform, Stat("GOLD", "     " + you.Gold), 20);
            Ui.Layout(gold, prefW: 76 * Ui.TextScale);
            if (shownGold >= 0 && shownGold != you.Gold)   // the gold count rolls to its new value
            {
                var roll = gold.gameObject.AddComponent<RollingNumber>();
                roll.Label = gold; roll.From = shownGold; roll.To = you.Gold;
                roll.Format = Stat("GOLD", "     {0}").Replace("{", "{{").Replace("}", "}}").Replace("{{0}}", "{0}");
                gold.gameObject.AddComponent<Bump>().Peak = 1.08f;
            }
            shownGold = you.Gold;
            var coinIcon = Ui.Icon(gold.transform, Ui.IconKind.Coin, 20 * Ui.TextScale);
            coinIcon.rectTransform.anchorMin = coinIcon.rectTransform.anchorMax = new Vector2(0, 0.28f);
            coinIcon.rectTransform.anchoredPosition = new Vector2(10 * Ui.TextScale, 0);
            Ui.Layout(Ui.Label(row.transform, Stat("POINTS", $"{you.Points} / {session.Game.Rules.PointsToWin}"), 20), prefW: 80 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("ARMY", you.Army.Count.ToString()), 20), prefW: 60 * Ui.TextScale);
            Ui.Spacer(row.transform, flexW: 1);
            if (portrait)
            {
                Ui.Layout(Ui.Btn(row.transform, "New game", () => { autoPlay = false; session.Reset(); }, size: 15), prefW: 120, prefH: 40);
                row = Ui.Row(host, 16, 0, "Opponent row");
                Ui.Layout(row, prefH: 50);
            }
            Ui.Layout(Ui.Label(row.transform, Stat("OPPONENT · " + session.OpponentController.Name.ToUpperInvariant(), $"<color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color>"), 20), prefW: 150 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("POINTS", opp.Points.ToString()), 20), prefW: 64 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("ARMY", opp.Army.Count.ToString()), 20), prefW: 54 * Ui.TextScale);
            SoundToggle(row.transform);
            if (!portrait) Ui.Layout(Ui.Btn(row.transform, "New game", () => { autoPlay = false; session.Reset(); }, size: 15), prefW: 120, prefH: 40);
        }

        /// <summary>Gold shown in the top bar last time (-1: none), so a change can roll.</summary>
        int shownGold = -1;

        /// <summary>One audio button that cycles: everything on, music off (effects only), all muted.</summary>
        void SoundToggle(Transform parent)
        {
            string label = Sfx.Muted ? "Audio: muted" : Music.Muted ? "Audio: effects" : "Audio: on";
            var b = Ui.Btn(parent, label, () =>
            {
                if (!Sfx.Muted && !Music.Muted) Music.Muted = true;
                else if (!Sfx.Muted) Sfx.Muted = true;
                else { Sfx.Muted = false; Music.Muted = false; }
                Render();
            }, Ui.Raised, 14, dim: Sfx.Muted);
            Ui.Layout(b, prefW: 128, prefH: 40, flexW: 0);
        }

        // ------------------------------------------------------------ setup

        void RenderSetup()
        {
            shownGold = -1;
            var panel = Ui.Round(Ui.Box(body, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.94f), "Setup"), 16, Ui.Shape.Panel, shadow: true);
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = portrait ? new Vector2(860, 1420) : new Vector2(1060, 820);
            VerticalLayoutGroup col;
            if (Ui.Mobile)
            {
                // Phones: fill the screen and scroll.
                Ui.Stretch(r, 12, 12, 12, 12);
                var area = Ui.Node("Setup scroll", panel.transform);
                Ui.Stretch(area, 20, 16, 20, 16);
                setupScrollArea = area;
                col = ScrollColumn(area, 12, ref setupScroll);
            }
            else
            {
                col = Ui.Column(panel.transform, 12, 28);
                Ui.Stretch((RectTransform)col.transform);
            }

            Ui.Title(col.transform, "Choose your faction", 32, Ui.Accent);
            var mine = Ui.Row(col.transform, 16);
            Ui.Layout(mine, prefH: Ui.Mobile ? 150 : 170);
            foreach (var f in Factions.Concat(new[] { "Random" }))
            {
                string faction = f;
                FactionButton(mine.transform, faction, faction == "Random" ? "any of the four,\nchosen at the start" : Blurb[faction], yourFaction == faction, () => { yourFaction = faction; heroChoice = "Random"; Render(); });
            }

            Ui.Title(col.transform, "Your hero", 24, Ui.Accent);
            var heroes = Ui.Row(col.transform, 16);
            Ui.Layout(heroes, prefH: 74);
            foreach (var h in Heroes.For(yourFaction).Select(h => h.Name).Concat(new[] { "Random" }))
            {
                string name = h;
                var hero = Heroes.Named(name);
                string label = hero == null ? "<b>Random</b>\n<size=12>one of your heroes, chosen at the start</size>" : $"<b>{name}</b>";
                bool selected = heroChoice == name;
                var b = Ui.Btn(heroes.transform, label, () => { heroChoice = name; Render(); }, selected ? (hero == null ? Ui.Accent : Ui.FactionColor(yourFaction)) : Ui.Raised, 17);
                if (selected && hero == null) b.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(b, flexW: 1, flexH: 1);
            }
            var chosen = Heroes.Named(heroChoice);
            Ui.Layout(Ui.Label(col.transform, chosen != null ? $"<b>{chosen.Name}:</b> {chosen.Text}"
                : yourFaction == "Random" ? "A random faction and hero: you'll see which at the start. The opponent's hero is always random."
                : "A random hero: you'll see which at the start. The opponent's hero is always random.", 14, Ui.Muted), prefH: 36);

            Ui.Title(col.transform, "Opponent", 24, Ui.Accent);
            var theirs = Ui.Row(col.transform, 16);
            Ui.Layout(theirs, prefH: 60);
            foreach (var f in Factions.Concat(new[] { "Random" }))
            {
                string faction = f;
                bool selected = opponentChoice == faction;
                var b = Ui.Btn(theirs.transform, faction, () => { opponentChoice = faction; Render(); },
                    selected ? (faction == "Random" ? Ui.Accent : Ui.FactionColor(faction)) : Ui.Raised, 18);
                Ui.Layout(b, prefW: portrait ? 146 : 215, flexH: 1);
            }

            var ais = Ui.Row(col.transform, 16);
            Ui.Layout(ais, prefH: 52);
            foreach (var ai in new[] { "Easy", "Medium", "Hard" })
            {
                string choice = ai;
                string label = ai == "Easy" ? "<b>Easy</b>  <size=13>sometimes buys carelessly</size>"
                    : ai == "Medium" ? "<b>Medium</b>  <size=13>weighs every purchase</size>"
                    : "<b>Hard</b>  <size=13>plans ahead, adapts its strategy</size>";
                var b = Ui.Btn(ais.transform, label, () => { aiChoice = choice; Render(); }, aiChoice == choice ? Ui.Accent : Ui.Raised, 17);
                if (aiChoice == choice) b.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(b, prefW: portrait ? 250 : 300, flexH: 1, flexW: 1);
            }

            Ui.Label(col.transform,
                $"First to 10 points wins. You start with 10 gold and your Tier 1 building. From round 2 both players get the same random income, {new GameRules().RandomIncomeMin:0.##}–{new GameRules().RandomIncomeMax:0.##} × the round number.\n" +
                "Every unit you own fights every round. Build a tier's building to unlock its unit; the upgrade building unlocks the upgraded unit.\n" +
                "Every 4th round (4, 8 ... 20) you choose one of two items, tier 1 to tier 5.\n" +
                "Keys: <b>Enter</b> end turn / next round · <b>Space</b> step the fight · <b>P</b> auto-play · <b>F</b> fast forward.",
                15, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            var saved = SavedLines();
            if (saved != null && saved.Length > 1)
            {
                var head = saved.FirstOrDefault(l => l.StartsWith("start|"))?.Split('|');
                int rounds = saved.Count(l => l == "next") + 1;
                var resume = Ui.Btn(col.transform, head == null ? "Resume game" : $"Resume your game: {head[1]} vs {head[2]}, round {rounds}", () => ResumeGame(saved), Ui.Good, 20);
                resume.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(resume, prefH: 50);
            }
            var buttons = Ui.Row(col.transform, 16);
            Ui.Layout(buttons, prefH: 58);
            var tut = Ui.Btn(buttons.transform, "<b>Tutorial</b>  <size=13>a guided first game</size>", StartTutorial, Ui.Raised, 18);
            Ui.Layout(tut, flexW: 1, flexH: 1);
            var start = Ui.Btn(buttons.transform, "Start game", () => { tutorialOn = false; StartGame(); }, Ui.Accent, 22, sound: "confirm");
            Ui.Layout(start, flexW: 2, flexH: 1);
            start.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
        }

        /// <summary>A faction card: its tier 5 unit's art behind a dark fade, the name in the title font, the blurb below.</summary>
        void FactionButton(Transform parent, string faction, string blurb, bool selected, UnityEngine.Events.UnityAction onClick)
        {
            bool random = faction == "Random";
            Color tint = random ? Ui.Accent : Ui.FactionColor(faction);
            var b = Ui.Btn(parent, "", onClick, selected ? Color.Lerp(Ui.Raised, tint, 0.75f) : Color.Lerp(Ui.Raised, tint, 0.18f), 18);
            Ui.Layout(b, flexW: 1, flexH: 1);
            var root = b.transform;
            var caption = b.GetComponentInChildren<UnityEngine.UI.Text>();
            if (caption != null) caption.gameObject.SetActive(false);
            var t5 = random ? null : session.Data.Faction(faction).Lines.Last().Base;
            var tex = t5 == null ? null : CardView.ArtFor(t5.Name);
            if (tex != null)
            {
                var pic = Ui.Node("Art", root).gameObject.AddComponent<RawImage>();
                pic.texture = tex;
                pic.raycastTarget = false;
                pic.color = new Color(1, 1, 1, selected ? 0.95f : 0.55f);
                var pr = pic.rectTransform;
                pr.anchorMin = new Vector2(0.5f, 0.5f); pr.anchorMax = new Vector2(0.5f, 1);
                pr.pivot = new Vector2(0.5f, 1);
                pr.offsetMin = new Vector2(-46, 0); pr.offsetMax = new Vector2(46, -8);
                pic.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.HeightControlsWidth;
            }
            else
            {
                var mono = Ui.Title(root, random ? "?" : faction.Substring(0, 1), 48, new Color(1, 1, 1, selected ? 0.9f : 0.35f), TextAnchor.UpperCenter);
                Ui.Stretch(mono.rectTransform, 4, 6, 4, 0);
            }
            var fade = Ui.Box(root, new Color(0, 0, 0, 0.45f), "Fade");
            Ui.Place(fade.rectTransform, 0, 0, 1, 0.5f, 3, 3, 3, 0);
            var name = Ui.Title(root, faction, 24, selected && random ? Ui.Page : Ui.Ink, TextAnchor.MiddleCenter);
            Ui.Place(name.rectTransform, 0, 0.25f, 1, 0.5f, 4, 0, 4, 0);
            name.gameObject.AddComponent<Shadow>().effectColor = new Color(0, 0, 0, 0.8f);
            var info = Ui.Label(root, blurb.Replace("\n", " "), 12, new Color(1, 1, 1, 0.85f), TextAnchor.UpperCenter);
            Ui.Place(info.rectTransform, 0, 0, 1, 0.23f, 6, 4, 6, 0);
            if (selected)
            {
                var ring = Ui.Round(Ui.Box(root, new Color(tint.r, tint.g, tint.b, 0.9f), "Selected"), 8, Ui.Shape.Flat);
                Ui.Stretch(ring.rectTransform, -3, -3, -3, -3);
                ring.transform.SetAsFirstSibling();
            }
        }

        // ------------------------------------------------------------ buy phase

        void RenderBuy()
        {
            var you = session.Player(GameSession.You);
            var opp = session.Player(GameSession.Opponent);
            var game = session.Game;
            float sideFrac = portrait ? 0 : 0.22f;
            float bottomH = portrait ? 128 * Ui.TextScale : 0;   // portrait: a compact control bar

            var shop = Ui.Node("Shop", body);
            shopScrollArea = shop;
            if (portrait) Ui.Place(shop, 0, 0, 1, 1, 10, bottomH + 14, 10, 8);
            else Ui.Place(shop, 0, 0, 1 - sideFrac, 1, 14, 12, 8, 10);

            // Build screen (user's layout, 23 Dec): every building on the main screen; units are bought in a Recruit window per tier.
            float shopH = body.rect.height - (portrait ? bottomH + 22 : 22);
            float header = 28 * Ui.TextScale, facRow = (portrait ? 116 : 92) * Ui.TextScale;
            var lines = you.Faction.Lines;
            var extras = Extras.For(you.Faction.Name, game.Rules).Where(e => e.Requires == null).ToList();
            int extraRows = extras.Count == 0 ? 0 : (portrait ? extras.Count : (extras.Count + 1) / 2);
            float extraH = (portrait ? 92 : 100) * Ui.TextScale;
            bool twoCol = false;   // one tier per row: room for each building's Build button beside its card
            int rows = twoCol ? (lines.Count + 1) / 2 : lines.Count;
            float rowH = Mathf.Clamp((shopH - header - facRow - extraRows * (extraH + 8) - 8 * (rows + 3)) / rows, 84, 180);
            var col = ScrollColumn(shop, 8, ref shopScroll);
            string bf = game.ActiveBattlefield != null
                ? $"   <color={Ui.AccentHex}><size=15>Battlefield: {game.ActiveBattlefield.Name} ({game.ActiveBattlefield.Description}) · {game.BattlefieldRoundsLeft} round{(game.BattlefieldRoundsLeft == 1 ? "" : "s")} left</size></color>"
                : "";
            if (portrait)
            {
                Ui.Layout(Ui.Title(col.transform, "Build", 22, Ui.Accent), prefH: header);
                if (bf.Length > 0) Ui.Layout(Ui.Label(col.transform, bf.Trim(), 13), prefH: 36 * Ui.TextScale);
            }
            else Ui.Layout(Ui.Title(col.transform, $"Build  <color={Ui.MutedHex}><size=14>Tap Recruit to buy a tier's units.</size></color>{bf}", 22, Ui.Accent), prefH: header);
            for (int i = 0; i < lines.Count; i += twoCol ? 2 : 1)
            {
                if (!twoCol) { BuildRow(col.transform, you, lines[i], rowH); continue; }
                var pair = Ui.Row(col.transform, 8);
                Ui.Layout(pair, prefH: rowH);
                BuildRow(pair.transform, you, lines[i], rowH);
                if (i + 1 < lines.Count) BuildRow(pair.transform, you, lines[i + 1], rowH);
                else Ui.Layout(Ui.Node("Empty", pair.transform), flexW: 1);
            }
            if (you.Rules.UseFactionBuildings) FactionBuildingRow(col.transform, you, facRow);
            for (int i = 0; i < extras.Count; i += portrait ? 1 : 2)
            {
                var pair = Ui.Row(col.transform, 8);
                Ui.Layout(pair, prefH: extraH);
                ExtraCell(pair.transform, you, extras[i]);
                if (!portrait)
                {
                    if (i + 1 < extras.Count) ExtraCell(pair.transform, you, extras[i + 1]);
                    else Ui.Layout(Ui.Node("Empty", pair.transform), flexW: 1);
                }
            }

            var side = Ui.Round(Ui.Box(body, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.92f), "Side"), 12, Ui.Shape.Panel, shadow: true);
            if (portrait) Ui.Place(side.rectTransform, 0, 0, 1, 0, 10, 8, 10, -bottomH);
            else Ui.Place(side.rectTransform, 1 - sideFrac, 0, 1, 1, 6, 12, 14, 10);
            var sc = Ui.Column(side.transform, 8, 12);
            Ui.Stretch((RectTransform)sc.transform);

            var armies = portrait ? (Transform)Ui.Row(sc.transform, 8).transform : sc.transform;
            if (portrait) Ui.Layout((Component)armies, prefH: 40 * Ui.TextScale);
            ArmyButton(armies, $"Your army · {you.Army.Count} ›", 1);
            ArmyButton(armies, $"<color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color> army ›", 2);
            var all = Ui.Btn(armies, "All units ›", () => { recruitAll = true; Render(); }, Color.Lerp(Ui.Raised, Ui.Accent, 0.35f), 15, sound: "open");
            Ui.Layout(all, prefH: 40 * Ui.TextScale, flexW: 1);
            if (you.CampOffer != null) EventButton(armies, $"Mercenary camp ›", () => { campSeenRound = 0; Render(); });
            if (you.MerchantOffer != null) EventButton(armies, $"Merchant ›", () => { merchantSeenRound = 0; Render(); });

            if (!portrait)
            {
                if (you.HasExtra(Extras.Graveyard)) Ui.Label(sc.transform, $"Corpses: <b>{you.Corpses}</b> / {game.Rules.GraveyardCap}  <color={Ui.MutedHex}><size=12>({game.Rules.CorpsesPerGold} = 1 gold)</size></color>", 14);
                var taken = session.TakenThisTurn;
                if (taken.Count > 0)
                {
                    Ui.Label(sc.transform, "This turn", 16, style: FontStyle.Bold);
                    Ui.Label(sc.transform, string.Join("\n", taken.Select(a => "· " + GameSession.Describe(a))), 13, Ui.Muted);
                }
                Ui.Spacer(sc.transform, flexH: 1);
                if (!string.IsNullOrEmpty(session.Message)) Ui.Label(sc.transform, session.Message, 14, Ui.Accent);
            }
            else if (!string.IsNullOrEmpty(session.Message))
            {
                var msg = Ui.Label(sc.transform, session.Message, 12, Ui.Accent);
                msg.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Layout(msg, prefH: 18 * Ui.TextScale);
            }
            var controls = portrait ? (Transform)Ui.Row(sc.transform, 8).transform : sc.transform;
            if (portrait) Ui.Layout((Component)controls, prefH: 46 * Ui.TextScale);
            var auto = Ui.Btn(controls, "Auto-buy", () => session.AutoBuy(), size: 15);
            Ui.Layout(auto, prefH: 42, flexW: 1);
            var end = Ui.Btn(controls, "End turn · Enter", () => { Sfx.Play("card"); session.EndTurn(); }, Ui.Accent, 18, sound: "confirm");
            end.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(end, prefH: 52, flexW: 1);

            // Round title card: sweeps in at the start of each buy phase (not round 1), fades on its own.
            if (roundCardShown != session.Round && session.Round > 1 && session.TakenThisTurn.Count == 0)
            {
                roundCardShown = session.Round;
                var host = Ui.Node("Round card", shop);
                Ui.Stretch(host);
                var strip = Ui.Box(host, new Color(0.04f, 0.05f, 0.07f, 0.9f), "Strip");
                strip.sprite = Ui.RoundedSprite(14, Ui.Shape.Panel);
                strip.type = Image.Type.Sliced;
                var sr = strip.rectTransform;
                sr.anchorMin = new Vector2(0.18f, 0.42f); sr.anchorMax = new Vector2(0.82f, 0.58f);
                sr.offsetMin = sr.offsetMax = Vector2.zero;
                var title = Ui.Label(strip.transform, $"Round {session.Round}", 34, Ui.Accent, TextAnchor.MiddleCenter);
                title.font = Ui.LogoFont;
                title.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(title.rectTransform, 0, 0.38f, 1, 1);
                var sub = Ui.Label(strip.transform, $"+{session.Game.CurrentIncome} gold" + (game.ActiveBattlefield != null ? $" · {game.ActiveBattlefield.Name}" : ""), 15, Ui.Ink, TextAnchor.MiddleCenter);
                Ui.Place(sub.rectTransform, 0, 0.05f, 1, 0.42f);
                var card = host.gameObject.AddComponent<ResultBanner>();
                card.Ready = () => true;
                card.Hold = 1.1f;
                card.Strip = sr;
            }

            // One popup at a time, most urgent first.
            bool newBattlefield = game.ActiveBattlefield != null && game.BattlefieldLastRound - Battlefields.Duration + 1 == session.Round;
            if (you.PendingOffer != null) ItemOffer(you);
            else if (you.CampOffer != null && campSeenRound != session.Round) CampPopup(you);
            else if (you.MerchantOffer != null && merchantSeenRound != session.Round) MerchantPopup(you);
            else if ((game.ActiveModifier != null || newBattlefield) && modifierSeenRound != session.Round)
                ModifierPopup(string.Join("\n\n", new[]
                {
                    game.ActiveModifier?.Name,
                    newBattlefield ? $"Battlefield for {Battlefields.Duration} rounds: {game.ActiveBattlefield.Name}. {game.ActiveBattlefield.Description}." : null,
                }.Where(t => t != null)));
            else if (recruitAll) RecruitAllWindow(you);
            else if (recruitTier > 0) RecruitWindow(you, recruitTier);
            else if (armyPopup != 0) ArmyPopup(armyPopup == 1 ? you : opp, armyPopup == 1);
        }

        /// <summary>The modal drawn by the current render and the one before (a modal eases in only when it first appears).</summary>
        string modalThisRender, modalLastRender;

        /// <summary>Last round whose title card was shown.</summary>
        int roundCardShown;

        /// <summary>The All units window: open, showing only what can be bought now, and its scroll position.</summary>
        bool recruitAll, recruitAllBuyableOnly = true;
        RectTransform recruitAllArea;
        float recruitAllScroll = 1;

        /// <summary>
        /// Every unit in one window (user, 23 Dec): a row per tier with each unit's portrait, stats, keywords and its
        /// Buy / Max / Upgrade buttons (and corpse purchases with a Graveyard). "Buyable now" hides what you can't buy this turn.
        /// </summary>
        void RecruitAllWindow(PlayerState you)
        {
            var col = Modal("All units", 1220, 900, null);
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            Ui.Layout(Ui.Title(head.transform, $"All units   <color={Ui.MutedHex}><size=15>you have {you.Gold} gold{(you.HasExtra(Extras.Graveyard) ? $", {you.Corpses} corpses" : "")}</size></color>", 24, Ui.Accent), flexW: 1);
            var filter = Ui.Btn(head.transform, recruitAllBuyableOnly ? "Showing: buyable now" : "Showing: all units",
                () => { recruitAllBuyableOnly = !recruitAllBuyableOnly; recruitAllScroll = 1; Render(); }, Ui.Raised, 14);
            Ui.Layout(filter, prefW: 200, prefH: 44);
            var close = Ui.Btn(head.transform, "Close", () => { recruitAll = false; Render(); }, Ui.Accent, 16, sound: "close");
            close.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(close, prefW: 96, prefH: 44);

            var area = Ui.Node("Units", col.transform);
            Ui.Layout(area, flexH: 1, flexW: 1);
            recruitAllArea = area;
            var list = ScrollColumn(area, 8, ref recruitAllScroll);

            bool Buyable(UnitLine line, UnitDef u) =>
                you.CanApply(TurnAction.Buy(u), out _)
                || (u.IsUpgrade && you.CanApply(TurnAction.Upgrade(line.Base), out _))
                || you.CanApply(TurnAction.CorpseBuy(u), out _);

            int shown = 0;
            float tile = 92;
            foreach (var line in you.Faction.Lines)
            {
                var units = new[] { line.Base, line.Upgrade }.Where(u => !recruitAllBuyableOnly || Buyable(line, u)).ToList();
                if (units.Count == 0) continue;
                int t = line.Tier;
                string bank = you.HasBuilding(t) ? $"bank {you.Pool(t)}" : "not built";
                // A row per tier (both units side by side); on a phone, a row per unit so each has the full width.
                HorizontalLayoutGroup NewRow(string tag)
                {
                    var rowBg = Ui.Round(Ui.Box(list.transform, new Color(Ui.Panel2.r, Ui.Panel2.g, Ui.Panel2.b, 0.9f), "Tier " + t), 10, Ui.Shape.Panel);
                    Ui.Layout(rowBg, prefH: tile + 16);
                    var r = Ui.Row(rowBg.transform, 10, 8);
                    Ui.Stretch((RectTransform)r.transform);
                    Ui.Layout(Ui.Label(r.transform, $"<size=24><b>{tag}</b></size>\n<color={Ui.MutedHex}><size=12>{bank}</size></color>", 15, Ui.Ink, TextAnchor.MiddleCenter), prefW: 70 * Ui.TextScale, flexW: 0);
                    return r;
                }
                var row = portrait ? null : NewRow("T" + t);
                foreach (var u in units)
                {
                    if (portrait) row = NewRow("T" + u.TierLabel);
                    shown++;
                    bool unlocked = u.IsUpgrade ? you.HasUpgradeBuilding(t) : you.HasBuilding(t);
                    var cell = Ui.Round(Ui.Box(row.transform, unlocked ? Ui.CardColor(u.Faction, 0.3f) : Ui.Panel, u.Name), 8, Ui.Shape.Flat);
                    Ui.Layout(cell, flexW: 1);
                    var inner = Ui.Row(cell.transform, 8, 4);
                    inner.childForceExpandHeight = false;
                    inner.childAlignment = TextAnchor.MiddleLeft;
                    Ui.Stretch((RectTransform)inner.transform);
                    var fd = you.FightDef(u);
                    var pic = Portrait(inner.transform, fd, tile, unlocked);
                    if (!you.AllowedIgnoringGold(TurnAction.Buy(u), out _) && !Buyable(line, u)) LockOverlay(pic);
                    if (bumpUnit == u.Name) pic.gameObject.AddComponent<Bump>().Peak = 1.12f;
                    int owned = you.Count(u);
                    if (owned > 0) OwnedBadge(pic, owned);
                    var info = Ui.Column(inner.transform, 3, 0);
                    info.childForceExpandWidth = false;
                    Ui.Layout(info, flexW: 1, minW: portrait ? 0 : 200);
                    string kws = fd.Keywords.Count == 0 ? "" : $"\n<color={Ui.MutedHex}><size=12>{string.Join(", ", fd.Keywords)}</size></color>";
                    Ui.Label(info.transform, $"<b>{u.Name}</b>  <color=#e08a80>{fd.Attack}</color>/<color=#8fd18f>{fd.Health}</color>  <color={Ui.MutedHex}><size=12>{you.UnitPrice(u)} gold{(owned > 0 ? $" · own {owned}" : "")}</size></color>{kws}", 14);
                    var buttons = Ui.Row(info.transform, 6);
                    buttons.childForceExpandWidth = false;
                    Ui.Layout(buttons, prefH: Ui.Mobile ? 38 : 32, flexH: 0);
                    if (u.IsUpgrade && you.UpgradeBuildingBlocked(t)) Ui.Label(buttons.transform, $"<color={Ui.MutedHex}>Not with {you.Hero.Name}</color>", 12);
                    else if (!unlocked) ActionButton(buttons.transform, "Build", u.IsUpgrade ? TurnAction.BuildUpgrade(t) : TurnAction.Build(t));
                    else
                    {
                        ActionButton(buttons.transform, "Buy", TurnAction.Buy(u));
                        int canBuy = Math.Min(you.Pool(t), you.UnitPrice(u) > 0 ? you.Gold / you.UnitPrice(u) : 0);
                        if (canBuy >= 2)
                        {
                            var max = Ui.Btn(buttons.transform, $"Max ×{canBuy}", () => BuyMax(u), Ui.Raised, 14, sound: null);
                            Ui.Layout(max, prefW: 92, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                        }
                        if (u.IsUpgrade && you.Count(line.Base) > 0) ActionButton(buttons.transform, "Upgrade", TurnAction.Upgrade(line.Base));
                        if (you.HasExtra(Extras.Graveyard) && t <= 2) CorpseButton(buttons.transform, "Raise", TurnAction.CorpseBuy(u));
                    }
                }
                if (units.Count == 1 && !portrait) Ui.Layout(Ui.Node("Empty", row.transform), flexW: 1);
            }
            if (shown == 0)
                Ui.Layout(Ui.Label(list.transform, recruitAllBuyableOnly
                    ? "Nothing you can buy right now: build a tier's building, wait for its bank, or save gold. Tap \"Showing: buyable now\" to see every unit."
                    : "No units.", 16, Ui.Muted, TextAnchor.MiddleCenter), prefH: 80);
            if (!string.IsNullOrEmpty(session.Message)) Ui.Layout(Ui.Label(col.transform, session.Message, 14, Ui.Accent), prefH: 22, flexH: 0);
        }

        /// <summary>Recruit window open for this tier (0 = closed).</summary>
        int recruitTier;
        int campSeenRound, merchantSeenRound;

        void EventButton(Transform parent, string label, UnityEngine.Events.UnityAction onClick)
        {
            var b = Ui.Btn(parent, label, onClick, Color.Lerp(Ui.Raised, Ui.Accent, 0.35f), 15);
            Ui.Layout(b, prefH: 40 * Ui.TextScale, flexW: 1);
        }

        /// <summary>A shaded modal panel over the shop; returns its content column.</summary>
        VerticalLayoutGroup Modal(string name, float width, float height, UnityEngine.Events.UnityAction onShadeClick = null)
        {
            var shade = Ui.Box(body, new Color(0, 0, 0, 0.6f), name);
            shade.raycastTarget = true;
            Ui.Stretch(shade.rectTransform);
            if (onShadeClick != null) shade.gameObject.AddComponent<Button>().onClick.AddListener(onShadeClick);
            var panel = Ui.Round(Ui.Box(shade.transform, Ui.Panel, "Panel"), 16, Ui.Shape.Panel, shadow: true);
            panel.raycastTarget = true;
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(Mathf.Min(width, body.rect.width - 24), Mathf.Min(height, body.rect.height - 24));
            modalThisRender = name;
            if (name != modalLastRender)   // newly opened: ease in with a sound (not on every redraw)
            {
                panel.gameObject.AddComponent<PopIn>();
                Sfx.Play(name == "Mercenary camp" || name == "Merchant" || name == "Item offer" ? "event" : "open");
            }
            var col = Ui.Column(panel.transform, 12, 22);
            Ui.Stretch((RectTransform)col.transform);
            return col;
        }

        /// <summary>One tier on the Build screen: its two buildings, the bank, what you own, and Recruit.</summary>
        void BuildRow(Transform parent, PlayerState you, UnitLine line, float rowH)
        {
            int t = line.Tier;
            bool built = you.HasBuilding(t);
            var bg = Ui.Round(Ui.Box(parent, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.92f), "Tier " + t), 10, Ui.Shape.Panel, shadow: true);
            Ui.Layout(bg, prefH: rowH, flexW: 1);
            var row = Ui.Row(bg.transform, 8, 5);
            Ui.Stretch((RectTransform)row.transform);

            var tagCol = Ui.Column(row.transform, 3, 0);
            tagCol.childAlignment = TextAnchor.MiddleCenter;
            tagCol.childForceExpandWidth = false;
            Ui.Layout(tagCol, prefW: 72 * Ui.TextScale, flexW: 0, minW: 72 * Ui.TextScale);
            Ui.Spacer(tagCol.transform, flexH: 1);
            string tag = built
                ? $"<size=24><b>T{t}</b></size>\n<size=12>bank {you.Pool(t)}</size>"
                : $"<size=24><b>T{t}</b></size>\n<size=11><color={Ui.MutedHex}>not built</color></size>";
            Ui.Layout(Ui.Label(tagCol.transform, tag, 15, built ? Ui.Ink : Ui.Muted, TextAnchor.MiddleCenter), prefH: 50 * Ui.TextScale);
            if (built) PoolBar(tagCol.transform, you, t);
            Ui.Spacer(tagCol.transform, flexH: 1);

            float cardH = Mathf.Min(rowH - 10, 130), cardW = Mathf.Round(cardH * 0.86f);
            foreach (bool upgrade in new[] { false, true })
            {
                var u = upgrade ? line.Upgrade : line.Base;
                bool unlocked = upgrade ? you.HasUpgradeBuilding(t) : built;
                var cell = Ui.Round(Ui.Box(row.transform, unlocked ? Ui.CardColor(u.Faction, 0.35f) : Ui.Panel2, u.Name), 8, Ui.Shape.Flat);
                Ui.Layout(cell, flexW: 1);
                var inner = Ui.Row(cell.transform, 6, 3);
                inner.childForceExpandHeight = false;
                inner.childAlignment = TextAnchor.MiddleLeft;
                Ui.Stretch((RectTransform)inner.transform);
                float tile = Mathf.Min(cardH, 118);
                var card = Portrait(inner.transform, you.FightDef(u), tile, unlocked);
                if (!unlocked) LockOverlay(card);
                if (bumpUnit == u.Name) card.gameObject.AddComponent<Bump>().Peak = 1.15f;
                int owned = you.Count(u);
                if (owned > 0) OwnedBadge(card, owned);
                var info = Ui.Column(inner.transform, 3, 0);
                info.childForceExpandWidth = false;
                info.childAlignment = TextAnchor.MiddleLeft;
                Ui.Layout(info, flexW: 1, prefH: cardH, minW: 110 * Ui.TextScale);
                Ui.Spacer(info.transform, flexH: 1);
                var fdu = you.FightDef(u);
                Ui.Label(info.transform, $"<b>{u.Name}</b>  <color=#e08a80>{fdu.Attack}</color>/<color=#8fd18f>{fdu.Health}</color>\n<color={Ui.MutedHex}><size=12>T{u.TierLabel} · {you.UnitPrice(u)} gold{(owned > 0 ? $" · own {owned}" : "")}</size></color>", 14);
                if (upgrade && you.UpgradeBuildingBlocked(t)) Ui.Label(info.transform, $"<color={Ui.MutedHex}>Not with {you.Hero.Name}</color>", 12);
                else if (!unlocked) ActionButton(info.transform, "Build", upgrade ? TurnAction.BuildUpgrade(t) : TurnAction.Build(t));
                else Ui.Label(info.transform, $"<color={Ui.AccentHex}>Built</color>", 13);
            }
            var rec = Ui.Btn(row.transform, "Recruit ›", () => { recruitTier = t; Render(); }, built ? Color.Lerp(Ui.Raised, Ui.Accent, 0.35f) : Ui.Raised, 15, sound: "open");
            Ui.Layout(rec, prefW: 96 * Ui.TextScale, flexW: 0, prefH: 44);
        }

        /// <summary>The Recruit window (user's layout): a tier's two units as large cards with their keywords written out.</summary>
        void RecruitWindow(PlayerState you, int t)
        {
            var line = you.Faction.LineForTier(t);
            if (line == null) { recruitTier = 0; return; }
            var col = Modal("Recruit", 1120, 820);
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            var tiers = you.Faction.Lines.Select(l => l.Tier).ToList();
            int idx = tiers.IndexOf(t);
            var prev = Ui.Btn(head.transform, "‹", () => { recruitTier = tiers[(idx + tiers.Count - 1) % tiers.Count]; Render(); }, Ui.Raised, 22);
            Ui.Layout(prev, prefW: 48, prefH: 44);
            string bank = you.HasBuilding(t) ? $"bank {you.Pool(t)} · +1 every {you.Cycle(t)} rounds" : "building not built";
            Ui.Layout(Ui.Title(head.transform, $"Recruit · Tier {t}   <color={Ui.MutedHex}><size=15>{bank} · you have {you.Gold} gold{(you.HasExtra(Extras.Graveyard) ? $", {you.Corpses} corpses" : "")}</size></color>", 24), flexW: 1);
            var next = Ui.Btn(head.transform, "›", () => { recruitTier = tiers[(idx + 1) % tiers.Count]; Render(); }, Ui.Raised, 22);
            Ui.Layout(next, prefW: 48, prefH: 44);
            var close = Ui.Btn(head.transform, "Close", () => { recruitTier = 0; Render(); }, Ui.Accent, 16, sound: "close");
            close.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(close, prefW: 96, prefH: 44);

            var units = Ui.Row(col.transform, 16);
            Ui.Layout(units, flexH: 1);
            float panelW = Mathf.Min(1120, body.rect.width - 24), panelH = Mathf.Min(820, body.rect.height - 24);
            float colW = (panelW - 44 - 16) / 2;
            float cardW = Mathf.Min(300, colW - 12, (panelH - 330) * 0.86f);
            float cardH = Mathf.Round(cardW / 0.86f);
            foreach (bool upgrade in new[] { false, true })
            {
                var u = upgrade ? line.Upgrade : line.Base;
                bool unlocked = upgrade ? you.HasUpgradeBuilding(t) : you.HasBuilding(t);
                var cell = Ui.Box(units.transform, unlocked ? Ui.CardColor(u.Faction, 0.3f) : Ui.Panel2, u.Name);
                Ui.Layout(cell, flexW: 1, flexH: 1);
                var c = Ui.Column(cell.transform, 6, 10);
                c.childAlignment = TextAnchor.UpperCenter;
                c.childForceExpandWidth = false;
                Ui.Stretch((RectTransform)c.transform);
                var fd = you.FightDef(u);
                var card = CardView.Build(c.transform, fd, null, cardW, cardH, unlocked ? Ui.Border : Ui.Panel);
                if (!you.AllowedIgnoringGold(TurnAction.Buy(u), out _)) LockOverlay(card);
                if (bumpUnit == u.Name) card.gameObject.AddComponent<Bump>().Peak = 1.08f;
                int owned = you.Count(u);
                if (owned > 0) OwnedBadge(card, owned);
                var text = new StringBuilder();
                text.Append($"<b>{u.Name}</b>  <color={Ui.MutedHex}>T{u.TierLabel} · {fd.Attack} attack, {fd.Health} health · {you.UnitPrice(u)} gold</color>");
                foreach (var k in fd.Keywords) text.Append("\n" + CardView.ExplainBold(k));
                if (fd.Keywords.Count == 0) text.Append($"\n<color={Ui.MutedHex}>No keywords.</color>");
                var lbl = Ui.Label(c.transform, text.ToString(), 15);
                Ui.Layout(lbl, prefW: colW - 24, flexH: 1);
                var buttons = Ui.Row(c.transform, 8);
                buttons.childForceExpandWidth = false;
                buttons.childAlignment = TextAnchor.MiddleCenter;
                Ui.Layout(buttons, prefH: 40, flexH: 0);
                if (upgrade && you.UpgradeBuildingBlocked(t)) Ui.Label(buttons.transform, $"<color={Ui.MutedHex}>Not with {you.Hero.Name}</color>", 13);
                else if (!unlocked) ActionButton(buttons.transform, "Build", upgrade ? TurnAction.BuildUpgrade(t) : TurnAction.Build(t));
                else
                {
                    ActionButton(buttons.transform, "Buy", TurnAction.Buy(u));
                    // HoMM's recruit dialog: buy as many as the bank and your gold allow.
                    int canBuy = Math.Min(you.Pool(t), you.UnitPrice(u) > 0 ? you.Gold / you.UnitPrice(u) : 0);
                    if (canBuy >= 2)
                    {
                        var max = Ui.Btn(buttons.transform, $"Max ×{canBuy}", () => BuyMax(u), Ui.Raised, 14, sound: null);
                        Ui.Layout(max, prefW: 92, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                    }
                    if (upgrade && you.Count(line.Base) > 0) ActionButton(buttons.transform, "Upgrade", TurnAction.Upgrade(line.Base));
                }
                if (you.HasExtra(Extras.Graveyard) && t <= 2 && unlocked)
                {
                    CorpseButton(buttons.transform, "Raise", TurnAction.CorpseBuy(u));
                    if (upgrade && you.Count(line.Base) > 0) CorpseButton(buttons.transform, "Upgrade", TurnAction.CorpseUpgrade(line.Base));
                }
            }
            if (!string.IsNullOrEmpty(session.Message)) Ui.Layout(Ui.Label(col.transform, session.Message, 14, Ui.Accent), prefH: 22);
        }

        /// <summary>Buys copies of a unit until the bank or your gold runs out (HoMM's Max).</summary>
        void BuyMax(UnitDef u)
        {
            int n = 0;
            while (session.CanApply(TurnAction.Buy(u)) && n < 50) { session.Apply(TurnAction.Buy(u)); n++; }
            if (n > 0) { Sfx.Play("coins"); bumpUnit = u.Name; Render(); }
        }

        /// <summary>The sound an action makes when it succeeds.</summary>
        static string SoundFor(TurnAction a)
        {
            switch (a.Kind)
            {
                case TurnActionKind.Build: case TurnActionKind.BuildUpgrade: case TurnActionKind.BuildFaction: return "build";
                case TurnActionKind.BuildExtra: return Extras.Named(a.Extra)?.Potion ?? false ? "potion" : "build";
                case TurnActionKind.BuyItem: return "item";
                case TurnActionKind.CorpseBuy: case TurnActionKind.CorpseUpgrade: return "revive";
                default: return "coins";
            }
        }

        /// <summary>Unit to bump (a quick grow) when the screen is next drawn: the one just bought.</summary>
        string bumpUnit;

        /// <summary>A Graveyard purchase: paid in corpses.</summary>
        void CorpseButton(Transform parent, string label, TurnAction action)
        {
            var you = session.Player(GameSession.You);
            bool ok = session.CanApply(action);
            int cost = you.CorpseCostOf(action);
            var b = Ui.Btn(parent, $"{label} · {cost} corpses", () => { if (session.Apply(action)) { Sfx.Play("revive"); bumpUnit = action.Unit.Name; } else Sfx.Play("error"); }, ok ? Ui.Raised : Ui.Panel, 14, dim: !ok, sound: null);
            Ui.Layout(b, prefW: 170 * Ui.TextScale, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
        }

        /// <summary>An extra building (Workshop, Tree of Life, Potion Tent, Graveyard, Recruiting Hall...) with what it unlocks.</summary>
        void ExtraCell(Transform parent, PlayerState you, ExtraDef e)
        {
            bool built = you.HasExtra(e.Name);
            var cell = Ui.Round(Ui.Box(parent, built ? Color.Lerp(Ui.Panel2, Ui.FactionColor(you.Faction.Name), 0.15f) : Ui.Panel2, e.Name), 10, Ui.Shape.Panel, shadow: true);
            cell.raycastTarget = true;
            cell.gameObject.AddComponent<KeywordHover>().Text = e.Description;
            Ui.Layout(cell, flexW: 1);
            var col = Ui.Column(cell.transform, 4, 8);
            col.childForceExpandWidth = false;
            Ui.Stretch((RectTransform)col.transform);
            string state = !built ? "" :
                e.Name == Extras.TreeOfLife ? $"  <color={Ui.AccentHex}>Level {you.TreeLevel}</color>" :
                e.Name == Extras.Graveyard ? $"  <color={Ui.AccentHex}>{you.Corpses} corpses</color>" :
                $"  <color={Ui.AccentHex}>Built</color>";
            Ui.Label(col.transform, $"<b>{e.Name}</b>{state}  <color={Ui.MutedHex}><size=13>{e.Description}</size></color>", 15);
            var row = Ui.Row(col.transform, 6);
            row.childForceExpandWidth = false;
            Ui.Layout(row, prefH: Ui.Mobile ? 38 : 32);
            if (!built) ActionButton(row.transform, "Build", TurnAction.BuildExtra(e.Name));
            // Everything it unlocks, down the chain (Workshop: machines; Mages Guild: levels II to V in order).
            var all = Extras.For(you.Faction.Name, session.Game.Rules).ToList();
            var chain = new List<ExtraDef>();
            for (var parents = new HashSet<string> { e.Name }; ;)
            {
                var next = all.Where(x => x.Requires != null && parents.Contains(x.Requires) && !chain.Contains(x)).ToList();
                if (next.Count == 0) break;
                chain.AddRange(next);
                parents = new HashSet<string>(next.Select(x => x.Name));
            }
            foreach (var d in chain)
            {
                bool have = d.Potion ? you.HasPotion(d.Name) : you.HasExtra(d.Name);
                string shortName = d.Name.Replace("Potion of ", "");
                if (have) Ui.Layout(Ui.Label(row.transform, $"<color={Ui.AccentHex}>✓ {shortName}</color>", 14, Ui.Ink, TextAnchor.MiddleLeft), prefW: shortName.Length * 9 + 24);
                else ActionButton(row.transform, shortName, TurnAction.BuildExtra(d.Name));
            }
        }

        /// <summary>Mercenary camp (rounds 2, 10, 18): two mercenaries, hire at most one.</summary>
        void CampPopup(PlayerState you)
        {
            var offer = you.CampOffer;
            var col = Modal("Mercenary camp", 940, portrait ? 980 : 720);
            Ui.Title(col.transform, $"Round {session.Round}: Mercenary Camp", 28, Ui.Accent);
            Ui.Label(col.transform, "Hire one mercenary (optional). Mercenaries join your army for good: no building, no bank, never paired or upgraded.", 15, Ui.Muted);
            var row = Ui.Row(col.transform, 18);
            Ui.Layout(row, flexH: 1);
            float cardH = portrait ? Mathf.Min(230, body.rect.height * 0.26f) : Mathf.Min(250, body.rect.height * 0.3f), cardW = Mathf.Round(cardH * 0.86f);
            foreach (var m in offer)
            {
                var cell = Ui.Box(row.transform, Ui.Panel2, m.Name);
                Ui.Layout(cell, flexW: 1, flexH: 1);
                var c = Ui.Column(cell.transform, 6, 10);
                c.childAlignment = TextAnchor.UpperCenter;
                c.childForceExpandWidth = false;
                Ui.Stretch((RectTransform)c.transform);
                CardView.Build(c.transform, m, null, cardW, cardH, Ui.Border);
                var text = new StringBuilder($"<b>{m.Name}</b>  <color={Ui.MutedHex}>T{m.TierLabel} · {m.Attack}/{m.Health}</color>");
                foreach (var k in m.Keywords) text.Append("\n" + CardView.ExplainBold(k));
                Ui.Layout(Ui.Label(c.transform, text.ToString(), 13), flexH: 1);
                var hireRow = Ui.Row(c.transform, 0);
                hireRow.childAlignment = TextAnchor.MiddleCenter;
                Ui.Layout(hireRow, prefH: 40, flexH: 0);
                ActionButton(hireRow.transform, "Hire", TurnAction.Hire(m));
            }
            var skip = Ui.Btn(col.transform, "Not now", () => { campSeenRound = session.Round; Render(); }, Ui.Raised, 16, sound: "close");
            Ui.Layout(skip, prefH: 44);
        }

        /// <summary>Travelling Merchant (rounds 6, 14): three items, one short supply (+1), one on sale (-1); buy at most one.</summary>
        void MerchantPopup(PlayerState you)
        {
            var offer = you.MerchantOffer;
            var col = Modal("Merchant", 980, 520);
            Ui.Title(col.transform, $"Round {session.Round}: Travelling Merchant", 28, Ui.Accent);
            Ui.Label(col.transform, "Buy one item (optional). Items last for the rest of the game.", 15, Ui.Muted);
            var row = Ui.Row(col.transform, 14);
            Ui.Layout(row, flexH: 1);
            foreach (var o in offer)
            {
                var cell = Ui.Box(row.transform, Ui.Panel2, o.Item.Name);
                Ui.Layout(cell, flexW: 1, flexH: 1);
                var c = Ui.Column(cell.transform, 6, 12);
                c.childForceExpandWidth = false;
                Ui.Stretch((RectTransform)c.transform);
                string tag = o.Label == null ? "" : $"  <color={(o.Adjustment > 0 ? Ui.BadHex : Ui.GoodHex)}><size=13>{o.Label}</size></color>";
                Ui.Label(c.transform, $"<size=20><b>{o.Item.Name}</b></size>{tag}\n<color={Ui.MutedHex}><size=13>Tier {o.Item.Tier} item</size></color>", 16);
                Ui.Layout(Ui.Label(c.transform, o.Item.Description, 15), flexH: 1);
                ActionButton(c.transform, "Buy", TurnAction.BuyItem(o.Item));
            }
            var skip = Ui.Btn(col.transform, "Not now", () => { merchantSeenRound = session.Round; Render(); }, Ui.Raised, 16, sound: "close");
            Ui.Layout(skip, prefH: 44);
        }

        /// <summary>0 = closed, 1 = your army, 2 = the opponent's.</summary>
        int armyPopup;

        void ArmyButton(Transform parent, string label, int which)
        {
            var b = Ui.Btn(parent, label, () => { armyPopup = which; Render(); }, Ui.Raised, 15);
            Ui.Layout(b, prefH: 40 * Ui.TextScale, flexW: 1);
        }

        /// <summary>Army, hero and items (yours, or the opponent's last fight), over the shop; tap anywhere to close.</summary>
        void ArmyPopup(PlayerState p, bool yours)
        {
            var col = Modal("Army", 760, 620, () => { armyPopup = 0; Render(); });
            col.spacing = 10;
            Ui.Title(col.transform, yours ? "Your army" : $"Opponent · <color={Ui.FactionHex(p.Faction.Name)}>{p.Faction.Name}</color>", 26, Ui.Accent);
            HeroAndItems(col.transform, p, yours ? "Your" : "Their");
            if (yours)
            {
                Ui.Label(col.transform, p.Army.Count == 0 ? "No units yet: everything you own fights." : $"{p.Army.Count} units · worth {p.ArmyValue} gold", 14, Ui.Muted);
                Ui.Label(col.transform, ArmyList(p.Army), 16);
                var taken = session.TakenThisTurn;
                if (taken.Count > 0) Ui.Label(col.transform, "This turn: " + string.Join(", ", taken.Select(GameSession.Describe)), 13, Ui.Muted);
            }
            else
            {
                var last = session.LastRound;
                Ui.Label(col.transform, last == null ? "You haven't fought yet." : $"Their army in round {last.Round}'s fight:", 14, Ui.Muted);
                if (last != null) Ui.Label(col.transform, ArmyList(last.Armies[GameSession.Opponent]), 16);
            }
            Ui.Spacer(col.transform, flexH: 1);
            var ok = Ui.Btn(col.transform, "Close", () => { armyPopup = 0; Render(); }, Ui.Raised, 16, sound: "close");
            Ui.Layout(ok, prefH: 44);
        }
        int modifierSeenRound;
        RectTransform shopScrollArea, setupScrollArea;
        float shopScroll = 1, setupScroll = 1;

        /// <summary>A vertical list that scrolls (touch drag or mouse wheel) and keeps its position across redraws.</summary>
        static VerticalLayoutGroup ScrollColumn(RectTransform area, float spacing, ref float position)
        {
            var view = Ui.Node("Viewport", area);
            Ui.Stretch(view);
            view.gameObject.AddComponent<RectMask2D>();
            var catcher = view.gameObject.AddComponent<Image>();
            catcher.color = new Color(0, 0, 0, 0);   // lets drags on empty space scroll
            var content = Ui.Node("Content", view);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var col = content.gameObject.AddComponent<VerticalLayoutGroup>();
            col.spacing = spacing;
            col.childControlWidth = col.childControlHeight = true;
            col.childForceExpandWidth = true;
            col.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var sr = area.gameObject.AddComponent<ScrollRect>();
            sr.viewport = view;
            sr.content = content;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 40;
            Canvas.ForceUpdateCanvases();
            sr.verticalNormalizedPosition = position;
            return col;
        }

        void Remember(RectTransform area, ref float position)
        {
            var sr = area != null ? area.GetComponent<ScrollRect>() : null;
            if (sr != null) position = sr.verticalNormalizedPosition;
        }

        /// <summary>Today's modifier (and a new battlefield), shown over the shop at the start of the buy phase until dismissed.</summary>
        void ModifierPopup(string text)
        {
            var col = Modal("Modifier", portrait ? 820 : 720, 300);
            col.spacing = 14;
            Ui.Title(col.transform, $"Round {session.Round}", 28, Ui.Accent);
            Ui.Layout(Ui.Label(col.transform, text, 20, Ui.Ink), flexH: 1);
            var ok = Ui.Btn(col.transform, "Got it", () => { modifierSeenRound = session.Round; Render(); }, Ui.Accent, 20, sound: "close");
            ok.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(ok, prefH: 52);
        }

        /// <summary>Hero and items, each hoverable for its rules text.</summary>
        void HeroAndItems(Transform parent, PlayerState p, string whose)
        {
            if (p.Hero == null && p.Items.Count == 0) return;
            var row = Ui.Row(parent, 6);
            row.childForceExpandHeight = false;
            Ui.Layout(row, prefH: 22);
            if (p.Hero != null) Chip(row.transform, $"Hero: {p.Hero.Name}", p.Hero.Text, Ui.FactionColor(p.Faction.Name));
            foreach (var item in p.Items) Chip(row.transform, item.Name, $"T{item.Tier} item: {item.Description}", Ui.Raised);
        }

        static void Chip(Transform parent, string text, string tooltip, Color color)
        {
            var box = Ui.Box(parent, Color.Lerp(Ui.Panel2, color, 0.45f), text);
            box.raycastTarget = true;
            box.gameObject.AddComponent<KeywordHover>().Text = tooltip;
            var label = Ui.Label(box.transform, text, 12, Ui.Ink, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Stretch(label.rectTransform, 6, 0, 6, 0);
            Ui.Layout(box, prefW: text.Length * 7 + 14, prefH: 20);
        }

        /// <summary>Item round: a choice of two, shown over the shop until you pick.</summary>
        void ItemOffer(PlayerState you)
        {
            var offer = you.PendingOffer;
            var col = Modal("Item offer", portrait ? 840 : 820, portrait ? 560 : 380);
            col.spacing = 14;
            Ui.Title(col.transform, $"Round {session.Round}: choose a tier {offer[0].Tier} item", 28, Ui.Accent);
            Ui.Label(col.transform, "Items last for the rest of the game.", 15, Ui.Muted);
            var row = Ui.Row(col.transform, 18);
            Ui.Layout(row, flexH: 1);
            for (int i = 0; i < offer.Length; i++)
            {
                int k = i;
                var b = Ui.Btn(row.transform, $"<size=24><b>{offer[k].Name}</b></size>\n\n<size=16>{offer[k].Description}</size>", () => { Sfx.Play("item"); session.ChooseItem(k); }, Ui.Raised, 16, sound: null);
                Ui.Layout(b, flexW: 1, flexH: 1);
            }
        }

        static string ArmyList(IReadOnlyList<UnitDef> army)
        {
            if (army.Count == 0) return "—";
            return string.Join("\n", army.GroupBy(u => u)
                .OrderByDescending(g => g.Key.TierRank)
                .Select(g => $"{g.Count()}× {g.Key.Name}  <color={Ui.MutedHex}><size=13>{g.Key.Attack}/{g.Key.Health}{(g.Key.Keywords.Count > 0 ? " · " + string.Join(", ", g.Key.Keywords) : "")}</size></color>"));
        }

        /// <summary>Progress to the next unit added to this tier's pool (+1 every tier+1 rounds after the building was built).</summary>
        void PoolBar(Transform parent, PlayerState you, int tier)
        {
            int cycle = you.Cycle(tier);
            int since = Math.Max(0, session.Round - you.GrowthStart(tier));
            int into = since % cycle;                 // rounds into the current cycle (0 = a unit was just added)
            int left = cycle - into;
            var bar = Ui.Box(parent, Ui.Page, "Pool bar");
            Ui.Layout(bar, prefH: 10, prefW: 72);
            for (int i = 0; i < cycle; i++)
            {
                var seg = Ui.Box(bar.transform, i < into ? Ui.Accent : Ui.Raised, "Segment");
                Ui.Place(seg.rectTransform, i / (float)cycle, 0, (i + 1) / (float)cycle, 1, i == 0 ? 0 : 1, 0, i == cycle - 1 ? 0 : 1, 0);
            }
            Ui.Layout(Ui.Label(parent, $"<color={Ui.MutedHex}>+1 in {left} round{(left == 1 ? "" : "s")}</color>", 11, Ui.Ink, TextAnchor.MiddleCenter), prefH: 14);
        }

        /// <summary>
        /// A unit's portrait tile for the Build screen (like a HoMM dwelling): its picture (or monogram) in a rounded frame
        /// tinted by faction, with the tier in the corner. The full card is in the Recruit window.
        /// </summary>
        static RectTransform Portrait(Transform parent, UnitDef u, float size, bool unlocked)
        {
            var frame = Ui.Round(Ui.Box(parent, unlocked ? Ui.Border : Ui.Panel, u.Name), 8, Ui.Shape.Flat, shadow: true);
            Ui.Layout(frame, prefW: size, minW: size, prefH: size, minH: size, flexW: 0);
            frame.raycastTarget = true;   // hover (or press and hold) for the unit's stats and rules
            frame.gameObject.AddComponent<KeywordHover>().Text = $"{u.Name}  T{u.TierLabel} · {u.Attack} attack, {u.Health} health · {u.Cost} gold"
                + (u.Keywords.Count == 0 ? "" : "\n" + string.Join("\n", u.Keywords.Select(CardView.Explain)));
            var bg = Ui.Round(Ui.Box(frame.transform, Ui.CardColor(u.Faction), "Back"), 6, Ui.Shape.Panel);
            Ui.Stretch(bg.rectTransform, 3, 3, 3, 3);
            bg.gameObject.AddComponent<RectMask2D>();
            var tex = CardView.ArtFor(u.Name);
            if (tex != null)
            {
                var raw = Ui.Node("Picture", bg.transform).gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = tex.width / (float)tex.height;
            }
            else
            {
                var words = u.Name.Split(' ');
                string mono = words.Length > 1 ? string.Concat(words.Select(w => w[0])) : u.Name.Substring(0, Math.Min(2, u.Name.Length));
                var m = Ui.Title(bg.transform, mono, 30, new Color(1, 1, 1, 0.85f), TextAnchor.MiddleCenter);
                Ui.Stretch(m.rectTransform);
            }
            var tierTag = Ui.Round(Ui.Box(bg.transform, new Color(0, 0, 0, 0.6f), "Tier"), 6, Ui.Shape.Flat);
            var tr = tierTag.rectTransform;
            tr.anchorMin = tr.anchorMax = tr.pivot = new Vector2(1, 0);
            tr.sizeDelta = new Vector2(38, 20);
            tr.anchoredPosition = new Vector2(-2, 2);
            Ui.Stretch(Ui.Label(tierTag.transform, "T" + u.TierLabel, 12, Ui.Ink, TextAnchor.MiddleCenter).rectTransform);
            return frame.rectTransform;
        }

        /// <summary>"×N owned" pill on a card.</summary>
        static void OwnedBadge(RectTransform card, int owned)
        {
            var pill = Ui.Box(card, Ui.Accent, "Owned");
            var r = pill.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0, 0.79f);
            r.pivot = new Vector2(0, 1);
            r.sizeDelta = new Vector2(34, 20);
            r.anchoredPosition = new Vector2(4, 0);
            Ui.Stretch(Ui.Label(pill.transform, $"<b>×{owned}</b>", 13, Ui.Page, TextAnchor.MiddleCenter).rectTransform);
        }
        static string ShortReason(string why, UnitDef u, int t, bool upgrade, PlayerState you)
        {
            if (!(upgrade ? you.HasUpgradeBuilding(t) : you.HasBuilding(t))) return $"Needs the T{t}{(upgrade ? ".5" : "")} building";
            if (you.Pool(t) <= 0) return "Bank empty";
            return why ?? "";
        }

        /// <summary>Dark veil and a padlock over a card.</summary>
        static void LockOverlay(RectTransform card)
        {
            var veil = Ui.Box(card, new Color(0.05f, 0.05f, 0.07f, 0.55f), "Locked");
            Ui.Stretch(veil.rectTransform);
            Ui.LockIcon(veil.transform, 44, new Color(0.85f, 0.85f, 0.88f, 0.95f));
        }
        /// <summary>Pairing I, Pairing II and the faction's unique building.</summary>
        void FactionBuildingRow(Transform parent, PlayerState you, float height)
        {
            var bg = Ui.Box(parent, Ui.Panel, "Faction buildings");
            Ui.Layout(bg, prefH: height);
            var row = Ui.Row(bg.transform, 8, 8);
            Ui.Stretch((RectTransform)row.transform);
            Ui.Layout(Ui.Label(row.transform, "<size=13><b>Faction\nbuildings</b></size>", 13, Ui.Ink, TextAnchor.MiddleCenter), prefW: 96 * Ui.TextScale, flexW: 0);
            for (int k = 1; k <= FactionBuildings.Count; k++)
            {
                bool built = you.HasFactionBuilding(k);
                var cell = Ui.Box(row.transform, built ? Color.Lerp(Ui.Panel2, Ui.FactionColor(you.Faction.Name), 0.15f) : Ui.Panel2, "B" + k);
                Ui.Layout(cell, flexW: 1);
                var col = Ui.Column(cell.transform, 4, 6);
                Ui.Stretch((RectTransform)col.transform);
                Ui.Label(col.transform, $"<b>{FactionBuildings.Name(you.Faction, k)}</b>  <color={Ui.MutedHex}><size=13>{FactionBuildings.Describe(you.Faction, k)}</size></color>", 15);
                col.childForceExpandWidth = false;
                if (built) Ui.Label(col.transform, $"<color={Ui.AccentHex}>Built</color>", 14);
                else ActionButton(col.transform, "Build", TurnAction.BuildFaction(k));
            }
        }

        /// <summary>
        /// A compact button: label and a coin with the price. Blocked by a rule: grey with a padlock (a click says why).
        /// Only short of gold: normal look, price in red (and how much more is needed, where there's room).
        /// </summary>
        void ActionButton(Transform parent, string label, TurnAction action)
        {
            var you = session.Player(GameSession.You);
            bool ok = session.CanApply(action);
            bool allowed = you.AllowedIgnoringGold(action, out _);
            int cost = you.CostOf(action);
            var b = Ui.Btn(parent, "", () =>
            {
                if (session.Apply(action))
                {
                    Sfx.Play(SoundFor(action));
                    if (action.Unit != null) bumpUnit = action.Kind == TurnActionKind.Upgrade ? action.Unit.Line.Upgrade.Name : action.Unit.Name;
                    if (action.Kind == TurnActionKind.Hire || action.Kind == TurnActionKind.BuyItem) { campSeenRound = merchantSeenRound = session.Round; Render(); }
                }
                else Sfx.Play("error");
            }, allowed ? Ui.Raised : Ui.Panel, 14, dim: !allowed, sound: null);
            var empty = b.GetComponentInChildren<UnityEngine.UI.Text>();
            if (empty != null) empty.gameObject.SetActive(false);
            var row = Ui.Row(b.transform, 4, 0);
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childForceExpandHeight = false;
            Ui.Stretch((RectTransform)row.transform, 8, 2, 8, 2);
            float icon = 15 * Ui.TextScale, w = 16;
            Color ink = allowed ? Ui.Ink : Ui.Muted;
            if (!allowed) { Ui.Layout(Ui.LockIcon(row.transform, icon, Ui.Muted), prefW: icon * 0.8f, prefH: icon); w += icon * 0.8f + 4; }
            var name = Ui.Label(row.transform, label, 14, ink, TextAnchor.MiddleLeft);
            name.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(name, prefW: name.preferredWidth); w += name.preferredWidth + 4;
            Ui.Layout(Ui.Icon(row.transform, Ui.IconKind.Coin, icon), prefW: icon, prefH: icon); w += icon + 4;
            var price = Ui.Label(row.transform, $"<b>{cost}</b>", 14, allowed && !ok ? Ui.Bad : ink, TextAnchor.MiddleLeft);
            price.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(price, prefW: price.preferredWidth); w += price.preferredWidth;

            Ui.Layout(b, prefW: w, flexW: 0, prefH: Ui.Mobile ? 38 : 32);
        }
        // ------------------------------------------------------------ fight

        void RenderFight()
        {
            var f = session.Fight;
            if (f == null) return;

            var top = Ui.Node("Opponent lane", body);
            float midTop = portrait ? 0.65f : 0.61f, midBottom = portrait ? 0.35f : 0.37f;
            Ui.Place(top, 0, midTop, 1, 1, 16, 6, 16, 14);
            var mid = Ui.Node("Middle", body);
            Ui.Place(mid, 0, midBottom, 1, midTop, 16, 6, 16, 6);
            var bottom = Ui.Node("Your lane", body);
            Ui.Place(bottom, 0, 0, 1, midBottom, 16, 14, 16, 6);

            var opp = session.Player(GameSession.Opponent);
            var you = session.Player(GameSession.You);
            var (tableB, headerB, textB) = Lane(top, f.B, "Opponent", opp.Faction.Name);
            var (tableA, headerA, textA) = Lane(bottom, f.A, "You", you.Faction.Name);
            midArea = mid;
            Middle(mid, f);
            if (f.Activations == 0) FightIntro(mid, you.Faction.Name, opp.Faction.Name);

            // Cards live on one layer above the lanes so they can move between them; floating numbers above that.
            var cards = Ui.Node("Cards", body);
            Ui.Stretch(cards);
            var fx = Ui.Node("Effects", body);
            Ui.Stretch(fx);
            fightView = cards.gameObject.AddComponent<FightView>();
            fightView.SpeedBoost = fastForward ? FastSpeed : 1f;
            fightView.Init(f, tableA, tableB, headerA, headerB, textA, textB, you.Faction.Name, opp.Faction.Name, fx);
            fightView.Advance();
        }

        /// <summary>Each battlefield tints the fight lanes (a soft glow of its terrain colour).</summary>
        static Color BattlefieldTint(string name)
        {
            switch (name)
            {
                case "Open Plains": return Ui.Hex("#d9b45a");
                case "Old Forest": return Ui.Hex("#2f8a45");
                case "Marsh": return Ui.Hex("#4e8a7a");
                case "River Ford": return Ui.Hex("#3f86c9");
                case "Narrow Pass": return Ui.Hex("#8a6a4a");
                case "War Drums": return Ui.Hex("#b5453a");
                case "Fresh Recruits": return Ui.Hex("#7fbf6a");
                case "Drill": return Ui.Hex("#8f9aa8");
                default: return Ui.Hex("#5a6478");
            }
        }

        (RectTransform table, UnityEngine.UI.Text header, string headerText) Lane(RectTransform area, FightSide side, string who, string faction)
        {
            var bg = Ui.Round(Ui.Box(area, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.88f), who), 14, Ui.Shape.Panel, shadow: true);
            Ui.Stretch(bg.rectTransform);
            // Terrain glow: the battlefield's colour (a neutral slate without one), and the faction's colour along the front.
            var bfName = session.Game?.ActiveBattlefield?.Name;
            var terrain = Ui.Box(bg.transform, BattlefieldTint(bfName) * new Color(1, 1, 1, bfName != null ? 0.32f : 0.16f), "Terrain");
            terrain.sprite = Ui.GlowSprite();
            Ui.Place(terrain.rectTransform, 0, 0, 1, 1, 20, -30, 20, 10);
            var band = Ui.Box(bg.transform, Ui.FactionColor(faction) * new Color(1, 1, 1, 0.09f), "Faction glow");
            band.sprite = Ui.GlowSprite();
            Ui.Place(band.rectTransform, 0, 0, 0.45f, 1, -160, -40, 0, -40);
            if (bfName != null && who == "Opponent")
            {
                var bf = Ui.Label(bg.transform, $"<color={Ui.AccentHex}>Battlefield: {bfName}</color>  <color={Ui.MutedHex}><size=13>{session.Game.ActiveBattlefield.Description}</size></color>", 15, Ui.Ink, TextAnchor.UpperRight);
                Ui.Place(bf.rectTransform, 0.4f, 1, 1, 1, 0, -34, 16, 8);
            }

            string text = $"{who} · <color={Ui.FactionHex(faction)}>{faction}</color>";
            var header = Ui.Title(bg.transform, text, 21);
            Ui.Place(header.rectTransform, 0, 1, 1, 1, 14, -36, 14, 6);

            var table = Ui.Node("Table", bg.transform);
            Ui.Place(table, 0, 0, 1, 1, 10, 8, 10, 40);
            var front = Ui.Label(table, "FRONT", 12, Ui.Muted, TextAnchor.MiddleCenter, FontStyle.Bold);
            Ui.Place(front.rectTransform, 0, 0, 0, 1, 0, 0, -50, 0);
            return (table, header, text);
        }
        static readonly Regex SideA = new Regex(@"\bA\.");
        static readonly Regex SideB = new Regex(@"\bB\.");
        static readonly Regex NegativeHp = new Regex(@"-> -\d+/");

        static string ReasonText(FightEndReason r)
        {
            switch (r)
            {
                case FightEndReason.Elimination: return "a side was wiped out";
                case FightEndReason.MutualElimination: return "both sides wiped out";
                case FightEndReason.Stalemate: return "stalemate";
                case FightEndReason.ActivationCap: return "activation limit";
                default: return r.ToString();
            }
        }

        static string Friendly(FightEvent e)
        {
            string s = e.ToString();
            s = SideA.Replace(s, "your ");
            s = SideB.Replace(s, "enemy ");
            s = s.Replace("A wins", "you win").Replace("B wins", "the opponent wins");
            foreach (FightEndReason reason in Enum.GetValues(typeof(FightEndReason))) s = s.Replace("(" + reason + ")", "(" + ReasonText(reason) + ")");
            s = NegativeHp.Replace(s, "-> 0/");
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        void Middle(RectTransform area, Fight f)
        {
            // Log of recent events; the latest activation in full colour.
            var log = Ui.Round(Ui.Box(area, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.9f), "Log"), 12, Ui.Shape.Panel, shadow: true);
            log.gameObject.AddComponent<RectMask2D>();   // older lines scroll off the top instead of spilling over the lanes
            if (portrait) Ui.Place(log.rectTransform, 0, 0.42f, 1, 1, 0, 4, 0, 0);
            else Ui.Place(log.rectTransform, 0, 0, 0.62f, 1, 0, 0, 8, 0);
            var lines = new List<string>();
            foreach (var e in f.Events)
            {
                if (e.Turn == 0) continue;
                bool header = e.Type == FightEventType.Played || e.Type == FightEventType.Rotated;
                string text = (header ? $"[{e.Turn}] " : "      ") + Friendly(e);
                bool latest = e.Turn == f.Activations;
                lines.Add(latest ? text : $"<color={Ui.MutedHex}>{text}</color>");
            }
            if (lines.Count == 0) lines.Add($"<color={Ui.MutedHex}>The fight has not started. Press Step (Space) or Auto-play (P).</color>");
            var logText = Ui.Label(log.transform, string.Join("\n", lines.Skip(Math.Max(0, lines.Count - 11))), 14, Ui.Ink, TextAnchor.LowerLeft);
            Ui.Stretch(logText.rectTransform, 14, 10, 14, 10);

            var ctl = Ui.Round(Ui.Box(area, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.9f), "Controls"), 12, Ui.Shape.Panel, shadow: true);
            if (portrait) Ui.Place(ctl.rectTransform, 0, 0, 1, 0.42f, 0, 0, 0, 4);
            else Ui.Place(ctl.rectTransform, 0.62f, 0, 1, 1, 8, 0, 0, 0);
            var col = Ui.Column(ctl.transform, 8, 16);
            Ui.Stretch((RectTransform)col.transform);

            var firstEvent = f.Events.FirstOrDefault(e => e.Type == FightEventType.Played);
            string first = firstEvent == null ? "" : firstEvent.Actor.Side == 0 ? " · you act first" : " · the opponent acts first";

            if (session.Phase == SessionPhase.Fighting)
            {
                Ui.Title(col.transform, $"Fight · round {session.Round}", 24, Ui.Accent);
                Ui.Label(col.transform, $"Activation {f.Activations}{first}", 14, Ui.Muted);
                Ui.Spacer(col.transform, flexH: 1);
                var buttons = Ui.Row(col.transform, 8);
                Ui.Layout(buttons, prefH: 46);
                Ui.Layout(Ui.Btn(buttons.transform, "Step · Space", () => { autoPlay = false; session.StepFight(); }, Ui.Raised, 15), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, autoPlay ? "Pause · P" : "Auto-play · P", ToggleAutoPlay, autoPlay ? Ui.Accent : Ui.Raised, 15), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, fastForward ? "Normal speed · F" : "Fast forward · F", ToggleFastForward, fastForward ? Ui.Accent : Ui.Raised, 15), flexW: 1);
                return;
            }

            var r = f.Result;
            bool gameOver = session.Phase == SessionPhase.GameOver;
            string headline;
            Color colour;
            if (gameOver)
            {
                int w = session.Game.Winner;
                headline = w == GameSession.You ? "You win the game!" : w == GameSession.Opponent ? "The opponent wins the game" : "The game is a draw";
                colour = w == GameSession.You ? Ui.Good : w == GameSession.Opponent ? Ui.Bad : Ui.Muted;
            }
            else
            {
                headline = r.Outcome == FightOutcome.AWins ? "Fight won" : r.Outcome == FightOutcome.BWins ? "Fight lost" : "Fight drawn";
                colour = r.Outcome == FightOutcome.AWins ? Ui.Good : r.Outcome == FightOutcome.BWins ? Ui.Bad : Ui.Accent;
            }
            Ui.Title(col.transform, headline, 30, colour);
            Ui.Label(col.transform, session.Message, 15, Ui.Ink);
            Ui.Label(col.transform, $"{r.Activations} activations · {ReasonText(r.Reason)}{first}", 13, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            var next = gameOver
                ? Ui.Btn(col.transform, "New game", () => session.Reset(), Ui.Accent, 20)
                : Ui.Btn(col.transform, "Next round  ·  Enter", NextRound, Ui.Accent, 20, sound: null);
            next.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(next, prefH: 52);
            ResultBannerFor(area, f, gameOver);
        }

        /// <summary>A short title card as a fight begins: the round, the two factions and the battlefield.</summary>
        void FightIntro(RectTransform area, string mine, string theirs)
        {
            var host = Ui.Node("Fight intro", area);
            Ui.Stretch(host);
            var strip = Ui.Box(host, new Color(0.04f, 0.05f, 0.07f, 0.94f), "Strip");
            strip.sprite = Ui.RoundedSprite(14, Ui.Shape.Panel);
            strip.type = Image.Type.Sliced;
            var sr = strip.rectTransform;
            if (portrait) { sr.anchorMin = new Vector2(0.03f, 0.5f); sr.anchorMax = new Vector2(0.97f, 0.96f); }
            else { sr.anchorMin = new Vector2(0.03f, 0.14f); sr.anchorMax = new Vector2(0.59f, 0.86f); }
            sr.offsetMin = sr.offsetMax = Vector2.zero;
            var title = Ui.Label(strip.transform, $"Round {session.Round}", 34, Ui.Accent, TextAnchor.MiddleCenter);
            title.font = Ui.LogoFont;
            Ui.Place(title.rectTransform, 0, 0.45f, 1, 1);
            var bf = session.Game.ActiveBattlefield;
            var sub = Ui.Title(strip.transform, $"<color={Ui.FactionHex(mine)}>{mine}</color>  vs  <color={Ui.FactionHex(theirs)}>{theirs}</color>" + (bf != null ? $"   <color={Ui.MutedHex}>· {bf.Name}</color>" : ""), 20, Ui.Ink, TextAnchor.MiddleCenter);
            Ui.Place(sub.rectTransform, 0, 0.08f, 1, 0.48f);
            var card = host.gameObject.AddComponent<ResultBanner>();
            card.Ready = () => true;
            card.Hold = 1.0f;
            card.Strip = sr;
        }

        /// <summary>
        /// A banner across the middle once the fight animation has caught up: VICTORY / DEFEAT / DRAW with its jingle
        /// (the game result stays; a fight result fades after a moment).
        /// </summary>
        void ResultBannerFor(RectTransform area, Fight f, bool gameOver)
        {
            int w = gameOver ? session.Game.Winner : f.Result.Outcome == FightOutcome.AWins ? 0 : f.Result.Outcome == FightOutcome.BWins ? 1 : -1;
            string word = gameOver ? (w == 0 ? "Victory" : w == 1 ? "Defeat" : "Draw") : (w == 0 ? "Fight won" : w == 1 ? "Fight lost" : "Fight drawn");
            Color c = w == 0 ? Ui.Good : w == 1 ? Ui.Bad : Ui.Accent;
            var host = Ui.Node("Result banner", area);
            Ui.Stretch(host);
            var strip = Ui.Box(host, new Color(0.04f, 0.05f, 0.07f, 0.96f), "Strip");
            strip.sprite = Ui.RoundedSprite(14, Ui.Shape.Panel);
            strip.type = Image.Type.Sliced;
            var sr = strip.rectTransform;
            // Over the log, leaving the result controls (Next round / New game) clear.
            if (portrait) { sr.anchorMin = new Vector2(0.03f, 0.5f); sr.anchorMax = new Vector2(0.97f, 0.96f); }
            else { sr.anchorMin = new Vector2(0.03f, 0.14f); sr.anchorMax = new Vector2(0.59f, 0.86f); }
            sr.offsetMin = sr.offsetMax = Vector2.zero;
            var glow = Ui.Box(strip.transform, new Color(c.r, c.g, c.b, 0.35f), "Glow");
            glow.sprite = Ui.GlowSprite();
            Ui.Stretch(glow.rectTransform, -40, -30, -40, -30);
            var title = Ui.Title(strip.transform, word.ToUpperInvariant(), gameOver ? 56 : 44, c, TextAnchor.MiddleCenter);
            title.font = Ui.LogoFont;
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Stretch(title.rectTransform);
            var sh = title.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0, 0, 0, 0.9f);
            sh.effectDistance = new Vector2(3, -3);
            var banner = host.gameObject.AddComponent<ResultBanner>();
            banner.Ready = () => fightView == null || !fightView.Busy;
            banner.Stay = gameOver;
            banner.Strip = sr;
            banner.For = gameOver ? (object)session.Game : f;
            banner.Sound = gameOver ? (w == 0 ? "wingame" : w == 1 ? "losegame" : "draw") : (w == 0 ? "winfight" : w == 1 ? "losefight" : "draw");
        }

        // ------------------------------------------------------------ scripted demo (screenshots)

        static string DemoFolder()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-hommageDemo");
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        IEnumerator Shot(string dir, string name)
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, $"{++shotCount:00}-{name}.png"));
            yield return null;
            yield return null;
        }

        void PlayOn(int untilRound)
        {
            int guard = 0;
            while (session.Phase != SessionPhase.GameOver && guard++ < 500)
            {
                if (session.Phase == SessionPhase.FightOver)
                {
                    if (session.Round >= untilRound) { session.NextRound(); return; }
                    session.NextRound();
                }
                if (session.Phase == SessionPhase.Buying) { session.AutoBuy(); session.EndTurn(); }
                if (session.Phase == SessionPhase.Fighting) SkipFight();
            }
        }

        IEnumerator Demo(string dir)
        {
            System.IO.Directory.CreateDirectory(dir);
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            yield return new WaitForSeconds(0.3f);
            yield return Shot(dir, "setup");

            // Optional: -hommageDemoFactions <you> <opponent> (default Humans Orcs).
            var demoArgs = Environment.GetCommandLineArgs();
            int fi = Array.IndexOf(demoArgs, "-hommageDemoFactions");
            yourFaction = fi >= 0 && fi + 2 < demoArgs.Length ? demoArgs[fi + 1] : "Humans";
            opponentChoice = fi >= 0 && fi + 2 < demoArgs.Length ? demoArgs[fi + 2] : "Orcs";
            int ai = Array.IndexOf(demoArgs, "-hommageDemoAI");   // optional: Easy / Medium / Hard
            if (ai >= 0 && ai + 1 < demoArgs.Length) aiChoice = demoArgs[ai + 1];
            if (Array.IndexOf(demoArgs, "-hommageDemoTutorial") >= 0) StartTutorial();
            else session.StartGame(yourFaction, opponentChoice, 7, opponent: MakeOpponent(), yourHero: fi >= 0 && fi + 3 < demoArgs.Length && !demoArgs[fi + 3].StartsWith("-") ? demoArgs[fi + 3] : null);
            if (session.Game.ActiveModifier != null) { modifierSeenRound = session.Round; Render(); }
            yield return Shot(dir, "buy-round1");
            recruitTier = 1; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "recruit-t1");
            recruitTier = 0; Render();
            session.AutoBuy();
            yield return Shot(dir, "buy-round1-autobuy");
            session.EndTurn();
            for (int i = 0; i < 3 && session.Phase == SessionPhase.Fighting; i++)
            {
                session.StepFight();
                while (fightView != null && fightView.Busy) yield return null;
            }
            yield return Shot(dir, "fight-round1-step3");
            SkipFight();
            yield return new WaitForSeconds(0.6f);   // the result banner sweeps in
            yield return Shot(dir, "fight-round1-result");

            PlayOn(1);
            if (session.Phase == SessionPhase.Buying && session.Player(GameSession.You).CampOffer != null)
            {
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "camp-round2");
                var merc = session.Player(GameSession.You).CampOffer.OrderBy(m => m.Cost).First();
                session.Apply(TurnAction.Hire(merc));
                campSeenRound = session.Round; Render();
                yield return Shot(dir, "buy-round2-hired");
            }
            PlayOn(3);
            if (session.Phase == SessionPhase.Buying && session.Player(GameSession.You).PendingOffer != null)
            {
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "item-offer-round4");
                session.ChooseItem(0);
            }
            PlayOn(5);
            if (session.Phase == SessionPhase.Buying && session.Player(GameSession.You).MerchantOffer != null)
            {
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "merchant-round6");
                merchantSeenRound = session.Round;
                foreach (var e in Extras.For(session.Player(GameSession.You).Faction.Name, session.Game.Rules)) session.Apply(TurnAction.BuildExtra(e.Name));
                if (session.Game.ActiveModifier != null) modifierSeenRound = session.Round;
                Render();
                yield return Shot(dir, "buy-round6-extras");
                recruitTier = 2; Render();
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "recruit-t2");
                recruitTier = 0; Render();
                recruitAll = true; Render();
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "all-units-buyable");
                recruitAllBuyableOnly = false; Render();
                yield return Shot(dir, "all-units-every");
                recruitAllBuyableOnly = true; recruitAll = false; Render();
            }
            PlayOn(7);
            if (session.Phase == SessionPhase.Buying)
            {
                session.AutoBuy();
                yield return Shot(dir, "buy-round8");
                session.EndTurn();
                for (int i = 0; i < 8 && session.Phase == SessionPhase.Fighting; i++)
                {
                    session.StepFight();
                    while (fightView != null && fightView.Busy) yield return null;
                }
                if (session.Phase == SessionPhase.Fighting)
                {
                    session.StepFight();
                    yield return new WaitForSeconds(0.12f);
                    yield return Shot(dir, "fight-round8-anim-a");
                    yield return new WaitForSeconds(0.3f);
                    yield return Shot(dir, "fight-round8-anim-b");
                    yield return new WaitForSeconds(0.3f);
                    yield return Shot(dir, "fight-round8-anim-c");
                    while (fightView != null && fightView.Busy) yield return null;
                }
                yield return Shot(dir, "fight-round8");
            }

            PlayOn(int.MaxValue);
            yield return new WaitForSeconds(0.6f);   // the result banner sweeps in
            yield return Shot(dir, "game-over");
            Application.Quit();
        }
    }
}
