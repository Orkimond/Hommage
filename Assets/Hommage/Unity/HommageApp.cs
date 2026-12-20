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

        [Tooltip("Seconds between activations when auto-playing a fight")]
        public float autoPlayDelay = 0.55f;

        static readonly string[] Factions = { "Humans", "Elves", "Orcs", "Undead" };

        static readonly Dictionary<string, string> Blurb = new Dictionary<string, string>
        {
            ["Humans"] = "Spears, shields, armour\nand healing priests",
            ["Elves"] = "Cheap early units,\nflyers and dragons",
            ["Orcs"] = "Heavy hitters, riders\nand cleaving trolls",
            ["Undead"] = "Endless hordes,\nreviving liches and reapers",
        };

        GameSession session;
        RectTransform topBar, body;
        string yourFaction = "Humans";
        string opponentChoice = "Orcs";
        string aiChoice = "Value AI";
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
            valueTable = LoadValues(data);
            session = new GameSession(data);
            session.Changed += Render;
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
            if (string.IsNullOrEmpty(json)) return ValueTable.Default(data);
            try { return ValueTable.FromJson(json); }
            catch (Exception e)
            {
                Debug.LogWarning("[Hommage] ai-values.json could not be read, using starting values: " + e.Message);
                return ValueTable.Default(data);
            }
        }

        IPlayerController MakeOpponent() => aiChoice == "Value AI" ? (IPlayerController)new ValueAI(valueTable) : new TrivialAI();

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
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900);
            scaler.matchWidthOrHeight = 0.5f;

            Ui.Stretch(Ui.Box(canvasGo.transform, Ui.Page, "Background").rectTransform);
            topBar = Ui.Box(canvasGo.transform, Ui.Panel, "Top bar").rectTransform;
            topBar.anchorMin = new Vector2(0, 1);
            topBar.anchorMax = Vector2.one;
            topBar.pivot = new Vector2(0.5f, 1);
            topBar.offsetMin = new Vector2(0, -64);
            topBar.offsetMax = Vector2.zero;
            body = Ui.Node("Body", canvasGo.transform);
            Ui.Stretch(body, 0, 64, 0, 0);
            Tooltip.Create(canvasGo.GetComponent<Canvas>());
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame && session.Phase == SessionPhase.Fighting) { autoPlay = false; session.StepFight(); }
                if (kb.pKey.wasPressedThisFrame && session.Phase == SessionPhase.Fighting) ToggleAutoPlay();
                if (kb.sKey.wasPressedThisFrame && session.Phase == SessionPhase.Fighting) { autoPlay = false; session.SkipFight(); }
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Continue();
            }

            if (!autoPlay) return;
            if (session.Phase != SessionPhase.Fighting) { autoPlay = false; Render(); return; }
            autoTimer += Time.deltaTime;
            if (autoTimer < autoPlayDelay) return;
            autoTimer = 0;
            session.StepFight();
        }

        void Continue()
        {
            if (session.Phase == SessionPhase.Buying) session.EndTurn();
            else if (session.Phase == SessionPhase.FightOver) session.NextRound();
        }

        void ToggleAutoPlay()
        {
            autoPlay = !autoPlay;
            autoTimer = autoPlayDelay; // first step right away
            Render();
        }

        void StartGame()
        {
            string opponent = opponentChoice == "Random" ? Factions[UnityEngine.Random.Range(0, Factions.Length)] : opponentChoice;
            autoPlay = false;
            session.StartGame(yourFaction, opponent, (ulong)DateTime.Now.Ticks, opponent: MakeOpponent());
        }

        // ------------------------------------------------------------ drawing

        void Render()
        {
            Tooltip.Hide();
            Ui.Clear(topBar);
            Ui.Clear(body);
            RenderTopBar();
            switch (session.Phase)
            {
                case SessionPhase.Setup: RenderSetup(); break;
                case SessionPhase.Buying: RenderBuy(); break;
                default: RenderFight(); break;
            }
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        static string Stat(string label, string value) =>
            $"<size=12><color={Ui.MutedHex}>{label}</color></size>\n<b>{value}</b>";

        void RenderTopBar()
        {
            var row = Ui.Row(topBar, 28, 0, "Top row");
            Ui.Stretch((RectTransform)row.transform, 22, 6, 16, 6);
            Ui.Layout(Ui.Label(row.transform, "HOMMAGE", 26, Ui.Accent, style: FontStyle.Bold), prefW: 160);
            if (session.Game == null)
            {
                Ui.Layout(Ui.Label(row.transform, "Auto-battler prototype · you against an AI", 16, Ui.Muted), flexW: 1);
                return;
            }
            var you = session.Player(GameSession.You);
            var opp = session.Player(GameSession.Opponent);
            Ui.Layout(Ui.Label(row.transform, Stat("ROUND", session.Round.ToString()), 20), prefW: 70);
            Ui.Layout(Ui.Label(row.transform, Stat("YOU", $"<color={Ui.FactionHex(you.Faction.Name)}>{you.Faction.Name}</color>"), 20), prefW: 100);
            Ui.Layout(Ui.Label(row.transform, Stat("GOLD", you.Gold.ToString()), 20), prefW: 60);
            Ui.Layout(Ui.Label(row.transform, Stat("POINTS", $"{you.Points} / {session.Game.Rules.PointsToWin}"), 20), prefW: 80);
            Ui.Layout(Ui.Label(row.transform, Stat("ARMY", you.Army.Count.ToString()), 20), prefW: 60);
            Ui.Spacer(row.transform, flexW: 1);
            Ui.Layout(Ui.Label(row.transform, Stat("OPPONENT · " + session.OpponentController.Name.ToUpperInvariant(), $"<color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color>"), 20), prefW: 150);
            Ui.Layout(Ui.Label(row.transform, Stat("POINTS", opp.Points.ToString()), 20), prefW: 64);
            Ui.Layout(Ui.Label(row.transform, Stat("ARMY", opp.Army.Count.ToString()), 20), prefW: 54);
            Ui.Layout(Ui.Btn(row.transform, "New game", () => { autoPlay = false; session.Reset(); }, size: 15), prefW: 120, prefH: 40);
        }

        // ------------------------------------------------------------ setup

        void RenderSetup()
        {
            var panel = Ui.Box(body, Ui.Panel, "Setup");
            var r = panel.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(1000, 740);
            var col = Ui.Column(panel.transform, 16, 36);
            Ui.Stretch((RectTransform)col.transform);

            Ui.Label(col.transform, "Choose your faction", 30, style: FontStyle.Bold);
            var mine = Ui.Row(col.transform, 16);
            Ui.Layout(mine, prefH: 120);
            foreach (var f in Factions)
            {
                string faction = f;
                FactionButton(mine.transform, faction, Blurb[faction], yourFaction == faction, () => { yourFaction = faction; Render(); });
            }

            Ui.Label(col.transform, "Opponent", 22, style: FontStyle.Bold);
            var theirs = Ui.Row(col.transform, 16);
            Ui.Layout(theirs, prefH: 60);
            foreach (var f in Factions.Concat(new[] { "Random" }))
            {
                string faction = f;
                bool selected = opponentChoice == faction;
                var b = Ui.Btn(theirs.transform, faction, () => { opponentChoice = faction; Render(); },
                    selected ? (faction == "Random" ? Ui.Accent : Ui.FactionColor(faction)) : Ui.Raised, 18);
                Ui.Layout(b, prefW: 215, flexH: 1);
            }

            var ais = Ui.Row(col.transform, 16);
            Ui.Layout(ais, prefH: 52);
            foreach (var ai in new[] { "Value AI", "Trivial AI" })
            {
                string choice = ai;
                string label = ai == "Value AI" ? "<b>Value AI</b>  <size=13>weighs every purchase</size>" : "<b>Trivial AI</b>  <size=13>simple fixed rules</size>";
                var b = Ui.Btn(ais.transform, label, () => { aiChoice = choice; Render(); }, aiChoice == choice ? Ui.Accent : Ui.Raised, 17);
                if (aiChoice == choice) b.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
                Ui.Layout(b, prefW: 446, flexH: 1);
            }

            Ui.Label(col.transform,
                $"First to 10 points wins. You start with 10 gold and your Tier 1 building. From round 2 both players get the same random income, {new GameRules().RandomIncomeMin:0.##}–{new GameRules().RandomIncomeMax:0.##} × the round number.\n" +
                "Every unit you own fights every round. Build a tier's building to unlock its unit; the upgrade building unlocks the upgraded unit.\n" +
                "Keys: <b>Enter</b> end turn / next round · <b>Space</b> step the fight · <b>P</b> auto-play · <b>S</b> skip.",
                15, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            var start = Ui.Btn(col.transform, "Start game", StartGame, Ui.Accent, 22);
            Ui.Layout(start, prefH: 58);
            start.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
        }

        void FactionButton(Transform parent, string faction, string blurb, bool selected, UnityEngine.Events.UnityAction onClick)
        {
            var b = Ui.Btn(parent, $"<size=24><b>{faction}</b></size>\n<size=14>{blurb}</size>", onClick,
                selected ? Ui.FactionColor(faction) : Ui.Raised, 18);
            Ui.Layout(b, flexW: 1, flexH: 1);
        }

        // ------------------------------------------------------------ buy phase

        void RenderBuy()
        {
            var you = session.Player(GameSession.You);

            var shop = Ui.Node("Shop", body);
            Ui.Place(shop, 0, 0, 0.69f, 1, 16, 16, 8, 14);
            var col = Ui.Column(shop, 8);
            Ui.Stretch((RectTransform)col.transform);
            Ui.Label(col.transform,
                $"<b>Buy phase</b>  <color={Ui.MutedHex}><size=15>Buildings unlock units. Each tier's pool is shared by its base and upgraded unit.</size></color>", 22);
            foreach (var line in you.Faction.Lines) TierRow(col.transform, you, line);
            if (you.Rules.UseFactionBuildings) FactionBuildingRow(col.transform, you);

            var side = Ui.Box(body, Ui.Panel, "Side");
            Ui.Place(side.rectTransform, 0.69f, 0, 1, 1, 8, 16, 16, 16);
            var sc = Ui.Column(side.transform, 8, 18);
            Ui.Stretch((RectTransform)sc.transform);

            Ui.Label(sc.transform, "Your army", 20, style: FontStyle.Bold);
            Ui.Label(sc.transform, you.Army.Count == 0 ? "No units yet: everything you own fights." : $"{you.Army.Count} units · worth {you.ArmyValue} gold", 14, Ui.Muted);
            Ui.Label(sc.transform, ArmyList(you.Army), 15);

            var opp = session.Player(GameSession.Opponent);
            Ui.Label(sc.transform, $"Opponent · <color={Ui.FactionHex(opp.Faction.Name)}>{opp.Faction.Name}</color>", 20, style: FontStyle.Bold);
            var last = session.LastRound;
            Ui.Label(sc.transform, last == null ? "You haven't fought yet." : $"Army in round {last.Round}'s fight:", 14, Ui.Muted);
            if (last != null) Ui.Label(sc.transform, ArmyList(last.Armies[GameSession.Opponent]), 15);

            var taken = session.TakenThisTurn;
            if (taken.Count > 0)
            {
                Ui.Label(sc.transform, "This turn", 17, style: FontStyle.Bold);
                Ui.Label(sc.transform, string.Join("\n", taken.Select(a => "· " + GameSession.Describe(a))), 14, Ui.Muted);
            }

            Ui.Spacer(sc.transform, flexH: 1);
            if (!string.IsNullOrEmpty(session.Message)) Ui.Label(sc.transform, session.Message, 15, Ui.Accent);
            Ui.Layout(Ui.Btn(sc.transform, "Auto-buy (AI suggestion)", () => session.AutoBuy(), size: 16), prefH: 42);
            var end = Ui.Btn(sc.transform, "End turn  ·  Enter", session.EndTurn, Ui.Accent, 20);
            end.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(end, prefH: 54);
        }

        static string ArmyList(IReadOnlyList<UnitDef> army)
        {
            if (army.Count == 0) return "—";
            return string.Join("\n", army.GroupBy(u => u)
                .OrderByDescending(g => g.Key.TierRank)
                .Select(g => $"{g.Count()}× {g.Key.Name}  <color={Ui.MutedHex}><size=13>{g.Key.Attack}/{g.Key.Health}{(g.Key.Keywords.Count > 0 ? " · " + string.Join(", ", g.Key.Keywords) : "")}</size></color>"));
        }

        void TierRow(Transform parent, PlayerState you, UnitLine line)
        {
            int t = line.Tier;
            bool built = you.HasBuilding(t);
            var bg = Ui.Box(parent, Ui.Panel, "Tier " + t);
            Ui.Layout(bg, prefH: 146);
            var row = Ui.Row(bg.transform, 8, 8);
            Ui.Stretch((RectTransform)row.transform);

            string tag = built
                ? $"<size=26><b>T{t}</b></size>\n<size=13>pool {you.Pool(t)}</size>\n<size=11><color={Ui.MutedHex}>+1 every {t + 1}\nrounds</color></size>"
                : $"<size=26><b>T{t}</b></size>\n<size=12><color={Ui.MutedHex}>not built</color></size>";
            Ui.Layout(Ui.Label(row.transform, tag, 16, built ? Ui.Ink : Ui.Muted, TextAnchor.MiddleCenter), prefW: 78);
            UnitCell(row.transform, you, line, false);
            UnitCell(row.transform, you, line, true);
        }

        void UnitCell(Transform parent, PlayerState you, UnitLine line, bool upgrade)
        {
            var u = upgrade ? line.Upgrade : line.Base;
            int t = line.Tier;
            bool unlocked = upgrade ? you.HasUpgradeBuilding(t) : you.HasBuilding(t);
            var cell = Ui.Box(parent, unlocked ? Color.Lerp(Ui.Panel2, Ui.FactionColor(u.Faction), 0.10f) : Ui.Panel2, u.Name);
            Ui.Layout(cell, flexW: 1);
            var row = Ui.Row(cell.transform, 8, 4);
            row.childForceExpandHeight = false;
            row.childAlignment = TextAnchor.MiddleLeft;
            Ui.Stretch((RectTransform)row.transform);
            CardView.Build(row.transform, u, null, 112, 130, unlocked ? Ui.Border : Ui.Panel);

            var col = Ui.Column(row.transform, 4, 2);
            Ui.Layout(col, flexW: 1, prefH: 130);
            int owned = you.Count(u);
            Ui.Label(col.transform, (unlocked ? "" : $"<color={Ui.MutedHex}>Locked · </color>") +
                                    (owned > 0 ? $"<color={Ui.AccentHex}>You own {owned}</color>" : $"<color={Ui.MutedHex}>None owned</color>"), 14);
            Ui.Spacer(col.transform, flexH: 1);
            if (!unlocked)
            {
                var a = upgrade ? TurnAction.BuildUpgrade(t) : TurnAction.Build(t);
                ActionButton(col.transform, $"Build {(upgrade ? $"T{t}.5" : $"T{t}")} · {you.CostOf(a)}g", a);
            }
            else
            {
                ActionButton(col.transform, $"Buy · {u.Cost}g", TurnAction.Buy(u));
                if (upgrade && you.Count(line.Base) > 0)
                    ActionButton(col.transform, $"Upgrade a {line.Base.Name} · {line.UpgradeCost}g", TurnAction.Upgrade(line.Base));
            }
        }
        /// <summary>Pairing I, Pairing II and the faction's unique building.</summary>
        void FactionBuildingRow(Transform parent, PlayerState you)
        {
            var bg = Ui.Box(parent, Ui.Panel, "Faction buildings");
            Ui.Layout(bg, prefH: 96);
            var row = Ui.Row(bg.transform, 8, 8);
            Ui.Stretch((RectTransform)row.transform);
            Ui.Layout(Ui.Label(row.transform, "<size=15><b>Faction\nbuildings</b></size>", 15, Ui.Ink, TextAnchor.MiddleCenter), prefW: 78);
            for (int k = 1; k <= FactionBuildings.Count; k++)
            {
                bool built = you.HasFactionBuilding(k);
                var cell = Ui.Box(row.transform, built ? Color.Lerp(Ui.Panel2, Ui.FactionColor(you.Faction.Name), 0.15f) : Ui.Panel2, "B" + k);
                Ui.Layout(cell, flexW: 1);
                var col = Ui.Column(cell.transform, 4, 6);
                Ui.Stretch((RectTransform)col.transform);
                Ui.Label(col.transform, $"<b>{FactionBuildings.Name(you.Faction, k)}</b>  <color={Ui.MutedHex}><size=13>{FactionBuildings.Describe(you.Faction, k)}</size></color>", 15);
                if (built) Ui.Label(col.transform, $"<color={Ui.AccentHex}>Built</color>", 14);
                else ActionButton(col.transform, $"Build · {you.CostOf(TurnAction.BuildFaction(k))}g", TurnAction.BuildFaction(k));
            }
        }

        void ActionButton(Transform parent, string label, TurnAction action)
        {
            bool ok = session.CanApply(action);
            var b = Ui.Btn(parent, label, () => session.Apply(action), ok ? Ui.Raised : Ui.Panel, 14, dim: !ok);
            Ui.Layout(b, flexW: 1, prefH: 32);
        }

        // ------------------------------------------------------------ fight

        sealed class Highlight
        {
            public FightUnit Actor;
            public readonly HashSet<FightUnit> Hit = new HashSet<FightUnit>();
            public readonly HashSet<FightUnit> Healed = new HashSet<FightUnit>();
        }

        Highlight Highlights()
        {
            var h = new Highlight();
            foreach (var e in session.LastStepEvents)
            {
                switch (e.Type)
                {
                    case FightEventType.Played:
                    case FightEventType.Rotated: h.Actor = e.Actor; break;
                    case FightEventType.Attack:
                    case FightEventType.Cleave:
                    case FightEventType.SpearStrike: h.Hit.Add(e.Target); break;
                    case FightEventType.Heal: h.Healed.Add(e.Target); break;
                }
            }
            return h;
        }

        void RenderFight()
        {
            var f = session.Fight;
            if (f == null) return;
            var hl = Highlights();

            var top = Ui.Node("Opponent lane", body);
            Ui.Place(top, 0, 0.61f, 1, 1, 16, 6, 16, 14);
            var mid = Ui.Node("Middle", body);
            Ui.Place(mid, 0, 0.37f, 1, 0.61f, 16, 6, 16, 6);
            var bottom = Ui.Node("Your lane", body);
            Ui.Place(bottom, 0, 0, 1, 0.37f, 16, 14, 16, 6);

            var opp = session.Player(GameSession.Opponent);
            var you = session.Player(GameSession.You);
            Lane(top, f.B, "Opponent", opp.Faction.Name, hl);
            Lane(bottom, f.A, "You", you.Faction.Name, hl);
            Middle(mid, f);
        }

        void Lane(RectTransform area, FightSide side, string who, string faction, Highlight hl)
        {
            var bg = Ui.Box(area, Ui.Panel, who);
            Ui.Stretch(bg.rectTransform);

            string shield = side.SetAsideShield != null ? $" · Shield set aside: {side.SetAsideShield.Def.Name}" : "";
            var header = Ui.Label(bg.transform,
                $"<b>{who}</b> · <color={Ui.FactionHex(faction)}>{faction}</color>    <size=14><color={Ui.MutedHex}>deck {side.Deck.Count} · on the table {side.Queue.Count}{shield}</color></size>", 19);
            Ui.Place(header.rectTransform, 0, 1, 1, 1, 14, -36, 14, 6);

            var tableArea = Ui.Node("Table", bg.transform);
            Ui.Place(tableArea, 0, 0, 1, 1, 10, 10, 10, 42);
            tableArea.gameObject.AddComponent<RectMask2D>();
            var row = Ui.Row(tableArea, 8);
            row.childForceExpandHeight = false;
            Ui.Stretch((RectTransform)row.transform);

            var front = Ui.Label(row.transform, "FRONT", 12, Ui.Muted, TextAnchor.MiddleCenter, FontStyle.Bold);
            Ui.Layout(front, prefW: 54);

            int n = side.Queue.Count;
            if (n == 0)
            {
                Ui.Layout(Ui.Label(row.transform, side.Deck.Count > 0 ? "Nothing on the table yet" : "No units left", 16, Ui.Muted), flexW: 1);
                return;
            }
            const float available = 1600 - 32 - 20 - 62;
            float width = Mathf.Clamp(available / n - 8, 84, 156);
            int fits = Mathf.FloorToInt(available / (width + 8));
            int shown = n <= fits ? n : fits - 1;
            for (int i = 0; i < shown; i++) Card(row.transform, side.Queue[i], width, hl, side.Waiting == side.Queue[i]);
            if (shown < n)
            {
                var more = Ui.Box(row.transform, Ui.Panel2, "More");
                Ui.Layout(more, prefW: width);
                Ui.Stretch(Ui.Label(more.transform, $"+{n - shown}\nmore\n<size=11>(back)</size>", 16, Ui.Muted, TextAnchor.MiddleCenter).rectTransform);
            }
        }

        void Card(Transform parent, FightUnit u, float width, Highlight hl, bool waiting)
        {
            Color border = hl.Actor == u ? Ui.Accent : hl.Hit.Contains(u) ? Ui.Bad : hl.Healed.Contains(u) ? Ui.Good : Ui.Border;
            CardView.Build(parent, u.Def, u.Health, width, 196, border, waiting ? "WAITING" : u.Partner != null ? $"PAIR ×2 ({u.Partner.Health} hp under)" : null);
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
            var log = Ui.Box(area, Ui.Panel, "Log");
            Ui.Place(log.rectTransform, 0, 0, 0.62f, 1, 0, 0, 8, 0);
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

            var ctl = Ui.Box(area, Ui.Panel, "Controls");
            Ui.Place(ctl.rectTransform, 0.62f, 0, 1, 1, 8, 0, 0, 0);
            var col = Ui.Column(ctl.transform, 8, 16);
            Ui.Stretch((RectTransform)col.transform);

            var firstEvent = f.Events.FirstOrDefault(e => e.Type == FightEventType.Played);
            string first = firstEvent == null ? "" : firstEvent.Actor.Side == 0 ? " · you act first" : " · the opponent acts first";

            if (session.Phase == SessionPhase.Fighting)
            {
                Ui.Label(col.transform, $"<b>Fight · round {session.Round}</b>", 20);
                Ui.Label(col.transform, $"Activation {f.Activations}{first}", 14, Ui.Muted);
                Ui.Spacer(col.transform, flexH: 1);
                var buttons = Ui.Row(col.transform, 8);
                Ui.Layout(buttons, prefH: 46);
                Ui.Layout(Ui.Btn(buttons.transform, "Step · Space", () => { autoPlay = false; session.StepFight(); }, Ui.Raised, 15), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, autoPlay ? "Pause · P" : "Auto-play · P", ToggleAutoPlay, autoPlay ? Ui.Accent : Ui.Raised, 15), flexW: 1);
                Ui.Layout(Ui.Btn(buttons.transform, "Skip · S", () => { autoPlay = false; session.SkipFight(); }, Ui.Raised, 15), flexW: 1);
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
            Ui.Label(col.transform, $"<b>{headline}</b>", 26, colour);
            Ui.Label(col.transform, session.Message, 15, Ui.Ink);
            Ui.Label(col.transform, $"{r.Activations} activations · {ReasonText(r.Reason)}{first}", 13, Ui.Muted);
            Ui.Spacer(col.transform, flexH: 1);
            var next = gameOver
                ? Ui.Btn(col.transform, "New game", () => session.Reset(), Ui.Accent, 20)
                : Ui.Btn(col.transform, "Next round  ·  Enter", session.NextRound, Ui.Accent, 20);
            next.GetComponentInChildren<UnityEngine.UI.Text>().color = Ui.Page;
            Ui.Layout(next, prefH: 52);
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
                if (session.Phase == SessionPhase.Fighting) session.SkipFight();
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
            session.StartGame(yourFaction, opponentChoice, 7, opponent: MakeOpponent());
            yield return Shot(dir, "buy-round1");
            session.AutoBuy();
            yield return Shot(dir, "buy-round1-autobuy");
            session.EndTurn();
            for (int i = 0; i < 3 && session.Phase == SessionPhase.Fighting; i++) session.StepFight();
            yield return Shot(dir, "fight-round1-step3");
            session.SkipFight();
            yield return Shot(dir, "fight-round1-result");

            PlayOn(7);
            if (session.Phase == SessionPhase.Buying)
            {
                session.AutoBuy();
                yield return Shot(dir, "buy-round8");
                session.EndTurn();
                for (int i = 0; i < 9 && session.Phase == SessionPhase.Fighting; i++) session.StepFight();
                yield return Shot(dir, "fight-round8");
            }

            PlayOn(int.MaxValue);
            yield return Shot(dir, "game-over");
            Application.Quit();
        }
    }
}
