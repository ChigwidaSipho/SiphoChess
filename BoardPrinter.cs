using System;

namespace SiphoChess
{
    public static class BoardPrinter
    {
        public static void Print(Board board)
        {
            Console.WriteLine();

            for (int rank = 7; rank >= 0; rank--)
            {
                Console.Write(rank + 1 + "  ");

                for (int file = 0; file < 8; file++)
                {
                    int square = rank * 8 + file;
                    char piece = PieceHelper.GetPieceChar(board, square);
                    Console.Write(piece + " ");
                }

                Console.WriteLine();
            }

            Console.WriteLine("\n   a b c d e f g h\n");
            Console.WriteLine(board.WhiteToMove ? "White to move" : "Black to move");
            Console.WriteLine();
        }
    }
}