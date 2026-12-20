using System;
using System.Collections.Generic;
using System.Text;

namespace Racko.Core.Net
{
    /// <summary>
    /// Something that carries messages between the host and the players (Steam in the game, <see cref="Loopback"/> in
    /// tests). Messages arrive whole, in order, and reliably. Peer 0 is the host as seen by a player; the host sees each
    /// player as a number from 1 up.
    /// </summary>
    public interface ITransport
    {
        void Send(int peer, byte[] data);
        /// <summary>The next message that came in, if any.</summary>
        bool Receive(out int peer, out byte[] data);
        /// <summary>A peer whose connection closed, if any.</summary>
        bool Dropped(out int peer);
        void Close();
    }

    /// <summary>An in-memory transport for tests: <see cref="Host"/> and any number of <see cref="Join"/>ed players.</summary>
    public sealed class Loopback
    {
        private sealed class End : ITransport
        {
            public Loopback Hub;
            public int Id; // 0 = host
            public readonly Queue<KeyValuePair<int, byte[]>> Inbox = new Queue<KeyValuePair<int, byte[]>>();
            public readonly Queue<int> Gone = new Queue<int>();
            public bool Closed;

            public void Send(int peer, byte[] data)
            {
                if (Closed) return;
                End to;
                if (Id == 0) { if (!Hub._players.TryGetValue(peer, out to)) return; }
                else to = Hub._host;
                if (to == null || to.Closed) return;
                to.Inbox.Enqueue(new KeyValuePair<int, byte[]>(Id == 0 ? 0 : Id, (byte[])data.Clone()));
            }

            public bool Receive(out int peer, out byte[] data)
            {
                if (Inbox.Count == 0) { peer = 0; data = null; return false; }
                var m = Inbox.Dequeue();
                peer = m.Key; data = m.Value;
                return true;
            }

            public bool Dropped(out int peer)
            {
                if (Gone.Count == 0) { peer = 0; return false; }
                peer = Gone.Dequeue();
                return true;
            }

            public void Close()
            {
                if (Closed) return;
                Closed = true;
                if (Id == 0) { foreach (var p in Hub._players.Values) p.Gone.Enqueue(0); }
                else if (Hub._host != null) Hub._host.Gone.Enqueue(Id);
            }
        }

        private End _host;
        private readonly Dictionary<int, End> _players = new Dictionary<int, End>();
        private int _next = 1;

        public ITransport Host() { _host = new End { Hub = this, Id = 0 }; return _host; }

        public ITransport Join()
        {
            var e = new End { Hub = this, Id = _next++ };
            _players[e.Id] = e;
            return e;
        }
    }

    /// <summary>Writes a message.</summary>
    public sealed class Writer
    {
        private readonly List<byte> _b = new List<byte>(64);
        public Writer(Msg kind) { _b.Add((byte)kind); }
        public Writer U8(int v) { _b.Add((byte)v); return this; }
        public Writer U16(int v) { _b.Add((byte)v); _b.Add((byte)(v >> 8)); return this; }
        public Writer U32(uint v) { for (var k = 0; k < 4; k++) _b.Add((byte)(v >> (8 * k))); return this; }
        public Writer U64(ulong v) { for (var k = 0; k < 8; k++) _b.Add((byte)(v >> (8 * k))); return this; }
        public Writer Str(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s ?? "");
            var n = Math.Min(bytes.Length, 255);
            _b.Add((byte)n);
            for (var k = 0; k < n; k++) _b.Add(bytes[k]);
            return this;
        }
        public byte[] Done() { return _b.ToArray(); }
    }

    /// <summary>Reads a message (a short or broken one throws, and is ignored by the session).</summary>
    public sealed class Reader
    {
        private readonly byte[] _d;
        private int _at;
        public Reader(byte[] data) { _d = data; _at = 1; }
        public Msg Kind { get { return (Msg)_d[0]; } }
        public int U8() { return _d[_at++]; }
        public int U16() { var v = _d[_at] | (_d[_at + 1] << 8); _at += 2; return v; }
        public uint U32() { uint v = 0; for (var k = 0; k < 4; k++) v |= (uint)_d[_at + k] << (8 * k); _at += 4; return v; }
        public ulong U64() { ulong v = 0; for (var k = 0; k < 8; k++) v |= (ulong)_d[_at + k] << (8 * k); _at += 8; return v; }
        public string Str() { var n = _d[_at++]; var s = Encoding.UTF8.GetString(_d, _at, n); _at += n; return s; }
    }

    public enum Msg : byte
    {
        /// <summary>Player to host: version, name, Steam id.</summary>
        Hello = 1,
        /// <summary>Host to all: the seats (who's human, who's a bot) and which one is yours.</summary>
        Seats = 2,
        /// <summary>Host to all: a match starts (seed, number of players).</summary>
        Start = 3,
        /// <summary>Player to host: something I want to do. Host to all: something that was done (numbered, with a checksum).</summary>
        Act = 4,
        /// <summary>Host to a player: you can't join (and why).</summary>
        Refuse = 5,
        /// <summary>Host to all: back to the lobby (the match was stopped).</summary>
        ToLobby = 6,
    }
}
