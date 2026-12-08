using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace BattleshipCS
{
    public class MainForm : Form
    {
        const int CELL = 40;
        const int HOME_Y = 406;          // home grid starts at y=406, away grid at y=0
        const int TOTAL_SHIP_CELLS = 17; // 5 + 4 + 3 + 3 + 2

        // true = two players share this one computer (pass & play with a hand-off screen)
        private readonly bool local;
        private readonly int player; // 1 = host, 2 = client (network mode only)

        // Per-player state. shipsP# = where player #'s fleet sits.
        // pNAttacks = the cells player N has fired at on the opponent's board.
        private readonly bool[,] shipsP1 = new bool[10, 10];
        private readonly bool[,] shipsP2 = new bool[10, 10];
        private readonly bool[,] p1Attacks = new bool[10, 10];
        private readonly bool[,] p2Attacks = new bool[10, 10];
        private int hitsP1, hitsP2; // hits each player has landed on the opponent's fleet

        // A placed ship: its cells are kept together so it can be drawn as one hull.
        private class Ship
        {
            public readonly List<Point> Cells = new List<Point>();
            public readonly char Orientation;
            public Ship(char orientation) { Orientation = orientation; }
        }
        private readonly List<Ship> fleetP1 = new List<Ship>();
        private readonly List<Ship> fleetP2 = new List<Ship>();
        private List<Ship> FleetOf(int p) { return p == 1 ? fleetP1 : fleetP2; }

        // Ship placement
        private int placed = 1;      // which ship is being placed (1..5)
        private int size = 5;
        private char orientation = 'v';

        // Network-mode state
        private bool strategyPhase = true, turnPhase = false, gameOver = false, shipsSent = false;
        private int receivedShipCells = 0;
        private int whosTurn = 1;
        private string endBanner = null; // "You win!" / "You lose." / "Player 2 wins!"

        // Local-mode state
        private int localPhase = 0;   // 0 = player 1 placing, 1 = player 2 placing, 2 = battle
        private int activePlayer = 1; // whose board/turn is on screen in local mode

        private enum HandoffAction { StartP1, ToP2Placement, StartBattle, NextTurn }
        private HandoffAction pendingHandoff;

        // Hit/miss flash shown right after a shot, before the pass-and-play screen.
        private System.Windows.Forms.Timer feedbackTimer;
        private bool feedbackActive;
        private bool feedbackHit;
        private Action afterFeedback;

        private int mouseX = -1, mouseY = -1; // last known cursor position

        // Networking (network mode only)
        private TcpClient tcp;
        private StreamWriter writer;
        private readonly object netLock = new object();
        private readonly Queue<string> incoming = new Queue<string>();
        private readonly object queueLock = new object();
        private System.Windows.Forms.Timer drainTimer;

        // Pass-and-play screen (local mode only): it hides the whole board until the
        // next player clicks the ready button, so nobody can peek at the ships.
        private Panel handoffPanel;
        private Label handoffTitle;
        private Label handoffBody;
        private Button handoffButton;

        // Ocean backdrop: precomputed once so painting is cheap, stable and flicker-free.
        private readonly List<PointF[]> waves = new List<PointF[]>();
        private readonly List<PointF> sparkles = new List<PointF>();
        private LinearGradientBrush oceanBrush;
        private Pen wavePen;
        private SolidBrush sparkleBrush;

        private readonly SolidBrush fillBrush = new SolidBrush(Color.White);
        private readonly Font hintFont = new Font("Segoe UI", 15f, FontStyle.Bold);
        private readonly Font subFont = new Font("Segoe UI", 10.5f);
        private readonly Font bannerFont = new Font("Segoe UI", 26f, FontStyle.Bold);
        private readonly Font chipFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        private readonly Font feedbackFont = new Font("Segoe UI", 30f, FontStyle.Bold);
        private readonly Pen gridLinePen = new Pen(Color.FromArgb(64, 255, 255, 255), 1f);
        private readonly Pen gridBorderPen = new Pen(Color.FromArgb(110, 255, 255, 255), 1.5f);
        private readonly SolidBrush waterTint = new SolidBrush(Color.FromArgb(40, 6, 28, 48));
        private readonly SolidBrush hitBrush = new SolidBrush(Color.FromArgb(229, 57, 53));
        private readonly Pen hitRingPen = new Pen(Color.FromArgb(160, 120, 20, 16), 2f);
        private readonly SolidBrush missBrush = new SolidBrush(Color.FromArgb(255, 213, 79));
        private readonly Pen missRingPen = new Pen(Color.FromArgb(150, 140, 100, 20), 1.5f);

        /// Network game: this window belongs to player 1 (host) or 2 (client).
        public MainForm(TcpClient tcp, int player)
        {
            this.tcp = tcp;
            this.player = player;
            InitForm();
            Text = "Battleship - Place your ships";

            writer = new StreamWriter(tcp.GetStream(), Encoding.ASCII);
            writer.AutoFlush = false;

            Thread reader = new Thread(ReadLoop);
            reader.IsBackground = true;
            reader.Start();

            drainTimer = new System.Windows.Forms.Timer();
            drainTimer.Interval = 50;
            // Only repaint when something actually arrived - repainting 20x a second
            // for an idle socket is what made the board shimmer.
            drainTimer.Tick += (_, _) => { if (DrainIncoming()) Invalidate(); };
            drainTimer.Start();
        }

        /// Local game: two players take turns on this one computer.
        public MainForm()
        {
            local = true;
            InitForm();
            BuildHandoffPanel();
            ShowHandoff(
                HandoffAction.StartP1,
                "Player 1, you're up first",
                "Place your five ships on the bottom grid.\nRight-click rotates a ship before you place it.\n\nPlayer 2: look away - no peeking!",
                "I'm Player 1 - show my board");
        }

        private void InitForm()
        {
            ClientSize = new Size(400, 806);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Battleship";
            BackColor = Color.Black;

            // Double buffering: every repaint is composited off-screen first, so
            // moving the cursor never produces the white flash of a half-painted form.
            DoubleBuffered = true;

            feedbackTimer = new System.Windows.Forms.Timer { Interval = 1100 };
            feedbackTimer.Tick += FeedbackDone;

            BuildOcean();

            // Safety net for multi-monitor setups: if Windows parks the window
            // completely off the virtual screen, pull it back into view.
            Shown += (s, e) =>
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                if (!vs.IntersectsWith(Bounds))
                    Location = new Point(vs.Left + 40, vs.Top + 40);
            };
        }

        private void BuildOcean()
        {
            oceanBrush = new LinearGradientBrush(
                new Rectangle(0, 0, 400, 806),
                Color.FromArgb(9, 42, 66),
                Color.FromArgb(14, 76, 112),
                LinearGradientMode.Vertical);
            wavePen = new Pen(Color.FromArgb(34, 224, 240, 255), 1.6f);
            sparkleBrush = new SolidBrush(Color.FromArgb(64, 255, 255, 255));

            // Seeded, so the ocean looks the same on every repaint.
            Random rnd = new Random(20240612);
            for (int band = 0; band < 7; band++)
            {
                float yBase = 30 + band * 118 + (float)rnd.NextDouble() * 30;
                float amp = 3.5f + (float)rnd.NextDouble() * 3f;
                float waveLen = 70 + (float)rnd.NextDouble() * 50;
                float phase = (float)(rnd.NextDouble() * Math.PI * 2);
                List<PointF> pts = new List<PointF>();
                for (float x = 0; x <= 400; x += 8)
                    pts.Add(new PointF(x, yBase + amp * (float)Math.Sin(phase + x / waveLen * 2 * Math.PI)));
                waves.Add(pts.ToArray());
            }
            for (int i = 0; i < 46; i++)
                sparkles.Add(new PointF((float)rnd.NextDouble() * 398, (float)rnd.NextDouble() * 804));
        }

        // ---------- pass & play (local mode) ----------

        private void BuildHandoffPanel()
        {
            handoffPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(15, 23, 42),
                Visible = false
            };

            handoffTitle = new Label
            {
                AutoSize = false,
                Bounds = new Rectangle(20, 250, 360, 64),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 17f, FontStyle.Bold),
                ForeColor = Color.White
            };

            handoffBody = new Label
            {
                AutoSize = false,
                Bounds = new Rectangle(20, 330, 360, 150),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 11f),
                ForeColor = Color.FromArgb(203, 213, 225)
            };

            handoffButton = new Button
            {
                Bounds = new Rectangle(70, 510, 260, 52),
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White
            };
            handoffButton.FlatAppearance.BorderSize = 0;
            handoffButton.Click += HandoffReady;

            handoffPanel.Controls.Add(handoffTitle);
            handoffPanel.Controls.Add(handoffBody);
            handoffPanel.Controls.Add(handoffButton);
            Controls.Add(handoffPanel);
        }

        private void ShowHandoff(HandoffAction action, string title, string body, string buttonText)
        {
            pendingHandoff = action;
            handoffTitle.Text = title;
            handoffBody.Text = body;
            handoffButton.Text = buttonText;
            handoffPanel.Visible = true;
            handoffPanel.BringToFront();
        }

        // The next player clicked "I'm ready": their board is revealed now.
        private void HandoffReady(object sender, EventArgs e)
        {
            Sfx.Click();
            handoffPanel.Visible = false;
            switch (pendingHandoff)
            {
                case HandoffAction.StartP1:
                    Text = "Battleship - Player 1 placing ships";
                    break;
                case HandoffAction.ToP2Placement:
                    activePlayer = 2;
                    localPhase = 1;
                    ResetPlacement();
                    Text = "Battleship - Player 2 placing ships";
                    break;
                case HandoffAction.StartBattle:
                    activePlayer = 1;
                    localPhase = 2;
                    Text = "Battleship - Player 1's turn";
                    break;
                case HandoffAction.NextTurn:
                    activePlayer = Other(activePlayer);
                    Text = "Battleship - Player " + activePlayer + "'s turn";
                    break;
            }
            Invalidate();
        }

        // ---------- hit/miss flash ----------

        // Shows HIT!/MISS! for about a second. In local mode the pass-and-play
        // screen only comes up afterwards, and the shooter's own half of the board
        // stays covered while the result is displayed (the other player may still
        // be looking at the screen).
        private void ShowShotFeedback(bool hit, Action afterFeedbackAction = null)
        {
            feedbackHit = hit;
            afterFeedback = afterFeedbackAction;
            feedbackActive = true;
            feedbackTimer.Stop();
            feedbackTimer.Start();
            if (hit) Sfx.Hit(); else Sfx.Miss();
            Invalidate();
        }

        private void FeedbackDone(object sender, EventArgs e)
        {
            feedbackTimer.Stop();
            feedbackActive = false;
            Action after = afterFeedback;
            afterFeedback = null;
            if (after != null) after();
            Invalidate();
        }

        // ---------- small helpers ----------

        private static int Other(int p) { return p == 1 ? 2 : 1; }
        private bool[,] ShipsOf(int p) { return p == 1 ? shipsP1 : shipsP2; }
        private bool[,] AttacksOf(int p) { return p == 1 ? p1Attacks : p2Attacks; }
        private void AddHit(int shooter) { if (shooter == 1) hitsP1++; else hitsP2++; }

        private static int CountTrue(bool[,] board)
        {
            int n = 0;
            for (int i = 0; i < 10; i++)
                for (int j = 0; j < 10; j++)
                    if (board[i, j]) n++;
            return n;
        }

        // The five ships are 5, 4, 3, 3, 2 cells - same as the original C++ game.
        // (The first C# port lost this and made every ship size 5.)
        private static int ShipSize(int shipNumber)
        {
            switch (shipNumber)
            {
                case 1: return 5;
                case 2: return 4;
                case 3:
                case 4: return 3;
                case 5: return 2;
                default: return 0;
            }
        }

        private void ResetPlacement()
        {
            placed = 1;
            size = 5;
            orientation = 'v';
        }

        private bool IsPlacing() { return local ? localPhase < 2 : strategyPhase; }

        private bool CanAttack()
        {
            if (gameOver) return false;
            return local ? localPhase == 2 : turnPhase && whosTurn == player;
        }

        // ---------- networking ----------

        private void ReadLoop()
        {
            byte[] buf = new byte[4096];
            StringBuilder pending = new StringBuilder();
            try
            {
                while (true)
                {
                    int n = tcp.GetStream().Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    pending.Append(Encoding.ASCII.GetString(buf, 0, n));
                    string s = pending.ToString();
                    int idx;
                    while ((idx = s.IndexOf('\n')) >= 0)
                    {
                        string line = s.Substring(0, idx).Trim();
                        s = s.Substring(idx + 1);
                        if (line.Length > 0) Enqueue(line);
                    }
                    pending.Clear();
                    pending.Append(s);
                }
            }
            catch (Exception)
            {
                // socket died
            }
            Enqueue("X"); // opponent disconnected
        }

        private void Enqueue(string line)
        {
            lock (queueLock) incoming.Enqueue(line);
        }

        private void Send(string message)
        {
            if (local) return;
            lock (netLock)
            {
                try
                {
                    writer.Write(message);
                    writer.Flush();
                }
                catch (Exception)
                {
                    Text = "Battleship - connection lost";
                }
            }
        }

        private void SendShips()
        {
            StringBuilder sb = new StringBuilder();
            bool[,] board = ShipsOf(player);
            for (int i = 0; i < 10; i++)
                for (int j = 0; j < 10; j++)
                    if (board[i, j])
                        sb.Append("S ").Append(i).Append(' ').Append(j).Append('\n');
            Send(sb.ToString());
        }

        // Returns true when at least one message was processed (i.e. the board changed).
        private bool DrainIncoming()
        {
            List<string> batch = new List<string>();
            lock (queueLock)
            {
                while (incoming.Count > 0) batch.Add(incoming.Dequeue());
            }
            bool changed = false;
            foreach (string line in batch)
            {
                changed = true;
                string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                int x, y;
                if (parts[0] == "S" && parts.Length == 3 && int.TryParse(parts[1], out x) && int.TryParse(parts[2], out y))
                {
                    if (x >= 0 && x < 10 && y >= 0 && y < 10)
                    {
                        ShipsOf(Other(player))[x, y] = true;
                        receivedShipCells++;
                    }
                    // The battle only starts once MY fleet is fully placed AND the
                    // opponent's fleet has arrived. (The C++ original ended the
                    // placement phase as soon as the ships arrived, which locked out
                    // whoever had not placed yet.)
                    if (receivedShipCells >= TOTAL_SHIP_CELLS && placed > 5)
                        StartTurnPhase();
                }
                else if (parts[0] == "A" && parts.Length == 3 && int.TryParse(parts[1], out x) && int.TryParse(parts[2], out y))
                {
                    // The opponent fired at MY board, so record the shot on my own grid.
                    // (The C++ original checked the opponent's ship grid by mistake, so
                    // "you lose" almost never fired and shots onto already-shooted cells
                    // could stall the game.)
                    int shooter = Other(player);
                    bool[,] shotsOnMe = AttacksOf(shooter);
                    if (x >= 0 && x < 10 && y >= 0 && y < 10 && !shotsOnMe[x, y])
                    {
                        shotsOnMe[x, y] = true;
                        bool hit = ShipsOf(player)[x, y];
                        if (hit) AddHit(shooter);
                        // opponent just moved; it is now my turn
                        whosTurn = player;
                        Text = "Battleship - Your turn";
                        CheckWin(shooter);
                        if (!gameOver) ShowShotFeedback(hit); // flash what their shot did to me
                    }
                }
                else if (parts[0] == "X")
                {
                    Text = "Battleship - opponent disconnected";
                }
            }
            return changed;
        }

        // Both fleets are known now: mine is placed, the opponent's has arrived.
        // The host (player 1) fires first, same as the C++ original.
        private void StartTurnPhase()
        {
            if (turnPhase) return;
            strategyPhase = false;
            turnPhase = true;
            Text = (player == 1)
                ? "Battleship - Your turn (you go first)"
                : "Battleship - Opponent's turn";
        }

        // ---------- input ----------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            // Only repaint the cells the ghost-ship preview actually covers, and only
            // when the hovered cell changes. Repainting the whole form on every pixel
            // of mouse movement is what made the board flicker.
            Rectangle before = PreviewBounds();
            mouseX = e.X;
            mouseY = e.Y;
            Rectangle after = PreviewBounds();
            Rectangle dirty = before;
            if (!after.IsEmpty)
                dirty = dirty.IsEmpty ? after : Rectangle.Union(dirty, after);
            if (!dirty.IsEmpty)
                Invalidate(dirty);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (handoffPanel != null && handoffPanel.Visible) return; // board is hidden
            if (feedbackActive && local) return; // result flash is up, hand-off pending

            if (e.Button == MouseButtons.Left)
            {
                if (IsPlacing()) TryPlace(e.X, e.Y);
                else if (CanAttack()) TryAttack(e.X, e.Y);
            }
            else if (e.Button == MouseButtons.Right)
            {
                if (IsPlacing())
                {
                    orientation = (orientation == 'v') ? 'h' : 'v';
                    Sfx.Click();
                }
            }
            Invalidate();
        }

        // ---------- game logic ----------

        private void TryPlace(int x, int y)
        {
            if (placed > 5) return;
            int col = x / CELL;
            int row = (y >= HOME_Y) ? (y - HOME_Y) / CELL : -1;
            if (col < 0 || col >= 10 || row < 0 || row >= 10) return;

            int boardPlayer = local ? activePlayer : player;
            bool[,] board = ShipsOf(boardPlayer);

            int endRow = (orientation == 'v') ? row + size - 1 : row;
            int endCol = (orientation == 'h') ? col + size - 1 : col;
            if (endRow >= 10 || endCol >= 10) return; // no wrap: out of bounds is rejected

            for (int s = 0; s < size; s++)
            {
                int r = (orientation == 'v') ? row + s : row;
                int c = (orientation == 'h') ? col + s : col;
                if (board[c, r]) return; // overlap rejected
            }

            Ship ship = new Ship(orientation);
            for (int s = 0; s < size; s++)
            {
                int r = (orientation == 'v') ? row + s : row;
                int c = (orientation == 'h') ? col + s : col;
                board[c, r] = true;
                ship.Cells.Add(new Point(c, r));
            }
            FleetOf(boardPlayer).Add(ship);

            placed++;
            size = ShipSize(placed);
            Sfx.Place();

            if (placed == 6)
            {
                if (local)
                {
                    if (activePlayer == 1)
                    {
                        Text = "Battleship - pass to Player 2";
                        ShowHandoff(
                            HandoffAction.ToP2Placement,
                            "Player 1 is done",
                            "Pass the computer to Player 2.\nPlayer 1: look away, no peeking!",
                            "I'm Player 2 - let me place my ships");
                    }
                    else
                    {
                        Text = "Battleship - pass to Player 1";
                        ShowHandoff(
                            HandoffAction.StartBattle,
                            "Player 2 is done",
                            "Pass the computer back to Player 1.\nPlayer 2: look away!\n\nThe battle begins on Player 1's turn.",
                            "I'm Player 1 - start the battle");
                    }
                }
                else if (!shipsSent)
                {
                    shipsSent = true;
                    SendShips();
                    if (receivedShipCells >= TOTAL_SHIP_CELLS)
                        StartTurnPhase(); // opponent's fleet already arrived
                    else
                        Text = "Battleship - Waiting for opponent to place ships...";
                }
            }
        }

        private void TryAttack(int x, int y)
        {
            int shooter = local ? activePlayer : player;
            int col = x / CELL;
            int row = (y >= 0 && y < 400) ? y / CELL : -1;
            if (col < 0 || col >= 10 || row < 0 || row >= 10) return;

            bool[,] shots = AttacksOf(shooter);
            if (shots[col, row]) return; // already fired here

            shots[col, row] = true;
            bool hit = ShipsOf(Other(shooter))[col, row];
            if (hit) AddHit(shooter);
            Sfx.Fire();

            if (!local)
            {
                whosTurn = Other(player);
                Text = "Battleship - Opponent's turn";
                Send("A " + col + " " + row + "\n");
            }

            CheckWin(shooter);
            if (gameOver) return; // the end banner takes over from here

            if (local)
            {
                // Show HIT!/MISS! first, then bring up the pass-and-play screen.
                int next = Other(shooter);
                Text = "Battleship - pass to Player " + next;
                ShowShotFeedback(hit, () => ShowHandoff(
                    HandoffAction.NextTurn,
                    "Player " + next + ", you're up",
                    "Player " + shooter + ": look away! Pass the computer to Player " + next + ".\n\nOn your turn, click the top grid to fire.",
                    "I'm Player " + next + " - show my board"));
            }
            else
            {
                ShowShotFeedback(hit);
            }
        }

        private void CheckWin(int shooter)
        {
            if (gameOver) return;
            int hits = (shooter == 1) ? hitsP1 : hitsP2;
            if (hits < TOTAL_SHIP_CELLS) return;

            gameOver = true;
            if (local)
            {
                endBanner = "Player " + shooter + " wins!";
                Text = "Battleship - " + endBanner;
                Sfx.Win();
            }
            else if (shooter == player)
            {
                endBanner = "You win!";
                Text = "Battleship - You win!";
                Sfx.Win();
            }
            else
            {
                endBanner = "You lose.";
                Text = "Battleship - You lose.";
                Sfx.Lose();
            }
            Console.WriteLine(endBanner);
            Invalidate();
        }

        // ---------- drawing ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int viewer = local ? activePlayer : player; // whose perspective is on screen
            bool placing = IsPlacing();

            DrawOcean(g);

            // ---- top half ----
            if (local && placing)
            {
                // While ships are being placed no grid is shown up here, only the
                // instructions, so the other player's fleet can never be glimpsed.
                DrawPlacementHints(g);
            }
            else
            {
                DrawAwayGrid(g, viewer, reveal: gameOver && local);
            }

            // ---- bottom half: the viewer's own board ----
            DrawHomeGrid(g, viewer, placing);

            // divider between the two grids
            using (Pen dividerPen = new Pen(Color.FromArgb(110, 45, 212, 191), 2f))
                g.DrawLine(dividerPen, 0, 402, 400, 402);

            DrawCounters(g);
            if (endBanner != null) DrawEndBanner(g);
            DrawFeedback(g);
        }

        private void DrawOcean(Graphics g)
        {
            g.FillRectangle(oceanBrush, 0, 0, 400, 806);
            foreach (PointF[] wave in waves)
                g.DrawLines(wavePen, wave);
            foreach (PointF sp in sparkles)
                g.FillRectangle(sparkleBrush, sp.X, sp.Y, 2, 2);
        }

        private void DrawGridLines(Graphics g, int top)
        {
            g.FillRectangle(waterTint, 0, top, 400, 400);
            for (int i = 0; i <= 10; i++)
            {
                g.DrawLine(gridLinePen, i * CELL, top, i * CELL, top + 400);
                g.DrawLine(gridLinePen, 0, top + i * CELL, 400, top + i * CELL);
            }
            g.DrawRectangle(gridBorderPen, 0, top, 399, 399);
        }

        private void DrawAwayGrid(Graphics g, int viewer, bool reveal)
        {
            bool[,] foeShips = ShipsOf(Other(viewer));
            bool[,] myShots = AttacksOf(viewer);

            DrawGridLines(g, 0);

            // The enemy fleet is only given away once the local game is over.
            if (reveal)
                DrawFleet(g, FleetOf(Other(viewer)), 0, foe: true, shots: myShots);

            for (int i = 0; i < 10; i++)
                for (int j = 0; j < 10; j++)
                    if (myShots[i, j])
                        DrawShotMarker(g, i, j, 0, foeShips[i, j]);
        }

        private void DrawHomeGrid(Graphics g, int viewer, bool placing)
        {
            bool[,] myBoard = ShipsOf(viewer);
            bool[,] shotsOnMe = AttacksOf(Other(viewer));

            DrawGridLines(g, HOME_Y);

            // my fleet, drawn as actual boats
            DrawFleet(g, FleetOf(viewer), HOME_Y, foe: false, shots: shotsOnMe);

            // the opponent's shots on my board
            for (int i = 0; i < 10; i++)
                for (int j = 0; j < 10; j++)
                    if (shotsOnMe[i, j])
                        DrawShotMarker(g, i, j, HOME_Y, myBoard[i, j]);

            // ghost preview for the ship being placed (blue = valid, red = invalid)
            if (placing && placed <= 5
                && mouseX >= 0 && mouseX < 400 && mouseY >= HOME_Y && mouseY < 806)
            {
                int pCol = mouseX / CELL;
                int pRow = (mouseY - HOME_Y) / CELL;
                int endRow = (orientation == 'v') ? pRow + size - 1 : pRow;
                int endCol = (orientation == 'h') ? pCol + size - 1 : pCol;
                bool previewValid = endRow < 10 && endCol < 10;
                if (previewValid)
                {
                    for (int s = 0; s < size; s++)
                    {
                        int r = (orientation == 'v') ? pRow + s : pRow;
                        int c = (orientation == 'h') ? pCol + s : pCol;
                        if (myBoard[c, r]) { previewValid = false; break; }
                    }
                }
                DrawPreviewHull(g, pCol, pRow, previewValid);
            }
        }

        // Screen rectangle covered by the ghost-ship preview (Empty when there is none).
        // Used to repaint only the affected cells instead of the whole form.
        private Rectangle PreviewBounds()
        {
            if (!IsPlacing() || placed > 5) return Rectangle.Empty;
            if (mouseX < 0 || mouseX >= 400 || mouseY < HOME_Y || mouseY >= 806) return Rectangle.Empty;
            int col = mouseX / CELL;
            int row = (mouseY - HOME_Y) / CELL;
            int endRow = (orientation == 'v') ? row + size - 1 : row;
            int endCol = (orientation == 'h') ? col + size - 1 : col;
            int c0 = Math.Min(col, 9), r0 = Math.Min(row, 9);
            int c1 = Math.Min(Math.Max(endCol, col), 9);
            int r1 = Math.Min(Math.Max(endRow, row), 9);
            return new Rectangle(c0 * CELL, r0 * CELL + HOME_Y, (c1 - c0 + 1) * CELL, (r1 - r0 + 1) * CELL);
        }

        // Draws every ship of a fleet as one continuous hull with bow, deck, bridge
        // and funnel. Ships that have been fully hit are drawn darker (sunk).
        private void DrawFleet(Graphics g, List<Ship> fleet, int gridTopY, bool foe, bool[,] shots)
        {
            foreach (Ship ship in fleet)
            {
                int minC = 10, maxC = -1, minR = 10, maxR = -1;
                foreach (Point p in ship.Cells)
                {
                    if (p.X < minC) minC = p.X;
                    if (p.X > maxC) maxC = p.X;
                    if (p.Y < minR) minR = p.Y;
                    if (p.Y > maxR) maxR = p.Y;
                }
                bool vertical = ship.Orientation == 'v';
                bool sunk = true;
                foreach (Point p in ship.Cells)
                    if (!shots[p.X, p.Y]) { sunk = false; break; }

                Rectangle r = new Rectangle(
                    minC * CELL + 5, minR * CELL + gridTopY + 5,
                    (maxC - minC + 1) * CELL - 10, (maxR - minR + 1) * CELL - 10);

                Color hull = sunk ? Color.FromArgb(47, 56, 64)
                           : foe ? Color.FromArgb(94, 100, 86)
                                 : Color.FromArgb(70, 90, 104);

                // water shadow
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
                    g.FillRectangle(sh, r.X + 3, r.Y + 4, r.Width, r.Height);

                // hull outline with a pointed bow (up when vertical, right when horizontal)
                const int BOW = 15;
                GraphicsPath path = new GraphicsPath();
                if (vertical)
                    path.AddPolygon(new Point[] {
                        new Point(r.X, r.Bottom),
                        new Point(r.X, r.Top + BOW),
                        new Point(r.X + r.Width / 2, r.Top),
                        new Point(r.Right, r.Top + BOW),
                        new Point(r.Right, r.Bottom) });
                else
                    path.AddPolygon(new Point[] {
                        new Point(r.Left, r.Top),
                        new Point(r.Left, r.Bottom),
                        new Point(r.Right - BOW, r.Bottom),
                        new Point(r.Right, r.Top + r.Height / 2),
                        new Point(r.Right, r.Top) });
                using (SolidBrush b = new SolidBrush(hull)) g.FillPath(b, path);
                using (Pen p = new Pen(Color.FromArgb(24, 34, 42), 1.6f)) g.DrawPath(p, path);
                path.Dispose();

                // deck stripe
                Rectangle deck = vertical
                    ? new Rectangle(r.X + 7, r.Top + BOW + 3, r.Width - 14, r.Height - BOW - 10)
                    : new Rectangle(r.Left + 6, r.Top + 7, r.Width - BOW - 12, r.Height - 14);
                if (deck.Width > 6 && deck.Height > 6)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(56, 255, 255, 255)))
                        FillRoundRect(g, b, deck, 5);
                }

                // bridge near the stern
                Rectangle bridge = vertical
                    ? new Rectangle(r.X + 8, r.Bottom - 20, r.Width - 16, 12)
                    : new Rectangle(r.Left + 8, r.Top + 8, 12, r.Height - 16);
                if (bridge.Width > 4 && bridge.Height > 4)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(176, 190, 197)))
                        FillRoundRect(g, b, bridge, 3);
                }

                // funnel
                Point funnel = vertical
                    ? new Point(r.X + r.Width / 2, r.Top + BOW + 13)
                    : new Point(r.Left + BOW + 13, r.Top + r.Height / 2);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(38, 50, 56)))
                    g.FillEllipse(b, funnel.X - 4, funnel.Y - 4, 8, 8);

                // portholes along the deck
                using (SolidBrush b = new SolidBrush(Color.FromArgb(120, 144, 164, 174)))
                {
                    if (vertical)
                    {
                        int midY = r.Top + BOW + 8;
                        for (int yy = midY; yy < r.Bottom - 24; yy += 14)
                            g.FillEllipse(b, r.X + r.Width / 2 - 2, yy, 4, 4);
                    }
                    else
                    {
                        int midX = r.Left + BOW + 8;
                        for (int xx = midX; xx < r.Right - 24; xx += 14)
                            g.FillEllipse(b, xx, r.Top + r.Height / 2 - 2, 4, 4);
                    }
                }
            }
        }

        private void DrawPreviewHull(Graphics g, int col, int row, bool valid)
        {
            int endRow = (orientation == 'v') ? row + size - 1 : row;
            int endCol = (orientation == 'h') ? col + size - 1 : col;
            int c0 = Math.Min(col, 9), r0 = Math.Min(row, 9);
            int c1 = Math.Min(Math.Max(endCol, col), 9);
            int r1 = Math.Min(Math.Max(endRow, row), 9);
            Rectangle r = new Rectangle(
                c0 * CELL + 5, r0 * CELL + HOME_Y + 5,
                (c1 - c0 + 1) * CELL - 10, (r1 - r0 + 1) * CELL - 10);

            using (SolidBrush b = new SolidBrush(valid ? Color.FromArgb(110, 66, 165, 235)
                                                      : Color.FromArgb(110, 229, 57, 53)))
                FillRoundRect(g, b, r, 9);
            using (Pen p = new Pen(valid ? Color.FromArgb(200, 96, 165, 250)
                                         : Color.FromArgb(200, 248, 113, 113), 2f))
            {
                using (GraphicsPath path = RoundRectPath(r, 9))
                    g.DrawPath(p, path);
            }
        }

        private void DrawShotMarker(Graphics g, int col, int row, int gridTopY, bool hit)
        {
            int cx = col * CELL + CELL / 2;
            int cy = row * CELL + gridTopY + CELL / 2;
            if (hit)
            {
                g.FillEllipse(hitBrush, cx - 9, cy - 9, 18, 18);
                g.DrawEllipse(hitRingPen, cx - 9, cy - 9, 18, 18);
            }
            else
            {
                g.FillEllipse(missBrush, cx - 7, cy - 7, 14, 14);
                g.DrawEllipse(missRingPen, cx - 7, cy - 7, 14, 14);
            }
        }

        // Hit/miss tally chips: one over each grid, top-left corner.
        private void DrawCounters(Graphics g)
        {
            int viewer = local ? activePlayer : player; // whose perspective is on screen
            int myShots = CountTrue(AttacksOf(viewer));
            int myHits = viewer == 1 ? hitsP1 : hitsP2;
            int foeShots = CountTrue(AttacksOf(Other(viewer)));
            int foeHits = Other(viewer) == 1 ? hitsP1 : hitsP2;

            string youLabel = local ? "Player " + viewer : "You";
            string foeLabel = local ? "Player " + Other(viewer) : "Opponent";

            if (local && IsPlacing())
            {
                // Only the home grid is on screen while ships are placed, and it
                // shows the placing player's fleet - so the one chip goes over it
                // and is labelled with that player, not the opponent's.
                DrawChip(g, 6, HOME_Y + 6, youLabel + ": " + myHits + " hit" + (myHits == 1 ? "" : "s")
                           + ", " + (myShots - myHits) + " miss" + (myShots - myHits == 1 ? "" : "es"));
                return;
            }

            DrawChip(g, 6, 6, youLabel + ": " + myHits + " hit" + (myHits == 1 ? "" : "s")
                       + ", " + (myShots - myHits) + " miss" + (myShots - myHits == 1 ? "" : "es"));
            DrawChip(g, 6, HOME_Y + 6, foeLabel + ": " + foeHits + " hit" + (foeHits == 1 ? "" : "s")
                       + ", " + (foeShots - foeHits) + " miss" + (foeShots - foeHits == 1 ? "" : "es"));
        }

        private void DrawChip(Graphics g, int x, int y, string text)
        {
            SizeF sz = g.MeasureString(text, chipFont);
            Rectangle r = new Rectangle(x, y, (int)sz.Width + 14, (int)sz.Height + 8);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 15, 23, 42)))
                FillRoundRect(g, b, r, 6);
            fillBrush.Color = Color.White; // the brush is shared; set the color we need
            g.DrawString(text, chipFont, fillBrush, x + 7, y + 4);
        }

        private void DrawPlacementHints(Graphics g)
        {
            fillBrush.Color = Color.FromArgb(15, 23, 42);
            g.FillRectangle(fillBrush, 0, 0, 400, 402);

            DrawCentered(g, "Player " + activePlayer + ": place your ships", 96, hintFont, Color.White);
            DrawCentered(g, "Ship " + placed + " of 5  -  size " + size, 152, subFont, Color.FromArgb(203, 213, 225));
            DrawCentered(g, "Click the bottom grid to place it.", 198, subFont, Color.FromArgb(148, 163, 184));
            DrawCentered(g, "Right-click to rotate (currently " + (orientation == 'v' ? "vertical" : "horizontal") + ").", 228, subFont, Color.FromArgb(148, 163, 184));
            DrawCentered(g, "Player " + Other(activePlayer) + ": look away - no peeking!", 300, subFont, Color.FromArgb(248, 113, 113));
        }

        private void DrawEndBanner(Graphics g)
        {
            fillBrush.Color = Color.FromArgb(15, 23, 42);
            g.FillRectangle(fillBrush, 0, 160, 400, 80);
            SizeF sz = g.MeasureString(endBanner, bannerFont);
            fillBrush.Color = Color.Gold;
            g.DrawString(endBanner, bannerFont, fillBrush, (400 - sz.Width) / 2f, 160 + (80 - sz.Height) / 2f);
        }

        // The HIT!/MISS! flash. In local mode the shooter's home half stays covered
        // until the pass-and-play screen comes up.
        private void DrawFeedback(Graphics g)
        {
            if (!feedbackActive) return;

            if (local)
            {
                fillBrush.Color = Color.FromArgb(15, 23, 42);
                g.FillRectangle(fillBrush, 0, 402, 400, 404);
                DrawCentered(g, "Player " + Other(activePlayer) + ": get ready...", 590, subFont, Color.FromArgb(148, 163, 184));
            }

            string text = feedbackHit ? "HIT!" : "MISS!";
            SizeF sz = g.MeasureString(text, feedbackFont);
            Rectangle bg = new Rectangle((int)((400 - sz.Width) / 2) - 26, 150, (int)sz.Width + 52, (int)sz.Height + 24);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(200, 15, 23, 42)))
                FillRoundRect(g, b, bg, 12);
            fillBrush.Color = feedbackHit ? Color.FromArgb(248, 81, 73) : Color.FromArgb(255, 213, 79);
            g.DrawString(text, feedbackFont, fillBrush, bg.X + 26, bg.Y + 12);
        }

        private void DrawCentered(Graphics g, string text, int y, Font font, Color color)
        {
            SizeF sz = g.MeasureString(text, font);
            fillBrush.Color = color;
            g.DrawString(text, font, fillBrush, (400 - sz.Width) / 2f, y);
        }

        private static GraphicsPath RoundRectPath(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static void FillRoundRect(Graphics g, Brush b, Rectangle r, int radius)
        {
            using (GraphicsPath path = RoundRectPath(r, radius))
                g.FillPath(b, path);
        }
    }
}