using System;

namespace VailITVoice.Speakers
{
    /// <summary>
    /// Turns a phrase of 16 kHz audio into a small "voice print" vector:
    /// mean + standard deviation of 13 MFCCs (mel-frequency cepstral coefficients) over the voiced frames.
    /// It is a classic, lightweight technique: not as accurate as neural speaker embeddings,
    /// but it needs no extra model and runs in a millisecond or two.
    /// </summary>
    public static class VoiceFeatures
    {
        const int Rate = 16000, N = 512, Hop = 160, Mels = 26, Ceps = 13;
        static readonly double[] Window = MakeWindow();
        static readonly double[][] MelBank = MakeMelBank();

        public static float[]? Extract(float[] s)
        {
            if (s.Length < N * 4) return null;
            int frames = (s.Length - N) / Hop;
            var mfcc = new double[frames][];
            var energy = new double[frames];
            var re = new double[N]; var im = new double[N];
            for (int f = 0; f < frames; f++)
            {
                int o = f * Hop; double e = 0;
                for (int i = 0; i < N; i++)
                {
                    double pre = s[o + i] - 0.97 * (i + o > 0 ? s[o + i - 1] : 0);   // pre-emphasis
                    re[i] = pre * Window[i]; im[i] = 0; e += s[o + i] * s[o + i];
                }
                energy[f] = e;
                Fft(re, im);
                var mel = new double[Mels];
                for (int m = 0; m < Mels; m++)
                {
                    double acc = 0; var w = MelBank[m];
                    for (int k = 0; k <= N / 2; k++) if (w[k] > 0) acc += w[k] * (re[k] * re[k] + im[k] * im[k]);
                    mel[m] = Math.Log(acc + 1e-10);
                }
                var c = new double[Ceps];
                for (int k = 0; k < Ceps; k++)
                {
                    double acc = 0;
                    for (int m = 0; m < Mels; m++) acc += mel[m] * Math.Cos(Math.PI * k * (m + 0.5) / Mels);
                    c[k] = acc;
                }
                mfcc[f] = c;
            }

            // keep the loudest 60% of frames (the voiced ones)
            var sorted = (double[])energy.Clone(); Array.Sort(sorted);
            double cut = sorted[(int)(sorted.Length * 0.4)];
            var mean = new double[Ceps]; var sq = new double[Ceps]; int used = 0;
            for (int f = 0; f < frames; f++)
            {
                if (energy[f] < cut) continue;
                used++;
                for (int k = 0; k < Ceps; k++) { mean[k] += mfcc[f][k]; sq[k] += mfcc[f][k] * mfcc[f][k]; }
            }
            if (used < 20) return null;
            // drop c0 (loudness); use c1..c12 mean + std
            var v = new float[(Ceps - 1) * 2];
            for (int k = 1; k < Ceps; k++)
            {
                double m = mean[k] / used;
                double sd = Math.Sqrt(Math.Max(0, sq[k] / used - m * m));
                v[k - 1] = (float)m;
                v[Ceps - 1 + k - 1] = (float)sd;
            }
            return v;
        }

        public static double Cosine(float[] a, float[] b)
        {
            double d = 0, na = 0, nb = 0;
            for (int i = 0; i < a.Length && i < b.Length; i++) { d += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
            return d / (Math.Sqrt(na * nb) + 1e-9);
        }

        static double[] MakeWindow()
        {
            var w = new double[N];
            for (int i = 0; i < N; i++) w[i] = 0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (N - 1));
            return w;
        }

        static double[][] MakeMelBank()
        {
            double Mel(double hz) => 2595 * Math.Log10(1 + hz / 700);
            double Hz(double mel) => 700 * (Math.Pow(10, mel / 2595) - 1);
            double lo = Mel(80), hi = Mel(7600);
            var pts = new int[Mels + 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = (int)Math.Floor((N + 1) * Hz(lo + (hi - lo) * i / (Mels + 1)) / Rate);
            var bank = new double[Mels][];
            for (int m = 1; m <= Mels; m++)
            {
                var w = new double[N / 2 + 1];
                for (int k = pts[m - 1]; k < pts[m]; k++) if (k >= 0 && k < w.Length) w[k] = (k - pts[m - 1]) / (double)Math.Max(1, pts[m] - pts[m - 1]);
                for (int k = pts[m]; k < pts[m + 1]; k++) if (k >= 0 && k < w.Length) w[k] = (pts[m + 1] - k) / (double)Math.Max(1, pts[m + 1] - pts[m]);
                bank[m - 1] = w;
            }
            return bank;
        }

        /// <summary>In-place radix-2 FFT.</summary>
        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }
    }
}
