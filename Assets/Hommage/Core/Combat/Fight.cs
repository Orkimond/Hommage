using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hommage.Core.Data;
using Hommage.Core.Sim;

namespace Hommage.Core.Combat
{
    public enum FightOutcome { InProgress, AWins, BWins, Draw }

    public enum FightEndReason { None, Elimination, MutualElimination, Stalemate, ActivationCap, Dawn }

    public sealed class FightResult
    {
        public FightOutcome Outcome { get; internal set; }
        public FightEndReason Reason { get; internal set; }
        public int Activations { get; internal set; }
        public int PointsA { get; internal set; }
        public int PointsB { get; internal set; }
        /// <summary>Fortress 3 (two fronts): each front's outcome, or null for a single fight.</summary>
        public FightOutcome[] FrontOutcomes { get; internal set; }

        public override string ToString() => $"{Outcome} ({Reason}) after {Activations} activations";
    }

    /// <summary>
    /// Resolves one auto-battle between two armies. Rules are documented in Plan/plan.html ("Locked rules").
    /// Use <see cref="Run"/> for a whole fight or <see cref="Step"/> to advance one activation at a time.
    /// </summary>
    public sealed class Fight
    {
        public const int DefaultActivationCap = 10000;

        public IReadOnlyList<FightSide> Sides => sides;
        public FightSide A => sides[0];
        public FightSide B => sides[1];

        /// <summary>Side (0/1) that activates next.</summary>
        public int ActiveSide { get; private set; }
        public int Activations { get; private set; }
        public bool IsOver => Result.Outcome != FightOutcome.InProgress;
        public FightResult Result { get; } = new FightResult();
        public IReadOnlyList<FightEvent> Events => events;
        public int ActivationCap { get; }

        readonly FightSide[] sides = { new FightSide(0), new FightSide(1) };
        readonly List<FightEvent> events = new List<FightEvent>();
        /// <summary>Off (30 Dec, faster sims) for fights nobody reads the log of: the AI's look-ahead and the judge's test
        /// fights. Only the log changes; the fight is the same.</summary>
        readonly bool keepLog;
        bool headshot;   // the attack being dealt is a Headshot (marks its event)
        readonly HashSet<(ulong, ulong)> seenStates = new HashSet<(ulong, ulong)>();
        int nextUid = 1;

        /// <summary>Deaths per side this fight (every unit that died, stack members and revived units dying again included): the Graveyard's corpses.</summary>
        public int[] Deaths { get; } = new int[2];

        static readonly UnitDef BallistaDef = new UnitDef("Ballista", "Machine", 0, false, 0, 1, 1, null);
        /// <summary>The Workshop's Catapult (user, 30 Dec): a card in the deck that hits for 1 with Sweep, Fast and One Use.</summary>
        public static readonly UnitDef CatapultDef = new UnitDef("Catapult", "Machine", 0, false, 0, 1, 1, new[] { "Sweep", "Fast", "One Use" });
        static readonly UnitDef TentDef = new UnitDef("First Aid Tent", "Machine", 0, false, 0, 0, 1, null);
        readonly int[] ballistaUsed = new int[2 * MaxOwners], tentUsed = new int[2 * MaxOwners];   // shots and heals used this fight (one per machine), per side and owner
        const int MaxOwners = 8;
        static int MachineSlot(FightUnit u) => u.Side * MaxOwners + Math.Min(u.Owner, MaxOwners - 1);
        static int MachineUsed(int[] used, FightUnit u) => used[MachineSlot(u)];
        static readonly UnitDef BurnDef = new UnitDef("Burn", "Machine", 0, false, 0, 0, 1, null);
        /// <summary>Random choices for buffs and debuffs (the fight's own random numbers; a fixed seed without one).</summary>
        SeededRng statusRng;
        int R(int n) => statusRng.Next(n);

        // ---------- Inferno (user's design draft, 30 Dec) ----------

        /// <summary>Units that can be summoned, by name (every faction unit, and the summon-only Hound and Cerberus); set when
        /// the unit data loads.</summary>
        public static Dictionary<string, UnitDef> SummonDefs = new Dictionary<string, UnitDef>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Variation switch: Brimstone Vents burn the highest-attack enemies first instead of random ones.</summary>
        public static bool VentsHighestAttack;
        /// <summary>A Kennel unit summons AND attacks on the same turn (user, 30 Dec); false = the draft's rule, the summon
        /// instead of the attack (sim --kennel-instead).</summary>
        public static bool KennelAttacksToo = true;
        /// <summary>Sim counters: attacks by Scorch units, how many hit a burning target, and summons made.</summary>
        public static long ScorchAttacks, ScorchOnBurning, SummonCount;
        /// <summary>Sim counters: Purge activations that found a buffed enemy, and the buff stacks they removed.</summary>
        public static long PurgeCount, PurgeStacks;
        readonly bool[] firstSummonDone = new bool[2];
        // ---------- Dungeon and Fortress (design draft, 31 Dec; built 1 Jan) ----------
        /// <summary>Enrage reworded (1 Jan): Burn doesn't trigger it. False = the old rule (sim --enrage-burn, for the frozen check).</summary>
        public static bool EnrageIgnoresBurn = true;
        /// <summary>The draft's variations to test (sim switches): only an undamaged unit can retreat; a retreat keeps every debuff;
        /// Enrage gives at most this much attack a fight.</summary>
        public static bool RetreatUndamagedOnly, RetreatKeepsDebuffs;
        public static int EnrageCap = StatusCap;
        /// <summary>Sim counters: retreats made.</summary>
        public static long RetreatCount;
        readonly bool[] frenzyDone = new bool[2], firstRetreatDone = new bool[2];
        // ---------- Elves (user, 1 Jan) ----------
        /// <summary>Fellowship needs units of this many different tiers on the table (the user: all 5).</summary>
        public static int FellowshipTiers = 5;
        /// <summary>Council Oak: the tiers each side has played this fight.</summary>
        readonly HashSet<int>[] oakTiers = { new HashSet<int>(), new HashSet<int>() };

        /// <summary>Council Oak: the first card of each tier a side plays each fight gets +1 attack and +1 health (a pair, all of it).</summary>
        void OakOnPlay(FightSide p, FightUnit top)
        {
            if (top == null || top.Summoned || top.Def.OneUse || !(BonusOf(top)?.CouncilOak ?? false)) return;
            if (!oakTiers[p.Index].Add(top.Owner * 16 + top.Def.Tier)) return;
            foreach (var m in top.Stack())
            {
                m.OakAttack += 1;
                m.MaxHealth += 1;
                if (m.IsAlive) m.Health += 1;
            }
        }

        /// <summary>Fellowship: this side has living units of FellowshipTiers different tiers (1-5) on the table.</summary>
        bool FellowshipOn(int side)
        {
            int mask = 0;
            foreach (var q in sides[side].Queue)
                foreach (var m in q.Stack())
                    if (m.IsAlive && m.Def.Tier >= 1 && m.Def.Tier <= 5) mask |= 1 << m.Def.Tier;
            int n = 0;
            for (int t = 1; t <= 5; t++) if ((mask & (1 << t)) != 0) n++;
            return n >= FellowshipTiers;
        }

        /// <summary>Fellowship Armor on a unit now (0 unless its side's fellowship is whole).</summary>
        int FellowArmor(FightUnit t) => t.Def.FellowshipArmor > 0 && FellowshipOn(t.Side) ? t.Def.FellowshipArmor : 0;

        /// <summary>Spotter: a Longbowman or Sniper has Hunter while a Spotter of its side is on the table.</summary>
        bool Spotted(FightUnit u)
        {
            string n = u.Def.Original.Name;
            if (n != "Longbowman" && n != "Sniper") return false;
            foreach (var q in sides[u.Side].Queue)
                foreach (var m in q.Stack())
                    if (m.IsAlive && m.Def.Spotter) return true;
            return false;
        }
        readonly HashSet<int>[] cooldownSkipped = { new HashSet<int>(), new HashSet<int>() };
        readonly List<int> gatePending = new List<int>();
        /// <summary>The stack whose turn it is (Activate), for Fire Shield's burn timing.</summary>
        List<FightUnit> acting;

        /// <summary>A summoned unit joins the back of its side's table (the front for a Gate opener's first summon).</summary>
        FightUnit PlaceSummon(FightUnit by, string unitName)
        {
            unitName = SummonedAs(by.Side, unitName);   // campaign (Orcs 3)
            if (unitName == null || !SummonDefs.TryGetValue(unitName, out var def)) return null;
            var side = sides[by.Side];
            var s = new FightUnit(nextUid++, def, by.Side, 0) { Summoned = true, Owner = by.Owner };
            var b = Bonus(by.Side);
            if (b != null && b.TableLimit > 0 && side.Queue.Count >= b.TableLimit)   // campaign (Dungeon 2): no room, so to the bottom of the deck
            {
                side.Deck.Add(s);
                firstSummonDone[by.Side] = true;
                Emit(FightEventType.Summoned, s, by);
                return s;
            }
            if (b != null && b.FirstSummonFront && !firstSummonDone[by.Side]) side.Queue.Insert(0, s);
            else side.Queue.Add(s);
            firstSummonDone[by.Side] = true;
            Emit(FightEventType.Summoned, s, by);
            System.Threading.Interlocked.Increment(ref SummonCount);
            if (def.PackHunters) TryJoinPack(s);
            if (s.Partner == null) JoinSummonedHorde(s);
            return s;
        }

        /// <summary>What this side summons in place of a unit (campaign, Orcs 3), or the unit itself.</summary>
        string SummonedAs(int side, string unitName) =>
            unitName != null && Bonus(side)?.SummonAs is Dictionary<string, string> swap && swap.TryGetValue(unitName, out var instead) ? instead : unitName;

        /// <summary>
        /// User, 2 Jan (every fight): a summoned Horde unit joins a single unit of its kind on the table that has never been part
        /// of a stack, nearest the front, and the two fight as one Horde stack. A stack that has lost members is left alone,
        /// since Revive can bring them back. This is the summon's own rule, not Pack Hunters.
        /// </summary>
        bool JoinSummonedHorde(FightUnit s)
        {
            if (!s.Def.Horde || s.Partner != null || StackSizeFor(s) < 2) return false;
            var side = sides[s.Side];
            int from = side.Queue.IndexOf(s);
            if (from < 0) return false;
            var mate = side.Queue.FirstOrDefault(m => m != s && m.IsAlive && m.Partner == null && !m.WasStacked && side.Waiting != m && m.Owner == s.Owner
                && string.Equals(m.Def.Name, s.Def.Name, StringComparison.OrdinalIgnoreCase));
            if (mate == null) return false;
            side.Queue.RemoveAt(from);
            side.Queue[side.Queue.IndexOf(mate)] = s;
            s.Partner = mate;
            Emit(FightEventType.Paired, s, mate);
            return true;
        }

        /// <summary>A summon on the summoner's own turn (Kennel, Summons X): starts its cooldown.</summary>
        bool TurnSummon(FightUnit by, string unitName)
        {
            if (PlaceSummon(by, unitName) == null) return false;
            by.SummonsMade++;
            int cd = by.Def.SummonCooldown;
            var b = BonusOf(by);
            if (b != null && b.SkipFirstCooldownPerTier && cooldownSkipped[by.Side].Add(by.Def.Tier)) cd = 0;   // Conductor
            by.SummonCooldown = cd;
            return true;
        }

        /// <summary>Kennel: the side has fewer living summoned pets of this kind than its living kennel units allow.</summary>
        bool KennelShort(FightUnit m)
        {
            string pet = m.Def.KennelUnit, petAs = SummonedAs(m.Side, pet);   // Orcs 3: the graves' Skeleton Warriors count too
            var side = sides[m.Side];
            int cap = 0, have = 0;
            IEnumerable<FightUnit> all = side.Queue.SelectMany(q => q.Stack()).Concat(side.Deck);
            if (side.SetAsideShield != null) all = all.Concat(new[] { side.SetAsideShield });
            foreach (var x in all)
            {
                if (!x.IsAlive) continue;
                if (x.Def.KennelUnit != null && string.Equals(x.Def.KennelUnit, pet, StringComparison.OrdinalIgnoreCase)) cap += x.Def.KennelCount;
                if (x.Summoned && (string.Equals(x.Def.Name, pet, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Def.Name, petAs, StringComparison.OrdinalIgnoreCase))) have++;
            }
            return have < cap;
        }

        /// <summary>One unit's attacks for its turn, with Inferno's summons: a Kennel unit summons instead of attacking when its
        /// summon is ready and its pool is short; a Summons unit summons after a turn in which it attacked.</summary>
        void AttackTurn(FightUnit m)
        {
            if (!m.Def.Summons) { ResolveAttacks(m, m.Def.AttackCount, null); return; }
            bool summoned = false;
            if (m.Def.KennelUnit != null && m.IsAlive && m.SummonCooldown == 0 && KennelShort(m)) summoned = TurnSummon(m, m.Def.KennelUnit);
            if (!summoned || KennelAttacksToo)
            {
                int before = m.AttacksMade;
                ResolveAttacks(m, m.Def.AttackCount, null);
                if (!summoned && m.Def.SummonUnit != null && m.IsAlive && m.AttacksMade > before && m.SummonCooldown == 0
                    && (m.Def.SummonLimit == 0 || m.SummonsMade < m.Def.SummonLimit))
                    summoned = TurnSummon(m, m.Def.SummonUnit);
            }
            if (!summoned && m.SummonCooldown > 0) m.SummonCooldown--;
        }

        /// <summary>Gate: a death on this side opens the first unused Gate on its table (one Gate per death), once the hit is over.</summary>
        void OpenGates()
        {
            if (gatePending.Count == 0) return;
            var pending = gatePending.ToList();
            gatePending.Clear();
            foreach (int s in pending)
            {
                var lord = sides[s].Queue.SelectMany(q => q.Stack()).FirstOrDefault(x => x.IsAlive && x.Def.GateUnit != null && x.GateUsed < x.Def.GateUses);
                if (lord == null) continue;
                lord.GateUsed++;
                PlaceSummon(lord, lord.Def.GateUnit);
            }
        }

        /// <summary>Wildfire (hero): a burning enemy that dies gives Burn 1 to another random enemy on the table (user, 31 Dec:
        /// only 1, whatever its own Burn was; it used to pass all of it).</summary>
        void Wildfire(FightUnit dead, int burn)
        {
            if (burn <= 0 || !(Bonus(1 - dead.Side)?.Wildfire ?? false)) return;
            var others = sides[dead.Side].Queue.Where(x => x.IsAlive && x != dead).ToList();
            if (others.Count > 0) GiveDebuff(null, others[R(others.Count)], 2, 1, 1 - dead.Side);
        }
        readonly Dictionary<(UnitDef, int), FightUnit> machines = new Dictionary<(UnitDef, int), FightUnit>();
        /// <summary>A Workshop machine as a fight unit (not on the table) so its hits appear in the event log.</summary>
        FightUnit Machine(UnitDef def, int side)
        {
            if (!machines.TryGetValue((def, side), out var m)) machines[(def, side)] = m = new FightUnit(nextUid++, def, side, 0);
            return m;
        }

        /// <param name="armyA">Side A's units. Without an rng the list order is the deck order (index 0 played first).</param>
        /// <param name="armyB">Side B's units.</param>
        /// <param name="firstSide">0 if A activates first, 1 if B does.</param>
        /// <param name="rng">Shuffles both decks; null keeps the given order (useful for tests and replays).</param>
        /// <summary>Stack size per unit when played: 1 = alone, 2 = pair, 3 = triple (pairing and Horde).</summary>
        public Func<UnitDef, int> StackSize { get; }

        /// <summary>
        /// Before 20 Dec 2026 every Cleave chained (rule B9). Now plain Cleave carries into one unit and only Super Cleave
        /// chains (the user's Super Cleave for Smaug). Set true to restore the old rule.
        /// </summary>
        public static bool CleaveChains = false;

        /// <summary>Per-side bonuses (index = side); null entries mean none. A side's StackSize overrides <see cref="StackSize"/>.</summary>
        readonly FightBonus[] bonuses;
        FightBonus Bonus(int side) => bonuses != null && side < bonuses.Length ? bonuses[side] : null;
        /// <summary>Campaign, Inferno maps: each side's allies' bonuses (owner 1, 2, ...), and which owner each army card has.</summary>
        readonly FightBonus[][] allyBonuses;
        readonly IReadOnlyList<int>[] owners;
        /// <summary>The bonus of one owner on a side (owner 0: the side's own).</summary>
        FightBonus OwnerBonus(int side, int owner) =>
            owner <= 0 ? Bonus(side) : allyBonuses?[side] != null && owner <= allyBonuses[side].Length ? allyBonuses[side][owner - 1] : null;
        /// <summary>The bonus that counts for this unit: its owner's.</summary>
        FightBonus BonusOf(FightUnit u) => u == null ? null : OwnerBonus(u.Side, u.Owner);
        /// <summary>How many owners a side has (1 without allies).</summary>
        int OwnerCount(int side) => 1 + (allyBonuses?[side]?.Length ?? 0);
        int OwnerAt(int side, int index) => owners?[side] != null && index < owners[side].Count ? owners[side][index] : 0;

        public Fight(IReadOnlyList<UnitDef> armyA, IReadOnlyList<UnitDef> armyB, int firstSide, SeededRng rng = null,
            int activationCap = DefaultActivationCap, Func<UnitDef, int> stackSize = null, FightBonus[] bonuses = null, bool recordEvents = true,
            FightBonus[][] allies = null, IReadOnlyList<int>[] owners = null)
        {
            keepLog = recordEvents;
            StackSize = stackSize;
            this.bonuses = bonuses;
            allyBonuses = allies;
            this.owners = owners;
            statusRng = rng ?? new SeededRng(91);
            if (firstSide != 0 && firstSide != 1) throw new ArgumentOutOfRangeException(nameof(firstSide));
            ActiveSide = firstSide;
            ActivationCap = activationCap;
            unfading = (bonuses != null && bonuses.Any(b => b != null && b.Unfading));   // campaign (Mages 2)
            armies[0] = armyA ?? Array.Empty<UnitDef>();
            armies[1] = armyB ?? Array.Empty<UnitDef>();
            setupRng = rng;
            Setup(sides[0], armies[0], rng);
            Setup(sides[1], armies[1], rng);
            for (int s = 0; s < 2; s++)   // campaign (Dungeon 3): the maze splits an army into groups
            {
                int w = Bonus(s)?.Waves ?? 0;
                var deck = sides[s].Deck;
                if (w <= 1 || deck.Count < 2) continue;
                int size = (deck.Count + w - 1) / w;
                waveSize[s] = size;
                reserve[s] = deck.Skip(size).ToList();
                deck.RemoveRange(size, deck.Count - size);
            }
            StartOfFightCasts();
            PackUp();
            CheckForEnd();
        }

        public static string SideLabel(int side) => side == 0 ? "A" : "B";

        /// <summary>Each side's army as it started (Elves 3: an endless side is dealt it again).</summary>
        readonly IReadOnlyList<UnitDef>[] armies = new IReadOnlyList<UnitDef>[2];
        SeededRng setupRng;
        /// <summary>Waves dealt to an endless side (sim counter and a safety limit).</summary>
        int waves;
        /// <summary>Campaign (Dungeon 3): the groups still to come, per side, and how big each is.</summary>
        readonly List<FightUnit>[] reserve = new List<FightUnit>[2];
        readonly int[] waveSize = new int[2];
        /// <summary>Campaign (Mages 2): buffs and debuffs aren't used up.</summary>
        readonly bool unfading;
        /// <summary>Campaign (Undead 1): the side whose Vip died has lost the fight.</summary>
        readonly bool[] vipFallen = new bool[2];
        /// <summary>Campaign: this side's Vip died, which ended the fight (Elves 1: Smaug's Dragon comes back a level stronger).</summary>
        public bool VipFell(int side) => vipFallen[side];

        readonly bool[] hasGate = new bool[2];

        void Setup(FightSide side, IReadOnlyList<UnitDef> army, SeededRng rng)
        {
            if (army.Any(d => d.GateUnit != null)) hasGate[side.Index] = true;   // Inferno: Gate units
            var units = new List<FightUnit>();
            for (int i = 0; i < army.Count; i++)
            {
                var fu = new FightUnit(nextUid++, army[i], side.Index, i + 1) { Owner = OwnerAt(side.Index, i) };
                var sb = BonusOf(fu);
                int extra = sb?.ExtraHealth ?? 0;
                if (!(sb?.ExtraHealthHordeOnly ?? false) || army[i].Horde) fu.MaxHealth += extra;
                if (sb != null && army[i].Tier >= sb.TierHealthMin && army[i].Tier <= sb.TierHealthMax) fu.MaxHealth += sb.TierHealth;   // Drill
                if (sb?.FreshCounts != null && sb.FreshCounts.TryGetValue(army[i], out int fresh) && fresh > 0)   // Fresh Recruits
                { fu.MaxHealth += 1; sb.FreshCounts[army[i]] = fresh - 1; }
                if (sb != null)
                {
                    if (sb.OldForest && army[i].Ranged) fu.MaxHealth += 1;                                    // battlefield
                    if (sb.LowTierHealthUpTo > 0 && army[i].Tier <= sb.LowTierHealthUpTo) fu.MaxHealth += 1;   // Tree of Life
                    fu.MaxHealth += sb.PotionHealth;                                                         // Potion of Bigness
                }
                if (sb?.ScarCounts != null && sb.ScarCounts.TryGetValue(army[i].Name, out int scar) && scar > 0)   // Scar Pit (Fortress)
                { fu.MaxHealth += 1; sb.ScarCounts[army[i].Name] = scar - 1; }
                fu.Health = fu.MaxHealth;
                units.Add(fu);
            }

            // Shield: set aside the highest-tier Shield unit, but only if another card stays in the deck.
            if (units.Count >= 2)
            {
                FightUnit shield = null;
                foreach (var u in units)
                    if (u.Def.Shield && (shield == null || u.Def.TierRank > shield.Def.TierRank))
                        shield = u;
                if (shield != null)
                {
                    units.Remove(shield);
                    side.SetAsideShield = shield;
                    Emit(FightEventType.ShieldSetAside, shield);
                }
            }

            // Workshop Catapults (user, 30 Dec): a card each, shuffled in with the units (after the Shield is set aside, so a
            // Catapult never counts as the card that stays in the deck).
            int slot = army.Count;
            for (int o = 0; o < OwnerCount(side.Index); o++)   // each owner's own Catapults (Inferno maps: a Humans ally)
            {
                int catapults = OwnerBonus(side.Index, o)?.Catapults ?? 0;
                for (int i = 0; i < catapults; i++) units.Add(new FightUnit(nextUid++, CatapultDef, side.Index, ++slot) { Owner = o });
            }

            rng?.Shuffle(units);
            // Tunnels (Dungeon, 1 Jan; remade by the user the same day, once the Minotaurs got Shield): a Retreat unit, one at random,
            // starts on top of the deck, so a striker opens the fight (it was the unit with the most health)
            if ((Bonus(side.Index)?.Tunnels ?? 0) >= 1)
            {
                var striker = units.FirstOrDefault(u => !u.Def.OneUse && u.Def.Retreat);
                if (striker != null) { units.Remove(striker); units.Insert(0, striker); }
            }
            if (Bonus(side.Index)?.LastCard is string last)   // campaign (Undead 1): Dracula comes out last
            {
                var v = units.FirstOrDefault(u => u.Def.Name == last);
                if (v != null) { units.Remove(v); units.Add(v); }
            }
            side.Deck.AddRange(units);
            var first = side.Deck.FirstOrDefault(u => !u.Def.OneUse);   // the first unit this side plays (not a Catapult)
            // River Ford (battlefield): the first card this side plays gets +2 health.
            if ((Bonus(side.Index)?.RiverFord ?? false) && first != null)
            {
                first.MaxHealth += 2;
                first.Health += 2;
            }
            // Talisman of Resolve (item, user 27 Dec): the first card this side plays is Immune.
            if ((Bonus(side.Index)?.FirstCardImmune ?? false) && first != null) first.GrantedImmune = true;
            // Potion of Resistance (Orcs, user 30 Dec): the first n cards this side plays are Immune 1
            int ward = Bonus(side.Index)?.FirstCardsImmune ?? 0;
            if (ward > 0) foreach (var c in side.Deck.Where(u => !u.Def.OneUse).Take(ward)) c.GrantedImmune = true;
        }

        /// <summary>
        /// Pairing/Horde: copies of <paramref name="u"/> from the deck go on top of it, up to its stack size.
        /// The top takes hits first. Returns the new top unit (now at <paramref name="queueIndex"/>).
        /// </summary>
        FightUnit FormStack(FightSide p, FightUnit u, int queueIndex)
        {
            int size = StackSizeFor(u);
            for (int extra = 1; extra < size; extra++)
            {
                int k = p.Deck.FindIndex(d => d.Def == u.Def && d.Owner == u.Owner);
                if (k < 0) break;
                var top = p.Deck[k];
                p.Deck.RemoveAt(k);
                top.Partner = u;
                p.Queue[queueIndex] = top;
                Emit(FightEventType.Paired, top, u);
                u = top;
            }
            return u;
        }

        /// <summary>A side's stack size for a unit: 1 = alone, 2 = pair, 3 = triple.</summary>
        int StackSizeFor(int side, UnitDef d) => (Bonus(side)?.StackSize ?? StackSize)?.Invoke(d) ?? 1;
        /// <summary>A unit's stack size, by its owner's pairing buildings.</summary>
        int StackSizeFor(FightUnit u) => (BonusOf(u)?.StackSize ?? StackSize)?.Invoke(u.Def) ?? 1;

        // ---------- Pack Hunters (Wolf and Warg Riders, user 29 Dec) ----------

        /// <summary>Pack Hunters units whose pair partner just died: they regroup once the hit that killed it is over.</summary>
        readonly List<FightUnit> packPending = new List<FightUnit>();

        void PackUp()
        {
            OpenGates();
            if (packPending.Count == 0) return;
            var pending = packPending.ToList();
            packPending.Clear();
            foreach (var u in pending) TryJoinPack(u);
        }

        /// <summary>
        /// With pairing active for it, a single Pack Hunters unit on the table leaves its place and pairs up on top of another
        /// single Pack Hunters unit (the one nearest the front). Never a waiting unit, which still has attacks to make.
        /// </summary>
        bool TryJoinPack(FightUnit u)
        {
            if (u == null || !u.IsAlive || !u.Def.PackHunters || u.Partner != null || StackSizeFor(u) < 2) return false;
            var side = sides[u.Side];
            int from = side.Queue.IndexOf(u);
            if (from < 0 || side.Waiting == u) return false;   // not single on the table (it is under another unit), or waiting
            var mate = side.Queue.FirstOrDefault(m => m != u && m.IsAlive && m.Partner == null && m.Def.PackHunters && side.Waiting != m && m.Owner == u.Owner && StackSizeFor(m) >= 2);
            if (mate == null) return false;
            side.Queue.RemoveAt(from);
            side.Queue[side.Queue.IndexOf(mate)] = u;
            u.Partner = mate;
            u.Fallen.AddRange(mate.Fallen);   // the stack's dead (for Revive) stay with its top
            mate.Fallen.Clear();
            Emit(FightEventType.PackJoined, u, mate);
            return true;
        }

        public FightResult Run()
        {
            while (!IsOver) Step();
            return Result;
        }

        /// <summary>Performs one activation for the active side. Returns false once the fight is over.</summary>
        public bool Step()
        {
            if (IsOver) return false;
            var p = sides[ActiveSide];
            var o = sides[1 - ActiveSide];
            Activations++;

            // One Use cards (the Workshop's Catapults, user 30 Dec) at the top of the deck fire as they come up and leave the
            // fight. Fast: the side then goes straight on to its next card (or its back unit) in the same turn. With nothing on
            // the enemy table to hit, one goes to the bottom of the deck unused.
            bool turnUsed = false;
            for (int looked = 0; !turnUsed && p.Deck.Count > 0 && p.Deck[0].Def.OneUse && looked < p.Deck.Count; )
            {
                var c = p.Deck[0];
                p.Deck.RemoveAt(0);
                if (o.Queue.Count == 0) { p.Deck.Add(c); looked++; continue; }
                Emit(FightEventType.Played, c);
                FireOneUse(c, o.Queue[0]);
                Emit(FightEventType.Spent, c);
                if (p.Deck.Count == 0 && !p.LastCardDone)
                {
                    p.LastCardDone = true;
                    LastCardEffects(p);
                }
                PackUp();
                CheckForEnd();
                if (IsOver) return false;
                looked = 0;
                if (!c.Def.Fast) turnUsed = true;
            }

            int limit = Bonus(p.Index)?.TableLimit ?? 0;   // campaign (Dungeon 2): a full table plays its back card instead
            if (turnUsed) { }
            else if (p.Deck.Count > 0 && !p.Deck[0].Def.OneUse && !(limit > 0 && p.Queue.Count >= limit))
            {
                var u = p.Deck[0];
                p.Deck.RemoveAt(0);
                p.Queue.Insert(0, u);
                Emit(FightEventType.Played, u);
                u = FormStack(p, u, 0);
                OakOnPlay(p, u);
                bool alone = u.Partner == null;   // Pack Hunters: played alone, it joins another single one after attacking

                if (!p.HasPlayedFirstCard)
                {
                    p.HasPlayedFirstCard = true;
                    if (p.SetAsideShield != null)
                    {
                        var s = p.SetAsideShield;
                        p.SetAsideShield = null;
                        p.Queue.Add(s);
                        Emit(FightEventType.ShieldPlaced, s);
                        OakOnPlay(p, FormStack(p, s, p.Queue.Count - 1));   // the Shield unit stacks with its copies too
                    }
                }

                if (p.Deck.Count == 0 && !p.LastCardDone)
                {
                    p.LastCardDone = true;
                    LastCardEffects(p);
                }

                if (o.Waiting != null)
                {
                    // Simultaneous exchange: the waiting unit hits the new card first,
                    // then the new card makes its own activation even if that hit killed it.
                    // A pair or triple acts as a whole (user, 26 Dec: killing its top used to split it, so the units
                    // underneath never attacked).
                    var played = u.Stack();
                    var w = o.Waiting;
                    int n = o.WaitingAttacks;
                    o.Waiting = null;
                    o.WaitingAttacks = 0;
                    if (w.IsAlive)
                    {
                        Emit(FightEventType.WaitingStrikes, w, u);
                        var waitingStack = w.Stack();
                        int struckBefore = waitingStack.Sum(m => m.AttacksMade);
                        ResolveAttacks(w, n, u);
                        foreach (var member in waitingStack.Skip(1)) if (member.IsAlive) ResolveAttacks(member, member.Def.AttackCount, u);
                        // Its turn ends with this strike, so a Retreat unit retreats now, before the new card acts (user, 1 Jan: a
                        // striker played first, with the Shield Minotaur out, had no target, waited and was then killed in front)
                        if (waitingStack.Sum(m => m.AttacksMade) > struckBefore) TryRetreat(waitingStack);
                    }
                    Activate(u, allowDead: true, played);
                }
                else
                {
                    Activate(u, allowDead: false);
                }
                if (alone && u.Def.PackHunters) TryJoinPack(u);
            }
            else if (p.Queue.Count > 0)
            {
                var u = p.Queue[p.Queue.Count - 1];
                p.Queue.RemoveAt(p.Queue.Count - 1);
                p.Queue.Insert(0, u);
                Emit(FightEventType.Rotated, u);
                Activate(u, allowDead: false);
            }

            PackUp();
            CheckForEnd();
            ActiveSide = 1 - ActiveSide;
            if (!IsOver)
            {
                for (int s = 0; s < 2 && !IsOver; s++)   // campaign (Elves 3): dawn
                    if ((Bonus(s)?.DawnAt ?? 0) > 0 && Activations >= Bonus(s).DawnAt && !sides[s].IsOut)
                        End(s == 0 ? FightOutcome.AWins : FightOutcome.BWins, FightEndReason.Dawn);
            }
            if (!IsOver)
            {
                if (!seenStates.Add(StateKey()))
                    End(FightOutcome.Draw, FightEndReason.Stalemate);
                else if (Activations >= ActivationCap)
                    End(FightOutcome.Draw, FightEndReason.ActivationCap);
            }
            return !IsOver;
        }

        /// <summary>Heal, then attack (AttackCount times).</summary>
        /// <param name="played">The stack as it was played, for the simultaneous exchange with a waiting unit: all of its
        /// members act, even those the waiting unit just killed.</param>
        internal void Activate(FightUnit u, bool allowDead, List<FightUnit> played = null)
        {
            if (u.IsDead && !allowDead) return;
            if (u.Def.Runner && u.IsAlive && u.AttacksMade >= 1 && sides[u.Side].Queue.Contains(u))   // campaign (Orcs 2): it runs with its sack
            {
                sides[u.Side].Queue.Remove(u);
                Emit2(u, u, "Runs from the fight");
                return;
            }
            var stack = played ?? u.Stack();
            acting = stack;
            int attacksBefore = stack.Sum(m => m.AttacksMade);
            Purge(u);
            Support(u);
            if (u.Def.Heal > 0) Heal(u);
            if (u.Def.Revive > 0) ReviveHeal(u);
            if (u.Def.Regenerate > 0) Regenerate(u);
            AttackTurn(u);
            // A pair/triple: the units underneath act too. The stack waits as one (the top is the waiter).
            var side = sides[u.Side];
            foreach (var member in stack.Skip(1))
            {
                if (!member.IsAlive && played == null) continue;
                Purge(member);
                Support(member);
                if (member.Def.Heal > 0) Heal(member);
                if (member.Def.Revive > 0) ReviveHeal(member);
                if (member.Def.Regenerate > 0) Regenerate(member);
                var (waiting, waitingAttacks) = (side.Waiting, side.WaitingAttacks);
                AttackTurn(member);
                if (waiting != null && side.Waiting == member) { side.Waiting = waiting; side.WaitingAttacks = waitingAttacks; }
            }
            // Burn: damage after the unit's activation, ignoring armor.
            foreach (var m in stack)
            {
                int held = m.BurnHeld;   // Fire Shield's burn from this turn burns after its next turn (Inferno)
                m.BurnHeld = 0;
                if (m.IsAlive && m.Burn - held > 0)
                {
                    int b = m.Burn - held;
                    var foe = Bonus(1 - m.Side);
                    if (foe != null && foe.LongBurn && !m.BurnLingered) m.BurnLingered = true;   // Order of Fire: it burns once more
                    else { m.Burn = held; m.BurnLingered = false; }
                    if (foe != null && foe.HotBurn) b += 1;   // Order of Fire, variation: hotter instead of longer
                    DealDamage(Machine(BurnDef, 1 - m.Side), m, b, FightEventType.Machine);
                }
            }
            if (stack.Sum(m => m.AttacksMade) > attacksBefore) TryRetreat(stack);
            acting = null;
            PackUp();
        }

        /// <summary>
        /// Retreat (Dungeon, 1 Jan): after a turn in which it attacked, a Retreat unit goes to the bottom of its deck (the top with
        /// Tunnels II, for the side's first retreat each fight), if another unit of its side stays on the table. Once per fight. A pair
        /// or triple goes back whole (its living members; they pair up again when played). It drops Weak, Vulnerable, Blind and
        /// Slow, keeps Burn and its damage, and its First Strike is ready again. The side's Rearguard units get Toughen.
        /// </summary>
        void TryRetreat(List<FightUnit> stack)
        {
            var side = sides[stack[0].Side];
            var top = side.Queue.FirstOrDefault(q => stack.Contains(q));   // the stack's top on the table now (its first may have died)
            if (top == null || !top.IsAlive || !top.Def.Retreat || side.Waiting == top) return;
            if (top.Retreats >= ((BonusOf(top)?.Labyrinth ?? false) ? 2 : 1)) return;   // once a fight; twice with the Labyrinth
            if (RetreatUndamagedOnly && top.Stack().Any(m => m.IsAlive && m.IsDamaged)) return;
            if (!side.Queue.Any(q => q != top && q.IsAlive)) return;
            side.Queue.Remove(top);
            var members = top.Stack().Where(m => m.IsAlive).ToList();
            var b = BonusOf(top);
            bool toTop = b != null && b.Tunnels >= 2 && !firstRetreatDone[top.Side];
            firstRetreatDone[top.Side] = true;
            foreach (var m in members)
            {
                m.Partner = null;
                m.Fallen.Clear();
                if (!RetreatKeepsDebuffs) { m.Weak = 0; m.Vulnerable = 0; m.Blind = 0; m.Slow = 0; }
                m.Retreats++;
                m.FreshFromDeck = true;
                m.FreshAttacks = 0;
            }
            if (toTop) side.Deck.InsertRange(0, members); else side.Deck.AddRange(members);
            Emit(FightEventType.Retreated, top, amount: members.Count, healthAfter: toTop ? 1 : 0);
            System.Threading.Interlocked.Increment(ref RetreatCount);
            foreach (var g in side.Queue.SelectMany(q => q.Stack()))   // Rearguard X: Toughen X, renewed rather than stacked
                if (g.IsAlive && g.Def.Rearguard > 0 && g.Toughen < g.Def.Rearguard) { g.Toughen = g.Def.Rearguard; Emit2(g, g, "Toughen " + g.Def.Rearguard); }
        }

        /// <summary>Regenerate X (Fortress, 1 Jan): before attacking, 1 stack of every debuff comes off; a burning unit puts the Burn
        /// out instead of healing; otherwise it heals itself X, unless Wounded.</summary>
        void Regenerate(FightUnit u)
        {
            if (!u.IsAlive) return;
            bool cleansed = u.IsDebuffed;
            if (u.Weak > 0) u.Weak--;
            if (u.Vulnerable > 0) u.Vulnerable--;
            if (u.Blind > 0) u.Blind--;
            if (u.Slow > 0) u.Slow--;
            if (cleansed) Emit2(u, u, "Debuffs -1");
            if (PutOutBurn(u, u)) return;
            if (u.Wounded || u.Health >= u.MaxHealth) return;
            int add = Math.Min(u.Def.Regenerate, u.MaxHealth - u.Health);
            u.Health += add;
            Emit(FightEventType.Heal, u, u, add, u.Health);
        }

        static bool CanEnrage(FightUnit u, bool obelisk) => u.Enraged < Math.Min(StatusCap, EnrageCap) && (u.Def.Enrage || (obelisk && u.Enraged < 1));

        /// <summary>Enrage (Hydra, user 27 Dec; reworded 1 Jan so that Burn doesn't trigger it): +1 attack for the rest of the fight
        /// each time it takes damage and lives. Fortress: the Blood Obelisk (every unit, +1 at most for those without Enrage; Enrage
        /// units heal 1 on their first enrage) and Warlord Gorrak (the side's first enrage enrages its other Enrage units).</summary>
        void Enrage(FightUnit source, FightUnit target)
        {
            if (EnrageIgnoresBurn && source != null && source.Def == BurnDef) return;
            var b = BonusOf(target);
            bool obelisk = b != null && b.BloodObelisk;
            if (!CanEnrage(target, obelisk)) return;
            target.Enraged++;
            Emit2(target, target, "Enrage +1");
            if (obelisk && target.Def.Enrage && !target.ObeliskHealed)
            {
                target.ObeliskHealed = true;
                if (!target.Wounded && !PutOutBurn(target, target) && target.Health < target.MaxHealth)
                {
                    target.Health += 1;
                    Emit(FightEventType.Heal, target, target, 1, target.Health);
                }
            }
            if (b != null && b.BloodFrenzy && !frenzyDone[target.Side])
            {
                frenzyDone[target.Side] = true;
                foreach (var m in sides[target.Side].Queue.SelectMany(q => q.Stack()).ToList())
                    if (m != target && m.IsAlive && (m.Def.Enrage || obelisk) && CanEnrage(m, obelisk)) { m.Enraged++; Emit2(m, m, "Enrage +1"); }
            }
        }

        // ---------- Mages statuses (24 Dec) ----------

        int Amp(int side) => Bonus(side)?.Amplify ?? 0;
        int BuffAmp(int side) => Amp(side) + (Bonus(side)?.BuffBonus ?? 0);
        int Amp(FightUnit u) => BonusOf(u)?.Amplify ?? 0;
        int BuffAmp(FightUnit u) => Amp(u) + (BonusOf(u)?.BuffBonus ?? 0);
        static readonly string[] BuffNames = { "Strengthen", "Toughen", "Haste", "Sunder" };
        /// <summary>How many kinds a random buff (Random Buff, Buff Ally, the Mages Guild) picks from: Strengthen, Toughen, Haste (which
        /// carries Sweep), Sunder (user, 31 Dec: Sweep moved from Strengthen to Haste; Sunder new).</summary>
        const int RandomBuffKinds = 4;
        static readonly string[] DebuffNames = { "Weak", "Vulnerable", "Burn", "Blind", "Slow" };

        /// <summary>
        /// Statuses stack up to 9. Without a cap, Vulnerable could grow for ever between two units that only ever deal 0
        /// damage to each other (it is used up by damage), so the fight would never repeat a state and end as a stalemate.
        /// </summary>
        public const int StatusCap = 9;
        static int Cap(int n) => Math.Min(StatusCap, n);

        /// <summary>Buff kinds: 0 Strengthen X (+X attack next turn), 1 Toughen X, 2 Haste X (mounted and Sweep for X turns),
        /// 3 Sunder X (Cleave and Heavy 1 for X turns; user, 31 Dec).</summary>
        void GiveBuff(FightUnit giver, FightUnit to, int kind, int amount)
        {
            if (to == null || to.IsDead) return;
            switch (kind)
            {
                case 0: to.Strengthen = Cap(to.Strengthen + amount); break;
                case 1: to.Toughen = Cap(to.Toughen + amount); break;
                case 2: to.Haste = Cap(to.Haste + amount); break;
                default: to.Sunder = Cap(to.Sunder + amount); break;
            }
            Emit2(giver, to, BuffNames[kind] + " " + amount);
        }

        /// <summary>Debuff kinds: 0 Weak X, 1 Vulnerable X, 2 Burn X, 3 Blind X, 4 Slow X (X turns).</summary>
        /// <param name="fromSide">The side giving it when no unit does (the Vents, Wildfire): for the Order of Fire.</param>
        void GiveDebuff(FightUnit giver, FightUnit to, int kind, int amount, int fromSide = -1)
        {
            if (to == null || to.IsDead) return;
            // Immune N (user, 28 Dec): a debuff is N smaller (Vulnerable 2 on Immune 1 is Vulnerable 1). Blind and Slow too,
            // now that they have a number (30 Dec; Blind 1 and Slow 1 are still blocked by Immune 1)
            if (to.Immune > 0)
            {
                // Order of Fire (user, 31 Dec): Immune can't drop your Burn below 1 (your units', the Brimstone Vents' and Wildfire's)
                var gb = giver != null ? BonusOf(giver) : fromSide >= 0 ? Bonus(fromSide) : null;
                bool fireOrder = kind == 2 && amount > 0 && gb != null && (gb.LongBurn || gb.HotBurn);
                if (amount <= to.Immune && !fireOrder) { Emit2(giver, to, "Immune"); return; }
                amount = fireOrder ? System.Math.Max(1, amount - to.Immune) : amount - to.Immune;
            }
            switch (kind)
            {
                case 0: to.Weak = Cap(to.Weak + amount); break;
                case 1: to.Vulnerable = Cap(to.Vulnerable + amount); break;
                case 2: to.Burn = Cap(to.Burn + amount); break;
                case 3: to.Blind = Cap(to.Blind + amount); break;
                default: to.Slow = Cap(to.Slow + amount); break;
            }
            Emit2(giver, to, DebuffNames[kind] + " " + amount);
        }

        void Emit2(FightUnit actor, FightUnit target, string note)
        {
            if (keepLog) events.Add(new FightEvent(FightEventType.Status, Activations, actor, target, note: note));
        }

        /// <summary>
        /// Purge N (Inferno, user 30 Dec evening): when it activates, before attacking, the enemy on the table with the most
        /// different buffs (Strengthen, Toughen, Haste, Sunder; ties broken at random) loses N stacks of each of them. No buffed enemy, nothing
        /// happens (and no random draw, so fights without a buffed enemy play out as before).
        /// </summary>
        void Purge(FightUnit u)
        {
            int n = u.Def.Purge + u.Def.Steal;   // Steal N (Dungeon, 1 Jan): as Purge N, and the thief gains what it removes
            if (n <= 0) return;
            int Kinds(FightUnit t) => (t.Strengthen > 0 ? 1 : 0) + (t.Toughen > 0 ? 1 : 0) + (t.Haste > 0 ? 1 : 0) + (t.Sunder > 0 ? 1 : 0);
            var foes = sides[1 - u.Side].Queue.SelectMany(s => s.Stack()).Distinct().Where(t => t.IsAlive && Kinds(t) > 0).ToList();
            if (foes.Count == 0) return;
            int most = foes.Max(Kinds);
            var top = foes.Where(t => Kinds(t) == most).ToList();
            var target = top.Count == 1 ? top[0] : top[R(top.Count)];
            int removed = Math.Min(n, target.Strengthen) + Math.Min(n, target.Toughen) + Math.Min(n, target.Haste) + Math.Min(n, target.Sunder);
            if (u.Def.Steal > 0)
            {
                u.Strengthen = Cap(u.Strengthen + Math.Min(n, target.Strengthen));
                u.Toughen = Cap(u.Toughen + Math.Min(n, target.Toughen));
                u.Haste = Cap(u.Haste + Math.Min(n, target.Haste));
                u.Sunder = Cap(u.Sunder + Math.Min(n, target.Sunder));
            }
            target.Strengthen = Math.Max(0, target.Strengthen - n);
            target.Toughen = Math.Max(0, target.Toughen - n);
            target.Haste = Math.Max(0, target.Haste - n);
            target.Sunder = Math.Max(0, target.Sunder - n);
            System.Threading.Interlocked.Increment(ref PurgeCount);
            System.Threading.Interlocked.Add(ref PurgeStacks, removed);
            Emit2(u, target, (u.Def.Steal > 0 ? "Steal " : "Purge ") + n);
        }

        /// <summary>Strengthen Ally, Toughen Ally, Buff Ally, Random Buff: when the unit activates, before attacking (like Heal).</summary>
        void Support(FightUnit u)
        {
            var d = u.Def;
            if (d.StrengthenAlly + d.ToughenAlly + d.BuffAlly + d.RandomBuffs == 0) return;
            var allies = sides[u.Side].Queue.Where(t => t.IsAlive && !t.Stack().Contains(u)).ToList();
            if (allies.Count == 0) return;
            int amp = BuffAmp(u);
            if (d.StrengthenAlly > 0) GiveBuff(u, allies[R(allies.Count)], 0, d.StrengthenAlly + amp);
            if (d.ToughenAlly > 0) GiveBuff(u, allies[R(allies.Count)], 1, d.ToughenAlly + amp);
            // Buff Ally X (user, 31 Dec: Alchemist 1, Potion Master 2): one random buff at X on a random other ally
            if (d.BuffAlly > 0) { var to = allies[R(allies.Count)]; GiveBuff(u, to, R(RandomBuffKinds), d.BuffAlly + amp); }
            var pool = allies.ToList();
            for (int i = 0; i < d.RandomBuffs && pool.Count > 0; i++)
            {
                int k = R(pool.Count);
                GiveBuff(u, pool[k], R(RandomBuffKinds), 1 + amp);
                pool.RemoveAt(k);
            }
        }

        /// <summary>Applies Weak / Vulnerable / Burn and the Magical Attacks: statuses a hit gives the target.</summary>
        void ApplyOnHit(FightUnit u, FightUnit target)
        {
            var d = u.Def;
            int amp = Amp(u);
            if (d.AppliesWeak > 0) GiveDebuff(u, target, 0, d.AppliesWeak + amp);
            if (d.AppliesWeak > 0 && d.Flying && d.Faction == "Fortress" && (BonusOf(u)?.FlyCloud ?? false))   // Flykeeper Ossa: a cloud of flies
            {
                var others = sides[1 - u.Side].Queue.Where(e => e.IsAlive && e != target).ToList();
                if (others.Count > 0) GiveDebuff(u, others[R(others.Count)], 0, 1);
            }
            if (d.AppliesVulnerable > 0) GiveDebuff(u, target, 1, d.AppliesVulnerable + amp);
            if (d.AppliesBurn > 0) GiveDebuff(u, target, 2, d.AppliesBurn + amp);
            if (d.AppliesBlind > 0) GiveDebuff(u, target, 3, d.AppliesBlind + amp);   // 30 Dec: the University adds to Blind and Slow too
            if (d.AppliesSlow > 0) GiveDebuff(u, target, 4, d.AppliesSlow + amp);
            if (d.MagicalAttack || d.AdvancedMagicalAttack)
            {
                int kind = MagicChoice(target);
                // Advanced: 2 instead of 1 (30 Dec: Blind 2 and Slow 2 too)
                GiveDebuff(u, target, kind, (d.AdvancedMagicalAttack ? 2 : 1) + amp);
            }
        }

        /// <summary>
        /// Magical Attack (user, 25 Dec) and the Mages Guild (26 Dec): a random debuff among those that suit the target: Blind if ranged or half-ranged,
        /// Slow if flying or mounted, Burn if armoured, Weak if attack 3+, Vulnerable if health 3+. A target with none of
        /// those gets Weak, Vulnerable or Burn at random. (Kinds: 0 Weak, 1 Vulnerable, 2 Burn, 3 Blind, 4 Slow.)
        /// </summary>
        int MagicChoice(FightUnit t)
        {
            var d = t.Def;
            var suits = new List<int>(5);
            if (d.Ranged || d.HalfRanged) suits.Add(3);
            if (d.Flying || d.Mounted) suits.Add(4);
            if (d.Armor + d.HeavyArmor > 0) suits.Add(2);
            if (d.Attack >= 3) suits.Add(0);
            if (t.MaxHealth >= 3) suits.Add(1);
            return suits.Count > 0 ? suits[R(suits.Count)] : R(3);
        }

        /// <summary>Simulator test switch (--guild-old-debuffs): the Guild's debuff choice from before 26 Dec.</summary>
        public static bool GuildOldDebuffs;

        /// <summary>Before 26 Dec: Weak, Vulnerable or Burn at random; Blind only to ranged, Slow only to flying or mounted.</summary>
        int OldGuildChoice(FightUnit t)
        {
            var d = t.Def;
            var kinds = new List<int>(5) { 0, 1, 2 };
            if (d.Ranged || d.HalfRanged) kinds.Add(3);
            if (d.Flying || d.Mounted) kinds.Add(4);
            return kinds[R(kinds.Count)];
        }

        /// <summary>Mages Guild (random buffs on allies, debuffs on enemies, one each per level) and the Hexblade's hex, before the first card.</summary>
        void StartOfFightCasts()
        {
            for (int s = 0; s < 2; s++)
            for (int o = 0; o < OwnerCount(s); o++)   // campaign, Inferno maps: each ally casts for its own units
            {
                var b = OwnerBonus(s, o);
                if (b == null) continue;
                List<FightUnit> Units(int side)
                {
                    var list = sides[side].Deck.ToList();
                    if (sides[side].SetAsideShield != null) list.Add(sides[side].SetAsideShield);
                    return list;
                }
                int owner = o;
                var mine = Units(s).Where(u => u.Owner == owner).ToList();
                var theirs = Units(1 - s);
                if (b.WildMagic)   // campaign (Elves 2): every unit starts the fight with a random buff and a random debuff
                    foreach (var u in mine)
                    {
                        GiveBuff(null, u, R(RandomBuffKinds), 1);
                        if (!u.IsImmune) GiveDebuff(null, u, R(DebuffNames.Length), 1);
                    }
                for (int i = 0; i < b.GuildLevel; i++)
                {
                    if (mine.Count > 0) GiveBuff(null, mine[R(mine.Count)], R(RandomBuffKinds), 1);
                    var open = theirs.Where(t => !t.IsImmune).ToList();   // the Guild's debuffs go to enemies they can affect
                    if (open.Count > 0) { var t = open[R(open.Count)]; GiveDebuff(null, t, GuildOldDebuffs ? OldGuildChoice(t) : MagicChoice(t), 1); }   // user, 26 Dec: as Magical Attack
                }
                if (b.VentLevel > 0)   // Brimstone Vents (Inferno, 30 Dec): Burn 1 on a different enemy per level
                {
                    bool fireOrder = b.LongBurn || b.HotBurn;   // 31 Dec: with the Order of Fire their Burn gets through Immune, so Immune enemies count
                    var open = theirs.Where(t => fireOrder || !t.IsImmune).ToList();
                    for (int i = 0; i < b.VentLevel && open.Count > 0; i++)
                    {
                        int k = VentsHighestAttack ? open.IndexOf(open.OrderByDescending(t => t.Def.Attack).First()) : R(open.Count);
                        GiveDebuff(null, open[k], 2, 1, s);
                        open.RemoveAt(k);
                    }
                }
                for (int i = 0; i < b.HexStart && i < sides[1 - s].Deck.Count; i++)
                {
                    var e = sides[1 - s].Deck[i];
                    GiveDebuff(null, e, 0, 1);
                    GiveDebuff(null, e, 1, 1);
                }
                if (b.Casts != null)
                    foreach (var c in b.Casts)
                    {
                        // items and battlefields (27 Dec): the first Count enemy cards that pass the filter, or Count random ones; Immune ones resist
                        var pick = theirs.Where(t => c.Filter == null || c.Filter(t.Def)).ToList();
                        if (c.Random) for (int i = pick.Count - 1; i > 0; i--) { int j = R(i + 1); (pick[i], pick[j]) = (pick[j], pick[i]); }
                        foreach (var t in pick.Take(c.Count)) GiveDebuff(null, t, c.Kind, c.Amount);
                    }
                if (b.StartBuffs != null)   // Golden Fleece (27 Dec): own cards that pass the filter start the fight with a buff
                    foreach (var c in b.StartBuffs)
                        foreach (var t in mine.Where(t => c.Filter == null || c.Filter(t.Def)).Take(c.Count)) GiveBuff(null, t, c.Kind, c.Amount);
            }
        }

        /// <summary>
        /// Heal x: the ally nearest the front that is damaged, burning or debuffed. A burning one has the fire put out instead
        /// (user, 24 Dec); otherwise it is healed x and loses 1 stack of a debuff (user, 27 Dec): Weak, else Vulnerable, Blind, Slow.
        /// </summary>
        void Heal(FightUnit healer)
        {
            foreach (var ally in sides[healer.Side].Queue)
            {
                if (ally.Wounded || (!ally.IsDamaged && ally.Burn == 0 && !ally.IsDebuffed)) continue;
                if (PutOutBurn(healer, ally)) return;   // a heal on a burning unit puts the fire out instead
                int amount = Math.Min(healer.Def.Heal, ally.MaxHealth - ally.Health);
                if (amount > 0)
                {
                    ally.Health += amount;
                    Emit(FightEventType.Heal, healer, ally, amount, ally.Health);
                }
                Cleanse(healer, ally);
                return;
            }
        }

        /// <summary>Removes 1 stack of one debuff (Heal, user 27 Dec): Weak, else Vulnerable, else Blind, else Slow.</summary>
        void Cleanse(FightUnit by, FightUnit unit)
        {
            string what = unit.Weak > 0 ? "Weak" : unit.Vulnerable > 0 ? "Vulnerable" : unit.Blind > 0 ? "Blind" : unit.Slow > 0 ? "Slow" : null;
            if (what == null) return;
            if (unit.Weak > 0) unit.Weak--;
            else if (unit.Vulnerable > 0) unit.Vulnerable--;
            else if (unit.Blind > 0) unit.Blind--;
            else unit.Slow--;
            Emit2(by, unit, what + " -1");
        }

        /// <summary>
        /// A heal or revive that reaches a burning unit puts the burn out instead of healing (user, 24 Dec). True if it did,
        /// in which case that heal is used up.
        /// </summary>
        bool PutOutBurn(FightUnit by, FightUnit unit)
        {
            if (unit.Burn <= 0) return false;
            unit.Burn = 0;
            unit.BurnLingered = false;
            Emit2(by, unit, "Burn put out");
            return true;
        }

        /// <summary>
        /// Revive x (user rules, 19-20 Dec): heal the first allied stack (front first) that is damaged or has dead members.
        /// Living members are healed top first up to full; healing left over brings dead members back with that much health.
        /// Revive never affects the caster itself.
        /// </summary>
        void ReviveHeal(FightUnit healer)
        {
            int amount = healer.Def.Revive + (BonusOf(healer)?.ReviveBonus ?? 0);
            var queue = sides[healer.Side].Queue;
            var target = queue.FirstOrDefault(t => t.Fallen.Any(d => !d.Wounded) || t.Stack().Any(m => m != healer && m.IsAlive && (m.IsDamaged || m.Burn > 0) && !m.Wounded));
            if (target == null) return;
            ReviveStack(target, amount, healer);
        }

        /// <summary>Revive rules on one stack: heal living members top first (never <paramref name="healer"/>), leftover raises its dead.</summary>
        void ReviveStack(FightUnit target, int amount, FightUnit healer)
        {
            foreach (var m in target.Stack())
            {
                if (amount <= 0) break;
                if (m == healer || m.Wounded) continue;
                if (PutOutBurn(healer ?? m, m)) { amount = 0; break; }   // the revive puts the fire out instead of healing
                int add = Math.Min(amount, m.MaxHealth - m.Health);
                if (add <= 0) continue;
                m.Health += add;
                amount -= add;
                Emit(FightEventType.Heal, healer ?? m, m, add, m.Health);
            }
            while (amount > 0 && target.Fallen.Count > 0)
            {
                var back = target.Fallen.LastOrDefault(d => !d.Wounded);
                if (back == null) break;
                target.Fallen.Remove(back);
                back.IsDead = false;
                back.Health = Math.Min(amount, back.MaxHealth);
                back.Partner = null;
                amount -= back.Health;
                target.Stack().Last().Partner = back;   // rejoins at the bottom of the stack
                Emit(FightEventType.Revived, healer ?? target, back, back.Health, back.Health);
            }
        }

        /// <summary>Items that trigger when a side plays the last card of its deck.</summary>
        void LastCardEffects(FightSide p)
        {
            var stacks = p.Queue.ToList();
            foreach (var m in stacks.SelectMany(s => s.Stack()))
                if (m.IsAlive && m.Def.Rally > 0) m.NextAttackBonus += m.Def.Rally;
            var b = Bonus(p.Index);
            if (b == null) return;
            if (b.ScrollOfAttack)   // user, 27 Dec: only your first 3 units (was all)
                foreach (var m in stacks.SelectMany(s => s.Stack()).Where(m => m.IsAlive).Take(3)) m.NextAttackBonus += 1;
            if (b.HolyWater)
                foreach (var m in stacks.SelectMany(s => s.Stack()))
                {
                    if (!m.IsAlive || m.Wounded) continue;
                    if (PutOutBurn(m, m) || m.Health >= m.MaxHealth) continue;
                    m.Health += 1;
                    Emit(FightEventType.Heal, m, m, 1, m.Health);
                }
            if (b.ShroudRevive > 0)
                foreach (var s in stacks) if (s.IsAlive) ReviveStack(s, b.ShroudRevive, null);
        }

        /// <summary>A One Use card fires (the Catapult): its attack on the enemy front unit, with Sweep against a pair or triple;
        /// armor counts. A machine's hit: no unit bonuses, and nothing strikes back.</summary>
        void FireOneUse(FightUnit c, FightUnit target)
        {
            int raw = c.Def.Attack;
            if (c.Def.Sweep) raw += Math.Min(2, Math.Max(0, target.Stack().Count(m => m.IsAlive) - 1));
            DealDamage(c, target, CombatMath.Damage(c.Def, target.Def, raw + TakeVulnerable(target), target.ArmorLoss - FellowArmor(target)), FightEventType.Machine);
        }

        /// <summary>Workshop machines that react to a normal attack: the attacker's Ballista and the target's First Aid Tent.</summary>
        void AfterAttack(FightUnit attacker, FightUnit target, int dmg)
        {
            var mine = BonusOf(attacker);
            if (mine != null && MachineUsed(ballistaUsed, attacker) < mine.Ballistas && target.IsAlive && target.Health == 1)
            {
                ballistaUsed[MachineSlot(attacker)]++;
                DealDamage(Machine(BallistaDef, attacker.Side), target, target.Health, FightEventType.Machine);
                return;
            }
            var theirs = BonusOf(target);
            if (theirs != null && MachineUsed(tentUsed, target) < theirs.Tents && dmg > 0 && target.IsAlive && (target.IsDamaged || target.Burn > 0) && !target.Wounded)
            {
                tentUsed[MachineSlot(target)]++;
                var tent = Machine(TentDef, target.Side);
                if (!PutOutBurn(tent, target))   // the tent puts a burn out instead of healing
                {
                    target.Health += 1;
                    Emit(FightEventType.Heal, tent, target, 1, target.Health);
                }
            }
        }

        /// <summary>A unit's attacks for one turn. Blind, Slow and Haste N last its next N turns (user, 30 Dec): each turn takes 1
        /// off at its end. A turn that ends waiting for a target ends when the waiting unit strikes.</summary>
        void ResolveAttacks(FightUnit u, int count, FightUnit forcedFirstTarget)
        {
            Attacks(u, count, forcedFirstTarget);
            if (sides[u.Side].Waiting == u || unfading) return;
            if (u.Blind > 0) u.Blind--;
            if (u.Slow > 0) u.Slow--;
            if (u.Haste > 0) u.Haste--;
            if (u.Sunder > 0) u.Sunder--;
        }

        void Attacks(FightUnit u, int count, FightUnit forcedFirstTarget)
        {
            bool deadAtStart = u.IsDead;
            int reapAttack = -1;   // index of the extra Reap attack, which hits with 1 less attack
            FightUnit lastHit = null;   // Harass: later attacks avoid the unit just hit
            for (int i = 0; i < count; i++)
            {
                if (!deadAtStart && u.IsDead) return; // e.g. killed by a Spear strike between attacks

                FightUnit target = i == 0 && forcedFirstTarget != null && forcedFirstTarget.IsAlive
                    ? forcedFirstTarget
                    : ChooseTarget(u, u.Def.Harass ? lastHit : null);

                if (target == null && i == reapAttack) return;   // the Reap attack never waits for a new target
                if (target == null)
                {
                    if (u.IsAlive)
                    {
                        var side = sides[u.Side];
                        side.Waiting = u;
                        side.WaitingAttacks = count - i;
                        Emit(FightEventType.Waiting, u, amount: count - i);
                    }
                    return;
                }

                int attack = (i == reapAttack ? u.Def.Attack - 1 : u.Def.Attack) + u.Enraged;   // Enrage: +1 per time it was damaged
                if (attack <= 0) return;
                bool firstStrike = u.FreshFromDeck && u.Def.FirstStrike > 0;   // 1 Jan: its first attack after it comes up from the deck
                if (u.FreshFromDeck) attack += u.Def.FirstStrike;
                attack += u.NextAttackBonus + u.OakAttack;   // Council Oak (Elves)
                u.NextAttackBonus = 0;
                if (u.Def.FellowshipAttack > 0 && FellowshipOn(u.Side)) attack += u.Def.FellowshipAttack;   // Fellowship (Elves)
                attack = Math.Max(0, attack + u.Strengthen - u.Weak);   // Mages statuses
                if (!unfading) u.Weak = 0;   // Weak lasts one attack (user, 27 Dec; before: the whole turn)
                var bonus = BonusOf(u);
                if (bonus != null)
                {
                    if (u.AttacksMade == 0) attack += bonus.FirstAttackBonus;
                    if (u.IsDamaged) attack += bonus.InjuredAttackBonus;
                    if (u.Def.Ranged || u.Def.HalfRanged) attack += bonus.RangedAttackBonus;
                    attack += Math.Min(u.Kills, bonus.KillAttackBonusCap);
                    if (target.IsDamaged) attack += bonus.InjuredTargetBonus;   // Oluk
                    if (bonus.WarDrums && sides[u.Side].Queue.SelectMany(s => s.Stack()).Any(m => m != u && m.IsAlive && m.Def.Original == u.Def.Original)) attack += 1;
                    if (bonus.OpenPlains && u.AttacksMade == 0 && (u.Def.Mounted || u.Def.Flying)) attack += 1;
                    if (bonus.Marsh && u.Def.Mounted) attack = Math.Max(0, attack - 1);
                    if (bonus.MazeMinotaurs && (u.Def.Original.Name.StartsWith("Minotaur") || u.Def.Original.Name == "Evil Eye" || u.Def.Original.Name == "Dread Eye")
                        && sides[u.Side].Deck.Any(d => d.Retreated)) attack += 1;   // Mazewarden Torvak (1 Jan, user: the T3 line too)
                }
                if (target.Def.Tier == 5) attack += Math.Max(u.Def.GiantSlayer, bonus?.MinGiantSlayer ?? 0);
                if (target.Def.Flying) attack += u.Def.Skyhunter;
                if (u.Def.Scorch > 0)   // Scorch X (Inferno): +X against a burning enemy
                {
                    System.Threading.Interlocked.Increment(ref ScorchAttacks);
                    if (target.Burn > 0) { attack += u.Def.Scorch; System.Threading.Interlocked.Increment(ref ScorchOnBurning); }
                }
                int sweep = u.Def.Sweep || u.Haste > 0 ? 1 : 0;   // Sweep: +1 for each other living member of the target's stack (31 Dec: Haste brings Sweep; Strengthen no longer does)
                if (sweep > 0)
                {
                    int members = target.Stack().Count(m => m.IsAlive);
                    attack += sweep * Math.Min(2, Math.Max(0, members - 1));
                }
                u.AttacksMade++;
                if (u.FreshFromDeck && ++u.FreshAttacks >= (bonus != null && bonus.Labyrinth ? 2 : 1)) { u.FreshFromDeck = false; u.FreshAttacks = 0; }   // Labyrinth: First Strike for 2 attacks
                int raw = attack + TakeVulnerable(target);
                int dmg = CombatMath.Damage(u.Def, target.Def, raw, target.ArmorLoss - target.Toughen - FellowArmor(target), u.Sunder > 0 ? 1 : 0);   // Sunder: Heavy 1
                if (!unfading) target.Toughen = 0;
                // Tower Shield: the target side's T1-T4 units take 1 less from T5 attackers.
                var guard = BonusOf(target);
                if (guard != null && guard.T5DamageReduction > 0 && u.Def.Tier == 5 && target.Def.Tier <= 4) dmg = Math.Max(0, dmg - guard.T5DamageReduction);
                // Headshot (user, 27 Dec): +1 damage that ignores armor, when that kills.
                headshot = CombatMath.IsHeadshot(u.Def, raw, dmg, target.Health);
                if (headshot) dmg = raw + 1;
                DealDamage(u, target, dmg, FightEventType.Attack);
                headshot = false;
                if (firstStrike && target.IsAlive && (bonus?.FirstBlood ?? false)) GiveDebuff(u, target, 1, 1);   // Nightblade Ysra
                if (target.Def.Taunt && u.IsAlive && (BonusOf(target)?.SuckingMud ?? false)) GiveDebuff(target, u, 0, 1);   // Bogwitch Tazma
                if (u.Def.Breaker && target.ArmorLoss < target.Def.Armor + target.Def.HeavyArmor) target.ArmorLoss++;   // 29 Dec: Heavy Armor too, once the Armor is gone
                if (target.IsAlive) ApplyOnHit(u, target);
                if (u.Def.Fireball > 0)   // Fireball X (Inferno): Burn X on one other random enemy
                {
                    var others = sides[1 - u.Side].Queue.Where(e => e.IsAlive && e != target).ToList();
                    if (others.Count > 0) GiveDebuff(u, others[R(others.Count)], 2, u.Def.Fireball + Amp(u));
                }
                if (target.IsDead)
                {
                    u.Kills++;
                    // Trophy Hall (Bloodthirst): the kill's +1 attack, shown on the card (user, 28 Dec: it was invisible)
                    if (bonus != null && u.Bloodthirst < bonus.KillAttackBonusCap) { u.Bloodthirst++; Emit2(u, u, "Bloodthirst +1"); }
                }
                lastHit = target;
                // Leech: heals itself after each attack.
                if (u.Def.Leech > 0 && !target.Def.Stakes && u.IsAlive && !u.Wounded && PutOutBurn(u, u)) { }   // the leech puts its own burn out instead of healing
                else if (u.Def.Leech > 0 && !target.Def.Stakes && u.IsAlive && !u.Wounded && u.Health < u.MaxHealth)
                {
                    int heal = Math.Min(u.Def.Leech, u.MaxHealth - u.Health);
                    u.Health += heal;
                    Emit(FightEventType.Heal, u, u, heal, u.Health);
                }
                // Reap: once per activation, a kill earns one more attack, at 1 less attack.
                if (u.Def.Reap && reapAttack < 0 && target.IsDead) { reapAttack = count; count++; }
                AfterAttack(u, target, dmg);
                PackUp();   // a Pack Hunters unit whose partner this attack killed regroups now
                // Weak lasts one attack; Strengthen the whole turn (both of the Djinn's attacks; user, 25 Dec); Blind, Slow, Haste and Sunder
                // N turns (ResolveAttacks)
                if (i == count - 1 && !unfading) u.Strengthen = 0;
            }
        }

        /// <summary>Picks the target for one attack by <paramref name="attacker"/>, or null if the enemy queue is empty.</summary>
        internal FightUnit ChooseTarget(FightUnit attacker, FightUnit avoid = null)
        {
            IList<FightUnit> enemies = sides[1 - attacker.Side].Queue;
            if (enemies.Count == 0) return null;
            var wall = enemies.FirstOrDefault(e => e.Def.Wall && e.IsAlive);   // campaign (Humans 3): every attack goes to the Wall
            if (wall != null) return wall;
            // Harass: skip the unit just hit when there is another enemy.
            if (avoid != null && enemies.Count > 1 && enemies.Contains(avoid)) enemies = enemies.Where(e => e != avoid).ToList();
            var a = attacker.Def;
            // Mages statuses for this attack: Blind loses ranged, Slow loses flying and mounted, Haste gains mounted.
            bool blind = attacker.Blind > 0, slow = attacker.Slow > 0;
            bool ranged = a.Ranged && !blind, half = a.HalfRanged && !blind;
            bool flying = a.Flying && !slow, mounted = (a.Mounted && !slow) || attacker.Haste > 0;
            // Flying (user, 31 Dec): only among the front 3 enemies on the table, as Ranged on the Narrow Pass (a unit that is also
            // Ranged keeps its full reach). Narrow Pass (modifier): Ranged units too.
            bool front3 = (flying && !ranged) || (ranged && (Bonus(attacker.Side)?.NarrowPass ?? false));
            var reach = front3 && enemies.Count > 3 ? enemies.Take(3).ToList() : enemies;

            // Taunt: enemy Ranged and Flying units must target a Taunt unit on the table (the nearest one they can reach).
            if (ranged || flying)
            {
                var taunt = reach.FirstOrDefault(e => e.Def.Taunt);
                if (taunt != null) return taunt;
            }
            if (a.EggThief)   // campaign (Fortress 2): the Harpies go for an egg first
            {
                var egg = enemies.FirstOrDefault(e => e.Def.Egg && e.IsAlive);
                if (egg != null) return egg;
            }

            // Hunter (21 Dec): a tier 5 enemy if there is one, preferring one it can kill (least waste), else the nearest.
            if (a.Hunter || Spotted(attacker))   // Spotter (Elves, 1 Jan): the bows' Hunter comes from a Pegasus or Unicorn
            {
                FightUnit kill = null, first = null;
                int bestWaste = int.MaxValue;
                foreach (var e in reach)
                {
                    if (e.Def.Tier != 5) continue;
                    first ??= e;
                    int waste = CombatMath.Hit(a, e.Def, a.Attack + a.GiantSlayer, e.ArmorLoss, e.Health) - e.Health;
                    if (waste >= 0 && waste < bestWaste) { kill = e; bestWaste = waste; }
                }
                if (kill != null || first != null) return kill ?? first;
            }

            // Ranged and Flying (balance change 2): kill something within reach if possible, wasting the least damage;
            // ties go to the unit nearest the front. Nothing killable: hit the front unit of its reach (no protection redirect).
            // Scorch (user, 2 Jan; the Devil line, Flying again since the evening): its Scorch counts against a burning enemy when
            // it looks for a kill, and when it can't kill it attacks the enemy in reach it would deal the most damage to (nearest
            // the front on a tie).
            if (ranged || flying)
            {
                FightUnit best = null, most = null;
                int bestWaste = int.MaxValue, mostDamage = -1;
                foreach (var e in reach)
                {
                    int raw = a.Attack + (e.Def.Flying ? a.Skyhunter : 0) + (e.Burn > 0 ? a.Scorch : 0);
                    int hit = CombatMath.Hit(a, e.Def, raw, e.ArmorLoss, e.Health);
                    int waste = hit - e.Health;
                    if (waste >= 0 && waste < bestWaste) { best = e; bestWaste = waste; }
                    if (a.Scorch > 0 && hit > mostDamage) { most = e; mostDamage = hit; }
                }
                return best ?? most ?? reach[0];
            }

            // Half-Ranged: the first unit from the front it can kill, skipping Ranged units (Flying allowed since 19 Dec).
            // Scorch counts here too (a Half-Ranged Scorch unit: none since the Devils fly again).
            if (half)
            {
                FightUnit most = null;
                int mostDamage = -1;
                foreach (var e in enemies)
                {
                    if (e.Def.Ranged) continue;
                    int dmg = CombatMath.Damage(a, e.Def, a.Attack + (e.Burn > 0 ? a.Scorch : 0), e.ArmorLoss);
                    if (dmg >= e.Health) return e;
                    if (a.Scorch > 0 && dmg > mostDamage) { most = e; mostDamage = dmg; }
                }
                if (most != null) return most;
            }

            var front = enemies[0];
            if (flying || mounted || !front.Def.ProtectsAgainst(a)) return front;

            // Protection: hit the next unit that is neither Ranged nor Flying, if there is one (Long Reach: Flying ones count).
            for (int i = 1; i < enemies.Count; i++)
                if (!enemies[i].Def.ProtectsAgainst(a)) return enemies[i];
            return front;
        }

        void DealDamage(FightUnit source, FightUnit target, int dmg, FightEventType kind)
        {
            if (dmg > 0 && target.Vulnerable > 0) { dmg += target.Vulnerable; if (!unfading) target.Vulnerable = 0; }   // Vulnerable on damage that ignores armor (hits add it before armor)
            int before = target.Health;
            target.Health -= dmg;
            Emit(kind, source, target, dmg, target.Health);
            if (keepLog && kind == FightEventType.Attack && headshot) events[events.Count - 1].Headshot = true;   // armor ignored: nothing blocked
            else if (keepLog && kind != FightEventType.PairSpill) events[events.Count - 1].Blocked = CombatMath.EffectiveArmor(source.Def, target.Def, target.ArmorLoss);
            if (dmg > 0 && source != null && source.Side != target.Side && (source.Def.Wound || (BonusOf(source)?.Wounding ?? false))) target.Wounded = true;
            // Fire Shield X (Inferno): a melee attacker that hits it gets Burn X, even if the hit kills it
            if (kind == FightEventType.Attack && target.Def.FireShield > 0 && source != null && source.Side != target.Side && source.IsAlive
                && !((source.Def.Ranged || source.Def.HalfRanged) && source.Blind == 0))
            {
                int had = source.Burn;
                GiveDebuff(target, source, 2, target.Def.FireShield + Amp(target));
                if (acting != null && acting.Contains(source)) source.BurnHeld += source.Burn - had;
            }
            if (target.Health > 0)
            {
                if (dmg > 0) Enrage(source, target);   // Enrage, the Blood Obelisk, Warlord Gorrak
                return;
            }

            var queue = sides[target.Side].Queue;
            int index = queue.IndexOf(target);
            target.IsDead = true;
            int burnAtDeath = target.Burn;
            target.Burn = 0;   // a burn ends with death: a revived unit comes back without it
            target.BurnLingered = false;
            if (!target.Summoned) Deaths[target.Side]++;   // a summoned unit vanishes: no corpse
            if (Bonus(target.Side)?.Vip is string vip && target.Def.Name == vip) vipFallen[target.Side] = true;   // campaign (Undead 1): Dracula fell
            if (source != null && source.Side != target.Side && !target.Summoned && (Bonus(source.Side)?.RaiseKills ?? false))
                PlaceSummon(source, "Skeleton");   // campaign (Undead 2): the dead rise on the killer's side
            if (hasGate[target.Side]) gatePending.Add(target.Side);
            Wildfire(target, burnAtDeath);
            var under = target.Partner;
            if (index >= 0 && under != null && under.IsAlive)
            {
                // Pair: the unit underneath takes the slot, and leftover damage always spills into it.
                queue[index] = under;
                target.Partner = null;
                under.Fallen.AddRange(target.Fallen);
                under.Fallen.Add(target);
                target.Fallen.Clear();
                Emit(FightEventType.Death, target, under);   // Target = the stack member that takes its place
                if (under.Def.PackHunters && under.Partner == null) packPending.Add(under);   // left single: it regroups after this hit
                if (dmg - before > 0) DealDamage(source, under, dmg - before, FightEventType.PairSpill);
                if (kind == FightEventType.Attack && target.Def.Spear && source.IsAlive && !((source.Def.Ranged || source.Def.HalfRanged) && source.Blind == 0))
                    DealDamage(target, source, CombatMath.Damage(target.Def, source.Def, target.Def.Attack + TakeVulnerable(source), -FellowArmor(source)), FightEventType.SpearStrike);
                return;
            }
            if (index >= 0) queue.RemoveAt(index);
            Emit(FightEventType.Death, target);

            // Cleave: leftover damage carries to the unit behind, through its armor. Can chain.
            int overflow = dmg - before;
            // Cleave carries into the unit behind once; Super Cleave (or CleaveChains) keeps going while it keeps killing.
            bool cleaves = (source.Def.Cleave || source.Sunder > 0) && kind != FightEventType.SpearStrike   // Sunder brings Cleave (31 Dec)
                && (kind != FightEventType.Cleave || source.Def.SuperCleave || CleaveChains);
            if (cleaves && overflow > 0 && index >= 0 && index < queue.Count)
            {
                var next = queue[index];
                DealDamage(source, next, CombatMath.Damage(source.Def, next.Def, overflow + TakeVulnerable(next), -FellowArmor(next), source.Sunder > 0 ? 1 : 0), FightEventType.Cleave);
            }

            // Spear: only when killed by a normal attack from a non-ranged unit. Never chains.
            if (kind == FightEventType.Attack && target.Def.Spear && source.IsAlive
                && !((source.Def.Ranged || source.Def.HalfRanged) && source.Blind == 0))
            {
                DealDamage(target, source, CombatMath.Damage(target.Def, source.Def, target.Def.Attack + TakeVulnerable(source), -FellowArmor(source)), FightEventType.SpearStrike);
            }
        }

        /// <summary>
        /// Vulnerable X (user, 26 Dec): the next hit on the unit gets X more damage before armor, so it gets through armor,
        /// and any hit uses it up. Damage that ignores armor (Burn, a spill into a pair, the Ballista) adds it in DealDamage.
        /// </summary>
        int TakeVulnerable(FightUnit target)
        {
            int v = target.Vulnerable;
            if (!unfading) target.Vulnerable = 0;
            return v;
        }

        void CheckForEnd()
        {
            if (IsOver) return;
            for (int s = 0; s < 2; s++)
                if (vipFallen[s]) { End(s == 0 ? FightOutcome.BWins : FightOutcome.AWins, FightEndReason.Elimination); return; }
            for (int s = 0; s < 2; s++)   // campaign (Dungeon 3): the next group comes through the maze
                if (sides[s].IsOut && !sides[1 - s].IsOut && reserve[s] != null && reserve[s].Count > 0)
                {
                    int size = Math.Min(reserve[s].Count, waveSize[s]);
                    sides[s].Deck.AddRange(reserve[s].Take(size));
                    reserve[s].RemoveRange(0, size);
                    if (sides[s].SetAsideShield != null && sides[s].HasPlayedFirstCard) { sides[s].Deck.Add(sides[s].SetAsideShield); sides[s].SetAsideShield = null; }
                }
            for (int s = 0; s < 2; s++)   // campaign (Elves 3): the horde never runs out
                if (sides[s].IsOut && !sides[1 - s].IsOut && (Bonus(s)?.Endless ?? false) && armies[s].Count > 0 && waves < 200)
                {
                    waves++;
                    Setup(sides[s], armies[s], setupRng);
                    if (sides[s].HasPlayedFirstCard && sides[s].SetAsideShield != null)   // its first card was played long ago
                    {
                        sides[s].Deck.Add(sides[s].SetAsideShield);
                        sides[s].SetAsideShield = null;
                    }
                }
            bool aOut = sides[0].IsOut, bOut = sides[1].IsOut;
            if (aOut && bOut) End(FightOutcome.Draw, FightEndReason.MutualElimination);
            else if (aOut) End(FightOutcome.BWins, FightEndReason.Elimination);
            else if (bOut) End(FightOutcome.AWins, FightEndReason.Elimination);
        }

        void End(FightOutcome outcome, FightEndReason reason)
        {
            Result.Outcome = outcome;
            Result.Reason = reason;
            Result.Activations = Activations;
            // A draw scores for neither player (user, 24 Dec; it was both +1, rule A6).
            Result.PointsA = outcome == FightOutcome.AWins ? 1 : 0;
            Result.PointsB = outcome == FightOutcome.BWins ? 1 : 0;
            if (!keepLog) return;
            string what = outcome == FightOutcome.Draw ? "Draw, no points" : $"{(outcome == FightOutcome.AWins ? "A" : "B")} wins, +1 point";
            events.Add(new FightEvent(FightEventType.FightEnd, Activations, null,
                note: $"Fight over after {Activations} activations ({reason}): {what}"));
        }

        /// <summary>Everything that determines the future of the fight. A repeat means it would loop forever.
        /// 30 Dec (faster sims): a 128-bit fingerprint of the same fields, in the same order (unit ids are 1 and up, so the
        /// negative markers keep the parts apart). It was a string built after every activation, with each unit's status
        /// text: a third of everything the simulator allocated.</summary>
        (ulong, ulong) StateKey()
        {
            var h = new StateHash();
            h.Add(ActiveSide);
            foreach (var s in sides)
            {
                h.Add(-1);
                foreach (var u in s.Deck)
                {
                    h.Add(u.Uid);
                    if (u.Retreated) { h.Add(-5); h.Add(u.Health); h.Add(u.Burn); h.Add(u.Toughen); h.Add(u.FreshFromDeck ? 1 : 0); h.Add(u.Retreats); }   // Dungeon (1 Jan)
                }
                h.Add(-2);
                foreach (var u in s.Queue)
                {
                    for (var m = u; m != null; m = m.Partner)   // u.Stack(), top first
                    {
                        h.Add(m.Uid); h.Add(m.Health);
                        // The status text's parts (each only when positive, as the text shows them).
                        h.Add(Math.Max(0, m.Weak)); h.Add(Math.Max(0, m.Vulnerable)); h.Add(Math.Max(0, m.Burn)); h.Add(Math.Max(0, m.Blind));
                        h.Add(Math.Max(0, m.Slow)); h.Add(Math.Max(0, m.Strengthen)); h.Add(Math.Max(0, m.Toughen)); h.Add(Math.Max(0, m.Haste)); h.Add(Math.Max(0, m.Sunder));
                        h.Add(Math.Max(0, m.Enraged)); h.Add(Math.Max(0, m.Bloodthirst));
                        h.Add(m.SummonCooldown); h.Add(m.SummonsMade); h.Add(m.GateUsed); h.Add(m.BurnLingered ? 1 : 0);   // Inferno
                        if (m.Retreated) { h.Add(-5); h.Add(m.FreshFromDeck ? 1 : 0); h.Add(m.Retreats); }   // Dungeon and Fortress (1 Jan): only when set, so
                        if (m.FreshAttacks > 0) { h.Add(-7); h.Add(m.FreshAttacks); }      // (the Labyrinth's second First Strike attack)
                        if (m.ObeliskHealed) h.Add(-6);                                     // other factions' fights hash as before
                    }
                    h.Add(-3); h.Add(u.Fallen.Count);
                }
                h.Add(-4); h.Add(s.Waiting?.Uid ?? 0); h.Add(s.WaitingAttacks);
                h.Add(s.SetAsideShield?.Uid ?? 0); h.Add(s.HasPlayedFirstCard ? 1 : 0);
                h.Add(ballistaUsed.Skip(s.Index * MaxOwners).Take(MaxOwners).Sum()); h.Add(tentUsed.Skip(s.Index * MaxOwners).Take(MaxOwners).Sum());   // 30 Dec: machines used up are part of the state
                if (frenzyDone[s.Index]) h.Add(-7);
                if (firstRetreatDone[s.Index]) h.Add(-8);
            }
            return h.Value;
        }

        /// <summary>Two independent 64-bit hashes (xxHash64 rounds with different seeds and inputs) of a stream of numbers.</summary>
        struct StateHash
        {
            const ulong P1 = 11400714785074694791UL, P2 = 14029467366897019727UL, P3 = 1609587929392839161UL, P4 = 9650029242287828579UL, P5 = 2870177450012600261UL;
            ulong a, b;
            int n;

            public void Add(long v)
            {
                if (n++ == 0) { a = P5; b = P1 ^ P4; }
                a = Rotl(a + (ulong)v * P2, 31) * P1;
                b = Rotl(b ^ (((ulong)v ^ 0x5DEECE66DUL) * P3), 27) * P4 + P5;
            }

            public (ulong, ulong) Value => (Mix(a ^ (ulong)n), Mix(b + (ulong)n * P2));

            static ulong Rotl(ulong x, int r) => (x << r) | (x >> (64 - r));

            static ulong Mix(ulong x)
            {
                x ^= x >> 33; x *= P2;
                x ^= x >> 29; x *= P3;
                return x ^ (x >> 32);
            }
        }

        void Emit(FightEventType type, FightUnit actor, FightUnit target = null, int amount = 0, int healthAfter = 0)
        {
            if (keepLog) events.Add(new FightEvent(type, Activations, actor, target, amount, healthAfter));
        }

        public string LogText() => FightLog.ToText(events);

        public IEnumerable<FightUnit> Survivors(int side) =>
            sides[side].Queue.SelectMany(u => u.Stack().Where(m => m.IsAlive)).Concat(sides[side].Deck);
    }

    public static class CombatMath
    {
        /// <summary>Damage after armor: max(0, raw − heavyArmor − max(0, armor − armorLoss − heavy)); Pierce makes it at least 1.
        /// <paramref name="armorLoss"/> is the Armor removed by Breaker hits this fight.</summary>
        /// <param name="extraHeavy">Heavy on top of the attacker's own (Sunder: 1).</param>
        public static int Damage(UnitDef attacker, UnitDef target, int raw, int armorLoss = 0, int extraHeavy = 0)
        {
            int dmg = Math.Max(0, raw - EffectiveArmor(attacker, target, armorLoss, extraHeavy));
            return attacker.Pierce && raw > 0 ? Math.Max(1, dmg) : dmg;
        }

        /// <summary>
        /// The armor a hit meets: Heavy Armor, plus Armor less the attacker's Heavy. <paramref name="armorLoss"/> (Breaker hits) comes
        /// off Armor first, then off Heavy Armor (user, 29 Dec); a negative loss (Toughen) adds Armor.
        /// </summary>
        public static int EffectiveArmor(UnitDef attacker, UnitDef target, int armorLoss, int extraHeavy = 0)
        {
            int offArmor = Math.Min(armorLoss, target.Armor), offHeavy = Math.Max(0, armorLoss - target.Armor);
            return Math.Max(0, target.HeavyArmor - offHeavy) + Math.Max(0, Math.Max(0, target.Armor - offArmor) - (attacker.Heavy + extraHeavy));
        }

        /// <summary>Headshot (user, 27 Dec): the hit would not kill a unit with <paramref name="health"/> left,
        /// but raw + 1 ignoring armor would.</summary>
        public static bool IsHeadshot(UnitDef attacker, int raw, int dmg, int health) => attacker.Headshot && raw > 0 && dmg < health && raw + 1 >= health;

        /// <summary>One hit's damage on a unit with <paramref name="health"/> left, Headshot included (for choosing targets).</summary>
        public static int Hit(UnitDef attacker, UnitDef target, int raw, int armorLoss, int health)
        {
            int dmg = Damage(attacker, target, raw, armorLoss);
            return IsHeadshot(attacker, raw, dmg, health) ? raw + 1 : dmg;
        }
    }
}
