using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SiphoChess
{
    /// <summary>
    /// Continuous self-learning loop:
    ///   1. Play self-play games to generate training data
    ///   2. Run Texel tuning to find better weights
    ///   3. Apply the weights to a live TunableEvaluator
    ///   4. Run gauntlet vs previous version to measure ELO gain
    ///   5. Keep the new weights if stronger, revert if weaker
    ///   6. Repeat forever (or until --cycles N is reached)
    ///
    /// Usage:
    ///   SiphoChess.exe --selflearn                         default settings
    ///   SiphoChess.exe --selflearn 20                      20 cycles then stop
    ///   SiphoChess.exe --selflearn 20 500 6 100            cycles, games, depth, gauntlet games
    ///
    /// After each cycle, results are written to selflearn_log.txt.
    /// The best weights found are always saved to best_weights.json.
    /// To apply the best weights permanently, run --applybest.
    /// </summary>
    public static class SelfLearnLoop
    {
        private const string LogFile          = "selflearn_log.txt";
        private const string BestWeightsFile  = "best_weights.json";
        private const string CycleDataFile    = "cycle_training.txt";

        // ── Main entry point ──
        public static void Run(int maxCycles    = int.MaxValue,
                               int gamesPerCycle = 500,
                               int searchDepth   = 6,
                               int gauntletGames = 100,
                               int tuneIterations = 150)
        {
            PrintBanner(maxCycles, gamesPerCycle, searchDepth, gauntletGames, tuneIterations);

            // Start from the currently compiled weights
            var currentWeights = EvalWeights.FromCompiledEvaluator();
            SaveWeights(currentWeights, BestWeightsFile);

            double bestElo = 0;
            int cycle = 0;
            var sessionLog = new List<CycleResult>();

            while (cycle < maxCycles)
            {
                cycle++;
                Console.WriteLine();
                Console.WriteLine($"╔══════════════════════════════════════════════╗");
                Console.WriteLine($"║  CYCLE {cycle,4}  {DateTime.Now:HH:mm:ss}                       ║");
                Console.WriteLine($"╚══════════════════════════════════════════════╝");

                // ── Phase 1: Self-Play ──
                Console.WriteLine();
                Console.WriteLine($"[1/4] Self-play: {gamesPerCycle} games at depth {searchDepth}...");
                var selfPlay = new InProcessSelfPlay(currentWeights);
                selfPlay.Run(gamesPerCycle, CycleDataFile, searchDepth);

                // ── Phase 2: Tune ──
                Console.WriteLine();
                Console.WriteLine($"[2/4] Tuning weights ({tuneIterations} iterations)...");
                var tuner = new InProcessTuner(currentWeights);
                EvalWeights newWeights = tuner.Tune(CycleDataFile, tuneIterations);

                // Print what changed
                PrintWeightDiff(currentWeights, newWeights);

                // ── Phase 3: Gauntlet ──
                Console.WriteLine();
                Console.WriteLine($"[3/4] Gauntlet: {gauntletGames} games (new vs current)...");
                var gauntlet = new InProcessGauntlet();
                (double score, double elo, double margin) = gauntlet.Run(
                    newWeights, currentWeights, gauntletGames, searchDepth);

                // ── Phase 4: Accept or Reject ──
                Console.WriteLine();
                Console.WriteLine($"[4/4] Decision...");

                var result = new CycleResult
                {
                    Cycle       = cycle,
                    Timestamp   = DateTime.Now,
                    Score       = score,
                    EloDiff     = elo,
                    EloMargin   = margin,
                    GamesPlayed = gauntletGames,
                    Accepted    = elo > -20 // accept if not clearly worse (within noise)
                };

                if (result.Accepted)
                {
                    currentWeights = newWeights;
                    bestElo += elo;

                    if (elo > 5)
                    {
                        Console.ForegroundColor = ConsoleColor.Green;
                        Console.WriteLine($"  ✓ ACCEPTED  ELO this cycle: {elo:+0.0;-0.0}  |  Total gain: ~{bestElo:+0.0;-0.0}");
                        Console.ResetColor();
                        SaveWeights(currentWeights, BestWeightsFile);
                    }
                    else
                    {
                        Console.ForegroundColor = ConsoleColor.Yellow;
                        Console.WriteLine($"  ~ ACCEPTED (neutral)  ELO this cycle: {elo:+0.0;-0.0}  |  Total: ~{bestElo:+0.0;-0.0}");
                        Console.ResetColor();
                        SaveWeights(currentWeights, BestWeightsFile);
                    }
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"  ✗ REJECTED  ELO this cycle: {elo:+0.0;-0.0}  (keeping previous weights)");
                    Console.ResetColor();
                }

                sessionLog.Add(result);
                AppendLog(result, bestElo);
                PrintSessionSummary(sessionLog, bestElo);
            }

            Console.WriteLine();
            Console.WriteLine($"Self-learn complete after {cycle} cycles.");
            Console.WriteLine($"Total estimated ELO gain: ~{bestElo:+0.0;-0.0}");
            Console.WriteLine($"Best weights saved to: {BestWeightsFile}");
            Console.WriteLine($"Run --applybest to patch these weights into Evaluator.cs");
        }

        // ── Apply best weights directly into Evaluator.cs ──
        public static void ApplyBest(string evaluatorPath = "Evaluator.cs")
        {
            if (!File.Exists(BestWeightsFile))
            {
                Console.WriteLine($"No best weights file found ({BestWeightsFile}).");
                Console.WriteLine("Run --selflearn first.");
                return;
            }

            if (!File.Exists(evaluatorPath))
            {
                // Try to find it
                string[] candidates = Directory.GetFiles(".", "Evaluator.cs", SearchOption.AllDirectories);
                if (candidates.Length > 0) evaluatorPath = candidates[0];
                else
                {
                    Console.WriteLine($"Cannot find Evaluator.cs. Run from your project directory.");
                    return;
                }
            }

            string json = File.ReadAllText(BestWeightsFile);
            var weights = JsonSerializer.Deserialize<EvalWeights>(json);

            string source = File.ReadAllText(evaluatorPath);
            string patched = PatchEvaluatorSource(source, weights);

            // Backup original
            string backup = evaluatorPath + ".bak";
            File.Copy(evaluatorPath, backup, overwrite: true);
            File.WriteAllText(evaluatorPath, patched, Encoding.UTF8);

            Console.WriteLine($"Evaluator.cs patched with best weights!");
            Console.WriteLine($"Backup saved to: {backup}");
            Console.WriteLine($"Rebuild your project to apply the changes.");
            Console.WriteLine();
            Console.WriteLine("Weights applied:");
            weights.Print();
        }

        // ── Patch Evaluator.cs source by replacing constant values ──
        private static string PatchEvaluatorSource(string source, EvalWeights w)
        {
            source = ReplaceConst(source, "MgPieceValue", w.MgPawn, w.MgKnight, w.MgBishop, w.MgRook, w.MgQueen);
            source = ReplaceConst(source, "EgPieceValue", w.EgPawn, w.EgKnight, w.EgBishop, w.EgRook, w.EgQueen);

            source = ReplaceInt(source, "DoubledPawnPenaltyMg",  w.DoubledPawnPenaltyMg);
            source = ReplaceInt(source, "DoubledPawnPenaltyEg",  w.DoubledPawnPenaltyEg);
            source = ReplaceInt(source, "IsolatedPawnPenaltyMg", w.IsolatedPawnPenaltyMg);
            source = ReplaceInt(source, "IsolatedPawnPenaltyEg", w.IsolatedPawnPenaltyEg);
            source = ReplaceInt(source, "BackwardPawnPenaltyMg", w.BackwardPawnPenaltyMg);
            source = ReplaceInt(source, "BackwardPawnPenaltyEg", w.BackwardPawnPenaltyEg);
            source = ReplaceInt(source, "PassedPawnMgBase",        w.PassedPawnMgBase);
            source = ReplaceInt(source, "PassedPawnEgBase",        w.PassedPawnEgBase);
            source = ReplaceInt(source, "ConnectedPasserMg",       w.ConnectedPasserMg);
            source = ReplaceInt(source, "ConnectedPasserEg",       w.ConnectedPasserEg);
            source = ReplaceInt(source, "BlockedPasserPenaltyMg",  w.BlockedPasserPenaltyMg);
            source = ReplaceInt(source, "BlockedPasserPenaltyEg",  w.BlockedPasserPenaltyEg);
            source = ReplaceInt(source, "KingProximityToPasserEg", w.KingProximityToPasserEg);
            source = ReplaceInt(source, "CandidatePasserMg",       w.CandidatePasserMg);
            source = ReplaceInt(source, "CandidatePasserEg",       w.CandidatePasserEg);
            source = ReplaceInt(source, "RookOpenFileMg",     w.RookOpenFileMg);
            source = ReplaceInt(source, "RookOpenFileEg",     w.RookOpenFileEg);
            source = ReplaceInt(source, "RookSemiOpenFileMg", w.RookSemiOpenFileMg);
            source = ReplaceInt(source, "RookSemiOpenFileEg", w.RookSemiOpenFileEg);
            source = ReplaceInt(source, "RookOnSeventhMg",    w.RookOnSeventhMg);
            source = ReplaceInt(source, "RookOnSeventhEg",    w.RookOnSeventhEg);
            source = ReplaceInt(source, "BishopPairMg",    w.BishopPairMg);
            source = ReplaceInt(source, "BishopPairEg",    w.BishopPairEg);
            source = ReplaceInt(source, "KnightOutpostMg", w.KnightOutpostMg);
            source = ReplaceInt(source, "KnightOutpostEg", w.KnightOutpostEg);
            source = ReplaceInt(source, "BishopOutpostMg", w.BishopOutpostMg);
            source = ReplaceInt(source, "BishopOutpostEg", w.BishopOutpostEg);
            source = ReplaceInt(source, "HangingPieceMg",      w.HangingPieceMg);
            source = ReplaceInt(source, "HangingPieceEg",      w.HangingPieceEg);
            source = ReplaceInt(source, "PawnAttacksMinorMg",  w.PawnAttacksMinorMg);
            source = ReplaceInt(source, "PawnAttacksMinorEg",  w.PawnAttacksMinorEg);
            source = ReplaceInt(source, "MinorAttacksRookMg",  w.MinorAttacksRookMg);
            source = ReplaceInt(source, "MinorAttacksRookEg",  w.MinorAttacksRookEg);
            source = ReplaceInt(source, "PieceAttacksQueenMg", w.PieceAttacksQueenMg);
            source = ReplaceInt(source, "PieceAttacksQueenEg", w.PieceAttacksQueenEg);
            source = ReplaceInt(source, "SpaceBonusMg",            w.SpaceBonusMg);
            source = ReplaceInt(source, "TempoBonusMg",            w.TempoBonusMg);
            source = ReplaceInt(source, "TempoBonusEg",            w.TempoBonusEg);
            source = ReplaceInt(source, "KingShieldBonus",         w.KingShieldBonus);
            source = ReplaceInt(source, "KingOpenFilePenaltyMg",   w.KingOpenFilePenaltyMg);
            source = ReplaceInt(source, "KingSemiOpenFilePenalty",  w.KingSemiOpenFilePenalty);
            source = ReplaceInt(source, "KingPawnStormPenalty",     w.KingPawnStormPenalty);

            return source;
        }

        private static string ReplaceInt(string source, string name, int value)
        {
            // Matches: private const int Name = <oldvalue>;
            string pattern = $@"(private const int {Regex.Escape(name)}\s*=\s*)-?\d+";
            return Regex.Replace(source, pattern, $"$1{value}");
        }

        private static string ReplaceConst(string source, string arrayName,
            int pawn, int knight, int bishop, int rook, int queen)
        {
            // Matches the array initialiser line e.g.: { 0, 82, 337, 365, 477, 1025, 20000 }
            string pattern = $@"(private static readonly int\[\] {Regex.Escape(arrayName)}\s*=\s*\{{\s*0,\s*)\d+(,\s*)\d+(,\s*)\d+(,\s*)\d+(,\s*)\d+(,\s*20000\s*\}})";
            return Regex.Replace(source, pattern,
                $"${{1}}{pawn}${{2}}{knight}${{3}}{bishop}${{4}}{rook}${{5}}{queen}${{6}}");
        }

        // ── Console helpers ──
        private static void PrintBanner(int cycles, int games, int depth, int gauntlet, int tuneIter)
        {
            Console.WriteLine();
            Console.WriteLine("╔════════════════════════════════════════════════╗");
            Console.WriteLine("║       SIPHO CHESS — CONTINUOUS SELF-LEARN      ║");
            Console.WriteLine("╚════════════════════════════════════════════════╝");
            Console.WriteLine($"  Cycles:          {(cycles == int.MaxValue ? "∞ (until stopped)" : cycles.ToString())}");
            Console.WriteLine($"  Games/cycle:     {games}");
            Console.WriteLine($"  Search depth:    {depth}");
            Console.WriteLine($"  Gauntlet games:  {gauntlet}");
            Console.WriteLine($"  Tune iterations: {tuneIter}");
            Console.WriteLine($"  Log file:        {LogFile}");
            Console.WriteLine($"  Best weights:    {BestWeightsFile}");
            Console.WriteLine();
            Console.WriteLine("  Press Ctrl+C at any time to stop.");
            Console.WriteLine("  Run --applybest after stopping to patch Evaluator.cs.");
            Console.WriteLine();
        }

        private static void PrintWeightDiff(EvalWeights before, EvalWeights after)
        {
            Console.WriteLine("  Key weight changes:");
            PrintDiff("  MgPawn",   before.MgPawn,   after.MgPawn);
            PrintDiff("  EgPawn",   before.EgPawn,   after.EgPawn);
            PrintDiff("  MgKnight", before.MgKnight, after.MgKnight);
            PrintDiff("  MgRook",   before.MgRook,   after.MgRook);
            PrintDiff("  MgQueen",  before.MgQueen,  after.MgQueen);
            PrintDiff("  PassedPawnEgBase", before.PassedPawnEgBase, after.PassedPawnEgBase);
            PrintDiff("  KingShieldBonus",  before.KingShieldBonus,  after.KingShieldBonus);
        }

        private static void PrintDiff(string name, int before, int after)
        {
            int delta = after - before;
            if (delta == 0) return;
            string sign = delta > 0 ? "+" : "";
            Console.WriteLine($"    {name,-30} {before,5} → {after,5}  ({sign}{delta})");
        }

        private static void PrintSessionSummary(List<CycleResult> log, double totalElo)
        {
            Console.WriteLine();
            Console.WriteLine($"  Session summary ({log.Count} cycles):");
            int accepted = 0, rejected = 0;
            foreach (var r in log)
            {
                string status = r.Accepted ? (r.EloDiff > 5 ? "✓" : "~") : "✗";
                Console.WriteLine($"    Cycle {r.Cycle,3}: {status} {r.EloDiff:+0.0;-0.0} ELO  ({r.Score*100:F1}% score)");
                if (r.Accepted) accepted++; else rejected++;
            }
            Console.WriteLine($"  Accepted: {accepted}  Rejected: {rejected}  Total ELO: ~{totalElo:+0.0;-0.0}");
        }

        private static void AppendLog(CycleResult r, double totalElo)
        {
            string line = $"[{r.Timestamp:yyyy-MM-dd HH:mm:ss}] " +
                          $"Cycle {r.Cycle,4} | " +
                          $"{(r.Accepted ? "ACCEPT" : "REJECT")} | " +
                          $"ELO: {r.EloDiff:+0.0;-0.0} ±{r.EloMargin:F0} | " +
                          $"Score: {r.Score*100:F1}% | " +
                          $"Total: ~{totalElo:+0.0;-0.0}";
            File.AppendAllText(LogFile, line + Environment.NewLine);
        }

        private static void SaveWeights(EvalWeights w, string path)
        {
            string json = JsonSerializer.Serialize(w, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
    }

    // ═══════════════════════════════════════════════════════
    // IN-PROCESS SELF-PLAY
    // Same as SelfPlayRunner but uses a TunableEvaluator with
    // given weights rather than the compiled Evaluator.
    // ═══════════════════════════════════════════════════════
    public class InProcessSelfPlay
    {
        private readonly EvalWeights _weights;
        private const int MaxMoves = 300;
        private const int OpeningMoves = 8;
        private static readonly Random Rng = new();

        public InProcessSelfPlay(EvalWeights weights) => _weights = weights;

        public void Run(int numGames, string outputPath, int depth)
        {
            int wins = 0, draws = 0, losses = 0;
            long totalPos = 0;

            using var writer = new StreamWriter(outputPath, append: false, Encoding.UTF8);

            for (int g = 0; g < numGames; g++)
            {
                var positions = PlayGame(depth, out double result);
                foreach (var (fen, _) in positions)
                    writer.WriteLine($"{fen}|{result:F1}");

                totalPos += positions.Count;
                if (result > 0.75) wins++;
                else if (result < 0.25) losses++;
                else draws++;

                if ((g + 1) % 100 == 0 || g == numGames - 1)
                    Console.WriteLine($"  Game {g+1,5}/{numGames} | W:{wins} D:{draws} L:{losses} | Pos: {totalPos:N0}");
            }
        }

        private List<(string, int)> PlayGame(int depth, out double result)
        {
            var board = new Board();
            var gen = new MoveGenerator();
            var exec = new MoveExecutor();
            var eval = BuildEvaluator();
            var search = new SearchWithEval(eval);
            var history = new List<ulong>();
            search.SetGameHistory(history);

            var positions = new List<(string, int)>();
            result = 0.5;
            int moveCount = 0;

            while (true)
            {
                var moves = gen.GenerateLegalMoves(board);
                if (moves.Count == 0)
                {
                    result = gen.IsInCheck(board, board.WhiteToMove)
                        ? (board.WhiteToMove ? 0.0 : 1.0)
                        : 0.5;
                    break;
                }
                if (DrawDetector.IsFiftyMoveRule(board)
                    || DrawDetector.IsInsufficientMaterial(board)
                    || IsRepetition(board, history))
                { result = 0.5; break; }
                if (moveCount >= MaxMoves) { result = 0.5; break; }

                Move chosen;
                int ev = 0;

                if (moveCount < OpeningMoves)
                {
                    chosen = moves[Rng.Next(moves.Count)];
                }
                else
                {
                    chosen = search.FindBestMoveAtDepth(board, depth, out ev);
                    if (Math.Abs(ev) < 9000)
                        positions.Add((FenParser.ToFen(board), ev));
                }

                history.Add(board.ZobristKey);
                exec.MakeMove(board, chosen);
                moveCount++;
            }
            return positions;
        }

        private TunableEvaluator BuildEvaluator()
        {
            var e = new TunableEvaluator();
            _weights.ApplyTo(e);
            return e;
        }

        private static bool IsRepetition(Board board, List<ulong> history)
        {
            int count = 0;
            ulong key = board.ZobristKey;
            foreach (var h in history) if (h == key && ++count >= 2) return true;
            return false;
        }
    }

    // ═══════════════════════════════════════════════════════
    // IN-PROCESS TUNER
    // Same as TexelTuner but starts from given weights and
    // returns an EvalWeights object instead of writing a file.
    // ═══════════════════════════════════════════════════════
    public class InProcessTuner
    {
        private const double K = 1.0 / 400.0;
        private readonly List<TuneParam> _params;
        private List<TrainingEntry> _data = new();

        public InProcessTuner(EvalWeights startWeights)
        {
            _params = startWeights.ToTuneParams();
        }

        public EvalWeights Tune(string dataPath, int maxIterations)
        {
            LoadData(dataPath);
            Console.WriteLine($"  Loaded {_data.Count:N0} positions.");

            var eval = new TunableEvaluator();
            Apply(eval);
            double bestError = Error(eval);
            Console.WriteLine($"  Initial error: {bestError:F6}");

            for (int iter = 0; iter < maxIterations; iter++)
            {
                bool improved = false;
                foreach (var p in _params)
                {
                    p.Value += p.Step;
                    Apply(eval);
                    double up = Error(eval);
                    if (up < bestError) { bestError = up; improved = true; continue; }

                    p.Value -= 2 * p.Step;
                    Apply(eval);
                    double down = Error(eval);
                    if (down < bestError) { bestError = down; improved = true; continue; }

                    p.Value += p.Step;
                    Apply(eval);
                }

                if (!improved)
                {
                    bool any = false;
                    foreach (var p in _params)
                        if (p.Step > 1) { p.Step = Math.Max(1, p.Step / 2); any = true; }
                        else if (p.Step == 1) any = true;
                    if (!any) break;
                }

                if ((iter + 1) % 50 == 0)
                    Console.WriteLine($"  Iter {iter+1,4}/{maxIterations} | Error: {bestError:F6}");
            }

            Console.WriteLine($"  Final error: {bestError:F6}");
            return EvalWeights.FromParams(_params);
        }

        private void LoadData(string path)
        {
            _data = new List<TrainingEntry>();
            foreach (var line in File.ReadLines(path))
            {
                var parts = line.Split('|');
                if (parts.Length != 2) continue;
                if (!double.TryParse(parts[1], out double result)) continue;
                try { _data.Add(new TrainingEntry(FenParser.Parse(parts[0]), result)); }
                catch { }
            }
        }

        private void Apply(TunableEvaluator eval)
        {
            foreach (var p in _params)
                eval.SetParam(p.Name, p.Value);
        }

        private double Error(TunableEvaluator eval)
        {
            double total = 0;
            foreach (var entry in _data)
            {
                int ev = eval.Evaluate(entry.Board);
                if (!entry.Board.WhiteToMove) ev = -ev;
                double pred = 1.0 / (1.0 + Math.Exp(-K * ev));
                double diff = pred - entry.Result;
                total += diff * diff;
            }
            return total / _data.Count;
        }
    }

    // ═══════════════════════════════════════════════════════
    // IN-PROCESS GAUNTLET
    // Plays new weights vs old weights and returns ELO diff.
    // ═══════════════════════════════════════════════════════
    public class InProcessGauntlet
    {
        public (double score, double elo, double margin) Run(
            EvalWeights newW, EvalWeights oldW, int games, int depth)
        {
            int newWins = 0, oldWins = 0, draws = 0;

            for (int g = 0; g < games; g++)
            {
                bool newIsWhite = (g % 2 == 0);
                double result = PlayGame(newW, oldW, newIsWhite, depth);

                if (result > 0.75)      newWins++;
                else if (result < 0.25) oldWins++;
                else                    draws++;

                if ((g + 1) % 25 == 0 || g == games - 1)
                {
                    double wr = (newWins + 0.5 * draws) / (g + 1);
                    Console.WriteLine($"  Game {g+1,4}/{games} | +{newWins} ={draws} -{oldWins} | Score: {wr*100:F1}%");
                }
            }

            double score = (newWins + 0.5 * draws) / games;
            double elo   = EloDiff(score);
            double margin = EloMargin(games, score);
            return (score, elo, margin);
        }

        private static double PlayGame(EvalWeights newW, EvalWeights oldW, bool newIsWhite, int depth)
        {
            var board  = new Board();
            var gen    = new MoveGenerator();
            var exec   = new MoveExecutor();
            var history = new List<ulong>();

            var newEval = new TunableEvaluator(); newW.ApplyTo(newEval);
            var oldEval = new TunableEvaluator(); oldW.ApplyTo(oldEval);

            var newSearch = new SearchWithEval(newEval);
            var oldSearch = new SearchWithEval(oldEval);
            newSearch.SetGameHistory(history);
            oldSearch.SetGameHistory(history);

            int moveCount = 0;

            while (true)
            {
                var moves = gen.GenerateLegalMoves(board);
                if (moves.Count == 0)
                {
                    if (!gen.IsInCheck(board, board.WhiteToMove)) return 0.5;
                    return (board.WhiteToMove == newIsWhite) ? 0.0 : 1.0;
                }
                if (DrawDetector.IsFiftyMoveRule(board)
                    || DrawDetector.IsInsufficientMaterial(board)
                    || IsRepetition(board, history)) return 0.5;
                if (moveCount >= 300) return 0.5;

                bool isNew = (board.WhiteToMove == newIsWhite);
                Move chosen = isNew
                    ? newSearch.FindBestMoveAtDepth(board, depth, out _)
                    : oldSearch.FindBestMoveAtDepth(board, depth, out _);

                history.Add(board.ZobristKey);
                exec.MakeMove(board, chosen);
                moveCount++;
            }
        }

        private static double EloDiff(double score)
        {
            score = Math.Max(0.001, Math.Min(0.999, score));
            return -400.0 * Math.Log10(1.0 / score - 1.0);
        }

        private static double EloMargin(int games, double score)
        {
            score = Math.Max(0.001, Math.Min(0.999, score));
            double stdDev = Math.Sqrt(score * (1 - score) / games);
            return 1.96 * (400.0 / Math.Log(10)) * stdDev / (score * (1 - score));
        }

        private static bool IsRepetition(Board board, List<ulong> history)
        {
            int count = 0;
            ulong key = board.ZobristKey;
            foreach (var h in history) if (h == key && ++count >= 2) return true;
            return false;
        }
    }

    // ═══════════════════════════════════════════════════════
    // EVAL WEIGHTS — serialisable snapshot of all parameters
    // ═══════════════════════════════════════════════════════
    public class EvalWeights
    {
        public int MgPawn { get; set; } = 82;   public int EgPawn { get; set; } = 94;
        public int MgKnight { get; set; } = 337; public int EgKnight { get; set; } = 281;
        public int MgBishop { get; set; } = 365; public int EgBishop { get; set; } = 297;
        public int MgRook { get; set; } = 477;   public int EgRook { get; set; } = 512;
        public int MgQueen { get; set; } = 1025; public int EgQueen { get; set; } = 936;

        public int DoubledPawnPenaltyMg { get; set; } = -15;
        public int DoubledPawnPenaltyEg { get; set; } = -20;
        public int IsolatedPawnPenaltyMg { get; set; } = -20;
        public int IsolatedPawnPenaltyEg { get; set; } = -10;
        public int BackwardPawnPenaltyMg { get; set; } = -10;
        public int BackwardPawnPenaltyEg { get; set; } = -5;

        public int PassedPawnMgBase { get; set; } = 15;
        public int PassedPawnEgBase { get; set; } = 35;
        public int ConnectedPasserMg { get; set; } = 20;
        public int ConnectedPasserEg { get; set; } = 40;
        public int BlockedPasserPenaltyMg { get; set; } = -10;
        public int BlockedPasserPenaltyEg { get; set; } = -20;
        public int KingProximityToPasserEg { get; set; } = 5;
        public int CandidatePasserMg { get; set; } = 8;
        public int CandidatePasserEg { get; set; } = 15;

        public int RookOpenFileMg { get; set; } = 45;
        public int RookOpenFileEg { get; set; } = 20;
        public int RookSemiOpenFileMg { get; set; } = 20;
        public int RookSemiOpenFileEg { get; set; } = 10;
        public int RookOnSeventhMg { get; set; } = 30;
        public int RookOnSeventhEg { get; set; } = 50;

        public int BishopPairMg { get; set; } = 30;
        public int BishopPairEg { get; set; } = 55;
        public int KnightOutpostMg { get; set; } = 30;
        public int KnightOutpostEg { get; set; } = 20;
        public int BishopOutpostMg { get; set; } = 20;
        public int BishopOutpostEg { get; set; } = 10;

        public int HangingPieceMg { get; set; } = 30;
        public int HangingPieceEg { get; set; } = 20;
        public int PawnAttacksMinorMg { get; set; } = 25;
        public int PawnAttacksMinorEg { get; set; } = 15;
        public int MinorAttacksRookMg { get; set; } = 20;
        public int MinorAttacksRookEg { get; set; } = 10;
        public int PieceAttacksQueenMg { get; set; } = 30;
        public int PieceAttacksQueenEg { get; set; } = 20;

        public int SpaceBonusMg { get; set; } = 2;
        public int TempoBonusMg { get; set; } = 10;
        public int TempoBonusEg { get; set; } = 5;
        public int KingShieldBonus { get; set; } = 12;
        public int KingOpenFilePenaltyMg { get; set; } = -40;
        public int KingSemiOpenFilePenalty { get; set; } = -20;
        public int KingPawnStormPenalty { get; set; } = -10;

        public static EvalWeights FromCompiledEvaluator() => new(); // defaults match Evaluator.cs

        public void ApplyTo(TunableEvaluator e)
        {
            e.SetParam("MgPawn",   MgPawn);   e.SetParam("EgPawn",   EgPawn);
            e.SetParam("MgKnight", MgKnight); e.SetParam("EgKnight", EgKnight);
            e.SetParam("MgBishop", MgBishop); e.SetParam("EgBishop", EgBishop);
            e.SetParam("MgRook",   MgRook);   e.SetParam("EgRook",   EgRook);
            e.SetParam("MgQueen",  MgQueen);  e.SetParam("EgQueen",  EgQueen);
            e.SetParam("DoubledPawnPenaltyMg",  DoubledPawnPenaltyMg);
            e.SetParam("DoubledPawnPenaltyEg",  DoubledPawnPenaltyEg);
            e.SetParam("IsolatedPawnPenaltyMg", IsolatedPawnPenaltyMg);
            e.SetParam("IsolatedPawnPenaltyEg", IsolatedPawnPenaltyEg);
            e.SetParam("BackwardPawnPenaltyMg", BackwardPawnPenaltyMg);
            e.SetParam("BackwardPawnPenaltyEg", BackwardPawnPenaltyEg);
            e.SetParam("PassedPawnMgBase",        PassedPawnMgBase);
            e.SetParam("PassedPawnEgBase",        PassedPawnEgBase);
            e.SetParam("ConnectedPasserMg",       ConnectedPasserMg);
            e.SetParam("ConnectedPasserEg",       ConnectedPasserEg);
            e.SetParam("BlockedPasserPenaltyMg",  BlockedPasserPenaltyMg);
            e.SetParam("BlockedPasserPenaltyEg",  BlockedPasserPenaltyEg);
            e.SetParam("KingProximityToPasserEg", KingProximityToPasserEg);
            e.SetParam("CandidatePasserMg",       CandidatePasserMg);
            e.SetParam("CandidatePasserEg",       CandidatePasserEg);
            e.SetParam("RookOpenFileMg",     RookOpenFileMg);
            e.SetParam("RookOpenFileEg",     RookOpenFileEg);
            e.SetParam("RookSemiOpenFileMg", RookSemiOpenFileMg);
            e.SetParam("RookSemiOpenFileEg", RookSemiOpenFileEg);
            e.SetParam("RookOnSeventhMg",    RookOnSeventhMg);
            e.SetParam("RookOnSeventhEg",    RookOnSeventhEg);
            e.SetParam("BishopPairMg",    BishopPairMg);
            e.SetParam("BishopPairEg",    BishopPairEg);
            e.SetParam("KnightOutpostMg", KnightOutpostMg);
            e.SetParam("KnightOutpostEg", KnightOutpostEg);
            e.SetParam("BishopOutpostMg", BishopOutpostMg);
            e.SetParam("BishopOutpostEg", BishopOutpostEg);
            e.SetParam("HangingPieceMg",      HangingPieceMg);
            e.SetParam("HangingPieceEg",      HangingPieceEg);
            e.SetParam("PawnAttacksMinorMg",  PawnAttacksMinorMg);
            e.SetParam("PawnAttacksMinorEg",  PawnAttacksMinorEg);
            e.SetParam("MinorAttacksRookMg",  MinorAttacksRookMg);
            e.SetParam("MinorAttacksRookEg",  MinorAttacksRookEg);
            e.SetParam("PieceAttacksQueenMg", PieceAttacksQueenMg);
            e.SetParam("PieceAttacksQueenEg", PieceAttacksQueenEg);
            e.SetParam("SpaceBonusMg",           SpaceBonusMg);
            e.SetParam("TempoBonusMg",           TempoBonusMg);
            e.SetParam("TempoBonusEg",           TempoBonusEg);
            e.SetParam("KingShieldBonus",         KingShieldBonus);
            e.SetParam("KingOpenFilePenaltyMg",   KingOpenFilePenaltyMg);
            e.SetParam("KingSemiOpenFilePenalty",  KingSemiOpenFilePenalty);
            e.SetParam("KingPawnStormPenalty",     KingPawnStormPenalty);
        }

        public List<TuneParam> ToTuneParams() => new()
        {
            new("MgPawn",   MgPawn,   5),  new("EgPawn",   EgPawn,   5),
            new("MgKnight", MgKnight, 8),  new("EgKnight", EgKnight, 8),
            new("MgBishop", MgBishop, 8),  new("EgBishop", EgBishop, 8),
            new("MgRook",   MgRook,   8),  new("EgRook",   EgRook,   8),
            new("MgQueen",  MgQueen,  15), new("EgQueen",  EgQueen,  15),
            new("DoubledPawnPenaltyMg",  DoubledPawnPenaltyMg,  3),
            new("DoubledPawnPenaltyEg",  DoubledPawnPenaltyEg,  3),
            new("IsolatedPawnPenaltyMg", IsolatedPawnPenaltyMg, 3),
            new("IsolatedPawnPenaltyEg", IsolatedPawnPenaltyEg, 3),
            new("BackwardPawnPenaltyMg", BackwardPawnPenaltyMg, 3),
            new("BackwardPawnPenaltyEg", BackwardPawnPenaltyEg, 2),
            new("PassedPawnMgBase",        PassedPawnMgBase,        3),
            new("PassedPawnEgBase",        PassedPawnEgBase,        5),
            new("ConnectedPasserMg",       ConnectedPasserMg,       4),
            new("ConnectedPasserEg",       ConnectedPasserEg,       5),
            new("BlockedPasserPenaltyMg",  BlockedPasserPenaltyMg,  3),
            new("BlockedPasserPenaltyEg",  BlockedPasserPenaltyEg,  4),
            new("KingProximityToPasserEg", KingProximityToPasserEg, 2),
            new("CandidatePasserMg",       CandidatePasserMg,       2),
            new("CandidatePasserEg",       CandidatePasserEg,       3),
            new("RookOpenFileMg",     RookOpenFileMg,     5),
            new("RookOpenFileEg",     RookOpenFileEg,     4),
            new("RookSemiOpenFileMg", RookSemiOpenFileMg, 4),
            new("RookSemiOpenFileEg", RookSemiOpenFileEg, 3),
            new("RookOnSeventhMg",    RookOnSeventhMg,    5),
            new("RookOnSeventhEg",    RookOnSeventhEg,    6),
            new("BishopPairMg",    BishopPairMg,    5), new("BishopPairEg",    BishopPairEg,    6),
            new("KnightOutpostMg", KnightOutpostMg, 4), new("KnightOutpostEg", KnightOutpostEg, 4),
            new("BishopOutpostMg", BishopOutpostMg, 4), new("BishopOutpostEg", BishopOutpostEg, 3),
            new("HangingPieceMg",      HangingPieceMg,      4),
            new("HangingPieceEg",      HangingPieceEg,      4),
            new("PawnAttacksMinorMg",  PawnAttacksMinorMg,  4),
            new("PawnAttacksMinorEg",  PawnAttacksMinorEg,  3),
            new("MinorAttacksRookMg",  MinorAttacksRookMg,  4),
            new("MinorAttacksRookEg",  MinorAttacksRookEg,  3),
            new("PieceAttacksQueenMg", PieceAttacksQueenMg, 4),
            new("PieceAttacksQueenEg", PieceAttacksQueenEg, 4),
            new("SpaceBonusMg",           SpaceBonusMg,           1),
            new("TempoBonusMg",           TempoBonusMg,           2),
            new("TempoBonusEg",           TempoBonusEg,           2),
            new("KingShieldBonus",         KingShieldBonus,         3),
            new("KingOpenFilePenaltyMg",   KingOpenFilePenaltyMg,   5),
            new("KingSemiOpenFilePenalty",  KingSemiOpenFilePenalty,  4),
            new("KingPawnStormPenalty",     KingPawnStormPenalty,     3),
        };

        public static EvalWeights FromParams(List<TuneParam> p)
        {
            var w = new EvalWeights();
            foreach (var tp in p)
            {
                var prop = typeof(EvalWeights).GetProperty(tp.Name);
                prop?.SetValue(w, tp.Value);
            }
            return w;
        }

        public void Print()
        {
            foreach (var prop in typeof(EvalWeights).GetProperties())
                Console.WriteLine($"  {prop.Name,-30} = {prop.GetValue(this)}");
        }
    }

    // ── Cycle result record ──
    public class CycleResult
    {
        public int      Cycle       { get; set; }
        public DateTime Timestamp   { get; set; }
        public double   Score       { get; set; }
        public double   EloDiff     { get; set; }
        public double   EloMargin   { get; set; }
        public int      GamesPlayed { get; set; }
        public bool     Accepted    { get; set; }
    }
}
