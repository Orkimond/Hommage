using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>Helpers for building uGUI from code: no prefabs or imported assets needed.</summary>
    public static class Ui
    {
        static Font font, titleFont, logoFont;
        public static Font Font => font != null ? font : (font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
        /// <summary>Headings: Marcellus (SIL OFL, Assets/Hommage/Fonts); the logo: Cinzel Decorative (SIL OFL). Body text stays plain for legibility.</summary>
        public static Font TitleFont => titleFont != null ? titleFont : (titleFont = Resources.Load<Font>("Fonts/Marcellus-Regular") ?? Font);
        public static Font LogoFont => logoFont != null ? logoFont : (logoFont = Resources.Load<Font>("Fonts/CinzelDecorative-Bold") ?? Font);

        /// <summary>A heading in the title font (no bold: the face is already strong).</summary>
        public static UnityEngine.UI.Text Title(Transform parent, string text, int size = 24, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var t = Label(parent, text, size, color, align);
            t.font = TitleFont;
            return t;
        }

        // ---------- drawn sprites: rounded panels and buttons, background, rings ----------

        public enum Shape { Panel, Button, Flat }
        static readonly System.Collections.Generic.Dictionary<(int, Shape), Sprite> rounded = new System.Collections.Generic.Dictionary<(int, Shape), Sprite>();

        /// <summary>
        /// A 9-sliced rounded rectangle, white so the Image colour tints it. Button: a vertical sheen (lighter top), a light
        /// rim at the top and a darker one at the bottom (a soft bevel). Panel: a faint light rim. Flat: plain.
        /// </summary>
        public static Sprite RoundedSprite(int radius, Shape shape)
        {
            if (rounded.TryGetValue((radius, shape), out var sp)) return sp;
            int n = radius * 2 + 8;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    // signed distance to the rounded rectangle (negative inside)
                    float cx = Mathf.Clamp(x + 0.5f, radius, n - radius), cy = Mathf.Clamp(y + 0.5f, radius, n - radius);
                    float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) - radius;
                    float inside = Mathf.Clamp01(0.5f - d);
                    if (inside <= 0) { px[y * n + x] = new Color32(255, 255, 255, 0); continue; }
                    float v = 1f, fy = y / (float)(n - 1);   // 0 bottom .. 1 top
                    float edge = -d;                         // distance inside the edge
                    if (shape == Shape.Button)
                    {
                        v = Mathf.Lerp(0.80f, 0.97f, fy);
                        if (edge < 1.6f) v = fy > 0.5f ? 1f : 0.62f;
                    }
                    else if (shape == Shape.Panel)
                    {
                        v = 0.93f;
                        if (edge < 1.3f) v = 1f;
                    }
                    byte b = (byte)Mathf.RoundToInt(255 * v);
                    px[y * n + x] = new Color32(b, b, b, (byte)Mathf.RoundToInt(255 * inside));
                }
            tex.SetPixels32(px);
            tex.Apply();
            int border = radius + 3;
            sp = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            rounded[(radius, shape)] = sp;
            return sp;
        }

        /// <summary>Gives an Image rounded corners (and the Panel or Button look), optionally with a soft drop shadow.</summary>
        public static Image Round(Image img, int radius = 10, Shape shape = Shape.Panel, bool shadow = false)
        {
            img.sprite = RoundedSprite(radius, shape);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1;
            if (shadow && img.GetComponent<Shadow>() == null)
            {
                var sh = img.gameObject.AddComponent<Shadow>();
                sh.effectColor = new Color(0, 0, 0, 0.45f);
                sh.effectDistance = new Vector2(0, -3);
            }
            return img;
        }

        static Sprite background;

        /// <summary>The page backdrop: dark slate with a soft warm glow at the top, mottled like old stone, and a vignette.</summary>
        public static Sprite BackgroundSprite()
        {
            if (background != null) return background;
            const int w = 320, h = 180;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var rng = new System.Random(7);
            // value noise: two octaves on coarse grids, smoothly interpolated
            float[,] g1 = new float[17, 11], g2 = new float[41, 24];
            for (int i = 0; i < 17; i++) for (int j = 0; j < 11; j++) g1[i, j] = (float)rng.NextDouble();
            for (int i = 0; i < 41; i++) for (int j = 0; j < 24; j++) g2[i, j] = (float)rng.NextDouble();
            float Noise(float[,] g, float u, float v)
            {
                int gw = g.GetLength(0) - 1, gh = g.GetLength(1) - 1;
                float fx = u * gw, fy = v * gh;
                int x0 = Mathf.Min(gw - 1, (int)fx), y0 = Mathf.Min(gh - 1, (int)fy);
                float tx = Mathf.SmoothStep(0, 1, fx - x0), ty = Mathf.SmoothStep(0, 1, fy - y0);
                float a = Mathf.Lerp(g[x0, y0], g[x0 + 1, y0], tx), b = Mathf.Lerp(g[x0, y0 + 1], g[x0 + 1, y0 + 1], tx);
                return Mathf.Lerp(a, b, ty);
            }
            Color top = Hex("#1d2331"), bottom = Hex("#0d0f14"), warm = Hex("#3a2a1a");
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1), v = y / (float)(h - 1);
                    var c = Color.Lerp(bottom, top, Mathf.SmoothStep(0, 1, v));
                    float glow = Mathf.Exp(-((u - 0.5f) * (u - 0.5f) * 3.5f + (1 - v) * (1 - v) * 5f));
                    c = Color.Lerp(c, warm, 0.45f * glow);
                    float n = 0.65f * Noise(g1, u, v) + 0.35f * Noise(g2, u, v);
                    c *= 0.9f + 0.2f * n;
                    float dx = (u - 0.5f) * 1.6f, dy = (v - 0.5f) * 1.9f;
                    c *= Mathf.Lerp(1f, 0.55f, Mathf.Clamp01(dx * dx + dy * dy - 0.15f));
                    c.a = 1;
                    px[y * w + x] = c;
                }
            tex.SetPixels(px);
            tex.Apply();
            background = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100);
            return background;
        }

        static Sprite ring, glowDot;

        /// <summary>A soft white ring (hit bursts).</summary>
        public static Sprite RingSprite()
        {
            if (ring != null) return ring;
            const int n = 96;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - n / 2f + 0.5f) * (x - n / 2f + 0.5f) + (y - n / 2f + 0.5f) * (y - n / 2f + 0.5f)) / (n / 2f);
                    float a = Mathf.Clamp01(1 - Mathf.Abs(d - 0.78f) / 0.16f);
                    a *= a;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255 * a));
                }
            tex.SetPixels32(px);
            tex.Apply();
            ring = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100);
            return ring;
        }

        /// <summary>A soft round glow (sparks, highlights).</summary>
        public static Sprite GlowSprite()
        {
            if (glowDot != null) return glowDot;
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Mathf.Sqrt((x - n / 2f + 0.5f) * (x - n / 2f + 0.5f) + (y - n / 2f + 0.5f) * (y - n / 2f + 0.5f)) / (n / 2f);
                    float a = Mathf.Clamp01(1 - d);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255 * a * a));
                }
            tex.SetPixels32(px);
            tex.Apply();
            glowDot = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100);
            return glowDot;
        }

        /// <summary>Phone layout: true on phones, or with -mobileLayout on the command line (for testing on PC).</summary>
        public static readonly bool Mobile = Application.isMobilePlatform || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-mobileLayout") >= 0;
        /// <summary>The browser build (29 Dec, for iPhones via Safari): no threads and no TCP sockets, so no online play and no parallel search.</summary>
        public static readonly bool Web = Application.platform == RuntimePlatform.WebGLPlayer;
        /// <summary>All UI text is this much larger than the sizes in the code (cards excluded: they have a fixed layout).</summary>
        public static float TextScale = 1.2f;
        /// <summary>Set while building a card so its text keeps its designed size.</summary>
        public static bool SuspendScale;
        static readonly System.Text.RegularExpressions.Regex SizeTag = new System.Text.RegularExpressions.Regex(@"<size=(\d+)>");

        public static int Scaled(int size) => SuspendScale ? size : Mathf.RoundToInt(size * TextScale);
        static string ScaleTags(string text) => SuspendScale || text == null || !text.Contains("<size=") ? text
            : SizeTag.Replace(text, m => $"<size={Scaled(int.Parse(m.Groups[1].Value))}>");

        public enum IconKind { Coin, Sword, Heart, Shield }
        static readonly System.Collections.Generic.Dictionary<IconKind, Sprite> icons = new System.Collections.Generic.Dictionary<IconKind, Sprite>();

        /// <summary>Small drawn icons: a gold coin (in colour), and white sword / heart / shield masks to tint.</summary>
        public static Sprite IconSprite(IconKind kind)
        {
            if (icons.TryGetValue(kind, out var sp)) return sp;
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float Seg(float x, float y, float ax, float ay, float bx, float by)
            {
                float vx = bx - ax, vy = by - ay, t = Mathf.Clamp01(((x - ax) * vx + (y - ay) * vy) / (vx * vx + vy * vy));
                float dx = x - (ax + t * vx), dy = y - (ay + t * vy);
                return Mathf.Sqrt(dx * dx + dy * dy);
            }
            for (int yi = 0; yi < n; yi++)
                for (int xi = 0; xi < n; xi++)
                {
                    float x = (xi + 0.5f) / n, y = (yi + 0.5f) / n;   // 0..1, y up
                    Color c = new Color(1, 1, 1, 0);
                    switch (kind)
                    {
                        case IconKind.Coin:
                        {
                            float d = Mathf.Sqrt((x - 0.5f) * (x - 0.5f) + (y - 0.5f) * (y - 0.5f));
                            float a = Mathf.Clamp01((0.47f - d) * n);
                            Color gold = new Color(0.95f, 0.75f, 0.25f), dark = new Color(0.72f, 0.5f, 0.12f), light = new Color(1f, 0.88f, 0.5f);
                            Color col = d > 0.39f ? dark : Mathf.Abs(d - 0.3f) < 0.025f ? dark : (x - y > 0.25f && d < 0.3f ? light : gold);
                            c = new Color(col.r, col.g, col.b, a);
                            break;
                        }
                        case IconKind.Sword:
                        {
                            float blade = Seg(x, y, 0.34f, 0.34f, 0.9f, 0.9f) - 0.075f * (1 - 0.6f * Mathf.Clamp01((x + y - 0.68f) / 1.12f));
                            float guard = Seg(x, y, 0.16f, 0.46f, 0.46f, 0.16f) - 0.05f;
                            float hilt = Seg(x, y, 0.12f, 0.12f, 0.3f, 0.3f) - 0.045f;
                            float pommel = Mathf.Sqrt((x - 0.1f) * (x - 0.1f) + (y - 0.1f) * (y - 0.1f)) - 0.07f;
                            float d = Mathf.Min(Mathf.Min(blade, guard), Mathf.Min(hilt, pommel));
                            c.a = Mathf.Clamp01(-d * n + 0.5f);
                            break;
                        }
                        case IconKind.Heart:
                        {
                            float hx = (x - 0.5f) * 2.6f, hy = (y - 0.45f) * 2.6f;
                            float f = Mathf.Pow(hx * hx + hy * hy - 1, 3) - hx * hx * hy * hy * hy;
                            c.a = Mathf.Clamp01(-f * 6 + 0.5f);
                            break;
                        }
                        case IconKind.Shield:
                        {
                            float fx = x * 2 - 1, fy = 0.04f + y * 0.92f;
                            float half = fy > 0.5f ? 0.86f : 0.86f * Mathf.Pow(Mathf.Max(0, fy) / 0.5f, 0.6f);
                            float edge = Mathf.Min(half - Mathf.Abs(fx), 0.94f - fy) * n * 0.5f;
                            c.a = Mathf.Clamp01(edge + 0.5f);
                            break;
                        }
                    }
                    px[yi * n + xi] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            return icons[kind] = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
        }

        /// <summary>An icon image (anchored at the centre of <paramref name="parent"/>); the coin keeps its colours.</summary>
        public static Image Icon(Transform parent, IconKind kind, float size, Color? tint = null)
        {
            var img = Node(kind.ToString(), parent).gameObject.AddComponent<Image>();
            img.sprite = IconSprite(kind);
            img.color = kind == IconKind.Coin ? Color.white : (tint ?? Ink);
            img.raycastTarget = false;
            img.preserveAspect = true;
            var r = img.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(size, size);
            return img;
        }

        static Sprite lockSprite;
        /// <summary>A simple padlock (body and shackle), drawn once.</summary>
        public static Sprite LockSprite()
        {
            if (lockSprite != null) return lockSprite;
            const int w = 48, h = 60;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    bool body = fx > 4 && fx < w - 4 && fy > 2 && fy < h * 0.55f;
                    float dx = fx - w / 2f, dy = fy - h * 0.55f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    bool shackle = fy >= h * 0.5f && r > 11 && r < 17.5f;
                    bool hole = Mathf.Abs(dx) < 3.5f && fy > h * 0.2f && fy < h * 0.38f;
                    px[y * w + x] = (body && !hole) || shackle ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                }
            tex.SetPixels32(px);
            tex.Apply();
            lockSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            return lockSprite;
        }

        /// <summary>A padlock icon, anchored at the centre of <paramref name="parent"/> (size in UI units).</summary>
        public static Image LockIcon(Transform parent, float size, Color color)
        {
            var img = Node("Lock", parent).gameObject.AddComponent<Image>();
            img.sprite = LockSprite();
            img.color = color;
            img.raycastTarget = false;
            img.preserveAspect = true;
            var r = img.rectTransform;
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(size * 0.8f, size);
            return img;
        }

        // Palette (dark UI; faction colours match the simulation report's validated dark-mode series).
        public static readonly Color Page = Hex("#121418");
        public static readonly Color Panel = Hex("#1b1f26");
        public static readonly Color Panel2 = Hex("#252a33");
        public static readonly Color Raised = Hex("#343b48");
        public static readonly Color Border = Hex("#3a404c");
        public static readonly Color Ink = Hex("#ece8e1");
        public static readonly Color Muted = Hex("#9aa1ab");
        public static readonly Color Accent = Hex("#e0a85a");
        public static readonly Color Good = Hex("#53c556");
        public static readonly Color Bad = Hex("#eb6263");

        public const string MutedHex = "#9aa1ab";
        public const string AccentHex = "#e0a85a";
        public const string GoodHex = "#53c556";
        public const string BadHex = "#eb6263";

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }

        public static Color FactionColor(string faction)
        {
            switch (faction)
            {
                case "Humans": return Hex("#338ced");
                case "Elves": return Hex("#e76624");
                case "Orcs": return Hex("#00a888");
                case "Undead": return Hex("#9887ef");
                case "Mercenary": return Hex("#c99a5b");
                case "Mages": return Hex("#d070e8");
                case "Inferno": return Hex("#ff5a2a");
                case "Dungeon": return Hex("#b07cf0");
                case "Fortress": return Hex("#7cc46a");
                default: return Muted;
            }
        }

        /// <summary>Card tint per faction (user, 20 Dec): Humans blue, Elves green, Orcs red, Undead darker grey.</summary>
        public static Color CardTint(string faction)
        {
            switch (faction)
            {
                case "Humans": return Hex("#3a74d6");
                case "Elves": return Hex("#3c9a4a");
                case "Orcs": return Hex("#c4453a");
                case "Undead": return Hex("#0e0f12");
                case "Mercenary": return Hex("#a8743a");   // bronze: neutral hired swords
                case "Mages": return Hex("#6a3fa8");       // arcane violet
                case "Inferno": return Hex("#8e2412");     // ember red
                case "Dungeon": return Hex("#3e2463");     // deep violet
                case "Fortress": return Hex("#2f5a2a");    // swamp green
                default: return Panel2;
            }
        }

        /// <summary>A card's background: the panel colour subtly tinted toward the faction's card tint.</summary>
        public static Color CardColor(string faction, float strength = 1) =>
            Color.Lerp(Panel2, CardTint(faction), (faction == "Undead" ? 0.5f : 0.2f) * strength);

        public static string FactionHex(string faction) => "#" + ColorUtility.ToHtmlStringRGB(FactionColor(faction));

        public static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static Image Box(Transform parent, Color color, string name = "Box")
        {
            var img = Node(name, parent).gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        public static UnityEngine.UI.Text Label(Transform parent, string text, int size = 17, Color? color = null,
            TextAnchor align = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal)
        {
            var t = Node("Label", parent).gameObject.AddComponent<UnityEngine.UI.Text>();
            t.font = Font;
            t.text = ScaleTags(text);
            t.fontSize = Scaled(size);
            t.color = color ?? Ink;
            t.alignment = align;
            t.fontStyle = style;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>
        /// A rounded, bevelled button that grows under the pointer and clicks. <paramref name="dim"/> greys it out but keeps it
        /// clickable (so a click can explain why it can't be done). <paramref name="sound"/>: played on click (null: silent,
        /// for buttons whose action plays its own sound).
        /// </summary>
        public static Button Btn(Transform parent, string label, UnityAction onClick, Color? color = null, int size = 16, bool dim = false, string sound = "click")
        {
            var baseColor = color ?? Raised;
            var img = Box(parent, new Color(Mathf.Min(1, baseColor.r * 1.12f), Mathf.Min(1, baseColor.g * 1.12f), Mathf.Min(1, baseColor.b * 1.12f), baseColor.a), "Button");
            Round(img, 8, Shape.Button, shadow: !dim);
            img.gameObject.AddComponent<ButtonFeel>();
            img.raycastTarget = true;
            var b = img.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            var cb = b.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.6f);
            cb.fadeDuration = 0.06f;
            b.colors = cb;
            if (sound != null) b.onClick.AddListener(() => Sfx.Play(sound));
            if (onClick != null) b.onClick.AddListener(onClick);
            var t = Label(img.transform, label, size, dim ? Muted : Ink, TextAnchor.MiddleCenter);
            Stretch(t.rectTransform, 8, 2, 8, 2);
            return b;
        }

        public static void Stretch(RectTransform r, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = new Vector2(left, bottom);
            r.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>Anchors as fractions of the parent (x/y from bottom-left), then pixel insets.</summary>
        public static void Place(RectTransform r, float xMin, float yMin, float xMax, float yMax,
            float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            r.anchorMin = new Vector2(xMin, yMin);
            r.anchorMax = new Vector2(xMax, yMax);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = new Vector2(left, bottom);
            r.offsetMax = new Vector2(-right, -top);
        }

        public static LayoutElement Layout(Component c, float prefW = -1, float prefH = -1, float flexW = -1, float flexH = -1,
            float minW = -1, float minH = -1)
        {
            var le = c.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = prefW;
            le.preferredHeight = prefH;
            le.flexibleWidth = flexW;
            le.flexibleHeight = flexH;
            le.minWidth = minW;
            le.minHeight = minH;
            return le;
        }

        public static HorizontalLayoutGroup Row(Transform parent, float spacing = 8, int padding = 0, string name = "Row")
        {
            var g = Node(name, parent).gameObject.AddComponent<HorizontalLayoutGroup>();
            g.spacing = spacing;
            g.padding = new RectOffset(padding, padding, padding, padding);
            g.childAlignment = TextAnchor.MiddleLeft;
            g.childControlWidth = true;
            g.childControlHeight = true;
            g.childForceExpandWidth = false;
            g.childForceExpandHeight = true;
            return g;
        }

        public static VerticalLayoutGroup Column(Transform parent, float spacing = 8, int padding = 0, string name = "Column")
        {
            var g = Node(name, parent).gameObject.AddComponent<VerticalLayoutGroup>();
            g.spacing = spacing;
            g.padding = new RectOffset(padding, padding, padding, padding);
            g.childAlignment = TextAnchor.UpperLeft;
            g.childControlWidth = true;
            g.childControlHeight = true;
            g.childForceExpandWidth = true;
            g.childForceExpandHeight = false;
            return g;
        }

        /// <summary>An empty element that soaks up spare space in a layout group.</summary>
        public static void Spacer(Transform parent, float flexW = 0, float flexH = 0) =>
            Layout(Node("Spacer", parent), flexW: flexW, flexH: flexH);

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i).gameObject;
                child.SetActive(false);
                if (Application.isPlaying) Object.Destroy(child);
                else Object.DestroyImmediate(child);
            }
        }
    }
}
