using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Sim;

namespace Hommage.Core.Economy
{
    /// <summary>What a campaign map sets for one round of its calendar (null: drawn as usual). Seat 0 is you, seat 1 the enemy.</summary>
    public sealed class SetRound
    {
        /// <summary>The battlefield that starts this round (only in a battlefield's start round).</summary>
        public string Battlefield;
        /// <summary>The start of the daily event's name ("Each player gains gold", "Plague"...).</summary>
        public string DailyEvent;
        /// <summary>Per seat: the mercenaries offered at a camp. The enemy is offered one, and always hires it if it can.</summary>
        public readonly string[][] Camp = new string[2][];
        /// <summary>Per seat: the items offered in an item round. The enemy is offered one.</summary>
        public readonly string[][] Items = new string[2][];
        /// <summary>The merchant's three items (each side sees those its faction can have).</summary>
        public string[] Merchant;
        /// <summary>Campaign, Inferno maps: the enemy seat's allies' camp and item picks (ally number -> names).</summary>
        public readonly Dictionary<int, string[]> AllyCamp = new Dictionary<int, string[]>(), AllyItems = new Dictionary<int, string[]>();
    }

    /// <summary>A purchase only one map has (the Wall's upgrades in Humans 3), listed with the buildings.</summary>
    public sealed class MapAction
    {
        public string Id, Label, Description;
        /// <summary>The seat that may buy it (0: you).</summary>
        public int Seat;
        public Func<PlayerState, int> Cost = _ => 0;
        /// <summary>Why it can't be bought now (gold aside), or null.</summary>
        public Func<PlayerState, string> Blocked = _ => null;
        public Action<PlayerState, int> Apply = (p, round) => { };
        /// <summary>The card picture for its tile (a unit's name, or a Resources path).</summary>
        public string Art;
    }

    /// <summary>
    /// A campaign map's rules (user's campaign, 1-2 Jan 2027): income, the set calendar, what may be built, and effects each
    /// round or fight. It rides on <see cref="GameRules.Map"/>, so the AI's look-ahead copies play by it too. Null in every
    /// other game, which is then exactly as before.
    /// </summary>
    public sealed class MapRules
    {
        public string Id;
        /// <summary>The normal round whose income the map's round 1 pays (user, 2 Jan: about when a game has earned the head start).</summary>
        public int StartRound = 1;
        /// <summary>The map's own draws of the 1.6-2x income: the same every time the map is played.</summary>
        public ulong IncomeSeed = 1;
        /// <summary>The map's expected last round (user, 2 Jan): its counted round climbs in a straight line from
        /// <see cref="StartRound"/> in round 1 to this in this round. 0: the normal game's rounds from the start round.</summary>
        public int LastRound;
        /// <summary>Maps with their own gold (Humans 3): (counted round, seat) -> gold, in place of the draws.</summary>
        public Func<double, int, int> SeatIncome;
        /// <summary>Why a player can't end their buy phase yet (Mages 1: a Golem part to choose), or null.</summary>
        public Func<PlayerState, string> BeforeFight;
        /// <summary>Fortress 3: each army is split in two halves, and each half fights its own battle (see <see cref="Fronts"/>).</summary>
        public bool TwoFronts;
        /// <summary>Round -> what the map sets that round.</summary>
        public readonly Dictionary<int, SetRound> Rounds = new Dictionary<int, SetRound>();
        /// <summary>Why an action is not allowed on this map (null: allowed).</summary>
        public Func<PlayerState, TurnAction, string> Forbid;
        /// <summary>Tiers the map leaves out, for a hero who builds in tier order (Arthur skips tier 3 in Humans 1).</summary>
        public Func<PlayerState, int, bool> TierLeftOut;
        /// <summary>After the pools grow, at the start of every round.</summary>
        public Action<PlayerState, int> RoundStart;
        /// <summary>After each fight: the player, +1 won / -1 lost / 0 draw, the round (Orcs 2's streak gold).</summary>
        public Action<PlayerState, int, int> AfterFight;
        /// <summary>Extra rounds per unit for a player's tier pool (Orcs 1: your pools grow slower).</summary>
        public Func<PlayerState, int, int> CycleDelta;
        /// <summary>After a player's purchase (Orcs 1: a hire leaves the shared Guild row).</summary>
        public Action<PlayerState, TurnAction> AfterApply;
        /// <summary>Guild offers at the mercenary's own price, no slot markup (Orcs 1).</summary>
        public bool GuildAtCost;
        /// <summary>Corpses a player gets from a fight: (player, the normal number) -> corpses (Undead 3: two per kill for you).</summary>
        public Func<PlayerState, int, int> Corpses;
        /// <summary>A seat's extra gold in a round: (round, seat) -> gold (Undead 3: Fortress +5).</summary>
        public Func<int, int, int> SeatBonus;
        /// <summary>Keywords the map adds to a player's unit (Undead 3: the parts on your Abominations), or null.</summary>
        public Func<PlayerState, Data.UnitDef, string[]> AddKeywords;
        /// <summary>After each fight, with the fight itself (Undead 3: which parts were harvested).</summary>
        public Action<PlayerState, Combat.Fight> AfterFightSeen;
        /// <summary>A map's own way to end the game, checked after each fight: (you, enemy) -> the winner's seat, or -1 to play
        /// on (Mages 3: 200 gold saved wins, 6 lost fights loses).</summary>
        public Func<PlayerState, PlayerState, int> Decide;
        /// <summary>A line for the calendar about a round (Elves 3: the night's length), or null.</summary>
        public Func<int, string> CalendarNote;
        /// <summary>The map's fight effects for a player.</summary>
        public Action<PlayerState, FightBonus> Bonus;
        /// <summary>Items that work differently on this map (by name).</summary>
        public readonly Dictionary<string, ItemDef> ItemOverrides = new Dictionary<string, ItemDef>(StringComparer.OrdinalIgnoreCase);
        public readonly List<MapAction> Actions = new List<MapAction>();
        /// <summary>Each side's start, applied once before round 1 (seat, player).</summary>
        public Action<PlayerState> Setup;

        int[] draws;
        readonly object drawLock = new object();

        public SetRound SetFor(int round) => Rounds.TryGetValue(round, out var s) ? s : null;
        public MapAction Action(string id, int seat) => Actions.FirstOrDefault(a => a.Id == id && a.Seat == seat);
        public ItemDef Item(string name) => ItemOverrides.TryGetValue(name, out var i) ? i : Economy.Items.Named(name);

        /// <summary>Gold a seat gets at the start of a round on this map.</summary>
        public int Income(GameRules rules, int round, int seat)
        {
            int gold = SeatIncome != null ? SeatIncome(Counted(round), seat) : Drawn(rules, round);
            if (SeatScale != null) gold = (int)Math.Floor(gold * SeatScale(seat));   // Inferno 1: you get 1.5 times the usual
            return gold + (SeatBonus?.Invoke(round, seat) ?? 0);
        }

        /// <summary>A seat's income as a multiple of the map's (Inferno 1: yours x 1.5), or null.</summary>
        public Func<int, double> SeatScale;

        /// <summary>
        /// The round a map round counts as for income (user, 2 Jan): start round + (round - 1) x (last round - start round) /
        /// (last round - 1). A map with a head start begins richer than a normal game but grows more slowly, and its last
        /// round pays about what it would in a normal game of that length. Rounds after the last one carry on in the same line.
        /// </summary>
        public double Counted(int round) => LastRound > 1 && LastRound > StartRound
            ? StartRound + (round - 1) * (double)(LastRound - StartRound) / (LastRound - 1)
            : StartRound + round - 1;

        /// <summary>The map's own 1.6-2x draw for a round, at its counted round.</summary>
        public int Drawn(GameRules rules, int round)
        {
            if (round < 1) return 0;
            lock (drawLock)
            {
                if (draws == null || draws.Length <= round)
                {
                    var rng = new SeededRng(IncomeSeed);
                    var list = new int[Math.Max(64, round + 1)];
                    for (int r = 1; r < list.Length; r++)
                    {
                        var (min, max) = rules.IncomeRangeAt(Counted(r));
                        list[r] = min == max ? min : rng.Range(min, max);
                    }
                    draws = list;
                }
                return draws[round];
            }
        }
    }
}
