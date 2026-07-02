using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SiphoChess
{
    public enum GameMode { HumanVsEngine, EngineVsHuman, HumanVsHuman, EngineVsEngine }

    public class MainForm : Form
    {
        // ─────────────────────────────────────────
        // PIECE IMAGE CACHE
        // ─────────────────────────────────────────
        private static readonly Dictionary<string, Image?> _imageCache = new();

        private static Image? LoadCached(string path)
        {
            if (_imageCache.TryGetValue(path, out var cached)) return cached;
            if (!File.Exists(path)) { _imageCache[path] = null; return null; }
            using var raw = Image.FromFile(path);
            var bmp = new Bitmap(raw);
            _imageCache[path] = bmp;
            return bmp;
        }

        // ─────────────────────────────────────────
        // CORE
        // ─────────────────────────────────────────
        private readonly List<ulong> _positionHistory = new();
        private readonly Board _board = new();
        private readonly MoveGenerator _generator = new();
        private readonly MoveExecutor _executor = new();
        private readonly Search _search = new();

        // ─────────────────────────────────────────
        // UI CONTROLS
        // ─────────────────────────────────────────
        private readonly Panel _boardPanel = new();
        private readonly Button[,] _squares = new Button[8, 8];
        private readonly ListBox _moveList = new();
        private readonly Label _statusLabel = new();
        private readonly Label _engineLabel = new();
        private readonly TrackBar _depthTrack = new();
        private readonly Label _depthLabel = new();
        private readonly ComboBox _modeCombo = new();
        private readonly Button _newGameBtn = new();
        private readonly Button _takeBackBtn = new();
        private readonly Button _pauseBtn = new();
        private readonly Label _evalLabel = new();

        // ── Live ELO tracker panel (below the board) ──
        private readonly LiveEloPanel _eloPanel = new();

        // ─────────────────────────────────────────
        // STATE
        // ─────────────────────────────────────────
        private int _selectedSquare = -1;
        private List<Move> _legalMovesForSelected = new();
        private readonly Stack<(Move move, UnmakeInfo info, string san)> _history = new();
        private GameMode _mode = GameMode.HumanVsEngine;
        private bool _engineThinking = false;
        private bool _paused = false;
        private int _timeLimitMs = 1500;
        private int _moveNumber = 1;
        private int _gameId = 0;

        // Track which colour is "engine A" (white on even games, black on odd)
        // so we can attribute wins/losses correctly across colour alternation
        private int _engineVsEngineGameCount = 0;

        private int _premoveFrom = -1;
        private int _premoveTo = -1;
        private PieceType _premovePromo = PieceType.None;

        private List<Move> _cachedLegalMoves = new();
        private bool _cachedLegalValid = false;

        // ─────────────────────────────────────────
        // COLORS
        // ─────────────────────────────────────────
        private static readonly Color LightSquare = Color.FromArgb(240, 217, 181);
        private static readonly Color DarkSquare = Color.FromArgb(181, 136, 99);
        private static readonly Color SelectedColor = Color.FromArgb(246, 246, 105);
        private static readonly Color MoveHint = Color.FromArgb(130, 205, 110);
        private static readonly Color PremoveColor = Color.FromArgb(220, 80, 80);
        private static readonly Color PanelBg = Color.FromArgb(34, 34, 54);
        private static readonly Color TextColor = Color.FromArgb(232, 232, 232);
        private static readonly Color AccentColor = Color.FromArgb(245, 200, 66);
        private static readonly Color LastMoveColor = Color.FromArgb(180, 210, 100);

        private const int SqSize = 72;
        private const int BoardSize = SqSize * 8;
        private const int PanelW = 250;
        private const int EloPanelH = 180;

        private int _lastMoveFrom = -1;
        private int _lastMoveTo = -1;

        // ─────────────────────────────────────────
        // CONSTRUCTOR
        // ─────────────────────────────────────────
        public MainForm()
        {
            Text = "SiphoChess";
            Width = BoardSize + PanelW + 16;
            Height = BoardSize + EloPanelH + 48;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = PanelBg;
            Font = new Font("Segoe UI", 9f);

            _positionHistory.Add(_board.ZobristKey);
            BuildLayout();
            RefreshBoard();
        }

        // ─────────────────────────────────────────
        // LAYOUT
        // ─────────────────────────────────────────
        private void BuildLayout()
        {
            _boardPanel.Size = new Size(BoardSize, BoardSize);
            _boardPanel.Location = new Point(0, 0);
            _boardPanel.BackColor = PanelBg;
            Controls.Add(_boardPanel);

            for (int r = 0; r < 8; r++)
                for (int f = 0; f < 8; f++)
                {
                    var btn = new Button
                    {
                        Size = new Size(SqSize, SqSize),
                        Location = new Point(f * SqSize, (7 - r) * SqSize),
                        Tag = r * 8 + f,
                        FlatStyle = FlatStyle.Flat,
                        ImageAlign = ContentAlignment.MiddleCenter,
                        BackgroundImageLayout = ImageLayout.Stretch,
                        Cursor = Cursors.Hand
                    };
                    btn.FlatAppearance.BorderSize = 0;
                    btn.Click += SquareClick;
                    _squares[r, f] = btn;
                    _boardPanel.Controls.Add(btn);
                }

            // Live ELO panel below the board
            _eloPanel.Location = new Point(0, BoardSize + 2);
            _eloPanel.Size = new Size(BoardSize, EloPanelH);
            _eloPanel.BackColor = Color.FromArgb(18, 18, 36);
            Controls.Add(_eloPanel);

            // Right panel
            int px = BoardSize + 8;
            int py = 0;

            _statusLabel.Location = new Point(px, py += 12);
            _statusLabel.Size = new Size(PanelW, 22);
            _statusLabel.ForeColor = AccentColor;
            _statusLabel.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            _statusLabel.Text = "White to move";
            Controls.Add(_statusLabel);

            _engineLabel.Location = new Point(px, py += 28);
            _engineLabel.Size = new Size(PanelW, 18);
            _engineLabel.ForeColor = Color.FromArgb(100, 220, 130);
            _engineLabel.Font = new Font("Consolas", 8f);
            _engineLabel.Text = "Engine ready";
            Controls.Add(_engineLabel);

            _evalLabel.Location = new Point(px, py += 22);
            _evalLabel.Size = new Size(PanelW, 18);
            _evalLabel.ForeColor = Color.FromArgb(180, 180, 220);
            _evalLabel.Font = new Font("Consolas", 8f);
            Controls.Add(_evalLabel);

            var moveListLabel = new Label
            {
                Text = "MOVES",
                Location = new Point(px, py += 24),
                Size = new Size(PanelW, 16),
                ForeColor = Color.FromArgb(150, 150, 180),
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
            };
            Controls.Add(moveListLabel);

            _moveList.Location = new Point(px, py += 20);
            _moveList.Size = new Size(PanelW, 190);
            _moveList.BackColor = Color.FromArgb(22, 22, 42);
            _moveList.ForeColor = TextColor;
            _moveList.Font = new Font("Consolas", 9f);
            _moveList.BorderStyle = BorderStyle.None;
            _moveList.SelectionMode = SelectionMode.None;
            Controls.Add(_moveList);

            var diffLabel = new Label
            {
                Text = "DIFFICULTY",
                Location = new Point(px, py += 200),
                Size = new Size(PanelW, 16),
                ForeColor = Color.FromArgb(150, 150, 180),
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
            };
            Controls.Add(diffLabel);

            _depthLabel.Location = new Point(px, py += 20);
            _depthLabel.Size = new Size(PanelW, 16);
            _depthLabel.ForeColor = TextColor;
            _depthLabel.Text = "Think time: 1.5s";
            Controls.Add(_depthLabel);

            _depthTrack.Location = new Point(px, py += 20);
            _depthTrack.Size = new Size(PanelW, 30);
            _depthTrack.Minimum = 1;
            _depthTrack.Maximum = 10;
            _depthTrack.Value = 3;
            _depthTrack.TickStyle = TickStyle.None;
            _depthTrack.BackColor = PanelBg;
            _depthTrack.ValueChanged += (s, e) =>
            {
                _timeLimitMs = _depthTrack.Value * _depthTrack.Value * 60;
                _depthLabel.Text = $"Think time: {_timeLimitMs / 1000.0:0.0}s";
            };
            Controls.Add(_depthTrack);

            var modeLabel = new Label
            {
                Text = "MODE",
                Location = new Point(px, py += 40),
                Size = new Size(PanelW, 16),
                ForeColor = Color.FromArgb(150, 150, 180),
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold)
            };
            Controls.Add(modeLabel);

            _modeCombo.Location = new Point(px, py += 20);
            _modeCombo.Size = new Size(PanelW, 24);
            _modeCombo.BackColor = Color.FromArgb(22, 22, 42);
            _modeCombo.ForeColor = TextColor;
            _modeCombo.FlatStyle = FlatStyle.Flat;
            _modeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _modeCombo.Items.AddRange(new object[]
            {
                "Human vs Engine",
                "Engine vs Human",
                "Human vs Human",
                "Engine vs Engine"
            });
            _modeCombo.SelectedIndex = 0;
            _modeCombo.SelectedIndexChanged += (s, e) =>
            {
                _mode = (GameMode)_modeCombo.SelectedIndex;
                _pauseBtn.Enabled = _mode == GameMode.EngineVsEngine;
                InvalidateLegalCache();
                MaybeTriggerEngine();
            };
            Controls.Add(_modeCombo);

            py += 34;
            _newGameBtn.Location = new Point(px, py);
            _newGameBtn.Size = new Size(116, 32);
            _newGameBtn.Text = "New Game";
            _newGameBtn.BackColor = Color.FromArgb(50, 50, 80);
            _newGameBtn.ForeColor = TextColor;
            _newGameBtn.FlatStyle = FlatStyle.Flat;
            _newGameBtn.FlatAppearance.BorderColor = AccentColor;
            _newGameBtn.Cursor = Cursors.Hand;
            _newGameBtn.Click += NewGame;
            Controls.Add(_newGameBtn);

            _takeBackBtn.Location = new Point(px + 124, py);
            _takeBackBtn.Size = new Size(116, 32);
            _takeBackBtn.Text = "⟵ Take Back";
            _takeBackBtn.BackColor = Color.FromArgb(50, 50, 80);
            _takeBackBtn.ForeColor = TextColor;
            _takeBackBtn.FlatStyle = FlatStyle.Flat;
            _takeBackBtn.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 140);
            _takeBackBtn.Cursor = Cursors.Hand;
            _takeBackBtn.Click += TakeBack;
            Controls.Add(_takeBackBtn);

            _pauseBtn.Location = new Point(px, py + 40);
            _pauseBtn.Size = new Size(240, 32);
            _pauseBtn.Text = "⏸ Pause Engine";
            _pauseBtn.BackColor = Color.FromArgb(50, 50, 80);
            _pauseBtn.ForeColor = TextColor;
            _pauseBtn.FlatStyle = FlatStyle.Flat;
            _pauseBtn.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 140);
            _pauseBtn.Cursor = Cursors.Hand;
            _pauseBtn.Enabled = false;
            _pauseBtn.Click += TogglePause;
            Controls.Add(_pauseBtn);
        }

        // ─────────────────────────────────────────
        // LEGAL MOVE CACHE
        // ─────────────────────────────────────────
        private void InvalidateLegalCache() => _cachedLegalValid = false;

        private List<Move> GetLegalMoves()
        {
            if (!_cachedLegalValid)
            {
                _cachedLegalMoves = _generator.GenerateLegalMoves(_board);
                _cachedLegalValid = true;
            }
            return _cachedLegalMoves;
        }

        // ─────────────────────────────────────────
        // CLICK LOGIC
        // ─────────────────────────────────────────
        private void SquareClick(object? sender, EventArgs e)
        {
            if (_mode == GameMode.EngineVsEngine) return;

            int sq = (int)((Button)sender!).Tag;

            bool humanTurn = _mode == GameMode.HumanVsHuman
                || (_mode == GameMode.HumanVsEngine && _board.WhiteToMove)
                || (_mode == GameMode.EngineVsHuman && !_board.WhiteToMove);

            if (_engineThinking) { HandlePremoveClick(sq); return; }
            if (!humanTurn) return;

            if (_selectedSquare == -1) { TrySelect(sq); return; }

            var savedLegal = _legalMovesForSelected;
            var move = savedLegal.FirstOrDefault(m => m.From == _selectedSquare && m.To == sq);

            _selectedSquare = -1;
            _legalMovesForSelected.Clear();

            if (move.Equals(default(Move))) { TrySelect(sq); return; }

            var promos = savedLegal
                .Where(m => m.From == move.From && m.To == move.To && m.PromotionPiece != PieceType.None)
                .ToList();

            if (promos.Count > 0) move = PickPromotionMove(promos);

            ApplyMove(move);
            RefreshBoard();
            MaybeTriggerEngine();
        }

        // ─────────────────────────────────────────
        // PREMOVE
        // ─────────────────────────────────────────
        private void HandlePremoveClick(int sq)
        {
            if (_premoveFrom == -1)
            {
                bool hasFriendly = !_board.WhiteToMove
                    ? BitboardHelper.IsSet(_board.WhitePieces, sq)
                    : BitboardHelper.IsSet(_board.BlackPieces, sq);
                if (!hasFriendly) return;
                _premoveFrom = sq;
                RefreshBoard();
                HighlightSquare(sq, PremoveColor);
                return;
            }

            if (sq == _premoveFrom) { ClearPremove(); RefreshBoard(); return; }

            _premoveTo = sq;

            bool isWhitePawn = BitboardHelper.IsSet(_board.WhitePawns, _premoveFrom);
            bool isBlackPawn = BitboardHelper.IsSet(_board.BlackPawns, _premoveFrom);
            if ((isWhitePawn && sq / 8 == 7) || (isBlackPawn && sq / 8 == 0))
                _premovePromo = AskPromotionPiece();

            RefreshBoard();
            HighlightSquare(_premoveFrom, PremoveColor);
            HighlightSquare(_premoveTo, PremoveColor);
        }

        private void ExecutePremoveIfValid()
        {
            if (_premoveFrom == -1 || _premoveTo == -1) return;

            int from = _premoveFrom; int to = _premoveTo; PieceType pro = _premovePromo;
            ClearPremove();

            var legal = GetLegalMoves();
            Move match = default;
            foreach (var m in legal)
            {
                if (m.From != from || m.To != to) continue;
                if (pro != PieceType.None && m.PromotionPiece != pro) continue;
                if (pro == PieceType.None && m.PromotionPiece != PieceType.None
                    && m.PromotionPiece != PieceType.Queen) continue;
                match = m; break;
            }

            if (match.Equals(default(Move))) { RefreshBoard(); return; }
            ApplyMove(match);
            RefreshBoard();
            MaybeTriggerEngine();
        }

        private void ClearPremove() { _premoveFrom = -1; _premoveTo = -1; _premovePromo = PieceType.None; }

        private PieceType AskPromotionPiece()
        {
            PieceType chosen = PieceType.Queen;
            using var dlg = new Form
            {
                Text = "Promote to...",
                Size = new Size(332, 80),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = PanelBg,
                MaximizeBox = false,
                MinimizeBox = false
            };
            var pieces = new[] {
                (PieceType.Queen, "♛ Queen"), (PieceType.Rook, "♜ Rook"),
                (PieceType.Bishop, "♝ Bishop"), (PieceType.Knight, "♞ Knight"),
            };
            int x = 8;
            foreach (var (pt, label) in pieces)
            {
                var pt2 = pt;
                var btn = new Button
                {
                    Text = label,
                    Size = new Size(76, 40),
                    Location = new Point(x, 12),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(50, 50, 80),
                    ForeColor = TextColor
                };
                btn.Click += (s, ev) => { chosen = pt2; dlg.Close(); };
                dlg.Controls.Add(btn); x += 80;
            }
            dlg.ShowDialog(this);
            return chosen;
        }

        private Move PickPromotionMove(List<Move> promos)
        {
            var piece = AskPromotionPiece();
            var found = promos.FirstOrDefault(m => m.PromotionPiece == piece);
            return found.Equals(default(Move)) ? promos[0] : found;
        }

        private void TrySelect(int sq)
        {
            bool hasFriendly = _board.WhiteToMove
                ? BitboardHelper.IsSet(_board.WhitePieces, sq)
                : BitboardHelper.IsSet(_board.BlackPieces, sq);

            if (!hasFriendly) { RefreshBoard(); return; }
            _selectedSquare = sq;
            _legalMovesForSelected = GetLegalMoves().Where(m => m.From == sq).ToList();
            RefreshBoard();
            HighlightSquare(sq, SelectedColor);
            foreach (var m in _legalMovesForSelected) HighlightSquare(m.To, MoveHint);
        }

        // ─────────────────────────────────────────
        // APPLY MOVE
        // ─────────────────────────────────────────
        private void ApplyMove(Move move)
        {
            string san = BuildSAN(move);
            var info = _executor.MakeMove(_board, move);
            _lastMoveFrom = move.From;
            _lastMoveTo = move.To;
            _positionHistory.Add(_board.ZobristKey);
            InvalidateLegalCache();
            _history.Push((move, info, san));
            AddMoveToList(san);
            UpdateStatus();
            // Record game end for human moves (engine moves call this separately
            // so they can await the EvE restart delay — -1 means no auto-restart)
            if (!_engineThinking)
                CheckAndRecordGameEnd(-1);
        }

        // ─────────────────────────────────────────
        // SAN NOTATION
        // ─────────────────────────────────────────
        private string BuildSAN(Move move)
        {
            const string files = "abcdefgh";
            if (move.IsCastle) return move.To > move.From ? "O-O" : "O-O-O";

            string toStr = $"{files[move.To % 8]}{move.To / 8 + 1}";
            string promoStr = move.PromotionPiece switch
            {
                PieceType.Queen => "=Q",
                PieceType.Rook => "=R",
                PieceType.Bishop => "=B",
                PieceType.Knight => "=N",
                _ => ""
            };

            if (move.Piece == PieceType.Pawn)
                return move.IsCapture ? $"{files[move.From % 8]}x{toStr}{promoStr}" : $"{toStr}{promoStr}";

            string pieceChar = move.Piece switch
            {
                PieceType.Knight => "N",
                PieceType.Bishop => "B",
                PieceType.Rook => "R",
                PieceType.Queen => "Q",
                PieceType.King => "K",
                _ => ""
            };

            var allLegal = GetLegalMoves();
            var ambiguous = allLegal.Where(m => m.Piece == move.Piece && m.To == move.To && m.From != move.From).ToList();
            string disambig = "";
            if (ambiguous.Count > 0)
            {
                bool sameFile = ambiguous.Any(m => (m.From % 8) == (move.From % 8));
                bool sameRank = ambiguous.Any(m => (m.From / 8) == (move.From / 8));
                if (!sameFile) disambig = files[move.From % 8].ToString();
                else if (!sameRank) disambig = (move.From / 8 + 1).ToString();
                else disambig = $"{files[move.From % 8]}{move.From / 8 + 1}";
            }
            return $"{pieceChar}{disambig}{(move.IsCapture ? "x" : "")}{toStr}";
        }

        // ─────────────────────────────────────────
        // MOVE LIST
        // ─────────────────────────────────────────
        private void AddMoveToList(string san)
        {
            if (_board.WhiteToMove)
            {
                if (_moveList.Items.Count > 0)
                {
                    string last = _moveList.Items[_moveList.Items.Count - 1].ToString()!;
                    _moveList.Items[_moveList.Items.Count - 1] = last.PadRight(14) + san;
                }
            }
            else
            {
                _moveList.Items.Add($"{_moveNumber,3}. {san}");
                _moveNumber++;
            }
            _moveList.TopIndex = _moveList.Items.Count - 1;
        }

        // ─────────────────────────────────────────
        // ENGINE
        // ─────────────────────────────────────────
        private void MaybeTriggerEngine()
        {
            if (_paused || _engineThinking) return;
            bool engineTurn =
                (_mode == GameMode.HumanVsEngine && !_board.WhiteToMove) ||
                (_mode == GameMode.EngineVsHuman && _board.WhiteToMove) ||
                (_mode == GameMode.EngineVsEngine);
            if (engineTurn) _ = EngineMove();
        }

        private async Task EngineMove()
        {
            if (_engineThinking || _paused) return;
            _engineThinking = true;
            int capturedGameId = _gameId;
            SetEngineStatus("thinking...");

            var boardCopy = _board.Clone();
            _search.SetGameHistory(_positionHistory);
            Move best = default;

            await Task.Run(() => { best = _search.FindBestMove(boardCopy, _timeLimitMs); });

            if (_gameId != capturedGameId || IsDisposed) { _engineThinking = false; return; }

            if (!best.Equals(default(Move)))
            {
                ApplyMove(best);
                RefreshBoard();

                // ── Check if game just ended; record result for ELO tracking in ALL modes ──
                CheckAndRecordGameEnd(capturedGameId);
            }

            _engineThinking = false;
            SetEngineStatus("ready");

            if (_premoveFrom != -1)
                ExecutePremoveIfValid();
            else if (_mode == GameMode.EngineVsEngine && !_paused)
            {
                // Only keep going if the game didn't just end (CheckAndRecordGameEnd
                // handles the NewGame restart for EvE, so we just check legal moves)
                if (GetLegalMoves().Count > 0)
                {
                    await Task.Delay(50);
                    MaybeTriggerEngine();
                }
            }
        }

        // ── Checks if the game just ended and records the outcome for ELO tracking ──
        // Called after every move (engine or human) in any mode.
        private async void CheckAndRecordGameEnd(int capturedGameId)
        {
            var legal = GetLegalMoves();
            bool inChk = _generator.IsInCheck(_board, _board.WhiteToMove);
            bool isMate = legal.Count == 0 && inChk;
            bool isDraw = (legal.Count == 0 && !inChk)
                        || DrawDetector.IsFiftyMoveRule(_board)
                        || DrawDetector.IsInsufficientMaterial(_board);

            if (!isMate && !isDraw) return;

            GameOutcome outcome;
            if (isDraw)
            {
                outcome = GameOutcome.Draw;
            }
            else
            {
                // Side to move is mated — the OTHER side won.
                // "Win" = engine won, "Loss" = engine lost (or in EvE, engine-A won).
                bool whiteWon = !_board.WhiteToMove;

                outcome = _mode switch
                {
                    // Engine plays black — engine wins if black won
                    GameMode.HumanVsEngine => whiteWon ? GameOutcome.Loss : GameOutcome.Win,
                    // Engine plays white — engine wins if white won
                    GameMode.EngineVsHuman => whiteWon ? GameOutcome.Win : GameOutcome.Loss,
                    // EvE: track from engine-A's perspective (white on even games)
                    GameMode.EngineVsEngine =>
                        (whiteWon == (_engineVsEngineGameCount % 2 == 0))
                            ? GameOutcome.Win : GameOutcome.Loss,
                    // HvH: no engine, so just record from white's side for reference
                    _ => whiteWon ? GameOutcome.Win : GameOutcome.Loss,
                };
            }

            _eloPanel.RecordGame(outcome);

            if (_mode == GameMode.EngineVsEngine)
            {
                _engineVsEngineGameCount++;
                await Task.Delay(700);
                if (_gameId == capturedGameId && !IsDisposed && !_paused)
                    NewGame(null, EventArgs.Empty);
            }
        }

        private void SetEngineStatus(string msg)
        {
            void Set() => _engineLabel.Text = $"Engine: {msg}";
            if (InvokeRequired) Invoke(Set); else Set();
        }

        // ─────────────────────────────────────────
        // GAME CONTROLS
        // ─────────────────────────────────────────
        private void NewGame(object? sender, EventArgs e)
        {
            _gameId++;
            _engineThinking = false;
            _paused = false;
            _pauseBtn.Text = "⏸ Pause Engine";

            _board.SetStartingPosition();
            _search.Reset();
            ClearPremove();

            _history.Clear();
            _positionHistory.Clear();
            _positionHistory.Add(_board.ZobristKey);
            _moveList.Items.Clear();
            _moveNumber = 1;
            _selectedSquare = -1;
            _lastMoveFrom = -1;
            _lastMoveTo = -1;
            _legalMovesForSelected.Clear();
            InvalidateLegalCache();

            // Don't reset _eloPanel here — it accumulates across games
            // Only reset ELO if the user explicitly changes mode away from EvE
            UpdateStatus();
            RefreshBoard();

            Task.Delay(80).ContinueWith(_ => BeginInvoke(MaybeTriggerEngine));
        }

        private void TakeBack(object? sender, EventArgs e)
        {
            if (_engineThinking || _history.Count == 0) return;
            ClearPremove();

            int undoCount = (_mode == GameMode.HumanVsEngine
                          || _mode == GameMode.EngineVsHuman) ? 2 : 1;

            for (int i = 0; i < undoCount && _history.Count > 0; i++)
            {
                var (move, info, _) = _history.Pop();
                _executor.UnmakeMove(_board, move, info);
                if (_positionHistory.Count > 0)
                    _positionHistory.RemoveAt(_positionHistory.Count - 1);
                RemoveLastSANFromMoveList();
            }

            if (_history.Count > 0) { var (top, _, _) = _history.Peek(); _lastMoveFrom = top.From; _lastMoveTo = top.To; }
            else { _lastMoveFrom = -1; _lastMoveTo = -1; }

            InvalidateLegalCache();
            UpdateStatus();
            RefreshBoard();
        }

        private void RemoveLastSANFromMoveList()
        {
            if (_moveList.Items.Count == 0) return;
            string last = _moveList.Items[_moveList.Items.Count - 1].ToString()!;
            string whiteMove = last.Length > 14 ? last[..14].TrimEnd() : "";
            string blackPart = last.Length > 14 ? last[14..].Trim() : "";
            if (blackPart.Length > 0)
                _moveList.Items[_moveList.Items.Count - 1] = $"{_moveNumber - 1,3}. {whiteMove.Split('.')[^1].Trim()}";
            else
            {
                _moveList.Items.RemoveAt(_moveList.Items.Count - 1);
                _moveNumber = Math.Max(1, _moveNumber - 1);
            }
        }

        private void TogglePause(object? sender, EventArgs e)
        {
            _paused = !_paused;
            _pauseBtn.Text = _paused ? "▶ Resume Engine" : "⏸ Pause Engine";
            if (!_paused) MaybeTriggerEngine();
        }

        // ─────────────────────────────────────────
        // BOARD RENDERING
        // ─────────────────────────────────────────
        private void RefreshBoard()
        {
            for (int r = 0; r < 8; r++)
                for (int f = 0; f < 8; f++)
                {
                    int sq = r * 8 + f;
                    var btn = _squares[r, f];
                    Color baseColor = (r + f) % 2 == 0 ? LightSquare : DarkSquare;
                    if (sq == _lastMoveFrom || sq == _lastMoveTo)
                        baseColor = Blend(baseColor, LastMoveColor, 0.45f);
                    btn.BackColor = baseColor;
                    btn.Text = "";
                    btn.Image = GetPieceImageForSquare(sq);
                }
            if (_premoveFrom != -1) HighlightSquare(_premoveFrom, PremoveColor);
            if (_premoveTo != -1) HighlightSquare(_premoveTo, PremoveColor);
        }

        private static Color Blend(Color a, Color b, float t) =>
            Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));

        private void HighlightSquare(int sq, Color color)
        {
            int r = sq / 8, f = sq % 8;
            _squares[r, f].BackColor = color;
        }

        // ─────────────────────────────────────────
        // STATUS
        // ─────────────────────────────────────────
        private void UpdateStatus()
        {
            var legal = GetLegalMoves();
            bool inCheck = _generator.IsInCheck(_board, _board.WhiteToMove);
            string side = _board.WhiteToMove ? "White" : "Black";

            if (legal.Count == 0)
            {
                _statusLabel.Text = inCheck
                    ? $"☆ Checkmate — {(_board.WhiteToMove ? "Black" : "White")} wins!"
                    : "½ Stalemate — Draw";
                _statusLabel.ForeColor = Color.FromArgb(220, 80, 80);
            }
            else
            {
                _statusLabel.Text = inCheck ? $"{side} to move  ⚠ Check!" : $"{side} to move";
                _statusLabel.ForeColor = AccentColor;
            }
        }

        // ─────────────────────────────────────────
        // PIECE IMAGES
        // ─────────────────────────────────────────
        private readonly Dictionary<string, Image?> _resizedCache = new();

        private Image? GetPieceImageForSquare(int square)
        {
            bool white = BitboardHelper.IsSet(_board.WhitePieces, square);
            bool black = BitboardHelper.IsSet(_board.BlackPieces, square);
            if (!white && !black) return null;

            string color = white ? "white" : "black";
            string name;
            if (BitboardHelper.IsSet(_board.WhitePawns | _board.BlackPawns, square)) name = "pawn";
            else if (BitboardHelper.IsSet(_board.WhiteKnights | _board.BlackKnights, square)) name = "knight";
            else if (BitboardHelper.IsSet(_board.WhiteBishops | _board.BlackBishops, square)) name = "bishop";
            else if (BitboardHelper.IsSet(_board.WhiteRooks | _board.BlackRooks, square)) name = "rook";
            else if (BitboardHelper.IsSet(_board.WhiteQueens | _board.BlackQueens, square)) name = "queen";
            else if (BitboardHelper.IsSet(_board.WhiteKing | _board.BlackKing, square)) name = "king";
            else return null;

            string path = $"Pieces/{color}-{name}.png";
            if (_resizedCache.TryGetValue(path, out var cached)) return cached;
            var raw = LoadCached(path);
            if (raw == null) { _resizedCache[path] = null; return null; }
            var resized = new Bitmap(raw, new Size(SqSize - 8, SqSize - 8));
            _resizedCache[path] = resized;
            return resized;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // LIVE ELO PANEL
    //
    // Tracks W/D/L across engine-vs-engine games and estimates ELO using the
    // exact same formula as Gauntlet.cs:
    //   ELO diff = -400 * log10(1/score - 1)
    //
    // Only activates (shows data) when the engine has played at least 1 game.
    // While no EvE games have been played it shows a helpful idle message.
    //
    // The ELO estimate is plotted as a running line so you can see it converge
    // (or diverge) as more games are played. Each data point is one game.
    // ═══════════════════════════════════════════════════════════════════════════
    public enum GameOutcome { Win, Draw, Loss }

    public class LiveEloPanel : Panel
    {
        // Per-game history for the chart line
        private readonly List<double> _eloAfterGame = new();   // running ELO estimate
        private readonly List<GameOutcome> _outcomes = new();  // W/D/L per game

        // Running totals
        private int _wins = 0, _draws = 0, _losses = 0;

        // ── Colors ──
        private static readonly Color BgColor = Color.FromArgb(18, 18, 36);
        private static readonly Color GridColor = Color.FromArgb(42, 42, 68);
        private static readonly Color TextMuted = Color.FromArgb(110, 110, 150);
        private static readonly Color LineColor = Color.FromArgb(100, 180, 255);   // blue ELO line
        private static readonly Color WinColor = Color.FromArgb(80, 200, 120);
        private static readonly Color DrawColor = Color.FromArgb(200, 180, 80);
        private static readonly Color LossColor = Color.FromArgb(200, 80, 80);
        private static readonly Color AccentYellow = Color.FromArgb(245, 200, 66);

        public LiveEloPanel() { DoubleBuffered = true; ResizeRedraw = true; }

        // ── Called by MainForm when a game ends ──
        public void RecordGame(GameOutcome outcome)
        {
            _outcomes.Add(outcome);
            switch (outcome)
            {
                case GameOutcome.Win: _wins++; break;
                case GameOutcome.Draw: _draws++; break;
                case GameOutcome.Loss: _losses++; break;
            }

            int total = _wins + _draws + _losses;
            double score = (_wins + 0.5 * _draws) / total;
            double elo = ComputeElo(score);
            _eloAfterGame.Add(elo);

            // Must update UI on the UI thread
            if (InvokeRequired) Invoke(new Action(Invalidate));
            else Invalidate();
        }

        public void Reset()
        {
            _wins = _draws = _losses = 0;
            _eloAfterGame.Clear();
            _outcomes.Clear();
            if (InvokeRequired) Invoke(new Action(Invalidate));
            else Invalidate();
        }

        // ── ELO formula (identical to Gauntlet.cs) ──
        private static double ComputeElo(double score)
        {
            score = Math.Max(0.001, Math.Min(0.999, score));
            return -400.0 * Math.Log10(1.0 / score - 1.0);
        }

        // ── 95% confidence margin ──
        private static double EloMargin(int games, double score)
        {
            score = Math.Max(0.001, Math.Min(0.999, score));
            double stdDev = Math.Sqrt(score * (1 - score) / games);
            return 1.96 * (400.0 / Math.Log(10)) * stdDev / (score * (1 - score));
        }

        // ─────────────────────────────────────────────────────────
        // PAINT
        // ─────────────────────────────────────────────────────────
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var rc = ClientRectangle;
            g.Clear(BgColor);

            int total = _wins + _draws + _losses;

            // ── Header row ──
            using var headerFont = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            using var monoFont = new Font("Consolas", 8f);
            using var bigFont = new Font("Consolas", 11f, FontStyle.Bold);
            using var smallFont = new Font("Consolas", 7f);

            g.DrawString("LIVE ELO TRACKER", headerFont, new SolidBrush(TextMuted), 8, 5);

            if (total == 0)
            {
                // Idle — no EvE games played yet
                string msg = "ELO updates after each completed game";
                var sz = g.MeasureString(msg, monoFont);
                g.DrawString(msg, monoFont, new SolidBrush(TextMuted),
                    (rc.Width - sz.Width) / 2, (rc.Height - sz.Height) / 2);
                return;
            }

            // ── W/D/L badges ──
            int bx = rc.Width - 200;
            DrawBadge(g, monoFont, $"W {_wins}", bx, 5, WinColor);
            DrawBadge(g, monoFont, $"D {_draws}", bx + 62, 5, DrawColor);
            DrawBadge(g, monoFont, $"L {_losses}", bx + 124, 5, LossColor);

            // ── Big ELO number (top right) ──
            double currentElo = _eloAfterGame[^1];
            double score = (_wins + 0.5 * _draws) / total;
            double margin = EloMargin(total, score);
            string eloStr = $"{currentElo:+0;-0;0}";
            string marginStr = $"±{margin:F0}";
            Color eloColor = currentElo > 10 ? WinColor : currentElo < -10 ? LossColor : DrawColor;

            var eloSz = g.MeasureString(eloStr, bigFont);
            g.DrawString(eloStr, bigFont, new SolidBrush(eloColor), 8, 22);
            g.DrawString(marginStr, smallFont, new SolidBrush(TextMuted), 8 + eloSz.Width + 4, 30);
            g.DrawString($"ELO  ({total} games,  {score * 100:F1}% score)", smallFont,
                new SolidBrush(TextMuted), 8, 44);

            // ── Chart area ──
            const int padL = 44;
            const int padR = 12;
            const int padT = 62;
            const int padB = 20;

            int chartX = padL;
            int chartY = padT;
            int chartW = rc.Width - padL - padR;
            int chartH = rc.Height - padT - padB;

            if (chartW < 10 || chartH < 10) return;

            // Y axis: centre on current ELO, show ±range
            double range = Math.Max(50, Math.Abs(currentElo) * 1.5 + margin + 20);
            double yMin = currentElo - range;
            double yMax = currentElo + range;

            // Grid
            using var gridPen = new Pen(GridColor, 1f) { DashStyle = DashStyle.Dash };
            using var borderPen = new Pen(GridColor, 1f);
            g.DrawRectangle(borderPen, chartX, chartY, chartW, chartH);

            // Horizontal grid lines + axis labels
            int gridSteps = 4;
            for (int i = 0; i <= gridSteps; i++)
            {
                double elo = yMin + (yMax - yMin) * i / gridSteps;
                int y = chartY + chartH - (int)((elo - yMin) / (yMax - yMin) * chartH);
                g.DrawLine(gridPen, chartX, y, chartX + chartW, y);
                string lbl = $"{elo:+0;-0;0}";
                g.DrawString(lbl, smallFont, new SolidBrush(TextMuted), 0, y - 6);
            }

            // Zero line
            int zeroY = chartY + chartH - (int)((0 - yMin) / (yMax - yMin) * chartH);
            zeroY = Math.Max(chartY, Math.Min(chartY + chartH, zeroY));
            using var zeroPen = new Pen(Color.FromArgb(70, 70, 110), 1.5f);
            g.DrawLine(zeroPen, chartX, zeroY, chartX + chartW, zeroY);

            // ── Plot the ELO line ──
            int n = _eloAfterGame.Count;
            var pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float x = chartX + (float)i / Math.Max(n - 1, 1) * chartW;
                float y = chartY + chartH - (float)((_eloAfterGame[i] - yMin) / (yMax - yMin) * chartH);
                y = Math.Max(chartY, Math.Min(chartY + chartH, y));
                pts[i] = new PointF(x, y);
            }

            // Fill under/over zero line
            if (n >= 2)
            {
                var fillPts = new List<PointF> { new(chartX, zeroY) };
                fillPts.AddRange(pts);
                fillPts.Add(new PointF(chartX + chartW, zeroY));
                Color fillCol = currentElo >= 0
                    ? Color.FromArgb(30, WinColor)
                    : Color.FromArgb(30, LossColor);
                g.FillPolygon(new SolidBrush(fillCol), fillPts.ToArray());

                using var linePen = new Pen(LineColor, 2f);
                g.DrawLines(linePen, pts);
            }

            // Per-game dots coloured by outcome
            for (int i = 0; i < n; i++)
            {
                Color dotCol = _outcomes[i] switch
                {
                    GameOutcome.Win => WinColor,
                    GameOutcome.Loss => LossColor,
                    _ => DrawColor
                };
                g.FillEllipse(new SolidBrush(dotCol), pts[i].X - 4, pts[i].Y - 4, 8, 8);
                g.DrawEllipse(new Pen(BgColor, 1.5f), pts[i].X - 4, pts[i].Y - 4, 8, 8);
            }

            // Latest dot slightly bigger
            var last = pts[^1];
            g.FillEllipse(new SolidBrush(LineColor), last.X - 5, last.Y - 5, 10, 10);

            // Legend
            int lx = chartX + chartW - 160;
            int ly = rc.Height - 16;
            DrawLegendDot(g, smallFont, "win", WinColor, lx, ly);
            DrawLegendDot(g, smallFont, "draw", DrawColor, lx + 48, ly);
            DrawLegendDot(g, smallFont, "loss", LossColor, lx + 100, ly);
        }

        private static void DrawBadge(Graphics g, Font f, string text, int x, int y, Color col)
        {
            var sz = g.MeasureString(text, f);
            var rc = new Rectangle(x, y, (int)sz.Width + 10, (int)sz.Height + 4);
            using var bg = new SolidBrush(Color.FromArgb(40, col));
            g.FillRectangle(bg, rc);
            g.DrawRectangle(new Pen(Color.FromArgb(100, col), 1f), rc);
            g.DrawString(text, f, new SolidBrush(col), x + 5, y + 2);
        }

        private static void DrawLegendDot(Graphics g, Font f, string label, Color col, int x, int y)
        {
            g.FillEllipse(new SolidBrush(col), x, y + 3, 8, 8);
            g.DrawString(label, f, new SolidBrush(Color.FromArgb(130, 130, 160)), x + 12, y);
        }
    }
}