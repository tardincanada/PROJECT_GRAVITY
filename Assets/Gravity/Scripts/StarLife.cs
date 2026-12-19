using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Nascimento e morte de uma estrela (modelo semianalítico; unidades: UA, anos, massas solares; G = 4π²).
    ///  1. Colapso da nuvem girando, de dentro para fora (cada parcela cai em queda livre e pousa no disco no raio
    ///     centrífugo r_c = j²/GM, como no modelo de Ulrich); metade da massa vira a estrela.
    ///  2. Disco de gás e poeira (poeira = 1% × metalicidade; gelos além da linha de neve, T = 170 K).
    ///  3. Planetas: embriões espaçados por 10 raios de Hill crescem até a massa de isolamento (Kokubo & Ida) no tempo
    ///     de crescimento; núcleos acima de 10 massas terrestres capturam gás enquanto o disco existe (gigantes gasosos);
    ///     depois que o gás some, colisões gigantes juntam embriões próximos demais.
    ///  4. Sequência principal: L ∝ M^3,5, R ∝ M^0,8, vida ≈ 10 bilhões de anos × M^-2,5.
    ///  5. Morte: abaixo de 8 Msol, gigante vermelha (engole planetas próximos), nebulosa planetária e anã branca;
    ///     acima, supergigante e supernova (clarão, casca de ejetos em filamentos, estrela de nêutrons ou buraco negro).
    /// </summary>
    public class StarModel
    {
        public const float G = 39.478f;   // 4π² UA³ / (Msol ano²)
        public const float EarthMass = 3.003e-6f, JupiterMass = 9.546e-4f;

        // parâmetros
        public float CloudMass, Metallicity, Rotation; public int Seed;
        // derivados
        public float StarMass, DiskMass, CloudRadius, Omega, DiskRadius, SnowLine, TDisk, TCollapse, TMainSeq, TDeath, Luminosity, Radius, Teff;
        public bool Supernova, LeavesBlackHole;
        public float RemnantMass, GiantRadius;

        public class Planet
        {
            public float A, E, Inc, Node, Peri, Phase, Mass, IsoMass, GrowTime, Core;
            public bool Giant, Alive = true, Icy, Ejected;
            public float EngulfTime = -1f, EjectSpeed;
            public Vector3 EjectDir;
            public string Kind(float t) => Mass >= 50 * EarthMass ? "gasoso" : Mass >= 10 * EarthMass ? (Icy ? "gelo" : "super") : Mass >= 2 * EarthMass ? "super" : "rochoso";
        }
        public readonly List<Planet> Planets = new List<Planet>();

        public StarModel(float cloudMass, float metallicity, float rotation, int seed)
        {
            CloudMass = cloudMass; Metallicity = metallicity; Rotation = rotation; Seed = seed;
            var rnd = new System.Random(seed * 7919 + 17);
            StarMass = 0.5f * cloudMass;
            DiskMass = 0.1f * StarMass;
            CloudRadius = 5000f * Mathf.Sqrt(cloudMass);
            // β = energia de rotação / energia gravitacional ≈ Ω² R³ / (3 G M)
            Omega = Mathf.Sqrt(3f * rotation * G * cloudMass / Mathf.Pow(CloudRadius, 3));
            DiskRadius = Mathf.Min(3f * rotation * CloudRadius, 2000f);
            TCollapse = 1.6f * FreeFall(CloudRadius) / Mathf.Sqrt(Mathf.Max(cloudMass, 0.1f));
            float m = StarMass;
            Luminosity = m > 0.43f ? Mathf.Pow(m, 3.5f) : 0.23f * Mathf.Pow(m, 2.3f);
            if (m > 20f) Luminosity = 32000f * m;   // estrelas muito massivas: perto do limite de Eddington
            Radius = Mathf.Pow(m, 0.8f);
            Teff = 5778f * Mathf.Pow(Luminosity / (Radius * Radius), 0.25f);
            SnowLine = 2.7f * Mathf.Sqrt(Luminosity);
            TDisk = 5e6f * Mathf.Pow(m, -0.5f);
            TMainSeq = 1e10f * Mathf.Pow(m, -2.5f);
            TDeath = TMainSeq * 1.1f;
            Supernova = m >= 8f;
            LeavesBlackHole = m >= 25f;
            RemnantMass = Supernova ? (LeavesBlackHole ? 0.3f * m : 1.4f) : 0.08f * m + 0.47f;
            GiantRadius = Supernova ? 5f * Mathf.Sqrt(m / 10f) : 1.0f * Mathf.Sqrt(m);
            BuildPlanets(rnd);
        }

        public static float FreeFall(float r) => 0.785f * Mathf.Sqrt(r * r * r / (2f * G * 1f));

        /// <summary>Densidade de superfície dos sólidos (g/cm²) no raio a (UA): MMSN escalada por metalicidade e massa do disco.</summary>
        float SigmaSolid(float a)
        {
            // disco de 10% da estrela ≈ 3 vezes a nebulosa solar mínima nos sólidos (o resto do gás é perdido ou ejetado)
            float s = 7f * Mathf.Pow(a, -1.5f) * Metallicity * 3f * (DiskMass / (0.1f * Mathf.Max(StarMass, 0.1f))) * Mathf.Clamp(StarMass, 0.3f, 3f);
            return a > SnowLine ? s * 4.2f : s;
        }

        void BuildPlanets(System.Random rnd)
        {
            Planets.Clear();
            if (Metallicity <= 0.01f) return;   // sem metais não há poeira: nenhum planeta (só a estrela e o gás)
            float a = 0.3f * Mathf.Sqrt(Mathf.Max(0.3f, StarMass));
            float aMax = Mathf.Min(DiskRadius * 0.6f, 60f * Mathf.Sqrt(StarMass));
            while (a < aMax && Planets.Count < 40)
            {
                float sig = SigmaSolid(a);
                // massa de isolamento (Kokubo & Ida): 0,16 M⊕ (b/10)^1,5 (Σ/10)^1,5 a³ M*^-0,5, com b = 10 raios de Hill
                float iso = 0.16f * Mathf.Pow(sig / 10f, 1.5f) * Mathf.Pow(a, 3f) / Mathf.Sqrt(StarMass) * EarthMass;
                iso = Mathf.Max(iso, 1e-4f * EarthMass);
                float grow = 2e4f * Mathf.Pow(a, 2.7f) * Mathf.Pow(Mathf.Max(sig, 0.01f) / 10f, -0.6f) * Mathf.Pow(StarMass, -1f / 6f);
                var p = new Planet
                {
                    A = a, E = 0.01f + 0.03f * (float)rnd.NextDouble(), Inc = 0.02f * (float)rnd.NextDouble(),
                    Node = (float)rnd.NextDouble() * 6.283f, Peri = (float)rnd.NextDouble() * 6.283f, Phase = (float)rnd.NextDouble() * 6.283f,
                    IsoMass = iso, GrowTime = grow, Icy = a > SnowLine,
                };
                Planets.Add(p);
                float rh = a * Mathf.Pow(2f * iso / (3f * StarMass), 1f / 3f);
                a += Mathf.Max(10f * rh, 0.03f * a) * (0.85f + 0.3f * (float)rnd.NextDouble());
            }
        }

        // ---------- evolução no tempo (t em anos desde o começo do colapso) ----------

        float _evolvedTo = -1f;

        /// <summary>Avança o crescimento e as colisões dos planetas até t (só para frente; recomeçar recria o modelo).</summary>
        public void Evolve(float t, System.Random rnd)
        {
            if (t <= _evolvedTo) return;
            _evolvedTo = t;
            float tf = Mathf.Max(0f, t - TCollapse);   // os planetas começam a crescer quando o disco já existe
            foreach (var p in Planets)
            {
                if (!p.Alive || p.Giant) continue;
                p.Core = p.IsoMass * (1f - Mathf.Exp(-tf / p.GrowTime));
                p.Mass = p.Core;
                // gigante gasoso: núcleo de 10 M⊕ antes de o gás acabar → captura gás rapidamente
                if (p.Icy && p.Core >= 10f * EarthMass && tf < TDisk)
                {
                    p.Giant = true;
                    float gasAvail = DiskMass * 0.3f * Mathf.Exp(-tf / TDisk);
                    p.Mass = Mathf.Clamp(gasAvail * 0.5f, 0.1f * JupiterMass, 5f * JupiterMass * Mathf.Sqrt(StarMass));
                }
            }
            // colisões gigantes depois que o gás some: vizinhos mais perto que 8 raios de Hill mútuos se juntam
            if (tf > TDisk)
            {
                bool merged = true;
                int guard = 0;
                while (merged && guard++ < 200)
                {
                    merged = false;
                    for (int i = 0; i + 1 < Planets.Count; i++)
                    {
                        var p = Planets[i];
                        if (!p.Alive) continue;
                        int j = i + 1;
                        while (j < Planets.Count && !Planets[j].Alive) j++;
                        if (j >= Planets.Count) break;
                        var q = Planets[j];
                        float rh = 0.5f * (p.A + q.A) * Mathf.Pow((p.Mass + q.Mass) / (3f * StarMass), 1f / 3f);
                        float need = (p.Giant || q.Giant ? 7f : 16f) * rh;   // sistemas estáveis depois das colisões gigantes: ~15 a 20 raios de Hill mútuos (gigantes, ~7)
                        // o caos leva tempo: quanto maior o tempo desde o fim do gás, maior a distância que já foi "limpa"
                        float ready = Mathf.Clamp01(Mathf.Log10(1f + (tf - TDisk) / 1e6f) / 2f);
                        if (q.A - p.A < need * ready)
                        {
                            var big = p.Mass >= q.Mass ? p : q; var small = big == p ? q : p;
                            big.A = (p.A * p.Mass + q.A * q.Mass) / (p.Mass + q.Mass);
                            big.Mass += small.Mass; big.IsoMass = big.Mass; big.GrowTime = 1f;
                            big.E = Mathf.Min(0.3f, big.E + 0.02f * (float)rnd.NextDouble());
                            small.Alive = false;
                            merged = true;
                        }
                    }
                }
            }
            // morte da estrela
            if (t >= TMainSeq)
            {
                float rg = RadiusAt(t);
                foreach (var p in Planets)
                    if (p.Alive && p.EngulfTime < 0 && p.A * (1 - p.E) < rg) { p.EngulfTime = t; p.Alive = false; }
                if (t >= TDeath)
                {
                    float frac = RemnantMass / StarMass;
                    foreach (var p in Planets)
                    {
                        if (!p.Alive || p.Ejected) continue;
                        if (frac < 0.5f)
                        {
                            // perdeu mais da metade da massa de uma vez (supernova): o planeta escapa em linha reta
                            p.Ejected = true;
                            p.EjectSpeed = 2f * Mathf.PI * Mathf.Sqrt(StarMass / p.A);
                            p.EjectDir = UnityEngine.Random.onUnitSphere;
                        }
                        else if (p.A < 1e4f) p.A = p.A / frac * (p.EngulfTime < 0 ? 1f : 1f);   // perda lenta de massa: a órbita abre (a ∝ 1/M)
                    }
                    _deathDone = true;
                }
            }
        }
        bool _deathDone;

        /// <summary>Raio da estrela (UA) no tempo t.</summary>
        public float RadiusAt(float t)
        {
            const float rsunAU = 0.00465f;
            if (t < TCollapse) return Mathf.Lerp(3f, 1f, Mathf.Clamp01(t / TCollapse)) * Radius * rsunAU * 2f;   // protoestrela inchada
            if (t < TMainSeq) return Radius * rsunAU * (1f + 0.4f * (t - TCollapse) / TMainSeq);
            if (t < TDeath) return Mathf.Lerp(Radius * rsunAU * 1.4f, GiantRadius, Mathf.SmoothStep(0, 1, (t - TMainSeq) / (TDeath - TMainSeq)));
            return Supernova ? (LeavesBlackHole ? 2e-8f : 1e-7f) : 0.00009f;   // anã branca do tamanho da Terra; estrela de nêutrons de 15 km
        }

        public float TeffAt(float t)
        {
            if (t < TCollapse) return 3500f;
            if (t < TMainSeq) return Teff;
            if (t < TDeath) return Mathf.Lerp(Teff, Supernova ? 3500f : 3200f, Mathf.SmoothStep(0, 1, (t - TMainSeq) / (TDeath - TMainSeq)));
            if (Supernova) return LeavesBlackHole ? 0f : 1e6f;
            return Mathf.Lerp(100000f, 8000f, Mathf.Clamp01((t - TDeath) / 1e9f));   // anã branca esfriando
        }

        public float MassAt(float t)
        {
            if (t < TCollapse) return StarMass * Mathf.Clamp01(Mathf.Pow(t / TCollapse, 1.5f));
            if (t < TDeath) return StarMass;
            return RemnantMass;
        }

        public string Phase(float t)
        {
            if (t < TCollapse * 0.6f) return Loc.T("Nuvem em colapso", "Collapsing cloud");
            if (t < TCollapse) return Loc.T("Protoestrela e disco", "Protostar and disk");
            if (t < TCollapse + TDisk) return Loc.T("Disco de gás e poeira: planetas crescendo", "Gas and dust disk: planets growing");
            if (t < TCollapse + 1e8f && t < TMainSeq) return Loc.T("Colisões gigantes entre planetas", "Giant impacts between planets");
            if (t < TMainSeq) return Loc.T("Sequência principal", "Main sequence");
            if (t < TDeath) return Supernova ? Loc.T("Supergigante vermelha", "Red supergiant") : Loc.T("Gigante vermelha", "Red giant");
            if (Supernova) return t < TDeath + 2000f ? Loc.T("Supernova!", "Supernova!") : (LeavesBlackHole ? Loc.T("Remanescente: buraco negro", "Remnant: black hole") : Loc.T("Remanescente: estrela de nêutrons", "Remnant: neutron star"));
            return t < TDeath + 50000f ? Loc.T("Nebulosa planetária", "Planetary nebula") : Loc.T("Anã branca", "White dwarf");
        }

        /// <summary>Escala de tempo da fase atual (anos), para o ritmo automático (tempo em escala logarítmica).</summary>
        public float Timescale(double td)
        {
            float t = (float)td;
            if (t < TCollapse) return Mathf.Max(t, 2000f);
            if (t < TMainSeq * 0.95f) return Mathf.Max(t, 1e4f);
            if (t < TDeath) return Mathf.Max((TDeath - TMainSeq) * 0.15f, 100f);
            float s = (float)(td - TDeath);
            return Supernova ? Mathf.Clamp(s * 1.5f, 0.02f, 3000f) : Mathf.Clamp(s * 1.5f, 50f, 1e8f);
        }
    }

    /// <summary>Desenho do modo estrela: parcelas de gás, poeira e ejetos (GPU, órbitas de Kepler no shader) e planetas.</summary>
    public class StarLifeView : MonoBehaviour
    {
        public StarModel Model;
        public double Time;         // anos desde o começo (double: em bilhões de anos um float não enxerga dias)
        public float OrbitClock;    // relógio das órbitas (anos a 1 UA), separado do tempo da história: as órbitas giram suaves
        public float Exposure = 1f;
        Material _mat, _planetMat;
        Mesh _mesh, _planetMesh;
        ComputeBuffer _a, _b, _planets;
        int _n;
        Transform _universe;
        System.Random _rnd;
        readonly Vector4[] _planetData = new Vector4[128];

        public void Init(Transform universe)
        {
            _universe = universe;
            _mat = new Material(Shader.Find("Gravity/StarLife"));
            gameObject.AddComponent<MeshFilter>();
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _planets = new ComputeBuffer(128, 16);
            // órbitas (linhas finas) e rótulos de texto
            var og = new GameObject("Órbitas");
            og.transform.SetParent(transform, false);
            _orbitMesh = new Mesh { name = "Órbitas" };
            _orbitMesh.MarkDynamic();
            og.AddComponent<MeshFilter>().sharedMesh = _orbitMesh;
            og.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Gravity/Unlit"));
            try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
        }

        Mesh _orbitMesh;
        Font _font;
        readonly List<TextMesh> _labels = new List<TextMesh>();
        readonly List<Vector3> _ov = new List<Vector3>();
        readonly List<Color> _oc = new List<Color>();
        readonly List<int> _oi = new List<int>();

        TextMesh Label(int i)
        {
            while (_labels.Count <= i)
            {
                var go = new GameObject("Rótulo");
                go.transform.SetParent(transform, false);
                var tm = go.AddComponent<TextMesh>();
                tm.font = _font; tm.fontSize = 48; tm.anchor = TextAnchor.LowerLeft; tm.characterSize = 0.1f;
                if (_font != null) go.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
                _labels.Add(tm);
            }
            return _labels[i];
        }

        /// <summary>Rótulo que acompanha o objeto, virado para o olho, do mesmo tamanho aparente a qualquer distância.</summary>
        readonly List<Vector3> _placed = new List<Vector3>();

        bool PlaceLabel(int i, Vector3 localPos, string text, Color color, Camera cam)
        {
            // sem amontoar: pula o rótulo se outro já está quase na mesma direção do olho
            var dir = (transform.TransformPoint(localPos) - cam.transform.position).normalized;
            foreach (var q in _placed) if (Vector3.Dot(q, dir) > 0.99992f) return false;
            _placed.Add(dir);
            var tm = Label(i);
            tm.gameObject.SetActive(true);
            if (tm.text != text) tm.text = text;
            tm.color = color;
            var wp = transform.TransformPoint(localPos);
            float d = Vector3.Distance(wp, cam.transform.position);
            tm.transform.position = wp + cam.transform.right * d * 0.012f + cam.transform.up * d * 0.006f;
            tm.transform.rotation = cam.transform.rotation;
            float s = d * 0.011f / Mathf.Max(transform.lossyScale.x, 1e-12f);
            tm.transform.localScale = Vector3.one * s;
            return true;
        }

        public static string Letter(int i) => i < 25 ? ((char)('b' + i)).ToString() : (i + 1).ToString();

        string KindName(StarModel.Planet p)
        {
            float me = p.Mass / StarModel.EarthMass;
            if (p.Mass >= 50 * StarModel.EarthMass) return Loc.T("gigante gasoso", "gas giant");
            if (p.Icy && me >= 10) return Loc.T("gigante de gelo", "ice giant");
            return me >= 2 ? Loc.T("super-Terra", "super-Earth") : Loc.T("rochoso", "rocky");
        }

        void UpdateOrbitsAndLabels(StarModel m, float T, float mNow, List<(StarModel.Planet, Vector3)> shown)
        {
            var cam = Camera.main;
            // órbitas: refeitas de vez em quando (mudam quando planetas se juntam ou a estrela perde massa)
            {
                var v = _ov; var c = _oc; var idx = _oi;
                v.Clear(); c.Clear(); idx.Clear();
                foreach (var (p, _) in shown)
                {
                    if (p.Ejected) continue;
                    int start = v.Count;
                    const int seg = 96;
                    var col = IsHabitable(m, p.A) ? new Color(0.3f, 0.8f, 0.45f) : new Color(0.42f, 0.45f, 0.55f);
                    for (int s = 0; s < seg; s++)
                    {
                        v.Add(Kepler(p, s * 6.2832f / seg, true));
                        c.Add(col);
                        idx.Add(start + s); idx.Add(start + (s + 1) % seg);
                    }
                }
                _orbitMesh.Clear();
                _orbitMesh.SetVertices(v); _orbitMesh.SetColors(c); _orbitMesh.SetIndices(idx, MeshTopology.Lines, 0);
                _orbitMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e7f);
            }
            if (cam == null) return;
            int li = 0;
            _placed.Clear();
            string starName = m.Phase(T);
            if (T < m.TCollapse * 0.6f) starName = Loc.T("Protoestrela", "Protostar");
            else if (T < m.TDeath) starName = T >= m.TMainSeq ? (m.Supernova ? Loc.T("Supergigante", "Supergiant") : Loc.T("Gigante vermelha", "Red giant")) : Loc.T("Estrela", "Star");
            else starName = m.Supernova ? (m.LeavesBlackHole ? Loc.T("Buraco negro", "Black hole") : Loc.T("Pulsar", "Pulsar")) : Loc.T("Anã branca", "White dwarf");
            if (PlaceLabel(li, Vector3.zero, starName, new Color(1f, 0.9f, 0.6f), cam)) li++;
            int n = 0;
            foreach (var (p, pos) in shown)
            {
                if (li >= 40) break;
                string t = Letter(n++) + " · " + KindName(p);
                if (IsHabitable(m, p.A) && !p.Ejected) t += Loc.T(" · zona habitável", " · habitable zone");
                if (PlaceLabel(li, pos, t, IsHabitable(m, p.A) ? new Color(0.5f, 1f, 0.6f) : new Color(0.8f, 0.82f, 0.88f), cam)) li++;
            }
            for (; li < _labels.Count; li++) _labels[li].gameObject.SetActive(false);
        }

        /// <summary>Cria a nuvem: parcelas com posição inicial, tempo de pouso e raio de pouso; poeira; ejetos.</summary>
        public void Build(StarModel m, int parcels)
        {
            Model = m; Time = 0f; OrbitClock = 0f;
            _rnd = new System.Random(m.Seed * 31 + 5);
            var rnd = new System.Random(m.Seed * 7 + 3);
            _n = parcels;
            var a = new Vector4[_n]; var b = new Vector4[_n];
            float rc = Mathf.Max(m.DiskRadius, 1f);
            for (int i = 0; i < _n; i++)
            {
                float u = (float)rnd.NextDouble();
                int kind;   // 0 gás, 1 poeira, 2 ejeto (morte)
                if (u < 0.6f) kind = 0; else if (u < 0.85f) kind = 1; else kind = 2;
                // posição inicial na nuvem (densidade ∝ 1/r²: raio uniforme)
                float r0 = m.CloudRadius * Mathf.Pow((float)rnd.NextDouble(), 1f) * 0.98f + 20f;
                float cz = (float)rnd.NextDouble() * 2 - 1, ph = (float)rnd.NextDouble() * 6.2832f;
                float sinT = Mathf.Sqrt(1 - cz * cz);
                // pouso: raio centrífugo r_c = j²/GM com j = Ω r0² sen²θ (no máximo o raio do disco); tempo de queda livre
                float j = m.Omega * r0 * r0 * sinT * sinT;
                float rland = j * j / (StarModel.G * m.StarMass);
                if (rland > rc) rland = rc * (0.55f + 0.45f * (float)rnd.NextDouble());   // borda do disco espalhada
                rland = Mathf.Max(rland, 0.05f);
                float tland = 1.6f * StarModel.FreeFall(r0) / Mathf.Sqrt(Mathf.Max(m.CloudMass, 0.1f));
                if (kind == 2)
                {
                    // ejetos: direção e velocidade (supernova: 3 a 15 mil km/s; nebulosa: 15 a 40 km/s), com grumos
                    float v = m.Supernova ? (600f + 2600f * (float)rnd.NextDouble()) : (3f + 5f * (float)rnd.NextDouble());   // UA/ano
                    a[i] = new Vector4(cz, ph, v, (float)rnd.NextDouble());
                    b[i] = new Vector4(0, 0, 0, 2f + 0.999f * (float)rnd.NextDouble());
                    continue;
                }
                a[i] = new Vector4(r0, cz, ph, rland);
                b[i] = new Vector4(tland, (float)rnd.NextDouble() * 0.1f, (float)rnd.NextDouble(), kind + 0.999f * (float)rnd.NextDouble());
            }
            _a?.Release(); _b?.Release();
            _a = new ComputeBuffer(_n, 16); _a.SetData(a);
            _b = new ComputeBuffer(_n, 16); _b.SetData(b);
            if (_mesh != null) Destroy(_mesh);
            _mesh = new Mesh { name = "Parcelas", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            int total = _n + 128;   // parcelas + planetas e estrela
            _mesh.vertices = new Vector3[total * 4];
            var idx = new int[total * 6];
            for (int i = 0, v = 0, k = 0; i < total; i++, v += 4, k += 6)
            { idx[k] = v; idx[k + 1] = v + 1; idx[k + 2] = v + 2; idx[k + 3] = v; idx[k + 4] = v + 2; idx[k + 5] = v + 3; }
            _mesh.SetIndices(idx, MeshTopology.Triangles, 0, false);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e7f);
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            _mat.SetBuffer("_A", _a); _mat.SetBuffer("_B", _b); _mat.SetBuffer("_Planets", _planets);
            _mat.SetInt("_N", _n);
        }

        /// <summary>Avança o tempo (anos) e atualiza o desenho; devolve o raio da vista sugerido (UA).</summary>
        public float Step(float dtYears, float dtReal)
        {
            var m = Model;
            Time += dtYears;
            float T = (float)Time;
            OrbitClock += dtReal * 0.6f;
            m.Evolve(T, _rnd);
            // estrela + planetas no buffer pequeno: (x, y, z, raio visual) e cor/tipo
            int k = 0;
            float tStar = m.TeffAt(T);
            float rStar = m.RadiusAt(T);
            float mNow = Mathf.Max(m.MassAt(T), 0.05f);
            _planetData[k++] = new Vector4(0, 0, 0, rStar);
            _planetData[k++] = new Vector4(tStar, LuminosityAt(m, Time), 0, 0);
            var shown = new List<(StarModel.Planet, Vector3)>();
            foreach (var p in m.Planets)
            {
                if (k >= _planetData.Length - 6) break;
                Vector3 pos;
                if (p.Ejected)
                {
                    float d = p.A + p.EjectSpeed * (float)(Time - m.TDeath);
                    pos = p.EjectDir * d;
                }
                else
                {
                    if (!p.Alive || p.Mass <= 0) continue;
                    float period = Mathf.Pow(p.A, 1.5f) / Mathf.Sqrt(mNow);
                    float ang = p.Phase + 6.2832f * OrbitClock / Mathf.Max(period, 0.05f);
                    pos = Kepler(p, ang);
                }
                if (p.Mass > 0.05f * StarModel.EarthMass) shown.Add((p, pos));
                float earthR = Mathf.Pow(p.Mass / StarModel.EarthMass, p.Mass > 50 * StarModel.EarthMass ? 0.05f : 0.27f);
                if (p.Mass > 50 * StarModel.EarthMass) earthR = 11f * Mathf.Pow(p.Mass / StarModel.JupiterMass, 0.05f);
                float type = p.Mass >= 50 * StarModel.EarthMass ? 3 : (p.Icy && p.Mass >= 10 * StarModel.EarthMass ? 2 : (p.Mass < 1e-2f * StarModel.EarthMass ? 0 : 1));
                _planetData[k++] = new Vector4(pos.x, pos.y, pos.z, earthR);
                _planetData[k++] = new Vector4(type, p.Icy ? 1 : 0, IsHabitable(m, p.A) ? 1 : 0, 0);
            }
            int planetsN = k / 2;
            UpdateOrbitsAndLabels(m, T, mNow, shown);
            for (; k < _planetData.Length; k++) _planetData[k] = Vector4.zero;
            _planets.SetData(_planetData);
            _mat.SetInt("_PlanetCount", planetsN);
            _mat.SetFloat("_Time0", T);
            _mat.SetFloat("_SinceDeath", (float)(Time - m.TDeath));   // calculado em double: perto da morte importam dias
            _mat.SetFloat("_Orbit", OrbitClock);
            _mat.SetFloat("_StarMass", mNow);
            _mat.SetFloat("_TCollapse", m.TCollapse);
            _mat.SetFloat("_TDisk", m.TCollapse + m.TDisk);
            _mat.SetFloat("_TDeath", m.TDeath);
            _mat.SetFloat("_TMS", m.TMainSeq);
            _mat.SetFloat("_Supernova", m.Supernova ? 1f : 0f);
            _mat.SetFloat("_GiantR", rStar);
            _mat.SetFloat("_SnowLine", m.SnowLine);
            _mat.SetFloat("_Exposure", Exposure);
            float lhz = Luminosity(m, Mathf.Min(T, m.TMainSeq * 0.5f));
            float hz0 = 0.95f * Mathf.Sqrt(lhz), hz1 = 1.67f * Mathf.Sqrt(lhz);
            _mat.SetFloat("_HZ0", hz0); _mat.SetFloat("_HZ1", hz1);
            return ViewRadius(m, Time);
        }

        public static float LuminosityAt(StarModel m, double t)
        {
            if (t >= m.TDeath && m.Supernova)
            {
                // curva de luz: pico de ~10 bilhões de sóis em dias, depois decaimento do níquel e do cobalto radioativos
                float s = (float)(t - m.TDeath);
                return 1e10f * Mathf.Exp(-s / 0.3f) + 1e8f * Mathf.Exp(-s / 0.5f);
            }
            return Luminosity(m, (float)t);
        }

        public static float Luminosity(StarModel m, float t)
        {
            if (t < m.TCollapse) return 10f * m.StarMass;   // protoestrela brilha pela acreção
            if (t < m.TMainSeq) return m.Luminosity * (1f + 0.6f * (t - m.TCollapse) / m.TMainSeq);
            if (t < m.TDeath) return m.Luminosity * Mathf.Lerp(1.6f, m.Supernova ? 3f : 1000f, Mathf.SmoothStep(0, 1, (t - m.TMainSeq) / (m.TDeath - m.TMainSeq)));
            if (m.Supernova)
            {
                // curva de luz: pico de ~10 bilhões de sóis em dias, depois decaimento do níquel e do cobalto radioativos
                float s = t - m.TDeath;
                return 1e10f * Mathf.Exp(-s / 0.3f) + 1e8f * Mathf.Exp(-s / 0.5f);
            }
            return 0.01f;
        }

        public static bool IsHabitable(StarModel m, float a)
        {
            float l = Mathf.Sqrt(m.Luminosity);
            return a > 0.95f * l && a < 1.67f * l;
        }

        static Vector3 Kepler(StarModel.Planet p, float meanAnomaly, bool eccentricAnomaly = false)
        {
            float E = meanAnomaly;
            if (!eccentricAnomaly)
            for (int i = 0; i < 6; i++) E = meanAnomaly + p.E * Mathf.Sin(E);
            float x = p.A * (Mathf.Cos(E) - p.E), y = p.A * Mathf.Sqrt(1 - p.E * p.E) * Mathf.Sin(E);
            var v = new Vector3(x, 0, y);
            return Quaternion.Euler(0, p.Node * Mathf.Rad2Deg, 0) * Quaternion.Euler(p.Inc * Mathf.Rad2Deg, 0, 0) * Quaternion.Euler(0, p.Peri * Mathf.Rad2Deg, 0) * v;
        }

        /// <summary>Raio que a vista deve mostrar (UA): a nuvem no começo, o disco e os planetas depois, a gigante e os ejetos no fim.</summary>
        public static float ViewRadius(StarModel m, double td)
        {
            float t = (float)td;
            float disk = Mathf.Max(m.DiskRadius, 5f) * 1.2f;
            float planets = 5f;
            foreach (var p in m.Planets) if (p.Alive && p.Mass > 0.05f * StarModel.EarthMass) planets = Mathf.Max(planets, p.A * 1.4f);
            if (t < m.TCollapse) return Mathf.Lerp(m.CloudRadius * 1.1f, disk, Mathf.SmoothStep(0, 1, t / m.TCollapse));
            if (t < m.TCollapse + m.TDisk) return Mathf.Lerp(disk, Mathf.Min(disk, Mathf.Max(planets, 10f)), Mathf.Clamp01((t - m.TCollapse) / m.TDisk));
            if (t < m.TDeath) return Mathf.Max(Mathf.Min(disk, planets), m.RadiusAt(t) * 4f);
            float s = (float)(td - m.TDeath);
            float shell = m.Supernova ? 3000f * s : 6f * s;
            return Mathf.Clamp(Mathf.Max(Mathf.Min(disk, planets), shell * 1.3f), 3f, m.Supernova ? 2e6f : 3e5f);
        }

        void OnDestroy() { _a?.Release(); _b?.Release(); _planets?.Release(); }
    }
}
