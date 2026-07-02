using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace SiphoChess
{
    public static class PieceImageLoader
    {
        private static readonly Dictionary<string, Image> Cache = new();

        private static readonly string BasePath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Pieces");

        public static Image? GetImage(Board board, int square)
        {
            ulong white = board.WhitePieces;
            ulong black = board.BlackPieces;

            bool isWhite = BitboardHelper.IsSet(white, square);
            bool isBlack = BitboardHelper.IsSet(black, square);

            if (!isWhite && !isBlack)
                return null;

            string color = isWhite ? "white" : "black";

            ulong mask = 1UL << square;

            if ((board.WhitePawns | board.BlackPawns & mask) != 0)
                return GetCached($"{color}-pawn.png");

            if ((board.WhiteKnights | board.BlackKnights & mask) != 0)
                return GetCached($"{color}-knight.png");

            if ((board.WhiteBishops | board.BlackBishops & mask) != 0)
                return GetCached($"{color}-bishop.png");

            if ((board.WhiteRooks | board.BlackRooks & mask) != 0)
                return GetCached($"{color}-rook.png");

            if ((board.WhiteQueens | board.BlackQueens & mask) != 0)
                return GetCached($"{color}-queen.png");

            if ((board.WhiteKing | board.BlackKing & mask) != 0)
                return GetCached($"{color}-king.png");

            return null;
        }

        private static Image? GetCached(string file)
        {
            if (Cache.TryGetValue(file, out var img))
                return img;

            string path = Path.Combine(BasePath, file);

            if (!File.Exists(path))
                return null;

            // Important: avoids locking the file
            using var temp = Image.FromFile(path);
            Image copy = new Bitmap(temp);

            Cache[file] = copy;
            return copy;
        }

        public static void ClearCache()
        {
            foreach (var img in Cache.Values)
                img.Dispose();

            Cache.Clear();
        }
    }
}