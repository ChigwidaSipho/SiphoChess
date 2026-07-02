using System;

namespace SiphoChess
{
    public static class PieceHelper
    {
        // Piece mapping using bitboards in order
        // White: P N B R Q K
        // Black: p n b r q k

        public static char GetPieceChar(Board board, int square)
        {
            if ((uint)square >= 64)
                return '?';

            ulong mask = 1UL << square;

            ulong wp = board.WhitePawns;
            ulong wn = board.WhiteKnights;
            ulong wb = board.WhiteBishops;
            ulong wr = board.WhiteRooks;
            ulong wq = board.WhiteQueens;
            ulong wk = board.WhiteKing;

            ulong bp = board.BlackPawns;
            ulong bn = board.BlackKnights;
            ulong bb = board.BlackBishops;
            ulong br = board.BlackRooks;
            ulong bq = board.BlackQueens;
            ulong bk = board.BlackKing;

            // White first (faster cutoff in real games since most squares empty early)
            if ((wp & mask) != 0) return 'P';
            if ((wn & mask) != 0) return 'N';
            if ((wb & mask) != 0) return 'B';
            if ((wr & mask) != 0) return 'R';
            if ((wq & mask) != 0) return 'Q';
            if ((wk & mask) != 0) return 'K';

            // Black
            if ((bp & mask) != 0) return 'p';
            if ((bn & mask) != 0) return 'n';
            if ((bb & mask) != 0) return 'b';
            if ((br & mask) != 0) return 'r';
            if ((bq & mask) != 0) return 'q';
            if ((bk & mask) != 0) return 'k';

            return '.';
        }

        // ==========================================================
        // FAST DEBUG VERSION (no repeated property access)
        // ==========================================================

        public static char GetPieceCharFast(
            ulong wp, ulong wn, ulong wb, ulong wr, ulong wq, ulong wk,
            ulong bp, ulong bn, ulong bb, ulong br, ulong bq, ulong bk,
            int square)
        {
            if ((uint)square >= 64)
                return '?';

            ulong mask = 1UL << square;

            if ((wp & mask) != 0) return 'P';
            if ((wn & mask) != 0) return 'N';
            if ((wb & mask) != 0) return 'B';
            if ((wr & mask) != 0) return 'R';
            if ((wq & mask) != 0) return 'Q';
            if ((wk & mask) != 0) return 'K';

            if ((bp & mask) != 0) return 'p';
            if ((bn & mask) != 0) return 'n';
            if ((bb & mask) != 0) return 'b';
            if ((br & mask) != 0) return 'r';
            if ((bq & mask) != 0) return 'q';
            if ((bk & mask) != 0) return 'k';

            return '.';
        }
    }
}