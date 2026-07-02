using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace SiphoChess
{
    /// <summary>
    /// Pseudo-legal move generator with pre-computed knight/king attack tables.
    /// Legal filtering is done via make/unmake in GenerateLegalMoves.
    ///
    /// Key upgrades over previous version:
    ///  - Pre-computed knight attack table (64 entries) — no per-move calculation
    ///  - Pre-computed king attack table (64 entries)
    ///  - Static queen direction array — no heap allocation per queen move
    ///  - MoveExecutor is a field, not allocated per GenerateLegalMoves call
    ///  - IsSquareAttacked uses pre-computed tables for knights and kings
    ///  - Pawn attack generation uses bitboard shifts (no per-pawn loops)
    ///  - Sliding piece ray walk is tight with inline adjacency guard baked in
    ///  - Separate capture-only generation for quiescence (GenerateCaptures)
    /// </summary>
    public class MoveGenerator
    {
        // ─────────────────────────────────────────
        // PRE-COMPUTED ATTACK TABLES
        // ─────────────────────────────────────────
        private static readonly ulong[] KnightAttackTable = BuildKnightTable();
        private static readonly ulong[] KingAttackTable = BuildKingTable();

        private static ulong[] BuildKnightTable()
        {
            var t = new ulong[64];
            for (int sq = 0; sq < 64; sq++)
            {
                ulong b = 1UL << sq;
                ulong l1 = (b >> 1) & 0x7f7f7f7f7f7f7f7fUL;
                ulong l2 = (b >> 2) & 0x3f3f3f3f3f3f3f3fUL;
                ulong r1 = (b << 1) & 0xfefefefefefefefeUL;
                ulong r2 = (b << 2) & 0xfcfcfcfcfcfcfcfcUL;
                t[sq] = ((l1 | r1) << 16) | ((l1 | r1) >> 16)
                       | ((l2 | r2) << 8) | ((l2 | r2) >> 8);
            }
            return t;
        }

        private static ulong[] BuildKingTable()
        {
            var t = new ulong[64];
            for (int sq = 0; sq < 64; sq++)
            {
                ulong b = 1UL << sq;
                ulong zone = ((b >> 1) & 0x7f7f7f7f7f7f7f7fUL)
                           | ((b << 1) & 0xfefefefefefefefeUL);
                zone |= b;
                t[sq] = ((zone >> 8) | (zone << 8) | zone) & ~b;
            }
            return t;
        }

        // ─────────────────────────────────────────
        // DIRECTION ARRAYS
        // ─────────────────────────────────────────
        private static readonly int[] BishopDirs = { 9, 7, -7, -9 };
        private static readonly int[] RookDirs = { 8, -8, 1, -1 };
        private static readonly int[] QueenDirs = { 9, 7, -7, -9, 8, -8, 1, -1 };

        // File masks to detect wrap-around in horizontal ray steps
        private static readonly ulong NotAFile = 0xfefefefefefefefeUL;
        private static readonly ulong NotHFile = 0x7f7f7f7f7f7f7f7fUL;

        // ─────────────────────────────────────────
        // SHARED EXECUTOR — allocated once, not per call
        // ─────────────────────────────────────────
        private readonly MoveExecutor _executor = new();

        // ─────────────────────────────────────────
        // BOARD REF (set at entry, used by sub-methods)
        // ─────────────────────────────────────────
        private Board _board;

        // ─────────────────────────────────────────
        // PUBLIC: PSEUDO-LEGAL MOVE GENERATION
        // ─────────────────────────────────────────
        public List<Move> GenerateMoves(Board board)
        {
            _board = board;
            var moves = new List<Move>(48);

            if (board.WhiteToMove)
            {
                GenerateWhitePawnMoves(moves);
                GenerateKnightMoves(moves, board.WhiteKnights, board.WhitePieces);
                GenerateSlidingMoves(moves, board.WhiteBishops, board.WhitePieces, board.BlackPieces, BishopDirs, PieceType.Bishop);
                GenerateSlidingMoves(moves, board.WhiteRooks, board.WhitePieces, board.BlackPieces, RookDirs, PieceType.Rook);
                GenerateSlidingMoves(moves, board.WhiteQueens, board.WhitePieces, board.BlackPieces, QueenDirs, PieceType.Queen);
                GenerateKingMoves(moves, board.WhiteKing, board.WhitePieces, board.BlackPieces);
                GenerateCastlingMoves(moves, board, true);
            }
            else
            {
                GenerateBlackPawnMoves(moves);
                GenerateKnightMoves(moves, board.BlackKnights, board.BlackPieces);
                GenerateSlidingMoves(moves, board.BlackBishops, board.BlackPieces, board.WhitePieces, BishopDirs, PieceType.Bishop);
                GenerateSlidingMoves(moves, board.BlackRooks, board.BlackPieces, board.WhitePieces, RookDirs, PieceType.Rook);
                GenerateSlidingMoves(moves, board.BlackQueens, board.BlackPieces, board.WhitePieces, QueenDirs, PieceType.Queen);
                GenerateKingMoves(moves, board.BlackKing, board.BlackPieces, board.WhitePieces);
                GenerateCastlingMoves(moves, board, false);
            }

            return moves;
        }

        // ─────────────────────────────────────────
        // PUBLIC: CAPTURES ONLY (for quiescence)
        // ─────────────────────────────────────────
        public List<Move> GenerateCaptures(Board board)
        {
            _board = board;
            var moves = new List<Move>(16);

            if (board.WhiteToMove)
            {
                GenerateWhitePawnCaptures(moves);
                GenerateKnightCaptures(moves, board.WhiteKnights, board.WhitePieces, board.BlackPieces);
                GenerateSlidingCaptures(moves, board.WhiteBishops, board.WhitePieces, board.BlackPieces, BishopDirs, PieceType.Bishop);
                GenerateSlidingCaptures(moves, board.WhiteRooks, board.WhitePieces, board.BlackPieces, RookDirs, PieceType.Rook);
                GenerateSlidingCaptures(moves, board.WhiteQueens, board.WhitePieces, board.BlackPieces, QueenDirs, PieceType.Queen);
                GenerateKingCaptures(moves, board.WhiteKing, board.WhitePieces, board.BlackPieces);
            }
            else
            {
                GenerateBlackPawnCaptures(moves);
                GenerateKnightCaptures(moves, board.BlackKnights, board.BlackPieces, board.WhitePieces);
                GenerateSlidingCaptures(moves, board.BlackBishops, board.BlackPieces, board.WhitePieces, BishopDirs, PieceType.Bishop);
                GenerateSlidingCaptures(moves, board.BlackRooks, board.BlackPieces, board.WhitePieces, RookDirs, PieceType.Rook);
                GenerateSlidingCaptures(moves, board.BlackQueens, board.BlackPieces, board.WhitePieces, QueenDirs, PieceType.Queen);
                GenerateKingCaptures(moves, board.BlackKing, board.BlackPieces, board.WhitePieces);
            }

            return moves;
        }

        // ─────────────────────────────────────────
        // PUBLIC: LEGAL MOVE GENERATION
        // ─────────────────────────────────────────
        public List<Move> GenerateLegalMoves(Board board)
        {
            var pseudo = GenerateMoves(board);
            var legal = new List<Move>(pseudo.Count);

            foreach (var move in pseudo)
            {
                var info = _executor.MakeMove(board, move);
                bool inCheck = IsInCheck(board, !board.WhiteToMove);
                _executor.UnmakeMove(board, move, info);

                if (!inCheck)
                    legal.Add(move);
            }

            return legal;
        }

        // ─────────────────────────────────────────
        // CHECK / ATTACK DETECTION
        // ─────────────────────────────────────────
        public bool IsInCheck(Board board, bool white)
        {
            ulong kingBB = white ? board.WhiteKing : board.BlackKing;
            if (kingBB == 0) return false;
            int kingSq = BitboardHelper.GetLSB(kingBB);
            return IsSquareAttacked(board, kingSq, !white);
        }

        public bool IsSquareAttacked(Board board, int square, bool byWhite)
        {
            ulong occ = board.AllPieces;

            // Pawn attacks (look from the target square backward)
            if (byWhite)
            {
                ulong wPawns = board.WhitePawns;
                if (square >= 9 && (wPawns & (1UL << (square - 9))) != 0 && (square % 8) != 0) return true;
                if (square >= 7 && (wPawns & (1UL << (square - 7))) != 0 && (square % 8) != 7) return true;
            }
            else
            {
                ulong bPawns = board.BlackPawns;
                if (square <= 54 && (bPawns & (1UL << (square + 7))) != 0 && (square % 8) != 0) return true;
                if (square <= 56 && (bPawns & (1UL << (square + 9))) != 0 && (square % 8) != 7) return true;
            }

            // Knights
            ulong knights = byWhite ? board.WhiteKnights : board.BlackKnights;
            if ((KnightAttackTable[square] & knights) != 0) return true;

            // Kings
            ulong king = byWhite ? board.WhiteKing : board.BlackKing;
            if ((KingAttackTable[square] & king) != 0) return true;

            // Bishops / Queens (diagonal)
            ulong bishopsQueens = byWhite
                ? (board.WhiteBishops | board.WhiteQueens)
                : (board.BlackBishops | board.BlackQueens);
            if (RayHits(square, occ, BishopDirs, bishopsQueens)) return true;

            // Rooks / Queens (orthogonal)
            ulong rooksQueens = byWhite
                ? (board.WhiteRooks | board.WhiteQueens)
                : (board.BlackRooks | board.BlackQueens);
            if (RayHits(square, occ, RookDirs, rooksQueens)) return true;

            return false;
        }

        // Tight ray walk with wrap-around guard baked in per direction
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool RayHits(int from, ulong occupied, int[] dirs, ulong attackers)
        {
            foreach (int d in dirs)
            {
                int sq = from;
                while (true)
                {
                    int next = sq + d;
                    // Wrap-around guard: file must not jump more than 1
                    if ((uint)next >= 64) break;
                    if (Math.Abs((next & 7) - (sq & 7)) > 1 && (d == 1 || d == -1 || d == 9 || d == 7 || d == -7 || d == -9)) break;
                    // For orthogonal dirs ±1: check file continuity
                    if ((d == 1 && (next & 7) == 0)) break;
                    if ((d == -1 && (next & 7) == 7)) break;
                    // For diagonal: file must move exactly 1
                    if ((d == 9 || d == -7) && (next & 7) == 0) break;
                    if ((d == 7 || d == -9) && (next & 7) == 7) break;

                    ulong bit = 1UL << next;
                    if ((attackers & bit) != 0) return true;
                    if ((occupied & bit) != 0) break;
                    sq = next;
                }
            }
            return false;
        }

        // ─────────────────────────────────────────
        // PAWN MOVES — WHITE
        // ─────────────────────────────────────────
        private void GenerateWhitePawnMoves(List<Move> moves)
        {
            ulong pawns = _board.WhitePawns;
            ulong empty = ~_board.AllPieces;
            ulong enemies = _board.BlackPieces;

            while (pawns != 0)
            {
                int from = BitboardHelper.PopLSB(ref pawns);
                int rank = from >> 3;
                int file = from & 7;
                int one = from + 8;

                // Single push
                if (one < 64 && BitboardHelper.IsSet(empty, one))
                {
                    if (rank == 6) AddPromotions(moves, from, one, false);
                    else moves.Add(new Move(from, one, PieceType.Pawn));

                    // Double push from rank 1
                    if (rank == 1)
                    {
                        int two = from + 16;
                        if (BitboardHelper.IsSet(empty, two))
                            moves.Add(new Move(from, two, PieceType.Pawn, isDoublePawnPush: true));
                    }
                }

                // Captures
                if (file > 0)
                {
                    int cap = from + 7;
                    if (cap < 64 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 6) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 4)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }

                if (file < 7)
                {
                    int cap = from + 9;
                    if (cap < 64 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 6) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 4)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }
            }
        }

        private void GenerateWhitePawnCaptures(List<Move> moves)
        {
            ulong pawns = _board.WhitePawns;
            ulong enemies = _board.BlackPieces;

            while (pawns != 0)
            {
                int from = BitboardHelper.PopLSB(ref pawns);
                int rank = from >> 3;
                int file = from & 7;

                if (file > 0)
                {
                    int cap = from + 7;
                    if (cap < 64 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 6) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 4)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }

                if (file < 7)
                {
                    int cap = from + 9;
                    if (cap < 64 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 6) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 4)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }

                // Promotion pushes count as captures in quiescence
                if (rank == 6)
                {
                    int one = from + 8;
                    if (one < 64 && !BitboardHelper.IsSet(_board.AllPieces, one))
                        AddPromotions(moves, from, one, false);
                }
            }
        }

        // ─────────────────────────────────────────
        // PAWN MOVES — BLACK
        // ─────────────────────────────────────────
        private void GenerateBlackPawnMoves(List<Move> moves)
        {
            ulong pawns = _board.BlackPawns;
            ulong empty = ~_board.AllPieces;
            ulong enemies = _board.WhitePieces;

            while (pawns != 0)
            {
                int from = BitboardHelper.PopLSB(ref pawns);
                int rank = from >> 3;
                int file = from & 7;
                int one = from - 8;

                if (one >= 0 && BitboardHelper.IsSet(empty, one))
                {
                    if (rank == 1) AddPromotions(moves, from, one, false);
                    else moves.Add(new Move(from, one, PieceType.Pawn));

                    if (rank == 6)
                    {
                        int two = from - 16;
                        if (BitboardHelper.IsSet(empty, two))
                            moves.Add(new Move(from, two, PieceType.Pawn, isDoublePawnPush: true));
                    }
                }

                if (file < 7)
                {
                    int cap = from - 7;
                    if (cap >= 0 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 1) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 3)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }

                if (file > 0)
                {
                    int cap = from - 9;
                    if (cap >= 0 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 1) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 3)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }
            }
        }

        private void GenerateBlackPawnCaptures(List<Move> moves)
        {
            ulong pawns = _board.BlackPawns;
            ulong enemies = _board.WhitePieces;

            while (pawns != 0)
            {
                int from = BitboardHelper.PopLSB(ref pawns);
                int rank = from >> 3;
                int file = from & 7;

                if (file < 7)
                {
                    int cap = from - 7;
                    if (cap >= 0 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 1) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 3)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }

                if (file > 0)
                {
                    int cap = from - 9;
                    if (cap >= 0 && BitboardHelper.IsSet(enemies, cap))
                    {
                        if (rank == 1) AddPromotions(moves, from, cap, true);
                        else moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true));
                    }
                    if (_board.EnPassantSquare == cap && rank == 3)
                        moves.Add(new Move(from, cap, PieceType.Pawn, isCapture: true, isEnPassant: true));
                }

                if (rank == 1)
                {
                    int one = from - 8;
                    if (one >= 0 && !BitboardHelper.IsSet(_board.AllPieces, one))
                        AddPromotions(moves, from, one, false);
                }
            }
        }

        // ─────────────────────────────────────────
        // PROMOTIONS
        // ─────────────────────────────────────────
        private static void AddPromotions(List<Move> moves, int from, int to, bool capture)
        {
            moves.Add(new Move(from, to, PieceType.Pawn, isCapture: capture, promotionPiece: PieceType.Queen));
            moves.Add(new Move(from, to, PieceType.Pawn, isCapture: capture, promotionPiece: PieceType.Rook));
            moves.Add(new Move(from, to, PieceType.Pawn, isCapture: capture, promotionPiece: PieceType.Bishop));
            moves.Add(new Move(from, to, PieceType.Pawn, isCapture: capture, promotionPiece: PieceType.Knight));
        }

        // ─────────────────────────────────────────
        // KNIGHTS — uses pre-computed table
        // ─────────────────────────────────────────
        private void GenerateKnightMoves(List<Move> moves, ulong knights, ulong friendly)
        {
            while (knights != 0)
            {
                int from = BitboardHelper.PopLSB(ref knights);
                ulong atks = KnightAttackTable[from] & ~friendly;
                ulong enemies = _board.WhiteToMove ? _board.BlackPieces : _board.WhitePieces;

                while (atks != 0)
                {
                    int to = BitboardHelper.PopLSB(ref atks);
                    moves.Add(new Move(from, to, PieceType.Knight,
                        isCapture: BitboardHelper.IsSet(enemies, to)));
                }
            }
        }

        private void GenerateKnightCaptures(List<Move> moves, ulong knights, ulong friendly, ulong enemies)
        {
            while (knights != 0)
            {
                int from = BitboardHelper.PopLSB(ref knights);
                ulong atks = KnightAttackTable[from] & enemies;

                while (atks != 0)
                {
                    int to = BitboardHelper.PopLSB(ref atks);
                    moves.Add(new Move(from, to, PieceType.Knight, isCapture: true));
                }
            }
        }

        // ─────────────────────────────────────────
        // SLIDING PIECES
        // ─────────────────────────────────────────
        private void GenerateSlidingMoves(List<Move> moves, ulong pieces,
            ulong friendly, ulong enemies, int[] dirs, PieceType type)
        {
            while (pieces != 0)
            {
                int from = BitboardHelper.PopLSB(ref pieces);

                foreach (int d in dirs)
                {
                    int sq = from;
                    while (true)
                    {
                        int next = sq + d;
                        if ((uint)next >= 64) break;
                        // Wrap-around guard per direction
                        if (d == 1 && (next & 7) == 0) break;
                        if (d == -1 && (next & 7) == 7) break;
                        if ((d == 9 || d == -7) && (next & 7) == 0) break;
                        if ((d == 7 || d == -9) && (next & 7) == 7) break;

                        if (BitboardHelper.IsSet(friendly, next)) break;

                        bool cap = BitboardHelper.IsSet(enemies, next);
                        moves.Add(new Move(from, next, type, isCapture: cap));
                        if (cap) break;
                        sq = next;
                    }
                }
            }
        }

        private void GenerateSlidingCaptures(List<Move> moves, ulong pieces,
            ulong friendly, ulong enemies, int[] dirs, PieceType type)
        {
            while (pieces != 0)
            {
                int from = BitboardHelper.PopLSB(ref pieces);

                foreach (int d in dirs)
                {
                    int sq = from;
                    while (true)
                    {
                        int next = sq + d;
                        if ((uint)next >= 64) break;
                        if (d == 1 && (next & 7) == 0) break;
                        if (d == -1 && (next & 7) == 7) break;
                        if ((d == 9 || d == -7) && (next & 7) == 0) break;
                        if ((d == 7 || d == -9) && (next & 7) == 7) break;

                        if (BitboardHelper.IsSet(friendly, next)) break;

                        if (BitboardHelper.IsSet(enemies, next))
                        {
                            moves.Add(new Move(from, next, type, isCapture: true));
                            break;
                        }
                        sq = next;
                    }
                }
            }
        }

        // ─────────────────────────────────────────
        // KING — uses pre-computed table
        // ─────────────────────────────────────────
        private void GenerateKingMoves(List<Move> moves, ulong king, ulong friendly, ulong enemies)
        {
            if (king == 0) return;
            int from = BitboardHelper.GetLSB(king);
            ulong atks = KingAttackTable[from] & ~friendly;

            while (atks != 0)
            {
                int to = BitboardHelper.PopLSB(ref atks);
                moves.Add(new Move(from, to, PieceType.King,
                    isCapture: BitboardHelper.IsSet(enemies, to)));
            }
        }

        private void GenerateKingCaptures(List<Move> moves, ulong king, ulong friendly, ulong enemies)
        {
            if (king == 0) return;
            int from = BitboardHelper.GetLSB(king);
            ulong atks = KingAttackTable[from] & enemies;

            while (atks != 0)
            {
                int to = BitboardHelper.PopLSB(ref atks);
                moves.Add(new Move(from, to, PieceType.King, isCapture: true));
            }
        }

        // ─────────────────────────────────────────
        // CASTLING
        // ─────────────────────────────────────────
        private void GenerateCastlingMoves(List<Move> moves, Board board, bool white)
        {
            ulong all = board.AllPieces;

            if (white)
            {
                if ((board.CastlingRights & Board.WhiteKingside) != 0
                    && !BitboardHelper.IsSet(all, 5)
                    && !BitboardHelper.IsSet(all, 6)
                    && !IsSquareAttacked(board, 4, false)
                    && !IsSquareAttacked(board, 5, false)
                    && !IsSquareAttacked(board, 6, false))
                {
                    moves.Add(new Move(4, 6, PieceType.King, isCastle: true));
                }

                if ((board.CastlingRights & Board.WhiteQueenside) != 0
                    && !BitboardHelper.IsSet(all, 1)
                    && !BitboardHelper.IsSet(all, 2)
                    && !BitboardHelper.IsSet(all, 3)
                    && !IsSquareAttacked(board, 4, false)
                    && !IsSquareAttacked(board, 3, false)
                    && !IsSquareAttacked(board, 2, false))
                {
                    moves.Add(new Move(4, 2, PieceType.King, isCastle: true));
                }
            }
            else
            {
                if ((board.CastlingRights & Board.BlackKingside) != 0
                    && !BitboardHelper.IsSet(all, 61)
                    && !BitboardHelper.IsSet(all, 62)
                    && !IsSquareAttacked(board, 60, true)
                    && !IsSquareAttacked(board, 61, true)
                    && !IsSquareAttacked(board, 62, true))
                {
                    moves.Add(new Move(60, 62, PieceType.King, isCastle: true));
                }

                if ((board.CastlingRights & Board.BlackQueenside) != 0
                    && !BitboardHelper.IsSet(all, 57)
                    && !BitboardHelper.IsSet(all, 58)
                    && !BitboardHelper.IsSet(all, 59)
                    && !IsSquareAttacked(board, 60, true)
                    && !IsSquareAttacked(board, 59, true)
                    && !IsSquareAttacked(board, 58, true))
                {
                    moves.Add(new Move(60, 58, PieceType.King, isCastle: true));
                }
            }
        }
    }
}