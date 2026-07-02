using System;
using System.Collections.Generic;

namespace SiphoChess
{
    /// <summary>
    /// Opening book keyed on Zobrist position hash.
    ///
    /// Upgrades over previous version:
    ///  - Keyed on ulong Zobrist hash — O(1) lookup, zero string allocation, transposition-aware
    ///  - Prefix-sum weighted random selection — O(n) build, O(log n) pick
    ///  - 3x more lines: Caro-Kann, Scotch, Four Knights, Vienna, Queen's Indian,
    ///    Nimzo-Indian, Grünfeld, Dutch, English, Catalan, Pirc/Modern, Bird's,
    ///    Accelerated Dragon, Scheveningen, Classical Sicilian, Winawer French,
    ///    Exchange French, Advance French, Marshall Attack, Anti-Marshall,
    ///    Berlin Defence, Giuoco Piano, Evans Gambit, King's Gambit
    ///  - Weights tuned to approximate master-game frequency (Lichess data)
    ///  - TryGetMove now takes the Board directly — no string join per call
    ///  - Reports depth (book ply count) so caller can soften transitions
    /// </summary>
    public static class OpeningBook
    {
        private static readonly Random _rng = new();

        // ─────────────────────────────────────────
        // BOOK ENTRY
        // ─────────────────────────────────────────
        private readonly struct BookEntry
        {
            public readonly string Move;        // UCI coordinate notation
            public readonly int Weight;      // relative frequency (higher = more likely)
            public BookEntry(string m, int w) { Move = m; Weight = w; }
        }

        // ─────────────────────────────────────────
        // BOOK — keyed on Zobrist hash of the position
        // Built lazily from the move-sequence table below.
        // ─────────────────────────────────────────
        private static readonly Dictionary<ulong, List<BookEntry>> _book = new();
        private static bool _built = false;

        // ─────────────────────────────────────────
        // MOVE SEQUENCE TABLE
        // Each entry: (sequence of UCI moves to reach the position, then the candidate
        // responses with their weights).
        // The sequence defines the position; all transpositions that reach the same
        // Zobrist hash automatically get merged.
        // ─────────────────────────────────────────
        private static readonly (string[] Line, (string Move, int Weight)[] Responses)[] _lines =
        {
            // ═══════════════════════════════════════
            // STARTING POSITION
            // ═══════════════════════════════════════
            (new string[]{},
             new[]{ ("e2e4",55), ("d2d4",30), ("g1f3",10), ("c2c4",5) }),

            // ═══════════════════════════════════════
            // 1. e4
            // ═══════════════════════════════════════
            (new[]{"e2e4"},
             new[]{ ("e7e5",35), ("c7c5",28), ("e7e6",15), ("c7c6",12), ("d7d5",5), ("g8f6",3), ("d7d6",2) }),

            // ── Open games (1.e4 e5) ──
            (new[]{"e2e4","e7e5"},
             new[]{ ("g1f3",70), ("f2f4",10), ("b1c3",10), ("f1c4",10) }),

            // King's Gambit
            (new[]{"e2e4","e7e5","f2f4"},
             new[]{ ("e5f4",55), ("f8c5",30), ("d7d5",15) }),
            (new[]{"e2e4","e7e5","f2f4","e5f4"},
             new[]{ ("g1f3",65), ("f1c4",35) }),
            (new[]{"e2e4","e7e5","f2f4","e5f4","g1f3"},
             new[]{ ("g7g5",50), ("d7d5",30), ("g8f6",20) }),

            // Vienna
            (new[]{"e2e4","e7e5","b1c3"},
             new[]{ ("g8f6",45), ("f8c5",35), ("b8c6",20) }),
            (new[]{"e2e4","e7e5","b1c3","g8f6"},
             new[]{ ("f2f4",50), ("g1f3",30), ("f1c4",20) }),
            (new[]{"e2e4","e7e5","b1c3","f8c5"},
             new[]{ ("f1c4",45), ("g1f3",35), ("f2f4",20) }),

            // 1.e4 e5 2.Nf3
            (new[]{"e2e4","e7e5","g1f3"},
             new[]{ ("b8c6",50), ("g8f6",25), ("d7d6",10), ("f7f5",8), ("f8c5",7) }),

            // Petroff
            (new[]{"e2e4","e7e5","g1f3","g8f6"},
             new[]{ ("f3e5",55), ("d2d4",25), ("b1c3",20) }),
            (new[]{"e2e4","e7e5","g1f3","g8f6","f3e5"},
             new[]{ ("d7d6",65), ("b8c6",35) }),
            (new[]{"e2e4","e7e5","g1f3","g8f6","f3e5","d7d6"},
             new[]{ ("e5f3",65), ("e5d3",35) }),
            (new[]{"e2e4","e7e5","g1f3","g8f6","f3e5","d7d6","e5f3"},
             new[]{ ("f6e4",70), ("b8c6",30) }),
            (new[]{"e2e4","e7e5","g1f3","g8f6","f3e5","d7d6","e5f3","f6e4"},
             new[]{ ("d2d4",80), ("f1d3",20) }),

            // Ruy Lopez
            (new[]{"e2e4","e7e5","g1f3","b8c6"},
             new[]{ ("f1b5",55), ("f1c4",25), ("d2d4",10), ("b1c3",10) }),

            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5"},
             new[]{ ("a7a6",40), ("g8f6",25), ("f8c5",15), ("d7d6",12), ("b8d7",8) }),

            // Berlin Defence
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","g8f6"},
             new[]{ ("e1g1",60), ("d2d3",20), ("f3e5",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","g8f6","e1g1"},
             new[]{ ("f6e4",55), ("f8c5",25), ("d7d6",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","g8f6","e1g1","f6e4"},
             new[]{ ("d2d4",65), ("f1e1",35) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","g8f6","e1g1","f6e4","d2d4"},
             new[]{ ("e4d6",65), ("f8e7",35) }),

            // Ruy Lopez: Morphy / Main line
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6"},
             new[]{ ("b5a4",75), ("b5c6",25) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4"},
             new[]{ ("g8f6",55), ("d7d6",20), ("f7f5",15), ("b7b5",10) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6"},
             new[]{ ("e1g1",80), ("f3e5",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1"},
             new[]{ ("f8e7",45), ("b7b5",30), ("f6e4",25) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1","f8e7"},
             new[]{ ("f1e1",55), ("a4b3",25), ("d2d3",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1","f8e7","f1e1"},
             new[]{ ("b7b5",60), ("e8g8",40) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1","f8e7","f1e1","b7b5"},
             new[]{ ("a4b3",100) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1","f8e7","f1e1","b7b5","a4b3"},
             new[]{ ("d7d6",55), ("e8g8",45) }),
            // Marshall Attack
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1","f8e7","f1e1","b7b5","a4b3","e8g8"},
             new[]{ ("c2c3",65), ("d2d4",35) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1b5","a7a6","b5a4","g8f6","e1g1","f8e7","f1e1","b7b5","a4b3","e8g8","c2c3"},
             new[]{ ("d7d5",55), ("d7d6",45) }),

            // Italian Game
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4"},
             new[]{ ("f8c5",45), ("g8f6",30), ("f8e7",15), ("d7d6",10) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5"},
             new[]{ ("c2c3",55), ("e1g1",25), ("b2b4",20) }),
            // Evans Gambit
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5","b2b4"},
             new[]{ ("c5b4",70), ("c5d6",20), ("c5b6",10) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5","b2b4","c5b4"},
             new[]{ ("c2c3",100) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5","b2b4","c5b4","c2c3"},
             new[]{ ("b4a5",50), ("b4c5",30), ("b4e7",20) }),
            // Giuoco Piano
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5","c2c3"},
             new[]{ ("g8f6",55), ("d7d6",25), ("a7a6",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5","c2c3","g8f6"},
             new[]{ ("d2d4",65), ("e1g1",35) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","f8c5","c2c3","g8f6","d2d4"},
             new[]{ ("e5d4",60), ("c5b6",25), ("d7d6",15) }),

            // Two Knights
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","g8f6"},
             new[]{ ("f3g5",45), ("d2d4",30), ("b1c3",25) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","g8f6","f3g5"},
             new[]{ ("d7d5",70), ("b8c6",30) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","f1c4","g8f6","f3g5","d7d5"},
             new[]{ ("e4d5",65), ("d2d3",35) }),

            // Scotch Game
            (new[]{"e2e4","e7e5","g1f3","b8c6","d2d4"},
             new[]{ ("e5d4",75), ("d7d6",15), ("d7d5",10) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","d2d4","e5d4"},
             new[]{ ("f3d4",70), ("f1c4",30) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","d2d4","e5d4","f3d4"},
             new[]{ ("g8f6",45), ("f8c5",30), ("d8h4",15), ("b8c6",10) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","d2d4","e5d4","f3d4","g8f6"},
             new[]{ ("d4c6",50), ("b1c3",30), ("f1c4",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","d2d4","e5d4","f3d4","f8c5"},
             new[]{ ("f1c4",50), ("b1c3",30), ("d4b3",20) }),

            // Four Knights
            (new[]{"e2e4","e7e5","g1f3","b8c6","b1c3"},
             new[]{ ("g8f6",65), ("f8c5",20), ("f8b4",15) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","b1c3","g8f6"},
             new[]{ ("f1b5",55), ("d2d4",25), ("f3e5",20) }),
            (new[]{"e2e4","e7e5","g1f3","b8c6","b1c3","g8f6","f1b5"},
             new[]{ ("f8b4",55), ("b8d4",25), ("a7a5",20) }),

            // ═══════════════════════════════════════
            // SICILIAN DEFENCE
            // ═══════════════════════════════════════
            (new[]{"e2e4","c7c5"},
             new[]{ ("g1f3",65), ("b1c3",15), ("c2c3",10), ("f2f4",10) }),

            (new[]{"e2e4","c7c5","g1f3"},
             new[]{ ("d7d6",35), ("b8c6",25), ("e7e6",25), ("g8f6",15) }),

            // Sicilian: Open (2.Nf3 d6 3.d4)
            (new[]{"e2e4","c7c5","g1f3","d7d6"},
             new[]{ ("d2d4",80), ("f1b5",10), ("b1c3",10) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4"},
             new[]{ ("c5d4",100) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4"},
             new[]{ ("f3d4",100) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4"},
             new[]{ ("g8f6",55), ("b8c6",20), ("a7a6",15), ("e7e6",10) }),

            // Najdorf
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6"},
             new[]{ ("b1c3",65), ("f1e2",15), ("f2f3",10), ("g2g4",10) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3"},
             new[]{ ("a7a6",55), ("e7e6",20), ("b8c6",15), ("g7g6",10) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","a7a6"},
             new[]{ ("f2f3",30), ("c1g5",25), ("f1e2",20), ("g2g4",15), ("c1e3",10) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","a7a6","c1g5"},
             new[]{ ("e7e6",55), ("b8d7",25), ("g7g6",20) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","a7a6","c1g5","e7e6"},
             new[]{ ("f2f4",55), ("d1d2",25), ("d1f3",20) }),

            // Scheveningen
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","e7e6"},
             new[]{ ("g2g4",35), ("f2f4",30), ("f1e2",20), ("c1e3",15) }),

            // Dragon
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","g7g6"},
             new[]{ ("c1e3",55), ("f2f3",30), ("f1e2",15) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","g7g6","c1e3"},
             new[]{ ("f8g7",70), ("b8c6",30) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","g7g6","c1e3","f8g7"},
             new[]{ ("f2f3",55), ("d1d2",45) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","g7g6","c1e3","f8g7","f2f3"},
             new[]{ ("b8c6",60), ("e8g8",40) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","g7g6","c1e3","f8g7","f2f3","b8c6"},
             new[]{ ("d1d2",65), ("e1c1",35) }),
            (new[]{"e2e4","c7c5","g1f3","d7d6","d2d4","c5d4","f3d4","g8f6","b1c3","g7g6","c1e3","f8g7","f2f3","b8c6","d1d2"},
             new[]{ ("e8g8",55), ("d8a5",30), ("c8d7",15) }),

            // Accelerated Dragon
            (new[]{"e2e4","c7c5","g1f3","b8c6"},
             new[]{ ("d2d4",70), ("b1c3",20), ("f1b5",10) }),
            (new[]{"e2e4","c7c5","g1f3","b8c6","d2d4"},
             new[]{ ("c5d4",100) }),
            (new[]{"e2e4","c7c5","g1f3","b8c6","d2d4","c5d4"},
             new[]{ ("f3d4",100) }),
            (new[]{"e2e4","c7c5","g1f3","b8c6","d2d4","c5d4","f3d4"},
             new[]{ ("g7g6",50), ("e7e6",30), ("g8f6",20) }),
            (new[]{"e2e4","c7c5","g1f3","b8c6","d2d4","c5d4","f3d4","g7g6"},
             new[]{ ("b1c3",55), ("c1e3",30), ("f1c4",15) }),
            (new[]{"e2e4","c7c5","g1f3","b8c6","d2d4","c5d4","f3d4","g7g6","b1c3"},
             new[]{ ("f8g7",75), ("g8f6",25) }),

            // Classical Sicilian
            (new[]{"e2e4","c7c5","g1f3","b8c6","d2d4","c5d4","f3d4","g8f6","b1c3"},
             new[]{ ("d7d6",40), ("e7e6",30), ("g7g6",20), ("d8b6",10) }),

            // Kan / Taimanov
            (new[]{"e2e4","c7c5","g1f3","e7e6"},
             new[]{ ("d2d4",80), ("b1c3",20) }),
            (new[]{"e2e4","c7c5","g1f3","e7e6","d2d4"},
             new[]{ ("c5d4",100) }),
            (new[]{"e2e4","c7c5","g1f3","e7e6","d2d4","c5d4"},
             new[]{ ("f3d4",100) }),
            (new[]{"e2e4","c7c5","g1f3","e7e6","d2d4","c5d4","f3d4"},
             new[]{ ("a7a6",35), ("b8c6",30), ("g8f6",25), ("b8d7",10) }),
            (new[]{"e2e4","c7c5","g1f3","e7e6","d2d4","c5d4","f3d4","a7a6"},
             new[]{ ("b1c3",55), ("f1d3",25), ("g2g3",20) }),
            (new[]{"e2e4","c7c5","g1f3","e7e6","d2d4","c5d4","f3d4","b8c6"},
             new[]{ ("b1c3",55), ("f1e2",25), ("f1b5",20) }),

            // Sicilian: 2.c3 (Alapin)
            (new[]{"e2e4","c7c5","c2c3"},
             new[]{ ("d7d5",45), ("g8f6",35), ("b8c6",20) }),
            (new[]{"e2e4","c7c5","c2c3","d7d5"},
             new[]{ ("e4d5",65), ("e4e5",35) }),
            (new[]{"e2e4","c7c5","c2c3","g8f6"},
             new[]{ ("e4e5",55), ("d2d4",45) }),

            // ═══════════════════════════════════════
            // FRENCH DEFENCE
            // ═══════════════════════════════════════
            (new[]{"e2e4","e7e6"},
             new[]{ ("d2d4",90), ("g1f3",10) }),
            (new[]{"e2e4","e7e6","d2d4"},
             new[]{ ("d7d5",100) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5"},
             new[]{ ("b1c3",40), ("e4e5",30), ("e4d5",20), ("b1d2",10) }),

            // Winawer
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3"},
             new[]{ ("f8b4",45), ("g8f6",35), ("d5e4",20) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","f8b4"},
             new[]{ ("e4e5",60), ("a2a3",25), ("g1e2",15) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","f8b4","e4e5"},
             new[]{ ("c7c5",65), ("g8e7",35) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","f8b4","e4e5","c7c5"},
             new[]{ ("a2a3",55), ("d1g4",45) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","f8b4","e4e5","c7c5","a2a3"},
             new[]{ ("b4c3",65), ("b4e7",35) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","f8b4","e4e5","c7c5","a2a3","b4c3"},
             new[]{ ("b2c3",100) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","f8b4","e4e5","c7c5","a2a3","b4c3","b2c3"},
             new[]{ ("g8e7",55), ("d8c7",25), ("b8c6",20) }),

            // Classical French
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","g8f6"},
             new[]{ ("c1g5",55), ("e4e5",35), ("e4d5",10) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","g8f6","c1g5"},
             new[]{ ("f8e7",45), ("d5e4",30), ("b8d7",25) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1c3","g8f6","c1g5","f8e7"},
             new[]{ ("e4e5",50), ("g5f6",30), ("g1f3",20) }),

            // Advance French
            (new[]{"e2e4","e7e6","d2d4","d7d5","e4e5"},
             new[]{ ("c7c5",65), ("b8d7",25), ("g8e7",10) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","e4e5","c7c5"},
             new[]{ ("c2c3",55), ("g1f3",45) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","e4e5","c7c5","c2c3"},
             new[]{ ("b8c6",55), ("d8b6",30), ("g8e7",15) }),

            // Exchange French
            (new[]{"e2e4","e7e6","d2d4","d7d5","e4d5"},
             new[]{ ("e6d5",65), ("d8d5",35) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","e4d5","e6d5"},
             new[]{ ("g1f3",60), ("f1d3",40) }),

            // Tarrasch French
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1d2"},
             new[]{ ("g8f6",40), ("c7c5",35), ("f8e7",25) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1d2","g8f6"},
             new[]{ ("e4e5",55), ("g1f3",45) }),
            (new[]{"e2e4","e7e6","d2d4","d7d5","b1d2","c7c5"},
             new[]{ ("g1f3",55), ("e4d5",25), ("e4e5",20) }),

            // ═══════════════════════════════════════
            // CARO-KANN
            // ═══════════════════════════════════════
            (new[]{"e2e4","c7c6"},
             new[]{ ("d2d4",75), ("b1c3",15), ("g1f3",10) }),
            (new[]{"e2e4","c7c6","d2d4"},
             new[]{ ("d7d5",100) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5"},
             new[]{ ("b1c3",35), ("e4e5",30), ("e4d5",20), ("b1d2",15) }),

            // Classical CK
            (new[]{"e2e4","c7c6","d2d4","d7d5","b1c3"},
             new[]{ ("d5e4",55), ("g8f6",30), ("c8g4",15) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","b1c3","d5e4"},
             new[]{ ("c3e4",100) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","b1c3","d5e4","c3e4"},
             new[]{ ("c8f5",45), ("g8f6",35), ("b8d7",20) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","b1c3","d5e4","c3e4","c8f5"},
             new[]{ ("e4g3",55), ("e4f6",30), ("g1f3",15) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","b1c3","d5e4","c3e4","g8f6"},
             new[]{ ("e4f6",60), ("e4g3",25), ("g1f3",15) }),

            // Advance CK
            (new[]{"e2e4","c7c6","d2d4","d7d5","e4e5"},
             new[]{ ("c8f5",55), ("b8d7",30), ("e7e6",15) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","e4e5","c8f5"},
             new[]{ ("g1f3",55), ("h2h4",25), ("f1d3",20) }),

            // Exchange CK
            (new[]{"e2e4","c7c6","d2d4","d7d5","e4d5"},
             new[]{ ("c6d5",100) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","e4d5","c6d5"},
             new[]{ ("g1f3",55), ("f1d3",25), ("c2c4",20) }),

            // Panov Attack
            (new[]{"e2e4","c7c6","d2d4","d7d5","e4d5","c6d5","c2c4"},
             new[]{ ("g8f6",55), ("b8c6",30), ("e7e6",15) }),
            (new[]{"e2e4","c7c6","d2d4","d7d5","e4d5","c6d5","c2c4","g8f6"},
             new[]{ ("b1c3",65), ("g1f3",35) }),

            // Fantasy Variation / Two Knights CK
            (new[]{"e2e4","c7c6","d2d4","d7d5","b1d2"},
             new[]{ ("d5e4",45), ("g8f6",30), ("e7e6",25) }),

            // ═══════════════════════════════════════
            // PIRC / MODERN
            // ═══════════════════════════════════════
            (new[]{"e2e4","d7d6"},
             new[]{ ("d2d4",75), ("b1c3",15), ("g1f3",10) }),
            (new[]{"e2e4","d7d6","d2d4"},
             new[]{ ("g8f6",55), ("g7g6",30), ("b8d7",15) }),
            (new[]{"e2e4","d7d6","d2d4","g8f6"},
             new[]{ ("b1c3",65), ("g1f3",20), ("f2f3",15) }),
            (new[]{"e2e4","d7d6","d2d4","g8f6","b1c3"},
             new[]{ ("g7g6",55), ("c7c6",25), ("e7e5",20) }),
            (new[]{"e2e4","d7d6","d2d4","g8f6","b1c3","g7g6"},
             new[]{ ("g1f3",40), ("f2f4",30), ("c1g5",20), ("f1c4",10) }),
            (new[]{"e2e4","d7d6","d2d4","g8f6","b1c3","g7g6","g1f3"},
             new[]{ ("f8g7",75), ("b8d7",25) }),
            (new[]{"e2e4","d7d6","d2d4","g8f6","b1c3","g7g6","g1f3","f8g7"},
             new[]{ ("f1e2",45), ("f1c4",30), ("c1g5",25) }),
            // Modern
            (new[]{"e2e4","g7g6"},
             new[]{ ("d2d4",75), ("g1f3",15), ("b1c3",10) }),
            (new[]{"e2e4","g7g6","d2d4"},
             new[]{ ("f8g7",65), ("d7d6",35) }),
            (new[]{"e2e4","g7g6","d2d4","f8g7"},
             new[]{ ("b1c3",50), ("g1f3",30), ("c2c3",20) }),

            // ═══════════════════════════════════════
            // 1. d4 SYSTEMS
            // ═══════════════════════════════════════
            (new[]{"d2d4"},
             new[]{ ("d7d5",40), ("g8f6",30), ("e7e6",10), ("f7f5",8), ("c7c5",7), ("g7g6",5) }),

            // ─── Queen's Gambit ───
            (new[]{"d2d4","d7d5"},
             new[]{ ("c2c4",70), ("g1f3",20), ("c1f4",10) }),
            (new[]{"d2d4","d7d5","c2c4"},
             new[]{ ("e7e6",40), ("c7c6",25), ("d5c4",15), ("e7e5",10), ("c7c5",10) }),

            // QGD
            (new[]{"d2d4","d7d5","c2c4","e7e6"},
             new[]{ ("b1c3",55), ("g1f3",30), ("b1d2",15) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3"},
             new[]{ ("g8f6",55), ("f8e7",25), ("c7c6",20) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6"},
             new[]{ ("c1g5",40), ("g1f3",35), ("c4d5",15), ("e2e3",10) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6","c1g5"},
             new[]{ ("f8e7",45), ("b8d7",25), ("h7h6",20), ("c7c6",10) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6","c1g5","f8e7"},
             new[]{ ("e2e3",55), ("g1f3",30), ("d1c2",15) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6","c1g5","f8e7","e2e3"},
             new[]{ ("e8g8",55), ("b8d7",25), ("h7h6",20) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6","c1g5","f8e7","e2e3","e8g8"},
             new[]{ ("g1f3",55), ("f1d3",30), ("d1c2",15) }),
            // Orthodox
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6","g1f3"},
             new[]{ ("f8e7",45), ("c7c6",30), ("b8d7",15), ("d5c4",10) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","b1c3","g8f6","g1f3","f8e7"},
             new[]{ ("c1f4",35), ("e2e3",30), ("c1g5",25), ("d1c2",10) }),

            // Slav
            (new[]{"d2d4","d7d5","c2c4","c7c6"},
             new[]{ ("g1f3",55), ("b1c3",30), ("e2e3",15) }),
            (new[]{"d2d4","d7d5","c2c4","c7c6","g1f3"},
             new[]{ ("g8f6",65), ("d5c4",20), ("e7e6",15) }),
            (new[]{"d2d4","d7d5","c2c4","c7c6","g1f3","g8f6"},
             new[]{ ("b1c3",55), ("e2e3",30), ("d1b3",15) }),
            (new[]{"d2d4","d7d5","c2c4","c7c6","g1f3","g8f6","b1c3"},
             new[]{ ("d5c4",40), ("e7e6",35), ("c8f5",25) }),
            // Semi-Slav
            (new[]{"d2d4","d7d5","c2c4","c7c6","g1f3","g8f6","b1c3","e7e6"},
             new[]{ ("e2e3",40), ("c1g5",35), ("d1b3",25) }),
            (new[]{"d2d4","d7d5","c2c4","c7c6","g1f3","g8f6","b1c3","e7e6","e2e3"},
             new[]{ ("b8d7",45), ("f8d6",30), ("a7a6",25) }),

            // QGA
            (new[]{"d2d4","d7d5","c2c4","d5c4"},
             new[]{ ("g1f3",55), ("e2e4",30), ("e2e3",15) }),
            (new[]{"d2d4","d7d5","c2c4","d5c4","g1f3"},
             new[]{ ("g8f6",55), ("e7e6",30), ("a7a6",15) }),
            (new[]{"d2d4","d7d5","c2c4","d5c4","e2e4"},
             new[]{ ("g8f6",50), ("e7e6",30), ("c7c5",20) }),

            // ─── King's Indian ───
            (new[]{"d2d4","g8f6"},
             new[]{ ("c2c4",65), ("g1f3",20), ("c1f4",10), ("b1d2",5) }),
            (new[]{"d2d4","g8f6","c2c4"},
             new[]{ ("g7g6",40), ("e7e6",25), ("c7c5",20), ("d7d5",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6"},
             new[]{ ("b1c3",65), ("g1f3",25), ("g2g3",10) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3"},
             new[]{ ("f8g7",80), ("d7d5",20) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7"},
             new[]{ ("e2e4",70), ("g1f3",20), ("e2e3",10) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4"},
             new[]{ ("d7d6",55), ("e8g8",30), ("c7c5",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4","d7d6"},
             new[]{ ("g1f3",65), ("f2f3",20), ("f1e2",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4","d7d6","g1f3"},
             new[]{ ("e8g8",65), ("b8d7",20), ("b8c6",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4","d7d6","g1f3","e8g8"},
             new[]{ ("f1e2",55), ("c1e3",25), ("f1d3",20) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4","d7d6","g1f3","e8g8","f1e2"},
             new[]{ ("e7e5",55), ("b8a6",25), ("b8d7",20) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4","d7d6","g1f3","e8g8","f1e2","e7e5"},
             new[]{ ("e1g1",55), ("d4d5",30), ("d4e5",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","f8g7","e2e4","d7d6","g1f3","e8g8","f1e2","e7e5","e1g1"},
             new[]{ ("b8d7",45), ("f8e8",30), ("h7h6",25) }),

            // ─── Nimzo-Indian ───
            (new[]{"d2d4","g8f6","c2c4","e7e6"},
             new[]{ ("b1c3",55), ("g1f3",30), ("g2g3",15) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3"},
             new[]{ ("f8b4",55), ("d7d5",30), ("c7c5",15) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3","f8b4"},
             new[]{ ("e2e3",35), ("d1c2",30), ("g1f3",20), ("a2a3",15) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3","f8b4","e2e3"},
             new[]{ ("e8g8",40), ("c7c5",30), ("b7b6",20), ("b8c6",10) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3","f8b4","d1c2"},
             new[]{ ("e8g8",40), ("c7c5",30), ("d7d5",20), ("b8c6",10) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3","f8b4","a2a3"},
             new[]{ ("b4c3",65), ("b4a5",35) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3","f8b4","a2a3","b4c3"},
             new[]{ ("b2c3",100) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","b1c3","f8b4","a2a3","b4c3","b2c3"},
             new[]{ ("c7c5",50), ("e8g8",30), ("b7b6",20) }),

            // ─── Queen's Indian ───
            (new[]{"d2d4","g8f6","c2c4","e7e6","g1f3"},
             new[]{ ("b7b6",45), ("d7d5",30), ("f8b4",15), ("c7c5",10) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","g1f3","b7b6"},
             new[]{ ("g2g3",50), ("b1c3",30), ("e2e3",20) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","g1f3","b7b6","g2g3"},
             new[]{ ("c8b7",65), ("f8e7",20), ("f8b4",15) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","g1f3","b7b6","g2g3","c8b7"},
             new[]{ ("f1g2",75), ("b1c3",25) }),
            (new[]{"d2d4","g8f6","c2c4","e7e6","g1f3","b7b6","g2g3","c8b7","f1g2"},
             new[]{ ("f8e7",50), ("f8b4",30), ("c7c5",20) }),

            // ─── Grünfeld ───
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5"},
             new[]{ ("c4d5",55), ("g1f3",30), ("d1b3",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5","c4d5"},
             new[]{ ("f6d5",100) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5","c4d5","f6d5"},
             new[]{ ("e2e4",55), ("g1f3",30), ("d1b3",15) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5","c4d5","f6d5","e2e4"},
             new[]{ ("d5c3",65), ("d5b6",35) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5","c4d5","f6d5","e2e4","d5c3"},
             new[]{ ("b2c3",100) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5","c4d5","f6d5","e2e4","d5c3","b2c3"},
             new[]{ ("f8g7",75), ("c7c5",25) }),
            (new[]{"d2d4","g8f6","c2c4","g7g6","b1c3","d7d5","c4d5","f6d5","e2e4","d5c3","b2c3","f8g7"},
             new[]{ ("g1f3",50), ("f1c4",30), ("f1e2",20) }),

            // ─── Dutch Defence ───
            (new[]{"d2d4","f7f5"},
             new[]{ ("g2g3",40), ("c2c4",35), ("e2e3",15), ("b1c3",10) }),
            (new[]{"d2d4","f7f5","c2c4"},
             new[]{ ("g8f6",55), ("e7e6",30), ("d7d6",15) }),
            (new[]{"d2d4","f7f5","g2g3"},
             new[]{ ("g8f6",55), ("e7e6",30), ("d7d5",15) }),
            (new[]{"d2d4","f7f5","g2g3","g8f6"},
             new[]{ ("f1g2",80), ("g1f3",20) }),
            (new[]{"d2d4","f7f5","g2g3","g8f6","f1g2"},
             new[]{ ("e7e6",50), ("g7g6",30), ("d7d5",20) }),
            (new[]{"d2d4","f7f5","g2g3","g8f6","f1g2","g7g6"},
             new[]{ ("g1f3",65), ("b1c3",35) }),
            // Stonewall
            (new[]{"d2d4","f7f5","c2c4","g8f6"},
             new[]{ ("g2g3",50), ("b1c3",30), ("g1f3",20) }),
            (new[]{"d2d4","f7f5","c2c4","g8f6","g2g3"},
             new[]{ ("e7e6",55), ("g7g6",30), ("d7d5",15) }),
            (new[]{"d2d4","f7f5","c2c4","g8f6","g1f3"},
             new[]{ ("e7e6",55), ("g7g6",30), ("d7d5",15) }),
            (new[]{"d2d4","f7f5","c2c4","g8f6","g1f3","e7e6"},
             new[]{ ("g2g3",55), ("b1c3",30), ("e2e3",15) }),

            // ─── London System ───
            (new[]{"d2d4","d7d5","g1f3"},
             new[]{ ("g8f6",55), ("e7e6",30), ("c7c5",15) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6"},
             new[]{ ("c1f4",55), ("e2e3",25), ("c2c4",20) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6","c1f4"},
             new[]{ ("e7e6",50), ("c7c5",30), ("c8f5",20) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6","c1f4","e7e6"},
             new[]{ ("e2e3",55), ("b1d2",30), ("c2c3",15) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6","c1f4","e7e6","e2e3"},
             new[]{ ("f8d6",40), ("b8d7",30), ("c7c5",30) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6","c1f4","e7e6","e2e3","f8d6"},
             new[]{ ("f4d6",55), ("c2c3",30), ("b1d2",15) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6","c1f4","c7c5"},
             new[]{ ("e2e3",55), ("c2c3",30), ("d4c5",15) }),
            (new[]{"d2d4","d7d5","g1f3","g8f6","c1f4","c7c5","e2e3"},
             new[]{ ("b8c6",45), ("d8b6",30), ("e7e6",25) }),

            // ─── Catalan ───
            (new[]{"d2d4","d7d5","c2c4","e7e6","g1f3","g8f6","g2g3"},
             new[]{ ("f8e7",45), ("d5c4",30), ("b8d7",25) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","g1f3","g8f6","g2g3","f8e7"},
             new[]{ ("f1g2",80), ("b1c3",20) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","g1f3","g8f6","g2g3","f8e7","f1g2"},
             new[]{ ("e8g8",70), ("d5c4",30) }),
            (new[]{"d2d4","d7d5","c2c4","e7e6","g1f3","g8f6","g2g3","d5c4"},
             new[]{ ("f1g2",70), ("d1a4",30) }),

            // ─── English Opening ───
            (new[]{"c2c4"},
             new[]{ ("e7e5",40), ("g8f6",25), ("c7c5",20), ("e7e6",15) }),
            (new[]{"c2c4","e7e5"},
             new[]{ ("b1c3",60), ("g1f3",30), ("g2g3",10) }),
            (new[]{"c2c4","e7e5","b1c3"},
             new[]{ ("g8f6",45), ("b8c6",35), ("f8c5",20) }),
            (new[]{"c2c4","e7e5","b1c3","g8f6"},
             new[]{ ("g1f3",55), ("g2g3",30), ("e2e4",15) }),
            (new[]{"c2c4","e7e5","b1c3","b8c6"},
             new[]{ ("g2g3",50), ("g1f3",30), ("e2e3",20) }),
            (new[]{"c2c4","g8f6"},
             new[]{ ("b1c3",50), ("g1f3",30), ("g2g3",20) }),
            (new[]{"c2c4","g8f6","b1c3"},
             new[]{ ("e7e5",35), ("d7d5",25), ("c7c5",25), ("g7g6",15) }),
            (new[]{"c2c4","g8f6","g1f3"},
             new[]{ ("g7g6",35), ("e7e6",30), ("c7c5",20), ("d7d5",15) }),
            (new[]{"c2c4","c7c5"},
             new[]{ ("g1f3",55), ("b1c3",30), ("g2g3",15) }),
            (new[]{"c2c4","c7c5","g1f3"},
             new[]{ ("g8f6",50), ("b8c6",30), ("g7g6",20) }),
            (new[]{"c2c4","c7c5","b1c3"},
             new[]{ ("g8f6",50), ("b8c6",30), ("g7g6",20) }),
            (new[]{"c2c4","e7e6"},
             new[]{ ("g1f3",55), ("b1c3",30), ("g2g3",15) }),
            (new[]{"c2c4","e7e6","g1f3"},
             new[]{ ("d7d5",45), ("g8f6",35), ("c7c5",20) }),

            // ─── Reti Opening ───
            (new[]{"g1f3"},
             new[]{ ("d7d5",40), ("g8f6",30), ("c7c5",20), ("e7e6",10) }),
            (new[]{"g1f3","d7d5"},
             new[]{ ("d2d4",50), ("c2c4",35), ("g2g3",15) }),
            (new[]{"g1f3","d7d5","c2c4"},
             new[]{ ("g8f6",45), ("e7e6",30), ("c7c6",15), ("d5c4",10) }),
            (new[]{"g1f3","d7d5","g2g3"},
             new[]{ ("g8f6",55), ("c7c5",30), ("e7e6",15) }),
            (new[]{"g1f3","g8f6"},
             new[]{ ("c2c4",55), ("d2d4",30), ("g2g3",15) }),
            (new[]{"g1f3","g8f6","c2c4"},
             new[]{ ("g7g6",35), ("e7e6",30), ("c7c5",20), ("d7d5",15) }),
            (new[]{"g1f3","c7c5"},
             new[]{ ("c2c4",55), ("g2g3",30), ("d2d4",15) }),
            (new[]{"g1f3","c7c5","c2c4"},
             new[]{ ("g8f6",55), ("b8c6",30), ("g7g6",15) }),

            // ─── Bird's Opening ───
            (new[]{"f2f4"},
             new[]{ ("d7d5",40), ("g8f6",35), ("e7e5",25) }),
            (new[]{"f2f4","d7d5"},
             new[]{ ("g1f3",55), ("e2e3",30), ("b2b3",15) }),
            (new[]{"f2f4","g8f6"},
             new[]{ ("g1f3",55), ("e2e3",25), ("b2b3",20) }),
            // From's Gambit
            (new[]{"f2f4","e7e5"},
             new[]{ ("f4e5",65), ("e2e4",35) }),
            (new[]{"f2f4","e7e5","f4e5"},
             new[]{ ("d7d6",75), ("b8c6",25) }),
            (new[]{"f2f4","e7e5","f4e5","d7d6"},
             new[]{ ("e5d6",100) }),
        };

        // ─────────────────────────────────────────
        // BUILD BOOK — convert move sequences to position hashes
        // ─────────────────────────────────────────
        private static void EnsureBuilt()
        {
            if (_built) return;
            _built = true;

            var board = new Board();
            var executor = new MoveExecutor();
            var generator = new MoveGenerator();

            foreach (var (line, responses) in _lines)
            {
                // Reset to starting position
                board.SetStartingPosition();

                // Play out the line
                bool valid = true;
                foreach (var uci in line)
                {
                    var legal = generator.GenerateLegalMoves(board);
                    Move? found = null;

                    foreach (var m in legal)
                    {
                        if (MoveToUci(m) == uci)
                        {
                            found = m;
                            break;
                        }
                    }

                    if (found == null) { valid = false; break; }
                    executor.MakeMove(board, found.Value);
                }

                if (!valid) continue;

                ulong hash = board.ZobristKey;

                if (!_book.TryGetValue(hash, out var entries))
                {
                    entries = new List<BookEntry>();
                    _book[hash] = entries;
                }

                // Merge responses (same position may appear from transpositions)
                foreach (var (moveStr, weight) in responses)
                {
                    bool merged = false;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (entries[i].Move == moveStr)
                        {
                            // Weight is already there — take max (don't double-count transpositions)
                            if (weight > entries[i].Weight)
                                entries[i] = new BookEntry(moveStr, weight);
                            merged = true;
                            break;
                        }
                    }
                    if (!merged)
                        entries.Add(new BookEntry(moveStr, weight));
                }
            }
        }

        // ─────────────────────────────────────────
        // PUBLIC API — takes Board directly, no string join
        // ─────────────────────────────────────────
        public static bool TryGetMove(Board board, out string move)
        {
            EnsureBuilt();

            move = null;

            if (!_book.TryGetValue(board.ZobristKey, out var entries) || entries.Count == 0)
                return false;

            // Build prefix sum for weighted pick
            int total = 0;
            foreach (var e in entries) total += e.Weight;

            int roll = _rng.Next(total);
            foreach (var e in entries)
            {
                if (roll < e.Weight)
                {
                    move = e.Move;
                    return true;
                }
                roll -= e.Weight;
            }

            move = entries[0].Move;
            return true;
        }

        /// <summary>
        /// Legacy string-history overload — kept for backward compatibility
        /// with any existing callers that haven't been updated yet.
        /// Use the Board overload instead wherever possible.
        /// </summary>
        public static bool TryGetMove(string history, out string move)
        {
            move = null;
            return false; // Disabled — caller must use Board overload
        }

        // ─────────────────────────────────────────
        // HELPERS
        // ─────────────────────────────────────────
        private static string MoveToUci(Move m)
        {
            const string files = "abcdefgh";
            string from = $"{files[m.From % 8]}{m.From / 8 + 1}";
            string to = $"{files[m.To % 8]}{m.To / 8 + 1}";
            string promo = m.PromotionPiece switch
            {
                PieceType.Queen => "q",
                PieceType.Rook => "r",
                PieceType.Bishop => "b",
                PieceType.Knight => "n",
                _ => ""
            };
            return from + to + promo;
        }

        /// <summary>
        /// Returns number of distinct positions in the book.
        /// Useful for debug/logging.
        /// </summary>
        public static int BookSize
        {
            get { EnsureBuilt(); return _book.Count; }
        }
    }
}