using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>
    /// The in-game Almanac as Markdown, one section per page (user, 31 Dec: an almanac doc kept up to date). Same sources as
    /// the app's Almanac (units.json, Heroes, Mercenaries, Items, FactionBuildings, Extras, RulesText), plus each faction's
    /// buildings. Written by the simulator: --almanac-md &lt;folder&gt;.
    /// </summary>
    public static class AlmanacMarkdown
    {
        /// <summary>(file name, Markdown) per section: the buildings every faction can build, one per faction, then Mercenaries,
        /// Items, Keywords.</summary>
        public static List<(string name, string text)> Sections(GameData data, GameRules rules = null)
        {
            rules ??= new GameRules();
            var list = new List<(string, string)>();
            int n = 1;
            string shared = SharedBuildingsPage(rules);   // 1 Jan (user): the Recruiting Hall was missing
            if (shared != null) list.Add(("00-Shared-buildings.md", shared));
            foreach (var f in data.Factions) list.Add(($"{n++:00}-{f.Name}.md", Faction(f, rules)));
            list.Add(($"{n++:00}-Mercenaries.md", MercenaryPage()));
            list.Add(($"{n++:00}-Items.md", ItemPage(rules)));
            list.Add(($"{n:00}-Keywords.md", KeywordPage()));
            return list;
        }

        static string Esc(string s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ");
        static string Kw(UnitDef u) => u.Keywords.Count == 0 ? "—" : string.Join(", ", u.Keywords);
        static string Armor(UnitDef u) => u.Armor + u.HeavyArmor > 0 ? (u.Armor + u.HeavyArmor).ToString(CultureInfo.InvariantCulture) : "—";

        static void UnitTable(StringBuilder sb, IEnumerable<(UnitDef u, string tier, string cost)> rows)
        {
            sb.Append("| Unit | Tier | Cost | Attack | Health | Armor | Keywords |\n|---|---|---|---|---|---|---|\n");
            foreach (var (u, tier, cost) in rows)
                sb.Append($"| **{Esc(u.Name)}** | {tier} | {cost} | {u.Attack} | {u.Health} | {Armor(u)} | {Esc(Kw(u))} |\n");
        }

        static string Faction(FactionDef f, GameRules rules)
        {
            var sb = new StringBuilder();
            sb.Append($"## {f.Name}\n\n");
            if (RulesText.FactionBlurb.TryGetValue(f.Name, out var blurb)) sb.Append(blurb.Replace("\n", " ") + ".\n\n");
            sb.Append("### Units\n\n");
            UnitTable(sb, f.Lines.SelectMany(l => new[]
            {
                (l.Base, l.Base.TierLabel, $"{l.Base.Cost}"),
                (l.Upgrade, l.Upgrade.TierLabel, $"{l.Upgrade.Cost} (or upgrade for {l.UpgradeCost})"),
            }));
            sb.Append("\n### Buildings\n\n| Tier | Building | Upgrade building |\n|---|---|---|\n");
            foreach (var l in f.Lines) sb.Append($"| {l.Tier} | {(l.BuildingCost > 0 ? l.BuildingCost + " gold" : "free")} | {l.UpgradeBuildingCost} gold |\n");
            sb.Append("\n| Faction building | Cost | Effect |\n|---|---|---|\n");
            for (int k = 1; k <= FactionBuildings.Count; k++)
                sb.Append($"| **{Esc(FactionBuildings.Name(f, k))}** | {FactionBuildings.Cost(rules, f, k)} gold | {Esc(Cap(FactionBuildings.Describe(f, k)))} |\n");
            var extras = Extras.All.Where(e => e.Faction == f.Name && !e.EconomyTest).ToList();
            if (extras.Count > 0)
            {
                sb.Append("\n| Other building | Cost | Effect |\n|---|---|---|\n");
                foreach (var e in extras)
                    sb.Append($"| **{Esc(e.Name)}** | {Extras.Cost(rules, e)} gold{(e.Requires != null ? ", needs " + Esc(e.Requires) : "")} | {Esc(e.Description)} |\n");
            }
            var units = f.Lines.SelectMany(l => new[] { l.Base, l.Upgrade }).ToList();
            var buyable = new HashSet<string>(units.Select(u => u.Name), StringComparer.OrdinalIgnoreCase);
            var pets = units.SelectMany(u => new[] { u.KennelUnit, u.GateUnit, u.SummonUnit }.Where(p => p != null).Select(p => (by: u.Name, pet: p)))
                .Where(x => !buyable.Contains(x.pet) && Fight.SummonDefs.ContainsKey(x.pet))
                .GroupBy(x => x.pet, StringComparer.OrdinalIgnoreCase).ToList();
            if (pets.Count > 0)
            {
                sb.Append("\n### Summoned units\n\nNever bought: Kennel and Summons units bring them. A summoned unit appears at the back of your table and fights until the fight ends. It leaves no corpse.\n\n");
                UnitTable(sb, pets.Select(g => (Fight.SummonDefs[g.Key], Fight.SummonDefs[g.Key].TierLabel, "summoned by the " + string.Join(" and the ", g.Select(x => x.by).Distinct()))));
            }
            var heroes = Heroes.For(f.Name).ToList();
            if (heroes.Count > 0)
            {
                sb.Append("\n### Heroes\n\nYou pick one when you start a game (or take a random one).\n\n| Hero | Rules |\n|---|---|\n");
                foreach (var h in heroes) sb.Append($"| **{Esc(h.Name)}** | {Esc(h.Text)} |\n");
            }
            return sb.ToString();
        }

        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1) + (s.EndsWith(".") ? "" : ".");

        /// <summary>Extra buildings with no faction (the Recruiting Hall), which the faction pages leave out; null if none.</summary>
        static string SharedBuildingsPage(GameRules rules)
        {
            var shared = Extras.All.Where(e => e.Faction == null && !e.EconomyTest).ToList();
            if (shared.Count == 0) return null;
            var sb = new StringBuilder("## Buildings every faction can build\n\n| Building | Cost | Effect |\n|---|---|---|\n");
            foreach (var e in shared)
                sb.Append($"| **{Esc(e.Name)}** | {Extras.Cost(rules, e)} gold{(e.Requires != null ? ", needs " + Esc(e.Requires) : "")} | {Esc(e.Description)} |\n");
            return sb.ToString();
        }

        static string MercenaryPage()
        {
            var sb = new StringBuilder("## Mercenaries\n\nHired at the mercenary camps (rounds 2, 10 and 18): 1 of 2 offered, optional, and it stays in your army.\n");
            foreach (var tier in Mercenaries.All.GroupBy(m => m.Tier).OrderBy(g => g.Key))
            {
                int round = tier.Key == 1 ? 2 : tier.Key == 3 ? 10 : 18;
                sb.Append($"\n### T{tier.Key}.5 mercenaries (camp in round {round})\n\n");
                UnitTable(sb, tier.Select(m => (m, m.TierLabel, $"{m.Cost}")));
            }
            return sb.ToString();
        }

        static string ItemPage(GameRules rules)
        {
            int interval = Math.Max(1, rules.ItemInterval);
            var sb = new StringBuilder($"## Items\n\nItem rounds (every {interval} rounds) offer two of that round's tier: take one. The Travelling Merchant sells three you can use, of tiers up to the next item round's. Items last the whole game.\n");
            foreach (var tier in Items.Pool.GroupBy(i => i.Tier).OrderBy(t => t.Key))
            {
                sb.Append($"\n### Tier {tier.Key} items (item round {tier.Key * interval}, merchant {Merchant.BasePrice(rules, tier.Key)} gold)\n\n| Item | Effect |\n|---|---|\n");
                foreach (var it in tier.OrderBy(i => i.Name))
                    sb.Append($"| **{Esc(it.Name)}** | {Esc(it.Description)}{(it.ExcludedFaction != null ? $" (never offered to the {it.ExcludedFaction})" : "")} |\n");
            }
            sb.Append("\n### Graveyard upgrades\n\nUndead: bought with corpses, one of each.\n\n| Upgrade | Corpses | Effect |\n|---|---|---|\n");
            foreach (var g in GraveyardUpgrades.All) sb.Append($"| **{Esc(g.Name)}** | {g.Corpses} | {Esc(g.Description)} |\n");
            return sb.ToString();
        }

        static string KeywordPage()
        {
            var sb = new StringBuilder("## Keywords and statuses\n\n### Keywords\n\n");
            foreach (var text in RulesText.KeywordText.Values.OrderBy(v => v, StringComparer.Ordinal))
                sb.Append("- " + RulesText.BoldHead(text, "**", "**") + "\n");
            sb.Append("\n### Statuses\n\nBuffs and debuffs a unit carries for its next hit or turn; they stack up to 9.\n\n");
            foreach (var kind in RulesText.StatusKinds) sb.Append("- " + RulesText.BoldHead(RulesText.StatusRule(kind, "X"), "**", "**") + "\n");
            sb.Append("\n### Pairs and triples\n\nThe Pairing buildings make copies of a tier's units fight stacked as a pair (Horde units as a triple): hits land on the top unit and spill into the ones below, and every unit in the stack attacks when it acts.\n");
            return sb.ToString();
        }
    }
}
