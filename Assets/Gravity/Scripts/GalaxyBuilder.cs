using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gravity
{
    /// <summary>Tipos de corpo (parte inteira de Vel.w; a parte fracionária é um número aleatório para a cor).</summary>
    public static class BodyType
    {
        public const int Padding = -1;
        public const int DarkMatter = 0;
        public const int Disk = 1;
        public const int Bulge = 2;
        public const int Gas = 3;
        public const int YoungStar = 4;   // estrela que nasceu do gás durante a simulação
        public const int BlackHole = 6;   // buraco negro supermassivo (Vel.w = 6 + fração de Eddington)
        public const int Globular = 5;    // aglomerado globular nascido do gás muito denso (um corpo representa o aglomerado inteiro)
    }

    /// <summary>Listas de corpos em construção: o gás fica separado porque precisa vir primeiro nos buffers.</summary>
    public class Bodies
    {
        public readonly List<Vector4> GasPos = new List<Vector4>(), GasVel = new List<Vector4>(), GasState = new List<Vector4>();
        public readonly List<float> GasZ = new List<float>();   // metalicidade (unidades solares)
        public readonly List<Vector4> Pos = new List<Vector4>(), Vel = new List<Vector4>();
        public readonly List<Vector4> BHPos = new List<Vector4>(), BHVel = new List<Vector4>();   // vão no fim dos buffers

        public int Count => GasPos.Count + Pos.Count + BHPos.Count;

        public NBodySim Build(float softening, GasParams gas)
        {
            var p = new List<Vector4>(Count); var v = new List<Vector4>(Count);
            p.AddRange(GasPos); p.AddRange(Pos); p.AddRange(BHPos);
            v.AddRange(GasVel); v.AddRange(Vel); v.AddRange(BHVel);
            // h inicial dentro dos limites da grade de vizinhos
            var s = new List<Vector4>(GasState.Count);
            foreach (var g in GasState)
            {
                float h = Mathf.Clamp(g.z, gas.HMin, gas.HMax);
                s.Add(new Vector4(g.x, g.y, h, h));
            }
            return new NBodySim(p, v, softening, GasPos.Count, s, gas, GasZ, BHPos.Count);
        }
    }

    /// <summary>Uma galáxia de disco pronta: halo de matéria escura (Hernquist), disco exponencial de estrelas e bojo.</summary>
    [Serializable]
    public struct GalaxySpec
    {
        // halo de matéria escura (Hernquist, cortado em HaloRt)
        public float HaloMass, HaloA, HaloRt;
        // disco de estrelas (exponencial no raio, sech² na altura)
        public float DiskMass, DiskRd, DiskZ0, DiskRmax;
        // bojo (Hernquist)
        public float BulgeMass, BulgeA, BulgeRt;
        /// <summary>Estabilidade do disco (Toomre Q): perto de 1 forma braços espirais, acima de 2 fica liso.</summary>
        public float ToomreQ;
        // gás: disco exponencial fino (GasSphere = false) ou esfera de Hernquist em equilíbrio hidrostático (nuvem)
        public float GasMass, GasRd, GasZ0, GasRmax, GasTemp;
        public float GasMetallicity;          // em unidades solares (0 = primordial)
        public float BHMass;                  // buraco negro central (10^10 Msol); 0 = sem buraco negro
        public bool GasSphere;
        public float GasA, GasRt, GasSpin;   // esfera: escala, corte e rotação (fração da velocidade circular)
        public int NHalo, NDisk, NBulge, NGas;
        public Vector3 Position, Velocity;
        /// <summary>Eixo de rotação do disco (o disco gira no sentido anti-horário visto da ponta do eixo).</summary>
        public Vector3 SpinAxis;
        public int Seed;

        /// <summary>Galáxia parecida com a Via Láctea (massas em 10^10 Msol, distâncias em kly), com n corpos no total.</summary>
        public static GalaxySpec MilkyWayLike(int n, int seed)
        {
            int nh = n / 2, nb = n / 16, ng = n / 8, nd = n - nh - nb - ng;
            return new GalaxySpec
            {
                HaloMass = 120f, HaloA = 60f, HaloRt = 250f,
                DiskMass = 5f, DiskRd = 10f, DiskZ0 = 1f, DiskRmax = 60f,
                BulgeMass = 1f, BulgeA = 2f, BulgeRt = 20f,
                GasMass = 0.8f, GasRd = 15f, GasZ0 = 0.4f, GasRmax = 70f, GasTemp = 1e4f, GasMetallicity = 1f, BHMass = 0.01f,
                ToomreQ = 1.3f,
                NHalo = nh, NDisk = nd, NBulge = nb, NGas = ng,
                SpinAxis = Vector3.up,
                Seed = seed,
            };
        }

        /// <summary>Mesma galáxia com a massa multiplicada por f (tamanhos ∝ f^(1/3), mesma densidade média).</summary>
        public static GalaxySpec Scaled(GalaxySpec g, float f)
        {
            float l = Mathf.Pow(f, 1f / 3f);
            g.HaloMass *= f; g.HaloA *= l; g.HaloRt *= l;
            g.DiskMass *= f; g.DiskRd *= l; g.DiskZ0 *= l; g.DiskRmax *= l;
            g.BulgeMass *= f; g.BulgeA *= l; g.BulgeRt *= l;
            g.GasMass *= f; g.GasRd *= l; g.GasZ0 *= l; g.GasRmax *= l;
            g.BHMass *= f;
            return g;
        }

        /// <summary>
        /// Nuvem de gás primordial (75% hidrogênio, 25% hélio, traços de lítio) dentro de um halo de matéria escura, quente
        /// (temperatura de equilíbrio) e girando devagar. Ao esfriar, o gás cai para o centro e forma um disco.
        /// </summary>
        public static GalaxySpec PrimordialCloud(int n, int seed)
        {
            int nh = n / 2, ng = n - nh;
            return new GalaxySpec
            {
                HaloMass = 120f, HaloA = 60f, HaloRt = 250f,
                GasSphere = true, GasMass = 24f, GasA = 60f, GasRt = 250f, GasSpin = 0.3f, BHMass = 0.001f,
                NHalo = nh, NGas = ng,
                SpinAxis = Vector3.up,
                Seed = seed,
            };
        }

        public float HaloMassInside => HaloMass * HernquistFrac(HaloRt, HaloA);
        public float BulgeMassInside => BulgeMass * HernquistFrac(BulgeRt, BulgeA);
        public float GasMassInside => NGas == 0 ? 0f : GasSphere ? GasMass * HernquistFrac(GasRt, GasA) : GasMass;
        public float TotalMass => HaloMassInside + DiskMass + BulgeMassInside + GasMassInside;

        static float HernquistFrac(float r, float a) { float q = r / (r + a); return q * q; }
    }

    /// <summary>
    /// Gera as condições iniciais de uma galáxia em equilíbrio: posições pelas densidades e velocidades pela
    /// equação de Jeans (halo e bojo) e pela curva de rotação com dispersão de Toomre (disco).
    /// Simplificação: para as velocidades a massa do disco é tratada como esférica (erro pequeno fora do centro).
    /// </summary>
    public static class GalaxyBuilder
    {
        const int Grid = 600;

        /// <summary>Acrescenta os corpos da galáxia às listas. pos = (x, y, z, massa); vel = (vx, vy, vz, tipo + aleatório).</summary>
        public static void Add(GalaxySpec s, Bodies b)
        {
            var rnd = new System.Random(s.Seed);
            var pos = b.Pos; var vel = b.Vel;
            int start = pos.Count, gasStart = b.GasPos.Count;

            // ---- tabelas radiais: massa interna, potencial, dispersões de Jeans ----
            double rMax = Math.Max(Math.Max(s.HaloRt, s.GasRt), Math.Max(Math.Max(s.DiskRmax, s.GasRmax), s.BulgeRt)) * 1.01;
            double rMin = 0.01;
            var r = new double[Grid];
            var mTot = new double[Grid];
            bool hasGas = s.NGas > 0 && s.GasMass > 0;
            for (int i = 0; i < Grid; i++)
            {
                r[i] = rMin * Math.Pow(rMax / rMin, i / (double)(Grid - 1));
                mTot[i] = MHern(r[i], s.HaloMass, s.HaloA, s.HaloRt) + MDisk(r[i], s.DiskMass, s.DiskRd, s.DiskRmax)
                          + MHern(r[i], s.BulgeMass, s.BulgeA, s.BulgeRt);
                if (hasGas) mTot[i] += s.GasSphere ? MHern(r[i], s.GasMass, s.GasA, s.GasRt) : MDisk(r[i], s.GasMass, s.GasRd, s.GasRmax);
            }
            double G = Units.G;
            // potencial: Φ(r) = -G M(rMax)/rMax - ∫_r^rMax G M/r'² dr'
            var phi = new double[Grid];
            phi[Grid - 1] = -G * mTot[Grid - 1] / r[Grid - 1];
            for (int i = Grid - 2; i >= 0; i--)
            {
                double g0 = G * mTot[i] / (r[i] * r[i]), g1 = G * mTot[i + 1] / (r[i + 1] * r[i + 1]);
                phi[i] = phi[i + 1] - 0.5 * (g0 + g1) * (r[i + 1] - r[i]);
            }
            var sigHalo = JeansSigma(r, mTot, rr => RhoHern(rr, s.HaloMass, s.HaloA, s.HaloRt));
            var sigBulge = JeansSigma(r, mTot, rr => RhoHern(rr, s.BulgeMass, s.BulgeA, s.BulgeRt));

            // ---- halo ----
            float mh = s.NHalo > 0 ? s.HaloMassInside / s.NHalo : 0f;
            for (int k = 0; k < s.NHalo; k++)
            {
                double rr = SampleHernquist(rnd, s.HaloA, s.HaloRt);
                var dir = RandomDir(rnd);
                double sg = Interp(r, sigHalo, rr);
                double vesc = Math.Sqrt(-2.0 * Interp(r, phi, rr));
                var v = IsotropicVelocity(rnd, sg, 0.95 * vesc);
                pos.Add(new Vector4((float)(dir.x * rr), (float)(dir.y * rr), (float)(dir.z * rr), mh));
                vel.Add(new Vector4((float)v.x, (float)v.y, (float)v.z, BodyType.DarkMatter + 0.999f * (float)rnd.NextDouble()));
            }

            // ---- bojo ----
            float mb = s.NBulge > 0 ? s.BulgeMassInside / s.NBulge : 0f;
            for (int k = 0; k < s.NBulge; k++)
            {
                double rr = SampleHernquist(rnd, s.BulgeA, s.BulgeRt);
                var dir = RandomDir(rnd);
                double sg = Interp(r, sigBulge, rr);
                double vesc = Math.Sqrt(-2.0 * Interp(r, phi, rr));
                var v = IsotropicVelocity(rnd, sg, 0.95 * vesc);
                pos.Add(new Vector4((float)(dir.x * rr), (float)(dir.y * rr), (float)(dir.z * rr), mb));
                vel.Add(new Vector4((float)v.x, (float)v.y, (float)v.z, BodyType.Bulge + 0.999f * (float)rnd.NextDouble()));
            }

            // ---- disco (plano x-z, gira em torno de +y) ----
            float md = s.NDisk > 0 ? s.DiskMass / s.NDisk : 0f;
            for (int k = 0; k < s.NDisk; k++)
            {
                double R;
                do R = -s.DiskRd * Math.Log(Math.Max(1e-12, rnd.NextDouble()) * Math.Max(1e-12, rnd.NextDouble()));   // Gamma(2): densidade ∝ R e^{-R/Rd}
                while (R > s.DiskRmax);
                double ang = rnd.NextDouble() * 2 * Math.PI;
                double u = rnd.NextDouble() * 1.998 - 0.999;
                double z = s.DiskZ0 * 0.5 * Math.Log((1 + u) / (1 - u));   // sech²(z/z0)
                double cx = Math.Cos(ang), sz = Math.Sin(ang);

                double Rc = Math.Max(R, 0.05);
                double vc2 = G * Interp(r, mTot, Rc) / Rc;
                double omega2 = vc2 / (Rc * Rc);
                // κ² = R dΩ²/dR + 4Ω² (diferença finita)
                double h = Rc * 0.02;
                double om2a = G * Interp(r, mTot, Rc + h) / Math.Pow(Rc + h, 3), om2b = G * Interp(r, mTot, Rc - h) / Math.Pow(Rc - h, 3);
                double kappa2 = Math.Max(1e-8, Rc * (om2a - om2b) / (2 * h) + 4 * omega2);
                double kappa = Math.Sqrt(kappa2);
                double sigma = s.DiskMass / (2 * Math.PI * s.DiskRd * s.DiskRd) * Math.Exp(-R / s.DiskRd);
                double sR = Math.Min(s.ToomreQ * 3.36 * G * sigma / kappa, 0.5 * Math.Sqrt(vc2));
                double sZ = Math.Min(Math.Sqrt(Math.PI * G * sigma * s.DiskZ0), 0.5 * Math.Sqrt(vc2));
                double sPhi = sR * kappa / (2 * Math.Sqrt(omega2));
                // deriva assimétrica: v̄φ² = vc² + σR² (1 - κ²/4Ω² - 2R/Rd)
                double vphi2 = vc2 + sR * sR * (1 - kappa2 / (4 * omega2) - 2 * R / s.DiskRd);
                double vphi = Math.Sqrt(Math.Max(0.0, vphi2)) + sPhi * Gauss(rnd);
                double vR = sR * Gauss(rnd), vz = sZ * Gauss(rnd);
                // radial (cx, 0, sz); tangente no sentido de +y: (sz, 0, -cx)
                double vx = vR * cx + vphi * sz, vzz = vR * sz - vphi * cx;
                pos.Add(new Vector4((float)(R * cx), (float)z, (float)(R * sz), md));
                vel.Add(new Vector4((float)vx, (float)vz, (float)vzz, BodyType.Disk + 0.999f * (float)rnd.NextDouble()));
            }

            // ---- gás ----
            if (hasGas)
            {
                float mg = s.GasMassInside / s.NGas;
                double u0 = s.GasTemp / NBodySim.UToK;
                var sigGas = s.GasSphere ? JeansSigma(r, mTot, rr => RhoHern(rr, s.GasMass, s.GasA, s.GasRt)) : null;
                for (int k = 0; k < s.NGas; k++)
                {
                    double x, y, z, vx, vy, vz, u, rho;
                    if (s.GasSphere)
                    {
                        // esfera em equilíbrio hidrostático: P/ρ = σ² (Jeans) → u = σ²/(γ-1); gira em torno de +y
                        double rr = SampleHernquist(rnd, s.GasA, s.GasRt);
                        var dir = RandomDir(rnd);
                        x = dir.x * rr; y = dir.y * rr; z = dir.z * rr;
                        double sg = Interp(r, sigGas, rr);
                        u = Math.Max(sg * sg / (NBodySim.Gamma - 1), 1e4 / NBodySim.UToK);
                        double R = Math.Sqrt(x * x + z * z);
                        double vc = Math.Sqrt(G * Interp(r, mTot, Math.Max(rr, 0.05)) / Math.Max(rr, 0.05));
                        double vphi = s.GasSpin * vc * (R / Math.Max(rr, 1e-6));
                        vx = R > 1e-6 ? vphi * z / R : 0; vy = 0; vz = R > 1e-6 ? -vphi * x / R : 0;
                        rho = RhoHern(rr, s.GasMass, s.GasA, s.GasRt);
                    }
                    else
                    {
                        // disco frio: gira na velocidade circular (a pressão é pequena perto da gravidade)
                        double R;
                        do R = -s.GasRd * Math.Log(Math.Max(1e-12, rnd.NextDouble()) * Math.Max(1e-12, rnd.NextDouble()));
                        while (R > s.GasRmax);
                        double ang = rnd.NextDouble() * 2 * Math.PI;
                        double uu = rnd.NextDouble() * 1.998 - 0.999;
                        double zz = s.GasZ0 * 0.5 * Math.Log((1 + uu) / (1 - uu));
                        double cx = Math.Cos(ang), sz = Math.Sin(ang);
                        double Rc = Math.Max(R, 0.05);
                        double vc = Math.Sqrt(G * Interp(r, mTot, Rc) / Rc);
                        x = R * cx; y = zz; z = R * sz;
                        vx = vc * sz; vy = 0; vz = -vc * cx;
                        u = u0;
                        double sigma = s.GasMass / (2 * Math.PI * s.GasRd * s.GasRd) * Math.Exp(-R / s.GasRd);
                        double ch = Math.Cosh(zz / s.GasZ0);
                        rho = sigma / (2 * s.GasZ0) / (ch * ch);
                    }
                    double h = 1.2 * Math.Pow(mg / Math.Max(rho, 1e-12), 1.0 / 3.0);
                    b.GasPos.Add(new Vector4((float)x, (float)y, (float)z, mg));
                    b.GasVel.Add(new Vector4((float)vx, (float)vy, (float)vz, BodyType.Gas + 0.999f * (float)rnd.NextDouble()));
                    b.GasState.Add(new Vector4((float)u, (float)rho, (float)h, (float)h));
                    b.GasZ.Add(s.GasMetallicity);
                }
            }

            // ---- centro de massa em repouso, depois orientação, posição e velocidade da galáxia ----
            double mSum = 0; Vector3d cm = default, cv = default;
            void Acc(List<Vector4> pl, List<Vector4> vl, int from)
            {
                for (int i = from; i < pl.Count; i++)
                {
                    double m = pl[i].w; mSum += m;
                    cm += new Vector3d(pl[i]) * m; cv += new Vector3d(vl[i]) * m;
                }
            }
            Acc(pos, vel, start); Acc(b.GasPos, b.GasVel, gasStart);
            if (mSum > 0) { cm /= mSum; cv /= mSum; }
            var axis = s.SpinAxis.sqrMagnitude > 1e-8f ? s.SpinAxis.normalized : Vector3.up;
            var rot = Quaternion.FromToRotation(Vector3.up, axis);
            void Place(List<Vector4> pl, List<Vector4> vl, int from)
            {
                for (int i = from; i < pl.Count; i++)
                {
                    var p = rot * (new Vector3d(pl[i]) - cm).ToVector3() + s.Position;
                    var v = rot * (new Vector3d(vl[i]) - cv).ToVector3() + s.Velocity;
                    pl[i] = new Vector4(p.x, p.y, p.z, pl[i].w);
                    vl[i] = new Vector4(v.x, v.y, v.z, vl[i].w);
                }
            }
            Place(pos, vel, start); Place(b.GasPos, b.GasVel, gasStart);
            if (s.BHMass > 0)
            {
                b.BHPos.Add(new Vector4(s.Position.x, s.Position.y, s.Position.z, s.BHMass));
                b.BHVel.Add(new Vector4(s.Velocity.x, s.Velocity.y, s.Velocity.z, BodyType.BlackHole));
            }
        }

        /// <summary>
        /// Nuvem de gás primordial (75% H, 25% He, lítio em traços; metalicidade zero) em forma de esfera uniforme,
        /// com temperatura dada, girando devagar em torno de spinAxis e andando com velocidade vel.
        /// </summary>
        public static void AddGasCloud(Bodies b, int n, float mass, float radius, float temperature, Vector3 pos, Vector3 vel, Vector3 spinAxis, int seed)
        {
            var rnd = new System.Random(seed);
            float m = mass / n;
            float rho = mass / (4f / 3f * Mathf.PI * radius * radius * radius);
            float h = 1.2f * Mathf.Pow(m / rho, 1f / 3f);
            float u = temperature / NBodySim.UToK;
            var axis = spinAxis.sqrMagnitude > 1e-8f ? spinAxis.normalized : Vector3.up;
            var rot = Quaternion.FromToRotation(Vector3.up, axis);
            // rotação lenta: 20% da velocidade circular na borda (∝ distância ao eixo)
            float vEdge = 0.2f * Mathf.Sqrt(Units.G * mass / radius);
            for (int k = 0; k < n; k++)
            {
                Vector3 p;
                do p = new Vector3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1);
                while (p.sqrMagnitude > 1f);
                p *= radius;
                var v = new Vector3(p.z, 0f, -p.x) * (vEdge / radius);   // gira em torno de +y
                b.GasPos.Add(new Vector4(0, 0, 0, m) + (Vector4)(rot * p + pos));
                var vw = rot * v + vel;
                b.GasVel.Add(new Vector4(vw.x, vw.y, vw.z, BodyType.Gas + 0.999f * (float)rnd.NextDouble()));
                b.GasState.Add(new Vector4(u, rho, h, h));
                b.GasZ.Add(0f);
            }
        }

        // ---------- perfis ----------

        static double MHern(double r, double M, double a, double rt)
        {
            if (M <= 0) return 0;
            double rr = Math.Min(r, rt), q = rr / (rr + a);
            return M * q * q;
        }

        static double RhoHern(double r, double M, double a, double rt)
        {
            if (M <= 0 || r > rt) return 0;
            return M * a / (2 * Math.PI * r * Math.Pow(r + a, 3));
        }

        static double MDisk(double r, double M, double rd, double rmax)
        {
            if (M <= 0) return 0;
            double x = Math.Min(r, rmax) / rd, xm = rmax / rd;
            return M * (1 - (1 + x) * Math.Exp(-x)) / (1 - (1 + xm) * Math.Exp(-xm));
        }

        /// <summary>σ_r(r) isotrópico: σ² = (1/ρ) ∫_r^∞ ρ G M / r'² dr'.</summary>
        static double[] JeansSigma(double[] r, double[] mTot, Func<double, double> rho)
        {
            int n = r.Length;
            var integ = new double[n];
            var f = new double[n];
            for (int i = 0; i < n; i++) f[i] = rho(r[i]) * Units.G * mTot[i] / (r[i] * r[i]);
            for (int i = n - 2; i >= 0; i--) integ[i] = integ[i + 1] + 0.5 * (f[i] + f[i + 1]) * (r[i + 1] - r[i]);
            var sig = new double[n];
            for (int i = 0; i < n; i++)
            {
                double rh = rho(r[i]);
                sig[i] = rh > 0 ? Math.Sqrt(Math.Max(0, integ[i] / rh)) : 0;
            }
            return sig;
        }

        static double SampleHernquist(System.Random rnd, double a, double rt)
        {
            double q = rt / (rt + a), umax = q * q;
            double s = Math.Sqrt(rnd.NextDouble() * umax);
            return a * s / (1 - s);
        }

        // ---------- utilidades ----------

        static double Interp(double[] x, double[] y, double v)
        {
            if (v <= x[0]) return y[0];
            int n = x.Length;
            if (v >= x[n - 1]) return y[n - 1];
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (x[mid] > v) hi = mid; else lo = mid; }
            double t = (v - x[lo]) / (x[hi] - x[lo]);
            return y[lo] + (y[hi] - y[lo]) * t;
        }

        static double Gauss(System.Random rnd)
        {
            double u1 = Math.Max(1e-12, rnd.NextDouble()), u2 = rnd.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        static Vector3d RandomDir(System.Random rnd)
        {
            double z = rnd.NextDouble() * 2 - 1, a = rnd.NextDouble() * 2 * Math.PI, s = Math.Sqrt(1 - z * z);
            return new Vector3d(s * Math.Cos(a), s * Math.Sin(a), z);
        }

        static Vector3d IsotropicVelocity(System.Random rnd, double sigma, double vmax)
        {
            for (int tries = 0; tries < 20; tries++)
            {
                var v = new Vector3d(Gauss(rnd) * sigma, Gauss(rnd) * sigma, Gauss(rnd) * sigma);
                if (v.Magnitude < vmax) return v;
            }
            return default;
        }

        struct Vector3d
        {
            public double x, y, z;
            public Vector3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
            public Vector3d(Vector4 v) { x = v.x; y = v.y; z = v.z; }
            public double Magnitude => Math.Sqrt(x * x + y * y + z * z);
            public Vector3 ToVector3() => new Vector3((float)x, (float)y, (float)z);
            public static Vector3d operator +(Vector3d a, Vector3d b) => new Vector3d(a.x + b.x, a.y + b.y, a.z + b.z);
            public static Vector3d operator -(Vector3d a, Vector3d b) => new Vector3d(a.x - b.x, a.y - b.y, a.z - b.z);
            public static Vector3d operator *(Vector3d a, double k) => new Vector3d(a.x * k, a.y * k, a.z * k);
            public static Vector3d operator /(Vector3d a, double k) => new Vector3d(a.x / k, a.y / k, a.z / k);
        }
    }
}
