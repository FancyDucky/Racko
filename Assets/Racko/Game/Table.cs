using System;
using Racko.Core;
using Racko.Core.Net;
using UnityEngine;

namespace Racko.Game
{
    /// <summary>
    /// The table: your rack along the bottom, the others' racks across the top (face down), the deck and the discard
    /// pile in the middle. Every frame it works out where each card should be from the match, and the cards spring
    /// there (<see cref="CardView"/>). It also turns your mouse into moves: click (or drag from) the deck or the pile
    /// to take a card, then drop it on a slot in your rack, or on the pile to throw it away. Keys work too: D deck,
    /// P pile, 1-9 and 0 a slot, X throw away.
    /// </summary>
    internal sealed class Table : MonoBehaviour
    {
        public Session Session;
        /// <summary>Set while a menu is over the table (no clicks reach it).</summary>
        public bool Blocked;
        /// <summary>Screenshots / demo: your moves are made by a bot.</summary>
        public bool Autoplay;

        private Camera _cam;
        private Transform _root;
        private readonly CardView[] _cards = new CardView[Match.MaxPlayers * 10 + 21];
        private Transform[] _slotMarks;
        private Material _markMat;
        private TextMesh _low, _high;
        private Match _shown;
        private int _shownRound;

        private static readonly Vector3 DeckAt = new Vector3(-2.4f, 1.5f, 0f), PileAt = new Vector3(2.4f, 1.5f, 0f);
        private const float RackY = -4.9f, Gap = 2.18f, Lift = -2.6f; // (Gap: room between rack cards, even when one pops or tilts)

        // what the mouse is over
        private int _hoverSlot = -1;
        private bool _hoverDeck, _hoverPile;
        private Vector3 _mouse, _mouseLifted;
        private float _celebrateAt = -10f;
        private bool _whooshed;
        /// <summary>What the mouse was over last frame (for the hover tick): -1 nothing, 0-9 a slot, 10 deck, 11 pile.</summary>
        private int _lastHover = -1;
        private int _celebrate = -1;

        public Camera Cam { get { return _cam; } }

        private void Awake()
        {
            _root = new GameObject("Table").transform;
            _root.SetParent(transform, false);
            var camGo = new GameObject("Table camera");
            camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>(); // the scene's camera (switched off) had the only one: without it nothing is heard
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.02f, 0.06f, 0.05f);
            _cam.fieldOfView = 36f;
            _cam.nearClipPlane = 0.3f;
            _cam.farClipPlane = 100f;
            _cam.transform.position = new Vector3(0f, -0.6f, -24f);
            _cam.allowMSAA = true;
            QualitySettings.antiAliasing = 4;

            var felt = CardView.MakeQuad("Felt", _root, new Material(Resources.Load<Shader>("Racko/Felt")));
            felt.transform.localPosition = new Vector3(0f, -0.6f, 0.5f);
            felt.transform.localScale = new Vector3(54f, 30f, 1f);
            felt.GetComponent<Renderer>().sharedMaterial.SetFloat("_Aspect", 54f / 30f);

            var cardShader = Resources.Load<Shader>("Racko/Card");
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            font.RequestCharactersInTexture("0123456789LOWHIGH", 128, FontStyle.Bold);
            var textMat = new Material(Resources.Load<Shader>("Racko/Text")) { mainTexture = font.material.mainTexture };
            Font.textureRebuilt += f => { if (f == font) textMat.mainTexture = font.material.mainTexture; };
            for (var v = 1; v < _cards.Length; v++)
            {
                _cards[v] = CardView.Make(v, _root, cardShader, textMat, font);
                _cards[v].Visible = false;
            }

            // soft hollows on the felt where your rack's cards go
            _markMat = new Material(cardShader);
            _markMat.SetVector("_Size", new Vector4(CardView.W, CardView.H, 0.16f, 0));
            _markMat.SetFloat("_Shadow", 1f);
            _markMat.SetFloat("_ZWrite", 0f);
            _markMat.SetFloat("_Alpha", 0.22f);
            _markMat.renderQueue = 2390;
            _slotMarks = new Transform[Match.Slots];
            for (var s = 0; s < Match.Slots; s++)
            {
                _slotMarks[s] = CardView.MakeQuad("Slot " + s, _root, _markMat).transform;
                _slotMarks[s].localPosition = new Vector3(SlotX(s), RackY, 0.06f);
                _slotMarks[s].localScale = new Vector3(CardView.W * 0.98f, CardView.H * 0.98f, 1f);
            }
            _low = Label("LOW", new Vector3(SlotX(0), RackY - 1.75f, 0f), textMat, font);
            _high = Label("HIGH", new Vector3(SlotX(9), RackY - 1.75f, 0f), textMat, font);
            ShowRackMarks(false);
        }

        private TextMesh Label(string text, Vector3 at, Material mat, Font font)
        {
            var go = new GameObject(text);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = at;
            var t = go.AddComponent<TextMesh>();
            t.font = font; t.fontSize = 128; t.characterSize = 0.028f; t.fontStyle = FontStyle.Bold;
            t.anchor = TextAnchor.MiddleCenter; t.text = text; t.color = new Color(1f, 1f, 1f, 0.45f);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return t;
        }

        private void ShowRackMarks(bool on)
        {
            foreach (var m in _slotMarks) m.gameObject.SetActive(on);
            _low.gameObject.SetActive(on);
            _high.gameObject.SetActive(on);
        }

        private static float SlotX(int s) { return (s - 4.5f) * Gap; }

        // ------------------------------------------------------------------ seats round the table

        /// <summary>Where seat <paramref name="p"/>'s rack sits (its middle) and how big its cards are. You're always at the bottom.</summary>
        private void RackPlace(Match m, int p, out Vector3 centre, out float scale)
        {
            var me = Me(m);
            if (p == me) { centre = new Vector3(0f, RackY, 0f); scale = 1f; return; }
            var others = m.Players - 1;
            var k = ((p - me + m.Players) % m.Players) - 1; // 0 = next after you
            if (others == 1) { centre = new Vector3(0f, 5.35f, 0f); scale = 0.6f; }
            else if (others == 2) { centre = new Vector3(k == 0 ? -6.3f : 6.3f, 5.35f, 0f); scale = 0.5f; }
            else { centre = new Vector3((k - 1) * 8.6f, 5.35f, 0f); scale = 0.36f; } // (fits the Steam Deck's 16:10 screen)
        }

        private int Me(Match m) { return Session != null && Session.Me >= 0 && Session.Me < m.Players ? Session.Me : 0; }

        // ------------------------------------------------------------------ events from the match

        /// <summary>A match started: gather every card on the deck and deal.</summary>
        public void Started()
        {
            var m = Session.Match;
            for (var v = 1; v < _cards.Length; v++)
            {
                var c = _cards[v];
                c.Visible = v <= m.Top;
                if (!c.Visible) continue;
                c.Paint(m.Top);
                // flung in from off the bottom of the screen, face down
                c.Snap(DeckAt + new Vector3(UnityEngine.Random.Range(-3f, 3f), -12f, -1f), new Vector3(0f, 180f, UnityEngine.Random.Range(-40f, 40f)), 1f);
            }
            _shown = m;
            Deal(0.35f);
            Sound.Play(Sfx.Shuffle, 0.8f);
        }

        /// <summary>Each rack card waits on the deck and then flies out, in the order they were dealt.</summary>
        private void Deal(float wait)
        {
            var m = Session.Match;
            _shownRound = m.Round;
            _whooshed = false;
            var t = Time.time;
            for (var s = Match.Slots - 1; s >= 0; s--)
                for (var k = 1; k <= m.Players; k++)
                {
                    var p = (m.Dealer + k) % m.Players;
                    var order = (Match.Slots - 1 - s) * m.Players + (k - 1);
                    var c = _cards[m.Racks[p][s]];
                    c.ReleaseAt = t + wait + order * 0.045f;
                    c.Released = false;
                }
        }

        public void Moved(Move mv)
        {
            var m = Session.Match;
            switch (mv.Act.Kind)
            {
                case ActKind.DrawDeck:
                case ActKind.TakeDiscard:
                    if (mv.Reshuffled)
                    {
                        Sound.Play(Sfx.Shuffle);
                        foreach (var v in m.Deck) _cards[v].Juice(0.5f);
                    }
                    _cards[mv.Card].Juice(0.8f);
                    Sound.Play(Sfx.Flick, 0.9f, mv.Act.Kind == ActKind.DrawDeck ? 1f : 1.12f);
                    if (mv.Act.Player == Me(m) && !Autoplay) Sound.Play(Sfx.Pickup, 0.7f);
                    break;
                case ActKind.Place:
                    _cards[mv.Card].Juice(1.1f);
                    _cards[mv.Bumped].Juice(0.7f);
                    Sound.Play(Sfx.Place);
                    Sound.Play(Sfx.Slide, 0.5f, 1.1f);
                    break;
                case ActKind.Discard:
                    _cards[mv.Card].Juice(0.8f);
                    Sound.Play(Sfx.Slide, 0.8f);
                    break;
                case ActKind.NextRound:
                    // everything flies back to the deck, then it's dealt again
                    Deal(0.9f);
                    Sound.Play(Sfx.Shuffle, 0.8f);
                    break;
            }
            if (mv.RoundWon)
            {
                _celebrate = mv.Act.Player;
                _celebrateAt = Time.time;
                Sound.Play(m.Phase == Phase.GameOver ? Sfx.Fanfare : Sfx.Win);
            }
            if (m.Phase == Phase.Draw && m.Turn == Me(m) && !Session.IsBot(m.Turn) && mv.Act.Kind != ActKind.NextRound)
                Sound.Play(Sfx.Turn, 0.5f);
        }

        // ------------------------------------------------------------------ every frame

        private void Update()
        {
            Pad.Update();
            var playing = Session != null && Session.Playing;
            ShowRackMarks(playing);
            if (!playing)
            {
                // between matches the cards drift down off the table
                foreach (var c in _cards)
                {
                    if (c == null || !c.Visible) continue;
                    c.TPos = new Vector3(c.Pos.x, -16f, -1f);
                    c.Step(Mathf.Min(Time.deltaTime, 1f / 30f), Time.time);
                    c.Apply();
                    if (c.Pos.y < -14f) c.Visible = false;
                }
                _shown = null;
                return;
            }
            var m = Session.Match;
            if (m != _shown) Started();
            else if (m.Round != _shownRound) Deal(0.9f);

            Aim();
            if (!Blocked) Clicks(m);
            Layout(m);

            var dt = Mathf.Min(Time.deltaTime, 1f / 30f);
            for (var v = 1; v <= m.Top; v++)
            {
                var c = _cards[v];
                c.Step(dt, Time.time);
                c.Apply();
            }
        }

        /// <summary>Where the mouse points on the table (and at the height a held card floats).</summary>
        private void Aim()
        {
            var ray = _cam.ScreenPointToRay(Input.mousePosition);
            _mouse = OnPlane(ray, 0f);
            _mouseLifted = OnPlane(ray, Lift);
        }

        private static Vector3 OnPlane(Ray ray, float z)
        {
            if (Mathf.Abs(ray.direction.z) < 1e-5f) return Vector3.zero;
            var t = (z - ray.origin.z) / ray.direction.z;
            return ray.origin + ray.direction * t;
        }

        private static bool Over(Vector3 at, Vector3 centre, float scale = 1f)
        {
            return Mathf.Abs(at.x - centre.x) <= CardView.W * 0.55f * scale && Mathf.Abs(at.y - centre.y) <= CardView.H * 0.55f * scale;
        }

        private bool MyTurn(Match m)
        {
            return (m.Phase == Phase.Draw || m.Phase == Phase.Place) && m.Turn == Me(m) && !Session.Waiting;
        }

        private void Clicks(Match m)
        {
            _hoverSlot = -1;
            _hoverDeck = _hoverPile = false;
            var me = Me(m);
            if (Autoplay) return;
            if (!MyTurn(m)) return;

            if (Pad.Active) PadAim(m);
            else
            {
                for (var s = 0; s < Match.Slots; s++) if (Over(_mouse, new Vector3(SlotX(s), RackY, 0f))) _hoverSlot = s;
                _hoverDeck = Over(_mouse, DeckAt);
                _hoverPile = Over(_mouse, PileAt);
            }

            var hover = _hoverSlot >= 0 && m.Phase == Phase.Place ? _hoverSlot
                : _hoverDeck && m.Phase == Phase.Draw ? 10
                : _hoverPile && (m.Phase == Phase.Draw || !m.HeldFromPile) ? 11 : -1;
            if (hover != _lastHover && hover >= 0) Sound.Play(Sfx.Tick, 0.5f, 1f + (hover < 10 ? hover * 0.03f : 0f));
            _lastHover = hover;

            Act? act = null;
            if (Pad.Active)
            {
                // the controller: A takes / puts down whatever the highlight is on, B throws the card away
                if (Pad.TakeConfirm())
                {
                    if (_padTarget == 10) act = new Act(me, ActKind.DrawDeck);
                    else if (_padTarget == 11) act = new Act(me, m.Phase == Phase.Draw ? ActKind.TakeDiscard : ActKind.Discard);
                    else if (m.Phase == Phase.Place) act = new Act(me, ActKind.Place, _padTarget);
                }
                else if (m.Phase == Phase.Place && !m.HeldFromPile && Pad.TakeBack()) act = new Act(me, ActKind.Discard);
                if (act != null && !m.Legal(act.Value)) { Sound.Play(Sfx.Tick, 0.6f, 0.6f); act = null; }
            }
            if (act != null) { /* the controller chose already */ }
            else if (m.Phase == Phase.Draw)
            {
                // press on a pile to pick its top card up (then drag it, or let go and click where it goes)
                if (Input.GetMouseButtonDown(0) && _hoverDeck) act = new Act(me, ActKind.DrawDeck);
                else if (Input.GetMouseButtonDown(0) && _hoverPile && m.Pile.Count > 0) act = new Act(me, ActKind.TakeDiscard);
                else if (Input.GetKeyDown(KeyCode.D)) act = new Act(me, ActKind.DrawDeck);
                else if (Input.GetKeyDown(KeyCode.P)) act = new Act(me, ActKind.TakeDiscard);
            }
            else
            {
                // let go (or click) over a slot to put it there, over the pile to throw it away
                if (Input.GetMouseButtonUp(0) && _hoverSlot >= 0) act = new Act(me, ActKind.Place, _hoverSlot);
                else if (Input.GetMouseButtonUp(0) && _hoverPile && !m.HeldFromPile) act = new Act(me, ActKind.Discard);
                else if (Input.GetKeyDown(KeyCode.X) && !m.HeldFromPile) act = new Act(me, ActKind.Discard);
                else
                    for (var s = 0; s < Match.Slots; s++)
                        if (Input.GetKeyDown(s == 9 ? KeyCode.Alpha0 : KeyCode.Alpha1 + s) || Input.GetKeyDown(s == 9 ? KeyCode.Keypad0 : KeyCode.Keypad1 + s))
                            act = new Act(me, ActKind.Place, s);
            }
            if (act != null && m.Legal(act.Value))
            {
                Session.Do(act.Value);
                if (!Session.IsHost) Session.MarkSent();
            }
        }

        // ------------------------------------------------------------------ the controller's highlight

        /// <summary>What the controller highlight is on: 0-9 a slot in your rack, 10 the deck, 11 the pile.</summary>
        private int _padTarget = 10;
        private int _padSlot = 4;
        private long _padKey = -1;

        /// <summary>
        /// Moves the highlight with the D-pad / stick. Taking a card: left is the deck, right the pile. Placing: left
        /// and right walk along your rack (it starts on the slot the number would roughly belong in), up goes to the
        /// pile to throw the card away, down comes back to the rack.
        /// </summary>
        private void PadAim(Match m)
        {
            var key = (long)Session.Applied * 4 + (int)m.Phase;
            if (key != _padKey)
            {
                // a new step: put the highlight somewhere sensible
                _padKey = key;
                if (m.Phase == Phase.Draw) _padTarget = 10;
                else _padTarget = _padSlot = Belongs(m.Held, m.Top);
            }
            if (m.Phase == Phase.Draw)
            {
                if (Pad.X < 0) _padTarget = 10;
                else if (Pad.X > 0 && m.Pile.Count > 0) _padTarget = 11;
            }
            else
            {
                if (_padTarget == 11)
                {
                    if (Pad.Y < 0 || Pad.X != 0) _padTarget = _padSlot;
                }
                else
                {
                    if (Pad.X != 0) _padTarget = _padSlot = Mathf.Clamp(_padTarget + Pad.X, 0, Match.Slots - 1);
                    if (Pad.Y > 0 && !m.HeldFromPile) _padTarget = 11;
                }
            }
            _hoverSlot = _padTarget < 10 ? _padTarget : -1;
            _hoverDeck = _padTarget == 10;
            _hoverPile = _padTarget == 11;
        }

        /// <summary>The slot a number roughly belongs in (slot 0 for the lowest tenth of the deck...).</summary>
        private static int Belongs(int value, int top)
        {
            return Mathf.Clamp(Mathf.FloorToInt((value - 0.5f) / top * Match.Slots), 0, Match.Slots - 1);
        }

        /// <summary>Where every card should be right now.</summary>
        private void Layout(Match m)
        {
            var t = Time.time;
            var me = Me(m);
            var reveal = m.Phase == Phase.RoundOver || m.Phase == Phase.GameOver;
            var myTurn = MyTurn(m) && !Autoplay;

            // the deck: a neat stack, face down
            for (var k = 0; k < m.Deck.Count; k++)
            {
                var c = _cards[m.Deck[k]];
                var top = k == m.Deck.Count - 1;
                var hot = top && _hoverDeck && m.Phase == Phase.Draw;
                c.TPos = DeckAt + new Vector3(-k * 0.006f, k * 0.012f, -k * 0.025f) + (hot ? new Vector3(0f, 0.25f, -0.6f) : Vector3.zero);
                c.TRot = new Vector3(0f, 180f, Jitter(c.Value, 2f)) + (hot ? HoverTilt(DeckAt) : Vector3.zero);
                c.TScale = hot ? 1.08f : 1f;
                c.Sway = false; c.Lean = 1f;
                c.TGlow = top && myTurn && m.Phase == Phase.Draw ? 0.35f + 0.25f * Mathf.Sin(t * 4f) + (hot ? 0.4f : 0f) : 0f;
            }
            // the pile: a messy heap, face up
            for (var k = 0; k < m.Pile.Count; k++)
            {
                var c = _cards[m.Pile[k]];
                var top = k == m.Pile.Count - 1;
                var hot = top && _hoverPile && (m.Phase == Phase.Draw || !m.HeldFromPile);
                c.TPos = PileAt + new Vector3(Jitter(c.Value * 3, 0.12f), Jitter(c.Value * 5, 0.12f), -k * 0.025f) + (hot ? new Vector3(0f, 0.25f, -0.6f) : Vector3.zero);
                c.TRot = new Vector3(0f, 0f, Jitter(c.Value, 9f)) + (hot ? HoverTilt(PileAt) : Vector3.zero);
                c.TScale = hot ? 1.08f : 1f;
                c.Sway = false; c.Lean = 1f;
                c.TGlow = top && myTurn && (m.Phase == Phase.Draw || !m.HeldFromPile) ? (m.Phase == Phase.Draw ? 0.35f + 0.25f * Mathf.Sin(t * 4f + 1f) : 0.2f) + (hot ? 0.4f : 0f) : 0f;
            }
            // the racks
            for (var p = 0; p < m.Players; p++)
            {
                Vector3 centre; float scale;
                RackPlace(m, p, out centre, out scale);
                var mine = p == me;
                for (var s = 0; s < Match.Slots; s++)
                {
                    var c = _cards[m.Racks[p][s]];
                    if (!c.Released)
                    {
                        if (t < c.ReleaseAt)
                        {
                            // still waiting on the deck to be dealt
                            c.TPos = DeckAt + new Vector3(0f, 0.15f, -0.3f - 0.004f * c.Value);
                            c.TRot = new Vector3(0f, 180f, Jitter(c.Value, 3f));
                            c.TScale = 1f; c.Sway = false; c.TGlow = 0f;
                            continue;
                        }
                        c.Released = true;
                        c.Juice(0.4f);
                        if (!_whooshed) { _whooshed = true; Sound.Play(Sfx.Whoosh, 0.8f); }
                        Sound.Play(Sfx.Flick, 0.35f, 1f + 0.05f * (s % 4));
                    }
                    // each slot a hair nearer than the one on its left, so if two ever touch the right one is always on
                    // top (instead of the two flickering through each other)
                    var at = centre + new Vector3((s - 4.5f) * Gap * scale, 0f, -0.02f * s);
                    var hot = mine && s == _hoverSlot && m.Phase == Phase.Place;
                    // a little arc, like a fanned hand, on your rack
                    var arc = mine ? -Mathf.Pow((s - 4.5f) / 4.5f, 2f) * 0.25f : 0f;
                    var up = 0f;
                    // a won round: the winner's cards hop one after another
                    if (p == _celebrate && t - _celebrateAt < 3f)
                    {
                        var wave = t - _celebrateAt - s * 0.07f;
                        if (wave > 0f && wave < 0.5f) up = Mathf.Sin(wave / 0.5f * Mathf.PI) * 0.9f * scale;
                    }
                    c.TPos = at + new Vector3(0f, arc + up + (hot ? 0.55f : 0f), hot ? -1.2f : 0f);
                    c.TRot = new Vector3(0f, mine || reveal ? 0f : 180f, mine ? -(s - 4.5f) * 0.9f : 0f) + (hot ? HoverTilt(at) : Vector3.zero);
                    c.TScale = scale * (hot ? 1.06f : 1f); // (a small pop: big enough to see, small enough not to cover the neighbours)
                    c.Sway = true;
                    c.Lean = mine ? 1f : 0.5f;
                    c.TGlow = hot ? 0.9f : reveal && p == m.RoundWinner ? 0.5f : 0f;
                }
            }
            // the card in hand
            if (m.Held != 0)
            {
                var c = _cards[m.Held];
                c.Sway = true; c.Lean = 1.2f;
                if (m.Turn == me && !Autoplay)
                {
                    // follows the mouse, lifted off the table (over a slot it leans in, ready to drop); with the
                    // controller it hovers over the slot (or the pile) the highlight is on
                    var to = _mouseLifted + new Vector3(0f, -0.2f, 0f);
                    if (Pad.Active) to = _hoverPile ? PileAt + new Vector3(-0.5f, -0.6f, Lift * 0.7f) : new Vector3(SlotX(Mathf.Max(0, _hoverSlot)), RackY + 2.55f, Lift * 0.8f);
                    to.x = Mathf.Clamp(to.x, -12.5f, 12.5f);
                    to.y = Mathf.Clamp(to.y, -6.5f, 5.5f);
                    c.TPos = to;
                    c.TRot = _hoverSlot >= 0 ? new Vector3(12f, 0f, 0f) : Vector3.zero;
                    c.TScale = 1.05f;
                    c.TGlow = 0.6f;
                }
                else
                {
                    // someone else's: held up over the table towards their rack, face down unless it came off the pile
                    Vector3 centre; float scale;
                    RackPlace(m, m.Turn, out centre, out scale);
                    var to = m.Turn == me ? new Vector3(0f, -1.0f, Lift) : new Vector3(centre.x * 0.8f, 3.3f, Lift * 0.6f);
                    c.TPos = to + new Vector3(Mathf.Sin(t * 1.4f) * 0.15f, Mathf.Cos(t * 1.1f) * 0.1f, 0f);
                    c.TRot = new Vector3(0f, m.HeldFromPile || m.Turn == me ? 0f : 180f, Mathf.Sin(t * 1.7f) * 4f);
                    c.TScale = 0.85f;
                    c.TGlow = 0.25f;
                }
            }
        }

        /// <summary>The tilt of a hovered card: towards the mouse, like you're pressing on that corner.</summary>
        private Vector3 HoverTilt(Vector3 centre)
        {
            if (Pad.Active)
            {
                // the right stick tilts it (and it drifts a little by itself)
                var drift = new Vector2(Mathf.Sin(Time.time * 1.1f) * 0.35f, Mathf.Cos(Time.time * 0.85f) * 0.25f);
                var tilt = Pad.Tilt.sqrMagnitude > 0.04f ? Pad.Tilt : drift;
                return new Vector3(tilt.y * 16f, -tilt.x * 18f, 0f);
            }
            var dx = Mathf.Clamp((_mouse.x - centre.x) / (CardView.W * 0.5f), -1f, 1f);
            var dy = Mathf.Clamp((_mouse.y - centre.y) / (CardView.H * 0.5f), -1f, 1f);
            return new Vector3(dy * 16f, -dx * 18f, 0f);
        }

        /// <summary>A fixed little offset per card (so piles look tossed, but each card always sits the same way).</summary>
        private static float Jitter(int seed, float amount)
        {
            var h = (uint)seed * 2654435761u;
            h ^= h >> 15;
            return ((h % 1000u) / 999f * 2f - 1f) * amount;
        }

        // ------------------------------------------------------------------ names, prompts, scores

        /// <summary>Called by the runner's OnGUI (after <see cref="Ui.Begin"/>).</summary>
        public void DrawHud(Action leave)
        {
            if (Session == null || !Session.Playing) return;
            var m = Session.Match;
            var me = Me(m);

            // a name tag over each rack (with the score), lit for whoever's turn it is
            for (var p = 0; p < m.Players; p++)
            {
                Vector3 centre; float scale;
                RackPlace(m, p, out centre, out scale);
                var above = centre + new Vector3(0f, (p == me ? -1f : 1f) * (CardView.H * 0.5f * scale + 0.55f), 0f);
                if (p == me) above = centre + new Vector3(0f, -CardView.H * 0.5f - 0.95f, 0f);
                var sp = _cam.WorldToScreenPoint(above);
                var x = sp.x / Ui.S;
                var y = (Screen.height - sp.y) / Ui.S;
                var turn = p == m.Turn && (m.Phase == Phase.Draw || m.Phase == Phase.Place);
                var name = Session.Seats[p].Name + (p == me ? " (you)" : "");
                var text = name + "   <b>" + m.Scores[p] + "</b>";
                var w = Mathf.Max(200f, text.Length * 9f);
                var r = new Rect(x - w / 2f, y - 17f, w, 34f);
                Ui.Box(r, turn ? new Color(1f, 0.8f, 0.3f, 0.95f) : new Color(0f, 0f, 0f, 0.45f), 17f);
                Ui.Label(r, text, Ui.Font(17, false, TextAnchor.MiddleCenter), turn ? new Color(0.12f, 0.1f, 0.05f) : Ui.Ink, !turn);
            }

            // what to do now
            string prompt = null;
            if (m.Phase == Phase.Draw || m.Phase == Phase.Place)
            {
                if (m.Turn == me && !Autoplay)
                {
                    if (Session.Waiting) prompt = "...";
                    else if (Pad.Active)
                    {
                        if (m.Phase == Phase.Draw) prompt = "Your turn: left / right to choose the deck or the pile, " + Pad.Name("a") + " to take it";
                        else prompt = m.HeldFromPile ? "Left / right to choose a slot, " + Pad.Name("a") + " to put it there"
                            : "Left / right to choose a slot, " + Pad.Name("a") + " to put it there, " + Pad.Name("b") + " to throw it away";
                    }
                    else if (m.Phase == Phase.Draw) prompt = "Your turn: take the top card of the deck or the pile";
                    else prompt = m.HeldFromPile ? "Drop it on a slot in your rack (1-0)" : "Drop it on a slot in your rack, or on the pile to throw it away";
                }
                else prompt = Session.Seats[m.Turn].Name + (m.Phase == Phase.Draw ? " is drawing..." : " is thinking...");
            }
            if (prompt != null)
            {
                var r = new Rect(Ui.W / 2f - 400f, Ui.H - 36f, 800f, 30f); // along the bottom, under your name: clear of the cards
                Ui.Label(r, prompt, Ui.Font(20, true, TextAnchor.MiddleCenter), m.Turn == me ? Ui.Gold : Ui.Dim);
            }
            var deckSp = _cam.WorldToScreenPoint(DeckAt + new Vector3(0f, -CardView.H * 0.5f - 0.35f, 0f));
            Ui.Label(new Rect(deckSp.x / Ui.S - 60f, (Screen.height - deckSp.y) / Ui.S - 12f, 120f, 24f), m.Deck.Count + " left", Ui.Font(14, false, TextAnchor.MiddleCenter), Ui.Dim);

            // between rounds: the scores
            if (m.Phase == Phase.RoundOver || m.Phase == Phase.GameOver)
            {
                var w = 460f;
                var h = 150f + m.Players * 34f;
                var r = new Rect(Ui.W / 2f - w / 2f, Ui.H * 0.5f - h / 2f - 40f, w, h);
                Ui.Box(r, new Color(0.03f, 0.07f, 0.06f, 0.97f), 18f);
                string title;
                if (m.Phase == Phase.GameOver) title = m.Champion == me ? "You win the game!" : Session.Seats[m.Champion].Name + " wins the game!";
                else if (m.RoundWinner < 0) title = "Nobody finished this round";
                else title = m.RoundWinner == me ? "Your rack is in order!" : Session.Seats[m.RoundWinner].Name + " got their rack in order";
                Ui.Label(new Rect(r.x, r.y + 14f, w, 36f), title, Ui.Font(24, true, TextAnchor.MiddleCenter), Ui.Gold);
                for (var p = 0; p < m.Players; p++)
                {
                    var row = new Rect(r.x + 40f, r.y + 88f + p * 34f, w - 80f, 30f);
                    Ui.Label(row, Session.Seats[p].Name, Ui.Font(18), p == me ? Ui.Gold : Ui.Ink);
                    Ui.Label(row, "+" + m.LastRound[p] + "    <b>" + m.Scores[p] + "</b>", Ui.Font(18, false, TextAnchor.MiddleRight), Ui.Ink);
                }
                var by = r.y + h - 50f;
                if (m.Phase == Phase.RoundOver)
                {
                    if (Session.IsHost)
                    {
                        if (Ui.Button(new Rect(r.x + w / 2f - 110f, by, 220f, 40f), "Next round")) Session.Do(new Act(me, ActKind.NextRound));
                    }
                    else Ui.Label(new Rect(r.x, by, w, 40f), "Waiting for the host to deal...", Ui.Font(16, false, TextAnchor.MiddleCenter), Ui.Dim);
                }
                else
                {
                    if (Session.IsHost && Ui.Button(new Rect(r.x + w / 2f - 230f, by, 220f, 40f), "Play again")) Session.Begin(NewSeed());
                    if (Ui.Button(new Rect(r.x + w / 2f + 10f, by, 220f, 40f), Session.Online && Session.IsHost ? "Back to lobby" : "Leave")) leave();
                }
                Ui.Label(new Rect(r.x, r.y + 50f, w, 24f), "First to " + Match.Target + " wins. 5 points per card in order from the left.", Ui.Font(14, false, TextAnchor.MiddleCenter), Ui.Dim);
            }
        }

        public static ulong NewSeed()
        {
            var b = Guid.NewGuid().ToByteArray();
            return BitConverter.ToUInt64(b, 0) ^ (ulong)DateTime.UtcNow.Ticks;
        }
    }
}
