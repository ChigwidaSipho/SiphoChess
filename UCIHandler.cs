using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SiphoChess
{
    /// <summary>
    /// Universal Chess Interface (UCI) handler.
    /// Run this as the entry point when SiphoChess is launched from a GUI or Lichess.
    /// Reads commands from stdin, writes responses to stdout.
    /// </summary>
    public class UCIHandler
    {
        private readonly Board _board = new();
        private readonly MoveGenerator _generator = new();
        private readonly MoveExecutor _executor = new();
        private readonly Search _search = new();

        private CancellationTokenSource _searchCts = new();
        private Task? _searchTask;

        // ─────────────────────────────────────────
        // ENTRY POINT
        // ─────────────────────────────────────────
        public void Run()
        {
            // UCI requires unbuffered stdout
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            string? line;
            while ((line = Console.ReadLine()) != null)
            {
                line = line.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string cmd = parts[0].ToLower();

                switch (cmd)
                {
                    case "uci":         HandleUci();            break;
                    case "isready":     HandleIsReady();        break;
                    case "ucinewgame":  HandleNewGame();        break;
                    case "position":    HandlePosition(parts);  break;
                    case "go":          HandleGo(parts);        break;
                    case "stop":        HandleStop();           break;
                    case "quit":        return;

                    // Optional extras some GUIs send
                    case "setoption":   HandleSetOption(parts); break;
                    case "ponderhit":                           break; // ignore for now
                    case "debug":                               break;
                }
            }
        }

        // ─────────────────────────────────────────
        // UCI — identify the engine
        // ─────────────────────────────────────────
        private void HandleUci()
        {
            Send("id name SiphoChess");
            Send("id author Sipho");

            // Options the GUI can set
            Send("option name MoveTime type spin default 1500 min 100 max 30000");
            Send("option name Skill Level type spin default 10 min 1 max 20");

            Send("uciok");
        }

        // ─────────────────────────────────────────
        // ISREADY — confirm engine is initialised
        // ─────────────────────────────────────────
        private void HandleIsReady()
        {
            Send("readyok");
        }

        // ─────────────────────────────────────────
        // UCINEWGAME — reset everything
        // ─────────────────────────────────────────
        private void HandleNewGame()
        {
            StopSearch();
            _board.SetStartingPosition();
        }

        // ─────────────────────────────────────────
        // POSITION — set up the board
        //
        // Two forms:
        //   position startpos [moves e2e4 e7e5 ...]
        //   position fen <fen> [moves ...]
        // ─────────────────────────────────────────
        private void HandlePosition(string[] parts)
        {
            StopSearch();
            _board.SetStartingPosition();

            int movesIdx = Array.IndexOf(parts, "moves");

            if (parts.Length > 1 && parts[1] == "fen")
            {
                // Collect FEN tokens (up to "moves" or end)
                int fenEnd = movesIdx == -1 ? parts.Length : movesIdx;
                string fen = string.Join(" ", parts[2..fenEnd]);
                FenParser.Load(_board, fen);
            }
            // else startpos — already reset above

            if (movesIdx != -1)
            {
                for (int i = movesIdx + 1; i < parts.Length; i++)
                    ApplyUCIMove(parts[i]);
            }
        }

        // ─────────────────────────────────────────
        // GO — start searching
        //
        // Relevant tokens: movetime, wtime, btime, winc, binc, depth, infinite
        // ─────────────────────────────────────────
        private int _skillLevel = 10;   // 1-20, controls think time scaling
        private int _moveTimeMs = 1500; // fallback if no time info given

        private void HandleGo(string[] parts)
        {
            StopSearch();
            _searchCts = new CancellationTokenSource();

            int timeMs = _moveTimeMs;

            // Parse go parameters
            for (int i = 1; i < parts.Length - 1; i++)
            {
                switch (parts[i].ToLower())
                {
                    case "movetime":
                        if (int.TryParse(parts[i + 1], out int mt)) timeMs = mt;
                        break;

                    case "wtime" when _board.WhiteToMove:
                        if (int.TryParse(parts[i + 1], out int wt))
                            timeMs = CalcTimeFromClock(wt, GetIncrement(parts, "winc"));
                        break;

                    case "btime" when !_board.WhiteToMove:
                        if (int.TryParse(parts[i + 1], out int bt))
                            timeMs = CalcTimeFromClock(bt, GetIncrement(parts, "binc"));
                        break;

                    case "depth":
                        // We use time-based search but respect a hard depth cap
                        // by capping time generously; iterative deepening handles it
                        if (int.TryParse(parts[i + 1], out int d))
                            timeMs = Math.Min(timeMs, d * 500);
                        break;

                    case "infinite":
                        timeMs = 30_000; // cap at 30s for infinite mode
                        break;
                }
            }

            // Scale by skill (1 = 5% of time, 20 = 100%)
            timeMs = (int)(timeMs * (_skillLevel / 20.0));
            timeMs = Math.Max(100, timeMs);

            var token = _searchCts.Token;

            _searchTask = Task.Run(() =>
            {
                var best = _search.FindBestMove(_board, timeMs);

                if (!token.IsCancellationRequested)
                {
                    string moveStr = MoveToUCI(best);
                    Send($"bestmove {moveStr}");
                }
            }, token);
        }

        // ─────────────────────────────────────────
        // STOP — halt search and return best move
        // ─────────────────────────────────────────
        private void HandleStop()
        {
            StopSearch();
        }

        // ─────────────────────────────────────────
        // SETOPTION — GUI configures the engine
        // ─────────────────────────────────────────
        private void HandleSetOption(string[] parts)
        {
            // Format: setoption name <Name> value <Value>
            int nameIdx  = Array.IndexOf(parts, "name");
            int valueIdx = Array.IndexOf(parts, "value");
            if (nameIdx == -1 || valueIdx == -1) return;

            string name  = string.Join(" ", parts[(nameIdx + 1)..valueIdx]).ToLower();
            string value = string.Join(" ", parts[(valueIdx + 1)..]);

            switch (name)
            {
                case "movetime":
                    if (int.TryParse(value, out int mt)) _moveTimeMs = mt;
                    break;

                case "skill level":
                    if (int.TryParse(value, out int sk))
                        _skillLevel = Math.Clamp(sk, 1, 20);
                    break;
            }
        }

        // ─────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────

        private void StopSearch()
        {
            _searchCts.Cancel();
            _searchTask?.Wait(500); // give it half a second to wrap up
            _searchTask = null;
        }

        /// <summary>
        /// Rough time management: use ~4% of remaining clock + increment.
        /// Stays conservative to avoid flagging.
        /// </summary>
        private static int CalcTimeFromClock(int clockMs, int incMs)
        {
            int timeForMove = clockMs / 25 + incMs / 2;
            return Math.Clamp(timeForMove, 100, 10_000);
        }

        private static int GetIncrement(string[] parts, string key)
        {
            int idx = Array.IndexOf(parts, key);
            if (idx == -1 || idx + 1 >= parts.Length) return 0;
            return int.TryParse(parts[idx + 1], out int v) ? v : 0;
        }

        /// <summary>
        /// Applies a UCI move string (e.g. "e2e4", "e7e8q") to the board.
        /// </summary>
        private void ApplyUCIMove(string uci)
        {
            if (uci.Length < 4) return;

            int from = ParseSquare(uci[0], uci[1]);
            int to   = ParseSquare(uci[2], uci[3]);

            PieceType promo = PieceType.None;
            if (uci.Length == 5)
            {
                promo = uci[4] switch
                {
                    'q' => PieceType.Queen,
                    'r' => PieceType.Rook,
                    'b' => PieceType.Bishop,
                    'n' => PieceType.Knight,
                    _   => PieceType.None
                };
            }

            // Find the matching legal move
            var legal = _generator.GenerateLegalMoves(_board);
            foreach (var m in legal)
            {
                if (m.From == from && m.To == to &&
                    (promo == PieceType.None || m.PromotionPiece == promo))
                {
                    _executor.MakeMove(_board, m);
                    return;
                }
            }

            // Should never happen with a well-behaved GUI
            Console.Error.WriteLine($"UCI: illegal move received: {uci}");
        }

        private static int ParseSquare(char file, char rank)
            => (rank - '1') * 8 + (file - 'a');

        private static string MoveToUCI(Move m)
        {
            const string files = "abcdefgh";
            string from  = $"{files[m.From % 8]}{m.From / 8 + 1}";
            string to    = $"{files[m.To   % 8]}{m.To   / 8 + 1}";
            string promo = m.PromotionPiece switch
            {
                PieceType.Queen  => "q",
                PieceType.Rook   => "r",
                PieceType.Bishop => "b",
                PieceType.Knight => "n",
                _                => ""
            };
            return from + to + promo;
        }

        private static void Send(string msg)
        {
            Console.WriteLine(msg);
            Console.Out.Flush();
        }
    }
}
