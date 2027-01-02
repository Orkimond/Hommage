using System.Collections.Generic;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Hommage.Core.Data;
using Hommage.Core.Economy;
using Hommage.Core.Sim;

namespace Hommage.Tools
{
    public static class Program
    {
        /// <summary>
        /// 30 Dec (faster sims): games on every core allocate fast, and the default gen0 budget then stops every core for a
        /// collection very often. A 256 MB budget ran the Expert measurement on 24 threads about 1.7x faster (19.0 s -> 11.4 s,
        /// identical reports); 128 MB to 1 GB were the same. The runtime reads it only from the environment (not
        /// runtimeconfig.json), so the simulator starts itself again with it, unless it is set already or
        /// HOMMAGE_SIM_NO_RELAUNCH=1. The child shares this console, so its output goes where this one's would.
        /// </summary>
        static int? RelaunchWithBigGen0(string[] args)
        {
            if (Environment.GetEnvironmentVariable("DOTNET_GCgen0size") != null || Environment.GetEnvironmentVariable("COMPlus_GCgen0size") != null
                || Environment.GetEnvironmentVariable("HOMMAGE_SIM_NO_RELAUNCH") == "1") return null;
            string host = Environment.ProcessPath, entry = System.Reflection.Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(entry)) return null;
            var psi = new ProcessStartInfo { FileName = host, UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add(entry);   // dotnet HommageSim.dll ...
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            psi.Environment["DOTNET_GCgen0size"] = "10000000";   // hexadecimal: 256 MB
            try
            {
                using (var child = Process.Start(psi))
                {
                    child.WaitForExit();
                    return child.ExitCode;
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("(could not restart with the larger gen0 budget, running as is: " + e.Message + ")");
                return null;
            }
        }

        public static int Main(string[] args)
        {
            int almanac = Array.IndexOf(args, "--almanac-md");   // user, 31 Dec: the Almanac as Markdown (one file per page) for the almanac doc
            if (almanac >= 0 && almanac + 1 < args.Length)
            {
                string dir = args[almanac + 1];
                Directory.CreateDirectory(dir);
                var almanacData = GameData.FromJson(File.ReadAllText(Path.Combine(FindProjectRoot(), "Assets/Hommage/Data/units.json")));
                foreach (var (name, text) in Hommage.Core.Sim.AlmanacMarkdown.Sections(almanacData))
                    File.WriteAllText(Path.Combine(dir, name), text);
                Console.WriteLine($"Almanac written to {Path.GetFullPath(dir)}");
                return 0;
            }
            var relaunched = RelaunchWithBigGen0(args);
            if (relaunched.HasValue) return relaunched.Value;
            var config = new BatchConfig();
            string outDir = null;
            int tuneRounds = 0;
            int incomeSearchGames = 0;
            string aiKind = "trivial";
            bool explore = false;
            int balancePasses = 0;
            bool grand = false;
            int tuneAiGenerations = 0, candidates = 24, gamesPerMatch = 10;
            double target = 0.8;
            TuningRules rules = TuningRules.Original;
            for (int i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("Missing value for " + args[i]);
                switch (args[i])
                {
                    case "--games": config.GamesPerPairing = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--threads": Threads = Math.Max(1, int.Parse(Next(), CultureInfo.InvariantCulture)); break;   // games at once (29 Dec); 1 = one after another
                    case "--seed": config.Seed = ulong.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--income":
                        string v = Next().ToLowerInvariant();
                        config.Income = v.StartsWith("fix") ? IncomeMode.Fixed : IncomeMode.RandomShared;
                        break;
                    case "--out": outDir = Next(); break;
                    case "--income-min": config.IncomeMin = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--income-max": config.IncomeMax = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--tune": tuneRounds = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--income-search": incomeSearchGames = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--ai": aiKind = Next().ToLowerInvariant(); break;
                    case "--modifiers": config.UseModifiers = true; break;
                    case "--units": UnitsFile = Next(); break;
                    case "--explore": explore = true; break;
                    case "--grand": grand = true; break;
                    case "--skip-exploiters": SkipExploiters = true; break;
                    case "--unique":   // e.g. "Humans=ExtraHealthLow,Orcs=SweepAll"
                        foreach (var kv in Next().Split(','))
                        {
                            var parts = kv.Split('=');
                            FactionBuildings.Overrides[parts[0].Trim()] = (UniqueEffect)Enum.Parse(typeof(UniqueEffect), parts[1].Trim(), true);
                        }
                        break;
                    case "--faction-buildings":   // e.g. "1=10,2=20,3=30,Humans:3=25"
                        foreach (var kv in Next().Split(','))
                        {
                            var parts = kv.Split('=');
                            GameRules.DefaultFactionBuildingCosts[parts[0].Trim()] = int.Parse(parts[1], CultureInfo.InvariantCulture);
                        }
                        break;
                    case "--retrain-main": retrainMain = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--openings": hardMode = "openings"; break;
                    case "--sanitise-values": return SanitiseValues(FindProjectRoot());
                    case "--train-hard": hardMode = "train"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--opening-book": hardMode = "book"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--strategies": hardMode = "strategies"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;   // 29 Dec: the Expert's game plans
                    case "--strategy-gens": StrategyGens = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--no-strategies": NoStrategies = true; break;
                    case "--ladder": hardMode = "ladder"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--hero-report": hardMode = "report"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--write-styles": hardMode = "styles"; break;
                    case "--train-value": hardMode = "value"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--variety": hardMode = "variety"; hardN = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--easy-share": EasyShare = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--easy-knowledge": EasyKnowledge = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--medium-knowledge": MediumKnowledge = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--seat-b": SeatB = Next().ToLowerInvariant(); break;
                    case "--ann-dir": AnnDir = Next(); break;
                    case "--train-factions": TrainFactions = Next().Split(','); break;
                    case "--league-sample": LeagueSample = int.Parse(Next(), CultureInfo.InvariantCulture); break;   // 1 Jan: --retrain-main against a random K of the league per faction-generation
                    case "--retrain-games": RetrainGames = int.Parse(Next(), CultureInfo.InvariantCulture); break;   // 1 Jan: --retrain-main games per (faction, opponent, seat)
                    case "--campaign": CampaignMaps = Next(); break;   // 2 Jan: play the campaign's built maps (an id, or all)
                    case "--campaign-level": CampaignLevel = Next(); break;   // 2 Jan: every map's enemy at this level (Easy, Medium, Hard)
                    case "--campaign-trace": CampaignTrace = true; break;   // 2 Jan: one game per map, round by round
                    case "--campaign-you": CampaignYou = Next(); break;
                    case "--orcs1-hire": Hommage.Core.Play.Campaign.Orcs1HireEveryTurn = true; break;   // 2 Jan: Grog hires a Guild mercenary every turn
                    case "--orcs3-cut": { var c = Next().Split(','); Hommage.Core.Play.Campaign.Orcs3GoldCut = (int.Parse(c[0]), int.Parse(c[1])); break; }   // 2 Jan: Orcs 3's enemy gold cut after round 6 and after round 10   // 2 Jan: your seat's AI: value (default, the Hard AI) or expert
                    case "--no-diag": NoDiag = true; break;   // 1 Jan: skip the main/bank printout after --retrain-main
                    case "--synergy-plans": Hommage.Core.AI.SearchAI.DefaultSynergyPlans = true; break;   // 1 Jan: the Expert with its synergy candidates
                    case "--no-synergy-inputs": Hommage.Core.AI.NeuralBrain.SynergyInputs = false; break;   // 1 Jan: the network without its synergy inputs
                    case "--book-pairs": BookPairs = Next(); break;   // own | vs | both (with --strategies and --train-factions)
                    case "--focus-opponent": FocusOpponent = Next(); break;
                    case "--lookahead": LookaheadList = Next().Split(',').Select(s => s.Split(':').Select(t => int.Parse(t, CultureInfo.InvariantCulture)).ToArray()).ToArray(); break;   // depth[:variations[:rollouts]]
                    case "--rollouts": Rollouts = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--hard2-rollouts": Hard2Rollouts = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--hard2-depth": Hard2Depth = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--hard2-margin": Hard2Margin = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--hard2-variations": Hard2Variations = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--judge-hidden": JudgeHidden = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--judge-expert-weight": JudgeExpertWeight = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--judge-epochs": JudgeEpochs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--judge-out": JudgeOut = Next(); break;   // Inferno branch: write the trained judge here
                    case "--vents-highest": Hommage.Core.Combat.Fight.VentsHighestAttack = true; break;   // Inferno draft, Vents variation B
                    case "--kennel-attacks": Hommage.Core.Combat.Fight.KennelAttacksToo = true; break;   // Inferno: the rule since 30 Dec
                    case "--kennel-instead": Hommage.Core.Combat.Fight.KennelAttacksToo = false; break;   // Inferno: the draft's rule
                    case "--duels": Duels = int.Parse(Next(), CultureInfo.InvariantCulture); break;   // Inferno branch: equal-gold unit duels, no AI
                    case "--b-dir": BDir = Next(); break;   // seat B = hard2 from this folder (value-net, styles, book, ann)
                    case "--b-rollouts": BRollouts = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--b-depth": BDepth = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--b-margin": BMargin = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--b-variations": BVariations = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--easy-value-share": EasyValueShare = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--medium-value-share": MediumValueShare = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--es": { var e = Next().Split(','); EsSigma = double.Parse(e[0], CultureInfo.InvariantCulture); EsAlpha = double.Parse(e[1], CultureInfo.InvariantCulture); EsGames = int.Parse(e[2], CultureInfo.InvariantCulture); } break;
                    case "--values-file": ValuesFile = Next(); break;
                    case "--skip-penalty": GameRules.DefaultTierSkipPenalty = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--item-interval": GameRules.DefaultItemInterval = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--cycle-bank": cycleBank = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--rate-bank": rateBank = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--hero": foreach (var s in Next().Split(',')) Heroes.Set(s); break;
                    case "--enrage-burn": Hommage.Core.Combat.Fight.EnrageIgnoresBurn = false; break;
                    case "--retreat-undamaged": Hommage.Core.Combat.Fight.RetreatUndamagedOnly = true; break;     // the draft's variations (1 Jan)
                    case "--retreat-keeps-debuffs": Hommage.Core.Combat.Fight.RetreatKeepsDebuffs = true; break;
                    case "--enrage-cap": Hommage.Core.Combat.Fight.EnrageCap = int.Parse(Next(), CultureInfo.InvariantCulture); break;   // 1 Jan: the old Enrage (Burn triggers it), for the frozen check   // e.g. "Arthur.gold=3,Smaug.building=2"
                    case "--full-game": GameRules.SimulateFullGame = true; config.UseModifiers = true; break;
                    // Variety mechanics (user's round 5-6 answers, 23 Dec): calendar events, battlefields, extra buildings.
                    case "--events": GameRules.SimulateVariety = true; Hommage.Core.AI.ValueTable.IncludeVarietyKeys = true; break;
                    case "--economy-buildings": GameRules.SimulateEconomyBuildings = true; Hommage.Core.AI.ValueTable.IncludeVarietyKeys = true; break;
                    case "--no-faction-economy": GameRules.DefaultUseFactionEconomy = false; break;   // without the 26 Dec economy buildings
                    case "--rule":   // e.g. "CrystalsAtOnce=0,LoanInterest=3": any GameRules property, on every game
                        foreach (var kv in Next().Split(',')) { var parts = kv.Split('='); GameRules.Overrides[parts[0].Trim()] = parts[1].Trim(); }
                        break;
                    case "--merc": foreach (var s in Next().Split(',')) Mercenaries.Set(s); break;   // e.g. "Hill Giant.cost=19"
                    // Mages faction (24 Dec): hero set, Guild price progression, batch pairings with Mages only.
                    case "--mage-heroes": Heroes.UseMagesHeroes(Next()); break;   // trivial | concepts
                    case "--guild": { var g = Next().Split(','); Extras.SetGuildCosts(int.Parse(g[0], CultureInfo.InvariantCulture), int.Parse(g[1], CultureInfo.InvariantCulture)); } break;
                    case "--only-faction": BatchConfig.OnlyFaction = Next(); break;   // "Mages", or "Mages+Undead" for that one matchup
                    case "--start-item":   // e.g. "Undead=Thick Bones": that faction starts every game with the item, free (29 Dec)
                    {
                        var kv = Next().Split('=');
                        var item = Items.All.Concat(GraveyardUpgrades.All).FirstOrDefault(x => string.Equals(x.Name, kv[1], StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException("no item " + kv[1]);
                        Game.StartItems ??= new Dictionary<string, List<ItemDef>>();
                        if (!Game.StartItems.TryGetValue(kv[0], out var l)) Game.StartItems[kv[0]] = l = new List<ItemDef>();
                        l.Add(item);
                    }
                    break;
                    case "--start-item-round": Game.StartItemsRound = int.Parse(Next(), CultureInfo.InvariantCulture); break;   // when --start-item arrives (default round 1)
                    case "--corpses-own": GameRules.DefaultCorpses = CorpseSource.Own; break;
                    // Prototypes (27 Dec): debuffs, Wound and Immune outside the Mages; "all" or comma-separated names
                    case "--proto-items": Items.PrototypesOn = new HashSet<string>(Next().Split(','), StringComparer.OrdinalIgnoreCase); break;
                    case "--proto-mercs": Mercenaries.PrototypesOn = new HashSet<string>(Next().Split(','), StringComparer.OrdinalIgnoreCase); break;
                    case "--proto-fields": Battlefields.PrototypesOn = new HashSet<string>(Next().Split(','), StringComparer.OrdinalIgnoreCase); break;
                    case "--witch-hut": { var w = Next().Split(':'); Game.WitchHutRound = int.Parse(w[0], CultureInfo.InvariantCulture); if (w.Length > 1) Game.WitchHutPrice = int.Parse(w[1], CultureInfo.InvariantCulture); } break;   // S252 test
                    case "--no-modifier": Game.RemovedModifiers = Next().Split(',').ToList(); break;   // e.g. "Destroy half"
                    case "--golden-helm-b": Items.GoldenHelmOptionB(); break;   // S257 option B
                    case "--force-modifier":   // e.g. "5=Destroy half,13=Destroy half"
                        Game.ForcedModifiers = Next().Split(',').Select(x => x.Split('=')).ToDictionary(x => int.Parse(x[0], CultureInfo.InvariantCulture), x => x[1]); break;
                    case "--guild-old-debuffs": Hommage.Core.Combat.Fight.GuildOldDebuffs = true; break;   // test: the Guild's debuffs as before 26 Dec
                    case "--corpses-all": GameRules.DefaultCorpses = CorpseSource.All; break;
                    case "--extra-cost":   // e.g. "Workshop=6,Ballista=4"
                        foreach (var kv in Next().Split(',')) { var parts = kv.Split('='); GameRules.DefaultExtraCosts[parts[0].Trim()] = int.Parse(parts[1], CultureInfo.InvariantCulture); }
                        break;
                    case "--merchant-price":   // e.g. "1=5,2=9"
                        foreach (var kv in Next().Split(',')) { var parts = kv.Split('='); GameRules.DefaultMerchantPrices[int.Parse(parts[0], CultureInfo.InvariantCulture)] = int.Parse(parts[1], CultureInfo.InvariantCulture); }
                        break;
                    case "--balance-pass": balancePasses = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--tune-ai": tuneAiGenerations = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--candidates": candidates = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--games-per-match": gamesPerMatch = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--target": target = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                    case "--rules": rules = Next().ToLowerInvariant() == "strict" ? TuningRules.Strict : TuningRules.Original; break;
                    case "-h": case "--help":
                        Console.WriteLine("HommageSim [--games N per pairing (200)] [--seed S (1)] [--income random|fixed] [--out folder]");
                        Console.WriteLine("HommageSim --tune ROUNDS [--target 0.8] [--rules original|strict] [--income-min A --income-max B]   guided balance tuning of units.json");
                        Console.WriteLine("HommageSim --income-search GAMES   try every income range between 1.5x and 2x round");
                        Console.WriteLine("HommageSim --tune-ai GENERATIONS [--candidates 24] [--games-per-match 10]   improve ai-values.json");
                        Console.WriteLine("  add --ai value to any run to use the value AI on both sides (default: Trivial AI)");
                        return 0;
                    default: Console.Error.WriteLine("Unknown argument " + args[i]); return 2;
                }
            }

            string projectRoot = FindProjectRoot();
            var values = LoadValues(projectRoot);
            if (CampaignMaps != null) return CampaignSim(projectRoot, values, CampaignMaps, config.GamesPerPairing, config.Seed);
            if (explore) return Explore(projectRoot, values);
            if (grand) return Grand(projectRoot, values);
            if (retrainMain > 0) return RetrainMain(projectRoot, values, retrainMain);
            if (Duels > 0) return RunDuels(projectRoot, Duels, config.Seed, outDir);
            if (hardMode != null) return Hard(projectRoot, values, hardMode, hardN, config.Seed);
            if (rateBank > 0) return RateBank(projectRoot, rateBank);
            if (cycleBank > 0) return CycleBank(projectRoot, values, cycleBank);
            if (balancePasses > 0) return BalancePass(projectRoot, values, balancePasses);
            if (tuneAiGenerations > 0) return TuneAi(projectRoot, values, tuneAiGenerations, candidates, gamesPerMatch, config.Seed);
            if (aiKind == "compare")
            {
                // Head-to-head: look-ahead value AI (seat A) vs standard value AI (seat B), then the reverse.
                config.ControllerA = () => new Hommage.Core.AI.ValueAI(values, lookahead: true);
                config.ControllerB = () => new Hommage.Core.AI.ValueAI(values);
            }
            if (aiKind == "lookahead")
            {
                config.ControllerA = () => new Hommage.Core.AI.ValueAI(values, lookahead: true);
                config.ControllerB = () => new Hommage.Core.AI.ValueAI(values, lookahead: true);
            }
            if (aiKind == "league")
            {
                var members = new System.Collections.Generic.List<(string, Func<IPlayerController>)> { ("Trivial AI", () => new Hommage.Core.AI.TrivialAI()) };
                foreach (var f in Directory.GetFiles(Path.Combine(projectRoot, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(p => p))
                {
                    var table = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                    string n = Path.GetFileNameWithoutExtension(f);
                    members.Add((n, () => new Hommage.Core.AI.ValueAI(table, n)));
                }
                Console.WriteLine("League: " + string.Join(", ", members.Select(m => m.Item1)));
                Func<IPlayerController> league = () => new Hommage.Core.AI.LeagueAI(members);
                config.ControllerA = league;
                config.ControllerB = league;
                BalanceTuner.Controller = league;
            }
            if (aiKind == "hard")
            {
                // The Hard AI on both sides (network + opening book, no look-ahead): balance measured by the trained network.
                string dir = AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data");
                var brain = Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(Path.Combine(dir, "ann-weights.json")));
                var basePath = Path.Combine(dir, "ann-base-values.json");
                var annBase = File.Exists(basePath) ? Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(basePath)) : values;
                var bookPath = Path.Combine(dir, "opening-book.json");
                var book = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
                config.ControllerA = () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = book };
                config.ControllerB = () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = book };
                BalanceTuner.Controller = () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = book };
            }
            if (aiKind == "hard2")
            {
                // Hard v2 on both sides (search over strategy styles, play-outs scored by the position judge): the balance marker (user, 23 Dec).
                string dir = AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data");
                var gameData = GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(projectRoot, "Assets/Hommage/Data/units.json")));
                var brain = Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(Path.Combine(dir, "ann-weights.json")));
                var basePath = Path.Combine(dir, "ann-base-values.json");
                var annBase = File.Exists(basePath) ? Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(basePath)) : values;
                var bookPath = Path.Combine(dir, "opening-book.json");
                var book = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
                var judge = Hommage.Core.AI.ValueNet.FromJson(File.ReadAllText(Path.Combine(dir, "value-net.json")));
                var pf = new Hommage.Core.AI.PositionFeatures(gameData);
                int featureCount = pf.Count;
                if (!pf.Accepts(judge.Inputs))
                    throw new InvalidOperationException($"value-net.json has {judge.Inputs} inputs but the game now has {featureCount} judge features (items, battlefields or units changed): run --train-value first.");
                var styles = Hommage.Core.AI.ValueTable.StylesFromJson(File.ReadAllText(Path.Combine(dir, "hard-styles.json")));
                var strat = LoadStrategies(dir, gameData, brain);
                if (strat.book != null) Console.WriteLine($"Expert game plans: {strat.book.Entries.Count} hero matchups in the strategy book");
                var tailJudge = TailJudge(dir, gameData);
                if (tailJudge != null) Console.WriteLine("Inferno's turns: value-net-inferno.json");
                Func<IPlayerController> make = () => new Hommage.Core.AI.SearchAI(gameData, brain, annBase, judge, styles)
                    { Book = book, OpponentModel = values, Rollouts = Hard2Rollouts, Depth = Hard2Depth, Margin = Hard2Margin, Variations = Hard2Variations,
                      StrategyBrains = strat.brains, StrategyBook = strat.book, TailJudge = tailJudge };
                config.ControllerA = make;
                config.ControllerB = make;
                BalanceTuner.Controller = make;
            }
            if (aiKind == "value")
            {
                config.ControllerA = () => new Hommage.Core.AI.ValueAI(values);
                config.ControllerB = () => new Hommage.Core.AI.ValueAI(values);
                BalanceTuner.Controller = () => new Hommage.Core.AI.ValueAI(values);
            }
            // Difficulty calibration (27 Dec): --ai KIND sets seat A, --seat-b KIND seat B. Kinds: trivial, oldeasy (the Easy AI
            // before 27 Dec), easy and medium (the value AI on values blended toward prices, --easy-knowledge / --medium-knowledge),
            // value (the value AI, now called Hard). Seat A's score = wins_a summed over matchups.csv (run both orders).
            Hommage.Core.AI.ValueTable easyTable = null, mediumTable = null;
            if (aiKind == "easy" || aiKind == "medium" || SeatB == "easy" || SeatB == "medium")
            {
                var blendData = GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(projectRoot, "Assets/Hommage/Data/units.json")));
                easyTable = Hommage.Core.AI.ValueTable.Blend(values, blendData, EasyKnowledge);
                mediumTable = Hommage.Core.AI.ValueTable.Blend(values, blendData, MediumKnowledge);
            }
            Func<string, Func<IPlayerController>> difficulty = kind => kind switch
            {
                "trivial" => () => new Hommage.Core.AI.TrivialAI(),
                "oldeasy" => () => new Hommage.Core.AI.EasyAI(values, EasyShare),
                "easy" => EasyValueShare < 1 ? () => new Hommage.Core.AI.EasyAI(easyTable, EasyValueShare, "Easy AI") : () => new Hommage.Core.AI.ValueAI(easyTable, "Easy AI"),
                "medium" => MediumValueShare < 1 ? () => new Hommage.Core.AI.EasyAI(mediumTable, MediumValueShare, "Medium AI") : () => new Hommage.Core.AI.ValueAI(mediumTable, "Medium AI"),
                "hard2" => MakeSearch(BDir ?? AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data"),
                    GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(projectRoot, "Assets/Hommage/Data/units.json"))), values, BRollouts, BDepth, BMargin, BVariations),
                "hard2syn" => Syn(MakeSearch(BDir ?? AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data"),
                    GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(projectRoot, "Assets/Hommage/Data/units.json"))), values, BRollouts, BDepth, BMargin, BVariations)),
                "hard2plain" => Plain(MakeSearch(BDir ?? AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data"),
                    GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(projectRoot, "Assets/Hommage/Data/units.json"))), values, BRollouts, BDepth, BMargin, BVariations)),
                "value" => () => new Hommage.Core.AI.ValueAI(values),
                "hard" => MakeNeural(BDir ?? AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data"), values, false),
                "hard1la" => MakeNeural(BDir ?? AnnDir ?? Path.Combine(projectRoot, "Assets/Hommage/Data"), values, true),
                _ => null,
            };
            if (aiKind == "easy" || aiKind == "medium" || aiKind == "oldeasy" || aiKind == "hard1la") config.ControllerA = config.ControllerB = difficulty(aiKind);
            if (SeatB != null)
            {
                var b = difficulty(SeatB);
                if (b == null) { Console.Error.WriteLine("--seat-b takes trivial, oldeasy, easy, medium, value, hard, hard1la, hard2, hard2plain or hard2syn"); return 2; }
                config.ControllerB = b;
            }
            BalanceTuner.IncomeMin = config.IncomeMin;
            BalanceTuner.IncomeMax = config.IncomeMax;
            if (incomeSearchGames > 0) return IncomeSearch(incomeSearchGames, config.Seed);
            if (tuneRounds > 0) return Tune(tuneRounds, target, rules);
            string root = FindProjectRoot();
            var data = GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json")));
            string template = File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/report-template.html"));
            var now = DateTime.Now;
            outDir ??= Path.Combine(root, "SimOutput", "report-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));

            var sw = Stopwatch.StartNew();
            config.Threads = Threads;
            var stats = BatchRunner.Run(data, config, (done, total) =>
            {
                if (done % 500 == 0 || done == total) Console.WriteLine($"  {done}/{total} games ({sw.Elapsed.TotalSeconds:0.0}s)");
                return true;
            });
            string report = Report.WriteAll(stats, template, outDir, now);
            if (Hommage.Core.Combat.Fight.SummonCount > 0 || Hommage.Core.Combat.Fight.ScorchAttacks > 0)   // Inferno (30 Dec): the draft's checks
            {
                var lines = new List<string> { $"summons {Hommage.Core.Combat.Fight.SummonCount}; Scorch attacks {Hommage.Core.Combat.Fight.ScorchAttacks}, on a burning target {Hommage.Core.Combat.Fight.ScorchOnBurning} ({(double)Hommage.Core.Combat.Fight.ScorchOnBurning / Math.Max(1, Hommage.Core.Combat.Fight.ScorchAttacks):P0})" };
                lines.Add($"Purge: {Hommage.Core.Combat.Fight.PurgeCount} purges found a buffed enemy, {Hommage.Core.Combat.Fight.PurgeStacks} buff stacks removed");
                foreach (var kv in Game.FightLengths.OrderBy(k => k.Key)) lines.Add($"fight length {kv.Key}: {kv.Value[1] / (double)Math.Max(1, kv.Value[0]):0.0} activations over {kv.Value[0]} fights, {kv.Value[2]} hit the cap");
                File.WriteAllLines(Path.Combine(outDir, "inferno.txt"), lines);
                foreach (var l in lines) Console.WriteLine(l);
            }
            if (Game.WitchHutRound > 0)
            {
                var w = Game.WitchHutStats;
                string line = $"witch-hut round {Game.WitchHutRound} price {Game.WitchHutPrice}: games with one curser {w[0]}, the curser won {w[1]}; cursed fights {w[2]}, the curser won {w[3]}; both cursed {w[4]}";
                File.WriteAllText(Path.Combine(outDir, "witch-hut.txt"), line + "\n");
                Console.WriteLine(line);
            }
            Console.WriteLine($"{stats.Games} games in {sw.Elapsed.TotalSeconds:0.0}s");
            Console.WriteLine("Report: " + report);
            return 0;
        }

        /// <summary>Guided balance tuning: up to N rounds, one critique-approved change per round, written to units.json.</summary>
        static int Tune(int maxRounds, double target, TuningRules rules)
        {
            string root = FindProjectRoot();
            string path = UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json");
            string logPath = Path.Combine(root, "Tools", "balance-iterations.log");
            string json = File.ReadAllText(path);
            const int benchmark = 1000, quick = 300;
            const ulong seed = 2026;
            var log = new System.Text.StringBuilder();
            void Say(string s) { Console.WriteLine(s); log.AppendLine(s); }

            Say($"===== tuner {DateTime.Now:yyyy-MM-dd HH:mm}: income {BalanceTuner.IncomeMin:0.0}-{BalanceTuner.IncomeMax:0.0} x round, rules {rules.Name}, target worst matchup < {target:P1}, up to {maxRounds} rounds, benchmark {benchmark}/pairing, candidates tested at {quick}/pairing");
            var (normalized, fixes) = rules.Normalize(json);
            if (fixes.Count > 0)
            {
                Say("   normalised to the rules: " + string.Join(", ", fixes));
                json = normalized;
                File.WriteAllText(path, json);
            }
            for (int round = 1; round <= maxRounds; round++)
            {
                var sw = Stopwatch.StartNew();
                var rr = BalanceTuner.Round(json, round, benchmark, quick, seed, rules);
                var (worst, spread) = BalanceTuner.Objective(rr.Baseline);
                Say($"-- round {round}: worst matchup {worst:P1} (" + string.Join(", ", BalanceTuner.CrossMatchups(rr.Baseline).Select(m => $"{m.a} {m.rate:P0} {m.b}")) + ")");
                if (worst < target) { Say($"   all matchups under {target:P1} - stopping"); break; }
                Say($"   candidates: {rr.Tried.Count}; quick baseline worst {rr.QuickWorst:P1}");
                foreach (var t in rr.Tried.Take(5)) Say($"     {t.verdict.Text,-14} {t.verdict.Change,-34} -> worst {t.worst:P1}");
                if (rr.Applied == null) { Say("   no candidate improves the worst matchup - stopping"); break; }
                Say($"   APPLY {rr.Applied.Change} ({rr.Applied.Text}, adj {rr.Applied.Adjusted:0.00})  [{sw.Elapsed.TotalSeconds:0}s]");
                json = rr.Json;
                File.WriteAllText(path, json);
            }
            var final = BalanceTuner.Run(json, benchmark, seed);
            var (fw, _) = BalanceTuner.Objective(final);
            Say($"== final: worst matchup {fw:P1} (" + string.Join(", ", BalanceTuner.CrossMatchups(final).Select(m => $"{m.a} {m.rate:P1} {m.b}")) + ")");
            File.AppendAllText(logPath, log.ToString() + Environment.NewLine);
            return 0;
        }

        static string UnitsFile;
        static int retrainMain, rateBank, cycleBank;

        /// <summary>
        /// Strategy-bank rebuild (Plan Advanced stage C, brief 3): train a rush, a mid-tier and a swarm AI against the bank
        /// (GENS generations each, from the main AI), add them to the bank, then check every faction matchup for counters
        /// and A1&gt;B1&gt;A2&gt;B2&gt;A1 cycles.
        /// </summary>
        static int CycleBank(string root, Hommage.Core.AI.ValueTable values, int gens)
        {
            string unitsPath = UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json");
            var data = GameData.FromJson(File.ReadAllText(unitsPath));
            string leagueDir = Path.Combine(root, "Assets/Hommage/Data/AILeague");
            var bank = new List<(string, Func<IPlayerController>)>();
            foreach (var f in Directory.GetFiles(leagueDir, "*.json").OrderBy(p => p))
            {
                var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                string n = Path.GetFileNameWithoutExtension(f);
                bank.Add((n, () => new Hommage.Core.AI.ValueAI(tb, n)));
            }
            var rng = new SeededRng(31337);
            var members = new List<GrandTraining.Member>();
            string tag = "c" + DateTime.Now.ToString("MMddHHmm", CultureInfo.InvariantCulture);
            foreach (var style in new[] { "rush", "midtier", "swarm" })
            {
                var start = GrandTraining.Archetype(data, values, style, rng);
                var t = Hommage.Core.Sim.ValueTuner.Tune(data, start, new Hommage.Core.Sim.ValueTuner.Settings
                    { Generations = gens, Candidates = 24, GamesPerMatch = 2, Seed = rng.NextULong(), Opponents = bank },
                    s => { if (s.StartsWith($"gen {gens} ")) Console.WriteLine($"   {style} {s}"); });
                string name = $"{tag}-{style}";
                File.WriteAllText(Path.Combine(leagueDir, name + ".json"), t.ToJson(data));
                var tt = t;
                members.Add(new GrandTraining.Member { Name = name, Style = style, Make = () => new Hommage.Core.AI.ValueAI(tt, name) });
                Console.WriteLine($"- trained {name} [{DateTime.Now:HH:mm}]");
            }
            var prints = new Dictionary<string, GrandTraining.Fingerprint>();
            GrandTraining.Payoff(data, members, 20, 77, prints);
            Console.WriteLine("\nStrategy fingerprints (avg T4 / T5 build round, low-tier share of purchases, win rate):");
            foreach (var p in prints.Values.OrderBy(p => p.Faction).ThenBy(p => p.Member))
                Console.WriteLine($"   {p.Faction,-7} {p.Member,-22} T4 r{p.T4Round:0.0}  T5 r{p.T5Round:0.0}  low-tier {p.LowTierShare:P0}  win {p.WinRate:P0}  -> {p.Style}");
            var pay = GrandTraining.MatchupPayoff(data, members, 40, 99);
            Console.WriteLine("\nPer matchup (row = A strategy, column = B strategy, A's win rate):");
            int counterAll = 0, cycles = 0, pairs = 0;
            var names = members.Select(m => m.Style).ToList();
            foreach (var a in data.Factions)
                foreach (var b in data.Factions)
                {
                    if (string.CompareOrdinal(a.Name, b.Name) >= 0) continue;
                    pairs++;
                    var p = pay[(a.Name, b.Name)];
                    int n = members.Count;
                    Console.WriteLine($"  {a.Name} vs {b.Name}:           " + string.Join(" ", names.Select(x => x.PadLeft(8))));
                    for (int i = 0; i < n; i++) Console.WriteLine($"     {names[i],-22}" + string.Join(" ", Enumerable.Range(0, n).Select(j => (p[i, j] * 100).ToString("0").PadLeft(7) + "%")));
                    // Every strategy has a counter on the other side?
                    bool aCountered = Enumerable.Range(0, n).All(i => Enumerable.Range(0, n).Any(j => p[i, j] <= 0.45));
                    bool bCountered = Enumerable.Range(0, n).All(j => Enumerable.Range(0, n).Any(i => p[i, j] >= 0.55));
                    // A cycle: A1 > B1, B2 > A1, A2 > B2, B1 > A2 (each by 55%+).
                    bool cycle = false;
                    for (int a1 = 0; a1 < n && !cycle; a1++) for (int a2 = 0; a2 < n && !cycle; a2++) for (int b1 = 0; b1 < n && !cycle; b1++) for (int b2 = 0; b2 < n && !cycle; b2++)
                        if (a1 != a2 && b1 != b2 && p[a1, b1] >= 0.55 && p[a1, b2] <= 0.45 && p[a2, b2] >= 0.55 && p[a2, b1] <= 0.45) cycle = true;
                    if (aCountered && bCountered) counterAll++;
                    if (cycle) cycles++;
                    Console.WriteLine($"     every strategy countered: {(aCountered && bCountered ? "yes" : "no")} · cycle: {(cycle ? "yes" : "no")}");
                }
            Console.WriteLine($"\nSummary: {counterAll}/{pairs} matchups where every strategy has a counter; {cycles}/{pairs} with an A>B>A>B cycle.");
            return 0;
        }

        /// <summary>Rates every strategy-bank AI: win rate as seat A against random other bank members, every faction pairing.</summary>
        static int RateBank(string root, int gamesPerPairing)
        {
            string unitsPath = UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json");
            var data = GameData.FromJson(File.ReadAllText(unitsPath));
            var members = new List<(string name, Func<IPlayerController> make)> { ("trivial", () => new Hommage.Core.AI.TrivialAI()) };
            foreach (var f in Directory.GetFiles(Path.Combine(root, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(p => p))
            {
                var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                string n = Path.GetFileNameWithoutExtension(f);
                members.Add((n, () => new Hommage.Core.AI.ValueAI(tb, n)));
            }
            var results = new (string name, double rate)[members.Count];
            System.Threading.Tasks.Parallel.For(0, members.Count, i =>
            {
                var rng = new SeededRng((ulong)(1000 + i));
                int wins = 0, games = 0;
                foreach (var fa in data.Factions)
                    foreach (var fb in data.Factions)
                        for (int g = 0; g < gamesPerPairing; g++)
                        {
                            int j = rng.Next(members.Count - 1);
                            if (j >= i) j++;
                            var game = new Game(fa, fb, members[i].make(), members[j].make(), GameRules.Simulation(), new SeededRng(rng.NextULong())).Run();
                            games++;
                            if (game.Winner == 0) wins++;
                        }
                results[i] = (members[i].name, wins / (double)games);
            });
            foreach (var r in results.OrderByDescending(r => r.rate)) Console.WriteLine($"{r.rate:0.000}  {r.name}");
            return 0;
        }

        /// <summary>Retrain the main AI against the strategy bank (after a rules or unit change), save it, then benchmark main and bank.</summary>
        static int RetrainMain(string root, Hommage.Core.AI.ValueTable values, int gens)
        {
            string unitsPath = UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json");
            GameData Data() => GameData.FromJson(File.ReadAllText(unitsPath));
            var league = new List<(string, Func<IPlayerController>)>();   // the Trivial AI was retired from the bank on 20 Dec (28% vs the bank)
            foreach (var f in Directory.GetFiles(Path.Combine(root, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(p => p))
            {
                var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                string n = Path.GetFileNameWithoutExtension(f);
                league.Add((n, () => new Hommage.Core.AI.ValueAI(tb, n)));
            }
            Console.WriteLine($"Retraining main AI for {gens} generations against {league.Count} bank AIs [{DateTime.Now:HH:mm}]");
            var main = Hommage.Core.Sim.ValueTuner.Tune(Data(), values, new Hommage.Core.Sim.ValueTuner.Settings
                { Generations = gens, Candidates = 24, GamesPerMatch = RetrainGames > 0 ? RetrainGames : TrainFactions != null ? 4 : 2, Seed = 4242, Opponents = league,
                  OnlyFactions = TrainFactions, FocusOpponent = FocusOpponent, OpponentSample = LeagueSample },
                s => { if (s.StartsWith($"gen {gens} ")) Console.WriteLine("   " + s); });
            File.WriteAllText(ValuesPath(root), main.ToJson(Data()));
            var tag = "r" + DateTime.Now.ToString("MMddHHmm", CultureInfo.InvariantCulture) + "-main";
            if (ValuesFile == null) File.WriteAllText(Path.Combine(root, "Assets/Hommage/Data/AILeague", tag + ".json"), main.ToJson(Data()));
            foreach (var seed in NoDiag ? new ulong[0] : new ulong[] { 777, 31337 })
                foreach (var (label, make) in new (string, Func<IPlayerController>)[] {
                    ("main", () => new Hommage.Core.AI.ValueAI(main)),
                    ("bank", () => new Hommage.Core.AI.LeagueAI(league)) })
                {
                    var s = BatchRunner.Run(Data(), new BatchConfig { GamesPerPairing = 500, Seed = seed, ControllerA = make, ControllerB = make, Threads = Threads });
                    var (w, _) = BalanceTuner.Objective(s);
                    Console.WriteLine($"- {label} vs {label}, seed {seed}: worst {w:P1} · "
                        + string.Join(", ", s.Factions.Values.Select(f => $"{f.Name} {(double)f.WinsVsOthers / Math.Max(1, f.GamesVsOthers):P0}"))
                        + " · " + string.Join(" | ", BalanceTuner.CrossMatchups(s).Select(m => $"{m.a} {m.rate:P0} vs {m.b}")));
                }
            Console.WriteLine($"Done {DateTime.Now:HH:mm}");
            return 0;
        }
        /// <summary>Resume a grand run after phase 1: the exploiters it saved are already in the AILeague folder.</summary>
        static bool SkipExploiters;

        /// <summary>The grand run: league of strategies, main AI, neural AI, payoff network, balance passes against the league.</summary>
        static int Grand(string root, Hommage.Core.AI.ValueTable values)
        {
            string unitsPath = UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json");   // --units runs on a copy (a proposal)
            string leagueDir = Path.Combine(root, "Assets/Hommage/Data/AILeague");
            string dir = Path.Combine(root, "SimOutput", "grand-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            var sum = new System.Text.StringBuilder();
            void Say(string s) { Console.WriteLine(s); sum.AppendLine(s); File.WriteAllText(Path.Combine(dir, "summary.md"), sum.ToString()); }
            var sw = Stopwatch.StartNew();
            string T() => $"[{sw.Elapsed.TotalMinutes:0}m]";
            GameData Data() => GameData.FromJson(File.ReadAllText(unitsPath));
            var rng = new Hommage.Core.Sim.SeededRng(2412);
            Say($"# Grand training {DateTime.Now:yyyy-MM-dd HH:mm} (full game: {GameRules.SimulateFullGame}; units: {unitsPath})");

            var league = new System.Collections.Generic.List<GrandTraining.Member>();   // Trivial AI retired from the bank (20 Dec)
            foreach (var f in Directory.GetFiles(leagueDir, "*.json").OrderBy(p => p))
            {
                var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                string n = Path.GetFileNameWithoutExtension(f);
                league.Add(new GrandTraining.Member { Name = n, Style = "earlier tuning", Make = () => new Hommage.Core.AI.ValueAI(tb, n) });
            }
            List<(string, Func<IPlayerController>)> Opp() => league.Select(m => (m.Name, m.Make)).ToList();
            string runTag = "r" + DateTime.Now.ToString("MMddHHmm", CultureInfo.InvariantCulture);
            void AddValueMember(string name, string style, Hommage.Core.AI.ValueTable tb, GameData d)
            {
                name = runTag + "-" + name;
                File.WriteAllText(Path.Combine(leagueDir, name + ".json"), tb.ToJson(d));
                league.Add(new GrandTraining.Member { Name = name, Style = style, Make = () => new Hommage.Core.AI.ValueAI(tb, name) });
            }
            Hommage.Core.AI.ValueTable Train(Hommage.Core.AI.ValueTable start, int gens, string label)
            {
                var t = Hommage.Core.Sim.ValueTuner.Tune(Data(), start, new Hommage.Core.Sim.ValueTuner.Settings
                    { Generations = gens, Candidates = 24, GamesPerMatch = 2, Seed = rng.NextULong(), Opponents = Opp() },
                    s => { if (s.StartsWith($"gen {gens} ")) Say($"   {label} {s}"); });
                return t;
            }

            // Phase 1: exploiters with different starting styles, each trained to beat the league so far.
            Say($"\n## Phase 1: strategy exploiters {T()}");
            for (int k = 0; k < (SkipExploiters ? 0 : 12); k++)
            {
                string style = GrandTraining.Archetypes[k % GrandTraining.Archetypes.Length];
                var start = GrandTraining.Archetype(Data(), Hommage.Core.AI.ValueTable.Default(Data()), style, rng);
                AddValueMember($"x{k + 1:00}-{style}", style, Train(start, 20, $"x{k + 1:00}-{style}"), Data());
                Say($"- added x{k + 1:00}-{style} {T()}");
            }

            // Phase 2: main AI trained against the whole league, picked at random per game.
            Say($"\n## Phase 2: main AI vs the whole league {T()}");
            var main = Train(values, 40, "main");
            AddValueMember("main", "league-trained", main, Data());
            File.WriteAllText(ValuesPath(root), main.ToJson(Data()));

            // Phase 3: neural AI against the league and itself.
            Say($"\n## Phase 3: neural AI {T()}");
            var brain = GrandTraining.TrainNeural(Data(), main, Hommage.Core.AI.NeuralBrain.Zero(Data()), league, 150, 12, 0.05, 0.05, 2, rng.NextULong(), Say);
            File.WriteAllText(Path.Combine(root, "Assets/Hommage/Data/ann-weights.json"), brain.ToJson());
            var mainForNeural = main;
            league.Add(new GrandTraining.Member { Name = runTag + "-neural", Style = "neural network", Make = () => new Hommage.Core.AI.NeuralAI(brain, mainForNeural) });

            // Phase 4: payoff network before balance.
            Say($"\n## Phase 4: who beats whom (before balance) {T()}");
            var prints = new System.Collections.Generic.Dictionary<string, GrandTraining.Fingerprint>();
            var pay = GrandTraining.Payoff(Data(), league, 6, 99, prints);
            GrandTraining.WritePayoff(dir, "before", league, pay, prints, Say);

            // Phase 5-6: balance passes against the league, retraining main + 3 exploiters in between.
            for (int pass = 1; pass <= 2; pass++)
            {
                Say($"\n## Phase 5.{pass}: unit balance against the league {T()}");
                var members = league.ToList();
                BalanceTuner.Controller = () => new Hommage.Core.AI.LeagueAI(members.Select(m => (m.Name, m.Make)).ToList());
                UnitsFile = unitsPath;
                Tune(10, 0.6, TuningRules.Strict);
                var s2 = BalanceTuner.Run(File.ReadAllText(unitsPath), 1000, 2026);
                var (w, _) = BalanceTuner.Objective(s2);
                Say($"   league after pass {pass}: worst {w:P1} · " + string.Join(" | ", BalanceTuner.CrossMatchups(s2).Select(m => $"{m.a} {m.rate:P0} vs {m.b}")));
                if (pass == 2) break;
                Say($"\n## Phase 6: retrain main and 3 new exploiters on the new units {T()}");
                main = Train(main, 20, "main");
                AddValueMember("main-2", "league-trained", main, Data());
                File.WriteAllText(ValuesPath(root), main.ToJson(Data()));
                foreach (var style in new[] { "rush", "tech", "swarm" })
                    AddValueMember($"y-{style}", style, Train(GrandTraining.Archetype(Data(), Hommage.Core.AI.ValueTable.Default(Data()), style, rng), 20, "y-" + style), Data());
            }

            // Phase 7: final network and benchmarks.
            Say($"\n## Phase 7: final network {T()}");
            prints.Clear();
            pay = GrandTraining.Payoff(Data(), league, 6, 199, prints);
            GrandTraining.WritePayoff(dir, "after", league, pay, prints, Say);
            var template = File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/report-template.html"));
            var finalMembers = league.ToList();
            foreach (var (label, make) in new (string, Func<IPlayerController>)[] {
                ("league", () => new Hommage.Core.AI.LeagueAI(finalMembers.Select(m => (m.Name, m.Make)).ToList())),
                ("main", () => new Hommage.Core.AI.ValueAI(main)),
                ("neural", () => new Hommage.Core.AI.NeuralAI(brain, main)) })
            {
                var s = BatchRunner.Run(Data(), new BatchConfig { GamesPerPairing = 1000, Seed = 777, ControllerA = make, ControllerB = make, Threads = Threads });
                Report.WriteAll(s, template, Path.Combine(dir, "final-" + label), DateTime.Now);
                var (w, _) = BalanceTuner.Objective(s);
                Say($"- final {label} vs {label}: worst {w:P1} · " + string.Join(" | ", BalanceTuner.CrossMatchups(s).Select(m => $"{m.a} {m.rate:P0} vs {m.b}")));
            }
            Say($"\nDone {DateTime.Now:HH:mm} ({sw.Elapsed.TotalMinutes:0} minutes)");
            return 0;
        }

        /// <summary>Value-AI balance pass: repeat (tune AI values -> tune units under the value AI with the strict rules -> benchmark).</summary>
        static int BalancePass(string root, Hommage.Core.AI.ValueTable values, int passes)
        {
            string unitsPath = Path.Combine(root, "Assets/Hommage/Data/units.json");
            string logPath = Path.Combine(root, "Tools", "balance-pass.log");
            void Say(string s) { Console.WriteLine(s); File.AppendAllText(logPath, s + Environment.NewLine); }
            Say($"===== value-AI balance pass {DateTime.Now:yyyy-MM-dd HH:mm}: {passes} passes");
            for (int pass = 1; pass <= passes; pass++)
            {
                var data = GameData.FromJson(File.ReadAllText(unitsPath));
                Say($"-- pass {pass}: tuning AI values (30 generations) [{DateTime.Now:HH:mm}]");
                values = Hommage.Core.Sim.ValueTuner.Tune(data, values, new Hommage.Core.Sim.ValueTuner.Settings { Generations = 30, Candidates = 24, GamesPerMatch = 20, Seed = (ulong)(100 + pass) },
                    s => { if (s.Contains("gen 30")) Say("   " + s); });
                File.WriteAllText(ValuesPath(root), values.ToJson(data));
                var v = values;
                BalanceTuner.Controller = () => new Hommage.Core.AI.ValueAI(v);
                Say($"-- pass {pass}: tuning units under the value AI [{DateTime.Now:HH:mm}]");
                UnitsFile = unitsPath;
                Tune(10, 0.6, TuningRules.Strict);
                var s2 = BalanceTuner.Run(File.ReadAllText(unitsPath), 1000, 2026);
                var (w, _) = BalanceTuner.Objective(s2);
                Say($"   after pass {pass}: worst {w:P1} · " + string.Join(" | ", BalanceTuner.CrossMatchups(s2).Select(m => $"{m.a} {m.rate:P0} vs {m.b}"))
                    + " · " + string.Join(", ", s2.Factions.Values.Select(f => $"{f.Name} {(double)f.WinsVsOthers / Math.Max(1, f.GamesVsOthers):P0}")));
            }
            Say($"===== done {DateTime.Now:HH:mm}");
            return 0;
        }

        /// <summary>Overnight exploration: benchmarks with both AIs, with/without modifiers, AI vs AI, income under the value AI,
        /// and strict-rule unit tuning under the value AI written to a proposal file (units.json is not touched).</summary>
        static int Explore(string root, Hommage.Core.AI.ValueTable values)
        {
            string unitsPath = Path.Combine(root, "Assets/Hommage/Data/units.json");
            string json = File.ReadAllText(unitsPath);
            var data = GameData.FromJson(json);
            string dir = Path.Combine(root, "SimOutput", "explore-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            string template = File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/report-template.html"));
            var sum = new System.Text.StringBuilder();
            void Say(string s) { Console.WriteLine(s); sum.AppendLine(s); File.WriteAllText(Path.Combine(dir, "summary.md"), sum.ToString()); }
            Func<IPlayerController> trivial = () => new Hommage.Core.AI.TrivialAI(), value = () => new Hommage.Core.AI.ValueAI(values);
            Say($"# Exploration {DateTime.Now:yyyy-MM-dd HH:mm}");

            void Bench(string label, Func<IPlayerController> a, Func<IPlayerController> b, bool mods, int games)
            {
                var sw = Stopwatch.StartNew();
                var cfg = new BatchConfig { GamesPerPairing = games, Seed = 2026, ControllerA = a, ControllerB = b, UseModifiers = mods, Threads = Threads };
                var s = BatchRunner.Run(data, cfg);
                Report.WriteAll(s, template, Path.Combine(dir, label), DateTime.Now);
                var (w, _) = BalanceTuner.Objective(s);
                Say($"\n## {label} ({s.Games} games, {sw.Elapsed.TotalSeconds:0}s)");
                Say("matchups: " + string.Join(" | ", BalanceTuner.CrossMatchups(s).Select(m => $"{m.a} {m.rate:P0} vs {m.b}")) + $" | worst {w:P1}");
                Say("seat A wins by pairing: " + string.Join(" | ", s.Matchups.Select(m => $"{m.A}(A) v {m.B}: {(double)m.WinsA / Math.Max(1, m.Games):P0}")));
                Say("factions: " + string.Join(" | ", s.Factions.Values.Select(f => $"{f.Name} {(double)f.WinsVsOthers / Math.Max(1, f.GamesVsOthers):P0} vs others, first-player fight wins {(double)f.FightsFirstWon / Math.Max(1, f.FightsFirstDecisive):P0}, {(double)f.Rounds / Math.Max(1, f.Games):0.0} rounds")));
                var crit = BalanceTuner.Critique(s, json, TuningRules.Strict).OrderByDescending(v => v.Adjusted).ToList();
                File.WriteAllLines(Path.Combine(dir, label, "critique.csv"), new[] { "unit,faction,raw,adjusted,verdict,change" }
                    .Concat(crit.Select(v => $"{v.Unit.Name},{v.Unit.Faction},{v.Raw:0.00},{v.Adjusted:0.00},\"{v.Text}\",\"{v.Change}\"")));
                Say("most over: " + string.Join(", ", crit.Take(4).Select(v => $"{v.Unit.Name} {v.Adjusted:0.00}")) + " · most under: " + string.Join(", ", crit.AsEnumerable().Reverse().Take(4).Select(v => $"{v.Unit.Name} {v.Adjusted:0.00}")));
            }

            Bench("trivial", trivial, trivial, false, 2000);
            Bench("value", value, value, false, 2000);
            Bench("trivial-modifiers", trivial, trivial, true, 2000);
            Bench("value-modifiers", value, value, true, 2000);
            Bench("value(A)-vs-trivial(B)", value, trivial, false, 1000);
            Bench("trivial(A)-vs-value(B)", trivial, value, false, 1000);

            BalanceTuner.Controller = value;
            Say("\n## Income search with the value AI (500/pairing)");
            foreach (var r in BalanceTuner.IncomeSearch(json, 500, 2026).Take(6)) Say($"income {r.min:0.0}-{r.max:0.0}: worst {r.worst:P1}");

            Say("\n## Strict-rule unit tuning with the value AI (proposal only)");
            string proposal = Path.Combine(dir, "units-proposal-value-ai.json");
            File.WriteAllText(proposal, json);
            UnitsFile = proposal;
            Tune(25, 0.6, TuningRules.Strict);
            Say(string.Join("\n", File.ReadAllLines(Path.Combine(root, "Tools", "balance-iterations.log")).Reverse().TakeWhile(l => !l.StartsWith("===== tuner")).Reverse().Where(l => l.Contains("APPLY") || l.Contains("final") || l.Contains("round 1:"))));
            Say($"\nDone {DateTime.Now:HH:mm}");
            return 0;
        }

        /// <summary>--values-file: read and write AI values here instead of ai-values.json (experiments; no bank entry is added).</summary>
        static string ValuesFile;

        /// <summary>23 Dec fix: pull every saved value table (main, Hard AI base, the bank) back into the value range.</summary>
        static int SanitiseValues(string root)
        {
            var data = GameData.FromJson(File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/units.json")));
            var files = new List<string> { Path.Combine(root, "Assets/Hommage/Data/ai-values.json"), Path.Combine(root, "Assets/Hommage/Data/ann-base-values.json") };
            files.AddRange(Directory.GetFiles(Path.Combine(root, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(f => f));
            foreach (var path in files.Where(File.Exists))
            {
                var t = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(path));
                int n = 0;
                foreach (var f in data.Factions) if (t.Factions.TryGetValue(f.Name, out var fv)) n += fv.Sanitise(f);
                File.WriteAllText(path, t.ToJson(data));
                Console.WriteLine($"{Path.GetFileName(path)}: {n} values pulled into range");
            }
            return 0;
        }
        static string hardMode;
        static int hardN;
        static double EasyShare = Hommage.Core.AI.EasyAI.EasyShare;
        /// <summary>Easy's and Medium's knowledge (27 Dec: values part of the way from prices to the trained ones), for calibration.</summary>
        static double EasyKnowledge = Hommage.Core.AI.Difficulty.EasyKnowledge, MediumKnowledge = Hommage.Core.AI.Difficulty.MediumKnowledge;
        /// <summary>--seat-b KIND: seat B's AI when it differs from seat A's (difficulty calibration).</summary>
        static string SeatB;
        static string AnnDir;
        /// <summary>Play-outs per candidate plan for --ai hard2 (the app uses 8).</summary>
        static int Hard2Rollouts = 8;
        /// <summary>28 Dec: the other SearchAI settings (A side) and seat B's own Expert (--seat-b hard2) for head-to-heads.</summary>
        static int Hard2Depth = 2, Hard2Variations = 3, BRollouts = 8, BDepth = 2, BVariations = 3;
        static double Hard2Margin = 0.015, BMargin = 0.015;
        static string BDir;
        /// <summary>The Expert's game plans (29 Dec): leave them out (--no-strategies), and the generations each plan's network trains.</summary>
        static bool NoStrategies;
        static int StrategyGens = 6;

        static string StrategyPath(string dir, Hommage.Core.AI.StrategyKind s) => Path.Combine(dir, $"ann-weights-{Hommage.Core.AI.Strategies.Name(s)}.json");

        /// <summary>The early and late networks and the strategy book from <paramref name="dir"/> (null when missing or switched off).</summary>
        static (IReadOnlyDictionary<Hommage.Core.AI.StrategyKind, Hommage.Core.AI.NeuralBrain> brains, Hommage.Core.AI.StrategyBook book) LoadStrategies(
            string dir, GameData data, Hommage.Core.AI.NeuralBrain main)
        {
            string bookPath = Path.Combine(dir, "strategy-book.json");
            var early = StrategyPath(dir, Hommage.Core.AI.StrategyKind.Early);
            var late = StrategyPath(dir, Hommage.Core.AI.StrategyKind.Late);
            if (NoStrategies || !File.Exists(bookPath) || !File.Exists(early) || !File.Exists(late)) return (null, null);
            var brains = new Dictionary<Hommage.Core.AI.StrategyKind, Hommage.Core.AI.NeuralBrain>
            {
                [Hommage.Core.AI.StrategyKind.Mid] = main,
                [Hommage.Core.AI.StrategyKind.Early] = HardTraining.Fit(Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(early)), data),
                [Hommage.Core.AI.StrategyKind.Late] = HardTraining.Fit(Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(late)), data),
            };
            return (brains, Hommage.Core.AI.StrategyBook.FromJson(File.ReadAllText(bookPath)));
        }
        /// <summary>Judge training (--train-value): hidden units, copies of the Expert in the pool of AIs that make the games, epochs.</summary>
        static int JudgeHidden = 64, JudgeExpertWeight = 3, JudgeEpochs = 12;
        static int Duels;

        /// <summary>
        /// Equal-gold duels (Inferno branch, 30 Dec): a unit's strength with no AI and no economy. Each unit fights every unit of
        /// the same tier and kind (base or upgrade) in the other factions, both armies about GOLD gold (rounded to whole units),
        /// Horde units in pairs, 100 fights each (alternating first side). Score = wins + half the draws.
        /// </summary>
        static int RunDuels(string root, int gold, ulong seed, string outDir)
        {
            var data = GameData.FromJson(File.ReadAllText(UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json")));
            var units = data.Factions.SelectMany(f => f.Units).ToList();
            var rows = new System.Collections.Concurrent.ConcurrentBag<(UnitDef u, double score, int fights, string worst, string best)>();
            System.Threading.Tasks.Parallel.ForEach(units, u =>
            {
                double s = 0; int n = 0;
                var per = new List<(string, double)>();
                foreach (var v in units)
                {
                    if (v.Faction == u.Faction || v.Tier != u.Tier || v.IsUpgrade != u.IsUpgrade) continue;
                    int na = Math.Max(1, (int)Math.Round(gold / (double)Math.Max(1, u.Cost))), nb = Math.Max(1, (int)Math.Round(gold / (double)Math.Max(1, v.Cost)));
                    var a = Enumerable.Repeat(u, na).ToArray();
                    var b = Enumerable.Repeat(v, nb).ToArray();
                    double sv = 0;
                    for (int k = 0; k < 100; k++)
                    {
                        var fight = new Hommage.Core.Combat.Fight(a, b, k % 2, new SeededRng(seed + (ulong)k * 7919UL), stackSize: d => d.Horde ? 2 : 1, recordEvents: false);
                        fight.Run();
                        sv += fight.Result.Outcome == Hommage.Core.Combat.FightOutcome.AWins ? 1 : fight.Result.Outcome == Hommage.Core.Combat.FightOutcome.Draw ? 0.5 : 0;
                    }
                    per.Add((v.Name, sv / 100));
                    s += sv; n += 100;
                }
                var sorted = per.OrderBy(p => p.Item2).ToList();
                rows.Add((u, s / Math.Max(1, n), n, sorted.Count > 0 ? $"{sorted[0].Item1} {sorted[0].Item2:P0}" : "", sorted.Count > 0 ? $"{sorted[^1].Item1} {sorted[^1].Item2:P0}" : ""));
            });
            var sb = new System.Text.StringBuilder("faction,tier,unit,cost,score,fights,worst,best\n");
            foreach (var r in rows.OrderBy(r => r.u.Tier).ThenBy(r => r.u.IsUpgrade).ThenBy(r => r.u.Faction))
            {
                string tier = r.u.Tier + (r.u.IsUpgrade ? ".5" : "");
                Console.WriteLine($"T{tier,-4} {r.u.Faction,-8} {r.u.Name,-22} cost {r.u.Cost,2}  score {r.score:P0}   worst {r.worst,-24} best {r.best}");
                sb.Append($"{r.u.Faction},{tier},{r.u.Name},{r.u.Cost},{r.score.ToString("0.###", CultureInfo.InvariantCulture)},{r.fights},{r.worst},{r.best}\n");
            }
            outDir ??= Path.Combine(root, "SimOutput");
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "duels.csv"), sb.ToString());
            return 0;
        }
        static string JudgeOut;
        /// <summary>Inferno branch: the judge for Inferno's turns (value-net-inferno.json beside value-net.json), if there is one
        /// that reads every input.</summary>
        static Hommage.Core.AI.ValueNet TailJudge(string dir, GameData data)
        {
            var p = Path.Combine(dir, "value-net-inferno.json");
            if (!File.Exists(p)) return null;
            var j = Hommage.Core.AI.ValueNet.FromJson(File.ReadAllText(p));
            var tpf = new Hommage.Core.AI.PositionFeatures(data);
            return j.Inputs == tpf.Count || j.Inputs == tpf.Tail1Count ? j : null;   // 1 Jan: a six-faction one still loads
        }
        static double EasyValueShare = Hommage.Core.AI.Difficulty.EasyValueShare, MediumValueShare = Hommage.Core.AI.Difficulty.MediumValueShare;

        /// <summary>An Expert (SearchAI) from the AI files in <paramref name="dir"/>.</summary>
        /// <summary>1 Jan: seat B's Expert without the synergy candidates (--seat-b hard2plain), for the with/without check.</summary>
        static Func<IPlayerController> Plain(Func<IPlayerController> make) => () => { var s = (Hommage.Core.AI.SearchAI)make(); s.SynergyPlans = false; return s; };
        /// <summary>1 Jan: seat B's Expert with the synergy candidates (--seat-b hard2syn), for the reverse seating of the check.</summary>
        static Func<IPlayerController> Syn(Func<IPlayerController> make) => () => { var s = (Hommage.Core.AI.SearchAI)make(); s.SynergyPlans = true; return s; };
        static Func<IPlayerController> MakeSearch(string dir, GameData gameData, Hommage.Core.AI.ValueTable values, int rollouts, int depth, double margin, int variations)
        {
            var brain = Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(Path.Combine(dir, "ann-weights.json")));
            var basePath = Path.Combine(dir, "ann-base-values.json");
            var annBase = File.Exists(basePath) ? Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(basePath)) : values;
            var bookPath = Path.Combine(dir, "opening-book.json");
            var book = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
            var judge = Hommage.Core.AI.ValueNet.FromJson(File.ReadAllText(Path.Combine(dir, "value-net.json")));
            var pf = new Hommage.Core.AI.PositionFeatures(gameData);
            int featureCount = pf.Count;
            if (!pf.Accepts(judge.Inputs))
                throw new InvalidOperationException($"{dir}: value-net.json has {judge.Inputs} inputs but the game now has {featureCount} judge features: run --train-value first.");
            var styles = Hommage.Core.AI.ValueTable.StylesFromJson(File.ReadAllText(Path.Combine(dir, "hard-styles.json")));
            var vPath = Path.Combine(dir, "ai-values.json");
            var model = File.Exists(vPath) ? Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(vPath)) : values;
            var strat = LoadStrategies(dir, gameData, brain);
            var tailJudge = TailJudge(dir, gameData);
            return () => new Hommage.Core.AI.SearchAI(gameData, brain, annBase, judge, styles)
                { Book = book, OpponentModel = model, Rollouts = rollouts, Depth = depth, Margin = margin, Variations = variations,
                  StrategyBrains = strat.brains, StrategyBook = strat.book, TailJudge = tailJudge };
        }
        /// <summary>28 Dec: the network AI (Hard v1) for the ladder; with the old Expert's look-ahead when <paramref name="lookahead"/>.</summary>
        static Func<IPlayerController> MakeNeural(string dir, Hommage.Core.AI.ValueTable values, bool lookahead)
        {
            var brain = Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(Path.Combine(dir, "ann-weights.json")));
            var basePath = Path.Combine(dir, "ann-base-values.json");
            var annBase = File.Exists(basePath) ? Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(basePath)) : values;
            var bookPath = Path.Combine(dir, "opening-book.json");
            var book = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
            if (!lookahead) return () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = book };
            return () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = book, Lookahead = 2, Variations = 4, Rollouts = 12, OpponentModel = values };
        }
        static string[] TrainFactions;
        /// <summary>Faster retrains (1 Jan): league AIs per faction-generation (0 = all), games per match (0 = 2, or 4 with
        /// --train-factions), and no main/bank printout after --retrain-main.</summary>
        static int LeagueSample, RetrainGames;
        static bool NoDiag;
        /// <summary>--strategies with --train-factions: own = those factions' heroes' plans; vs = every other hero's plans against
        /// them (no network trained); both.</summary>
        static string BookPairs = "own";
        static string FocusOpponent;
        static int[][] LookaheadList;
        static int Rollouts = 6;
        static double EsSigma = 0.05, EsAlpha = 0.05;
        static int EsGames = 2;
        /// <summary>Games played at once in batch runs (29 Dec): every core unless --threads says otherwise.</summary>
        static int Threads = Environment.ProcessorCount;

        /// <summary>Hard AI (22 Dec): openings, training with opening practice, the opening book, and the difficulty ladder.</summary>
        static int Hard(string root, Hommage.Core.AI.ValueTable values, string mode, int n, ulong seed)
        {
            string unitsPath = UnitsFile ?? Path.Combine(root, "Assets/Hommage/Data/units.json");
            var data = GameData.FromJson(File.ReadAllText(unitsPath));
            string dir = AnnDir ?? Path.Combine(root, "Assets/Hommage/Data");
            string annPath = Path.Combine(dir, "ann-weights.json"), basePath = Path.Combine(dir, "ann-base-values.json"), bookPath = Path.Combine(dir, "opening-book.json");
            string T() => DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
            string stylesPath = Path.Combine(dir, "hard-styles.json"), judgePath = Path.Combine(dir, "value-net.json");
            if (mode == "styles")
            {
                // The Hard AI v2 strategy portfolio: distinct styles from the bank (value ranges fixed on load).
                var picks = new[] { ("rush", "c12220111-rush"), ("midtier", "c12220111-midtier"), ("swarm", "c12220111-swarm"),
                                    ("tech", "r12200309-y-tech"), ("saver", "r12200004-x04-saver"), ("balanced", "r12200004-x05-balanced") };
                var sbs = new System.Text.StringBuilder("{\n\"_comment\": \"Hard AI v2 strategy portfolio: value tables of distinct styles from the AI bank (HommageSim --write-styles).\",\n\"styles\": {\n");
                for (int i = 0; i < picks.Length; i++)
                {
                    var t = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/AILeague", picks[i].Item2 + ".json")));
                    foreach (var f in data.Factions) t.For(f);   // in range
                    sbs.Append($"\"{picks[i].Item1}\": ").Append(t.ToJson(data)).Append(i < picks.Length - 1 ? ",\n" : "\n");
                }
                File.WriteAllText(stylesPath, sbs.Append("}\n}\n").ToString());
                Console.WriteLine("Saved " + stylesPath);
                return 0;
            }
            var openings = HardTraining.AllOpenings(data);
            if (mode == "openings")
            {
                foreach (var kv in openings)
                {
                    Console.WriteLine($"{kv.Key}: {kv.Value.Count} openings");
                    foreach (var o in kv.Value.Take(400)) Console.WriteLine("   " + Hommage.Core.AI.Openings.Describe(o));
                }
                return 0;
            }
            var brain = HardTraining.Fit(File.Exists(annPath) ? Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(annPath)) : null, data);
            var annBase = File.Exists(basePath) ? Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(basePath)) : values;
            Console.WriteLine($"Openings per hero: {string.Join(", ", openings.Select(kv => $"{kv.Key} {kv.Value.Count}"))} [{T()}]");
            if (mode == "train")
            {
                var bank = new List<GrandTraining.Member>();
                foreach (var f in Directory.GetFiles(Path.Combine(root, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(p => p))
                {
                    var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                    string nm = Path.GetFileNameWithoutExtension(f);
                    bank.Add(new GrandTraining.Member { Name = nm, Make = () => new Hommage.Core.AI.ValueAI(tb, nm) });
                }
                bank.Add(new GrandTraining.Member { Name = "main", Make = () => new Hommage.Core.AI.ValueAI(values, "main") });
                annBase = values;   // the Hard AI keeps its own copy of the values it was trained on
                Console.WriteLine($"Training the Hard AI for {n} generations against {bank.Count} bank AIs (6 per generation) and itself [{T()}]");
                // With a book already built: fine-tune with the book's openings, always against the Medium AI (twice) as well.
                var trainBook = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
                var always = trainBook == null ? null : new List<Func<IPlayerController>> { () => new Hommage.Core.AI.ValueAI(values, "medium"), () => new Hommage.Core.AI.ValueAI(values, "medium") };
                if (trainBook != null) Console.WriteLine("Fine-tuning with the opening book, against the Medium AI every generation");
                brain = HardTraining.Train(data, annBase, brain, bank, openings, n, 12, EsSigma, EsAlpha, trainBook == null ? 6 : 4, EsGames, seed, s => Console.WriteLine(s), always, trainBook, TrainFactions);
                File.WriteAllText(annPath, brain.ToJson());
                File.WriteAllText(basePath, annBase.ToJson(data));
                Console.WriteLine($"Saved {annPath} and {basePath} [{T()}]");
                return 0;
            }
            if (mode == "strategies")
            {
                // The Expert's game plans (user, 29 Dec), rebuilt after balance changes: the opening book (as --opening-book N),
                // the early and late networks (from the main one, the plan's own goal in the fitness: Strategies.Bonus), and the
                // strategy book (each book first turn with each plan, N games; StrategyBook.Pick).
                Console.WriteLine($"Game plans: opening book ({n} games per opening, the best 8 get {4 * n} more) [{T()}]");
                if (TrainFactions != null)   // Inferno (30 Dec): only these factions' heroes' plans; every other entry stays as it was
                {
                    var mine = new HashSet<string>(data.Factions.Where(f => TrainFactions.Contains(f.Name)).SelectMany(f => Heroes.For(f.Name)).Select(h => h.Name));
                    HardTraining.BookPair = BookPairs == "vs" ? (x, y) => !mine.Contains(x) && mine.Contains(y)
                        : BookPairs == "both" ? (x, y) => mine.Contains(x) || mine.Contains(y)
                        : (Func<string, string, bool>)((x, y) => mine.Contains(x));
                    Console.WriteLine($"   books for {(BookPairs == "vs" ? "every other hero against" : BookPairs == "both" ? "matchups with" : "the heroes of")} {string.Join(", ", TrainFactions)}");
                }
                var obook = HardTraining.BuildBook(data, brain, annBase, openings, n, 4 * n, 8, seed, s => Console.WriteLine(s + " [" + T() + "]"));
                if (TrainFactions != null && File.Exists(bookPath))
                {
                    var old = Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath));
                    foreach (var kv in old.Entries)
                        if (!obook.Entries.ContainsKey(kv.Key)) { obook.Entries[kv.Key] = kv.Value; if (old.Rates.TryGetValue(kv.Key, out var r)) obook.Rates[kv.Key] = r; }
                }
                File.WriteAllText(bookPath, obook.ToJson());
                Console.WriteLine($"Saved {bookPath} ({obook.Entries.Count} matchups) [{T()}]");
                var bank = new List<GrandTraining.Member>();
                foreach (var f in Directory.GetFiles(Path.Combine(root, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(p => p))
                {
                    var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                    string nm = Path.GetFileNameWithoutExtension(f);
                    bank.Add(new GrandTraining.Member { Name = nm, Make = () => new Hommage.Core.AI.ValueAI(tb, nm) });
                }
                bank.Add(new GrandTraining.Member { Name = "main", Make = () => new Hommage.Core.AI.ValueAI(values, "main") });
                var brains = new Dictionary<Hommage.Core.AI.StrategyKind, Hommage.Core.AI.NeuralBrain> { [Hommage.Core.AI.StrategyKind.Mid] = brain };
                foreach (var s in new[] { Hommage.Core.AI.StrategyKind.Early, Hommage.Core.AI.StrategyKind.Late })
                {
                    if (TrainFactions != null && BookPairs == "vs" && File.Exists(StrategyPath(dir, s)))   // their plans against these factions: the networks as they are
                    {
                        brains[s] = HardTraining.Fit(Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(StrategyPath(dir, s))), data);
                        continue;
                    }
                    Console.WriteLine($"Training the {Hommage.Core.AI.Strategies.Name(s)} network: {StrategyGens} generations from the main one [{T()}]");
                    var mainBrain = brain;
                    var always = new List<Func<IPlayerController>> { () => new Hommage.Core.AI.ValueAI(values, "medium"), () => new Hommage.Core.AI.NeuralAI(mainBrain, annBase, "main") { Book = obook } };
                    var kind = s;
                    var sb = HardTraining.Train(data, annBase, brain, bank, openings, StrategyGens, 12, EsSigma, EsAlpha, 4, EsGames, seed + (ulong)(7919 * (int)s), x => Console.WriteLine(x),
                        always, obook, TrainFactions, (g, seat) => Hommage.Core.AI.Strategies.Bonus(kind, g, seat));
                    if (TrainFactions != null && File.Exists(StrategyPath(dir, s)))   // the other factions keep their own plan networks
                    {
                        var had = Hommage.Core.AI.NeuralBrain.FromJson(File.ReadAllText(StrategyPath(dir, s)));
                        foreach (var kv in had.Nets) if (!TrainFactions.Contains(kv.Key)) sb.Nets[kv.Key] = kv.Value;
                    }
                    brains[s] = sb;
                    File.WriteAllText(StrategyPath(dir, s), sb.ToJson());
                    Console.WriteLine($"Saved {StrategyPath(dir, s)} [{T()}]");
                }
                Console.WriteLine($"Building the strategy book: {n} games per first turn and plan [{T()}]");
                var stb = HardTraining.BuildStrategyBook(data, brains, annBase, obook, n, seed ^ 0x57A7UL, x => Console.WriteLine(x + " [" + T() + "]"));
                var stbPath = Path.Combine(dir, "strategy-book.json");
                if (TrainFactions != null && File.Exists(stbPath))
                {
                    var old = Hommage.Core.AI.StrategyBook.FromJson(File.ReadAllText(stbPath));
                    foreach (var kv in old.Entries) if (!stb.Entries.ContainsKey(kv.Key)) stb.Entries[kv.Key] = kv.Value;
                }
                File.WriteAllText(Path.Combine(dir, "strategy-book.json"), stb.ToJson());
                Console.WriteLine($"Saved {Path.Combine(dir, "strategy-book.json")} ({stb.Entries.Count} matchups) [{T()}]");
                return 0;
            }
            if (mode == "book")
            {
                Console.WriteLine($"Building the opening book: {n} games per opening, then the best 8 get {4 * n} more [{T()}]");
                var book = HardTraining.BuildBook(data, brain, annBase, openings, n, 4 * n, 8, seed, s => Console.WriteLine(s + " [" + T() + "]"));
                File.WriteAllText(bookPath, book.ToJson());
                Console.WriteLine($"Saved {bookPath} [{T()}]");
                return 0;
            }
            Func<IPlayerController> HardV1() { var b = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null; return () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = b }; }
            Func<IPlayerController> HardV2()
            {
                if (!File.Exists(judgePath) || !File.Exists(stylesPath)) return null;
                var judge = Hommage.Core.AI.ValueNet.FromJson(File.ReadAllText(judgePath));
                if (!new Hommage.Core.AI.PositionFeatures(data).Accepts(judge.Inputs)) return null;   // laid out for older content: leave it out
                var styles = Hommage.Core.AI.ValueTable.StylesFromJson(File.ReadAllText(stylesPath));
                var b = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
                var strat = LoadStrategies(dir, data, brain);
                return () => new Hommage.Core.AI.SearchAI(data, brain, annBase, judge, styles) { Book = b, OpponentModel = values, StrategyBrains = strat.brains, StrategyBook = strat.book };
            }
            if (mode == "value")
            {
                var pool = new List<Func<IPlayerController>> { () => new Hommage.Core.AI.ValueAI(values), HardV1(), () => new Hommage.Core.AI.EasyAI(values) };
                foreach (var f in Directory.GetFiles(Path.Combine(root, "Assets/Hommage/Data/AILeague"), "*.json").OrderBy(p => p))
                {
                    var tb = Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(f));
                    pool.Add(() => new Hommage.Core.AI.ValueAI(tb));
                }
                var v2 = HardV2();
                if (v2 != null) for (int w = 0; w < JudgeExpertWeight; w++) pool.Add(v2);   // later rounds: positions from the Hard AI v2's own games too
                Console.WriteLine($"Generating positions from {n} games ({pool.Count} AIs in the pool) [{T()}]");
                var (xs, ys) = HardTraining.ValueData(data, pool, n, seed);
                int cut = xs.Count * 9 / 10;   // later games held out (whole games, so no leakage within a game)
                Console.WriteLine($"{xs.Count} positions; training on {cut}, checking on {xs.Count - cut} [{T()}]");
                var net = new Hommage.Core.AI.ValueNet(xs[0].Length, JudgeHidden, seed);
                net.Train(xs.Take(cut).ToList(), ys.Take(cut).ToList(), JudgeEpochs, 0.002, seed, s => Console.WriteLine(s + " [" + T() + "]"), xs.Skip(cut).ToList(), ys.Skip(cut).ToList());
                // Baseline for comparison: the score alone (leader wins).
                var vx = xs.Skip(cut).ToList(); var vy = ys.Skip(cut).ToList();
                int pi = xs[0].Length - 4;   // points difference feature
                double accPts = vx.Select((v, k) => (v, k)).Where(t => vy[t.k] != 0.5 && t.v[pi] != 0).Average(t => (t.v[pi] > 0) == (vy[t.k] > 0.5) ? 1.0 : 0.0);
                Console.WriteLine($"Baseline (whoever leads on points wins): accuracy {accPts:P1} on positions with a leader");
                File.WriteAllText(JudgeOut ?? judgePath, net.ToJson());
                Console.WriteLine($"Saved {JudgeOut ?? judgePath} [{T()}]");
                return 0;
            }
            if (mode == "variety")
            {
                var list = new List<(string, Func<IPlayerController>)> { ("Medium", () => new Hommage.Core.AI.ValueAI(values)), ("Hard v1", HardV1()) };
                var v2 = HardV2();
                if (v2 != null) list.Add(("Hard v2", v2));
                foreach (var (name, make) in list)
                {
                    Console.WriteLine($"{name} [{T()}]");
                    foreach (var l in HardTraining.Variety(data, make, n, seed)) Console.WriteLine("   " + l);
                }
                return 0;
            }
            if (mode == "report")
            {
                var rb = Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath));
                Console.WriteLine($"Hero report: every hero matchup, each book opening, {n} games each [{T()}]");
                var stats = HardTraining.HeroReport(data, brain, annBase, rb, n, seed);
                string Q(string s) => "\"" + s.Replace("\"", "'") + "\"";
                var sb = new System.Text.StringBuilder("[\n");
                for (int i = 0; i < stats.Count; i++)
                {
                    var s = stats[i];
                    sb.Append("{\"hero\":").Append(Q(s.Hero)).Append(",\"opponent\":").Append(Q(s.Opponent))
                      .Append(",\"opening\":").Append(Q(Hommage.Core.AI.Openings.Describe(s.Opening)))
                      .Append(",\"games\":").Append(s.Games).Append(",\"win\":").Append(s.WinRate.ToString("0.####", CultureInfo.InvariantCulture))
                      .Append(",\"rounds\":").Append((s.RoundsSum / Math.Max(1, s.Games)).ToString("0.##", CultureInfo.InvariantCulture))
                      .Append(",\"t5share\":").Append((s.T5Games / (double)Math.Max(1, s.Games)).ToString("0.###", CultureInfo.InvariantCulture))
                      .Append(",\"t5round\":").Append((s.T5RoundSum / Math.Max(1, s.T5Games)).ToString("0.##", CultureInfo.InvariantCulture))
                      .Append(",\"bought\":{").Append(string.Join(",", s.BoughtIn.Select(kv => Q(kv.Key) + ":" + (kv.Value / (double)s.Games).ToString("0.###", CultureInfo.InvariantCulture)))).Append("}")
                      .Append(",\"final\":{").Append(string.Join(",", s.FinalCopies.Select(kv => Q(kv.Key) + ":" + (kv.Value / (double)s.Games).ToString("0.##", CultureInfo.InvariantCulture)))).Append("}}")
                      .Append(i < stats.Count - 1 ? ",\n" : "\n");
                }
                string outPath = Path.Combine(root, "TestResults", "hero-report.json");
                File.WriteAllText(outPath, sb.Append("]\n").ToString());
                Console.WriteLine($"Saved {outPath} ({stats.Count} strategies) [{T()}]");
                return 0;
            }
            // ladder
            var bookNow = File.Exists(bookPath) ? Hommage.Core.AI.OpeningBook.FromJson(File.ReadAllText(bookPath)) : null;
            var ais = new List<(string, Func<IPlayerController>)>
            {
                ("Trivial", () => new Hommage.Core.AI.TrivialAI()),
                ($"Easy ({EasyShare:0.##})", () => new Hommage.Core.AI.EasyAI(values, EasyShare)),
                ("Medium (value)", () => new Hommage.Core.AI.ValueAI(values)),
                ("Neural, no book", () => new Hommage.Core.AI.NeuralAI(brain, annBase)),
                ("Hard (neural + book)", () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = bookNow }),
            };
            foreach (var la in LookaheadList ?? Array.Empty<int[]>())
            {
                int l = la[0], va = la.Length > 1 ? la[1] : 4, ro = la.Length > 2 ? la[2] : Rollouts;
                ais.Add(($"Look-ahead {l}:{va}:{ro}", () => new Hommage.Core.AI.NeuralAI(brain, annBase) { Book = bookNow, Lookahead = l, Rollouts = ro, OpponentModel = values, Variations = va }));
            }
            if (LookaheadList != null) { ais.RemoveAt(3); ais.RemoveAt(1); ais.RemoveAt(0); }   // look-ahead runs: Medium, Hard and the variants only
            var hv2 = HardV2();
            if (hv2 != null) ais.Add(("Hard v2 (search + judge)", hv2));
            var m = HardTraining.Ladder(data, ais, n, seed);
            Console.WriteLine($"Ladder ({n} games per faction pairing per AI pair; row's win rate vs column) [{T()}]");
            Console.WriteLine(string.Format("{0,-22}", "") + string.Join("", ais.Select(a => string.Format("{0,22}", a.Item1))));
            for (int i = 0; i < ais.Count; i++)
                Console.WriteLine(string.Format("{0,-22}", ais[i].Item1) + string.Join("", Enumerable.Range(0, ais.Count).Select(j => string.Format("{0,22}", i == j ? "-" : m[i, j].ToString("P0", CultureInfo.InvariantCulture)))));
            return 0;
        }
        static string ValuesPath(string root) => ValuesFile ?? Path.Combine(root, "Assets/Hommage/Data/ai-values.json");

        /// <summary>Loads ai-values.json, creating it with starting values if it does not exist yet.</summary>
        static string CampaignMaps, CampaignLevel, CampaignYou = "value";
        static bool CampaignTrace;

        /// <summary>Prints what a seat did each turn (sim --campaign-trace).</summary>
        sealed class TracedSeat : IPlayerController, IItemChooser
        {
            readonly IPlayerController inner; readonly string who;
            public TracedSeat(IPlayerController inner, string who) { this.inner = inner; this.who = who; }
            public string Name => inner.Name;
            public void TakeTurn(TurnContext turn)
            {
                int before = turn.Player.Gold;
                inner.TakeTurn(turn);
                Console.WriteLine($"  r{turn.Round} {who} gold {before}->{turn.Player.Gold} (counter {turn.Player.MapCounter}): {string.Join("; ", turn.Taken.Select(a => a.ToString()))}");
            }
            public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, SeededRng rng) =>
                inner is IItemChooser c ? c.ChooseItem(me, opponent, offer, round, rng) : 0;
        }

        /// <summary>sim --campaign (2 Jan): each built map, the value AI in your seat against the map's enemy.</summary>
        static int CampaignSim(string root, Hommage.Core.AI.ValueTable values, string which, int games, ulong seed)
        {
            var data = GameData.FromJson(File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/units.json")));
            var maps = Hommage.Core.Play.Campaign.All.Where(m => m.Built && (which == "all" || which.Split(',').Contains(m.Id))).ToList();
            var easy = Hommage.Core.AI.ValueTable.Blend(values, data, Hommage.Core.AI.Difficulty.EasyKnowledge);
            var medium = Hommage.Core.AI.ValueTable.Blend(values, data, Hommage.Core.AI.Difficulty.MediumKnowledge);
            Hommage.Core.Play.EnemyLevel LevelOf(Hommage.Core.Play.CampaignMap m) =>
                CampaignLevel != null && m.Level != Hommage.Core.Play.EnemyLevel.Scripted ? (Hommage.Core.Play.EnemyLevel)Enum.Parse(typeof(Hommage.Core.Play.EnemyLevel), CampaignLevel, true) : m.Level;
            Hommage.Core.AI.ValueTable TableFor(Hommage.Core.Play.EnemyLevel l) =>
                l == Hommage.Core.Play.EnemyLevel.Easy ? easy : l == Hommage.Core.Play.EnemyLevel.Medium ? medium : values;   // as the app (value shares are 1)
            var search = MakeSearch(Path.Combine(root, "Assets/Hommage/Data"), data, values, BRollouts, BDepth, BMargin, BVariations);   // the Expert, as the app
            IPlayerController EnemyAi(Hommage.Core.Play.CampaignMap m) =>
                LevelOf(m) == Hommage.Core.Play.EnemyLevel.Expert ? search() : new Hommage.Core.AI.ValueAI(TableFor(LevelOf(m)));
            IPlayerController YourAi() => CampaignYou == "expert" ? search() : new Hommage.Core.AI.ValueAI(values);
            string you = CampaignYou == "expert" ? "the Expert (search)" : "the value AI (Hard)";
            Console.WriteLine($"Campaign: {maps.Count} maps, {games} games each, {you} in your seat, seed {seed}" + (CampaignLevel != null ? $", every enemy {CampaignLevel}" : ""));
            Console.WriteLine("map            | enemy    | you win | rounds | your points - theirs | enemy mercs a round, rounds with one");
            if (CampaignTrace)
            {
                foreach (var m in maps)
                {
                    Console.WriteLine($"=== {m.Id} ({m.Title}), enemy {LevelOf(m)}");
                    var g = new Game(m.FactionFor(data, 0), m.FactionFor(data, 1), new TracedSeat(new CampaignSeat(YourAi()), "YOU "),
                        new TracedSeat(m.Opponent(EnemyAi(m)), "THEM"), m.GameRules(), new SeededRng(seed),
                        Heroes.Named(m.YourHero), Heroes.Named(m.EnemyHero), m.AllySeats(data, a => new Hommage.Core.AI.ValueAI(values)));
                    string Army(PlayerState p) => string.Join(",", p.Army.GroupBy(u => u.Name).Select(x => x.Count() > 1 ? $"{x.Key}x{x.Count()}" : x.Key));
                    for (int guard = 0; !g.IsOver && guard < 60; guard++)
                    {
                        g.PlayRound();
                        var f = g.ReplayLastFight(); f?.Run();
                        Console.WriteLine($"  -> points {g.Players[0].Points}-{g.Players[1].Points}" + (f != null ? $"; fight: {f.Result.Outcome} ({f.Result.Reason}, survivors {f.A.Queue.Count + f.A.Deck.Count}/{f.B.Queue.Count + f.B.Deck.Count})" : ""));
                        Console.WriteLine($"     you [{Army(g.Players[0])}]");
                        Console.WriteLine($"     them [{Army(g.Players[1])}]");
                    }
                    Console.WriteLine($"  winner: {(g.Winner == 0 ? "you" : g.Winner == 1 ? "them" : "none")}");
                }
                return 0;
            }
            foreach (var m in maps)
            {
                int wins = 0, rounds = 0, mine = 0, theirs = 0, mercs = 0, mercRounds = 0;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                System.Threading.Tasks.Parallel.For(0, games, i =>
                {
                    var g = new Game(m.FactionFor(data, 0), m.FactionFor(data, 1), new CampaignSeat(YourAi()),
                        m.Opponent(EnemyAi(m)), m.GameRules(), new SeededRng(seed + (ulong)i * 7919UL),
                        Heroes.Named(m.YourHero), Heroes.Named(m.EnemyHero), m.AllySeats(data, a => new Hommage.Core.AI.ValueAI(values)));
                    for (int guard = 0; !g.IsOver && guard < 60; guard++) g.PlayRound();
                    if (g.Winner == 0) System.Threading.Interlocked.Increment(ref wins);
                    System.Threading.Interlocked.Add(ref rounds, g.Round);
                    System.Threading.Interlocked.Add(ref mine, g.Players[0].Points);
                    System.Threading.Interlocked.Add(ref theirs, g.Players[1].Points);
                    int hired = 0, withOne = 0;   // 2 Jan: the enemy's mercenaries (camp and Guild hires)
                    foreach (var rec in g.History)
                    {
                        int n = rec.Actions[1]?.Count(a => a.Kind == TurnActionKind.Hire || a.Kind == TurnActionKind.GuildHire) ?? 0;
                        hired += n;
                        if (n > 0) withOne++;
                    }
                    System.Threading.Interlocked.Add(ref mercs, hired);
                    System.Threading.Interlocked.Add(ref mercRounds, withOne);
                });
                Console.WriteLine($"{m.Id,-14} | {LevelOf(m),-8} | {100.0 * wins / games,6:0}% | {(double)rounds / games,6:0.0} | {(double)mine / games:0.0} - {(double)theirs / games:0.0} | {(double)mercs / Math.Max(1, rounds):0.00}, {100.0 * mercRounds / Math.Max(1, rounds):0}%   ({sw.Elapsed.TotalSeconds:0}s)");
            }
            return 0;
        }

        /// <summary>Your seat in a campaign sim: the map's own purchases by simple defaults, then the AI.</summary>
        sealed class CampaignSeat : IPlayerController, IItemChooser
        {
            readonly IPlayerController inner;
            public CampaignSeat(IPlayerController inner) { this.inner = inner; }
            public string Name => "You (sim)";
            public void TakeTurn(TurnContext turn)
            {
                var p = turn.Player;
                var map = p.Rules.Map;
                if (map != null)
                {
                    // Inferno 1: the swarm feeds the highest tier you have the building for (tier 1 before any)
                    var swarm = map.Actions.Where(a => a.Seat == p.Index && a.Id.StartsWith("swarm") && a.Blocked(p) == null).ToList();
                    if (swarm.Count > 0)
                    {
                        var pick = swarm.OrderByDescending(a => p.HasBuilding(int.Parse(a.Id.Substring(5))) ? int.Parse(a.Id.Substring(5)) : 0).First();
                        if (turn.CanApply(TurnAction.Map(pick.Id))) turn.Apply(TurnAction.Map(pick.Id));
                    }
                    // Inferno 2: burn the highest-tier building either enemy has (the main enemy first on a tie)
                    var burn = map.Actions.Where(a => a.Seat == p.Index && a.Id.StartsWith("burn") && a.Blocked(p) == null).OrderByDescending(a => a.Id[5]).ThenBy(a => a.Id[4]).FirstOrDefault();
                    if (burn != null && turn.CanApply(TurnAction.Map(burn.Id))) turn.Apply(TurnAction.Map(burn.Id));
                    foreach (var a in map.Actions.Where(a => a.Seat == p.Index && !a.Id.StartsWith("swarm") && !a.Id.StartsWith("burn") && a.Blocked(p) == null).ToList())
                    {
                        var act = TurnAction.Map(a.Id);
                        if (!turn.CanApply(act)) continue;
                        if (a.Id.StartsWith("wall") && p.Gold - a.Cost(p) < 5) continue;
                        if (a.Id.StartsWith("save"))
                        {
                            if (turn.Round < 2 || a.Id != "save5") continue;
                            while (p.Gold > 11 && turn.CanApply(act)) turn.Apply(act);   // keep about 6
                            continue;
                        }
                        turn.Apply(act);
                        if (a.Id.StartsWith("part")) break;   // one part per offer
                    }
                }
                inner.TakeTurn(turn);
            }
            public int ChooseItem(PlayerState me, PlayerState opponent, IReadOnlyList<ItemDef> offer, int round, SeededRng rng) =>
                inner is IItemChooser c ? c.ChooseItem(me, opponent, offer, round, rng) : 0;
        }

        static Hommage.Core.AI.ValueTable LoadValues(string root)
        {
            var data = GameData.FromJson(File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/units.json")));
            string path = ValuesPath(root);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, Hommage.Core.AI.ValueTable.Default(data).ToJson(data));
                Console.WriteLine("Created " + path + " with starting values");
            }
            return Hommage.Core.AI.ValueTable.FromJson(File.ReadAllText(path));
        }

        static int TuneAi(string root, Hommage.Core.AI.ValueTable start, int generations, int candidates, int gamesPerMatch, ulong seed)
        {
            var data = GameData.FromJson(File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/units.json")));
            var log = new System.Text.StringBuilder();
            void Say(string s) { Console.WriteLine(s); log.AppendLine(s); }
            var sw = Stopwatch.StartNew();
            Say($"===== value AI tuner {DateTime.Now:yyyy-MM-dd HH:mm}: {generations} generations, {candidates} candidates, {gamesPerMatch} games per match-up");
            var tuned = Hommage.Core.Sim.ValueTuner.Tune(data, start, new Hommage.Core.Sim.ValueTuner.Settings
            {
                Generations = generations, Candidates = candidates, GamesPerMatch = gamesPerMatch, Seed = seed,
            }, s => Say($"   {s}  [{sw.Elapsed.TotalSeconds:0}s]"));
            File.WriteAllText(ValuesPath(root), tuned.ToJson(data));
            Say("   wrote " + ValuesPath(root));
            File.AppendAllText(Path.Combine(root, "Tools", "balance-iterations.log"), log.ToString() + Environment.NewLine);
            return 0;
        }

        static int IncomeSearch(int games, ulong seed)
        {
            string root = FindProjectRoot();
            string json = File.ReadAllText(Path.Combine(root, "Assets/Hommage/Data/units.json"));
            var sw = Stopwatch.StartNew();
            var results = BalanceTuner.IncomeSearch(json, games, seed);
            var log = new System.Text.StringBuilder();
            log.AppendLine($"===== income search {DateTime.Now:yyyy-MM-dd HH:mm}: {results.Count} ranges, {games}/pairing, seed {seed} [{sw.Elapsed.TotalSeconds:0}s]");
            foreach (var r in results)
                log.AppendLine($"  income {r.min:0.0}-{r.max:0.0} x round -> worst matchup {r.worst:P1} (mean distance from 50%: {r.spread:P1})");
            Console.Write(log.ToString());
            File.AppendAllText(Path.Combine(root, "Tools", "balance-iterations.log"), log.ToString() + Environment.NewLine);
            return 0;
        }

        static string FindProjectRoot()
        {
            foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
                for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                    if (File.Exists(Path.Combine(d.FullName, "Assets/Hommage/Data/units.json"))) return d.FullName;
            throw new DirectoryNotFoundException("Run from inside the Hommage project");
        }
    }
}
