using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SiphoChess
{
    internal static class Program
    {
        [DllImport("kernel32.dll")] private static extern bool AllocConsole();
        [DllImport("kernel32.dll")] private static extern bool AttachConsole(int pid);

        [STAThread]
        static void Main(string[] args)
        {
            // UCI mode ONLY when explicitly requested with --uci flag.
            // Never auto-detect via Console.IsInputRedirected — that fires
            // incorrectly when launched from Visual Studio / a terminal
            // and gives a black screen instead of the GUI.
            bool uciMode = Array.Exists(args, a =>
                a.Equals("--uci", StringComparison.OrdinalIgnoreCase));

            // Perft mode: runs PerftTestSuite against known-correct reference
            // positions and prints pass/fail. Use this after any change to
            // move generation, make/unmake, or board state handling.
            // Usage: SiphoChess.exe --perft         (default: depth 4)
            //        SiphoChess.exe --perft 5        (runs depth up to 5)
            bool perftMode = Array.Exists(args, a =>
                a.Equals("--perft", StringComparison.OrdinalIgnoreCase));

            // Self-play training data generation.
            // Usage: SiphoChess.exe --train
            //        SiphoChess.exe --train 2000          (number of games, default 1000)
            //        SiphoChess.exe --train 2000 8        (games + search depth, default 6)
            //        SiphoChess.exe --train 2000 8 out.txt (custom output file)
            bool trainMode = Array.Exists(args, a =>
                a.Equals("--train", StringComparison.OrdinalIgnoreCase));

            // Texel tuning: reads training data and optimises evaluation weights.
            // Run --train first to generate the data file.
            // Usage: SiphoChess.exe --tune
            //        SiphoChess.exe --tune training.txt             (custom input file)
            //        SiphoChess.exe --tune training.txt weights.txt (custom output file)
            //        SiphoChess.exe --tune training.txt weights.txt 300 (max iterations)
            bool tuneMode = Array.Exists(args, a =>
                a.Equals("--tune", StringComparison.OrdinalIgnoreCase));

            // Snapshot: saves current Evaluator weights as the baseline to beat.
            // Run this BEFORE tuning so you have something to compare against.
            // Usage: SiphoChess.exe --snapshot
            bool snapshotMode = Array.Exists(args, a =>
                a.Equals("--snapshot", StringComparison.OrdinalIgnoreCase));

            // Gauntlet: plays current engine vs saved baseline and prints ELO diff.
            // Usage: SiphoChess.exe --gauntlet
            //        SiphoChess.exe --gauntlet 200       (200 games, default 100)
            //        SiphoChess.exe --gauntlet 200 8     (200 games at depth 8, default 6)
            bool gauntletMode = Array.Exists(args, a =>
                a.Equals("--gauntlet", StringComparison.OrdinalIgnoreCase));

            if (uciMode)
            {
                if (!AttachConsole(-1))
                    AllocConsole();

                Console.OutputEncoding = System.Text.Encoding.UTF8;
                new UCIHandler().Run();
            }
            else if (perftMode)
            {
                if (!AttachConsole(-1))
                    AllocConsole();

                Console.OutputEncoding = System.Text.Encoding.UTF8;

                int maxDepth = 4;
                int perftArgIndex = Array.FindIndex(args, a =>
                    a.Equals("--perft", StringComparison.OrdinalIgnoreCase));
                if (perftArgIndex >= 0 && perftArgIndex + 1 < args.Length
                    && int.TryParse(args[perftArgIndex + 1], out int requestedDepth))
                {
                    maxDepth = requestedDepth;
                }

                bool allPassed = PerftTestSuite.RunAll(maxDepth);
                Environment.Exit(allPassed ? 0 : 1);
            }
            else if (trainMode)
            {
                if (!AttachConsole(-1))
                    AllocConsole();

                Console.OutputEncoding = System.Text.Encoding.UTF8;

                // Parse optional arguments: --train [games] [depth] [outputFile]
                int trainArgIndex = Array.FindIndex(args, a =>
                    a.Equals("--train", StringComparison.OrdinalIgnoreCase));

                int numGames = 1000;
                int searchDepth = 6;
                string outputFile = "training.txt";

                if (trainArgIndex + 1 < args.Length && int.TryParse(args[trainArgIndex + 1], out int g))
                    numGames = g;
                if (trainArgIndex + 2 < args.Length && int.TryParse(args[trainArgIndex + 2], out int d))
                    searchDepth = d;
                if (trainArgIndex + 3 < args.Length && !args[trainArgIndex + 3].StartsWith("--"))
                    outputFile = args[trainArgIndex + 3];

                Console.WriteLine($"SiphoChess Self-Play Training");
                Console.WriteLine($"  Games:  {numGames}");
                Console.WriteLine($"  Depth:  {searchDepth}");
                Console.WriteLine($"  Output: {outputFile}");
                Console.WriteLine();

                SelfPlayRunner.Run(numGames, outputFile, searchDepth);
                Environment.Exit(0);
            }
            else if (tuneMode)
            {
                if (!AttachConsole(-1))
                    AllocConsole();

                Console.OutputEncoding = System.Text.Encoding.UTF8;

                // Parse optional arguments: --tune [inputFile] [outputFile] [maxIterations]
                int tuneArgIndex = Array.FindIndex(args, a =>
                    a.Equals("--tune", StringComparison.OrdinalIgnoreCase));

                string inputFile = "training.txt";
                string outputFile = "tuned_weights.txt";
                int maxIterations = 200;

                if (tuneArgIndex + 1 < args.Length && !args[tuneArgIndex + 1].StartsWith("--"))
                    inputFile = args[tuneArgIndex + 1];
                if (tuneArgIndex + 2 < args.Length && !args[tuneArgIndex + 2].StartsWith("--"))
                    outputFile = args[tuneArgIndex + 2];
                if (tuneArgIndex + 3 < args.Length && int.TryParse(args[tuneArgIndex + 3], out int iters))
                    maxIterations = iters;

                Console.WriteLine($"SiphoChess Texel Tuner");
                Console.WriteLine($"  Input:      {inputFile}");
                Console.WriteLine($"  Output:     {outputFile}");
                Console.WriteLine($"  Max iters:  {maxIterations}");
                Console.WriteLine();

                TexelTuner.Tune(inputFile, outputFile, maxIterations);
                Environment.Exit(0);
            }
            else if (snapshotMode)
            {
                if (!AttachConsole(-1))
                    AllocConsole();

                Console.OutputEncoding = System.Text.Encoding.UTF8;
                Gauntlet.SaveSnapshot();
                Environment.Exit(0);
            }
            else if (gauntletMode)
            {
                if (!AttachConsole(-1))
                    AllocConsole();

                Console.OutputEncoding = System.Text.Encoding.UTF8;

                int gauntletArgIndex = Array.FindIndex(args, a =>
                    a.Equals("--gauntlet", StringComparison.OrdinalIgnoreCase));

                int numGames = 100;
                int depth = 6;

                if (gauntletArgIndex + 1 < args.Length && int.TryParse(args[gauntletArgIndex + 1], out int g))
                    numGames = g;
                if (gauntletArgIndex + 2 < args.Length && int.TryParse(args[gauntletArgIndex + 2], out int d))
                    depth = d;

                Console.WriteLine($"SiphoChess Gauntlet");
                Console.WriteLine($"  Games: {numGames} | Depth: {depth}");
                Console.WriteLine();

                Gauntlet.Run(numGames, depth);
                Environment.Exit(0);
            }
            else
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}