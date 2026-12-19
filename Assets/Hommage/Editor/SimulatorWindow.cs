using System;
using System.Globalization;
using System.IO;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using UnityEditor;
using UnityEngine;

namespace Hommage.EditorTools
{
    /// <summary>M4: run many AI-vs-AI games and open the HTML report.</summary>
    public sealed class SimulatorWindow : EditorWindow
    {
        const string UnitsPath = "Assets/Hommage/Data/units.json";
        const string TemplatePath = "Assets/Hommage/Data/report-template.html";

        int gamesPerPairing = 200;
        long seed = 1;
        IncomeMode income = IncomeMode.RandomShared;
        bool openWhenDone = true;
        string lastReport;

        [MenuItem("Hommage/Simulator...")]
        public static void Open() => GetWindow<SimulatorWindow>("Hommage Simulator");

        void OnGUI()
        {
            EditorGUILayout.LabelField("Batch simulation", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Every faction plays every faction in both seats (9 pairings), Trivial AI on both sides. " +
                                    "Unit stats are read from units.json each run.", MessageType.None);
            gamesPerPairing = Mathf.Max(1, EditorGUILayout.IntField("Games per pairing", gamesPerPairing));
            seed = Math.Max(0, EditorGUILayout.LongField("Seed", seed));
            income = (IncomeMode)EditorGUILayout.EnumPopup(new GUIContent("Income", "RandomShared: one roll per round in [1.5r, 1.9r], same for both players."), income);
            openWhenDone = EditorGUILayout.Toggle("Open report when done", openWhenDone);
            EditorGUILayout.LabelField("Total games", (gamesPerPairing * 9).ToString("N0"));

            EditorGUILayout.Space();
            if (GUILayout.Button("Run simulation", GUILayout.Height(28))) Run();

            if (!string.IsNullOrEmpty(lastReport))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Last report", EditorStyles.boldLabel);
                EditorGUILayout.SelectableLabel(lastReport, GUILayout.Height(18));
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Open report")) Application.OpenURL("file:///" + lastReport.Replace('\\', '/'));
                    if (GUILayout.Button("Show folder")) EditorUtility.RevealInFinder(lastReport);
                }
            }
        }

        void Run()
        {
            var data = GameData.FromJson(File.ReadAllText(UnitsPath));
            string template = File.ReadAllText(TemplatePath);
            var config = new BatchConfig { GamesPerPairing = gamesPerPairing, Seed = (ulong)seed, Income = income };
            var now = DateTime.Now;
            string folder = Path.GetFullPath(Path.Combine("SimOutput", "report-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            try
            {
                var stats = BatchRunner.Run(data, config, (done, total) =>
                    !EditorUtility.DisplayCancelableProgressBar("Hommage Simulator", $"{done:N0} / {total:N0} games", done / (float)total));
                lastReport = Report.WriteAll(stats, template, folder, now);
                Debug.Log($"[Hommage] {stats.Games:N0} games simulated{(stats.Cancelled ? " (cancelled early)" : "")}. Report: {lastReport}");
                if (openWhenDone) Application.OpenURL("file:///" + lastReport.Replace('\\', '/'));
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}
