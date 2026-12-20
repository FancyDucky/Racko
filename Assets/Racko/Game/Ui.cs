using System.Collections.Generic;
using UnityEngine;

namespace Racko.Game
{
    /// <summary>
    /// Drawing menus and labels with Unity's immediate-mode GUI, laid out on a 720-pixel-high screen that's scaled to
    /// fit (so it looks the same at any resolution). Buttons are drawn rounded, light up under the mouse, and click.
    /// </summary>
    internal static class Ui
    {
        public const float RefHeight = 720f;
        public static float S { get { return Screen.height / RefHeight; } }
        public static float W { get { return Screen.width / S; } }
        public static float H { get { return RefHeight; } }

        public static readonly Color Ink = new Color(0.97f, 0.96f, 0.92f);
        public static readonly Color Dim = new Color(0.75f, 0.8f, 0.78f);
        public static readonly Color Gold = new Color(1f, 0.82f, 0.32f);
        public static readonly Color Panel = new Color(0.04f, 0.08f, 0.07f, 0.86f);
        public static readonly Color ButtonCol = new Color(0.16f, 0.32f, 0.26f, 1f);
        public static readonly Color ButtonHot = new Color(0.98f, 0.78f, 0.3f, 1f);

        /// <summary>Call at the start of every OnGUI.</summary>
        public static void Begin()
        {
            GUI.matrix = Matrix4x4.Scale(new Vector3(S, S, 1f));
            _centres.Clear();
        }

        // ------------------------------------------------------------------ controller focus

        /// <summary>Buttons can be picked with the controller right now (off while it's moving round the table).</summary>
        public static bool PadNav = true;
        /// <summary>Which enabled button (in drawing order) the controller highlight is on.</summary>
        public static int Focus;
        private static readonly List<Vector2> _centres = new List<Vector2>(), _last = new List<Vector2>();

        /// <summary>Call once a frame (on the Layout pass), before drawing: moves the highlight to the nearest button that way.</summary>
        public static void Navigate()
        {
            if (!PadNav || (Pad.X == 0 && Pad.Y == 0) || _last.Count == 0) return;
            Focus = Mathf.Clamp(Focus, 0, _last.Count - 1);
            var dir = new Vector2(Pad.X, -Pad.Y); // screen y runs down
            var from = _last[Focus];
            var best = -1;
            var bestScore = float.MaxValue;
            for (var k = 0; k < _last.Count; k++)
            {
                if (k == Focus) continue;
                var d = _last[k] - from;
                var along = Vector2.Dot(d, dir);
                if (along <= 4f) continue;
                var across = Mathf.Abs(dir.x != 0f ? d.y : d.x);
                var score = along + across * 2.5f;
                if (score < bestScore) { bestScore = score; best = k; }
            }
            if (best >= 0) { Focus = best; Sound.Play(Sfx.Tick, 0.5f); }
        }

        /// <summary>Call at the end of OnGUI.</summary>
        public static void End()
        {
            if (Event.current.type != EventType.Repaint) return;
            _last.Clear();
            _last.AddRange(_centres);
            if (_last.Count > 0) Focus = Mathf.Clamp(Focus, 0, _last.Count - 1);
        }

        private static readonly Dictionary<long, GUIStyle> _styles = new Dictionary<long, GUIStyle>();

        public static GUIStyle Font(int size, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false)
        {
            var key = size * 1000L + (bold ? 100 : 0) + (int)anchor * 2 + (wrap ? 1 : 0);
            GUIStyle s;
            if (_styles.TryGetValue(key, out s)) return s;
            s = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, alignment = anchor, wordWrap = wrap, richText = true };
            s.normal.textColor = Color.white;
            s.padding = new RectOffset(0, 0, 0, 0);
            _styles[key] = s;
            return s;
        }

        public static void Box(Rect r, Color c, float radius = 12f)
        {
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, c, 0f, radius);
        }

        public static void Label(Rect r, string text, GUIStyle style, Color colour, bool shadow = true)
        {
            if (shadow)
            {
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, colour.a * 0.55f);
                GUI.Label(new Rect(r.x + 1.5f, r.y + 2f, r.width, r.height), text, style);
                GUI.color = old;
            }
            var was = GUI.color;
            GUI.color = colour;
            GUI.Label(r, text, style);
            GUI.color = was;
        }

        /// <summary>A button; true the frame it's clicked (or picked with the controller).</summary>
        public static bool Button(Rect r, string text, bool enabled = true, int size = 22)
        {
            var index = -1;
            if (enabled) { index = _centres.Count; _centres.Add(GUIUtility.GUIToScreenPoint(r.center)); } // (screen space: buttons in scroll lists line up with the rest)
            var padHot = enabled && PadNav && Pad.Active && index == Focus;
            var hot = enabled && (padHot || (!Pad.Active && r.Contains(Event.current.mousePosition)));
            var grow = hot ? 3f : 0f;
            var rr = new Rect(r.x - grow, r.y - grow, r.width + grow * 2f, r.height + grow * 2f);
            Box(new Rect(rr.x + 2f, rr.y + 4f, rr.width, rr.height), new Color(0f, 0f, 0f, 0.35f), 14f);
            if (padHot)
            {
                // the controller highlight: a ring that breathes round the button
                var g = 4f + 2f * Mathf.Sin(Time.unscaledTime * 5f);
                Box(new Rect(rr.x - g, rr.y - g, rr.width + g * 2f, rr.height + g * 2f), new Color(1f, 0.95f, 0.75f, 0.85f), 16f + g);
            }
            Box(rr, !enabled ? new Color(0.2f, 0.24f, 0.23f, 0.8f) : hot ? ButtonHot : ButtonCol, 14f);
            Label(rr, text, Font(size, true, TextAnchor.MiddleCenter), !enabled ? new Color(1f, 1f, 1f, 0.35f) : hot ? new Color(0.1f, 0.09f, 0.05f) : Ink, !hot && enabled);
            if (!enabled) return false;
            if (padHot && Pad.TakeConfirm()) { Sound.Play(Sfx.Click); return true; }
            if (GUI.Button(rr, GUIContent.none, GUIStyle.none)) { Sound.Play(Sfx.Click); return true; }
            return false;
        }

        public static float EaseOut(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }
    }

    /// <summary>Short messages that slide in at the top of the screen and fade away.</summary>
    internal static class Toasts
    {
        private sealed class Toast { public string Text; public float At, Life; }
        private static readonly List<Toast> _list = new List<Toast>();

        public static void Show(string text, float seconds = 4f)
        {
            _list.Add(new Toast { Text = text, At = Time.unscaledTime, Life = seconds });
            if (_list.Count > 4) _list.RemoveAt(0);
        }

        public static void Draw()
        {
            var y = 14f;
            for (var k = 0; k < _list.Count; k++)
            {
                var t = _list[k];
                var age = Time.unscaledTime - t.At;
                if (age > t.Life) { _list.RemoveAt(k--); continue; }
                var a = Mathf.Clamp01(Mathf.Min(age / 0.2f, (t.Life - age) / 0.5f));
                var w = 620f;
                var r = new Rect(Ui.W / 2f - w / 2f, y - (1f - Ui.EaseOut(age / 0.3f)) * 30f, w, 44f);
                Ui.Box(r, new Color(0.04f, 0.06f, 0.06f, 0.9f * a), 12f);
                Ui.Label(r, t.Text, Ui.Font(18, false, TextAnchor.MiddleCenter), new Color(1f, 1f, 1f, a));
                y += 52f;
            }
        }
    }
}
