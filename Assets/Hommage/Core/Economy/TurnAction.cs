using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    public enum TurnActionKind { Build, BuildUpgrade, Buy, Upgrade, BuildFaction }

    /// <summary>
    /// One choice in the buy phase. The AI and a human pick from the same list of legal actions;
    /// new kinds of choices (reroll, sell, draft...) become new kinds here.
    /// </summary>
    public sealed class TurnAction
    {
        public TurnActionKind Kind { get; }
        public int Tier { get; }
        /// <summary>The unit bought, or the base unit being upgraded. Null for buildings.</summary>
        public UnitDef Unit { get; }

        TurnAction(TurnActionKind kind, int tier, UnitDef unit)
        {
            Kind = kind;
            Tier = tier;
            Unit = unit;
        }

        public static TurnAction Build(int tier) => new TurnAction(TurnActionKind.Build, tier, null);
        public static TurnAction BuildUpgrade(int tier) => new TurnAction(TurnActionKind.BuildUpgrade, tier, null);
        /// <summary>Faction building k (1 = Pairing I, 2 = Pairing II, 3 = unique); Tier holds k.</summary>
        public static TurnAction BuildFaction(int k) => new TurnAction(TurnActionKind.BuildFaction, k, null);
        public static TurnAction Buy(UnitDef unit) => new TurnAction(TurnActionKind.Buy, unit.Tier, unit);
        public static TurnAction Upgrade(UnitDef baseUnit) => new TurnAction(TurnActionKind.Upgrade, baseUnit.Tier, baseUnit);

        public override string ToString()
        {
            switch (Kind)
            {
                case TurnActionKind.Build: return $"build T{Tier}";
                case TurnActionKind.BuildUpgrade: return $"build T{Tier}.5";
                case TurnActionKind.Buy: return $"buy {Unit.Name}";
                case TurnActionKind.BuildFaction: return $"build faction building {Tier}";
                default: return $"upgrade {Unit.Name} -> {Unit.Line?.Upgrade.Name}";
            }
        }
    }
}
