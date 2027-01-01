using System;
using System.Collections.Generic;
using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    /// <summary>
    /// What a faction's unique building does. The first five are the user's design (20 Dec 2026); the rest are
    /// alternatives for balance testing (simulator: --unique "Humans=ExtraHealthLow,...").
    /// </summary>
    public enum UniqueEffect
    {
        None, PairTier3, ExtraHealth, FirstStrike, Rage,
        /// <summary>Ranged and Half-Ranged units +1 attack.</summary>
        RangedPower,
        /// <summary>+2 attack on each unit's first attack of the fight.</summary>
        FirstStrike2,
        /// <summary>Grievous Wounds: enemies this side damages can't be healed or revived for the rest of the fight.</summary>
        Wound,
        /// <summary>Bloodthirst: each kill gives the killer +1 attack for the rest of the fight (up to +2).</summary>
        Bloodthirst,
        /// <summary>Bloodthirst up to +3.</summary>
        Bloodthirst3,
        /// <summary>Undying: Horde units +1 health.</summary>
        Undying,
        /// <summary>Necropolis: Revive units revive 1 more.</summary>
        ReviveBoost,
        /// <summary>University (Mages, 24 Dec): the numbers on the buffs and debuffs your units give are 1 higher.</summary>
        Amplify,
        /// <summary>Order of Fire (Inferno, 30 Dec): Burn on enemies burns one extra turn.</summary>
        LongBurn,
        /// <summary>Order of Fire, variation: Burn on enemies deals 1 more damage instead.</summary>
        HotBurn,
        /// <summary>Labyrinth (Dungeon, 1 Jan; remade by the user the same day): Retreat twice a fight, First Strike for 2 attacks.</summary>
        Labyrinth,
        /// <summary>Blood Obelisk (Fortress, 1 Jan): all units gain Enrage (+1 at most for those without it); Enrage units heal 1 on their first enrage.</summary>
        BloodObelisk,
        /// <summary>Council Oak (Elves, user 1 Jan; replaced the Ambush Grove): the first unit of each tier played each fight gets +1 attack and +1 health.</summary>
        CouncilOak,
    }

    /// <summary>
    /// The three extra buildings every faction can buy (user design, 20 Dec 2026), numbered 1-3:
    ///   1 = Pairing I (T1 and T1.5 units fight in pairs), 2 = Pairing II (T2 and T2.5), 3 = the faction's unique building.
    /// Horde units fight in pairs anyway; with the matching pairing building they fight in triples.
    /// </summary>
    public static class FactionBuildings
    {
        public const int Count = 3;

        /// <summary>Balance testing: replace a faction's unique effect (faction name -> effect).</summary>
        public static readonly Dictionary<string, UniqueEffect> Overrides = new Dictionary<string, UniqueEffect>();

        public static UniqueEffect Unique(FactionDef f)
        {
            if (f != null && Overrides.TryGetValue(f.Name, out var o)) return o;
            switch (f?.Name)
            {
                case "Undead": return UniqueEffect.PairTier3;
                case "Humans": return UniqueEffect.ExtraHealth;
                case "Elves": return UniqueEffect.CouncilOak;   // 1 Jan (user): was the Ambush Grove (FirstStrike)
                case "Orcs": return UniqueEffect.Bloodthirst;
                case "Mages": return UniqueEffect.Amplify;
                case "Inferno": return UniqueEffect.LongBurn;
                case "Dungeon": return UniqueEffect.Labyrinth;
                case "Fortress": return UniqueEffect.BloodObelisk;
                default: return UniqueEffect.None;
            }
        }

        public static string Name(FactionDef f, int k)
        {
            switch (k)
            {
                case 1: return "Pairing I";
                case 2: return "Pairing II";
                default:
                    switch (Unique(f))
                    {
                        case UniqueEffect.PairTier3: return "Pairing III";
                        case UniqueEffect.ExtraHealth: return "Barracks";
                        case UniqueEffect.FirstStrike: return "Ambush Grove";
                        case UniqueEffect.Rage: return "Blood Pit";
                        case UniqueEffect.RangedPower: return "Archery Range";
                        case UniqueEffect.FirstStrike2: return "Ambush Grove";
                        case UniqueEffect.Wound: return "Butcher's Yard";
                        case UniqueEffect.Bloodthirst: case UniqueEffect.Bloodthirst3: return "Trophy Hall";
                        case UniqueEffect.Undying: return "Crypt";
                        case UniqueEffect.ReviveBoost: return "Necropolis";
                        case UniqueEffect.Amplify: return "University";
                        case UniqueEffect.LongBurn: case UniqueEffect.HotBurn: return "Order of Fire";
                        case UniqueEffect.Labyrinth: return "Labyrinth";
                        case UniqueEffect.BloodObelisk: return "Blood Obelisk";
                        case UniqueEffect.CouncilOak: return "Council Oak";
                        default: return "Unique building";
                    }
            }
        }

        public static string Describe(FactionDef f, int k)
        {
            switch (k)
            {
                case 1: return "T1 and T1.5 units fight in pairs (Horde: triples)";
                case 2: return "T2 and T2.5 units fight in pairs (Horde: triples)";
                default:
                    switch (Unique(f))
                    {
                        case UniqueEffect.PairTier3: return "T3 and T3.5 units fight in pairs";
                        case UniqueEffect.ExtraHealth: return "all units +1 health";
                        case UniqueEffect.FirstStrike: return "all units +1 attack on their first attack of each fight";
                        case UniqueEffect.Rage: return "all units +1 attack while injured";
                        case UniqueEffect.RangedPower: return "Ranged and Half-Ranged units +1 attack";
                        case UniqueEffect.FirstStrike2: return "all units +2 attack on their first attack of each fight";
                        case UniqueEffect.Wound: return "enemies your units damage can't be healed or revived this fight";
                        case UniqueEffect.Bloodthirst: return "each kill gives the killer +1 attack this fight (max +2)";
                        case UniqueEffect.Bloodthirst3: return "each kill gives the killer +1 attack this fight (max +3)";
                        case UniqueEffect.Undying: return "Horde units +1 health";
                        case UniqueEffect.ReviveBoost: return "Revive units revive 1 more";
                        case UniqueEffect.Amplify: return "your units' buffs and debuffs +1 (Weak, Vulnerable, Burn, Blind, Slow, Strengthen, Toughen, Haste, Sunder)";
                        case UniqueEffect.LongBurn: return "Burn on enemies lasts one extra turn: it deals its damage twice. Immune can't drop your Burn below 1 (from your units, the Brimstone Vents and Wildfire)";
                        case UniqueEffect.HotBurn: return "Burn on enemies deals 1 more damage. Immune can't drop your Burn below 1 (from your units, the Brimstone Vents and Wildfire)";
                        case UniqueEffect.Labyrinth: return "your units can retreat twice a fight, and First Strike lasts their first 2 attacks after they come up from the deck";
                        case UniqueEffect.CouncilOak: return "the first unit of each tier you play each fight gets +1 attack and +1 health for that fight";
                        case UniqueEffect.BloodObelisk: return "all your units gain Enrage; on units that didn't already have it, it stops at +1 attack. Units that did heal 1 the first time they enrage each fight";
                        default: return "no effect";
                    }
            }
        }

        public static int Cost(GameRules rules, FactionDef f, int k) =>
            rules.FactionBuildingCosts.TryGetValue($"{f.Name}:{k}", out int c) ? c
            : rules.FactionBuildingCosts.TryGetValue(k.ToString(), out c) ? c
            : k * 10;

        /// <summary>Units whose strength this building adds to (the AI values the building as a share of their value).</summary>
        public static bool Affects(FactionDef f, int k, UnitDef u)
        {
            switch (k)
            {
                case 1: return u.Tier == 1;
                case 2: return u.Tier == 2;
                default:
                    switch (Unique(f))
                    {
                        case UniqueEffect.PairTier3: return u.Tier == 3;
                        case UniqueEffect.RangedPower: return u.Ranged || u.HalfRanged;
                        case UniqueEffect.Undying: return u.Horde;
                        case UniqueEffect.ReviveBoost: return u.Revive > 0;
                        case UniqueEffect.Amplify: return u.UsesStatuses;
                        case UniqueEffect.LongBurn: case UniqueEffect.HotBurn: return u.AppliesBurn > 0 || u.Fireball > 0 || u.FireShield > 0 || u.Scorch > 0;
                        case UniqueEffect.Labyrinth: return u.Retreat || u.FirstStrike > 0;
                        case UniqueEffect.None: return false;
                        default: return true;
                    }
            }
        }

        /// <summary>Value-table key for building k (e.g. "B1").</summary>
        public static string Key(int k) => "B" + k;
    }
}
