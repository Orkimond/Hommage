using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>Easing helpers (time in 0..1).</summary>
    public static class Ease
    {
        public static float OutBack(float t, float s = 1.7f) { t -= 1; return t * t * ((s + 1) * t + s) + 1; }
        public static float OutCubic(float t) { t = 1 - t; return 1 - t * t * t; }
        public static float InOutSine(float t) => -(Mathf.Cos(Mathf.PI * t) - 1) / 2;
    }

    /// <summary>Buttons grow a little under the pointer and press in when clicked (unscaled time, so it works while paused).</summary>
    public sealed class ButtonFeel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public float Hover = 1.035f, Press = 0.95f;
        float target = 1, current = 1;
        bool over;

        public void OnPointerEnter(PointerEventData e) { over = true; target = Hover; }
        public void OnPointerExit(PointerEventData e) { over = false; target = 1; }
        public void OnPointerDown(PointerEventData e) { target = Press; }
        public void OnPointerUp(PointerEventData e) { target = over ? Hover : 1; }

        void Update()
        {
            if (Mathf.Abs(current - target) < 0.0005f) return;
            current = Mathf.Lerp(current, target, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 22));
            transform.localScale = new Vector3(current, current, 1);
        }
    }

    /// <summary>Scales and fades an element in once (popups, newly bought cards, banners).</summary>
    public sealed class PopIn : MonoBehaviour
    {
        public float Duration = 0.22f, From = 0.86f, Delay;
        public bool Fade = true;
        float t;
        CanvasGroup group;

        void Start()
        {
            if (Fade) { group = GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>(); group.alpha = 0; }
            transform.localScale = Vector3.one * From;
        }

        void Update()
        {
            t += Time.unscaledDeltaTime;
            float x = Mathf.Clamp01((t - Delay) / Duration);
            float s = Mathf.LerpUnclamped(From, 1, Ease.OutBack(x));
            transform.localScale = new Vector3(s, s, 1);
            if (group != null) group.alpha = Mathf.Clamp01(x * 2);
            if (x >= 1) { transform.localScale = Vector3.one; if (group != null) group.alpha = 1; Destroy(this); }
        }
    }

    /// <summary>Slides in from an offset and fades in, after a delay (29 Dec: the two sides of the "vs" card). For a node
    /// whose parent is no layout group (a layout would put it back).</summary>
    public sealed class SlideIn : MonoBehaviour
    {
        public Vector2 From;
        public float Duration = 0.38f, Delay;
        float t;
        CanvasGroup group;
        RectTransform rt;

        void Start()
        {
            rt = (RectTransform)transform;
            group = GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0;
            rt.anchoredPosition = From;
        }

        void Update()
        {
            t += Time.unscaledDeltaTime;
            float x = Mathf.Clamp01((t - Delay) / Duration);
            rt.anchoredPosition = Vector2.LerpUnclamped(From, Vector2.zero, Ease.OutBack(x, 1.1f));
            group.alpha = Mathf.Clamp01(x * 2.5f);
            if (x >= 1) { rt.anchoredPosition = Vector2.zero; group.alpha = 1; Destroy(this); }
        }
    }

    /// <summary>A slam (29 Dec: the "VS"): big and faint, it drops to size faster and faster, lands with a thud and a bounce.</summary>
    public sealed class Slam : MonoBehaviour
    {
        public float From = 2.6f, Duration = 0.2f, Delay = 0.3f;
        public string Sound = "heavyhit";
        float t;
        CanvasGroup group;

        void Start()
        {
            group = GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0;
            transform.localScale = Vector3.one * From;
        }

        void Update()
        {
            t += Time.unscaledDeltaTime;
            if (t < Delay) return;
            float x = Mathf.Clamp01((t - Delay) / Duration);
            float s = Mathf.Lerp(From, 1, x * x);
            transform.localScale = new Vector3(s, s, 1);
            group.alpha = Mathf.Clamp01(x * 3);
            if (x >= 1)
            {
                transform.localScale = Vector3.one;
                group.alpha = 1;
                if (!string.IsNullOrEmpty(Sound)) Sfx.Play(Sound, pitchJitter: 0);
                gameObject.AddComponent<Bump>().Peak = 1.14f;
                Destroy(this);
            }
        }
    }

    /// <summary>A short bump: 1 → Peak → 1 (a card you just bought, a stat that changed).</summary>
    public sealed class Bump : MonoBehaviour
    {
        public float Peak = 1.12f, Duration = 0.3f, Delay;
        float t;

        void Update()
        {
            t += Time.unscaledDeltaTime;
            float x = Mathf.Clamp01((t - Delay) / Duration);
            float s = 1 + (Peak - 1) * Mathf.Sin(x * Mathf.PI);
            transform.localScale = new Vector3(s, s, 1);
            if (x >= 1) { transform.localScale = Vector3.one; Destroy(this); }
        }
    }

    /// <summary>The pale "damage ghost" on a health bar: it drains from the old health to the new after a short pause.</summary>
    public sealed class GhostBar : MonoBehaviour
    {
        public float From, To, Delay = 0.15f, Duration = 0.4f;
        float t;
        Image img;

        void Start() => img = GetComponent<Image>();

        void Update()
        {
            t += Time.deltaTime;
            float x = Mathf.Clamp01((t - Delay) / Duration);
            var r = (RectTransform)transform;
            r.anchorMax = new Vector2(Mathf.Lerp(From, To, Ease.OutCubic(x)), 1);
            if (img != null) { var c = img.color; c.a = 0.85f * (1 - x * 0.5f); img.color = c; }
            if (x >= 1) Destroy(gameObject);
        }
    }

    /// <summary>A number that rolls from one value to another (the gold counter).</summary>
    public sealed class RollingNumber : MonoBehaviour
    {
        public Text Label;
        public string Format = "{0}";
        public int From, To;
        public float Duration = 0.45f;
        float t;

        void Update()
        {
            t += Time.unscaledDeltaTime;
            float x = Mathf.Clamp01(t / Duration);
            if (Label != null) Label.text = string.Format(Format, Mathf.RoundToInt(Mathf.Lerp(From, To, Ease.OutCubic(x))));
            if (x >= 1) Destroy(this);
        }
    }

    /// <summary>
    /// The end-of-fight banner: waits until the fight animation has caught up, then sweeps in with its jingle.
    /// A fight result fades away after a moment; the game result stays.
    /// </summary>
    public sealed class ResultBanner : MonoBehaviour
    {
        public Func<bool> Ready;
        public string Sound;
        public bool Stay;
        /// <summary>Seconds fully shown before fading (when not staying).</summary>
        public float Hold = 2.2f;
        public RectTransform Strip;
        CanvasGroup group;
        float t = -1;
        static object lastFor;
        public object For;

        void Start()
        {
            group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0;
            group.blocksRaycasts = false;
        }

        void Update()
        {
            if (t < 0)
            {
                if (Ready != null && !Ready()) return;
                t = 0;
                if (!ReferenceEquals(lastFor, For)) { lastFor = For; Sfx.Play(Sound, pitchJitter: 0); }
            }
            t += Time.unscaledDeltaTime;
            float inX = Mathf.Clamp01(t / 0.35f);
            float a = Ease.OutCubic(inX);
            if (!Stay && t > Hold) a *= 1 - Mathf.Clamp01((t - Hold) / 0.5f);
            group.alpha = a;
            if (Strip != null) Strip.localScale = new Vector3(Mathf.Lerp(0.6f, 1f, Ease.OutBack(inX)), Mathf.Lerp(0.3f, 1f, Ease.OutCubic(inX)), 1);
            if (!Stay && t > Hold + 0.6f) gameObject.SetActive(false);
        }
    }

    /// <summary>A few faint embers drifting up the backdrop (atmosphere; cheap: a handful of soft dots).</summary>
    public sealed class Embers : MonoBehaviour
    {
        public int Count = 26;
        RectTransform[] dots;
        Image[] images;
        Vector2[] speed;
        float[] phase;
        RectTransform area;

        void Start()
        {
            area = (RectTransform)transform;
            dots = new RectTransform[Count];
            images = new Image[Count];
            speed = new Vector2[Count];
            phase = new float[Count];
            for (int i = 0; i < Count; i++)
            {
                var img = Ui.Node("Ember", transform).gameObject.AddComponent<Image>();
                img.sprite = Ui.GlowSprite();
                img.raycastTarget = false;
                images[i] = img;
                dots[i] = img.rectTransform;
                dots[i].anchorMin = dots[i].anchorMax = Vector2.zero;
                Respawn(i, UnityEngine.Random.value);
            }
        }

        void Respawn(int i, float height)
        {
            var size = area.rect.size;
            float d = UnityEngine.Random.Range(5f, 14f);
            dots[i].sizeDelta = new Vector2(d, d);
            dots[i].anchoredPosition = new Vector2(UnityEngine.Random.value * size.x, height * size.y - 20);
            speed[i] = new Vector2(UnityEngine.Random.Range(-6f, 6f), UnityEngine.Random.Range(8f, 22f));
            phase[i] = UnityEngine.Random.value * 10;
        }

        void Update()
        {
            if (dots == null) return;
            float h = area.rect.height, dt = Time.unscaledDeltaTime, now = Time.unscaledTime;
            for (int i = 0; i < Count; i++)
            {
                var p = dots[i].anchoredPosition + speed[i] * dt + new Vector2(Mathf.Sin(now * 0.7f + phase[i]) * 4 * dt, 0);
                dots[i].anchoredPosition = p;
                float life = Mathf.Clamp01(p.y / Mathf.Max(1, h));
                float a = 0.22f * Mathf.Sin(life * Mathf.PI) * (0.7f + 0.3f * Mathf.Sin(now * 3 + phase[i] * 5));
                images[i].color = new Color(1f, 0.62f, 0.28f, Mathf.Max(0, a));
                if (p.y > h + 20) Respawn(i, 0);
            }
        }
    }
}
