using System;
using System.Collections;
using System.IO;
using Racko.Core;
using Racko.Core.Net;
using Steamworks;
using UnityEngine;

namespace Racko.Game
{
    /// <summary>
    /// The whole game: starts itself when any scene loads (no scene setup needed), runs Steam, the menus, the lobby, and
    /// the match (plays the bots when this PC is the host), and hands the table to <see cref="Table"/>.
    /// </summary>
    internal sealed class Runner : MonoBehaviour
    {
        /// <summary>The game's name as players see it.</summary>
        public const string Title = "Ten Up";
        public const string Tagline = "Get your ten cards in order, lowest to highest.";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<Runner>() != null) return;
            new GameObject("Racko").AddComponent<Runner>();
        }

        private enum Page { Title, Find, Lobby, Game }

        private Page _page = Page.Title;
        private Session _s;
        private Table _table;
        private int _bots = 1;
        private bool _menuOpen;
        private bool _hosting, _joining;
        private float _helloAt;
        private uint _botKey = uint.MaxValue;
        private float _botAt;
        private float _botSpeed = 1f;
        private Vector2 _friendsScroll;
        private float _friendsAt = -10f;
        private System.Collections.Generic.List<SteamNet.Friend> _friends = new System.Collections.Generic.List<SteamNet.Friend>();

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true; // keep talking to the others while the window isn't in front
            Settings.Load();
            foreach (var cam in FindObjectsByType<Camera>()) cam.gameObject.SetActive(false); // the scene's camera: ours replaces it
            _table = gameObject.AddComponent<Table>();
            gameObject.AddComponent<Updater>();

            SteamNet.Init();
            SteamNet.OnHosted = Hosted;
            SteamNet.OnJoined = Joined;
            SteamNet.OnFailed = why => { _hosting = _joining = false; Toasts.Show(why, 6f); };
            SteamNet.CheckLaunchInvite();

            var shots = Environment.GetEnvironmentVariable("RACKO_SHOTS");
            if (!string.IsNullOrEmpty(shots)) StartCoroutine(Shots(shots));
        }

        private void OnApplicationQuit()
        {
            if (_s != null) _s.Close();
            SteamNet.Shutdown();
        }

        // ------------------------------------------------------------------ starting and leaving games

        private void PlayBots()
        {
            Leave(false);
            _s = Session.Offline(SteamNet.Name, _bots);
            Wire();
            _s.Begin(Table.NewSeed());
            _page = Page.Game;
        }

        private void HostSteam()
        {
            Leave(false);
            _hosting = true;
            SteamNet.Host(Match.MaxPlayers);
        }

        private void Hosted()
        {
            _hosting = false;
            _s = Session.Host(SteamTransport.Host(), SteamNet.Name, SteamNet.MyId);
            Wire();
            _page = Page.Lobby;
            Toasts.Show("Your table is open. Invite friends, or add bots.", 4f);
        }

        private void Joined(CSteamID host)
        {
            Leave(false, false);
            _joining = false;
            _s = Session.Join(SteamTransport.Join(host), SteamNet.Name, SteamNet.MyId);
            _helloAt = Time.unscaledTime;
            Wire();
            _page = Page.Lobby;
        }

        private void Wire()
        {
            _table.Session = _s;
            _s.OnMove = mv => _table.Moved(mv);
            _s.OnNote = note => Toasts.Show(note, 4f);
            _s.OnStart = () => { _page = Page.Game; _menuOpen = false; };
        }

        /// <summary>Back to the title (and out of any Steam lobby).</summary>
        private void Leave(bool toTitle = true, bool leaveLobby = true)
        {
            if (_s != null) _s.Close();
            _s = null;
            _table.Session = null;
            _menuOpen = false;
            if (leaveLobby) SteamNet.Leave();
            if (toTitle) _page = Page.Title;
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            Pad.Update();
            SteamNet.Update();
            // B goes back out of the games list and the pause menu
            if (Pad.Back && _settings) { Pad.TakeBack(); if (_revertAt > 0f) RevertDisplay(); else CloseSettings(); }
            if (Pad.Back && _page == Page.Find) { Pad.TakeBack(); _page = Page.Title; }
            if (Pad.Back && _page == Page.Game && _menuOpen) { Pad.TakeBack(); _menuOpen = false; }
            if (_s == null) return;
            _s.Tick();
            if (_s.Problem != null)
            {
                Toasts.Show(_s.Problem, 7f);
                Leave();
                return;
            }
            // a player's hello can go before the connection is up: say it again until the host answers
            if (!_s.IsHost && _s.Me < 0 && Time.unscaledTime - _helloAt > 3f) { _helloAt = Time.unscaledTime; _s.Hello(); }
            if (_s.IsHost && _s.Online) SteamNet.Describe(_s.Playing);
            if (_page == Page.Lobby && _s.Playing) _page = Page.Game;
            if (_page == Page.Game && !_s.Playing && _s.Online) _page = Page.Lobby;
            _table.Blocked = _menuOpen || _settings || Updater.Busy;
            Bots();
            if (Pad.Start && _settings) CloseSettings();
            else if (Pad.Start && _page == Page.Game) _menuOpen = !_menuOpen;
        }

        /// <summary>Host: bots take their turns after a short think (so you can follow what they do).</summary>
        private void Bots()
        {
            if (!_s.IsHost || !_s.Playing) return;
            var m = _s.Match;
            var actor = -1;
            if ((m.Phase == Phase.Draw || m.Phase == Phase.Place) && (_s.IsBot(m.Turn) || (_table.Autoplay && m.Turn == _s.Me))) actor = m.Turn;
            if (_table.Autoplay && m.Phase == Phase.RoundOver) actor = _s.Me;
            if (actor < 0) { _botKey = uint.MaxValue; return; }
            if (_botKey != _s.Applied)
            {
                _botKey = _s.Applied;
                var think = m.Phase == Phase.Draw ? 0.75f : m.Phase == Phase.Place ? 0.95f : 3f;
                _botAt = Time.time + think * _botSpeed * UnityEngine.Random.Range(0.8f, 1.25f);
            }
            if (Time.time >= _botAt) _s.Do(Bot.Choose(m, actor));
        }

        // ------------------------------------------------------------------ menus

        private int _navKey = -1;

        private void OnGUI()
        {
            Ui.Begin();
            if (Updater.Busy) return;
            // the controller moves a highlight between buttons, except while it's moving round the table in a match
            var m = _s != null && _s.Playing ? _s.Match : null;
            var tableTurn = m != null && (m.Phase == Phase.Draw || m.Phase == Phase.Place);
            Ui.PadNav = _settings || !(_page == Page.Game && !_menuOpen && tableTurn);
            // a new screen: the highlight starts on its first button
            var key = (int)_page * 10 + (_menuOpen ? 1 : 0) + (m != null && !tableTurn ? 2 : 0) + (_settings ? 4 : 0) + (_revertAt > 0f ? 8 : 0);
            if (key != _navKey) { _navKey = key; Ui.Focus = 0; }
            if (Event.current.type == EventType.Layout) Ui.Navigate();
            if (_settings)
            {
                // over the table in a match (its names stay visible underneath), on its own otherwise
                if (_page == Page.Game && _s != null) _table.DrawHud(LeaveMatch);
                SettingsPage();
            }
            else switch (_page)
            {
                case Page.Title: TitlePage(); break;
                case Page.Find: FindPage(); break;
                case Page.Lobby: LobbyPage(); break;
                case Page.Game: GamePage(); break;
            }
            Toasts.Draw();
            Ui.End();
        }

        private void Heading(string text, float y, int size = 64)
        {
            var bob = Mathf.Sin(Time.unscaledTime * 1.4f) * 3f;
            Ui.Label(new Rect(0f, y + bob, Ui.W, size * 1.3f), text, Ui.Font(size, true, TextAnchor.MiddleCenter), Ui.Gold);
        }

        private void TitlePage()
        {
            Heading(Title, Ui.H * 0.12f, 84);
            Ui.Label(new Rect(0f, Ui.H * 0.12f + 112f, Ui.W, 30f), Tagline, Ui.Font(20, false, TextAnchor.MiddleCenter), Ui.Dim);

            var w = 380f;
            var x = Ui.W / 2f - w / 2f;
            var y = Ui.H * 0.4f;
            if (Ui.Button(new Rect(x, y, w, 54f), "Play with bots", true, 24)) PlayBots();
            // how many bots
            var by = y + 62f;
            Ui.Label(new Rect(x, by, w, 34f), _bots == 1 ? "against 1 bot" : "against " + _bots + " bots", Ui.Font(18, false, TextAnchor.MiddleCenter), Ui.Ink);
            if (Ui.Button(new Rect(x + 40f, by, 40f, 34f), "-", _bots > 1)) _bots--;
            if (Ui.Button(new Rect(x + w - 80f, by, 40f, 34f), "+", _bots < Match.MaxPlayers - 1)) _bots++;

            y += 120f;
            var steam = SteamNet.Ready;
            if (Ui.Button(new Rect(x, y, w, 50f), _hosting ? "Opening your table..." : "Host a game on Steam", steam && !_hosting)) HostSteam();
            y += 60f;
            if (Ui.Button(new Rect(x, y, w, 50f), "Find games on Steam", steam)) { _page = Page.Find; SteamNet.Find(); }
            y += 60f;
            if (Ui.Button(new Rect(x, y, w / 2f - 6f, 42f), "Settings", true, 18)) OpenSettings();
            if (Ui.Button(new Rect(x + w / 2f + 6f, y, w / 2f - 6f, 42f), "Quit", true, 18)) Application.Quit();

            var foot = (Pad.Connected ? "Controller: D-pad to move, A to pick, B to go back.   ·   " : "") + "Version " + Updater.Current + (steam ? "   ·   Steam: " + SteamNet.Name : "   ·   " + (SteamNet.Problem ?? "Steam isn't available."));
            Ui.Label(new Rect(16f, Ui.H - 34f, Ui.W - 32f, 24f), foot, Ui.Font(14), Ui.Dim);
        }

        private Vector2 _findScroll;

        private void FindPage()
        {
            Heading("Open tables", Ui.H * 0.06f, 48);
            var w = 640f;
            var x = Ui.W / 2f - w / 2f;
            var area = new Rect(x, Ui.H * 0.2f, w, Ui.H * 0.55f);
            Ui.Box(area, Ui.Panel, 16f);
            if (SteamNet.Searching) Ui.Label(area, "Looking...", Ui.Font(20, false, TextAnchor.MiddleCenter), Ui.Dim);
            else if (SteamNet.Found.Count == 0) Ui.Label(area, "No open tables right now. Host one and invite your friends!", Ui.Font(18, false, TextAnchor.MiddleCenter), Ui.Dim);
            else
            {
                _findScroll = GUI.BeginScrollView(area, _findScroll, new Rect(0, 0, w - 20f, SteamNet.Found.Count * 58f + 10f), false, false, GUIStyle.none, GUIStyle.none);
                for (var k = 0; k < SteamNet.Found.Count; k++)
                {
                    var l = SteamNet.Found[k];
                    var row = new Rect(14f, 10f + k * 58f, w - 28f, 50f);
                    Ui.Box(row, new Color(1f, 1f, 1f, 0.06f), 10f);
                    Ui.Label(new Rect(row.x + 14f, row.y, row.width - 200f, 50f), (string.IsNullOrEmpty(l.Name) ? "A table" : l.Name) + "   <size=15>" + l.Players + "/" + l.Max + "</size>", Ui.Font(19), Ui.Ink);
                    var why = !l.SameVersion ? "Other version" : l.Playing ? "Playing" : l.Players >= l.Max ? "Full" : null;
                    if (why != null) Ui.Label(new Rect(row.xMax - 170f, row.y, 160f, 50f), why, Ui.Font(16, false, TextAnchor.MiddleCenter), Ui.Dim);
                    else if (Ui.Button(new Rect(row.xMax - 150f, row.y + 7f, 136f, 36f), _joining ? "..." : "Join", !_joining, 18)) { _joining = true; SteamNet.Join(l.Id); }
                }
                GUI.EndScrollView();
            }
            var y = area.yMax + 20f;
            if (Ui.Button(new Rect(x, y, w / 2f - 8f, 46f), "Look again", !SteamNet.Searching)) SteamNet.Find();
            if (Ui.Button(new Rect(x + w / 2f + 8f, y, w / 2f - 8f, 46f), "Back")) _page = Page.Title;
        }

        private void LobbyPage()
        {
            if (_s == null) { _page = Page.Title; return; }
            Heading(_s.IsHost ? "Your table" : (_s.Me < 0 ? "Joining..." : _s.Seats[0].Name + "'s table"), Ui.H * 0.05f, 48);
            var w = 560f;
            var x = Ui.W / 2f - w / 2f - (_s.IsHost ? 170f : 0f);
            var y = Ui.H * 0.2f;
            for (var k = 0; k < _s.Seats.Length; k++)
            {
                var seat = _s.Seats[k];
                var row = new Rect(x, y + k * 62f, w, 54f);
                Ui.Box(row, seat.Kind == SeatKind.Open ? new Color(1f, 1f, 1f, 0.05f) : Ui.Panel, 12f);
                var name = seat.Kind == SeatKind.Open ? "Empty seat" : seat.Name + (k == _s.Me ? " (you)" : "");
                Ui.Label(new Rect(row.x + 18f, row.y, w - 200f, 54f), name, Ui.Font(20), seat.Kind == SeatKind.Open ? Ui.Dim : Ui.Ink);
                if (!_s.IsHost || k == 0) continue;
                if (seat.Kind == SeatKind.Open) { if (Ui.Button(new Rect(row.xMax - 150f, row.y + 9f, 136f, 36f), "Add a bot", true, 17)) _s.AddBot(); }
                else if (Ui.Button(new Rect(row.xMax - 150f, row.y + 9f, 136f, 36f), seat.Kind == SeatKind.Bot ? "Remove" : "Send away", true, 17)) _s.Clear(k);
            }
            y += _s.Seats.Length * 62f + 16f;
            if (_s.IsHost)
            {
                if (Ui.Button(new Rect(x, y, w, 54f), _s.Occupied < 2 ? "Waiting for players..." : "Deal!", _s.CanBegin, 24)) _s.Begin(Table.NewSeed());
                y += 64f;
                if (SteamNet.OverlayWorks && Ui.Button(new Rect(x, y, w / 2f - 6f, 44f), "Invite with Steam", true, 18)) SteamNet.Invite();
                if (Ui.Button(new Rect(x + (SteamNet.OverlayWorks ? w / 2f + 6f : 0f), y, SteamNet.OverlayWorks ? w / 2f - 6f : w, 44f), "Close the table", true, 18)) Leave();
                FriendsPanel(new Rect(x + w + 24f, Ui.H * 0.2f, 320f, 62f * 4f + 124f));
            }
            else
            {
                Ui.Label(new Rect(x, y, w, 40f), _s.Me < 0 ? "Connecting to the host..." : "Waiting for the host to deal...", Ui.Font(18, false, TextAnchor.MiddleCenter), Ui.Dim);
                if (Ui.Button(new Rect(x, y + 50f, w, 46f), "Leave")) Leave();
            }
        }

        /// <summary>Your online Steam friends with an Invite button each (works even when the Steam overlay doesn't).</summary>
        private void FriendsPanel(Rect r)
        {
            Ui.Box(r, Ui.Panel, 14f);
            Ui.Label(new Rect(r.x, r.y + 8f, r.width, 30f), "Invite friends", Ui.Font(18, true, TextAnchor.MiddleCenter), Ui.Ink);
            if (Time.unscaledTime - _friendsAt > 5f) { _friendsAt = Time.unscaledTime; _friends = SteamNet.OnlineFriends(); }
            var inner = new Rect(r.x + 8f, r.y + 44f, r.width - 16f, r.height - 52f);
            if (_friends.Count == 0) { Ui.Label(inner, "No friends online.", Ui.Font(15, false, TextAnchor.MiddleCenter), Ui.Dim); return; }
            _friendsScroll = GUI.BeginScrollView(inner, _friendsScroll, new Rect(0, 0, inner.width - 16f, _friends.Count * 40f), false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            for (var k = 0; k < _friends.Count; k++)
            {
                var f = _friends[k];
                Ui.Label(new Rect(6f, k * 40f, inner.width - 110f, 36f), f.Name, Ui.Font(15), f.InGame ? Ui.Gold : Ui.Ink);
                if (Ui.Button(new Rect(inner.width - 104f, k * 40f + 3f, 84f, 30f), "Invite", true, 14))
                    Toasts.Show(SteamNet.InviteFriend(f.Id) ? "Invited " + f.Name + "." : "Couldn't invite " + f.Name + ".", 3f);
            }
            GUI.EndScrollView();
        }

        private void GamePage()
        {
            if (_s == null) { _page = Page.Title; return; }
            _table.DrawHud(LeaveMatch);
            if (!_menuOpen && Ui.Button(new Rect(14f, 14f, 96f, 36f), "Menu", true, 16)) _menuOpen = true;
            if (!_menuOpen) return;
            Ui.Box(new Rect(0f, 0f, Ui.W, Ui.H), new Color(0f, 0f, 0f, 0.55f), 0f);
            var w = 380f;
            var x = Ui.W / 2f - w / 2f;
            var y = Ui.H * 0.32f;
            Ui.Label(new Rect(0f, y - 70f, Ui.W, 50f), "Paused", Ui.Font(40, true, TextAnchor.MiddleCenter), Ui.Gold);
            if (_s.Online) Ui.Label(new Rect(0f, y - 26f, Ui.W, 22f), "(the game goes on for everyone else)", Ui.Font(14, false, TextAnchor.MiddleCenter), Ui.Dim);
            if (Ui.Button(new Rect(x, y, w, 50f), "Keep playing")) _menuOpen = false;
            if (Ui.Button(new Rect(x, y + 60f, w, 50f), "Settings")) OpenSettings();
            if (_s.Online && _s.IsHost && Ui.Button(new Rect(x, y + 120f, w, 50f), "Back to the lobby")) { _s.BackToLobby(); _menuOpen = false; }
            if (Ui.Button(new Rect(x, y + (_s.Online && _s.IsHost ? 180f : 120f), w, 50f), _s.Online ? "Leave the game" : "Quit to the title")) Leave();
        }

        // ------------------------------------------------------------------ settings

        private bool _settings;
        // display changes wait for "Apply" (then you have a few seconds to keep them, or they go back)
        private Settings.Display _pMode, _oldMode;
        private Vector2Int _pSize, _oldSize;
        private float _revertAt = -1f;
        private const float RevertAfter = 12f;

        private void OpenSettings()
        {
            _settings = true;
            _pMode = Settings.Mode;
            _pSize = new Vector2Int(Settings.Width, Settings.Height);
        }

        private void CloseSettings()
        {
            if (_revertAt > 0f) RevertDisplay();
            _settings = false;
        }

        private void ApplyDisplay()
        {
            _oldMode = Settings.Mode;
            _oldSize = new Vector2Int(Settings.Width, Settings.Height);
            Settings.Mode = _pMode;
            Settings.Width = _pSize.x;
            Settings.Height = _pSize.y;
            Settings.ApplyDisplay();
            _revertAt = Time.unscaledTime + RevertAfter;
        }

        private void KeepDisplay()
        {
            _revertAt = -1f;
            Settings.Save();
        }

        private void RevertDisplay()
        {
            _revertAt = -1f;
            Settings.Mode = _pMode = _oldMode;
            Settings.Width = _oldSize.x;
            Settings.Height = _oldSize.y;
            _pSize = _oldSize;
            Settings.ApplyDisplay();
        }

        /// <summary>A setting: its name, then &lt; value &gt;. Returns -1 or 1 when an arrow is pressed.</summary>
        private static int Row(Rect r, string label, string value, bool enabled = true)
        {
            Ui.Label(new Rect(r.x, r.y, 220f, r.height), label, Ui.Font(20), enabled ? Ui.Ink : Ui.Dim);
            var vx = r.x + 230f;
            var vw = r.width - 230f;
            var dir = 0;
            if (Ui.Button(new Rect(vx, r.y + 4f, 44f, r.height - 8f), "<", enabled, 20)) dir = -1;
            Ui.Label(new Rect(vx + 50f, r.y, vw - 100f, r.height), value, Ui.Font(19, true, TextAnchor.MiddleCenter), enabled ? Ui.Ink : Ui.Dim);
            if (Ui.Button(new Rect(vx + vw - 44f, r.y + 4f, 44f, r.height - 8f), ">", enabled, 20)) dir = 1;
            return dir;
        }

        private static int Wrap(int i, int n) { return ((i % n) + n) % n; }

        private void SettingsPage()
        {
            Ui.Box(new Rect(0f, 0f, Ui.W, Ui.H), new Color(0.01f, 0.03f, 0.03f, 0.82f), 0f);
            if (_revertAt > 0f) { KeepPrompt(); return; }
            Heading("Settings", Ui.H * 0.04f, 48);
            var w = 640f;
            var x = Ui.W / 2f - w / 2f;
            var y = Ui.H * 0.17f;
            const float rh = 50f, gap = 8f;
            Ui.Box(new Rect(x - 24f, y - 16f, w + 48f, (rh + gap) * 8f + 46f), Ui.Panel, 18f);

            // the window
            var d = Row(new Rect(x, y, w, rh), "Display", Settings.Name(_pMode));
            if (d != 0) _pMode = (Settings.Display)Wrap((int)_pMode + d, 3);
            y += rh + gap;
            var borderless = _pMode == Settings.Display.Borderless;
            var sizes = Settings.Sizes();
            var at = Mathf.Max(0, sizes.IndexOf(_pSize));
            d = Row(new Rect(x, y, w, rh), "Resolution", borderless ? "Your screen's size" : _pSize.x + " × " + _pSize.y, !borderless);
            if (d != 0) _pSize = sizes[Mathf.Clamp(at + d, 0, sizes.Count - 1)];
            y += rh + gap;
            var changed = _pMode != Settings.Mode || (!borderless && (_pSize.x != Settings.Width || _pSize.y != Settings.Height));
            if (Ui.Button(new Rect(x + 230f, y, w - 230f, rh - 6f), changed ? "Apply display changes" : "Display is up to date", changed, 18)) ApplyDisplay();
            y += rh + gap + 6f;

            // smoothness
            d = Row(new Rect(x, y, w, rh), "VSync", Settings.VSync ? "On (no tearing)" : "Off");
            if (d != 0) { Settings.VSync = !Settings.VSync; Settings.ApplyFrames(); Settings.Save(); }
            y += rh + gap;
            var li = System.Array.IndexOf(Settings.FrameLimits, Settings.FrameLimit);
            if (li < 0) li = 3;
            d = Row(new Rect(x, y, w, rh), "Frame limit", Settings.VSync ? "Set by VSync" : Settings.FrameLimit <= 0 ? "No limit" : Settings.FrameLimit + " fps", !Settings.VSync);
            if (d != 0) { Settings.FrameLimit = Settings.FrameLimits[Mathf.Clamp(li + d, 0, Settings.FrameLimits.Length - 1)]; Settings.ApplyFrames(); Settings.Save(); }
            y += rh + gap;

            // sound and updates
            d = Row(new Rect(x, y, w, rh), "Volume", Sound.Volume <= 0.001f ? "Off" : Mathf.RoundToInt(Sound.Volume * 100f) + "%");
            if (d != 0) { Sound.Volume = Mathf.Clamp01(Mathf.Round((Sound.Volume + d * 0.1f) * 10f) / 10f); Settings.Save(); Sound.Play(Sfx.Place); }
            y += rh + gap;
            d = Row(new Rect(x, y, w, rh), "Auto-update", Updater.AutoUpdate ? "On" : "Off");
            if (d != 0) Updater.AutoUpdate = !Updater.AutoUpdate;
            y += rh + gap + 20f;

            if (Ui.Button(new Rect(Ui.W / 2f - 130f, y, 260f, 48f), "Back")) CloseSettings();
            Ui.Label(new Rect(0f, Ui.H - 34f, Ui.W, 24f), "Borderless fills your screen and switches windows smoothly. Fullscreen can be a little faster.", Ui.Font(14, false, TextAnchor.MiddleCenter), Ui.Dim);
        }

        /// <summary>Right after changing the display: keep it, or it goes back by itself (in case the screen went blank).</summary>
        private void KeepPrompt()
        {
            var left = Mathf.CeilToInt(_revertAt - Time.unscaledTime);
            if (left <= 0) { RevertDisplay(); return; }
            var w = 520f;
            var r = new Rect(Ui.W / 2f - w / 2f, Ui.H / 2f - 100f, w, 200f);
            Ui.Box(r, new Color(0.03f, 0.07f, 0.06f, 0.97f), 18f);
            Ui.Label(new Rect(r.x, r.y + 18f, w, 36f), "Keep these display settings?", Ui.Font(24, true, TextAnchor.MiddleCenter), Ui.Gold);
            Ui.Label(new Rect(r.x, r.y + 60f, w, 28f), "Going back in " + left + "...", Ui.Font(18, false, TextAnchor.MiddleCenter), Ui.Dim);
            if (Ui.Button(new Rect(r.x + 40f, r.y + 120f, w / 2f - 50f, 50f), "Keep")) KeepDisplay();
            if (Ui.Button(new Rect(r.x + w / 2f + 10f, r.y + 120f, w / 2f - 50f, 50f), "Go back")) RevertDisplay();
        }

        private void LeaveMatch()
        {
            if (_s != null && _s.Online && _s.IsHost) _s.BackToLobby();
            else Leave();
        }

        // ------------------------------------------------------------------ screenshots (RACKO_SHOTS=<folder>)

        /// <summary>Plays a quick game by itself, taking pictures along the way, then quits. For checking how it looks.</summary>
        private IEnumerator Shots(string folder)
        {
            Directory.CreateDirectory(folder);
            yield return new WaitForSeconds(1.5f);
            yield return Shot(folder, "title");
            Pad.Fake.Enqueue("down"); // the controller highlight on the menu
            yield return new WaitForSeconds(0.3f);
            yield return Shot(folder, "title_pad");
            OpenSettings();
            yield return new WaitForSeconds(0.3f);
            yield return Shot(folder, "settings");
            _settings = false;
            var bots = 3;
            int.TryParse(Environment.GetEnvironmentVariable("RACKO_SHOTS_BOTS") ?? "3", out bots);
            _bots = Mathf.Clamp(bots, 1, 3);
            _table.Autoplay = true;
            _botSpeed = 0.25f;
            PlayBots();
            yield return new WaitForSeconds(0.9f);
            yield return Shot(folder, "dealing");
            yield return new WaitForSeconds(3.5f);
            yield return Shot(folder, "play");
            // a turn with a pretend controller: take from the deck, walk right two slots, put it there
            var wait = Time.time + 60f;
            while (_s != null && _s.Playing && !(_s.Match.Phase == Phase.Draw && _s.Match.Turn == _s.Me) && Time.time < wait) yield return null;
            if (_s != null && _s.Playing && _s.Match.Turn == _s.Me)
            {
                _table.Autoplay = false;
                Pad.Fake.Enqueue("up"); // (just wakes the highlight)
                yield return new WaitForSeconds(0.5f);
                yield return Shot(folder, "pad_draw");
                Pad.Fake.Enqueue("a");
                yield return new WaitForSeconds(0.6f);
                Pad.Fake.Enqueue("right");
                yield return null;
                Pad.Fake.Enqueue("right");
                yield return new WaitForSeconds(0.7f);
                yield return Shot(folder, "pad_place");
                Pad.Fake.Enqueue("a");
                yield return new WaitForSeconds(0.4f);
                _table.Autoplay = true;
            }
            var until = Time.time + 180f;
            while (_s != null && _s.Playing && _s.Match.Phase != Phase.RoundOver && _s.Match.Phase != Phase.GameOver && Time.time < until)
            {
                // catch a card in the air
                if (_s.Match.Phase == Phase.Place && _s.Match.Turn == _s.Me && !File.Exists(Path.Combine(folder, "held.png")))
                {
                    yield return new WaitForSeconds(0.15f);
                    yield return Shot(folder, "held");
                }
                yield return null;
            }
            yield return new WaitForSeconds(0.6f);
            yield return Shot(folder, "won");
            yield return new WaitForSeconds(2.5f);
            yield return Shot(folder, "roundover");
            Application.Quit();
        }

        private static IEnumerator Shot(string folder, string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            Debug.Log("Racko shot: " + name + " (sound level " + Sound.Level().ToString("0.00000") + ")");
            yield return null;
        }
    }
}
