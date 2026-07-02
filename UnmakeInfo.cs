using System;

namespace SiphoChess
{
    public struct UnmakeInfo
    {
        // =========================
        // Constants
        // =========================
        public const byte NoSquare = 255;

        // Move flags
        public const byte Promotion = 1 << 0;
        public const byte Castle = 1 << 1;
        public const byte EnPassant = 1 << 2;

        // NOTE: Castling rights constants live in Board, not here.
        // UnmakeInfo.CastlingRights is just a raw byte snapshot — use
        // Board.WhiteKingside etc. to interpret it.

        // =========================
        // Position State
        // =========================
        public byte CastlingRights;
        public byte EnPassantSquare;
        public ushort HalfMoveClock;
        public ushort FullMoveNumber;
        public ulong ZobristKey;

        // =========================
        // Move Data
        // =========================
        public byte FromSquare;
        public byte ToSquare;
        public PieceType MovingPiece;
        public PieceType CapturedPiece;
        public byte CaptureSquare;

        // =========================
        // Promotion
        // =========================
        public PieceType PromotionPieceBefore;

        // =========================
        // Castling (rook tracking)
        // =========================
        public byte RookFromSquare;
        public byte RookToSquare;

        // =========================
        // Flags
        // =========================
        public byte Flags;

        public bool WasPromotion => (Flags & Promotion) != 0;
        public bool WasCastlingMove => (Flags & Castle) != 0;
        public bool WasEnPassantCapture => (Flags & EnPassant) != 0;

        public override string ToString()
            => $"{MovingPiece}: {FromSquare}->{ToSquare}";
    }
}