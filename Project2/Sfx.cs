using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BattleshipCS
{
    /// <summary>
    /// Sound effects for the game. Every sound is synthesized in memory at startup
    /// (no asset files needed) and played through the Windows mixer with
    /// winmm's PlaySound(SND_MEMORY). Set the environment variable
    /// BATTLESHIP_SILENT=1 to mute the game.
    /// </summary>
    internal static class Sfx
    {
        private const int Rate = 22050;
        private const uint SND_ASYNC = 0x0001;
        private const uint SND_MEMORY = 0x0004;

        [DllImport("winmm.dll")]
        private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

        // The WAV buffers must stay pinned and alive for the whole process,
        // because SND_MEMORY just points at them.
        private static readonly List<GCHandle> _pinned = new List<GCHandle>();
        private static readonly bool _muted = Environment.GetEnvironmentVariable("BATTLESHIP_SILENT") == "1";
        private static bool _ready;
        private static IntPtr _fire, _hit, _miss, _place, _click, _win, _lose;

        public static void Fire() { if (!_muted) { Ensure(); Play(_fire); } }
        public static void Hit() { if (!_muted) { Ensure(); Play(_hit); } }
        public static void Miss() { if (!_muted) { Ensure(); Play(_miss); } }
        public static void Place() { if (!_muted) { Ensure(); Play(_place); } }
        public static void Click() { if (!_muted) { Ensure(); Play(_click); } }
        public static void Win() { if (!_muted) { Ensure(); Play(_win); } }
        public static void Lose() { if (!_muted) { Ensure(); Play(_lose); } }

        private static void Play(IntPtr wav)
        {
            try { PlaySound(wav, IntPtr.Zero, SND_ASYNC | SND_MEMORY); }
            catch { /* audio is a luxury - never crash the game over it */ }
        }

        private static void Ensure()
        {
            if (_ready) return;
            lock (typeof(Sfx))
            {
                if (_ready) return;
                _fire = ToWav(FireSamples());
                _hit = ToWav(HitSamples());
                _miss = ToWav(MissSamples());
                _place = ToWav(PlaceSamples());
                _click = ToWav(ClickSamples());
                _win = ToWav(Arpeggio(new double[] { 523.25, 659.25, 783.99, 1046.50 }, 0.13)); // C-E-G-C
                _lose = ToWav(Arpeggio(new double[] { 392.00, 311.13, 261.63, 196.00 }, 0.19)); // G-Eb-C-G, falling
                _ready = true;
            }
        }

        // ---------- sample generators (22050 Hz, 16-bit mono) ----------

        // Short "whoosh" for firing: noise burst plus a falling tone.
        private static float[] FireSamples()
        {
            int n = (int)(Rate * 0.16);
            float[] s = new float[n];
            Random rnd = new Random(7);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                double env = Math.Min(1.0, t / 0.01) * Math.Pow(1.0 - t / 0.16, 1.6);
                double freq = 260 - 160 * (t / 0.16);
                phase += 2 * Math.PI * freq / Rate;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                s[i] = (float)(0.45 * env * Math.Sin(phase) + 0.22 * env * noise);
            }
            return s;
        }

        // Explosive "boom" for a hit: decaying noise plus a low rumble.
        private static float[] HitSamples()
        {
            int n = (int)(Rate * 0.55);
            float[] s = new float[n];
            Random rnd = new Random(21);
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                float noise = (float)(rnd.NextDouble() * 2 - 1);
                float rumble = (float)(Math.Sin(2 * Math.PI * 72 * t) * 0.7 + Math.Sin(2 * Math.PI * 45 * t) * 0.5);
                float env = (float)Math.Exp(-t * 7.5);
                s[i] = 0.55f * env * noise + 0.35f * env * rumble;
            }
            return s;
        }

        // Water "splash" with a falling plop for a miss.
        private static float[] MissSamples()
        {
            int n = (int)(Rate * 0.35);
            float[] s = new float[n];
            Random rnd = new Random(33);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                float noise = (float)(rnd.NextDouble() * 1 - 1) * 0.8f;
                float splashEnv = (float)Math.Exp(-t * 14);
                double tp = Math.Max(0, t - 0.02);
                double freq = 620 - 900 * Math.Min(1.0, tp / 0.12);
                phase += 2 * Math.PI * freq / Rate;
                float plop = (float)Math.Sin(phase) * (float)Math.Exp(-tp * 16) * (t > 0.02 ? 1f : 0f);
                s[i] = 0.38f * splashEnv * noise + 0.5f * plop;
            }
            return s;
        }

        // Soft "thunk" when a ship lands on the board.
        private static float[] PlaceSamples()
        {
            int n = (int)(Rate * 0.10);
            float[] s = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                float env = (float)Math.Exp(-t * 38);
                s[i] = 0.55f * env * (float)Math.Sin(2 * Math.PI * 170 * t)
                     + 0.22f * env * (float)Math.Sin(2 * Math.PI * 340 * t);
            }
            return s;
        }

        // Tiny UI tick for buttons and rotations.
        private static float[] ClickSamples()
        {
            int n = (int)(Rate * 0.05);
            float[] s = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / Rate;
                float env = (float)Math.Exp(-t * 70);
                s[i] = 0.4f * env * (float)Math.Sin(2 * Math.PI * 950 * t);
            }
            return s;
        }

        // A little melody: each note rings into the next one.
        private static float[] Arpeggio(double[] notes, double noteLen)
        {
            int n = (int)(Rate * (noteLen * notes.Length + 0.25));
            float[] s = new float[n];
            for (int k = 0; k < notes.Length; k++)
            {
                int start = (int)(k * noteLen * Rate);
                int end = Math.Min(n, start + (int)(noteLen * 1.7 * Rate));
                for (int i = start; i < end; i++)
                {
                    double tl = (i - start) / (double)Rate;
                    double freq = notes[k];
                    float env = (float)Math.Exp(-tl * 6);
                    s[i] += 0.38f * env * ((float)Math.Sin(2 * Math.PI * freq * tl)
                                         + 0.3f * (float)Math.Sin(4 * Math.PI * freq * tl));
                }
            }
            return s;
        }

        // ---------- WAV encoding ----------

        private static IntPtr ToWav(float[] samples)
        {
            int dataBytes = samples.Length * 2;
            byte[] wav = new byte[44 + dataBytes];
            WriteAscii(wav, 0, "RIFF");
            WriteInt(wav, 4, 36 + dataBytes);
            WriteAscii(wav, 8, "WAVE");
            WriteAscii(wav, 12, "fmt ");
            WriteInt(wav, 16, 16);
            WriteShort(wav, 20, 1);   // PCM
            WriteShort(wav, 22, 1);   // mono
            WriteInt(wav, 24, Rate);
            WriteInt(wav, 28, Rate * 2);
            WriteShort(wav, 32, 2);   // block align
            WriteShort(wav, 34, 16);  // bits per sample
            WriteAscii(wav, 36, "data");
            WriteInt(wav, 40, dataBytes);
            for (int i = 0; i < samples.Length; i++)
            {
                float clamped = Math.Max(-1f, Math.Min(1f, samples[i]));
                short v = (short)(clamped * 32767);
                wav[44 + i * 2] = (byte)(v & 0xFF);
                wav[45 + i * 2] = (byte)((v >> 8) & 0xFF);
            }
            GCHandle handle = GCHandle.Alloc(wav, GCHandleType.Pinned);
            _pinned.Add(handle);
            return handle.AddrOfPinnedObject();
        }

        private static void WriteAscii(byte[] b, int offset, string s)
        {
            for (int i = 0; i < s.Length; i++) b[offset + i] = (byte)s[i];
        }

        private static void WriteInt(byte[] b, int offset, int v)
        {
            b[offset] = (byte)(v & 0xFF);
            b[offset + 1] = (byte)((v >> 8) & 0xFF);
            b[offset + 2] = (byte)((v >> 16) & 0xFF);
            b[offset + 3] = (byte)((v >> 24) & 0xFF);
        }

        private static void WriteShort(byte[] b, int offset, short v)
        {
            b[offset] = (byte)(v & 0xFF);
            b[offset + 1] = (byte)((v >> 8) & 0xFF);
        }
    }
}