using System;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace BattleshipCS
{
    /// The little menu shown when the game starts without arguments.
    /// It is the easy way in: pick local pass & play, host, or join.
    public class LaunchForm : Form
    {
        const int PORT = 53000;

        private readonly TextBox ipBox = new TextBox();
        private readonly Label statusLabel = new Label();
        private readonly Button[] actions;

        public LaunchForm()
        {
            Text = "Battleship";
            ClientSize = new Size(440, 420);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(15, 23, 42);

            // Safety net for multi-monitor setups: if Windows parks the window
            // completely off the virtual screen, pull it back into view.
            Shown += (s, e) =>
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                if (!vs.IntersectsWith(Bounds))
                    Location = new Point(vs.Left + 40, vs.Top + 40);
            };

            var title = new Label
            {
                Text = "BATTLESHIP",
                Font = new Font("Segoe UI", 28f, FontStyle.Bold),
                ForeColor = Color.White,
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(0, 24, 440, 56)
            };
            var subtitle = new Label
            {
                Text = "How do you want to play?",
                Font = new Font("Segoe UI", 11f),
                ForeColor = Color.FromArgb(148, 163, 184),
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(0, 86, 440, 24)
            };

            Button localButton = MakeButton("Local multiplayer\n2 players, one computer (pass && play)", 132);
            localButton.Click += (s, e) => StartLocal();

            Button hostButton = MakeButton("Host a game over the network", 216);
            hostButton.Click += (s, e) => StartHost();

            var joinPanel = new Panel { Bounds = new Rectangle(40, 300, 360, 46) };
            ipBox.Text = "127.0.0.1";
            ipBox.Font = new Font("Segoe UI", 11f);
            ipBox.Bounds = new Rectangle(0, 8, 216, 30);
            ipBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) StartJoin(); };
            Button joinButton = new Button
            {
                Text = "Join a game",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Bounds = new Rectangle(226, 6, 134, 34)
            };
            joinButton.FlatAppearance.BorderSize = 0;
            joinButton.Click += (s, e) => StartJoin();
            joinPanel.Controls.Add(ipBox);
            joinPanel.Controls.Add(joinButton);

            var ipHint = new Label
            {
                Text = "IP address of the computer hosting the game",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(100, 116, 139),
                Bounds = new Rectangle(40, 348, 360, 18)
            };

            statusLabel = new Label
            {
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 10f),
                Bounds = new Rectangle(20, 372, 400, 40)
            };

            Controls.Add(title);
            Controls.Add(subtitle);
            Controls.Add(localButton);
            Controls.Add(hostButton);
            Controls.Add(joinPanel);
            Controls.Add(ipHint);
            Controls.Add(statusLabel);

            actions = new[] { localButton, hostButton, joinButton };
        }

        private Button MakeButton(string text, int y)
        {
            var b = new Button
            {
                Text = text,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Bounds = new Rectangle(40, y, 360, 64)
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void StartLocal()
        {
            OpenGame(new MainForm());
        }

        private void StartHost()
        {
            SetBusy("Waiting for an opponent to connect on port " + PORT + "...", true);
            Thread t = new Thread(() =>
            {
                try
                {
                    TcpListener listener = new TcpListener(IPAddress.Any, PORT);
                    listener.Start();
                    TcpClient tcp = listener.AcceptTcpClient();
                    listener.Stop();
                    BeginInvoke((Action)(() => OpenGame(new MainForm(tcp, 1))));
                }
                catch (Exception ex)
                {
                    string msg = ex.Message;
                    BeginInvoke((Action)(() => Fail("Could not host the game: " + msg)));
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void StartJoin()
        {
            string ip = ipBox.Text.Trim();
            if (ip.Length == 0)
            {
                Fail("Type the host's IP address first.");
                return;
            }
            SetBusy("Connecting to " + ip + "...", true);
            Thread t = new Thread(() =>
            {
                try
                {
                    TcpClient tcp = new TcpClient();
                    tcp.Connect(ip, PORT);
                    BeginInvoke((Action)(() => OpenGame(new MainForm(tcp, 2))));
                }
                catch (Exception ex)
                {
                    string msg = ex.Message;
                    BeginInvoke((Action)(() => Fail("Could not connect to " + ip + ": " + msg)));
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // Show the game window and hide this menu; when the game closes, quit.
        private void OpenGame(Form game)
        {
            SetBusy(null, false);
            game.FormClosed += (s, e) => Close();
            game.Show();
            Hide();
        }

        private void SetBusy(string status, bool busy)
        {
            foreach (Button b in actions) b.Enabled = !busy;
            ipBox.Enabled = !busy;
            statusLabel.Text = status ?? "";
            statusLabel.ForeColor = busy
                ? Color.FromArgb(96, 165, 250)  // blue while waiting/connecting
                : Color.FromArgb(248, 113, 113); // red for errors
        }

        private void Fail(string message)
        {
            SetBusy(null, false);
            statusLabel.Text = message;
            statusLabel.ForeColor = Color.FromArgb(248, 113, 113);
        }
    }
}