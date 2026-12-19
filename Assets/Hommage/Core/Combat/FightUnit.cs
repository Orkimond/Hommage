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
        public bool IsDamaged => Health < Def.Health;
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
        }

        public string Label => $"{Fight.SideLabel(Side)}.{Def.Name}#{ArmyIndex}";

        public override string ToString() => $"{Label} ({Health}/{Def.Health})";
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

        /// <summary>A unit that found no target and will strike the next card the opponent plays.</summary>
        public FightUnit Waiting { get; internal set; }
        public int WaitingAttacks { get; internal set; }

        /// <summary>Out of the fight: nothing on the table and nothing left to play.</summary>
        public bool IsOut => Queue.Count == 0 && Deck.Count == 0 && SetAsideShield == null;

        internal FightSide(int index) { Index = index; }
    }
}
