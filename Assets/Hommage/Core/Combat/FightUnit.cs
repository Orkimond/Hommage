using System.Collections.Generic;
using Hommage.Core.Data;

namespace Hommage.Core.Combat
{
    /// <summary>One card in a fight. Health resets every fight because units are re-created per fight.</summary>
    public sealed class FightUnit
    {
        /// <summary>Unique within a fight (used for state hashing and logs).</summary>
        public int Uid { get; }
        public UnitDef Def { get; }
        /// <summary>0 = side A, 1 = side B.</summary>
        public int Side { get; }
        /// <summary>1-based position in the army list it came from (tells duplicates apart in logs).</summary>
        public int ArmyIndex { get; }

        public int Health { get; internal set; }
        public bool IsDead { get; internal set; }
        public bool IsAlive => !IsDead;
        public bool IsDamaged => Health < MaxHealth;
        /// <summary>Full health in this fight: the card's health plus any bonus (e.g. the Humans' Barracks).</summary>
        public int MaxHealth { get; internal set; }
        /// <summary>Attacks this unit has made so far in this fight (the Elves' first-attack bonus).</summary>
        public int AttacksMade { get; internal set; }
        /// <summary>Units this unit has killed with its own attacks this fight.</summary>
        public int Kills { get; internal set; }
        /// <summary>Damaged by a Wounding enemy: can't be healed or revived this fight.</summary>
        public bool Wounded { get; internal set; }
        // ---- Statuses (Mages, 24 Dec). Numbers stack; each is used up as described. ----
        /// <summary>Weak X: its next attack has X less attack. Strengthen X: its attacks next turn have X more (31 Dec: no longer Sweep X).</summary>
        public int Weak { get; internal set; }
        public int Strengthen { get; internal set; }
        /// <summary>Vulnerable X: the next hit on it has X more damage, added before armor (user, 26 Dec).</summary>
        public int Vulnerable { get; internal set; }
        /// <summary>Burn X: it takes X damage (ignoring armor) after its next activation. A heal or revive on it puts the burn out instead of healing (user, 24 Dec).</summary>
        public int Burn { get; internal set; }
        /// <summary>Toughen X: X more armor against the next attack that hits it.</summary>
        public int Toughen { get; internal set; }
        /// <summary>Blind N: for its next N turns its attacks are not ranged. Slow N: not flying or mounted. Haste N: mounted and Sweep (31 Dec).
        /// A turn is one activation (both of a Djinn's attacks); each of its turns takes 1 off (user, 30 Dec: they lasted one attack).</summary>
        public int Blind { get; internal set; }
        public int Slow { get; internal set; }
        public int Haste { get; internal set; }
        /// <summary>Sunder N (user, 31 Dec): for its next N turns its attacks have Cleave and Heavy 1 (each of its turns takes 1 off).</summary>
        public int Sunder { get; internal set; }
        /// <summary>Enrage (user, 27 Dec): +1 attack for the rest of the fight each time it took damage and lived.</summary>
        public int Enraged { get; internal set; }
        /// <summary>Trophy Hall (Bloodthirst): attack gained from kills this fight (at most the building's cap), for the card.</summary>
        public int Bloodthirst { get; internal set; }
        /// <summary>Immune for this fight only (Talisman of Resolve: the first card played).</summary>
        public bool GrantedImmune { get; internal set; }
        /// <summary>Immune N: the card's, or 1 from the Talisman of Resolve.</summary>
        public int Immune => System.Math.Max(Def.Immune, GrantedImmune ? 1 : 0);
        public bool IsImmune => Immune > 0;
        /// <summary>Has a debuff that a heal can remove a stack of (Weak, Vulnerable, Blind, Slow; Burn is put out instead).</summary>
        public bool IsDebuffed => Weak > 0 || Vulnerable > 0 || Blind > 0 || Slow > 0;

        /// <summary>Short text of its current statuses (for the fight table), e.g. "Weak 1 · Burn 1".</summary>
        public string StatusText
        {
            get
            {
                var parts = new List<string>();
                if (Weak > 0) parts.Add("Weak " + Weak);
                if (Vulnerable > 0) parts.Add("Vuln " + Vulnerable);
                if (Burn > 0) parts.Add("Burn " + Burn);
                if (Blind > 0) parts.Add("Blind " + Blind);
                if (Slow > 0) parts.Add("Slow " + Slow);
                if (Strengthen > 0) parts.Add("Str " + Strengthen);
                if (Toughen > 0) parts.Add("Tough " + Toughen);
                if (Haste > 0) parts.Add("Haste " + Haste);
                if (Sunder > 0) parts.Add("Sunder " + Sunder);
                if (Enraged > 0) parts.Add("Rage " + Enraged);
                if (Bloodthirst > 0) parts.Add("Thirst " + Bloodthirst);
                return string.Join(" · ", parts);
            }
        }

        /// <summary>Armor removed by Breaker hits this fight.</summary>
        public int ArmorLoss { get; internal set; }
        /// <summary>Inferno (30 Dec): summoned this fight (it vanishes after; its death gives no corpse).</summary>
        public bool Summoned { get; internal set; }
        /// <summary>Turns left before it can summon again; summons made; Gate uses made.</summary>
        public int SummonCooldown { get; internal set; }
        public int SummonsMade { get; internal set; }
        public int GateUsed { get; internal set; }
        /// <summary>Order of Fire: its burn has dealt damage once and burns once more.</summary>
        public bool BurnLingered { get; internal set; }
        /// <summary>Burn that Fire Shield gave it during its own turn: that much waits for the end of its next turn.</summary>
        public int BurnHeld { get; internal set; }
        /// <summary>One-off attack bonus for the next attack (Scroll of Attack).</summary>
        public int NextAttackBonus { get; internal set; }
        /// <summary>Council Oak (Elves, user 1 Jan): +1 attack for the fight, as the first unit of its tier played.</summary>
        public int OakAttack { get; internal set; }
        /// <summary>Dungeon (1 Jan): it has retreated this fight.</summary>
        public bool Retreated => Retreats > 0;
        /// <summary>Dungeon (1 Jan): how often it has retreated this fight (Retreat works once a fight, twice with the Labyrinth).</summary>
        public int Retreats { get; internal set; }
        /// <summary>First Strike is ready: true until its first attack after it comes up from the deck (its first 2 with the
        /// Labyrinth; Retreat sets it again).</summary>
        public bool FreshFromDeck { get; internal set; } = true;
        /// <summary>Attacks made since it came up from the deck while First Strike is still ready (the Labyrinth's second one).</summary>
        public int FreshAttacks { get; internal set; }
        /// <summary>Blood Obelisk: it has had its heal for its first enrage this fight.</summary>
        public bool ObeliskHealed { get; internal set; }
        /// <summary>M6 pairing: the unit stacked underneath this one (attacks with it, takes spilled damage).</summary>
        public FightUnit Partner
        {
            get => partner;
            internal set { partner = value; if (value != null) { WasStacked = true; value.WasStacked = true; } }
        }
        FightUnit partner;
        /// <summary>Whose unit it is on its side (campaign, Inferno maps): 0 = the side's own player, 1 and up = its allies,
        /// whose buildings, hero and items count only for their own units.</summary>
        public int Owner { get; internal set; }
        /// <summary>It has been part of a stack (pair or triple) in this fight (user, 2 Jan: a summoned Horde unit only joins a
        /// single one that never was; a stack that lost members keeps them for Revive).</summary>
        public bool WasStacked { get; private set; }
        /// <summary>Dead members of this unit's stack (pair/triple), which Revive can bring back.</summary>
        public List<FightUnit> Fallen { get; } = new List<FightUnit>();

        /// <summary>This unit and everything stacked under it, top first.</summary>
        public List<FightUnit> Stack()
        {
            var list = new List<FightUnit>();
            for (var u = this; u != null; u = u.Partner) list.Add(u);
            return list;
        }

        internal FightUnit(int uid, UnitDef def, int side, int armyIndex)
        {
            Uid = uid;
            Def = def;
            Side = side;
            ArmyIndex = armyIndex;
            Health = def.Health;
            MaxHealth = def.Health;
        }

        public string Label => $"{Fight.SideLabel(Side)}.{Def.Name}#{ArmyIndex}";

        public override string ToString() => $"{Label} ({Health}/{MaxHealth})";
    }

    /// <summary>One side's bonuses in a fight (from faction buildings).</summary>
    public sealed class FightBonus
    {
        /// <summary>Campaign, Elves 2 (2 Jan): every unit starts each fight with a random buff and a random debuff.</summary>
        public bool WildMagic;
        /// <summary>Campaign, Elves 3: this side wins at this many activations if it still stands (dawn); 0 = no dawn.</summary>
        public int DawnAt;
        /// <summary>Campaign, Elves 3: this side's army is dealt again whenever it is wiped out (the horde never runs out).</summary>
        public bool Endless;
        /// <summary>Campaign, Undead 1: the card with this name comes out last from this side's deck.</summary>
        public string LastCard;
        /// <summary>Campaign, Undead 1: this side loses the fight if its unit with this name dies (Elves 1: Smaug's Dragon).</summary>
        public string Vip;
        /// <summary>Campaign, Orcs 3: this side summons the second unit wherever it would summon the first (Skeleton Warriors
        /// from the graves after round 8).</summary>
        public Dictionary<string, string> SummonAs;
        /// <summary>Campaign, Undead 2: every enemy this side kills rises as a Skeleton on this side, for the fight.</summary>
        public bool RaiseKills;
        /// <summary>Campaign, Mages 2: buffs and debuffs aren't used up in this fight (either side's bonus turns it on).</summary>
        public bool Unfading;
        /// <summary>Campaign, Dungeon 2: at most this many cards on this side's table (0: no limit).</summary>
        public int TableLimit;
        /// <summary>Campaign, Dungeon 3: this side's army comes in this many groups, one after another (0 or 1: all at once).</summary>
        public int Waves;
        /// <summary>A copy for a replay (a fight uses up its Fresh Recruits counts).</summary>
        public FightBonus Clone()
        {
            var c = (FightBonus)MemberwiseClone();
            if (FreshCounts != null) c.FreshCounts = new System.Collections.Generic.Dictionary<UnitDef, int>(FreshCounts);
            if (ScarCounts != null) c.ScarCounts = new System.Collections.Generic.Dictionary<string, int>(ScarCounts);
            return c;
        }

        /// <summary>Stack size per unit when played: 1 = alone, 2 = pair, 3 = triple.</summary>
        public System.Func<UnitDef, int> StackSize;
        public int ExtraHealth, FirstAttackBonus, InjuredAttackBonus, RangedAttackBonus;
        /// <summary>Bloodthirst: +1 attack per kill this fight, up to this many.</summary>
        public int KillAttackBonusCap;
        /// <summary>Items: when the deck runs out - Scroll of Attack (+1 next attack), Holy Water (heal 1), Shroud of Turin (Revive x).</summary>
        public bool ScrollOfAttack, HolyWater;
        public int ShroudRevive;
        public bool ExtraHealthHordeOnly;
        /// <summary>Tower Shield: T1-T4 units take this much less damage from T5 attackers.</summary>
        public int T5DamageReduction;
        /// <summary>Oluk: +x damage against injured enemies.</summary>
        public int InjuredTargetBonus;
        /// <summary>Modifiers: War Drums (+1 attack with a copy on the table), Narrow Pass (Ranged target only the front 3, as Flying always does since 31 Dec).</summary>
        public bool WarDrums, NarrowPass;
        /// <summary>Fresh Recruits: how many of each (fight) card were bought this round; that many get +1 health.</summary>
        public Dictionary<UnitDef, int> FreshCounts;
        public bool FreshRecruits;
        /// <summary>Round modifiers (e.g. Drill): +TierHealth health for units of tier TierHealthMin..TierHealthMax.</summary>
        public int TierHealth, TierHealthMin = 99, TierHealthMax = -1;
        public int ReviveBonus;
        /// <summary>Grievous Wounds: enemies this side damages can't be healed or revived this fight.</summary>
        public bool Wounding;

        // ---- Battlefields (23 Dec): fight modifiers lasting 3 rounds ----
        /// <summary>Open Plains: Mounted and Flying units +1 attack on their first attack.</summary>
        public bool OpenPlains;
        /// <summary>Old Forest: Ranged units +1 health.</summary>
        public bool OldForest;
        /// <summary>Marsh: Mounted units -1 attack.</summary>
        public bool Marsh;
        /// <summary>River Ford: this side's first card played +2 health.</summary>
        public bool RiverFord;

        // ---- Faction workshop-style buildings (23 Dec) ----
        /// <summary>Workshop Ballistas: the first enemy each fight left on 1 health after being attacked is shot and killed, one
        /// enemy per Ballista (user, 30 Dec: machines can be bought more than once).</summary>
        public int Ballistas;
        /// <summary>Workshop First Aid Tents: the first allied unit each fight injured (not killed) by an attack is healed 1, one
        /// unit per Tent.</summary>
        public int Tents;
        /// <summary>Workshop Catapults (user, 30 Dec): one card each, shuffled into the deck: Fast and One Use, a 1-attack hit with
        /// Sweep on the enemy front unit when it comes up (it used to be one hit when the deck ran out).</summary>
        public int Catapults;
        /// <summary>Elves' Tree of Life: units of tier 1..this get +1 health (0 = none).</summary>
        public int LowTierHealthUpTo;
        /// <summary>Orc potions (this fight only): Bigness (+1 health to all units), Bravery (every unit has at least Giant Slayer 1).</summary>
        public int PotionHealth, MinGiantSlayer;

        // ---- Mages (24 Dec) ----
        /// <summary>Mages Guild level 0-5: at the start of each fight, that many random buffs on allies and debuffs on enemies.</summary>
        public int GuildLevel;
        /// <summary>University: the numbers on buffs and debuffs your units give are this much higher.</summary>
        public int Amplify;
        /// <summary>Hero (Brewmaster): the numbers on buffs your units give are this much higher.</summary>
        public int BuffBonus;
        /// <summary>Hero (Hexblade): at the start of each fight, this many of the enemy's first cards get Weak 1 and Vulnerable 1.</summary>
        public int HexStart;

        // ---- Debuffs outside the Mages (user, 27 Dec) ----
        /// <summary>Debuffs this side casts on enemy cards at the start of each fight (items, battlefields). Immune enemies resist them.</summary>
        public List<StartCast> Casts;
        /// <summary>Buffs on this side's own cards at the start of each fight (Golden Fleece: T2 units Toughen 1). Kinds as Fight.GiveBuff.</summary>
        public List<StartCast> StartBuffs;
        /// <summary>Talisman of Resolve: the first card this side plays is Immune.</summary>
        public bool FirstCardImmune;
        /// <summary>Orcs' Potion of Resistance (30 Dec): the first this many cards this side plays are Immune 1.</summary>
        public int FirstCardsImmune;

        // ---- Inferno (30 Dec) ----
        /// <summary>Brimstone Vents level: at the start of each fight, Burn 1 on that many different random enemies.</summary>
        public int VentLevel;
        /// <summary>Order of Fire: Burn on enemies burns twice (LongBurn), or (variation) deals 1 more (HotBurn).</summary>
        public bool LongBurn, HotBurn;
        /// <summary>Heroes: Wildfire (a burning enemy that dies gives another enemy Burn 1), Gate opener (the first summon goes to the
        /// front), Conductor (the first summoner of each tier skips its first cooldown).</summary>
        public bool Wildfire, FirstSummonFront, SkipFirstCooldownPerTier;

        // ---- Dungeon and Fortress (1 Jan) ----
        /// <summary>Labyrinth (Dungeon; user, 1 Jan): Retreat works twice a fight, and First Strike lasts the first 2 attacks after a unit
        /// comes up from the deck (it was: a unit that retreats comes back with Toughen 2).</summary>
        public bool Labyrinth;
        /// <summary>Tunnels level (Dungeon): 1 = a Retreat unit (one at random) starts on top of the deck; 2 = also, the first unit
        /// to retreat each fight goes to the top of the deck (it comes back as the next card).</summary>
        public int Tunnels;
        /// <summary>Heroes: Nightblade Ysra (First Strike hits apply Vulnerable 1), Mazewarden Torvak (Minotaurs +1 attack while a
        /// retreated unit waits in the deck).</summary>
        public bool FirstBlood, MazeMinotaurs;
        /// <summary>Council Oak (Elves, user 1 Jan; replaced the Ambush Grove): the first unit of each tier this side plays each fight
        /// gets +1 attack and +1 health for that fight.</summary>
        public bool CouncilOak;
        /// <summary>Blood Obelisk (Fortress): every unit can enrage (+1 at most for those without Enrage); Enrage units heal 1 the
        /// first time they enrage each fight.</summary>
        public bool BloodObelisk;
        /// <summary>Heroes: Warlord Gorrak (the first enrage each fight enrages the side's other Enrage units on the table),
        /// Bogwitch Tazma (an enemy that attacks a Taunt unit gets Weak 1), Flykeeper Ossa (a Fly's Weak also hits another enemy).</summary>
        public bool BloodFrenzy, SuckingMud, FlyCloud;
        /// <summary>Scar Pit (Fortress): unit name -> how many of those cards fight with +1 health (used up as the cards are set up).</summary>
        public Dictionary<string, int> ScarCounts;

        public FightBonus Cast(int kind, int amount, int count, System.Func<UnitDef, bool> filter = null, bool random = false)
        {
            (Casts ??= new List<StartCast>()).Add(new StartCast { Kind = kind, Amount = amount, Count = count, Filter = filter, Random = random });
            return this;
        }

        public FightBonus Buff(int kind, int amount, int count, System.Func<UnitDef, bool> filter = null)
        {
            (StartBuffs ??= new List<StartCast>()).Add(new StartCast { Kind = kind, Amount = amount, Count = count, Filter = filter });
            return this;
        }
    }

    /// <summary>A start-of-fight debuff (kinds as Fight.GiveDebuff: 0 Weak, 1 Vulnerable, 2 Burn, 3 Blind, 4 Slow) on the first Count enemy cards that pass Filter, or Count random ones.</summary>
    public sealed class StartCast
    {
        public int Kind, Amount = 1, Count;
        public bool Random;
        public System.Func<UnitDef, bool> Filter;
    }

    public sealed class FightSide
    {
        public int Index { get; }
        public string Label => Fight.SideLabel(Index);

        /// <summary>Draw pile. Index 0 is the top card (played next).</summary>
        public List<FightUnit> Deck { get; } = new List<FightUnit>();

        /// <summary>The queue on the table. Index 0 is the FRONT (newest / most recently activated).</summary>
        public List<FightUnit> Queue { get; } = new List<FightUnit>();

        /// <summary>Shield unit set aside at the start; placed at the back with the first card played.</summary>
        public FightUnit SetAsideShield { get; internal set; }

        public bool HasPlayedFirstCard { get; internal set; }
        /// <summary>The "last card of the deck" item effects have happened.</summary>
        public bool LastCardDone { get; internal set; }

        /// <summary>A unit that found no target and will strike the next card the opponent plays.</summary>
        public FightUnit Waiting { get; internal set; }
        public int WaitingAttacks { get; internal set; }

        /// <summary>Out of the fight: nothing on the table and nothing left to play but One Use cards (Catapults can't fight on
        /// their own).</summary>
        public bool IsOut => Queue.Count == 0 && SetAsideShield == null && !HasUnitCards;

        bool HasUnitCards
        {
            get
            {
                for (int i = 0; i < Deck.Count; i++) if (!Deck[i].Def.OneUse) return true;
                return false;
            }
        }

        internal FightSide(int index) { Index = index; }
    }
}
