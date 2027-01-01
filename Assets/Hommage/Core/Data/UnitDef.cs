using System;
using System.Collections.Generic;
using System.Globalization;

namespace Hommage.Core.Data
{
    /// <summary>
    /// Static definition of a unit card: stats plus parsed keywords.
    /// Keywords are written as in the rules, e.g. "Armor 1", "Heavy", "Heavy 1", "Heal 2", "Attacks 2", "Half-Ranged".
    /// </summary>
    public sealed class UnitDef
    {
        /// <summary>Value used for plain "Heavy" (ignores all armor).</summary>
        public const int HeavyAll = 1000000;

        public string Name { get; }
        public string Faction { get; }
        public int Tier { get; }
        public bool IsUpgrade { get; }
        public int Cost { get; }
        public int Attack { get; }
        public int Health { get; }

        public int Armor { get; private set; }
        public int Heavy { get; private set; }
        /// <summary>"Heavy Armor x": armor that Heavy does not reduce (Pierce still makes a hit deal at least 1).</summary>
        public int HeavyArmor { get; private set; }
        public int Heal { get; private set; }
        public int AttackCount { get; private set; } = 1;
        public bool Spear { get; private set; }
        public bool Ranged { get; private set; }
        public bool HalfRanged { get; private set; }
        public bool Mounted { get; private set; }
        public bool Flying { get; private set; }
        public bool Cleave { get; private set; }
        public bool Shield { get; private set; }
        /// <summary>Pierce: its hits always deal at least 1 damage, whatever the armor.</summary>
        public bool Pierce { get; private set; }
        /// <summary>Sweep: +1 damage against a pair, +2 against a triple (counts the living members of the target's stack).</summary>
        public bool Sweep { get; private set; }
        /// <summary>Wound: enemies this unit damages can't be healed or revived for the rest of the fight.</summary>
        public bool Wound { get; private set; }
        /// <summary>Horde (Undead): always fights paired; triples once pairing is active for its tier.</summary>
        public bool Horde { get; private set; }
        /// <summary>Revive x: before attacking, heals a stack by x; healing beyond full health brings back its dead members.</summary>
        public int Revive { get; private set; }
        /// <summary>Reap: once per activation, if an attack kills, it attacks again.</summary>
        public bool Reap { get; private set; }
        /// <summary>Leech x: after each of its attacks it heals itself x.</summary>
        public int Leech { get; private set; }
        /// <summary>First Strike x: +x attack on its first attack after it comes up from the deck (1 Jan: reworded for Retreat;
        /// a unit that never goes back plays as before).</summary>
        public int FirstStrike { get; private set; }
        /// <summary>Rally x: when its side's deck runs out, +x attack on its next attack (Whetstone).</summary>
        public int Rally { get; private set; }
        /// <summary>Hunter: attacks a tier 5 enemy if one is on the table (one it can kill first), else targets normally.</summary>
        public bool Hunter { get; private set; }
        /// <summary>Giant Slayer x: +x attack against tier 5 units.</summary>
        public int GiantSlayer { get; private set; }
        /// <summary>Super Cleave: like Cleave, but keeps cleaving while it keeps killing (Smaug's Dragon).</summary>
        public bool SuperCleave { get; private set; }
        /// <summary>Taunt (mercenaries, 23 Dec): while it is on the table, enemy Ranged and Flying units must target it.</summary>
        public bool Taunt { get; private set; }
        /// <summary>Wall (campaign, Humans 3): while it is on the table, every enemy attack must target it.</summary>
        public bool Wall { get; private set; }
        /// <summary>Stakes (campaign, Undead 1: the Vampire Hunters): Leech doesn't heal a unit that hits this one.</summary>
        public bool Stakes { get; private set; }
        /// <summary>Egg (campaign, Fortress 2): a Hydra egg that can't fight; it hatches after surviving fights.</summary>
        public bool Egg { get; private set; }
        /// <summary>Egg Thief (campaign, Fortress 2: the Dungeon's Harpies): goes for an egg first, unless a Taunt unit stops it.</summary>
        public bool EggThief { get; private set; }
        /// <summary>Runner (campaign, Orcs 2: the Loot Runners): after its first attack, it leaves the fight on its next turn.</summary>
        public bool Runner { get; private set; }
        /// <summary>Immune (user, 24 Dec): it can't be given debuffs (Weak, Vulnerable, Burn, Blind, Slow, the Hexblade's hex).</summary>
        /// <summary>Immune N (user, 28 Dec): debuffs on it are N smaller, Blind and Slow too (30 Dec). "Immune" alone is Immune 1.</summary>
        public int Immune { get; private set; }
        /// <summary>Enrage (Hydra, user 27 Dec): +1 attack for the rest of the fight each time it takes damage and lives.</summary>
        public bool Enrage { get; private set; }
        /// <summary>Skyhunter x: +x attack against Flying units.</summary>
        public int Skyhunter { get; private set; }
        /// <summary>Breaker: each hit removes 1 Armor from the target for the rest of the fight (29 Dec: then Heavy Armor).</summary>
        public bool Breaker { get; private set; }
        /// <summary>
        /// Pack Hunters (Wolf and Warg Riders, user 29 Dec): with pairing active for it, a single Pack Hunters unit joins another
        /// single one on the table - when its pair partner dies, and when it is played alone (after it attacks).
        /// </summary>
        public bool PackHunters { get; private set; }
        /// <summary>Harass: each attack after the first in an activation goes to a different enemy than the one just hit, if there is one.</summary>
        public bool Harass { get; private set; }
        /// <summary>Long Reach (user, 27 Dec): Flying enemies don't protect against its attacks (Ranged ones still do).</summary>
        public bool LongReach { get; private set; }
        /// <summary>Headshot (user, 27 Dec): if a hit with +1 attack that ignores armor would kill the target, the hit does that.</summary>
        public bool Headshot { get; private set; }
        /// <summary>Fast (the Workshop's Catapult, user 30 Dec): when this card comes up it acts at once and the side goes on to
        /// its next card (or its back unit) in the same turn: it doesn't take up the turn.</summary>
        public bool Fast { get; private set; }
        /// <summary>One Use (the Catapult, user 30 Dec): the card fires when it comes up and then leaves the fight. It never goes
        /// on the table, so it can't be hit, and a side left with only One Use cards is out.</summary>
        public bool OneUse { get; private set; }
        // ---- Inferno (user's design draft, 30 Dec) ----
        /// <summary>Kennel X [N]: on its turn, if its summon is ready and the side has fewer living summoned X than N per living
        /// unit with Kennel X (N = 1), it summons an X, and attacks as well (user, 30 Dec; the draft: instead of attacking).</summary>
        public string KennelUnit { get; private set; }
        public int KennelCount { get; private set; }
        /// <summary>Gate X [N]: N times a fight (1), when another ally dies, it summons an X (Imp).</summary>
        public string GateUnit { get; private set; }
        public int GateUses { get; private set; }
        /// <summary>Summons X [N]: after a turn in which it attacked, if its summon is ready, it summons an X (at most N a fight; no
        /// number = no limit).</summary>
        public string SummonUnit { get; private set; }
        public int SummonLimit { get; private set; }
        /// <summary>Summon Cooldown N: after summoning, its next N turns can't summon (1).</summary>
        public int SummonCooldown { get; private set; } = 1;
        /// <summary>Fireball X: each attack also gives Burn X to one other random enemy on the table.</summary>
        public int Fireball { get; private set; }
        /// <summary>Fire Shield X: an enemy that hits it in melee gets Burn X, even if the hit kills it.</summary>
        public int FireShield { get; private set; }
        /// <summary>Scorch X: X more attack against a burning enemy.</summary>
        public int Scorch { get; private set; }
        /// <summary>Purge N (user, 30 Dec evening): when it activates, before attacking, the enemy on the table with the most
        /// different buffs (Strengthen, Toughen, Haste, Sunder; ties at random) loses N stacks of each.</summary>
        public int Purge { get; private set; }
        // ---- Dungeon and Fortress (design draft, 31 Dec; built 1 Jan) ----
        /// <summary>Retreat: after its turn, if it attacked and another unit of its side is on the table, it goes to the bottom of
        /// its deck (once per fight). It drops Weak, Vulnerable, Blind and Slow, but keeps Burn and its damage.</summary>
        public bool Retreat { get; private set; }
        /// <summary>Steal N: as Purge N, but it gains the buffs it removes.</summary>
        public int Steal { get; private set; }
        /// <summary>Rearguard X: each time another unit of its side retreats, it gets Toughen X (no stacking: it renews).</summary>
        public int Rearguard { get; private set; }
        /// <summary>Spotter (Elves, user 1 Jan): while one is on the table, your Longbowmen and Snipers have Hunter.</summary>
        public bool Spotter { get; private set; }
        /// <summary>Fellowship (Elves, user 1 Jan): while you have units of all 5 tiers on the table, +x attack (Fellowship Attack x)
        /// or Armor x (Fellowship Armor x).</summary>
        public int FellowshipAttack { get; private set; }
        public int FellowshipArmor { get; private set; }
        /// <summary>Regenerate X: before attacking it loses 1 stack of every debuff and heals itself X (a burning one puts the
        /// Burn out instead of healing; Wound stops the healing).</summary>
        public int Regenerate { get; private set; }
        public bool Summons => KennelUnit != null || SummonUnit != null;
        // ---- Mages (24 Dec, the user's Tower-inspired design): debuffs on hit, buffs for allies ----
        /// <summary>Applies Weak X / Vulnerable X / Burn X: each hit gives the target that debuff.</summary>
        public int AppliesWeak { get; private set; }
        public int AppliesVulnerable { get; private set; }
        public int AppliesBurn { get; private set; }
        /// <summary>Applies Blind X / Applies Slow X (mercenaries, 27 Dec): each hit gives the target Blind X / Slow X (X turns;
        /// "Applies Slow" alone is 1).</summary>
        public int AppliesBlind { get; private set; }
        public int AppliesSlow { get; private set; }
        /// <summary>Strengthen Ally X / Toughen Ally X: when it activates, a random other ally gets Strengthen X / Toughen X.</summary>
        public int StrengthenAlly { get; private set; }
        public int ToughenAlly { get; private set; }
        /// <summary>Buff Ally X (user, 31 Dec): when it activates, a random other ally gets one random buff at X.</summary>
        public int BuffAlly { get; private set; }
        /// <summary>Random Buff N: when it activates, N other allies each get a random buff (Strengthen 1, Toughen 1, Haste 1 or Sunder 1).</summary>
        public int RandomBuffs { get; private set; }
        /// <summary>Magical Attack: each hit applies a random debuff (Weak 1, Vulnerable 1, Burn 1, Blind 1 or Slow 1).</summary>
        public bool MagicalAttack { get; private set; }
        /// <summary>Advanced Magical Attack: each hit applies the debuff that suits the target's stats.</summary>
        public bool AdvancedMagicalAttack { get; private set; }
        /// <summary>True if the unit gives buffs or debuffs (the University strengthens these).</summary>
        public bool UsesStatuses => AppliesWeak + AppliesVulnerable + AppliesBurn + StrengthenAlly + ToughenAlly + BuffAlly + RandomBuffs + AppliesBlind + AppliesSlow > 0 || MagicalAttack || AdvancedMagicalAttack;

        /// <summary>A neutral mercenary (no line, bank or building; never paired or upgraded).</summary>
        public bool IsMercenary => Faction == MercenaryFaction;
        public const string MercenaryFaction = "Mercenary";

        /// <summary>The card this was derived from (itself for a card from the data). Stats and AI values use the original.</summary>
        public UnitDef Original { get; private set; }

        public IReadOnlyList<string> Keywords { get; }

        /// <summary>The unit line (base + upgrade) this unit belongs to; null for ad-hoc test units.</summary>
        public UnitLine Line { get; internal set; }

        /// <summary>Orders tiers including upgrades: T1 = 2, T1.5 = 3, T2 = 4 ...</summary>
        public int TierRank => Tier * 2 + (IsUpgrade ? 1 : 0);

        public string TierLabel => IsUpgrade ? Tier + ".5" : Tier.ToString(CultureInfo.InvariantCulture);

        /// <summary>True if attacks aimed at this unit are redirected (Ranged and Flying units).</summary>
        public bool GrantsProtection => Ranged || Flying;

        /// <summary>True if this unit protects against <paramref name="attacker"/>: Ranged always, Flying unless the attacker has Long Reach.</summary>
        public bool ProtectsAgainst(UnitDef attacker) => Ranged || (Flying && !attacker.LongReach);

        /// <summary>True if this unit's normal attacks ignore enemy protection (Flying and Mounted).</summary>
        public bool IgnoresProtection => Flying || Mounted;

        public UnitDef(string name, string faction, int tier, bool isUpgrade, int cost, int attack, int health,
            IEnumerable<string> keywords)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Unit needs a name");
            if (health <= 0) throw new ArgumentException($"{name}: health must be positive");
            Name = name;
            Faction = faction ?? "";
            Tier = tier;
            IsUpgrade = isUpgrade;
            Cost = cost;
            Attack = attack;
            Health = health;
            var list = new List<string>();
            if (keywords != null)
                foreach (var k in keywords) { ApplyKeyword(k); list.Add(k.Trim()); }
            Keywords = list;
            Original = this;
        }

        /// <summary>
        /// A modified copy for one player's fights (hero and item effects): attack/health changes, keywords added
        /// (an existing keyword keeps the stronger value) and removed (by keyword name).
        /// </summary>
        public UnitDef Derive(int dAttack, int dHealth, IEnumerable<string> add = null, IEnumerable<string> remove = null)
        {
            var removed = new HashSet<string>(remove ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var k in Keywords) if (!removed.Contains(Split(k).word)) list.Add(k);
            foreach (var k in add ?? Array.Empty<string>())
            {
                var (word, n) = Split(k);
                int i = list.FindIndex(x => string.Equals(Split(x).word, word, StringComparison.OrdinalIgnoreCase));
                if (i < 0) { list.Add(k); continue; }
                var (_, old) = Split(list[i]);
                // Keep the stronger: no number (e.g. full Heavy) beats a number; otherwise the larger number.
                if (old == null) continue;
                if (n == null || n > old) list[i] = k;
            }
            return new UnitDef(Name, Faction, Tier, IsUpgrade, Cost, Math.Max(0, Attack + dAttack), Math.Max(1, Health + dHealth), list)
                { Line = Line, Original = Original };
        }

        static (string word, int? number) Split(string keyword)
        {
            string text = (keyword ?? "").Trim();
            int space = text.LastIndexOf(' ');
            if (space > 0 && int.TryParse(text.Substring(space + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
                return (text.Substring(0, space).Trim(), n);
            return (text, null);
        }

        void ApplyKeyword(string raw)
        {
            string text = (raw ?? "").Trim();
            string word = text;
            int? number = null;
            int space = text.LastIndexOf(' ');
            if (space > 0 && int.TryParse(text.Substring(space + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            {
                word = text.Substring(0, space).Trim();
                number = n;
            }

            // Inferno keywords with a unit name (30 Dec): Kennel Hound, Gate Imp 2, Summons Imp
            string lw = word.ToLowerInvariant();
            if (lw.StartsWith("kennel ")) { KennelUnit = word.Substring(7).Trim(); KennelCount = number ?? 1; return; }
            if (lw == "gate" || lw.StartsWith("gate ")) { GateUnit = lw == "gate" ? "Imp" : word.Substring(5).Trim(); GateUses = number ?? 1; return; }
            if (lw.StartsWith("summons ")) { SummonUnit = word.Substring(8).Trim(); SummonLimit = number ?? 0; return; }
            switch (word.ToLowerInvariant().Replace("-", "").Replace(" ", ""))
            {
                case "summoncooldown": SummonCooldown = Require(number, text); break;
                case "fireball": Fireball = number ?? 1; break;
                case "fireshield": FireShield = number ?? 1; break;
                case "scorch": Scorch = number ?? 1; break;
                case "purge": Purge = number ?? 1; break;
                case "retreat": Retreat = true; break;
                case "steal": Steal = number ?? 1; break;
                case "rearguard": Rearguard = number ?? 1; break;
                case "spotter": Spotter = true; break;
                case "fellowshipattack": FellowshipAttack = number ?? 1; break;
                case "fellowshiparmor": case "fellowshiparmour": FellowshipArmor = number ?? 1; break;
                case "regenerate": Regenerate = number ?? 1; break;
                case "armor": case "armour": Armor = Require(number, text); break;
                case "heavy": Heavy = number ?? HeavyAll; break;
                case "heavyarmor": case "heavyarmour": HeavyArmor = Require(number, text); break;
                case "heal": Heal = Require(number, text); break;
                case "attacks": AttackCount = Require(number, text); break;
                case "spear": Spear = true; break;
                case "ranged": Ranged = true; break;
                case "halfranged": HalfRanged = true; break;
                case "mounted": Mounted = true; break;
                case "flying": Flying = true; break;
                case "cleave": Cleave = true; break;
                case "supercleave": Cleave = true; SuperCleave = true; break;
                case "rally": Rally = Require(number, text); break;
                case "hunter": Hunter = true; break;
                case "giantslayer": GiantSlayer = Require(number, text); break;
                case "shield": Shield = true; break;
                case "pierce": Pierce = true; break;
                case "sweep": Sweep = true; break;
                case "wound": Wound = true; break;
                case "horde": Horde = true; break;
                case "revive": Revive = Require(number, text); break;
                case "reap": Reap = true; break;
                case "leech": Leech = Require(number, text); break;
                case "firststrike": FirstStrike = Require(number, text); break;
                case "taunt": Taunt = true; break;
                case "wall": Wall = true; break;
                case "stakes": Stakes = true; break;
                case "egg": Egg = true; break;
                case "eggthief": EggThief = true; break;
                case "runner": Runner = true; break;
                case "immune": Immune = number ?? 1; break;
                case "enrage": Enrage = true; break;
                case "skyhunter": Skyhunter = Require(number, text); break;
                case "breaker": Breaker = true; break;
                case "packhunters": case "packhunter": PackHunters = true; break;
                case "harass": Harass = true; break;
                case "longreach": LongReach = true; break;
                case "headshot": Headshot = true; break;
                case "fast": Fast = true; break;
                case "oneuse": OneUse = true; break;
                case "appliesweak": AppliesWeak = Require(number, text); break;
                case "appliesvulnerable": AppliesVulnerable = Require(number, text); break;
                case "appliesburn": AppliesBurn = Require(number, text); break;
                case "appliesblind": AppliesBlind = number ?? 1; break;
                case "appliesslow": AppliesSlow = number ?? 1; break;
                case "strengthenally": StrengthenAlly = Require(number, text); break;
                case "toughenally": ToughenAlly = Require(number, text); break;
                case "buffally": BuffAlly = Require(number, text); break;
                case "randombuff": case "randombuffs": RandomBuffs = Require(number, text); break;
                case "magicalattack": MagicalAttack = true; break;
                case "advancedmagicalattack": AdvancedMagicalAttack = true; break;
                default: throw new FormatException($"{Name}: unknown keyword '{text}'");
            }
        }

        int Require(int? number, string text)
        {
            if (number == null) throw new FormatException($"{Name}: keyword '{text}' needs a number");
            return number.Value;
        }

        public string StatText => $"{Attack}/{Health}" + (Keywords.Count > 0 ? " " + string.Join(", ", Keywords) : "");

        public override string ToString() => Name;
    }
}
