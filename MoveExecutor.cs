using System;

namespace SiphoChess
{
    public class MoveExecutor
    {
        // =========================
        // MAKE MOVE
        // =========================
        public UnmakeInfo MakeMove(Board board, Move move)
        {
            bool white = board.WhiteToMove;

            var info = new UnmakeInfo
            {
                CastlingRights = board.CastlingRights,
                EnPassantSquare = (byte)(board.EnPassantSquare == -1 ? UnmakeInfo.NoSquare : board.EnPassantSquare),
                HalfMoveClock = (ushort)board.HalfMoveClock,
                FullMoveNumber = (ushort)board.FullMoveNumber,
                ZobristKey = board.ZobristKey,
                FromSquare = (byte)move.From,
                ToSquare = (byte)move.To,
                MovingPiece = move.Piece,
                CapturedPiece = PieceType.None,
                CaptureSquare = UnmakeInfo.NoSquare,
                Flags = 0
            };

            ulong hash = board.ZobristKey;

            // Remove old en passant key before clearing
            hash = Zobrist.RemoveEnPassant(hash, board.EnPassantSquare);
            board.EnPassantSquare = -1;

            // =========================
            // CAPTURE
            // =========================
            if (move.IsCapture && !move.IsEnPassant)
            {
                info.CapturedPiece = RemovePieceAt(board, move.To, !white);
                // Only hash if we actually found a piece (guards against generator bugs)
                if (info.CapturedPiece != PieceType.None)
                    hash = Zobrist.TogglePiece(hash, PieceIndex(info.CapturedPiece, !white), move.To);
            }

            // =========================
            // MOVE PIECE
            // =========================
            MovePiece(board, move.From, move.To, move.Piece, white);
            int movingIndex = PieceIndex(move.Piece, white);
            hash = Zobrist.TogglePiece(hash, movingIndex, move.From);
            hash = Zobrist.TogglePiece(hash, movingIndex, move.To);

            // =========================
            // EN PASSANT CAPTURE
            // =========================
            if (move.IsEnPassant)
            {
                int capSq = white ? move.To - 8 : move.To + 8;

                info.CapturedPiece = PieceType.Pawn;
                info.CaptureSquare = (byte)capSq;

                RemovePieceAt(board, capSq, !white);
                hash = Zobrist.TogglePiece(hash, PieceIndex(PieceType.Pawn, !white), capSq);

                info.Flags |= UnmakeInfo.EnPassant;
            }

            // =========================
            // DOUBLE PAWN PUSH
            // =========================
            if (move.IsDoublePawnPush)
            {
                board.EnPassantSquare = white ? move.From + 8 : move.From - 8;
                hash = Zobrist.AddEnPassant(hash, board.EnPassantSquare);
            }

            // =========================
            // PROMOTION
            // =========================
            if (move.PromotionPiece != PieceType.None)
            {
                hash = Zobrist.TogglePiece(hash, PieceIndex(PieceType.Pawn, white), move.To);

                RemovePieceAt(board, move.To, white);
                PlacePiece(board, move.To, move.PromotionPiece, white);

                hash = Zobrist.TogglePiece(hash, PieceIndex(move.PromotionPiece, white), move.To);

                info.Flags |= UnmakeInfo.Promotion;
                info.PromotionPieceBefore = PieceType.Pawn;
            }

            // =========================
            // CASTLING — ROOK LEG
            // =========================
            if (move.IsCastle)
            {
                info.Flags |= UnmakeInfo.Castle;

                (int rookFrom, int rookTo) = GetCastlingRookSquares(move.To);
                bool rookWhite = move.To <= 7;
                MovePiece(board, rookFrom, rookTo, PieceType.Rook, rookWhite);

                int rookIndex = PieceIndex(PieceType.Rook, rookWhite);
                hash = Zobrist.TogglePiece(hash, rookIndex, rookFrom);
                hash = Zobrist.TogglePiece(hash, rookIndex, rookTo);
            }

            // =========================
            // CASTLING RIGHTS UPDATE
            // =========================
            byte oldRights = board.CastlingRights;

            if (move.Piece == PieceType.King)
            {
                if (white)
                    board.CastlingRights &= unchecked((byte)~(Board.WhiteKingside | Board.WhiteQueenside));
                else
                    board.CastlingRights &= unchecked((byte)~(Board.BlackKingside | Board.BlackQueenside));
            }

            if (move.Piece == PieceType.Rook)
            {
                if (move.From == 0) board.CastlingRights &= unchecked((byte)~Board.WhiteQueenside);
                if (move.From == 7) board.CastlingRights &= unchecked((byte)~Board.WhiteKingside);
                if (move.From == 56) board.CastlingRights &= unchecked((byte)~Board.BlackQueenside);
                if (move.From == 63) board.CastlingRights &= unchecked((byte)~Board.BlackKingside);
            }

            if (move.IsCapture)
            {
                if (move.To == 0) board.CastlingRights &= unchecked((byte)~Board.WhiteQueenside);
                if (move.To == 7) board.CastlingRights &= unchecked((byte)~Board.WhiteKingside);
                if (move.To == 56) board.CastlingRights &= unchecked((byte)~Board.BlackQueenside);
                if (move.To == 63) board.CastlingRights &= unchecked((byte)~Board.BlackKingside);
            }

            byte changedRights = (byte)(oldRights ^ board.CastlingRights);
            if ((changedRights & Board.WhiteKingside) != 0) hash = Zobrist.ToggleCastle(hash, 0);
            if ((changedRights & Board.WhiteQueenside) != 0) hash = Zobrist.ToggleCastle(hash, 1);
            if ((changedRights & Board.BlackKingside) != 0) hash = Zobrist.ToggleCastle(hash, 2);
            if ((changedRights & Board.BlackQueenside) != 0) hash = Zobrist.ToggleCastle(hash, 3);

            // =========================
            // HALF-MOVE CLOCK
            // =========================
            if (move.IsCapture || move.Piece == PieceType.Pawn)
                board.HalfMoveClock = 0;
            else
                board.HalfMoveClock++;

            // =========================
            // FULL MOVE NUMBER
            // =========================
            if (!white) board.FullMoveNumber++;

            // =========================
            // SIDE TO MOVE
            // =========================
            hash = Zobrist.ToggleSide(hash);
            board.ZobristKey = hash;
            board.WhiteToMove = !white;

            return info;
        }

        // =========================
        // UNMAKE MOVE
        // =========================
        public void UnmakeMove(Board board, Move move, UnmakeInfo info)
        {
            board.WhiteToMove = !board.WhiteToMove;
            bool white = board.WhiteToMove;

            board.CastlingRights = info.CastlingRights;
            board.EnPassantSquare = info.EnPassantSquare == UnmakeInfo.NoSquare ? -1 : info.EnPassantSquare;
            board.HalfMoveClock = info.HalfMoveClock;
            board.FullMoveNumber = info.FullMoveNumber;
            board.ZobristKey = info.ZobristKey;

            if (move.PromotionPiece != PieceType.None)
            {
                RemovePieceAt(board, move.To, white);
                PlacePiece(board, move.From, PieceType.Pawn, white);
            }
            else
            {
                MovePiece(board, move.To, move.From, move.Piece, white);
            }

            if (move.IsCapture && !move.IsEnPassant)
                PlacePiece(board, move.To, info.CapturedPiece, !white);

            if (move.IsEnPassant)
                PlacePiece(board, info.CaptureSquare, PieceType.Pawn, !white);

            if (move.IsCastle)
            {
                (int rookFrom, int rookTo) = GetCastlingRookSquares(move.To);
                bool rookWhite = move.To <= 7;
                MovePiece(board, rookTo, rookFrom, PieceType.Rook, rookWhite);
            }
        }

        // =========================
        // NULL MOVE
        // =========================
        public UnmakeInfo MakeNullMove(Board board)
        {
            var info = new UnmakeInfo
            {
                CastlingRights = board.CastlingRights,
                EnPassantSquare = (byte)(board.EnPassantSquare == -1 ? UnmakeInfo.NoSquare : board.EnPassantSquare),
                HalfMoveClock = (ushort)board.HalfMoveClock,
                FullMoveNumber = (ushort)board.FullMoveNumber,
                ZobristKey = board.ZobristKey,
                FromSquare = 0,
                ToSquare = 0,
                MovingPiece = PieceType.None,
                CapturedPiece = PieceType.None,
                CaptureSquare = UnmakeInfo.NoSquare,
                Flags = 0
            };

            ulong hash = board.ZobristKey;
            hash = Zobrist.RemoveEnPassant(hash, board.EnPassantSquare);
            board.EnPassantSquare = -1;

            hash = Zobrist.ToggleSide(hash);
            board.ZobristKey = hash;
            board.WhiteToMove = !board.WhiteToMove;

            return info;
        }

        public void UnmakeNullMove(Board board, UnmakeInfo info)
        {
            board.WhiteToMove = !board.WhiteToMove;
            board.CastlingRights = info.CastlingRights;
            board.EnPassantSquare = info.EnPassantSquare == UnmakeInfo.NoSquare ? -1 : info.EnPassantSquare;
            board.HalfMoveClock = info.HalfMoveClock;
            board.FullMoveNumber = info.FullMoveNumber;
            board.ZobristKey = info.ZobristKey;
        }

        // =========================
        // HELPERS
        // =========================
        private static (int from, int to) GetCastlingRookSquares(int kingTo)
        {
            switch (kingTo)
            {
                case 6: return (7, 5);
                case 2: return (0, 3);
                case 62: return (63, 61);
                case 58: return (56, 59);
                default: throw new InvalidOperationException($"Unexpected castle king destination: {kingTo}");
            }
        }

        private static int PieceIndex(PieceType piece, bool white)
        {
            int idx = piece switch
            {
                PieceType.Pawn => 0,
                PieceType.Knight => 1,
                PieceType.Bishop => 2,
                PieceType.Rook => 3,
                PieceType.Queen => 4,
                PieceType.King => 5,
                _ => throw new ArgumentOutOfRangeException(nameof(piece))
            };
            return white ? idx : idx + 6;
        }

        private static void MovePiece(Board board, int from, int to, PieceType piece, bool white)
        {
            ref ulong bb = ref GetBitboard(board, piece, white);
            bb &= ~(1UL << from);
            bb |= 1UL << to;
        }

        private static void PlacePiece(Board board, int sq, PieceType piece, bool white)
        {
            ref ulong bb = ref GetBitboard(board, piece, white);
            bb |= 1UL << sq;
        }

        private static PieceType RemovePieceAt(Board board, int sq, bool white)
        {
            ulong bit = 1UL << sq;

            Span<PieceType> types = stackalloc[]
            {
                PieceType.Pawn, PieceType.Knight, PieceType.Bishop,
                PieceType.Rook, PieceType.Queen,  PieceType.King
            };

            foreach (var t in types)
            {
                ref ulong bb = ref GetBitboard(board, t, white);
                if ((bb & bit) != 0)
                {
                    bb &= ~bit;
                    return t;
                }
            }

            return PieceType.None;
        }

        private static ref ulong GetBitboard(Board board, PieceType piece, bool white)
            => ref (white ? ref GetWhite(board, piece) : ref GetBlack(board, piece));

        private static ref ulong GetWhite(Board board, PieceType piece)
        {
            switch (piece)
            {
                case PieceType.Pawn: return ref board.WhitePawns;
                case PieceType.Knight: return ref board.WhiteKnights;
                case PieceType.Bishop: return ref board.WhiteBishops;
                case PieceType.Rook: return ref board.WhiteRooks;
                case PieceType.Queen: return ref board.WhiteQueens;
                default: return ref board.WhiteKing;
            }
        }

        private static ref ulong GetBlack(Board board, PieceType piece)
        {
            switch (piece)
            {
                case PieceType.Pawn: return ref board.BlackPawns;
                case PieceType.Knight: return ref board.BlackKnights;
                case PieceType.Bishop: return ref board.BlackBishops;
                case PieceType.Rook: return ref board.BlackRooks;
                case PieceType.Queen: return ref board.BlackQueens;
                default: return ref board.BlackKing;
            }
        }
    }
}