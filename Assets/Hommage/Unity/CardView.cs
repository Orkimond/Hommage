using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Hommage.UnityUI
{
    /// <summary>
    /// A unit card: name top left, cost top right, art in the middle, attack middle-left, armour middle-centre (if any),
    /// health middle-right, keywords below (hover a keyword for its rules text).
    /// Art: put Assets/Hommage/Art/Resources/UnitArt/&lt;Unit Name&gt;.png to use your own image; otherwise a faction-coloured monogram is drawn.
    /// </summary>
    public static class CardView
    {
        static readonly Color AttackColor = Ui.Hex("#b9473f"), HealthColor = Ui.Hex("#3f8f4f"), ArmorColor = Ui.Hex("#6b7380"), CostColor = Ui.Hex("#d9a441");
        static readonly Dictionary<string, Texture2D> art = new Dictionary<string, Texture2D>();

        public static readonly Dictionary<string, string> KeywordText = new Dictionary<string, string>
        {
            ["Armor"] = "Armor x: takes x less damage from every hit.",
            ["Heavy"] = "Heavy: its hits ignore all armor. Heavy x: ignores x armor.",
            ["Heavy Armor"] = "Heavy Armor x: takes x less damage from every hit, and Heavy does not reduce it (Pierce still deals at least 1).",
            ["Pierce"] = "Pierce: its hits always deal at least 1 damage, whatever the armor.",
            ["Spear"] = "Spear: when killed by a non-ranged attack, it strikes its killer back.",
            ["Shield"] = "Shield: one Shield unit waits aside and is placed at the back of your queue when you play your first card.",
            ["Ranged"] = "Ranged: attacks the enemy it can kill wasting the least damage (else the front). Enemies attack past it to the next unit that is neither Ranged nor Flying.",
            ["Half-Ranged"] = "Half-Ranged: attacks the first enemy from the front it can kill that is not Ranged (Flying units included); otherwise attacks normally.",
            ["Flying"] = "Flying: targets like Ranged and ignores protection. Enemies attack past it, like Ranged.",
            ["Mounted"] = "Mounted: ignores protection - always attacks the front unit.",
            ["Cleave"] = "Cleave: when it kills, the leftover damage carries into the unit behind (once).",
            ["Super"] = "Super Cleave: like Cleave, but it keeps cleaving through the row while it keeps killing.",
            ["Rally"] = "Rally x: once your deck runs out, +x attack on its next attack.",
            ["Heal"] = "Heal x: before attacking, heals the damaged or debuffed ally nearest the front by x and removes 1 stack of one of its debuffs (Weak first, then Vulnerable, Blind, Slow). On a burning ally it puts the burn out instead.",
            ["Attacks"] = "Attacks x: attacks x times each time it activates.",
            ["Horde"] = "Horde: always fights paired with another copy (a triple once pairing starts for its tier). Hits land on the top unit and spill into the ones below.",
            ["Revive"] = "Revive x: before attacking, heals the first damaged stack by x (top first, never itself); healing beyond full health brings dead members of that stack back with the leftover.",
            ["Wound"] = "Wound: enemies this unit damages can't be healed or revived for the rest of the fight.",
            ["Leech"] = "Leech x: after each of its attacks it heals itself x.",
            ["First"] = "First Strike x: +x attack on its first attack of each fight.",
            ["Hunter"] = "Hunter: attacks a tier 5 enemy if one is on the table, preferring one it can kill.",
            ["Giant"] = "Giant Slayer x: +x attack against tier 5 units.",
            ["Sweep"] = "Sweep: +1 damage against a pair, +2 against a triple.",
            ["Reap"] = "Reap: once per activation, if an attack kills, it attacks again with 1 less attack.",
            ["Taunt"] = "Taunt: while it is on the table, enemy Ranged and Flying units must attack it.",
            ["Skyhunter"] = "Skyhunter x: +x attack against Flying units.",
            ["Breaker"] = "Breaker: each hit removes 1 Armor from the target for the rest of the fight; once its Armor is gone, Heavy Armor.",
            ["Pack"] = "Pack Hunters: once pairing is active for it, a Pack Hunters unit left on its own (its partner died, or it was played alone and has attacked) joins another single Pack Hunters unit on the table as a pair.",
            ["Immune"] = "Immune N: debuffs on it are N smaller (Vulnerable 2 or Slow 2 on Immune 1 lands as 1; Blind 1 is blocked). The Plague passes it by.",
            ["Enrage"] = "Enrage: each time it takes damage and lives, +1 attack for the rest of the fight.",
            ["Harass"] = "Harass: each attack after the first goes to a different enemy than the one it just hit, if there is one.",
            ["Fast"] = "Fast: when this card comes up it acts at once, and your next card plays straight after it in the same turn.",
            ["One"] = "One Use: it fires when it comes up, then leaves the fight. It never goes on the table, so it can't be hit; if nothing is on the enemy table yet, it goes to the bottom of your deck.",
            ["Long"] = "Long Reach: Flying enemies don't protect against it: it attacks a Flying unit instead of attacking past it (Ranged units still protect).",
            ["Headshot"] = "Headshot: if a hit with +1 attack that ignores armor would kill the target, the hit does that; otherwise it hits normally. It counts headshots when looking for an enemy it can kill.",
            ["Applies"] = "Applies X: each hit gives the target that debuff. Weak X: its next attack has X less attack. Vulnerable X: the next hit on it deals X more damage, added before armor. Burn X: it takes X damage after its next turn, ignoring armor; a heal or revive on it puts the burn out instead of healing. Blind X: for its next X turns its attacks are not ranged. Slow X: for its next X turns its attacks are not flying or mounted. \"Applies Blind\" alone is Blind 1.",
            ["Strengthen"] = "Strengthen Ally X: when it activates, a random other ally gets Strengthen X: its attacks next turn have X more attack and Sweep X (+X damage per other unit in the target's pair or triple).",
            ["Toughen"] = "Toughen Ally X: when it activates, a random other ally gets Toughen X (X more armor against the next hit).",
            ["Random"] = "Random Buff N: when it activates, N other allies each get a random buff: Strengthen 1 (+1 attack and Sweep 1 on its attacks next turn), Toughen 1 or Haste 1 (its attacks next turn are mounted).",
            ["Magical"] = "Magical Attack: each hit applies a random debuff that suits the target: Blind 1 (its next turn's attacks are not ranged) if ranged, Slow 1 (its next turn's attacks are not flying or mounted) if flying or mounted, Burn 1 if armoured, Weak 1 if 3+ attack, Vulnerable 1 if 3+ health. If none suit it: Weak 1, Vulnerable 1 or Burn 1.",
            // Inferno (30 Dec): summoning, fire. No "x" for a unit's name: ExplainBold puts the keyword's number in place of x.
            // "the unit it names" becomes "a Hound" etc. on a card (ExplainBold)
            ["Kennel"] = "Kennel: on its turn, if its summon is ready, it first summons the unit it names to the back of your table, then attacks. It doesn't summon while as many summoned ones of that kind are alive as you have units with that Kennel (on the table or still to come). After summoning it waits a turn before it can summon again.",
            ["Gate"] = "Gate: once a fight, when another of your units dies, it summons the unit it names to the back of your table. One Gate opens per death.",
            ["Summons"] = "Summons: after a turn in which it attacked, it summons the unit it names to the back of your table. After summoning it waits a turn before it can summon again.",
            ["Fireball"] = "Fireball x: each of its attacks also gives Burn x to one other random enemy on the table.",
            ["Fire"] = "Fire Shield x: an enemy that hits it in melee gets Burn x, even if the hit kills it. The burn waits for that enemy's next turn.",
            ["Scorch"] = "Scorch x: +x attack against a burning enemy.",
            ["Purge"] = "Purge x: when it activates, before attacking, the enemy on the table with the most different buffs (Strengthen, Toughen, Haste; ties at random) has each of those buffs reduced by x.",
            ["Advanced"] = "Advanced Magical Attack: as Magical Attack, but each debuff is 2 instead of 1 (Blind 2 and Slow 2 last 2 turns).",
        };

        /// <summary>Short forms so long keywords fit a card chip (the tooltip shows the full rules).</summary>
        static string ChipText(string k) => k.Replace("Applies Vulnerable", "Vuln").Replace("Applies Weak", "Weaken").Replace("Applies Burn", "Burn").Replace("Applies Blind", "Blinds").Replace("Applies Slow", "Slows")
            .Replace("Advanced Magical Attack", "Adv. Magic").Replace("Magical Attack", "Magic").Replace("Strengthen Ally", "Str. ally").Replace("Toughen Ally", "Tough ally").Replace("Random Buff", "Buffs")
            .Replace("Giant Slayer", "Slayer").Replace("First Strike", "1st Strike").Replace("Super Cleave", "Super Clv").Replace("Half-Ranged", "Half-Rng").Replace("Heavy Armor", "Hvy Armor").Replace("Pack Hunters", "Pack")
            .Replace("Fire Shield", "F.Shield").Replace("Summons ", "Sum. ").Replace("Sum. Familiar", "Sum. Fam.");   // Inferno (30 Dec)

        /// <summary>
        /// The rules text with this card's own keyword (e.g. "First Strike 1") in bold in place of the generic "First Strike x",
        /// and its number in the text ("+1 attack on its first attack"). Applies Weak / Vulnerable / Burn explain just that debuff.
        /// </summary>
        public static string ExplainBold(string keyword)
        {
            string t = Explain(keyword);
            int colon = t.IndexOf(':');
            if (colon <= 0) return $"<b>{keyword}</b>";
            var applies = System.Text.RegularExpressions.Regex.Match(keyword, @"^Applies (Weak|Vulnerable|Burn|Blind|Slow)(?: (\d+))?$");
            if (applies.Success)
            {
                string num = applies.Groups[2].Success ? applies.Groups[2].Value : "1";   // "Applies Slow" alone is Slow 1 (30 Dec)
                string rule = StatusRule(applies.Groups[1].Value, num);
                return $"<b>{keyword}</b>: each hit gives the target {applies.Groups[1].Value} {num} ({rule.Substring(rule.IndexOf(':') + 2).TrimEnd('.')}).";
            }
            string body = t.Substring(colon);
            // Inferno: Kennel Hound, Gate Imp, Summons Familiar name the unit they bring
            var named = System.Text.RegularExpressions.Regex.Match(keyword, @"^(?:Kennel|Gate|Summons) ([A-Za-z' ]+?)(?: \d+)?$");
            if (named.Success)
            {
                string unit = named.Groups[1].Value;
                return $"<b>{keyword}</b>" + body.Replace("the unit it names", ("AEIOU".IndexOf(char.ToUpperInvariant(unit[0])) >= 0 ? "an " : "a ") + unit);
            }
            var n = System.Text.RegularExpressions.Regex.Match(keyword, @"(\d+)$");
            if (n.Success) body = System.Text.RegularExpressions.Regex.Replace(body, @"\b[xXN]\b", n.Groups[1].Value);
            return $"<b>{keyword}</b>{body}";
        }

        /// <summary>A rules text with its name (before the colon) in bold, e.g. "<b>Armor x</b>: takes x less...".</summary>
        public static string BoldHead(string text)
        {
            int colon = text.IndexOf(':');
            return colon > 0 ? $"<b>{text.Substring(0, colon)}</b>{text.Substring(colon)}" : $"<b>{text}</b>";
        }

        /// <summary>A unit's keywords, each in bold (user, 26 Dec), e.g. "<b>Ranged</b>, <b>Pierce</b>".</summary>
        public static string KeywordList(IEnumerable<string> keywords) => string.Join(", ", keywords.Select(k => $"<b>{k}</b>"));

        /// <summary>The statuses, in the order the almanac lists them.</summary>
        public static readonly string[] StatusKinds = { "Weak", "Vulnerable", "Burn", "Blind", "Slow", "Strengthen", "Toughen", "Haste" };

        public static string Explain(string keyword)
        {
            string word = keyword.StartsWith("Heavy Armor") ? "Heavy Armor" : keyword.Split(' ')[0];
            return KeywordText.TryGetValue(word, out var t) ? t : keyword;
        }

        /// <summary>The unit's picture from Resources/UnitArt, or null.</summary>
        public static Texture2D ArtFor(string unit) => Art(unit);

        /// <summary>A card's picture: its unit art, or for a machine card (the Workshop's Catapult, 30 Dec) its Workshop picture.</summary>
        static Texture2D ArtFor(UnitDef u)
        {
            var t = Art(u.Name);
            if (t != null || !IsMachine(u)) return t;
            if (!art.TryGetValue("machine:" + u.Name, out t)) art["machine:" + u.Name] = t = Resources.Load<Texture2D>("BuildingArt/Humans " + u.Name);
            return t;
        }

        /// <summary>A Workshop machine played as a card: no price, no tier.</summary>
        static bool IsMachine(UnitDef u) => u.Faction == "Machine";

        static Texture2D Art(string unit)
        {
            if (!art.TryGetValue(unit, out var t)) art[unit] = t = Resources.Load<Texture2D>("UnitArt/" + unit);
            return t;
        }

        static string Monogram(string name)
        {
            var words = name.Split(' ');
            return words.Length > 1 ? string.Concat(words.Select(w => char.ToUpperInvariant(w[0]))) : name.Substring(0, System.Math.Min(2, name.Length));
        }

        /// <param name="hp">Current health in a fight (null in the shop).</param>
        /// <param name="maxHp">Full health in a fight (card health plus bonuses); defaults to the card's health.</param>
        /// <param name="ghostHp">Health just before the last hit: the lost part shows as a pale segment that drains away.</param>
        /// <param name="statuses">Mages statuses on the unit (kind and number; 0 = no number), drawn as icons over the picture.</param>
        public static RectTransform Build(Transform parent, UnitDef u, int? hp, float width, float height, Color border, string badge = null, int? maxHp = null, int? ghostHp = null,
            IReadOnlyList<(string kind, int amount)> statuses = null)
        {
            int max = maxHp ?? u.Health;
            bool wasSuspended = Ui.SuspendScale;
            Ui.SuspendScale = true;   // card text keeps its designed size (cards have a fixed layout)
            try { return BuildCard(parent, u, hp, width, height, border, badge, max, ghostHp, statuses); }
            finally { Ui.SuspendScale = wasSuspended; }
        }

        static readonly Dictionary<string, Texture2D> statusArt = new Dictionary<string, Texture2D>();

        /// <summary>A status's icon from Resources/StatusArt ("Weak", "Burn"...), or null.</summary>
        public static Texture2D StatusIcon(string kind)
        {
            if (!statusArt.TryGetValue(kind, out var t)) statusArt[kind] = t = Resources.Load<Texture2D>("StatusArt/" + kind);
            return t;
        }

        /// <summary>What a status does, for its icon's tooltip.</summary>
        public static string StatusRule(string kind, int n) => StatusRule(kind, n.ToString());

        /// <summary>What a status does, with any number (the almanac uses "X").</summary>
        public static string StatusRule(string kind, string n)
        {
            switch (kind)
            {
                case "Weak": return $"Weak {n}: its next attack has {n} less attack.";
                case "Vulnerable": return $"Vulnerable {n}: the next hit on it deals {n} more damage, added before armor.";
                case "Burn": return $"Burn {n}: it takes {n} damage after its next turn, ignoring armor. A heal or revive on it puts the burn out instead of healing.";
                case "Blind": return $"Blind {n}: for its next {n} turn(s) its attacks are not ranged.";
                case "Slow": return $"Slow {n}: for its next {n} turn(s) its attacks are not flying or mounted.";
                case "Strengthen": return $"Strengthen {n}: its attacks next turn have {n} more attack and Sweep {n} (+{n} per other unit in the target's pair or triple).";
                case "Toughen": return $"Toughen {n}: {n} more armor against the next hit.";
                case "Haste": return $"Haste {n}: for its next {n} turn(s) its attacks are mounted (they ignore protection).";
                case "Enrage": return $"Enrage: +{n} attack for the rest of the fight (it has taken damage {n} time(s)).";
                case "Immune": return "Immune 1 this fight (Talisman of Resolve or Potion of Resistance): debuffs on it are 1 smaller.";
                case "Bloodthirst": return $"Bloodthirst (Trophy Hall): +{n} attack for the rest of the fight, +1 for each unit it has killed.";
                default: return kind;
            }
        }

        static RectTransform BuildCard(Transform parent, UnitDef u, int? hp, float width, float height, Color border, string badge, int max, int? ghostHp = null,
            IReadOnlyList<(string kind, int amount)> statuses = null)
        {
            var outer = Ui.Round(Ui.Box(parent, border, u.Name), 7, Ui.Shape.Flat, shadow: true);
            Ui.Layout(outer, prefW: width, minW: width, prefH: height, minH: height);
            var card = Ui.Round(Ui.Box(outer.transform, Ui.CardColor(u.Faction), "Card"), 5, Ui.Shape.Panel).rectTransform;
            Ui.Stretch(card, 3, 3, 3, 3);
            bool small = width < 110;

            // Art first, so the name and cost sit on top of it. The pictures are cut-outs (transparent), so they take the
            // whole top half of the card on a soft glow in the faction's colour (24 Dec: bigger, crisper creature art).
            var tex = ArtFor(u);
            RectTransform artRect;
            if (tex != null)
            {
                var backdrop = Ui.Box(card, Color.Lerp(Ui.Page, Ui.CardColor(u.Faction), 0.55f), "Art");
                artRect = backdrop.rectTransform;
                var glow = Ui.Box(backdrop.transform, Color.Lerp(Ui.CardColor(u.Faction), Color.white, 0.25f) * new Color(1, 1, 1, 0.55f), "Glow");
                glow.sprite = Ui.GlowSprite();
                Ui.Stretch(glow.rectTransform, -10, -6, -10, -16);
                var raw = Ui.Node("Picture", backdrop.transform).gameObject.AddComponent<RawImage>();
                raw.texture = tex;
                raw.raycastTarget = false;
                Ui.Stretch(raw.rectTransform, 2, height * 0.1f, 2, 1);
                var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio = tex.width / (float)tex.height;
                Ui.Place(artRect, 0, 0.5f, 1, 1, 3, 2, 3, 3);
            }
            else
            {
                var box = Ui.Box(card, Color.Lerp(Ui.Page, Ui.CardColor(u.Faction), 0.6f), "Art");
                artRect = box.rectTransform;
                Ui.Stretch(Ui.Label(box.transform, $"<b>{Monogram(u.Name)}</b>", small ? 20 : 28, Color.Lerp(Ui.Ink, Ui.FactionColor(u.Faction), 0.25f), TextAnchor.MiddleCenter).rectTransform);
                var tier = Ui.Label(box.transform, IsMachine(u) ? "" : "T" + u.TierLabel, 10, Ui.Muted, TextAnchor.LowerRight);
                Ui.Stretch(tier.rectTransform, 2, 2, 4, 2);
                Ui.Place(artRect, 0, 0.5f, 1, 0.82f, 4, 2, 4, 2);
            }

            // Top: name (left) and cost (right), over the picture.
            var name = Ui.Label(card, $"<b>{u.Name}</b>", small || u.Name.Length > 11 ? 10 : 13, Ui.Ink);
            name.horizontalOverflow = HorizontalWrapMode.Overflow;
            var shade = name.gameObject.AddComponent<Outline>();
            shade.effectColor = new Color(0, 0, 0, 0.85f);
            shade.effectDistance = new Vector2(1, -1);
            Ui.Place(name.rectTransform, 0, 0.82f, 1, 1, 5, 0, Mathf.Clamp(width * 0.2f, 22, 40) + 2, 1);
            // Cost: a gold coin with the price on it.
            float coin = Mathf.Clamp(width * 0.2f, 22, 40);
            var cost = Ui.Icon(card, Ui.IconKind.Coin, coin);
            cost.rectTransform.anchorMin = cost.rectTransform.anchorMax = new Vector2(1, 1);
            cost.rectTransform.anchoredPosition = new Vector2(-coin / 2 - 1, -coin / 2 - 1);
            Ui.Stretch(Ui.Label(cost.transform, $"<b>{u.Cost}</b>", Mathf.RoundToInt(coin * 0.5f), new Color(0.25f, 0.16f, 0.02f), TextAnchor.MiddleCenter).rectTransform);
            if (IsMachine(u) || u.Cost == 0) cost.gameObject.SetActive(false);   // machines; Inferno's summon-only Hound and Cerberus
            if (tex != null && !IsMachine(u))
            {
                var tierTag = Ui.Label(card, "T" + u.TierLabel, 10, new Color(1, 1, 1, 0.75f), TextAnchor.LowerRight);
                Ui.Place(tierTag.rectTransform, 0.6f, 0.5f, 1, 0.62f, 0, 2, 6, 0);
            }

            // Stats: attack left, armour centre, health right.
            bool labels = width >= 130;   // narrow cards show just the numbers (colour says which is which)
            Stat(card, 0f, 0.34f, AttackColor, Ui.IconKind.Sword, u.Attack.ToString(), small);
            if (u.Armor + u.HeavyArmor > 0) Stat(card, 0.34f, 0.66f, ArmorColor, Ui.IconKind.Shield, (u.Armor + u.HeavyArmor).ToString(), small);
            string health = hp.HasValue ? $"{System.Math.Max(0, hp.Value)}/{max}" : u.Health.ToString();
            Stat(card, 0.66f, 1f, HealthColor, Ui.IconKind.Heart, health, small);
            if (hp.HasValue && hp.Value < max)
            {
                float ratio = Mathf.Clamp01(hp.Value / (float)max);
                var bar = Ui.Box(card, Ui.Page, "Health bar");
                Ui.Place(bar.rectTransform, 0, 0.3f, 1, 0.3f, 4, -2, 4, -3);
                var fill = Ui.Box(bar.transform, ratio > 0.6f ? Ui.Good : ratio > 0.3f ? Ui.Accent : Ui.Bad, "Fill");
                Ui.Place(fill.rectTransform, 0, 0, ratio, 1);
                if (ghostHp.HasValue && ghostHp.Value > hp.Value)
                {
                    float from = Mathf.Clamp01(ghostHp.Value / (float)max);
                    var ghost = Ui.Box(bar.transform, new Color(1f, 0.95f, 0.85f, 0.85f), "Ghost");
                    Ui.Place(ghost.rectTransform, ratio, 0, from, 1);
                    var drain = ghost.gameObject.AddComponent<GhostBar>();
                    drain.From = from; drain.To = ratio;
                }
            }

            // Keywords (hover for rules text).
            var kwArea = Ui.Node("Keywords", card);
            Ui.Place(kwArea, 0, 0, 1, 0.29f, 3, 2, 3, 1);
            var grid = kwArea.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2((width - 20) / 2f, small ? 12 : 13);
            grid.spacing = new Vector2(2, 1);
            grid.childAlignment = TextAnchor.UpperLeft;
            foreach (var k in u.Keywords)
            {
                var chip = Ui.Label(kwArea, ChipText(k), small ? 9 : 11, Ui.Ink, TextAnchor.MiddleLeft);
                chip.raycastTarget = true;
                chip.gameObject.AddComponent<KeywordHover>().Text = Explain(k);
            }

            // Statuses: a row of HoMM-style spell icons along the bottom of the picture, buffs first (hover for the rule).
            if (statuses != null && statuses.Count > 0)
            {
                float icon = Mathf.Clamp(width * 0.17f, 16, 26);
                var strip = Ui.Node("Statuses", card);
                Ui.Place(strip, 0, 0.5f, 1, 0.5f, 4, 2, 4, -icon - 2);
                var row = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
                row.spacing = 2;
                row.childAlignment = TextAnchor.LowerLeft;
                row.childControlWidth = row.childControlHeight = false;
                row.childForceExpandWidth = row.childForceExpandHeight = false;
                foreach (var (kind, n) in statuses)
                {
                    bool buff = kind == "Strengthen" || kind == "Toughen" || kind == "Haste" || kind == "Enrage" || kind == "Immune" || kind == "Bloodthirst";
                    var frame = Ui.Box(strip, buff ? new Color(0.3f, 0.75f, 0.35f, 0.95f) : new Color(0.75f, 0.35f, 0.85f, 0.95f), kind);
                    frame.rectTransform.sizeDelta = new Vector2(icon, icon);
                    frame.raycastTarget = true;
                    frame.gameObject.AddComponent<KeywordHover>().Text = StatusRule(kind, n);
                    var spell = StatusIcon(kind);
                    if (spell != null)
                    {
                        var img = Ui.Node("Icon", frame.transform).gameObject.AddComponent<RawImage>();
                        img.texture = spell;
                        img.raycastTarget = false;
                        Ui.Stretch(img.rectTransform, 1, 1, 1, 1);
                    }
                    else Ui.Stretch(Ui.Label(frame.transform, kind.Substring(0, 2), 9, Ui.Ink, TextAnchor.MiddleCenter).rectTransform);
                    if (n > 0)
                    {
                        var num = Ui.Label(frame.transform, $"<b>{n}</b>", 10, Ui.Ink, TextAnchor.LowerRight);
                        var o = num.gameObject.AddComponent<Outline>();
                        o.effectColor = Color.black;
                        o.effectDistance = new Vector2(1, -1);
                        Ui.Stretch(num.rectTransform, 0, 0, 1, -1);
                    }
                }
            }

            if (!string.IsNullOrEmpty(badge))
            {
                var b = Ui.Box(card, Ui.Accent, "Badge");
                Ui.Place(b.rectTransform, 0.15f, 0.5f, 0.85f, 0.5f, 0, -9, 0, -9);
                Ui.Stretch(Ui.Label(b.transform, $"<b>{badge}</b>", 10, Ui.Page, TextAnchor.MiddleCenter).rectTransform);
            }
            return outer.rectTransform;
        }

        /// <summary>
        /// A compact fight tile for the units behind the front card (user, 26 Dec: late fights were a wall of overlapping
        /// cards). Built at full card size and shown scaled down, so its few things are drawn big: the picture, attack and
        /// health, x2 / x3 for a pair or triple, armour, statuses and WAIT. Hold it (or hover) for the full card and its rules.
        /// </summary>
        public static RectTransform BuildTile(Transform parent, UnitDef u, int hp, int max, float width, float height, Color border,
            int stack, bool waiting, IReadOnlyList<(string kind, int amount)> statuses, string badge)
        {
            bool wasSuspended = Ui.SuspendScale;
            Ui.SuspendScale = true;
            try
            {
                var outer = Ui.Round(Ui.Box(parent, border, u.Name), 12, Ui.Shape.Flat, shadow: true);
                outer.raycastTarget = true;
                var hover = outer.gameObject.AddComponent<UnitCardHover>();
                hover.Def = u; hover.Hp = hp; hover.Max = max; hover.Statuses = statuses; hover.Badge = badge;
                var card = Ui.Round(Ui.Box(outer.transform, Color.Lerp(Ui.Page, Ui.CardColor(u.Faction), 0.5f), "Face"), 9, Ui.Shape.Panel).rectTransform;
                Ui.Stretch(card, 6, 6, 6, 6);

                // the picture fills the top two thirds
                var artBox = Ui.Box(card, Color.Lerp(Ui.Page, Ui.CardColor(u.Faction), 0.7f), "Art");
                Ui.Place(artBox.rectTransform, 0, 0.36f, 1, 1, 3, 2, 3, 3);
                var tex = ArtFor(u);
                if (tex != null)
                {
                    var glow = Ui.Box(artBox.transform, Color.Lerp(Ui.CardColor(u.Faction), Color.white, 0.25f) * new Color(1, 1, 1, 0.5f), "Glow");
                    glow.sprite = Ui.GlowSprite();
                    Ui.Stretch(glow.rectTransform, -10, -6, -10, -16);
                    var raw = Ui.Node("Picture", artBox.transform).gameObject.AddComponent<RawImage>();
                    raw.texture = tex;
                    raw.raycastTarget = false;
                    Ui.Stretch(raw.rectTransform, 2, 4, 2, 2);
                    var fit = raw.gameObject.AddComponent<AspectRatioFitter>();
                    fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio = tex.width / (float)tex.height;
                }
                else Ui.Stretch(Ui.Label(artBox.transform, $"<b>{Monogram(u.Name)}</b>", 54, Color.Lerp(Ui.Ink, Ui.FactionColor(u.Faction), 0.25f), TextAnchor.MiddleCenter).rectTransform);

                // attack (left) and health (right), big numbers; the colours say which is which
                BigStat(card, 0, 0.5f, AttackColor, u.Attack.ToString(), Ui.IconKind.Sword);
                BigStat(card, 0.5f, 1, hp < max ? Color.Lerp(HealthColor, Ui.Bad, hp * 2 <= max ? 0.55f : 0.25f) : HealthColor, System.Math.Max(0, hp).ToString(), Ui.IconKind.Heart);
                if (hp < max)
                {
                    float ratio = Mathf.Clamp01(hp / (float)max);
                    var bar = Ui.Box(card, Ui.Page, "Health bar");
                    Ui.Place(bar.rectTransform, 0, 0.36f, 1, 0.36f, 3, -1, 3, -9);
                    var fill = Ui.Box(bar.transform, ratio > 0.6f ? Ui.Good : ratio > 0.3f ? Ui.Accent : Ui.Bad, "Fill");
                    Ui.Place(fill.rectTransform, 0, 0, ratio, 1);
                }

                // armour: a shield with its number, top left
                int armor = u.Armor + u.HeavyArmor;
                float y = 6;
                if (armor > 0)
                {
                    var sh = Ui.Box(card, ArmorColor, "Armor");
                    TopLeft(sh.rectTransform, 6, y, 50, 40);
                    Ui.Stretch(Ui.Label(sh.transform, $"<b>{armor}</b>", 30, Ui.Ink, TextAnchor.MiddleCenter).rectTransform);
                    var ic = Ui.Icon(sh.transform, Ui.IconKind.Shield, 16, new Color(1, 1, 1, 0.8f));
                    ic.rectTransform.anchorMin = ic.rectTransform.anchorMax = new Vector2(0, 1);
                    ic.rectTransform.anchoredPosition = new Vector2(9, -9);
                    y += 44;
                }
                // statuses: up to three spell icons down the left edge
                if (statuses != null)
                    foreach (var (kind, n) in statuses.Take(armor > 0 ? 2 : 3))
                    {
                        bool buff = kind == "Strengthen" || kind == "Toughen" || kind == "Haste" || kind == "Enrage" || kind == "Immune" || kind == "Bloodthirst";
                        var frame = Ui.Box(card, buff ? new Color(0.3f, 0.75f, 0.35f, 0.95f) : new Color(0.75f, 0.35f, 0.85f, 0.95f), kind);
                        TopLeft(frame.rectTransform, 6, y, 40, 40);
                        var spell = StatusIcon(kind);
                        if (spell != null)
                        {
                            var img = Ui.Node("Icon", frame.transform).gameObject.AddComponent<RawImage>();
                            img.texture = spell;
                            img.raycastTarget = false;
                            Ui.Stretch(img.rectTransform, 2, 2, 2, 2);
                        }
                        else Ui.Stretch(Ui.Label(frame.transform, kind.Substring(0, 2), 18, Ui.Ink, TextAnchor.MiddleCenter).rectTransform);
                        if (n > 0) Outlined(Ui.Label(frame.transform, $"<b>{n}</b>", 20, Ui.Ink, TextAnchor.LowerRight));
                        y += 44;
                    }

                // a pair or triple: x2 / x3 on an accent tag, top right
                if (stack > 1)
                {
                    var tag = Ui.Round(Ui.Box(card, Ui.Accent, "Stack"), 6, Ui.Shape.Flat);
                    tag.rectTransform.anchorMin = tag.rectTransform.anchorMax = tag.rectTransform.pivot = new Vector2(1, 1);
                    tag.rectTransform.anchoredPosition = new Vector2(-4, -4);
                    tag.rectTransform.sizeDelta = new Vector2(62, 44);
                    Ui.Stretch(Ui.Label(tag.transform, $"<b>\u00d7{stack}</b>", 32, Ui.Page, TextAnchor.MiddleCenter).rectTransform);
                }
                if (waiting)
                {
                    var dim = Ui.Box(card, new Color(0, 0, 0, 0.45f), "Waiting");
                    Ui.Place(dim.rectTransform, 0, 0.36f, 1, 1);
                    Outlined(Ui.Label(dim.transform, "<b>WAIT</b>", 30, Ui.Accent, TextAnchor.MiddleCenter));
                }
                return outer.rectTransform;
            }
            finally { Ui.SuspendScale = wasSuspended; }
        }

        static void TopLeft(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        static void Outlined(UnityEngine.UI.Text t)
        {
            var o = t.gameObject.AddComponent<Outline>();
            o.effectColor = Color.black;
            o.effectDistance = new Vector2(2, -2);
            Ui.Stretch(t.rectTransform, 0, 0, 3, 0);
        }

        static void BigStat(RectTransform card, float x0, float x1, Color color, string value, Ui.IconKind icon)
        {
            var box = Ui.Box(card, color, icon.ToString());
            Ui.Place(box.rectTransform, x0, 0, x1, 0.36f, 3, 3, 3, 1);
            var ic = Ui.Icon(box.transform, icon, 18, new Color(1, 1, 1, 0.55f));
            ic.rectTransform.anchorMin = ic.rectTransform.anchorMax = new Vector2(0, 1);
            ic.rectTransform.anchoredPosition = new Vector2(12, -12);
            Ui.Stretch(Ui.Label(box.transform, $"<b>{value}</b>", 50, Ui.Ink, TextAnchor.MiddleCenter).rectTransform, 6, 4, 0, 0);
        }

        /// <summary>A stat box: icon (sword / shield / heart) and the value.</summary>
        static void Stat(RectTransform card, float x0, float x1, Color color, Ui.IconKind icon, string value, bool small)
        {
            var box = Ui.Box(card, color, icon.ToString());
            Ui.Place(box.rectTransform, x0, 0.31f, x1, 0.49f, 3, 1, 3, 1);
            var ic = Ui.Icon(box.transform, icon, small ? 11 : 15, new Color(1, 1, 1, 0.9f));
            ic.rectTransform.anchorMin = ic.rectTransform.anchorMax = new Vector2(0, 0.5f);
            ic.rectTransform.anchoredPosition = new Vector2(small ? 8 : 11, 0);
            var t = Ui.Label(box.transform, $"<b>{value}</b>", small ? 12 : 15, Ui.Ink, TextAnchor.MiddleCenter);
            Ui.Stretch(t.rectTransform, small ? 12 : 16, 0, 1, 0);
        }    }

    /// <summary>Shows a keyword's rules text while the pointer is over it.</summary>
    public sealed class KeywordHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string Text;
        public void OnPointerEnter(PointerEventData e) => Tooltip.Show(Text);
        public void OnPointerExit(PointerEventData e) => Tooltip.Hide();
        void OnDisable() => Tooltip.Hide();
    }

    /// <summary>Hover (or press and hold) a fight tile: the full card as it stands, with its keywords' and statuses' rules.</summary>
    public sealed class UnitCardHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public UnitDef Def;
        /// <summary>Health now and in full (a fight); null and 0 out of a fight.</summary>
        public int? Hp;
        public int Max;
        public string Badge;
        /// <summary>A line under the name (e.g. "T2.5 · 9 gold").</summary>
        public string Note;
        public IReadOnlyList<(string kind, int amount)> Statuses;

        public void OnPointerEnter(PointerEventData e)
        {
            if (Def == null) return;
            Tooltip.ShowCustom(root =>
            {
                const float pad = 12, cardW = 150, cardH = 210, colW = 230, gap = 14;
                var card = CardView.Build(root, Def, Hp, cardW, cardH, Ui.Border, Badge, Max > 0 ? Max : (int?)null, null, Statuses);
                Place(card, pad, pad, cardW, cardH);
                var text = new System.Text.StringBuilder($"<b>{Def.Name}</b>");
                if (!string.IsNullOrEmpty(Note)) text.Append($"  <color={Ui.MutedHex}>{Note}</color>");
                foreach (var k in Def.Keywords) text.Append("\n" + CardView.ExplainBold(k));
                if (Statuses != null) foreach (var (kind, n) in Statuses) text.Append("\n" + CardView.BoldHead(CardView.StatusRule(kind, n)));
                var label = Ui.Label(root, text.ToString(), 12, Ui.Ink, TextAnchor.UpperLeft);
                Place(label.rectTransform, pad + cardW + gap, pad, colW, 10);
                float textH = label.preferredHeight + 4;
                label.rectTransform.sizeDelta = new Vector2(colW, textH);
                return new Vector2(pad * 2 + cardW + gap + colW, pad * 2 + Mathf.Max(cardH, textH));
            });
        }

        static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0, 1);
            r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        public void OnPointerExit(PointerEventData e) => Tooltip.Hide();
        void OnDisable() => Tooltip.Hide();
    }

    /// <summary>
    /// Hover (or press and hold) a tier's building: its two units side by side as cards, each with its price and rules
    /// (user, 25 Dec), and the bank underneath.
    /// </summary>
    public sealed class UnitPairHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public UnitDef Base, Upgrade;
        public string BaseNote, UpgradeNote, Footer;

        public void OnPointerEnter(PointerEventData e)
        {
            if (Base == null || Upgrade == null) return;
            Tooltip.ShowCustom(root =>
            {
                // laid out by hand (no layout groups), so the box is exactly the size of what's in it
                const float pad = 12, cardW = 132, cardH = 184, colW = 210, gap = 14;
                float textTop = pad + cardH + 10;
                var labels = new List<UnityEngine.UI.Text>();
                int i = 0;
                foreach (var (u, note) in new[] { (Base, BaseNote), (Upgrade, UpgradeNote) })
                {
                    float x0 = pad + i++ * (colW + gap);
                    Place(CardView.Build(root, u, null, cardW, cardH, Ui.Border), x0 + (colW - cardW) / 2, pad, cardW, cardH);
                    var text = new System.Text.StringBuilder($"<b>{u.Name}</b>  <color={Ui.MutedHex}>{note}</color>");
                    foreach (var k in u.Keywords) text.Append("\n" + CardView.ExplainBold(k));
                    var label = Ui.Label(root, text.ToString(), 12, Ui.Ink, TextAnchor.UpperLeft);
                    Place(label.rectTransform, x0, textTop, colW, 10);
                    labels.Add(label);
                }
                float textH = labels.Max(l => l.preferredHeight) + 4;   // the longer column sets the height
                foreach (var l in labels) l.rectTransform.sizeDelta = new Vector2(colW, textH);
                var foot = Ui.Label(root, Footer ?? "", 12, Ui.Muted, TextAnchor.UpperLeft);
                Place(foot.rectTransform, pad, textTop + textH + 8, colW * 2 + gap, 10);
                float footH = foot.preferredHeight + 2;
                foot.rectTransform.sizeDelta = new Vector2(colW * 2 + gap, footH);
                return new Vector2(pad * 2 + colW * 2 + gap, textTop + textH + 8 + footH + pad);
            });
        }

        static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0, 1);
            r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        public void OnPointerExit(PointerEventData e) => Tooltip.Hide();
        void OnDisable() => Tooltip.Hide();
    }

    /// <summary>How long the last press lasted: a long press on a building button only reads its tooltip (user, 24 Dec).</summary>
    public sealed class PressTimer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public const float ReadOnly = 0.45f;
        float down;
        public float Held { get; private set; }
        public void OnPointerDown(PointerEventData e) { down = Time.unscaledTime; Held = 0; }
        public void OnPointerUp(PointerEventData e) => Held = Time.unscaledTime - down;
    }

    /// <summary>One tooltip box for the whole UI, following the mouse.</summary>
    public sealed class Tooltip : MonoBehaviour
    {
        static Tooltip instance;
        RectTransform rect;
        UnityEngine.UI.Text text;
        Canvas canvas;

        public static void Create(Canvas canvas)
        {
            var box = Ui.Round(Ui.Box(canvas.transform, new Color(0.08f, 0.09f, 0.11f, 0.97f), "Tooltip"), 8, Ui.Shape.Panel, shadow: true);
            instance = box.gameObject.AddComponent<Tooltip>();
            instance.canvas = canvas;
            instance.rect = box.rectTransform;
            instance.rect.anchorMin = instance.rect.anchorMax = Vector2.zero;
            instance.rect.pivot = new Vector2(0, 1);
            instance.rect.sizeDelta = new Vector2(300, 60);
            instance.text = Ui.Label(box.transform, "", 14, Ui.Ink, TextAnchor.UpperLeft);
            Ui.Stretch(instance.text.rectTransform, 10, 8, 10, 8);
            box.gameObject.SetActive(false);
        }

        RectTransform custom;

        public static void Show(string s)
        {
            if (instance == null) return;
            instance.text.gameObject.SetActive(true);
            if (instance.custom != null) instance.custom.gameObject.SetActive(false);
            instance.text.text = s;
            instance.rect.sizeDelta = new Vector2(300, instance.text.cachedTextGeneratorForLayout.GetPreferredHeight(s,
                instance.text.GetGenerationSettings(new Vector2(280, 0))) / instance.canvas.scaleFactor + 18);
            instance.gameObject.SetActive(true);
            instance.transform.SetAsLastSibling();
            instance.Follow();
        }

        public static void Hide()
        {
            if (instance != null) instance.gameObject.SetActive(false);
        }

        /// <summary>A tooltip of anything (e.g. two unit cards): <paramref name="build"/> fills it and returns its size; it never takes the pointer.</summary>
        public static void ShowCustom(System.Func<RectTransform, Vector2> build)
        {
            if (instance == null) return;
            instance.text.gameObject.SetActive(false);
            if (instance.custom == null)
            {
                instance.custom = Ui.Node("Custom", instance.transform);
                Ui.Stretch(instance.custom);
                var group = instance.custom.gameObject.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;   // so it never steals the hover from what's under the pointer
                group.interactable = false;
            }
            Ui.Clear(instance.custom);
            instance.custom.gameObject.SetActive(true);
            Ui.Stretch(Ui.Box(instance.custom, new Color(0.08f, 0.09f, 0.11f, 1f), "Back").rectTransform, 2, 2, 2, 2);   // solid: nothing shows through
            instance.rect.sizeDelta = new Vector2(480, 600);   // room while it's built (the labels measure themselves)
            instance.rect.sizeDelta = build(instance.custom);
            instance.gameObject.SetActive(true);
            instance.transform.SetAsLastSibling();
            instance.Follow();
        }

        void Update() => Follow();

        /// <summary>
        /// Keeps the box clear of the finger (user, 24 Dec): wholly above the touch point by about 0.6 inch, or beside it
        /// (on the side with more room) by about half an inch when there isn't room above. With a mouse: just above-right
        /// of the pointer, or below it at the top of the screen.
        /// </summary>
        void Follow()
        {
            var pointer = Pointer.current;   // mouse or touch (press and hold on phones)
            if (pointer == null || canvas == null) return;
            var canvasRect = (RectTransform)canvas.transform;
            float W = canvasRect.rect.width, H = canvasRect.rect.height;
            Vector2 size = rect.sizeDelta;
            Vector2 p = pointer.position.ReadValue() / canvas.scaleFactor;
            bool touch = pointer is Touchscreen;
            float inch = (Screen.dpi > 0 ? Screen.dpi : 160) / canvas.scaleFactor;
            float above = touch ? Mathf.Max(80, 0.6f * inch) : 20, beside = touch ? Mathf.Max(70, 0.5f * inch) : 20;
            Vector2 pos;   // top-left corner (pivot 0,1)
            if (p.y + above + size.y <= H - 4) pos = new Vector2(touch ? p.x - size.x / 2 : p.x + 12, p.y + above + size.y);
            else if (touch)
            {
                bool right = p.x < W / 2;
                pos = new Vector2(right ? p.x + beside : p.x - beside - size.x, p.y + size.y / 2);
            }
            else pos = new Vector2(p.x + 16, p.y - 24);
            pos.x = Mathf.Clamp(pos.x, 4, Mathf.Max(4, W - size.x - 4));
            pos.y = Mathf.Clamp(pos.y, size.y + 4, Mathf.Max(size.y + 4, H - 4));
            rect.anchoredPosition = pos;
        }
    }
}
