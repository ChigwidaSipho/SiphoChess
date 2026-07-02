using System;
using System.Collections.Generic;
using System.Text;

namespace SiphoChess
{
    public static class BitboardHelper
    {
        // Check if a specific square (0–63) is set in a bitboard
        public static bool IsSet(ulong board, int square)
        {
            return (board & (1UL << square)) != 0;
        }

        // Set a square
        public static ulong SetSquare(ulong board, int square)
        {
            return board | (1UL << square);
        }

        // Clear a square
        public static ulong ClearSquare(ulong board, int square)
        {
            return board & ~(1UL << square);
        }

        // Convert file (a–h) and rank (1–8) to square index
        public static int SquareIndex(int file, int rank)
        {
            return rank * 8 + file;
        }

        // Count how many bits are set (how many pieces on a bitboard)
        public static int PopCount(ulong board)
        {
            int count = 0;
            while (board != 0)
            {
                board &= board - 1; // clears lowest set bit
                count++;
            }
            return count;
        }

        // Get the index of the lowest set bit, then clear it
        public static int PopLSB(ref ulong board)
        {
            int index = System.Numerics.BitOperations.TrailingZeroCount(board);
            board &= board - 1;
            return index;
        }
        public static int GetLSB(ulong bb)
        {
            return System.Numerics.BitOperations.TrailingZeroCount(bb);
        }
    }
}