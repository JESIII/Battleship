using System;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;

namespace BattleshipCS
{
    static class Program
    {
        const int PORT = 53000;

        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string firstword = args.Length > 0 ? args[0].ToLowerInvariant() : "";

            // No arguments (double-click, play.cmd, F5): show the launch menu.
            if (firstword == "" || firstword == "menu")
            {
                Application.Run(new LaunchForm());
                return 0;
            }

            if (firstword == "local")
            {
                // Straight to pass & play on this one computer.
                Application.Run(new MainForm());
                return 0;
            }

            if (firstword == "host")
            {
                TcpClient tcp = WaitForOpponent();
                if (tcp == null) return 1;
                Application.Run(new MainForm(tcp, 1));
                return 0;
            }

            if (firstword == "connect")
            {
                string ip = args.Length > 1 ? args[1] : "192.168.0.1";
                TcpClient tcp = ConnectTo(ip);
                if (tcp == null) return 1;
                Application.Run(new MainForm(tcp, 2));
                return 0;
            }

            Console.WriteLine("Unknown option '" + args[0] + "'. Usage:\n" +
                "  BattleshipCS              open the launch menu\n" +
                "  BattleshipCS local        two players, one computer\n" +
                "  BattleshipCS host         host a network game\n" +
                "  BattleshipCS connect IP   join a network game");
            Application.Run(new LaunchForm());
            return 0;
        }

        static TcpClient WaitForOpponent()
        {
            try
            {
                TcpListener listener = new TcpListener(IPAddress.Any, PORT);
                listener.Start();
                Console.WriteLine("Waiting for an opponent to connect on port " + PORT + "...");
                // block until the opponent connects (same as the C++ host)
                TcpClient tcp = listener.AcceptTcpClient();
                listener.Stop();
                Console.WriteLine("Successfully became host");
                return tcp;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Connection error: " + ex.Message);
                return null;
            }
        }

        static TcpClient ConnectTo(string ip)
        {
            try
            {
                TcpClient tcp = new TcpClient();
                tcp.Connect(ip, PORT);
                Console.WriteLine("Successfully became client");
                return tcp;
            }
            catch (Exception ex)
            {
                Console.WriteLine("Connection error: " + ex.Message);
                return null;
            }
        }
    }
}