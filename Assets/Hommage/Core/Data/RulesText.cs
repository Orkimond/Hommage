using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Hommage.Core.Data
{
    /// <summary>
    /// The rules text players read: every keyword, the statuses and the faction blurbs. Moved here from the Unity code
    /// (CardView, HommageApp) on 31 Dec so the simulator can write the almanac (--almanac-md); the app reads it from here.
    /// </summary>
    public static class RulesText
    {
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
            ["Flying"] = "Flying: can only attack the front 3 enemies on the table; among them it targets like Ranged (the one it can kill wasting the least damage, else the front one) and ignores protection. Enemies attack past it, like Ranged.",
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
            ["First"] = "First Strike x: +x attack on its first attack after it comes up from the deck (each fight; again after a Retreat).",
            ["Hunter"] = "Hunter: attacks a tier 5 enemy if one is on the table, preferring one it can kill.",
            ["Giant"] = "Giant Slayer x: +x attack against tier 5 units.",
            ["Sweep"] = "Sweep: +1 damage against a pair, +2 against a triple.",
            ["Reap"] = "Reap: once per activation, if an attack kills, it attacks again with 1 less attack.",
            ["Taunt"] = "Taunt: while it is on the table, enemy Ranged and Flying units that can reach it must attack it.",
            ["Wall"] = "Wall: while it stands on the table, every enemy attack must target it.",
            ["Stakes"] = "Stakes: Leech doesn't heal a unit that attacks this one.",
            ["Egg"] = "Egg: a Hydra egg. It can't fight; an egg that survives 3 fights hatches into a Hydra.",
            ["Egg Thief"] = "Egg Thief: goes for an egg first, unless a Taunt unit draws it away.",
            ["Runner"] = "Runner: after its first attack, if it is still standing when its next turn comes, it runs from the fight.",
            ["Skyhunter"] = "Skyhunter x: +x attack against Flying units.",
            ["Breaker"] = "Breaker: each hit removes 1 Armor from the target for the rest of the fight; once its Armor is gone, Heavy Armor.",
            ["Pack"] = "Pack Hunters: once pairing is active for it, a Pack Hunters unit left on its own (its partner died, or it was played alone and has attacked) joins another single Pack Hunters unit on the table as a pair.",
            ["Immune"] = "Immune N: debuffs on it are N smaller (Vulnerable 2 or Slow 2 on Immune 1 lands as 1; Blind 1 is blocked). The Plague passes it by.",
            ["Enrage"] = "Enrage: each time an attack damages it and it lives, +1 attack for the rest of the fight (Burn doesn't count).",
            ["Harass"] = "Harass: each attack after the first goes to a different enemy than the one it just hit, if there is one.",
            ["Fast"] = "Fast: when this card comes up it acts at once, and your next card plays straight after it in the same turn.",
            ["One"] = "One Use: it fires when it comes up, then leaves the fight. It never goes on the table, so it can't be hit; if nothing is on the enemy table yet, it goes to the bottom of your deck.",
            ["Long"] = "Long Reach: Flying enemies don't protect against it: it attacks a Flying unit instead of attacking past it (Ranged units still protect).",
            ["Headshot"] = "Headshot: if a hit with +1 attack that ignores armor would kill the target, the hit does that; otherwise it hits normally. It counts headshots when looking for an enemy it can kill.",
            ["Applies"] = "Applies X: each hit gives the target that debuff. Weak X: its next attack has X less attack. Vulnerable X: the next hit on it deals X more damage, added before armor. Burn X: it takes X damage after its next turn, ignoring armor; a heal or revive on it puts the burn out instead of healing. Blind X: for its next X turns its attacks are not ranged. Slow X: for its next X turns its attacks are not flying or mounted. \"Applies Blind\" alone is Blind 1.",
            ["Strengthen"] = "Strengthen Ally X: when it activates, a random other ally gets Strengthen X: its attacks next turn have X more attack.",
            ["Toughen"] = "Toughen Ally X: when it activates, a random other ally gets Toughen X (X more armor against the next hit).",
            ["Buff"] = "Buff Ally X: when it activates, a random other ally gets one random buff at X: Strengthen X (+X attack next turn), Toughen X (X more armor against the next hit), Haste X (mounted and Sweep for its next X turns) or Sunder X (Cleave and Heavy 1 for its next X turns).",
            ["Random"] = "Random Buff N: when it activates, N other allies each get a random buff: Strengthen 1 (+1 attack next turn), Toughen 1 (1 more armor against the next hit), Haste 1 (its attacks next turn are mounted and have Sweep) or Sunder 1 (its attacks next turn have Cleave and Heavy 1).",
            ["Magical"] = "Magical Attack: each hit applies a random debuff that suits the target: Blind 1 (its next turn's attacks are not ranged) if ranged, Slow 1 (its next turn's attacks are not flying or mounted) if flying or mounted, Burn 1 if armoured, Weak 1 if 3+ attack, Vulnerable 1 if 3+ health. If none suit it: Weak 1, Vulnerable 1 or Burn 1.",
            // Inferno (30 Dec): summoning, fire. No "x" for a unit's name: ExplainBold puts the keyword's number in place of x.
            // "the unit it names" becomes "a Hound" etc. on a card (ExplainBold)
            ["Kennel"] = "Kennel: on its turn, if its summon is ready, it first summons the unit it names to the back of your table, then attacks. It doesn't summon while as many summoned ones of that kind are alive as you have units with that Kennel (on the table or still to come). After summoning it waits a turn before it can summon again.",
            ["Gate"] = "Gate: once a fight, when another of your units dies, it summons the unit it names to the back of your table. One Gate opens per death.",
            ["Summons"] = "Summons: after a turn in which it attacked, it summons the unit it names to the back of your table. After summoning it waits a turn before it can summon again.",
            ["Fireball"] = "Fireball x: each of its attacks also gives Burn x to one other random enemy on the table.",
            ["Fire"] = "Fire Shield x: an enemy that hits it in melee gets Burn x, even if the hit kills it. The burn waits for that enemy's next turn.",
            ["Scorch"] = "Scorch x: +x attack against a burning enemy. A Half-Ranged unit counts it when it looks for a kill, and when it can't kill it attacks the enemy it would deal the most damage to.",
            ["Purge"] = "Purge x: when it activates, before attacking, the enemy on the table with the most different buffs (Strengthen, Toughen, Haste, Sunder; ties at random) has each of those buffs reduced by x.",
            // Dungeon and Fortress (design draft 31 Dec, built 1 Jan)
            ["Retreat"] = "Retreat: after a turn in which it attacked, it goes to the bottom of your deck, if you have another unit on the table. It drops Weak, Vulnerable, Blind and Slow, but keeps Burn and its damage. Once per fight.",
            ["Steal"] = "Steal x: when it activates, before attacking, the enemy on the table with the most different buffs (Strengthen, Toughen, Haste, Sunder; ties at random) has each of those buffs reduced by x, and this unit gains what it removes.",
            ["Rearguard"] = "Rearguard x: each time another of your units retreats, it gets Toughen x. It doesn't stack: another retreat only renews it.",
            ["Regenerate"] = "Regenerate x: before attacking, it loses 1 stack of every debuff on it and heals itself x. If it is burning, it puts the Burn out instead of healing. Wound stops the healing.",
            // Elves (user, 1 Jan)
            ["Spotter"] = "Spotter: while one is on the table, your Longbowmen and Snipers have Hunter.",
            ["Fellowship"] = "Fellowship: while you have units of all 5 tiers on the table (a unit and its upgrade are the same tier), Fellowship Attack x gives +x attack and Fellowship Armor x gives Armor x.",
            ["Advanced"] = "Advanced Magical Attack: as Magical Attack, but each debuff is 2 instead of 1 (Blind 2 and Slow 2 last 2 turns).",
        };

        public static readonly Dictionary<string, string> FactionBlurb = new Dictionary<string, string>
        {
            ["Humans"] = "Spears, shields, armour\nand healing priests",
            ["Elves"] = "Cheap early units,\nflyers and dragons",
            ["Orcs"] = "Heavy hitters, riders\nand cleaving trolls",
            ["Undead"] = "Endless hordes,\nreviving liches and reapers",
            ["Mages"] = "Gremlins, golems and genies;\nweakening spells and potions",
            ["Inferno"] = "Summoned imps and hounds,\nburning and devils",
            ["Dungeon"] = "Ambushers that strike\nand slip back into the deck",
            ["Fortress"] = "Swamp beasts that grow\nstronger with every hit",
        };

        /// <summary>The statuses, in the order the almanac lists them.</summary>
        public static readonly string[] StatusKinds = { "Weak", "Vulnerable", "Burn", "Blind", "Slow", "Strengthen", "Toughen", "Haste", "Sunder" };

        public static string Explain(string keyword)
        {
            string word = keyword.StartsWith("Heavy Armor") ? "Heavy Armor" : keyword.Split(' ')[0];
            return KeywordText.TryGetValue(word, out var t) ? t : keyword;
        }

        /// <summary>
        /// The rules text with this card's own keyword (e.g. "First Strike 1") in bold in place of the generic "First Strike x",
        /// and its number in the text ("+1 attack on its first attack"). Applies Weak / Vulnerable / Burn explain just that debuff.
        /// </summary>
        public static string ExplainBold(string keyword, string b0 = "<b>", string b1 = "</b>")
        {
            string t = Explain(keyword);
            int colon = t.IndexOf(':');
            if (colon <= 0) return $"{b0}{keyword}{b1}";
            var applies = Regex.Match(keyword, @"^Applies (Weak|Vulnerable|Burn|Blind|Slow)(?: (\d+))?$");
            if (applies.Success)
            {
                string num = applies.Groups[2].Success ? applies.Groups[2].Value : "1";   // "Applies Slow" alone is Slow 1 (30 Dec)
                string rule = StatusRule(applies.Groups[1].Value, num);
                return $"{b0}{keyword}{b1}: each hit gives the target {applies.Groups[1].Value} {num} ({rule.Substring(rule.IndexOf(':') + 2).TrimEnd('.')}).";
            }
            var fellow = Regex.Match(keyword, @"^Fellowship (Attack|Armor) (\d+)$");
            if (fellow.Success)
                return $"{b0}{keyword}{b1}: " + (fellow.Groups[1].Value == "Attack" ? $"+{fellow.Groups[2].Value} attack" : $"Armor {fellow.Groups[2].Value}")
                    + " while you have units of all 5 tiers on the table (a unit and its upgrade are the same tier).";
            string body = t.Substring(colon);
            // Inferno: Kennel Hound, Gate Imp, Summons Familiar name the unit they bring
            var named = Regex.Match(keyword, @"^(?:Kennel|Gate|Summons) ([A-Za-z' ]+?)(?: \d+)?$");
            if (named.Success)
            {
                string unit = named.Groups[1].Value;
                return $"{b0}{keyword}{b1}" + body.Replace("the unit it names", ("AEIOU".IndexOf(char.ToUpperInvariant(unit[0])) >= 0 ? "an " : "a ") + unit);
            }
            var n = Regex.Match(keyword, @"(\d+)$");
            if (n.Success) body = Regex.Replace(body, @"\b[xXN]\b", n.Groups[1].Value);
            return $"{b0}{keyword}{b1}{body}";
        }

        /// <summary>A rules text with its name (before the colon) in bold, e.g. "<b>Armor x</b>: takes x less...".</summary>
        public static string BoldHead(string text, string b0 = "<b>", string b1 = "</b>")
        {
            int colon = text.IndexOf(':');
            return colon > 0 ? $"{b0}{text.Substring(0, colon)}{b1}{text.Substring(colon)}" : $"{b0}{text}{b1}";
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
                case "Strengthen": return $"Strengthen {n}: its attacks next turn have {n} more attack.";
                case "Toughen": return $"Toughen {n}: {n} more armor against the next attack that hits it. Its own attacks don't use it up.";
                case "Haste": return $"Haste {n}: for its next {n} turn(s) its attacks are mounted (they ignore protection) and have Sweep (+1 against a pair, +2 against a triple).";
                case "Sunder": return $"Sunder {n}: for its next {n} turn(s) its attacks have Cleave and Heavy 1 (they ignore 1 armor; leftover damage from a kill carries into the unit behind).";
                case "Enrage": return $"Enrage: +{n} attack for the rest of the fight (it has taken damage {n} time(s)).";
                case "Immune": return "Immune 1 this fight (Talisman of Resolve or Potion of Resistance): debuffs on it are 1 smaller.";
                case "Bloodthirst": return $"Bloodthirst (Trophy Hall): +{n} attack for the rest of the fight, +1 for each unit it has killed.";
                default: return kind;
            }
        }
    }
}
