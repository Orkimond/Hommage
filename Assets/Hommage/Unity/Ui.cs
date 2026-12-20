using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>Helpers for building uGUI from code: no prefabs or imported assets needed.</summary>
    public static class Ui
    {
        static Font font;
        public static Font Font => font != null ? font : (font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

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
            t.text = text;
            t.fontSize = size;
            t.color = color ?? Ink;
            t.alignment = align;
            t.fontStyle = style;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>A flat button. <paramref name="dim"/> greys it out but keeps it clickable (so a click can explain why it can't be done).</summary>
        public static Button Btn(Transform parent, string label, UnityAction onClick, Color? color = null, int size = 16, bool dim = false)
        {
            var img = Box(parent, color ?? Raised, "Button");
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
