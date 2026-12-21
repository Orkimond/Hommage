using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hommage.Core.Data;
using Hommage.Core.Sim;

namespace Hommage.Core.Combat
{
    public enum FightOutcome { InProgress, AWins, BWins, Draw }

    public enum FightEndReason { None, Elimination, MutualElimination, Stalemate, ActivationCap }

    public sealed class FightResult
    {
        public FightOutcome Outcome { get; internal set; }
        public FightEndReason Reason { get; internal set; }
        public int Activations { get; internal set; }
        public int PointsA { get; internal set; }
        public int PointsB { get; internal set; }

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
        readonly HashSet<string> seenStates = new HashSet<string>();
        int nextUid = 1;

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

        public Fight(IReadOnlyList<UnitDef> armyA, IReadOnlyList<UnitDef> armyB, int firstSide, SeededRng rng = null,
            int activationCap = DefaultActivationCap, Func<UnitDef, int> stackSize = null, FightBonus[] bonuses = null)
        {
            StackSize = stackSize;
            this.bonuses = bonuses;
            if (firstSide != 0 && firstSide != 1) throw new ArgumentOutOfRangeException(nameof(firstSide));
            ActiveSide = firstSide;
            ActivationCap = activationCap;
            Setup(sides[0], armyA ?? Array.Empty<UnitDef>(), rng);
            Setup(sides[1], armyB ?? Array.Empty<UnitDef>(), rng);
            CheckForEnd();
        }

        public static string SideLabel(int side) => side == 0 ? "A" : "B";

        void Setup(FightSide side, IReadOnlyList<UnitDef> army, SeededRng rng)
        {
            var units = new List<FightUnit>();
            int extra = Bonus(side.Index)?.ExtraHealth ?? 0;
            for (int i = 0; i < army.Count; i++)
            {
                var fu = new FightUnit(nextUid++, army[i], side.Index, i + 1);
                if (!(Bonus(side.Index)?.ExtraHealthHordeOnly ?? false) || army[i].Horde) fu.MaxHealth += extra;
                var sb = Bonus(side.Index);
                if (sb != null && army[i].Tier >= sb.TierHealthMin && army[i].Tier <= sb.TierHealthMax) fu.MaxHealth += sb.TierHealth;   // Drill
                if (sb?.FreshCounts != null && sb.FreshCounts.TryGetValue(army[i], out int fresh) && fresh > 0)   // Fresh Recruits
                { fu.MaxHealth += 1; sb.FreshCounts[army[i]] = fresh - 1; }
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

            rng?.Shuffle(units);
            side.Deck.AddRange(units);
        }

        /// <summary>
        /// Pairing/Horde: copies of <paramref name="u"/> from the deck go on top of it, up to its stack size.
        /// The top takes hits first. Returns the new top unit (now at <paramref name="queueIndex"/>).
        /// </summary>
        FightUnit FormStack(FightSide p, FightUnit u, int queueIndex)
        {
            int size = (Bonus(p.Index)?.StackSize ?? StackSize)?.Invoke(u.Def) ?? 1;
            for (int extra = 1; extra < size; extra++)
            {
                int k = p.Deck.FindIndex(d => d.Def == u.Def);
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

            if (p.Deck.Count > 0)
            {
                var u = p.Deck[0];
                p.Deck.RemoveAt(0);
                p.Queue.Insert(0, u);
                Emit(FightEventType.Played, u);
                u = FormStack(p, u, 0);

                if (!p.HasPlayedFirstCard)
                {
                    p.HasPlayedFirstCard = true;
                    if (p.SetAsideShield != null)
                    {
                        var s = p.SetAsideShield;
                        p.SetAsideShield = null;
                        p.Queue.Add(s);
                        Emit(FightEventType.ShieldPlaced, s);
                        FormStack(p, s, p.Queue.Count - 1);   // the Shield unit stacks with its copies too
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
                    var w = o.Waiting;
                    int n = o.WaitingAttacks;
                    o.Waiting = null;
                    o.WaitingAttacks = 0;
                    if (w.IsAlive)
                    {
                        Emit(FightEventType.WaitingStrikes, w, u);
                        var waitingStack = w.Stack();
                        ResolveAttacks(w, n, u);
                        foreach (var member in waitingStack.Skip(1)) if (member.IsAlive) ResolveAttacks(member, member.Def.AttackCount, u);
                    }
                    Activate(u, allowDead: true);
                }
                else
                {
                    Activate(u, allowDead: false);
                }
            }
            else if (p.Queue.Count > 0)
            {
                var u = p.Queue[p.Queue.Count - 1];
                p.Queue.RemoveAt(p.Queue.Count - 1);
                p.Queue.Insert(0, u);
                Emit(FightEventType.Rotated, u);
                Activate(u, allowDead: false);
            }

            CheckForEnd();
            ActiveSide = 1 - ActiveSide;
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
        internal void Activate(FightUnit u, bool allowDead)
        {
            if (u.IsDead && !allowDead) return;
            var stack = u.Stack();
            if (u.Def.Heal > 0) Heal(u);
            if (u.Def.Revive > 0) ReviveHeal(u);
            ResolveAttacks(u, u.Def.AttackCount, null);
            // A pair/triple: the units underneath act too. The stack waits as one (the top is the waiter).
            var side = sides[u.Side];
            foreach (var member in stack.Skip(1))
            {
                if (!member.IsAlive) continue;
                if (member.Def.Heal > 0) Heal(member);
                if (member.Def.Revive > 0) ReviveHeal(member);
                var (waiting, waitingAttacks) = (side.Waiting, side.WaitingAttacks);
                ResolveAttacks(member, member.Def.AttackCount, null);
                if (waiting != null && side.Waiting == member) { side.Waiting = waiting; side.WaitingAttacks = waitingAttacks; }
            }
        }

        void Heal(FightUnit healer)
        {
            foreach (var ally in sides[healer.Side].Queue)
            {
                if (!ally.IsDamaged || ally.Wounded) continue;
                int amount = Math.Min(healer.Def.Heal, ally.MaxHealth - ally.Health);
                ally.Health += amount;
                Emit(FightEventType.Heal, healer, ally, amount, ally.Health);
                return;
            }
        }

        /// <summary>
        /// Revive x (user rules, 19-20 Dec): heal the first allied stack (front first) that is damaged or has dead members.
        /// Living members are healed top first up to full; healing left over brings dead members back with that much health.
        /// Revive never affects the caster itself.
        /// </summary>
        void ReviveHeal(FightUnit healer)
        {
            int amount = healer.Def.Revive + (Bonus(healer.Side)?.ReviveBonus ?? 0);
            var queue = sides[healer.Side].Queue;
            var target = queue.FirstOrDefault(t => t.Fallen.Any(d => !d.Wounded) || t.Stack().Any(m => m != healer && m.IsAlive && m.IsDamaged && !m.Wounded));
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
            if (b.ScrollOfAttack)
                foreach (var m in stacks.SelectMany(s => s.Stack())) if (m.IsAlive) m.NextAttackBonus += 1;
            if (b.HolyWater)
                foreach (var m in stacks.SelectMany(s => s.Stack()))
                {
                    if (!m.IsAlive || m.Wounded || m.Health >= m.MaxHealth) continue;
                    m.Health += 1;
                    Emit(FightEventType.Heal, m, m, 1, m.Health);
                }
            if (b.ShroudRevive > 0)
                foreach (var s in stacks) if (s.IsAlive) ReviveStack(s, b.ShroudRevive, null);
        }

        void ResolveAttacks(FightUnit u, int count, FightUnit forcedFirstTarget)
        {
            bool deadAtStart = u.IsDead;
            int reapAttack = -1;   // index of the extra Reap attack, which hits with 1 less attack
            for (int i = 0; i < count; i++)
            {
                if (!deadAtStart && u.IsDead) return; // e.g. killed by a Spear strike between attacks

                FightUnit target = i == 0 && forcedFirstTarget != null && forcedFirstTarget.IsAlive
                    ? forcedFirstTarget
                    : ChooseTarget(u);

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

                int attack = i == reapAttack ? u.Def.Attack - 1 : u.Def.Attack;
                if (attack <= 0) return;
                if (u.AttacksMade == 0) attack += u.Def.FirstStrike;
                attack += u.NextAttackBonus;
                u.NextAttackBonus = 0;
                var bonus = Bonus(u.Side);
                if (bonus != null)
                {
                    if (u.AttacksMade == 0) attack += bonus.FirstAttackBonus;
                    if (u.IsDamaged) attack += bonus.InjuredAttackBonus;
                    if (u.Def.Ranged || u.Def.HalfRanged) attack += bonus.RangedAttackBonus;
                    attack += Math.Min(u.Kills, bonus.KillAttackBonusCap);
                    if (target.IsDamaged) attack += bonus.InjuredTargetBonus;   // Oluk
                    if (bonus.WarDrums && sides[u.Side].Queue.SelectMany(s => s.Stack()).Any(m => m != u && m.IsAlive && m.Def.Original == u.Def.Original)) attack += 1;
                }
                if (target.Def.Tier == 5) attack += u.Def.GiantSlayer;
                if (u.Def.Sweep)
                {
                    int members = target.Stack().Count(m => m.IsAlive);
                    attack += members >= 3 ? 2 : members == 2 ? 1 : 0;
                }
                u.AttacksMade++;
                int dmg = CombatMath.Damage(u.Def, target.Def, attack);
                // Tower Shield: the target side's T1-T4 units take 1 less from T5 attackers.
                var guard = Bonus(target.Side);
                if (guard != null && guard.T5DamageReduction > 0 && u.Def.Tier == 5 && target.Def.Tier <= 4) dmg = Math.Max(0, dmg - guard.T5DamageReduction);
                DealDamage(u, target, dmg, FightEventType.Attack);
                if (target.IsDead) u.Kills++;
                // Leech: heals itself after each attack.
                if (u.Def.Leech > 0 && u.IsAlive && !u.Wounded && u.Health < u.MaxHealth)
                {
                    int heal = Math.Min(u.Def.Leech, u.MaxHealth - u.Health);
                    u.Health += heal;
                    Emit(FightEventType.Heal, u, u, heal, u.Health);
                }
                // Reap: once per activation, a kill earns one more attack, at 1 less attack.
                if (u.Def.Reap && reapAttack < 0 && target.IsDead) { reapAttack = count; count++; }
            }
        }

        /// <summary>Picks the target for one attack by <paramref name="attacker"/>, or null if the enemy queue is empty.</summary>
        internal FightUnit ChooseTarget(FightUnit attacker)
        {
            var enemies = sides[1 - attacker.Side].Queue;
            if (enemies.Count == 0) return null;
            var a = attacker.Def;
            // Narrow Pass (modifier): Ranged and Flying units can only pick among the front 3 enemies.
            var reach = (a.Ranged || a.Flying) && (Bonus(attacker.Side)?.NarrowPass ?? false) ? enemies.Take(3).ToList() : (IList<FightUnit>)enemies;

            // Hunter (21 Dec): a tier 5 enemy if there is one, preferring one it can kill (least waste), else the nearest.
            if (a.Hunter)
            {
                FightUnit kill = null, first = null;
                int bestWaste = int.MaxValue;
                foreach (var e in reach)
                {
                    if (e.Def.Tier != 5) continue;
                    first ??= e;
                    int waste = CombatMath.Damage(a, e.Def, a.Attack + a.GiantSlayer) - e.Health;
                    if (waste >= 0 && waste < bestWaste) { kill = e; bestWaste = waste; }
                }
                if (kill != null || first != null) return kill ?? first;
            }

            // Ranged and Flying (balance change 2): kill something if possible, wasting the least damage;
            // ties go to the unit nearest the front. Nothing killable: hit the front unit (no protection redirect).
            if (a.Ranged || a.Flying)
            {
                FightUnit best = null;
                int bestWaste = int.MaxValue;
                foreach (var e in reach)
                {
                    int waste = CombatMath.Damage(a, e.Def, a.Attack) - e.Health;
                    if (waste >= 0 && waste < bestWaste) { best = e; bestWaste = waste; }
                }
                return best ?? enemies[0];
            }

            // Half-Ranged: the first unit from the front it can kill, skipping Ranged units (Flying allowed since 19 Dec).
            if (a.HalfRanged)
            {
                foreach (var e in enemies)
                {
                    if (e.Def.Ranged) continue;
                    if (CombatMath.Damage(a, e.Def, a.Attack) >= e.Health) return e;
                }
            }

            var front = enemies[0];
            if (a.IgnoresProtection || !front.Def.GrantsProtection) return front;

            // Protection: hit the next unit that is neither Ranged nor Flying, if there is one.
            for (int i = 1; i < enemies.Count; i++)
                if (!enemies[i].Def.GrantsProtection) return enemies[i];
            return front;
        }

        void DealDamage(FightUnit source, FightUnit target, int dmg, FightEventType kind)
        {
            int before = target.Health;
            target.Health -= dmg;
            Emit(kind, source, target, dmg, target.Health);
            if (kind != FightEventType.PairSpill) events[events.Count - 1].Blocked = target.Def.HeavyArmor + Math.Max(0, target.Def.Armor - source.Def.Heavy);
            if (dmg > 0 && source != null && source.Side != target.Side && (source.Def.Wound || (Bonus(source.Side)?.Wounding ?? false))) target.Wounded = true;
            if (target.Health > 0) return;

            var queue = sides[target.Side].Queue;
            int index = queue.IndexOf(target);
            target.IsDead = true;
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
                if (dmg - before > 0) DealDamage(source, under, dmg - before, FightEventType.PairSpill);
                if (kind == FightEventType.Attack && target.Def.Spear && source.IsAlive && !(source.Def.Ranged || source.Def.HalfRanged))
                    DealDamage(target, source, CombatMath.Damage(target.Def, source.Def, target.Def.Attack), FightEventType.SpearStrike);
                return;
            }
            if (index >= 0) queue.RemoveAt(index);
            Emit(FightEventType.Death, target);

            // Cleave: leftover damage carries to the unit behind, through its armor. Can chain.
            int overflow = dmg - before;
            // Cleave carries into the unit behind once; Super Cleave (or CleaveChains) keeps going while it keeps killing.
            bool cleaves = source.Def.Cleave && kind != FightEventType.SpearStrike
                && (kind != FightEventType.Cleave || source.Def.SuperCleave || CleaveChains);
            if (cleaves && overflow > 0 && index >= 0 && index < queue.Count)
            {
                var next = queue[index];
                DealDamage(source, next, CombatMath.Damage(source.Def, next.Def, overflow), FightEventType.Cleave);
            }

            // Spear: only when killed by a normal attack from a non-ranged unit. Never chains.
            if (kind == FightEventType.Attack && target.Def.Spear && source.IsAlive
                && !(source.Def.Ranged || source.Def.HalfRanged))
            {
                DealDamage(target, source, CombatMath.Damage(target.Def, source.Def, target.Def.Attack), FightEventType.SpearStrike);
            }
        }

        void CheckForEnd()
        {
            if (IsOver) return;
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
            Result.PointsA = outcome == FightOutcome.BWins ? 0 : 1;
            Result.PointsB = outcome == FightOutcome.AWins ? 0 : 1;
            string what = outcome == FightOutcome.Draw ? "Draw, both players +1 point" : $"{(outcome == FightOutcome.AWins ? "A" : "B")} wins, +1 point";
            events.Add(new FightEvent(FightEventType.FightEnd, Activations, null,
                note: $"Fight over after {Activations} activations ({reason}): {what}"));
        }

        /// <summary>Everything that determines the future of the fight. A repeat means it would loop forever.</summary>
        string StateKey()
        {
            var sb = new StringBuilder();
            sb.Append(ActiveSide);
            foreach (var s in sides)
            {
                sb.Append('|');
                foreach (var u in s.Deck) sb.Append(u.Uid).Append(',');
                sb.Append('/');
                foreach (var u in s.Queue) { foreach (var m in u.Stack()) sb.Append(m.Uid).Append(':').Append(m.Health).Append('+'); sb.Append('f').Append(u.Fallen.Count).Append(','); }
                sb.Append('/').Append(s.Waiting?.Uid ?? 0).Append('x').Append(s.WaitingAttacks);
                sb.Append('/').Append(s.SetAsideShield?.Uid ?? 0).Append(s.HasPlayedFirstCard ? 'p' : 'n');
            }
            return sb.ToString();
        }

        void Emit(FightEventType type, FightUnit actor, FightUnit target = null, int amount = 0, int healthAfter = 0)
        {
            events.Add(new FightEvent(type, Activations, actor, target, amount, healthAfter));
        }

        public string LogText() => FightLog.ToText(events);

        public IEnumerable<FightUnit> Survivors(int side) =>
            sides[side].Queue.SelectMany(u => u.Stack().Where(m => m.IsAlive)).Concat(sides[side].Deck);
    }

    public static class CombatMath
    {
        /// <summary>Damage after armor: max(0, raw − heavyArmor − max(0, armor − heavy)); Pierce makes it at least 1.</summary>
        public static int Damage(UnitDef attacker, UnitDef target, int raw)
        {
            int effectiveArmor = target.HeavyArmor + Math.Max(0, target.Armor - attacker.Heavy);
            int dmg = Math.Max(0, raw - effectiveArmor);
            return attacker.Pierce && raw > 0 ? Math.Max(1, dmg) : dmg;
        }
    }
}
