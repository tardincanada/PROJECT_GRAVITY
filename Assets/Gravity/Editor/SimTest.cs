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
    /// Teste da gravidade na GPU, sem abrir o jogo:
    ///  1) tempo por passo com 32, 64 e 128 mil corpos;
    ///  2) galáxia isolada por 500 milhões de anos: energia conservada, disco estável (raio, espessura, rotação);
    ///  3) colisão de duas galáxias por 1,5 bilhão de anos, com fotos da vista do monitor (e do painel).
    /// Uso: Unity.exe -batchmode -projectPath ... -executeMethod Gravity.SimTest.Run -logFile simtest.txt
    /// (sem -nographics: precisa da placa de vídeo). Saída em GRAVITY_TEST_OUT (padrão: TestOutput no projeto).
    /// </summary>
    public static class SimTest
    {
        static readonly StringBuilder Report = new StringBuilder();

        static void Log(string s) { Debug.Log("[SimTest] " + s); Report.AppendLine(s); }

        [MenuItem("Gravity/Teste da simulação")]
        public static void Run()
        {
            int code = 0;
            string outDir = Environment.GetEnvironmentVariable("GRAVITY_TEST_OUT");
            if (string.IsNullOrEmpty(outDir)) outDir = Path.Combine(Directory.GetCurrentDirectory(), "TestOutput");
            Directory.CreateDirectory(outDir);
            string only = Environment.GetEnvironmentVariable("GRAVITY_TEST_ONLY") ?? "";
            try
            {
                Log($"GPU: {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), compute: {SystemInfo.supportsComputeShaders}");
                if (only.Contains("diag")) Diag();
                if (only == "" || only.Contains("bench")) Benchmark();
                if (only == "" || only.Contains("iso")) { if (!Isolated()) code = 1; }
                if (only == "" || only.Contains("col")) Collision(outDir);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Log("ERRO: " + e);
                code = 1;
            }
            File.WriteAllText(Path.Combine(outDir, "simtest_resultado.txt"), Report.ToString());
            Log(code == 0 ? "RESULTADO: OK" : "RESULTADO: FALHOU");
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        static NBodySim MakeIsolated(int n, float soft)
        {
            var pos = new List<Vector4>(n); var vel = new List<Vector4>(n);
            GalaxyBuilder.Add(GalaxySpec.MilkyWayLike(n, 11), pos, vel);
            return new NBodySim(pos, vel, soft);
        }

        static void Sync(NBodySim sim) { var one = new Vector4[1]; sim.Pos.GetData(one, 0, 0, 1); }

        /// <summary>Compara a aceleração da GPU com a soma direta na CPU para alguns corpos.</summary>
        static void Diag()
        {
            using var sim = MakeIsolated(8192, 0.5f);
            void Check(string when)
            {
                var p = new Vector4[sim.Count]; var a = new Vector4[sim.Count];
                sim.Pos.GetData(p); sim.Acc.GetData(a);
                for (int s = 0; s < 3; s++)
                {
                    int i = s * 2999;
                    double ax = 0, ay = 0, az = 0;
                    for (int j = 0; j < sim.Count; j++)
                    {
                        double dx = p[j].x - p[i].x, dy = p[j].y - p[i].y, dz = p[j].z - p[i].z;
                        double r2 = dx * dx + dy * dy + dz * dz + 0.25, inv = 1 / Math.Sqrt(r2);
                        double f = p[j].w * inv * inv * inv * Units.G;
                        ax += dx * f; ay += dy * f; az += dz * f;
                    }
                    Log($"diag {when} i={i}: GPU a=({a[i].x:0.0000},{a[i].y:0.0000},{a[i].z:0.0000}) CPU a=({ax:0.0000},{ay:0.0000},{az:0.0000})");
                }
            }
            Check("inicio");
            sim.Step(GravityApp.Dt, 1); Check("1 passo");
            sim.Energy(out _, out _); sim.Step(GravityApp.Dt, 1); Check("depois da energia");
        }

        static void Benchmark()
        {
            foreach (int n in GravityApp.PrecisionBodies)
            {
                using var sim = MakeIsolated(n, 0.5f);
                sim.Step(GravityApp.Dt, 2); Sync(sim);
                int steps = n >= 131072 ? 10 : 30;
                var sw = Stopwatch.StartNew();
                sim.Step(GravityApp.Dt, steps); Sync(sim);
                double ms = sw.Elapsed.TotalMilliseconds / steps;
                double inter = (double)sim.Count * sim.Count / (ms * 1e-3);
                Log($"bench N={n}: {ms:0.00} ms por passo, {inter / 1e9:0.0} bilhões de interações/s");
            }
        }

        struct DiskStats { public double MedianR, MedianAbsZ, VPhiMid, Count; }

        static DiskStats Disk(NBodySim sim)
        {
            var p = new Vector4[sim.Count]; var v = new Vector4[sim.Count];
            sim.Read(p, v);
            // centro: média das estrelas do bojo
            Vector3 c = Vector3.zero; Vector3 cv = Vector3.zero; int nb = 0;
            for (int i = 0; i < sim.Active; i++)
                if (Mathf.FloorToInt(v[i].w) == BodyType.Bulge) { c += (Vector3)p[i]; cv += (Vector3)v[i]; nb++; }
            if (nb > 0) { c /= nb; cv /= nb; }
            var rs = new List<double>(); var zs = new List<double>();
            double vs = 0; int nv = 0;
            for (int i = 0; i < sim.Active; i++)
            {
                if (Mathf.FloorToInt(v[i].w) != BodyType.Disk) continue;
                var d = (Vector3)p[i] - c; var dv = (Vector3)v[i] - cv;
                double R = Math.Sqrt(d.x * d.x + d.z * d.z);
                rs.Add(R); zs.Add(Math.Abs(d.y));
                if (R > 15 && R < 25)
                {
                    // componente tangencial no sentido de +y: (z, 0, -x)/R
                    vs += (dv.x * d.z - dv.z * d.x) / R; nv++;
                }
            }
            rs.Sort(); zs.Sort();
            return new DiskStats { MedianR = rs[rs.Count / 2], MedianAbsZ = zs[zs.Count / 2], VPhiMid = nv > 0 ? vs / nv : 0, Count = rs.Count };
        }

        static bool Isolated()
        {
            using var sim = MakeIsolated(65536, 0.5f);
            sim.Energy(out double k0, out double w0);
            var d0 = Disk(sim);
            Log($"isolada t=0: K={k0:0.000} W={w0:0.000} 2K/|W|={2 * k0 / -w0:0.000} | disco: R mediano {d0.MedianR:0.0} kly, |z| mediano {d0.MedianAbsZ:0.00} kly, v_phi(15-25 kly) {d0.VPhiMid * Units.KmPerSecond:0} km/s");
            bool ok = true;
            var sw = Stopwatch.StartNew();
            for (int block = 1; block <= 5; block++)
            {
                sim.Step(GravityApp.Dt, 200);   // 100 milhões de anos
                sim.Energy(out double k, out double w);
                var d = Disk(sim);
                double dE = ((k + w) - (k0 + w0)) / Math.Abs(k0 + w0);
                Log($"isolada t={sim.TimeMyr:0} Myr: dE/E={dE * 100:0.000}% 2K/|W|={2 * k / -w:0.000} | R mediano {d.MedianR:0.0} kly, |z| mediano {d.MedianAbsZ:0.00} kly, v_phi {d.VPhiMid * Units.KmPerSecond:0} km/s");
                if (block == 5)
                {
                    if (Math.Abs(dE) > 0.01) { Log("FALHA: energia variou mais de 1%"); ok = false; }
                    if (Math.Abs(d.MedianR / d0.MedianR - 1) > 0.15) { Log("FALHA: raio do disco mudou mais de 15%"); ok = false; }
                    if (d.MedianAbsZ > d0.MedianAbsZ * 2.5) { Log("FALHA: disco engrossou mais de 2,5 vezes"); ok = false; }
                    if (d.VPhiMid < d0.VPhiMid * 0.8) { Log("FALHA: rotação do disco caiu mais de 20%"); ok = false; }
                }
            }
            Log($"isolada: 1000 passos em {sw.Elapsed.TotalSeconds:0.0} s (com leituras)");
            return ok;
        }

        static void Collision(string outDir)
        {
            var go = new GameObject("Teste Gravity");
            GravityApp app = null;
            try
            {
                app = go.AddComponent<GravityApp>();
                app.Init();
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Collision);
                if (app.Sim == null) throw new Exception("simulação não iniciou");
                Loc.Lang = Loc.Pt;
                int[] shots = { 0, 300, 600, 900, 1200, 1500 };
                int done = 0;
                foreach (int t in shots)
                {
                    int target = Mathf.RoundToInt(t / GravityApp.Dt);
                    while (done < target) { int n = Math.Min(100, target - done); app.TestStep(n); done += n; Sync(app.Sim); }
                    string f = Path.Combine(outDir, $"colisao_{t:0000}Myr.png");
                    app.TestRender(f, 1600, 900, 0f, 35f, 1.7f, t == 0 || t == 600);
                    Log($"foto: {f}");
                }
                Loc.Lang = Loc.En;
                app.TestRender(Path.Combine(outDir, "painel_en.png"), 1600, 900, 30f, 20f, 2.4f, true);
                Loc.Lang = Loc.Pt;
                app.Precision = 1;
                app.LoadScenario(GravityApp.Scenario.Isolated);
                app.TestRender(Path.Combine(outDir, "isolada_0000Myr.png"), 1600, 900, 0f, 40f, 1.3f, false);
                app.TestStep(400); Sync(app.Sim);
                app.TestRender(Path.Combine(outDir, "isolada_0200Myr.png"), 1600, 900, 0f, 40f, 1.3f, false);
                app.TestStep(600); Sync(app.Sim);
                app.TestRender(Path.Combine(outDir, "isolada_0500Myr.png"), 1600, 900, 0f, 40f, 1.3f, false);
                Log("fotos da galáxia isolada: isolada_0000/0200/0500Myr.png");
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
