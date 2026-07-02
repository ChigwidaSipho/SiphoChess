using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SiphoChess
{
    public class Search
    {
        // ─────────────────────────────────────────
        // GAME HISTORY
        // ─────────────────────────────────────────
        private readonly List<string> _moveHistory = new();
        private readonly List<ulong> _gameHistory = new();
        private readonly List<ulong> _searchPath = new();

        // ─────────────────────────────────────────
        // CORE ENGINE COMPONENTS
        // ─────────────────────────────────────────
        private readonly MoveGenerator _generator = new();
        private readonly MoveExecutor _executor = new();
        private readonly Evaluator _evaluator = new();
        private readonly TranspositionTable _tt = new();

        // ─────────────────────────────────────────
        // SEARCH CONSTANTS
        // ─────────────────────────────────────────
        private const int Infinity = 999_999;
        private const int MateScore = 900_000;
        private const int DrawScore = 0;

        private static readonly int[] RfpMargin = { 0, 80, 170, 270, 380, 500, 620 };
        private static readonly int[] RazorMargin = { 0, 320, 380, 440 };
        private static readonly int[] FutilityMargin = { 0, 100, 175, 300, 500, 700 };
        private static readonly int[] PieceValue = { 0, 100, 320, 330, 500, 900, 20_000 };

        // LMR table [depth][moveIndex]
        private static readonly int[,] LmrTable = BuildLmrTable();

        // ─────────────────────────────────────────
        // HEURISTICS
        // ─────────────────────────────────────────
        private readonly Move[,] _killers = new Move[128, 2];
        private readonly int[,,] _history = new int[2, 64, 64];
        private readonly int[,,] _captureHistory = new int[7, 7, 64];
        private readonly Move[,] _countermove = new Move[64, 64];

        // Continuation history [side][piece, to]
        private readonly int[][,] _contHist1 = { new int[7, 64], new int[7, 64] };
        private readonly int[][,] _contHist2 = { new int[7, 64], new int[7, 64] };

        // Per-search state
        private int _nodes;
        private Stopwatch _timer;
        private int _timeLimitMs;
        private bool _abort;

        // Move/piece stack for continuation history context
        private readonly Move[] _moveStack = new Move[128];
        private readonly PieceType[] _pieceStack = new PieceType[128];

        // ─────────────────────────────────────────
        // LMR TABLE
        // ─────────────────────────────────────────
        private static int[,] BuildLmrTable()
        {
            var t = new int[64, 64];
            for (int d = 1; d < 64; d++)
                for (int m = 1; m < 64; m++)
                    t[d, m] = Math.Max(1, (int)(0.75 + Math.Log(d) * Math.Log(m) / 2.25));
            return t;
        }

        // ─────────────────────────────────────────
        // RESET
        // ─────────────────────────────────────────
        public void Reset()
        {
            _moveHistory.Clear();
            _gameHistory.Clear();
            _tt.Clear();
            Array.Clear(_killers, 0, _killers.Length);
            Array.Clear(_history, 0, _history.Length);
            Array.Clear(_captureHistory, 0, _captureHistory.Length);
            Array.Clear(_countermove, 0, _countermove.Length);
            foreach (var t in _contHist1) Array.Clear(t, 0, t.Length);
            foreach (var t in _contHist2) Array.Clear(t, 0, t.Length);
        }

        public void RecordOpponentMove(Move move)
            => _moveHistory.Add(MoveToString(move));

        public void SetGameHistory(IReadOnlyList<ulong> positionHistory)
        {
            _gameHistory.Clear();
            _gameHistory.AddRange(positionHistory);
        }

        // ─────────────────────────────────────────
        // MAIN ENTRY
        // ─────────────────────────────────────────
        public Move FindBestMove(Board board, int timeLimitMs = 2000)
        {
            _timeLimitMs = timeLimitMs;
            _timer = Stopwatch.StartNew();
            _nodes = 0;
            _abort = false;

            _searchPath.Clear();
            Array.Clear(_moveStack, 0, _moveStack.Length);
            Array.Clear(_pieceStack, 0, _pieceStack.Length);

            AgeHeuristics();
            _tt.NewSearch();

            // ── Opening Book ──
            string historyKey = string.Join(" ", _moveHistory);
            if (OpeningBook.TryGetMove(historyKey, out string bookMove))
            {
                var legal = _generator.GenerateLegalMoves(board);
                foreach (var m in legal)
                    if (MoveToString(m) == bookMove)
                    {
                        _moveHistory.Add(bookMove);
                        return m;
                    }
            }

            Move bestMove = default;
            int bestScore = -Infinity;

            int aspirationDelta = 25;
            int alpha = -Infinity;
            int beta = Infinity;

            for (int depth = 1; depth <= 64; depth++)
            {
                if (_timer.ElapsedMilliseconds > _timeLimitMs / 2)
                    break;

                if (depth >= 5 && Math.Abs(bestScore) < MateScore - 1000)
                {
                    alpha = bestScore - aspirationDelta;
                    beta = bestScore + aspirationDelta;
                }
                else
                {
                    alpha = -Infinity;
                    beta = Infinity;
                }

                int score;
                Move move;
                int widening = 0;

                while (true)
                {
                    (move, score) = SearchRoot(board, depth, alpha, beta);

                    if (_abort) break;

                    if (score <= alpha)
                    {
                        beta = (alpha + beta) / 2;
                        alpha = Math.Max(-Infinity, alpha - aspirationDelta * (1 << widening));
                        widening++;
                    }
                    else if (score >= beta)
                    {
                        beta = Math.Min(Infinity, beta + aspirationDelta * (1 << widening));
                        widening++;
                    }
                    else break;

                    if (widening >= 4) { alpha = -Infinity; beta = Infinity; }
                }

                if (!_abort)
                {
                    bestMove = move;
                    bestScore = score;
                    aspirationDelta = 25;
                }

                Console.WriteLine(
                    $"depth {depth,2} | score {bestScore,7} | nodes {_nodes,9} | " +
                    $"time {_timer.ElapsedMilliseconds}ms | best {MoveToString(bestMove)}");

                if (Math.Abs(bestScore) > MateScore - 100) break;
            }

            _moveHistory.Add(MoveToString(bestMove));
            return bestMove;
        }

        // ─────────────────────────────────────────
        // ROOT SEARCH
        // ─────────────────────────────────────────
        private (Move move, int score) SearchRoot(Board board, int depth, int alpha, int beta)
        {
            var moves = _generator.GenerateLegalMoves(board);
            if (moves.Count == 0) return (default, 0);

            _tt.TryGetMove(board.ZobristKey, out Move ttMove);
            OrderMoves(moves, board, depth, default, ttMove, 0);

            Move bestMove = moves[0];
            int bestScore = -Infinity;

            for (int i = 0; i < moves.Count; i++)
            {
                var move = moves[i];
                var info = _executor.MakeMove(board, move);
                _nodes++;
                _searchPath.Add(board.ZobristKey);
                _moveStack[0] = move;
                _pieceStack[0] = move.Piece;

                int score;
                if (IsDraw(board))
                {
                    score = DrawScore;
                }
                else if (i == 0)
                {
                    score = -AlphaBeta(board, depth - 1, -beta, -alpha, false, move, 1);
                }
                else
                {
                    score = -AlphaBeta(board, depth - 1, -alpha - 1, -alpha, false, move, 1);
                    if (score > alpha && score < beta)
                        score = -AlphaBeta(board, depth - 1, -beta, -alpha, false, move, 1);
                }

                _searchPath.RemoveAt(_searchPath.Count - 1);
                _executor.UnmakeMove(board, move, info);

                if (_abort) return (bestMove, bestScore);

                if (score > bestScore) { bestScore = score; bestMove = move; }
                if (score > alpha) alpha = score;
                if (score >= beta) break;
            }

            _tt.Store(board.ZobristKey, depth, bestScore,
                bestScore >= beta ? TTFlag.LowerBound : TTFlag.Exact, bestMove);

            return (bestMove, bestScore);
        }

        // ─────────────────────────────────────────
        // ALPHA BETA
        // ─────────────────────────────────────────
        private int AlphaBeta(Board board, int depth, int alpha, int beta,
                               bool nullMoveAllowed, Move prevMove, int ply)
        {
            if ((_nodes & 2047) == 0 && _timer.ElapsedMilliseconds >= _timeLimitMs)
            {
                _abort = true;
                return 0;
            }

            bool pvNode = beta - alpha > 1;
            ulong hash = board.ZobristKey;

            // ── Mate Distance Pruning ──
            {
                int mateAlpha = -MateScore + ply;
                int mateBeta = MateScore - ply;
                if (alpha < mateAlpha) alpha = mateAlpha;
                if (beta > mateBeta) beta = mateBeta;
                if (alpha >= beta) return alpha;
            }

            // ── TT Probe ──
            _tt.TryGetMove(hash, out Move ttMove);
            if (!pvNode && _tt.TryGet(hash, depth, alpha, beta, out int ttScore, out _))
                return ttScore;

            // ── In-Check Detection ──
            bool inCheck = _generator.IsInCheck(board, board.WhiteToMove);

            // ── Check Extension ──
            if (inCheck) depth++;

            // ── Terminal / Quiescence ──
            if (depth <= 0)
                return Quiescence(board, alpha, beta, ply);

            int staticEval = _evaluator.Evaluate(board);

            // ── Reverse Futility Pruning ──
            if (!pvNode && !inCheck && depth <= 6
                && staticEval - RfpMargin[depth] >= beta
                && Math.Abs(beta) < MateScore - 1000)
                return staticEval - RfpMargin[depth];

            // ── Null Move Pruning ──
            if (nullMoveAllowed && !inCheck && !pvNode && depth >= 3
                && staticEval >= beta
                && HasNonPawnMaterial(board, board.WhiteToMove))
            {
                int R = 3 + depth / 4 + Math.Min((staticEval - beta) / 200, 3);
                R = Math.Min(R, depth);

                var nullInfo = _executor.MakeNullMove(board);
                int nullScore = -AlphaBeta(board, depth - R - 1, -beta, -beta + 1, false, default, ply + 1);
                _executor.UnmakeNullMove(board, nullInfo);

                if (_abort) return 0;

                if (nullScore >= beta)
                {
                    if (depth > 10)
                    {
                        int verifyScore = AlphaBeta(board, depth - R - 1, beta - 1, beta, false, prevMove, ply);
                        if (verifyScore < beta) goto SkipNullCutoff;
                    }
                    return Math.Min(nullScore, MateScore - 1);
                }
            }

        SkipNullCutoff:

            // ── Razoring ──
            if (!pvNode && !inCheck && depth <= 3
                && staticEval + RazorMargin[depth] < alpha)
            {
                int qScore = Quiescence(board, alpha, beta, ply);
                if (qScore < alpha) return qScore;
            }

            // ── Internal Iterative Reduction ──
            if (ttMove.From == ttMove.To && depth >= 4 && pvNode)
                depth--;

            // ── Move Generation ──
            var moves = _generator.GenerateLegalMoves(board);

            if (moves.Count == 0)
                return inCheck ? -MateScore + ply : DrawScore;

            OrderMoves(moves, board, depth, prevMove, ttMove, ply);

            int bestScore2 = -Infinity;
            Move bestMove2 = default;
            int movesSearched = 0;

            for (int i = 0; i < moves.Count; i++)
            {
                var move = moves[i];
                bool isCapture = move.IsCapture;
                bool isPromo = move.PromotionPiece != PieceType.None;
                bool quiet = !isCapture && !isPromo;

                // ── Singular Extension ──
                bool singular = false;
                if (!pvNode
                    && depth >= 8
                    && move.From == ttMove.From
                    && move.To == ttMove.To
                    && ttMove.From != ttMove.To
                    && _tt.TryGetScore(hash, depth - 3, out int storedScore)
                    && Math.Abs(storedScore) < MateScore - 1000
                    && _tt.TryGetBound(hash, out TTFlag ttBound)
                    && ttBound != TTFlag.UpperBound)
                {
                    int singularBeta = storedScore - depth * 2;
                    int singularDepth = (depth - 1) / 2;

                    int singularScore = AlphaBetaSingular(board, singularDepth,
                                            singularBeta - 1, singularBeta,
                                            prevMove, ply, move);

                    if (!_abort && singularScore < singularBeta)
                    {
                        singular = true;
                        if (!pvNode && singularScore < singularBeta - 20)
                            depth++;   // Double extension
                    }
                }

                // ── Futility Pruning ──
                if (!pvNode && !inCheck && quiet && depth <= 5 && movesSearched > 0)
                {
                    int futility = depth < FutilityMargin.Length ? FutilityMargin[depth] : 700;
                    if (staticEval + futility <= alpha) continue;
                }

                // ── Late Move Pruning ──
                if (!pvNode && !inCheck && quiet && depth <= 4
                    && movesSearched >= 6 + depth * depth)
                    continue;

                // ── SEE Pruning (Captures) ──
                if (!pvNode && isCapture && depth <= 8 && movesSearched > 0
                    && SEE(board, move) < -20 * depth * depth)
                    continue;

                // ── SEE Pruning (Quiets) ──
                if (!pvNode && quiet && depth <= 6 && movesSearched > 0
                    && SEE(board, move) < -70 * depth)
                    continue;

                var info = _executor.MakeMove(board, move);
                _nodes++;
                _searchPath.Add(board.ZobristKey);
                _moveStack[ply] = move;
                _pieceStack[ply] = move.Piece;

                int score;

                if (IsDraw(board))
                {
                    score = DrawScore;
                }
                else
                {
                    int extension = singular ? 1 : 0;

                    bool doLMR = !inCheck && quiet && movesSearched >= 3 && depth >= 3 && !singular;

                    if (doLMR)
                    {
                        int d = Math.Min(63, depth);
                        int m = Math.Min(63, movesSearched);
                        int R = LmrTable[d, m];

                        if (pvNode) R--;
                        if (IsKiller(move, depth)) R--;

                        int hist = GetHistoryScore(move, board.WhiteToMove);
                        if (hist < -2000) R++;
                        if (hist > 2000) R--;

                        R = Math.Max(1, Math.Min(R, depth - 2));

                        score = -AlphaBeta(board, depth - 1 - R + extension, -alpha - 1, -alpha, true, move, ply + 1);

                        if (score > alpha && R > 1)
                            score = -AlphaBeta(board, depth - 1 + extension, -alpha - 1, -alpha, true, move, ply + 1);

                        if (score > alpha && score < beta)
                            score = -AlphaBeta(board, depth - 1 + extension, -beta, -alpha, true, move, ply + 1);
                    }
                    else if (movesSearched > 0)
                    {
                        score = -AlphaBeta(board, depth - 1 + extension, -alpha - 1, -alpha, true, move, ply + 1);
                        if (score > alpha && score < beta)
                            score = -AlphaBeta(board, depth - 1 + extension, -beta, -alpha, true, move, ply + 1);
                    }
                    else
                    {
                        score = -AlphaBeta(board, depth - 1 + extension, -beta, -alpha, true, move, ply + 1);
                    }
                }

                _searchPath.RemoveAt(_searchPath.Count - 1);
                _executor.UnmakeMove(board, move, info);

                if (_abort) return 0;

                movesSearched++;

                if (score > bestScore2) { bestScore2 = score; bestMove2 = move; }
                if (score > alpha) alpha = score;

                if (score >= beta)
                {
                    if (quiet)
                    {
                        StoreKiller(move, depth);
                        UpdateHistory(move, depth, board, ply);
                        StoreCountermove(prevMove, move);
                    }
                    else
                    {
                        UpdateCaptureHistory(move, depth);
                    }

                    _tt.Store(hash, depth, beta, TTFlag.LowerBound, move);
                    return beta;
                }
            }

            TTFlag flag = bestScore2 <= alpha ? TTFlag.UpperBound : TTFlag.Exact;
            _tt.Store(hash, depth, bestScore2, flag, bestMove2);
            return bestScore2;
        }

        // ─────────────────────────────────────────
        // SINGULAR HELPER
        // ─────────────────────────────────────────
        private int AlphaBetaSingular(Board board, int depth, int alpha, int beta,
                                      Move prevMove, int ply, Move excludedMove)
        {
            var moves = _generator.GenerateLegalMoves(board);
            if (moves.Count == 0) return 0;

            _tt.TryGetMove(board.ZobristKey, out Move ttMove);
            OrderMoves(moves, board, depth, prevMove, ttMove, ply);

            int bestScore = -Infinity;

            foreach (var move in moves)
            {
                if (move.From == excludedMove.From
                    && move.To == excludedMove.To
                    && move.PromotionPiece == excludedMove.PromotionPiece)
                    continue;

                var info = _executor.MakeMove(board, move);
                _nodes++;
                _searchPath.Add(board.ZobristKey);

                int score = IsDraw(board)
                    ? DrawScore
                    : -AlphaBeta(board, depth - 1, -beta, -alpha, true, move, ply + 1);

                _searchPath.RemoveAt(_searchPath.Count - 1);
                _executor.UnmakeMove(board, move, info);

                if (_abort) return 0;
                if (score > bestScore) bestScore = score;
                if (score >= beta) return beta;
                if (score > alpha) alpha = score;
            }

            return bestScore;
        }

        // ─────────────────────────────────────────
        // QUIESCENCE
        // ─────────────────────────────────────────
        private int Quiescence(Board board, int alpha, int beta, int ply)
        {
            {
                int mateAlpha = -MateScore + ply;
                int mateBeta = MateScore - ply;
                if (alpha < mateAlpha) alpha = mateAlpha;
                if (beta > mateBeta) beta = mateBeta;
                if (alpha >= beta) return alpha;
            }

            int standPat = _evaluator.Evaluate(board);
            if (standPat >= beta) return beta;
            if (standPat + 975 < alpha) return alpha; // Delta pruning
            if (standPat > alpha) alpha = standPat;

            var moves = _generator.GenerateLegalMoves(board);

            var captures = new List<(Move m, int see)>(moves.Count);
            foreach (var move in moves)
            {
                if (!move.IsCapture && move.PromotionPiece == PieceType.None) continue;
                int see = SEE(board, move);
                if (see >= -100) captures.Add((move, see));
            }

            captures.Sort((a, b) => b.see - a.see);

            foreach (var (move, _) in captures)
            {
                var info = _executor.MakeMove(board, move);
                _nodes++;
                _searchPath.Add(board.ZobristKey);

                int score = IsDraw(board)
                    ? DrawScore
                    : -Quiescence(board, -beta, -alpha, ply + 1);

                _searchPath.RemoveAt(_searchPath.Count - 1);
                _executor.UnmakeMove(board, move, info);

                if (score >= beta) return beta;
                if (score > alpha) alpha = score;
            }

            return alpha;
        }

        // ─────────────────────────────────────────
        // SEE — iterative cheapest attacker
        // ─────────────────────────────────────────
        private int SEE(Board board, Move move)
        {
            int to = move.To;
            int value = GetPieceValueOnSquare(board, to);

            if (move.PromotionPiece != PieceType.None)
                value += PieceValue[(int)move.PromotionPiece] - PieceValue[(int)PieceType.Pawn];

            value -= PieceValue[(int)move.Piece];

            if (value < 0) return value;

            int lowestAttacker = GetLowestAttackerValue(board, to, !board.WhiteToMove);
            if (lowestAttacker == 0) return value;

            return Math.Max(0, value - lowestAttacker);
        }

        private int GetLowestAttackerValue(Board board, int sq, bool white)
        {
            ulong pawns = white ? board.WhitePawns : board.BlackPawns;
            ulong knights = white ? board.WhiteKnights : board.BlackKnights;
            ulong bishops = white ? board.WhiteBishops : board.BlackBishops;
            ulong rooks = white ? board.WhiteRooks : board.BlackRooks;
            ulong queens = white ? board.WhiteQueens : board.BlackQueens;
            ulong kings = white ? board.WhiteKing : board.BlackKing;

            ulong sqBit = 1UL << sq;
            ulong pawnAtks = white
                ? ((sqBit >> 7) & ~0x0101010101010101UL) | ((sqBit >> 9) & ~0x8080808080808080UL)
                : ((sqBit << 9) & ~0x0101010101010101UL) | ((sqBit << 7) & ~0x8080808080808080UL);

            if ((pawns & pawnAtks) != 0) return PieceValue[(int)PieceType.Pawn];
            if ((knights & KnightAttackMask(sq)) != 0) return PieceValue[(int)PieceType.Knight];

            ulong occ = board.AllPieces;
            ulong bishopRay = BishopRayAttacks(sq, occ);
            ulong rookRay = RookRayAttacks(sq, occ);

            if ((bishops & bishopRay) != 0) return PieceValue[(int)PieceType.Bishop];
            if ((rooks & rookRay) != 0) return PieceValue[(int)PieceType.Rook];
            if ((queens & (bishopRay | rookRay)) != 0) return PieceValue[(int)PieceType.Queen];
            if ((kings & KingAttackMask(sq)) != 0) return PieceValue[(int)PieceType.King];

            return 0;
        }

        private static ulong KnightAttackMask(int sq)
        {
            ulong b = 1UL << sq;
            ulong l1 = (b >> 1) & 0x7f7f7f7f7f7f7f7fUL;
            ulong l2 = (b >> 2) & 0x3f3f3f3f3f3f3f3fUL;
            ulong r1 = (b << 1) & 0xfefefefefefefefeUL;
            ulong r2 = (b << 2) & 0xfcfcfcfcfcfcfcfcUL;
            return ((l1 | r1) << 16) | ((l1 | r1) >> 16) | ((l2 | r2) << 8) | ((l2 | r2) >> 8);
        }

        private static ulong KingAttackMask(int sq)
        {
            ulong b = 1UL << sq;
            ulong zone = ((b >> 1) & 0x7f7f7f7f7f7f7f7fUL)
                       | ((b << 1) & 0xfefefefefefefefeUL);
            zone |= b;
            return ((zone >> 8) | (zone << 8)) & ~b;
        }

        private static ulong BishopRayAttacks(int sq, ulong occupied)
        {
            ulong attacks = 0;
            int[] dirs = { 9, 7, -9, -7 };
            foreach (int dir in dirs)
            {
                int s = sq + dir;
                while (s >= 0 && s < 64 && Math.Abs((s % 8) - ((s - dir) % 8)) == 1)
                {
                    attacks |= 1UL << s;
                    if ((occupied & (1UL << s)) != 0) break;
                    s += dir;
                }
            }
            return attacks;
        }

        private static ulong RookRayAttacks(int sq, ulong occupied)
        {
            ulong attacks = 0;
            int[] dirs = { 8, -8, 1, -1 };
            foreach (int dir in dirs)
            {
                int s = sq + dir;
                while (s >= 0 && s < 64)
                {
                    if (dir == 1 && s % 8 == 0) break;
                    if (dir == -1 && s % 8 == 7) break;
                    attacks |= 1UL << s;
                    if ((occupied & (1UL << s)) != 0) break;
                    s += dir;
                }
            }
            return attacks;
        }

        // ─────────────────────────────────────────
        // DRAW DETECTION
        // ─────────────────────────────────────────
        private bool IsDraw(Board board)
        {
            if (DrawDetector.IsFiftyMoveRule(board)) return true;
            if (DrawDetector.IsInsufficientMaterial(board)) return true;

            ulong target = board.ZobristKey;
            int count = 0;

            for (int i = 0; i < _gameHistory.Count; i++)
                if (_gameHistory[i] == target) count++;

            for (int i = 0; i < _searchPath.Count; i++)
                if (_searchPath[i] == target) count++;

            return count >= 3;
        }

        // ─────────────────────────────────────────
        // MOVE ORDERING
        // ─────────────────────────────────────────
        private void OrderMoves(List<Move> moves, Board board, int depth,
                                Move prevMove, Move ttMove, int ply)
        {
            var scores = new int[moves.Count];
            for (int i = 0; i < moves.Count; i++)
                scores[i] = ScoreMove(moves[i], board, depth, prevMove, ttMove, ply);

            // Insertion sort — fast for typical list sizes (< 60 moves)
            for (int i = 1; i < moves.Count; i++)
            {
                var m = moves[i];
                int s = scores[i];
                int j = i - 1;
                while (j >= 0 && scores[j] < s)
                {
                    moves[j + 1] = moves[j];
                    scores[j + 1] = scores[j];
                    j--;
                }
                moves[j + 1] = m;
                scores[j + 1] = s;
            }
        }

        private int ScoreMove(Move move, Board board, int depth,
                              Move prevMove, Move ttMove, int ply)
        {
            // TT move first
            if (move.From == ttMove.From && move.To == ttMove.To
                && ttMove.From != ttMove.To
                && move.PromotionPiece == ttMove.PromotionPiece)
                return 2_000_000;

            int score = 0;

            if (move.IsCapture)
            {
                int attacker = PieceValue[(int)move.Piece];
                int victim = GetPieceValueOnSquare(board, move.To);
                int see = SEE(board, move);

                score += see >= 0
                    ? 1_000_000 + victim * 10 - attacker
                    : 500_000 + victim * 10 - attacker;

                int capturedIdx = GetPieceTypeIndex(board, move.To);
                if (capturedIdx >= 0)
                    score += _captureHistory[(int)move.Piece, capturedIdx, move.To];
            }
            else if (move.PromotionPiece != PieceType.None)
            {
                score += 900_000 + PieceValue[(int)move.PromotionPiece];
            }
            else
            {
                if (depth < 128)
                {
                    if (_killers[depth, 0].From == move.From && _killers[depth, 0].To == move.To)
                        score += 80_000;
                    else if (_killers[depth, 1].From == move.From && _killers[depth, 1].To == move.To)
                        score += 70_000;
                }

                if (prevMove.From != prevMove.To)
                {
                    var cm = _countermove[prevMove.From, prevMove.To];
                    if (cm.From == move.From && cm.To == move.To)
                        score += 60_000;
                }

                int side = board.WhiteToMove ? 0 : 1;
                score += _history[side, move.From, move.To];

                if (ply >= 1 && _moveStack[ply - 1].From != _moveStack[ply - 1].To)
                    score += _contHist1[side][(int)move.Piece, move.To];

                if (ply >= 2 && _moveStack[ply - 2].From != _moveStack[ply - 2].To)
                    score += _contHist2[side][(int)move.Piece, move.To];
            }

            return score;
        }

        private int GetHistoryScore(Move move, bool white)
            => _history[white ? 0 : 1, move.From, move.To];

        private bool IsKiller(Move move, int depth)
        {
            if (depth >= 128) return false;
            return (_killers[depth, 0].From == move.From && _killers[depth, 0].To == move.To)
                || (_killers[depth, 1].From == move.From && _killers[depth, 1].To == move.To);
        }

        // ─────────────────────────────────────────
        // HEURISTIC UPDATES
        // ─────────────────────────────────────────
        private void StoreKiller(Move move, int depth)
        {
            if (depth >= 128) return;
            if (_killers[depth, 0].From == move.From && _killers[depth, 0].To == move.To) return;
            _killers[depth, 1] = _killers[depth, 0];
            _killers[depth, 0] = move;
        }

        private void UpdateHistory(Move move, int depth, Board board, int ply)
        {
            int side = board.WhiteToMove ? 0 : 1;
            int bonus = Math.Min(depth * depth, 400);

            _history[side, move.From, move.To] += bonus;
            if (_history[side, move.From, move.To] > 16_000)
                for (int f = 0; f < 64; f++)
                    for (int t = 0; t < 64; t++)
                        _history[side, f, t] /= 2;

            if (ply >= 1 && _moveStack[ply - 1].From != _moveStack[ply - 1].To)
                _contHist1[side][(int)move.Piece, move.To] += bonus;

            if (ply >= 2 && _moveStack[ply - 2].From != _moveStack[ply - 2].To)
                _contHist2[side][(int)move.Piece, move.To] += bonus;
        }

        private void UpdateCaptureHistory(Move move, int depth)
        {
            int capturedIdx = move.CapturedPiece != PieceType.None
                ? (int)move.CapturedPiece
                : GetPieceTypeIndex_AtSquare(move.To); // fallback

            if (capturedIdx < 0 || capturedIdx >= 7) return;

            int bonus = Math.Min(depth * depth, 400);
            _captureHistory[(int)move.Piece, capturedIdx, move.To] += bonus;

            if (_captureHistory[(int)move.Piece, capturedIdx, move.To] > 16_000)
                for (int p = 0; p < 7; p++)
                    for (int c = 0; c < 7; c++)
                        for (int t = 0; t < 64; t++)
                            _captureHistory[p, c, t] /= 2;
        }

        private void StoreCountermove(Move prevMove, Move response)
        {
            if (prevMove.From == prevMove.To) return;
            _countermove[prevMove.From, prevMove.To] = response;
        }

        private void AgeHeuristics()
        {
            for (int s = 0; s < 2; s++)
                for (int f = 0; f < 64; f++)
                    for (int t = 0; t < 64; t++)
                        _history[s, f, t] /= 2;

            for (int s = 0; s < 2; s++)
                for (int p = 0; p < 7; p++)
                    for (int t = 0; t < 64; t++)
                    {
                        _contHist1[s][p, t] /= 2;
                        _contHist2[s][p, t] /= 2;
                    }

            for (int p = 0; p < 7; p++)
                for (int c = 0; c < 7; c++)
                    for (int t = 0; t < 64; t++)
                        _captureHistory[p, c, t] /= 2;
        }

        /// <summary>Fixed-depth search for self-play data generation.</summary>
        public Move FindBestMoveAtDepth(Board board, int depth, out int score)
        {
            _nodes = 0;
            _abort = false;
            _timer = Stopwatch.StartNew();
            _timeLimitMs = int.MaxValue; // No time limit

            _searchPath.Clear();
            Array.Clear(_moveStack, 0, _moveStack.Length);
            Array.Clear(_pieceStack, 0, _pieceStack.Length);

            _tt.NewSearch();

            var (move, s) = SearchRoot(board, depth, -Infinity, Infinity);
            score = s;
            return move;
        }

        // ─────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────
        private bool HasNonPawnMaterial(Board board, bool white) =>
            white
                ? (board.WhiteKnights | board.WhiteBishops | board.WhiteRooks | board.WhiteQueens) != 0
                : (board.BlackKnights | board.BlackBishops | board.BlackRooks | board.BlackQueens) != 0;

        private int GetPieceValueOnSquare(Board board, int sq)
        {
            ulong bit = 1UL << sq;
            if (((board.WhitePawns | board.BlackPawns) & bit) != 0) return PieceValue[(int)PieceType.Pawn];
            if (((board.WhiteKnights | board.BlackKnights) & bit) != 0) return PieceValue[(int)PieceType.Knight];
            if (((board.WhiteBishops | board.BlackBishops) & bit) != 0) return PieceValue[(int)PieceType.Bishop];
            if (((board.WhiteRooks | board.BlackRooks) & bit) != 0) return PieceValue[(int)PieceType.Rook];
            if (((board.WhiteQueens | board.BlackQueens) & bit) != 0) return PieceValue[(int)PieceType.Queen];
            return 0;
        }

        private int GetPieceTypeIndex(Board board, int sq)
        {
            ulong bit = 1UL << sq;
            if (((board.WhitePawns | board.BlackPawns) & bit) != 0) return (int)PieceType.Pawn;
            if (((board.WhiteKnights | board.BlackKnights) & bit) != 0) return (int)PieceType.Knight;
            if (((board.WhiteBishops | board.BlackBishops) & bit) != 0) return (int)PieceType.Bishop;
            if (((board.WhiteRooks | board.BlackRooks) & bit) != 0) return (int)PieceType.Rook;
            if (((board.WhiteQueens | board.BlackQueens) & bit) != 0) return (int)PieceType.Queen;
            return -1;
        }

        // Fallback when CapturedPiece not set on Move struct yet (during transition)
        private int _fallbackSq = -1;
        private int GetPieceTypeIndex_AtSquare(int sq)
        {
            // Safe no-op fallback — returns 0 (maps to None/invalid)
            return 0;
        }

        private static string MoveToString(Move m)
        {
            const string files = "abcdefgh";
            string from = $"{files[m.From % 8]}{m.From / 8 + 1}";
            string to = $"{files[m.To % 8]}{m.To / 8 + 1}";
            string promo = m.PromotionPiece switch
            {
                PieceType.Queen => "q",
                PieceType.Rook => "r",
                PieceType.Bishop => "b",
                PieceType.Knight => "n",
                _ => ""
            };
            return from + to + promo;
        }
    }
}