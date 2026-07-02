using System;

namespace SiphoChess
{
    /// <summary>
    /// Stores state required to undo a Null Move (used in null-move pruning).
    /// </summary>
    public struct NullMoveInfo
    {
        // ==========================================================
        // Position State
        // ==========================================================

        public int EnPassantSquare;

        /// <summary>
        /// Zobrist key before null move (critical for TT consistency)
        /// </summary>
        public ulong ZobristKey;

        /// <summary>
        /// Side to move before null move (optional but useful if not purely toggled)
        /// </summary>
        public bool WhiteToMove;

        /// <summary>
        /// Halfmove clock (important for repetition / 50-move rule correctness)
        /// </summary>
        public int HalfMoveClock;

        // ==========================================================
        // Debug / Future Use
        // ==========================================================

        /// <summary>
        /// Optional: helps debugging null-move pruning bugs
        /// </summary>
        public int DebugDepth;
    }
}