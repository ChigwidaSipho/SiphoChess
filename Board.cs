using System;

namespace SiphoChess
{
    public class Board
    {
        // =========================
        // Piece bitboards (White)
        // =========================
        public ulong WhitePawns;
        public ulong WhiteKnights;
        public ulong WhiteBishops;
        public ulong WhiteRooks;
        public ulong WhiteQueens;
        public ulong WhiteKing;

        // =========================
        // Piece bitboards (Black)
        // =========================
        public ulong BlackPawns;
        public ulong BlackKnights;
        public ulong BlackBishops;
        public ulong BlackRooks;
        public ulong BlackQueens;
        public ulong BlackKing;

        // =========================
        // Game state
        // =========================
        public bool WhiteToMove = true;

        public byte CastlingRights;

        // En passant square (-1 = none)
        public int EnPassantSquare = -1;

        // Move counters
        public int HalfMoveClock = 0;
        public int FullMoveNumber = 1;

        // Zobrist
        public ulong ZobristKey = 0;

        // =========================
        // Bitboard helpers
        // =========================
        public ulong WhitePieces =>
            WhitePawns | WhiteKnights | WhiteBishops |
            WhiteRooks | WhiteQueens | WhiteKing;

        public ulong BlackPieces =>
            BlackPawns | BlackKnights | BlackBishops |
            BlackRooks | BlackQueens | BlackKing;

        public ulong AllPieces => WhitePieces | BlackPieces;

        public ulong FriendlyPieces => WhiteToMove ? WhitePieces : BlackPieces;
        public ulong EnemyPieces => WhiteToMove ? BlackPieces : WhitePieces;

        // =========================
        // Castling constants
        // =========================
        public const byte WhiteKingside = 1 << 0;
        public const byte WhiteQueenside = 1 << 1;
        public const byte BlackKingside = 1 << 2;
        public const byte BlackQueenside = 1 << 3;

        // =========================
        // Constructor
        // =========================
        public Board()
        {
            SetStartingPosition();
        }

        public Board(bool init)
        {
            if (init)
                SetStartingPosition();
        }

        // =========================
        // Setup
        // =========================
        public void SetStartingPosition()
        {
            // White
            WhitePawns = 0x000000000000FF00UL;
            WhiteKnights = 0x0000000000000042UL;
            WhiteBishops = 0x0000000000000024UL;
            WhiteRooks = 0x0000000000000081UL;
            WhiteQueens = 0x0000000000000008UL;
            WhiteKing = 0x0000000000000010UL;

            // Black
            BlackPawns = 0x00FF000000000000UL;
            BlackKnights = 0x4200000000000000UL;
            BlackBishops = 0x2400000000000000UL;
            BlackRooks = 0x8100000000000000UL;
            BlackQueens = 0x0800000000000000UL;
            BlackKing = 0x1000000000000000UL;

            // State
            WhiteToMove = true;

            CastlingRights =
                WhiteKingside |
                WhiteQueenside |
                BlackKingside |
                BlackQueenside;

            EnPassantSquare = -1;
            HalfMoveClock = 0;
            FullMoveNumber = 1;

            // Compute correct Zobrist hash from scratch
            ZobristKey = Zobrist.Hash(this);
        }

        // =========================
        // Clone
        // =========================
        public Board Clone()
        {
            return new Board(false)
            {
                WhitePawns = WhitePawns,
                WhiteKnights = WhiteKnights,
                WhiteBishops = WhiteBishops,
                WhiteRooks = WhiteRooks,
                WhiteQueens = WhiteQueens,
                WhiteKing = WhiteKing,

                BlackPawns = BlackPawns,
                BlackKnights = BlackKnights,
                BlackBishops = BlackBishops,
                BlackRooks = BlackRooks,
                BlackQueens = BlackQueens,
                BlackKing = BlackKing,

                WhiteToMove = WhiteToMove,
                CastlingRights = CastlingRights,
                EnPassantSquare = EnPassantSquare,
                HalfMoveClock = HalfMoveClock,
                FullMoveNumber = FullMoveNumber,
                ZobristKey = ZobristKey
            };
        }
    }
}