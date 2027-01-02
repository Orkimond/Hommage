using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    /// <summary>
    /// Fortress 3, two fronts (the user's campaign doc): an army split in two halves of about equal gold value, each fighting
    /// its own battle. Hold both fronts (lose neither) and you score, lose both and they score; anything else is a draw.
    /// </summary>
    public static class Fronts
    {
        /// <summary>Gold value of some units (their prices).</summary>
        public static int Value(IEnumerable<UnitDef> units) => units.Sum(u => u.Cost);

        /// <summary>
        /// The two halves: with <paramref name="second"/> (unit name -> copies on the second front), that many copies of each go
        /// second (clamped to what the army has); without it, the even split.
        /// </summary>
        public static (List<UnitDef> one, List<UnitDef> two) Split(IReadOnlyList<UnitDef> army, IReadOnlyDictionary<string, int> second)
        {
            if (second == null) return Even(army);
            var one = new List<UnitDef>();
            var two = new List<UnitDef>();
            var left = new Dictionary<string, int>(second);
            foreach (var u in army)
            {
                if (left.TryGetValue(u.Name, out int n) && n > 0) { two.Add(u); left[u.Name] = n - 1; }
                else one.Add(u);
            }
            return (one, two);
        }

        /// <summary>
        /// The even split: the dearest first, each to the poorer front (the first on a tie), with a Horde unit's copies kept in
        /// pairs so that they still fight stacked.
        /// </summary>
        public static (List<UnitDef> one, List<UnitDef> two) Even(IReadOnlyList<UnitDef> army)
        {
            var items = new List<List<UnitDef>>();
            foreach (var g in army.GroupBy(u => u.Name))
            {
                var copies = g.ToList();
                int size = copies[0].Horde ? 2 : 1;
                for (int i = 0; i < copies.Count; i += size) items.Add(copies.Skip(i).Take(size).ToList());
            }
            var one = new List<UnitDef>();
            var two = new List<UnitDef>();
            int a = 0, b = 0;
            foreach (var item in items.OrderByDescending(x => Value(x)).ThenByDescending(x => x[0].TierRank).ThenBy(x => x[0].Name, StringComparer.Ordinal))
            {
                int v = Value(item);
                if (a <= b) { one.AddRange(item); a += v; }
                else { two.AddRange(item); b += v; }
            }
            return (one, two);
        }

        /// <summary>The most the two halves may differ by: the price of the cheapest unit, or the closest split there is.</summary>
        public static int Allowed(IReadOnlyList<UnitDef> army) => army.Count == 0 ? 0 : Math.Max(army.Min(u => u.Cost), BestGap(army));

        /// <summary>The smallest difference any split of the army can have (subset sums).</summary>
        public static int BestGap(IReadOnlyList<UnitDef> army)
        {
            int total = Value(army);
            var can = new bool[total + 1];
            can[0] = true;
            foreach (var u in army)
                for (int s = total - u.Cost; s >= 0; s--)
                    if (can[s]) can[s + u.Cost] = true;
            int best = total;
            for (int s = 0; s <= total; s++) if (can[s]) best = Math.Min(best, Math.Abs(total - 2 * s));
            return best;
        }

        /// <summary>Whether a split is even enough to fight (null) or why not.</summary>
        public static string Check(IReadOnlyList<UnitDef> army, IReadOnlyDictionary<string, int> second)
        {
            var (one, two) = Split(army, second);
            int gap = Math.Abs(Value(one) - Value(two)), allowed = Allowed(army);
            return gap <= allowed ? null : $"The two fronts are {gap} gold apart: they may be at most {allowed} apart. Move a unit, or tap Even split.";
        }

        /// <summary>A front is held if it isn't lost (a win or a draw).</summary>
        public static bool Held(FightOutcome outcome, int side) => outcome != (side == 0 ? FightOutcome.BWins : FightOutcome.AWins);

        /// <summary>
        /// The round's result from its two fronts, for side A, the defender (you on the map): hold both (lose neither) and A
        /// scores; lose both and B scores; one held and one lost is a draw.
        /// </summary>
        public static FightResult Combine(FightResult one, FightResult two)
        {
            bool a = Held(one.Outcome, 0) && Held(two.Outcome, 0);
            bool b = !Held(one.Outcome, 0) && !Held(two.Outcome, 0);
            return new FightResult
            {
                Outcome = a ? FightOutcome.AWins : b ? FightOutcome.BWins : FightOutcome.Draw,
                Reason = two.Reason,
                Activations = one.Activations + two.Activations,
                PointsA = a ? 1 : 0,
                PointsB = b ? 1 : 0,
                FrontOutcomes = new[] { one.Outcome, two.Outcome },
            };
        }
    }
}
