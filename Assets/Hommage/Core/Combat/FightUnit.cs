using System.Collections.Generic;
using Hommage.Core.Data;

namespace Hommage.Core.Combat
{
    /// <summary>One card in a fight. Health resets every fight because units are re-created per fight.</summary>
    public sealed class FightUnit
    {
        /// <summary>Unique within a fight (used for state hashing and logs).</summary>
        public int Uid { get; }
        public UnitDef Def { get; }
        /// <summary>0 = side A, 1 = side B.</summary>
        public int Side { get; }
        /// <summary>1-based position in the army list it came from (tells duplicates apart in logs).</summary>
        public int ArmyIndex { get; }

        public int Health { get; internal set; }
        public bool IsDead { get; internal set; }
        public bool IsAlive => !IsDead;
        public bool IsDamaged => Health < MaxHealth;
        /// <summary>Full health in this fight: the card's health plus any bonus (e.g. the Humans' Barracks).</summary>
        public int MaxHealth { get; internal set; }
        /// <summary>Attacks this unit has made so far in this fight (the Elves' first-attack bonus).</summary>
        public int AttacksMade { get; internal set; }
        /// <summary>Units this unit has killed with its own attacks this fight.</summary>
        public int Kills { get; internal set; }
        /// <summary>Damaged by a Wounding enemy: can't be healed or revived this fight.</summary>
        public bool Wounded { get; internal set; }
        /// <summary>Armor removed by Breaker hits this fight.</summary>
        public int ArmorLoss { get; internal set; }
        /// <summary>One-off attack bonus for the next attack (Scroll of Attack).</summary>
        public int NextAttackBonus { get; internal set; }
        /// <summary>M6 pairing: the unit stacked underneath this one (attacks with it, takes spilled damage).</summary>
        public FightUnit Partner { get; internal set; }
        /// <summary>Dead members of this unit's stack (pair/triple), which Revive can bring back.</summary>
        public List<FightUnit> Fallen { get; } = new List<FightUnit>();

        /// <summary>This unit and everything stacked under it, top first.</summary>
        public List<FightUnit> Stack()
        {
            var list = new List<FightUnit>();
            for (var u = this; u != null; u = u.Partner) list.Add(u);
            return list;
        }

        internal FightUnit(int uid, UnitDef def, int side, int armyIndex)
        {
            Uid = uid;
            Def = def;
            Side = side;
            ArmyIndex = armyIndex;
            Health = def.Health;
            MaxHealth = def.Health;
        }

        public string Label => $"{Fight.SideLabel(Side)}.{Def.Name}#{ArmyIndex}";

        public override string ToString() => $"{Label} ({Health}/{MaxHealth})";
    }

    /// <summary>One side's bonuses in a fight (from faction buildings).</summary>
    public sealed class FightBonus
    {
        /// <summary>Stack size per unit when played: 1 = alone, 2 = pair, 3 = triple.</summary>
        public System.Func<UnitDef, int> StackSize;
        public int ExtraHealth, FirstAttackBonus, InjuredAttackBonus, RangedAttackBonus;
        /// <summary>Bloodthirst: +1 attack per kill this fight, up to this many.</summary>
        public int KillAttackBonusCap;
        /// <summary>Items: when the deck runs out - Scroll of Attack (+1 next attack), Holy Water (heal 1), Shroud of Turin (Revive x).</summary>
        public bool ScrollOfAttack, HolyWater;
        public int ShroudRevive;
        public bool ExtraHealthHordeOnly;
        /// <summary>Tower Shield: T1-T4 units take this much less damage from T5 attackers.</summary>
        public int T5DamageReduction;
        /// <summary>Oluk: +x damage against injured enemies.</summary>
        public int InjuredTargetBonus;
        /// <summary>Modifiers: War Drums (+1 attack with a copy on the table), Narrow Pass (Ranged/Flying target only the front 3).</summary>
        public bool WarDrums, NarrowPass;
        /// <summary>Fresh Recruits: how many of each (fight) card were bought this round; that many get +1 health.</summary>
        public Dictionary<UnitDef, int> FreshCounts;
        public bool FreshRecruits;
        /// <summary>Round modifiers (e.g. Drill): +TierHealth health for units of tier TierHealthMin..TierHealthMax.</summary>
        public int TierHealth, TierHealthMin = 99, TierHealthMax = -1;
        public int ReviveBonus;
        /// <summary>Grievous Wounds: enemies this side damages can't be healed or revived this fight.</summary>
        public bool Wounding;

        // ---- Battlefields (23 Dec): fight modifiers lasting 3 rounds ----
        /// <summary>Open Plains: Mounted and Flying units +1 attack on their first attack.</summary>
        public bool OpenPlains;
        /// <summary>Old Forest: Ranged units +1 health.</summary>
        public bool OldForest;
        /// <summary>Marsh: Mounted units -1 attack.</summary>
        public bool Marsh;
        /// <summary>River Ford: this side's first card played +2 health.</summary>
        public bool RiverFord;

        // ---- Faction workshop-style buildings (23 Dec) ----
        /// <summary>Workshop Ballista: the first enemy each fight left on 1 health after being attacked is shot and killed.</summary>
        public bool Ballista;
        /// <summary>Workshop First Aid Tent: the first allied unit each fight injured (not killed) by an attack is healed 1.</summary>
        public bool FirstAidTent;
        /// <summary>Workshop Catapult: when this side's deck runs out, a 1-attack hit with Sweep on the enemy front unit.</summary>
        public bool Catapult;
        /// <summary>Elves' Tree of Life: units of tier 1..this get +1 health (0 = none).</summary>
        public int LowTierHealthUpTo;
        /// <summary>Orc potions (this fight only): Bigness (+1 health to all units), Bravery (every unit has at least Giant Slayer 1).</summary>
        public int PotionHealth, MinGiantSlayer;
    }

    public sealed class FightSide
    {
        public int Index { get; }
        public string Label => Fight.SideLabel(Index);

        /// <summary>Draw pile. Index 0 is the top card (played next).</summary>
        public List<FightUnit> Deck { get; } = new List<FightUnit>();

        /// <summary>The queue on the table. Index 0 is the FRONT (newest / most recently activated).</summary>
        public List<FightUnit> Queue { get; } = new List<FightUnit>();

        /// <summary>Shield unit set aside at the start; placed at the back with the first card played.</summary>
        public FightUnit SetAsideShield { get; internal set; }

        public bool HasPlayedFirstCard { get; internal set; }
        /// <summary>The "last card of the deck" item effects have happened.</summary>
        public bool LastCardDone { get; internal set; }

        /// <summary>A unit that found no target and will strike the next card the opponent plays.</summary>
        public FightUnit Waiting { get; internal set; }
        public int WaitingAttacks { get; internal set; }

        /// <summary>Out of the fight: nothing on the table and nothing left to play.</summary>
        public bool IsOut => Queue.Count == 0 && Deck.Count == 0 && SetAsideShield == null;

        internal FightSide(int index) { Index = index; }
    }
}
