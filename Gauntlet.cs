using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SiphoChess
{
    /// <summary>
    /// Gauntlet: plays the current engine against a baseline snapshot
    /// and computes ELO difference from the win rate.
    ///
    /// Usage:
    ///   SiphoChess.exe --snapshot                    Save current engine as baseline
    ///   SiphoChess.exe --gauntlet                    100 games at depth 6
    ///   SiphoChess.exe --gauntlet 200 8              200 games at depth 8
    ///
    /// ELO formula: ELO diff = -400 * log10(1/winRate - 1)
    /// A result of +50 ELO means the new engine wins ~57% of games.
    /// A result of +100 ELO means it wins ~64% of games.
    /// </summary>
    public class Gauntlet
    {
        private const string SnapshotFile = "baseline_weights.json";
        private const string EloHistoryFile = "elo_history.txt";

        // ── Save current Evaluator constants as the baseline to beat ──
        public static void SaveSnapshot()
        {
            var snapshot = new EvalSnapshot
            {
                Timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Label = "baseline",

                MgPawn = 82,   EgPawn = 94,
                MgKnight = 337, EgKnight = 281,
                MgBishop = 365, EgBishop = 297,
                MgRook = 477,   EgRook = 512,
                MgQueen = 1025, EgQueen = 936,

                DoubledPawnPenaltyMg = -15, DoubledPawnPenaltyEg = -20,
                IsolatedPawnPenaltyMg = -20, IsolatedPawnPenaltyEg = -10,
                BackwardPawnPenaltyMg = -10, BackwardPawnPenaltyEg = -5,

                PassedPawnMgBase = 15, PassedPawnEgBase = 35,
                ConnectedPasserMg = 20, ConnectedPasserEg = 40,
                BlockedPasserPenaltyMg = -10, BlockedPasserPenaltyEg = -20,
                KingProximityToPasserEg = 5,
                CandidatePasserMg = 8, CandidatePasserEg = 15,

                RookOpenFileMg = 45,     RookOpenFileEg = 20,
                RookSemiOpenFileMg = 20,  RookSemiOpenFileEg = 10,
                RookOnSeventhMg = 30,    RookOnSeventhEg = 50,

                BishopPairMg = 30, BishopPairEg = 55,
                KnightOutpostMg = 30, KnightOutpostEg = 20,
                BishopOutpostMg = 20, BishopOutpostEg = 10,

                HangingPieceMg = 30,      HangingPieceEg = 20,
                PawnAttacksMinorMg = 25,   PawnAttacksMinorEg = 15,
                MinorAttacksRookMg = 20,   MinorAttacksRookEg = 10,
                PieceAttacksQueenMg = 30,  PieceAttacksQueenEg = 20,

                SpaceBonusMg = 2,
                TempoBonusMg = 10, TempoBonusEg = 5,

                KingShieldBonus = 12,
                KingOpenFilePenaltyMg = -40,
                KingSemiOpenFilePenalty = -20,
                KingPawnStormPenalty = -10,
            };

            string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SnapshotFile, json);

            Console.WriteLine($"Baseline snapshot saved to {SnapshotFile}");
            Console.WriteLine($"Timestamp: {snapshot.Timestamp}");
            Console.WriteLine();
            Console.WriteLine("Now tune your engine, update Evaluator.cs, rebuild,");
            Console.WriteLine("then run --gauntlet to measure the ELO gain.");
        }

        // ── Run the gauntlet: current engine vs baseline ──
        public static void Run(int numGames = 100, int depth = 6)
        {
            if (!File.Exists(SnapshotFile))
            {
                Console.WriteLine($"No baseline found ({SnapshotFile}).");
                Console.WriteLine("Run --snapshot first to save your current engine as the baseline.");
                return;
            }

            // Load baseline weights
            string json = File.ReadAllText(SnapshotFile);
            var baseline = JsonSerializer.Deserialize<EvalSnapshot>(json);
            Console.WriteLine($"Loaded baseline from: {baseline.Timestamp}");

            // Build baseline evaluator
            var baselineEval = new TunableEvaluator();
            ApplySnapshot(baselineEval, baseline);

            // Current engine uses the live Evaluator (whatever is compiled in)
            var currentEval = new Evaluator();

            Console.WriteLine();
            Console.WriteLine($"=== GAUNTLET: Current vs Baseline ===");
            Console.WriteLine($"Games: {numGames} | Depth: {depth}");
            Console.WriteLine($"Current engine plays White in odd games, Black in even games.");
            Console.WriteLine();

            int currentWins = 0, baselineWins = 0, draws = 0;

            for (int game = 0; game < numGames; game++)
            {
                // Alternate colours to eliminate colour bias
                bool currentIsWhite = (game % 2 == 0);

                double result = PlayGame(currentEval, baselineEval, currentIsWhite, depth);

                // result is always from current engine's perspective (1=win, 0.5=draw, 0=loss)
                if (result > 0.75)      currentWins++;
                else if (result < 0.25) baselineWins++;
                else                    draws++;

                if ((game + 1) % 10 == 0 || game == numGames - 1)
                {
                    int played = game + 1;
                    double winRate = (currentWins + 0.5 * draws) / played;
                    double elo = ComputeEloDiff(winRate);

                    Console.WriteLine(
                        $"Game {played,4}/{numGames} | " +
                        $"+{currentWins} ={draws} -{baselineWins} | " +
                        $"Score: {winRate * 100:F1}% | " +
                        $"ELO diff: {elo:+0;-0;0}");
                }
            }

            // Final result
            double finalWinRate = (currentWins + 0.5 * draws) / numGames;
            double finalElo = ComputeEloDiff(finalWinRate);
            double errorMargin = EloErrorMargin(numGames, finalWinRate);

            Console.WriteLine();
            Console.WriteLine("══════════════════════════════════════════");
            Console.WriteLine($"  RESULT: Current engine scores {finalWinRate * 100:F1}%");
            Console.WriteLine($"  ELO difference: {finalElo:+0.0;-0.0;0.0} ± {errorMargin:F0}");
            Console.WriteLine("══════════════════════════════════════════");

            if (finalElo > 0)
                Console.WriteLine($"  ✓ Current engine is STRONGER by ~{finalElo:F0} ELO");
            else if (finalElo < -5)
                Console.WriteLine($"  ✗ Current engine is WEAKER — revert your weights!");
            else
                Console.WriteLine($"  ~ Engines are roughly equal (within noise)");

            Console.WriteLine();

            // Append to ELO history log
            AppendEloHistory(finalElo, errorMargin, finalWinRate, numGames, currentWins, draws, baselineWins);
        }

        // ── Play a single game between two evaluators ──
        private static double PlayGame(Evaluator currentEval, TunableEvaluator baselineEval,
                                       bool currentIsWhite, int depth)
        {
            var board = new Board();
            var generator = new MoveGenerator();
            var executor = new MoveExecutor();
            var gameHistory = new List<ulong>();

            var currentSearch  = new Search();
            var baselineSearch = new SearchWithEval(baselineEval);

            currentSearch.SetGameHistory(gameHistory);
            baselineSearch.SetGameHistory(gameHistory);

            int moveCount = 0;

            while (true)
            {
                var legalMoves = generator.GenerateLegalMoves(board);

                if (legalMoves.Count == 0)
                {
                    bool inCheck = generator.IsInCheck(board, board.WhiteToMove);
                    if (!inCheck) return 0.5; // stalemate

                    // Checkmate — side to move lost
                    bool currentLost = (board.WhiteToMove == currentIsWhite);
                    return currentLost ? 0.0 : 1.0;
                }

                if (DrawDetector.IsFiftyMoveRule(board)
                    || DrawDetector.IsInsufficientMaterial(board)
                    || IsThreefoldRepetition(board, gameHistory))
                    return 0.5;

                if (moveCount >= 300) return 0.5;

                bool isCurrentTurn = (board.WhiteToMove == currentIsWhite);

                Move chosen;
                if (isCurrentTurn)
                    chosen = currentSearch.FindBestMoveAtDepth(board, depth, out _);
                else
                    chosen = baselineSearch.FindBestMoveAtDepth(board, depth, out _);

                gameHistory.Add(board.ZobristKey);
                executor.MakeMove(board, chosen);
                moveCount++;
            }
        }

        // ── ELO formula ──
        // ELO diff = -400 * log10(1/score - 1)
        private static double ComputeEloDiff(double score)
        {
            // Clamp to avoid log(0)
            score = Math.Max(0.001, Math.Min(0.999, score));
            return -400.0 * Math.Log10(1.0 / score - 1.0);
        }

        // ── 95% confidence interval on ELO (Elo error margin formula) ──
        private static double EloErrorMargin(int games, double score)
        {
            score = Math.Max(0.001, Math.Min(0.999, score));
            double variance = score * (1 - score) / games;
            double stdDev = Math.Sqrt(variance);
            // Propagate through ELO formula derivative
            double eloStdDev = (400.0 / Math.Log(10)) * stdDev / (score * (1 - score));
            return 1.96 * eloStdDev; // 95% CI
        }

        // ── Apply snapshot weights to a TunableEvaluator ──
        private static void ApplySnapshot(TunableEvaluator eval, EvalSnapshot s)
        {
            eval.SetParam("MgPawn",   s.MgPawn);   eval.SetParam("EgPawn",   s.EgPawn);
            eval.SetParam("MgKnight", s.MgKnight); eval.SetParam("EgKnight", s.EgKnight);
            eval.SetParam("MgBishop", s.MgBishop); eval.SetParam("EgBishop", s.EgBishop);
            eval.SetParam("MgRook",   s.MgRook);   eval.SetParam("EgRook",   s.EgRook);
            eval.SetParam("MgQueen",  s.MgQueen);  eval.SetParam("EgQueen",  s.EgQueen);

            eval.SetParam("DoubledPawnPenaltyMg",  s.DoubledPawnPenaltyMg);
            eval.SetParam("DoubledPawnPenaltyEg",  s.DoubledPawnPenaltyEg);
            eval.SetParam("IsolatedPawnPenaltyMg", s.IsolatedPawnPenaltyMg);
            eval.SetParam("IsolatedPawnPenaltyEg", s.IsolatedPawnPenaltyEg);
            eval.SetParam("BackwardPawnPenaltyMg", s.BackwardPawnPenaltyMg);
            eval.SetParam("BackwardPawnPenaltyEg", s.BackwardPawnPenaltyEg);

            eval.SetParam("PassedPawnMgBase",        s.PassedPawnMgBase);
            eval.SetParam("PassedPawnEgBase",        s.PassedPawnEgBase);
            eval.SetParam("ConnectedPasserMg",       s.ConnectedPasserMg);
            eval.SetParam("ConnectedPasserEg",       s.ConnectedPasserEg);
            eval.SetParam("BlockedPasserPenaltyMg",  s.BlockedPasserPenaltyMg);
            eval.SetParam("BlockedPasserPenaltyEg",  s.BlockedPasserPenaltyEg);
            eval.SetParam("KingProximityToPasserEg", s.KingProximityToPasserEg);
            eval.SetParam("CandidatePasserMg",       s.CandidatePasserMg);
            eval.SetParam("CandidatePasserEg",       s.CandidatePasserEg);

            eval.SetParam("RookOpenFileMg",     s.RookOpenFileMg);
            eval.SetParam("RookOpenFileEg",     s.RookOpenFileEg);
            eval.SetParam("RookSemiOpenFileMg", s.RookSemiOpenFileMg);
            eval.SetParam("RookSemiOpenFileEg", s.RookSemiOpenFileEg);
            eval.SetParam("RookOnSeventhMg",    s.RookOnSeventhMg);
            eval.SetParam("RookOnSeventhEg",    s.RookOnSeventhEg);

            eval.SetParam("BishopPairMg",    s.BishopPairMg);
            eval.SetParam("BishopPairEg",    s.BishopPairEg);
            eval.SetParam("KnightOutpostMg", s.KnightOutpostMg);
            eval.SetParam("KnightOutpostEg", s.KnightOutpostEg);
            eval.SetParam("BishopOutpostMg", s.BishopOutpostMg);
            eval.SetParam("BishopOutpostEg", s.BishopOutpostEg);

            eval.SetParam("HangingPieceMg",      s.HangingPieceMg);
            eval.SetParam("HangingPieceEg",      s.HangingPieceEg);
            eval.SetParam("PawnAttacksMinorMg",  s.PawnAttacksMinorMg);
            eval.SetParam("PawnAttacksMinorEg",  s.PawnAttacksMinorEg);
            eval.SetParam("MinorAttacksRookMg",  s.MinorAttacksRookMg);
            eval.SetParam("MinorAttacksRookEg",  s.MinorAttacksRookEg);
            eval.SetParam("PieceAttacksQueenMg", s.PieceAttacksQueenMg);
            eval.SetParam("PieceAttacksQueenEg", s.PieceAttacksQueenEg);

            eval.SetParam("SpaceBonusMg",           s.SpaceBonusMg);
            eval.SetParam("TempoBonusMg",           s.TempoBonusMg);
            eval.SetParam("TempoBonusEg",           s.TempoBonusEg);
            eval.SetParam("KingShieldBonus",         s.KingShieldBonus);
            eval.SetParam("KingOpenFilePenaltyMg",   s.KingOpenFilePenaltyMg);
            eval.SetParam("KingSemiOpenFilePenalty",  s.KingSemiOpenFilePenalty);
            eval.SetParam("KingPawnStormPenalty",     s.KingPawnStormPenalty);
        }

        private static void AppendEloHistory(double elo, double margin, double score,
                                             int games, int wins, int draws, int losses)
        {
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm} | " +
                          $"ELO: {elo:+0.0;-0.0;0.0} ±{margin:F0} | " +
                          $"Score: {score * 100:F1}% | " +
                          $"W{wins}/D{draws}/L{losses} ({games} games)";

            File.AppendAllText(EloHistoryFile, line + Environment.NewLine);
            Console.WriteLine($"Result appended to {EloHistoryFile}");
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

    // ── Lightweight search that uses a TunableEvaluator instead of Evaluator ──
    // Mirrors Search.cs but plugs in a different evaluator for the baseline.
    public class SearchWithEval
    {
        private readonly MoveGenerator _generator = new();
        private readonly MoveExecutor _executor = new();
        private readonly TunableEvaluator _evaluator;
        private readonly TranspositionTable _tt = new();

        private readonly List<ulong> _gameHistory = new();
        private readonly List<ulong> _searchPath  = new();
        private readonly Move[] _moveStack = new Move[128];

        private const int Infinity  = 999_999;
        private const int MateScore = 900_000;
        private const int DrawScore = 0;

        private static readonly int[] PieceValue = { 0, 100, 320, 330, 500, 900, 20_000 };

        public SearchWithEval(TunableEvaluator evaluator)
        {
            _evaluator = evaluator;
        }

        public void SetGameHistory(IReadOnlyList<ulong> history)
        {
            _gameHistory.Clear();
            _gameHistory.AddRange(history);
        }

        public Move FindBestMoveAtDepth(Board board, int depth, out int score)
        {
            _searchPath.Clear();
            _tt.NewSearch();

            var moves = _generator.GenerateLegalMoves(board);
            if (moves.Count == 0) { score = 0; return default; }

            OrderMoves(moves, board);

            Move bestMove = moves[0];
            int bestScore = -Infinity;
            int alpha = -Infinity, beta = Infinity;

            foreach (var move in moves)
            {
                var info = _executor.MakeMove(board, move);
                _searchPath.Add(board.ZobristKey);

                int s = IsDraw(board) ? DrawScore
                      : -AlphaBeta(board, depth - 1, -beta, -alpha, 1);

                _searchPath.RemoveAt(_searchPath.Count - 1);
                _executor.UnmakeMove(board, move, info);

                if (s > bestScore) { bestScore = s; bestMove = move; }
                if (s > alpha) alpha = s;
                if (s >= beta) break;
            }

            score = bestScore;
            return bestMove;
        }

        private int AlphaBeta(Board board, int depth, int alpha, int beta, int ply)
        {
            if (depth <= 0) return _evaluator.Evaluate(board);

            var moves = _generator.GenerateLegalMoves(board);
            if (moves.Count == 0)
            {
                bool inCheck = _generator.IsInCheck(board, board.WhiteToMove);
                return inCheck ? -MateScore + ply : DrawScore;
            }

            OrderMoves(moves, board);

            foreach (var move in moves)
            {
                var info = _executor.MakeMove(board, move);
                _searchPath.Add(board.ZobristKey);

                int score = IsDraw(board) ? DrawScore
                           : -AlphaBeta(board, depth - 1, -beta, -alpha, ply + 1);

                _searchPath.RemoveAt(_searchPath.Count - 1);
                _executor.UnmakeMove(board, move, info);

                if (score >= beta) return beta;
                if (score > alpha) alpha = score;
            }

            return alpha;
        }

        private void OrderMoves(List<Move> moves, Board board)
        {
            // Simple MVV-LVA ordering for the baseline search
            moves.Sort((a, b) =>
            {
                int scoreA = a.IsCapture ? GetVictimValue(board, a.To) * 10 - PieceValue[(int)a.Piece] : 0;
                int scoreB = b.IsCapture ? GetVictimValue(board, b.To) * 10 - PieceValue[(int)b.Piece] : 0;
                return scoreB - scoreA;
            });
        }

        private int GetVictimValue(Board board, int sq)
        {
            ulong bit = 1UL << sq;
            if (((board.WhitePawns   | board.BlackPawns)   & bit) != 0) return PieceValue[1];
            if (((board.WhiteKnights | board.BlackKnights) & bit) != 0) return PieceValue[2];
            if (((board.WhiteBishops | board.BlackBishops) & bit) != 0) return PieceValue[3];
            if (((board.WhiteRooks   | board.BlackRooks)   & bit) != 0) return PieceValue[4];
            if (((board.WhiteQueens  | board.BlackQueens)  & bit) != 0) return PieceValue[5];
            return 0;
        }

        private bool IsDraw(Board board)
        {
            if (DrawDetector.IsFiftyMoveRule(board)) return true;
            if (DrawDetector.IsInsufficientMaterial(board)) return true;
            ulong key = board.ZobristKey;
            int count = 0;
            foreach (var h in _gameHistory) if (h == key && ++count >= 2) return true;
            foreach (var h in _searchPath)  if (h == key && ++count >= 2) return true;
            return false;
        }
    }

    // ── Snapshot of evaluation weights ──
    public class EvalSnapshot
    {
        public string Timestamp { get; set; }
        public string Label     { get; set; }

        public int MgPawn { get; set; }   public int EgPawn { get; set; }
        public int MgKnight { get; set; } public int EgKnight { get; set; }
        public int MgBishop { get; set; } public int EgBishop { get; set; }
        public int MgRook { get; set; }   public int EgRook { get; set; }
        public int MgQueen { get; set; }  public int EgQueen { get; set; }

        public int DoubledPawnPenaltyMg { get; set; }  public int DoubledPawnPenaltyEg { get; set; }
        public int IsolatedPawnPenaltyMg { get; set; } public int IsolatedPawnPenaltyEg { get; set; }
        public int BackwardPawnPenaltyMg { get; set; } public int BackwardPawnPenaltyEg { get; set; }

        public int PassedPawnMgBase { get; set; }       public int PassedPawnEgBase { get; set; }
        public int ConnectedPasserMg { get; set; }      public int ConnectedPasserEg { get; set; }
        public int BlockedPasserPenaltyMg { get; set; } public int BlockedPasserPenaltyEg { get; set; }
        public int KingProximityToPasserEg { get; set; }
        public int CandidatePasserMg { get; set; }      public int CandidatePasserEg { get; set; }

        public int RookOpenFileMg { get; set; }     public int RookOpenFileEg { get; set; }
        public int RookSemiOpenFileMg { get; set; } public int RookSemiOpenFileEg { get; set; }
        public int RookOnSeventhMg { get; set; }    public int RookOnSeventhEg { get; set; }

        public int BishopPairMg { get; set; }    public int BishopPairEg { get; set; }
        public int KnightOutpostMg { get; set; } public int KnightOutpostEg { get; set; }
        public int BishopOutpostMg { get; set; } public int BishopOutpostEg { get; set; }

        public int HangingPieceMg { get; set; }      public int HangingPieceEg { get; set; }
        public int PawnAttacksMinorMg { get; set; }  public int PawnAttacksMinorEg { get; set; }
        public int MinorAttacksRookMg { get; set; }  public int MinorAttacksRookEg { get; set; }
        public int PieceAttacksQueenMg { get; set; } public int PieceAttacksQueenEg { get; set; }

        public int SpaceBonusMg { get; set; }
        public int TempoBonusMg { get; set; }          public int TempoBonusEg { get; set; }
        public int KingShieldBonus { get; set; }
        public int KingOpenFilePenaltyMg { get; set; }
        public int KingSemiOpenFilePenalty { get; set; }
        public int KingPawnStormPenalty { get; set; }
    }
}
