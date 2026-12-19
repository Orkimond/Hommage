using System;
using System.IO;
using System.Linq;
using Hommage.Core.Combat;
using Hommage.Core.Data;

namespace Hommage.Core.Tests
{
    /// <summary>Helpers shared by tests. Deliberately free of UnityEngine so tests also run under dotnet test.</summary>
    internal static class T
    {
        /// <summary>Ad-hoc tier-1 test unit, e.g. U("Archer", 2, 3, "Ranged").</summary>
        public static UnitDef U(string name, int attack, int health, params string[] keywords) =>
            new UnitDef(name, "Test", 1, false, 1, attack, health, keywords);

        public static UnitDef UT(string name, int tier, bool upgrade, int attack, int health, params string[] keywords) =>
            new UnitDef(name, "Test", tier, upgrade, 1, attack, health, keywords);

        /// <summary>Fight with fixed deck order (no shuffle).</summary>
        public static Fight F(UnitDef[] a, UnitDef[] b, int first = 0) => new Fight(a, b, first);

        /// <summary>Moves the top <paramref name="count"/> deck cards onto the table in the same order (deck[0] ends up at the front).</summary>
        public static void LayOut(Fight f, int side, int count = int.MaxValue)
        {
            var s = f.Sides[side];
            int n = Math.Min(count, s.Deck.Count);
            var cards = s.Deck.Take(n).ToList();
            s.Deck.RemoveRange(0, n);
            s.Queue.AddRange(cards);
        }

        public static FightUnit Find(Fight f, string name) =>
            f.Sides.SelectMany(s => s.Queue.Concat(s.Deck)).FirstOrDefault(u => u.Def.Name == name)
            ?? throw new InvalidOperationException($"{name} not on the table or in a deck");

        public static string[] QueueNames(Fight f, int side) => f.Sides[side].Queue.Select(u => u.Def.Name).ToArray();

        static GameData rulesData;

        /// <summary>
        /// FROZEN unit list (Tests/EditMode/Fixtures/units-rules.json: the confirmed round-2 stats, building = unit cost)
        /// for hand-worked rule tests, so balancing the live units.json never breaks them. Use <see cref="Data"/> only
        /// for tests about the live data or the simulator.
        /// </summary>
        public static GameData RulesData =>
            rulesData ??= GameData.FromJson(File.ReadAllText(FindFile("Assets/Hommage/Tests/EditMode/Fixtures/units-rules.json")));

        static GameData cached;

        public static GameData Data
        {
            get
            {
                if (cached != null) return cached;
                cached = GameData.FromJson(File.ReadAllText(FindFile("Assets/Hommage/Data/units.json")));
                return cached;
            }
        }

        static string FindFile(string rel)
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    string candidate = Path.Combine(dir.FullName, rel);
                    if (File.Exists(candidate)) return candidate;
                    dir = dir.Parent;
                }
            }
            throw new FileNotFoundException("Could not find " + rel);
        }
    }
}
