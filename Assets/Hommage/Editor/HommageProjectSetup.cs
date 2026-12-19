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
            if (!File.Exists(ScenePath)) CreateScene();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = PlayerPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            var s = report.summary;
            Debug.Log($"[Hommage] Build {s.result}: {Path.GetFullPath(PlayerPath)} ({s.totalSize / (1024 * 1024)} MB, {s.totalTime.TotalSeconds:0}s, {s.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>Batch mode: create the scene and exit.</summary>
        public static void CreateSceneBatch()
        {
            CreateScene();
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
