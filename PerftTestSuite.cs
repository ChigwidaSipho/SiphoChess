using System;
using System.Collections.Generic;

namespace SiphoChess
{
    /// <summary>
    /// Runs perft against known-correct reference positions to verify the move
    /// generator and make/unmake logic. All positions and expected values below
    /// have been independently verified (cross-checked against chessprogramming.org
    /// and multiple independent engine implementations) — if any of these fail,
    /// there is a real bug in MoveGenerator, MoveExecutor, or Board.
    ///
    /// Run this after any change to move generation, make/unmake, or board state
    /// handling. A single passing run at depth 4-5 on all positions below is
    /// strong evidence of correctness (these positions specifically stress pins,
    /// en passant, all four castling rights, castling-through-check, and
    /// underpromotion).
    /// </summary>
    public static class PerftTestSuite
    {
        private record TestCase(string Name, string Fen, Dictionary<int, long> Expected);

        private static readonly List<TestCase> Cases = new()
        {
            new("Starting position",
                "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
                new() { [1] = 20, [2] = 400, [3] = 8902, [4] = 197281, [5] = 4865609 }),

            new("Kiwipete",
                "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1",
                new() { [1] = 48, [2] = 2039, [3] = 97862, [4] = 4085603 }),

            new("Position 3 (endgame, no castling)",
                "8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - - 0 1",
                new() { [1] = 14, [2] = 191, [3] = 2812, [4] = 43238, [5] = 674624 }),

            new("Position 4 (promotions, queenside-only castling)",
                "r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq - 0 1",
                new() { [1] = 6, [2] = 264, [3] = 9467, [4] = 422333 }),

            new("Position 5 (discovered check)",
                "rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8",
                new() { [1] = 44, [2] = 1486, [3] = 62379, [4] = 2103487 }),

            new("Position 6 (symmetric, no castling rights)",
                "r4rk1/1pp1qppp/p1np1n2/2b1p1B1/2B1P1b1/P1NP1N2/1PP1QPPP/R4RK1 w - - 0 10",
                new() { [1] = 46, [2] = 2079, [3] = 89890, [4] = 3894594 }),
        };

        /// <summary>
        /// Runs all test cases up to the given max depth (default 4, since deeper
        /// gets slow without further engine optimization) and prints a pass/fail
        /// report. Returns true only if every single check passed.
        /// </summary>
        public static bool RunAll(int maxDepth = 4)
        {
            bool allPassed = true;

            foreach (var test in Cases)
            {
                Console.WriteLine($"=== {test.Name} ===");
                Console.WriteLine($"  FEN: {test.Fen}");

                Board board = FenParser.Parse(test.Fen);

                foreach (var kv in test.Expected)
                {
                    int depth = kv.Key;
                    long expected = kv.Value;
                    if (depth > maxDepth) continue;

                    // Re-parse fresh each depth so earlier make/unmake calls
                    // (if any state leaked) can't corrupt later checks.
                    Board fresh = FenParser.Parse(test.Fen);
                    long actual = Perft.Run(fresh, depth);

                    bool ok = actual == expected;
                    allPassed &= ok;

                    string status = ok ? "OK" : "MISMATCH";
                    Console.WriteLine($"  depth {depth}: {actual:N0}  (expected {expected:N0})  [{status}]");

                    if (!ok)
                    {
                        Console.WriteLine($"  --> Run Perft.Divide on this position/depth to isolate the diverging move.");
                    }
                }

                Console.WriteLine();
            }

            Console.WriteLine(allPassed
                ? "ALL PERFT TESTS PASSED."
                : "SOME PERFT TESTS FAILED — see MISMATCH lines above.");

            return allPassed;
        }
    }
}
