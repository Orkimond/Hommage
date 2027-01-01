using Hommage.Core.Data;

namespace Hommage.Core.Economy
{
    public enum TurnActionKind
    {
        Build, BuildUpgrade, Buy, Upgrade, BuildFaction,
        /// <summary>Hire a mercenary from this round's camp offer (23 Dec).</summary>
        Hire,
        /// <summary>Buy an item from the Travelling Merchant's offer.</summary>
        BuyItem,
        /// <summary>Build an extra building, a Workshop machine, or buy a potion for this fight (by name).</summary>
        BuildExtra,
        /// <summary>Graveyard: buy a T1-T2 unit with corpses, outside the bank.</summary>
        CorpseBuy,
        /// <summary>Graveyard: upgrade an owned T1-T2 base unit with corpses.</summary>
        CorpseUpgrade,
        /// <summary>Selling events (user, 26 Dec): sell an owned unit; it goes back to its bank.</summary>
        Sell,
        /// <summary>Money Lender (Humans, user 26 Dec): gain this round's income again now; next round's is that much + 2 less.</summary>
        Loan,
        /// <summary>Bank (Elves): deposit Tier gold (1-5); it comes back doubled 3 rounds later.</summary>
        Deposit,
        /// <summary>Crystal Cavern (Mages): buy a crystal for Tier gold; it sells for 1.5-3x that within 1-5 rounds.</summary>
        Invest,
        /// <summary>Graveyard (user, 28 Dec): a permanent upgrade (Item) bought with corpses.</summary>
        GraveUpgrade,
        /// <summary>Mercenary Guild (Orcs, user 28 Dec): hire the mercenary in slot Tier (0: 2 gold off, 1: 1 off, 2: full price).</summary>
        GuildHire,
        /// <summary>Bone Masonry: corpses pay for buildings (Tier 1, the default) or are kept (Tier 0).</summary>
        CorpsePay,
        /// <summary>A campaign map's own purchase (the Wall's upgrades), by id (in Extra).</summary>
        MapAction
    }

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
        /// <summary>BuyItem: the item.</summary>
        public ItemDef Item { get; }
        /// <summary>BuildExtra: the extra building, machine or potion's name.</summary>
        public string Extra { get; }

        TurnAction(TurnActionKind kind, int tier, UnitDef unit, ItemDef item = null, string extra = null)
        {
            Kind = kind;
            Tier = tier;
            Unit = unit;
            Item = item;
            Extra = extra;
        }

        public static TurnAction Build(int tier) => new TurnAction(TurnActionKind.Build, tier, null);
        public static TurnAction BuildUpgrade(int tier) => new TurnAction(TurnActionKind.BuildUpgrade, tier, null);
        /// <summary>Faction building k (1 = Pairing I, 2 = Pairing II, 3 = unique); Tier holds k.</summary>
        public static TurnAction BuildFaction(int k) => new TurnAction(TurnActionKind.BuildFaction, k, null);
        public static TurnAction Buy(UnitDef unit) => new TurnAction(TurnActionKind.Buy, unit.Tier, unit);
        public static TurnAction Upgrade(UnitDef baseUnit) => new TurnAction(TurnActionKind.Upgrade, baseUnit.Tier, baseUnit);
        public static TurnAction Hire(UnitDef mercenary) => new TurnAction(TurnActionKind.Hire, mercenary.Tier, mercenary);
        public static TurnAction BuyItem(ItemDef item) => new TurnAction(TurnActionKind.BuyItem, item.Tier, null, item);
        public static TurnAction BuildExtra(string name) => new TurnAction(TurnActionKind.BuildExtra, 0, null, null, name);
        /// <summary>A campaign map's own purchase, by its id.</summary>
        public static TurnAction Map(string id) => new TurnAction(TurnActionKind.MapAction, 0, null, null, id);
        public static TurnAction CorpseBuy(UnitDef unit) => new TurnAction(TurnActionKind.CorpseBuy, unit.Tier, unit);
        public static TurnAction CorpseUpgrade(UnitDef baseUnit) => new TurnAction(TurnActionKind.CorpseUpgrade, baseUnit.Tier, baseUnit);
        public static TurnAction Sell(UnitDef unit) => new TurnAction(TurnActionKind.Sell, unit.Tier, unit);
        public static TurnAction Loan() => new TurnAction(TurnActionKind.Loan, 0, null);
        /// <summary>Bank deposit of <paramref name="gold"/> (Tier holds the amount).</summary>
        public static TurnAction Deposit(int gold) => new TurnAction(TurnActionKind.Deposit, gold, null);
        /// <summary>Crystal Cavern: a crystal bought for <paramref name="gold"/> (Tier holds the amount).</summary>
        public static TurnAction Invest(int gold) => new TurnAction(TurnActionKind.Invest, gold, null);
        public static TurnAction GraveUpgrade(ItemDef upgrade) => new TurnAction(TurnActionKind.GraveUpgrade, 0, null, upgrade);
        public static TurnAction GuildHire(int slot, UnitDef mercenary) => new TurnAction(TurnActionKind.GuildHire, slot, mercenary);
        public static TurnAction CorpsePay(bool on) => new TurnAction(TurnActionKind.CorpsePay, on ? 1 : 0, null);

        /// <summary>True for the kinds that buy a unit line's unit or building (the ones that existed before 23 Dec).</summary>
        public bool IsLineAction => Kind <= TurnActionKind.Upgrade;

        public override string ToString()
        {
            switch (Kind)
            {
                case TurnActionKind.Build: return $"build T{Tier}";
                case TurnActionKind.BuildUpgrade: return $"build T{Tier}.5";
                case TurnActionKind.Buy: return $"buy {Unit.Name}";
                case TurnActionKind.BuildFaction: return $"build faction building {Tier}";
                case TurnActionKind.Hire: return $"hire {Unit.Name}";
                case TurnActionKind.BuyItem: return $"buy item {Item.Name}";
                case TurnActionKind.BuildExtra: return $"build {Extra}";
                case TurnActionKind.CorpseBuy: return $"raise {Unit.Name} with corpses";
                case TurnActionKind.CorpseUpgrade: return $"upgrade {Unit.Name} with corpses";
                case TurnActionKind.Sell: return $"sell {Unit.Name}";
                case TurnActionKind.Loan: return "take a loan";
                case TurnActionKind.Deposit: return $"deposit {Tier} gold";
                case TurnActionKind.Invest: return $"buy a crystal for {Tier} gold";
                case TurnActionKind.GraveUpgrade: return $"buy {Item.Name} with corpses";
                case TurnActionKind.GuildHire: return $"hire {Unit.Name} from the Guild";
                case TurnActionKind.CorpsePay: return Tier != 0 ? "pay for buildings with corpses" : "keep corpses";
                case TurnActionKind.MapAction: return $"map action {Extra}";   // campaign maps (2 Jan)
                default: return $"upgrade {Unit.Name} -> {Unit.Line?.Upgrade.Name}";
            }
        }
    }
}
