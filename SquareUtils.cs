using System;

namespace SiphoChess
{
    public static class SquareUtils
    {
        // Precomputed file/rank lookup (faster than math in hot paths if used heavily)
        private static readonly char[] Files =
        {
            'a','b','c','d','e','f','g','h'
        };

        /// <summary>
        /// Converts 0–63 square index to algebraic notation (e.g. 0 -> a1)
        /// </summary>
        public static string ToSquare(int sq)
        {
            if ((uint)sq >= 64)
                return "??"; // avoids exceptions during search

            return $"{Files[sq & 7]}{(sq >> 3) + 1}";
        }

        /// <summary>
        /// Converts algebraic notation (e.g. e4) to square index (0–63)
        /// Returns -1 if invalid.
        /// </summary>
        public static int FromSquare(string square)
        {
            if (string.IsNullOrEmpty(square) || square.Length != 2)
                return -1;

            int file = square[0] - 'a';
            int rank = square[1] - '1';

            if ((uint)file > 7 || (uint)rank > 7)
                return -1;

            return (rank << 3) | file;
        }

        /// <summary>
        /// Fast version for engines (no string allocations in logs/UI)
        /// Writes into a char buffer.
        /// </summary>
        public static void ToSquare(int sq, Span<char> buffer)
        {
            if ((uint)sq >= 64 || buffer.Length < 2)
                return;

            buffer[0] = Files[sq & 7];
            buffer[1] = (char)('1' + (sq >> 3));
        }

        /// <summary>
        /// Debug helper
        /// </summary>
        public static bool IsValidSquare(int sq)
        {
            return (uint)sq < 64;
        }
    }
}