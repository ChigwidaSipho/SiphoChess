using System;
using System.Collections.Generic;
using System.Text;

namespace SiphoChess
{
    public struct Move
    {
        public int From;
        public int To;
        public PieceType Piece;
        public PieceType PromotionPiece;
        public PieceType CapturedPiece;   // set by MoveExecutor during MakeMove
        public bool IsCapture;
        public bool IsCastle;
        public bool IsEnPassant;
        public bool IsDoublePawnPush;

        public Move(int from, int to, PieceType piece,
                    bool isCapture = false,
                    bool isCastle = false,
                    bool isEnPassant = false,
                    bool isDoublePawnPush = false,
                    PieceType promotionPiece = PieceType.None,
                    PieceType capturedPiece = PieceType.None)
        {
            From = from;
            To = to;
            Piece = piece;
            IsCapture = isCapture;
            IsCastle = isCastle;
            IsEnPassant = isEnPassant;
            IsDoublePawnPush = isDoublePawnPush;
            PromotionPiece = promotionPiece;
            CapturedPiece = capturedPiece;
        }

        public override string ToString()
        {
            string files = "abcdefgh";
            string from = $"{files[From % 8]}{From / 8 + 1}";
            string to = $"{files[To % 8]}{To / 8 + 1}";
            return PromotionPiece != PieceType.None
                ? $"{from}{to}{PromotionPiece.ToString().ToLower()[0]}"
                : $"{from}{to}";
        }
    }

    public enum PieceType
    {
        None, Pawn, Knight, Bishop, Rook, Queen, King
    }
}