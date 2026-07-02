using System;

namespace SiphoChess
{
    /// <summary>
    /// Zobrist hashing for transposition table keys.
    ///
    /// Piece index layout:
    ///   0  WP   1  WN   2  WB   3  WR   4  WQ   5  WK
    ///   6  BP   7  BN   8  BB   9  BR  10  BQ  11  BK
    ///
    /// Castling index layout:
    ///   0  White kingside   1  White queenside
    ///   2  Black kingside   3  Black queenside
    /// </summary>
    public static class Zobrist
    {
        public static readonly ulong[,] PieceKeys = new ulong[12, 64];
        public static readonly ulong SideKey;
        public static readonly ulong[] CastlingKeys = new ulong[4];
        public static readonly ulong[] EnPassantKeys = new ulong[8];

        // SplitMix64 seed — fixed so the table is deterministic across runs
        private static ulong _seed = 0x9E3779B97F4A7C15UL;

        static Zobrist()
        {
            for (int piece = 0; piece < 12; piece++)
                for (int sq = 0; sq < 64; sq++)
                    PieceKeys[piece, sq] = NextUlong();

            SideKey = NextUlong();

            for (int i = 0; i < 4; i++) CastlingKeys[i] = NextUlong();
            for (int i = 0; i < 8; i++) EnPassantKeys[i] = NextUlong();
        }

        // SplitMix64 — fast, high-quality, no modular arithmetic
        private static ulong NextUlong()
        {
            ulong z = (_seed += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        // ==========================================================
        // Full recompute — used once at startup / for verification
        // ==========================================================
        public static ulong Hash(Board board)
        {
            ulong hash = 0;

            hash ^= HashPieces(board.WhitePawns, 0);
            hash ^= HashPieces(board.WhiteKnights, 1);
            hash ^= HashPieces(board.WhiteBishops, 2);
            hash ^= HashPieces(board.WhiteRooks, 3);
            hash ^= HashPieces(board.WhiteQueens, 4);
            hash ^= HashPieces(board.WhiteKing, 5);
            hash ^= HashPieces(board.BlackPawns, 6);
            hash ^= HashPieces(board.BlackKnights, 7);
            hash ^= HashPieces(board.BlackBishops, 8);
            hash ^= HashPieces(board.BlackRooks, 9);
            hash ^= HashPieces(board.BlackQueens, 10);
            hash ^= HashPieces(board.BlackKing, 11);

            if (board.WhiteToMove) hash ^= SideKey;
            if ((board.CastlingRights & Board.WhiteKingside) != 0) hash ^= CastlingKeys[0];
            if ((board.CastlingRights & Board.WhiteQueenside) != 0) hash ^= CastlingKeys[1];
            if ((board.CastlingRights & Board.BlackKingside) != 0) hash ^= CastlingKeys[2];
            if ((board.CastlingRights & Board.BlackQueenside) != 0) hash ^= CastlingKeys[3];
            if (board.EnPassantSquare != -1) hash ^= EnPassantKeys[board.EnPassantSquare & 7];

            return hash;
        }

        private static ulong HashPieces(ulong bitboard, int piece)
        {
            ulong hash = 0;
            while (bitboard != 0)
            {
                int sq = BitboardHelper.PopLSB(ref bitboard);
                hash ^= PieceKeys[piece, sq];
            }
            return hash;
        }

        // ==========================================================
        // Incremental helpers — called by MoveExecutor during MakeMove
        // ==========================================================

        public static ulong TogglePiece(ulong hash, int pieceIndex, int square)
            => hash ^ PieceKeys[pieceIndex, square];

        public static ulong ToggleSide(ulong hash)
            => hash ^ SideKey;

        /// <param name="castleIndex">0 WK · 1 WQ · 2 BK · 3 BQ</param>
        public static ulong ToggleCastle(ulong hash, int castleIndex)
            => hash ^ CastlingKeys[castleIndex];

        /// <summary>Remove the en passant key for <paramref name="square"/>, or no-op if −1.</summary>
        public static ulong RemoveEnPassant(ulong hash, int square)
            => square == -1 ? hash : hash ^ EnPassantKeys[square & 7];

        /// <summary>Add the en passant key for <paramref name="square"/>, or no-op if −1.</summary>
        public static ulong AddEnPassant(ulong hash, int square)
            => square == -1 ? hash : hash ^ EnPassantKeys[square & 7];

        // ==========================================================
        // Debug
        // ==========================================================

        /// <summary>
        /// Returns true when the incremental hash exactly matches a full recompute.
        /// Call after every MakeMove / UnmakeMove in debug builds.
        /// </summary>
        public static bool Verify(Board board, ulong incrementalHash)
            => incrementalHash == Hash(board);
    }
}