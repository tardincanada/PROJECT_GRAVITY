using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Gravity
{
    /// <summary>
    /// Testes da simulação na GPU, sem abrir o jogo (GRAVITY_TEST_ONLY escolhe quais: diag, bench, iso, hidro, gas, col):
    ///  diag  aceleração da GPU comparada com a soma direta na CPU;
    ///  bench tempo por passo com 32, 64 e 128 mil corpos (com e sem gás);
    ///  iso   galáxia isolada com gás, sem resfriamento, 500 milhões de anos: energia total conservada, disco estável;
    ///  hidro nuvem de gás quente sem resfriamento: deve ficar em equilíbrio (a pressão segura o gás);
    ///  gas   nuvem de gás primordial com resfriamento, 1,5 bilhão de anos: o gás esfria, cai e forma um disco girando;
    ///  col   colisão de galáxias com gás, fotos da vista do monitor, do painel e das camadas.
    /// Uso: Unity.exe -batchmode -projectPath ... -executeMethod Gravity.SimTest.Run -logFile simtest.txt
    /// (sem -nographics: precisa da placa de vídeo). Saída em GRAVITY_TEST_OUT (padrão: TestOutput no projeto).
    /// </summary>
    public static class SimTest
    {
        static readonly StringBuilder Report = new StringBuilder();
        static string _outDir;

        static void Log(string s) { Debug.Log("[SimTest] " + s); Report.AppendLine(s); }

        [MenuItem("Gravity/Teste da simulação")]
        public static void Run()
        {
            int code = 0;
            _outDir = Environment.GetEnvironmentVariable("GRAVITY_TEST_OUT");
            if (string.IsNullOrEmpty(_outDir)) _outDir = Path.Combine(Directory.GetCurrentDirectory(), "TestOutput");
            Directory.CreateDirectory(_outDir);
            string only = Environment.GetEnvironmentVariable("GRAVITY_TEST_ONLY") ?? "";
            bool All(string k) => only == "" || only.Contains(k);
            try
            {
                Log($"GPU: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), compute: {SystemInfo.supportsComputeShaders}");
                if (only.Contains("diag")) Diag();
                if (All("bench")) Benchmark();
                if (All("iso")) { if (!Isolated()) code = 1; }
                if (All("hidro")) { if (!Hydrostatic()) code = 1; }
                if (All("gas")) { if (!Primordial()) code = 1; }
                if (All("col") || only.Contains("prim")) Collision();
                if (All("poeira")) DustPhotos();
                if (All("bh")) { if (!BlackHoles()) code = 1; }
                if (only.Contains("bhdiag")) BHDiag();
                if (All("arvore")) { if (!TreeTest()) code = 1; }
                if (All("grupo")) ClusterTest();
                if (All("sandbox")) { if (!SandboxTest()) code = 1; }
                if (All("voxels")) VoxelTest();
                if (All("buraco")) BlackHoleViewTest();
                if (All("faixas")) BandTest();
                if (only.Contains("voxpos")) VoxelPositionTest();
                if (All("teia")) CosmicWebTest();
                if (All("estrela")) StarTest();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Log("ERRO: " + e);
                code = 1;
            }
            File.WriteAllText(Path.Combine(_outDir, "simtest_resultado.txt"), Report.ToString());
            Log(code == 0 ? "RESULTADO: OK" : "RESULTADO: FALHOU");
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        static void Sync(NBodySim sim) { var one = new Vector4[1]; sim.Pos.GetData(one, 0, 0, 1); }

        /// <summary>Avança até o tempo dado com o passo do jogo (Courant lido a cada 10 passos).</summary>
        static void AdvanceTo(NBodySim sim, double t)
        {
            while (sim.TimeMyr < t - 1e-6)
            {
                sim.ReadCourantNow();
                float dt = GravityApp.ChooseDt(sim);
                if (t - sim.TimeMyr < dt) dt = (float)(t - sim.TimeMyr);
                int n = Mathf.Max(1, Mathf.Min(10, (int)((t - sim.TimeMyr) / dt + 1e-4)));
                sim.Step(dt, n);
            }
        }

        /// <summary>Compara a aceleração da GPU com a soma direta na CPU para alguns corpos.</summary>
        static void Diag()
        {
            using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Isolated, 8192, 0.5f);
            var p = new Vector4[sim.Count]; var a = new Vector4[sim.Count];
            var acc = new Vector4[sim.Count];
            sim.Pos.GetData(p); sim.Acc.GetData(a);
            for (int s = 0; s < 3; s++)
            {
                int i = 1500 + s * 2999;
                double ax = 0, ay = 0, az = 0;
                for (int j = 0; j < sim.Count; j++)
                {
                    double dx = p[j].x - p[i].x, dy = p[j].y - p[i].y, dz = p[j].z - p[i].z;
                    double r2 = dx * dx + dy * dy + dz * dz + 0.25, inv = 1 / Math.Sqrt(r2);
                    double f = p[j].w * inv * inv * inv * Units.G;
                    ax += dx * f; ay += dy * f; az += dz * f;
                }
                Log($"diag i={i}: GPU a=({a[i].x:0.0000},{a[i].y:0.0000},{a[i].z:0.0000}) CPU a=({ax:0.0000},{ay:0.0000},{az:0.0000})");
            }
            // gás: densidade SPH comparada com a soma direta na CPU (mesmo h)
            var st = new Vector4[sim.NGas]; sim.GasState.GetData(st);
            for (int s = 0; s < 3; s++)
            {
                int i = s * 300;
                double rho = 0, h = st[i].z;
                for (int j = 0; j < sim.NGas; j++)
                {
                    double r = ((Vector3)p[j] - (Vector3)p[i]).magnitude, q = r / h, w = 0;
                    if (q < 1) w = 1 - 1.5 * q * q + 0.75 * q * q * q; else if (q < 2) w = 0.25 * Math.Pow(2 - q, 3);
                    rho += p[j].w * w / (Math.PI * h * h * h);
                }
                Log($"diag gás i={i}: h={h:0.000} densidade GPU {st[i].y:0.000e+0} CPU {rho:0.000e+0}");
            }
        }

        static void Benchmark()
        {
            foreach (var sc in new[] { GravityApp.Scenario.Isolated, GravityApp.Scenario.Primordial })
                foreach (int n in GravityApp.PrecisionBodies)
                {
                    using var sim = GravityApp.BuildScenario(sc, n, 0.5f);
                    sim.Step(0.1f, 2); Sync(sim);
                    int steps = n >= 131072 ? 10 : 30;
                    var sw = Stopwatch.StartNew();
                    sim.Step(0.1f, steps); Sync(sim);
                    double ms = sw.Elapsed.TotalMilliseconds / steps;
                    Log($"bench {sc} N={n} (gás {sim.NGas}): {ms:0.00} ms por passo");
                }
        }

        struct DiskStats { public double MedianR, MedianAbsZ, VPhiMid; }

        static DiskStats Disk(NBodySim sim, int type)
        {
            var p = new Vector4[sim.Count]; var v = new Vector4[sim.Count];
            sim.Read(p, v);
            Vector3 c = Vector3.zero; Vector3 cv = Vector3.zero; int nb = 0;
            for (int i = 0; i < sim.Active; i++)
                if (Mathf.FloorToInt(v[i].w) == BodyType.Bulge) { c += (Vector3)p[i]; cv += (Vector3)v[i]; nb++; }
            if (nb > 0) { c /= nb; cv /= nb; }
            var rs = new List<double>(); var zs = new List<double>();
            double vs = 0; int nv = 0;
            for (int i = 0; i < sim.Active; i++)
            {
                if (Mathf.FloorToInt(v[i].w) != type) continue;
                var d = (Vector3)p[i] - c; var dv = (Vector3)v[i] - cv;
                double R = Math.Sqrt(d.x * d.x + d.z * d.z);
                rs.Add(R); zs.Add(Math.Abs(d.y));
                if (R > 15 && R < 25) { vs += (dv.x * d.z - dv.z * d.x) / R; nv++; }
            }
            rs.Sort(); zs.Sort();
            return new DiskStats { MedianR = rs[rs.Count / 2], MedianAbsZ = zs[zs.Count / 2], VPhiMid = nv > 0 ? vs / nv : 0 };
        }

        static bool Isolated()
        {
            using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Isolated, 65536, 0.5f);
            if (Environment.GetEnvironmentVariable("GRAVITY_TEST_NOBH") == "1") sim.BlackHolePhysics = false;
            sim.Gas.Cooling = false;   // sem resfriamento a energia total (com a térmica) deve se conservar
            sim.Gas.StarFormation = false;
            sim.BlackHoleFeedback = false;
            sim.BlackHolePhysics = false;   // este teste é do gás e da gravidade
            sim.Energy(out double k0, out double w0, out double t0);
            double e0 = k0 + w0 + t0;
            var d0 = Disk(sim, BodyType.Disk); var g0 = Disk(sim, BodyType.Gas);
            Log($"isolada t=0: 2K/|W|={2 * k0 / -w0:0.000} | estrelas: R {d0.MedianR:0.0} kly, |z| {d0.MedianAbsZ:0.00} kly, v_phi {d0.VPhiMid * Units.KmPerSecond:0} km/s | gás: R {g0.MedianR:0.0}, |z| {g0.MedianAbsZ:0.00}");
            bool ok = true;
            var sw = Stopwatch.StartNew();
            for (int block = 1; block <= 5; block++)
            {
                AdvanceTo(sim, block * 100.0);
                sim.Energy(out double k, out double w, out double th);
                var d = Disk(sim, BodyType.Disk); var g = Disk(sim, BodyType.Gas);
                double dE = ((k + w + th) - e0) / Math.Abs(e0);
                Log($"isolada t={sim.TimeMyr:0} Myr (passos {sim.Steps}, dt {GravityApp.ChooseDt(sim):0.000}): dE/E={dE * 100:0.000}% | estrelas: R {d.MedianR:0.0}, |z| {d.MedianAbsZ:0.00}, v_phi {d.VPhiMid * Units.KmPerSecond:0} | gás: R {g.MedianR:0.0}, |z| {g.MedianAbsZ:0.00}, v_phi {g.VPhiMid * Units.KmPerSecond:0}");
                if (block == 5)
                {
                    if (Math.Abs(dE) > 0.02) { Log("FALHA: energia total variou mais de 2%"); ok = false; }
                    if (Math.Abs(d.MedianR / d0.MedianR - 1) > 0.15) { Log("FALHA: raio do disco mudou mais de 15%"); ok = false; }
                    if (d.MedianAbsZ > d0.MedianAbsZ * 2.5) { Log("FALHA: disco engrossou mais de 2,5 vezes"); ok = false; }
                    if (d.VPhiMid < d0.VPhiMid * 0.8) { Log("FALHA: rotação do disco caiu mais de 20%"); ok = false; }
                    if (Math.Abs(g.MedianR / g0.MedianR - 1) > 0.25) { Log("FALHA: raio do disco de gás mudou mais de 25%"); ok = false; }
                }
            }
            Log($"isolada: {sim.Steps} passos em {sw.Elapsed.TotalSeconds:0.0} s (com leituras)");
            return ok;
        }

        struct GasStats { public double HalfR, ColdFrac, StarFrac, ColdFlat, MeanT, Lz, MeanZ, HotFrac; public int Globulars; }

        /// <summary>Bárions da nuvem (gás e estrelas nascidas dele): raio de meia massa, fração fria, achatamento e momento angular.</summary>
        static GasStats Gas(NBodySim sim)
        {
            var p = new Vector4[sim.Count]; var v = new Vector4[sim.Count]; var s = new Vector4[sim.NGas]; var e = new Vector4[sim.NGas];
            sim.Read(p, v); sim.GasState.GetData(s); sim.GasExtra.GetData(e);
            double zsum = 0, hot = 0; int gcs = 0;
            var rs = new List<double>(); var coldR = new List<double>(); var coldZ = new List<double>();
            double cold = 0, stars = 0, tot = 0, gasM = 0, tsum = 0, lz = 0;
            for (int i = 0; i < sim.NGas; i++)
            {
                double m = p[i].w;
                int type = Mathf.FloorToInt(v[i].w);
                bool star = type == BodyType.YoungStar || type == BodyType.Globular;
                if (type == BodyType.Globular) gcs++;
                double T = s[i].x * NBodySim.UToK;
                var x = (Vector3)p[i];
                rs.Add(x.magnitude);
                tot += m;
                if (star) stars += m; else { gasM += m; tsum += m * T; zsum += m * e[i].x; if (T > 1e5) hot += m; }
                lz += m * (x.z * v[i].x - x.x * v[i].z);
                if ((star || T < 3e4) && x.magnitude < 60) { cold += m; coldR.Add(Math.Sqrt(x.x * x.x + x.z * x.z)); coldZ.Add(Math.Abs(x.y)); }
            }
            rs.Sort(); coldR.Sort(); coldZ.Sort();
            double flat = coldR.Count > 20 ? coldZ[coldZ.Count / 2] / Math.Max(1e-6, coldR[coldR.Count / 2]) : double.NaN;
            return new GasStats { HalfR = rs[rs.Count / 2], ColdFrac = cold / tot, StarFrac = stars / tot, ColdFlat = flat, MeanT = gasM > 0 ? tsum / gasM : 0, Lz = lz / tot, MeanZ = gasM > 0 ? zsum / gasM : 0, HotFrac = gasM > 0 ? hot / gasM : 0, Globulars = gcs };
        }
        static bool Hydrostatic()
        {
            using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Primordial, 32768, 0.5f);
            sim.Gas.Cooling = false;
            sim.Gas.StarFormation = false;
            sim.BlackHoleFeedback = false;
            sim.BlackHolePhysics = false;   // este teste é do gás e da gravidade
            var g0 = Gas(sim);
            Log($"hidro t=0: gás R_meia-massa {g0.HalfR:0.0} kly, T média {g0.MeanT:0.00e+0} K");
            var g = g0;
            for (int t = 100; t <= 300; t += 100)
            {
                AdvanceTo(sim, t);
                g = Gas(sim);
                Log($"hidro t={t} Myr (passos {sim.Steps}, dt {GravityApp.ChooseDt(sim):0.000}): R_meia-massa {g.HalfR:0.0} kly, T média {g.MeanT:0.00e+0} K");
            }
            bool ok = Math.Abs(g.HalfR / g0.HalfR - 1) < 0.15;
            if (!ok) Log("FALHA: a nuvem quente sem resfriamento não ficou em equilíbrio (raio mudou mais de 15%)");
            return ok;
        }

        static bool Primordial()
        {
            using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Primordial, 32768, 0.5f);
            var g0 = Gas(sim);
            Log($"primordial t=0: R_meia-massa {g0.HalfR:0.0} kly, frio {g0.ColdFrac * 100:0.0}%, T média {g0.MeanT:0.00e+0} K, Lz {g0.Lz:0.00}");
            var sw = Stopwatch.StartNew();
            var g = g0;
            int tmax = int.TryParse(Environment.GetEnvironmentVariable("GRAVITY_TEST_TMAX"), out int tm) ? tm : 1000;
            for (int t = 250; t <= tmax; t += 250)
            {
                AdvanceTo(sim, t);
                g = Gas(sim);
                Log($"primordial t={t} Myr (passos {sim.Steps}, dt {GravityApp.ChooseDt(sim):0.000}): R_meia-massa {g.HalfR:0.0} kly, frio ou estrela {g.ColdFrac * 100:0.0}%, estrelas novas {g.StarFrac * 100:0.0}%, achatamento do gás frio |z|/R {g.ColdFlat:0.00}, T média {g.MeanT:0.00e+0} K, Lz {g.Lz:0.00}, Z média do gás {g.MeanZ:0.000} solar, gás quente {g.HotFrac * 100:0}%, globulares {g.Globulars}");
            }
            Log($"primordial: {sim.Steps} passos em {sw.Elapsed.TotalSeconds:0.0} s");
            bool ok = true;
            if (g.ColdFrac < 0.05) { Log("FALHA: quase nenhum gás esfriou"); ok = false; }
            if (g.StarFrac < 0.02) { Log("FALHA: quase nenhuma estrela nasceu"); ok = false; }
            if (g.MeanZ <= 0) { Log("FALHA: as supernovas não espalharam metais"); ok = false; }
            if (g.Globulars < 1) Log("AVISO: nenhum aglomerado globular nasceu");
            if (!(g.ColdFlat < 0.35)) { Log("FALHA: o gás frio e as estrelas novas não formaram um disco achatado"); ok = false; }
            if (Math.Abs(g.Lz / g0.Lz - 1) > 0.3) { Log("FALHA: o momento angular dos bárions mudou mais de 30%"); ok = false; }
            return ok;
        }

        /// <summary>Galáxia isolada de lado depois de 300 milhões de anos: com e sem poeira, e a camada de metalicidade.</summary>
        /// <summary>Colisão com buracos negros: devem crescer engolindo gás e se fundir num só depois da fusão das galáxias.</summary>
        static bool BlackHoles()
        {
            using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Collision, 32768, 0.6f);
            Log($"bn: {sim.NBH} buracos negros, início no corpo {sim.BHStart}");
            var p = new Vector4[sim.Count]; var v = new Vector4[sim.Count]; var st = new Vector4[sim.NBH];
            int alive = 0; float m0 = 0, mmax = 0;
            for (int t = 0; t <= 1500; t += 250)
            {
                AdvanceTo(sim, t);
                sim.Read(p, v); sim.BHState.GetData(st);
                alive = 0; mmax = 0; float edd = 0; string pos = "";
                for (int b = 0; b < sim.NBH; b++)
                {
                    var q = p[sim.BHStart + b];
                    if (q.w <= 0) continue;
                    alive++; mmax = Mathf.Max(mmax, q.w); edd = Mathf.Max(edd, st[b].y);
                    pos += $" ({q.x:0},{q.y:0},{q.z:0})";
                }
                if (t == 0) m0 = mmax;
                Log($"bn t={t} Myr: {alive} vivos, maior {mmax * 1e10f / 1e6f:0} milhões Msol, Eddington máx {edd * 100:0.0}%, posições{pos}");
            }
            bool ok = true;
            if (alive != 1) { Log("FALHA: os buracos negros não se fundiram depois da colisão"); ok = false; }
            if (mmax <= m0 * 2.01f) { Log("AVISO: o buraco negro final quase não cresceu além da soma dos dois"); }
            return ok;
        }

        /// <summary>Árvore contra soma direta: erro relativo da aceleração e tempo, para vários θ e tamanhos.</summary>
        static bool TreeTest()
        {
            bool ok = true;
            foreach (int n in new[] { 65536, 131072, 262144 })
            {
                using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Collision, n, 0.5f);
                sim.RecomputeGravity();
                var direct = new Vector4[sim.Count]; sim.Acc.GetData(direct);
                var sw = Stopwatch.StartNew();
                for (int r = 0; r < 5; r++) sim.RecomputeGravity();
                Sync(sim); sim.Acc.GetData(direct);
                double msDirect = sw.Elapsed.TotalMilliseconds / 5;
                sim.UseTree = true;
                foreach (float th in new[] { 0.4f, 0.6f, 0.8f })
                {
                    sim.TreeTheta = th;
                    sim.RecomputeGravity(); Sync(sim);
                    sw.Restart();
                    for (int r = 0; r < 5; r++) sim.RecomputeGravity();
                    var tree = new Vector4[sim.Count]; sim.Acc.GetData(tree);
                    double ms = sw.Elapsed.TotalMilliseconds / 5;
                    var errs = new List<double>();
                    for (int i = 0; i < sim.Active; i++)
                    {
                        var d = (Vector3)direct[i]; var t = (Vector3)tree[i];
                        if (d.sqrMagnitude <= 0) continue;
                        errs.Add((t - d).magnitude / d.magnitude);
                    }
                    errs.Sort();
                    double med = errs[errs.Count / 2], p99 = errs[(int)(errs.Count * 0.99)];
                    Log($"árvore N={n} θ={th}: erro mediano {med * 100:0.00}%, 99% {p99 * 100:0.00}% | {ms:0.00} ms (direta {msDirect:0.00} ms)");
                    if (th <= 0.61f && p99 > 0.05) { Log("FALHA: erro da árvore acima de 5% em 1% dos corpos"); ok = false; }
                }
            }
            return ok;
        }

        /// <summary>Modo de 50 milhões de anos-luz: velocidade com 256 mil e 1 milhão de corpos, e fotos do grupo de galáxias.</summary>
        static void ClusterTest()
        {
            foreach (int n in new[] { 1048576, 262144 })
            {
                var sw = Stopwatch.StartNew();
                var sim = GravityApp.BuildScenario(GravityApp.Scenario.Cluster, n, n > 500000 ? 0.7f : 1.0f);
                sim.UseTree = true;
                Log($"grupo N={n}: montado em {sw.Elapsed.TotalSeconds:0.0} s, gás {sim.NGas}, buracos negros {sim.NBH}");
                sim.Step(0.5f, 1); Sync(sim);
                sw.Restart();
                sim.Step(5f, 1); Sync(sim);
                Log($"grupo N={n}: 5 milhões de anos em {sw.Elapsed.TotalSeconds:0.00} s ({sim.Steps} subpassos no total, passo mínimo {sim.NextAdvanceMyr:0.000} Ma)");
                sim.Dispose();
            }
            var go = new GameObject("Teste grupo");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 0;
                app.LoadScenario(GravityApp.Scenario.Cluster);
                var sw = Stopwatch.StartNew();
                int[] ts = Environment.GetEnvironmentVariable("GRAVITY_TEST_TMAX") == "200" ? new[] { 0, 200 } : new[] { 0, 1000, 2000, 3000 };
                foreach (int t in ts)
                {
                    app.TestAdvanceTo(t);
                    Sync(app.Sim);
                    app.TestRender(Path.Combine(_outDir, $"grupo_{t:0000}Myr.png"), 1600, 900, 0f, 30f, 2.6f, t == ts[ts.Length - 1]);
                    Log($"grupo t={t} Myr: buracos negros vivos {app.Sim.BHAlive}, {sw.Elapsed.TotalSeconds:0} s");
                    if (t > 0)
                    {
                        var s = app.Sim;
                        s.SyncBins();
                        void Time(string what)
                        {
                            Sync(s);
                            var w = Stopwatch.StartNew();
                            for (int q = 0; q < 100; q++) s.AdvanceActive();
                            Sync(s);
                            Log($"perfil {what}: {w.Elapsed.TotalMilliseconds / 100:0.00} ms por subpasso (passo mínimo {s.NextAdvanceMyr:0.000})");
                        }
                        Time("tudo");
                        s.BlackHolePhysics = false; Time("sem buracos negros"); s.BlackHolePhysics = true;
                        s.Gas.Supernovae = false; Time("sem supernovas"); s.Gas.Supernovae = true;
                        s.UseTree = false; Time("gravidade direta"); s.UseTree = true;
                    }
                }
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Sandbox: espaço vazio, cria galáxias, gás, buraco negro e aglomerado; avança e confere que nada explodiu.</summary>
        static bool SandboxTest()
        {
            var go = new GameObject("Teste sandbox");
            GravityApp app = null;
            bool ok = true;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Sandbox);
                var sim = app.Sim;
                Log($"sandbox: capacidade {sim.Count}, gás {sim.NGas}, buracos negros {sim.NBH}, usados {sim.UsedBodies}");
                bool a = app.SpawnTool(GravityApp.Tool.GalaxyMedium, new Vector3(-150, 0, 0), new Vector3(0.5f, 0, 0.15f), Vector3.up);
                bool b2 = app.SpawnTool(GravityApp.Tool.GalaxySmall, new Vector3(150, 20, 0), new Vector3(-0.5f, 0, 0), new Vector3(1, 1, 0));
                bool c = app.SpawnTool(GravityApp.Tool.GasMedium, new Vector3(0, 0, 200), Vector3.zero, Vector3.up);
                bool d = app.SpawnTool(GravityApp.Tool.BHLarge, new Vector3(0, -150, 0), Vector3.zero, Vector3.up);
                bool e = app.SpawnTool(GravityApp.Tool.Globular, new Vector3(-120, 30, 0), new Vector3(0.5f, 0, 0.15f), Vector3.up);
                Log($"sandbox: criados galáxia {a}, galáxia pequena {b2}, gás {c}, buraco negro {d}, aglomerado {e}; usados {sim.UsedBodies}");
                if (!(a && b2 && c && d && e)) { Log("FALHA: algum objeto não foi criado"); ok = false; }
                app.TestTab(2); app.TestTool(GravityApp.Tool.GalaxyMedium);
                app.TestRender(Path.Combine(_outDir, "sandbox_0000Myr.png"), 1600, 900, 0f, 35f, 2.0f, true);
                app.TestAdvanceTo(300);
                Sync(sim);
                var p = new Vector4[sim.Count]; sim.Pos.GetData(p);
                var vv = new Vector4[sim.Count]; sim.Vel.GetData(vv);
                int bad = 0, far = 0, ifar = -1; double rmax = 0;
                for (int i = 0; i < sim.Count; i++)
                {
                    if (p[i].w <= 0) continue;
                    if (float.IsNaN(p[i].x) || float.IsInfinity(p[i].x)) bad++;
                    else { double r = ((Vector3)p[i]).magnitude; if (r > 1000) far++; if (r > rmax) { rmax = r; ifar = i; } }
                }
                Log($"sandbox t=300 Myr: corpos inválidos {bad}, maior distância ao centro {rmax:0} kly (corpo {ifar}, tipo {(ifar >= 0 ? Mathf.FloorToInt(vv[ifar].w) : -9)}, massa {(ifar >= 0 ? p[ifar].w : 0):0.0e+0}), {far} além de 1 milhão de anos-luz, passos {sim.Steps}");
                if (bad > 0) { Log("FALHA: posições inválidas"); ok = false; }
                app.TestRender(Path.Combine(_outDir, "sandbox_0300Myr.png"), 1600, 900, 0f, 35f, 2.0f, true);
                int extra = 0;
                while (app.SpawnTool(GravityApp.Tool.GalaxyLarge, new Vector3(0, 300 + 200 * extra, 0), Vector3.zero, Vector3.up) && extra < 20) extra++;
                Log($"sandbox: couberam mais {extra} galáxias grandes antes do aviso de falta de espaço");
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            return ok;
        }

        /// <summary>Modo voxels: fotos da galáxia (natural, de lado e de cima), da colisão e de uma camada; tempo de quadro.</summary>
        static void VoxelTest()
        {
            var go = new GameObject("Teste voxels");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Isolated);
                app.TestAdvanceTo(200);
                Sync(app.Sim);
                app.TestVoxels = true;
                app.TestTab(1);
                var sw = Stopwatch.StartNew();
                app.TestRender(Path.Combine(_outDir, "voxels_galaxia_cima.png"), 1600, 900, 0f, 70f, 1.3f, true);
                Log($"voxels: primeira foto em {sw.Elapsed.TotalMilliseconds:0} ms (inclui leitura)");
                sw.Restart();
                for (int i = 0; i < 5; i++) app.TestRender(Path.Combine(_outDir, "voxels_galaxia_lado.png"), 1600, 900, 0f, 3f, 1.1f, false);
                Log($"voxels: {sw.Elapsed.TotalMilliseconds / 5:0} ms por foto 1600×900 (com leitura do quadro)");
                app.TestVoxels = false;
                app.TestRender(Path.Combine(_outDir, "particulas_galaxia_lado.png"), 1600, 900, 0f, 3f, 1.1f, false);
                app.TestVoxels = true;
                app.TestLayer = Layer.Temperature;
                app.TestRender(Path.Combine(_outDir, "voxels_temperatura.png"), 1600, 900, 0f, 70f, 1.3f, true);
                app.TestLayer = Layer.Normal;
                app.LoadScenario(GravityApp.Scenario.Collision);
                app.TestAdvanceTo(600);
                Sync(app.Sim);
                app.TestRender(Path.Combine(_outDir, "voxels_colisao_600Myr.png"), 1600, 900, 0f, 35f, 1.7f, false);
                Log("fotos: voxels_galaxia_cima/lado, particulas_galaxia_lado, voxels_temperatura, voxels_colisao_600Myr");
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Buraco negro de perto: fotos de quase de lado e de cima, com e sem redshift, e tempo de quadro.</summary>
        static void BlackHoleViewTest()
        {
            var go = new GameObject("Teste buraco negro");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.LoadScenario(GravityApp.Scenario.BlackHole);
                app.TestTab(0);
                var sw = Stopwatch.StartNew();
                app.TestRender(Path.Combine(_outDir, "buraco_negro_lado.png"), 1600, 900, 0f, 6f, 4.5f, true);
                Log($"buraco negro: primeira foto em {sw.Elapsed.TotalMilliseconds:0} ms");
                sw.Restart();
                for (int i = 0; i < 5; i++) app.TestRender(Path.Combine(_outDir, "buraco_negro_lado_sem_painel.png"), 1600, 900, 0f, 6f, 4.5f, false);
                Log($"buraco negro: {sw.Elapsed.TotalMilliseconds / 5:0} ms por foto 1600×900 (com leitura)");
                app.TestRender(Path.Combine(_outDir, "buraco_negro_cima.png"), 1600, 900, 0f, 70f, 4.5f, false);
                app.TestBH.Redshift = false;
                app.TestRender(Path.Combine(_outDir, "buraco_negro_lado_sem_redshift.png"), 1600, 900, 0f, 6f, 4.5f, false);
                app.TestBH.Redshift = true;
                Log("fotos: buraco_negro_lado(_sem_painel, _sem_redshift), buraco_negro_cima");
            }
            finally
            {
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Faixas do espectro: a colisão aos 600 milhões de anos e o buraco negro de perto em cada faixa.</summary>
        static void BandTest()
        {
            var go = new GameObject("Teste faixas");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Collision);
                app.TestAdvanceTo(600);
                Sync(app.Sim);
                app.TestTab(1);
                string[] names = { "radio", "infravermelho", "visivel", "ultravioleta", "raiosX" };
                for (int b = 0; b < 5; b++)
                {
                    app.TestBand = b;
                    app.TestRender(Path.Combine(_outDir, $"faixa_{b}_{names[b]}.png"), 1600, 900, 0f, 35f, 1.7f, b == 4);
                }
                app.Sim.Dispose();
                app.LoadScenario(GravityApp.Scenario.BlackHole);
                foreach (int b in new[] { 1, 4 })
                {
                    app.TestBand = b;
                    app.TestRender(Path.Combine(_outDir, $"faixa_buraco_negro_{names[b]}.png"), 1600, 900, 0f, 6f, 4.5f, false);
                }
                app.TestBand = 2;
                Log("fotos: faixa_0..4 da colisão e faixa_buraco_negro_infravermelho/raiosX");
            }
            finally
            {
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Voxels × partículas: uma galáxia fora do centro deve aparecer no mesmo lugar nos dois modos.</summary>
        static void VoxelPositionTest()
        {
            var go = new GameObject("Teste posição voxels");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Sandbox);
                app.SpawnTool(GravityApp.Tool.GalaxyMedium, new Vector3(180, 0, 60), Vector3.zero, Vector3.up);
                app.SpawnTool(GravityApp.Tool.GalaxySmall, new Vector3(-150, 40, -100), Vector3.zero, new Vector3(1, 0, 0));
                app.TestAdvanceTo(5);
                Sync(app.Sim);
                foreach (var (yaw, pitch) in new[] { (0f, 80f), (40f, 20f) })
                {
                    app.TestVoxels = false;
                    app.TestRender(Path.Combine(_outDir, $"voxpos_particulas_{yaw:0}_{pitch:0}.png"), 1200, 700, yaw, pitch, 2.0f, false);
                    app.TestVoxels = true;
                    app.TestRender(Path.Combine(_outDir, $"voxpos_voxels_{yaw:0}_{pitch:0}.png"), 1200, 700, yaw, pitch, 2.0f, false);
                }
                Log("fotos: voxpos_*");
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Teia cósmica: fotos em z = 30, 5, 2, 1 e 0 (vista comóvel), com a densidade total; e em voxels no fim.</summary>
        static void CosmicWebTest()
        {
            var go = new GameObject("Teste teia");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 0;
                app.Seed = int.TryParse(Environment.GetEnvironmentVariable("GRAVITY_TEST_SEED"), out int sd) ? sd : 0;
                var sw = Stopwatch.StartNew();
                app.LoadScenario(GravityApp.Scenario.CosmicWeb);
                Log($"teia: {app.Sim.Active} corpos, montada em {sw.Elapsed.TotalSeconds:0.0} s; começo {Cosmology.TStart:0} milhões de anos após o Big Bang, hoje = {Cosmology.T0:0}");
                foreach (float z in new[] { 30f, 5f, 2f, 1f, 0f })
                {
                    double t = Cosmology.T0 * Math.Pow(1 + z, -1.5) - Cosmology.TStart;
                    sw.Restart();
                    app.TestAdvanceTo(Math.Max(0, t));
                    Sync(app.Sim);
                    app.TestRender(Path.Combine(_outDir, $"teia_s{app.Seed}_z{z:0}.png"), 1600, 900, 20f, 25f, 16f, z == 0f);
                    Log($"teia z={z}: {sw.Elapsed.TotalSeconds:0} s, {app.Sim.Steps} subpassos");
                }
                app.TestVoxels = true;
                app.TestRender(Path.Combine(_outDir, "teia_z0_voxels.png"), 1600, 900, 20f, 25f, 16f, false);
                app.TestVoxels = false;
                app.TestRender(Path.Combine(_outDir, "teia_z0_dentro.png"), 1600, 900, 20f, 10f, 4f, false);
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        /// <summary>Modo estrela: uma estrela como o Sol e uma de 20 massas solares, fotos em cada fase.</summary>
        static void StarTest()
        {
            var go = new GameObject("Teste estrela");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                foreach (int mi in new[] { 1, 5 })
                {
                    app.StarMassIdx = mi; app.StarMetalIdx = 3; app.StarRotIdx = 2; app.Seed = 7;
                    app.LoadScenario(GravityApp.Scenario.StarLife);
                    var m = app.TestStar.Model;
                    string tag = mi == 1 ? "sol" : "massiva";
                    Log($"estrela {tag}: M={m.StarMass} Msol, colapso {m.TCollapse:0} anos, disco {m.DiskRadius:0} UA, linha de neve {m.SnowLine:0.0} UA, vida {m.TMainSeq:0.##e+0} anos, embriões {m.Planets.Count}");
                    var times = new List<(string, double)>
                    {
                        ("1_colapso", m.TCollapse * 0.4f), ("2_disco", m.TCollapse * 1.2f), ("3_planetas", m.TCollapse + 3e6f),
                        ("4_sistema", Mathf.Min(2e8f, m.TMainSeq * 0.5f)), ("5_gigante", m.TMainSeq * 1.07f), ("6_morte", (double)m.TDeath + 0.05), ("6b_morte", (double)m.TDeath + 0.6), ("7_depois", (double)m.TDeath + (m.Supernova ? 30.0 : 3000.0)),
                        ("8_remanescente", (double)m.TDeath + (m.Supernova ? 400.0 : 30000.0)),
                    };
                    foreach (var (name, t) in times)
                    {
                        if (t < app.TestStar.Time) continue;
                        app.TestStarTo(t);
                        app.TestRender(Path.Combine(_outDir, $"estrela_{tag}_{name}.png"), 1400, 800, 20f, name.StartsWith("4") ? 55f : 25f, 2.2f, name == "4_sistema" || name == "6_morte");
                        int alive = 0; foreach (var pl in m.Planets) if (pl.Alive && pl.Mass > 0.05f * StarModel.EarthMass) alive++;
                        Log($"estrela {tag} {name} t={t:0.##e+0}: {m.Phase((float)t)}, planetas {alive}");
                    }
                }
            }
            finally
            {
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static void BHDiag()
        {
            using var sim = GravityApp.BuildScenario(GravityApp.Scenario.Isolated, 32768, 0.5f);
            sim.Gas.Cooling = false; sim.Gas.StarFormation = false; sim.BlackHoleFeedback = false;
            var p = new Vector4[sim.Count]; var v = new Vector4[sim.Count]; var s = new Vector4[sim.NGas]; var st = new Vector4[1];
            for (int t = 0; t <= 40; t += 5)
            {
                AdvanceTo(sim, t);
                sim.Read(p, v); sim.GasState.GetData(s); sim.BHState.GetData(st);
                var bh = p[sim.BHStart]; var bv = v[sim.BHStart];
                int iu = 0, iv = 0; float um = 0, vm = 0, mmin = 1e9f;
                for (int i = 0; i < sim.NGas; i++)
                {
                    if (s[i].x > um) { um = s[i].x; iu = i; }
                    float sp = ((Vector3)v[i]).magnitude; if (sp > vm) { vm = sp; iv = i; }
                    mmin = Mathf.Min(mmin, p[i].w);
                }
                Log($"bhdiag t={t}: BH m={bh.w:0.00000} v=({bv.x:0.000},{bv.y:0.000},{bv.z:0.000}) w={bv.w:0.000} estado=({st[0].x:0.0e+0},{st[0].y:0.000},{st[0].z:0.0e+0},{st[0].w:0.0e+0}) | u max {um:0.0e+0} no gás {iu} a {((Vector3)p[iu] - (Vector3)bh).magnitude:0.00} kly, m={p[iu].w:0.0e+0} | v max {vm:0.00} no {iv} a {((Vector3)p[iv] - (Vector3)bh).magnitude:0.00} | m mín {mmin:0.0e+0}");
            }
        }

        static void DustPhotos()
        {
            var go = new GameObject("Teste poeira");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Isolated);
                app.TestAdvanceTo(300);
                Sync(app.Sim);
                app.TestDust = true;
                app.TestRender(Path.Combine(_outDir, "poeira_lado_com.png"), 1600, 900, 0f, 2f, 1.1f, false);
                app.TestDust = false;
                app.TestRender(Path.Combine(_outDir, "poeira_lado_sem.png"), 1600, 900, 0f, 2f, 1.1f, false);
                app.TestDust = true;
                app.TestLayer = Layer.Metallicity;
                app.TestRender(Path.Combine(_outDir, "camada_metalicidade.png"), 1600, 900, 0f, 60f, 1.1f, true);
                app.TestLayer = Layer.Normal;
                Log("fotos: poeira_lado_com/sem.png, camada_metalicidade.png");
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static void Collision()
        {
            var go = new GameObject("Teste Gravity");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                Loc.Lang = Loc.Pt;
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Collision);
                if (app.Sim == null) throw new Exception("simulação não iniciou");
                bool onlyPrim = (Environment.GetEnvironmentVariable("GRAVITY_TEST_ONLY") ?? "").Contains("prim");
                if (!onlyPrim) foreach (int t in new[] { 0, 300, 600, 900, 1200 })
                {
                    app.TestAdvanceTo(t);
                    Sync(app.Sim);
                    string f = Path.Combine(_outDir, $"colisao_{t:0000}Myr.png");
                    app.TestRender(f, 1600, 900, 0f, 35f, 1.7f, t == 0 || t == 600);
                    Log($"foto: {f}");
                }
                // camadas, aos 1200 milhões de anos
                if (!onlyPrim) foreach (var l in new[] { Layer.VisibleDensity, Layer.DarkDensity, Layer.Speed, Layer.Temperature })
                {
                    app.TestLayer = l;
                    app.TestRender(Path.Combine(_outDir, $"camada_{l}.png"), 1600, 900, 0f, 35f, 1.7f, true);
                }
                if (!onlyPrim) { app.TestLayer = Layer.TotalDensity; app.TestLogScale = false; }
                app.TestRender(Path.Combine(_outDir, "camada_TotalDensity_linear.png"), 1600, 900, 0f, 35f, 1.7f, true);
                app.TestLogScale = true; app.TestLayer = Layer.Normal;
                Loc.Lang = Loc.En;
                app.TestRender(Path.Combine(_outDir, "painel_en.png"), 1600, 900, 30f, 20f, 1.7f, true);
                Loc.Lang = Loc.Pt;

                app.LoadScenario(GravityApp.Scenario.Primordial);
                foreach (int t in new[] { 0, 250, 500, 1000 })
                {
                    app.TestAdvanceTo(t);
                    Sync(app.Sim);
                    app.TestRender(Path.Combine(_outDir, $"primordial_{t:0000}Myr.png"), 1600, 900, 0f, 30f, t == 0 ? 2.2f : 1.0f, t == 1000);
                }
                app.TestLayer = Layer.Temperature;
                app.TestRender(Path.Combine(_outDir, "primordial_1000Myr_temperatura.png"), 1600, 900, 0f, 30f, 1.0f, true);
                app.TestLayer = Layer.Normal;
                app.TestRender(Path.Combine(_outDir, "primordial_1000Myr_de_cima.png"), 1600, 900, 0f, 85f, 1.2f, false);
                Log("fotos: camadas e nuvem primordial (0, 250, 500, 1000 milhões de anos)");
            }
            finally
            {
                app?.Sim?.Dispose();
                foreach (var cam in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) UnityEngine.Object.DestroyImmediate(cam.transform.root.gameObject);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
