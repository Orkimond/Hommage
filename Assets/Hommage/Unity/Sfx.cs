using System.Collections.Generic;
using UnityEngine;

namespace Hommage.UnityUI
{
    /// <summary>
    /// Sound effects (Kenney CC0 packs, see Assets/Hommage/Audio/CREDITS.txt). Clips live in Resources/Sfx named
    /// "key_n.ogg"; Play("hit") picks one of the hit_* variants at random with a slight pitch change, so repeats
    /// don't sound mechanical. Per-file volumes even out the packs' loudness (measured: louder files play quieter).
    /// </summary>
    public sealed class Sfx : MonoBehaviour
    {
        static Sfx instance;
        readonly Dictionary<string, List<AudioClip>> clips = new Dictionary<string, List<AudioClip>>();
        AudioSource[] voices;
        int next;
        readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>();

        /// <summary>Loudness balance from the files' RMS (0.08 / rms, at most 1).</summary>
        static readonly Dictionary<string, float> FileVolume = new Dictionary<string, float>
        {
            ["block_1"] = 0.88f, ["block_2"] = 0.80f, ["build_1"] = 1.00f, ["build_2"] = 0.86f, ["card_1"] = 1.00f, ["card_2"] = 1.00f, ["card_3"] = 1.00f,
            ["cleave_1"] = 1.00f, ["click_1"] = 0.48f, ["close_1"] = 0.53f, ["coins_1"] = 1.00f, ["coins_2"] = 1.00f, ["confirm_1"] = 0.44f,
            ["death_1"] = 0.58f, ["death_2"] = 0.60f, ["draw_1"] = 0.41f, ["error_1"] = 0.52f, ["event_1"] = 0.45f, ["heal_1"] = 0.41f,
            ["heavyhit_1"] = 0.63f, ["heavyhit_2"] = 0.60f, ["hit_1"] = 0.58f, ["hit_2"] = 0.56f, ["hit_3"] = 0.69f, ["income_1"] = 1.00f,
            ["item_1"] = 0.94f, ["losefight_1"] = 0.58f, ["losegame_1"] = 0.46f, ["machine_1"] = 0.77f, ["open_1"] = 0.53f, ["pair_1"] = 1.00f,
            ["potion_1"] = 0.71f, ["revive_1"] = 1.00f, ["shoot_1"] = 1.00f, ["shoot_2"] = 0.76f, ["spear_1"] = 0.96f, ["winfight_1"] = 0.46f,
            ["wingame_1"] = 0.44f,
        };

        /// <summary>Mix: interface sounds sit under the fight; jingles a little above.</summary>
        static float Group(string key)
        {
            switch (key)
            {
                case "click": case "open": case "close": case "error": return 0.55f;
                case "wingame": case "losegame": case "winfight": case "losefight": case "draw": case "event": return 0.85f;
                case "card": case "pair": return 0.8f;
                default: return 0.75f;
            }
        }

        public static bool Muted
        {
            get => PlayerPrefs.GetInt("hommage.muted", 0) == 1;
            set { PlayerPrefs.SetInt("hommage.muted", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static float MasterVolume = 0.9f;

        static Sfx Instance
        {
            get
            {
                if (instance != null) return instance;
                var go = new GameObject("Sfx");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<Sfx>();
                instance.Load();
                return instance;
            }
        }

        void Load()
        {
            voices = new AudioSource[10];
            for (int i = 0; i < voices.Length; i++)
            {
                voices[i] = gameObject.AddComponent<AudioSource>();
                voices[i].playOnAwake = false;
                voices[i].spatialBlend = 0;
            }
            foreach (var clip in Resources.LoadAll<AudioClip>("Sfx"))
            {
                int us = clip.name.LastIndexOf('_');
                string key = us > 0 ? clip.name.Substring(0, us) : clip.name;
                if (!clips.TryGetValue(key, out var list)) clips[key] = list = new List<AudioClip>();
                list.Add(clip);
            }
        }

        /// <summary>Plays one variant of <paramref name="key"/>. Repeats of the same key within <paramref name="minGap"/> seconds are dropped (fast fights).</summary>
        public static void Play(string key, float volume = 1f, float pitchJitter = 0.06f, float minGap = 0.04f)
        {
            if (Muted || string.IsNullOrEmpty(key)) return;
            var s = Instance;
            if (!s.clips.TryGetValue(key, out var list) || list.Count == 0) return;
            float now = Time.unscaledTime;
            if (s.lastPlayed.TryGetValue(key, out float last) && now - last < minGap) return;
            s.lastPlayed[key] = now;
            var clip = list[Random.Range(0, list.Count)];
            var v = s.voices[s.next];
            s.next = (s.next + 1) % s.voices.Length;
            v.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            float fileVol = FileVolume.TryGetValue(clip.name, out float fv) ? fv : 0.7f;
            v.PlayOneShot(clip, Mathf.Clamp01(volume * fileVol * Group(key) * MasterVolume));
        }
    }

    /// <summary>
    /// Background music (RandomMind's CC0 medieval loops, Resources/Music): the tracks play in turn, quietly, fading in at
    /// the start. Its own on/off switch, separate from the sound effects.
    /// </summary>
    public sealed class Music : MonoBehaviour
    {
        static Music instance;
        AudioSource source;
        AudioClip[] tracks;
        int next;
        float fade;

        /// <summary>Per-track level (the loops differ in loudness).</summary>
        static float TrackVolume(string name) => name.Contains("tower") ? 0.24f : 0.32f;

        public static bool Muted
        {
            get => PlayerPrefs.GetInt("hommage.music.muted", 0) == 1;
            set
            {
                PlayerPrefs.SetInt("hommage.music.muted", value ? 1 : 0);
                PlayerPrefs.Save();
                if (instance != null && instance.source != null) { if (value) instance.source.Stop(); else instance.PlayNext(); }
            }
        }

        public static void Begin()
        {
            if (instance != null) return;
            var go = new GameObject("Music");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<Music>();
        }

        void Start()
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0;
            tracks = Resources.LoadAll<AudioClip>("Music");
            System.Array.Sort(tracks, (a, b) => string.CompareOrdinal(a.name, b.name));
            if (!Muted) PlayNext();
        }

        void PlayNext()
        {
            if (tracks == null || tracks.Length == 0 || source == null) return;
            var clip = tracks[next % tracks.Length];
            next++;
            source.clip = clip;
            source.volume = 0;
            fade = 0;
            source.Play();
        }

        void Update()
        {
            if (source == null || Muted || tracks == null || tracks.Length == 0) return;
            if (!source.isPlaying) { PlayNext(); return; }
            fade = Mathf.Min(1, fade + Time.unscaledDeltaTime / 3f);   // 3-second fade-in for each track
            source.volume = TrackVolume(source.clip.name) * fade;
        }
    }
}
