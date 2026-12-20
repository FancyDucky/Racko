using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Racko.Core.Net;
using Steamworks;
using UnityEngine;

namespace Racko.Game
{
    /// <summary>
    /// Steam: starting it with the game, and finding each other through Steam lobbies (host a game, invite friends
    /// from the Steam overlay, browse open games, join from your friends list). The game itself then talks over
    /// <see cref="SteamTransport"/>, through Valve's relay network, so nobody has to forward ports.
    ///
    /// Until the game has its own Steam app id this uses Valve's shared test app (480, "Spacewar") from
    /// steam_appid.txt; Steam will say you're playing Spacewar. Two players need two Steam accounts.
    /// </summary>
    internal static class SteamNet
    {
        public static bool Ready { get; private set; }
        /// <summary>Why Steam isn't available, for the menu.</summary>
        public static string Problem { get; private set; }

        private static bool _tried;
        private static Callback<GameLobbyJoinRequested_t> _joinRequested;
        private static Callback<LobbyEnter_t> _lobbyEntered;
        private static Callback<GameRichPresenceJoinRequested_t> _presenceJoin;
        private static CallResult<LobbyCreated_t> _created;
        private static CallResult<LobbyMatchList_t> _listed;

        /// <summary>The Steam lobby we're in (hosting or joined), or nil.</summary>
        public static CSteamID Lobby { get; private set; }
        public static bool InLobby { get { return Ready && Lobby.IsValid() && Lobby != CSteamID.Nil; } }

        /// <summary>Entered someone else's lobby: connect to its owner (the host).</summary>
        public static Action<CSteamID> OnJoined;
        /// <summary>Our lobby is made (invites work from now on).</summary>
        public static Action OnHosted;
        public static Action<string> OnFailed;

        public sealed class Listing
        {
            public CSteamID Id;
            public string Name;
            public int Players, Max;
            public bool SameVersion, Playing;
        }
        public static readonly List<Listing> Found = new List<Listing>();
        public static bool Searching { get; private set; }

        /// <summary>Lobby keys. The test app is shared with lots of other games, so ours are marked with "game".</summary>
        private const string GameKey = "game", GameValue = "racko-tenup", VersionKey = "version";

        public static void Init()
        {
            if (_tried) return;
            _tried = true;
            if (Environment.GetEnvironmentVariable("RACKO_NOSTEAM") == "1") { Problem = "Steam is turned off (RACKO_NOSTEAM)."; return; }
            try
            {
                if (!Packsize.Test() || !DllCheck.Test()) { Problem = "Steam files are missing from the game folder."; return; }
                string message;
                var result = SteamAPI.InitEx(out message);
                if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
                {
                    Problem = result == ESteamAPIInitResult.k_ESteamAPIInitResult_NoSteamClient
                        ? "Steam isn't running. Start Steam and log in to play online."
                        : "Couldn't start Steam: " + message;
                    return;
                }
                Ready = true;
                SteamNetworkingUtils.InitRelayNetworkAccess(); // warm up the relay network early
                _joinRequested = Callback<GameLobbyJoinRequested_t>.Create(r => Join(r.m_steamIDLobby));
                _lobbyEntered = Callback<LobbyEnter_t>.Create(Entered);
                _created = CallResult<LobbyCreated_t>.Create(Created);
                _listed = CallResult<LobbyMatchList_t>.Create(Listed);
                // "Join game" from the Steam friends list while the game is running
                _presenceJoin = Callback<GameRichPresenceJoinRequested_t>.Create(r => JoinFromConnectString(r.m_rgchConnect));
                Debug.Log("Racko: Steam ready as " + SteamFriends.GetPersonaName());
            }
            catch (Exception ex)
            {
                Problem = "Couldn't start Steam (" + ex.GetType().Name + ").";
                Debug.LogWarning("Racko: " + ex);
            }
        }

        /// <summary>Started by accepting an invite while the game was closed: the lobby is on the command line.</summary>
        public static void CheckLaunchInvite()
        {
            if (!Ready) return;
            JoinFromConnectString(string.Join(" ", Environment.GetCommandLineArgs()));
        }

        private static void JoinFromConnectString(string s)
        {
            var parts = (s ?? "").Split(' ');
            ulong id;
            for (var k = 0; k + 1 < parts.Length; k++)
                if (parts[k] == "+connect_lobby" && ulong.TryParse(parts[k + 1], out id)) { Join(new CSteamID(id)); return; }
        }

        public static void Update()
        {
            if (Ready) SteamAPI.RunCallbacks();
        }

        public static void Shutdown()
        {
            if (!Ready) return;
            Leave();
            SteamAPI.Shutdown();
            Ready = false;
        }

        public static string Name { get { return Ready ? SteamFriends.GetPersonaName() : Environment.UserName; } }
        public static ulong MyId { get { return Ready ? SteamUser.GetSteamID().m_SteamID : 0; } }

        // ------------------------------------------------------------------ lobbies

        public static void Host(int maxPlayers)
        {
            if (!Ready) return;
            Leave();
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, maxPlayers));
        }

        private static void Created(LobbyCreated_t r, bool failed)
        {
            if (failed || r.m_eResult != EResult.k_EResultOK) { if (OnFailed != null) OnFailed("Steam couldn't make a lobby (" + r.m_eResult + ")."); return; }
            Lobby = new CSteamID(r.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(Lobby, GameKey, GameValue);
            SteamMatchmaking.SetLobbyData(Lobby, VersionKey, Session.Version.ToString());
            SteamMatchmaking.SetLobbyData(Lobby, "name", Name + "'s table");
            SteamMatchmaking.SetLobbyData(Lobby, "playing", "0");
            Present();
            if (OnHosted != null) OnHosted();
        }

        /// <summary>Host: keep the lobby's listing up to date.</summary>
        public static void Describe(bool playing)
        {
            if (!InLobby || SteamMatchmaking.GetLobbyOwner(Lobby) != SteamUser.GetSteamID()) return;
            SteamMatchmaking.SetLobbyData(Lobby, "playing", playing ? "1" : "0");
            SteamMatchmaking.SetLobbyJoinable(Lobby, !playing);
        }

        /// <summary>Opens the Steam overlay's invite list (works when Steam started the game, or with the overlay on).</summary>
        public static void Invite()
        {
            if (InLobby) SteamFriends.ActivateGameOverlayInviteDialog(Lobby);
        }

        public static bool OverlayWorks { get { return Ready && SteamUtils.IsOverlayEnabled(); } }

        public sealed class Friend { public CSteamID Id; public string Name; public bool InGame; }

        /// <summary>Steam friends who are online, the ones playing this first (to invite without the overlay).</summary>
        public static List<Friend> OnlineFriends()
        {
            var list = new List<Friend>();
            if (!Ready) return list;
            var app = SteamUtils.GetAppID();
            var n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (var k = 0; k < n; k++)
            {
                var id = SteamFriends.GetFriendByIndex(k, EFriendFlags.k_EFriendFlagImmediate);
                if (SteamFriends.GetFriendPersonaState(id) == EPersonaState.k_EPersonaStateOffline) continue;
                FriendGameInfo_t game;
                var inGame = SteamFriends.GetFriendGamePlayed(id, out game) && game.m_gameID.AppID() == app;
                list.Add(new Friend { Id = id, Name = SteamFriends.GetFriendPersonaName(id), InGame = inGame });
            }
            list.Sort((a, b) => a.InGame != b.InGame ? (a.InGame ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public static bool InviteFriend(CSteamID friend) { return InLobby && SteamMatchmaking.InviteUserToLobby(Lobby, friend); }

        public static void Join(CSteamID lobby)
        {
            if (!Ready) return;
            Leave();
            SteamMatchmaking.JoinLobby(lobby);
        }

        private static void Entered(LobbyEnter_t r)
        {
            var lobby = new CSteamID(r.m_ulSteamIDLobby);
            if (r.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                if (OnFailed != null) OnFailed("Couldn't join that game (it may be full or already playing).");
                return;
            }
            Lobby = lobby;
            Present();
            var owner = SteamMatchmaking.GetLobbyOwner(lobby);
            if (owner == SteamUser.GetSteamID()) return; // our own (the host gets this too)
            if (OnJoined != null) OnJoined(owner);
        }

        public static void Leave()
        {
            if (!InLobby) return;
            SteamMatchmaking.LeaveLobby(Lobby);
            Lobby = CSteamID.Nil;
            SteamFriends.ClearRichPresence();
        }

        /// <summary>Rich presence: friends see you're in a game and can join from their friends list.</summary>
        private static void Present()
        {
            SteamFriends.SetRichPresence("status", "At a card table");
            SteamFriends.SetRichPresence("connect", "+connect_lobby " + Lobby.m_SteamID);
        }

        /// <summary>Looks for open games (ours only, worldwide). Results land in <see cref="Found"/>.</summary>
        public static void Find()
        {
            if (!Ready || Searching) return;
            Searching = true;
            SteamMatchmaking.AddRequestLobbyListStringFilter(GameKey, GameValue, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(50);
            _listed.Set(SteamMatchmaking.RequestLobbyList());
        }

        private static void Listed(LobbyMatchList_t r, bool failed)
        {
            Searching = false;
            Found.Clear();
            if (failed) return;
            for (var k = 0; k < r.m_nLobbiesMatching; k++)
            {
                var id = SteamMatchmaking.GetLobbyByIndex(k);
                Found.Add(new Listing
                {
                    Id = id,
                    Name = SteamMatchmaking.GetLobbyData(id, "name"),
                    Players = SteamMatchmaking.GetNumLobbyMembers(id),
                    Max = SteamMatchmaking.GetLobbyMemberLimit(id),
                    SameVersion = SteamMatchmaking.GetLobbyData(id, VersionKey) == Session.Version.ToString(),
                    Playing = SteamMatchmaking.GetLobbyData(id, "playing") == "1",
                });
            }
        }
    }

    /// <summary>
    /// <see cref="ITransport"/> over Steam's networking sockets (peer to peer through Valve's relays). The host
    /// listens; each player connects to the host's Steam account. Messages are sent reliably and in order.
    /// </summary>
    internal sealed class SteamTransport : ITransport
    {
        private readonly bool _host;
        private HSteamListenSocket _listen = HSteamListenSocket.Invalid;
        private HSteamNetPollGroup _group = HSteamNetPollGroup.Invalid;
        private readonly Dictionary<HSteamNetConnection, int> _ids = new Dictionary<HSteamNetConnection, int>();
        private readonly Dictionary<int, HSteamNetConnection> _conns = new Dictionary<int, HSteamNetConnection>();
        private readonly Queue<int> _dropped = new Queue<int>();
        private int _next = 1;
        private readonly Callback<SteamNetConnectionStatusChangedCallback_t> _status;
        private readonly IntPtr[] _messages = new IntPtr[64];

        private SteamTransport(bool host)
        {
            _host = host;
            _status = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(StatusChanged);
        }

        public static SteamTransport Host()
        {
            var t = new SteamTransport(true);
            t._listen = SteamNetworkingSockets.CreateListenSocketP2P(0, 0, null);
            t._group = SteamNetworkingSockets.CreatePollGroup();
            return t;
        }

        public static SteamTransport Join(CSteamID host)
        {
            var t = new SteamTransport(false);
            var who = new SteamNetworkingIdentity();
            who.SetSteamID(host);
            var c = SteamNetworkingSockets.ConnectP2P(ref who, 0, 0, null);
            t._ids[c] = 0;
            t._conns[0] = c;
            return t;
        }

        private void StatusChanged(SteamNetConnectionStatusChangedCallback_t s)
        {
            var state = s.m_info.m_eState;
            if (_host && state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting && s.m_info.m_hListenSocket == _listen)
            {
                if (SteamNetworkingSockets.AcceptConnection(s.m_hConn) != EResult.k_EResultOK) { SteamNetworkingSockets.CloseConnection(s.m_hConn, 0, "accept failed", false); return; }
                SteamNetworkingSockets.SetConnectionPollGroup(s.m_hConn, _group);
                var id = _next++;
                _ids[s.m_hConn] = id;
                _conns[id] = s.m_hConn;
            }
            else if (state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer ||
                     state == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
            {
                SteamNetworkingSockets.CloseConnection(s.m_hConn, 0, "closed", false);
                int id;
                if (_ids.TryGetValue(s.m_hConn, out id))
                {
                    _ids.Remove(s.m_hConn);
                    _conns.Remove(id);
                    _dropped.Enqueue(id);
                }
            }
        }

        public void Send(int peer, byte[] data)
        {
            HSteamNetConnection c;
            if (!_conns.TryGetValue(peer, out c)) return;
            var ptr = Marshal.AllocHGlobal(data.Length);
            try
            {
                Marshal.Copy(data, 0, ptr, data.Length);
                long number;
                // reliable: queued while the connection is still being set up, and resent until it gets there
                SteamNetworkingSockets.SendMessageToConnection(c, ptr, (uint)data.Length, Constants.k_nSteamNetworkingSend_Reliable, out number);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }

        private readonly Queue<KeyValuePair<int, byte[]>> _inbox = new Queue<KeyValuePair<int, byte[]>>();

        public bool Receive(out int peer, out byte[] data)
        {
            if (_inbox.Count == 0) Pull();
            if (_inbox.Count == 0) { peer = 0; data = null; return false; }
            var m = _inbox.Dequeue();
            peer = m.Key; data = m.Value;
            return true;
        }

        private void Pull()
        {
            int n;
            if (_host) n = _group == HSteamNetPollGroup.Invalid ? 0 : SteamNetworkingSockets.ReceiveMessagesOnPollGroup(_group, _messages, _messages.Length);
            else
            {
                HSteamNetConnection c;
                n = _conns.TryGetValue(0, out c) ? SteamNetworkingSockets.ReceiveMessagesOnConnection(c, _messages, _messages.Length) : 0;
            }
            for (var k = 0; k < n; k++)
            {
                var msg = SteamNetworkingMessage_t.FromIntPtr(_messages[k]);
                var bytes = new byte[msg.m_cbSize];
                Marshal.Copy(msg.m_pData, bytes, 0, bytes.Length);
                int id;
                if (_ids.TryGetValue(msg.m_conn, out id)) _inbox.Enqueue(new KeyValuePair<int, byte[]>(id, bytes));
                SteamNetworkingMessage_t.Release(_messages[k]);
            }
        }

        public bool Dropped(out int peer)
        {
            if (_dropped.Count == 0) { peer = 0; return false; }
            peer = _dropped.Dequeue();
            return true;
        }

        public void Close()
        {
            foreach (var c in _conns.Values) SteamNetworkingSockets.CloseConnection(c, 0, "bye", true);
            _conns.Clear();
            _ids.Clear();
            if (_listen != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(_listen);
            if (_group != HSteamNetPollGroup.Invalid) SteamNetworkingSockets.DestroyPollGroup(_group);
            _listen = HSteamListenSocket.Invalid;
            _group = HSteamNetPollGroup.Invalid;
            _status.Dispose();
        }
    }
}
