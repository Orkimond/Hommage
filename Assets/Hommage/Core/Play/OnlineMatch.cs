using System;
using System.Collections.Concurrent;
using System.Linq;

namespace Hommage.Core.Play
{
    /// <summary>A two-way connection that carries one line of text per message (TCP between two devices, or in memory in tests).</summary>
    public interface IMessageLink
    {
        bool Connected { get; }
        /// <summary>Why the link closed (null while it's fine).</summary>
        string Error { get; }
        void Send(string line);
        bool TryReceive(out string line);
        void Close();
    }

    /// <summary>
    /// An online game between two people (user, 24 Dec: play my brothers). The host listens, the guest connects and says
    /// hello with its version, name, faction and hero; the host checks the versions match, settles any "Random" choice
    /// and the seed, and sends the start. From then on both sides play the same deterministic game locally: only each
    /// player's turn (item choice and purchases) and a fingerprint after every fight travel.
    /// </summary>
    public sealed class OnlineMatch
    {
        /// <summary>Bump when the messages change.</summary>
        public const int Protocol = 1;
        public enum State { Handshake, Playing, Ended, Failed }

        readonly GameSession session;
        readonly IMessageLink link;
        readonly bool host;
        readonly string version, myName, myFaction, myHero;
        readonly string[] factions;
        readonly Random random;
        bool helloSent;

        public State Status { get; private set; } = State.Handshake;
        public string Error { get; private set; }
        public string OpponentName { get; private set; } = "";
        public bool IsHost => host;

        /// <param name="version">Must match on both sides (the app's version and data), or the host refuses.</param>
        /// <param name="factions">The factions a "Random" choice picks from.</param>
        public OnlineMatch(GameSession session, IMessageLink link, bool host, string version, string name, string faction, string hero, string[] factions, int? seed = null)
        {
            this.session = session;
            this.link = link;
            this.host = host;
            this.version = Clean(version);
            myName = Clean(string.IsNullOrWhiteSpace(name) ? (host ? "Host" : "Guest") : name);
            myFaction = faction;
            myHero = hero ?? "";
            this.factions = factions;
            random = seed.HasValue ? new Random(seed.Value) : new Random();
            session.Outgoing += Send;
        }

        static string Clean(string s) => new string((s ?? "").Where(c => c != '|' && c != '\n' && c != '\r').Take(24).ToArray()).Trim();

        void Send(string line)
        {
            if (link.Connected) link.Send(line);
        }

        /// <summary>Call often (every frame): sends the hello once connected, handles what arrived, notices a lost connection.</summary>
        public void Poll()
        {
            if (Status == State.Ended || Status == State.Failed) return;
            if (!host && !helloSent && link.Connected)
            {
                link.Send($"hello|{Protocol}|{version}|{myName}|{myFaction}|{myHero}");
                helloSent = true;
            }
            while (link.TryReceive(out var line)) Handle(line);
            if (!link.Connected && Status != State.Ended && Status != State.Failed)
            {
                Status = State.Failed;
                Error = link.Error ?? "The connection was lost.";
            }
        }

        void Handle(string line)
        {
            var p = line.Split('|');
            switch (p[0])
            {
                case "hello" when host && Status == State.Handshake:
                    if (p.Length < 6 || p[1] != Protocol.ToString() || p[2] != version)
                    {
                        link.Send("error|Your game isn't the same version as the host's: update both to the same build.");
                        Fail("They have a different version of the game: update both to the same build.");
                        return;
                    }
                    OpponentName = string.IsNullOrEmpty(p[3]) ? "Guest" : p[3];
                    string f0 = Resolve(myFaction), f1 = Resolve(p[4]);
                    string h0 = HeroFor(f0, myHero), h1 = HeroFor(f1, p[5]);
                    ulong seed = ((ulong)(uint)random.Next() << 32) | (uint)random.Next();
                    link.Send($"start|{seed}|{f0}|{h0}|{f1}|{h1}|{myName}");
                    session.StartOnline(0, f0, h0, f1, h1, seed, OpponentName);
                    Status = State.Playing;
                    break;
                case "start" when !host && Status == State.Handshake && p.Length >= 7:
                    OpponentName = string.IsNullOrEmpty(p[6]) ? "Host" : p[6];
                    session.StartOnline(1, p[2], p[3], p[4], p[5], ulong.Parse(p[1]), OpponentName);
                    Status = State.Playing;
                    break;
                case "turn":
                case "check":
                    if (Status == State.Playing) session.ReceiveRemote(line);
                    break;
                case "error":
                    Fail(p.Length > 1 ? p[1] : "The other player refused the game.");
                    break;
                case "bye":
                    Status = State.Ended;
                    Error = $"{(OpponentName.Length > 0 ? OpponentName : "The other player")} left the game.";
                    link.Close();
                    break;
            }
        }

        string Resolve(string faction) =>
            string.IsNullOrEmpty(faction) || faction == "Random" || !factions.Contains(faction) ? factions[random.Next(factions.Length)] : faction;

        /// <summary>A hero that belongs to the faction, or "" (random, drawn by the game from the shared seed).</summary>
        static string HeroFor(string faction, string hero)
        {
            var h = Hommage.Core.Economy.Heroes.Named(hero ?? "");
            return h != null && h.Faction == faction && Hommage.Core.Economy.Heroes.For(faction).Contains(h) ? h.Name : "";
        }

        void Fail(string why)
        {
            Status = State.Failed;
            Error = why;
            link.Close();
        }

        /// <summary>Leave the game: tells the other player, closes the link.</summary>
        public void Leave()
        {
            if (link.Connected) link.Send("bye");
            link.Close();
            if (Status != State.Failed) Status = State.Ended;
            session.Outgoing -= Send;
        }
    }

    /// <summary>Two connected ends in memory (tests, and trying the online flow on one machine).</summary>
    public sealed class MemoryLink : IMessageLink
    {
        readonly ConcurrentQueue<string> inbox = new ConcurrentQueue<string>();
        MemoryLink other;
        bool open = true;

        public static (MemoryLink a, MemoryLink b) Pair()
        {
            var a = new MemoryLink();
            var b = new MemoryLink();
            a.other = b;
            b.other = a;
            return (a, b);
        }

        public bool Connected => open && other != null && other.open;
        public string Error => Connected ? null : "The other side closed the link.";
        public void Send(string line) { if (Connected) other.inbox.Enqueue(line); }
        public bool TryReceive(out string line) => inbox.TryDequeue(out line);
        public void Close() { open = false; }
    }
}
