using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class NeuralAndGrandTests
    {
        [Test]
        public void ZeroNetworkPlaysLikeTheValueAIWithoutExploration()
        {
            var table = ValueTable.Default(T.RulesData);
            foreach (var fv in table.Factions.Values) fv.Explore = 0;
            var brain = NeuralBrain.Zero(T.RulesData);
            string Play(IPlayerController a) => new Game(T.RulesData.Faction("Elves"), T.RulesData.Faction("Orcs"), a, new TrivialAI(), new GameRules(), new SeededRng(5)).Run().LogText().Split(new[] { '\n' }, 2)[1];   // skip the header (AI names)
            Assert.That(Play(new NeuralAI(brain, table)), Is.EqualTo(Play(new ValueAI(table))));
        }

        [Test]
        public void NeuralBrainJsonRoundTrips_AndRandomWeightsPlayLegally()
        {
            var brain = NeuralBrain.Zero(T.RulesData);
            var rng = new SeededRng(3);
            foreach (var net in brain.Nets.Values) for (int i = 0; i < net.W.Length; i++) net.W[i] = GrandTraining.Gauss(rng) * 0.3;
            var back = NeuralBrain.FromJson(brain.ToJson());
            Assert.That(back.Nets["Humans"].W[17], Is.EqualTo(brain.Nets["Humans"].W[17]).Within(1e-4));
            var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Elves"), new NeuralAI(brain, ValueTable.Default(T.RulesData)), new TrivialAI(), GameRules.Simulation(), new SeededRng(2)).Run();
            Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
        }

        [Test]
        public void ArchetypesDiffer_AndPayoffIsComplementary()
        {
            var d = T.RulesData;
            var rng = new SeededRng(1);
            var rush = GrandTraining.Archetype(d, ValueTable.Default(d), "rush", rng);
            var swarm = GrandTraining.Archetype(d, ValueTable.Default(d), "swarm", rng);
            Assert.That(rush.For("Humans").Buildings["T5"].Start, Is.GreaterThan(swarm.For("Humans").Buildings["T5"].Start));
            var members = new List<GrandTraining.Member>
            {
                new GrandTraining.Member { Name = "a", Style = "rush", Make = () => new ValueAI(rush) },
                new GrandTraining.Member { Name = "b", Style = "swarm", Make = () => new ValueAI(swarm) },
                new GrandTraining.Member { Name = "t", Style = "trivial", Make = () => new TrivialAI() },
            };
            var prints = new Dictionary<string, GrandTraining.Fingerprint>();
            var p = GrandTraining.Payoff(d, members, 1, 4, prints);
            Assert.That(p[0, 1] + p[1, 0], Is.EqualTo(1).Within(1e-9));
            Assert.That(prints.Count, Is.EqualTo(9));
        }
    }
}