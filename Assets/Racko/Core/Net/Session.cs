using System;

namespace Racko.Core.Net
{
    public enum SeatKind : byte { Open, Human, Bot }

    public sealed class Seat
    {
        public SeatKind Kind;
        public string Name = "";
        /// <summary>Host only: the connection this human player is on (-1: the host itself, or a bot).</summary>
        public int Peer = -1;
        /// <summary>The player's Steam account (for their profile picture), 0 if none.</summary>
        public ulong SteamId;
    }

    /// <summary>
    /// A game between up to four players: the lobby (seats, bots) and then the match. The host is in charge: players
    /// send it what they want to do, it checks the move is allowed, applies it and sends it to everyone, numbered,
    /// with a checksum of the match afterwards. Everyone started from the same shuffled deck (the seed), so applying the
    /// same moves keeps every PC's match identical. The host also plays the bots. A player who leaves mid-match is
    /// replaced by a bot so the others can finish.
    ///
    /// Offline play is the same thing with no connection (<see cref="Offline"/>).
    /// </summary>
    public sealed class Session
    {
        /// <summary>Bump this whenever the rules or messages change: different versions can't play together.</summary>
        public const int Version = 1; // 1: first version

        public readonly bool IsHost;
        /// <summary>Your seat (the player number in the match), -1 until the host has given you one.</summary>
        public int Me { get; private set; }
        public readonly Seat[] Seats = new Seat[Match.MaxPlayers];
        public Match Match { get; private set; }
        /// <summary>How many moves have been applied this match.</summary>
        public uint Applied { get; private set; }
        /// <summary>Why the game can't go on (refused, host gone, out of step), or null.</summary>
        public string Problem { get; private set; }

        /// <summary>A move was applied (to animate it).</summary>
        public Action<Move> OnMove;
        /// <summary>A match started.</summary>
        public Action OnStart;
        /// <summary>Something to tell the players ("Sam left, a bot takes over").</summary>
        public Action<string> OnNote;

        private readonly ITransport _t;

        private Session(ITransport t, bool host)
        {
            _t = t;
            IsHost = host;
            Me = -1;
            for (var k = 0; k < Seats.Length; k++) Seats[k] = new Seat();
        }

        public static Session Host(ITransport t, string name, ulong steamId = 0)
        {
            var s = new Session(t, true) { Me = 0 };
            s.Seats[0].Kind = SeatKind.Human;
            s.Seats[0].Name = name;
            s.Seats[0].SteamId = steamId;
            return s;
        }

        public static Session Join(ITransport t, string name, ulong steamId = 0)
        {
            var s = new Session(t, false) { _name = name, _steam = steamId };
            s.Hello();
            return s;
        }

        private string _name;
        private ulong _steam;

        /// <summary>Player: (again) ask the host for a seat. Harmless to repeat.</summary>
        public void Hello()
        {
            if (IsHost || _t == null) return;
            _t.Send(0, new Writer(Msg.Hello).U16(Version).Str(_name).U64(_steam).Done());
        }

        /// <summary>Just you and bots, no connection.</summary>
        public static Session Offline(string name, int bots)
        {
            var s = Host(null, name);
            for (var k = 0; k < bots; k++) s.AddBot();
            return s;
        }

        public bool Online { get { return _t != null; } }
        public bool Playing { get { return Match != null; } }

        public int Occupied
        {
            get { var n = 0; foreach (var s in Seats) if (s.Kind != SeatKind.Open) n++; return n; }
        }

        public bool IsBot(int seat) { return seat >= 0 && seat < Seats.Length && Seats[seat].Kind == SeatKind.Bot; }

        // ------------------------------------------------------------------ host: lobby

        private static readonly string[] BotNames = { "Bea", "Clyde", "Dot", "Gus", "Ivy", "Moe", "Pip", "Rex", "Sal", "Tess" };
        private int _botName;

        public void AddBot()
        {
            if (!IsHost || Playing) return;
            foreach (var s in Seats)
            {
                if (s.Kind != SeatKind.Open) continue;
                s.Kind = SeatKind.Bot;
                s.Name = BotNames[_botName++ % BotNames.Length] + " (bot)";
                s.Peer = -1;
                s.SteamId = 0;
                SendSeats();
                return;
            }
        }

        /// <summary>Host: take a bot out (or send a player away).</summary>
        public void Clear(int seat)
        {
            if (!IsHost || Playing || seat <= 0 || seat >= Seats.Length) return;
            var s = Seats[seat];
            if (s.Kind == SeatKind.Human && s.Peer >= 0 && _t != null) _t.Send(s.Peer, new Writer(Msg.Refuse).Str("The host removed you from the game.").Done());
            s.Kind = SeatKind.Open; s.Name = ""; s.Peer = -1; s.SteamId = 0;
            SendSeats();
        }

        /// <summary>The host can deal: in the lobby, or when a match is over (play again).</summary>
        public bool CanBegin { get { return IsHost && (!Playing || Match.Phase == Phase.GameOver) && Occupied >= Match.MinPlayers; } }

        /// <summary>Host: deal! (<paramref name="seed"/>: any number; a new one each match.)</summary>
        public void Begin(ulong seed)
        {
            if (!CanBegin) return;
            // close the gaps so players are seats 0..n-1 (the host stays seat 0)
            var w = 0;
            for (var r = 0; r < Seats.Length; r++)
            {
                if (Seats[r].Kind == SeatKind.Open) continue;
                if (w != r) { var t = Seats[w]; Seats[w] = Seats[r]; Seats[r] = t; }
                w++;
            }
            SendSeats();
            Start(Occupied, seed);
            Broadcast(new Writer(Msg.Start).U8(Occupied).U64(seed).Done());
        }

        /// <summary>Host: stop the match and go back to the lobby.</summary>
        public void BackToLobby()
        {
            if (!IsHost || !Playing) return;
            Match = null;
            Applied = 0;
            // players who left mid-match (now bots) stay as bots; the host can remove them
            Broadcast(new Writer(Msg.ToLobby).Done());
            SendSeats();
        }

        private void Start(int players, ulong seed)
        {
            Match = new Match(players, seed);
            Applied = 0;
            if (OnStart != null) OnStart();
        }

        // ------------------------------------------------------------------ moves

        /// <summary>
        /// Do something as player <paramref name="a"/>.Player: you, or (host only) a bot. The host applies it straight
        /// away; a player sends it to the host and waits to hear it back.
        /// </summary>
        public void Do(Act a)
        {
            if (!Playing || !Match.Legal(a)) return;
            if (IsHost)
            {
                if (a.Player != Me && !IsBot(a.Player) && a.Kind != ActKind.NextRound) return;
                Commit(a);
            }
            else if (a.Player == Me && _t != null)
            {
                _t.Send(0, new Writer(Msg.Act).U8(a.Player).U8((int)a.Kind).U8(a.Slot).Done());
            }
        }

        /// <summary>Waiting to hear back from the host about a move we sent (so the table doesn't let you click twice).</summary>
        public bool Waiting { get { return !IsHost && _sentAt == Applied && _sent; } }
        private bool _sent;
        private uint _sentAt;

        public void MarkSent() { _sent = true; _sentAt = Applied; }

        private void Commit(Act a)
        {
            var m = Match.Apply(a);
            Applied++;
            Broadcast(new Writer(Msg.Act).U32(Applied).U8(a.Player).U8((int)a.Kind).U8(a.Slot).U32(Match.Checksum()).Done());
            if (OnMove != null) OnMove(m);
        }

        // ------------------------------------------------------------------ messages

        /// <summary>Call every frame: reads what came in.</summary>
        public void Tick()
        {
            if (_t == null) return;
            int peer;
            byte[] data;
            while (_t.Receive(out peer, out data))
            {
                try { if (IsHost) HostGot(peer, data); else PlayerGot(data); }
                catch (Exception) { /* a broken message: ignore it */ }
            }
            while (_t.Dropped(out peer))
            {
                if (IsHost) HostLost(peer);
                else if (Problem == null) Problem = "The host left the game.";
            }
        }

        private void HostGot(int peer, byte[] data)
        {
            var r = new Reader(data);
            switch (r.Kind)
            {
                case Msg.Hello:
                {
                    var version = r.U16();
                    var name = r.Str();
                    var steam = r.U64();
                    if (version != Version) { Refuse(peer, "You and the host have different versions of the game. Restart it to update."); return; }
                    if (Playing) { Refuse(peer, "A game is already being played here. Try again when it's over."); return; }
                    foreach (var s in Seats) if (s.Kind == SeatKind.Human && s.Peer == peer) { SendSeats(); return; } // said hello twice
                    foreach (var s in Seats)
                    {
                        if (s.Kind != SeatKind.Open) continue;
                        s.Kind = SeatKind.Human; s.Name = Clean(name); s.Peer = peer; s.SteamId = steam;
                        SendSeats();
                        if (OnNote != null) OnNote(s.Name + " joined.");
                        return;
                    }
                    Refuse(peer, "This game is full.");
                    return;
                }
                case Msg.Act:
                {
                    if (!Playing) return;
                    var a = new Act(r.U8(), (ActKind)r.U8(), r.U8());
                    var seat = SeatOf(peer);
                    // you can only move for yourself (between rounds, anyone can deal the next one)
                    if (seat < 0 || (a.Player != seat && a.Kind != ActKind.NextRound)) return;
                    if (a.Kind == ActKind.NextRound) a.Player = (byte)seat;
                    if (Match.Legal(a)) Commit(a);
                    return;
                }
            }
        }

        private void HostLost(int peer)
        {
            var seat = SeatOf(peer);
            if (seat < 0) return;
            var s = Seats[seat];
            var name = s.Name;
            if (Playing)
            {
                s.Kind = SeatKind.Bot; s.Peer = -1;
                s.Name = name + " (bot)";
                if (OnNote != null) OnNote(name + " left. A bot plays for them.");
            }
            else
            {
                s.Kind = SeatKind.Open; s.Name = ""; s.Peer = -1; s.SteamId = 0;
                if (OnNote != null) OnNote(name + " left.");
            }
            SendSeats();
        }

        private void PlayerGot(byte[] data)
        {
            var r = new Reader(data);
            switch (r.Kind)
            {
                case Msg.Seats:
                {
                    Me = r.U8();
                    for (var k = 0; k < Seats.Length; k++)
                    {
                        Seats[k].Kind = (SeatKind)r.U8();
                        Seats[k].Name = r.Str();
                        Seats[k].SteamId = r.U64();
                    }
                    return;
                }
                case Msg.Start:
                {
                    var players = r.U8();
                    var seed = r.U64();
                    _sent = false;
                    Start(players, seed);
                    return;
                }
                case Msg.Act:
                {
                    if (!Playing) return;
                    var number = r.U32();
                    var a = new Act(r.U8(), (ActKind)r.U8(), r.U8());
                    var sum = r.U32();
                    if (number != Applied + 1 || !Match.Legal(a)) { OutOfStep(); return; }
                    var m = Match.Apply(a);
                    Applied = number;
                    _sent = false;
                    if (Match.Checksum() != sum) { OutOfStep(); return; }
                    if (OnMove != null) OnMove(m);
                    return;
                }
                case Msg.Refuse:
                    Problem = r.Str();
                    return;
                case Msg.ToLobby:
                    Match = null;
                    Applied = 0;
                    _sent = false;
                    return;
            }
        }

        private void OutOfStep()
        {
            if (Problem == null) Problem = "Your game got out of step with the host's. Leave and join again.";
        }

        private void Refuse(int peer, string why) { _t.Send(peer, new Writer(Msg.Refuse).Str(why).Done()); }

        private int SeatOf(int peer)
        {
            for (var k = 0; k < Seats.Length; k++) if (Seats[k].Kind == SeatKind.Human && Seats[k].Peer == peer && peer >= 0) return k;
            return -1;
        }

        private void SendSeats()
        {
            if (_t == null) return;
            foreach (var to in Seats)
            {
                if (to.Kind != SeatKind.Human || to.Peer < 0) continue;
                var w = new Writer(Msg.Seats).U8(Array.IndexOf(Seats, to));
                foreach (var s in Seats) w.U8((int)s.Kind).Str(s.Name).U64(s.SteamId);
                _t.Send(to.Peer, w.Done());
            }
        }

        private void Broadcast(byte[] data)
        {
            if (_t == null) return;
            foreach (var s in Seats) if (s.Kind == SeatKind.Human && s.Peer >= 0) _t.Send(s.Peer, data);
        }

        private static string Clean(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Player";
            return name.Length > 24 ? name.Substring(0, 24) : name;
        }

        public void Close()
        {
            if (_t != null) _t.Close();
        }
    }
}
