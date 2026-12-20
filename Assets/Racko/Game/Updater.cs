using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace Racko.Game
{
    /// <summary>
    /// Checks GitHub for a newer version when the game starts. If there is one it says so, downloads it, and hands over
    /// to a small script that waits for the game to close, copies the new files over the old ones and starts the game
    /// again. No internet, or a problem? The game just starts as normal. While the game runs it checks every few minutes
    /// and says when a new version is out (online games need everyone on the same version).
    ///
    /// Releases: https://github.com/FancyDucky/Racko/releases. Each has version.txt (just the version, like 0.1.1),
    /// Racko-Windows.zip and Racko-Linux.tar.gz (the game in a "Racko" folder). Tools/release.ps1 makes them.
    /// Turn it off for a run with the environment variable RACKO_NOUPDATE=1, or for good in the main menu.
    /// </summary>
    internal sealed class Updater : MonoBehaviour
    {
        public const string Repo = "https://github.com/FancyDucky/Racko";

        private static bool Linux { get { return Application.platform == RuntimePlatform.LinuxPlayer; } }
        private static string ZipName { get { return Linux ? "Racko-Linux.tar.gz" : "Racko-Windows.zip"; } }
        private static string ExeName { get { return Linux ? "Racko.x86_64" : "Racko.exe"; } }

        /// <summary>True while an update is under way: the rest of the game ignores input.</summary>
        public static bool Busy { get; private set; }

        public static bool AutoUpdate
        {
            get { return PlayerPrefs.GetInt("autoUpdate", 1) == 1; }
            set { PlayerPrefs.SetInt("autoUpdate", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>A newer version seen while playing (null: none).</summary>
        public static string Newer { get; private set; }

        private string _status, _detail;
        private float _progress = -1f;
        private bool _failed;

        /// <summary>This copy's version (RACKO_FAKE_VERSION pretends otherwise, to test updating).</summary>
        public static string Current { get { return Environment.GetEnvironmentVariable("RACKO_FAKE_VERSION") ?? Application.version; } }

        private void Start()
        {
            Debug.Log("Racko version " + Current);
            if (Application.isEditor || Environment.GetEnvironmentVariable("RACKO_NOUPDATE") == "1" || Environment.GetEnvironmentVariable("RACKO_SHOTS") != null) return;
            if (Application.platform != RuntimePlatform.WindowsPlayer && !Linux) return;
            StartCoroutine(Watch());
            if (!AutoUpdate) { Debug.Log("Racko: auto-update is off"); return; }
            foreach (var a in Environment.GetCommandLineArgs()) if (a == "-justupdated") { Toasts.Show("Updated to version " + Current + "!", 5f); return; }
            StartCoroutine(Check());
        }

        private static string SteamGameId
        {
            get
            {
                var id = Environment.GetEnvironmentVariable("SteamGameId");
                if (string.IsNullOrEmpty(id) || id == "0") id = Environment.GetEnvironmentVariable("SteamAppId");
                return string.IsNullOrEmpty(id) || id == "0" ? null : id;
            }
        }

        private static UnityWebRequest VersionRequest()
        {
            // a throwaway query string: GitHub caches the "latest" link for a few minutes after a release
            return UnityWebRequest.Get(Repo + "/releases/latest/download/version.txt?t=" + DateTime.UtcNow.Ticks);
        }

        private IEnumerator Watch()
        {
            yield return new WaitForSecondsRealtime(300f);
            while (true)
            {
                if (!Busy)
                {
                    using (var req = VersionRequest())
                    {
                        req.timeout = 8;
                        yield return req.SendWebRequest();
                        var latest = req.result == UnityWebRequest.Result.Success ? req.downloadHandler.text.Trim() : null;
                        if (latest != null && IsNewer(latest, Current))
                        {
                            Newer = latest;
                            Toasts.Show("Version " + latest + " is out! " + (AutoUpdate ? "Restart the game to update." : "Download it from GitHub to keep playing online."), 10f);
                            yield return new WaitForSecondsRealtime(600f);
                            continue;
                        }
                    }
                }
                yield return new WaitForSecondsRealtime(300f);
            }
        }

        private IEnumerator Check()
        {
            string latest;
            using (var req = VersionRequest())
            {
                req.timeout = 6;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Debug.Log("Racko: update check skipped (" + req.error + ")"); yield break; }
                latest = req.downloadHandler.text.Trim();
            }
            if (!IsNewer(latest, Current)) { Debug.Log("Racko: up to date (" + Current + ")"); yield break; }

            Busy = true;
            _status = "Updating to version " + latest;
            _detail = "You have " + Current + ". The game will restart by itself when it's done.";
            yield return new WaitForSecondsRealtime(1.2f);

            var install = Path.GetDirectoryName(Application.dataPath);
            if (!Writable(install))
            {
                Fail("This folder can't be changed (" + install + "), so the game can't update itself. Download version " + latest + " from GitHub, or move the game to a folder like Documents.");
                yield break;
            }

            var work = Path.Combine(Path.GetTempPath(), "RackoUpdate");
            try { if (Directory.Exists(work)) Directory.Delete(work, true); Directory.CreateDirectory(work); }
            catch (Exception ex) { Fail("Couldn't make a folder for the update: " + ex.Message); yield break; }

            var zip = Path.Combine(work, ZipName);
            using (var req = new UnityWebRequest(Repo + "/releases/download/v" + latest + "/" + ZipName, UnityWebRequest.kHttpVerbGET))
            {
                req.downloadHandler = new DownloadHandlerFile(zip) { removeFileOnAbort = true };
                req.timeout = 600;
                var op = req.SendWebRequest();
                while (!op.isDone) { _progress = req.downloadProgress; _detail = "Downloading... " + Mathf.RoundToInt(req.downloadProgress * 100f) + "%"; yield return null; }
                if (req.result != UnityWebRequest.Result.Success) { Fail("The download didn't work (" + req.error + "). The game will start without updating."); yield break; }
            }
            _progress = 1f;
            _detail = "Unpacking...";
            yield return null;

            string source;
            try
            {
                var unpacked = Path.Combine(work, "files");
                if (Linux) Untar(zip, unpacked);
                else ZipFile.ExtractToDirectory(zip, unpacked);
                source = FindGame(unpacked);
                if (source == null) throw new IOException("the download doesn't contain the game");
            }
            catch (Exception ex) { Fail("Couldn't unpack the update: " + ex.Message); yield break; }

            _detail = "Restarting...";
            yield return null;
            try { if (Linux) HandoverLinux(work, source, install); else Handover(work, source, install); }
            catch (Exception ex) { Fail("Couldn't start the update: " + ex.Message); yield break; }
            Application.Quit();
        }

        /// <summary>Windows: a PowerShell script waits for the game to close, copies the new files in, and starts it again.</summary>
        private static void Handover(string work, string source, string install)
        {
            var exe = Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName);
            var args = Environment.GetCommandLineArgs();
            var again = new System.Text.StringBuilder();
            for (var k = 1; k < args.Length; k++) if (args[k] != "-justupdated") again.Append('"').Append(args[k].Replace("\"", "")).Append("\" ");
            again.Append("-justupdated");
            File.WriteAllText(Path.Combine(work, "args.txt"), again.ToString());
            var steamId = SteamGameId ?? "";

            var script = Path.Combine(work, "apply.ps1");
            File.WriteAllText(script, string.Join("\r\n", new[]
            {
                "# Racko updater: waits for the game to close, copies the new version over it, starts it again.",
                "param([int]$GamePid, [string]$Source, [string]$Install, [string]$Exe, [string]$ArgsFile, [string]$SteamId)",
                "try { Wait-Process -Id $GamePid -Timeout 60 -ErrorAction SilentlyContinue } catch { }",
                "Start-Sleep -Milliseconds 700",
                "robocopy $Source $Install /E /R:10 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null",
                "$a = Get-Content -Raw $ArgsFile",
                "if ($SteamId) { Start-Process \"steam://rungameid/$SteamId\" } else { Start-Process -FilePath (Join-Path $Install $Exe) -WorkingDirectory $Install -ArgumentList $a }",
            }));

            var info = new ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"" +
                " -GamePid " + Process.GetCurrentProcess().Id +
                " -Source \"" + source + "\" -Install \"" + install + "\" -Exe \"" + exe + "\" -ArgsFile \"" + Path.Combine(work, "args.txt") + "\"" +
                (steamId.Length > 0 ? " -SteamId " + steamId : ""))
            { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(info);
        }

        private static void Untar(string archive, string into)
        {
            Directory.CreateDirectory(into);
            var info = new ProcessStartInfo("tar", "-xzf \"" + archive + "\" -C \"" + into + "\"") { UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(info))
            {
                if (!p.WaitForExit(120000)) { p.Kill(); throw new IOException("unpacking took too long"); }
                if (p.ExitCode != 0) throw new IOException("tar failed (" + p.ExitCode + ")");
            }
        }

        /// <summary>Linux / Steam Deck: the same in a shell script, which then becomes the game (so Steam's overlay keeps working).</summary>
        private const string LinuxScript =
            "#!/bin/sh\n" +
            "# Racko updater: waits for the game to close, copies the new version over it, starts it again.\n" +
            "pid=\"$1\"; src=\"$2\"; dest=\"$3\"; exe=\"$4\"; argsfile=\"$5\"\n" +
            "i=0\n" +
            "while kill -0 \"$pid\" 2>/dev/null && [ $i -lt 300 ]; do sleep 0.2; i=$((i+1)); done\n" +
            "sleep 0.5\n" +
            "cp -R \"$src/.\" \"$dest/\" || exit 1\n" +
            "chmod +x \"$dest/$exe\"\n" +
            "cd \"$dest\" || exit 1\n" +
            "set --\n" +
            "while IFS= read -r a; do [ -n \"$a\" ] && set -- \"$@\" \"$a\"; done < \"$argsfile\"\n" +
            "exec \"./$exe\" \"$@\" -justupdated\n";

        private static void HandoverLinux(string work, string source, string install)
        {
            string exe;
            try { exe = Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName); } catch { exe = null; }
            if (string.IsNullOrEmpty(exe) || !File.Exists(Path.Combine(install, exe))) exe = ExeName;
            var args = Environment.GetCommandLineArgs();
            var lines = new System.Text.StringBuilder();
            for (var k = 1; k < args.Length; k++) if (args[k] != "-justupdated") lines.Append(args[k].Replace("\n", " ")).Append('\n');
            var argsFile = Path.Combine(work, "args.txt");
            File.WriteAllText(argsFile, lines.ToString());
            var script = Path.Combine(work, "apply.sh");
            File.WriteAllText(script, LinuxScript);
            var info = new ProcessStartInfo("/bin/sh",
                "\"" + script + "\" " + Process.GetCurrentProcess().Id + " \"" + source + "\" \"" + install + "\" \"" + exe + "\" \"" + argsFile + "\"")
            { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(info);
        }

        private static string FindGame(string root)
        {
            if (File.Exists(Path.Combine(root, ExeName))) return root;
            foreach (var d in Directory.GetDirectories(root))
            {
                var found = FindGame(d);
                if (found != null) return found;
            }
            return null;
        }

        private static bool Writable(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, ".update-check");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>"0.1.10" is newer than "0.1.9" (compared as numbers, not text).</summary>
        public static bool IsNewer(string latest, string current)
        {
            Version a, b;
            if (!Version.TryParse(latest, out a) || !Version.TryParse(current, out b)) return false;
            return a > b;
        }

        private void Fail(string why)
        {
            Debug.LogWarning("Racko: update failed: " + why);
            _failed = true;
            _status = "Couldn't update";
            _detail = why;
            StartCoroutine(Dismiss());
        }

        private IEnumerator Dismiss()
        {
            yield return new WaitForSecondsRealtime(6f);
            Busy = false;
            _status = null;
        }

        private void OnGUI()
        {
            if (_status == null) return;
            GUI.depth = -100;
            Ui.Begin();
            Ui.Box(new Rect(0f, 0f, Ui.W, Ui.H), new Color(0.02f, 0.05f, 0.04f, 0.97f), 0f);
            var w = 640f;
            var x = Ui.W / 2f - w / 2f;
            var y = Ui.H / 2f - 90f;
            Ui.Label(new Rect(x, y, w, 60f), _status, Ui.Font(38, true, TextAnchor.MiddleCenter), _failed ? new Color(1f, 0.7f, 0.6f) : Color.white);
            Ui.Label(new Rect(x, y + 70f, w, 80f), _detail ?? "", Ui.Font(18, false, TextAnchor.UpperCenter, true), Ui.Dim);
            if (_progress >= 0f && !_failed)
            {
                var bar = new Rect(x + 70f, y + 160f, w - 140f, 8f);
                Ui.Box(bar, new Color(1f, 1f, 1f, 0.12f), 4f);
                Ui.Box(new Rect(bar.x, bar.y, Mathf.Max(8f, bar.width * _progress), bar.height), Ui.Gold, 4f);
            }
        }
    }
}
