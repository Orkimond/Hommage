using System;
using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;

namespace Hommage.Core.Sim
{
    /// <summary>
    /// Everything the M4 report shows, accumulated game by game. Fight scores count a win as 1 and a draw as 0.5.
    /// </summary>
    public sealed class BatchStats
    {
        public sealed class MatchupStat
        {
            public string A, B;
            public int Games, WinsA, WinsB, RoundLimitDraws;
            public long Rounds, Fights, FightActivations;
            public int MinRounds = int.MaxValue, MaxRounds;
        }

        public sealed class FactionStat
        {
            public string Name;
            public int Games, GamesVsOthers, WinsVsOthers;
            public int Fights, FightWins, FightDraws;
            public int FightsFirst, FightsFirstDecisive, FightsFirstWon;
            public long Rounds;
        }

        public sealed class RoundPoint
        {
            public int Samples;
            public long Gold, ArmyValue, ArmySize, Points;
        }

        public sealed class BuildingStat
        {
            public string Faction, Key, Name;
            public int Tier;
            public bool Upgrade;
            public int Games, Built;
            public long BuiltRoundSum;
            /// <summary>Bucket label → (games, games won).</summary>
            public Dictionary<string, int[]> ByRound = new Dictionary<string, int[]>();
        }

        public sealed class UnitStat
        {
            public UnitDef Def;
            public int GamesOfFaction, GamesAcquired;
            public long AcquiredRoundSum;
            public int Bought, UpgradedInto;
            public long Fielded, Survived, Kills, Damage, DamageTaken, Healing, Revives;
            public double FieldedFightScore;
            /// <summary>Fights 1–3 after the unit first joins the army, and the up-to-3 fights before.</summary>
            public double AfterScore, BeforeScore;
            public int AfterFights, BeforeFights;
        }

        /// <summary>A unit's performance against one opponent faction.</summary>
        public sealed class UnitVsStat
        {
            public UnitDef Def;
            public string Opponent;
            public long Fielded, Damage, DamageTaken, Healing, Kills, Survived;
            public double FieldedFightScore;
        }

        /// <summary>Per (unit, opponent faction) performance, for matchup-specific balancing.</summary>
        public List<UnitVsStat> UnitsVs { get; } = new List<UnitVsStat>();
        readonly Dictionary<(UnitDef, string), UnitVsStat> unitVsIndex = new Dictionary<(UnitDef, string), UnitVsStat>();

        UnitVsStat Vs(UnitDef def, string opponent)
        {
            def = def.Original;
            if (!unitVsIndex.TryGetValue((def, opponent), out var s))
            {
                s = new UnitVsStat { Def = def, Opponent = opponent };
                unitVsIndex[(def, opponent)] = s;
                UnitsVs.Add(s);
            }
            return s;
        }

        public static readonly string[] RoundBuckets = { "1–3", "4–5", "6–7", "8–9", "10–11", "12–14", "15+", "never" };

        public BatchConfig Config { get; }
        public int Games { get; private set; }
        public bool Cancelled { get; internal set; }
        public long Fights { get; private set; }
        public long FightsDecisive { get; private set; }
        public long FightsWonByFirst { get; private set; }
        public Dictionary<FightEndReason, long> FightEnds { get; } = new Dictionary<FightEndReason, long>();
        public Dictionary<GameEndReason, int> GameEnds { get; } = new Dictionary<GameEndReason, int>();
        public List<MatchupStat> Matchups { get; } = new List<MatchupStat>();
        public Dictionary<string, FactionStat> Factions { get; } = new Dictionary<string, FactionStat>();
        /// <summary>Faction → per-round averages (index = round).</summary>
        public Dictionary<string, List<RoundPoint>> Curves { get; } = new Dictionary<string, List<RoundPoint>>();
        public List<BuildingStat> Buildings { get; } = new List<BuildingStat>();
        public List<UnitStat> Units { get; } = new List<UnitStat>();
        /// <summary>Mercenaries' fight stats (kept apart from the faction units).</summary>
        public List<UnitStat> Mercenaries { get; } = new List<UnitStat>();
        public IReadOnlyList<string> FactionNames { get; }

        readonly Dictionary<(string, string), MatchupStat> matchupIndex = new Dictionary<(string, string), MatchupStat>();
        readonly Dictionary<(string, string), BuildingStat> buildingIndex = new Dictionary<(string, string), BuildingStat>();
        readonly Dictionary<UnitDef, UnitStat> unitIndex = new Dictionary<UnitDef, UnitStat>();

        internal BatchStats(GameData data, BatchConfig config)
        {
            Config = config;
            FactionNames = data.Factions.Select(f => f.Name).ToList();
            foreach (var f in data.Factions)
            {
                Factions[f.Name] = new FactionStat { Name = f.Name };
                Curves[f.Name] = new List<RoundPoint>();
                foreach (var line in f.Lines)
                {
                    if (line.Tier != f.Lines[0].Tier) AddBuilding(f, line, false);
                    AddBuilding(f, line, true);
                    if (line == f.Lines[f.Lines.Count - 1])
                        for (int k = 1; k <= FactionBuildings.Count; k++)
                        {
                            var fb = new BuildingStat { Faction = f.Name, Tier = 0, Key = FactionBuildings.Key(k), Name = FactionBuildings.Name(f, k) };
                            foreach (var bucket in RoundBuckets) fb.ByRound[bucket] = new int[2];
                            buildingIndex[(f.Name, fb.Key)] = fb;
                            Buildings.Add(fb);
                        }
                    foreach (var u in new[] { line.Base, line.Upgrade })
                    {
                        var us = new UnitStat { Def = u };
                        unitIndex[u] = us;
                        Units.Add(us);
                    }
                }
            }
            foreach (var m in Economy.Mercenaries.All)   // mercenaries: fight stats only (they have no line, bank or building)
            {
                var us = new UnitStat { Def = m };
                unitIndex[m] = us;
                Mercenaries.Add(us);
            }
            foreach (var (a, b) in config.Pairings)
            {
                var key = (a.Name, b.Name);
                if (matchupIndex.ContainsKey(key)) continue;
                var m = new MatchupStat { A = a.Name, B = b.Name };
                matchupIndex[key] = m;
                Matchups.Add(m);
            }
        }

        void AddBuilding(FactionDef f, UnitLine line, bool upgrade)
        {
            var b = new BuildingStat
            {
                Faction = f.Name, Tier = line.Tier, Upgrade = upgrade,
                Key = upgrade ? $"T{line.Tier}.5" : $"T{line.Tier}",
                Name = upgrade ? line.Upgrade.Name : line.Base.Name,
            };
            foreach (var bucket in RoundBuckets) b.ByRound[bucket] = new int[2];
            buildingIndex[(f.Name, b.Key)] = b;
            Buildings.Add(b);
        }

        public static string Bucket(int round)
        {
            if (round <= 0) return "never";
            if (round <= 3) return "1–3";
            if (round <= 5) return "4–5";
            if (round <= 7) return "6–7";
            if (round <= 9) return "8–9";
            if (round <= 11) return "10–11";
            if (round <= 14) return "12–14";
            return "15+";
        }

        /// <summary>Score for side <paramref name="side"/>: 1 win, 0.5 draw, 0 loss.</summary>
        public static double FightScore(FightResult r, int side)
        {
            if (r.Outcome == FightOutcome.Draw) return 0.5;
            return (r.Outcome == FightOutcome.AWins) == (side == 0) ? 1 : 0;
        }

        /// <summary>Heroes: games and wins against other factions, per faction and hero.</summary>
        public sealed class HeroStat { public string Faction, Hero; public int Games, Wins; }
        /// <summary>Items (vs other factions): when offered, win rate if taken vs if the other item was taken. Picks are random, so the gap is a crude item effect.</summary>
        public sealed class ItemStat { public string Faction, Item; public int Tier, Offered, Picked, PickedWins, Passed, PassedWins; }
        public List<HeroStat> Heroes { get; } = new List<HeroStat>();
        public List<ItemStat> ItemStats { get; } = new List<ItemStat>();
        readonly Dictionary<(string, string), HeroStat> heroIndex = new Dictionary<(string, string), HeroStat>();
        /// <summary>Each hero against each opposing faction (Faction field = the opponent): spots heroes with lopsided matchups.</summary>
        public List<HeroStat> HeroesVs { get; } = new List<HeroStat>();
        readonly Dictionary<(string, string), HeroStat> heroVsIndex = new Dictionary<(string, string), HeroStat>();
        /// <summary>Each hero against each opposing hero (Faction field = the opposing hero; other factions only).</summary>
        public List<HeroStat> HeroesVsHeroes { get; } = new List<HeroStat>();
        readonly Dictionary<(string, string), HeroStat> heroVsHeroIndex = new Dictionary<(string, string), HeroStat>();
        readonly Dictionary<(string, string), ItemStat> itemIndex = new Dictionary<(string, string), ItemStat>();

        void AddHeroesAndItems(Game g)
        {
            for (int i = 0; i < 2; i++)
            {
                var p = g.Players[i];
                if (p.Faction.Name == g.Players[1 - i].Faction.Name) continue;   // mirrors say nothing
                int win = g.Winner == i ? 1 : 0;
                if (p.Hero != null)
                {
                    var key = (p.Faction.Name, p.Hero.Name);
                    if (!heroIndex.TryGetValue(key, out var h)) { heroIndex[key] = h = new HeroStat { Faction = key.Item1, Hero = key.Item2 }; Heroes.Add(h); }
                    h.Games++;
                    h.Wins += win;
                    var vk = (p.Hero.Name, g.Players[1 - i].Faction.Name);
                    if (!heroVsIndex.TryGetValue(vk, out var hv)) { heroVsIndex[vk] = hv = new HeroStat { Hero = vk.Item1, Faction = vk.Item2 }; HeroesVs.Add(hv); }
                    hv.Games++;
                    hv.Wins += win;
                    var foe = g.Players[1 - i].Hero;
                    if (foe != null)
                    {
                        var hk = (p.Hero.Name, foe.Name);
                        if (!heroVsHeroIndex.TryGetValue(hk, out var hh)) { heroVsHeroIndex[hk] = hh = new HeroStat { Hero = hk.Item1, Faction = hk.Item2 }; HeroesVsHeroes.Add(hh); }
                        hh.Games++;
                        hh.Wins += win;
                    }
                }
                foreach (var pick in p.ItemHistory)
                    foreach (var item in pick.Offered.Distinct())
                        foreach (var f in new[] { "All", p.Faction.Name })
                        {
                            var key = (f, item.Name);
                            if (!itemIndex.TryGetValue(key, out var s)) { itemIndex[key] = s = new ItemStat { Faction = f, Item = item.Name, Tier = item.Tier }; ItemStats.Add(s); }
                            s.Offered++;
                            if (pick.Picked == item) { s.Picked++; s.PickedWins += win; }
                            else { s.Passed++; s.PassedWins += win; }
                        }
            }
        }

        /// <summary>
        /// Variety mechanics (23 Dec), vs other factions: how often each mercenary, merchant item, extra building, potion and
        /// corpse purchase is offered and taken, and the game win rate with and without it; battlefields by fight score.
        /// </summary>
        public sealed class VarietyStat
        {
            public string Kind, Faction, Name;
            public int Offered, Taken, GamesTaken, WinsTaken;
            public double Fights, FightScore, Amount;
        }
        public List<VarietyStat> Variety { get; } = new List<VarietyStat>();
        readonly Dictionary<(string, string, string), VarietyStat> varietyIndex = new Dictionary<(string, string, string), VarietyStat>();
        /// <summary>Games and wins per faction vs other factions (for "win rate without").</summary>
        public Dictionary<string, int[]> VarietyGames { get; } = new Dictionary<string, int[]>();

        VarietyStat V(string kind, string faction, string name)
        {
            var key = (kind, faction, name);
            if (!varietyIndex.TryGetValue(key, out var v)) { varietyIndex[key] = v = new VarietyStat { Kind = kind, Faction = faction, Name = name }; Variety.Add(v); }
            return v;
        }

        void AddVariety(Game g)
        {
            if (!(g.Rules.UseEvents || g.Rules.UseBattlefields || g.Rules.UseExtraBuildings || g.Rules.UseEconomyBuildings)) return;
            for (int i = 0; i < 2; i++)
            {
                var p = g.Players[i];
                if (p.Faction.Name == g.Players[1 - i].Faction.Name) continue;
                int win = g.Winner == i ? 1 : 0;
                var fs = new[] { "All", p.Faction.Name };
                foreach (var f in fs)
                {
                    if (!VarietyGames.TryGetValue(f, out var gw)) VarietyGames[f] = gw = new int[2];
                    gw[0]++; gw[1] += win;
                }
                var taken = new HashSet<(string, string)>();
                if (p.StrategyNote != null)   // the Expert's game plan (29 Dec)
                {
                    foreach (var f in fs) V("strategy", f, p.StrategyNote).Taken++;
                    taken.Add(("strategy", p.StrategyNote));
                    if (p.Hero != null)   // and per hero (29 Dec: how Arthur's own build does)
                    {
                        string hk = p.Hero.Name + ": " + p.StrategyNote;
                        foreach (var f in fs) V("strategy", f, hk).Taken++;
                        taken.Add(("strategy", hk));
                    }
                }
                foreach (var r in g.History)
                {
                    foreach (var f in fs)
                    {
                        if (r.CampOffers[i] != null) foreach (var m in r.CampOffers[i]) V("mercenary", f, m.Name).Offered++;
                        if (r.MerchantOffers[i] != null) foreach (var o in r.MerchantOffers[i]) V("merchant", f, o.Item.Name).Offered++;
                        if (r.Modifier != null && r.Event == RoundEvent.None && !r.Modifier.StartsWith("Item round"))
                        {
                            // daily modifiers (27 Dec): how often, the fight that round, and the T1 value the player had before it
                            var md = V("modifier", f, r.Modifier);
                            md.Offered++;
                            md.Fights++;
                            var mr = r.FightResult;
                            md.FightScore += mr.Outcome == FightOutcome.Draw ? 0.5 : (mr.Outcome == FightOutcome.AWins) == (i == 0) ? 1 : 0;
                            var prev = g.History.FirstOrDefault(x => x.Round == r.Round - 1);
                            if (prev?.Armies[i] != null) md.Amount += prev.Armies[i].Where(u => u.Tier == 1 && u.Faction == p.Faction.Name).Sum(u => u.Cost);
                        }
                        if (r.Battlefield != null)
                        {
                            var b = V("battlefield", f, r.Battlefield);
                            b.Fights++;
                            var res = r.FightResult;
                            b.FightScore += res.Outcome == FightOutcome.Draw ? 0.5 : (res.Outcome == FightOutcome.AWins) == (i == 0) ? 1 : 0;
                        }
                    }
                    if (r.Modifier != null && r.Event == RoundEvent.None && !r.Modifier.StartsWith("Item round")) taken.Add(("modifier", r.Modifier));
                    foreach (var a in r.Actions[i])
                    {
                        (string kind, string name) k;
                        switch (a.Kind)
                        {
                            case TurnActionKind.Hire: k = ("mercenary", a.Unit.Name); break;
                            case TurnActionKind.BuyItem: k = ("merchant", a.Item.Name); break;
                            case TurnActionKind.BuildExtra: k = (Extras.Named(a.Extra).Potion ? "potion" : "extra", a.Extra); break;
                            case TurnActionKind.CorpseBuy: case TurnActionKind.CorpseUpgrade: k = ("corpses", a.Unit.Name); break;
                            case TurnActionKind.Sell: k = ("sold", a.Unit.Name); break;
                            case TurnActionKind.Loan: k = ("economy", "loan"); break;
                            case TurnActionKind.Deposit: k = ("economy", "deposit"); break;
                            case TurnActionKind.Invest: k = ("economy", "crystal"); break;
                            case TurnActionKind.GuildHire: k = ("guild", a.Unit.Name); break;
                            case TurnActionKind.GraveUpgrade: k = ("graveyard", a.Item.Name); break;
                            default: continue;
                        }
                        foreach (var f in fs) V(k.kind, f, k.name).Taken++;
                        taken.Add(k);
                    }
                }
                foreach (var k in taken)
                    foreach (var f in fs) { var v = V(k.Item1, f, k.Item2); v.GamesTaken++; v.WinsTaken += win; }
            }
        }

        public void Add(Game g)
        {
            AddHeroesAndItems(g);
            AddVariety(g);
            Games++;
            GameEnds[g.EndReason] = GameEnds.TryGetValue(g.EndReason, out int ge) ? ge + 1 : 1;
            string fa = g.Players[0].Faction.Name, fb = g.Players[1].Faction.Name;

            // Matchup
            if (!matchupIndex.TryGetValue((fa, fb), out var m))
            {
                m = new MatchupStat { A = fa, B = fb };
                matchupIndex[(fa, fb)] = m;
                Matchups.Add(m);
            }
            m.Games++;
            if (g.Winner == 0) m.WinsA++;
            else if (g.Winner == 1) m.WinsB++;
            else m.RoundLimitDraws++;
            m.Rounds += g.Round;
            m.MinRounds = Math.Min(m.MinRounds, g.Round);
            m.MaxRounds = Math.Max(m.MaxRounds, g.Round);

            for (int i = 0; i < 2; i++)
            {
                var p = g.Players[i];
                var fs = Factions[p.Faction.Name];
                fs.Games++;
                fs.Rounds += g.Round;
                if (fa != fb)
                {
                    fs.GamesVsOthers++;
                    if (g.Winner == i) fs.WinsVsOthers++;
                }
                AddBuildings(g, i);
                AddUnits(g, i);
            }

            // Rounds and fights
            foreach (var r in g.History)
            {
                Fights++;
                m.Fights++;
                m.FightActivations += r.FightResult.Activations;
                FightEnds[r.FightResult.Reason] = FightEnds.TryGetValue(r.FightResult.Reason, out long fe) ? fe + 1 : 1;
                bool decisive = r.FightResult.Outcome != FightOutcome.Draw;
                bool firstWon = FightScore(r.FightResult, r.FirstSide) == 1;
                if (decisive) { FightsDecisive++; if (firstWon) FightsWonByFirst++; }

                for (int i = 0; i < 2; i++)
                {
                    var fs = Factions[g.Players[i].Faction.Name];
                    double score = FightScore(r.FightResult, i);
                    fs.Fights++;
                    if (score == 1) fs.FightWins++;
                    else if (score == 0.5) fs.FightDraws++;
                    if (r.FirstSide == i)
                    {
                        fs.FightsFirst++;
                        if (decisive) { fs.FightsFirstDecisive++; if (score == 1) fs.FightsFirstWon++; }
                    }

                    var curve = Curves[g.Players[i].Faction.Name];
                    while (curve.Count <= r.Round) curve.Add(new RoundPoint());
                    var pt = curve[r.Round];
                    pt.Samples++;
                    pt.Gold += r.GoldAfterTurn[i];
                    pt.ArmyValue += r.Armies[i].Sum(u => u.Cost);
                    pt.ArmySize += r.Armies[i].Count;
                    pt.Points += r.PointsAfter[i];
                }

                if (r.Fight != null) AddFightUnits(r, fa, fb);
            }
        }

        void AddBuildings(Game g, int i)
        {
            var p = g.Players[i];
            for (int k = 1; k <= FactionBuildings.Count; k++)
            {
                if (!buildingIndex.TryGetValue((p.Faction.Name, FactionBuildings.Key(k)), out var fb)) continue;
                int r = p.FactionBuiltRound(k);
                fb.Games++;
                if (r > 0) { fb.Built++; fb.BuiltRoundSum += r; }
                var c = fb.ByRound[Bucket(r)];
                c[0]++;
                if (g.Winner == i) c[1]++;
            }
            foreach (var line in p.Faction.Lines)
            {
                for (int up = 0; up < 2; up++)
                {
                    string key = up == 1 ? $"T{line.Tier}.5" : $"T{line.Tier}";
                    if (!buildingIndex.TryGetValue((p.Faction.Name, key), out var b)) continue;
                    int round = up == 1 ? p.UpgradeBuiltRound(line.Tier) : p.BuiltRound(line.Tier);
                    b.Games++;
                    if (round > 0) { b.Built++; b.BuiltRoundSum += round; }
                    var cell = b.ByRound[Bucket(round)];
                    cell[0]++;
                    if (g.Winner == i) cell[1]++;
                }
            }
        }

        void AddUnits(Game g, int i)
        {
            var p = g.Players[i];
            var firstRound = new Dictionary<UnitDef, int>();
            foreach (var r in g.History)
            {
                foreach (var a in r.Actions[i])
                {
                    if (a.Kind == TurnActionKind.Buy) Stat(a.Unit).Bought++;
                    else if (a.Kind == TurnActionKind.Upgrade) Stat(a.Unit.Line.Upgrade).UpgradedInto++;
                }
                foreach (var u in r.Armies[i].Distinct())
                    if (!firstRound.ContainsKey(u)) firstRound[u] = r.Round;
            }

            foreach (var line in p.Faction.Lines)
                foreach (var u in new[] { line.Base, line.Upgrade })
                {
                    var us = Stat(u);
                    us.GamesOfFaction++;
                    if (!firstRound.TryGetValue(u, out int fr)) continue;
                    us.GamesAcquired++;
                    us.AcquiredRoundSum += fr;
                    // History index = round - 1.
                    for (int k = 0; k < 3 && fr - 1 + k < g.History.Count; k++)
                    {
                        us.AfterScore += FightScore(g.History[fr - 1 + k].FightResult, i);
                        us.AfterFights++;
                    }
                    for (int k = 1; k <= 3 && fr - 1 - k >= 0; k++)
                    {
                        us.BeforeScore += FightScore(g.History[fr - 1 - k].FightResult, i);
                        us.BeforeFights++;
                    }
                }
        }

        readonly UnitStat discard = new UnitStat();

        /// <summary>A unit's stats: faction units and mercenaries (registered up front); anything else (Workshop machines) goes nowhere.</summary>
        UnitStat Stat(UnitDef d)
        {
            if (d != null && unitIndex.TryGetValue(d.Original ?? d, out var s)) return s;
            return discard;
        }

        void AddFightUnits(RoundRecord r, string factionA, string factionB)
        {
            var fight = r.Fight;
            string Opp(int side) => side == 0 ? factionB : factionA;
            for (int side = 0; side < 2; side++)
            {
                double score = FightScore(r.FightResult, side);
                foreach (var u in r.Armies[side])
                {
                    var us = Stat(u);
                    us.Fielded++;
                    us.FieldedFightScore += score;
                    var vs = Vs(u, Opp(side));
                    vs.Fielded++;
                    vs.FieldedFightScore += score;
                }
                foreach (var survivor in fight.Survivors(side))
                {
                    Stat(survivor.Def.Original).Survived++;
                    Vs(survivor.Def, Opp(side)).Survived++;
                }
            }

            FightUnit lastHitter = null;
            foreach (var e in fight.Events)
            {
                switch (e.Type)
                {
                    case FightEventType.Attack:
                    case FightEventType.Cleave:
                    case FightEventType.SpearStrike:
                    case FightEventType.PairSpill:
                        int overkill = Math.Max(0, -e.HealthAfter);
                        long effective = Math.Max(0, e.Amount - overkill);
                        Stat(e.Actor.Def.Original).Damage += effective;
                        Stat(e.Target.Def.Original).DamageTaken += effective;
                        Vs(e.Actor.Def, Opp(e.Actor.Side)).Damage += effective;
                        Vs(e.Target.Def, Opp(e.Target.Side)).DamageTaken += effective;
                        lastHitter = e.Actor;
                        break;
                    case FightEventType.Heal:
                    case FightEventType.Revived:
                        if (e.Actor.Def.Faction == "Machine") break;   // the First Aid Tent
                        Stat(e.Actor.Def.Original).Healing += e.Amount;
                        if (e.Type == FightEventType.Revived) Stat(e.Actor.Def.Original).Revives++;
                        Vs(e.Actor.Def, Opp(e.Actor.Side)).Healing += e.Amount;
                        break;
                    case FightEventType.Death:
                        if (lastHitter != null)
                        {
                            Stat(lastHitter.Def.Original).Kills++;
                            Vs(lastHitter.Def, Opp(lastHitter.Side)).Kills++;
                        }
                        break;
                }
            }
        }
    }
}
