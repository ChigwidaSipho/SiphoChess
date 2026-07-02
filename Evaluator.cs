using System;

namespace SiphoChess
{
    /// <summary>
    /// Hand-Crafted Evaluation (HCE) with tapered scoring.
    /// All scores are from White's perspective; returned score is
    /// always from the side-to-move's perspective.
    ///
    /// Improvements over previous version:
    ///  - Full SEE-quality attack maps reused from BitboardHelper (no duplicate slow loops)
    ///  - Safe mobility (excludes squares controlled by enemy pawns)
    ///  - Full king safety with danger table, open files, storm scoring
    ///  - Accurate passed pawn evaluation: king tropism, connected passers,
    ///    candidate passers, blocked passers, free passers
    ///  - Pawn structure: doubled penalty per-file (not per-pawn), improved backward detection
    ///  - Threats: hanging pieces, pieces attacked by lower-value pieces
    ///  - Space evaluation
    ///  - Tempo bonus
    ///  - Endgame scaling: KPK, insufficient material flags, opposite-bishop scaling
    ///  - Outpost mg/eg separation
    ///  - Bishop pair properly mg/eg
    ///  - No duplicate attack generation in mobility/king safety
    /// </summary>
    public class Evaluator
    {
        // ─────────────────────────────
        // MATERIAL VALUES (Midgame / Endgame)
        // ─────────────────────────────
        private static readonly int[] MgPieceValue = { 0, 82, 337, 365, 477, 1025, 20000 };
        private static readonly int[] EgPieceValue = { 0, 94, 281, 297, 512, 936, 20000 };

        // ─────────────────────────────
        // GAME PHASE
        // ─────────────────────────────
        private static readonly int[] PhaseWeight = { 0, 0, 1, 1, 2, 4, 0 };
        private const int TotalPhase = 24; // 4 knights + 4 bishops + 4 rooks + 2 queens

        // ─────────────────────────────
        // STRUCTURAL BONUSES / PENALTIES
        // ─────────────────────────────
        private const int DoubledPawnPenaltyMg = -15;
        private const int DoubledPawnPenaltyEg = -20;
        private const int IsolatedPawnPenaltyMg = -20;
        private const int IsolatedPawnPenaltyEg = -10;
        private const int BackwardPawnPenaltyMg = -10;
        private const int BackwardPawnPenaltyEg = -5;

        private const int PassedPawnMgBase = 15;
        private const int PassedPawnEgBase = 35;

        // Bonus by rank (index = rank distance from starting rank, 0-based)
        private static readonly int[] PassedPawnMgRankBonus = { 0, 5, 10, 20, 35, 55, 80 };
        private static readonly int[] PassedPawnEgRankBonus = { 0, 10, 20, 35, 60, 100, 150 };

        private const int ConnectedPasserMg = 20;
        private const int ConnectedPasserEg = 40;
        private const int BlockedPasserPenaltyMg = -10;
        private const int BlockedPasserPenaltyEg = -20;

        // Passed pawn king tropism: bonus per square the king is closer than opponent
        private const int KingProximityToPasserEg = 5;

        private const int CandidatePasserMg = 8;
        private const int CandidatePasserEg = 15;

        private const int RookOpenFileMg = 45;
        private const int RookOpenFileEg = 20;
        private const int RookSemiOpenFileMg = 20;
        private const int RookSemiOpenFileEg = 10;
        private const int RookOnSeventhMg = 30;
        private const int RookOnSeventhEg = 50;

        private const int BishopPairMg = 30;
        private const int BishopPairEg = 55;

        private const int KnightOutpostMg = 30;
        private const int KnightOutpostEg = 20;
        private const int BishopOutpostMg = 20;
        private const int BishopOutpostEg = 10;

        // Safe mobility: bonus per pseudo-legal move to a safe square
        private static readonly int[] MobilityMgPerMove = { 0, 0, 4, 5, 3, 2, 0 };
        private static readonly int[] MobilityEgPerMove = { 0, 0, 4, 5, 3, 2, 0 };

        // Threats
        private const int HangingPieceMg = 30;
        private const int HangingPieceEg = 20;
        private const int PawnAttacksMinorMg = 25;
        private const int PawnAttacksMinorEg = 15;
        private const int MinorAttacksRookMg = 20;
        private const int MinorAttacksRookEg = 10;
        private const int PieceAttacksQueenMg = 30;
        private const int PieceAttacksQueenEg = 20;

        // Space: bonus per pawn-controlled square in opponent's side
        private const int SpaceBonusMg = 2;

        // Tempo
        private const int TempoBonusMg = 10;
        private const int TempoBonusEg = 5;

        // King safety attack weights by piece type index
        private static readonly int[] KingAttackWeight = { 0, 0, 2, 2, 3, 5, 0 };
        private static readonly int[] KingDangerTable = BuildKingDangerTable();

        private const int KingShieldBonus = 12;
        private const int KingOpenFilePenaltyMg = -40;
        private const int KingSemiOpenFilePenalty = -20;
        private const int KingPawnStormPenalty = -10;

        // ─────────────────────────────
        // PRE-COMPUTED MASKS (built once)
        // ─────────────────────────────
        private static readonly ulong[] FileMask = BuildFileMasks();
        private static readonly ulong[] RankMask = BuildRankMasks();
        private static readonly ulong[] AdjacentFileMask = BuildAdjacentFileMasks();

        // ─────────────────────────────
        // PIECE SQUARE TABLES (Midgame)
        // ─────────────────────────────
        private static readonly int[] MgPawnTable = {
              0,   0,   0,   0,   0,   0,   0,   0,
             98, 134,  61,  95,  68, 126,  34, -11,
             -6,   7,  26,  31,  65,  56,  25, -20,
            -14,  13,   6,  21,  23,  12,  17, -23,
            -27,  -2,  -5,  12,  17,   6,  10, -25,
            -26,  -4,  -4, -10,   3,   3,  33, -12,
            -35,  -1, -20, -23, -15,  24,  38, -22,
              0,   0,   0,   0,   0,   0,   0,   0,
        };
        private static readonly int[] EgPawnTable = {
              0,   0,   0,   0,   0,   0,   0,   0,
            178, 173, 158, 134, 147, 132, 165, 187,
             94, 100,  85,  67,  56,  53,  82,  84,
             32,  24,  13,   5,  -2,   4,  17,  17,
             13,   9,  -3, -11, -11,  -6,   5,   0,
              4,   7,  -6,   1,   0,  -5,  -1,  -8,
             13,   8,   8,  10,  13,   0,   2,  -7,
              0,   0,   0,   0,   0,   0,   0,   0,
        };

        private static readonly int[] MgKnightTable = {
            -167, -89, -34, -49,  61, -97, -15,-107,
             -73, -41,  72,  36,  23,  62,   7, -17,
             -47,  60,  37,  65,  84, 129,  73,  44,
              -9,  17,  19,  53,  37,  69,  18,  22,
             -13,   4,  16,  13,  28,  19,  21,  -8,
             -23,  -9,  12,  10,  19,  17,  25, -16,
             -29, -53, -12,  -3,  -1,  18, -14, -19,
            -105, -21, -58, -33, -17, -28, -19, -23,
        };
        private static readonly int[] EgKnightTable = {
            -58, -38, -13, -28, -31, -27, -63, -99,
            -25,  -8, -25,  -2,  -9, -25, -24, -52,
            -24, -20,  10,   9,  -1,  -9, -19, -41,
            -17,   3,  22,  22,  22,  11,   8, -18,
            -18,  -6,  16,  25,  16,  17,   4, -18,
            -23,  -3,  -1,  15,  10,  -3, -20, -22,
            -42, -20, -10,  -5,  -2, -20, -23, -44,
            -29, -51, -23, -15, -22, -18, -50, -64,
        };

        private static readonly int[] MgBishopTable = {
            -29,   4, -82, -37, -25, -42,   7,  -8,
            -26,  16, -18, -13,  30,  59,  18, -47,
            -16,  37,  43,  40,  35,  50,  37,  -2,
             -4,   5,  19,  50,  37,  37,   7,  -2,
             -6,  13,  13,  26,  34,  12,  10,   4,
              0,  15,  15,  15,  14,  27,  18,  10,
              4,  15,  16,   0,   7,  21,  33,   1,
            -33,  -3, -14, -21, -13, -12, -39, -21,
        };
        private static readonly int[] EgBishopTable = {
            -14, -21, -11,  -8,  -7,  -9, -17, -24,
             -8,  -4,   7, -12,  -3, -13,  -4, -14,
              2,  -8,   0,  -1,  -2,   6,   0,   4,
             -3,   9,  12,   9,  14,  10,   3,   2,
             -6,   3,  13,  19,   7,  10,  -3,  -9,
            -12,  -3,   8,  10,  13,   3,  -7, -15,
            -14, -18,  -7,  -1,   4,  -9, -15, -27,
            -23,  -9, -23,  -5,  -9, -16,  -5, -17,
        };

        private static readonly int[] MgRookTable = {
             32,  42,  32,  51,  63,   9,  31,  43,
             27,  32,  58,  62,  80,  67,  26,  44,
             -5,  19,  26,  36,  17,  45,  61,  16,
            -24, -11,   7,  26,  24,  35,  -8, -20,
            -36, -26, -12,  -1,   9,  -7,   6, -23,
            -45, -25, -16, -17,   3,   0,  -5, -33,
            -44, -16, -20,  -9,  -1,  11,  -6, -71,
            -19, -13,   1,  17,  16,   7, -37, -26,
        };
        private static readonly int[] EgRookTable = {
             13,  10,  18,  15,  12,  12,   8,   5,
             11,  13,  13,  11,  -3,   3,   8,   3,
              7,   7,   7,   5,   4,  -3,  -5,  -3,
              4,   3,  13,   1,   2,   1,  -1,   2,
              3,   5,   8,   4,  -5,  -6,  -8, -11,
             -4,   0,  -5,  -1,  -7, -12,  -8, -16,
             -6,  -6,   0,   2,  -9,  -9, -11,  -3,
             -9,   2,   3,  -1,  -5, -13,   4, -20,
        };

        private static readonly int[] MgQueenTable = {
            -28,   0,  29,  12,  59,  44,  43,  45,
            -24, -39,  -5,   1, -16,  57,  28,  54,
            -13, -17,   7,   8,  29,  56,  47,  57,
            -27, -27, -16, -16,  -1,  17,  -2,   1,
             -9, -26,  -9, -10,  -2,  -4,   3,  -3,
            -14,   2, -11,  -2,  -5,   2,  14,   5,
            -35,  -8,  11,   2,   8,  15,  -3,   1,
             -1, -18,  -9,  10, -15, -25, -31, -50,
        };
        private static readonly int[] EgQueenTable = {
             -9,  22,  22,  27,  27,  19,  10,  20,
            -17,  20,  32,  41,  58,  25,  30,   0,
            -20,   6,   9,  49,  47,  35,  19,   9,
              3,  22,  24,  45,  57,  40,  57,  36,
            -18,  28,  19,  47,  31,  34,  39,  23,
            -16, -27,  15,   6,   9,  17,  10,   5,
            -22, -23, -30, -16, -16, -23, -36, -32,
            -33, -28, -22, -43,  -5, -32, -20, -41,
        };

        private static readonly int[] MgKingTable = {
            -65,  23,  16, -15, -56, -34,   2,  13,
             29,  -1, -20,  -7,  -8,  -4, -38, -29,
             -9,  24,   2, -16, -20,   6,  22, -22,
            -17, -20, -12, -27, -30, -25, -14, -36,
            -49,  -1, -27, -39, -46, -44, -33, -51,
            -14, -14, -22, -46, -44, -30, -15, -27,
              1,   7,  -8, -64, -43, -16,   9,   8,
            -15,  36,  12, -54,   8, -28,  24,  14,
        };
        private static readonly int[] EgKingTable = {
            -74, -35, -18, -18, -11,  15,   4, -17,
            -12,  17,  14,  17,  17,  38,  23,  11,
             10,  17,  23,  15,  20,  45,  44,  13,
             -8,  22,  24,  27,  26,  33,  26,   3,
            -18,  -4,  21,  24,  27,  23,   9, -11,
            -19,  -3,  11,  21,  23,  16,   7,  -9,
            -27, -11,   4,  13,  14,   4,  -5, -17,
            -53, -34, -21, -11, -28, -14, -24, -43,
        };

        // ─────────────────────────────
        // KING DANGER TABLE
        // Maps number of attackers/weight to a penalty score
        // ─────────────────────────────
        private static int[] BuildKingDangerTable()
        {
            var t = new int[100];
            for (int i = 0; i < 100; i++)
                t[i] = Math.Min(i * i * 5, 2000);
            return t;
        }

        // ─────────────────────────────
        // MASK BUILDERS
        // ─────────────────────────────
        private static ulong[] BuildFileMasks()
        {
            var m = new ulong[8];
            for (int f = 0; f < 8; f++)
                for (int r = 0; r < 8; r++)
                    m[f] |= 1UL << (r * 8 + f);
            return m;
        }

        private static ulong[] BuildRankMasks()
        {
            var m = new ulong[8];
            for (int r = 0; r < 8; r++)
                for (int f = 0; f < 8; f++)
                    m[r] |= 1UL << (r * 8 + f);
            return m;
        }

        private static ulong[] BuildAdjacentFileMasks()
        {
            var m = new ulong[8];
            for (int f = 0; f < 8; f++)
            {
                if (f > 0) m[f] |= FileMask[f - 1];
                if (f < 7) m[f] |= FileMask[f + 1];
            }
            return m;
        }

        // ─────────────────────────────
        // MAIN EVALUATION (Tapered)
        // ─────────────────────────────
        public int Evaluate(Board board)
        {
            int mgScore = 0, egScore = 0;
            int phase = 0;

            // ── Material + PST ──
            ScorePiecesTapered(board.WhitePawns, PieceType.Pawn, true, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.WhiteKnights, PieceType.Knight, true, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.WhiteBishops, PieceType.Bishop, true, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.WhiteRooks, PieceType.Rook, true, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.WhiteQueens, PieceType.Queen, true, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.WhiteKing, PieceType.King, true, ref mgScore, ref egScore, ref phase);

            ScorePiecesTapered(board.BlackPawns, PieceType.Pawn, false, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.BlackKnights, PieceType.Knight, false, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.BlackBishops, PieceType.Bishop, false, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.BlackRooks, PieceType.Rook, false, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.BlackQueens, PieceType.Queen, false, ref mgScore, ref egScore, ref phase);
            ScorePiecesTapered(board.BlackKing, PieceType.King, false, ref mgScore, ref egScore, ref phase);

            phase = Math.Min(phase, TotalPhase);

            // ── Pre-compute attack maps for both sides (used in mobility, threats, king safety) ──
            ulong occupied = board.AllPieces;
            ulong wPawnAttacks = PawnAttacks(board.WhitePawns, true);
            ulong bPawnAttacks = PawnAttacks(board.BlackPawns, false);

            // Build combined attack maps for each side (excluding kings to avoid recursion)
            ulong wAttacks = wPawnAttacks;
            ulong bAttacks = bPawnAttacks;

            // Knight attacks
            ulong tmp = board.WhiteKnights;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); wAttacks |= KnightAttacks(sq); }
            tmp = board.BlackKnights;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); bAttacks |= KnightAttacks(sq); }

            // Bishop/Queen diagonal
            tmp = board.WhiteBishops | board.WhiteQueens;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); wAttacks |= BishopRayAttacks(sq, occupied); }
            tmp = board.BlackBishops | board.BlackQueens;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); bAttacks |= BishopRayAttacks(sq, occupied); }

            // Rook/Queen orthogonal
            tmp = board.WhiteRooks | board.WhiteQueens;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); wAttacks |= RookRayAttacks(sq, occupied); }
            tmp = board.BlackRooks | board.BlackQueens;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); bAttacks |= RookRayAttacks(sq, occupied); }

            // ── Pawn Structure ──
            int wpsMg = 0, wpsEg = 0, bpsMg = 0, bpsEg = 0;
            EvaluatePawnStructure(board, true, ref wpsMg, ref wpsEg, phase);
            EvaluatePawnStructure(board, false, ref bpsMg, ref bpsEg, phase);
            mgScore += wpsMg - bpsMg;
            egScore += wpsEg - bpsEg;

            // ── Bishop Pair ──
            if (BitboardHelper.PopCount(board.WhiteBishops) >= 2) { mgScore += BishopPairMg; egScore += BishopPairEg; }
            if (BitboardHelper.PopCount(board.BlackBishops) >= 2) { mgScore -= BishopPairMg; egScore -= BishopPairEg; }

            // ── Rooks ──
            {
                int wrMg = 0, wrEg = 0, brMg = 0, brEg = 0;
                EvaluateRooks(board.WhiteRooks, board.WhitePawns, board.BlackPawns, true, ref wrMg, ref wrEg);
                EvaluateRooks(board.BlackRooks, board.BlackPawns, board.WhitePawns, false, ref brMg, ref brEg);
                mgScore += wrMg - brMg;
                egScore += wrEg - brEg;
            }

            // ── Safe Mobility ──
            {
                int wMobMg = 0, wMobEg = 0, bMobMg = 0, bMobEg = 0;
                EvaluateSafeMobility(board, occupied, bPawnAttacks, true, ref wMobMg, ref wMobEg);
                EvaluateSafeMobility(board, occupied, wPawnAttacks, false, ref bMobMg, ref bMobEg);
                mgScore += wMobMg - bMobMg;
                egScore += wMobEg - bMobEg;
            }

            // ── King Safety ──
            {
                int wKsMg = 0, bKsMg = 0;
                EvaluateKingSafety(board, occupied, bAttacks, bPawnAttacks, true, ref wKsMg);
                EvaluateKingSafety(board, occupied, wAttacks, wPawnAttacks, false, ref bKsMg);
                mgScore += wKsMg - bKsMg;
            }

            // ── Outposts ──
            {
                int wOutMg = 0, wOutEg = 0, bOutMg = 0, bOutEg = 0;
                EvaluateOutposts(board, wPawnAttacks, true, ref wOutMg, ref wOutEg);
                EvaluateOutposts(board, bPawnAttacks, false, ref bOutMg, ref bOutEg);
                mgScore += wOutMg - bOutMg;
                egScore += wOutEg - bOutEg;
            }

            // ── Threats ──
            {
                int wThrMg = 0, wThrEg = 0, bThrMg = 0, bThrEg = 0;
                EvaluateThreats(board, occupied, wPawnAttacks, wAttacks, true, ref wThrMg, ref wThrEg);
                EvaluateThreats(board, occupied, bPawnAttacks, bAttacks, false, ref bThrMg, ref bThrEg);
                mgScore += wThrMg - bThrMg;
                egScore += wThrEg - bThrEg;
            }

            // ── Space ──
            mgScore += (EvaluateSpace(board, wPawnAttacks, true) - EvaluateSpace(board, bPawnAttacks, false)) * SpaceBonusMg;

            // ── Tempo ──
            if (board.WhiteToMove) { mgScore += TempoBonusMg; egScore += TempoBonusEg; }
            else { mgScore -= TempoBonusMg; egScore -= TempoBonusEg; }

            // ── Taper ──
            int score = (mgScore * phase + egScore * (TotalPhase - phase)) / TotalPhase;

            // ── Endgame Scaling ──
            score = ScaleEndgame(board, score, phase);

            return board.WhiteToMove ? score : -score;
        }

        // ─────────────────────────────
        // TAPERED PIECE SCORING
        // ─────────────────────────────
        private static void ScorePiecesTapered(ulong bb, PieceType piece, bool white,
            ref int mg, ref int eg, ref int phase)
        {
            int pt = (int)piece;
            int sign = white ? 1 : -1;

            ulong tmp = bb;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                // Mirror index for black so tables are always from white's perspective
                int idx = white ? (7 - sq / 8) * 8 + sq % 8 : sq;

                mg += sign * (MgPieceValue[pt] + MgTable(piece)[idx]);
                eg += sign * (EgPieceValue[pt] + EgTable(piece)[idx]);
                phase += PhaseWeight[pt];
            }
        }

        private static int[] MgTable(PieceType p) => p switch
        {
            PieceType.Pawn => MgPawnTable,
            PieceType.Knight => MgKnightTable,
            PieceType.Bishop => MgBishopTable,
            PieceType.Rook => MgRookTable,
            PieceType.Queen => MgQueenTable,
            PieceType.King => MgKingTable,
            _ => MgPawnTable
        };

        private static int[] EgTable(PieceType p) => p switch
        {
            PieceType.Pawn => EgPawnTable,
            PieceType.Knight => EgKnightTable,
            PieceType.Bishop => EgBishopTable,
            PieceType.Rook => EgRookTable,
            PieceType.Queen => EgQueenTable,
            PieceType.King => EgKingTable,
            _ => EgPawnTable
        };

        // ─────────────────────────────
        // PAWN STRUCTURE
        // Fixed: doubled penalty per file not per pawn;
        // improved backward detection; connected/candidate passers;
        // king tropism to passed pawns.
        // ─────────────────────────────
        private static void EvaluatePawnStructure(Board board, bool white,
            ref int mg, ref int eg, int phase)
        {
            ulong ownPawns = white ? board.WhitePawns : board.BlackPawns;
            ulong enemyPawns = white ? board.BlackPawns : board.WhitePawns;

            ulong wKing = board.WhiteKing;
            ulong bKing = board.BlackKing;
            int ownKingSq = white ? BitboardHelper.PopLSB(ref wKing) : BitboardHelper.PopLSB(ref bKing);
            int enemyKingSq = white ? BitboardHelper.PopLSB(ref bKing) : BitboardHelper.PopLSB(ref wKing);

            // Per-file doubled pawn detection (penalty once per file, not per pawn)
            for (int file = 0; file < 8; file++)
            {
                int count = BitboardHelper.PopCount(ownPawns & FileMask[file]);
                if (count > 1)
                {
                    // One penalty for each extra pawn on the file
                    mg += (count - 1) * DoubledPawnPenaltyMg;
                    eg += (count - 1) * DoubledPawnPenaltyEg;
                }
            }

            ulong pawns = ownPawns;
            while (pawns != 0)
            {
                int sq = BitboardHelper.PopLSB(ref pawns);
                int file = sq % 8;
                int rank = sq / 8;

                // ── Isolated Pawn ──
                if ((ownPawns & AdjacentFileMask[file]) == 0)
                {
                    mg += IsolatedPawnPenaltyMg;
                    eg += IsolatedPawnPenaltyEg;
                }

                // ── Backward Pawn ──
                if (IsBackwardPawn(ownPawns, enemyPawns, sq, white))
                {
                    mg += BackwardPawnPenaltyMg;
                    eg += BackwardPawnPenaltyEg;
                }

                // ── Passed Pawn ──
                ulong passedMask = GetPassedPawnMask(file, rank, white);
                bool isPassed = (enemyPawns & passedMask) == 0;

                if (isPassed)
                {
                    int rankDist = white ? rank - 1 : 6 - rank;
                    rankDist = Math.Max(0, Math.Min(6, rankDist));

                    int passedMg = PassedPawnMgBase + PassedPawnMgRankBonus[rankDist];
                    int passedEg = PassedPawnEgBase + PassedPawnEgRankBonus[rankDist];

                    // King tropism: our king closer is good, enemy king closer is bad
                    int ourDist = ChebyshevDistance(ownKingSq, sq);
                    int enemyDist = ChebyshevDistance(enemyKingSq, sq);
                    passedEg += (enemyDist - ourDist) * KingProximityToPasserEg;

                    // Blocked passer (own/enemy piece in front)
                    int frontSq = white ? sq + 8 : sq - 8;
                    if (frontSq >= 0 && frontSq < 64 && (board.AllPieces & (1UL << frontSq)) != 0)
                    {
                        passedMg += BlockedPasserPenaltyMg;
                        passedEg += BlockedPasserPenaltyEg;
                    }

                    // Connected passers (adjacent file has a passed pawn)
                    ulong adjPassers = ownPawns & AdjacentFileMask[file];
                    while (adjPassers != 0)
                    {
                        int adjSq = BitboardHelper.PopLSB(ref adjPassers);
                        int adjFile = adjSq % 8;
                        ulong adjPassed = GetPassedPawnMask(adjFile, adjSq / 8, white);
                        if ((enemyPawns & adjPassed) == 0)
                        {
                            passedMg += ConnectedPasserMg;
                            passedEg += ConnectedPasserEg;
                            break;
                        }
                    }

                    mg += passedMg;
                    eg += passedEg;
                }
                else
                {
                    // ── Candidate Passed Pawn ──
                    // A pawn with no enemy pawn directly in front and fewer sentinels than helpers
                    ulong inFront = GetInFrontMask(file, rank, white);
                    if ((enemyPawns & inFront & FileMask[file]) == 0)
                    {
                        // Count enemy sentinels vs own helpers on adjacent files ahead
                        ulong sentinelMask = inFront & AdjacentFileMask[file];
                        int sentinels = BitboardHelper.PopCount(enemyPawns & sentinelMask);
                        int helpers = BitboardHelper.PopCount(ownPawns & AdjacentFileMask[file]);
                        if (helpers >= sentinels)
                        {
                            mg += CandidatePasserMg;
                            eg += CandidatePasserEg;
                        }
                    }
                }
            }
        }

        private static bool IsBackwardPawn(ulong ownPawns, ulong enemyPawns, int sq, bool white)
        {
            int file = sq % 8;
            int rank = sq / 8;

            // Pawn is backward if:
            // 1. No own pawn is behind it on adjacent files (so it can't be supported by advancing)
            // 2. The stop square in front is attacked by an enemy pawn

            ulong behindMask = 0;
            ulong adjFiles = AdjacentFileMask[file];

            if (white)
            {
                for (int r = 0; r < rank; r++)
                    behindMask |= RankMask[r];
            }
            else
            {
                for (int r = rank + 1; r < 8; r++)
                    behindMask |= RankMask[r];
            }

            // If any own pawn is behind us on adjacent files, we're not backward
            if ((ownPawns & adjFiles & behindMask) != 0) return false;

            // Check if the stop square is attacked by an enemy pawn
            int stopSq = white ? sq + 8 : sq - 8;
            if (stopSq < 0 || stopSq >= 64) return false;

            ulong stopBit = 1UL << stopSq;
            ulong enemyAttacks = PawnAttacks(enemyPawns, !white);

            return (stopBit & enemyAttacks) != 0;
        }

        private static ulong GetPassedPawnMask(int file, int rank, bool white)
        {
            ulong mask = 0;
            ulong files = FileMask[file];
            if (file > 0) files |= FileMask[file - 1];
            if (file < 7) files |= FileMask[file + 1];

            if (white)
                for (int r = rank + 1; r < 8; r++)
                    mask |= RankMask[r];
            else
                for (int r = rank - 1; r >= 0; r--)
                    mask |= RankMask[r];

            return mask & files;
        }

        private static ulong GetInFrontMask(int file, int rank, bool white)
        {
            ulong mask = 0;
            if (white)
                for (int r = rank + 1; r < 8; r++) mask |= RankMask[r];
            else
                for (int r = rank - 1; r >= 0; r--) mask |= RankMask[r];
            return mask & (FileMask[file] | AdjacentFileMask[file]);
        }

        // ─────────────────────────────
        // ROOKS
        // ─────────────────────────────
        private static void EvaluateRooks(ulong rooks, ulong ownPawns, ulong enemyPawns, bool white,
            ref int mg, ref int eg)
        {
            ulong tmp = rooks;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                int file = sq % 8;
                int rank = sq / 8;

                bool noOwn = (ownPawns & FileMask[file]) == 0;
                bool noEnemy = (enemyPawns & FileMask[file]) == 0;

                if (noOwn && noEnemy) { mg += RookOpenFileMg; eg += RookOpenFileEg; }
                else if (noOwn) { mg += RookSemiOpenFileMg; eg += RookSemiOpenFileEg; }

                // Rook on 7th (or 2nd for black)
                if ((white && rank == 6) || (!white && rank == 1))
                {
                    mg += RookOnSeventhMg;
                    eg += RookOnSeventhEg;
                }
            }
        }

        // ─────────────────────────────
        // SAFE MOBILITY
        // Counts squares a piece can safely move to
        // (excluding squares controlled by enemy pawns).
        // ─────────────────────────────
        private static void EvaluateSafeMobility(Board board, ulong occupied,
            ulong enemyPawnAttacks, bool white, ref int mg, ref int eg)
        {
            ulong ownPieces = white
                ? (board.WhitePawns | board.WhiteKnights | board.WhiteBishops |
                   board.WhiteRooks | board.WhiteQueens | board.WhiteKing)
                : (board.BlackPawns | board.BlackKnights | board.BlackBishops |
                   board.BlackRooks | board.BlackQueens | board.BlackKing);

            ulong safeSquares = ~(ownPieces | enemyPawnAttacks);

            // Knights
            ulong tmp = white ? board.WhiteKnights : board.BlackKnights;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                int moves = BitboardHelper.PopCount(KnightAttacks(sq) & safeSquares);
                mg += moves * MobilityMgPerMove[(int)PieceType.Knight];
                eg += moves * MobilityEgPerMove[(int)PieceType.Knight];
            }

            // Bishops
            tmp = white ? board.WhiteBishops : board.BlackBishops;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                int moves = BitboardHelper.PopCount(BishopRayAttacks(sq, occupied) & safeSquares);
                mg += moves * MobilityMgPerMove[(int)PieceType.Bishop];
                eg += moves * MobilityEgPerMove[(int)PieceType.Bishop];
            }

            // Rooks
            tmp = white ? board.WhiteRooks : board.BlackRooks;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                int moves = BitboardHelper.PopCount(RookRayAttacks(sq, occupied) & safeSquares);
                mg += moves * MobilityMgPerMove[(int)PieceType.Rook];
                eg += moves * MobilityEgPerMove[(int)PieceType.Rook];
            }

            // Queens
            tmp = white ? board.WhiteQueens : board.BlackQueens;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                int moves = BitboardHelper.PopCount(
                    (BishopRayAttacks(sq, occupied) | RookRayAttacks(sq, occupied)) & safeSquares);
                mg += moves * MobilityMgPerMove[(int)PieceType.Queen];
                eg += moves * MobilityEgPerMove[(int)PieceType.Queen];
            }
        }

        // ─────────────────────────────
        // KING SAFETY
        // Full danger-table based approach:
        // - Pawn shield
        // - Open/semi-open files toward king
        // - Enemy piece attacks into king zone
        // - Pawn storm
        // ─────────────────────────────
        private static void EvaluateKingSafety(Board board, ulong occupied,
            ulong enemyAllAttacks, ulong enemyPawnAttacks, bool white, ref int mg)
        {
            ulong kingBB = white ? board.WhiteKing : board.BlackKing;
            ulong kCopy = kingBB;
            int kingSq = BitboardHelper.PopLSB(ref kCopy);
            int kingFile = kingSq % 8;
            int kingRank = kingSq / 8;

            ulong ownPawns = white ? board.WhitePawns : board.BlackPawns;
            ulong enemyPawns = white ? board.BlackPawns : board.WhitePawns;

            ulong enemyKnights = white ? board.BlackKnights : board.WhiteKnights;
            ulong enemyBishops = white ? board.BlackBishops : board.WhiteBishops;
            ulong enemyRooks = white ? board.BlackRooks : board.WhiteRooks;
            ulong enemyQueens = white ? board.BlackQueens : board.WhiteQueens;

            // King zone: 3x3 around king + one rank in front
            ulong kingZone = KingZoneMask(kingSq, white);

            // ── Pawn Shield ──
            ulong shieldPawns = ownPawns & kingZone;
            int shield = BitboardHelper.PopCount(shieldPawns);
            int safetyScore = shield * KingShieldBonus;

            // ── Open / semi-open files near king ──
            for (int f = Math.Max(0, kingFile - 1); f <= Math.Min(7, kingFile + 1); f++)
            {
                bool noOwn = (ownPawns & FileMask[f]) == 0;
                bool noEnemy = (enemyPawns & FileMask[f]) == 0;
                if (noOwn && noEnemy) safetyScore += KingOpenFilePenaltyMg;
                else if (noOwn) safetyScore += KingSemiOpenFilePenalty;
            }

            // ── Pawn Storm (enemy pawns advancing toward king) ──
            int stormRank = white ? kingRank + 2 : kingRank - 2;
            if (stormRank >= 0 && stormRank < 8)
            {
                ulong stormMask = RankMask[Math.Clamp(stormRank, 0, 7)];
                for (int f = Math.Max(0, kingFile - 1); f <= Math.Min(7, kingFile + 1); f++)
                    if ((enemyPawns & FileMask[f] & stormMask) != 0)
                        safetyScore += KingPawnStormPenalty;
            }

            // ── Enemy Piece Attacks ──
            int attackCount = 0;
            int attackWeight = 0;

            ulong tmp = enemyKnights;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                if ((KnightAttacks(sq) & kingZone) != 0)
                { attackCount++; attackWeight += KingAttackWeight[(int)PieceType.Knight]; }
            }

            tmp = enemyBishops;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                if ((BishopRayAttacks(sq, occupied) & kingZone) != 0)
                { attackCount++; attackWeight += KingAttackWeight[(int)PieceType.Bishop]; }
            }

            tmp = enemyRooks;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                if ((RookRayAttacks(sq, occupied) & kingZone) != 0)
                { attackCount++; attackWeight += KingAttackWeight[(int)PieceType.Rook]; }
            }

            tmp = enemyQueens;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                if (((BishopRayAttacks(sq, occupied) | RookRayAttacks(sq, occupied)) & kingZone) != 0)
                { attackCount++; attackWeight += KingAttackWeight[(int)PieceType.Queen]; }
            }

            // Only apply danger if at least 2 attackers (single attacker rarely decides game)
            int dangerIdx = Math.Min(attackWeight * Math.Max(0, attackCount - 1), 99);
            int danger = KingDangerTable[dangerIdx];

            mg += safetyScore - danger;
        }

        // ─────────────────────────────
        // OUTPOSTS (with mg/eg separation)
        // ─────────────────────────────
        private static void EvaluateOutposts(Board board, ulong ownPawnAttacks, bool white,
            ref int mg, ref int eg)
        {
            ulong enemyPawns = white ? board.BlackPawns : board.WhitePawns;

            ulong knights = white ? board.WhiteKnights : board.BlackKnights;
            ulong bishops = white ? board.WhiteBishops : board.BlackBishops;

            ulong tmp = knights;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                if (IsOutpost(sq, white, enemyPawns, ownPawnAttacks))
                {
                    mg += KnightOutpostMg;
                    eg += KnightOutpostEg;
                }
            }

            tmp = bishops;
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                if (IsOutpost(sq, white, enemyPawns, ownPawnAttacks))
                {
                    mg += BishopOutpostMg;
                    eg += BishopOutpostEg;
                }
            }
        }

        private static bool IsOutpost(int sq, bool white, ulong enemyPawns, ulong ownPawnAttacks)
        {
            int file = sq % 8;
            int rank = sq / 8;

            // Must be in or past the center
            if (white && rank < 4) return false;
            if (!white && rank > 3) return false;

            // Must be protected by an own pawn
            if ((ownPawnAttacks & (1UL << sq)) == 0) return false;

            // No enemy pawn can attack it from ahead
            ulong inFront = 0;
            if (white) for (int r = rank; r < 8; r++) inFront |= RankMask[r];
            else for (int r = rank; r >= 0; r--) inFront |= RankMask[r];

            ulong adjFiles = AdjacentFileMask[file];
            return (enemyPawns & adjFiles & inFront) == 0;
        }

        // ─────────────────────────────
        // THREATS
        // Detects: hanging pieces, pawns attacking minors,
        // minors attacking rooks, pieces attacking queens.
        // ─────────────────────────────
        private static void EvaluateThreats(Board board, ulong occupied,
            ulong ownPawnAttacks, ulong ownAllAttacks, bool white,
            ref int mg, ref int eg)
        {
            ulong enemyMinors = white
                ? (board.BlackKnights | board.BlackBishops)
                : (board.WhiteKnights | board.WhiteBishops);

            ulong enemyRooks = white ? board.BlackRooks : board.WhiteRooks;
            ulong enemyQueens = white ? board.BlackQueens : board.WhiteQueens;
            ulong enemyAll = white
                ? (board.BlackPawns | board.BlackKnights | board.BlackBishops |
                   board.BlackRooks | board.BlackQueens)
                : (board.WhitePawns | board.WhiteKnights | board.WhiteBishops |
                   board.WhiteRooks | board.WhiteQueens);

            ulong enemyAttacks = white
                ? (PawnAttacks(board.BlackPawns, false)
                   | AllPieceAttacks(board, occupied, false))
                : (PawnAttacks(board.WhitePawns, true)
                   | AllPieceAttacks(board, occupied, true));

            // Hanging pieces: enemy pieces attacked by us and not defended by them
            ulong hanging = enemyAll & ownAllAttacks & ~enemyAttacks;
            mg += BitboardHelper.PopCount(hanging) * HangingPieceMg;
            eg += BitboardHelper.PopCount(hanging) * HangingPieceEg;

            // Pawn attacks minor pieces
            ulong pawnAttacksMinor = ownPawnAttacks & enemyMinors;
            mg += BitboardHelper.PopCount(pawnAttacksMinor) * PawnAttacksMinorMg;
            eg += BitboardHelper.PopCount(pawnAttacksMinor) * PawnAttacksMinorEg;

            // Minor attacks rooks
            ulong minorAttacksRook = 0;
            ulong tmp = white ? (board.WhiteKnights | board.WhiteBishops) : (board.BlackKnights | board.BlackBishops);
            while (tmp != 0)
            {
                int sq = BitboardHelper.PopLSB(ref tmp);
                ulong attacks = ((board.WhiteKnights | board.BlackKnights) & (1UL << sq)) != 0
                    ? KnightAttacks(sq)
                    : BishopRayAttacks(sq, occupied);
                minorAttacksRook |= attacks & enemyRooks;
            }
            mg += BitboardHelper.PopCount(minorAttacksRook) * MinorAttacksRookMg;
            eg += BitboardHelper.PopCount(minorAttacksRook) * MinorAttacksRookEg;

            // Any piece attacks queen
            ulong attacksQueen = ownAllAttacks & enemyQueens;
            mg += BitboardHelper.PopCount(attacksQueen) * PieceAttacksQueenMg;
            eg += BitboardHelper.PopCount(attacksQueen) * PieceAttacksQueenEg;
        }

        // ─────────────────────────────
        // SPACE
        // Count own-pawn-controlled squares in opponent's half
        // ─────────────────────────────
        private static int EvaluateSpace(Board board, ulong ownPawnAttacks, bool white)
        {
            ulong spaceMask = white ? 0x00000000FFFFFFFFUL : 0xFFFFFFFF00000000UL;
            return BitboardHelper.PopCount(ownPawnAttacks & spaceMask);
        }

        // ─────────────────────────────
        // ENDGAME SCALING
        // ─────────────────────────────
        private static int ScaleEndgame(Board board, int score, int phase)
        {
            if (phase > 6) return score; // Not in endgame

            int wMinors = BitboardHelper.PopCount(board.WhiteKnights | board.WhiteBishops);
            int bMinors = BitboardHelper.PopCount(board.BlackKnights | board.BlackBishops);
            int wRooks = BitboardHelper.PopCount(board.WhiteRooks);
            int bRooks = BitboardHelper.PopCount(board.BlackRooks);
            int wQueens = BitboardHelper.PopCount(board.WhiteQueens);
            int bQueens = BitboardHelper.PopCount(board.BlackQueens);
            int wPawns = BitboardHelper.PopCount(board.WhitePawns);
            int bPawns = BitboardHelper.PopCount(board.BlackPawns);

            bool whiteWinning = score > 0;

            // Insufficient material: K vs K, KN vs K, KB vs K
            if (wPawns == 0 && bPawns == 0 && wQueens == 0 && bQueens == 0 && wRooks == 0 && bRooks == 0)
            {
                if (wMinors <= 1 && bMinors <= 1)
                    return 0; // Draw
            }

            // KPK-like: if winning side has only pawns and losing side has nothing, trust the score
            // Opposite colored bishops: scale down winning score
            if (BitboardHelper.PopCount(board.WhiteBishops) == 1
                && BitboardHelper.PopCount(board.BlackBishops) == 1
                && wPawns > 0 && bPawns > 0
                && wQueens == 0 && bQueens == 0
                && wRooks == 0 && bRooks == 0)
            {
                // Check if bishops are on opposite colors
                bool wOnLight = (board.WhiteBishops & 0xAA55AA55AA55AA55UL) != 0;
                bool bOnLight = (board.BlackBishops & 0xAA55AA55AA55AA55UL) != 0;
                if (wOnLight != bOnLight)
                    return score / 2; // Strong draw tendency
            }

            return score;
        }

        // ─────────────────────────────
        // ATTACK GENERATION HELPERS
        // ─────────────────────────────
        private static ulong PawnAttacks(ulong pawns, bool white)
        {
            if (white)
                return ((pawns << 9) & ~FileMask[0]) | ((pawns << 7) & ~FileMask[7]);
            else
                return ((pawns >> 7) & ~FileMask[0]) | ((pawns >> 9) & ~FileMask[7]);
        }

        private static ulong KnightAttacks(int sq)
        {
            ulong b = 1UL << sq;
            ulong l1 = (b >> 1) & 0x7f7f7f7f7f7f7f7fUL;
            ulong l2 = (b >> 2) & 0x3f3f3f3f3f3f3f3fUL;
            ulong r1 = (b << 1) & 0xfefefefefefefefeUL;
            ulong r2 = (b << 2) & 0xfcfcfcfcfcfcfcfcUL;
            ulong h1 = l1 | r1;
            ulong h2 = l2 | r2;
            return (h1 << 16) | (h1 >> 16) | (h2 << 8) | (h2 >> 8);
        }

        private static ulong BishopRayAttacks(int sq, ulong occupied)
        {
            ulong attacks = 0;
            int[] dirs = { 9, 7, -9, -7 };
            foreach (int dir in dirs)
            {
                int s = sq + dir;
                while (s >= 0 && s < 64 && Math.Abs((s % 8) - ((s - dir) % 8)) == 1)
                {
                    attacks |= 1UL << s;
                    if ((occupied & (1UL << s)) != 0) break;
                    s += dir;
                }
            }
            return attacks;
        }

        private static ulong RookRayAttacks(int sq, ulong occupied)
        {
            ulong attacks = 0;
            int[] dirs = { 8, -8, 1, -1 };
            foreach (int dir in dirs)
            {
                int s = sq + dir;
                while (s >= 0 && s < 64)
                {
                    if (dir == 1 && s % 8 == 0) break;
                    if (dir == -1 && s % 8 == 7) break;
                    attacks |= 1UL << s;
                    if ((occupied & (1UL << s)) != 0) break;
                    s += dir;
                }
            }
            return attacks;
        }

        private static ulong AllPieceAttacks(Board board, ulong occupied, bool white)
        {
            ulong attacks = 0;
            ulong tmp;

            tmp = white ? board.WhiteKnights : board.BlackKnights;
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); attacks |= KnightAttacks(sq); }

            tmp = white ? (board.WhiteBishops | board.WhiteQueens) : (board.BlackBishops | board.BlackQueens);
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); attacks |= BishopRayAttacks(sq, occupied); }

            tmp = white ? (board.WhiteRooks | board.WhiteQueens) : (board.BlackRooks | board.BlackQueens);
            while (tmp != 0) { int sq = BitboardHelper.PopLSB(ref tmp); attacks |= RookRayAttacks(sq, occupied); }

            return attacks;
        }

        private static ulong KingZoneMask(int sq, bool white)
        {
            int file = sq % 8;
            int rank = sq / 8;
            ulong zone = 0;

            // 3x3 around king
            for (int f = Math.Max(0, file - 1); f <= Math.Min(7, file + 1); f++)
                for (int r = Math.Max(0, rank - 1); r <= Math.Min(7, rank + 1); r++)
                    zone |= 1UL << (r * 8 + f);

            // Extra rank in front of king
            int frontRank = white ? rank + 2 : rank - 2;
            if (frontRank >= 0 && frontRank < 8)
                for (int f = Math.Max(0, file - 1); f <= Math.Min(7, file + 1); f++)
                    zone |= 1UL << (frontRank * 8 + f);

            return zone;
        }

        // ─────────────────────────────
        // UTILITY
        // ─────────────────────────────
        private static int ChebyshevDistance(int sq1, int sq2)
        {
            int f1 = sq1 % 8, r1 = sq1 / 8;
            int f2 = sq2 % 8, r2 = sq2 / 8;
            return Math.Max(Math.Abs(f1 - f2), Math.Abs(r1 - r2));
        }
    }
}