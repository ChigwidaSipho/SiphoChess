using System.Collections.Generic;

namespace SiphoChess
{
    public enum DrawReason
    {
        None,
        Stalemate,
        FiftyMoveRule,
        ThreefoldRepetition,
        InsufficientMaterial
    }

    public static class DrawDetector
    {
        public static bool IsFiftyMoveRule(Board board)
            => board.HalfMoveClock >= 100;

        /// <summary>
        /// Threefold repetition check.
        ///
        /// _positionHistory is populated AFTER each move (including the
        /// starting position). By the time we call this, the current
        /// position has already been added to the list. So we look for
        /// the current hash appearing 3+ times in the full history list.
        /// </summary>
        public static bool IsThreefoldRepetition(IReadOnlyList<ulong> history, ulong currentHash)
        {
            int count = 0;
            for (int i = 0; i < history.Count; i++)
            {
                if (history[i] == currentHash)
                {
                    count++;
                    if (count >= 3) return true;
                }
            }
            return false;
        }

        public static bool IsInsufficientMaterial(Board board)
        {
            if (board.WhitePawns != 0 || board.BlackPawns != 0) return false;
            if (board.WhiteRooks != 0 || board.BlackRooks != 0) return false;
            if (board.WhiteQueens != 0 || board.BlackQueens != 0) return false;

            int whiteKnights = BitboardHelper.PopCount(board.WhiteKnights);
            int whiteBishops = BitboardHelper.PopCount(board.WhiteBishops);
            int blackKnights = BitboardHelper.PopCount(board.BlackKnights);
            int blackBishops = BitboardHelper.PopCount(board.BlackBishops);

            int whiteMinors = whiteKnights + whiteBishops;
            int blackMinors = blackKnights + blackBishops;

            if (whiteMinors == 0 && blackMinors == 0) return true;
            if (whiteMinors == 1 && blackMinors == 0) return true;
            if (blackMinors == 1 && whiteMinors == 0) return true;

            if (whiteBishops == 1 && whiteKnights == 0 &&
                blackBishops == 1 && blackKnights == 0)
            {
                int wSq = BitboardHelper.GetLSB(board.WhiteBishops);
                int bSq = BitboardHelper.GetLSB(board.BlackBishops);
                if (IsLightSquare(wSq) == IsLightSquare(bSq))
                    return true;
            }

            return false;
        }

        private static bool IsLightSquare(int square)
            => ((square % 8) + (square / 8)) % 2 == 1;

        public static DrawReason Check(Board board, IReadOnlyList<ulong> positionHistory)
        {
            if (IsFiftyMoveRule(board)) return DrawReason.FiftyMoveRule;
            if (IsThreefoldRepetition(positionHistory, board.ZobristKey)) return DrawReason.ThreefoldRepetition;
            if (IsInsufficientMaterial(board)) return DrawReason.InsufficientMaterial;
            return DrawReason.None;
        }
    }
}