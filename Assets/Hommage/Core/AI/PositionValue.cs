using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.AI
{
    /// <summary>
    /// What the position judge sees (Hard AI v2, 23 Dec): both sides' faction, hero, army (unit by unit), buildings, banks,
    /// gold and items, the score and round, and a quick test fight between the two current armies.
    /// </summary>
    public sealed class PositionFeatures
    {
        readonly Dictionary<string, int> unitIndex = new Dictionary<string, int>();
        readonly Dictionary<string, int> factionIndex = new Dictionary<string, int>();
        readonly Dictionary<string, int> heroIndex = new Dictionary<string, int>();
        readonly Dictionary<string, int> itemIndex = new Dictionary<string, int>();
        readonly int perSide, varietyPerSide;
        public int Count { get; }
        /// <summary>
        /// Factions laid out after everything else (Inferno, 30 Dec): the five factions' inputs keep their places, so a judge
        /// trained before Inferno (MainCount inputs) reads exactly what it read before, and Inferno shows only in the tail.
        /// </summary>
        public static readonly HashSet<string> TailFactions = new HashSet<string> { "Inferno" };
        /// <summary>Dungeon and Fortress (1 Jan): a second tail after Inferno's, so judges trained on six factions (main part and
        /// Inferno's tail) still read their own inputs.</summary>
        public static readonly HashSet<string> Tail2Factions = new HashSet<string> { "Dungeon", "Fortress" };
        public static bool IsTail(string faction) => TailFactions.Contains(faction ?? "") || Tail2Factions.Contains(faction ?? "");
        readonly Dictionary<string, int> tail2FactionIndex = new Dictionary<string, int>(), tail2HeroIndex = new Dictionary<string, int>(),
            tail2UnitIndex = new Dictionary<string, int>();
        readonly int tail2PerSide;
        /// <summary>The main part and Inferno's tail (what judges trained on six factions read).</summary>
        public int Tail1Count { get; }
        readonly Dictionary<string, int> tailFactionIndex = new Dictionary<string, int>(), tailHeroIndex = new Dictionary<string, int>(),
            tailUnitIndex = new Dictionary<string, int>();
        readonly int tailPerSide;
        /// <summary>The economy buildings in the main inputs (a tail faction's own is read in the tail).</summary>
        readonly List<ExtraDef> mainEconomy;
        /// <summary>The inputs without the tail (what judges trained before Inferno read).</summary>
        public int MainCount { get; }
        /// <summary>A judge with this many inputs can be used: all of them, or the main part only.</summary>
        public bool Accepts(int inputs) => inputs == Count || inputs == MainCount || inputs == Tail1Count;
        public const int ProbeFights = 2;

        public PositionFeatures(GameData data)
        {
            foreach (var f in data.Factions)
            {
                bool tail = TailFactions.Contains(f.Name), tail2 = Tail2Factions.Contains(f.Name);
                var fi = tail2 ? tail2FactionIndex : tail ? tailFactionIndex : factionIndex;
                var ui = tail2 ? tail2UnitIndex : tail ? tailUnitIndex : unitIndex;
                fi[f.Name] = fi.Count;
                foreach (var u in f.Units) ui[u.Name] = ui.Count;
            }
            foreach (var h in Heroes.All)
            {
                var hi = Tail2Factions.Contains(h.Faction) ? tail2HeroIndex : TailFactions.Contains(h.Faction) ? tailHeroIndex : heroIndex;
                hi[h.Name] = hi.Count;
            }
            foreach (var i in Items.All.Concat(GraveyardUpgrades.All)) itemIndex[i.Name] = itemIndex.Count;   // 28 Dec: the Graveyard's upgrades too
            // faction, hero, units, base + upgrade buildings (T1-T5), faction buildings, banks, gold, items, army size and value
            perSide = factionIndex.Count + heroIndex.Count + unitIndex.Count + 10 + FactionBuildings.Count + 5 + 1 + itemIndex.Count + 2;
            // Variety mechanics (23 Dec), appended at the very end so judges trained before them still read their own inputs:
            // per side the extra buildings, corpses and mercenaries; then the battlefield and the rounds it has left.
            varietyPerSide = Extras.JudgeOrder.Count + 5;   // 28 Dec: + what is frozen in the Crystal Cavern
            // Economy buildings (26 Dec), appended after that: per side the building and the gold on its way.
            mainEconomy = Extras.EconomyBuildings.Where(e => !IsTail(e.Faction)).ToList();
            MainCount = 2 * perSide + 4 + 3 + 2 * varietyPerSide + Battlefields.All.Count + 1 + 2 * (mainEconomy.Count + 1);
            // the tail (only when a tail faction is in the game): faction, hero, units, Brimstone Vents level
            tailPerSide = tailFactionIndex.Count == 0 ? 0 : tailFactionIndex.Count + tailHeroIndex.Count + tailUnitIndex.Count + 2;
            Tail1Count = MainCount + 2 * tailPerSide;
            // the second tail (Dungeon and Fortress): faction, hero, units, Tunnels level, Scar Pit and its scars, economy building
            tail2PerSide = tail2FactionIndex.Count == 0 ? 0 : tail2FactionIndex.Count + tail2HeroIndex.Count + tail2UnitIndex.Count + 4;
            Count = Tail1Count + 2 * tail2PerSide;
        }

        /// <summary>Features from <paramref name="me"/>'s point of view, between rounds or in a buy phase.</summary>
        public double[] Of(PlayerState me, PlayerState opp, int round, ulong probeSeed)
        {
            var x = new double[Count];
            int o = 0;
            Side(me, x, ref o);
            Side(opp, x, ref o);
            x[o++] = round / 20.0;
            x[o++] = me.Points / 10.0;
            x[o++] = opp.Points / 10.0;
            x[o++] = (me.Points - opp.Points) / 10.0;
            // A quick test fight between the two armies as they stand (both first-side orders, no modifier).
            double win = 0, mine = 0, theirs = 0;
            var a = me.FightArmy();
            var b = opp.FightArmy();
            double va = Math.Max(1, a.Sum(u => u.Cost)), vb = Math.Max(1, b.Sum(u => u.Cost));
            for (int k = 0; k < ProbeFights; k++)
            {
                var fight = new Fight(a, b, k % 2, new SeededRng(probeSeed + (ulong)k * 7919UL), bonuses: new[] { Game.BonusFor(me), Game.BonusFor(opp) }, recordEvents: false);
                fight.Run();
                win += fight.Result.Outcome == FightOutcome.AWins ? 1 : fight.Result.Outcome == FightOutcome.Draw ? 0.5 : 0;
                mine += Left(fight.A) / va;
                theirs += Left(fight.B) / vb;
            }
            x[o++] = win / ProbeFights;
            x[o++] = mine / ProbeFights;
            x[o++] = theirs / ProbeFights;
            VarietySide(me, x, ref o);
            VarietySide(opp, x, ref o);
            var bf = me.Battlefield;
            for (int k = 0; k < Battlefields.All.Count; k++) x[o + k] = bf == Battlefields.All[k] ? 1 : 0;
            o += Battlefields.All.Count;
            x[o++] = me.BattlefieldRoundsLeft / 3.0;
            foreach (var p in new[] { me, opp })
            {
                for (int k = 0; k < mainEconomy.Count; k++) x[o + k] = p.HasExtra(mainEconomy[k].Name) ? 1 : 0;
                o += mainEconomy.Count;
                x[o++] = p.PendingGold / 20.0;   // deposits and crystals on their way, less a loan due
            }
            if (tailPerSide > 0) { Tail(me, x, ref o); Tail(opp, x, ref o); }
            if (tail2PerSide > 0) { Tail2(me, x, ref o); Tail2(opp, x, ref o); }
            return x;
        }

        static double Left(FightSide s) =>
            s.Queue.Concat(s.Deck).Where(u => u.IsAlive).Sum(u => (double)u.Def.Cost) + (s.SetAsideShield != null && s.SetAsideShield.IsAlive ? s.SetAsideShield.Def.Cost : 0);

        void VarietySide(PlayerState p, double[] x, ref int o)
        {
            for (int k = 0; k < Extras.JudgeOrder.Count; k++) x[o + k] = p.ExtraCount(Extras.JudgeOrder[k].Name);   // machines: how many (30 Dec)
            o += Extras.JudgeOrder.Count;
            x[o++] = p.Corpses / 30.0;
            int mercs = 0, mercValue = 0;
            foreach (var u in p.Army) if (u.IsMercenary) { mercs++; mercValue += u.Cost; }
            x[o++] = mercs / 3.0;
            x[o++] = mercValue / 40.0;
            x[o++] = (p.FrozenCamp?.Sum(m => (double)m.Cost) ?? 0) / 20.0;   // Crystal Cavern: frozen offers (28 Dec)
            x[o++] = (p.FrozenMerchant?.Where(f => !p.Items.Contains(f.Item)).Sum(f => (double)f.Price) ?? 0) / 20.0;
        }

        void Tail(PlayerState p, double[] x, ref int o)
        {
            if (tailFactionIndex.TryGetValue(p.Faction.Name, out int fi)) x[o + fi] = 1;
            o += tailFactionIndex.Count;
            if (p.Hero != null && tailHeroIndex.TryGetValue(p.Hero.Name, out int hi)) x[o + hi] = 1;
            o += tailHeroIndex.Count;
            foreach (var u in p.Army) if (tailUnitIndex.TryGetValue(u.Name, out int ui)) x[o + ui] += 0.25;
            o += tailUnitIndex.Count;
            x[o++] = p.VentLevel / 3.0;
            x[o++] = Extras.EconomyBuildings.Any(e => TailFactions.Contains(e.Faction ?? "") && p.HasExtra(e.Name)) ? 1 : 0;   // its economy building
        }

        void Tail2(PlayerState p, double[] x, ref int o)
        {
            if (tail2FactionIndex.TryGetValue(p.Faction.Name, out int fi)) x[o + fi] = 1;
            o += tail2FactionIndex.Count;
            if (p.Hero != null && tail2HeroIndex.TryGetValue(p.Hero.Name, out int hi)) x[o + hi] = 1;
            o += tail2HeroIndex.Count;
            foreach (var u in p.Army) if (tail2UnitIndex.TryGetValue(u.Name, out int ui)) x[o + ui] += 0.25;
            o += tail2UnitIndex.Count;
            x[o++] = p.TunnelsLevel / 2.0;
            x[o++] = p.HasExtra(Extras.ScarPit) ? 1 : 0;
            x[o++] = p.ScarCounts.Values.Sum() / 5.0;
            x[o++] = Extras.EconomyBuildings.Any(e => Tail2Factions.Contains(e.Faction ?? "") && p.HasExtra(e.Name)) ? 1 : 0;
        }

        void Side(PlayerState p, double[] x, ref int o)
        {
            if (factionIndex.TryGetValue(p.Faction.Name, out int fi)) x[o + fi] = 1;
            o += factionIndex.Count;
            if (p.Hero != null && heroIndex.TryGetValue(p.Hero.Name, out int hi)) x[o + hi] = 1;
            o += heroIndex.Count;
            foreach (var u in p.Army) if (unitIndex.TryGetValue(u.Name, out int ui)) x[o + ui] += 0.25;
            o += unitIndex.Count;
            for (int t = 1; t <= 5; t++) { x[o + t - 1] = p.HasBuilding(t) ? 1 : 0; x[o + 4 + t] = p.HasUpgradeBuilding(t) ? 1 : 0; }
            o += 10;
            for (int k = 1; k <= FactionBuildings.Count; k++) x[o + k - 1] = p.HasFactionBuilding(k) ? 1 : 0;
            o += FactionBuildings.Count;
            for (int t = 1; t <= 5; t++) x[o + t - 1] = p.Pool(t) / 4.0;
            o += 5;
            x[o++] = p.Gold / 20.0;
            foreach (var i in p.Items) if (itemIndex.TryGetValue(i.Name, out int ii)) x[o + ii] = 1;
            o += itemIndex.Count;
            x[o++] = p.Army.Count / 15.0;
            x[o++] = p.ArmyValue / 100.0;
        }
    }

    /// <summary>
    /// The position judge: a small network (one hidden tanh layer) giving the chance that the first player wins from a
    /// position. Trained by gradient descent (Adam, cross-entropy) on positions from finished games.
    /// </summary>
    public sealed class ValueNet
    {
        public int Inputs, Hidden;
        public double[] W1, B1, W2;
        public double B2;
        // feature scaling (learned from the data): x' = (x - mean) / sd
        public double[] Mean, Sd;

        public ValueNet(int inputs, int hidden, ulong seed = 1)
        {
            Inputs = inputs; Hidden = hidden;
            W1 = new double[inputs * hidden]; B1 = new double[hidden]; W2 = new double[hidden];
            Mean = new double[inputs]; Sd = Enumerable.Repeat(1.0, inputs).ToArray();
            var rng = new SeededRng(seed);
            double s = 1 / Math.Sqrt(inputs);
            for (int i = 0; i < W1.Length; i++) W1[i] = (rng.Next(20001) / 10000.0 - 1) * s;
            for (int j = 0; j < hidden; j++) W2[j] = (rng.Next(20001) / 10000.0 - 1) / Math.Sqrt(hidden);
        }

        /// <summary>The spread below which a feature counts as constant in the training data.</summary>
        public const double ConstantSd = 1e-3;
        /// <summary>Scaled inputs are kept within this many spreads of the mean.</summary>
        public const double Clip = 4;

        /// <summary>
        /// A feature scaled for the network (24 Dec). A feature that never varied in training (a unit nobody bought, an
        /// unbuilt building) has no learned weight, so it counts as 0; any other is clipped at 4 spreads. Unscaled, a unit's
        /// first appearance came through at 1000 spreads and swamped the verdict at random, so the search could never
        /// learn that a rarely-bought unit was good (the Mages' upper tiers).
        /// </summary>
        double Scale(double x, int i)
        {
            if (Sd[i] <= ConstantSd) return 0;
            double v = (x - Mean[i]) / Sd[i];
            return v > Clip ? Clip : v < -Clip ? -Clip : v;
        }

        public double Predict(double[] x)
        {
            double z = B2;
            for (int j = 0; j < Hidden; j++)
            {
                double a = B1[j];
                int row = j * Inputs;
                for (int i = 0; i < Inputs; i++) a += W1[row + i] * Scale(x[i], i);
                z += W2[j] * Math.Tanh(a);
            }
            return 1 / (1 + Math.Exp(-z));
        }

        /// <summary>Fits the network to (features, result) pairs: result 1 = won, 0 = lost, 0.5 = draw.</summary>
        public void Train(IList<double[]> xs, IList<double> ys, int epochs, double lr, ulong seed, Action<string> log, IList<double[]> valX = null, IList<double> valY = null)
        {
            int n = xs.Count;
            for (int i = 0; i < Inputs; i++)
            {
                double m = 0; for (int k = 0; k < n; k++) m += xs[k][i]; m /= n;
                double v = 0; for (int k = 0; k < n; k++) { double d = xs[k][i] - m; v += d * d; }
                Mean[i] = m; Sd[i] = Math.Max(1e-3, Math.Sqrt(v / n));
            }
            int P = W1.Length + B1.Length + W2.Length + 1;
            var mom = new double[P]; var vel = new double[P];
            double b1 = 0.9, b2 = 0.999, eps = 1e-8; long step = 0;
            var order = Enumerable.Range(0, n).ToArray();
            var rng = new SeededRng(seed);
            const int batch = 256;
            var grad = new double[P];
            var h = new double[Hidden]; var xn = new double[Inputs];
            double bestVal = double.MaxValue;
            (double[] w1, double[] b1, double[] w2, double b2) best = (null, null, null, 0);
            for (int ep = 1; ep <= epochs; ep++)
            {
                for (int i = n - 1; i > 0; i--) { int j = rng.Next(i + 1); (order[i], order[j]) = (order[j], order[i]); }
                double lossSum = 0;
                for (int start = 0; start < n; start += batch)
                {
                    Array.Clear(grad, 0, P);
                    int end = Math.Min(n, start + batch);
                    for (int bi = start; bi < end; bi++)
                    {
                        var x = xs[order[bi]]; double y = ys[order[bi]];
                        for (int i = 0; i < Inputs; i++) xn[i] = Scale(x[i], i);
                        double z = B2;
                        for (int j = 0; j < Hidden; j++)
                        {
                            double a = B1[j]; int row = j * Inputs;
                            for (int i = 0; i < Inputs; i++) a += W1[row + i] * xn[i];
                            h[j] = Math.Tanh(a); z += W2[j] * h[j];
                        }
                        double p = 1 / (1 + Math.Exp(-z));
                        lossSum += -(y * Math.Log(Math.Max(p, 1e-9)) + (1 - y) * Math.Log(Math.Max(1 - p, 1e-9)));
                        double dz = p - y;
                        int g = 0;
                        for (int j = 0; j < Hidden; j++)
                        {
                            double dh = dz * W2[j] * (1 - h[j] * h[j]);
                            int row = j * Inputs;
                            for (int i = 0; i < Inputs; i++) grad[row + i] += dh * xn[i];
                            grad[W1.Length + j] += dh;
                        }
                        g = W1.Length + Hidden;
                        for (int j = 0; j < Hidden; j++) grad[g + j] += dz * h[j];
                        grad[P - 1] += dz;
                    }
                    step++;
                    int m2 = end - start;
                    for (int k = 0; k < P; k++)
                    {
                        double gk = grad[k] / m2 + (k < W1.Length ? 1e-5 * W1[k] : 0);   // light weight decay on the first layer
                        mom[k] = b1 * mom[k] + (1 - b1) * gk;
                        vel[k] = b2 * vel[k] + (1 - b2) * gk * gk;
                        double upd = lr * (mom[k] / (1 - Math.Pow(b1, step))) / (Math.Sqrt(vel[k] / (1 - Math.Pow(b2, step))) + eps);
                        if (k < W1.Length) W1[k] -= upd;
                        else if (k < W1.Length + Hidden) B1[k - W1.Length] -= upd;
                        else if (k < P - 1) W2[k - W1.Length - Hidden] -= upd;
                        else B2 -= upd;
                    }
                }
                string val = "";
                if (valX != null && valX.Count > 0)
                {
                    double vl = 0, acc = 0;
                    for (int k = 0; k < valX.Count; k++)
                    {
                        double p = Predict(valX[k]), y = valY[k];
                        vl += -(y * Math.Log(Math.Max(p, 1e-9)) + (1 - y) * Math.Log(Math.Max(1 - p, 1e-9)));
                        if (y != 0.5) acc += (p > 0.5) == (y > 0.5) ? 1 : 0;
                    }
                    val = $", held-out loss {vl / valX.Count:0.0000}, accuracy {acc / Math.Max(1, valY.Count(t => t != 0.5)):P1}";
                    if (vl < bestVal) { bestVal = vl; best = ((double[])W1.Clone(), (double[])B1.Clone(), (double[])W2.Clone(), B2); val += " (best so far)"; }
                }
                log?.Invoke($"   epoch {ep}: loss {lossSum / n:0.0000}{val}");
            }
            if (best.w1 != null) { W1 = best.w1; B1 = best.b1; W2 = best.w2; B2 = best.b2; }   // keep the epoch that judged held-out games best
        }

        public string ToJson()
        {
            string A(double[] a) => "[" + string.Join(",", a.Select(v => v.ToString("0.######", CultureInfo.InvariantCulture))) + "]";
            return new StringBuilder("{\n  \"_comment\": \"Hard AI v2 position judge: chance to win from a position (see PositionValue.cs). Trained by HommageSim --train-value.\",\n")
                .Append($"  \"inputs\": {Inputs}, \"hidden\": {Hidden}, \"b2\": {B2.ToString("0.######", CultureInfo.InvariantCulture)},\n")
                .Append("  \"mean\": ").Append(A(Mean)).Append(",\n  \"sd\": ").Append(A(Sd)).Append(",\n")
                .Append("  \"w1\": ").Append(A(W1)).Append(",\n  \"b1\": ").Append(A(B1)).Append(",\n  \"w2\": ").Append(A(W2)).Append("\n}\n").ToString();
        }

        public static ValueNet FromJson(string json)
        {
            var o = (Dictionary<string, object>)MiniJson.Parse(json);
            double[] A(string k) => ((List<object>)o[k]).Select(v => (double)v).ToArray();
            var net = new ValueNet((int)(double)o["inputs"], (int)(double)o["hidden"]) { B2 = (double)o["b2"] };
            net.Mean = A("mean"); net.Sd = A("sd"); net.W1 = A("w1"); net.B1 = A("b1"); net.W2 = A("w2");
            return net;
        }
    }
}
