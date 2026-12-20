using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.AI
{
    /// <summary>
    /// The trivial AI from the plan ("Trivial AI", decisions F8–F11):
    ///   1. Upgrade (big): highest tier with ≥2 un-upgraded base units where the upgrade building (if not owned)
    ///      plus 2 upgrades is affordable → build it if needed and upgrade as many as affordable. Repeat.
    ///   2. Expand: the lowest tier building not yet owned, if it plus one of its base unit is affordable → do it. Repeat.
    ///   3. Spend: buy from the pools to spend the most gold; ties prefer more expensive units.
    ///      Lines with an upgrade building only buy the upgraded unit.
    ///   4. Upgrade (small): as step 1 but needing only 1 base unit. Repeat.
    /// </summary>
    public sealed class TrivialAI : IPlayerController
    {
        public string Name => "Trivial AI";

        public void TakeTurn(TurnContext turn)
        {
            while (TryUpgrade(turn, 2)) { }
            while (TryExpand(turn)) { }
            Spend(turn);
            while (TryUpgrade(turn, 1)) { }
        }

        /// <summary>Steps 1 and 4.</summary>
        static bool TryUpgrade(TurnContext turn, int minimumUnits)
        {
            var p = turn.Player;
            foreach (var line in p.Faction.Lines.OrderByDescending(l => l.Tier))
            {
                if (!p.HasBuilding(line.Tier) || p.UpgradeBuildingBlocked(line.Tier)) continue;
                int baseCount = p.Count(line.Base);
                if (baseCount < minimumUnits) continue;
                int buildingCost = p.HasUpgradeBuilding(line.Tier) ? 0 : p.BuildCost(line.Tier, true);
                if (buildingCost + minimumUnits * line.UpgradeCost > p.Gold) continue;

                if (!p.HasUpgradeBuilding(line.Tier) && !turn.TryApply(TurnAction.BuildUpgrade(line.Tier))) continue;
                while (p.Count(line.Base) > 0 && turn.TryApply(TurnAction.Upgrade(line.Base))) { }
                return true;
            }
            return false;
        }

        /// <summary>Step 2: the AI builds tiers in order (players may skip; the AI does not).</summary>
        static bool TryExpand(TurnContext turn)
        {
            var p = turn.Player;
            var next = p.Faction.Lines.OrderBy(l => l.Tier).FirstOrDefault(l => !p.HasBuilding(l.Tier));
            if (next == null || p.BuildCost(next.Tier, false) + next.Base.Cost > p.Gold) return false;
            if (!turn.TryApply(TurnAction.Build(next.Tier))) return false;
            turn.TryApply(TurnAction.Buy(next.Base));
            return true;
        }

        /// <summary>Step 3.</summary>
        static void Spend(TurnContext turn)
        {
            var p = turn.Player;
            var options = new List<PurchaseOption>();
            foreach (var line in p.Faction.Lines)
            {
                if (!p.HasBuilding(line.Tier) || p.Pool(line.Tier) <= 0) continue;
                var unit = p.HasUpgradeBuilding(line.Tier) ? line.Upgrade : line.Base;
                options.Add(new PurchaseOption(unit, p.Pool(line.Tier)));
            }
            foreach (var unit in PlanPurchases(options, p.Gold))
                turn.TryApply(TurnAction.Buy(unit));
        }

        public readonly struct PurchaseOption
        {
            public readonly UnitDef Unit;
            public readonly int Max;
            public PurchaseOption(UnitDef unit, int max) { Unit = unit; Max = max; }
        }

        /// <summary>
        /// Exact bounded knapsack: the purchase that spends the most of <paramref name="gold"/>; among equal totals,
        /// the one whose costs sorted high-to-low are largest (so 6 beats 3+3). Equal-cost options prefer the higher tier.
        /// Returned most expensive first.
        /// </summary>
        public static List<UnitDef> PlanPurchases(IReadOnlyList<PurchaseOption> options, int gold)
        {
            var result = new List<UnitDef>();
            if (gold <= 0) return result;
            var items = options.Where(o => o.Max > 0 && o.Unit.Cost > 0 && o.Unit.Cost <= gold)
                .OrderByDescending(o => o.Unit.Cost).ThenByDescending(o => o.Unit.TierRank).ToList();
            int n = items.Count;

            // reach[i][s]: total s can be spent exactly using items i..n-1.
            var reach = new bool[n + 1][];
            for (int i = 0; i <= n; i++) reach[i] = new bool[gold + 1];
            reach[n][0] = true;
            for (int i = n - 1; i >= 0; i--)
            {
                int cost = items[i].Unit.Cost, max = items[i].Max;
                for (int s = 0; s <= gold; s++)
                {
                    if (!reach[i + 1][s]) continue;
                    for (int k = 0; k <= max && s + k * cost <= gold; k++) reach[i][s + k * cost] = true;
                }
            }

            int target = gold;
            while (!reach[0][target]) target--;

            // Walk most-expensive-first taking as many as possible while the rest can still hit the target exactly.
            // Taking more of a pricier unit first is exactly "largest cost list, high to low".
            int remaining = target;
            for (int i = 0; i < n; i++)
            {
                int cost = items[i].Unit.Cost;
                for (int k = Math.Min(items[i].Max, remaining / cost); k >= 0; k--)
                {
                    if (!reach[i + 1][remaining - k * cost]) continue;
                    for (int j = 0; j < k; j++) result.Add(items[i].Unit);
                    remaining -= k * cost;
                    break;
                }
            }
            return result;
        }
    }
}
