using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SiphoChess
{
    /// <summary>
    /// Runs the engine against itself to generate training data for Texel tuning.
    /// Each game produces positions annotated with the final game result.
    ///
    /// Output format (one line per position):
    ///   FEN|result
    /// where result is 1.0 (white win), 0.5 (draw), 0.0 (black win)
    ///
    /// Usage:
    ///   SelfPlayRunner.Run(numGames: 5000, outputPath: "training.txt", depthPerMove: 6);
    /// </summary>
    public static class SelfPlayRunner
    {
        private const int MaxMovesPerGame = 300;
        private const int OpeningRandomMoves = 8; // Play random moves at start for variety
        private static readonly Random Rng = new(42);

        public static void Run(int numGames = 1000, string outputPath = "training.txt", int depthPerMove = 6)
        {
            Console.WriteLine($"=== SiphoChess Self-Play Runner ===");
            Console.WriteLine($"Games: {numGames} | Depth: {depthPerMove} | Output: {outputPath}");
            Console.WriteLine();

            int wins = 0, draws = 0, losses = 0;
            long totalPositions = 0;

            using var writer = new StreamWriter(outputPath, append: false, Encoding.UTF8);

            for (int game = 0; game < numGames; game++)
            {
                var positions = PlayOneGame(depthPerMove, out double result);

                foreach (var (fen, _) in positions)
                    writer.WriteLine($"{fen}|{result:F1}");

                totalPositions += positions.Count;

                if (result > 0.75) wins++;
                else if (result < 0.25) losses++;
                else draws++;

                if ((game + 1) % 50 == 0 || game == 0)
                {
                    Console.WriteLine(
                        $"Game {game + 1,5}/{numGames} | " +
                        $"W:{wins} D:{draws} L:{losses} | " +
                        $"Positions: {totalPositions:N0}");
                }
            }

            Console.WriteLine();
            Console.WriteLine($"Done! {totalPositions:N0} positions written to {outputPath}");
        }

        /// <summary>
        /// Plays a single game and returns (FEN, eval) pairs along with the game result.
        /// Positions from the opening (first 8 moves) and near mate are excluded.
        /// </summary>
        private static List<(string fen, int eval)> PlayOneGame(int depth, out double result)
        {
            var board = new Board();
            var generator = new MoveGenerator();
            var executor = new MoveExecutor();
            var evaluator = new Evaluator();
            var search = new Search();
            var gameHistory = new List<ulong>();

            search.SetGameHistory(gameHistory);

            var positions = new List<(string fen, int eval)>();
            int moveCount = 0;
            result = 0.5;

            while (true)
            {
                var legalMoves = generator.GenerateLegalMoves(board);

                // Terminal: checkmate or stalemate
                if (legalMoves.Count == 0)
                {
                    bool inCheck = generator.IsInCheck(board, board.WhiteToMove);
                    if (inCheck)
                        result = board.WhiteToMove ? 0.0 : 1.0; // side to move is mated
                    else
                        result = 0.5; // stalemate
                    break;
                }

                // Draw conditions
                if (DrawDetector.IsFiftyMoveRule(board)
                    || DrawDetector.IsInsufficientMaterial(board)
                    || IsThreefoldRepetition(board, gameHistory))
                {
                    result = 0.5;
                    break;
                }

                // Move limit
                if (moveCount >= MaxMovesPerGame)
                {
                    result = 0.5;
                    break;
                }

                Move chosenMove;
                int eval = 0;

                if (moveCount < OpeningRandomMoves)
                {
                    // Random opening for variety
                    chosenMove = legalMoves[Rng.Next(legalMoves.Count)];
                }
                else
                {
                    // Engine move at fixed depth (not time-based for reproducibility)
                    chosenMove = search.FindBestMoveAtDepth(board, depth, out eval);

                    // Record position (skip opening and positions near forced mate)
                    if (Math.Abs(eval) < 9000)
                    {
                        string fen = FenParser.ToFen(board);
                        positions.Add((fen, eval));
                    }
                }

                gameHistory.Add(board.ZobristKey);
                executor.MakeMove(board, chosenMove);
                moveCount++;
            }

            return positions;
        }

        private static bool IsThreefoldRepetition(Board board, List<ulong> history)
        {
            int count = 0;
            ulong key = board.ZobristKey;
            foreach (var h in history)
                if (h == key && ++count >= 2) return true;
            return false;
        }
    }
}