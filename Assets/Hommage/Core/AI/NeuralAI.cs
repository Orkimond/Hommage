using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.AI
{
    /// <summary>
    /// A small neural network (one hidden tanh layer) per faction. Each turn it reads the game state and outputs a multiplier
    /// for every unit, building and gold value; the exact value planner then makes the purchases. Trained by evolution
    /// strategies against the strategy league and itself (no gradients needed).
    /// </summary>
    public sealed class NeuralNet
    {
        public const int Hidden = 16;
        public int Inputs, Outputs;
        public double[] W;   // [Inputs+1 x Hidden] then [Hidden+1 x Outputs]

        public NeuralNet(int inputs, int outputs) { Inputs = inputs; Outputs = outputs; W = new double[(inputs + 1) * Hidden + (Hidden + 1) * outputs]; }
        public int Size => W.Length;
        public NeuralNet Clone() => new NeuralNet(Inputs, Outputs) { W = (double[])W.Clone() };

        public double[] Forward(double[] x)
        {
            var h = new double[Hidden];
            int k = 0;
            for (int j = 0; j < Hidden; j++)
            {
                double s = W[k++];
                for (int i = 0; i < Inputs; i++) s += W[k++] * x[i];
                h[j] = Math.Tanh(s);
            }
            var o = new double[Outputs];
            for (int j = 0; j < Outputs; j++)
            {
                double s = W[k++];
                for (int i = 0; i < Hidden; i++) s += W[k++] * h[i];
                o[j] = s;
            }
            return o;
        }
    }

    public sealed class NeuralBrain
    {
        /// <summary>Faction -> network. Outputs: units (faction order), buildings (T1.5, T2, T2.5 ...), gold.</summary>
        public Dictionary<string, NeuralNet> Nets = new Dictionary<string, NeuralNet>(StringComparer.OrdinalIgnoreCase);

        public static int InputCount => 4 + 10 + FactionValues.Features.Length + 1;

        public static List<string> OutputKeys(FactionDef f)
        {
            var keys = f.Units.Select(u => u.Name).ToList();
            foreach (var l in f.Lines)
            {
                if (l.Tier != f.Lines[0].Tier) keys.Add(FactionValues.Key(l.Tier, false));
                keys.Add(FactionValues.Key(l.Tier, true));
            }
            keys.Add("gold");
            return keys;
        }

        public static NeuralBrain Zero(GameData data)
        {
            var b = new NeuralBrain();
            foreach (var f in data.Factions) b.Nets[f.Name] = new NeuralNet(InputCount, OutputKeys(f).Count);
            return b;
        }

        public NeuralBrain Clone()
        {
            var b = new NeuralBrain();
            foreach (var kv in Nets) b.Nets[kv.Key] = kv.Value.Clone();
            return b;
        }

        public static double[] Features(PlayerState me, PlayerState opp, int round, IReadOnlyList<UnitDef> enemyArmy)
        {
            var x = new List<double> { round / 20.0, me.Gold / 40.0, me.Points / 10.0, opp.Points / 10.0 };
            foreach (var l in me.Faction.Lines) { x.Add(me.Count(l.Base) / 5.0); x.Add(me.Count(l.Upgrade) / 5.0); }
            while (x.Count < 14) x.Add(0);
            foreach (var feat in FactionValues.Features)
                x.Add(enemyArmy.Count == 0 ? 0 : enemyArmy.Count(u => FactionValues.Has(u, feat)) / (double)enemyArmy.Count);
            x.Add(enemyArmy.Count / 20.0);
            return x.ToArray();
        }

        public string ToJson()
        {
            var sb = new StringBuilder("{\n  \"_comment\": \"Neural AI weights (one hidden layer of 16, tanh). Trained by evolution strategies; see NeuralAI.cs.\",\n  \"nets\": {\n");
            var list = Nets.ToList();
            for (int i = 0; i < list.Count; i++)
                sb.Append($"    \"{list[i].Key}\": {{ \"inputs\": {list[i].Value.Inputs}, \"outputs\": {list[i].Value.Outputs}, \"w\": [")
                  .Append(string.Join(",", list[i].Value.W.Select(w => w.ToString("0.#####", CultureInfo.InvariantCulture))))
                  .Append("] }").Append(i < list.Count - 1 ? ",\n" : "\n");
            return sb.Append("  }\n}\n").ToString();
        }

        public static NeuralBrain FromJson(string json)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            var b = new NeuralBrain();
            foreach (var kv in (Dictionary<string, object>)root["nets"])
            {
                var o = (Dictionary<string, object>)kv.Value;
                var net = new NeuralNet((int)(double)o["inputs"], (int)(double)o["outputs"]);
                var w = (List<object>)o["w"];
                for (int i = 0; i < net.W.Length && i < w.Count; i++) net.W[i] = (double)w[i];
                b.Nets[kv.Key] = net;
            }
            return b;
        }
    }

    /// <summary>
    /// The neural AI. With an opening book it is the Hard AI: in round 1 it plays one of the top 3 first turns for this
    /// hero matchup (at random). In training it can practise a random opening from the full list for its hero, or a fixed one.
    /// </summary>
    public sealed class NeuralAI : IPlayerController, IItemChooser
    {
        readonly NeuralBrain brain;
        readonly ValueTable baseValues;
        readonly ValueAI itemChooser;
        public string Name { get; }

        /// <summary>Hard AI: hero matchup -> top openings.</summary>
        public OpeningBook Book;
        /// <summary>Training: hero -> every distinct opening; one is picked at random each game.</summary>
        public Dictionary<string, List<List<string>>> Practice;
        /// <summary>Evaluation: always open with this.</summary>
        public List<string> Forced;

        public NeuralAI(NeuralBrain brain, ValueTable baseValues, string name = "Neural AI")
        {
            this.brain = brain;
            this.baseValues = baseValues;
            itemChooser = new ValueAI(baseValues);
            Name = name;
        }

        public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, SeededRng rng) =>
            itemChooser.ChooseItem(me, opponent, offer, round, rng);

        List<string> OpeningFor(TurnContext turn)
        {
            if (turn.Round != 1) return null;
            if (Forced != null) return Forced;
            string mine = turn.Player.Hero?.Name, theirs = turn.Opponent.Hero?.Name;
            var options = Book?.For(mine, theirs);
            if ((options == null || options.Count == 0) && Practice != null && mine != null) Practice.TryGetValue(mine, out options);
            return options == null || options.Count == 0 ? null : options[turn.Rng.Next(options.Count)];
        }

        public void TakeTurn(TurnContext turn)
        {
            var opening = OpeningFor(turn);
            if (opening != null) { Openings.Play(turn, opening); return; }
            var f = turn.Player.Faction;
            var v = baseValues.For(f).Clone();
            if (brain.Nets.TryGetValue(f.Name, out var net))
            {
                var outs = net.Forward(NeuralBrain.Features(turn.Player, turn.Opponent, turn.Round, turn.OpponentLastArmy));
                var keys = NeuralBrain.OutputKeys(f);
                for (int i = 0; i < keys.Count && i < outs.Length; i++)
                {
                    double m = Math.Exp(Math.Max(-3, Math.Min(3, outs[i])));
                    if (keys[i] == "gold") v.Gold = new Ramp(v.Gold.Start * m, v.Gold.End * m, v.Gold.From, v.Gold.To);
                    else if (v.Units.TryGetValue(keys[i], out var r)) v.Units[keys[i]] = new Ramp(r.Start * m, r.End * m, r.From, r.To);
                    else if (v.Buildings.TryGetValue(keys[i], out var rb)) v.Buildings[keys[i]] = new Ramp(rb.Start * m, rb.End * m, rb.From, rb.To);
                }
            }
            foreach (var a in ValueAI.PlanTurn(turn.Player, turn.Round, turn.Rules, v).Actions) turn.TryApply(a);
        }
    }
}
