using System.IO;
using System.Linq;
using Hommage.UnityUI;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Hommage.EditorTools
{
    /// <summary>Creates the play scene and builds a Windows player (menu items, or -executeMethod in batch mode).</summary>
    public static class HommageProjectSetup
    {
        public const string ScenePath = "Assets/Hommage/Scenes/Hommage.unity";
        public const string UnitsPath = "Assets/Hommage/Data/units.json";
        public const string PlayerPath = "Builds/Windows/Hommage.exe";

        [MenuItem("Hommage/Create Play Scene")]
        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera", typeof(Camera));
            camGo.tag = "MainCamera";
            var cam = camGo.GetComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Ui.Page;
            cam.orthographic = true;

            var app = new GameObject("Hommage").AddComponent<HommageApp>();
            app.unitsJson = AssetDatabase.LoadAssetAtPath<TextAsset>(UnitsPath);
            app.aiValues = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/ai-values.json");
            app.annWeights = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/ann-weights.json");
            app.annBaseValues = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/ann-base-values.json");
            app.openingBook = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/opening-book.json");
            app.valueNet = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/value-net.json");
            app.valueNetInferno = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/value-net-inferno.json");   // Inferno branch
            app.hardStyles = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/hard-styles.json");
            app.annWeightsEarly = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/ann-weights-early.json");   // Expert game plans (29 Dec)
            app.annWeightsLate = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/ann-weights-late.json");
            app.strategyBook = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Hommage/Data/strategy-book.json");

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);

            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Hommage] Created {ScenePath} and made it the first scene in Build Settings. Press Play to start.");
        }

        [MenuItem("Hommage/Build Windows Player")]
        public static void BuildWindows()
        {
            CreateScene();   // always: the scene is generated, and this wires the current data files (units, AI values, Hard AI)
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = System.Environment.GetEnvironmentVariable("HOMMAGE_BUILD_OUT") ?? PlayerPath,   // a scratch build for screenshots
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            var s = report.summary;
            Debug.Log($"[Hommage] Build {s.result}: {Path.GetFullPath(PlayerPath)} ({s.totalSize / (1024 * 1024)} MB, {s.totalTime.TotalSeconds:0}s, {s.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        public const string AndroidPath = "Builds/Android/Hommage-Inferno.apk";   // Inferno branch: a separately named build

        /// <summary>
        /// Android test build (Plan Advanced M3): APK, IL2CPP, ARM64, debug-signed (no keystore needed), rotates between landscape and portrait.
        /// Install over USB: adb install -r Builds/Android/Hommage.apk
        /// </summary>
        [MenuItem("Hommage/Build Android APK")]
        public static void BuildAndroid()
        {
            CreateScene();   // always: the scene is generated, and this wires the current data files (units, AI values, Hard AI)
            PlayerSettings.productName = "Hommage Inferno";   // Inferno branch: installs beside the main game, with its own saves
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.hommage.inferno");
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.forceInternetPermission = true;   // online play (user, 24 Dec)
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = true;             // portrait layout (M2)
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            EditorUserBuildSettings.buildAppBundle = false;
            Directory.CreateDirectory(Path.GetDirectoryName(AndroidPath));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = AndroidPath,
                target = BuildTarget.Android,
                options = BuildOptions.None,
            });
            var s = report.summary;
            Debug.Log($"[Hommage] Android build {s.result}: {Path.GetFullPath(AndroidPath)} ({s.totalSize / (1024 * 1024)} MB, {s.totalTime.TotalSeconds:0}s, {s.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        public const string WebGLPath = "Builds/WebGL";

        /// <summary>
        /// Browser build (29 Dec: the Apple version without a Mac, played in Safari on an iPhone). Uncompressed, so any plain
        /// web server serves it; saved games persist in the browser's storage; no online play (a browser has no sockets).
        /// Serve it on the home network only: it carries the private placeholder art, so never host it publicly.
        /// </summary>
        [MenuItem("Hommage/Build WebGL (browser)")]
        public static void BuildWebGL()
        {
            CreateScene();   // always: the scene is generated, and this wires the current data files (units, AI values, Hard AI)
            PlayerSettings.productName = "Hommage Inferno";   // Inferno branch: its own browser storage
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.threadsSupport = false;
            PlayerSettings.WebGL.dataCaching = false;   // served from the PC on the home network anyway: no point filling the phone's storage
            Directory.CreateDirectory(WebGLPath);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = WebGLPath,
                target = BuildTarget.WebGL,
                options = BuildOptions.None,
            });
            var s = report.summary;
            if (s.result == BuildResult.Succeeded) PatchWebPage(Path.Combine(WebGLPath, "index.html"));
            Debug.Log($"[Hommage] WebGL build {s.result}: {Path.GetFullPath(WebGLPath)} ({s.totalSize / (1024 * 1024)} MB, {s.totalTime.TotalSeconds:0}s, {s.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>The built page: saves sync to the browser's storage, a plain title, and full screen when added to an iPhone's home screen.</summary>
        static void PatchWebPage(string path)
        {
            if (!File.Exists(path)) return;
            var html = File.ReadAllText(path);
            const string sync = "// config.autoSyncPersistentDataPath = true;";
            if (!html.Contains(sync)) Debug.LogWarning("[Hommage] WebGL page: the autoSyncPersistentDataPath line is missing, saved games may not persist");
            html = html.Replace(sync, "config.autoSyncPersistentDataPath = true;   // Hommage: saved games survive a reload")
                       .Replace("<title>Unity Web Player | ", "<title>")
                       .Replace("<meta charset=\"utf-8\">", "<meta charset=\"utf-8\">\n    <meta name=\"apple-mobile-web-app-capable\" content=\"yes\">\n    <meta name=\"mobile-web-app-capable\" content=\"yes\">\n    <meta name=\"apple-mobile-web-app-title\" content=\"Hommage\">");
            File.WriteAllText(path, html);
        }

        /// <summary>Batch mode: create the scene and exit.</summary>
        public static void CreateSceneBatch()
        {
            CreateScene();
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
