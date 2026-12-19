using System.Collections.Generic;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using NUnit.Framework;

namespace Hommage.Core.Tests
{
    public class LeagueTests
    {
        [Test]
        public void EachGamePicksAMember_AndGamesFinish()
        {
            var a = ValueTable.Default(T.RulesData);
            var members = new List<(string, System.Func<IPlayerController>)> { ("Trivial", () => new TrivialAI()), ("Value", () => new ValueAI(a)) };
            var seen = new HashSet<string>();
            for (ulong s = 1; s <= 12; s++)
            {
                var league = new LeagueAI(members);
                var g = new Game(T.RulesData.Faction("Humans"), T.RulesData.Faction("Elves"), league, new TrivialAI(), GameRules.Simulation(), new SeededRng(s)).Run();
                Assert.That(g.EndReason, Is.EqualTo(GameEndReason.PointsReached));
                seen.Add(league.CurrentMember);
            }
            Assert.That(seen.Count, Is.EqualTo(2), "both members get picked across games");
        }
    }
}