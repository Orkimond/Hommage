using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Core.Play
{
    public enum SessionPhase { Setup, Buying, Fighting, FightOver, GameOver }

    /// <summary>
    /// A game of you (seat A) against an AI (seat B), driven one decision at a time.
    /// Setup → Buying → Fighting (step through the fight) → FightOver → Buying of the next round … → GameOver.
    /// The Unity front end only reads this and calls its methods, so the whole flow is testable without Unity.
    /// </summary>
    public sealed class GameSession
    {
        /// <summary>The seats in a game against the AI (you are always seat 0 there). Online, use <see cref="Me"/> and <see cref="Them"/>.</summary>
        public const int You = 0;
        public const int Opponent = 1;

        /// <summary>Your seat: 0 against the AI or as the host of an online game, 1 when you joined someone's game.</summary>
        public int Me { get; private set; }
        public int Them => 1 - Me;

        // ---------- online (user, 24 Dec: play my brothers) ----------
        /// <summary>A game against another person: their turns arrive through <see cref="ReceiveRemote"/>, yours leave through <see cref="Outgoing"/>.</summary>
        public bool Online { get; private set; }
        public string OpponentName { get; private set; } = "";
        /// <summary>Online: you ended your turn and theirs hasn't arrived yet.</summary>
        public bool WaitingForOpponent { get; private set; }
        /// <summary>Online: why the two games stopped matching (null while they match).</summary>
        public string Desync { get; private set; }
        /// <summary>Online: each message to send to the other player (your turn, a fingerprint of the game after each fight).</summary>
        public event Action<string> Outgoing;
        readonly Dictionary<int, string> remoteTurns = new Dictionary<int, string>();
        readonly Dictionary<int, string> remoteChecks = new Dictionary<int, string>();
        readonly Dictionary<int, string> myChecks = new Dictionary<int, string>();
        int myItemChoice = -1;

        public GameData Data { get; }
        public Game Game { get; private set; }
        public SessionPhase Phase { get; private set; } = SessionPhase.Setup;
        /// <summary>The fight being shown (current round while Fighting / FightOver, the last one at GameOver).</summary>
        public Fight Fight { get; private set; }
        public IPlayerController OpponentController { get; private set; }
        /// <summary>Feedback for the last thing you tried (e.g. why a purchase is not allowed).</summary>
        public string Message { get; private set; } = "";
        public ulong Seed { get; private set; }

        /// <summary>Raised after every change, so a view can redraw.</summary>
        public event Action Changed;

        /// <summary>
        /// Everything you did this game, one command per line (start settings, purchases, items, steps...). The game is
        /// deterministic, so replaying the journal with the same opponent AI rebuilds it exactly (mobile save/resume, M4).
        /// </summary>
        public List<string> Journal { get; } = new List<string>();
        bool replaying;
        void Record(string entry) { if (!replaying) Journal.Add(entry); }

        /// <summary>Rebuilds a game from <see cref="Journal"/> lines. False if the journal is empty or does not match.</summary>
        /// <param name="rules">The game's rules if they weren't the default ones (a tutorial's).</param>
        public bool Replay(IReadOnlyList<string> journal, IPlayerController opponent, GameRules rules = null)
        {
            if (journal == null || journal.Count == 0 || !(journal[0].StartsWith("start|") || journal[0].StartsWith("campaign|"))) return false;
            try
            {
                replaying = true;
                foreach (var line in journal)
                {
                    var p = line.Split('|');
                    switch (p[0])
                    {
                        case "campaign": StartCampaign(Campaign.Named(p[1]) ?? throw new InvalidOperationException("no map " + p[1]), ulong.Parse(p[2]), opponent); break;
                        case "start": StartGame(p[1], p[2], ulong.Parse(p[3]), rules, opponent, p[4].Length == 0 ? null : p[4], p.Length > 5 && p[5].Length > 0 ? p[5] : null); break;
                        case "apply":
                            var kind = (TurnActionKind)Enum.Parse(typeof(TurnActionKind), p[1]);
                            int tier = int.Parse(p[2]);
                            var unit = p[3].Length == 0 ? null : Game.Players[You].Faction.Units.First(u => u.Name == p[3]);
                            Apply(kind == TurnActionKind.Build ? TurnAction.Build(tier) : kind == TurnActionKind.BuildUpgrade ? TurnAction.BuildUpgrade(tier)
                                : kind == TurnActionKind.BuildFaction ? TurnAction.BuildFaction(tier) : kind == TurnActionKind.Buy ? TurnAction.Buy(unit) : TurnAction.Upgrade(unit));
                            break;
                        case "act": Apply(Openings.Decode(Game.Players[You].Faction, line.Substring(4))); break;   // any action, by its opening-book code
                        case "auto": AutoBuy(); break;
                        case "item": ChooseItem(int.Parse(p[1])); break;
                        case "fronts": SetFronts(DecodeFronts(line.Substring(7))); break;
                        case "end": EndTurn(); break;
                        case "step": StepFight(); break;
                        case "skip": SkipFight(); break;
                        case "next": NextRound(); break;
                    }
                }
                Journal.Clear();
                Journal.AddRange(journal);
                undo.Clear();
                return true;
            }
            catch (Exception) { Reset(); return false; }
            finally { replaying = false; Notify(); }
        }

        public GameSession(GameData data, IPlayerController opponent = null)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            OpponentController = opponent ?? new TrivialAI();
        }

        public PlayerState Player(int seat) => Game?.Players[seat];
        public int Round => Game?.Round ?? 0;
        public RoundRecord LastRound => Game == null || Game.History.Count == 0 ? null : Game.History[Game.History.Count - 1];

        /// <summary>Income at the start of the next round (fixed rules), for display.</summary>
        public int NextIncome => Game == null ? 0 : Game.Rules.Map != null ? Game.Rules.Map.Income(Game.Rules, Game.Round + 1, Me) : Game.Rules.IncomeRange(Game.Round + 1).max;

        /// <summary>Rules for a game against the AI: random shared income (the balance has only been tuned with it).</summary>
        public static GameRules DefaultRules() => new GameRules { Income = IncomeMode.RandomShared, UseModifiers = true, UseFactionBuildings = true, UseHeroes = true, UseItems = true,
            UseEvents = true, UseBattlefields = true, UseExtraBuildings = true };   // variety mechanics (Plan Advanced rounds 5-6)

        /// <param name="yourHero">Hero name, or null / "Random" for a random one. The opponent's hero is always random.</param>
        /// <param name="opponentHero">The opponent's hero (a tutorial's); null for a random one.</param>
        public void StartGame(string yourFaction, string opponentFaction, ulong seed, GameRules rules = null, IPlayerController opponent = null, string yourHero = null,
            string opponentHero = null)
        {
            Seed = seed;
            Me = 0;
            Online = false;
            OpponentName = "";
            ClearOnline();
            if (opponent != null) OpponentController = opponent;
            if (!replaying) Journal.Clear();
            undo.Clear();
            Record($"start|{yourFaction}|{opponentFaction}|{seed}|{yourHero ?? ""}" + (opponentHero != null ? "|" + opponentHero : ""));
            Map = null;
            Game = new Game(Data.Faction(yourFaction), Data.Faction(opponentFaction), new HumanSeat(), OpponentController,
                rules ?? DefaultRules(), new SeededRng(seed), Heroes.Named(yourHero ?? ""), opponentHero != null ? Heroes.Named(opponentHero) : null);
            Fight = null;
            Message = $"Round 1: you start with {Game.Players[You].Gold} gold and your Tier 1 building.";
            Game.BeginRound();
            Phase = SessionPhase.Buying;
            Notify();
        }

        /// <summary>The campaign map being played (null in any other game).</summary>
        public CampaignMap Map { get; private set; }

        /// <summary>Starts a campaign map (2 Jan): its factions (altered where it says), heroes, start and rules.</summary>
        /// <param name="opponent">The enemy's controller (see <see cref="CampaignMap.Opponent"/>).</param>
        /// <summary>Campaign, Inferno maps: the AI for each of the enemy's allies (the app sets it; TrivialAI otherwise).</summary>
        public Func<CampaignMap.AllySpec, IPlayerController> AllyAi { get; set; }

        public void StartCampaign(CampaignMap map, ulong seed, IPlayerController opponent)
        {
            Seed = seed;
            Me = 0;
            Online = false;
            OpponentName = "";
            ClearOnline();
            if (opponent != null) OpponentController = opponent;
            if (!replaying) Journal.Clear();
            undo.Clear();
            Record($"campaign|{map.Id}|{seed}");
            Map = map;
            Game = new Game(map.FactionFor(Data, 0), map.FactionFor(Data, 1), new HumanSeat(), OpponentController, map.GameRules(), new SeededRng(seed),
                Heroes.Named(map.YourHero), Heroes.Named(map.EnemyHero), map.AllySeats(Data, AllyAi ?? (a => new TrivialAI())));
            Fight = null;
            Message = $"{map.Label}. Round 1: you have {Game.Players[You].Gold} gold.";
            Game.BeginRound();
            Phase = SessionPhase.Buying;
            Notify();
        }

        /// <summary>
        /// Starts an online game. Both players call this with the same settings (the host sends them): seat 0 is the host,
        /// seat 1 the guest. The game is deterministic, so each side plays the whole game locally and only the turns travel.
        /// A null or empty hero means a random one (drawn from the shared seed, so both sides draw the same).
        /// </summary>
        public void StartOnline(int mySeat, string faction0, string hero0, string faction1, string hero1, ulong seed, string opponentName, GameRules rules = null)
        {
            Seed = seed;
            Me = mySeat == 1 ? 1 : 0;
            Online = true;
            OpponentName = string.IsNullOrEmpty(opponentName) ? "your opponent" : opponentName;
            ClearOnline();
            Journal.Clear();   // online games aren't saved for resuming against the AI
            undo.Clear();
            OpponentController = new RemoteSeat(OpponentName);
            IPlayerController mine = new HumanSeat();
            Map = null;
            Game = new Game(Data.Faction(faction0), Data.Faction(faction1), Me == 0 ? mine : OpponentController, Me == 0 ? OpponentController : mine,
                rules ?? DefaultRules(), new SeededRng(seed), Heroes.Named(hero0 ?? ""), Heroes.Named(hero1 ?? ""));
            Fight = null;
            Game.BeginRound();
            Message = $"Online against {OpponentName}. Round 1: you start with {Game.Players[Me].Gold} gold and your Tier 1 building.";
            Phase = SessionPhase.Buying;
            Notify();
        }

        void ClearOnline()
        {
            WaitingForOpponent = false;
            Desync = null;
            remoteTurns.Clear();
            remoteChecks.Clear();
            myChecks.Clear();
            myItemChoice = -1;
        }

        /// <summary>Online: a message from the other player ("turn|round|item|actions" or "check|round|fingerprint").</summary>
        public void ReceiveRemote(string line)
        {
            if (!Online || string.IsNullOrEmpty(line)) return;
            var p = line.Split('|');
            if (p[0] == "turn" && p.Length >= 4 && int.TryParse(p[1], out int round))
            {
                remoteTurns[round] = line;
                StartOnlineFight();
                Notify();
            }
            else if (p[0] == "check" && p.Length >= 3 && int.TryParse(p[1], out int r))
            {
                remoteChecks[r] = p[2];
                CompareChecks(r);
                Notify();
            }
        }

        /// <summary>Online: once both turns of this round are in, their actions are played on their seat and the fight is set up.</summary>
        void StartOnlineFight()
        {
            if (!Online || !WaitingForOpponent || Phase != SessionPhase.Buying || !remoteTurns.TryGetValue(Game.Round, out var msg)) return;
            remoteTurns.Remove(Game.Round);
            var p = msg.Split('|');
            if (int.TryParse(p[2], out int item) && item >= 0 && !Game.ChooseItem(Them, item))
                Desync = Desync ?? $"round {Game.Round}: their item choice doesn't fit this game";
            var turn = Game.BuyTurn(Them);
            foreach (var code in p[3].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                TurnAction a = null;
                try { a = Openings.Decode(Game.Players[Them].Faction, code); } catch (Exception) { }
                if (a == null || !turn.TryApply(a)) Desync = Desync ?? $"round {Game.Round}: their move {code} isn't possible in this game";
            }
            WaitingForOpponent = false;
            myItemChoice = -1;
            Fight = Game.BeginFight();
            Phase = SessionPhase.Fighting;
            Message = "";
            if (Fight.IsOver) FinishFight();
        }

        void CompareChecks(int round)
        {
            if (myChecks.TryGetValue(round, out var mine) && remoteChecks.TryGetValue(round, out var theirs) && mine != theirs)
                Desync = Desync ?? $"after round {round} the two games differ";
        }

        /// <summary>A short fingerprint of both players' state (gold, points, armies, buildings, banks, items).</summary>
        public string StateHash()
        {
            if (Game == null) return "";
            var sb = new StringBuilder();
            foreach (var p in Game.Everyone)
            {
                sb.Append(p.Gold).Append(',').Append(p.Points).Append(',').Append(p.Corpses).Append(';');
                foreach (var u in p.Army) sb.Append(u.Name).Append(',');
                foreach (var t in p.Tiers) sb.Append(p.HasBuilding(t) ? 1 : 0).Append(p.HasUpgradeBuilding(t) ? 1 : 0).Append(p.Pool(t)).Append(',');
                foreach (var i in p.Items) sb.Append(i.Name).Append(',');
                foreach (var e in p.ExtrasBuilt.OrderBy(x => x)) sb.Append(e).Append(p.ExtraCount(e)).Append(',');   // machines: how many (30 Dec)
                sb.Append(p.LoanDue).Append(',').Append(p.HarvestDeaths).Append(',');
                foreach (var d in p.Deposits) sb.Append('d').Append(d.Payout).Append('@').Append(d.Due).Append(',');
                foreach (var c in p.Crystals) sb.Append('c').Append(c.Paid).Append('/').Append(c.Payout).Append('@').Append(c.Due).Append(',');
                if (p.FrozenCamp != null) { sb.Append('f').Append(p.FrozenCampRound); foreach (var m in p.FrozenCamp) sb.Append(m.Name).Append(','); }
                sb.Append(p.CorpsesForBuildings ? 'z' : 'y');
                foreach (var m in p.GuildSlots) sb.Append(m?.Name ?? "-").Append(',');
                if (p.FrozenMerchant != null) { sb.Append('g').Append(p.FrozenMerchantRound); foreach (var o in p.FrozenMerchant) sb.Append(o.Item.Name).Append(o.Price).Append(','); }
                sb.Append('|');
            }
            sb.Append(Game.Round);
            ulong h = 1469598103934665603UL;
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        /// <summary>A fight's result from your side: 1 you won, 0 a draw, -1 you lost.</summary>
        public int Outcome(FightResult r) => r.Outcome == FightOutcome.Draw ? 0 : (r.Outcome == FightOutcome.AWins) == (Me == 0) ? 1 : -1;

        /// <summary>Back to the faction choice.</summary>
        public void Reset()
        {
            Game = null;
            Map = null;
            Online = false;
            Me = 0;
            ClearOnline();
            Fight = null;
            Journal.Clear();
            undo.Clear();
            Phase = SessionPhase.Setup;
            Message = "";
            Notify();
        }

        // ---------- buy phase ----------

        public bool CanApply(TurnAction action, out string reason)
        {
            if (Phase != SessionPhase.Buying) { reason = "Not your buy phase"; return false; }
            if (WaitingForOpponent) { reason = $"Waiting for {OpponentName} to finish their turn"; return false; }
            return Game.Players[Me].CanApply(action, out reason);
        }

        public bool CanApply(TurnAction action) => CanApply(action, out _);

        /// <summary>Applies one of your actions; on failure <see cref="Message"/> says why.</summary>
        public bool Apply(TurnAction action)
        {
            if (!CanApply(action, out string reason))
            {
                Message = reason;
                Notify();
                return false;
            }
            int cost = Game.Players[Me].CostOf(action), corpses = Game.Players[Me].CorpseCostOf(action);
            int sold = action.Kind == TurnActionKind.Sell ? Game.Players[Me].SellPrice(action.Unit) : 0;
            int loan = action.Kind == TurnActionKind.Loan ? Game.Players[Me].LoanAmount : 0, repay = Game.Players[Me].LoanRepayment;
            PushUndo(Describe(action));
            Game.BuyTurn(Me).Apply(action);
            Record("act|" + Openings.Encode(action));
            bool economy = action.Kind == TurnActionKind.Deposit || action.Kind == TurnActionKind.Invest;
            Message = loan > 0 ? $"You take a loan: +{loan} gold now, {repay} less in round {Game.Round + Math.Max(1, Game.Rules.LoanDelay)}."
                : economy ? $"You {Describe(action)}."
                : corpses > 0 ? $"You {Describe(action)} for {corpses} corpses." : sold > 0 ? $"You {Describe(action)} and get {sold} gold." : $"You {Describe(action)} for {cost} gold.";
            Notify();
            return true;
        }

        // ---------- undo (user, 30 Dec: for when you build something by accident) ----------

        /// <summary>Your state before each of your actions this buy phase (an Auto-buy is one step), with the journal's length
        /// and the turn's action count then. Cleared when the turn ends or you take an item (those can't be undone).</summary>
        readonly List<(PlayerState before, int journal, int taken, string what)> undo = new List<(PlayerState, int, int, string)>();

        public bool CanUndo => Phase == SessionPhase.Buying && !WaitingForOpponent && undo.Count > 0;

        /// <summary>What Undo would take back ("build the Workshop", "auto-buy"), or null.</summary>
        public string UndoLabel => CanUndo ? undo[undo.Count - 1].what : null;

        void PushUndo(string what)
        {
            if (replaying) return;
            undo.Add((Game.Players[Me].Snapshot(), Journal.Count, Game.BuyTurn(Me).Taken.Count, what));
        }

        /// <summary>Takes back your last action this buy phase (or your last Auto-buy): gold, buildings, units and all, as if it
        /// never happened. The journal forgets it too, so a saved game resumes without it.</summary>
        public bool Undo()
        {
            if (!CanUndo) return false;
            var u = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            Game.Players[Me].RestoreFrom(u.before);
            Game.BuyTurn(Me).UndoTo(u.taken);
            if (Journal.Count > u.journal) Journal.RemoveRange(u.journal, Journal.Count - u.journal);
            Message = $"Undone: {u.what}. You have {Game.Players[Me].Gold} gold.";
            Notify();
            return true;
        }

        /// <summary>Your actions so far this buy phase.</summary>
        public IReadOnlyList<TurnAction> TakenThisTurn => Phase == SessionPhase.Buying ? Game.BuyTurn(Me).Taken : Array.Empty<TurnAction>();

        /// <summary>Lets an AI make your purchases (a suggestion / quick play).</summary>
        public void AutoBuy(IPlayerController helper = null)
        {
            if (Phase != SessionPhase.Buying || WaitingForOpponent) return;
            PushUndo("auto-buy");
            Record("auto");
            int before = Game.BuyTurn(Me).Taken.Count;
            (helper ?? new TrivialAI()).TakeTurn(Game.BuyTurn(Me));
            var added = Game.BuyTurn(Me).Taken.Skip(before).ToList();
            Message = added.Count == 0 ? "Auto-buy found nothing worth buying." : "Auto-buy: " + string.Join(", ", added.Select(Describe)) + ".";
            Notify();
        }

        /// <summary>Ends your buy phase: the opponent buys, then the fight is set up (step it, or skip).</summary>
        /// <summary>Take item <paramref name="index"/> of your current item offer.</summary>
        public void ChooseItem(int index)
        {
            if (Phase != SessionPhase.Buying || WaitingForOpponent) return;
            var offer = Game.Players[Me].PendingOffer;
            if (offer != null) { Record($"item|{index}"); undo.Clear(); }   // an item can't be undone, nor anything before it
            if (offer != null && Game.ChooseItem(Me, index))
            {
                Message = $"You take the {offer[index].Name}: {offer[index].Description}";
                myItemChoice = index;
            }
            Notify();
        }

        public void EndTurn()
        {
            if (Phase != SessionPhase.Buying || WaitingForOpponent) return;
            if (Game.Rules.Map?.BeforeFight?.Invoke(Game.Players[Me]) is string first)   // campaign (Mages 1): choose a Golem part first
            {
                Message = first;
                Notify();
                return;
            }
            Record("end");
            undo.Clear();
            if (Online)
            {
                // Your turn goes to the other player; the fight starts once theirs is here (it may already be).
                var mine = Game.BuyTurn(Me).Taken.Select(Openings.Encode);
                WaitingForOpponent = true;
                Message = $"Waiting for {OpponentName} to finish their turn…";
                Outgoing?.Invoke($"turn|{Game.Round}|{myItemChoice}|{string.Join(";", mine)}");
                StartOnlineFight();
                Notify();
                return;
            }
            Game.RunController(Opponent);
            Game.RunAllies();   // campaign, Inferno maps
            Fight = Game.BeginFight();
            Phase = SessionPhase.Fighting;
            Message = "";
            if (Fight.IsOver) FinishFight();
            Notify();
        }

        // ---------- Fortress 3: two fronts ----------

        /// <summary>Your split for this round's two fronts (unit name -> copies on the second front), or null for the even split.</summary>
        public void SetFronts(IReadOnlyDictionary<string, int> second)
        {
            if (Phase != SessionPhase.Buying || Game?.Rules.Map == null || !Game.Rules.Map.TwoFronts) return;
            var you = Game.Players[Me];
            you.SecondFront = second == null ? null : second.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
            Record("fronts|" + EncodeFronts(you.SecondFront));
            Notify();
        }

        /// <summary>Moves one of your units to front 1 or 2 (starting from the even split if you haven't changed it).</summary>
        public void MoveToFront(UnitDef unit, int front)
        {
            var you = Game?.Players[Me];
            if (you == null) return;
            var (_, two) = Fronts.Split(you.Army, you.SecondFront);
            var counts = two.GroupBy(u => u.Name).ToDictionary(g => g.Key, g => g.Count());
            counts.TryGetValue(unit.Name, out int n);
            counts[unit.Name] = front == 2 ? Math.Min(you.Army.Count(u => u.Name == unit.Name), n + 1) : Math.Max(0, n - 1);
            SetFronts(counts);
        }

        static string EncodeFronts(IReadOnlyDictionary<string, int> second) =>
            second == null ? "" : string.Join(";", second.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));

        static Dictionary<string, int> DecodeFronts(string s) => s.Length == 0 ? null
            : s.Split(';').Select(x => x.Split('=')).ToDictionary(x => x[0], x => int.Parse(x[1]));

        /// <summary>After the first front: on to the second (true), or nothing left (false).</summary>
        bool NextFront()
        {
            var second = Game.SecondFront;
            if (second == null || Fight == second || second.IsOver) return false;
            string first = Fight.Result.Outcome == FightOutcome.Draw ? "a draw" : (Fight.Result.Outcome == FightOutcome.AWins) == (Me == 0) ? "you held it" : "it broke";
            Fight = second;
            Message = $"The first front is over: {first}. Now the second front.";
            return true;
        }

        // ---------- fight ----------

        /// <summary>Plays one activation. Returns false when there is nothing left to play.</summary>
        public bool StepFight()
        {
            if (Phase != SessionPhase.Fighting) return false;
            Record("step");
            Fight.Step();
            if (Fight.IsOver && !NextFront()) FinishFight();
            Notify();
            return true;
        }

        public void SkipFight()
        {
            if (Phase != SessionPhase.Fighting) return;
            Record("skip");
            while (!Fight.IsOver) Fight.Step();
            if (NextFront()) while (!Fight.IsOver) Fight.Step();   // Fortress 3: both fronts
            FinishFight();
            Notify();
        }

        void FinishFight()
        {
            Game.EndRound();
            var r = Game.History.Count > 0 ? Game.History[Game.History.Count - 1].FightResult : Fight.Result;   // Fortress 3: both fronts together
            int o = Outcome(r);
            string what = o == 0 ? "Draw: nobody scores" : o > 0 ? "You win the fight: +1 point" : $"You lose the fight: {(Online ? OpponentName : "the opponent")} scores";
            if (r.FrontOutcomes != null)
            {
                string Front(FightOutcome f) => Fronts.Held(f, Me) ? (f == FightOutcome.Draw ? "held (a draw)" : "held") : "lost";
                what = $"Front 1 {Front(r.FrontOutcomes[0])}, front 2 {Front(r.FrontOutcomes[1])}. " + (o == 0 ? "Nobody scores" : o > 0 ? "Both held: +1 point" : "Both lost: Inferno scores");
            }
            Message = $"{what}. Score {Game.Players[Me].Points}–{Game.Players[Them].Points}.";
            Phase = Game.IsOver ? SessionPhase.GameOver : SessionPhase.FightOver;
            if (Online)
            {
                // a fingerprint of the game after each fight: both sides compare (Desync says if they differ)
                myChecks[Game.Round] = StateHash();
                Outgoing?.Invoke($"check|{Game.Round}|{myChecks[Game.Round]}");
                CompareChecks(Game.Round);
            }
        }

        public void NextRound()
        {
            if (Phase != SessionPhase.FightOver) return;
            Record("next");
            Game.BeginRound();
            Fight = null;
            Phase = SessionPhase.Buying;
            Message = (Game.Rules.Map?.SeatIncome != null || Game.Rules.Map?.SeatBonus != null ? $"Round {Game.Round}: you get +{Game.Players[Me].RoundIncome} gold." : $"Round {Game.Round}: both players get +{Game.CurrentIncome} gold.") + (Game.CurrentModifier != null ? $" {Game.CurrentModifier}." : "")
                + (Game.ActiveBattlefield != null ? $" Battlefield: {Game.ActiveBattlefield.Name} ({Game.BattlefieldRoundsLeft} round{(Game.BattlefieldRoundsLeft == 1 ? "" : "s")} left)." : "");
            Notify();
        }

        /// <summary>The latest fight from its start, to watch again (null if there is none to replay).</summary>
        public Fight ReplayLastFight() => Game?.ReplayLastFight();

        public bool CanReplayFight => Game != null && Game.HasReplay;

        /// <summary>Events of the most recent activation (what just happened).</summary>
        public IEnumerable<FightEvent> LastStepEvents =>
            Fight == null ? Enumerable.Empty<FightEvent>() : Fight.Events.Where(e => e.Turn == Fight.Activations || e.Type == FightEventType.FightEnd && e.Turn == Fight.Activations);

        public static string Describe(TurnAction a)
        {
            switch (a.Kind)
            {
                case TurnActionKind.Build: return $"build the T{a.Tier} building";
                case TurnActionKind.BuildUpgrade: return $"build the T{a.Tier}.5 building";
                case TurnActionKind.Buy: return $"buy a {a.Unit.Name}";
                case TurnActionKind.BuildFaction: return a.Tier == 3 ? "build your faction's unique building" : $"build Pairing {(a.Tier == 1 ? "I" : "II")}";
                case TurnActionKind.Hire: return $"hire the {a.Unit.Name}";
                case TurnActionKind.BuyItem: return $"buy the {a.Item.Name}";
                case TurnActionKind.BuildExtra: return Extras.Named(a.Extra)?.Potion ?? false ? $"brew a {a.Extra}" : $"build the {a.Extra}";
                case TurnActionKind.CorpseBuy: return $"raise a {a.Unit.Name}";
                case TurnActionKind.Sell: return $"sell a {a.Unit.Name}";
                case TurnActionKind.Loan: return "take a loan";
                case TurnActionKind.Deposit: return $"deposit {a.Tier} gold in the Bank";
                case TurnActionKind.Invest: return $"buy a crystal for {a.Tier} gold";
                case TurnActionKind.CorpseUpgrade: return $"upgrade a {a.Unit.Name} to {a.Unit.Line.Upgrade.Name} with corpses";
                case TurnActionKind.GraveUpgrade: return $"buy {a.Item.Name} with corpses";
                case TurnActionKind.GuildHire: return $"hire the {a.Unit.Name} from the Mercenary Guild";
                case TurnActionKind.CorpsePay: return a.Tier != 0 ? "pay for buildings with corpses" : "keep your corpses";
                case TurnActionKind.MapAction: return $"build the {a.Extra}";
                default: return $"upgrade a {a.Unit.Name} to {a.Unit.Line.Upgrade.Name}";
            }
        }

        void Notify() => Changed?.Invoke();

        /// <summary>Your seat: decisions come from the UI, not from TakeTurn.</summary>
        sealed class HumanSeat : IPlayerController
        {
            public string Name => "You";
            public void TakeTurn(TurnContext turn) { }
        }

        /// <summary>Online: the other player's seat. Their decisions arrive as messages, never from TakeTurn.</summary>
        sealed class RemoteSeat : IPlayerController
        {
            public RemoteSeat(string name) { Name = name; }
            public string Name { get; }
            public void TakeTurn(TurnContext turn) { }
        }
    }
}
