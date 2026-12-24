using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Hommage.Core.Play;

namespace Hommage.UnityUI
{
    /// <summary>
    /// Online play over the network (user, 24 Dec: play my brothers): one TCP connection between the two devices, one line
    /// of text per message. Reading happens on a background thread; the game polls <see cref="TryReceive"/> each frame.
    /// </summary>
    public sealed class TcpLink : IMessageLink
    {
        readonly TcpClient client;
        readonly NetworkStream stream;
        readonly ConcurrentQueue<string> inbox = new ConcurrentQueue<string>();
        readonly object sendLock = new object();
        volatile bool connected = true;
        volatile string error;

        public TcpLink(TcpClient client)
        {
            this.client = client;
            client.NoDelay = true;
            stream = client.GetStream();
            new Thread(ReadLoop) { IsBackground = true, Name = "Hommage net read" }.Start();
        }

        void ReadLoop()
        {
            try
            {
                var reader = new StreamReader(stream, new UTF8Encoding(false));
                string line;
                while (connected && (line = reader.ReadLine()) != null) inbox.Enqueue(line);
                if (connected) error = "The other player disconnected.";
            }
            catch (Exception e) { if (connected) error = "The connection was lost (" + e.Message + ")."; }
            connected = false;
        }

        public bool Connected => connected;
        public string Error => error;

        public void Send(string line)
        {
            if (!connected) return;
            try
            {
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                lock (sendLock) stream.Write(bytes, 0, bytes.Length);
            }
            catch (Exception e)
            {
                error = "The connection was lost (" + e.Message + ").";
                connected = false;
            }
        }

        public bool TryReceive(out string line) => inbox.TryDequeue(out line);

        public void Close()
        {
            connected = false;
            try { client.Close(); } catch (Exception) { }
        }
    }

    /// <summary>Hosting: waits for one player on TCP port 47800, and answers "who's hosting?" on the Wi-Fi (UDP 47801).</summary>
    public sealed class NetHost
    {
        public const int Port = 47800, DiscoveryPort = 47801;
        TcpListener listener;
        UdpClient discovery;
        volatile TcpLink accepted;
        volatile string error;
        volatile bool running;
        string advert = "";

        public string Error => error;

        /// <param name="advertText">What the Wi-Fi search shows for this game ("name|faction").</param>
        public void Start(string advertText)
        {
            advert = advertText;
            running = true;
            listener = new TcpListener(IPAddress.Any, Port);
            listener.Start();
            new Thread(AcceptLoop) { IsBackground = true, Name = "Hommage net host" }.Start();
            try
            {
                discovery = new UdpClient();
                discovery.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                discovery.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                new Thread(DiscoveryLoop) { IsBackground = true, Name = "Hommage net discovery" }.Start();
            }
            catch (Exception) { discovery = null; }   // the search is a convenience: typing the address still works
        }

        void AcceptLoop()
        {
            try
            {
                var c = listener.AcceptTcpClient();
                if (running) accepted = new TcpLink(c);
                else c.Close();
            }
            catch (Exception e) { if (running) error = "Hosting stopped (" + e.Message + ")."; }
        }

        void DiscoveryLoop()
        {
            while (running)
            {
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var data = discovery.Receive(ref from);
                    if (Encoding.UTF8.GetString(data) != "HOMMAGE?") continue;
                    var reply = Encoding.UTF8.GetBytes("HOMMAGE!|" + advert);
                    discovery.Send(reply, reply.Length, from);
                }
                catch (Exception) { if (!running) break; Thread.Sleep(50); }
            }
        }

        /// <summary>The player who joined (once), or null so far.</summary>
        public TcpLink TakeConnection()
        {
            var a = accepted;
            accepted = null;
            return a;
        }

        public void Stop()
        {
            running = false;
            try { listener?.Stop(); } catch (Exception) { }
            try { discovery?.Close(); } catch (Exception) { }
        }

        /// <summary>
        /// This device's addresses to tell the other player (the one used for the internet first). No packet is sent: the
        /// UDP "connect" only asks the system which network it would use.
        /// </summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<string>();
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 65530);
                    if (s.LocalEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address)) list.Add(ep.Address.ToString());
                }
            }
            catch (Exception) { }
            try
            {
                foreach (var a in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !list.Contains(a.ToString())) list.Add(a.ToString());
            }
            catch (Exception) { }
            return list;
        }
    }

    /// <summary>Joining: connects to the host's address (in the background, 8 seconds at most).</summary>
    public sealed class NetJoin
    {
        volatile TcpLink link;
        volatile string error;
        volatile bool done;

        public bool Done => done;
        public TcpLink Link => link;
        public string Error => error;

        /// <param name="address">"192.168.1.5", "192.168.1.5:47800" or a host name.</param>
        public NetJoin(string address)
        {
            string host = (address ?? "").Trim();
            int port = NetHost.Port;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host.Substring(colon + 1), out int p)) { port = p; host = host.Substring(0, colon); }
            new Thread(() =>
            {
                try
                {
                    var c = new TcpClient(AddressFamily.InterNetwork);
                    var ar = c.BeginConnect(host, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(8000)) { c.Close(); error = $"No game answered at {host} (port {port})."; }
                    else { c.EndConnect(ar); link = new TcpLink(c); }
                }
                catch (Exception e) { error = $"Couldn't connect to {host}: {e.Message}"; }
                done = true;
            }) { IsBackground = true, Name = "Hommage net join" }.Start();
        }
    }

    /// <summary>Looks for games hosted on the same Wi-Fi for 2.5 seconds (a broadcast; hosts answer directly).</summary>
    public sealed class NetDiscovery
    {
        readonly ConcurrentDictionary<string, string> found = new ConcurrentDictionary<string, string>();
        volatile bool done;

        public bool Done => done;
        /// <summary>Address and what the host advertises ("name|faction").</summary>
        public List<KeyValuePair<string, string>> Found => found.ToList();

        public NetDiscovery()
        {
            new Thread(() =>
            {
                try
                {
                    using (var udp = new UdpClient())
                    {
                        udp.EnableBroadcast = true;
                        udp.Client.ReceiveTimeout = 400;
                        var ask = Encoding.UTF8.GetBytes("HOMMAGE?");
                        var until = DateTime.UtcNow.AddSeconds(2.5);
                        for (int i = 0; DateTime.UtcNow < until; i++)
                        {
                            if (i % 3 == 0) udp.Send(ask, ask.Length, new IPEndPoint(IPAddress.Broadcast, NetHost.DiscoveryPort));
                            try
                            {
                                var from = new IPEndPoint(IPAddress.Any, 0);
                                var text = Encoding.UTF8.GetString(udp.Receive(ref from));
                                if (text.StartsWith("HOMMAGE!|")) found[from.Address.ToString()] = text.Substring(9);
                            }
                            catch (SocketException) { }
                        }
                    }
                }
                catch (Exception) { }
                done = true;
            }) { IsBackground = true, Name = "Hommage net search" }.Start();
        }
    }
}
