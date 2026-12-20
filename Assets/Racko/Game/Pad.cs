using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Racko.Game
{
    /// <summary>
    /// The controller (any gamepad: Steam Deck, Xbox, PlayStation, Switch Pro through Steam Input), plus the arrow keys
    /// and Enter, which work the same way. Read once a frame: D-pad or left stick to move (held, it repeats), A / Enter
    /// to pick, B / Backspace to go back or throw a card away, Start / Esc for the menu, right stick to tilt a card.
    ///
    /// <see cref="Active"/> says whether you're playing with the controller (or keys) or the mouse, so the game shows a
    /// highlight to move around, or follows the mouse. It flips to whichever you used last.
    /// </summary>
    internal static class Pad
    {
        /// <summary>The last thing used was the controller or the arrow keys (not the mouse).</summary>
        public static bool Active { get; private set; }
        /// <summary>A controller is plugged in (for the button names in hints).</summary>
        public static bool Connected { get { return Gamepad.current != null; } }

        /// <summary>This frame: a step left/right (-1, 0, 1) and up/down (+1 is up).</summary>
        public static int X { get; private set; }
        public static int Y { get; private set; }
        public static bool Confirm, Back, Start;
        public static Vector2 Tilt { get; private set; }

        private static int _frame = -1;
        private static Vector2 _held;
        private static float _nextRepeat;
        private static Vector3 _lastMouse;

        /// <summary>Screenshots: pretend presses, one per frame ("left", "right", "up", "down", "a", "b", "start").</summary>
        public static readonly Queue<string> Fake = new Queue<string>();

        public static void Update()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            X = Y = 0;
            Confirm = Back = Start = false;

            var g = Gamepad.current;
            var dir = Vector2.zero;
            if (g != null)
            {
                dir = g.dpad.ReadValue();
                var stick = g.leftStick.ReadValue();
                if (dir.sqrMagnitude < 0.1f && stick.magnitude > 0.55f) dir = stick;
                Confirm = g.buttonSouth.wasPressedThisFrame;
                Back = g.buttonEast.wasPressedThisFrame;
                Start = g.startButton.wasPressedThisFrame;
                Tilt = g.rightStick.ReadValue();
                if (dir.sqrMagnitude > 0.1f || Confirm || Back || Start || Tilt.sqrMagnitude > 0.2f) Active = true;
            }
            else Tilt = Vector2.zero;

            // the arrow keys and Enter drive the same highlight
            var keys = new Vector2((Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.LeftArrow) ? 1 : 0),
                                   (Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.DownArrow) ? 1 : 0));
            if (keys != Vector2.zero) { dir = keys; Active = true; }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { Confirm = true; Active = true; }
            if (Input.GetKeyDown(KeyCode.Backspace)) { Back = true; Active = true; }
            if (Input.GetKeyDown(KeyCode.Escape)) Start = true;

            // moving the mouse (or clicking) hands control back to it
            var mouse = Input.mousePosition;
            if ((mouse - _lastMouse).sqrMagnitude > 16f || Input.GetMouseButtonDown(0)) Active = false;
            _lastMouse = mouse;

            if (Fake.Count > 0)
            {
                Active = true;
                switch (Fake.Dequeue())
                {
                    case "left": X = -1; break;
                    case "right": X = 1; break;
                    case "up": Y = 1; break;
                    case "down": Y = -1; break;
                    case "a": Confirm = true; break;
                    case "b": Back = true; break;
                    case "start": Start = true; break;
                }
                return;
            }

            // a step when the direction is first pushed, then repeats while it's held
            var step = new Vector2(Mathf.Abs(dir.x) > 0.5f ? Mathf.Sign(dir.x) : 0f, Mathf.Abs(dir.y) > 0.5f ? Mathf.Sign(dir.y) : 0f);
            if (Mathf.Abs(dir.x) > 0.5f && Mathf.Abs(dir.y) > 0.5f) { if (Mathf.Abs(dir.x) >= Mathf.Abs(dir.y)) step.y = 0f; else step.x = 0f; }
            var now = Time.unscaledTime;
            if (step != Vector2.zero && (step != _held || now >= _nextRepeat))
            {
                _nextRepeat = now + (step != _held ? 0.38f : 0.11f);
                X = (int)step.x;
                Y = (int)step.y;
            }
            _held = step;
        }

        /// <summary>Uses up this frame's A press (so one press does one thing).</summary>
        public static bool TakeConfirm() { if (!Confirm) return false; Confirm = false; return true; }
        public static bool TakeBack() { if (!Back) return false; Back = false; return true; }

        /// <summary>The name to show for a button: the controller's, or the key's when there's no controller.</summary>
        public static string Name(string button)
        {
            if (Connected)
                switch (button)
                {
                    case "a": return "A";
                    case "b": return "B";
                    case "move": return "D-pad";
                    case "start": return "Start";
                }
            switch (button)
            {
                case "a": return "Enter";
                case "b": return "Backspace";
                case "move": return "arrows";
                default: return "Esc";
            }
        }
    }
}
