using System;
using System.IO;
using System.Linq;
using Hommage.Core.AI;
using Hommage.Core.Combat;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;
using UnityEditor;
using UnityEngine;

namespace Hommage.EditorTools
{
    /// <summary>M1 helper: run a fight between two full factions and show the log.</summary>
    public static class SampleFightMenu
    {
        const string UnitsPath = "Assets/Hommage/Data/units.json";

        [MenuItem("Hommage/Run Sample Fight (random factions)")]
        public static void RunRandom()
        {
            var data = Load();
            var seed = (ulong)DateTime.Now.Ticks;
            var rng = new SeededRng(seed);
            var a = data.Factions[rng.Next(data.Factions.Count)];
            var b = data.Factions[rng.Next(data.Factions.Count)];
            Run(a, b, rng.Next(2), seed);
        }

        [MenuItem("Hommage/Run Sample Fight (Humans vs Orcs, seed 1)")]
        public static void RunFixed()
        {
            var data = Load();
            Run(data.Faction("Humans"), data.Faction("Orcs"), 0, 1);
        }

        [MenuItem("Hommage/Run Sample Game (random buyers)")]
        public static void RunGame()
        {
            var data = Load();
            var seed = (ulong)DateTime.Now.Ticks;
            var rng = new SeededRng(seed);
            var a = data.Factions[rng.Next(data.Factions.Count)];
            var b = data.Factions[rng.Next(data.Factions.Count)];
            var game = new Game(a, b, new RandomController(), new RandomController(), new GameRules(), new SeededRng(seed)).Run();
            string text = game.LogText(includeFights: true);

            Directory.CreateDirectory("SimOutput");
            string path = Path.GetFullPath("SimOutput/sample-game.txt");
            File.WriteAllText(path, text);
            Debug.Log($"[Hommage] {a.Name} vs {b.Name}: winner {(game.Winner < 0 ? "none" : Fight.SideLabel(game.Winner))} after {game.Round} rounds. Full log: {path}");
        }

        [MenuItem("Hommage/Run Sample Game (Trivial AI vs Trivial AI)")]
        public static void RunAIGame()
        {
            var data = Load();
            var seed = (ulong)DateTime.Now.Ticks;
            var rng = new SeededRng(seed);
            var a = data.Factions[rng.Next(data.Factions.Count)];
            var b = data.Factions[rng.Next(data.Factions.Count)];
            var game = new Game(a, b, new TrivialAI(), new TrivialAI(), new GameRules(), new SeededRng(seed)).Run();
            string text = game.LogText(includeFights: true);

            Directory.CreateDirectory("SimOutput");
            string path = Path.GetFullPath("SimOutput/sample-ai-game.txt");
            File.WriteAllText(path, text);
            Debug.Log($"[Hommage] AI game {a.Name} vs {b.Name}: {(game.Winner < 0 ? "draw" : players(game))} after {game.Round} rounds. Full log: {path}");

            string players(Game g) => $"{Fight.SideLabel(g.Winner)} ({g.Players[g.Winner].Faction.Name}) wins {g.Players[0].Points}-{g.Players[1].Points}";
        }

        static GameData Load() => GameData.FromJson(File.ReadAllText(UnitsPath));

        static void Run(FactionDef a, FactionDef b, int first, ulong seed)
        {
            var fight = new Fight(a.Units.ToList(), b.Units.ToList(), first, new SeededRng(seed));
            fight.Run();
            string header = $"A = {a.Name}, B = {b.Name}, first = {Fight.SideLabel(first)}, seed = {seed}\n";
            string text = header + fight.LogText();

            Directory.CreateDirectory("SimOutput");
            string path = Path.GetFullPath("SimOutput/sample-fight.txt");
            File.WriteAllText(path, text);
            Debug.Log($"[Hommage] {a.Name} vs {b.Name}: {fight.Result}. Full log: {path}\n\n{text}");
        }
    }
}
