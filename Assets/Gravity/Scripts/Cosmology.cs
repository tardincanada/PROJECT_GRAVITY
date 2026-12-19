using System;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Teia cósmica: condições iniciais cosmológicas numa esfera de 50 milhões de anos-luz (medida hoje).
    /// Universo de Einstein-de Sitter (só matéria; a(t) = (t/t0)^(2/3)), H0 = 70 km/s/Mpc, começando em z = 30.
    /// Um campo aleatório gaussiano com espectro P(k) ∝ k^-2,5 (parecido com o da matéria escura fria nessas escalas) é
    /// gerado por FFT 3D; a aproximação de Zel'dovich dá os deslocamentos ψ e as velocidades (v = H r + H ψ_físico).
    /// Numa região esférica uniforme em expansão, a gravidade de Newton reproduz exatamente a expansão do universo;
    /// as flutuações crescem e formam filamentos, nós e vazios.
    /// </summary>
    public static class Cosmology
    {
        public const float H0 = 7.16e-5f;                   // 70 km/s/Mpc em 1/Myr
        public static readonly float T0 = 2f / (3f * H0);   // idade hoje (Einstein-de Sitter): ~9,3 bilhões de anos
        public const float ZStart = 30f;
        public static float AStart => 1f / (1f + ZStart);
        public static float TStart => T0 * Mathf.Pow(AStart, 1.5f);   // ~54 milhões de anos depois do Big Bang
        public const float RadiusToday = 25000f;            // kly (esfera de 50 milhões de anos-luz de diâmetro hoje)

        /// <summary>Fator de escala no tempo cósmico t (Myr desde o Big Bang).</summary>
        public static float ScaleFactor(double t) => Mathf.Pow((float)(t / T0), 2f / 3f);

        /// <summary>
        /// Gera os corpos (só matéria escura) numa grade de n³ pontos, dentro da esfera. Devolve o número de corpos.
        /// rmsFinal: deslocamento quadrático médio que as flutuações teriam hoje (pela teoria linear), em kly.
        /// </summary>
        public static int Build(Bodies b, int n, float rmsFinal, int seed)
        {
            float L = 2f * RadiusToday;           // lado do cubo (comóvel, kly)
            float spacing = L / n;
            var rnd = new System.Random(seed);

            // ruído branco → FFT → filtra por √P(k) → ψ_k = i k δ_k / k² → FFT inversa (3 componentes)
            int N3 = n * n * n;
            var re = new double[N3]; var im = new double[N3];
            for (int i = 0; i < N3; i++) { re[i] = Gauss(rnd); im[i] = 0; }
            FFT3(re, im, n, false);
            var px = new double[N3]; var pxi = new double[N3];
            var py = new double[N3]; var pyi = new double[N3];
            var pz = new double[N3]; var pzi = new double[N3];
            for (int z = 0; z < n; z++)
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = (z * n + y) * n + x;
                double kx = K(x, n, L), ky = K(y, n, L), kz = K(z, n, L);
                double k2 = kx * kx + ky * ky + kz * kz;
                if (k2 <= 0) { re[i] = im[i] = 0; continue; }
                double k = Math.Sqrt(k2);
                double amp = Math.Pow(k, -1.25);                 // √P, P ∝ k^-2,5 (inclinação efetiva da matéria escura fria nessas escalas: mais força nas escalas grandes → filamentos longos)
                double dr = re[i] * amp, di = im[i] * amp;
                // i·k_j/k² · δ  →  (−di, dr) · k_j/k²
                px[i] = -di * kx / k2; pxi[i] = dr * kx / k2;
                py[i] = -di * ky / k2; pyi[i] = dr * ky / k2;
                pz[i] = -di * kz / k2; pzi[i] = dr * kz / k2;
            }
            FFT3(px, pxi, n, true); FFT3(py, pyi, n, true); FFT3(pz, pzi, n, true);

            // normaliza: deslocamento rms hoje = rmsFinal; no começo é a_inicial vezes isso (crescimento linear D ∝ a)
            double s2 = 0;
            for (int i = 0; i < N3; i++) s2 += px[i] * px[i] + py[i] * py[i] + pz[i] * pz[i];
            double norm = rmsFinal / Math.Sqrt(s2 / N3);
            float a = AStart;
            float H = 2f / (3f * TStart);
            // massa: densidade crítica hoje (Einstein-de Sitter) × volume comóvel de cada ponto da grade
            float rhoCrit = 3f * H0 * H0 / (8f * Mathf.PI * Units.G);
            float m = rhoCrit * spacing * spacing * spacing;
            int count = 0;
            for (int z = 0; z < n; z++)
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var q = new Vector3((x + 0.5f) * spacing - RadiusToday, (y + 0.5f) * spacing - RadiusToday, (z + 0.5f) * spacing - RadiusToday);
                if (q.magnitude > RadiusToday) continue;
                int i = (z * n + y) * n + x;
                var psi = new Vector3((float)(px[i] * norm), (float)(py[i] * norm), (float)(pz[i] * norm)) * a;   // comóvel, hoje × a
                var r = (q + psi) * a;                       // posição física
                var v = H * r + H * psi * a;                 // expansão de Hubble + velocidade peculiar (f = 1)
                b.Pos.Add(new Vector4(r.x, r.y, r.z, m));
                b.Vel.Add(new Vector4(v.x, v.y, v.z, BodyType.DarkMatter + 0.999f * (float)rnd.NextDouble()));
                count++;
            }
            return count;
        }

        static double K(int i, int n, float L) => 2 * Math.PI / L * (i <= n / 2 ? i : i - n);

        static double Gauss(System.Random r)
        {
            double u1 = Math.Max(1e-12, r.NextDouble()), u2 = r.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        // ---------- FFT 3D (raiz 2, em cada eixo) ----------

        static void FFT3(double[] re, double[] im, int n, bool inverse)
        {
            var lr = new double[n]; var li = new double[n];
            for (int axis = 0; axis < 3; axis++)
                for (int a = 0; a < n; a++)
                    for (int c = 0; c < n; c++)
                    {
                        for (int k = 0; k < n; k++) { int i = Index(axis, a, c, k, n); lr[k] = re[i]; li[k] = im[i]; }
                        FFT1(lr, li, inverse);
                        for (int k = 0; k < n; k++) { int i = Index(axis, a, c, k, n); re[i] = lr[k]; im[i] = li[k]; }
                    }
        }

        static int Index(int axis, int a, int c, int k, int n)
        {
            if (axis == 0) return (a * n + c) * n + k;      // x
            if (axis == 1) return (a * n + k) * n + c;      // y
            return (k * n + a) * n + c;                     // z
        }

        static void FFT1(double[] re, double[] im, bool inverse)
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
                double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
                double wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int j = 0; j < len / 2; j++)
                    {
                        int u = i + j, v = i + j + len / 2;
                        double xr = re[v] * cr - im[v] * ci, xi = re[v] * ci + im[v] * cr;
                        re[v] = re[u] - xr; im[v] = im[u] - xi;
                        re[u] += xr; im[u] += xi;
                        double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
        }
    }
}
