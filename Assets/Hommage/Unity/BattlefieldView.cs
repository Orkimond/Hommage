using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>
    /// The ground a fight is on (user, 26 Dec): each battlefield has its own backdrop behind both lanes, with an ambient
    /// animation that suits it (falling leaves in the Old Forest, mist on the Marsh, ripples at the River Ford, the War
    /// Drums' beat...), and plains when there is no battlefield. Pictures: Resources/BattlefieldArt/&lt;Battlefield&gt;.png,
    /// "Plains" for none (private placeholders, git-ignored); without a picture the lane keeps its soft glow.
    /// </summary>
    public static class BattlefieldView
    {
        static readonly Dictionary<string, Texture2D> art = new Dictionary<string, Texture2D>();

        public static string Key(string battlefield) => string.IsNullOrEmpty(battlefield) ? "Plains" : battlefield;

        public static Texture2D Art(string battlefield)
        {
            string key = Key(battlefield);
            if (!art.TryGetValue(key, out var t)) art[key] = t = Resources.Load<Texture2D>("BattlefieldArt/" + key);
            return t;
        }

        /// <summary>
        /// Puts the battlefield under a lane's contents (the lane is clipped to its rounded shape). The upper lane shows the
        /// picture's horizon, the lower one its ground. Returns false when there is no picture for it.
        /// </summary>
        public static bool Build(RectTransform lane, string battlefield, bool upper)
        {
            if (lane.GetComponent<Mask>() == null) lane.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            var host = Ui.Node("Battlefield", lane);
            Ui.Stretch(host);
            host.SetAsFirstSibling();
            var tex = Art(battlefield);
            if (tex != null)
            {
                var img = Ui.Node("Backdrop", host).gameObject.AddComponent<RawImage>();
                img.texture = tex;
                img.raycastTarget = false;
                img.color = new Color(0.62f, 0.62f, 0.65f, 1);   // darker, so the cards stand out
                Ui.Stretch(img.rectTransform);
                img.gameObject.AddComponent<BackdropBand>().Upper = upper;
            }
            var amb = Ui.Node("Ambience", host).gameObject.AddComponent<BattlefieldAmbience>();
            Ui.Stretch((RectTransform)amb.transform);
            amb.Kind = Key(battlefield);
            var shade = Ui.Node("Shade", host).gameObject.AddComponent<RawImage>();   // the lane's name stays readable
            shade.texture = Shade();
            shade.raycastTarget = false;
            Ui.Stretch(shade.rectTransform);
            return tex != null;
        }

        static Texture2D shade;

        /// <summary>Dark at the top (under the lane's name), a little at the bottom, clear in between.</summary>
        static Texture2D Shade()
        {
            if (shade != null) return shade;
            shade = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 64; y++)
            {
                float t = y / 63f;   // 0 at the bottom
                float a = Mathf.Max(0.6f * Mathf.InverseLerp(0.62f, 1f, t), 0.3f * Mathf.InverseLerp(0.3f, 0f, t));
                shade.SetPixel(0, y, new Color(0.02f, 0.03f, 0.05f, a));
            }
            shade.Apply();
            return shade;
        }

        // ------------------------------------------------------------ the Narrow Pass's mountains

        static Texture2D wall, range;

        /// <summary>A massif: the wall of the pass, behind the 3rd unit.</summary>
        public static Texture2D Wall() => wall != null ? wall : wall = Mountains(256, 256, false, null, u =>
        {
            float body = Mathf.Pow(Mathf.Max(0, 1 - Mathf.Abs(u - 0.5f) * 2f), 0.65f);
            return body * (0.93f + 0.7f * Rough(u, 4.1f, 1.2f));
        });

        /// <summary>The mountains the units beyond the 3rd stand in: a pale far range behind a rocky near one; repeats sideways.</summary>
        public static Texture2D Range() => range != null ? range : range = Mountains(512, 256, true,
            u => 0.74f + Rough(u, 1.3f, 0.8f), u => 0.44f + 0.85f * Rough(u, 2.9f, 1.2f));

        /// <summary>A rough line that repeats every 1: broad swells with finer detail (whole-number frequencies).</summary>
        static float Rough(float u, float seed, float detail)
        {
            int[] f = { 2, 3, 5, 9, 17, 33 };
            float[] a = { 0.15f, 0.1f, 0.06f, 0.035f, 0.018f, 0.009f };
            float h = 0;
            for (int i = 0; i < f.Length; i++) h += a[i] * (i >= 3 ? detail : 1) * Mathf.Sin(2 * Mathf.PI * f[i] * u + seed * (i + 1) * 1.7f);
            return h;
        }

        /// <summary>Mountains drawn once: an optional far range (pale, hazy) and a near range of rock lit from the left, with
        /// layers in the rock and snow on the high tops; clear sky.</summary>
        static Texture2D Mountains(int W, int H, bool repeat, System.Func<float, float> far, System.Func<float, float> near)
        {
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[W * H];
            if (far != null) Layer(px, W, H, far, repeat, new Color(0.64f, 0.68f, 0.76f), new Color(0.4f, 0.44f, 0.53f), 0.82f, 11);
            Layer(px, W, H, near, repeat, new Color(0.58f, 0.5f, 0.41f), new Color(0.22f, 0.19f, 0.16f), 1f, 37);
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static void Layer(Color[] px, int W, int H, System.Func<float, float> height, bool repeat, Color top, Color foot, float alpha, float seed)
        {
            var h = new float[W];
            for (int x = 0; x < W; x++) h[x] = Mathf.Clamp01(height(x / (float)W)) * (H - 2);
            int Wrap(int x) => repeat ? (x % W + W) % W : Mathf.Clamp(x, 0, W - 1);
            // the light follows the big shapes: the slope of a smoothed outline (two box blurs), not of every small bump
            var smooth = (float[])h.Clone();
            for (int pass = 0; pass < 2; pass++)
            {
                var next = new float[W];
                for (int x = 0; x < W; x++) { float sum = 0; for (int k = -10; k <= 10; k++) sum += smooth[Wrap(x + k)]; next[x] = sum / 21f; }
                smooth = next;
            }
            var snow = new Color(0.9f, 0.92f, 0.96f);
            for (int x = 0; x < W; x++)
            {
                float slope = (smooth[Wrap(x + 2)] - smooth[Wrap(x - 2)]) / 4f;
                float lit = Mathf.Clamp(slope * 0.35f, -0.3f, 0.3f);   // faces rising to the right look left, into the light
                for (int y = 0; y < H && y < h[x]; y++)
                {
                    float depth = (h[x] - y) / Mathf.Max(1f, h[x]);
                    var c = Color.Lerp(top, foot, Mathf.Pow(depth, 0.8f)) * (1 + lit);
                    float strata = Mathf.PerlinNoise(x * 0.018f + seed, y * 0.11f) * 0.12f - 0.06f;   // layers in the rock
                    float grain = Mathf.PerlinNoise(x * 0.16f, y * 0.16f + seed) * 0.06f - 0.03f;
                    c += new Color(strata + grain, strata + grain, strata + grain);
                    if (h[x] > H * 0.68f && y > h[x] - H * 0.075f - 9 * Mathf.PerlinNoise(x * 0.09f, seed))
                        c = Color.Lerp(c, snow * (1 + lit * 0.5f), 0.9f);
                    float a = alpha * Mathf.Clamp01((h[x] - y) / 1.3f);
                    var under = px[y * W + x];
                    float outA = a + under.a * (1 - a);
                    px[y * W + x] = outA <= 0 ? new Color(0, 0, 0, 0)
                        : new Color((c.r * a + under.r * under.a * (1 - a)) / outA, (c.g * a + under.g * under.a * (1 - a)) / outA, (c.b * a + under.b * under.a * (1 - a)) / outA, outA);
                }
            }
        }
    }

    /// <summary>Shows the band of a battlefield picture that fits its lane: the horizon in the upper lane, the ground in the lower.</summary>
    public sealed class BackdropBand : MonoBehaviour
    {
        public bool Upper;
        Vector2 last;
        RawImage img;

        void LateUpdate()
        {
            if (img == null) img = GetComponent<RawImage>();
            var r = ((RectTransform)transform).rect;
            var size = new Vector2(r.width, r.height);
            if (img.texture == null || r.height < 1 || size == last) return;
            last = size;
            float a = r.width / r.height, ia = img.texture.width / (float)img.texture.height;
            if (a >= ia)
            {
                float h = ia / a;
                float y0 = Upper ? 1 - h - 0.015f : 0.38f - h / 2;
                img.uvRect = new Rect(0, Mathf.Clamp(y0, 0, 1 - h), 1, h);
            }
            else
            {
                float w = a / ia;
                img.uvRect = new Rect(0.5f - w / 2, 0, w, 1);
            }
        }
    }

    /// <summary>
    /// A battlefield's ambient animation, as soft UI motes under the cards: drifting cloud shadows (plains), wind (Open
    /// Plains), falling leaves (Old Forest), mist and bubbles (Marsh), ripples and glints (River Ford), dust and falling
    /// pebbles (Narrow Pass), a drum beat and embers (War Drums), dust (Drill), rising motes (Fresh Recruits).
    /// </summary>
    public sealed class BattlefieldAmbience : MonoBehaviour
    {
        public string Kind;

        sealed class Mote
        {
            public RectTransform R;
            public Image I;
            public Vector2 Pos, Vel;
            public float Age, Life, Spin, Sway, Phase, Peak;
            public Color C;
            public bool Gravity;
        }

        const int MaxMotes = 60;
        readonly List<Mote> motes = new List<Mote>();
        readonly Dictionary<string, float> timers = new Dictionary<string, float>();
        Image pulse;
        bool warmed;
        float clock;

        void Update()
        {
            var r = ((RectTransform)transform).rect;
            if (r.width < 4 || r.height < 4) return;
            if (!warmed)
            {
                warmed = true;   // start as if it had been going for a while
                for (int i = 0; i < 40; i++) Tick(r, 0.5f);
            }
            Tick(r, Mathf.Min(Time.unscaledDeltaTime, 0.1f));
        }

        void Tick(Rect r, float dt)
        {
            clock += dt;
            if (motes.Count < MaxMotes) Spawn(r, dt);
            for (int i = motes.Count - 1; i >= 0; i--)
            {
                var m = motes[i];
                m.Age += dt;
                if (m.Gravity) m.Vel.y -= 240 * dt;
                m.Pos += m.Vel * dt;
                m.R.anchoredPosition = m.Pos + new Vector2(Mathf.Sin(clock * 2.1f + m.Phase) * m.Sway, 0);
                if (m.Spin != 0) m.R.localRotation = Quaternion.Euler(0, 0, m.Phase * 57f + m.Age * m.Spin);
                float ramp = Mathf.Min(0.8f, m.Life * 0.25f);
                float fade = Mathf.Clamp01(Mathf.Min(m.Age / ramp, (m.Life - m.Age) / ramp));
                m.I.color = new Color(m.C.r, m.C.g, m.C.b, m.Peak * fade);
                if (m.Age >= m.Life) { Destroy(m.R.gameObject); motes.RemoveAt(i); }
            }
            if (pulse != null)
            {
                // the drums: boom, boom ... boom, boom
                float beat = clock % 1.3f;
                float k = Mathf.Exp(-beat * 9f) + (beat > 0.32f ? 0.7f * Mathf.Exp(-(beat - 0.32f) * 9f) : 0);
                pulse.color = new Color(0.95f, 0.25f, 0.1f, 0.26f * k);
            }
        }

        bool Every(string key, float interval, float dt)
        {
            timers.TryGetValue(key, out float t);
            t += dt;
            bool fire = t >= interval;
            timers[key] = fire ? Random.Range(-0.3f, 0.2f) * interval : t;
            return fire;
        }

        Mote Add(Sprite sprite, Vector2 pos, Vector2 size, Vector2 vel, Color c, float life)
        {
            var img = Ui.Node("Mote", transform).gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            img.color = new Color(c.r, c.g, c.b, 0);
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            var m = new Mote { R = rt, I = img, Pos = pos, Vel = vel, Life = Mathf.Max(0.2f, life), C = c, Peak = c.a, Phase = Random.value * 6.28f };
            motes.Add(m);
            return m;
        }

        void Cloud(float W, float H, float speed, float alpha)
        {
            var size = new Vector2(W * Random.Range(0.25f, 0.4f), H * Random.Range(0.8f, 1.2f));
            Add(Ui.GlowSprite(), new Vector2(-W / 2 - size.x / 2, Random.Range(-H * 0.3f, H * 0.3f)), size, new Vector2(speed, 0), new Color(0, 0, 0.03f, alpha), (W + size.x) / speed);
        }

        void Spawn(Rect r, float dt)
        {
            float W = r.width, H = r.height, s = Mathf.Clamp(H / 300f, 0.6f, 1.6f);
            var glow = Ui.GlowSprite();
            switch (Kind)
            {
                case "Plains":
                    if (Every("cloud", 7f, dt)) Cloud(W, H, 16 * s, 0.24f);
                    break;
                case "Open Plains":
                    if (Every("cloud", 4.5f, dt)) Cloud(W, H, 30 * s, 0.2f);
                    if (Every("wind", 0.3f, dt))
                    {
                        float sp = Random.Range(260f, 380f) * s, len = Random.Range(60f, 140f) * s;
                        Add(null, new Vector2(-W / 2 - len, Random.Range(-H / 2, H / 2 - 40)), new Vector2(len, 2), new Vector2(sp, 0), new Color(1, 1, 0.94f, 0.22f), (W + 2 * len) / sp);
                    }
                    break;
                case "Old Forest":
                    if (Every("leaf", 0.3f, dt))
                    {
                        var c = Random.Range(0, 3) == 0 ? new Color(0.55f, 0.65f, 0.2f, 0.8f) : Random.value < 0.5f ? new Color(0.85f, 0.55f, 0.18f, 0.85f) : new Color(0.6f, 0.34f, 0.12f, 0.85f);
                        var v = new Vector2(Random.Range(10f, 35f), -Random.Range(28f, 48f)) * s;
                        var m = Add(null, new Vector2(Random.Range(-W / 2, W / 2), H / 2 + 8), new Vector2(12, 6) * s, v, c, (H + 24) / -v.y);
                        m.Spin = Random.Range(-160f, 160f);
                        m.Sway = Random.Range(6f, 16f) * s;
                    }
                    break;
                case "Marsh":
                    if (Every("mist", 2.2f, dt))
                    {
                        float sp = Random.Range(12f, 24f) * s;
                        Add(glow, new Vector2(-W / 2 - W * 0.18f, Random.Range(-H / 2, H * 0.1f)), new Vector2(W * 0.36f, H * 0.5f), new Vector2(sp, 0), new Color(0.85f, 0.95f, 0.88f, 0.17f), W * 1.36f / sp);
                    }
                    if (Every("bubble", 0.6f, dt))
                        Add(glow, new Vector2(Random.Range(-W / 2, W / 2), Random.Range(-H / 2, -H * 0.1f)), new Vector2(7, 7) * s, new Vector2(0, 14 * s), new Color(0.7f, 0.9f, 0.55f, 0.6f), 1.4f);
                    break;
                case "River Ford":
                    if (Every("ripple", 0.12f, dt))
                        Add(null, new Vector2(Random.Range(-W / 2, W / 2), Random.Range(-H / 2, H / 2 - 40)), new Vector2(Random.Range(30f, 80f) * s, 2), new Vector2(Random.Range(25f, 55f) * s, 0), new Color(0.85f, 0.95f, 1f, 0.3f), Random.Range(1.5f, 2.8f));
                    if (Every("glint", 0.25f, dt))
                        Add(glow, new Vector2(Random.Range(-W / 2, W / 2), Random.Range(-H / 2, H / 2 - 40)), new Vector2(10, 10) * s, Vector2.zero, new Color(1, 1, 1, 0.7f), 0.6f);
                    break;
                case "Narrow Pass":
                    if (Every("dust", 1.6f, dt))
                        Add(glow, new Vector2(Random.Range(-W * 0.1f, W / 2), Random.Range(-H / 2, 0)), new Vector2(W * 0.12f, H * 0.25f), new Vector2(-Random.Range(6f, 14f) * s, 3 * s), new Color(0.75f, 0.65f, 0.5f, 0.17f), 5f);
                    if (Every("pebble", 0.9f, dt))
                    {
                        var m = Add(null, new Vector2(Random.Range(-W * 0.05f, W / 2), H / 2), new Vector2(4, 4) * s, new Vector2(Random.Range(-10f, 10f), -20) * s, new Color(0.55f, 0.5f, 0.45f, 0.9f), 1.4f);
                        m.Gravity = true;
                        m.Spin = 220;
                    }
                    break;
                case "War Drums":
                    if (pulse == null)
                    {
                        pulse = Ui.Node("Beat", transform).gameObject.AddComponent<Image>();
                        pulse.sprite = glow;
                        pulse.raycastTarget = false;
                        pulse.color = new Color(0, 0, 0, 0);
                        Ui.Stretch(pulse.rectTransform, -W * 0.15f, -H * 0.5f, -W * 0.15f, -H * 0.5f);
                    }
                    if (Every("ember", 0.4f, dt))
                    {
                        var m = Add(glow, new Vector2(Random.Range(-W / 2, W / 2), -H / 2 - 4), new Vector2(6, 6) * s, new Vector2(Random.Range(-6f, 6f), Random.Range(25f, 45f)) * s, new Color(1f, 0.6f, 0.2f, 0.8f), Random.Range(2.5f, 4f));
                        m.Sway = 8 * s;
                    }
                    break;
                case "Drill":
                    if (Every("dust", 0.9f, dt))
                    {
                        float sp = Random.Range(8f, 20f) * s * (Random.value < 0.5f ? -1 : 1);
                        Add(glow, new Vector2(Random.Range(-W / 2, W / 2), -H / 2 + Random.Range(0, H * 0.3f)), new Vector2(W * 0.14f, H * 0.28f), new Vector2(sp, 2 * s), new Color(0.78f, 0.66f, 0.48f, 0.2f), 5f);
                    }
                    break;
                case "Fresh Recruits":
                    if (Every("mote", 0.18f, dt))
                    {
                        var c = Random.value < 0.5f ? new Color(1f, 0.9f, 0.45f, 0.75f) : new Color(0.7f, 1f, 0.55f, 0.7f);
                        var m = Add(glow, new Vector2(Random.Range(-W / 2, W / 2), -H / 2 + Random.Range(0, H * 0.5f)), new Vector2(7, 7) * s, new Vector2(Random.Range(-5f, 5f), Random.Range(14f, 28f)) * s, c, Random.Range(2.5f, 4.5f));
                        m.Sway = 6 * s;
                    }
                    break;
            }
        }
    }
}
