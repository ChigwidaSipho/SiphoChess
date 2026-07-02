using System;
using System.Text;

namespace SiphoChess
{
    /// <summary>
    /// Parses FEN (Forsyth-Edwards Notation) strings into a Board, and
    /// exports a Board back into FEN. Used by UCIHandler for the
    /// "position fen &lt;fen&gt;" command, and useful for debugging /
    /// saving positions from the GUI.
    /// </summary>
    public static class FenParser
    {
        // ─────────────────────────────────────────
        // LOAD — FEN string -> Board
        // ─────────────────────────────────────────
        public static void Load(Board board, string fen)
        {
            if (string.IsNullOrWhiteSpace(fen))
                throw new ArgumentException("FEN string is empty.", nameof(fen));

            string[] fields = fen.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 1)
                throw new ArgumentException($"Malformed FEN: '{fen}'");

            // Clear all bitboards before populating
            board.WhitePawns = board.WhiteKnights = board.WhiteBishops = 0;
            board.WhiteRooks = board.WhiteQueens = board.WhiteKing = 0;
            board.BlackPawns = board.BlackKnights = board.BlackBishops = 0;
            board.BlackRooks = board.BlackQueens = board.BlackKing = 0;

            // ── Field 1: piece placement ──
            string placement = fields[0];
            string[] ranks = placement.Split('/');
            if (ranks.Length != 8)
                throw new ArgumentException($"FEN piece placement must have 8 ranks, got {ranks.Length}: '{fen}'");

            // FEN ranks go 8 -> 1 (top to bottom); our square index 0 = a1, 63 = h8
            for (int rankFromTop = 0; rankFromTop < 8; rankFromTop++)
            {
                int rank = 7 - rankFromTop; // rank 7 = FEN's "rank 8" row, rank 0 = FEN's "rank 1" row
                int file = 0;

                foreach (char c in ranks[rankFromTop])
                {
                    if (char.IsDigit(c))
                    {
                        file += c - '0';
                        continue;
                    }

                    if (file > 7)
                        throw new ArgumentException($"FEN rank overflows 8 files: '{ranks[rankFromTop]}'");

                    int square = rank * 8 + file;
                    PlacePieceFromFenChar(board, square, c);
                    file++;
                }

                if (file != 8)
                    throw new ArgumentException($"FEN rank '{ranks[rankFromTop]}' does not sum to 8 files.");
            }

            // ── Field 2: side to move ──
            board.WhiteToMove = fields.Length > 1
                ? fields[1].Equals("w", StringComparison.OrdinalIgnoreCase)
                : true;

            // ── Field 3: castling rights ──
            board.CastlingRights = 0;
            if (fields.Length > 2 && fields[2] != "-")
            {
                foreach (char c in fields[2])
                {
                    switch (c)
                    {
                        case 'K': board.CastlingRights |= Board.WhiteKingside; break;
                        case 'Q': board.CastlingRights |= Board.WhiteQueenside; break;
                        case 'k': board.CastlingRights |= Board.BlackKingside; break;
                        case 'q': board.CastlingRights |= Board.BlackQueenside; break;
                    }
                }
            }



            // ── Field 4: en passant square ──
            if (fields.Length > 3 && fields[3] != "-")
            {
                string ep = fields[3];
                if (ep.Length != 2)
                    throw new ArgumentException($"Malformed en passant square: '{ep}'");

                int epFile = ep[0] - 'a';
                int epRank = ep[1] - '1';
                board.EnPassantSquare = epRank * 8 + epFile;
            }
            else
            {
                board.EnPassantSquare = -1;
            }

            // ── Field 5: halfmove clock ──
            board.HalfMoveClock = fields.Length > 4 && int.TryParse(fields[4], out int hmc)
                ? hmc
                : 0;

            // ── Field 6: fullmove number ──
            board.FullMoveNumber = fields.Length > 5 && int.TryParse(fields[5], out int fmn)
                ? fmn
                : 1;

            // Recompute Zobrist key from scratch now that the board is fully set
            board.ZobristKey = Zobrist.Hash(board);
        }

        private static void PlacePieceFromFenChar(Board board, int square, char c)
        {
            ulong bit = 1UL << square;
            bool white = char.IsUpper(c);

            switch (char.ToLower(c))
            {
                case 'p': if (white) board.WhitePawns |= bit; else board.BlackPawns |= bit; break;
                case 'n': if (white) board.WhiteKnights |= bit; else board.BlackKnights |= bit; break;
                case 'b': if (white) board.WhiteBishops |= bit; else board.BlackBishops |= bit; break;
                case 'r': if (white) board.WhiteRooks |= bit; else board.BlackRooks |= bit; break;
                case 'q': if (white) board.WhiteQueens |= bit; else board.BlackQueens |= bit; break;
                case 'k': if (white) board.WhiteKing |= bit; else board.BlackKing |= bit; break;
                default:
                    throw new ArgumentException($"Unrecognized FEN piece character: '{c}'");
            }
        }

        // ─────────────────────────────────────────
        // SAVE — Board -> FEN string
        // ─────────────────────────────────────────
        public static string ToFen(Board board)
        {
            var sb = new System.Text.StringBuilder();

            // Piece placement
            for (int rank = 7; rank >= 0; rank--)
            {
                int empty = 0;
                for (int file = 0; file < 8; file++)
                {
                    int sq = rank * 8 + file;
                    ulong bit = 1UL << sq;
                    char? piece = null;

                    if ((board.WhitePawns & bit) != 0) piece = 'P';
                    else if ((board.WhiteKnights & bit) != 0) piece = 'N';
                    else if ((board.WhiteBishops & bit) != 0) piece = 'B';
                    else if ((board.WhiteRooks & bit) != 0) piece = 'R';
                    else if ((board.WhiteQueens & bit) != 0) piece = 'Q';
                    else if ((board.WhiteKing & bit) != 0) piece = 'K';
                    else if ((board.BlackPawns & bit) != 0) piece = 'p';
                    else if ((board.BlackKnights & bit) != 0) piece = 'n';
                    else if ((board.BlackBishops & bit) != 0) piece = 'b';
                    else if ((board.BlackRooks & bit) != 0) piece = 'r';
                    else if ((board.BlackQueens & bit) != 0) piece = 'q';
                    else if ((board.BlackKing & bit) != 0) piece = 'k';

                    if (piece == null) { empty++; }
                    else
                    {
                        if (empty > 0) { sb.Append(empty); empty = 0; }
                        sb.Append(piece.Value);
                    }
                }
                if (empty > 0) sb.Append(empty);
                if (rank > 0) sb.Append('/');
            }

            sb.Append(board.WhiteToMove ? " w " : " b ");
            sb.Append("- - 0 1"); // Simplified: castling/en passant not critical for tuning
            return sb.ToString();
        }

        private static char? FenCharAt(Board board, int square)
        {
            ulong bit = 1UL << square;

            if ((board.WhitePawns & bit) != 0) return 'P';
            if ((board.WhiteKnights & bit) != 0) return 'N';
            if ((board.WhiteBishops & bit) != 0) return 'B';
            if ((board.WhiteRooks & bit) != 0) return 'R';
            if ((board.WhiteQueens & bit) != 0) return 'Q';
            if ((board.WhiteKing & bit) != 0) return 'K';

            if ((board.BlackPawns & bit) != 0) return 'p';
            if ((board.BlackKnights & bit) != 0) return 'n';
            if ((board.BlackBishops & bit) != 0) return 'b';
            if ((board.BlackRooks & bit) != 0) return 'r';
            if ((board.BlackQueens & bit) != 0) return 'q';
            if ((board.BlackKing & bit) != 0) return 'k';

            return null;
        }

        internal static Board Parse(string fen)
        {
            throw new NotImplementedException();
        }

    }
}
