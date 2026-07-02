using System;
using System.Diagnostics;

namespace SiphoChess
{
    /// <summary>
    /// Perft (performance test): counts leaf nodes at a fixed depth by recursively
    /// generating and making every legal move. This is the standard correctness
    /// check for chess move generators — known reference counts exist for many
    /// positions, so if your counts don't match, you have a real bug (missing
    /// moves, illegal moves being allowed, or moves being generated that shouldn't
    /// exist).
    ///
    /// It is ALSO the standard way to benchmark move generation speed, since it
    /// isolates move-gen + make/unmake from search/eval entirely.
    /// </summary>
    public static class Perft
    {
        /// <summary>
        /// Counts leaf nodes at the given depth from the current position.
        /// Uses GenerateLegalMoves (filters out moves that leave the mover in check),
        /// so counts should match published perft reference values directly.
        /// </summary>
        public static long Run(Board board, int depth)
        {
            if (depth == 0) return 1;

            var gen = new MoveGenerator();
            var executor = new MoveExecutor();
            var moves = gen.GenerateLegalMoves(board);

            if (depth == 1) return moves.Count;

            long nodes = 0;
            foreach (var move in moves)
            {
                var info = executor.MakeMove(board, move);
                nodes += Run(board, depth - 1);
                executor.UnmakeMove(board, move, info);
            }
            return nodes;
        }

        /// <summary>
        /// Like Run, but also prints a per-root-move breakdown ("divide"), which is
        /// the standard technique for isolating WHICH move leads into a bug when
        /// Run's total doesn't match the expected reference count. Compare this
        /// output against a known-correct engine (e.g. Stockfish's "go perft N" /
        /// "perft" divide output) for the same position to find the exact branch
        /// that diverges.
        /// </summary>
        public static long Divide(Board board, int depth)
        {
            var gen = new MoveGenerator();
            var executor = new MoveExecutor();
            var moves = gen.GenerateLegalMoves(board);

            long total = 0;
            foreach (var move in moves)
            {
                var info = executor.MakeMove(board, move);
                long nodes = depth <= 1 ? 1 : Run(board, depth - 1);
                executor.UnmakeMove(board, move, info);

                Console.WriteLine($"{move}: {nodes:N0}");
                total += nodes;
            }

            Console.WriteLine($"Total: {total:N0}");
            return total;
        }

        /// <summary>
        /// Runs perft and reports nodes/sec — useful both as a correctness check
        /// and as the standard speed benchmark for move generation + make/unmake.
        /// </summary>
        public static long RunTimed(Board board, int depth, string label = "")
        {
            var sw = Stopwatch.StartNew();
            long nodes = Run(board, depth);
            sw.Stop();

            double seconds = sw.Elapsed.TotalSeconds;
            double nps = seconds > 0 ? nodes / seconds : 0;

            string prefix = string.IsNullOrEmpty(label) ? "" : $"[{label}] ";
            Console.WriteLine(
                $"{prefix}depth {depth}: {nodes:N0} nodes in {seconds:F3}s ({nps:N0} nodes/sec)");

            return nodes;
        }
    }
}
