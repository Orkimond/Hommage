using System;
using System.Collections.Generic;
using Hommage.Core.Economy;

namespace Hommage.Core.AI
{
    /// <summary>
    /// A frozen "league" of opponents: each game, one member is picked at random (from the game's seed) and plays the
    /// whole game. Tuning units against the league stops balance chasing a single AI's current best strategy.
    /// </summary>
    public sealed class LeagueAI : IPlayerController, IItemChooser
    {
        public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, Sim.SeededRng rng) =>
            current is IItemChooser c ? c.ChooseItem(me, opponent, offer, round, rng) : rng.Next(offer.Count);

        readonly IReadOnlyList<(string name, Func<IPlayerController> make)> members;
        IPlayerController current;
        int lastRound = int.MaxValue;

        public LeagueAI(IReadOnlyList<(string name, Func<IPlayerController> make)> members)
        {
            if (members == null || members.Count == 0) throw new ArgumentException("League needs at least one member");
            this.members = members;
        }

        public string Name => current == null ? "League" : "League: " + current.Name;
        public string CurrentMember { get; private set; }

        public void TakeTurn(TurnContext turn)
        {
            if (current == null || turn.Round <= lastRound)
            {
                var m = members[turn.Rng.Next(members.Count)];
                current = m.make();
                CurrentMember = m.name;
            }
            lastRound = turn.Round;
            current.TakeTurn(turn);
        }
    }
}
