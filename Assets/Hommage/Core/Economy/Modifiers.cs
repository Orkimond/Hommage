using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Sim;

namespace Hommage.Core.Economy
{
    /// <summary>Selling events (user, 26 Dec; S111): what the round's modifier lets each player sell.</summary>
    public enum SellEvent { None, OneAtFullPrice, AnyAtHalfPrice }

    /// <summary>
    /// M6 round modifiers (economy only; pairing not yet). One random modifier from those available by this round is
    /// revealed at the start of each buy phase and applies to both players (decisions F14, H1-H3, user notes of 18 Dec).
    /// </summary>
    public sealed class RoundModifier
    {
        public string Name { get; }
        public int AvailableFrom { get; }
        /// <summary>Fight-only effect for both players this round (e.g. Drill).</summary>
        public Action<Hommage.Core.Combat.FightBonus> FightEffect { get; private set; }
        readonly Action<Game, PlayerState> apply;

        RoundModifier(string name, int from, Action<Game, PlayerState> apply)
        {
            Name = name;
            AvailableFrom = from;
            this.apply = apply;
        }

        public void Apply(Game g) { foreach (var p in g.Players) apply(g, p); }
        public override string ToString() => Name;

        static readonly int[] TierFrom = { 0, 2, 4, 7, 11, 16 };

        public const string SellOneName = "Market day: you may sell 1 unit for its full price (it goes back to its pool)",
            SellAnyName = "Clearance: you may sell any number of units for half price, rounded down (they go back to their pools)";

        /// <summary>The bank. Assumptions where the notes left values open: +x gold = +round gold; "destroy half T1" from round 4.</summary>
        public static List<RoundModifier> Bank()
        {
            var bank = new List<RoundModifier>
            {
                new RoundModifier("Each player gains gold equal to the round", 2, (g, p) => p.Gold += g.Round),
                new RoundModifier("All pool timers tick forward a round", 2, (g, p) => { foreach (var t in p.Tiers) p.ShiftPoolTimer(t, 1, g.Round, "today's modifier"); }),
                new RoundModifier("Destroy half the value of each player's T1 units", 4, (g, p) => DestroyHalfT1(p)),
                new RoundModifier("Drill: T2-T4 units have +1 health in this round's fight", 4, (g, p) => { })
                    { FightEffect = b => { b.TierHealth = 1; b.TierHealthMin = 2; b.TierHealthMax = 4; } },
                new RoundModifier("Fresh Recruits: units bought this round get +1 health today", 2, (g, p) => { }) { FightEffect = b => b.FreshRecruits = true },
                new RoundModifier("War Drums: units with a copy of themselves on their side's table get +1 attack today", 2, (g, p) => { }) { FightEffect = b => b.WarDrums = true },
                new RoundModifier("Narrow Pass: Ranged and Flying units can only target the front 3 enemies today", 2, (g, p) => { }) { FightEffect = b => b.NarrowPass = true },
                // Selling events (user, 26 Dec; S111): sold units go back to their bank (mercenaries just leave).
                new RoundModifier(SellOneName, 4, (g, p) => p.OpenSelling(SellEvent.OneAtFullPrice)),
                new RoundModifier(SellAnyName, 4, (g, p) => p.OpenSelling(SellEvent.AnyAtHalfPrice)),
            };
            for (int t = 1; t <= 5; t++)
            {
                int tier = t;
                bank.Add(new RoundModifier($"Remove 1 from the T{tier} pool (if empty: destroy and refund a T{tier} unit)", TierFrom[tier], (g, p) => RemoveFromPool(p, tier)));
                bank.Add(new RoundModifier($"T{tier} pool's next +1 comes {(tier + 1) / 2} round(s) sooner", TierFrom[tier], (g, p) => p.ShiftPoolTimer(tier, (tier + 1) / 2, g.Round, "today's modifier")));
            }
            return bank;
        }

        static void RemoveFromPool(PlayerState p, int tier)
        {
            if (!p.HasBuilding(tier)) return;
            if (p.Pool(tier) > 0) { p.AddPool(tier, -1); return; }
            var line = p.Line(tier);
            var victim = p.Count(line.Base) > 0 ? line.Base : p.Count(line.Upgrade) > 0 ? line.Upgrade : null;
            if (victim == null) return;
            p.RemoveUnit(victim);
            p.Gold += victim.Cost;
        }

        /// <summary>Simulator test (--half-t1): 0 = as in the game, 1 = refund half the destroyed value, 2 = refund all of it; 3 = base units only.</summary>
        public static int HalfT1Refund, HalfT1Mode;

        /// <summary>Closest to half the T1 value without going over; on ties destroy more of the cheaper units.</summary>
        static void DestroyHalfT1(PlayerState p)
        {
            var line = p.Faction.Lines[0];
            int nb = p.Count(line.Base), nu = HalfT1Mode == 3 ? 0 : p.Count(line.Upgrade);
            int target = (nb * line.Base.Cost + nu * line.Upgrade.Cost) / 2;
            int bestV = -1, bestB = 0, bestU = 0;
            for (int u = 0; u <= nu; u++)
                for (int b = 0; b <= nb; b++)
                {
                    int v = b * line.Base.Cost + u * line.Upgrade.Cost;
                    if (v > target) break;
                    if (v > bestV || v == bestV && b > bestB) { bestV = v; bestB = b; bestU = u; }
                }
            for (int i = 0; i < bestB; i++) p.RemoveUnit(line.Base);
            for (int i = 0; i < bestU; i++) p.RemoveUnit(line.Upgrade);
            // simulator test (--half-t1, 27 Dec): 1 = refund half of what was destroyed, 2 = refund all of it
            if (HalfT1Refund > 0) p.Gold += (bestB * line.Base.Cost + bestU * line.Upgrade.Cost) * HalfT1Refund / 2;
        }
    }
}
