using System;

namespace SiphoChess
{
    public enum TTFlag : byte
    {
        Exact,
        LowerBound,
        UpperBound
    }

    public struct TTEntry
    {
        public ulong Hash;
        public short Depth;
        public int Score;
        public TTFlag Flag;
        public Move BestMove;
        public byte Age;
    }

    public class TranspositionTable
    {
        private const int Size = 1 << 22;   // 4M entries (~128 MB)
        private const ulong Mask = Size - 1;

        private readonly TTEntry[] _table = new TTEntry[Size];
        private byte _generation = 0;

        // ─────────────────────────────────────────
        public void NewSearch() => _generation++;

        public void Clear()
        {
            Array.Clear(_table, 0, _table.Length);
            _generation = 0;
        }

        private int Index(ulong hash) => (int)(hash & Mask);

        // ─────────────────────────────────────────
        // STORE
        // Replacement policy: always replace if same hash, deeper search,
        // or entry is from an older generation.
        // ─────────────────────────────────────────
        public void Store(ulong hash, int depth, int score, TTFlag flag, Move bestMove)
        {
            int index = Index(hash);
            ref TTEntry entry = ref _table[index];

            bool replace = entry.Hash == 0
                        || entry.Hash == hash
                        || depth >= entry.Depth
                        || entry.Age != _generation;

            if (!replace) return;

            entry.Hash = hash;
            entry.Depth = (short)depth;
            entry.Score = score;
            entry.Flag = flag;
            entry.BestMove = bestMove;
            entry.Age = _generation;
        }

        // ─────────────────────────────────────────
        // FULL PROBE — score + move
        // Returns true only if the entry can produce a cutoff.
        // ─────────────────────────────────────────
        public bool TryGet(ulong hash, int depth, int alpha, int beta,
                           out int score, out Move bestMove)
        {
            int index = Index(hash);
            ref TTEntry entry = ref _table[index];

            score = 0;
            bestMove = default;

            if (entry.Hash != hash)
                return false;

            bestMove = entry.BestMove;

            if (entry.Depth < depth)
                return false;

            switch (entry.Flag)
            {
                case TTFlag.Exact:
                    score = entry.Score;
                    return true;

                case TTFlag.LowerBound when entry.Score >= beta:
                    score = entry.Score;
                    return true;

                case TTFlag.UpperBound when entry.Score <= alpha:
                    score = entry.Score;
                    return true;
            }

            return false;
        }

        // ─────────────────────────────────────────
        // MOVE-ONLY PROBE — for move ordering, no score check
        // ─────────────────────────────────────────
        public bool TryGetMove(ulong hash, out Move bestMove)
        {
            int index = Index(hash);
            ref TTEntry entry = ref _table[index];

            if (entry.Hash != hash)
            {
                bestMove = default;
                return false;
            }

            bestMove = entry.BestMove;
            return true;
        }

        // ─────────────────────────────────────────
        // BOUND-ONLY PROBE — used by singular extension check
        // Returns true if the entry exists and sets the flag.
        // ─────────────────────────────────────────
        public bool TryGetBound(ulong hash, out TTFlag flag)
        {
            int index = Index(hash);
            ref TTEntry entry = ref _table[index];

            if (entry.Hash != hash)
            {
                flag = TTFlag.Exact;
                return false;
            }

            flag = entry.Flag;
            return true;
        }

        // ─────────────────────────────────────────
        // SCORE PROBE — used when we need the raw stored score
        // without a cutoff check (e.g. singular extension margin)
        // ─────────────────────────────────────────
        public bool TryGetScore(ulong hash, int depth, out int score)
        {
            int index = Index(hash);
            ref TTEntry entry = ref _table[index];

            score = 0;

            if (entry.Hash != hash) return false;
            if (entry.Depth < depth) return false;

            score = entry.Score;
            return true;
        }
    }
}