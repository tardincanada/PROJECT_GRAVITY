using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Monta a cena sozinho (não precisa de nada na cena além de uma câmera), roda a simulação na GPU
    /// e cuida da entrada no VR (Quest) e no monitor.
    /// VR: o painel fica preso ao controle esquerdo e é operado pelo raio do controle direito (gatilho).
    /// Grip em uma mão segura e move o universo; grip nas duas mãos aumenta ou diminui.
    /// </summary>
    public partial class GravityApp : MonoBehaviour
    {
        public enum Scenario { Isolated, Collision, Primordial, Cluster, Sandbox, SandboxLarge, BlackHole, CosmicWeb, StarLife }

        // ---------- Configuração ----------

        /// <summary>Velocidades do tempo, em milhões de anos por segundo.</summary>
        public static readonly float[] Speeds = { 0.3f, 1f, 3f, 10f, 30f, 100f, 300f, 1000f };
        public const int NormalSpeed = 3;                    // 10 milhões de anos por segundo
        // precisão (corpos simulados) por escala: modo de 1 milhão de anos-luz e modo de 50 milhões
        public static readonly int[] PrecisionBodies = { 32768, 65536, 131072, 262144 };
        static readonly float[] PrecisionSoftening = { 0.6f, 0.5f, 0.4f, 0.35f };
        public static readonly int[] PrecisionBodiesLarge = { 262144, 524288, 1048576 };
        static readonly float[] PrecisionSofteningLarge = { 1.0f, 0.8f, 0.7f };
        public const float UniverseRadiusLarge = 25000f;     // modo 2: esfera de 50 milhões de anos-luz de diâmetro (kly)
        public bool LargeMode => _scenario == Scenario.Cluster || _scenario == Scenario.SandboxLarge || _scenario == Scenario.CosmicWeb;
        bool Cosmic => _scenario == Scenario.CosmicWeb;
        bool _wasCosmic;
        Transform _content;   // filho do universo com o desenho; na teia cósmica é encolhido por 1/a (vista que acompanha a expansão)
        int[] Precisions => LargeMode ? PrecisionBodiesLarge : PrecisionBodies;
        float[] Softenings => LargeMode ? PrecisionSofteningLarge : PrecisionSoftening;
        public const float Dt = 0.5f;                        // passo máximo da simulação, Myr (com gás, a condição de Courant pode pedir menos)
        public const float DtMin = 0.01f;
        public const float UniverseRadius = 500f;            // modo 1: esfera de 1 milhão de anos-luz de diâmetro (kly)

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<GravityApp>() == null) new GameObject("Project Gravity").AddComponent<GravityApp>();
        }

        // ---------- Estado ----------

        NBodySim _sim;
        LayerField _layers;
        DustField _dust;
        VoxelField _voxels;
        BlackHoleView _bhView;
        StarLifeView _starView;
        bool StarMode => _scenario == Scenario.StarLife;
        bool _starAutoZoom = true;
        // parâmetros da estrela (painel)
        public static readonly float[] StarMasses = { 0.4f, 1f, 2f, 4f, 10f, 20f, 40f, 80f };
        public static readonly float[] StarMetals = { 0f, 0.1f, 0.3f, 1f, 2f, 3f };
        public static readonly float[] StarRotations = { 0.005f, 0.01f, 0.02f, 0.04f, 0.08f };
        public int StarMassIdx = 2, StarMetalIdx = 3, StarRotIdx = 2;
        bool _voxelView;
        float _dt = Dt;
        ParticleRenderer _particles;
        Transform _rig, _universe, _boundary, _leftMarker, _rightMarker;
        Camera _cam;
        readonly AppInput _input = new AppInput();
        Material _unlit;

        Scenario _scenario = Scenario.Collision;
        int _precision = 1;
        int _speedIndex = NormalSpeed;
        bool _paused;
        bool _showBoundary = true;
        string _error;

        // ritmo da simulação: passos por quadro se ajustam ao que a GPU aguenta
        float _stepBudget = 1f, _stepCredit, _debt;
        float _effSpeed, _frameMsAvg;
        int _lastSteps;

        bool _vr, _centered, _initDone;
        float _xrStartTime = -1f;
        float _xrLostTime = -1f;

        // segurar o universo
        int _grabHands;                   // 0 nenhum, 1 esquerda, 2 direita, 3 as duas
        Vector3 _grabOffPos; Quaternion _grabOffRot;
        float _twoDist0, _twoScale0; Vector3 _twoMid0, _twoPos0;

        // câmera do monitor (órbita)
        float _yaw = 0f, _pitch = 15f, _camDist = 1.6f;

        void Awake() => Init();

        public void Init()
        {
            if (_initDone) return;
            _initDone = true;
            Application.runInBackground = true;
            _unlit = new Material(Shader.Find("Gravity/Unlit"));
            BuildRig();
            BuildUniverse();
            BuildHandMarkers();
            BuildPanel();
            BuildSandboxVisuals();
            var bhGo = new GameObject("Buraco negro de perto");
            _bhView = bhGo.AddComponent<BlackHoleView>();
            _bhView.Init(_universe, _cam);
            bhGo.SetActive(false);
            var stGo = new GameObject("Estrela");
            stGo.transform.SetParent(_universe, false);
            _starView = stGo.AddComponent<StarLifeView>();
            _starView.Init(_universe);
            stGo.SetActive(false);
            if (NBodySim.Supported) { _layers = new LayerField(); _dust = new DustField(); _particles.Dust = _dust; _voxels = new VoxelField(_content); }
            if (!NBodySim.Supported) _error = Loc.T("Esta placa de vídeo não roda compute shaders.", "This graphics card cannot run compute shaders.");
            else LoadScenario(_scenario);
        }

        void OnDestroy()
        {
            Application.onBeforeRender -= ApplyHeadPose;
            _sim?.Dispose();
            _layers?.Dispose();
            _dust?.Dispose();
            _voxels?.Dispose();
        }

        // ---------- Construção da cena ----------

        void BuildRig()
        {
            _rig = new GameObject("Rig").transform;
            _cam = Camera.main;
            if (_cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                _cam = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            _cam.transform.SetParent(_rig, false);
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.004f, 0.004f, 0.012f);
            _cam.nearClipPlane = 0.02f;
            _cam.farClipPlane = 500f;
            RenderSettings.skybox = null;
        }

        void BuildUniverse()
        {
            _universe = new GameObject("Universo").transform;
            var pg = new GameObject("Corpos");
            _content = new GameObject("Conteúdo").transform;
            _content.SetParent(_universe, false);
            pg.transform.SetParent(_content, false);
            _particles = pg.AddComponent<ParticleRenderer>();

            // esfera-limite do modo 1 (três círculos)
            var b = new GameObject("Limite do universo");
            _boundary = b.transform;
            _boundary.SetParent(_universe, false);
            var m = new Mesh { name = "Limite" };
            var v = new List<Vector3>(); var c = new List<Color>(); var idx = new List<int>();
            var col = new Color(0.12f, 0.2f, 0.38f);
            for (int axis = 0; axis < 3; axis++)
            {
                int start = v.Count;
                const int seg = 128;
                for (int i = 0; i < seg; i++)
                {
                    float a = i * Mathf.PI * 2 / seg, x = Mathf.Cos(a) * UniverseRadius, y = Mathf.Sin(a) * UniverseRadius;
                    v.Add(axis == 0 ? new Vector3(x, y, 0) : axis == 1 ? new Vector3(x, 0, y) : new Vector3(0, x, y));
                    c.Add(col);
                    idx.Add(start + i); idx.Add(start + (i + 1) % seg);
                }
            }
            m.SetVertices(v); m.SetColors(c); m.SetIndices(idx, MeshTopology.Lines, 0);
            b.AddComponent<MeshFilter>().sharedMesh = m;
            b.AddComponent<MeshRenderer>().sharedMaterial = _unlit;
        }

        void BuildHandMarkers()
        {
            _leftMarker = MakeMarker("Mão esquerda", new Color(0.4f, 0.8f, 1f));
            _rightMarker = MakeMarker("Mão direita", new Color(1f, 0.7f, 0.3f));
        }

        Transform MakeMarker(string name, Color c)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_rig, false);
            go.AddComponent<MeshFilter>().sharedMesh = SphereMesh(c);
            go.AddComponent<MeshRenderer>().sharedMaterial = _unlit;
            go.transform.localScale = Vector3.one * 0.025f;
            go.SetActive(false);
            return go.transform;
        }

        /// <summary>Esfera simples com cor nos vértices (sem colisor, sem física).</summary>
        static Mesh SphereMesh(Color c)
        {
            const int lat = 8, lon = 12;
            var v = new List<Vector3>(); var col = new List<Color>(); var t = new List<int>();
            for (int i = 0; i <= lat; i++)
            {
                float th = Mathf.PI * i / lat;
                for (int j = 0; j <= lon; j++)
                {
                    float ph = 2 * Mathf.PI * j / lon;
                    v.Add(new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph)) * 0.5f);
                    col.Add(c * (0.6f + 0.4f * Mathf.Cos(th * 0.5f)));
                }
            }
            for (int i = 0; i < lat; i++)
                for (int j = 0; j < lon; j++)
                {
                    int a = i * (lon + 1) + j, b = a + lon + 1;
                    t.Add(a); t.Add(b); t.Add(a + 1); t.Add(a + 1); t.Add(b); t.Add(b + 1);
                }
            var m = new Mesh { name = "Esfera" };
            m.SetVertices(v); m.SetColors(col); m.SetTriangles(t, 0);
            return m;
        }

        // ---------- Cenários ----------

        public void LoadScenario(Scenario sc)
        {
            _scenario = sc;
            _sim?.Dispose();
            _sim = null;
            _error = null;
            _bhView.gameObject.SetActive(sc == Scenario.BlackHole);
            _starView.gameObject.SetActive(sc == Scenario.StarLife);
            if (sc == Scenario.StarLife)
            {
                // modo próprio: modelo semianalítico da estrela e do disco, sem a simulação de corpos
                var model = new StarModel(StarMasses[StarMassIdx] * 2f, StarMetals[StarMetalIdx], StarRotations[StarRotIdx], Seed);
                _starView.Build(model, 40000);
                _boundary.localScale = Vector3.one;
                _starAutoZoom = true;
                _particles.gameObject.SetActive(false);
                ResetView();
                return;
            }
            _spawnSeed = 1000 + Seed * 100003;
            if (sc == Scenario.BlackHole)
            {
                // modo próprio: sem simulação de corpos; só o traçado de raios em volta do buraco negro
                _boundary.localScale = Vector3.one;
                ResetView();
                return;
            }
            try
            {
                _precision = Mathf.Clamp(_precision, 0, Precisions.Length - 1);
                _sim = BuildScenario(sc, Precisions[_precision], Softenings[_precision], Seed);
                _content.localScale = Vector3.one;
                LayerField.DensityRangeScale = 1f;
                if (sc == Scenario.CosmicWeb)
                {
                    // a teia é de matéria escura: mostra a matéria escura colorida pela densidade, e o tempo corre rápido
                    _sim.DtMax = 5f;
                    _particles.ShowDark = true;
                    _particles.Layer = Layer.TotalDensity;
                    _particles.LogScale = true;
                    _particles.Brightness = 1.6f;
                    _voxelView = false;   // a teia enche a esfera toda: a grade esparsa de voxels não cabe; fica nas partículas
                    _speedIndex = Speeds.Length - 2;
                }
                else if (_wasCosmic)
                {
                    _particles.StarSize = 0.35f;
                    _particles.Brightness = 0.4f;
                    _particles.ShowDark = false;
                    _particles.Layer = Layer.Normal;
                    _speedIndex = NormalSpeed;
                }
                _wasCosmic = sc == Scenario.CosmicWeb;
                _boundary.localScale = Vector3.one * (LargeMode ? UniverseRadiusLarge / UniverseRadius : 1f);
                // grade de poeira em volta da região onde está o gás
                _dust?.SetBox(Vector3.zero, sc == Scenario.Collision ? 400f : 160f);
                if (_voxels != null)
                {
                    _voxels.BoxCenter = Vector3.zero;
                    _voxels.BoxSize = (sc == Scenario.Cluster || sc == Scenario.SandboxLarge) ? 10000f : (sc == Scenario.Isolated || sc == Scenario.Primordial) ? 200f : 600f;
                }
                _sim.UseTree = _sim.Count >= 131072;   // a partir daí a árvore já é mais rápida que a soma direta
                _particles.Bind(_sim, _layers);
                _dt = Dt;
                // primeira estimativa de passos por quadro (~4 bilhões de interações por quadro); depois se ajusta
                _stepBudget = Mathf.Clamp(4e9f / ((float)_sim.Count * _sim.Count), 0.1f, 32f);
                _stepCredit = 0f; _debt = 0f; _effSpeed = 0f;
                ResetView();
            }
            catch (Exception e)
            {
                _error = e.Message;
                Debug.LogException(e);
            }
        }

        /// <summary>Monta as condições iniciais de um cenário com n corpos (também usado pelos testes).</summary>
        /// <summary>Semente do sorteio dos cenários (0 = a versão de sempre). Mesma semente, mesmo começo; outra semente, outro universo.</summary>
        public int Seed;

        public static NBodySim BuildScenario(Scenario sc, int n, float softening, int seed = 0)
        {
            var b = new Bodies();
            var gas = GasParams.Default(1.5f);
            if (sc == Scenario.Sandbox || sc == Scenario.SandboxLarge)
            {
                // espaço vazio: lugar reservado para n corpos (40% para gás, 32 buracos negros); o jogador cria os objetos
                gas = GasParams.Default(2f);
                gas.HMin = 0.4f; gas.MaxR = 4; gas.HMax = 4f;
                int gasCap = Mathf.Max(256, n * 2 / 5 / 256 * 256);
                return NBodySim.CreateEmpty(n, gasCap, 32, softening, gas);
            }
            if (sc == Scenario.Isolated)
            {
                GalaxyBuilder.Add(GalaxySpec.MilkyWayLike(n, 11 + seed * 1009), b);
            }
            else if (sc == Scenario.Primordial)
            {
                // nuvem de 500 mil anos-luz: células maiores para o gás rarefeito de fora
                gas = GasParams.Default(4f);
                gas.HMin = 0.4f; gas.MaxR = 4; gas.HMax = 8f;   // gás de fora rarefeito: h grande, busca mais larga; h mínimo de mil anos-luz até existir formação de estrelas (marco 3)
                GalaxyBuilder.Add(GalaxySpec.PrimordialCloud(n, 5 + seed * 1009), b);
            }
            else if (sc == Scenario.CosmicWeb)
            {
                // grade de 64³ (≈137 mil corpos) ou 128³ (≈1,1 milhão) dentro da esfera; amolecimento físico ~1/40 do espaçamento
                int grid = n >= 1000000 ? 128 : 64;
                Cosmology.Build(b, grid, 6500f, 2024 + seed * 7919);
                float spacingStart = 2f * Cosmology.RadiusToday / grid * Cosmology.AStart;
                return b.Build(Mathf.Max(softening, spacingStart * 0.6f), gas);
            }
            else if (sc == Scenario.Cluster)
            {
                // grupo de 12 galáxias de tamanhos diferentes, espalhadas numa região de 8 milhões de anos-luz, quase
                // em equilíbrio (razão virial 0,5): o grupo encolhe devagar e as galáxias se encontram e se fundem
                var rnd = new System.Random(77 + seed * 104729);
                const int count = 12;
                const float R = 4000f;
                var specs = new List<GalaxySpec>();
                float mTot = 0f;
                var pos = new List<Vector3>();
                for (int i = 0; i < count; i++)
                {
                    float f = Mathf.Exp(Mathf.Lerp(Mathf.Log(0.3f), Mathf.Log(1.5f), (float)rnd.NextDouble()));
                    var g = GalaxySpec.Scaled(GalaxySpec.MilkyWayLike(n / count, 100 + i + seed * 1009), f);
                    Vector3 p;
                    int tries = 0;
                    do
                    {
                        p = new Vector3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1) * R;
                        tries++;
                    }
                    while ((p.magnitude > R || pos.Exists(q => (q - p).magnitude < 700f)) && tries < 500);
                    pos.Add(p);
                    g.Position = p;
                    g.SpinAxis = new Vector3((float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1, (float)rnd.NextDouble() * 2 - 1);
                    specs.Add(g);
                    mTot += g.TotalMass;
                }
                float sigma1D = Mathf.Sqrt(0.3f * Units.G * mTot / R / 3f);
                Vector3 cmP = Vector3.zero, cmV = Vector3.zero;
                for (int i = 0; i < count; i++)
                {
                    var g = specs[i];
                    g.Velocity = new Vector3(Gauss(rnd), Gauss(rnd), Gauss(rnd)) * sigma1D;
                    specs[i] = g;
                    cmP += g.Position * g.TotalMass; cmV += g.Velocity * g.TotalMass;
                }
                cmP /= mTot; cmV /= mTot;
                foreach (var g0 in specs)
                {
                    var g = g0;
                    g.Position -= cmP; g.Velocity -= cmV;
                    GalaxyBuilder.Add(g, b);
                }
            }
            else
            {
                var g1 = GalaxySpec.MilkyWayLike(n / 2, 21 + seed * 1009);
                var g2 = GalaxySpec.MilkyWayLike(n / 2, 37 + seed * 1009);
                // com semente, a órbita e as inclinações também mudam (passagem de 20 a 70 mil anos-luz, inclinações ±30°)
                var orbit = new System.Random(991 + seed * 7);
                float jitter = seed == 0 ? 0f : 1f;
                // órbita quase parabólica, com passagem a ~40 mil anos-luz (no plano x-z)
                float M = g1.TotalMass + g2.TotalMass, d = 400f, rp = 40f + jitter * ((float)orbit.NextDouble() * 50f - 20f);
                float vesc = Mathf.Sqrt(2f * Units.G * M / d), v = 0.95f * vesc;
                float vt = Mathf.Sqrt(2f * Units.G * M * rp) / d;
                float vr = -Mathf.Sqrt(Mathf.Max(0f, v * v - vt * vt));
                var rel = new Vector3(d, 0f, 0f); var relV = new Vector3(vr, 0f, vt);
                float f1 = g2.TotalMass / M, f2 = g1.TotalMass / M;
                g1.Position = -rel * f1; g1.Velocity = -relV * f1;
                g2.Position = rel * f2; g2.Velocity = relV * f2;
                // momento angular da órbita aponta para -y: a primeira gira junto (prógrada), a segunda inclinada
                g1.SpinAxis = Quaternion.Euler(20f + jitter * ((float)orbit.NextDouble() * 60f - 30f), jitter * (float)orbit.NextDouble() * 360f, 0f) * Vector3.down;
                g2.SpinAxis = Quaternion.Euler(jitter * ((float)orbit.NextDouble() * 60f - 30f), jitter * (float)orbit.NextDouble() * 360f, 70f + jitter * ((float)orbit.NextDouble() * 60f - 30f)) * Vector3.down;
                GalaxyBuilder.Add(g1, b);
                GalaxyBuilder.Add(g2, b);
            }
            return b.Build(softening, gas);
        }

        static float Gauss(System.Random r)
        {
            double u1 = Math.Max(1e-12, r.NextDouble()), u2 = r.NextDouble();
            return (float)(Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }

        /// <summary>Passo de tempo: o máximo, ou menos se o gás pedir (condição de Courant, com margem).</summary>
        public static float ChooseDt(NBodySim sim)
        {
            return sim == null ? Dt : sim.NextAdvanceMyr;   // passos individuais: o próximo subpasso em que alguém termina o passo
        }
        /// <summary>Escala e posição iniciais do universo (metros por mil anos-luz).</summary>
        void ResetView()
        {
            if (_scenario == Scenario.StarLife) _starAutoZoom = true;
            float scale = _scenario == Scenario.StarLife ? 0.001f : _scenario == Scenario.BlackHole ? 0.15f : _scenario == Scenario.Isolated ? 0.01f : _scenario == Scenario.Primordial ? 0.006f : (_scenario == Scenario.Cluster || _scenario == Scenario.SandboxLarge) ? 0.00025f : 0.004f;
            _universe.localScale = Vector3.one * scale;
            _universe.rotation = Quaternion.identity;
            if (_vr)
            {
                Vector3 head = new Vector3(0, 1.5f, 0); Quaternion hr = Quaternion.identity;
                if (AppInput.HeadPose(out var hp, out var hq)) { head = _rig.TransformPoint(hp); hr = _rig.rotation * hq; }
                var f = hr * Vector3.forward; f.y = 0; if (f.sqrMagnitude < 1e-4f) f = Vector3.forward; f.Normalize();
                _universe.position = head + f * 1.1f - Vector3.up * 0.15f;
                _universe.rotation = Quaternion.LookRotation(f, Vector3.up);
            }
            else
            {
                _universe.position = Vector3.zero;
                _camDist = _scenario == Scenario.StarLife ? 2.2f : _scenario == Scenario.CosmicWeb ? 16f : _scenario == Scenario.BlackHole ? 4.5f : _scenario == Scenario.Isolated ? 1.3f : _scenario == Scenario.Primordial ? 2.2f : (_scenario == Scenario.Cluster || _scenario == Scenario.SandboxLarge) ? 2.6f : 1.7f;
                _yaw = 0f; _pitch = _scenario == Scenario.BlackHole ? 6f : 25f;
            }
        }

        // ---------- Quadro ----------

        void Update()
        {
            if (_universe == null) { enabled = false; return; }
            bool wasVr = _vr;
            // sair do VR só depois de 2 s sem VR: um instante sem display rodava um quadro no modo monitor, que gira a câmera
            // para a vista orbital (a imagem saía do lugar no Quest)
            if (AppInput.XRActive) { _vr = true; _xrLostTime = -1f; }
            else if (_vr)
            {
                if (_xrLostTime < 0f) _xrLostTime = Time.unscaledTime;
                if (Time.unscaledTime - _xrLostTime > 2f) _vr = false;
            }
            else _vr = false;
            if (_vr && !wasVr)
            {
                _cam.ResetProjectionMatrix(); _cam.ResetAspect(); _cam.ResetWorldToCameraMatrix();
                _cam.transform.localPosition = Vector3.zero; _cam.transform.localRotation = Quaternion.identity;
                Application.onBeforeRender -= ApplyHeadPose; Application.onBeforeRender += ApplyHeadPose;
                Debug.Log("[VR] modo VR ligado");
            }
            ApplyHeadPose();
            if (_vr) { _input.UpdateXR(); HandleVR(); }
            else HandleDesktop();

            AdvanceSimulation(Time.unscaledDeltaTime);
            UpdateLayer();
            if (_scenario == Scenario.StarLife)
            {
                float years = _paused ? 0f : _starView.Model.Timescale(_starView.Time) * 0.25f * (Speeds[_speedIndex] / Speeds[NormalSpeed]) * Mathf.Min(Time.unscaledDeltaTime, 0.1f);
                float viewR = _starView.Step(years, _paused ? 0f : Time.unscaledDeltaTime);
                // zoom automático: a vista acompanha a nuvem, o disco, os planetas e a casca da explosão (até o jogador dar zoom com os grips)
                if (_starAutoZoom) _universe.localScale = Vector3.one * Mathf.Lerp(_universe.localScale.x, (_vr ? 0.9f : 1.1f) / viewR, 0.05f);
                _boundary.gameObject.SetActive(false);
                _particles.gameObject.SetActive(false);
            }
            if (_scenario == Scenario.BlackHole)
            {
                _bhView.UpdateView(Time.unscaledDeltaTime, _paused ? 0f : Speeds[_speedIndex] / Speeds[NormalSpeed]);
                _boundary.gameObject.SetActive(false);
                _particles.gameObject.SetActive(false);
            }
            if (_sim != null && Time.frameCount % 30 == 0) _sim.RequestBlackHoleInfo();
            _boundary.gameObject.SetActive(_showBoundary && _scenario != Scenario.BlackHole && _scenario != Scenario.StarLife);
            PlacePanel();
            DrawPanel();
            LimitFrameRate();
        }

        void AdvanceSimulation(float frameDt)
        {
            frameDt = Mathf.Clamp(frameDt, 1e-4f, 0.1f);
            float ms = frameDt * 1000f;
            _frameMsAvg = _frameMsAvg <= 0f ? ms : Mathf.Lerp(_frameMsAvg, ms, 0.1f);
            _lastSteps = 0;
            if (_sim == null) return;
            if (_paused) { _debt = 0f; _stepCredit = 0f; _effSpeed = Mathf.Lerp(_effSpeed, 0f, 0.2f); return; }

            // quantos passos a GPU pode dar neste quadro (pode ser menos de um: um passo a cada alguns quadros)
            // Orçamento pelo custo, não pelo número de passos: um passo que fecha o passo grande (todos os corpos e a
            // árvore reordenada) custa 1; um subpasso do meio (só os ativos) ~0,35. No máximo um passo completo por quadro:
            // antes, vários caíam no mesmo quadro de vez em quando, o quadro passava do tempo e o Quest repetia a imagem
            // anterior (a vista "pulava").
            _stepCredit = Mathf.Min(_stepCredit + _stepBudget, Mathf.Max(1f, _stepBudget));
            _debt += Speeds[_speedIndex] * frameDt;
            _dt = ChooseDt(_sim);
            float advanced = 0f;
            int calls = 0;
            bool fullDone = false;
            while (calls < 256)
            {
                float next = _sim.NextAdvanceMyr;
                if (_debt < next) break;
                bool full = _sim.NextIsFull;
                float cost = full ? 1f : 0.35f;
                if (cost > _stepCredit || (full && fullDone)) break;
                float d = _sim.AdvanceActive();
                _debt -= d; advanced += d; _stepCredit -= cost; calls++;
                if (full) fullDone = true;
            }
            _debt = Mathf.Min(_debt, _sim.NextAdvanceMyr * Mathf.Max(1f, _stepBudget) * 4f);   // o que a GPU não alcança é descartado
            _lastSteps = calls;

            // ajuste do orçamento pelo tempo de quadro (VR: o óculos manda; monitor: limite de 90 quadros)
            float targetMs = 1000f / RefreshRate();
            bool limited = _debt >= _sim.NextAdvanceMyr;
            if (_frameMsAvg > targetMs * 1.15f) _stepBudget = Mathf.Max(0.05f, _stepBudget * 0.95f);
            else if (limited && _frameMsAvg < targetMs * 1.02f) _stepBudget = Mathf.Min(64f, _stepBudget * 1.01f + 0.002f);

            _effSpeed = Mathf.Lerp(_effSpeed, advanced / frameDt, 0.05f);
        }
        /// <summary>Recalcula a camada escolhida (valores por corpo na GPU) e passa as faixas ao desenho.</summary>
        void UpdateLayer()
        {
            if (Cosmic && _sim != null)
            {
                // vista comóvel: o desenho encolhe na mesma proporção em que o universo cresce
                float a = Cosmology.ScaleFactor(Cosmology.TStart + _sim.TimeMyr);
                _content.localScale = Vector3.one / a;
                // cada corpo é um aglomerado de matéria escura de ~1 bilhão de massas solares: brilho do tamanho da grade (comóvel)
                _particles.StarSize = 40f * a;
                // cores pela densidade em relação à média do universo naquele instante (a média física cai como 1/a³):
                // de 0,03 a 3 mil vezes a média
                LayerField.DensityRangeScale = 1.17e-4f / (a * a * a);
                if (_voxels != null) _voxels.BoxSize = 2.1f * Cosmology.RadiusToday * a;
            }
            if (_sim != null && _layers != null && _particles.Layer != Layer.Normal) _layers.Compute(_sim, _particles.Layer, Cosmic ? 350f * Cosmology.ScaleFactor(Cosmology.TStart + _sim.TimeMyr) : 2f);
            if (_sim != null && _dust != null && _particles.ShowDust && _particles.Layer == Layer.Normal && !_voxelView) _dust.Compute(_sim);
            bool vox = _voxelView && _sim != null && _voxels != null && !Cosmic;
            if (vox) _voxels.Compute(_sim, _layers.Values, _particles.Layer, _particles.LogScale);
            if (_voxels != null) _voxels.Visible = vox;
            _particles.gameObject.SetActive(!vox);
            _particles.Apply();
        }

        float RefreshRate()
        {
            if (_vr)
            {
                var displays = new List<UnityEngine.XR.XRDisplaySubsystem>();
                SubsystemManager.GetSubsystems(displays);
                foreach (var d in displays)
                    if (d.running && d.TryGetDisplayRefreshRate(out float hz) && hz > 30f) return hz;
                return 72f;
            }
            return 90f;
        }

        readonly System.Diagnostics.Stopwatch _frameClock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>No monitor, no máximo 90 quadros por segundo (sem isso a placa roda no máximo à toa e esquenta).</summary>
        void LimitFrameRate()
        {
            int fps = _vr ? -1 : 90;
            if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
            if (!_vr)
            {
                double left = 1000.0 / fps - _frameClock.Elapsed.TotalMilliseconds;
                if (left >= 1.0) System.Threading.Thread.Sleep((int)left);
            }
            _frameClock.Restart();
        }

        // ---------- VR ----------

        /// <summary>A câmera segue a cabeça (feito à mão: no Unity 6 com OpenXR a câmera não é rastreada sozinha).</summary>
        void ApplyHeadPose()
        {
            if (!_vr || _cam == null) return;
            if (!AppInput.HeadPose(out var p, out var q)) return;
            _cam.transform.localPosition = p;
            _cam.transform.localRotation = q;
        }

        void HandleVR()
        {
            if (_xrStartTime < 0f) _xrStartTime = Time.time;
            if (!_centered && Time.time - _xrStartTime > 0.5f && AppInput.HeadPose(out _, out _)) { ResetView(); _centered = true; }

            var L = _input.Left; var R = _input.Right;
            _leftMarker.gameObject.SetActive(L.Valid);
            _rightMarker.gameObject.SetActive(R.Valid);
            if (L.Valid) _leftMarker.localPosition = L.Position;
            if (R.Valid) _rightMarker.localPosition = R.Position;

            VRPointer(R);
            SandboxVR(R);
            HandleGrab(L, R);
        }

        void HandleGrab(AppInput.Hand L, AppInput.Hand R)
        {
            // o grip direito não conta enquanto o raio está no painel
            bool lg = L.Valid && L.Grip, rg = R.Valid && R.Grip && !(_panel.PointerValid && !_grabbingRight);
            int hands = (lg ? 1 : 0) | (rg ? 2 : 0);
            Vector3 lp = _rig.TransformPoint(L.Position), rp = _rig.TransformPoint(R.Position);
            Quaternion lq = _rig.rotation * L.Rotation, rq = _rig.rotation * R.Rotation;

            if (hands != _grabHands)
            {
                _grabHands = hands;
                _grabbingRight = (hands & 2) != 0;
                if (hands == 1 || hands == 2)
                {
                    var hp = hands == 1 ? lp : rp; var hq = hands == 1 ? lq : rq;
                    _grabOffRot = Quaternion.Inverse(hq) * _universe.rotation;
                    _grabOffPos = Quaternion.Inverse(hq) * (_universe.position - hp);
                }
                else if (hands == 3)
                {
                    _starAutoZoom = false;
                _twoDist0 = Mathf.Max(0.02f, Vector3.Distance(lp, rp));
                    _twoScale0 = _universe.localScale.x;
                    _twoMid0 = (lp + rp) * 0.5f;
                    _twoPos0 = _universe.position;
                }
            }

            if (hands == 1 || hands == 2)
            {
                var hp = hands == 1 ? lp : rp; var hq = hands == 1 ? lq : rq;
                _universe.SetPositionAndRotation(hp + hq * _grabOffPos, hq * _grabOffRot);
            }
            else if (hands == 3)
            {
                float k = Mathf.Max(0.02f, Vector3.Distance(lp, rp)) / _twoDist0;
                float s = Mathf.Clamp(_twoScale0 * k, 1e-9f, 10f);
                k = s / _twoScale0;
                var mid = (lp + rp) * 0.5f;
                _universe.localScale = Vector3.one * s;
                _universe.position = mid + (_twoPos0 - _twoMid0) * k;
            }
        }

        bool _grabbingRight;

        // ---------- Monitor ----------

        void HandleDesktop()
        {
            _leftMarker.gameObject.SetActive(false);
            _rightMarker.gameObject.SetActive(false);
            bool rotate = DesktopPointer();
            var drag = rotate ? AppInput.MouseDrag(0) : Vector2.zero;
            drag += AppInput.MouseDrag(1);
            _yaw += drag.x * 0.25f;
            _pitch = Mathf.Clamp(_pitch - drag.y * 0.25f, -89f, 89f);
            float sc = AppInput.MouseScroll();
            if (Mathf.Abs(sc) > 0.01f) _camDist = Mathf.Clamp(_camDist * Mathf.Pow(0.88f, sc), 0.05f, 50f);

            if (AppInput.KeyDown(AppInput.K.Pause)) _paused = !_paused;
            if (AppInput.KeyDown(AppInput.K.Faster)) _speedIndex = Mathf.Min(Speeds.Length - 1, _speedIndex + 1);
            if (AppInput.KeyDown(AppInput.K.Slower)) _speedIndex = Mathf.Max(0, _speedIndex - 1);
            if (AppInput.KeyDown(AppInput.K.Normal)) { _speedIndex = NormalSpeed; _paused = false; }
            if (AppInput.KeyDown(AppInput.K.Panel)) _panelVisible = !_panelVisible;
            if (AppInput.KeyDown(AppInput.K.Restart)) LoadScenario(_scenario);

            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _rig.position = Vector3.zero; _rig.rotation = Quaternion.identity;
            _cam.transform.localRotation = rot;
            _cam.transform.localPosition = _universe.position - rot * Vector3.forward * _camDist;
        }
    }
}
