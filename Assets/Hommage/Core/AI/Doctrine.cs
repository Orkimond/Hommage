using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.AI
{
    /// <summary>
    /// A hand-written build for one hero (user, 29 Dec: Arthur's "late game build"), played as the Expert's fourth game plan
    /// (<see cref="StrategyKind.Build"/>, with the Late network). Units it never buys, units it buys only against some
    /// factions from a round on, and values it leans on. The plan's values are reshaped this way, and a skipped unit, an
    /// upgrade into one, or its upgrade building is dropped from every plan.
    /// </summary>
    public sealed class Doctrine
    {
        public string Hero, Summary;
        /// <summary>Never bought or upgraded into; their upgrade buildings are skipped too.</summary>
        public HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Bought only against these factions, from this round on.</summary>
        public Dictionary<string, (string[] against, int from)> Only = new Dictionary<string, (string[], int)>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Bought only while this holds for the player (e.g. Arthur's Pikemen with a T1 buff).</summary>
        public Dictionary<string, Func<PlayerState, bool>> When = new Dictionary<string, Func<PlayerState, bool>>(StringComparer.OrdinalIgnoreCase);

        static bool BuffsT1(ItemDef i) => i != null && i.UnitMods.Any(m => m.Tier == 1);

        /// <summary>
        /// A T1 buff to hand (user, 29 Dec: when Arthur's Pikemen have a role): an owned item that buffs T1 units (Whetstone,
        /// Hexing Charm, Getafixian Potion, Big Axe), Pairing I (T1 units fight in pairs), or such an item on offer this turn.
        /// </summary>
        public static bool T1BuffAvailable(PlayerState me) =>
            me.HasFactionBuilding(1) || me.Items.Any(BuffsT1) || (me.PendingOffer?.Any(BuffsT1) ?? false)
            || (me.MerchantOffer?.Any(o => BuffsT1(o.Item)) ?? false) || (me.FrozenMerchant?.Any(o => BuffsT1(o.Item)) ?? false);
        /// <summary>Value multipliers: a unit name or a building key ("T3.5", "X:" + an extra), until a round (0 = all game).</summary>
        public List<(string key, double times, int until)> Lean = new List<(string, double, int)>();

        public bool Allowed(UnitDef u, PlayerState me, PlayerState opp, int round)
        {
            if (u == null) return true;
            string name = (u.Original ?? u).Name;
            if (Skip.Contains(name)) return false;
            if (Only.TryGetValue(name, out var o) && !(round >= o.from && opp != null && o.against.Contains(opp.Faction.Name))) return false;
            if (When.TryGetValue(name, out var c) && !(me != null && c(me))) return false;
            return true;
        }

        public bool Allows(TurnAction a, PlayerState me, PlayerState opp, int round)
        {
            switch (a.Kind)
            {
                case TurnActionKind.Buy: return Allowed(a.Unit, me, opp, round);
                case TurnActionKind.Upgrade: return Allowed(a.Unit?.Line?.Upgrade, me, opp, round);
                case TurnActionKind.BuildUpgrade: return Allowed(me.Faction.LineForTier(a.Tier)?.Upgrade, me, opp, round);
                default: return true;
            }
        }

        /// <summary>The values reshaped: skipped units (and their upgrade buildings) worth nothing, the leaned-on ones more.</summary>
        public FactionValues Apply(FactionValues v, PlayerState me, PlayerState opp, int round)
        {
            var w = v.TurnCopy();   // 30 Dec: only units and buildings change
            void Scale(Dictionary<string, Ramp> d, string key, double m)
            {
                if (d.TryGetValue(key, out var r)) d[key] = new Ramp(r.Start * m, r.End * m, r.From, r.To);
            }
            foreach (var line in me.Faction.Lines)
                foreach (var u in new[] { line.Base, line.Upgrade })
                {
                    if (u == null || Allowed(u, me, opp, round)) continue;
                    Scale(w.Units, u.Name, 0);
                    if (u.IsUpgrade) Scale(w.Buildings, "T" + u.TierLabel, 0);
                }
            foreach (var (key, times, until) in Lean)
            {
                if (until > 0 && round > until) continue;
                Scale(w.Units, key, times);
                Scale(w.Buildings, key, times);
            }
            return w;
        }

        /// <summary>A first turn under the build: the opening's allowed actions, then the rest planned with these values.</summary>
        public void PlayOpening(TurnContext turn, IReadOnlyList<string> opening, FactionValues values)
        {
            foreach (var s in opening)
            {
                var a = Openings.Decode(turn.Player.Faction, s);
                if (a != null && Allows(a, turn.Player, turn.Opponent, turn.Round)) turn.TryApply(a);
            }
            foreach (var a in ValueAI.PlanTurn(turn.Player, turn.Round, turn.Rules, values).Actions.ToList())
                if (Allows(a, turn.Player, turn.Opponent, turn.Round)) turn.TryApply(a);
        }

        public static Doctrine For(string hero) => hero != null && All.TryGetValue(hero, out var d) ? d : null;

        public static readonly Dictionary<string, Doctrine> All = new Dictionary<string, Doctrine>(StringComparer.OrdinalIgnoreCase)
        {
            // The user (29 Dec): rush Priests for a decent early game, add the Bank and/or the Recruiting Hall, then Archpriests,
            // Heavy Swordsmen and Paladins in large numbers. Spearmen and Crossbowmen are skipped (the Crossbowmen's building is
            // only built because Arthur builds in tier order); Arbelists only late, against the Elves' and Mages' T5s; Pikemen
            // (bought as Pikemen) while a T1 buff is to hand (user, later that night).
            ["Arthur"] = new Doctrine
            {
                Hero = "Arthur",
                Summary = "Priests early, then the Bank or Recruiting Hall, then Archpriests, Heavy Swordsmen and Paladins; no Spearmen or Crossbowmen; Pikemen with a T1 buff; Arbelists only late against Elves and Mages",
                Skip = { "Spearman", "Crossbowman" },
                Only = { ["Arbelist"] = (new[] { "Elves", "Mages" }, 10) },
                When = { ["Pikeman"] = T1BuffAvailable },
                Lean =
                {
                    ("Priest", 1.5, 10),
                    ("Archpriest", 1.3, 0), ("Heavy Swordsman", 1.3, 0), ("Paladin", 1.3, 0),
                    ("T3.5", 1.3, 0), ("T4.5", 1.3, 0), ("T5.5", 1.3, 0),
                    ("Pikeman", 1.3, 0), ("T1.5", 1.3, 0),   // only counts while they are allowed (else they are worth nothing)
                    ("X:Bank", 1.5, 0), ("X:Recruiting Hall", 1.5, 0),
                },
            },
        };
    }
}
