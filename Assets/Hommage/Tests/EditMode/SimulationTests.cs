using System.Collections.Generic;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    /// <summary>Whole fights with real unit data: determinism and robustness.</summary>
    public class SimulationTests
    {
        static List<UnitDef> FullArmy(string faction) => T.Data.Faction(faction).Units.ToList();

        [Test]
        public void SameSeedReplaysIdentically()
        {
            string Run(ulong seed) =>
                new Fight(FullArmy("Humans"), FullArmy("Orcs"), 0, new SeededRng(seed)).Let(f => { f.Run(); return f.LogText(); });

            Assert.That(Run(42), Is.EqualTo(Run(42)));
        }

        [Test]
        public void RngIsStableAcrossPlatforms()
        {
            // Pinned values: if these change, old seeds no longer replay.
            var rng = new SeededRng(1);
            Assert.That(rng.NextULong(), Is.EqualTo(0x910A2DEC89025CC1UL));
            Assert.That(new SeededRng(7).Range(1, 6), Is.InRange(1, 6));
        }

        [Test]
        public void ThousandsOfRandomFightsAllFinishCleanly()
        {
            var rng = new SeededRng(2026);
            var factions = T.Data.Factions;
            var reasons = new Dictionary<FightEndReason, int>();
            int fights = 0;
            foreach (var fa in factions)
            foreach (var fb in factions)
            for (int i = 0; i < 300; i++)
            {
                var a = RandomArmy(fa, rng);
                var b = RandomArmy(fb, rng);
                var f = new Fight(a, b, rng.Next(2), rng);
                var r = f.Run();
                fights++;
                Assert.That(r.Reason, Is.Not.EqualTo(FightEndReason.ActivationCap), $"{fa} vs {fb} #{i} hit the cap");
                Assert.That(r.PointsA + r.PointsB, Is.EqualTo(r.Outcome == FightOutcome.Draw ? 0 : 1), "one point for a win, none for a draw");
                Assert.That(f.A.Queue.Concat(f.B.Queue).All(u => u.Health > 0 && u.IsAlive), Is.True);
                reasons[r.Reason] = reasons.TryGetValue(r.Reason, out int c) ? c + 1 : 1;
            }
            NUnit.Framework.TestContext.Out.WriteLine($"{fights} fights: " + string.Join(", ", reasons.Select(kv => $"{kv.Key}={kv.Value}")));
        }

        [Test]
        public void SampleFightLog()
        {
            var f = new Fight(FullArmy("Elves"), FullArmy("Orcs"), 0, new SeededRng(7));
            f.Run();
            string log = f.LogText();
            Assert.That(log, Does.Contain("Fight over"));
            NUnit.Framework.TestContext.Out.WriteLine(log);
        }

        static List<UnitDef> RandomArmy(FactionDef faction, SeededRng rng)
        {
            var units = faction.Units.ToList();
            int n = rng.Range(1, 14);
            var army = new List<UnitDef>();
            for (int i = 0; i < n; i++) army.Add(units[rng.Next(units.Count)]);
            return army;
        }
    }

    internal static class FunctionalExtensions
    {
        public static TResult Let<T, TResult>(this T value, System.Func<T, TResult> f) => f(value);
    }
}
