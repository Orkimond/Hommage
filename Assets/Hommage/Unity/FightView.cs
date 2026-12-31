using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Combat;
using UnityEngine;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>
    /// The animated fight table. Cards are kept between steps (one widget per unit on the table) and the fight's
    /// events are played back one at a time: cards come off the deck and flip onto the board, lift and glide when
    /// they move, lunge at their target; hit cards flash red with a floating damage number (and a shield with the
    /// amount armor blocked), healed cards flash green. The row slides smoothly as cards arrive, move and die.
    /// The fight model runs ahead; this view catches up, faster when many events are waiting.
    /// </summary>
    public sealed class FightView : MonoBehaviour
    {
        public const float CardW = 140, CardH = 196;
        const float Gap = 10;
        /// <summary>Phones held upright: the lanes are tall and narrow, so cards grow to fill them and the FRONT column narrows.</summary>
        static bool Upright => Ui.Mobile && Screen.height > Screen.width;
        static float FrontLabelW => Upright ? 26 : 58;

        public Fight Fight { get; private set; }
        /// <summary>True while events are still being played back.</summary>
        public bool Busy => playing || pending.Count > 0;
        /// <summary>Set before skipping a fight: the next catch-up jumps straight to the end.</summary>
        public bool SkipNext;
        /// <summary>
        /// The Narrow Pass battlefield (set before Init): in each lane a mountain wall stands behind the 3rd unit and the
        /// units beyond it stand in the mountains, out of reach of Ranged and Flying attackers.
        /// </summary>
        public bool NarrowPass;
        readonly RectTransform[] ridges = new RectTransform[2];
        /// <summary>Per lane: the middle of the gap after the 3rd unit (lane x) and the wall's width there.</summary>
        readonly float[] wallX = new float[2], wallW = new float[2];
        /// <summary>
        /// Per lane (user, 29 Dec): units waiting behind the mountain when there is no room to show them beyond it (phones held
        /// upright), counted on a badge with an arrow; hold it for their names.
        /// </summary>
        readonly int[] passCount = new int[2], passShown = new int[2];
        readonly RectTransform[] passBadges = new RectTransform[2];
        readonly UnityEngine.UI.Text[] passTexts = new UnityEngine.UI.Text[2];
        readonly KeywordHover[] passHovers = new KeywordHover[2];

        RectTransform layer, fx;
        readonly RectTransform[] tables = new RectTransform[2];
        readonly UnityEngine.UI.Text[] headers = new UnityEngine.UI.Text[2];
        readonly string[] headerText = new string[2];
        readonly string[] factions = new string[2];
        readonly string[] shieldAside = new string[2];
        readonly List<FightUnit>[] display = { new List<FightUnit>(), new List<FightUnit>() };
        readonly int[] deckCount = new int[2];
        readonly RectTransform[] decks = new RectTransform[2];
        readonly UnityEngine.UI.Text[] deckLabels = new UnityEngine.UI.Text[2];
        readonly Dictionary<FightUnit, Widget> widgets = new Dictionary<FightUnit, Widget>();
        readonly Dictionary<FightUnit, int> hpShown = new Dictionary<FightUnit, int>();
        readonly HashSet<FightUnit> waitingShown = new HashSet<FightUnit>();
        readonly Queue<FightEvent> pending = new Queue<FightEvent>();
        int seen;
        bool playing;
        FightUnit actor;

        /// <summary>Fast forward multiplies all animation speeds.</summary>
        public float SpeedBoost = 1;
        float Speed => SpeedBoost * (pending.Count > 30 ? 5f : pending.Count > 12 ? 2.5f : pending.Count > 5 ? 1.6f : 1f);

        sealed class Widget
        {
            public FightUnit Unit;
            public RectTransform Root, Lift, Content, Shadows;
            public Image Flash, Back;
            public CanvasGroup Group;
            /// <summary>Fades the card while it waits behind the Narrow Pass's mountain (apart from Group, which the animations use).</summary>
            public CanvasGroup Pass;
            public string Key;
            public bool Snap = true;
            /// <summary>Drawn as a compact tile (a unit behind the front card in a crowded lane).</summary>
            public bool Tile;
            /// <summary>Health shown last time (for the draining damage ghost).</summary>
            public int? LastHp;
        }

        // ------------------------------------------------------------ setup

        /// <param name="tableB">Opponent (side B) table area; <paramref name="tableA"/> is yours.</param>
        public void Init(Fight fight, RectTransform tableA, RectTransform tableB, UnityEngine.UI.Text headerA, UnityEngine.UI.Text headerB,
            string headerTextA, string headerTextB, string factionA, string factionB, RectTransform fxLayer)
        {
            Fight = fight;
            layer = (RectTransform)transform;
            fx = fxLayer;
            tables[0] = tableA; tables[1] = tableB;
            headers[0] = headerA; headers[1] = headerB;
            headerText[0] = headerTextA; headerText[1] = headerTextB;
            factions[0] = factionA; factions[1] = factionB;
            for (int s = 0; s < 2; s++) decks[s] = MakeDeck(s);
            if (NarrowPass) for (int s = 0; s < 2; s++) { ridges[s] = MakeRidge(); passBadges[s] = MakePassBadge(s); }
            seen = fight.Events.Count;
            Reconcile(true);
        }

        RectTransform MakeDeck(int side)
        {
            var root = Ui.Node("Deck " + side, layer);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(CardW, CardH);
            var back = CardBack(root, factions[side]);
            deckLabels[side] = Ui.Label(back, "", Upright ? 30 : 24, Ui.Ink, TextAnchor.LowerCenter, FontStyle.Bold);   // the deck is drawn small
            deckLabels[side].horizontalOverflow = HorizontalWrapMode.Overflow;   // one line, even on the small phone deck
            Ui.Stretch(deckLabels[side].rectTransform, 4, 4, 4, 12);
            return root;
        }

        /// <summary>The pass's mountains for one lane: a tall wall, then lower peaks to the lane's end (under the cards).</summary>
        RectTransform MakeRidge()
        {
            var root = Ui.Node("Narrow Pass", layer);
            root.SetAsFirstSibling();
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0, 0.5f);
            var rangeImg = Ui.Node("Range", root).gameObject.AddComponent<RawImage>();
            rangeImg.texture = BattlefieldView.Range();
            rangeImg.color = new Color(0.78f, 0.76f, 0.75f, 0.92f);
            rangeImg.raycastTarget = true;   // hover or hold the mountains for what they mean
            rangeImg.gameObject.AddComponent<KeywordHover>().Text = "<b>Narrow Pass</b>: units beyond the 3rd stand in the mountains, out of reach of Ranged and Flying attackers (they can only target the front 3).";
            var wallImg = Ui.Node("Wall", root).gameObject.AddComponent<RawImage>();
            wallImg.texture = BattlefieldView.Wall();
            wallImg.color = new Color(0.92f, 0.9f, 0.88f, 1);
            wallImg.raycastTarget = false;
            return root;
        }

        /// <summary>The count of units behind the mountain: an arrow into the pass and the number (above the cards' layer of the lane).</summary>
        RectTransform MakePassBadge(int side)
        {
            var pill = Ui.Round(Ui.Box(layer, new Color(0.06f, 0.07f, 0.09f, 0.92f), "Pass badge " + side), 12, Ui.Shape.Panel, shadow: true);
            var r = pill.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(Upright ? 76 : 84, Upright ? 44 : 40);
            var edge = Ui.Round(Ui.Box(pill.transform, new Color(Ui.Accent.r, Ui.Accent.g, Ui.Accent.b, 0.85f), "Edge"), 12, Ui.Shape.Flat);
            Ui.Stretch(edge.rectTransform);
            var inner = Ui.Round(Ui.Box(edge.transform, new Color(0.06f, 0.07f, 0.09f, 1), "Inner"), 10, Ui.Shape.Panel);
            Ui.Stretch(inner.rectTransform, 2, 2, 2, 2);
            passTexts[side] = Ui.Label(inner.transform, "", Upright ? 22 : 20, Ui.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            passTexts[side].horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Stretch(passTexts[side].rectTransform);
            passHovers[side] = pill.gameObject.AddComponent<KeywordHover>();
            pill.raycastTarget = true;
            r.gameObject.SetActive(false);
            return r;
        }

        static RectTransform CardBack(Transform parent, string faction)
        {
            var outer = Ui.Round(Ui.Box(parent, Ui.Border, "Back"), 7, Ui.Shape.Flat, shadow: true);
            Ui.Stretch(outer.rectTransform);
            var inner = Ui.Round(Ui.Box(outer.transform, Color.Lerp(Ui.Page, Ui.CardTint(faction), faction == "Undead" ? 0.3f : 0.35f), "Inner"), 5, Ui.Shape.Panel);
            Ui.Stretch(inner.rectTransform, 4, 4, 4, 4);
            var band = Ui.Box(inner.transform, Color.Lerp(Ui.Panel2, Ui.CardTint(faction), faction == "Undead" ? 0.2f : 0.6f), "Band");
            Ui.Place(band.rectTransform, 0, 0.44f, 1, 0.56f);
            var title = Ui.Label(inner.transform, "Hommage", 15, Ui.Accent, TextAnchor.MiddleCenter);
            title.font = Ui.LogoFont;
            Ui.Stretch(title.rectTransform);
            return inner.rectTransform;
        }

        // ------------------------------------------------------------ catching up with the model

        /// <summary>Queue the fight events that have happened since the last call (call after every step).</summary>
        public void Advance()
        {
            if (Fight == null) return;
            if (SkipNext)
            {
                SkipNext = false;
                StopAllCoroutines();
                playing = false;
                if (shaking) { layer.anchoredPosition = restPosition; shaking = false; }   // a shake cut short: back to rest
                pending.Clear();
                seen = Fight.Events.Count;
                actor = null;
                Reconcile(true);
                return;
            }
            for (; seen < Fight.Events.Count; seen++) pending.Enqueue(Fight.Events[seen]);
        }

        void Update()
        {
            if (!playing && pending.Count > 0) StartCoroutine(PlayNext());
        }

        IEnumerator PlayNext()
        {
            playing = true;
            var e = pending.Dequeue();
            yield return Handle(e);
            if (pending.Count == 0) Reconcile(false);
            playing = false;
        }

        /// <summary>Make the table match the model (after playback, or at once when skipping).</summary>
        void Reconcile(bool instant)
        {
            var sides = new[] { Fight.A, Fight.B };
            var onTable = new HashSet<FightUnit>(sides.SelectMany(s => s.Queue));
            foreach (var kv in widgets.Where(kv => !onTable.Contains(kv.Key)).ToList())
            {
                Destroy(kv.Value.Root.gameObject);
                widgets.Remove(kv.Key);
            }
            waitingShown.Clear();
            for (int s = 0; s < 2; s++)
            {
                display[s].Clear();
                display[s].AddRange(sides[s].Queue);
                deckCount[s] = sides[s].Deck.Count;
                shieldAside[s] = sides[s].SetAsideShield?.Def.Name;
                if (sides[s].Waiting != null) waitingShown.Add(sides[s].Waiting);
                foreach (var u in sides[s].Queue)
                {
                    foreach (var m in u.Stack()) hpShown[m] = m.Health;
                    if (!widgets.TryGetValue(u, out var w)) w = Make(u, Vector2.zero, faceDown: false);
                    w.Snap |= instant;
                    w.Group.alpha = 1;
                    w.Lift.localScale = Vector3.one;
                    w.Lift.anchoredPosition = Vector2.zero;
                    w.Back.gameObject.SetActive(false);
                    Refresh(w);
                }
            }
        }

        // ------------------------------------------------------------ widgets

        Widget Make(FightUnit u, Vector2 at, bool faceDown)
        {
            var root = Ui.Node(u.Def.Name, layer);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(CardW, CardH);
            root.anchoredPosition = at;
            var lift = Ui.Node("Lift", root);
            lift.anchorMin = lift.anchorMax = lift.pivot = new Vector2(0.5f, 0.5f);
            lift.sizeDelta = new Vector2(CardW, CardH);
            var shadows = Ui.Node("Stack", lift);   // card edges peeking out behind a pair/triple
            Ui.Stretch(shadows);
            var content = Ui.Node("Content", lift);
            Ui.Stretch(content);
            var flash = Ui.Box(lift, new Color(1, 0, 0, 0), "Flash");
            Ui.Stretch(flash.rectTransform, 3, 3, 3, 3);
            var back = CardBack(lift, factions[u.Side]).parent.GetComponent<Image>();
            back.gameObject.SetActive(faceDown);
            var w = new Widget
            {
                Unit = u, Root = root, Lift = lift, Content = content, Shadows = shadows, Flash = flash, Back = back,
                Group = root.gameObject.AddComponent<CanvasGroup>(), Pass = lift.gameObject.AddComponent<CanvasGroup>(), Snap = at == Vector2.zero,
            };
            w.Group.blocksRaycasts = true;
            widgets[u] = w;
            Refresh(w);
            return w;
        }

        int Hp(FightUnit u) => hpShown.TryGetValue(u, out int h) ? h : u.MaxHealth;

        /// <summary>A unit's statuses for its card's icons: buffs first, then debuffs (0 = a status without a number).</summary>
        static List<(string kind, int amount)> Statuses(FightUnit u)
        {
            var l = new List<(string, int)>();
            if (u.Strengthen > 0) l.Add(("Strengthen", u.Strengthen));
            if (u.Toughen > 0) l.Add(("Toughen", u.Toughen));
            if (u.Haste > 0) l.Add(("Haste", u.Haste));
            if (u.Sunder > 0) l.Add(("Sunder", u.Sunder));
            if (u.Enraged > 0) l.Add(("Enrage", u.Enraged));
            if (u.Bloodthirst > 0) l.Add(("Bloodthirst", u.Bloodthirst));
            if (u.GrantedImmune) l.Add(("Immune", 0));
            if (u.Weak > 0) l.Add(("Weak", u.Weak));
            if (u.Vulnerable > 0) l.Add(("Vulnerable", u.Vulnerable));
            if (u.Burn > 0) l.Add(("Burn", u.Burn));
            if (u.Blind > 0) l.Add(("Blind", u.Blind));
            if (u.Slow > 0) l.Add(("Slow", u.Slow));
            return l;
        }

        void Refresh(Widget w)
        {
            var u = w.Unit;
            var under = u.Stack().Skip(1).Where(m => m.IsAlive).ToList();
            string badge = waitingShown.Contains(u) ? "WAITING"
                : under.Count > 0 ? $"{(under.Count == 1 ? "PAIR" : "TRIPLE")} · {string.Join("/", under.Select(Hp))} hp under"
                : null;
            var statuses = Statuses(u);   // Mages buffs and debuffs: icons on the card
            Color border = actor == u ? Ui.Accent : Ui.Border;
            string key = $"{Hp(u)}|{badge}|{border}|{u.MaxHealth}|{u.StatusText}|{w.Tile}";
            if (key == w.Key) return;
            w.Key = key;
            Ui.Clear(w.Content);
            int? ghost = w.LastHp.HasValue && w.LastHp.Value > Hp(u) ? w.LastHp : null;
            w.LastHp = Hp(u);
            if (w.Tile)
            {
                var tile = CardView.BuildTile(w.Content, u.Def, Hp(u), u.MaxHealth, CardW, CardH, actor == u ? Ui.Accent : Color.Lerp(Ui.Border, Ui.FactionColor(u.Def.Faction), 0.35f),
                    1 + under.Count, waitingShown.Contains(u), statuses, badge);
                Ui.Stretch(tile);
                Ui.Clear(w.Shadows);
                return;
            }
            var card = CardView.Build(w.Content, u.Def, Hp(u), CardW, CardH, border, badge, u.MaxHealth, ghost, statuses);
            Ui.Stretch(card);
            // hold (or hover) the card, yours or the enemy's: the card large with every keyword's and status's rules
            // (user, 26 Dec); the chips' own one-line tips give way to it
            foreach (var tip in card.GetComponentsInChildren<KeywordHover>(true)) Destroy(tip);
            var whole = card.GetComponent<Image>();
            if (whole != null) whole.raycastTarget = true;
            var hover = card.gameObject.AddComponent<UnitCardHover>();
            hover.Def = u.Def; hover.Hp = Hp(u); hover.Max = u.MaxHealth; hover.Statuses = statuses; hover.Badge = badge;
            Ui.Clear(w.Shadows);
            for (int i = under.Count; i >= 1; i--)
            {
                var edge = Ui.Box(w.Shadows, Ui.Border, "Under " + i);
                Ui.Stretch(edge.rectTransform, 9 * i, 9 * i, -9 * i, -9 * i);   // offset down-right
                var face = Ui.Box(edge.transform, Color.Lerp(Ui.Panel2, Ui.FactionColor(u.Def.Faction), 0.12f * (3 - i)), "Face");
                Ui.Stretch(face.rectTransform, 3, 3, 3, 3);
            }
        }

        Widget WidgetFor(FightUnit u)
        {
            if (u == null) return null;
            if (widgets.TryGetValue(u, out var w)) return w;
            return widgets.Values.FirstOrDefault(x => x.Unit.Stack().Contains(u) || x.Unit.Fallen.Contains(u));
        }

        void SetActor(FightUnit u)
        {
            var old = actor;
            actor = u;
            if (old != null && widgets.TryGetValue(old, out var ow)) Refresh(ow);
            if (u != null && widgets.TryGetValue(u, out var nw)) Refresh(nw);
        }

        // ------------------------------------------------------------ layout (every frame)

        float LaneScale(int side) => tables[side] == null ? 1 : Mathf.Clamp(tables[side].rect.height / CardH, 0.45f, Upright ? 1.3f : 1f);
        /// <summary>The deck is a small pile at the end of the lane (26 Dec: it used to take a full card's room).</summary>
        float DeckScale(int side) => LaneScale(side) * (Upright ? 0.45f : 0.6f);
        const float TileGap = 6, MinTile = 0.3f;

        /// <param name="y">Offset up from the lane's middle.</param>
        Vector2 ToLayer(RectTransform table, float x, float y = 0)
        {
            var r = table.rect;
            var world = table.TransformPoint(new Vector3(r.xMin + x, r.center.y + y, 0));
            return layer.InverseTransformPoint(world);
        }

        Vector2 DeckPos(int side) => ToLayer(tables[side], tables[side].rect.width - CardW * DeckScale(side) / 2 - 4);

        struct Slot { public Vector2 Pos; public float Scale; public bool Tile, Hidden; }
        readonly List<Slot>[] slots = { new List<Slot>(), new List<Slot>() };

        /// <summary>
        /// Where each card of a lane goes (user, 26 Dec: late fights were a wall of overlapping cards). The front card is
        /// always full size. Behind it, full cards in a row while they fit; otherwise compact tiles in one to three rows,
        /// filled column by column so the next units stay near the front, as big as the room allows. Only when even three
        /// rows of the smallest tiles don't fit do the columns overlap.
        /// </summary>
        void LayoutLane(int side)
        {
            var list = slots[side];
            list.Clear();
            passCount[side] = 0;
            int n = display[side].Count;
            var table = tables[side];
            float s0 = LaneScale(side), cw = CardW * s0, W = table.rect.width, H = table.rect.height;
            float deckW = deckCount[side] > 0 ? CardW * DeckScale(side) + 10 : 0;
            float x0 = FrontLabelW + cw + Gap * 1.5f, areaW = Mathf.Max(CardW * MinTile, W - deckW - 6 - x0);
            float ridge = Mathf.Max(30, cw * 0.45f);   // the pass's wall
            wallW[side] = Mathf.Max(ridge * 2.6f, 90, H * 0.6f);   // a massif, not a spire, however tall the lane
            wallX[side] = x0 + 2 * cw + 2 * Gap + ridge / 2;   // where it stands while the lane holds 3 units or fewer
            if (n == 0) return;
            list.Add(new Slot { Pos = ToLayer(table, FrontLabelW + cw / 2), Scale = s0 });
            int rest = n - 1;
            if (rest == 0) return;
            if (NarrowPass && rest > 2)
            {
                if (rest * (cw + Gap) - Gap + ridge + 2 * Gap <= areaW)
                {
                    // full cards: the 2 after the front, the wall, the rest
                    for (int i = 0; i < rest; i++) list.Add(new Slot { Pos = ToLayer(table, x0 + cw / 2 + i * (cw + Gap) + (i >= 2 ? ridge + 2 * Gap : 0)), Scale = s0 });
                    return;
                }
                // tiles: the 2 after the front in a row, the wall, the rest in a grid beyond it
                float sa = Mathf.Min(s0 * 0.62f, H / CardH), ta = CardW * sa;
                for (int i = 0; i < 2; i++) list.Add(new Slot { Pos = ToLayer(table, x0 + ta / 2 + i * (ta + TileGap)), Scale = sa, Tile = true });
                float end = x0 + 2 * ta + TileGap;
                wallX[side] = end + (ridge + Gap) / 2;
                float xb = end + ridge + Gap;
                if (x0 + areaW - xb < CardW * 0.45f)
                {
                    // No room beyond the wall (phones held upright, user 29 Dec): the rest wait behind the mountain, unseen,
                    // counted on its badge; they go into it and come out of it. The 2 tiles shrink to stay clear of the deck.
                    float fit = (areaW - TileGap) / 2;
                    if (ta > fit)
                    {
                        ta = fit; sa = ta / CardW;
                        list.RemoveRange(1, 2);
                        for (int i = 0; i < 2; i++) list.Add(new Slot { Pos = ToLayer(table, x0 + ta / 2 + i * (ta + TileGap)), Scale = sa, Tile = true });
                        wallX[side] = x0 + 2 * ta + TileGap + (ridge + Gap) / 2;
                    }
                    var into = PassBadgeAt(side);
                    for (int j = 0; j < rest - 2; j++) list.Add(new Slot { Pos = into, Scale = sa * 0.35f, Tile = true, Hidden = true });
                    passCount[side] = display[side].Skip(3).Sum(u => u.Stack().Count());   // units, a pair's both
                    return;
                }
                Grid(list, table, xb, Mathf.Max(CardW * MinTile, x0 + areaW - xb), rest - 2, H, s0);
                return;
            }
            if (rest * (cw + Gap) - Gap <= areaW)
            {
                for (int i = 0; i < rest; i++) list.Add(new Slot { Pos = ToLayer(table, x0 + cw / 2 + i * (cw + Gap)), Scale = s0 });
                return;
            }
            Grid(list, table, x0, areaW, rest, H, s0);
        }

        /// <summary>Where the pass badge sits (layer space): at the wall, on the mountain's peak just above the deck pile.</summary>
        Vector2 PassBadgeAt(int side)
        {
            var table = tables[side];
            float W = table.rect.width, H = table.rect.height;
            var size = passBadges[side] != null ? passBadges[side].sizeDelta : new Vector2(76, 44);
            float bx = Mathf.Min(Mathf.Min(wallX[side], W - 24), W - size.x / 2 - 2), by = H / 2 - size.y / 2 - 2;
            if (deckCount[side] > 0 && Mathf.Abs(DeckPos(side).x - ToLayer(table, bx).x) < (CardW * DeckScale(side) + size.x) / 2)
                by = Mathf.Min(by, CardH * DeckScale(side) / 2 + size.y / 2 + 4);   // just above the deck pile
            return ToLayer(table, bx, by);
        }

        /// <summary>Compact tiles for <paramref name="rest"/> units from lane x <paramref name="x0"/>, one to three rows, column by column.</summary>
        void Grid(List<Slot> list, RectTransform table, float x0, float areaW, int rest, float H, float s0)
        {
            float best = 0;
            int rows = 1;
            for (int r = 1; r <= 3; r++)
            {
                int c = (rest + r - 1) / r;
                float st = Mathf.Min((areaW - (c - 1) * TileGap) / c / CardW, (H - (r - 1) * TileGap) / r / CardH, s0 * 0.62f);
                if (st > best + 0.02f) { best = st; rows = r; }
            }
            if (best < MinTile) { best = MinTile; rows = Mathf.Max(1, Mathf.Min(3, Mathf.FloorToInt((H + TileGap) / (CardH * MinTile + TileGap)))); }
            float tw = CardW * best, th = CardH * best;
            int cols = (rest + rows - 1) / rows;
            float step = cols > 1 ? Mathf.Min(tw + TileGap, (areaW - tw) / (cols - 1)) : 0;
            float totalH = rows * th + (rows - 1) * TileGap;
            for (int j = 0; j < rest; j++)
            {
                int col = j / rows, row = j % rows;
                list.Add(new Slot { Pos = ToLayer(table, x0 + tw / 2 + col * step, totalH / 2 - th / 2 - row * (th + TileGap)), Scale = best, Tile = true });
            }
        }

        void LateUpdate()
        {
            if (Fight == null || tables[0] == null || tables[0].rect.width <= 1) return;
            float k = 1 - Mathf.Exp(-12f * Time.deltaTime * Speed);
            for (int s = 0; s < 2; s++)
            {
                var dpos = DeckPos(s);
                decks[s].anchoredPosition = dpos;
                decks[s].localScale = Vector3.one * DeckScale(s);
                decks[s].gameObject.SetActive(deckCount[s] > 0);
                deckLabels[s].text = $"DECK {deckCount[s]}";
                if (headers[s] != null)
                    headers[s].text = Upright   // phones held upright: a short line that fits beside the name
                        ? headerText[s] + $"   <size=13><color={Ui.MutedHex}>deck {deckCount[s]} · table {display[s].Count}" + (shieldAside[s] != null ? $" · aside: {shieldAside[s]}" : "") + "</color></size>"
                        : headerText[s] + $"    <size=14><color={Ui.MutedHex}>deck {deckCount[s]} · on the table {display[s].Count}"
                        + (shieldAside[s] != null ? $" · Shield set aside: {shieldAside[s]}" : "") + "</color></size>";

                // Back to front so the front card is drawn on top of overlapping ones.
                LayoutLane(s);
                if (ridges[s] != null)
                {
                    var table = tables[s];
                    float W = table.rect.width, H = table.rect.height, up = Mathf.Min(24, H * 0.12f);
                    float wx = Mathf.Min(wallX[s], W - 24), ww = wallW[s], left = wx - ww / 2;
                    ridges[s].anchoredPosition = ToLayer(table, left, up / 2);
                    ridges[s].sizeDelta = new Vector2(Mathf.Max(ww, W - left), H + up);
                    var rangeR = (RectTransform)ridges[s].GetChild(0);
                    rangeR.anchorMin = new Vector2(0, 0); rangeR.anchorMax = new Vector2(1, 0.85f);
                    rangeR.offsetMin = new Vector2(ww / 2, 0); rangeR.offsetMax = Vector2.zero;
                    var rangeImg = rangeR.GetComponent<RawImage>();
                    float rw = Mathf.Max(1, ridges[s].sizeDelta.x - ww / 2), rh = Mathf.Max(1, (H + up) * 0.85f);
                    rangeImg.uvRect = new Rect(0, 0, rw / (rh * 2f), 1);   // the peaks keep their shape however long the lane
                    var wallR = (RectTransform)ridges[s].GetChild(1);
                    wallR.anchorMin = new Vector2(0, 0); wallR.anchorMax = new Vector2(0, 1);
                    wallR.pivot = new Vector2(0, 0.5f);
                    wallR.offsetMin = Vector2.zero; wallR.offsetMax = new Vector2(ww, 0);
                    // The badge: on the mountain's peak above the deck pile, an arrow into the pass and how many wait there.
                    var badge = passBadges[s];
                    int behind = passCount[s];
                    badge.gameObject.SetActive(behind > 0);
                    if (behind != passShown[s]) { if (behind > 0) badge.localScale = Vector3.one * 1.3f; passShown[s] = behind; }   // a pop when the count changes
                    badge.localScale = Vector3.Lerp(badge.localScale, Vector3.one, k);
                    if (behind > 0)
                    {
                        badge.anchoredPosition = PassBadgeAt(s);
                        passTexts[s].text = $"► {behind}";   // U+25BA: in the bundled font
                        var names = display[s].Skip(3).Select(u => { int c = u.Stack().Count(); return c > 1 ? $"{u.Def.Name} ×{c}" : u.Def.Name; }).ToList();
                        passHovers[s].Text = $"<b>{behind} behind the mountain</b>: {string.Join(", ", names)}. They come out one by one as the front 3 fall; "
                            + "Ranged and Flying attackers can't reach them there.";
                    }
                }
                for (int i = display[s].Count - 1; i >= 0; i--)
                {
                    if (!widgets.TryGetValue(display[s][i], out var w)) continue;
                    var slot = slots[s][i];
                    var target = slot.Pos;
                    float sc = slot.Scale;
                    if (w.Tile != slot.Tile) { w.Tile = slot.Tile; w.Key = null; Refresh(w); }
                    bool hide = slot.Hidden && w.Unit != actor;   // behind the mountain, unless it is the one acting
                    float alpha = hide ? 0 : 1;
                    w.Pass.blocksRaycasts = !hide;
                    if (w.Snap) { w.Root.anchoredPosition = target; w.Root.localScale = Vector3.one * sc; w.Pass.alpha = alpha; w.Snap = false; }
                    else
                    {
                        w.Root.anchoredPosition = Vector2.Lerp(w.Root.anchoredPosition, target, k);
                        w.Root.localScale = Vector3.Lerp(w.Root.localScale, Vector3.one * sc, k);
                        w.Pass.alpha = Mathf.Lerp(w.Pass.alpha, alpha, k);
                    }
                    w.Root.SetAsLastSibling();
                }
            }
            // Cards being animated (lifted, attacking, dying) draw above the rest.
            foreach (var w in widgets.Values)
                if (w.Lift.anchoredPosition.sqrMagnitude > 1 || w.Lift.localScale.x > 1.01f) w.Root.SetAsLastSibling();
        }

        // ------------------------------------------------------------ playback

        IEnumerator Tween(float seconds, Action<float> step)
        {
            float t = 0, dur = Mathf.Max(0.01f, seconds / Speed);
            while (t < dur)
            {
                t += Time.deltaTime;
                float x = Mathf.Clamp01(t / dur);
                step(x * x * (3 - 2 * x));
                yield return null;
            }
            step(1);
        }

        IEnumerator Wait(float seconds) { yield return new WaitForSeconds(seconds / Speed); }

        IEnumerator Handle(FightEvent e)
        {
            switch (e.Type)
            {
                case FightEventType.Played:
                case FightEventType.ShieldPlaced:
                {
                    int s = e.Actor.Side;
                    if (e.Type == FightEventType.Played) deckCount[s] = Math.Max(0, deckCount[s] - 1);
                    else shieldAside[s] = null;
                    if (widgets.ContainsKey(e.Actor)) break;
                    Sound("card", 0.8f);
                    var w = Make(e.Actor, DeckPos(s), faceDown: true);
                    w.Root.localScale = Vector3.one * DeckScale(s);
                    if (e.Type == FightEventType.Played) display[s].Insert(0, e.Actor); else display[s].Add(e.Actor);
                    if (e.Type == FightEventType.Played) SetActor(e.Actor);
                    // Lift off the deck, flip over (face down -> face up) while gliding to its place.
                    yield return Tween(0.16f, x => { w.Lift.anchoredPosition = new Vector2(0, 34 * x); w.Lift.localScale = new Vector3(1 - x, 1.08f, 1); });
                    w.Back.gameObject.SetActive(false);
                    yield return Tween(0.16f, x => w.Lift.localScale = new Vector3(x, 1.08f, 1));
                    yield return Wait(0.12f);
                    yield return Tween(0.14f, x => { w.Lift.anchoredPosition = new Vector2(0, 34 * (1 - x)); w.Lift.localScale = Vector3.one * (1.08f - 0.08f * x); });
                    break;
                }
                case FightEventType.Rotated:
                {
                    int s = e.Actor.Side;
                    display[s].Remove(e.Actor);
                    display[s].Insert(0, e.Actor);
                    SetActor(e.Actor);
                    if (!widgets.TryGetValue(e.Actor, out var w)) break;
                    yield return Tween(0.12f, x => { w.Lift.anchoredPosition = new Vector2(0, 40 * x); w.Lift.localScale = Vector3.one * (1 + 0.08f * x); });
                    yield return Wait(0.32f);
                    yield return Tween(0.12f, x => { w.Lift.anchoredPosition = new Vector2(0, 40 * (1 - x)); w.Lift.localScale = Vector3.one * (1.08f - 0.08f * x); });
                    break;
                }
                case FightEventType.Paired:
                {
                    // The copy from the deck stacks on top of the unit just played.
                    int s = e.Actor.Side;
                    deckCount[s] = Math.Max(0, deckCount[s] - 1);
                    if (widgets.TryGetValue(e.Target, out var w))
                    {
                        widgets.Remove(e.Target);
                        widgets[e.Actor] = w;
                        w.Unit = e.Actor;
                        int i = display[s].IndexOf(e.Target);
                        if (i >= 0) display[s][i] = e.Actor;
                        if (actor == e.Target) actor = e.Actor;
                        w.Key = null;
                        Refresh(w);
                        Sound("pair", 0.7f);
                        yield return Tween(0.1f, x => w.Lift.localScale = Vector3.one * (1 + 0.1f * x));
                        yield return Tween(0.1f, x => w.Lift.localScale = Vector3.one * (1.1f - 0.1f * x));
                    }
                    break;
                }
                case FightEventType.PackJoined:
                {
                    // Pack Hunters (29 Dec): a single unit leaves its place and pairs up on top of another single one in its slot.
                    int s = e.Actor.Side;
                    if (widgets.TryGetValue(e.Actor, out var gone))
                    {
                        yield return Tween(0.18f, x => { gone.Group.alpha = 1 - x; gone.Lift.anchoredPosition = new Vector2(0, 30 * x); });
                        widgets.Remove(e.Actor);
                        Destroy(gone.Root.gameObject);
                    }
                    display[s].Remove(e.Actor);
                    if (widgets.TryGetValue(e.Target, out var w))
                    {
                        widgets.Remove(e.Target);
                        widgets[e.Actor] = w;
                        w.Unit = e.Actor;
                        int i = display[s].IndexOf(e.Target);
                        if (i >= 0) display[s][i] = e.Actor;
                        if (actor == e.Target) actor = e.Actor;
                        w.Key = null;
                        Refresh(w);
                        Sound("pair", 0.7f);
                        yield return Tween(0.1f, x => w.Lift.localScale = Vector3.one * (1 + 0.1f * x));
                        yield return Tween(0.1f, x => w.Lift.localScale = Vector3.one * (1.1f - 0.1f * x));
                    }
                    break;
                }
                case FightEventType.Heal:
                case FightEventType.Revived:
                {
                    hpShown[e.Target] = e.HealthAfter;
                    var w = WidgetFor(e.Target);
                    if (w == null) break;
                    Refresh(w);
                    StartCoroutine(Flash(w, Ui.Good));
                    Float(w, $"+{e.Amount}", Ui.Good, 0);
                    Sound(e.Type == FightEventType.Revived ? "revive" : "heal", e.Type == FightEventType.Revived ? 0.5f : 0.6f);
                    Burst(w, Ui.Good, 0.7f);
                    yield return Wait(0.3f);
                    break;
                }
                case FightEventType.Attack:
                case FightEventType.Cleave:
                case FightEventType.SpearStrike:
                case FightEventType.PairSpill:
                case FightEventType.Machine:
                {
                    var a = WidgetFor(e.Actor);
                    var t = WidgetFor(e.Target);
                    bool lunge = a != null && t != null && a != t && e.Type != FightEventType.PairSpill && e.Type != FightEventType.Cleave;
                    Vector2 delta = lunge ? t.Root.anchoredPosition - a.Root.anchoredPosition : Vector2.zero;
                    if (lunge) delta = Vector2.ClampMagnitude(delta * 0.55f, 200) / Mathf.Max(0.3f, a.Root.localScale.x);
                    if (lunge)
                        yield return Tween(0.13f, x => { a.Lift.anchoredPosition = new Vector2(0, 18 * x) + delta * x; a.Lift.localScale = Vector3.one * (1 + 0.08f * x); });
                    hpShown[e.Target] = e.HealthAfter;
                    if (e.Type != FightEventType.PairSpill)
                        Sound(e.Type == FightEventType.SpearStrike ? "spear" : e.Type == FightEventType.Machine ? "machine" : e.Type == FightEventType.Cleave ? "cleave"
                            : e.Amount <= 0 ? "block" : (e.Actor != null && (e.Actor.Def.Ranged || e.Actor.Def.HalfRanged)) ? "shoot" : e.Amount >= 4 ? "heavyhit" : "hit");
                    bool big = e.Amount >= 4 || (e.Amount > 0 && e.HealthAfter <= 0 && e.Type == FightEventType.Attack);
                    if (t != null && e.Amount > 0) Burst(t, e.Type == FightEventType.Machine ? Ui.Accent : Ui.Bad, big ? 1.25f : 0.9f);
                    if (big && Speed <= 1.6f)
                    {
                        StartCoroutine(BoardShake(e.Amount >= 6 ? 9f : 5f));
                        yield return new WaitForSecondsRealtime(0.07f);   // hit-stop: a beat to let the blow land
                    }
                    if (t != null)
                    {
                        Refresh(t);
                        if (e.Amount > 0) StartCoroutine(Flash(t, Ui.Bad));
                        Float(t, e.Amount > 0 ? $"-{e.Amount}" : "0", e.Amount > 0 ? Ui.Bad : Ui.Muted, 0);
                        if (e.Blocked > 0) Shield(t, e.Blocked);
                        if (e.Headshot) Float(t, "Headshot!", Ui.Accent, -70);
                        StartCoroutine(Shake(t));
                    }
                    if (lunge)
                        yield return Tween(0.15f, x => { a.Lift.anchoredPosition = (new Vector2(0, 18) + delta) * (1 - x); a.Lift.localScale = Vector3.one * (1.08f - 0.08f * x); });
                    yield return Wait(e.Type == FightEventType.PairSpill || e.Type == FightEventType.Cleave ? 0.12f : 0.22f);
                    break;
                }
                case FightEventType.Death:
                {
                    Sound("death", 0.85f);
                    if (!widgets.TryGetValue(e.Actor, out var w))
                    {
                        var owner = WidgetFor(e.Actor);   // a unit underneath a stack died: just update the badge
                        if (owner != null) Refresh(owner);
                        break;
                    }
                    int s = e.Actor.Side;
                    yield return Tween(0.22f, x => { w.Group.alpha = 1 - x; w.Lift.localScale = Vector3.one * (1 - 0.25f * x); w.Lift.anchoredPosition = new Vector2(0, -20 * x); });
                    var next = e.Target;
                    if (next != null)
                    {
                        // The next unit of the pair/triple takes its place.
                        widgets.Remove(e.Actor);
                        widgets[next] = w;
                        w.Unit = next;
                        int i = display[s].IndexOf(e.Actor);
                        if (i >= 0) display[s][i] = next;
                        if (actor == e.Actor) actor = next;
                        w.Key = null;
                        Refresh(w);
                        yield return Tween(0.15f, x => { w.Group.alpha = x; w.Lift.localScale = Vector3.one * (0.85f + 0.15f * x); w.Lift.anchoredPosition = Vector2.zero; });
                    }
                    else
                    {
                        display[s].Remove(e.Actor);
                        widgets.Remove(e.Actor);
                        Destroy(w.Root.gameObject);
                        yield return Wait(0.08f);
                    }
                    break;
                }
                case FightEventType.Summoned:
                {
                    // Inferno (branch): a summoned unit appears beside its summoner and joins the back of its table
                    int s = e.Actor.Side;
                    if (widgets.ContainsKey(e.Actor)) break;
                    Sound("card", 0.6f);
                    var from = WidgetFor(e.Target);
                    var w = Make(e.Actor, from != null ? from.Root.anchoredPosition : DeckPos(s), false);
                    display[s].Add(e.Actor);
                    Float(w, "Summoned", Ui.Good, 0);
                    yield return Wait(0.25f);
                    break;
                }
                case FightEventType.Retreated:
                {
                    // Dungeon (1 Jan): the stack slips back into its deck (Retreat), to come back later
                    int s = e.Actor.Side;
                    if (actor == e.Actor) actor = null;
                    deckCount[s] += Math.Max(1, e.Amount);
                    display[s].Remove(e.Actor);
                    if (!widgets.TryGetValue(e.Actor, out var w)) break;
                    Float(w, "Retreat", Ui.Accent, 0);
                    Sound("card", 0.6f);
                    var from = w.Root.anchoredPosition;
                    var to = DeckPos(s);
                    yield return Tween(0.28f, x => { w.Root.anchoredPosition = Vector2.Lerp(from, to, x); w.Group.alpha = 1 - 0.8f * x; w.Lift.localScale = Vector3.one * (1 - 0.3f * x); });
                    widgets.Remove(e.Actor);
                    Destroy(w.Root.gameObject);
                    break;
                }
                case FightEventType.Spent:
                {
                    // A One Use card (the Catapult, user 30 Dec) has fired: it lifts away and leaves the table.
                    int s = e.Actor.Side;
                    if (actor == e.Actor) actor = null;
                    if (!widgets.TryGetValue(e.Actor, out var w)) break;
                    yield return Tween(0.2f, x => { w.Group.alpha = 1 - x; w.Lift.anchoredPosition = new Vector2(0, 40 * x); w.Lift.localScale = Vector3.one * (1 - 0.15f * x); });
                    display[s].Remove(e.Actor);
                    widgets.Remove(e.Actor);
                    Destroy(w.Root.gameObject);
                    yield return Wait(0.05f);
                    break;
                }
                case FightEventType.Status:
                {
                    // A buff or debuff: the card shows it, and a small label floats up.
                    var w = WidgetFor(e.Target);
                    if (w == null) break;
                    w.Key = null;
                    Refresh(w);
                    bool buff = e.Note != null && (e.Note.StartsWith("Strengthen") || e.Note.StartsWith("Toughen") || e.Note.StartsWith("Haste") || e.Note.StartsWith("Sunder") || e.Note.StartsWith("Burn put out")
                        || e.Note.StartsWith("Enrage") || e.Note.StartsWith("Bloodthirst") || e.Note.EndsWith(" -1"));
                    Float(w, e.Note ?? "", buff ? Ui.Good : Ui.Hex("#c78cff"), 0);
                    Sound("potion", 0.35f);
                    yield return Wait(0.12f);
                    break;
                }
                case FightEventType.Waiting:
                    waitingShown.Add(e.Actor);
                    if (widgets.TryGetValue(e.Actor, out var ww)) Refresh(ww);
                    yield return Wait(0.2f);
                    break;
                case FightEventType.WaitingStrikes:
                    waitingShown.Remove(e.Actor);
                    if (widgets.TryGetValue(e.Actor, out var ws)) Refresh(ws);
                    break;
            }
        }

        /// <summary>Plays a sound, quieter when the fight is being fast-forwarded.</summary>
        void Sound(string key, float volume = 1f) => Sfx.Play(key, volume * (Speed > 2.4f ? 0.5f : 1f));

        /// <summary>An expanding ring and a flash of light where a hit (or a heal) lands.</summary>
        void Burst(Widget w, Color c, float size)
        {
            if (fx == null || w?.Root == null) return;
            var ringImg = Ui.Node("Burst", fx).gameObject.AddComponent<Image>();
            ringImg.sprite = Ui.RingSprite();
            ringImg.raycastTarget = false;
            var glowImg = Ui.Node("Flash", fx).gameObject.AddComponent<Image>();
            glowImg.sprite = Ui.GlowSprite();
            glowImg.raycastTarget = false;
            var at = w.Root.anchoredPosition + new Vector2(0, 10 * w.Root.localScale.y);
            foreach (var img in new[] { ringImg, glowImg })
            {
                var r = img.rectTransform;
                r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
                r.anchoredPosition = at;
                r.sizeDelta = new Vector2(150, 150) * size * Mathf.Max(0.5f, w.Root.localScale.x);
            }
            StartCoroutine(BurstPlay(ringImg, glowImg, c));
        }

        IEnumerator BurstPlay(Image ringImg, Image glowImg, Color c)
        {
            float t = 0, life = 0.32f;
            while (t < life && ringImg != null)
            {
                t += Time.deltaTime * Mathf.Max(1, Speed * 0.7f);
                float x = Mathf.Clamp01(t / life);
                ringImg.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1.15f, Ease.OutCubic(x));
                ringImg.color = new Color(Mathf.Lerp(1, c.r, x), Mathf.Lerp(1, c.g, x), Mathf.Lerp(1, c.b, x), 0.9f * (1 - x));
                glowImg.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.5f, 0.8f, x);
                glowImg.color = new Color(c.r, c.g, c.b, 0.55f * (1 - x) * (1 - x));
                yield return null;
            }
            if (ringImg != null) Destroy(ringImg.gameObject);
            if (glowImg != null) Destroy(glowImg.gameObject);
        }

        Vector2 restPosition;
        bool shaking;

        /// <summary>Shakes the whole table: strength squared-decaying over a fifth of a second (heavier hits shake more).</summary>
        IEnumerator BoardShake(float strength)
        {
            if (layer == null || shaking) yield break;
            shaking = true;
            restPosition = layer.anchoredPosition;
            float t = 0, life = 0.2f;
            while (t < life)
            {
                t += Time.unscaledDeltaTime;
                float k = 1 - t / life;
                k *= k;
                layer.anchoredPosition = restPosition + new Vector2(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(-1f, 1f)) * strength * k;
                yield return null;
            }
            layer.anchoredPosition = restPosition;
            shaking = false;
        }

        IEnumerator Flash(Widget w, Color c)
        {
            float t = 0;
            while (t < 0.45f && w.Flash != null)
            {
                t += Time.deltaTime;
                float a = t < 0.08f ? t / 0.08f : 1 - (t - 0.08f) / 0.37f;
                w.Flash.color = new Color(c.r, c.g, c.b, 0.55f * Mathf.Clamp01(a));
                yield return null;
            }
            if (w.Flash != null) w.Flash.color = new Color(c.r, c.g, c.b, 0);
        }

        IEnumerator Shake(Widget w)
        {
            float t = 0;
            while (t < 0.2f && w.Content != null)
            {
                t += Time.deltaTime;
                w.Content.anchoredPosition = new Vector2(Mathf.Sin(t * 90) * 5 * (1 - t / 0.2f), 0);
                yield return null;
            }
            if (w.Content != null) w.Content.anchoredPosition = Vector2.zero;
        }

        void Float(Widget w, string text, Color color, float xOffset)
        {
            var label = Ui.Label(fx, $"<b>{text}</b>", 30, color, TextAnchor.MiddleCenter);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            var outline = label.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.8f);
            outline.effectDistance = new Vector2(2, -2);
            var r = label.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(90, 40);
            Vector2 start = w.Root.anchoredPosition + new Vector2(xOffset + 20, 30 * w.Root.localScale.y);
            StartCoroutine(Rise(r, label, start, 0.9f));
        }

        void Shield(Widget w, int blocked)
        {
            var root = Ui.Node("Blocked", fx);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(80, 40);
            var icon = Ui.Node("Shield", root).gameObject.AddComponent<Image>();
            icon.sprite = ShieldSprite();
            icon.color = Ui.Hex("#9aa1ab");
            icon.raycastTarget = false;
            var ir = icon.rectTransform;
            ir.anchorMin = ir.anchorMax = ir.pivot = new Vector2(0, 0.5f);
            ir.sizeDelta = new Vector2(30, 34);
            ir.anchoredPosition = new Vector2(0, 0);
            var label = Ui.Label(root, $"<b>{blocked}</b>", 24, Ui.Hex("#c9ced6"), TextAnchor.MiddleLeft);
            label.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.8f);
            Ui.Place(label.rectTransform, 0, 0, 1, 1, 36, 0, 0, 0);
            Vector2 start = w.Root.anchoredPosition + new Vector2(-60 * w.Root.localScale.x, 10 * w.Root.localScale.y);
            StartCoroutine(Rise(root, null, start, 1.0f, root.gameObject.AddComponent<CanvasGroup>()));
        }

        IEnumerator Rise(RectTransform r, UnityEngine.UI.Text label, Vector2 start, float seconds, CanvasGroup group = null)
        {
            float t = 0;
            while (t < seconds && r != null)
            {
                t += Time.deltaTime;
                float x = t / seconds;
                r.anchoredPosition = start + new Vector2(0, 60 * x);
                float a = x < 0.6f ? 1 : 1 - (x - 0.6f) / 0.4f;
                if (label != null) { var c = label.color; c.a = a; label.color = c; }
                if (group != null) group.alpha = a;
                r.localScale = Vector3.one * (x < 0.15f ? 0.6f + x / 0.15f * 0.5f : 1.1f - 0.1f * Mathf.Min(1, (x - 0.15f) * 4));
                yield return null;
            }
            if (r != null) Destroy(r.gameObject);
        }

        static Sprite shieldSprite;

        /// <summary>A simple heater-shield shape, drawn once.</summary>
        static Sprite ShieldSprite()
        {
            if (shieldSprite != null) return shieldSprite;
            const int w = 64, h = 72;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float fx = (x + 0.5f) / w * 2 - 1, fy = (y + 0.5f) / h;   // fx -1..1, fy 0 (bottom) .. 1 (top)
                    float half = fy > 0.5f ? 0.9f : 0.9f * Mathf.Pow(fy / 0.5f, 0.6f);
                    float edge = Mathf.Min(half - Mathf.Abs(fx), 0.95f - fy) * w * 0.5f;   // distance to the outline in pixels
                    float inner = Mathf.Min(half - 0.16f - Mathf.Abs(fx), 0.86f - fy) * w * 0.5f;
                    byte a = (byte)(Mathf.Clamp01(edge + 0.5f) * 255);
                    byte shade = (byte)(inner > 0 ? 200 : 255);   // lighter rim, darker face
                    px[y * w + x] = new Color32(shade, shade, shade, a);
                }
            tex.SetPixels32(px);
            tex.Apply();
            shieldSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            return shieldSprite;
        }
    }
}
