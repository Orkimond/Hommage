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
    public sealed partial class HommageApp : MonoBehaviour
    {
        [Tooltip("Assets/Hommage/Data/units.json")]
        public TextAsset unitsJson;

        [Tooltip("Assets/Hommage/Data/ai-values.json (values for the value-based AI)")]
        public TextAsset aiValues;

        [Tooltip("Hard AI: Data/ann-weights.json, Data/ann-base-values.json and Data/opening-book.json")]
        public TextAsset annWeights, annBaseValues, openingBook;

        [Tooltip("Hard AI v2: Data/value-net.json (position judge) and Data/hard-styles.json (strategy portfolio)")]
        public TextAsset valueNet, hardStyles;
        [Tooltip("Inferno: the judge for Inferno games (Data/value-net-inferno.json)")]
        public TextAsset valueNetInferno;

        [Tooltip("Expert game plans (29 Dec): Data/ann-weights-early.json, Data/ann-weights-late.json and Data/strategy-book.json")]
        public TextAsset annWeightsEarly, annWeightsLate, strategyBook;

        [Tooltip("Seconds between activations when auto-playing a fight")]
        public float autoPlayDelay = 0.2f;   // pause after the animations of one step finish

        static readonly string[] Factions = { "Humans", "Elves", "Orcs", "Undead", "Mages", "Inferno", "Dungeon", "Fortress" };   // Dungeon and Fortress: 1 Jan   // Inferno joined the main build on 31 Dec

        static Dictionary<string, string> Blurb => RulesText.FactionBlurb;   // in Core since 31 Dec (the almanac export)

        GameSession session;
        RectTransform topBar, body, midArea;
        FightView fightView;
        string yourFaction = "Humans";
        string opponentChoice = "Orcs";
        string aiChoice = "Medium";
        string heroChoice = "Random";
        /// <summary>The hero (or faction) was drawn at random: say who it is at the start (user, 26 Dec).</summary>
        bool heroIntro;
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
            if (!DifficultyOpen(aiChoice)) aiChoice = "Easy";   // Medium, Hard and Expert wait for the Strategy tutorial
            session.Changed += Render;
            session.Changed += SaveGame;
            Render();
        }

        void Start()
        {
            string dir = DemoFolder();
            if (dir != null) { Application.runInBackground = true; StartCoroutine(Demo(dir)); }   // a tour keeps going without the window's focus
            var cmd = Environment.GetCommandLineArgs();
            if (Array.IndexOf(cmd, "-hommageNetTest") >= 0) StartCoroutine(NetTest(cmd));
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
            if (session.Online || DemoFolder() != null) return;   // the screenshot demo never touches the player's saved game
            try
            {
                bool live = session.Phase != SessionPhase.Setup && session.Phase != SessionPhase.GameOver && session.Journal.Count > 0;
                string tut = tutorialOn ? $"tutorial|{tutorialId}|{string.Join(",", tutorialSeen)}|{(tipsHidden ? 1 : 0)}\n" : "";
                if (live) System.IO.File.WriteAllText(SavePath, "ai2|" + aiChoice + "\n" + tut + string.Join("\n", session.Journal));   // ai2: the 27 Dec difficulty names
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
            if (lines[0].StartsWith("ai2|")) aiChoice = lines[0].Substring(4);
            else if (lines[0].StartsWith("ai|")) aiChoice = Difficulty.FromOldSave(lines[0].Substring(3));   // saved before 27 Dec: Medium is now Hard, Hard is now Expert
            var tut = lines.FirstOrDefault(l => l.StartsWith("tutorial|"))?.Split('|');
            var def = tut != null ? Tutorials.Named(tut[1]) : null;
            var savedMap = tut != null ? Campaign.Named(tut[1]) : null;   // a campaign map (2 Jan)
            tutorialOn = def != null || savedMap != null;
            tutorialSeen.Clear();
            if (def != null || savedMap != null)
            {
                tutorialId = def?.Id ?? savedMap.Id;
                if (tut.Length > 2) foreach (var id in tut[2].Split(',')) if (id.Length > 0) tutorialSeen.Add(id);
                tipsHidden = tut.Length > 3 && tut[3] == "1";
            }
            var journal = lines.SkipWhile(l => !l.StartsWith("start|") && !l.StartsWith("campaign|")).ToList();
            if (!session.Replay(journal, savedMap != null ? CampaignOpponent(savedMap) : def != null ? def.NewOpponent() : MakeOpponent(), def?.Rules()))
            {
                System.IO.File.Delete(SavePath);
                Render();
            }
        }

        IPlayerController MakeOpponent()
        {
            switch (aiChoice)
            {
                // 27 Dec (user): the old Medium (value AI) is Hard, the old Hard is Expert; Easy and Medium are the value AI with
                // values part of the way from plain prices to the trained ones (they know less, rather than blunder)
                case Difficulty.Easy: return Level(Difficulty.EasyKnowledge, Difficulty.EasyValueShare, "Easy AI");
                case Difficulty.Hard: return new ValueAI(valueTable, "Hard AI");
                case Difficulty.Expert: return MakeExpert() ?? new ValueAI(valueTable, "Hard AI");
                case "Trivial AI": return new TrivialAI();
                default: return Level(Difficulty.MediumKnowledge, Difficulty.MediumValueShare, "Medium AI");
            }
        }

        /// <summary>Easy and Medium: the value AI on blended values, with some careless (Trivial AI) turns when the share is below 1.</summary>
        IPlayerController Level(double knowledge, double valueShare, string name) =>
            valueShare < 1 ? new EasyAI(Blended(knowledge), valueShare, name) : (IPlayerController)new ValueAI(Blended(knowledge), name);

        readonly Dictionary<double, ValueTable> blended = new Dictionary<double, ValueTable>();

        /// <summary>The trained values blended toward plain prices (Easy, Medium), made once per session.</summary>
        ValueTable Blended(double knowledge)
        {
            if (!blended.TryGetValue(knowledge, out var t)) blended[knowledge] = t = ValueTable.Blend(valueTable, gameData, knowledge);
            return t;
        }

        NeuralBrain hardBrain;
        ValueTable hardValues;
        OpeningBook hardBook;
        ValueNet hardJudge, hardTailJudge;
        List<(string name, ValueTable table)> hardStyleTables;
        Dictionary<StrategyKind, NeuralBrain> hardStrategies;
        StrategyBook hardStrategyBook;
        GameData gameData;

        /// <summary>The Expert AI (the Hard AI before 27 Dec): Hard v2's search with the position judge, or the trained network with
        /// the opening book (null if the files are missing).</summary>
        IPlayerController MakeExpert(string name = "Expert AI")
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
                    string vni = Text(valueNetInferno, "Assets/Hommage/Data/value-net-inferno.json");   // Inferno's judge
                    if (!string.IsNullOrEmpty(vni)) { var tj = ValueNet.FromJson(vni); var tpf = new PositionFeatures(gameData); if (tj.Inputs == tpf.Count || tj.Inputs == tpf.Tail1Count) hardTailJudge = tj; }
                    // the game plans (29 Dec): early and late networks and the strategy book (without them the Expert plays as before)
                    string we = Text(annWeightsEarly, "Assets/Hommage/Data/ann-weights-early.json"), wl = Text(annWeightsLate, "Assets/Hommage/Data/ann-weights-late.json");
                    string sbk = Text(strategyBook, "Assets/Hommage/Data/strategy-book.json");
                    if (!string.IsNullOrEmpty(we) && !string.IsNullOrEmpty(wl) && !string.IsNullOrEmpty(sbk))
                    {
                        hardStrategies = new Dictionary<StrategyKind, NeuralBrain> { [StrategyKind.Mid] = hardBrain, [StrategyKind.Early] = NeuralBrain.FromJson(we), [StrategyKind.Late] = NeuralBrain.FromJson(wl) };
                        hardStrategyBook = StrategyBook.FromJson(sbk);
                    }
                }
                Debug.Log(hardJudge != null ? $"[Hommage] Expert AI (Hard v2): search over {hardStyleTables.Count} styles with the position judge" : "[Hommage] Expert AI (Hard v1): network + opening book");
                if (hardJudge != null)   // Hard AI v2 (23 Dec): search over strategy styles, judged by the position network
                    return new SearchAI(gameData, hardBrain, hardValues, hardJudge, hardStyleTables, name)
                        { Book = hardBook, OpponentModel = valueTable, Parallel = !Ui.Web, StrategyBrains = hardStrategies, StrategyBook = hardStrategyBook, TailJudge = hardTailJudge };
                return new NeuralAI(hardBrain, hardValues, name) { Book = hardBook, Lookahead = 2, Variations = 4, Rollouts = 12, OpponentModel = valueTable };   // look-ahead: +5-10 points (22 Dec)
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Hommage] Expert AI files could not be read, using the Hard AI: " + e.Message);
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
        float TopBarHeight => (portrait ? 70 : 64) * (Ui.Mobile ? 1.1f : 1f);

        void ApplyScaler()
        {
            // Landscape 1600x900; portrait 900x1600 sized by width. Phones in landscape size by height (wider screens get more width).
            // Phones: a smaller reference size, so everything is about 1.25x bigger (the shop and setup scroll when needed).
            // Phones in portrait (user, 24 Dec: portrait first): 540 wide, so text and buttons are about a third bigger again.
            scaler.referenceResolution = Ui.Mobile ? (portrait ? new Vector2(540, 960) : new Vector2(1280, 720))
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
            PollOnline();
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
                bool stepping = session.Phase == SessionPhase.Fighting || Replaying;
                if (kb.spaceKey.wasPressedThisFrame && stepping) { autoPlay = false; StepShown(); }
                if (kb.pKey.wasPressedThisFrame && stepping) ToggleAutoPlay();
                if ((kb.sKey.wasPressedThisFrame || kb.fKey.wasPressedThisFrame) && stepping) ToggleFastForward();
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Continue();
                if (kb.zKey.wasPressedThisFrame && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) && session.CanUndo) Undo();
                if (kb.escapeKey.wasPressedThisFrame && setupMenu != null) { setupMenu = null; Render(); }
            }

            if (!autoPlay) return;
            if (session.Phase != SessionPhase.Fighting && !Replaying) { autoPlay = false; SetFast(false); Render(); return; }
            if (fightView != null && fightView.Busy) { autoTimer = 0; return; }   // let the animations finish
            autoTimer += Time.deltaTime;
            if (autoTimer < (fastForward ? 0f : autoPlayDelay)) return;
            autoTimer = 0;
            StepShown();
        }

        // ------------------------------------------------------------ replay (user, 26 Dec)

        /// <summary>The round's fight played again from its start (a copy: the game is not touched), or null.</summary>
        Fight replay;
        bool Replaying => replay != null && !replay.IsOver;

        /// <summary>One activation of the fight on screen: the replay if one is running, else the real fight.</summary>
        void StepShown()
        {
            if (replay == null) { session.StepFight(); return; }
            if (!replay.IsOver) replay.Step();
            Render();
        }

        void StartReplay()
        {
            var f = session.ReplayLastFight();
            if (f == null) return;
            replay = f;
            fightView = null;   // a new table for the new fight
            SetFast(false);
            autoPlay = true;
            autoTimer = autoPlayDelay;
            Sfx.Play("card");
            Render();
        }

        void StopReplay()
        {
            replay = null;
            autoPlay = false;
            SetFast(false);
            fightView = null;
            Render();
        }

        void Continue()
        {
            if (session.Phase == SessionPhase.Buying && session.Player(session.Me).PendingOffer == null)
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
            var open = Factions.Where(FactionOpen).ToArray();
            string mine = yourFaction == "Random" ? open[UnityEngine.Random.Range(0, open.Length)] : yourFaction;
            autoPlay = false;
            heroWasRandom = heroChoice == "Random" || yourFaction == "Random";
            heroIntro = true;   // 29 Dec: every game opens on the "vs" card (the enemy hero is news every game)
            session.StartGame(mine, opponent, (ulong)DateTime.Now.Ticks, opponent: MakeOpponent(), yourHero: heroChoice == "Random" || yourFaction == "Random" ? null : heroChoice);
        }

        // ------------------------------------------------------------ drawing

        void Render()
        {
            ApplyArtAliases();
            Tooltip.Hide();
            if (replay != null && session.Phase != SessionPhase.FightOver && session.Phase != SessionPhase.GameOver) replay = null;
            Remember(almanacArea, ref almanacScroll);
            almanacArea = null;
            if (almanacPanel != null) { Destroy(almanacPanel); almanacPanel = null; }
            if (tutorialPanel != null) { Destroy(tutorialPanel); tutorialPanel = null; }
            if (menuPanel != null) { Destroy(menuPanel); menuPanel = null; }
            if (onlinePanel != null) { Destroy(onlinePanel); onlinePanel = null; }
            if (session.Game == null) gameMenu = gameMenuConfirm = false;
            Ui.Clear(topBar);
            RenderTopBar();
            bool fightPhase = session.Phase == SessionPhase.Fighting || session.Phase == SessionPhase.FightOver || session.Phase == SessionPhase.GameOver;
            var shownFight = replay ?? session.Fight;
            if (fightPhase && fightView != null && fightView.Fight == shownFight && midArea != null)
            {
                // Same fight: keep the animated table, refresh the log and controls.
                Ui.Clear(midArea);
                Middle(midArea, shownFight);
                fightView.Advance();
                TutorialTip();
                OnlineOverlays();
                if (gameMenu) GameMenu();
                if (almanac) AlmanacWindow();
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                return;
            }
            if (session.Phase == SessionPhase.Buying) { Remember(shopScrollArea, ref shopScroll); Remember(recruitAllArea, ref recruitAllScroll); Remember(tierWindowArea, ref tierWindowScroll); }
            else { shopScroll = 1; armyPopup = 0; recruitAll = false; recruitAllScroll = 1; tierWindow = 0; tierWindowScroll = 1; buildingInfo = null; }
            if (session.Phase != SessionPhase.Buying || session.Round > 1) heroIntro = false;
            if (session.Phase != SessionPhase.Setup) setupMenu = null;
            Remember(setupScrollArea, ref setupScroll);
            Ui.Clear(body);
            fightView = null;
            midArea = null;
            shopScrollArea = null;
            setupScrollArea = null;
            recruitAllArea = null;
            tierWindowArea = null;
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
            OnlineOverlays();
            if (gameMenu) GameMenu();
            if (almanac) AlmanacWindow();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        // ------------------------------------------------------------ tutorial

        static string Stat(string label, string value) =>
            $"<size=12><color={Ui.MutedHex}>{label}</color></size>\n<b>{value}</b>";

        void RenderTopBar()
        {
            // Phones in a game use the compact bar either way up (29 Dec: in landscape the full bar broke words mid-word).
            if ((portrait || Ui.Mobile) && session.Game != null) { CompactTopBar(); return; }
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
                if (portrait) Ui.Spacer(row.transform, flexW: 1);
                else Ui.Layout(Ui.Label(row.transform, "Auto-battler prototype · you against an AI", 16, Ui.Muted), flexW: 1);
                AlmanacButton(row.transform);
                SoundToggle(row.transform);
                return;
            }
            var you = session.Player(session.Me);
            var opp = session.Player(session.Them);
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
            if (you.CorpseCap > 0)   // corpses (user, 28 Dec): a second resource, next to gold
                Ui.Layout(Ui.Label(row.transform, Stat("CORPSES", $"{you.Corpses}<size=13><color={Ui.MutedHex}> / {you.CorpseCap}</color></size>"), 20), prefW: 96 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("POINTS", $"{you.Points} / {session.Game.Rules.PointsToWin}"), 20), prefW: 80 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("ARMY", you.Army.Count.ToString()), 20), prefW: 60 * Ui.TextScale);
            Ui.Spacer(row.transform, flexW: 1);
            if (portrait)
            {
                Ui.Layout(Ui.Btn(row.transform, session.Online ? "Leave game" : "New game", NewGameClicked, size: 15), prefW: 120, prefH: 40);
                row = Ui.Row(host, 16, 0, "Opponent row");
                Ui.Layout(row, prefH: 50);
            }
            Ui.Layout(Ui.Label(row.transform, Stat("OPPONENT", $"<color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color><size=12><color={Ui.MutedHex}>  {session.OpponentController.Name}</color></size>"), 20), prefW: 150 * Ui.TextScale);   // the AI's name beside the faction: above it, it wrapped
            Ui.Layout(Ui.Label(row.transform, Stat("POINTS", opp.Points.ToString()), 20), prefW: 64 * Ui.TextScale);
            Ui.Layout(Ui.Label(row.transform, Stat("ARMY", opp.Army.Count.ToString()), 20), prefW: 54 * Ui.TextScale);
            AlmanacButton(row.transform);
            SoundToggle(row.transform);
            if (!portrait) Ui.Layout(Ui.Btn(row.transform, session.Online ? "Leave game" : "New game", NewGameClicked, size: 15), prefW: 120, prefH: 40);
        }

        /// <summary>Gold shown in the top bar last time (-1: none), so a change can roll.</summary>
        int shownGold = -1;

        /// <summary>
        /// Phones in portrait (user, 24 Dec): one row with the round, your gold, the score and a menu button. Army sizes are on
        /// the army buttons; audio and New game are in the menu, away from your thumb.
        /// </summary>
        void CompactTopBar()
        {
            var you = session.Player(session.Me);
            var opp = session.Player(session.Them);
            var trim = Ui.Box(topBar, new Color(Ui.Accent.r, Ui.Accent.g, Ui.Accent.b, 0.45f), "Trim");
            trim.rectTransform.anchorMin = Vector2.zero; trim.rectTransform.anchorMax = new Vector2(1, 0);
            trim.rectTransform.pivot = new Vector2(0.5f, 0); trim.rectTransform.sizeDelta = new Vector2(0, 2);
            var row = Ui.Row(topBar, 10, 0, "Top row");
            row.childForceExpandHeight = false;
            row.childAlignment = TextAnchor.MiddleLeft;
            Ui.Stretch((RectTransform)row.transform, 12, 6, 8, 6);
            Ui.Layout(Ui.Label(row.transform, Stat("ROUND", session.Round.ToString()), 20), prefW: 58 * Ui.TextScale, prefH: 52);
            var goldBox = Ui.Node("Gold", row.transform);
            Ui.Layout(goldBox, prefW: 84 * Ui.TextScale, prefH: 52);
            var coin = Ui.Icon(goldBox, Ui.IconKind.Coin, 30);
            coin.rectTransform.anchorMin = coin.rectTransform.anchorMax = new Vector2(0, 0.5f);
            coin.rectTransform.anchoredPosition = new Vector2(16, 0);
            var gold = Ui.Label(goldBox, $"<b>{you.Gold}</b>", 26, Ui.Ink, TextAnchor.MiddleLeft);
            Ui.Stretch(gold.rectTransform, 36, 0, 0, 0);
            if (shownGold >= 0 && shownGold != you.Gold)
            {
                var roll = gold.gameObject.AddComponent<RollingNumber>();
                roll.Label = gold; roll.From = shownGold; roll.To = you.Gold;
                roll.Format = "<b>{0}</b>";
                goldBox.gameObject.AddComponent<Bump>().Peak = 1.1f;
            }
            shownGold = you.Gold;
            if (you.CorpseCap > 0)   // corpses (user, 28 Dec): a second resource, next to gold
                Ui.Layout(Ui.Label(row.transform, $"<size=22><b>{you.Corpses}</b></size>\n<size=11><color={Ui.MutedHex}>corpses / {you.CorpseCap}</color></size>", 20, Ui.Ink, TextAnchor.MiddleCenter), prefW: 74 * Ui.TextScale, prefH: 52);
            var score = Ui.Label(row.transform,
                $"<size=26><b><color={Ui.FactionHex(you.Faction.Name)}>{you.Points}</color> <color={Ui.MutedHex}>–</color> <color={Ui.FactionHex(opp.Faction.Name)}>{opp.Points}</color></b></size>\n" +
                $"<size=11><color={Ui.MutedHex}>{you.Faction.Name} v {opp.Faction.Name} · first to {session.Game.Rules.PointsToWin}</color></size>", 20, Ui.Ink, TextAnchor.MiddleCenter);
            Ui.Layout(score, flexW: 1, prefH: 52);
            var menu = Ui.Btn(row.transform, "≡", () => { gameMenu = true; autoPlay = false; Render(); }, Ui.Raised, 30, sound: "open");
            Ui.Layout(menu, prefW: 58, prefH: 50, flexW: 0);
        }

        /// <summary>The in-game menu (phones in portrait): audio, New game (asks first) and the opponent.</summary>
        bool gameMenu, gameMenuConfirm;
        GameObject menuPanel;

        void GameMenu()
        {
            var shade = Ui.Box(body, new Color(0, 0, 0, 0.6f), "Game menu");
            shade.raycastTarget = true;
            Ui.Stretch(shade.rectTransform);
            menuPanel = shade.gameObject;
            shade.gameObject.AddComponent<Button>().onClick.AddListener(() => { gameMenu = gameMenuConfirm = false; Render(); });
            var panel = Ui.Round(Ui.Box(shade.transform, Ui.Panel, "Panel"), 16, Ui.Shape.Panel, shadow: true);
            panel.raycastTarget = true;
            panel.gameObject.AddComponent<PopIn>();
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(Mathf.Min(460, body.rect.width - 32), gameMenuConfirm ? 400 : 470);
            var col = Ui.Column(panel.transform, 12, 20);
            Ui.Stretch((RectTransform)col.transform);
            Ui.Title(col.transform, gameMenuConfirm ? (session.Online ? "Leave the game?" : "New game?") : "Menu", 28, Ui.Accent);
            if (gameMenuConfirm)
            {
                Ui.Layout(Ui.Label(col.transform, session.Online ? $"The game ends for both of you: {session.OpponentName} is told you left." : "This game ends and you go back to the start screen.", 16, Ui.Ink), flexH: 1);
                var yes = Ui.Btn(col.transform, session.Online ? "Yes, leave the online game" : "Yes, start a new game", () => { gameMenu = gameMenuConfirm = false; NewGameClicked(); }, Ui.Bad, 18, sound: "confirm");
                Ui.Layout(yes, prefH: 56);
                var no = Ui.Btn(col.transform, "Keep playing", () => { gameMenuConfirm = false; Render(); }, Ui.Raised, 18, sound: "close");
                Ui.Layout(no, prefH: 56);
                return;
            }
            var opp = session.Player(session.Them);
            Ui.Layout(Ui.Label(col.transform, $"Opponent: <color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color>, {session.OpponentController.Name}", 16, Ui.Muted), prefH: 26);
            string audio = Sfx.Muted ? "Audio: muted" : Music.Muted ? "Audio: effects only" : "Audio: music and effects";
            var a = Ui.Btn(col.transform, audio, () =>
            {
                if (!Sfx.Muted && !Music.Muted) Music.Muted = true;
                else if (!Sfx.Muted) Sfx.Muted = true;
                else { Sfx.Muted = false; Music.Muted = false; }
                Render();
            }, Ui.Raised, 18);
            Ui.Layout(a, prefH: 56);
            var alm = Ui.Btn(col.transform, "Almanac: units, heroes, items and keywords", () => { gameMenu = false; almanac = true; Render(); }, Ui.Raised, 18, sound: "open");
            Ui.Layout(alm, prefH: 56);
            if (tutorialOn && tipsHidden)
            {
                var tips = Ui.Btn(col.transform, "Show the tutorial tips", () => { gameMenu = false; tipsHidden = false; Render(); }, Ui.Raised, 18);
                Ui.Layout(tips, prefH: 56);
            }
            var ng = Ui.Btn(col.transform, session.Online ? "Leave the online game…" : "New game…", () => { gameMenuConfirm = true; Render(); }, Ui.Raised, 18);
            Ui.Layout(ng, prefH: 56);
            Ui.Spacer(col.transform, flexH: 1);
            var close = Ui.Btn(col.transform, "Back to the game", () => { gameMenu = false; Render(); }, Ui.Accent, 18, sound: "close");
            close.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(close, prefH: 56);
        }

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

        // ------------------------------------------------------------ online (user, 24 Dec: play my brothers)

        OnlineMatch match;
        NetHost netHost;
        NetJoin netJoin;
        NetDiscovery netFind;
        List<KeyValuePair<string, string>> foundGames;
        List<string> hostAddresses;
        /// <summary>The online window on the start screen: null (closed), "menu", "hosting" or "connecting".</summary>
        string onlineView;
        string onlineError;
        string playerName, joinAddress;
        GameObject onlinePanel;

        string PlayerName { get => playerName ?? (playerName = PlayerPrefs.GetString("hommage.name", "")); set { playerName = value ?? ""; PlayerPrefs.SetString("hommage.name", playerName); } }
        string JoinAddress { get => joinAddress ?? (joinAddress = PlayerPrefs.GetString("hommage.join", "")); set { joinAddress = value ?? ""; PlayerPrefs.SetString("hommage.join", joinAddress); } }

        /// <summary>Both players need the same build: the app version and a fingerprint of the unit data.</summary>
        string VersionTag()
        {
            string data = unitsJson != null ? unitsJson.text : "";
            ulong h = 1469598103934665603UL;
            foreach (char c in data) { h ^= c; h *= 1099511628211UL; }
            return Application.version + "-" + RulesVersion + "-" + h.ToString("x16").Substring(0, 8);
        }

        /// <summary>
        /// Bumped whenever the fight or game rules change in code (not in units.json), so two builds with different rules
        /// refuse to play online instead of drifting apart. 26 Dec evening: Vulnerable before armor, the pair fix.
        /// </summary>
        const string RulesVersion = "r0102e";   // 2 Jan evening: Devils fly again (Scorch targeting kept, within reach), campaign gold changes (user). 2 Jan afternoon: summoned Horde units pair with a never-stacked single, campaign playtest changes (user). r0102c, 2 Jan midday: Devils Half-Ranged with Scorch targeting, Gorgons Heavy 1 and +1 gold, economy buildings rotated (Dungeon Bank, Fortress Den of Thieves, Elves Tree of Learning) (user). r0102b: Gnoll health 2 (f5), Fortress Pairing I 11, Scar Pit scars survive upgrades (user). r0102a: Dragon Fly 11 gold (user).   1 Jan evening: Council Oak, Fellowship, Spotter, Mercenary Guild levels, Bank 4 rounds   // 1 Jan: Dungeon and Fortress (branch dungeon-fortress). 31 Dec: Inferno joins the main build (r3112a); the Order of Fire gets Burn through Immune (r3112b); Mages buff rework, Sunder, Flying reaches the front 3 (r3112c)

        void PollOnline()
        {
            bool redraw = false;
            if (netHost != null)
            {
                var l = netHost.TakeConnection();
                if (l != null) { netHost.Stop(); netHost = null; BeginMatch(l, true); redraw = true; }
                else if (netHost.Error != null) { onlineError = netHost.Error; netHost.Stop(); netHost = null; onlineView = "menu"; redraw = true; }
            }
            if (netJoin != null && netJoin.Done)
            {
                if (netJoin.Link != null) BeginMatch(netJoin.Link, false);
                else { onlineError = netJoin.Error; onlineView = "menu"; }
                netJoin = null;
                redraw = true;
            }
            if (netFind != null && netFind.Done) { foundGames = netFind.Found; netFind = null; redraw = true; }
            if (match != null)
            {
                var before = match.Status;
                match.Poll();   // their turns reach the session, which redraws by itself
                if (match.Status != before)
                {
                    if (match.Status == OnlineMatch.State.Playing) { onlineView = null; tutorialOn = false; autoPlay = false; }
                    if (match.Status == OnlineMatch.State.Failed && !session.Online) { onlineError = match.Error; onlineView = "menu"; match = null; }
                    redraw = true;
                }
            }
            if (redraw) Render();
        }

        void BeginMatch(IMessageLink link, bool host)
        {
            match = new OnlineMatch(session, link, host, VersionTag(), PlayerName, yourFaction, heroChoice, Factions.Where(FactionOpen).ToArray());
            onlineView = "connecting";
            onlineError = null;
        }

        void StartHosting()
        {
            StopNet();
            try
            {
                netHost = new NetHost();
                netHost.Start($"{(PlayerName.Length > 0 ? PlayerName : "Host")}|{yourFaction}");
                hostAddresses = NetHost.LocalAddresses();
                onlineView = "hosting";
                onlineError = null;
            }
            catch (Exception e) { netHost = null; onlineError = "Couldn't host a game: " + e.Message; onlineView = "menu"; }
            Render();
        }

        void StartJoining(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) { onlineError = "Type the host's address first."; Render(); return; }
            StopNet();
            JoinAddress = address.Trim();
            netJoin = new NetJoin(JoinAddress);
            onlineView = "connecting";
            onlineError = null;
            Render();
        }

        void StopNet()
        {
            netHost?.Stop();
            netHost = null;
            netJoin = null;
            if (match != null && !session.Online) { match.Leave(); match = null; }
        }

        /// <summary>Leaves an online game (the other player is told) and goes back to the start screen.</summary>
        void LeaveOnline()
        {
            match?.Leave();
            match = null;
            StopNet();
            onlineView = null;
            autoPlay = false;
            session.Reset();
        }

        void NewGameClicked()
        {
            autoPlay = false;
            if (session.Online || match != null) LeaveOnline();
            else session.Reset();
        }

        void OnApplicationQuit()
        {
            match?.Leave();
            netHost?.Stop();
        }

        /// <summary>The start screen's online window: host, join by address, or find a game on this Wi-Fi.</summary>
        void OnlineWindow()
        {
            var col = Modal("Online", 820, portrait ? 980 : 720, null);
            col.spacing = 10;
            Ui.Title(col.transform, "Play online", 28, Ui.Accent);
            Ui.Label(col.transform, $"Play another person on their own device. You play the faction and hero chosen on the start screen ({yourFaction}, {(heroChoice == "Random" ? "random hero" : heroChoice)}). You both need the same version of the game.", 14, Ui.Muted);
            var nameRow = Ui.Row(col.transform, 10);
            Ui.Layout(nameRow, prefH: 50, flexH: 0);
            Ui.Layout(Ui.Label(nameRow.transform, "Your name", 16), prefW: 110 * Ui.TextScale, flexW: 0);
            Ui.Layout(TextInput(nameRow.transform, PlayerName, "Player", v => PlayerName = v), flexW: 1);
            switch (onlineView)
            {
                case "hosting":
                {
                    string ips = hostAddresses == null || hostAddresses.Count == 0 ? "(no network found)" : string.Join("   or   ", hostAddresses);
                    Ui.Label(col.transform, $"<b>Waiting for someone to join…</b>\nTell them this address:\n<size=26><color={Ui.AccentHex}><b>{ips}</b></color></size>\nOn the same Wi-Fi they can also tap \"Find games on this Wi-Fi\".", 16);
                    Ui.Spacer(col.transform, flexH: 1);
                    var cancel = Ui.Btn(col.transform, "Stop hosting", () => { StopNet(); onlineView = "menu"; Render(); }, Ui.Raised, 17, sound: "close");
                    Ui.Layout(cancel, prefH: 54);
                    break;
                }
                case "connecting":
                {
                    Ui.Label(col.transform, match != null ? (match.IsHost ? "Someone joined: starting the game…" : "Connected: the host is starting the game…") : $"Connecting to {JoinAddress}…", 18);
                    Ui.Spacer(col.transform, flexH: 1);
                    var stop = Ui.Btn(col.transform, "Cancel", () => { match?.Leave(); match = null; StopNet(); onlineView = "menu"; Render(); }, Ui.Raised, 17, sound: "close");
                    Ui.Layout(stop, prefH: 54);
                    break;
                }
                default:
                {
                    var host = Ui.Btn(col.transform, "<b>Host a game</b>  <size=13>you wait and the other player joins you</size>", StartHosting, Ui.Accent, 19, sound: "confirm");
                    host.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                    Ui.Layout(host, prefH: 60);
                    Ui.Label(col.transform, "<b>Join a game</b>: type the host's address (they see it when they host)", 15);
                    var joinRow = Ui.Row(col.transform, 10);
                    Ui.Layout(joinRow, prefH: 54, flexH: 0);
                    Ui.Layout(TextInput(joinRow.transform, JoinAddress, "e.g. 192.168.1.23", v => JoinAddress = v), flexW: 1);
                    var join = Ui.Btn(joinRow.transform, "Join", () => StartJoining(JoinAddress), Ui.Raised, 18, sound: "confirm");
                    Ui.Layout(join, prefW: 110, flexW: 0);
                    var find = Ui.Btn(col.transform, netFind != null ? "Searching this Wi-Fi…" : "Find games on this Wi-Fi", () => { if (netFind == null) { netFind = new NetDiscovery(); foundGames = null; Render(); } }, Ui.Raised, 16);
                    Ui.Layout(find, prefH: 48);
                    if (foundGames != null)
                    {
                        if (foundGames.Count == 0) Ui.Label(col.transform, "No games found on this Wi-Fi. Type the host's address instead.", 14, Ui.Muted);
                        foreach (var g in foundGames)
                        {
                            var parts = g.Value.Split('|');
                            string addr = g.Key;
                            var b = Ui.Btn(col.transform, $"Join <b>{parts[0]}</b> ({(parts.Length > 1 ? parts[1] : "?")}) at {addr}", () => StartJoining(addr), Color.Lerp(Ui.Raised, Ui.Good, 0.3f), 16, sound: "confirm");
                            Ui.Layout(b, prefH: 48);
                        }
                    }
                    Ui.Label(col.transform, $"<color={Ui.MutedHex}><size=13>Same house: both on the same Wi-Fi. Different houses: the host forwards TCP port {NetHost.Port} on their router to their device, or you both install Tailscale (free) and join the host's Tailscale address (100.x.y.z). On Windows, allow Hommage through the firewall when it asks.</size></color>", 13);
                    Ui.Spacer(col.transform, flexH: 1);
                    break;
                }
            }
            if (!string.IsNullOrEmpty(onlineError)) Ui.Label(col.transform, onlineError, 15, Ui.Bad);
            var close = Ui.Btn(col.transform, "Close", () => { match?.Leave(); match = null; StopNet(); onlineView = null; Render(); }, Ui.Raised, 16, sound: "close");
            Ui.Layout(close, prefH: 48);
        }

        /// <summary>A one-line text box (a phone shows its keyboard when it's tapped).</summary>
        Component TextInput(Transform parent, string value, string placeholder, Action<string> changed)
        {
            var bg = Ui.Round(Ui.Box(parent, Ui.Page, "Input"), 8, Ui.Shape.Flat);
            bg.raycastTarget = true;
            var text = Ui.Label(bg.transform, "", 18, Ui.Ink, TextAnchor.MiddleLeft);
            text.supportRichText = false;
            Ui.Stretch(text.rectTransform, 12, 4, 12, 4);
            var ph = Ui.Label(bg.transform, placeholder, 18, Ui.Muted, TextAnchor.MiddleLeft);
            ph.fontStyle = FontStyle.Italic;
            Ui.Stretch(ph.rectTransform, 12, 4, 12, 4);
            var field = bg.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.lineType = InputField.LineType.SingleLine;
            field.text = value ?? "";
            field.onValueChanged.AddListener(v => changed(v));
            return bg;
        }

        /// <summary>In an online game: a banner while you wait for their turn or if the games stop matching; a window if they leave.</summary>
        void OnlineOverlays()
        {
            if (!session.Online) return;
            if (match != null && (match.Status == OnlineMatch.State.Failed || match.Status == OnlineMatch.State.Ended)) { ConnectionLost(); return; }
            string text = session.Desync != null ? $"The two games no longer match ({session.Desync}). Finish this fight, then start a new game."
                : session.WaitingForOpponent ? $"Waiting for {session.OpponentName} to end their turn…" : null;
            if (text == null) return;
            var strip = Ui.Round(Ui.Box(body, session.Desync != null ? new Color(0.45f, 0.1f, 0.1f, 0.95f) : new Color(0.1f, 0.12f, 0.16f, 0.95f), "Online banner"), 10, Ui.Shape.Panel, shadow: true);
            onlinePanel = strip.gameObject;
            var r = strip.rectTransform;
            r.anchorMin = new Vector2(0, 1); r.anchorMax = new Vector2(1, 1); r.pivot = new Vector2(0.5f, 1);
            r.sizeDelta = new Vector2(-24, 48 * Ui.TextScale);
            r.anchoredPosition = new Vector2(0, -6);
            var l = Ui.Label(strip.transform, text, 16, Ui.Ink, TextAnchor.MiddleCenter);
            Ui.Stretch(l.rectTransform, 12, 4, 12, 4);
        }

        void ConnectionLost()
        {
            var shade = Ui.Box(body, new Color(0, 0, 0, 0.6f), "Connection lost");
            shade.raycastTarget = true;
            Ui.Stretch(shade.rectTransform);
            onlinePanel = shade.gameObject;
            var panel = Ui.Round(Ui.Box(shade.transform, Ui.Panel, "Panel"), 16, Ui.Shape.Panel, shadow: true);
            panel.raycastTarget = true;
            var pr = panel.rectTransform;
            pr.anchorMin = pr.anchorMax = new Vector2(0.5f, 0.5f);
            pr.sizeDelta = new Vector2(Mathf.Min(560, body.rect.width - 32), 300);
            var col = Ui.Column(panel.transform, 12, 20);
            Ui.Stretch((RectTransform)col.transform);
            Ui.Title(col.transform, match.Status == OnlineMatch.State.Ended ? "The game has ended" : "Connection lost", 28, Ui.Accent);
            Ui.Layout(Ui.Label(col.transform, match.Error ?? "The other player has gone.", 16), flexH: 1);
            var back = Ui.Btn(col.transform, "Back to the start", LeaveOnline, Ui.Accent, 18, sound: "close");
            back.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(back, prefH: 56);
        }

        /// <summary>
        /// -hommageNetTest host DIR | join ADDRESS DIR: plays a whole online game with Auto-buy between two copies of the
        /// game (e.g. on one PC) and writes each round's fingerprint to DIR/net-log.txt, with a few screenshots.
        /// </summary>
        IEnumerator NetTest(string[] a)
        {
            int i = Array.IndexOf(a, "-hommageNetTest");
            bool hosting = a[i + 1] == "host";
            string dir = hosting ? a[i + 2] : a[i + 3];
            System.IO.Directory.CreateDirectory(dir);
            var log = new StringBuilder();
            yield return new WaitForSeconds(0.5f);
            PlayerName = hosting ? "Ann" : "Bob";
            yourFaction = hosting ? "Mages" : "Undead";
            heroChoice = "Random";
            if (hosting) { StartHosting(); yield return Shot(dir, "online-hosting"); }
            else { yield return new WaitForSeconds(1.5f); StartJoining(a[i + 2]); }
            float t0 = Time.realtimeSinceStartup;
            while (!session.Online && Time.realtimeSinceStartup - t0 < 60) yield return null;
            log.AppendLine($"started online={session.Online} me={session.Me} vs {session.OpponentName}");
            int guard = 0;
            while (session.Online && session.Phase != SessionPhase.GameOver && guard++ < 5000 && match != null && match.Status == OnlineMatch.State.Playing)
            {
                if (session.Phase == SessionPhase.Buying && !session.WaitingForOpponent)
                {
                    if (session.Player(session.Me).PendingOffer != null) session.ChooseItem(0);
                    session.AutoBuy();
                    if (session.Round == 2) yield return Shot(dir, "online-buy");
                    session.EndTurn();
                    if (session.WaitingForOpponent && session.Round == 2) yield return Shot(dir, "online-waiting");
                }
                if (session.Phase == SessionPhase.Fighting)
                {
                    if (session.Round == 3) { session.StepFight(); yield return new WaitForSeconds(0.4f); yield return Shot(dir, "online-fight"); }
                    SkipFight();
                }
                if (session.Phase == SessionPhase.FightOver)
                {
                    log.AppendLine($"round {session.Round} {session.StateHash()} score {session.Player(session.Me).Points}-{session.Player(session.Them).Points} desync {session.Desync}");
                    NextRound();
                }
                yield return null;
            }
            log.AppendLine($"end phase {session.Phase} winner {session.Game?.Winner} desync {session.Desync} status {match?.Status} {match?.Error}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "net-log.txt"), log.ToString());
            yield return Shot(dir, "online-end");
            yield return new WaitForSeconds(1f);
            Application.Quit();
        }

        // ------------------------------------------------------------ setup

        /// <summary>Setup: which dropdown is open ("faction", "hero", "opponent", "difficulty"), or null.</summary>
        string setupMenu;

        static readonly (string id, string blurb)[] Difficulties =
        {
            (Difficulty.Easy, "judges units and buildings mostly by price"),
            (Difficulty.Medium, "knows some combos and counters"),
            (Difficulty.Hard, "weighs every purchase with everything it learned"),
            (Difficulty.Expert, "plans ahead, adapts its strategy"),
        };
        static readonly Color DifficultyTint = Ui.Hex("#7a8aa8");

        static Color FactionTint(string f) => f == "Random" ? Ui.Accent : Ui.FactionColor(f);
        string FactionBlurb(string f) => f == "Random" ? $"any of the {Factions.Length}, chosen at the start" : Blurb[f].Replace("\n", " ");
        Texture FactionArt(string f) => f == "Random" ? null : CardView.ArtFor(session.Data.Faction(f).Lines.Last().Base.Name);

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
                col = ScrollColumn(area, 14, ref setupScroll);
            }
            else
            {
                col = Ui.Column(panel.transform, 14, 28);
                Ui.Stretch((RectTransform)col.transform);
            }

            Ui.Title(col.transform, "New game", 32, Ui.Accent);
            // Each choice is one large button that opens a dropdown list (user, 24 Dec).
            float choiceH = 132;
            var anchors = new Dictionary<string, RectTransform>();
            Transform Pair()
            {
                if (portrait) return col.transform;
                var row = Ui.Row(col.transform, 16);
                Ui.Layout(row, prefH: choiceH, flexH: 0);
                return row.transform;
            }
            var top = Pair();
            anchors["faction"] = SetupChoice(top, "faction", "Your faction", yourFaction, LockNote(faction: yourFaction) ?? FactionBlurb(yourFaction), FactionTint(yourFaction), FactionArt(yourFaction), choiceH);
            var hero = yourFaction == "Random" ? null : Heroes.Named(heroChoice);
            anchors["hero"] = SetupChoice(top, "hero", "Your hero", hero?.Name ?? "Random",
                hero != null ? hero.Text : yourFaction == "Random" ? "a random hero of the random faction" : "one of your heroes, chosen at the start",
                hero != null ? Ui.FactionColor(yourFaction) : Ui.Accent, HeroArt(hero?.Name), choiceH);
            var bottom = Pair();
            anchors["opponent"] = SetupChoice(bottom, "opponent", "Opponent", opponentChoice, FactionBlurb(opponentChoice) + " · their hero is random",
                FactionTint(opponentChoice), FactionArt(opponentChoice), choiceH);
            var diff = Difficulties.FirstOrDefault(d => d.id == aiChoice);
            if (diff.id == null) diff = Difficulties[1];
            anchors["difficulty"] = SetupChoice(bottom, "difficulty", "Difficulty", diff.id, LockNote(difficulty: diff.id) ?? diff.blurb, DifficultyTint, null, choiceH);

            Ui.Label(col.transform,
                $"First to 10 points wins. You start with 10 gold and your Tier 1 building. From round 2 both players get the same random income, {new GameRules().RandomIncomeMin:0.##}–{new GameRules().RandomIncomeMax:0.##} × the round number.\n" +
                "Every unit you own fights every round. Build a tier's building to unlock its unit; the upgrade building unlocks the upgraded unit.\n" +
                "Every 4th round (4, 8 ... 20) you choose one of two items, tier 1 to tier 5." +
                (Ui.Mobile ? "" : "\nKeys: <b>Enter</b> end turn / next round · <b>Space</b> step the fight · <b>P</b> auto-play · <b>F</b> fast forward."),
                15, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            var saved = SavedLines();
            if (saved != null && saved.Length > 1)
            {
                var head = saved.FirstOrDefault(l => l.StartsWith("start|"))?.Split('|');
                int rounds = saved.Count(l => l == "next") + 1;
                string savedId = saved.FirstOrDefault(l => l.StartsWith("tutorial|"))?.Split('|')[1] ?? "";
                var savedTut = Tutorials.Named(savedId);
                var savedMap = Campaign.Named(savedId);
                var resume = Ui.Btn(col.transform, savedMap != null ? $"Resume {savedMap.Label}, round {rounds}" : savedTut != null ? $"Resume the {Plain(savedTut)} tutorial, round {rounds}"
                    : head == null ? "Resume game" : $"Resume your game: {head[1]} vs {head[2]}, round {rounds}", () => ResumeGame(saved), Ui.Good, 20);
                resume.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(resume, prefH: 50);
            }
            var buttons = Ui.Row(col.transform, 16);
            Ui.Layout(buttons, prefH: 58, flexH: 0);
            bool newPlayer = Progress(FirstMap) == 0;
            var tut = Ui.Btn(buttons.transform, portrait ? "<b>Campaign</b>" : newPlayer ? "<b>Campaign</b>  <size=13>start here</size>" : "<b>Campaign</b>  <size=13>24 maps</size>",
                () => { campaignWindow = true; Render(); }, newPlayer ? Color.Lerp(Ui.Raised, Ui.Accent, 0.45f) : Ui.Raised, 18, sound: "open");
            Ui.Layout(tut, flexW: 1, flexH: 1);
            if (!Ui.Web)   // the browser build has no sockets
            {
                var online = Ui.Btn(buttons.transform, portrait ? "<b>Online</b>" : "<b>Play online</b>  <size=13>against a person</size>",
                    () => TryPlay(true, () => { onlineView = "menu"; onlineError = null; Render(); }), Color.Lerp(Ui.Raised, Ui.Good, 0.35f), 18, sound: "open");
                Ui.Layout(online, flexW: 1, flexH: 1);
            }
            var start = Ui.Btn(buttons.transform, "Start game", () => TryPlay(false, () => { tutorialOn = false; StartGame(); }), Ui.Accent, 22, sound: "confirm");
            Ui.Layout(start, flexW: 2, flexH: 1);
            start.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;

            if (setupMenu != null && anchors.TryGetValue(setupMenu, out var anchor)) SetupMenu(r, anchor, setupMenu);
            if (onlineView != null) OnlineWindow();
            if (tutorialsWindow) TutorialsWindow();
            if (campaignWindow) CampaignWindow();
            if (gate != null) GateWindow();
        }

        /// <summary>A square picture (or a letter) at the left of a setup button or menu row.</summary>
        static void SidePicture(RectTransform parent, Texture art, string letter, Color tint, float size, float pad)
        {
            var frame = Ui.Round(Ui.Box(parent, Color.Lerp(Ui.Panel, tint, 0.45f), "Picture"), 8, Ui.Shape.Flat);
            var fr = frame.rectTransform;
            fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(0, 0.5f);
            fr.sizeDelta = new Vector2(size, size);
            fr.anchoredPosition = new Vector2(pad, 0);
            frame.gameObject.AddComponent<RectMask2D>();
            if (art != null)
            {
                var raw = Ui.Node("Art", frame.transform).gameObject.AddComponent<RawImage>();
                raw.texture = art;
                raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = art.width / (float)art.height;
            }
            else Ui.Stretch(Ui.Title(frame.transform, letter, Mathf.RoundToInt(size * 0.42f), new Color(1, 1, 1, 0.85f), TextAnchor.MiddleCenter).rectTransform);
        }

        /// <summary>One large setup button: what it sets, the current choice in big type, a line of detail, and ▼ (opens its list).</summary>
        RectTransform SetupChoice(Transform parent, string id, string caption, string value, string detail, Color tint, Texture art, float height)
        {
            bool open = setupMenu == id;
            var b = Ui.Btn(parent, "", () => { setupMenu = open ? null : id; Render(); }, Color.Lerp(Ui.Raised, tint, open ? 0.5f : 0.25f), 18, sound: open ? "close" : "open");
            Ui.Layout(b, flexW: 1, prefH: height, minH: height);
            var empty = b.GetComponentInChildren<UnityEngine.UI.Text>();
            if (empty != null) empty.gameObject.SetActive(false);
            b.gameObject.AddComponent<KeywordHover>().Text = $"<b>{value}</b>: {detail}";
            var root = (RectTransform)b.transform;
            float pad = 12, pic = height - 2 * pad, left = pad + pic + 16, right = 46;
            SidePicture(root, art, value == "Random" ? "?" : value.Substring(0, 1), tint, pic, pad);
            var cap = Ui.Label(root, caption.ToUpperInvariant(), 12, Ui.Muted, TextAnchor.LowerLeft);
            Ui.Place(cap.rectTransform, 0, 0.7f, 1, 1, left, 0, right, pad);
            var name = Ui.Title(root, value, 28, Color.Lerp(Ui.Ink, tint, 0.3f), TextAnchor.MiddleLeft);
            Ui.Place(name.rectTransform, 0, 0.36f, 1, 0.72f, left, 0, right, 0);
            var info = Ui.Label(root, detail, 13, Ui.Ink, TextAnchor.UpperLeft);
            info.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Place(info.rectTransform, 0, 0, 1, 0.37f, left, pad - 4, right, 0);
            var chev = Ui.Label(root, open ? "▲" : "▼", 18, Ui.Ink, TextAnchor.MiddleCenter);
            Ui.Place(chev.rectTransform, 1, 0, 1, 1, -right, 0, 8, 0);
            return root;
        }

        /// <summary>
        /// The open setup dropdown (user, 24 Dec): its choices as large rows under the button (above it if there's no room;
        /// centred on phones, like a native picker). Tap a row to choose, outside to close.
        /// </summary>
        void SetupMenu(RectTransform setupPanel, RectTransform anchor, string id)
        {
            var options = new List<(string value, string detail, Color tint, Texture art, Action pick)>();
            switch (id)
            {
                case "faction":
                    foreach (var f in Factions.Concat(new[] { "Random" }))
                    {
                        string v = f;
                        options.Add((v, LockNote(faction: v) ?? FactionBlurb(v), FactionTint(v), FactionArt(v), () => { if (yourFaction != v) heroChoice = "Random"; yourFaction = v; }));
                    }
                    break;
                case "hero":
                    if (yourFaction != "Random")
                        foreach (var hd in Heroes.For(yourFaction))
                        {
                            string v = hd.Name;
                            options.Add((v, hd.Text, Ui.FactionColor(yourFaction), HeroArt(v), () => heroChoice = v));
                        }
                    options.Add(("Random", yourFaction == "Random" ? "a random hero of the random faction" : "one of your heroes, chosen at the start", Ui.Accent, null, () => heroChoice = "Random"));
                    break;
                case "opponent":
                    foreach (var f in Factions.Concat(new[] { "Random" }))
                    {
                        string v = f;
                        options.Add((v, FactionBlurb(v), FactionTint(v), FactionArt(v), () => opponentChoice = v));
                    }
                    break;
                default:
                    foreach (var d in Difficulties)
                    {
                        string v = d.id;
                        options.Add((v, LockNote(difficulty: v) ?? d.blurb, DifficultyTint, null, () => aiChoice = v));
                    }
                    break;
            }
            string current = id == "faction" ? yourFaction : id == "hero" ? (yourFaction == "Random" ? "Random" : heroChoice) : id == "opponent" ? opponentChoice : aiChoice;

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(setupPanel);
            var shade = Ui.Box(body, new Color(0, 0, 0, 0.4f), "Menu shade");
            shade.raycastTarget = true;
            Ui.Stretch(shade.rectTransform);
            shade.gameObject.AddComponent<Button>().onClick.AddListener(() => { setupMenu = null; Sfx.Play("close"); Render(); });
            var menu = Ui.Round(Ui.Box(shade.transform, Ui.Panel, "Menu"), 12, Ui.Shape.Panel, shadow: true);
            menu.raycastTarget = true;
            menu.gameObject.AddComponent<PopIn>();
            float rowH = (id == "hero" ? 104 : 72) * (Ui.Mobile ? Ui.TextScale : 1);
            float W = body.rect.width, H = body.rect.height;
            float h = Mathf.Min(options.Count * (rowH + 6) + 14, H - 24);
            float width, left, topY;
            if (Ui.Mobile)
            {
                width = Mathf.Min(W - 24, 820);
                left = (W - width) / 2;
                topY = (H + h) / 2;
            }
            else
            {
                var corners = new Vector3[4];
                anchor.GetWorldCorners(corners);
                Vector2 lo = (Vector2)body.InverseTransformPoint(corners[0]) - body.rect.min;
                Vector2 hi = (Vector2)body.InverseTransformPoint(corners[2]) - body.rect.min;
                width = Mathf.Min(W - 24, Mathf.Max(hi.x - lo.x, 480));
                left = Mathf.Clamp(lo.x, 12, W - width - 12);
                topY = lo.y - 6;   // under the button
                if (topY - h < 12) topY = hi.y + 6 + h <= H - 12 ? hi.y + 6 + h : Mathf.Clamp(topY, h + 12, H - 12);   // else above it, else where it fits
            }
            var mr = menu.rectTransform;
            mr.anchorMin = mr.anchorMax = Vector2.zero;
            mr.pivot = new Vector2(0, 1);
            mr.sizeDelta = new Vector2(width, h);
            mr.anchoredPosition = new Vector2(left, topY);
            var area = Ui.Node("Options", menu.transform);
            Ui.Stretch(area, 7, 7, 7, 7);
            float scroll = 1;
            var list = ScrollColumn(area, 6, ref scroll);
            foreach (var o in options)
            {
                var opt = o;
                bool sel = opt.value == current;
                var b = Ui.Btn(list.transform, "", () => { opt.pick(); setupMenu = null; Render(); },
                    sel ? Color.Lerp(Ui.Raised, opt.tint, 0.55f) : Color.Lerp(Ui.Panel2, opt.tint, 0.18f), 16, sound: "click");
                Ui.Layout(b, prefH: rowH, minH: rowH);
                var e = b.GetComponentInChildren<UnityEngine.UI.Text>();
                if (e != null) e.gameObject.SetActive(false);
                b.gameObject.AddComponent<KeywordHover>().Text = $"<b>{opt.value}</b>: {opt.detail}";
                var row = (RectTransform)b.transform;
                float pic = Mathf.Min(rowH - 14, 72), l = 7 + pic + 12;
                float split = id == "hero" ? 0.64f : 0.5f;   // heroes: room for three lines of their ability
                SidePicture(row, opt.art, opt.value == "Random" ? "?" : opt.value.Substring(0, 1), opt.tint, pic, 7);
                var title = Ui.Title(row, opt.value, 22, Ui.Ink, TextAnchor.LowerLeft);
                Ui.Place(title.rectTransform, 0, split, 1, 1, l, 0, 40, 6);
                var det = Ui.Label(row, opt.detail, 13, sel ? Ui.Ink : Ui.Muted, TextAnchor.UpperLeft);
                det.verticalOverflow = VerticalWrapMode.Truncate;
                Ui.Place(det.rectTransform, 0, 0, 1, split, l, 4, 40, 2);
                if (sel)
                {
                    var tick = Ui.Label(row, "✓", 22, Ui.Accent, TextAnchor.MiddleCenter);
                    Ui.Place(tick.rectTransform, 1, 0, 1, 1, -36, 0, 6, 0);
                }
            }
        }

        // ------------------------------------------------------------ buy phase

        void RenderBuy()
        {
            var you = session.Player(session.Me);
            var opp = session.Player(session.Them);
            var game = session.Game;
            float sideFrac = portrait ? 0 : 0.22f;
            float bottomH = portrait ? 170 * Ui.TextScale : 0;   // portrait: the control bar (Recruit and End turn, then the rest)

            var shop = Ui.Node("Shop", body);
            shopScrollArea = shop;
            if (portrait) Ui.Place(shop, 0, 0, 1, 1, 10, bottomH + 14, 10, 8);
            else Ui.Place(shop, 0, 0, 1 - sideFrac, 1, 14, 12, 8, 10);

            // Build screen (user, 24 Dec): every building is one button of the same size, in a grid. A tier's base and
            // upgrade buildings share one (the upgrade needs the base). Units are bought in the Recruit window.
            float shopH = body.rect.height - (portrait ? bottomH + 22 : 22);
            float shopW = portrait ? body.rect.width - 20 : body.rect.width * (1 - sideFrac) - 22;
            float header = 28 * Ui.TextScale;
            var tiles = BuildingTiles(you);
            int cols = portrait ? 3 : 5;
            int rows = (tiles.Count + cols - 1) / cols;
            tileW = Mathf.Floor((shopW - 8 * (cols - 1) - 4) / cols);
            tileH = portrait ? Mathf.Clamp(tileW * 1.3f, 230, 380) : Mathf.Clamp((shopH - header - 8 * (rows + 1)) / rows, 190, 290);
            var col = ScrollColumn(shop, 8, ref shopScroll);
            string bf = game.ActiveBattlefield != null
                ? $"   <color={Ui.AccentHex}><size=15>Battlefield: {game.ActiveBattlefield.Name} ({game.ActiveBattlefield.Description}) · {game.BattlefieldRoundsLeft} round{(game.BattlefieldRoundsLeft == 1 ? "" : "s")} left</size></color>"
                : "";
            if (portrait)
            {
                Ui.Layout(Ui.Title(col.transform, $"Build  <color={Ui.MutedHex}><size=12>tap a building to open it · its price builds it</size></color>", 22, Ui.Accent), prefH: header);
                if (bf.Length > 0) Ui.Layout(Ui.Label(col.transform, bf.Trim(), 13), prefH: 36 * Ui.TextScale);
            }
            else Ui.Layout(Ui.Title(col.transform, $"Build  <color={Ui.MutedHex}><size=14>Tap a building to open it (its units, what it does); its price button builds it.</size></color>{bf}", 22, Ui.Accent), prefH: header);
            for (int i = 0; i < tiles.Count; i += cols)
            {
                var row = Ui.Row(col.transform, 8);
                Ui.Layout(row, prefH: tileH);
                for (int j = i; j < i + cols; j++)
                {
                    if (j < tiles.Count) tiles[j](row.transform);
                    else Ui.Layout(Ui.Node("Empty", row.transform), prefW: tileW, flexW: 0);
                }
            }

            var side = Ui.Round(Ui.Box(body, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.92f), "Side"), 12, Ui.Shape.Panel, shadow: true);
            if (portrait) Ui.Place(side.rectTransform, 0, 0, 1, 0, 10, 8, 10, -bottomH);
            else Ui.Place(side.rectTransform, 1 - sideFrac, 0, 1, 1, 6, 12, 14, 10);
            var sc = Ui.Column(side.transform, 8, 12);
            Ui.Stretch((RectTransform)sc.transform);

            // Recruit (user, 24 Dec): the one place to buy units, every tier in one window. Big: it's the main action.
            Transform mainRow = sc.transform;
            if (portrait)
            {
                var mr = Ui.Row(sc.transform, 8);
                Ui.Layout(mr, prefH: 68 * Ui.TextScale);
                mainRow = mr.transform;
            }
            var recruit = Ui.Btn(mainRow, portrait ? "<b>Recruit units ›</b>" : "<b>Recruit units ›</b>\n<size=13>every unit, every tier</size>", () => { recruitAll = true; Render(); }, Ui.Accent, portrait ? 21 : 26, sound: "open");
            recruit.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(recruit, prefH: (portrait ? 68 : 102) * Ui.TextScale, flexW: portrait ? 1.5f : 1);
            if (portrait)
            {
                Ui.Layout(UndoButton(mainRow, 17), prefH: 68 * Ui.TextScale, flexW: 0.55f);
                var endP = Ui.Btn(mainRow, session.WaitingForOpponent ? "<b>Waiting…</b>" : "<b>End turn</b>", () => { Sfx.Play("card"); session.EndTurn(); }, Ui.Hex("#c98f45"), 21, sound: "confirm");
                endP.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(endP, prefH: 68 * Ui.TextScale, flexW: 1);
            }
            var armies = portrait ? (Transform)Ui.Row(sc.transform, 6).transform : sc.transform;
            if (portrait) Ui.Layout((Component)armies, prefH: 40 * Ui.TextScale);
            ArmyButton(armies, portrait ? $"Army · {you.Army.Count}" : $"Your army · {you.Army.Count} ›", 1);
            ArmyButton(armies, portrait ? $"<color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color> · {opp.Army.Count}" : $"<color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color> army · {opp.Army.Count} ›", 2);
            var cal = Ui.Btn(armies, portrait ? "Calendar" : "Calendar ›", () => { calendarPopup = true; Render(); }, Ui.Raised, 15);
            Ui.Layout(cal, prefH: 40 * Ui.TextScale, flexW: 1);
            if (you.CampOffer != null) EventButton(armies, portrait ? "Camp" : "Mercenary camp ›", () => { campSeenRound = 0; Render(); });
            if (you.MerchantOffer != null) EventButton(armies, portrait ? "Merchant" : "Merchant ›", () => { merchantSeenRound = 0; Render(); });
            if (you.Selling != SellEvent.None && you.SellsLeft > 0) EventButton(armies, portrait ? "Sell" : "Sell units ›", () => { sellSeenRound = 0; Render(); });
            if (portrait)
            {
                var autoP = Ui.Btn(armies, "Auto-buy", () => session.AutoBuy(), size: 15);
                Ui.Layout(autoP, prefH: 40 * Ui.TextScale, flexW: 1);
            }

            if (!portrait)
            {
                if (you.CorpseCap > 0) Ui.Label(sc.transform, $"Corpses: <b>{you.Corpses}</b> / {you.CorpseCap}" + (!you.HasExtra(Extras.BoneMasonry) ? ""
                    : you.CorpsesForBuildings ? $"  <color={Ui.MutedHex}><size=12>(paying for buildings, {game.Rules.MasonryCorpsesPerGold} = 1 gold)</size></color>"
                    : $"  <color={Ui.MutedHex}><size=12>(kept for the Graveyard)</size></color>"), 14);
                var econLine = EconomyStatus(you);
                if (econLine != null) Ui.Label(sc.transform, econLine, 14);
                var taken = session.TakenThisTurn;
                if (taken.Count > 0)
                {
                    Ui.Label(sc.transform, "This turn", 16, style: FontStyle.Bold);
                    Ui.Label(sc.transform, string.Join("\n", taken.Select(a => "· " + GameSession.Describe(a))), 13, Ui.Muted);
                }
                Ui.Spacer(sc.transform, flexH: 1);
                if (!string.IsNullOrEmpty(session.Message)) Ui.Label(sc.transform, session.Message, 14, Ui.Accent);
            }
            else
            {
                var msg = Ui.Label(sc.transform, session.Message ?? "", 13, Ui.Accent, TextAnchor.MiddleCenter);
                msg.verticalOverflow = VerticalWrapMode.Truncate;
                Ui.Layout(msg, prefH: 20 * Ui.TextScale, flexH: 0);
            }
            if (!portrait)
            {
                var tools = Ui.Row(sc.transform, 8);
                Ui.Layout(tools, prefH: 42, flexH: 0);
                Ui.Layout(UndoButton(tools.transform, 15), prefH: 42, flexW: 1);
                var auto = Ui.Btn(tools.transform, "Auto-buy", () => session.AutoBuy(), size: 15);
                Ui.Layout(auto, prefH: 42, flexW: 1);
                var end = Ui.Btn(sc.transform, session.WaitingForOpponent ? "Waiting for the other turn…" : "End turn · Enter", () => { Sfx.Play("card"); session.EndTurn(); }, Ui.Accent, 20, sound: "confirm");
                end.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(end, prefH: 62, flexW: 1);
            }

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
                var news = session.Player(session.Me).EconomyNews;
                var sub = Ui.Label(strip.transform, $"+{session.Game.CurrentIncome} gold" + (news != null ? $" ({news})" : "") + (game.ActiveBattlefield != null ? $" · {game.ActiveBattlefield.Name}" : ""), 15, Ui.Ink, TextAnchor.MiddleCenter);
                Ui.Place(sub.rectTransform, 0, 0.05f, 1, 0.42f);
                var card = host.gameObject.AddComponent<ResultBanner>();
                card.Ready = () => true;
                card.Hold = 1.1f;
                card.Strip = sr;
            }

            // One popup at a time, most urgent first.
            bool newBattlefield = game.ActiveBattlefield != null && game.BattlefieldLastRound - Battlefields.Duration + 1 == session.Round;
            if (heroIntro && you.Hero != null) HeroIntroPopup(you, session.Player(session.Them));
            else if (you.PendingOffer != null) ItemOffer(you);
            else if (you.CampOffer != null && campSeenRound != session.Round) CampPopup(you);
            else if (you.MerchantOffer != null && merchantSeenRound != session.Round) MerchantPopup(you);
            else if (you.Selling != SellEvent.None && you.Selling != SellEvent.SoulMarket && you.SellsLeft > 0 && you.Army.Count > 0 && sellSeenRound != session.Round) SellPopup(you);   // the Soul market waits for its button
            else if ((game.ActiveModifier != null || newBattlefield) && modifierSeenRound != session.Round)
                ModifierPopup(string.Join("\n\n", new[]
                {
                    game.ActiveModifier?.Name,
                    newBattlefield ? $"Battlefield for {Battlefields.Duration} rounds: {game.ActiveBattlefield.Name}. {game.ActiveBattlefield.Description}." : null,
                }.Where(t => t != null)));
            else if (recruitAll) RecruitAllWindow(you);
            else if (tierWindow > 0 && you.Faction.Lines.Any(l => l.Tier == tierWindow)) TierWindow(you, you.Faction.Lines.First(l => l.Tier == tierWindow));
            else if (buildingInfo != null) BuildingInfoPopup();
            else if (calendarPopup) CalendarPopup();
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
            var col = Modal("Recruit", 1220, 900, null);
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            string goldNote = portrait ? (you.CorpseCap > 0 ? $"{you.Corpses} corpses" : "")
                : $"you have {you.Gold} gold{(you.CorpseCap > 0 ? $", {you.Corpses} corpses" : "")}";
            Ui.Layout(Ui.Title(head.transform, $"Recruit   <color={Ui.MutedHex}><size=15>{goldNote}</size></color>", 24, Ui.Accent), flexW: 1);
            var filter = Ui.Btn(head.transform, portrait ? (recruitAllBuyableOnly ? "Buyable now" : "All units") : recruitAllBuyableOnly ? "Showing: buyable now" : "Showing: all units",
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
                string bank = you.HasBuilding(t) ? $"pool {you.Pool(t)}" : $"pool {you.BankOnceBuilt(t)}\n<size=10>once built</size>";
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
                    string kws = fd.Keywords.Count == 0 ? "" : $"\n<color={Ui.MutedHex}><size=12>{CardView.KeywordList(fd.Keywords)}</size></color>";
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
                        if (you.HasExtra(Extras.Graveyard) && session.Game.Rules.GraveyardRaises && t <= 2) CorpseButton(buttons.transform, "Raise", TurnAction.CorpseBuy(u));
                    }
                }
                if (units.Count == 1 && !portrait) Ui.Layout(Ui.Node("Empty", row.transform), flexW: 1);
            }
            // The Workshop's machines (user, 24 Dec) and the Potion Tent's potions (user, 26 Dec): bought here once their
            // building is built (a machine once, a potion for each fight).
            var bought = Extras.For(you.Faction.Name, session.Game.Rules).Where(InRecruit)
                .Where(m => !recruitAllBuyableOnly || you.CanApply(TurnAction.BuildExtra(m.Name), out _)).ToList();
            foreach (var group in bought.GroupBy(m => m.Requires))
            {
                var items = group.ToList();
                bool built = you.HasExtra(group.Key);
                bool potions = items[0].Potion;
                string tag = group.Key == Extras.Workshop ? "Work-\nshop" : group.Key.Replace(" ", "\n");
                HorizontalLayoutGroup mrow = null;
                for (int i = 0; i < items.Count; i++)
                {
                    if (mrow == null || portrait || (i % 2 == 0))
                    {
                        var rowBg = Ui.Round(Ui.Box(list.transform, new Color(Ui.Panel2.r, Ui.Panel2.g, Ui.Panel2.b, 0.9f), group.Key), 10, Ui.Shape.Panel);
                        Ui.Layout(rowBg, prefH: tile + 16);
                        mrow = Ui.Row(rowBg.transform, 10, 8);
                        Ui.Stretch((RectTransform)mrow.transform);
                        Ui.Layout(Ui.Label(mrow.transform, $"<size=15><b>{tag}</b></size>\n<color={Ui.MutedHex}><size=11>{(built ? potions ? "potions" : "machines" : "not built")}</size></color>", 15, Ui.Ink, TextAnchor.MiddleCenter), prefW: 70 * Ui.TextScale, flexW: 0);
                    }
                    shown++;
                    BoughtExtraCell(mrow.transform, you, items[i], tile);
                }
                if (!portrait && items.Count % 2 == 1) Ui.Layout(Ui.Node("Empty", mrow.transform), flexW: 1);
            }
            if (shown == 0)
                Ui.Layout(Ui.Label(list.transform, recruitAllBuyableOnly
                    ? "Nothing you can buy right now: build a tier's building, wait for its pool, or save gold. Tap \"Showing: buyable now\" to see every unit."
                    : "No units.", 16, Ui.Muted, TextAnchor.MiddleCenter), prefH: 80);
            if (!string.IsNullOrEmpty(session.Message)) Ui.Layout(Ui.Label(col.transform, session.Message, 14, Ui.Accent), prefH: 22, flexH: 0);
        }

        // ------------------------------------------------------------ a building's window (user, 26 Dec)

        /// <summary>The tier whose window is open (0: none), and the window's scroll.</summary>
        int tierWindow;
        RectTransform tierWindowArea;
        float tierWindowScroll = 1;

        /// <summary>
        /// A tier's window, opened by tapping its building (user, 26 Dec: like Recruit for just this tier): the two
        /// buildings with their Build buttons, the bank, and both units as cards with their rules and Buy / Max / Upgrade.
        /// </summary>
        void TierWindow(PlayerState you, UnitLine line)
        {
            int t = line.Tier;
            void Close() { tierWindow = 0; Render(); }
            var col = Modal("Tier " + t, 1180, portrait ? 1300 : 620, Close);
            col.spacing = 10;
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            Ui.Layout(Ui.Label(head.transform, $"<b>Tier {t}: {line.Base.Name} and {line.Upgrade.Name}</b>" + (portrait ? "" : $"   <color={Ui.MutedHex}><size=15>you have {you.Gold} gold</size></color>"), 24, Ui.Accent), flexW: 1);
            var close = Ui.Btn(head.transform, "Close", Close, Ui.Accent, 16, sound: "close");
            close.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(close, prefW: 96, prefH: 44);

            // the two buildings: only these buttons build
            bool built = you.HasBuilding(t), up = you.HasUpgradeBuilding(t), blocked = you.UpgradeBuildingBlocked(t);
            var brow = Ui.Row(col.transform, 10);
            brow.childForceExpandWidth = false;
            brow.childForceExpandHeight = false;
            brow.childAlignment = TextAnchor.MiddleLeft;
            Ui.Layout(brow, prefH: Ui.Mobile ? 40 : 34, flexH: 0);
            if (built) Ui.Label(brow.transform, $"<color={Ui.AccentHex}>✓ T{t} building</color>", 15);
            else ActionButton(brow.transform, $"Build the T{t} building", TurnAction.Build(t));
            if (blocked) Ui.Label(brow.transform, $"<color={Ui.MutedHex}>T{t}.5 building: not with {you.Hero.Name}</color>", 15);
            else if (up) Ui.Label(brow.transform, $"<color={Ui.AccentHex}>✓ T{t}.5 building</color>", 15);
            else ActionButton(brow.transform, $"Build the T{t}.5 building", TurnAction.BuildUpgrade(t));
            Ui.Layout(Ui.Label(col.transform, BankText(you, t), 13, Ui.Muted), flexH: 0);

            var area = Ui.Node("Units", col.transform);
            Ui.Layout(area, flexH: 1, flexW: 1);
            tierWindowArea = area;
            var list = ScrollColumn(area, 10, ref tierWindowScroll);
            HorizontalLayoutGroup row = null;
            foreach (var u in new[] { line.Base, line.Upgrade })
            {
                if (row == null || portrait) { row = Ui.Row(list.transform, 10); row.childForceExpandHeight = true; row.childForceExpandWidth = true; }
                TierUnit(row.transform, you, line, u);
            }
            if (!string.IsNullOrEmpty(session.Message)) Ui.Layout(Ui.Label(col.transform, session.Message, 14, Ui.Accent), prefH: 22, flexH: 0);
        }

        /// <summary>A box that sizes itself to what's in it (a vertical layout on a rounded panel).</summary>
        static VerticalLayoutGroup Panel(Transform parent, Color color, int padding, float spacing, string name)
        {
            var box = Ui.Round(Ui.Box(parent, color, name), 10, Ui.Shape.Panel);
            var g = box.gameObject.AddComponent<VerticalLayoutGroup>();
            g.padding = new RectOffset(padding, padding, padding, padding);
            g.spacing = spacing;
            g.childAlignment = TextAnchor.UpperLeft;
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = true;
            g.childForceExpandHeight = false;
            return g;
        }

        /// <summary>A card on the left, and beside it a column that takes the rest of the width (its height sets the row's).</summary>
        static VerticalLayoutGroup CardBeside(Transform parent, UnitDef u, float w, float h, int? hp = null)
        {
            var top = Ui.Row(parent, 12);
            top.childForceExpandHeight = false;
            top.childAlignment = TextAnchor.UpperLeft;
            CardView.Build(top.transform, u, hp, w, h, Ui.Border);
            var info = Ui.Column(top.transform, 6, 0);
            info.childForceExpandWidth = true;
            Ui.Layout(info, flexW: 1);
            return info;
        }

        /// <summary>One unit in a tier's window: its card, price, rules (keywords in bold) and its buttons.</summary>
        void TierUnit(Transform parent, PlayerState you, UnitLine line, UnitDef u)
        {
            int t = line.Tier;
            bool unlocked = u.IsUpgrade ? you.HasUpgradeBuilding(t) : you.HasBuilding(t);
            var panel = Panel(parent, unlocked ? Ui.CardColor(u.Faction, 0.3f) : Ui.Panel2, 12, 8, u.Name);
            Ui.Layout(panel, flexW: 1);
            var fd = you.FightDef(u);
            var info = CardBeside(panel.transform, fd, 140, 196);
            int owned = you.Count(u);
            Ui.Label(info.transform, $"<b>{u.Name}</b>   <color={Ui.MutedHex}><size=14>T{u.TierLabel} · {you.UnitPrice(u)} gold{(owned > 0 ? $" · you own {owned}" : "")}</size></color>", 18);
            if (!unlocked) Ui.Label(info.transform, $"<color={Ui.MutedHex}>Needs the T{t}{(u.IsUpgrade ? ".5" : "")} building.</color>", 13);
            var rules = fd.Keywords.Count == 0 ? $"<color={Ui.MutedHex}>No keywords.</color>" : string.Join("\n", fd.Keywords.Select(CardView.ExplainBold));
            Ui.Label(info.transform, rules, 13, Ui.Ink);
            var buttons = Ui.Row(info.transform, 6);
            buttons.childForceExpandWidth = false;
            buttons.childForceExpandHeight = false;
            Ui.Layout(buttons, prefH: Ui.Mobile ? 40 : 34, flexH: 0);
            if (unlocked)
            {
                ActionButton(buttons.transform, "Buy", TurnAction.Buy(u));
                int canBuy = Math.Min(you.Pool(t), you.UnitPrice(u) > 0 ? you.Gold / you.UnitPrice(u) : 0);
                if (canBuy >= 2)
                {
                    var max = Ui.Btn(buttons.transform, $"Max ×{canBuy}", () => BuyMax(u), Ui.Raised, 14, sound: null);
                    Ui.Layout(max, prefW: 92, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                }
                if (u.IsUpgrade && you.Count(line.Base) > 0) ActionButton(buttons.transform, "Upgrade", TurnAction.Upgrade(line.Base));
                if (you.HasExtra(Extras.Graveyard) && session.Game.Rules.GraveyardRaises && t <= 2) CorpseButton(buttons.transform, "Raise", TurnAction.CorpseBuy(u));
            }
        }

        /// <summary>A non-unit building's window (faction buildings, extras, the Guild): what it does, and its Build button.</summary>
        Func<(string title, string text, TurnAction next, string label, string done, Texture art)> buildingInfo;

        /// <summary>The building whose machines or potions the window lists (null: none).</summary>
        string buildingInfoSells;

        void OpenBuilding(Func<(string title, string text, TurnAction next, string label, string done, Texture art)> info, string sells = null)
        {
            buildingInfo = info;
            buildingInfoSells = sells;
            Render();
        }

        void BuildingInfoPopup()
        {
            var (title, text, next, label, done, art) = buildingInfo();
            void Close() { buildingInfo = null; Render(); }
            var you = session.Player(session.Me);
            var sold = buildingInfoSells == null ? new List<ExtraDef>()
                : Extras.For(you.Faction.Name, session.Game.Rules).Where(x => x.Requires == buildingInfoSells && InRecruit(x)).ToList();
            var econ = buildingInfoSells == null ? null : Extras.Named(buildingInfoSells);
            if (econ != null && !((econ.FactionEconomy || econ.Name == Extras.Graveyard) && you.HasExtra(econ.Name))) econ = null;
            bool levels = econ != null && Extras.All.Any(x => x.Requires == econ.Name);   // the Mercenary Guild: its levels and its hires
            var col = Modal("Building", portrait ? 820 : sold.Count > 0 ? 760 : 680,
                portrait ? (sold.Count > 0 ? 1100 : econ != null ? (levels ? 1000 : 700) : 640) : sold.Count > 0 ? 760 : econ != null ? (levels ? 760 : 520) : 460, Close);
            col.spacing = 12;
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            Ui.Layout(Ui.Title(head.transform, title, 26, Ui.Accent), flexW: 1);
            var close = Ui.Btn(head.transform, "Close", Close, Ui.Raised, 16, sound: "close");
            Ui.Layout(close, prefW: 96, prefH: 44);
            var body2 = Ui.Row(col.transform, 14);
            body2.childForceExpandHeight = false;
            body2.childAlignment = TextAnchor.UpperLeft;
            Ui.Layout(body2, flexH: 1);
            if (art != null)
            {
                var frame = Ui.Round(Ui.Box(body2.transform, Ui.Border, "Picture"), 8, Ui.Shape.Flat, shadow: true);
                Ui.Layout(frame, prefW: 150, minW: 150, prefH: 150, minH: 150, flexW: 0);
                var raw = Ui.Node("Art", frame.transform).gameObject.AddComponent<RawImage>();
                raw.texture = art;
                raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform, 3, 3, 3, 3);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = art.width / (float)art.height;
            }
            Ui.Layout(Ui.Label(body2.transform, text, 17, Ui.Ink, TextAnchor.UpperLeft), flexW: 1);
            var brow = Ui.Row(col.transform, 8);
            brow.childForceExpandWidth = false;
            brow.childForceExpandHeight = false;
            Ui.Layout(brow, prefH: Ui.Mobile ? 40 : 34, flexH: 0);
            if (next != null) ActionButton(brow.transform, label, next);
            else Ui.Label(brow.transform, $"<color={Ui.AccentHex}>✓ {done}</color>", 16);
            if (econ != null)
            {
                body2.GetComponent<LayoutElement>().flexibleHeight = 0;   // the controls sit right under the description
                EconomyPanel(col.transform, you, econ);
                Ui.Spacer(col.transform, flexH: 1);
            }
            if (sold.Count > 0)
            {
                body2.GetComponent<LayoutElement>().flexibleHeight = 0;
                Ui.Label(col.transform, $"<b>{(sold[0].Potion ? "Potions" : "Machines")}</b>  <color={Ui.MutedHex}><size=13>{(sold[0].Potion ? "each lasts one fight; buy it again for the next" : "one of each")}</size></color>", 17, Ui.Ink);
                var area = Ui.Node("Sold", col.transform);
                Ui.Layout(area, flexH: 1, flexW: 1);
                float scroll = 1;
                var list = ScrollColumn(area, 8, ref scroll);
                foreach (var m in sold) BoughtExtraCell(list.transform, you, m, 64);
            }
            if (!string.IsNullOrEmpty(session.Message)) Ui.Layout(Ui.Label(col.transform, session.Message, 14, Ui.Accent), prefH: 22, flexH: 0);
        }

        /// <summary>Gold the next crystal is bought for (Crystal Cavern's window).</summary>
        int crystalAmount = 5;

        /// <summary>A faction economy building's own controls (26 Dec night): the loan, deposits, crystals; harvest and Mine notes.</summary>
        void EconomyPanel(Transform col, PlayerState you, ExtraDef e)
        {
            var rules = session.Game.Rules;
            var box = Ui.Column(col, 8, 0);
            box.childForceExpandHeight = false;
            Ui.Layout(box, flexH: 0);
            void Line(string s) => Ui.Label(box.transform, s, 16, Ui.Ink);
            HorizontalLayoutGroup Buttons()
            {
                var r = Ui.Row(box.transform, 6);
                r.childForceExpandWidth = false;
                r.childForceExpandHeight = false;
                Ui.Layout(r, prefH: Ui.Mobile ? 40 : 34, flexH: 0);
                return r;
            }
            int Lo(int paid) => (int)Math.Ceiling(paid * rules.CrystalMinMultiplier);
            int Hi(int paid) => Math.Max(Lo(paid), (int)Math.Floor(paid * rules.CrystalMaxMultiplier));
            switch (e.Name)
            {
                case Extras.MoneyLender:
                    if (you.LoanDue > 0) Line($"Owed: <b>{you.NextLoan.amount}</b> gold comes off at the start of round {you.NextLoan.due}" + (you.LoanDue > you.NextLoan.amount ? $" ({you.LoanDue} in all)." : ".") + (rules.LoanOneAtATime ? " A new loan waits until it is paid." : ""));
                    else if (you.CanLoan) Line($"A loan gives you <b>{you.LoanAmount}</b> gold now" + (rules.LoanByRound ? " (the round number)" : " (this round's income)") + $"; in round {session.Round + System.Math.Max(1, rules.LoanDelay)} you get <b>{you.LoanRepayment}</b> less.");
                    else Line($"<color={Ui.MutedHex}>No loan this round (there is no income to borrow).</color>");
                    if (you.CanLoan) ActionButton(Buttons().transform, $"Take a loan  +{you.LoanAmount}", TurnAction.Loan());
                    break;
                case Extras.Bank:
                    if (you.Deposits.Count > 0)
                        foreach (var d in you.Deposits) Line($"In the Bank: <b>{d.Amount}</b> gold. It comes back as <b>{d.Payout}</b> at the start of round {d.Due}.");
                    else
                    {
                        Line($"Deposit up to {rules.BankMaxDeposit} gold: {rules.BankDelay} rounds later it comes back {(rules.BankMultiplier == 2 ? "doubled" : "x" + rules.BankMultiplier)}.");
                        var row = Buttons();
                        for (int x = 1; x <= rules.BankMaxDeposit; x++) ActionButton(row.transform, "Deposit", TurnAction.Deposit(x));
                    }
                    break;
                case Extras.CrystalCavern when rules.CrystalsAtOnce <= 0:
                {
                    // user, 28 Dec: a skipped camp or merchant is frozen here, 1 gold cheaper per round frozen
                    string Ago(int r) { int n = session.Round - r; return n <= 0 ? "this round" : n == 1 ? "1 round ago" : $"{n} rounds ago"; }
                    if (you.FrozenCamp == null && you.FrozenMerchant == null)
                        Line($"Skip a mercenary camp or the merchant and its offer is frozen here: choose from it later, {rules.FrozenDiscount} gold cheaper for each round it has been frozen.");
                    if (you.FrozenCamp != null)
                    {
                        Line($"<b>Frozen mercenary camp</b> (round {you.FrozenCampRound}, {Ago(you.FrozenCampRound)}): hire one.");
                        foreach (var m in you.FrozenCamp)
                        {
                            var row = Buttons();
                            Ui.Layout(Ui.Label(row.transform, $"<b>{m.Name}</b>  <color={Ui.MutedHex}>T{m.TierLabel} · {m.Attack}/{m.Health}{(m.Keywords.Count > 0 ? " · " + string.Join(", ", m.Keywords) : "")}</color>", 14, Ui.Ink), flexW: 1);
                            ActionButton(row.transform, "Hire", TurnAction.Hire(m));
                        }
                    }
                    if (you.FrozenMerchant != null)
                    {
                        Line($"<b>Frozen merchant</b> (round {you.FrozenMerchantRound}, {Ago(you.FrozenMerchantRound)}): buy one.");
                        foreach (var o in you.FrozenMerchant)
                        {
                            var row = Buttons();
                            ItemIcon(row.transform, o.Item, Ui.Mobile ? 36 : 30);
                            Ui.Layout(Ui.Label(row.transform, $"<b>{o.Item.Name}</b>  <color={Ui.MutedHex}>{o.Item.Description}</color>", 13, Ui.Ink), flexW: 1);
                            if (you.Items.Contains(o.Item)) Ui.Label(row.transform, "Owned", 14, Ui.Muted);
                            else ActionButton(row.transform, "Buy", TurnAction.BuyItem(o.Item));
                        }
                    }
                    break;
                }
                case Extras.CrystalCavern:
                    if (you.Crystals.Count > 0)
                        foreach (var c in you.Crystals)
                            Line(c.Due > 0 ? $"Your crystal (bought for {c.Paid}) sells in round <b>{c.Due}</b> for <b>{c.Payout}</b> gold."
                                : $"Your crystal (bought for {c.Paid}) sells within {rules.CrystalMinDelay}-{rules.CrystalMaxDelay} rounds for {Lo(c.Paid)}-{Hi(c.Paid)} gold. When, and for how much, is drawn at the start of next round.");
                    else
                    {
                        crystalAmount = Math.Max(1, Math.Min(crystalAmount, Math.Max(1, you.Gold)));
                        Line($"Buy a crystal for any gold: within {rules.CrystalMinDelay}-{rules.CrystalMaxDelay} rounds it sells for {rules.CrystalMinMultiplier:0.#}-{rules.CrystalMaxMultiplier:0.#}x what you paid. A crystal for <b>{crystalAmount}</b> sells for {Lo(crystalAmount)}-{Hi(crystalAmount)}.");
                        var row = Buttons();
                        foreach (var (t, f) in new (string, Func<int>)[] { ("-", () => crystalAmount - 1), ("+", () => crystalAmount + 1), ("All", () => you.Gold) })
                        {
                            var b = Ui.Btn(row.transform, t, () => { crystalAmount = Math.Max(1, Math.Min(Math.Max(1, you.Gold), f())); Render(); }, Ui.Raised, 16);
                            Ui.Layout(b, prefW: t == "All" ? 64 : 44, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                        }
                        ActionButton(row.transform, "Buy a crystal", TurnAction.Invest(crystalAmount));
                    }
                    break;
                case Extras.BoneMasonry:   // user, 28 Dec
                {
                    Line($"Corpses: <b>{you.Corpses}</b> / {you.CorpseCap} (1 for each enemy unit that dies in your fights).");
                    Line(you.CorpsesForBuildings ? $"Corpses pay for your buildings: {rules.MasonryCorpsesPerGold} corpses = 1 gold (the prices you see include it)."
                        : "Corpses are kept (for the Graveyard's upgrades): buildings cost gold only.");
                    var row = Buttons();
                    var b = Ui.Btn(row.transform, you.CorpsesForBuildings ? "Keep corpses instead" : "Pay for buildings with corpses",
                        () => { if (session.Apply(TurnAction.CorpsePay(!you.CorpsesForBuildings))) Render(); }, Ui.Raised, 15);
                    Ui.Layout(b, prefW: 280, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                    break;
                }
                case Extras.MercenaryGuild:   // user, 28 Dec
                {
                    int n = you.GuildOffers;
                    bool atCost = rules.Map?.GuildAtCost ?? false;   // Orcs 1: every place at the mercenary's own price
                    Line($"{(n == 2 ? "Two" : n == 3 ? "Three" : n == 4 ? "Four" : "One")} mercenar{(n == 1 ? "y" : "ies")} for hire: each round the oldest leaves, the rest move down and new ones fill the empty places."
                        + (atCost ? " On this map every place is at the mercenary's own price." : rules.GuildMarkup > 0 ? $" The newer cost{(n == 2 ? "s" : "")} {rules.GuildMarkup} gold more." : "")
                        + (rules.GuildHiresPerRound > 0 ? $" Hire {(rules.GuildHiresPerRound == 1 ? "one" : rules.GuildHiresPerRound.ToString())} a round." : " Hire as many as you like."));
                    for (int i = 0; i < n; i++)
                    {
                        var m = you.GuildSlots[i];
                        var row = Buttons();
                        int extra = atCost ? 0 : rules.GuildMarkup * i - rules.GuildDiscount * (n - 1 - i);
                        string price = $"{you.GuildPrice(i)} gold" + (extra > 0 ? $" (+{extra})" : extra < 0 ? $" ({-extra} off)" : "");
                        string tag = price + (i == 0 && n > 1 ? ", leaves after this round" : "");
                        if (m == null) { Ui.Layout(Ui.Label(row.transform, $"<color={Ui.MutedHex}>Empty: a new mercenary arrives next round</color>", 14, Ui.Ink), flexW: 1); continue; }
                        Ui.Layout(Ui.Label(row.transform, $"<b>{m.Name}</b>  <color={Ui.MutedHex}>T{m.TierLabel} · {m.Attack}/{m.Health}{(m.Keywords.Count > 0 ? " · " + string.Join(", ", m.Keywords) : "")} · {tag}</color>", 14, Ui.Ink), flexW: 1);
                        ActionButton(row.transform, "Hire", TurnAction.GuildHire(i, m));
                    }
                    break;
                }
                case Extras.Graveyard:   // user, 28 Dec: permanent upgrades for corpses
                    Line($"Corpses: <b>{you.Corpses}</b> / {you.CorpseCap}. Each upgrade is bought once and lasts the whole game.");
                    foreach (var g in GraveyardUpgrades.All)
                    {
                        var row = Buttons();
                        bool own = you.Items.Contains(g);
                        string room = !own && g.Corpses > you.CorpseCap ? $" (needs room for {g.Corpses}: build Bone Masonry too)" : "";
                        Ui.Layout(Ui.Label(row.transform, $"<b>{g.Name}</b>  <color={Ui.MutedHex}>{g.Description}{room}</color>", 14, Ui.Ink), flexW: 1);
                        if (own) Ui.Label(row.transform, $"<color={Ui.AccentHex}>✓ Yours</color>", 14);
                        else ActionButton(row.transform, "Buy", TurnAction.GraveUpgrade(g));
                    }
                    break;
                case Extras.OrganHarvester:
                    Line($"Enemy deaths toward the next gold: <b>{you.HarvestDeaths}</b> / {rules.HarvestPer}.");
                    break;
                case Extras.Mine:
                    Line($"Your buildings cost {rules.MineDiscount} less (the prices you see include it).");
                    break;
            }
        }

        /// <summary>The Build tile's line for a built economy building.</summary>
        string EconomyDone(PlayerState you, ExtraDef e)
        {
            switch (e.Name)
            {
                case Extras.MoneyLender: return you.LoanDue > 0 ? $"Loan: {you.NextLoan.amount} in round {you.NextLoan.due}" : you.CanLoan ? "Loan ready" : "Built";
                case Extras.Bank: return you.Deposits.Count > 0 ? $"{you.Deposits[0].Payout} back in round {you.Deposits[0].Due}" : "Deposit ready";
                case Extras.CrystalCavern when session.Game.Rules.CrystalsAtOnce <= 0:
                    return you.FrozenCamp != null && you.FrozenMerchant != null ? "Camp + merchant frozen" : you.FrozenCamp != null ? "Camp frozen"
                        : you.FrozenMerchant != null ? "Merchant frozen" : "Nothing frozen";
                case Extras.CrystalCavern: return you.Crystals.Count == 0 ? "Crystal ready" : you.Crystals[0].Due > 0 ? $"{you.Crystals[0].Payout} in round {you.Crystals[0].Due}" : "Crystal on its way";
                case Extras.OrganHarvester: return $"{you.HarvestDeaths} / {session.Game.Rules.HarvestPer} deaths";
                case Extras.BoneMasonry: return $"{you.Corpses} / {you.CorpseCap} corpses";
                case Extras.MercenaryGuild: return $"{you.GuildSlots.Count(m => m != null)} for hire";
                default: return "Built";
            }
        }

        /// <summary>The shop's side panel line on gold on its way (null if none).</summary>
        string EconomyStatus(PlayerState you)
        {
            var parts = new List<string>();
            if (you.LoanDue > 0) parts.Add($"Loan: {you.NextLoan.amount} off in round {you.NextLoan.due}");
            foreach (var d in you.Deposits) parts.Add($"Bank: {d.Payout} back in round {d.Due}");
            foreach (var c in you.Crystals) parts.Add(c.Due > 0 ? $"Crystal: {c.Payout} in round {c.Due}" : $"Crystal bought for {c.Paid}");
            if (you.FrozenCamp != null) parts.Add($"Cavern: camp frozen since round {you.FrozenCampRound}");
            if (you.FrozenMerchant != null) parts.Add($"Cavern: merchant frozen since round {you.FrozenMerchantRound}");
            if (you.HasExtra(Extras.OrganHarvester)) parts.Add($"Harvest: {you.HarvestDeaths} / {session.Game.Rules.HarvestPer} deaths");
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }

        /// <summary>Whether your hero (or faction) was drawn at random this game (the "vs" card says so).</summary>
        bool heroWasRandom;

        /// <summary>
        /// The start of a game (user, 26 Dec; "vs" style with the enemy hero, 29 Dec): your hero against theirs, each with
        /// portrait, faction and rule, sliding in from their side, and a VS that slams down between them.
        /// </summary>
        void HeroIntroPopup(PlayerState you, PlayerState them)
        {
            void Close() { heroIntro = false; Render(); }
            const string name = "Heroes";
            bool fresh = modalLastRender != name;   // animate only when it opens, not on every redraw
            if (them?.Hero == null)
            {
                var only = Modal(name, portrait ? 840 : 760, portrait ? 480 : 360, Close);
                Ui.Title(only.transform, $"You play <color={Ui.FactionHex(you.Faction.Name)}>{you.Faction.Name}</color> with {you.Hero.Name}", 26, Ui.Accent);
                HeroBanner(only.transform, you);
                Ui.Spacer(only.transform, flexH: 1);
                LetsGo(only, Close);
                return;
            }
            var col = Modal(name, portrait ? 840 : 1040, portrait ? 880 : 500, Close);
            col.spacing = portrait ? 8 : 12;
            var face = portrait ? (HorizontalOrVerticalLayoutGroup)Ui.Column(col.transform, 4) : Ui.Row(col.transform, 0);
            face.childForceExpandWidth = face.childForceExpandHeight = false;   // the cards take the room, the VS keeps its size
            face.childControlWidth = face.childControlHeight = true;
            Ui.Layout(face, flexH: 1, flexW: 1);
            string theirCaption = session.Online ? "OPPONENT" : "OPPONENT · " + session.OpponentController.Name.ToUpperInvariant();
            VsSide(face.transform, you, "YOU", false, fresh);
            var vsSlot = Ui.Node("VS", face.transform);
            Ui.Layout(vsSlot, prefW: portrait ? -1 : 150, prefH: portrait ? 96 : -1, flexW: portrait ? 1 : 0, flexH: portrait ? 0 : 1);
            var vsGlow = Ui.Box(vsSlot, new Color(Ui.Accent.r, Ui.Accent.g, Ui.Accent.b, 0.5f), "Glow");
            vsGlow.sprite = Ui.GlowSprite();
            vsGlow.raycastTarget = false;
            vsGlow.rectTransform.anchorMin = vsGlow.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            vsGlow.rectTransform.sizeDelta = new Vector2(230, 170);
            var vs = Ui.Title(vsSlot, "VS", portrait ? 60 : 72, Ui.Accent, TextAnchor.MiddleCenter);
            vs.font = Ui.LogoFont;
            vs.horizontalOverflow = HorizontalWrapMode.Overflow;
            vs.verticalOverflow = VerticalWrapMode.Overflow;
            Ui.Stretch(vs.rectTransform);
            var vsShadow = vs.gameObject.AddComponent<Shadow>();
            vsShadow.effectColor = new Color(0, 0, 0, 0.9f);
            vsShadow.effectDistance = new Vector2(3, -4);
            vs.gameObject.AddComponent<Outline>().effectColor = new Color(0.25f, 0.12f, 0.02f, 0.9f);
            if (fresh) vsSlot.gameObject.AddComponent<Slam>().Delay = 0.42f;   // after both sides have arrived
            VsSide(face.transform, them, theirCaption, true, fresh);
            if (heroWasRandom)
                Ui.Layout(Ui.Label(col.transform, $"<color={Ui.MutedHex}>Your hero was drawn at random. Both portraits stay in the armies: hover or hold one for its rule.</color>", 13, Ui.Ink, TextAnchor.MiddleCenter), prefH: 22);
            LetsGo(col, Close);
        }

        void LetsGo(VerticalLayoutGroup col, UnityEngine.Events.UnityAction close)
        {
            var ok = Ui.Btn(col.transform, "Let's go", close, Ui.Accent, 20, sound: "close");
            ok.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(ok, prefH: 52, flexH: 0);
        }

        /// <summary>One side of the "vs" card: the hero's portrait, who plays it, its name and faction, and its rule.
        /// Landscape: the portrait on top, all centred. Upright: the portrait beside the text, on the outer side.</summary>
        void VsSide(Transform parent, PlayerState p, string caption, bool theirs, bool fresh)
        {
            var slot = Ui.Node(caption, parent);
            Ui.Layout(slot, flexW: 1, flexH: 1);
            var tint = Ui.FactionColor(p.Faction.Name);
            var card = Ui.Round(Ui.Box(slot, Color.Lerp(Ui.Panel2, tint, 0.22f), "Card"), 14, Ui.Shape.Panel, shadow: true);
            Ui.Stretch(card.rectTransform, portrait ? 0 : 4, 0, portrait ? 0 : 4, 0);
            card.raycastTarget = true;
            card.gameObject.AddComponent<KeywordHover>().Text = $"<b>{p.Hero.Name}</b>: {p.Hero.Text}";
            if (fresh)   // yours from the left, theirs from the right a beat later
            {
                var slide = card.gameObject.AddComponent<SlideIn>();
                slide.From = portrait ? new Vector2(theirs ? 460 : -460, 0) : new Vector2(theirs ? 600 : -600, 0);
                slide.Delay = theirs ? 0.12f : 0;
            }
            var rt = card.rectTransform;
            var glow = Ui.Box(rt, new Color(tint.r, tint.g, tint.b, 0.28f), "Glow");
            glow.sprite = Ui.GlowSprite();
            glow.raycastTarget = false;
            var edge = Ui.Box(rt, new Color(tint.r, tint.g, tint.b, 0.9f), "Edge");   // a band of the faction's colour on the outer edge
            edge.raycastTarget = false;
            float pic = portrait ? 150 : 132;   // landscape: the rule needs the height under it
            var frame = Ui.Round(Ui.Box(rt, Color.Lerp(Ui.Panel, tint, 0.45f), "Portrait"), 10, Ui.Shape.Flat, shadow: true);
            var fr = frame.rectTransform;
            fr.sizeDelta = new Vector2(pic, pic);
            frame.gameObject.AddComponent<RectMask2D>();
            var art = HeroArt(p.Hero.Name);
            if (art != null)
            {
                var raw = Ui.Node("Art", frame.transform).gameObject.AddComponent<RawImage>();
                raw.texture = art;
                raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform, 3, 3, 3, 3);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = art.width / (float)art.height;
            }
            else Ui.Stretch(Ui.Title(frame.transform, p.Hero.Name.Substring(0, 1), Mathf.RoundToInt(pic * 0.45f), new Color(1, 1, 1, 0.85f), TextAnchor.MiddleCenter).rectTransform);
            var text = Ui.Column(rt, 2, 0, "Text");
            var anchor = portrait ? (theirs ? TextAnchor.UpperRight : TextAnchor.UpperLeft) : TextAnchor.UpperCenter;
            text.childAlignment = anchor;
            text.childForceExpandHeight = false;
            if (portrait)
            {
                // the portrait on the outer side, the text beside it
                Ui.Place(glow.rectTransform, theirs ? 0.35f : -0.15f, -0.2f, theirs ? 1.15f : 0.65f, 1.2f);
                Ui.Place(edge.rectTransform, theirs ? 1 : 0, 0, theirs ? 1 : 0, 1, theirs ? -5 : 0, 10, theirs ? 0 : -5, 10);
                fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(theirs ? 1 : 0, 0.5f);
                fr.anchoredPosition = new Vector2(theirs ? -16 : 16, 0);
                Ui.Place((RectTransform)text.transform, 0, 0, 1, 1, theirs ? 14 : pic + 30, 10, theirs ? pic + 30 : 14, 12);
            }
            else
            {
                Ui.Place(glow.rectTransform, -0.2f, 0.25f, 1.2f, 1.15f);
                Ui.Place(edge.rectTransform, 0, 1, 1, 1, 12, -5, 12, 0);
                fr.anchorMin = fr.anchorMax = fr.pivot = new Vector2(0.5f, 1);
                fr.anchoredPosition = new Vector2(0, -18);
                Ui.Place((RectTransform)text.transform, 0, 0, 1, 1, 16, 12, 16, pic + 30);
            }
            // the caption, name and faction keep their heights (squeezed, the faction sat on the name); the rule gets the rest
            Ui.Layout(Ui.Label(text.transform, caption, 12, Ui.Muted, anchor, FontStyle.Bold), prefH: 16, minH: 16);
            var heroName = Ui.Title(text.transform, p.Hero.Name, portrait ? 24 : 28, Ui.Ink, anchor);
            heroName.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(heroName, prefH: portrait ? 31 : 38, minH: portrait ? 31 : 38);   // the title font's deep descent
            Ui.Layout(Ui.Label(text.transform, p.Faction.Name, 16, tint, anchor, FontStyle.Bold), prefH: 22, minH: 22);
            var rule = Ui.Label(text.transform, p.Hero.Text, 14, Ui.Ink, anchor);
            rule.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Layout(rule, flexH: 1);
        }

        // ------------------------------------------------------------ the almanac (user, 26 Dec)

        bool almanac;
        string almanacTab = "Humans";
        GameObject almanacPanel;
        RectTransform almanacArea;
        float almanacScroll = 1;

        void AlmanacButton(Transform parent)
        {
            var b = Ui.Btn(parent, "Almanac", () => { almanac = true; almanacScroll = 1; Render(); }, Ui.Raised, 15, sound: "open");
            Ui.Layout(b, prefW: 104, prefH: 40, flexW: 0);
        }

        /// <summary>
        /// Every unit (each faction's, the mercenaries) as cards with their rules, each faction's heroes, and every keyword and status explained.
        /// Over any screen; it changes nothing in the game.
        /// </summary>
        void AlmanacWindow()
        {
            void Close() { almanac = false; Render(); }
            var shade = Ui.Box(body, new Color(0, 0, 0, 0.6f), "Almanac");
            shade.raycastTarget = true;
            Ui.Stretch(shade.rectTransform);
            almanacPanel = shade.gameObject;
            var panel = Ui.Round(Ui.Box(shade.transform, Ui.Panel, "Panel"), 16, Ui.Shape.Panel, shadow: true);
            panel.raycastTarget = true;
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(Mathf.Min(1240, body.rect.width - 24), Mathf.Min(portrait ? 1500 : 920, body.rect.height - 24));
            var col = Ui.Column(panel.transform, 10, 18);
            Ui.Stretch((RectTransform)col.transform);
            var head = Ui.Row(col.transform, 10);
            head.childForceExpandWidth = false;
            Ui.Layout(head, prefH: 44, flexH: 0);
            Ui.Layout(Ui.Title(head.transform, "Almanac", 28, Ui.Accent), flexW: 1);
            var close = Ui.Btn(head.transform, "Close", Close, Ui.Accent, 16, sound: "close");
            close.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(close, prefW: 96, prefH: 44);

            var tabs = Factions.Concat(new[] { "Mercenaries", "Items", "Keywords" }).ToArray();   // 28 Dec (user): items
            int perRow = portrait ? 4 : tabs.Length;
            for (int i = 0; i < tabs.Length; i += perRow)
            {
                var tr = Ui.Row(col.transform, 6);
                Ui.Layout(tr, prefH: 40 * Ui.TextScale, flexH: 0);
                tr.childForceExpandWidth = true;
                foreach (var tab in tabs.Skip(i).Take(perRow))
                {
                    string tb = tab;
                    bool on = tb == almanacTab;
                    string caption = Factions.Contains(tb) ? $"<color={(on ? "#1a1208" : Ui.FactionHex(tb))}>{tb}</color>" : tb;
                    var b = Ui.Btn(tr.transform, caption, () => { almanacTab = tb; almanacScroll = 1; Render(); }, on ? Ui.Accent : Ui.Raised, 15);
                    if (on && !Factions.Contains(tb)) b.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                    Ui.Layout(b, flexW: 1);
                }
            }

            var area = Ui.Node("Pages", col.transform);
            Ui.Layout(area, flexH: 1, flexW: 1);
            almanacArea = area;
            var list = ScrollColumn(area, 10, ref almanacScroll);
            if (almanacTab == "Keywords") AlmanacKeywords(list.transform);
            else if (almanacTab == "Items") AlmanacItems(list.transform);
            else if (almanacTab == "Mercenaries")
            {
                Ui.Label(list.transform, "Hired at the mercenary camps (rounds 2, 10 and 18): 1 of 2 offered, optional, and it stays in your army.", 14, Ui.Muted);
                foreach (var tier in Mercenaries.All.GroupBy(m => m.Tier).OrderBy(g => g.Key))
                {
                    int round = tier.Key == 1 ? 2 : tier.Key == 3 ? 10 : 18;
                    Ui.Label(list.transform, $"<b>T{tier.Key}.5 mercenaries</b>  <color={Ui.MutedHex}><size=14>camp in round {round}</size></color>", 20, Ui.Accent);
                    AlmanacUnits(list.transform, tier.Select(m => (m, $"T{m.TierLabel} · {m.Cost} gold")).ToList());
                }
            }
            else
            {
                var f = gameData.Faction(almanacTab);
                if (Blurb.TryGetValue(almanacTab, out var blurb)) Ui.Label(list.transform, blurb.Replace("\n", " "), 14, Ui.Muted);
                foreach (var line in f.Lines)
                {
                    Ui.Label(list.transform, $"<b>Tier {line.Tier}</b>  <color={Ui.MutedHex}><size=14>building {line.BuildingCost} gold · upgrade building {line.UpgradeBuildingCost} gold</size></color>", 20, Ui.Accent);
                    AlmanacUnits(list.transform, new List<(UnitDef, string)>
                    {
                        (line.Base, $"T{line.Base.TierLabel} · {line.Base.Cost} gold"),
                        (line.Upgrade, $"T{line.Upgrade.TierLabel} · {line.Upgrade.Cost} gold · or upgrade for {line.UpgradeCost}"),
                    });
                }
                if (f.Name == "Inferno" || f.Name == "Dungeon" || f.Name == "Fortress") AlmanacInferno(list.transform, f);   // user, 30 Dec evening; 1 Jan: the new factions' buildings too
                AlmanacHeroes(list.transform, f.Name);   // user, 30 Dec evening
            }
        }

        /// <summary>
        /// Inferno's page (user, 30 Dec evening): after its lines, the units only its summoners bring (never bought), then its
        /// buildings (Order of Fire, Brimstone Vents, Soul Exchange) with their prices.
        /// </summary>
        void AlmanacInferno(Transform list, FactionDef f)
        {
            var units = f.Lines.SelectMany(l => new[] { l.Base, l.Upgrade }).ToList();
            var buyable = new HashSet<string>(units.Select(u => u.Name), StringComparer.OrdinalIgnoreCase);
            var pets = units.SelectMany(u => new[] { u.KennelUnit, u.GateUnit, u.SummonUnit }.Where(p => p != null).Select(p => (by: u.Name, pet: p)))
                .Where(x => !buyable.Contains(x.pet) && Fight.SummonDefs.ContainsKey(x.pet))
                .GroupBy(x => x.pet, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Fight.SummonDefs[g.Key], $"T{Fight.SummonDefs[g.Key].TierLabel} · summoned by the {string.Join(" and the ", g.Select(x => x.by).Distinct())}"))
                .ToList();
            if (pets.Count > 0)
            {
                Ui.Label(list, $"<b>Summoned units</b>  <color={Ui.MutedHex}><size=14>never bought: Kennel and Summons units bring them</size></color>", 20, Ui.Accent);
                Ui.Label(list, "A summoned unit appears at the back of your table and fights like any other unit until the fight ends. It leaves no corpse. "
                    + "Imps and Familiars can be summoned too (the Devil and the Arch Devil).", 14, Ui.Muted);
                AlmanacUnits(list, pets);
            }
            var rules = session?.Game?.Rules ?? new GameRules();
            Ui.Label(list, $"<b>{f.Name} buildings</b>", 20, Ui.Accent);
            int k = FactionBuildings.Count;
            Ui.Label(list, $"<b>{FactionBuildings.Name(f, k)}</b> ({FactionBuildings.Cost(rules, f, k)} gold): {FactionBuildings.Describe(f, k)}.", 14, Ui.Ink);
            foreach (var e in Extras.All.Where(e => e.Faction == f.Name))
                Ui.Label(list, $"<b>{e.Name}</b> ({Extras.Cost(rules, e)} gold{(e.Requires != null ? ", needs " + e.Requires : "")}): {e.Description}", 14, Ui.Ink);
        }

        /// <summary>A faction's heroes (user, 30 Dec evening): portrait, name and rules (with the starting gold change), as the hero menu shows them.</summary>
        void AlmanacHeroes(Transform list, string faction)
        {
            var heroes = Heroes.For(faction).ToList();
            if (heroes.Count == 0) return;
            Ui.Label(list, $"<b>Heroes</b>  <color={Ui.MutedHex}><size=14>you pick one when you start a game (or take a random one)</size></color>", 20, Ui.Accent);
            foreach (var h in heroes)
            {
                var row = Ui.Row(list, 10);
                row.childForceExpandWidth = false;
                row.childForceExpandHeight = false;
                row.childAlignment = TextAnchor.MiddleLeft;
                HeroIcon(row.transform, h.Name, Ui.FactionColor(faction), 64);
                Ui.Layout(Ui.Label(row.transform, $"<b>{h.Name}</b>\n{h.Text}", 14, Ui.Ink), flexW: 1);
            }
        }

        /// <summary>A small hero portrait for a list (its art, else its initial on the faction's colour).</summary>
        static void HeroIcon(Transform parent, string hero, Color tint, float size)
        {
            var frame = Ui.Round(Ui.Box(parent, Color.Lerp(Ui.Panel, tint, 0.45f), "Portrait"), 8, Ui.Shape.Flat);
            Ui.Layout(frame, prefW: size, minW: size, prefH: size, minH: size, flexW: 0, flexH: 0);
            frame.gameObject.AddComponent<RectMask2D>();
            var art = HeroArt(hero);
            if (art != null)
            {
                var raw = Ui.Node("Art", frame.transform).gameObject.AddComponent<RawImage>();
                raw.texture = art;
                raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform, 3, 3, 3, 3);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = art.width / (float)art.height;
            }
            else Ui.Stretch(Ui.Title(frame.transform, hero.Substring(0, 1), Mathf.RoundToInt(size * 0.45f), new Color(1, 1, 1, 0.85f), TextAnchor.MiddleCenter).rectTransform);
        }

        /// <summary>Units as cards with their name, price and rules: two to a row (one on a phone held upright).</summary>
        void AlmanacUnits(Transform list, List<(UnitDef unit, string note)> units)
        {
            int per = portrait ? 1 : 2;
            for (int i = 0; i < units.Count; i += per)
            {
                var row = Ui.Row(list, 10);
                row.childForceExpandHeight = true;
                row.childForceExpandWidth = true;
                foreach (var (u, note) in units.Skip(i).Take(per))
                {
                    var panel = Panel(row.transform, Ui.CardColor(u.Faction, 0.22f), 10, 6, u.Name);
                    Ui.Layout(panel, flexW: 1);
                    var info = CardBeside(panel.transform, u, 120, 168);
                    Ui.Label(info.transform, $"<b>{u.Name}</b>   <color={Ui.MutedHex}><size=13>{note}</size></color>", 17);
                    Ui.Label(info.transform, $"<color=#e08a80>{u.Attack} attack</color> · <color=#8fd18f>{u.Health} health</color>" + (u.Armor + u.HeavyArmor > 0 ? $" · {u.Armor + u.HeavyArmor} armor" : ""), 13);
                    Ui.Label(info.transform, u.Keywords.Count == 0 ? $"<color={Ui.MutedHex}>No keywords.</color>" : string.Join("\n", u.Keywords.Select(CardView.ExplainBold)), 13, Ui.Ink);
                }
                for (int k = units.Skip(i).Take(per).Count(); k < per; k++) Ui.Layout(Ui.Node("Empty", row.transform), flexW: 1);
            }
        }

        /// <summary>Every item by tier (user, 28 Dec), with when it is offered and what the merchant asks; then the Graveyard's upgrades.</summary>
        void AlmanacItems(Transform list)
        {
            var rules = session?.Game?.Rules ?? new GameRules();
            int interval = System.Math.Max(1, rules.ItemInterval);
            Ui.Label(list, $"Item rounds (every {interval} rounds) offer two of that round's tier: take one. The Travelling Merchant sells three you can use, of tiers up to the next item round's. Items last the whole game.", 14, Ui.Muted);
            foreach (var tier in Items.Pool.GroupBy(i => i.Tier).OrderBy(t => t.Key))
            {
                Ui.Label(list, $"<b>Tier {tier.Key} items</b>  <color={Ui.MutedHex}><size=14>item round {tier.Key * interval} · merchant {Merchant.BasePrice(rules, tier.Key)} gold</size></color>", 20, Ui.Accent);
                foreach (var it in tier.OrderBy(i => i.Name))
                {
                    var row = Ui.Row(list, 10);
                    row.childForceExpandWidth = false;
                    row.childForceExpandHeight = false;
                    row.childAlignment = TextAnchor.MiddleLeft;
                    ItemIcon(row.transform, it, 44);
                    string never = it.ExcludedFaction != null ? $"  <color={Ui.MutedHex}><size=12>(never offered to the {it.ExcludedFaction})</size></color>" : "";
                    Ui.Layout(Ui.Label(row.transform, $"<b>{it.Name}</b>{never}\n{it.Description}", 14, Ui.Ink), flexW: 1);
                }
            }
            Ui.Label(list, $"<b>Graveyard upgrades</b>  <color={Ui.MutedHex}><size=14>Undead: bought with corpses, one of each</size></color>", 20, Ui.Accent);
            foreach (var g in GraveyardUpgrades.All)
                Ui.Label(list, $"<b>{g.Name}</b> ({g.Corpses} corpses): {g.Description}", 14, Ui.Ink);
        }

        /// <summary>Every keyword's rules, then the statuses, names in bold.</summary>
        static void AlmanacKeywords(Transform list)
        {
            Ui.Title(list, "Keywords", 22, Ui.Accent);
            foreach (var text in CardView.KeywordText.Values.OrderBy(v => v))
                Ui.Label(list, CardView.BoldHead(text), 15, Ui.Ink);
            Ui.Title(list, "Statuses (Mages and the Guild)", 22, Ui.Accent);
            Ui.Label(list, "Buffs and debuffs a unit carries for its next hit or turn; they stack up to 9.", 14, Ui.Muted);
            foreach (var kind in CardView.StatusKinds)
                Ui.Label(list, CardView.BoldHead(CardView.StatusRule(kind, "X")), 15, Ui.Ink);
            Ui.Title(list, "Pairs and triples", 22, Ui.Accent);
            Ui.Label(list, "The Pairing buildings make copies of a tier's units fight stacked as a pair (Horde units as a triple): hits land on the top unit and spill into the ones below, and every unit in the stack attacks when it acts.", 15, Ui.Ink);
        }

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

        /// <summary>Size of the building buttons this render (all the same).</summary>
        float tileW = 220, tileH = 220;

        /// <summary>
        /// The Build screen's buttons, in order: one per tier, the faction buildings, then the extra buildings. A chain
        /// where each level needs the one before (the Mages Guild) is one button; buildings that each need the same one
        /// (the Workshop's machines, the Potion Tent's potions) get a button each.
        /// </summary>
        List<Action<Transform>> BuildingTiles(PlayerState you)
        {
            var list = new List<Action<Transform>>();
            foreach (var line in you.Faction.Lines) { var l = line; list.Add(p => TierTile(p, you, l)); }
            if (you.Rules.UseFactionBuildings)
                for (int k = 1; k <= FactionBuildings.Count; k++) { int kk = k; list.Add(p => FactionTile(p, you, kk)); }
            var all = Extras.For(you.Faction.Name, session.Game.Rules).ToList();
            foreach (var root in all.Where(e => e.Requires == null))
            {
                var chain = new List<ExtraDef> { root };
                for (var cur = root; ;)
                {
                    var next = all.Where(x => x.Requires == cur.Name).ToList();
                    if (next.Count != 1) break;
                    chain.Add(next[0]);
                    cur = next[0];
                }
                if (chain.Count > 1) { var c = chain; list.Add(p => ChainTile(p, you, c)); continue; }
                var r = root;
                list.Add(p => ExtraTile(p, you, r));
                foreach (var d in all.Where(x => x.Requires == root.Name && !InRecruit(x))) { var dd = d; list.Add(p => ExtraTile(p, you, dd)); }
            }
            var map = session.Game.Rules.Map;   // a campaign map's own purchases (the Wall)
            if (map != null)
                foreach (var act in map.Actions.Where(a => a.Seat == you.Index && a.Blocked(you) == null)) { var aa = act; list.Add(p => MapTile(p, you, aa)); }
            return list;
        }

        /// <summary>Undo (user, 30 Dec: for when you build something by accident): takes back your last action this turn
        /// (an Auto-buy is one step). Greyed out when there is nothing to take back. Ctrl+Z does the same.</summary>
        Button UndoButton(Transform parent, int size)
        {
            bool can = session.CanUndo;
            return Ui.Btn(parent, can ? "Undo" : $"<color={Ui.MutedHex}>Undo</color>", Undo, Ui.Raised, size, dim: !can, sound: null);
        }

        void Undo()
        {
            if (session.Undo()) Sfx.Play("card", 0.8f);
            else Sfx.Play("error");
        }

        /// <summary>The Workshop's machines (Ballista, First Aid Tent, Catapult): bought in the Recruit window (user, 24 Dec).</summary>
        static bool IsMachine(ExtraDef e) => e.Requires == Extras.Workshop;

        /// <summary>Bought from the unit list and their building's window, not the Build screen: machines and potions.</summary>
        static bool InRecruit(ExtraDef e) => IsMachine(e) || e.Potion;

        /// <summary>
        /// A machine or a potion as a row cell (Recruit, and its building's window): picture, what it does, and Buy (a
        /// machine once; a potion for each fight).
        /// </summary>
        void BoughtExtraCell(Transform parent, PlayerState you, ExtraDef m, float size)
        {
            int owned = m.Machine ? you.ExtraCount(m.Name) : 0;   // machines can be bought again, each 1 dearer (user, 30 Dec)
            bool have = m.Potion ? you.HasPotion(m.Name) : !m.Machine && you.HasExtra(m.Name);
            bool built = you.HasExtra(m.Requires);
            var cell = Ui.Round(Ui.Box(parent, have || owned > 0 ? Ui.CardColor(you.Faction.Name, 0.3f) : Ui.Panel, m.Name), 8, Ui.Shape.Flat);
            Ui.Layout(cell, flexW: 1, prefH: size + 16);
            var inner = Ui.Row(cell.transform, 8, 4);
            inner.childForceExpandHeight = false;
            inner.childAlignment = TextAnchor.MiddleLeft;
            Ui.Stretch((RectTransform)inner.transform);
            var frame = Ui.Round(Ui.Box(inner.transform, Ui.Border, "Picture"), 8, Ui.Shape.Flat, shadow: true);
            Ui.Layout(frame, prefW: size, minW: size, prefH: size, minH: size, flexW: 0);
            var art = BuildingArt(you.Faction.Name, m.Name);
            if (art != null)
            {
                var raw = Ui.Node("Art", frame.transform).gameObject.AddComponent<RawImage>();
                raw.texture = art; raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform, 3, 3, 3, 3);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = art.width / (float)art.height;
            }
            else Ui.Stretch(Ui.Title(frame.transform, Mono(m.Name), 26, new Color(1, 1, 1, 0.8f), TextAnchor.MiddleCenter).rectTransform);
            if (!built) LockOverlay((RectTransform)frame.transform);
            var info = Ui.Column(inner.transform, 3, 0);
            info.childForceExpandWidth = false;
            Ui.Layout(info, flexW: 1, minW: portrait ? 0 : 200);
            Ui.Label(info.transform, $"<b>{m.Name}</b>  <color={Ui.MutedHex}><size=12>{(m.Potion ? "potion · this fight only" : owned > 0 ? $"machine · you have {owned}" : "machine")}</size></color>\n<color={Ui.MutedHex}><size=12>{m.Description}</size></color>", 14);
            var buttons = Ui.Row(info.transform, 6);
            buttons.childForceExpandWidth = false;
            Ui.Layout(buttons, prefH: Ui.Mobile ? 38 : 32, flexH: 0);
            if (have) Ui.Label(buttons.transform, $"<color={Ui.AccentHex}>✓ {(m.Potion ? "Ready for this fight" : "Bought")}</color>", 14);
            else ActionButton(buttons.transform, owned > 0 ? "Buy another" : "Buy", TurnAction.BuildExtra(m.Name));
        }

        static readonly Dictionary<string, Texture2D> buildingArt = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Texture2D> heroArt = new Dictionary<string, Texture2D>();

        static readonly Dictionary<string, Texture2D> itemArt = new Dictionary<string, Texture2D>();

        /// <summary>An item's icon from Resources/ItemArt, or null (small pixel art: drawn crisp).</summary>
        static Texture2D ItemArt(string item)
        {
            if (!itemArt.TryGetValue(item, out var t))
            {
                itemArt[item] = t = Resources.Load<Texture2D>("ItemArt/" + item);
                if (t != null) t.filterMode = FilterMode.Point;
            }
            return t;
        }

        /// <summary>An item's icon in a small dark frame (nothing when the item has no icon).</summary>
        static void ItemIcon(Transform parent, ItemDef item, float size)
        {
            var tex = ItemArt(item.Name);
            if (tex == null) return;
            var frame = Ui.Round(Ui.Box(parent, new Color(0.06f, 0.07f, 0.09f, 0.9f), "Icon"), 6, Ui.Shape.Flat);
            Ui.Layout(frame, prefW: size, minW: size, prefH: size, minH: size, flexW: 0, flexH: 0);
            var img = Ui.Node("Art", frame.transform).gameObject.AddComponent<RawImage>();
            img.texture = tex;
            img.raycastTarget = false;
            Ui.Stretch(img.rectTransform, 4, 4, 4, 4);
            var fit = img.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = tex.width / (float)tex.height;
        }

        /// <summary>A hero's portrait from Resources/HeroArt, or null.</summary>
        static Texture2D HeroArt(string hero)
        {
            if (string.IsNullOrEmpty(hero)) return null;
            if (!heroArt.TryGetValue(hero, out var t)) heroArt[hero] = t = Resources.Load<Texture2D>("HeroArt/" + hero);
            return t;
        }

        /// <summary>A building's picture from Resources/BuildingArt ("Mages T4", "Mages T4 up", "Humans Workshop"...), or null.</summary>
        static Texture2D BuildingArt(string faction, string key)
        {
            string name = faction + " " + key;
            if (!buildingArt.TryGetValue(name, out var t)) buildingArt[name] = t = Resources.Load<Texture2D>("BuildingArt/" + name);
            return t;
        }

        static string Mono(string name)
        {
            var words = name.Split(' ').Where(w => w.Length > 0 && char.IsLetter(w[0])).ToArray();
            return words.Length > 1 ? string.Concat(words.Take(2).Select(w => w[0])) : name.Substring(0, Math.Min(2, name.Length));
        }

        /// <summary>
        /// One building button on the Build screen (user, 24 Dec): name, picture, what it does or unlocks, the tier's bank
        /// (unit buildings), and the price of its next step. A tap builds that step; press and hold (or hover) to read.
        /// </summary>
        Button BuildingTile(Transform parent, string title, string status, Texture art, bool unitArt, string mono, bool built,
            TurnAction next, string nextLabel, string doneLabel, string hover, Action<Transform> bank = null, Action open = null)
        {
            Color tint = Ui.FactionColor(session.Player(session.Me).Faction.Name);
            var b = Ui.Btn(parent, "", null, built ? Color.Lerp(Ui.Panel2, tint, 0.28f) : Color.Lerp(Ui.Panel, Ui.Panel2, 0.6f), 15, sound: null);
            var timer = b.gameObject.AddComponent<PressTimer>();
            b.onClick.AddListener(() =>
            {
                if (timer.Held > PressTimer.ReadOnly) return;   // a long press only reads the tooltip
                if (open == null) return;
                Sfx.Play("open");
                open();   // the building's window: its units, what it does, and its Build button
            });
            Ui.Layout(b, prefW: tileW, minW: tileW, flexW: 0);
            var empty = b.GetComponentInChildren<UnityEngine.UI.Text>();
            if (empty != null) empty.gameObject.SetActive(false);
            if (!string.IsNullOrEmpty(hover)) b.gameObject.AddComponent<KeywordHover>().Text = hover;
            var col = Ui.Column(b.transform, 3, 8);
            col.childAlignment = TextAnchor.UpperCenter;
            Ui.Stretch((RectTransform)col.transform);
            int plain = System.Text.RegularExpressions.Regex.Replace(title, "<[^>]+>", "").Length;
            var head = Ui.Label(col.transform, title, plain > 18 ? 12 : plain > 14 ? 13 : 15, built ? Ui.Ink : Ui.Muted, TextAnchor.MiddleCenter);
            head.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Layout(head, prefH: 20 * Ui.TextScale, flexH: 0);
            // The picture, dimmed until built.
            var frame = Ui.Round(Ui.Box(col.transform, built ? Ui.Border : Ui.Panel, "Picture"), 8, Ui.Shape.Flat);
            Ui.Layout(frame, flexH: 1, minH: 40);
            var inner = Ui.Round(Ui.Box(frame.transform, Color.Lerp(Ui.Page, tint, 0.22f), "Back"), 6, Ui.Shape.Panel);
            Ui.Stretch(inner.rectTransform, 3, 3, 3, 3);
            inner.gameObject.AddComponent<RectMask2D>();
            if (art != null && !unitArt)
            {
                // Behind the picture, the same picture filling the frame, dimmed: no empty bars beside it.
                var back = Ui.Node("Fill", inner.transform).gameObject.AddComponent<RawImage>();
                back.texture = art;
                back.raycastTarget = false;
                back.color = built ? new Color(0.42f, 0.42f, 0.46f, 1) : new Color(0.22f, 0.22f, 0.25f, 1);
                Ui.Stretch(back.rectTransform);
                var envelope = back.gameObject.AddComponent<AspectRatioFitter>();
                envelope.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                envelope.aspectRatio = art.width / (float)art.height;
            }
            if (art != null)
            {
                var raw = Ui.Node("Art", inner.transform).gameObject.AddComponent<RawImage>();
                raw.texture = art;
                raw.raycastTarget = false;
                raw.color = built ? Color.white : new Color(0.5f, 0.5f, 0.55f, 1);
                Ui.Stretch(raw.rectTransform);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;   // cut-out unit art and building pictures both fit whole
                fit.aspectRatio = art.width / (float)art.height;
            }
            else Ui.Stretch(Ui.Title(inner.transform, mono, 34, new Color(1, 1, 1, built ? 0.85f : 0.4f), TextAnchor.MiddleCenter).rectTransform);
            var st = Ui.Label(col.transform, status, 12, Ui.Muted, TextAnchor.UpperCenter);
            st.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Layout(st, prefH: 30 * Ui.TextScale, flexH: 0);
            bank?.Invoke(col.transform);
            if (next != null) PriceChip(col.transform, nextLabel, next, button: true);
            else Ui.Layout(Ui.Label(col.transform, $"<color={Ui.AccentHex}>✓ {doneLabel}</color>", 14, Ui.Ink, TextAnchor.MiddleCenter), prefH: Ui.Mobile ? 36 : 30, flexH: 0);
            return b;
        }

        /// <summary>A building button's next step and its price: a padlock if a rule blocks it, a red price if only gold is short.</summary>
        void PriceChip(Transform parent, string label, TurnAction action, bool button = false)
        {
            var you = session.Player(session.Me);
            bool ok = session.CanApply(action);
            bool allowed = you.AllowedIgnoringGold(action, out _);
            int cost = you.CostOf(action);
            var box = Ui.Round(Ui.Box(parent, !allowed ? Ui.Panel : ok ? Color.Lerp(Ui.Raised, Ui.Accent, 0.5f) : Ui.Raised, "Price"), 8, button ? Ui.Shape.Button : Ui.Shape.Flat);
            Ui.Layout(box, prefH: Ui.Mobile ? 36 : 30, flexH: 0);
            if (button)
            {
                // the one place on a building's button that builds (user, 26 Dec): the rest of it opens its window
                box.raycastTarget = true;
                var press = box.gameObject.AddComponent<PressTimer>();
                var bb = box.gameObject.AddComponent<Button>();
                bb.targetGraphic = box;
                bb.navigation = new Navigation { mode = Navigation.Mode.None };
                bb.onClick.AddListener(() =>
                {
                    if (press.Held > PressTimer.ReadOnly) return;
                    if (session.Apply(action)) Sfx.Play(SoundFor(action)); else Sfx.Play("error");
                });
            }
            var row = Ui.Row(box.transform, 4, 0);
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childForceExpandHeight = false;
            Ui.Stretch((RectTransform)row.transform, 6, 2, 6, 2);
            float icon = 15 * Ui.TextScale;
            Color ink = allowed ? Ui.Ink : Ui.Muted;
            if (!allowed) Ui.Layout(Ui.LockIcon(row.transform, icon, Ui.Muted), prefW: icon * 0.8f, prefH: icon);
            var name = Ui.Label(row.transform, label, 14, ink, TextAnchor.MiddleLeft);
            name.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(name, prefW: name.preferredWidth);
            Ui.Layout(Ui.Icon(row.transform, Ui.IconKind.Coin, icon), prefW: icon, prefH: icon);
            var price = Ui.Label(row.transform, $"<b>{cost}</b>", 14, allowed && !ok ? Ui.Bad : ink, TextAnchor.MiddleLeft);
            price.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(price, prefW: price.preferredWidth);
        }

        /// <summary>A tier's one button: build its building, then tap again for the upgrade building.</summary>
        void TierTile(Transform parent, PlayerState you, UnitLine line)
        {
            int t = line.Tier;
            bool built = you.HasBuilding(t), up = you.HasUpgradeBuilding(t);
            bool blocked = built && !up && you.UpgradeBuildingBlocked(t);
            var next = !built ? TurnAction.Build(t) : !up && !blocked ? TurnAction.BuildUpgrade(t) : null;
            string f = you.Faction.Name;
            var shown = up ? line.Upgrade : line.Base;
            Texture art = BuildingArt(f, up ? $"T{t} up" : $"T{t}") ?? BuildingArt(f, $"T{t}");
            bool unitArt = false;
            if (art == null) { art = CardView.ArtFor(shown.Name); unitArt = art != null; }
            int ownB = you.Count(line.Base), ownU = you.Count(line.Upgrade);
            var owned = new List<string>();
            if (ownB > 0) owned.Add($"{ownB} {line.Base.Name}");
            if (ownU > 0) owned.Add($"{ownU} {line.Upgrade.Name}");
            string own = owned.Count == 0 ? "" : "\n<color=#cfc8bd>Own " + string.Join(", ", owned) + "</color>";
            string status = !built ? $"Unlocks {line.Base.Name}"
                : up ? (owned.Count == 0 ? $"{line.Base.Name} and {line.Upgrade.Name}" : own.Substring(1))
                : blocked ? $"{line.Upgrade.Name}: not with {you.Hero.Name}{own}"
                : $"Upgrade: {line.Upgrade.Name}{own}";
            var hover = new StringBuilder($"<b>Tier {t}</b>: tap to build, then again for the upgrade building.");
            foreach (var u in new[] { line.Base, line.Upgrade })
            {
                var fd = you.FightDef(u);
                hover.Append($"\n<b>{u.Name}</b> T{u.TierLabel} · {fd.Attack}/{fd.Health} · {you.UnitPrice(u)} gold");
                foreach (var k in fd.Keywords) hover.Append("\n   " + CardView.Explain(k));
            }
            hover.Append("\n" + BankText(you, t));
            var tile = BuildingTile(parent, $"<b>T{t}</b> · {shown.Name}", status, art, unitArt, Mono(shown.Name), built, next,
                !built ? "Build" : "Upgrade", "Fully built", null, c => BankRow(c, you, t), () => { tierWindow = t; tierWindowScroll = 1; Render(); });
            // hover or hold: the two units as two cards side by side (user, 25 Dec)
            var pair = tile.gameObject.AddComponent<UnitPairHover>();
            pair.Base = you.FightDef(line.Base);
            pair.Upgrade = you.FightDef(line.Upgrade);
            pair.BaseNote = $"T{t} · {you.UnitPrice(line.Base)} gold" + (built ? "" : $" · its building: {you.CostOf(TurnAction.Build(t))} gold");
            pair.UpgradeNote = $"T{t}.5 · {you.UnitPrice(line.Upgrade)} gold" + (up ? "" : blocked ? $" · not with {you.Hero.Name}" : $" · upgrade building: {you.CostOf(TurnAction.BuildUpgrade(t))} gold");
            pair.Footer = BankText(you, t);
        }

        void FactionTile(Transform parent, PlayerState you, int k)
        {
            bool built = you.HasFactionBuilding(k);
            string name = FactionBuildings.Name(you.Faction, k), what = FactionBuildings.Describe(you.Faction, k);
            var art = BuildingArt(you.Faction.Name, k == 1 ? "Pairing I" : k == 2 ? "Pairing II" : "Unique");
            BuildingTile(parent, $"<b>{name}</b>", what, art, false, Mono(name), built, built ? null : TurnAction.BuildFaction(k), "Build", "Built",
                $"<b>{name}</b> (faction building): {what}", open: () => OpenBuilding(() =>
                {
                    bool b = you.HasFactionBuilding(k);
                    return (name, $"Faction building: {what}", b ? null : TurnAction.BuildFaction(k), "Build", "Built", art);
                }));
        }

        void ExtraTile(Transform parent, PlayerState you, ExtraDef e)
        {
            bool have = e.Potion ? you.HasPotion(e.Name) : you.HasExtra(e.Name);
            string status = e.Requires != null && !you.HasExtra(e.Requires) ? $"Needs the {e.Requires}. {e.Description}" : e.Description;
            string done = e.Potion ? "Ready for this fight"
                : e.Name == Extras.TreeOfLife ? $"Level {you.TreeLevel}"
                : e.Name == Extras.Graveyard ? $"{you.Corpses} / {you.CorpseCap} corpses"
                : e.FactionEconomy ? EconomyDone(you, e)
                : "Built";
            BuildingTile(parent, $"<b>{e.Name}</b>", status, BuildingArt(you.Faction.Name, e.Name), false, Mono(e.Name), have,
                have ? null : TurnAction.BuildExtra(e.Name), e.Potion ? "Buy" : "Build", done, $"<b>{e.Name}</b>: {e.Description}", open: () => OpenBuilding(() =>
                {
                    bool h = e.Potion ? you.HasPotion(e.Name) : you.HasExtra(e.Name);
                    string text = (e.Requires != null && !you.HasExtra(e.Requires) ? $"Needs the {e.Requires}. " : "") + e.Description;
                    return (e.Name, text, h ? null : TurnAction.BuildExtra(e.Name), e.Potion ? "Buy" : "Build", done, BuildingArt(you.Faction.Name, e.Name));
                }, e.Name));
        }

        /// <summary>A building with levels, each needing the one before (the Mages Guild): one button for the next level.</summary>
        void ChainTile(Transform parent, PlayerState you, List<ExtraDef> chain)
        {
            int level = chain.Count(x => you.HasExtra(x.Name));
            var nextDef = level < chain.Count ? chain[level] : null;
            string title = $"<b>{chain[0].Name}</b>" + (level > 0 ? $"  <color={Ui.AccentHex}>{level}/{chain.Count}</color>" : "");
            string status = nextDef == null ? chain.Last().Description : level == 0 ? nextDef.Description : "Next: " + nextDef.Description;
            var hover = new StringBuilder($"<b>{chain[0].Name}</b>: {chain.Count} levels, each needs the one before.");
            for (int i = 0; i < chain.Count; i++) hover.Append($"\n{(i < level ? "✓" : "·")} {chain[i].Description} ({you.ExtraCost(chain[i].Name)} gold)");
            BuildingTile(parent, title, status, BuildingArt(you.Faction.Name, chain[Math.Max(0, level - 1)].Name), false, Mono(chain[0].Name), level > 0,
                nextDef == null ? null : TurnAction.BuildExtra(nextDef.Name), level == 0 ? "Build" : $"Level {level + 1}", "All levels", hover.ToString(), open: () => OpenBuilding(() =>
                {
                    int lv = chain.Count(x => you.HasExtra(x.Name));
                    var nd = lv < chain.Count ? chain[lv] : null;
                    var text = new StringBuilder($"{chain.Count} levels, each needs the one before.");
                    for (int i = 0; i < chain.Count; i++) text.Append($"\n{(i < lv ? "✓" : "·")} {chain[i].Description} ({you.ExtraCost(chain[i].Name)} gold)");
                    return (chain[0].Name + (lv > 0 ? $"  {lv}/{chain.Count}" : ""), text.ToString(), nd == null ? null : TurnAction.BuildExtra(nd.Name),
                        lv == 0 ? "Build" : $"Build level {lv + 1}", "All levels", BuildingArt(you.Faction.Name, chain[Math.Max(0, lv - 1)].Name));
                }, chain[0].FactionEconomy ? chain[0].Name : null));   // 2 Jan fix: the Mercenary Guild (three levels since 1 Jan) lists its hires again
        }

        /// <summary>Bank +N chips already bumped (once per round and tier).</summary>
        readonly HashSet<(int round, int tier)> bankBumped = new HashSet<(int, int)>();

        /// <summary>
        /// A tier's bank on its building button (user, 24 Dec): the units in it (unbuilt: what you'll have once built, from
        /// 1), a green +N for what was added this round (its own growth, an item, a hero, the Recruiting Hall...), and its
        /// growth bar: green when a hero makes it grow before its building is built, blue and naming the item when an item
        /// speeds it up.
        /// </summary>
        void BankRow(Transform parent, PlayerState you, int t)
        {
            bool built = you.HasBuilding(t), early = you.GrowsBeforeBuilt(t);
            int bank = you.BankOnceBuilt(t);
            int gained = you.BankGains.Where(g => g.Tier == t).Sum(g => g.Amount);
            var row = Ui.Row(parent, 5);
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childForceExpandHeight = false;
            Ui.Layout(row, prefH: 20 * Ui.TextScale, flexH: 0);
            var lbl = Ui.Label(row.transform, built ? $"Pool <b>{bank}</b>" : $"<color={Ui.MutedHex}>Pool</color> <b>{bank}</b> <color={Ui.MutedHex}><size=11>once built</size></color>", 14, Ui.Ink, TextAnchor.MiddleCenter);
            lbl.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(lbl, prefW: lbl.preferredWidth, prefH: 18 * Ui.TextScale);
            if (gained > 0)
            {
                var chip = Ui.Round(Ui.Box(row.transform, Ui.Good, "Gained"), 6, Ui.Shape.Flat);
                Ui.Stretch(Ui.Label(chip.transform, $"<b>+{gained}</b>", 12, Ui.Page, TextAnchor.MiddleCenter).rectTransform);
                Ui.Layout(chip, prefW: 30 * Ui.TextScale, prefH: 18 * Ui.TextScale);
                if (bankBumped.Add((session.Round, t))) chip.gameObject.AddComponent<Bump>().Peak = 1.4f;
            }
            if (!built && !early) return;   // an unbuilt bank: "Pool 1 once built" says it all
            var grow = Ui.Row(parent, 4);
            grow.childAlignment = TextAnchor.MiddleCenter;
            grow.childForceExpandHeight = false;
            Ui.Layout(grow, prefH: 14 * Ui.TextScale, flexH: 0);
            int cycle = you.Cycle(t), into = Math.Max(0, session.Round - you.GrowthStart(t)) % cycle, left = cycle - into;
            var faster = you.CycleItems(t).Select(i => i.Name).ToList();
            Color fill = early ? Ui.Good : faster.Count > 0 ? Ui.Hex("#7cc4ff") : Ui.Accent;
            var bar = Ui.Box(grow.transform, Ui.Page, "Pool bar");
            Ui.Layout(bar, prefW: 56, prefH: 8);
            for (int i = 0; i < cycle; i++)
            {
                var seg = Ui.Box(bar.transform, i < into ? fill : Ui.Raised, "Segment");
                Ui.Place(seg.rectTransform, i / (float)cycle, 0, (i + 1) / (float)cycle, 1, i == 0 ? 0 : 1, 0, i == cycle - 1 ? 0 : 1, 0);
            }
            string by = early ? you.Hero?.Name : faster.Count > 0 ? string.Join(", ", faster) : null;
            var info = Ui.Label(grow.transform, $"<color={Ui.MutedHex}>+1 in {left}</color>{(by == null ? "" : $" <color=#{ColorUtility.ToHtmlStringRGB(fill)}>{by}</color>")}", 11, Ui.Ink, TextAnchor.MiddleLeft);
            info.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(info, prefW: info.preferredWidth);
        }

        /// <summary>The bank explained, for a tier button's tooltip: what it holds, how it grows, and what added to it this round.</summary>
        static string BankText(PlayerState you, int t)
        {
            int cycle = you.Cycle(t);
            string every = $"+1 every {cycle} round{(cycle == 1 ? "" : "s")}";
            var sb = new StringBuilder();
            if (you.HasBuilding(t)) sb.Append($"<b>Pool {you.Pool(t)}</b>: tier {t} units left to buy, {every}");
            else if (you.GrowsBeforeBuilt(t)) sb.Append($"<b>Pool {you.BankOnceBuilt(t)} once built</b>: {you.Hero.Name} makes it grow before the building, {every}");
            else sb.Append($"<b>Pool {you.BankOnceBuilt(t)} once built</b>: it starts growing ({every}) when you build it");
            var faster = you.CycleItems(t).Select(i => i.Name).ToList();
            if (faster.Count > 0) sb.Append($" (faster with {string.Join(", ", faster)})");
            sb.Append('.');
            var gains = you.BankGains.Where(g => g.Tier == t).ToList();
            if (gains.Count > 0) sb.Append("\nThis round: " + string.Join(", ", gains.Select(g => $"+{g.Amount} {g.Why}")) + ".");
            return sb.ToString();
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
                case TurnActionKind.CorpseBuy: case TurnActionKind.CorpseUpgrade: case TurnActionKind.GraveUpgrade: return "revive";
                default: return "coins";   // buying, hiring, selling
            }
        }

        /// <summary>Unit to bump (a quick grow) when the screen is next drawn: the one just bought.</summary>
        string bumpUnit;

        /// <summary>A Graveyard purchase: paid in corpses.</summary>
        void CorpseButton(Transform parent, string label, TurnAction action)
        {
            var you = session.Player(session.Me);
            bool ok = session.CanApply(action);
            int cost = you.CorpseCostOf(action);
            var b = Ui.Btn(parent, $"{label} · {cost} corpses", () => { if (session.Apply(action)) { Sfx.Play("revive"); bumpUnit = action.Unit.Name; } else Sfx.Play("error"); }, ok ? Ui.Raised : Ui.Panel, 14, dim: !ok, sound: null);
            Ui.Layout(b, prefW: 170 * Ui.TextScale, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
        }

        /// <summary>Mercenary camp (rounds 2, 10, 18): two mercenaries, hire at most one.</summary>
        void CampPopup(PlayerState you)
        {
            var offer = you.CampOffer;
            var col = Modal("Mercenary camp", 940, portrait ? 980 : 720);
            Ui.Title(col.transform, $"Round {session.Round}: Mercenary Camp", 28, Ui.Accent);
            Ui.Label(col.transform, "Hire one mercenary (optional). Mercenaries join your army for good: no building, no pool, never paired or upgraded."
                + (you.HasExtra(Extras.CrystalCavern) ? " Skip them and they wait, frozen, in your Crystal Cavern." : ""), 15, Ui.Muted);
            HorizontalOrVerticalLayoutGroup row = portrait ? (HorizontalOrVerticalLayoutGroup)Ui.Column(col.transform, 12) : Ui.Row(col.transform, 18);
            Ui.Layout(row, flexH: 1);
            float cardH = portrait ? Mathf.Min(220, body.rect.height * 0.25f) : Mathf.Min(250, body.rect.height * 0.3f), cardW = Mathf.Round(cardH * 0.86f);
            foreach (var m in offer)
            {
                var cell = Ui.Round(Ui.Box(row.transform, Ui.Panel2, m.Name), 10, Ui.Shape.Panel);
                Ui.Layout(cell, flexW: 1, flexH: 1);
                Transform host = cell.transform;
                if (portrait)
                {
                    // card on the left, its rules and the Hire button on the right
                    var pr = Ui.Row(cell.transform, 10, 10);
                    pr.childForceExpandHeight = false;
                    pr.childAlignment = TextAnchor.MiddleLeft;
                    Ui.Stretch((RectTransform)pr.transform);
                    CardView.Build(pr.transform, m, null, cardW, cardH, Ui.Border);
                    host = pr.transform;
                }
                var c = Ui.Column(host, 6, portrait ? 0 : 10);
                c.childAlignment = TextAnchor.UpperCenter;
                c.childForceExpandWidth = false;
                if (portrait) Ui.Layout(c, flexW: 1, prefH: cardH);
                else Ui.Stretch((RectTransform)c.transform);
                if (!portrait) CardView.Build(c.transform, m, null, cardW, cardH, Ui.Border);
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
            var col = Modal("Merchant", 980, portrait ? 900 : 520);
            Ui.Title(col.transform, $"Round {session.Round}: Travelling Merchant", 28, Ui.Accent);
            Ui.Label(col.transform, "Buy one item (optional). Items last for the rest of the game."
                + (you.HasExtra(Extras.CrystalCavern) ? " Skip them and they wait, frozen, in your Crystal Cavern." : ""), 15, Ui.Muted);
            HorizontalOrVerticalLayoutGroup row = portrait ? (HorizontalOrVerticalLayoutGroup)Ui.Column(col.transform, 10) : Ui.Row(col.transform, 14);
            Ui.Layout(row, flexH: 1);
            foreach (var o in offer)
            {
                var cell = Ui.Round(Ui.Box(row.transform, Ui.Panel2, o.Item.Name), 10, Ui.Shape.Panel);
                Ui.Layout(cell, flexW: 1, flexH: 1);
                var c = Ui.Column(cell.transform, 6, 12);
                c.childForceExpandWidth = false;
                Ui.Stretch((RectTransform)c.transform);
                string tag = o.Label == null ? "" : $"  <color={(o.Adjustment > 0 ? Ui.BadHex : Ui.GoodHex)}><size=13>{o.Label}</size></color>";
                var nameRow = Ui.Row(c.transform, 10);
                nameRow.childForceExpandHeight = false;
                nameRow.childAlignment = TextAnchor.MiddleLeft;
                Ui.Layout(nameRow, prefH: 56, flexH: 0);
                ItemIcon(nameRow.transform, o.Item, 52);
                Ui.Layout(Ui.Label(nameRow.transform, $"<size=20><b>{o.Item.Name}</b></size>{tag}\n<color={Ui.MutedHex}><size=13>Tier {o.Item.Tier} item</size></color>", 16), flexW: 1);
                Ui.Layout(Ui.Label(c.transform, o.Item.Description, 15), flexH: 1);
                ActionButton(c.transform, "Buy", TurnAction.BuyItem(o.Item));
            }
            var skip = Ui.Btn(col.transform, "Not now", () => { merchantSeenRound = session.Round; Render(); }, Ui.Raised, 16, sound: "close");
            Ui.Layout(skip, prefH: 44);
        }

        int sellSeenRound;
        bool calendarPopup;

        static readonly Color CalCamp = Ui.Hex("#8a5a2b"), CalMerchant = Ui.Hex("#7d6b26"), CalBattlefield = Ui.Hex("#2f6b55"),
            CalItems = Ui.Hex("#5d4b8e"), CalDaily = Ui.Hex("#3b4f6b");

        /// <summary>
        /// The calendar (user, 26 Dec): rounds 1-20 and what each holds. Past rounds show what was drawn (the daily event,
        /// the battlefield), this round is outlined, later rounds show their kind. Hover or hold a round for the details.
        /// </summary>
        void CalendarPopup()
        {
            void Close() { calendarPopup = false; Render(); }
            var col = Modal("Calendar", portrait ? 860 : 1180, portrait ? 940 : 540, Close);
            col.spacing = 10;
            Ui.Title(col.transform, "Calendar", 28, Ui.Accent);
            Ui.Label(col.transform, "What each round brings. A battlefield lasts 3 rounds. Daily events are drawn at random; from round 21 every round has one. Hover a round for details.", 15, Ui.Muted);
            int cols = portrait ? 4 : 10;
            for (int r0 = 1; r0 <= 20; r0 += cols)
            {
                var row = Ui.Row(col.transform, 6);
                row.childForceExpandHeight = true;
                Ui.Layout(row, prefH: portrait ? 132 : 128, flexH: 0);
                for (int r = r0; r < r0 + cols; r++) CalendarCell(row.transform, r);
            }
            var key = Ui.Row(col.transform, 14);
            key.childForceExpandWidth = false;
            key.childAlignment = TextAnchor.MiddleLeft;
            Ui.Layout(key, prefH: portrait ? 64 : 30, flexH: 0);
            foreach (var (c, name) in new[] { (CalCamp, "Mercenary camp"), (CalMerchant, "Merchant"), (CalBattlefield, "Battlefield"), (CalItems, "Item"), (CalDaily, "Daily event") })
            {
                var sw = Ui.Round(Ui.Box(key.transform, c, "Key"), 4, Ui.Shape.Panel);
                Ui.Layout(sw, prefW: 16, prefH: 16, flexW: 0);
                Ui.Layout(Ui.Label(key.transform, name, 14, Ui.Muted), flexW: 0);
            }
            Ui.Spacer(col.transform, flexH: 1);
            var ok = Ui.Btn(col.transform, "Close", Close, Ui.Raised, 16, sound: "close");
            Ui.Layout(ok, prefH: 44);
        }

        /// <summary>One round of the calendar: its kind, what was drawn (if it has happened) and the battlefield in effect.</summary>
        void CalendarCell(Transform parent, int r)
        {
            var game = session.Game;
            var rules = game.Rules;
            var slot = Calendar.Slot(r, rules);
            bool past = r < session.Round, now = r == session.Round;
            var rec = game.History.FirstOrDefault(h => h.Round == r);
            string drawn = past ? rec?.Modifier : now ? game.CurrentModifier : null;
            string field = past ? rec?.Battlefield : now ? game.ActiveBattlefield?.Name : null;
            bool fieldRound = rules.UseBattlefields && Battlefields.StartRounds.Any(s => r >= s && r < s + Battlefields.Duration);
            string title, sub, tip;
            Color c;
            switch (slot)
            {
                case CalendarSlot.Camp:
                    int ct = Calendar.CampTier(r);
                    (title, sub, c) = ("Camp", $"T{ct}.5 mercenaries", CalCamp);
                    tip = $"Mercenary camp: hire 1 of 2 T{ct}.5 mercenaries (optional).";
                    break;
                case CalendarSlot.Merchant:
                    (title, sub, c) = ("Merchant", $"items to T{Merchant.MaxTier(r, rules)}", CalMerchant);
                    tip = "Travelling Merchant: buy 1 of 3 items (optional); one is on sale, one in short supply.";
                    break;
                case CalendarSlot.Battlefield:
                    field ??= rules.Map?.SetFor(r)?.Battlefield;   // a campaign map's set battlefield is known in advance
                    (title, sub, c) = ("Battlefield", field ?? "new, random", CalBattlefield);
                    tip = field != null ? $"Battlefield for {Battlefields.Duration} rounds: {field}. {Battlefields.Named(field)?.Description}." : $"A new battlefield starts and lasts {Battlefields.Duration} rounds (drawn at random, no repeats).";
                    break;
                case CalendarSlot.Items:
                    int it = Calendar.ItemTier(r, rules);
                    (title, sub, c) = ("Item", $"choose a T{it} item", CalItems);
                    tip = $"Item round: choose 1 of 2 T{it} items, free.";
                    break;
                case CalendarSlot.Daily:
                    (title, sub, c) = ("Daily event", drawn != null ? ShortEvent(drawn) : "random", CalDaily);
                    tip = drawn ?? "A random daily event: gold equal to the round (at most 10), every pool's timer ticks, a tier's pool -1 or grows sooner, the Plague (from round 6: each player loses a random non-Immune unit of their lowest tier, half refunded), or a selling day: Market day or Clearance (from round 4).";
                    break;
                default:
                    (title, sub, c) = ("Start", "", Ui.Panel2);
                    tip = "Round 1: 10 gold plus your hero's, and nothing else.";
                    break;
            }
            if (rules.Map != null)   // a campaign map: each round's gold is set in advance
            {
                int gold = rules.Map.Income(rules, r, session.Me);
                sub = (string.IsNullOrEmpty(sub) ? "" : sub + " · ") + $"{gold} gold";
                if (rules.Map.CalendarNote?.Invoke(r) is string note) { sub += " · " + note; tip += "\n" + note + "."; }
                tip += $"\nGold this round: {gold}" + (rules.Map.SeatIncome != null ? $" (the enemy gets {rules.Map.Income(rules, r, session.Them)})." : ".");
            }
            if (past) c = Color.Lerp(c, Ui.Panel, 0.6f);
            var cell = Ui.Round(Ui.Box(parent, c, $"Round {r}"), 8, Ui.Shape.Panel);
            cell.raycastTarget = true;
            if (fieldRound && slot != CalendarSlot.Battlefield)
                tip += $"\nBattlefield in effect: {field ?? "this one's"}" + (field != null ? $" ({Battlefields.Named(field)?.Description})." : " (drawn in its first round).");
            cell.gameObject.AddComponent<KeywordHover>().Text = $"<b>Round {r}</b>: {tip}";
            Ui.Layout(cell, flexW: 1);
            if (now)
            {
                var o = cell.gameObject.AddComponent<Outline>();
                o.effectColor = Ui.Accent;
                o.effectDistance = new Vector2(3, 3);
            }
            var inner = Ui.Column(cell.transform, 2, 6);
            inner.childForceExpandHeight = false;
            inner.childAlignment = TextAnchor.UpperCenter;
            Ui.Stretch((RectTransform)inner.transform);
            Color ink = past ? Ui.Muted : Ui.Ink;
            Ui.Layout(Ui.Label(inner.transform, now ? $"<color={Ui.AccentHex}><b>Round {r}</b></color>" : $"Round {r}", 12, Ui.Muted, TextAnchor.MiddleCenter), prefH: 16);
            var t = Ui.Label(inner.transform, $"<b>{title}</b>", 15, ink, TextAnchor.MiddleCenter);
            Ui.Layout(t, prefH: 20);
            var st = Ui.Label(inner.transform, sub, 12, ink, TextAnchor.UpperCenter);
            st.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Layout(st, prefH: 32, flexH: 1);
            if (fieldRound)
            {
                var band = Ui.Round(Ui.Box(inner.transform, Color.Lerp(CalBattlefield, Ui.Page, past ? 0.5f : 0.15f), "Battlefield"), 4, Ui.Shape.Panel);
                Ui.Layout(band, prefH: 22, flexH: 0);
                var bl = Ui.Label(band.transform, field ?? "battlefield", 11, ink, TextAnchor.MiddleCenter);
                bl.verticalOverflow = VerticalWrapMode.Truncate;
                Ui.Stretch(bl.rectTransform, 2, 0, 2, 0);
            }
        }

        /// <summary>A daily event's name, short enough for a calendar square.</summary>
        static string ShortEvent(string m)
        {
            var tier = System.Text.RegularExpressions.Regex.Match(m, @"^Remove 1 from the T(\d)");
            if (tier.Success) return $"T{tier.Groups[1].Value} pool -1";
            tier = System.Text.RegularExpressions.Regex.Match(m, @"^T(\d) pool's next");
            if (tier.Success) return $"T{tier.Groups[1].Value} pool grows sooner";
            if (m.StartsWith("Each player gains gold")) return "gold = round (max 10)";
            if (m.StartsWith("All pool timers")) return "every pool ticks";
            int colon = m.IndexOf(':');
            var s = colon > 0 ? m.Substring(0, colon) : m;
            return s.Length > 24 ? s.Substring(0, 23) + "…" : s;
        }

        /// <summary>
        /// Selling days (user, 26 Dec; S111): your army, cheapest first, with a Sell button on each kind of unit. Market day sells
        /// one unit at its full price; Clearance sells any number at half price, rounded down. Sold units go back to their bank.
        /// </summary>
        void SellPopup(PlayerState you)
        {
            bool full = you.Selling == SellEvent.OneAtFullPrice, soul = you.Selling == SellEvent.SoulMarket;
            void Close() { sellSeenRound = modifierSeenRound = session.Round; Render(); }
            var groups = you.Army.GroupBy(u => u).OrderBy(g => g.Key.TierRank).ThenBy(g => g.Key.Name).ToList();
            int cols = portrait ? 4 : 6;
            float cell = 96, rowH = cell + 82 * Ui.TextScale;
            int rows = (groups.Count + cols - 1) / cols;
            var col = Modal("Selling", 860, Mathf.Min(portrait ? 980 : 720, 250 + rows * (rowH + 8)), Close);   // as tall as the army needs
            col.spacing = 10;
            Ui.Title(col.transform, $"Round {session.Round}: {(full ? "Market day" : soul ? "Soul market" : "Clearance")}", 28, Ui.Accent);
            Ui.Label(col.transform, full
                ? "You may sell 1 unit for its full price (optional). It goes back to its pool, so it can be bought again."
                : soul ? "Soul Exchange: you may sell 1 unit for half its price, rounded down (optional), on any round without a selling day. It goes back to its pool; mercenaries just leave."
                : "You may sell any number of units for half their price, rounded down (optional). They go back to their pools; mercenaries just leave.", 15, Ui.Muted);
            var area = Ui.Node("Army", col.transform);
            Ui.Layout(area, flexH: 1, flexW: 1);
            float scroll = 1;
            var list = ScrollColumn(area, 8, ref scroll);
            for (int i = 0; i < groups.Count; i += cols)
            {
                var row = Ui.Row(list.transform, 8);
                row.childForceExpandHeight = false;
                Ui.Layout(row, prefH: rowH);
                for (int j = i; j < i + cols; j++)
                {
                    if (j >= groups.Count) { Ui.Layout(Ui.Node("Empty", row.transform), flexW: 1); continue; }
                    var g = groups[j];
                    var u = g.Key;
                    var c = Ui.Column(row.transform, 2, 0);
                    c.childAlignment = TextAnchor.UpperCenter;
                    c.childForceExpandWidth = false;
                    Ui.Layout(c, flexW: 1);
                    var pic = Portrait(c.transform, u, cell, true);
                    OwnedBadge(pic, g.Count());
                    var label = Ui.Label(c.transform, $"<b>{u.Name}</b>", 12, Ui.Ink, TextAnchor.UpperCenter);
                    label.verticalOverflow = VerticalWrapMode.Truncate;
                    Ui.Layout(label, prefH: 20 * Ui.TextScale, prefW: cell + 8);
                    var sell = TurnAction.Sell(u);
                    bool ok = session.CanApply(sell);
                    var b = Ui.Btn(c.transform, $"Sell · {you.SellPrice(u)} gold", () =>
                    {
                        if (!session.Apply(sell)) { Sfx.Play("error"); return; }
                        Sfx.Play("coins");
                        if (session.Player(session.Me).SellsLeft <= 0) Close(); else Render();
                    }, ok ? Ui.Raised : Ui.Panel, 13, dim: !ok, sound: null);
                    Ui.Layout(b, prefW: cell + 8, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                }
            }
            var done = Ui.Btn(col.transform, full || soul ? "Keep them all" : "Done", Close, Ui.Raised, 16, sound: "close");
            Ui.Layout(done, prefH: 44);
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
            var col = Modal("Army", 760, portrait ? 860 : 680, () => { armyPopup = 0; Render(); });
            col.spacing = 10;
            Ui.Title(col.transform, yours ? "Your army" : $"Opponent · <color={Ui.FactionHex(p.Faction.Name)}>{p.Faction.Name}</color>", 26, Ui.Accent);
            HeroBanner(col.transform, p);
            HeroAndItems(col.transform, p, yours ? "Your" : "Their", heroChip: false);
            if (yours)
            {
                Ui.Label(col.transform, p.Army.Count == 0 ? "No units yet: everything you own fights." : $"{p.Army.Count} units · worth {p.ArmyValue} gold", 14, Ui.Muted);
                if (session.Game.Rules.Map?.TwoFronts ?? false) FrontsPanel(col.transform, p);   // Fortress 3
                else ArmyGrid(col.transform, p.Army);
                var taken = session.TakenThisTurn;
                if (taken.Count > 0) Ui.Label(col.transform, "This turn: " + string.Join(", ", taken.Select(GameSession.Describe)), 13, Ui.Muted);
            }
            else
            {
                var last = session.LastRound;
                var allies = session.Game.AlliesOf(session.Them);
                if (allies.Count > 0)   // campaign, Inferno maps
                    Ui.Label(col.transform, "Fighting beside them: " + string.Join(", ", allies.Select(a => $"<color={Ui.FactionHex(a.Faction.Name)}>{a.Faction.Name}</color>" + (a.Hero != null ? $" ({a.Hero.Name})" : "")))
                        + ". Their decks join at the fight.", 14, Ui.Ink);
                Ui.Label(col.transform, last == null ? "You haven't fought yet." : $"Their army in round {last.Round}'s fight:", 14, Ui.Muted);
                if (last != null) ArmyGrid(col.transform, last.Armies[session.Them]);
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
        /// <summary>A side's hero, large (user, 24 Dec): portrait, name and what the hero does.</summary>
        void HeroBanner(Transform parent, PlayerState p)
        {
            if (p.Hero == null) return;
            float h = (portrait ? 128 : 112) * (Ui.Mobile ? 1f : 1f);
            var bg = Ui.Round(Ui.Box(parent, Color.Lerp(Ui.Panel2, Ui.FactionColor(p.Faction.Name), 0.25f), "Hero"), 10, Ui.Shape.Panel);
            bg.raycastTarget = true;
            bg.gameObject.AddComponent<KeywordHover>().Text = $"<b>{p.Hero.Name}</b>: {p.Hero.Text}";
            Ui.Layout(bg, prefH: h, flexH: 0);
            var rt = bg.rectTransform;
            float pic = h - 16;
            SidePicture(rt, HeroArt(p.Hero.Name), p.Hero.Name.Substring(0, 1), Ui.FactionColor(p.Faction.Name), pic, 8);
            var name = Ui.Title(rt, p.Hero.Name, 26, Ui.Ink, TextAnchor.LowerLeft);
            Ui.Place(name.rectTransform, 0, 0.62f, 1, 1, pic + 22, 0, 10, 6);
            var text = Ui.Label(rt, p.Hero.Text, 14, Ui.Ink, TextAnchor.UpperLeft);
            text.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Place(text.rectTransform, 0, 0, 1, 0.62f, pic + 22, 6, 10, 0);
        }

        void HeroAndItems(Transform parent, PlayerState p, string whose, bool heroChip = true)
        {
            if ((p.Hero == null || !heroChip) && p.Items.Count == 0) return;
            if (!heroChip && p.Items.Any(i => ItemArt(i.Name) != null)) { ItemGrid(parent, p); return; }
            var row = Ui.Row(parent, 6);
            row.childForceExpandHeight = false;
            Ui.Layout(row, prefH: 22);
            if (p.Hero != null && heroChip) Chip(row.transform, $"Hero: {p.Hero.Name}", p.Hero.Text, Ui.FactionColor(p.Faction.Name));
            foreach (var item in p.Items) Chip(row.transform, item.Name, $"T{item.Tier} item: {item.Description}", Ui.Raised);
        }

        /// <summary>A side's items as icons with their names, wrapping onto more rows (hover or hold one for its rule).</summary>
        void ItemGrid(Transform parent, PlayerState p)
        {
            float cellW = portrait ? 156 : 176, cellH = 38;
            int perRow = Mathf.Max(1, Mathf.FloorToInt((Mathf.Min(760, body.rect.width - 24) - 44) / (cellW + 6)));
            int rows = (p.Items.Count + perRow - 1) / perRow;
            var area = Ui.Node("Items", parent);
            Ui.Layout(area, prefH: rows * (cellH + 6), flexH: 0);
            var grid = area.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(cellW, cellH);
            grid.spacing = new Vector2(6, 6);
            grid.childAlignment = TextAnchor.UpperLeft;
            foreach (var item in p.Items)
            {
                var box = Ui.Round(Ui.Box(area, Color.Lerp(Ui.Panel2, Ui.Raised, 0.5f), item.Name), 6, Ui.Shape.Flat);
                box.raycastTarget = true;
                box.gameObject.AddComponent<KeywordHover>().Text = $"<b>{item.Name}</b> (T{item.Tier} item): {item.Description}";
                var ir = Ui.Row(box.transform, 6, 3);
                ir.childForceExpandHeight = false;
                ir.childAlignment = TextAnchor.MiddleLeft;
                Ui.Stretch((RectTransform)ir.transform);
                ItemIcon(ir.transform, item, 32);
                var nl = Ui.Label(ir.transform, item.Name, 12, Ui.Ink, TextAnchor.MiddleLeft);
                nl.verticalOverflow = VerticalWrapMode.Truncate;
                Ui.Layout(nl, flexW: 1);
            }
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
                var label = b.GetComponentInChildren<UnityEngine.UI.Text>();
                if (ItemArt(offer[k].Name) != null && label != null)
                {
                    // the icon above the name (the text moves down to make room)
                    var holder = Ui.Node("Icon holder", b.transform);
                    holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 1);
                    holder.pivot = new Vector2(0.5f, 1);
                    holder.sizeDelta = new Vector2(84, 84);
                    holder.anchoredPosition = new Vector2(0, -18);
                    var hl = holder.gameObject.AddComponent<HorizontalLayoutGroup>();
                    hl.childControlWidth = hl.childControlHeight = true;
                    ItemIcon(holder, offer[k], 84);
                    Ui.Stretch(label.rectTransform, 10, 110, 10, 10);
                    label.alignment = TextAnchor.UpperCenter;
                }
            }
        }

        /// <summary>An army as portraits with counts, strongest first (hover or press and hold one for its rules).</summary>
        void ArmyGrid(Transform parent, IReadOnlyList<UnitDef> army)
        {
            var groups = army.GroupBy(u => u).OrderByDescending(g => g.Key.TierRank).ToList();
            if (groups.Count == 0) { Ui.Label(parent, "—", 16); return; }
            int cols = portrait ? 4 : 6;
            float cell = portrait ? 104 : 104;
            var area = Ui.Node("Army", parent);
            Ui.Layout(area, flexH: 1, flexW: 1);
            float scroll = 1;
            var list = ScrollColumn(area, 8, ref scroll);
            for (int i = 0; i < groups.Count; i += cols)
            {
                var row = Ui.Row(list.transform, 8);
                row.childForceExpandHeight = false;
                Ui.Layout(row, prefH: cell + 44 * Ui.TextScale);
                for (int j = i; j < i + cols; j++)
                {
                    if (j >= groups.Count) { Ui.Layout(Ui.Node("Empty", row.transform), flexW: 1); continue; }
                    var g = groups[j];
                    var c = Ui.Column(row.transform, 2, 0);
                    c.childAlignment = TextAnchor.UpperCenter;
                    c.childForceExpandWidth = false;
                    Ui.Layout(c, flexW: 1);
                    var pic = Portrait(c.transform, g.Key, cell, true);
                    OwnedBadge(pic, g.Count());
                    var u = g.Key;
                    var label = Ui.Label(c.transform, $"<b>{u.Name}</b>\n<color=#e08a80>{u.Attack}</color>/<color=#8fd18f>{u.Health}</color>", 12, Ui.Ink, TextAnchor.UpperCenter);
                    label.verticalOverflow = VerticalWrapMode.Truncate;
                    Ui.Layout(label, prefH: 40 * Ui.TextScale, prefW: cell + 8);
                }
            }
        }

        /// <summary>Fortress 3: your two fronts, with a button on each unit to move one to the other front.</summary>
        void FrontsPanel(Transform parent, PlayerState p)
        {
            var (one, two) = Fronts.Split(p.Army, p.SecondFront);
            int a = Fronts.Value(one), b = Fronts.Value(two), allowed = Fronts.Allowed(p.Army);
            bool ok = Math.Abs(a - b) <= allowed;
            Ui.Label(parent, $"Front 1: <b>{a}</b> gold · front 2: <b>{b}</b> gold · at most {allowed} apart  "
                + (ok ? $"<color={Ui.AccentHex}>even enough</color>" : "<color=#e07070>too uneven</color>"), 15, Ui.Ink);
            var area = Ui.Node("Fronts", parent);
            Ui.Layout(area, flexH: 1, flexW: 1);
            float scroll = 1;
            var list = ScrollColumn(area, 6, ref scroll);
            foreach (var (title, units, to) in new[] { ("Front 1", one, 2), ("Front 2", two, 1) })
            {
                Ui.Label(list.transform, $"<b>{title}</b>", 16, Ui.Accent);
                if (units.Count == 0) Ui.Label(list.transform, $"<color={Ui.MutedHex}>Nobody: this front will fall.</color>", 14, Ui.Ink);
                foreach (var g in units.GroupBy(u => u).OrderByDescending(g => g.Key.TierRank))
                {
                    var row = Ui.Row(list.transform, 6);
                    row.childForceExpandWidth = false;
                    row.childForceExpandHeight = false;
                    Ui.Layout(row, prefH: Ui.Mobile ? 40 : 34, flexH: 0);
                    Ui.Layout(Ui.Label(row.transform, $"{g.Count()}× <b>{g.Key.Name}</b>  <color={Ui.MutedHex}>{g.Key.Cost} gold each</color>", 14, Ui.Ink), flexW: 1);
                    var u = g.Key;
                    var move = Ui.Btn(row.transform, $"To front {to}", () => { session.MoveToFront(u, to); Render(); }, Ui.Raised, 14);
                    Ui.Layout(move, prefW: 120, prefH: Ui.Mobile ? 38 : 32, flexW: 0);
                }
            }
            var even = Ui.Btn(parent, "Even split", () => { session.SetFronts(null); Render(); }, Ui.Raised, 15);
            Ui.Layout(even, prefH: 40 * Ui.TextScale, flexH: 0);
        }

        static string ArmyList(IReadOnlyList<UnitDef> army)
        {
            if (army.Count == 0) return "—";
            return string.Join("\n", army.GroupBy(u => u)
                .OrderByDescending(g => g.Key.TierRank)
                .Select(g => $"{g.Count()}× {g.Key.Name}  <color={Ui.MutedHex}><size=13>{g.Key.Attack}/{g.Key.Health}{(g.Key.Keywords.Count > 0 ? " · " + CardView.KeywordList(g.Key.Keywords) : "")}</size></color>"));
        }

        /// <summary>
        /// A unit's portrait tile for the Build screen (like a HoMM dwelling): its picture (or monogram) in a rounded frame
        /// tinted by faction, with the tier in the corner. The full card is in the Recruit window.
        /// </summary>
        static RectTransform Portrait(Transform parent, UnitDef u, float size, bool unlocked)
        {
            var frame = Ui.Round(Ui.Box(parent, unlocked ? Ui.Border : Ui.Panel, u.Name), 8, Ui.Shape.Flat, shadow: true);
            Ui.Layout(frame, prefW: size, minW: size, prefH: size, minH: size, flexW: 0);
            frame.raycastTarget = true;   // hover (or press and hold) for the unit's card and rules, yours or the enemy's
            var hover = frame.gameObject.AddComponent<UnitCardHover>();
            hover.Def = u;
            hover.Note = $"T{u.TierLabel} · {u.Cost} gold";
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
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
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
            if (you.Pool(t) <= 0) return "Pool empty";
            return why ?? "";
        }

        /// <summary>Dark veil and a padlock over a card.</summary>
        static void LockOverlay(RectTransform card)
        {
            var veil = Ui.Box(card, new Color(0.05f, 0.05f, 0.07f, 0.4f), "Locked");
            Ui.Stretch(veil.rectTransform);
            Ui.LockIcon(veil.transform, 30, new Color(0.88f, 0.88f, 0.9f, 0.9f));
        }
        /// <summary>
        /// A compact button: label and a coin with the price. Blocked by a rule: grey with a padlock (a click says why).
        /// Only short of gold: normal look, price in red (and how much more is needed, where there's room).
        /// </summary>
        void ActionButton(Transform parent, string label, TurnAction action)
        {
            var you = session.Player(session.Me);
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
            int corpses = you.CorpseCostOf(action);   // Bone Masonry's share of a building, or a Graveyard upgrade (28 Dec)
            bool corpsesOnly = action.Kind == TurnActionKind.GraveUpgrade;
            if (action.Kind != TurnActionKind.Loan && action.Kind != TurnActionKind.CorpsePay && !corpsesOnly)   // a loan gives gold: no price
            {
                Ui.Layout(Ui.Icon(row.transform, Ui.IconKind.Coin, icon), prefW: icon, prefH: icon); w += icon + 4;
                var price = Ui.Label(row.transform, $"<b>{cost}</b>", 14, allowed && !ok ? Ui.Bad : ink, TextAnchor.MiddleLeft);
                price.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Layout(price, prefW: price.preferredWidth); w += price.preferredWidth;
            }
            if (corpses > 0)
            {
                var cp = Ui.Label(row.transform, (corpsesOnly ? "" : " + ") + $"<b>{corpses}</b> corpses", 14, allowed && !ok ? Ui.Bad : ink, TextAnchor.MiddleLeft);
                cp.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Layout(cp, prefW: cp.preferredWidth); w += cp.preferredWidth + 4;
            }

            Ui.Layout(b, prefW: w, flexW: 0, prefH: Ui.Mobile ? 38 : 32);
        }
        // ------------------------------------------------------------ fight

        void RenderFight()
        {
            var f = replay ?? session.Fight;
            if (f == null) return;

            var top = Ui.Node("Opponent lane", body);
            float midTop = portrait ? 0.65f : 0.61f, midBottom = portrait ? 0.35f : 0.37f;
            Ui.Place(top, 0, midTop, 1, 1, 16, 6, 16, 14);
            var mid = Ui.Node("Middle", body);
            Ui.Place(mid, 0, midBottom, 1, midTop, 16, 6, 16, 6);
            var bottom = Ui.Node("Your lane", body);
            Ui.Place(bottom, 0, 0, 1, midBottom, 16, 14, 16, 6);

            var opp = session.Player(session.Them);
            var you = session.Player(session.Me);
            var (tableT, headerT, textT) = Lane(top, f.Sides[session.Them], "Opponent", opp.Faction.Name);
            var (tableY, headerY, textY) = Lane(bottom, f.Sides[session.Me], "You", you.Faction.Name);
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
            fightView.NarrowPass = ShownBattlefield() == "Narrow Pass";
            // the view draws side 0 then side 1: your side goes in the bottom lane whichever seat you're in
            if (session.Me == 0) fightView.Init(f, tableY, tableT, headerY, headerT, textY, textT, you.Faction.Name, opp.Faction.Name, fx);
            else fightView.Init(f, tableT, tableY, headerT, headerY, textT, textY, opp.Faction.Name, you.Faction.Name, fx);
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
                case "Cursed Ground": return Ui.Hex("#6b4a8a");
                case "Fog": return Ui.Hex("#a8b0b8");
                case "Mire": return Ui.Hex("#5a6a3a");
                default: return Ui.Hex("#5a6478");
            }
        }

        /// <summary>The battlefield of the fight on screen (null: none, plains). The demo can show any of them.</summary>
        string ShownBattlefield() => demoBattlefield ?? session.Game?.ActiveBattlefield?.Name;
        string demoBattlefield;

        (RectTransform table, UnityEngine.UI.Text header, string headerText) Lane(RectTransform area, FightSide side, string who, string faction)
        {
            var bg = Ui.Round(Ui.Box(area, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.88f), who), 14, Ui.Shape.Panel, shadow: true);
            Ui.Stretch(bg.rectTransform);
            // The battlefield's own ground (user, 26 Dec), plains without one; without its picture, a glow of its colour.
            var bfName = ShownBattlefield();
            if (bfName == "Plains") bfName = null;
            if (!BattlefieldView.Build(bg.rectTransform, bfName, who == "Opponent"))
            {
                var terrain = Ui.Box(bg.transform, BattlefieldTint(bfName) * new Color(1, 1, 1, bfName != null ? 0.32f : 0.16f), "Terrain");
                terrain.sprite = Ui.GlowSprite();
                Ui.Place(terrain.rectTransform, 0, 0, 1, 1, 20, -30, 20, 10);
            }
            var band = Ui.Box(bg.transform, Ui.FactionColor(faction) * new Color(1, 1, 1, 0.09f), "Faction glow");
            band.sprite = Ui.GlowSprite();
            Ui.Place(band.rectTransform, 0, 0, 0.45f, 1, -160, -40, 0, -40);
            bool bfLine = bfName != null && who == "Opponent";
            if (bfLine)
            {
                var bf = Ui.Label(bg.transform, portrait   // 29 Dec: upright, the rule on its own line so the front card can't cover it
                    ? $"<color={Ui.AccentHex}>Battlefield: {bfName}</color>\n<color={Ui.MutedHex}><size=12>{Battlefields.Named(bfName)?.Description}</size></color>"
                    : $"<color={Ui.AccentHex}>Battlefield: {bfName}</color>  <color={Ui.MutedHex}><size=13>{Battlefields.Named(bfName)?.Description}</size></color>", 15, Ui.Ink, portrait ? TextAnchor.UpperLeft : TextAnchor.UpperRight);
                if (portrait) { bf.lineSpacing = 0.95f; Ui.Place(bf.rectTransform, 0, 1, 1, 1, 14, -74, 14, 36); }   // its own lines, under the header
                else Ui.Place(bf.rectTransform, 0.4f, 1, 1, 1, 0, -34, 16, 8);
            }

            string text = $"{who} · <color={Ui.FactionHex(faction)}>{faction}</color>";
            var header = Ui.Title(bg.transform, text, 21);
            Ui.Place(header.rectTransform, 0, 1, 1, 1, 14, -36, 14, 6);

            var table = Ui.Node("Table", bg.transform);
            Ui.Place(table, 0, 0, 1, 1, 10, 8, 10, bfLine && portrait ? 76 : 40);
            bool narrow = portrait && Ui.Mobile;
            var front = Ui.Label(table, narrow ? "F\nR\nO\nN\nT" : "FRONT", narrow ? 10 : 12, Ui.Muted, TextAnchor.MiddleCenter, FontStyle.Bold);
            Ui.Place(front.rectTransform, 0, 0, 0, 1, 0, 0, narrow ? -22 : -50, 0);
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

        string Friendly(FightEvent e)
        {
            string s = e.ToString();
            bool a = session.Me == 0;   // the log names sides A and B: which one is you
            s = SideA.Replace(s, a ? "your " : "enemy ");
            s = SideB.Replace(s, a ? "enemy " : "your ");
            s = s.Replace("A wins", a ? "you win" : "the opponent wins").Replace("B wins", a ? "the opponent wins" : "you win");
            foreach (FightEndReason reason in Enum.GetValues(typeof(FightEndReason))) s = s.Replace("(" + reason + ")", "(" + ReasonText(reason) + ")");
            s = NegativeHp.Replace(s, "-> 0/");
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        void Middle(RectTransform area, Fight f)
        {
            // Log of recent events; the latest activation in full colour.
            var log = Ui.Round(Ui.Box(area, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.9f), "Log"), 12, Ui.Shape.Panel, shadow: true);
            log.gameObject.AddComponent<RectMask2D>();   // older lines scroll off the top instead of spilling over the lanes
            if (portrait) Ui.Place(log.rectTransform, 0, PortraitControlsShare, 1, 1, 0, 4, 0, 0);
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
            if (lines.Count == 0) lines.Add($"<color={Ui.MutedHex}>The fight has not started. Press Step{(Ui.Mobile ? "" : " (Space)")} or Auto-play{(Ui.Mobile ? "" : " (P)")}.</color>");
            var logText = Ui.Label(log.transform, string.Join("\n", lines.Skip(Math.Max(0, lines.Count - 11))), 14, Ui.Ink, TextAnchor.LowerLeft);
            Ui.Stretch(logText.rectTransform, 14, 10, 14, 10);

            var ctl = Ui.Round(Ui.Box(area, new Color(Ui.Panel.r, Ui.Panel.g, Ui.Panel.b, 0.9f), "Controls"), 12, Ui.Shape.Panel, shadow: true);
            if (portrait) Ui.Place(ctl.rectTransform, 0, 0, 1, PortraitControlsShare, 0, 0, 0, 4);
            else Ui.Place(ctl.rectTransform, 0.62f, 0, 1, 1, 8, 0, 0, 0);
            var col = Ui.Column(ctl.transform, portrait ? 6 : 8, portrait ? 10 : 16);
            Ui.Stretch((RectTransform)col.transform);

            var firstEvent = f.Events.FirstOrDefault(e => e.Type == FightEventType.Played);
            string first = firstEvent == null ? "" : firstEvent.Actor.Side == session.Me ? " · you act first" : " · the opponent acts first";

            if (replay != null && f == replay)
            {
                ReplayControls(area, col, f, first);
                return;
            }

            if (session.Phase == SessionPhase.Fighting)
            {
                if (portrait) PortraitHeading(col, $"Fight · round {session.Round}", Ui.Accent, $"activation {f.Activations}{first}");
                else
                {
                    Ui.Title(col.transform, $"Fight · round {session.Round}", 24, Ui.Accent);
                    Ui.Label(col.transform, $"Activation {f.Activations}{first}", 14, Ui.Muted);
                }
                Ui.Spacer(col.transform, flexH: 1);
                var buttons = Ui.Row(col.transform, 8);
                Ui.Layout(buttons, prefH: portrait ? PortraitButtonH : 46);
                string k(string key) => Ui.Mobile ? "" : " · " + key;
                int fs = portrait ? 17 : 15;
                Ui.Layout(Ui.Btn(buttons.transform, "Step" + k("Space"), () => { autoPlay = false; session.StepFight(); }, Ui.Raised, fs), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, (autoPlay ? "Pause" : "Auto-play") + k("P"), ToggleAutoPlay, autoPlay ? Ui.Accent : Ui.Raised, fs), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, (fastForward ? "Normal speed" : "Fast forward") + k("F"), ToggleFastForward, fastForward ? Ui.Accent : Ui.Raised, fs), flexW: 1);
                return;
            }

            var r = f.Result;
            bool gameOver = session.Phase == SessionPhase.GameOver;
            string headline;
            Color colour;
            if (gameOver)
            {
                int w = session.Game.Winner;
                headline = w == session.Me ? "You win the game!" : w == session.Them ? "The opponent wins the game" : "The game is a draw";
                colour = w == session.Me ? Ui.Good : w == session.Them ? Ui.Bad : Ui.Muted;
            }
            else
            {
                int o = session.Outcome(r);
                headline = o > 0 ? "Fight won" : o < 0 ? "Fight lost" : "Fight drawn";
                colour = o > 0 ? Ui.Good : o < 0 ? Ui.Bad : Ui.Accent;
            }
            if (portrait)
            {
                // Phones held upright (user, 29 Dec): one heading line, the message, then Replay fight and Next round side by side, tall.
                PortraitHeading(col, headline, colour, $"{r.Activations} activations");
                Ui.Label(col.transform, session.Message, 14, Ui.Ink);
                Ui.Spacer(col.transform, flexH: 1);
                var row = Ui.Row(col.transform, 8);
                Ui.Layout(row, prefH: PortraitButtonH);
                if (session.CanReplayFight) Ui.Layout(Ui.Btn(row.transform, "Replay fight", StartReplay, Ui.Raised, 18, sound: null), flexW: 1);
                var go = gameOver ? Ui.Btn(row.transform, "New game", NewGameClicked, Ui.Accent, 20)
                    : Ui.Btn(row.transform, "Next round", NextRound, Ui.Accent, 20, sound: null);
                go.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(go, flexW: 1.4f);
                ResultBannerFor(area, f, gameOver);
                return;
            }
            Ui.Title(col.transform, headline, 30, colour);
            Ui.Label(col.transform, session.Message, 15, Ui.Ink);
            Ui.Label(col.transform, $"{r.Activations} activations · {ReasonText(r.Reason)}{first}", 13, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            // Side by side (29 Dec): stacked, the panel squeezed both buttons thin.
            var pair = Ui.Row(col.transform, 8);
            Ui.Layout(pair, prefH: 52);
            if (session.CanReplayFight) Ui.Layout(Ui.Btn(pair.transform, "Replay fight", StartReplay, Ui.Raised, 17, sound: null), flexW: 1);
            var next = gameOver
                ? Ui.Btn(pair.transform, "New game", NewGameClicked, Ui.Accent, 20)
                : Ui.Btn(pair.transform, Ui.Mobile ? "Next round" : "Next round  ·  Enter", NextRound, Ui.Accent, 20, sound: null);
            next.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(next, flexW: 1.4f);
            ResultBannerFor(area, f, gameOver);
        }

        /// <summary>Phones held upright: the fight panel's share of the middle strip (the log has the rest).</summary>
        const float PortraitControlsShare = 0.52f;
        const float PortraitButtonH = 54;

        /// <summary>Phones held upright: the panel's title and its detail on one line, to leave the buttons their height.</summary>
        void PortraitHeading(VerticalLayoutGroup col, string title, Color colour, string detail)
        {
            var t = Ui.Title(col.transform, $"{title}  <size=14><color={Ui.MutedHex}>{detail}</color></size>", 24, colour);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Layout(t, prefH: 30);
        }

        /// <summary>The controls while a fight is replayed: step, auto-play and fast forward; at its end, again or back.</summary>
        void ReplayControls(RectTransform area, VerticalLayoutGroup col, Fight f, string first)
        {
            if (portrait)
            {
                // Phones held upright (29 Dec): one heading line and one row of tall buttons (Stop at the end).
                PortraitHeading(col, $"Replay · round {session.Round}", Ui.Accent, f.IsOver ? $"over · {f.Result.Activations} activations" : $"activation {f.Activations}");
                Ui.Spacer(col.transform, flexH: 1);
                var bar = Ui.Row(col.transform, 6);
                Ui.Layout(bar, prefH: PortraitButtonH);
                if (!f.IsOver)
                {
                    Ui.Layout(Ui.Btn(bar.transform, "Step", () => { autoPlay = false; StepShown(); }, Ui.Raised, 16), flexW: 1);
                    Ui.Layout(Ui.Btn(bar.transform, autoPlay ? "Pause" : "Auto-play", ToggleAutoPlay, autoPlay ? Ui.Accent : Ui.Raised, 16), flexW: 1.2f);
                    Ui.Layout(Ui.Btn(bar.transform, fastForward ? "Normal" : "Fast", ToggleFastForward, fastForward ? Ui.Accent : Ui.Raised, 16), flexW: 1);
                }
                else Ui.Layout(Ui.Btn(bar.transform, "Replay again", StartReplay, Ui.Raised, 18, sound: null), flexW: 1);
                var stop = Ui.Btn(bar.transform, f.IsOver ? "Done" : "Stop", StopReplay, Ui.Accent, f.IsOver ? 20 : 16, sound: "close");
                stop.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(stop, flexW: 1);
                if (f.IsOver) ResultBannerFor(area, f, false);
                return;
            }
            Ui.Title(col.transform, $"Replay · round {session.Round}", 24, Ui.Accent);
            Ui.Label(col.transform, f.IsOver ? $"Replay over: {f.Result.Activations} activations{first}" : $"Activation {f.Activations}{first}", 14, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            if (!f.IsOver)
            {
                var buttons = Ui.Row(col.transform, 8);
                Ui.Layout(buttons, prefH: 46);
                string k(string key) => Ui.Mobile ? "" : " · " + key;
                Ui.Layout(Ui.Btn(buttons.transform, "Step" + k("Space"), () => { autoPlay = false; StepShown(); }, Ui.Raised, 15), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, (autoPlay ? "Pause" : "Auto-play") + k("P"), ToggleAutoPlay, autoPlay ? Ui.Accent : Ui.Raised, 15), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, (fastForward ? "Normal speed" : "Fast forward") + k("F"), ToggleFastForward, fastForward ? Ui.Accent : Ui.Raised, 15), flexW: 1);
            }
            var row = Ui.Row(col.transform, 8);
            Ui.Layout(row, prefH: 48);
            if (f.IsOver) Ui.Layout(Ui.Btn(row.transform, "Replay again", StartReplay, Ui.Raised, 16, sound: null), flexW: 1);
            var back = Ui.Btn(row.transform, f.IsOver ? "Done" : "Stop replay", StopReplay, Ui.Accent, 16, sound: "close");
            back.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(back, flexW: 1);
            if (f.IsOver) ResultBannerFor(area, f, false);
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
            if (portrait) { sr.anchorMin = new Vector2(0.02f, PortraitControlsShare + 0.01f); sr.anchorMax = new Vector2(0.98f, 1); }   // over the whole log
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
            // 0 = you, 1 = them, -1 = a draw (seats differ online)
            int won = gameOver ? (session.Game.Winner < 0 ? 0 : session.Game.Winner == session.Me ? 1 : -1) : session.Outcome(f.Result);
            int w = won > 0 ? 0 : won < 0 ? 1 : -1;
            string word = gameOver ? (w == 0 ? "Victory" : w == 1 ? "Defeat" : "Draw") : (w == 0 ? "Fight won" : w == 1 ? "Fight lost" : "Fight drawn");
            Color c = w == 0 ? Ui.Good : w == 1 ? Ui.Bad : Ui.Accent;
            var host = Ui.Node("Result banner", area);
            Ui.Stretch(host);
            var strip = Ui.Box(host, new Color(0.04f, 0.05f, 0.07f, 0.96f), "Strip");
            strip.sprite = Ui.RoundedSprite(14, Ui.Shape.Panel);
            strip.type = Image.Type.Sliced;
            var sr = strip.rectTransform;
            // Over the log, leaving the result controls (Next round / New game) clear.
            if (portrait) { sr.anchorMin = new Vector2(0.02f, PortraitControlsShare + 0.01f); sr.anchorMax = new Vector2(0.98f, 1); }   // over the whole log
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
            banner.For = gameOver ? (object)session.Game : session.Fight ?? f;   // a replay's result is quiet (no second jingle)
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
            setupMenu = "faction"; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "setup-faction-menu");
            setupMenu = "hero"; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "setup-hero-menu");
            setupMenu = null; Render();

            // Optional: -hommageDemoFactions <you> <opponent> (default Humans Orcs).
            var demoArgs = Environment.GetCommandLineArgs();
            int fi = Array.IndexOf(demoArgs, "-hommageDemoFactions");
            yourFaction = fi >= 0 && fi + 2 < demoArgs.Length ? demoArgs[fi + 1] : "Humans";
            opponentChoice = fi >= 0 && fi + 2 < demoArgs.Length ? demoArgs[fi + 2] : "Orcs";
            int ai = Array.IndexOf(demoArgs, "-hommageDemoAI");   // optional: Easy / Medium / Hard
            if (ai >= 0 && ai + 1 < demoArgs.Length) aiChoice = demoArgs[ai + 1];
            bool demoNew = Array.IndexOf(demoArgs, "-hommageDemoNew") >= 0;   // the 26 Dec evening screens
            if (demoNew) heroIntro = true;
            if (Array.IndexOf(demoArgs, "-hommageDemoTutorials") >= 0)
            {
                progressPrefix = "hommage.demo.tutorial.";   // never the player's own progress
                foreach (var t in Tutorials.All) PlayerPrefs.DeleteKey(progressPrefix + t.Id);
                aiChoice = "Easy"; yourFaction = "Humans";
                Render();
                yield return new WaitForSeconds(0.3f);
                yield return Shot(dir, "tut-setup-new");
                tutorialsWindow = true; Render();
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "tut-window");
                tutorialsWindow = false;
                TryPlay(false, () => { });
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "tut-gate-basics");
                StartTutorial(Tutorials.Basics);
                yield return new WaitForSeconds(0.4f);
                yield return Shot(dir, "tut-basics-tip1");
                var basicTips = TipsFor(Tutorials.Basics).Select(x => x.Id).ToList();
                foreach (var id in basicTips.Take(5)) tutorialSeen.Add(id);
                Render();
                yield return Shot(dir, "tut-basics-tip6");
                // strategy: on to the Ogres, the counter tip; a keyword tip; then the end
                SetProgress(Tutorials.Basics, 1);
                StartTutorial(Tutorials.Strategy);
                var stratTips = TipsFor(Tutorials.Strategy).Select(x => x.Id).ToList();
                for (int r = 0; r < 12 && !TheyFielded("Ogre"); r++) PlayOn(session.Round);
                foreach (var id in stratTips.Where(x => x != "armor")) tutorialSeen.Add(id);
                Render();
                yield return new WaitForSeconds(0.4f);
                yield return Shot(dir, "tut-strategy-counter");
                tutorialSeen.Add("armor");
                Render();
                yield return new WaitForSeconds(0.3f);
                yield return Shot(dir, "tut-strategy-keyword");
                PlayOn(40);
                while (session.Phase == SessionPhase.Buying) { session.AutoBuy(); session.EndTurn(); if (session.Phase == SessionPhase.Fighting) SkipFight(); if (session.Phase == SessionPhase.FightOver) session.NextRound(); }
                Render();
                yield return new WaitForSeconds(1.5f);
                yield return Shot(dir, "tut-strategy-result");
                NewGameClicked();
                yourFaction = "Mages"; aiChoice = "Medium"; Render();
                yield return new WaitForSeconds(0.3f);
                yield return Shot(dir, "tut-setup-locks");
                TryPlay(false, () => { });
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "tut-gate-mages");
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoTutorial") >= 0) StartTutorial(Tutorials.Basics);
            else session.StartGame(yourFaction, opponentChoice, 7, opponent: MakeOpponent(), yourHero: fi >= 0 && fi + 3 < demoArgs.Length && !demoArgs[fi + 3].StartsWith("-") ? demoArgs[fi + 3] : null);
            if (session.Game.ActiveModifier != null) { modifierSeenRound = session.Round; Render(); }
            int late = Array.IndexOf(demoArgs, "-hommageDemoLate");   // optional: jump to a late fight (round N) and stop there
            if (late >= 0 && late + 1 < demoArgs.Length && int.TryParse(demoArgs[late + 1], out int lateRound))
            {
                PlayOn(lateRound - 1);
                if (session.Phase == SessionPhase.Buying) { session.AutoBuy(); session.EndTurn(); }
                for (int k = 0; k < 3; k++)
                {
                    for (int i = 0; i < 3 && session.Phase == SessionPhase.Fighting; i++)
                    {
                        session.StepFight();
                        while (fightView != null && fightView.Busy) yield return null;
                    }
                    yield return new WaitForSeconds(0.4f);
                    yield return Shot(dir, $"fight-late-{k}");
                }
                var tileHover = FindObjectsByType<UnitCardHover>(FindObjectsSortMode.None).FirstOrDefault();
                if (tileHover != null) { tileHover.OnPointerEnter(null); yield return Shot(dir, "fight-late-tile-hold"); Tooltip.Hide(); }
                Application.Quit();
                yield break;
            }
            int uiDemo = Array.IndexOf(demoArgs, "-hommageDemoUI");   // 29 Dec: UI iteration shots (crowded Narrow Pass, animation frames, fight over, replay)
            if (uiDemo >= 0)
            {
                int uiRound = uiDemo + 1 < demoArgs.Length && int.TryParse(demoArgs[uiDemo + 1], out int ur) ? ur : 12;
                heroWasRandom = true; heroIntro = true; Render();   // the "vs" card: sliding in, the VS landing, settled
                yield return new WaitForSeconds(0.14f);
                yield return Shot(dir, "ui-vs-a");
                yield return new WaitForSeconds(0.38f);
                yield return Shot(dir, "ui-vs-b");
                yield return new WaitForSeconds(0.6f);
                yield return Shot(dir, "ui-vs-c");
                if (Array.IndexOf(demoArgs, "-hommageDemoVsOnly") >= 0) { Application.Quit(); yield break; }
                heroIntro = false;
                PlayOn(uiRound - 1);
                if (session.Phase == SessionPhase.Buying) { session.AutoBuy(); session.EndTurn(); }
                modifierSeenRound = session.Round;
                demoBattlefield = "Narrow Pass";
                fightView = null; Render();
                yield return new WaitForSeconds(1.6f);
                yield return Shot(dir, "ui-pass-start");
                for (int k = 0; k < 2; k++)
                {
                    for (int i = 0; i < 2 && session.Phase == SessionPhase.Fighting; i++)
                    {
                        session.StepFight();
                        while (fightView != null && fightView.Busy) yield return null;
                    }
                    yield return new WaitForSeconds(0.4f);
                    yield return Shot(dir, $"ui-pass-step{k}");
                }
                if (session.Phase == SessionPhase.Fighting)   // one activation caught mid-animation
                {
                    session.StepFight();
                    yield return new WaitForSeconds(0.12f);
                    yield return Shot(dir, "ui-anim-a");
                    yield return new WaitForSeconds(0.18f);
                    yield return Shot(dir, "ui-anim-b");
                    yield return new WaitForSeconds(0.25f);
                    yield return Shot(dir, "ui-anim-c");
                    while (fightView != null && fightView.Busy) yield return null;
                }
                for (int i = 0; i < 80 && session.Phase == SessionPhase.Fighting && !session.Fight.Sides.Any(sd => sd.Queue.Count >= 5); i++)
                {
                    session.StepFight();
                    while (fightView != null && fightView.Busy) yield return null;
                }
                yield return new WaitForSeconds(0.6f);
                yield return Shot(dir, "ui-pass-crowded");
                var passBadge = FindObjectsByType<KeywordHover>(FindObjectsSortMode.None).FirstOrDefault(h => h.name.StartsWith("Pass badge") && h.gameObject.activeInHierarchy);
                if (passBadge != null) { passBadge.OnPointerEnter(null); yield return Shot(dir, "ui-pass-badge-hold"); Tooltip.Hide(); }
                SkipFight();
                while (fightView != null && fightView.Busy) yield return null;
                yield return new WaitForSeconds(0.3f);
                yield return Shot(dir, "ui-fight-over-banner");
                yield return new WaitForSeconds(1.6f);
                yield return Shot(dir, "ui-fight-over");
                if (session.CanReplayFight)
                {
                    StartReplay();
                    autoPlay = false;
                    for (int i = 0; i < 3 && Replaying; i++)
                    {
                        StepShown();
                        while (fightView != null && fightView.Busy) yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    yield return Shot(dir, "ui-replay");
                    while (Replaying) replay.Step();
                    Render();
                    while (fightView != null && fightView.Busy) yield return null;
                    yield return new WaitForSeconds(1.6f);
                    yield return Shot(dir, "ui-replay-over");
                }
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoEconomy") >= 0)
            {
                heroIntro = false;
                foreach (var faction in new[] { "Humans", "Elves", "Undead", "Orcs", "Mages" })
                {
                    session.StartGame(faction, faction == "Orcs" ? "Elves" : "Orcs", 11, opponent: MakeOpponent());
                    PlayOn(5);
                    var me = session.Player(session.Me);
                    var e = Extras.EconomyFor(faction);
                    for (int k = 0; k < 6 && !me.HasExtra(e.Name); k++)
                    {
                        if (session.CanApply(TurnAction.BuildExtra(e.Name))) session.Apply(TurnAction.BuildExtra(e.Name));
                        else PlayOn(session.Round);
                    }
                    modifierSeenRound = campSeenRound = merchantSeenRound = sellSeenRound = session.Round;
                    OpenBuilding(() => (e.Name, e.Description, me.HasExtra(e.Name) ? null : TurnAction.BuildExtra(e.Name), "Build", "Built", BuildingArt(me.Faction.Name, e.Name)), e.Name);
                    yield return new WaitForSeconds(0.4f);
                    yield return Shot(dir, "economy-window-" + faction.ToLowerInvariant());
                    var use = faction == "Humans" ? TurnAction.Loan() : faction == "Elves" ? TurnAction.Deposit(System.Math.Min(5, System.Math.Max(1, me.Gold)))
                        : faction == "Mages" ? TurnAction.Invest(System.Math.Max(1, me.Gold / 2)) : null;
                    if (use != null && session.CanApply(use))
                    {
                        session.Apply(use);
                        Render();
                        yield return new WaitForSeconds(0.4f);
                        yield return Shot(dir, "economy-used-" + faction.ToLowerInvariant());
                    }
                    buildingInfo = null;
                    Render();
                    yield return new WaitForSeconds(0.4f);
                    yield return Shot(dir, "economy-build-" + faction.ToLowerInvariant());
                }
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoWorkshop") >= 0)   // 30 Dec: machines bought again, Undo, the Catapult card
            {
                heroIntro = false;
                session.StartGame("Humans", "Orcs", 21, opponent: MakeOpponent());
                PlayOn(5);
                var me = session.Player(session.Me);
                for (int k = 0; k < 8 && !me.HasExtra(Extras.Workshop); k++)
                {
                    if (session.CanApply(TurnAction.BuildExtra(Extras.Workshop))) session.Apply(TurnAction.BuildExtra(Extras.Workshop));
                    else PlayOn(session.Round);
                }
                for (int k = 0; k < 3; k++) if (session.CanApply(TurnAction.BuildExtra(Extras.Catapult))) session.Apply(TurnAction.BuildExtra(Extras.Catapult));
                modifierSeenRound = campSeenRound = merchantSeenRound = sellSeenRound = session.Round;
                recruitAll = true; recruitAllBuyableOnly = false; recruitAllScroll = 0; Render();
                yield return new WaitForSeconds(0.4f);
                yield return Shot(dir, "workshop-recruit");
                recruitAll = false; Render();
                yield return new WaitForSeconds(0.4f);
                yield return Shot(dir, "workshop-shop-undo");
                session.Undo(); Render();
                yield return new WaitForSeconds(0.4f);
                yield return Shot(dir, "workshop-after-undo");
                session.EndTurn();
                modifierSeenRound = session.Round;
                fightView = null; Render();
                yield return new WaitForSeconds(1.2f);
                int shots = 0;
                for (int guard = 0; session.Phase == SessionPhase.Fighting && shots < 3 && guard < 200; guard++)
                {
                    session.StepFight();
                    bool fired = session.LastStepEvents.Any(e => e.Type == FightEventType.Spent);
                    if (fired) { yield return new WaitForSeconds(0.5f); yield return Shot(dir, $"workshop-catapult-{shots}a"); }
                    while (fightView != null && fightView.Busy) yield return null;
                    if (fired) { yield return Shot(dir, $"workshop-catapult-{shots}b"); shots++; }
                }
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoExtras") >= 0)
            {
                heroIntro = false;
                foreach (var (faction, building) in new[] { ("Orcs", Extras.PotionTent), ("Humans", Extras.Workshop) })
                {
                    session.StartGame(faction, "Elves", 11, opponent: MakeOpponent());
                    PlayOn(4);
                    var me = session.Player(session.Me);
                    for (int k = 0; k < 6 && !me.HasExtra(building); k++)
                    {
                        if (session.CanApply(TurnAction.BuildExtra(building))) session.Apply(TurnAction.BuildExtra(building));
                        else PlayOn(session.Round);
                    }
                    modifierSeenRound = campSeenRound = merchantSeenRound = sellSeenRound = session.Round;
                    var e = Extras.Named(building);
                    OpenBuilding(() => (e.Name, e.Description, me.HasExtra(e.Name) ? null : TurnAction.BuildExtra(e.Name), "Build", "Built", BuildingArt(me.Faction.Name, e.Name)), e.Name);
                    yield return new WaitForSeconds(0.4f);
                    yield return Shot(dir, "extras-window-" + faction.ToLowerInvariant());
                    buildingInfo = null;
                    recruitAll = true; recruitAllBuyableOnly = false; recruitAllScroll = 0; Render();
                    yield return new WaitForSeconds(0.4f);
                    yield return Shot(dir, "extras-recruit-" + faction.ToLowerInvariant());
                    recruitAll = false;
                    yield return Shot(dir, "extras-build-" + faction.ToLowerInvariant());
                    Render();
                }
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoBattlefields") >= 0)
            {
                heroIntro = false;
                PlayOn(7);
                if (session.Phase == SessionPhase.Buying) { session.AutoBuy(); session.EndTurn(); }
                for (int i = 0; i < 12 && session.Phase == SessionPhase.Fighting; i++)
                {
                    session.StepFight();
                    while (fightView != null && fightView.Busy) yield return null;
                }
                foreach (var name in new[] { "Plains" }.Concat(Battlefields.All.Select(b => b.Name)))
                {
                    demoBattlefield = name;
                    fightView = null; Render();
                    yield return new WaitForSeconds(1.2f);
                    yield return Shot(dir, "battlefield-" + name.Replace(' ', '-').ToLowerInvariant());
                }
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoAlmanac") >= 0)   // 30 Dec evening: the Inferno page and the keyword list
            {
                heroIntro = false; Render();
                var pages = new[] { ("Inferno", 1f, "inferno-1"), ("Inferno", 0.5f, "inferno-2"), ("Inferno", 0.12f, "inferno-3"), ("Inferno", 0f, "inferno-4"),
                    ("Humans", 0f, "humans-end"), ("Mages", 0f, "mages-end"), ("Undead", 0f, "undead-end"),
                    ("Keywords", 1f, "keywords-1"), ("Keywords", 0.6f, "keywords-2"), ("Keywords", 0.3f, "keywords-3"), ("Keywords", 0f, "keywords-4") };
                foreach (var (tab, scroll, tag) in pages)
                {
                    almanac = true; almanacTab = tab; almanacArea = null; almanacScroll = 1; Render();
                    yield return null;   // the page is laid out: now scroll it
                    var sr = almanacArea != null ? almanacArea.GetComponent<ScrollRect>() : null;
                    if (sr != null) { Canvas.ForceUpdateCanvases(); sr.verticalNormalizedPosition = scroll; }
                    yield return new WaitForSeconds(0.5f);
                    yield return Shot(dir, "almanac-" + tag);
                }
                Application.Quit();
                yield break;
            }
            if (demoNew)
            {
                yield return new WaitForSeconds(0.4f);
                yield return Shot(dir, "new-hero-intro");
                heroIntro = false; modifierSeenRound = session.Round; Render();
                yield return Shot(dir, "new-build");
                tierWindow = 1; Render();
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "new-tier-window");
                session.Apply(TurnAction.Build(1)); Render();
                yield return new WaitForSeconds(0.2f);
                yield return Shot(dir, "new-tier-window-built");
                tierWindow = 0;
                var me = session.Player(session.Me);
                OpenBuilding(() => (FactionBuildings.Name(me.Faction, 1), "Faction building: " + FactionBuildings.Describe(me.Faction, 1),
                    me.HasFactionBuilding(1) ? null : TurnAction.BuildFaction(1), "Build", "Built", BuildingArt(me.Faction.Name, "Pairing I")));
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "new-building-window");
                buildingInfo = null;
                foreach (var tab in new[] { "Humans", "Mages", "Mercenaries", "Keywords" })
                {
                    almanac = true; almanacTab = tab; almanacScroll = 1; Render();
                    yield return new WaitForSeconds(0.35f);
                    yield return Shot(dir, "new-almanac-" + tab.ToLowerInvariant());
                }
                almanac = false; Render();
                PlayOn(4);
                if (session.Phase == SessionPhase.Buying) { session.AutoBuy(); session.EndTurn(); }
                for (int i = 0; i < 4 && session.Phase == SessionPhase.Fighting; i++)
                {
                    session.StepFight();
                    while (fightView != null && fightView.Busy) yield return null;
                }
                var cardHover = FindObjectsByType<UnitCardHover>(FindObjectsSortMode.None).FirstOrDefault(h => h.GetComponentInParent<FightView>() != null);
                if (cardHover != null) { cardHover.OnPointerEnter(null); yield return Shot(dir, "new-fight-card-hold"); Tooltip.Hide(); }
                SkipFight();
                while (fightView != null && fightView.Busy) yield return null;
                yield return new WaitForSeconds(1.5f);
                yield return Shot(dir, "new-fight-over");
                StartReplay();
                autoPlay = false;
                for (int i = 0; i < 3 && Replaying; i++)
                {
                    StepShown();
                    while (fightView != null && fightView.Busy) yield return null;
                }
                yield return new WaitForSeconds(0.3f);
                yield return Shot(dir, "new-replay");
                while (Replaying) replay.Step();
                Render();
                while (fightView != null && fightView.Busy) yield return null;
                yield return new WaitForSeconds(1.5f);
                yield return Shot(dir, "new-replay-over");
                Application.Quit();
                yield break;
            }
            if (Array.IndexOf(demoArgs, "-hommageDemoSell") >= 0)   // optional: play on to the first selling day, show it, sell one unit
            {
                for (int r = 0; r < 40 && session.Phase != SessionPhase.GameOver; r++)
                {
                    var me = session.Player(session.Me);
                    if (session.Phase == SessionPhase.Buying && me.Selling != SellEvent.None && me.Army.Count > 0) break;
                    PlayOn(session.Round);
                }
                modifierSeenRound = 0; sellSeenRound = 0; Render();
                yield return new WaitForSeconds(0.5f);
                yield return Shot(dir, "sell-popup");
                var cheapest = session.Player(session.Me).Army.OrderBy(u => u.TierRank).FirstOrDefault();
                if (cheapest != null && session.Apply(TurnAction.Sell(cheapest))) { sellSeenRound = modifierSeenRound = session.Round; Render(); yield return new WaitForSeconds(0.35f); yield return Shot(dir, "sell-after"); }
                sellSeenRound = modifierSeenRound = session.Round; calendarPopup = true; Render();
                yield return new WaitForSeconds(0.35f);
                yield return Shot(dir, "calendar");
                Application.Quit();
                yield break;
            }
            yield return Shot(dir, "buy-round1");
            recruitAll = true; recruitAllBuyableOnly = false; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "recruit-round1");
            recruitAll = false; recruitAllBuyableOnly = true; Render();
            if (session.Apply(TurnAction.Build(2))) { Render(); yield return Shot(dir, "buy-round1-built-t2"); }   // the bank's green +1
            var pairHover = FindObjectsByType<UnitPairHover>(FindObjectsSortMode.None).FirstOrDefault();
            if (pairHover != null) { pairHover.OnPointerEnter(null); yield return Shot(dir, "tier-hover"); Tooltip.Hide(); }
            armyPopup = 1; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "army-yours");
            armyPopup = 2; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "army-theirs");
            armyPopup = 0; gameMenu = true; Render();
            yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "menu");
            gameMenu = false; Render();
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
            if (session.Phase == SessionPhase.Buying && session.Player(session.Me).CampOffer != null)
            {
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "camp-round2");
                var merc = session.Player(session.Me).CampOffer.OrderBy(m => m.Cost).First();
                session.Apply(TurnAction.Hire(merc));
                campSeenRound = session.Round; Render();
                yield return Shot(dir, "buy-round2-hired");
            }
            PlayOn(3);
            if (session.Phase == SessionPhase.Buying && session.Player(session.Me).PendingOffer != null)
            {
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "item-offer-round4");
                session.ChooseItem(0);
            }
            PlayOn(5);
            if (session.Phase == SessionPhase.Buying && session.Player(session.Me).MerchantOffer != null)
            {
                yield return new WaitForSeconds(0.35f);
            yield return Shot(dir, "merchant-round6");
                merchantSeenRound = session.Round;
                foreach (var e in Extras.For(session.Player(session.Me).Faction.Name, session.Game.Rules)) session.Apply(TurnAction.BuildExtra(e.Name));
                if (session.Game.ActiveModifier != null) modifierSeenRound = session.Round;
                Render();
                yield return Shot(dir, "buy-round6-extras");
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
