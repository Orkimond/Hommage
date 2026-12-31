using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Sim;

namespace Hommage.Core.Economy
{
    /// <summary>Selling events (user, 26 Dec; S111): what the round's modifier lets each player sell.</summary>
    public enum SellEvent { None, OneAtFullPrice, AnyAtHalfPrice, SoulMarket }   // SoulMarket: Inferno's Soul Exchange (user, 30 Dec), one at half price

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

        /// <summary>The gold event gives at most this much (S280, 27 Dec).</summary>
        public const int GoldEventCap = 10;

        public const string PlagueName = "Plague: each player loses a random non-Immune unit of their lowest tier, refunded at half its price";

        public const string SellOneName = "Market day: you may sell 1 unit for its full price (it goes back to its pool)",
            SellAnyName = "Clearance: you may sell any number of units for half price, rounded down (they go back to their pools)";

        /// <summary>The bank. Assumptions where the notes left values open: +x gold = +round gold; "destroy half T1" from round 4.</summary>
        public static List<RoundModifier> Bank()
        {
            var bank = new List<RoundModifier>
            {
                new RoundModifier("Each player gains gold equal to the round, at most 10", 2, (g, p) => p.Gold += Math.Min(GoldEventCap, g.Round)),   // S280: cap
                new RoundModifier("All pool timers tick forward a round", 2, (g, p) => { foreach (var t in p.Tiers) p.ShiftPoolTimer(t, 1, g.Round, "today's modifier"); }),
                new RoundModifier(PlagueName, 6, (g, p) => Plague(g, p)),   // S273: replaces "Destroy half the value of each player's T1 units"
                new RoundModifier("Drill: T3-T4 units have +1 health in this round's fight", 4, (g, p) => { })
                    { FightEffect = b => { b.TierHealth = 1; b.TierHealthMin = 3; b.TierHealthMax = 4; } },
                new RoundModifier("Fresh Recruits: units bought this round get +1 health today", 2, (g, p) => { }) { FightEffect = b => b.FreshRecruits = true },
                new RoundModifier("Narrow Pass: Ranged units can only target the front 3 enemies today, like Flying units", 2, (g, p) => { }) { FightEffect = b => b.NarrowPass = true },
                // Selling events (user, 26 Dec; S111): sold units go back to their bank (mercenaries just leave).
                new RoundModifier(SellOneName, 4, (g, p) => p.OpenSelling(SellEvent.OneAtFullPrice)),
                new RoundModifier(SellAnyName, 4, (g, p) => p.OpenSelling(SellEvent.AnyAtHalfPrice)),
            };
            for (int t = 1; t <= 5; t++)
            {
                int tier = t;
                bank.Add(new RoundModifier($"Remove 1 from the T{tier} pool (if empty: destroy and refund a T{tier} unit)", TierFrom[tier], (g, p) => RemoveFromPool(p, tier)));
                int sooner = tier == 5 ? 2 : (tier + 1) / 2;   // S275: T5 2 rounds (was 3)
                bank.Add(new RoundModifier($"T{tier} pool's next +1 comes {sooner} round(s) sooner", TierFrom[tier], (g, p) => p.ShiftPoolTimer(tier, sooner, g.Round, "today's modifier")));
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

        /// <summary>
        /// Plague (user, 27 Dec; S273, replacing "destroy half the T1 value"): each player loses one random unit of the lowest tier
        /// they own, refunded at half its price (rounded down). Immune units (their own or from items) are safe; if every unit of
        /// that tier is Immune, nothing is lost.
        /// </summary>
        static void Plague(Game g, PlayerState p)
        {
            if (p.Army.Count == 0) return;
            int low = p.Army.Min(u => u.Tier);
            var open = p.Army.Where(u => u.Tier == low && p.FightDef(u).Immune == 0).ToList();
            if (open.Count == 0) return;
            var victim = open[g.Rng.Next(open.Count)];
            p.RemoveUnit(victim);
            p.Gold += victim.Cost / 2;
        }
    }
}
