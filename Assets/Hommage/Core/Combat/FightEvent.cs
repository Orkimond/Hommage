using System.Collections.Generic;
using System.Text;

namespace Hommage.Core.Combat
{
    public enum FightEventType
    {
        ShieldSetAside,
        Played,
        ShieldPlaced,
        Rotated,
        Heal,
        Attack,
        Cleave,
        SpearStrike,
        Death,
        Waiting,
        WaitingStrikes,
        FightEnd,
        Paired,
        PairSpill,
        Revived,
        /// <summary>A Workshop-style machine (Ballista, Catapult) hits a unit; Actor is the machine.</summary>
        Machine,
        /// <summary>A buff or debuff is given (Mages): Actor gives Target the status in Note (Actor may be null: the Mages Guild).</summary>
        Status,
        /// <summary>Pack Hunters (29 Dec): Actor, single on the table, leaves its place and pairs up on top of Target, another single one.</summary>
        PackJoined,
        /// <summary>A One Use card (the Catapult, user 30 Dec) has fired and leaves the fight; Actor is the card.</summary>
        Spent,
        /// <summary>Inferno (30 Dec): Actor, a new unit, is summoned by Target and joins the table.</summary>
        Summoned,
        /// <summary>Dungeon (1 Jan): Actor's stack (Amount units) leaves the table for its deck (Retreat); HealthAfter 1 = to the top
        /// (Tunnels II), 0 = the bottom.</summary>
        Retreated,
    }

    /// <summary>
    /// One thing that happened in a fight. The same stream drives the text log, playback and stats.
    /// </summary>
    public sealed class FightEvent
    {
        public FightEventType Type { get; }
        /// <summary>Activation number (turn) this event belongs to; 0 = setup.</summary>
        public int Turn { get; }
        public FightUnit Actor { get; }
        public FightUnit Target { get; }
        /// <summary>Damage dealt or health restored.</summary>
        public int Amount { get; }
        /// <summary>Target's health right after the event (Actor's for events without a target).</summary>
        public int HealthAfter { get; }
        public string Note { get; }
        /// <summary>Damage events: how much the target's armor blocked (for display).</summary>
        public int Blocked { get; internal set; }
        /// <summary>Attack events: a Headshot (+1 damage that ignored armor to kill).</summary>
        public bool Headshot { get; internal set; }

        internal FightEvent(FightEventType type, int turn, FightUnit actor, FightUnit target = null,
            int amount = 0, int healthAfter = 0, string note = null)
        {
            Type = type;
            Turn = turn;
            Actor = actor;
            Target = target;
            Amount = amount;
            HealthAfter = healthAfter;
            Note = note;
        }

        public override string ToString()
        {
            string a = Actor?.Label, t = Target?.Label;
            string hp = Target != null ? $"{HealthAfter}/{Target.MaxHealth}" : "";
            switch (Type)
            {
                case FightEventType.ShieldSetAside: return $"{a} is set aside as the Shield";
                case FightEventType.Played: return Actor.Def.OneUse ? $"{a} comes up and fires" : $"{a} is played to the front ({Actor.Def.StatText})";
                case FightEventType.Spent: return $"{a} is used up and leaves the fight";
                case FightEventType.Summoned: return $"{t} summons {a}";
                case FightEventType.Retreated: return $"{a} retreats to the {(HealthAfter == 1 ? "top" : "bottom")} of its deck";
                case FightEventType.ShieldPlaced: return $"{a} (Shield) is placed at the back";
                case FightEventType.Rotated: return $"{a} rotates from the back to the front";
                case FightEventType.Heal: return $"{a} heals {t} +{Amount} -> {hp}";
                case FightEventType.Attack: return $"{a} {(Headshot ? "headshots" : "hits")} {t} for {Amount} -> {hp}";
                case FightEventType.Cleave: return $"{a} cleaves into {t} for {Amount} -> {hp}";
                case FightEventType.SpearStrike: return $"{a}'s Spear strikes {t} for {Amount} -> {hp}";
                case FightEventType.Death: return $"{a} dies";
                case FightEventType.Waiting: return $"{a} has no target and waits" + (Amount > 1 ? $" ({Amount} attacks)" : "");
                case FightEventType.WaitingStrikes: return $"{a} (waiting) strikes the new arrival {t}";
                case FightEventType.FightEnd: return Note;
                case FightEventType.Paired: return $"{a} pairs up on top of {t}";
                case FightEventType.PackJoined: return $"{a} joins {t} as a pair (Pack Hunters)";
                case FightEventType.Revived: return $"{a} brings {t} back with {Amount} health";
                case FightEventType.PairSpill: return $"{a}'s leftover damage spills into {t} for {Amount} -> {hp}";
                case FightEventType.Machine: return $"{a} hits {t} for {Amount} -> {hp}";
                case FightEventType.Status: return a == null ? $"{t} gets {Note}" : $"{a} gives {t} {Note}";
                default: return Type.ToString();
            }
        }
    }

    public static class FightLog
    {
        /// <summary>Human-readable log: one line per activation header plus indented details.</summary>
        public static string ToText(IEnumerable<FightEvent> events)
        {
            var sb = new StringBuilder();
            foreach (var e in events)
            {
                bool header = e.Type == FightEventType.Played || e.Type == FightEventType.Rotated;
                if (e.Type == FightEventType.FightEnd) sb.Append("== ");
                else if (e.Turn == 0) sb.Append("[setup] ");
                else if (header) sb.Append($"[{e.Turn,3}] ");
                else sb.Append("        ");
                sb.AppendLine(e.ToString());
            }
            return sb.ToString();
        }
    }
}
