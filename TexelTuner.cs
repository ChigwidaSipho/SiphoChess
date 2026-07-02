using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace SiphoChess
{
    /// <summary>
    /// Texel Tuner — learns optimal evaluation parameters from self-play data.
    ///
    /// Algorithm:
    ///   For each position, the engine predicts a win probability via sigmoid(eval).
    ///   We minimise the mean squared error between predicted probability and actual result.
    ///   Parameters are updated using coordinate descent (tune one at a time).
    ///
    /// Usage:
    ///   TexelTuner.Tune("training.txt", "tuned_weights.txt");
    ///
    /// After tuning, copy the printed weights back into Evaluator.cs.
    /// </summary>
    public class TexelTuner
    {
        // ── Sigmoid scaling constant (controls sharpness of win probability curve) ──
        // Typical value: 400 for centipawn scores. Lower = softer, higher = sharper.
        private const double K = 1.0 / 400.0;

        // ── Tunable parameters (mirrors Evaluator constants) ──
        // Each entry: (name, current value, step size for tuning)
        private readonly List<TuneParam> _params = new()
        {
            // Material
            new("MgPawn",   82,  5),
            new("EgPawn",   94,  5),
            new("MgKnight", 337, 8),
            new("EgKnight", 281, 8),
            new("MgBishop", 365, 8),
            new("EgBishop", 297, 8),
            new("MgRook",   477, 8),
            new("EgRook",   512, 8),
            new("MgQueen",  1025, 15),
            new("EgQueen",  936,  15),

            // Pawn structure
            new("DoubledPawnPenaltyMg",  -15, 3),
            new("DoubledPawnPenaltyEg",  -20, 3),
            new("IsolatedPawnPenaltyMg", -20, 3),
            new("IsolatedPawnPenaltyEg", -10, 3),
            new("BackwardPawnPenaltyMg", -10, 3),
            new("BackwardPawnPenaltyEg",  -5, 2),

            // Passed pawns
            new("PassedPawnMgBase", 15, 3),
            new("PassedPawnEgBase", 35, 5),
            new("ConnectedPasserMg", 20, 4),
            new("ConnectedPasserEg", 40, 5),
            new("BlockedPasserPenaltyMg", -10, 3),
            new("BlockedPasserPenaltyEg", -20, 4),
            new("KingProximityToPasserEg", 5, 2),
            new("CandidatePasserMg", 8, 2),
            new("CandidatePasserEg", 15, 3),

            // Rooks
            new("RookOpenFileMg",     45, 5),
            new("RookOpenFileEg",     20, 4),
            new("RookSemiOpenFileMg", 20, 4),
            new("RookSemiOpenFileEg", 10, 3),
            new("RookOnSeventhMg",    30, 5),
            new("RookOnSeventhEg",    50, 6),

            // Bishop pair
            new("BishopPairMg", 30, 5),
            new("BishopPairEg", 55, 6),

            // Outposts
            new("KnightOutpostMg", 30, 4),
            new("KnightOutpostEg", 20, 4),
            new("BishopOutpostMg", 20, 4),
            new("BishopOutpostEg", 10, 3),

            // Threats
            new("HangingPieceMg",     30, 4),
            new("HangingPieceEg",     20, 4),
            new("PawnAttacksMinorMg", 25, 4),
            new("PawnAttacksMinorEg", 15, 3),
            new("MinorAttacksRookMg", 20, 4),
            new("MinorAttacksRookEg", 10, 3),
            new("PieceAttacksQueenMg",30, 4),
            new("PieceAttacksQueenEg",20, 4),

            // Space / tempo
            new("SpaceBonusMg",   2, 1),
            new("TempoBonusMg",  10, 2),
            new("TempoBonusEg",   5, 2),

            // King safety
            new("KingShieldBonus",          12,  3),
            new("KingOpenFilePenaltyMg",   -40,  5),
            new("KingSemiOpenFilePenalty",  -20,  4),
            new("KingPawnStormPenalty",     -10,  3),
        };

        private List<TrainingEntry> _data = new();
        private readonly TunableEvaluator _evaluator;

        public TexelTuner()
        {
            _evaluator = new TunableEvaluator();
        }

        // ── Public entry point ──
        public static void Tune(string dataPath, string outputPath, int maxIterations = 200)
        {
            var tuner = new TexelTuner();
            tuner.LoadData(dataPath);
            tuner.RunTuning(maxIterations, outputPath);
        }

        // ── Load training positions ──
        private void LoadData(string path)
        {
            Console.WriteLine($"Loading training data from {path}...");
            _data = new List<TrainingEntry>();

            foreach (var line in File.ReadLines(path))
            {
                var parts = line.Split('|');
                if (parts.Length != 2) continue;
                if (!double.TryParse(parts[1], out double result)) continue;

                try
                {
                    var board = FenParser.Parse(parts[0]);
                    _data.Add(new TrainingEntry(board, result));
                }
                catch { /* Skip invalid FENs */ }
            }

            Console.WriteLine($"Loaded {_data.Count:N0} positions.");
        }

        // ── Main tuning loop (coordinate descent) ──
        private void RunTuning(int maxIterations, string outputPath)
        {
            ApplyParams();
            double bestError = ComputeError();
            Console.WriteLine($"Initial error: {bestError:F6}");
            Console.WriteLine();

            for (int iter = 0; iter < maxIterations; iter++)
            {
                bool improved = false;

                for (int i = 0; i < _params.Count; i++)
                {
                    var p = _params[i];

                    // Try increasing
                    p.Value += p.Step;
                    ApplyParams();
                    double errorUp = ComputeError();

                    if (errorUp < bestError)
                    {
                        bestError = errorUp;
                        improved = true;
                        continue;
                    }

                    // Try decreasing
                    p.Value -= 2 * p.Step;
                    ApplyParams();
                    double errorDown = ComputeError();

                    if (errorDown < bestError)
                    {
                        bestError = errorDown;
                        improved = true;
                        continue;
                    }

                    // Revert
                    p.Value += p.Step;
                    ApplyParams();
                }

                Console.WriteLine($"Iter {iter + 1,4}/{maxIterations} | Error: {bestError:F6} | Improved: {improved}");

                // Save current best weights every 10 iterations
                if ((iter + 1) % 10 == 0)
                    SaveWeights(outputPath);

                if (!improved)
                {
                    // Reduce step sizes and retry
                    bool anyStepLeft = false;
                    foreach (var p in _params)
                    {
                        if (p.Step > 1) { p.Step = Math.Max(1, p.Step / 2); anyStepLeft = true; }
                        else if (p.Step == 1) anyStepLeft = true;
                    }

                    if (!anyStepLeft)
                    {
                        Console.WriteLine("All parameters converged.");
                        break;
                    }
                }
            }

            SaveWeights(outputPath);
            Console.WriteLine();
            Console.WriteLine("=== TUNING COMPLETE ===");
            Console.WriteLine($"Final error: {bestError:F6}");
            Console.WriteLine($"Weights saved to {outputPath}");
            PrintWeightsToConsole();
        }

        // ── Apply current param values to the evaluator ──
        private void ApplyParams()
        {
            foreach (var p in _params)
                _evaluator.SetParam(p.Name, p.Value);
        }

        // ── Mean squared error over all positions ──
        private double ComputeError()
        {
            double totalError = 0;
            object lockObj = new();

            Parallel.ForEach(_data, entry =>
            {
                int eval = _evaluator.Evaluate(entry.Board);

                // Always from white's perspective for consistent loss computation
                if (!entry.Board.WhiteToMove) eval = -eval;

                double predicted = Sigmoid(eval);
                double diff = predicted - entry.Result;
                double error = diff * diff;

                lock (lockObj) totalError += error;
            });

            return totalError / _data.Count;
        }

        private static double Sigmoid(int eval) =>
            1.0 / (1.0 + Math.Exp(-K * eval));

        private void SaveWeights(string path)
        {
            using var w = new StreamWriter(path);
            w.WriteLine("// SiphoChess Tuned Weights");
            w.WriteLine($"// Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            w.WriteLine();
            foreach (var p in _params)
                w.WriteLine($"new(\"{p.Name}\", {p.Value}, {p.Step}),  // tuned");
        }

        private void PrintWeightsToConsole()
        {
            Console.WriteLine();
            Console.WriteLine("=== COPY THESE INTO Evaluator.cs ===");
            foreach (var p in _params)
                Console.WriteLine($"  {p.Name} = {p.Value}");
        }
    }

    // ── Training data entry ──
    public class TrainingEntry
    {
        public Board Board { get; }
        public double Result { get; } // 1.0 = white win, 0.5 = draw, 0.0 = black win

        public TrainingEntry(Board board, double result)
        {
            Board = board;
            Result = result;
        }
    }

    // ── Tunable parameter ──
    public class TuneParam
    {
        public string Name { get; }
        public int Value { get; set; }
        public int Step { get; set; }

        public TuneParam(string name, int value, int step)
        {
            Name = name;
            Value = value;
            Step = step;
        }
    }
}
