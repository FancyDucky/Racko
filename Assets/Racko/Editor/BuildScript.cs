using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Racko.Editor
{
    /// <summary>
    /// Racko > Build Windows / Build Linux, or from the command line:
    /// Unity.exe -batchmode -quit -projectPath . -executeMethod Racko.Editor.BuildScript.BuildWindows
    /// Puts the game in Builds/Windows/Racko.exe (Builds/Linux/Racko.x86_64). The version comes from version.txt
    /// (Tools/release.ps1 bumps it; the updater compares it with GitHub's).
    /// </summary>
    public static class BuildScript
    {
        private const string ScenePath = "Assets/Scenes/Main.unity";

        [MenuItem("Racko/Build Windows")]
        public static void BuildWindows() { Build(BuildTarget.StandaloneWindows64, "Builds/Windows/Racko.exe"); }

        [MenuItem("Racko/Build Linux (Steam Deck)")]
        public static void BuildLinux() { Build(BuildTarget.StandaloneLinux64, "Builds/Linux/Racko.x86_64"); }

        private static void Build(BuildTarget target, string output)
        {
            Prepare();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = target,
                options = BuildOptions.None,
            });
            var ok = report.summary.result == BuildResult.Succeeded;
            // Steam's test app id (480) next to the game until it has its own: Steam won't start without it
            if (ok && File.Exists("steam_appid.txt")) File.Copy("steam_appid.txt", Path.Combine(Path.GetDirectoryName(output), "steam_appid.txt"), true);
            Debug.Log("Racko build: " + report.summary.result + " (" + report.summary.totalErrors + " errors) -> " + Path.GetFullPath(output));
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>The scene (just a camera: the game builds itself when it starts) and the player settings.</summary>
        [MenuItem("Racko/Set up project")]
        public static void Prepare()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            if (File.Exists("version.txt")) PlayerSettings.bundleVersion = File.ReadAllText("version.txt").Trim();
            PlayerSettings.productName = "Racko";
            PlayerSettings.companyName = "FancyDucky";
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            AssetDatabase.SaveAssets();
        }
    }
}
