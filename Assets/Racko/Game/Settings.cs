using System.Collections.Generic;
using UnityEngine;

namespace Racko.Game
{
    /// <summary>
    /// The player's settings, saved between runs (PlayerPrefs): how the window is shown, its size, VSync, a frame
    /// limit, and the volume. <see cref="Load"/> applies them when the game starts.
    /// </summary>
    internal static class Settings
    {
        public enum Display { Borderless, Fullscreen, Windowed }

        public static Display Mode = Display.Borderless;
        public static int Width, Height;
        public static bool VSync = true;
        /// <summary>Frames per second when VSync is off (0: no limit).</summary>
        public static int FrameLimit = 120;
        public static readonly int[] FrameLimits = { 30, 60, 90, 120, 144, 165, 240, 0 };

        public static void Load()
        {
            Mode = (Display)Mathf.Clamp(PlayerPrefs.GetInt("display", (int)Display.Borderless), 0, 2);
            Width = PlayerPrefs.GetInt("width", 0);
            Height = PlayerPrefs.GetInt("height", 0);
            VSync = PlayerPrefs.GetInt("vsync", 1) == 1;
            FrameLimit = PlayerPrefs.GetInt("frameLimit", 120);
            if (System.Environment.GetEnvironmentVariable("RACKO_SHOTS_VOLUME") == null) Sound.Volume = PlayerPrefs.GetFloat("volume", 0.6f);
            if (Width <= 0 || Height <= 0) { Width = Screen.currentResolution.width; Height = Screen.currentResolution.height; }
            // screenshot mode (and anyone starting the game with -screen-width) picks its own window
            if (System.Environment.GetEnvironmentVariable("RACKO_SHOTS") != null || HasArg("-screen-width")) { ApplyFrames(); return; }
            ApplyDisplay();
            ApplyFrames();
        }

        public static void Save()
        {
            PlayerPrefs.SetInt("display", (int)Mode);
            PlayerPrefs.SetInt("width", Width);
            PlayerPrefs.SetInt("height", Height);
            PlayerPrefs.SetInt("vsync", VSync ? 1 : 0);
            PlayerPrefs.SetInt("frameLimit", FrameLimit);
            PlayerPrefs.SetFloat("volume", Sound.Volume);
            PlayerPrefs.Save();
        }

        /// <summary>Shows the window the chosen way. Borderless always fills the screen at its own size.</summary>
        public static void ApplyDisplay()
        {
            var native = Screen.currentResolution;
            switch (Mode)
            {
                case Display.Borderless:
                    Screen.SetResolution(native.width, native.height, FullScreenMode.FullScreenWindow);
                    break;
                case Display.Fullscreen:
                    // exclusive fullscreen is Windows only; elsewhere it's borderless at the chosen size
                    Screen.SetResolution(Width, Height, Application.platform == RuntimePlatform.WindowsPlayer ? FullScreenMode.ExclusiveFullScreen : FullScreenMode.FullScreenWindow);
                    break;
                default:
                    // a window can't be bigger than the screen
                    var w = Mathf.Min(Width, native.width);
                    var h = Mathf.Min(Height, native.height);
                    Screen.SetResolution(w, h, FullScreenMode.Windowed);
                    break;
            }
        }

        public static void ApplyFrames()
        {
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            Application.targetFrameRate = VSync ? -1 : (FrameLimit <= 0 ? 1000 : FrameLimit);
        }

        /// <summary>The sizes to choose from: the screen's own modes (each size once), smallest first.</summary>
        public static List<Vector2Int> Sizes()
        {
            var list = new List<Vector2Int>();
            foreach (var r in Screen.resolutions)
            {
                var v = new Vector2Int(r.width, r.height);
                if (v.x >= 800 && v.y >= 600 && !list.Contains(v)) list.Add(v);
            }
            foreach (var v in new[] { new Vector2Int(1280, 720), new Vector2Int(1280, 800), new Vector2Int(1600, 900), new Vector2Int(1920, 1080) })
                if (!list.Contains(v) && v.x <= Screen.currentResolution.width && v.y <= Screen.currentResolution.height) list.Add(v);
            var cur = new Vector2Int(Width, Height);
            if (!list.Contains(cur)) list.Add(cur);
            list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            return list;
        }

        public static string Name(Display d)
        {
            switch (d)
            {
                case Display.Borderless: return "Borderless window";
                case Display.Fullscreen: return "Fullscreen";
                default: return "Windowed";
            }
        }

        private static bool HasArg(string a)
        {
            foreach (var x in System.Environment.GetCommandLineArgs()) if (x == a) return true;
            return false;
        }
    }
}
