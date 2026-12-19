using System.Collections.Generic;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Sandbox: o jogador escolhe um objeto na aba Criar do painel e o coloca no espaço.
    /// VR: o gatilho direito marca o lugar (ponta do controle); arrastar com o gatilho apertado desenha o vetor
    /// velocidade (a seta mostra quanto o objeto anda em 100 milhões de anos); soltar cria. A inclinação do controle
    /// na hora de apertar define o eixo de rotação (a galáxia gira no sentido anti-horário visto de cima do controle).
    /// Monitor: o mesmo com o botão esquerdo do mouse, num plano que passa pelo centro e fica de frente para a câmera.
    /// </summary>
    public partial class GravityApp
    {
        public enum Tool { None, GalaxySmall, GalaxyMedium, GalaxyLarge, Globular, BHSmall, BHMedium, BHLarge, GasSmall, GasMedium, GasLarge }

        const float VelTime = 100f;   // Myr: a seta mostra a distância percorrida nesse tempo

        Tool _tool = Tool.None;
        bool _placing, _mousePlacing;
        Vector3 _anchorWorld, _tipWorld, _spinLocal;
        string _sandboxMsg = "";
        float _sandboxMsgTime;
        Transform _placeMarker;
        Mesh _velMesh;
        GameObject _velGo;
        int _spawnSeed = 1000;

        bool IsSandboxScenario => _scenario == Scenario.Sandbox || _scenario == Scenario.SandboxLarge;

        void BuildSandboxVisuals()
        {
            var mat = new Material(Shader.Find("Gravity/Overlay")) { renderQueue = 3500 };
            var mk = new GameObject("Marcador do objeto");
            _placeMarker = mk.transform;
            mk.AddComponent<MeshFilter>().sharedMesh = SphereMesh(new Color(1f, 0.85f, 0.3f, 0.35f));
            mk.AddComponent<MeshRenderer>().sharedMaterial = mat;
            mk.SetActive(false);

            _velGo = new GameObject("Vetor velocidade");
            _velMesh = new Mesh { name = "Vetor" };
            _velMesh.MarkDynamic();
            _velMesh.vertices = new Vector3[2];
            _velMesh.colors = new[] { new Color(1f, 0.9f, 0.4f), new Color(1f, 0.4f, 0.2f) };
            _velMesh.SetIndices(new[] { 0, 1 }, MeshTopology.Lines, 0);
            _velGo.AddComponent<MeshFilter>().sharedMesh = _velMesh;
            _velGo.AddComponent<MeshRenderer>().sharedMaterial = mat;
            _velGo.SetActive(false);
        }

        // ---------- objetos ----------

        static string ToolName(Tool t)
        {
            switch (t)
            {
                case Tool.None: return Loc.T("Nenhum", "None");
                case Tool.GalaxySmall: return Loc.T("Galáxia pequena", "Small galaxy");
                case Tool.GalaxyMedium: return Loc.T("Galáxia média", "Medium galaxy");
                case Tool.GalaxyLarge: return Loc.T("Galáxia grande", "Large galaxy");
                case Tool.Globular: return Loc.T("Aglom. globular", "Globular cluster");
                case Tool.BHSmall: return Loc.T("BN 1 milhão", "BH 1 million");
                case Tool.BHMedium: return Loc.T("BN 100 milhões", "BH 100 million");
                case Tool.BHLarge: return Loc.T("BN 1 bilhão", "BH 1 billion");
                case Tool.GasSmall: return Loc.T("Gás 1 bilhão", "Gas 1 billion");
                case Tool.GasMedium: return Loc.T("Gás 10 bilhões", "Gas 10 billion");
                case Tool.GasLarge: return Loc.T("Gás 100 bilhões", "Gas 100 billion");
            }
            return "";
        }

        /// <summary>Raio aproximado do objeto (kly), para o marcador.</summary>
        static float ToolRadius(Tool t)
        {
            switch (t)
            {
                case Tool.GalaxySmall: return 40f;
                case Tool.GalaxyMedium: return 60f;
                case Tool.GalaxyLarge: return 75f;
                case Tool.GasSmall: return 20f;
                case Tool.GasMedium: return 40f;
                case Tool.GasLarge: return 80f;
                case Tool.Globular: return 3f;
                default: return 4f;
            }
        }

        /// <summary>Cria o objeto escolhido na posição, velocidade e eixo de rotação dados (coordenadas do universo).</summary>
        public bool SpawnTool(Tool tool, Vector3 pos, Vector3 vel, Vector3 spin)
        {
            if (_sim == null || !_sim.IsSandbox || tool == Tool.None) return false;
            int cap = _sim.Count;
            var b = new Bodies();
            int seed = _spawnSeed++;
            var rnd = new System.Random(seed);
            switch (tool)
            {
                case Tool.GalaxySmall:
                case Tool.GalaxyMedium:
                case Tool.GalaxyLarge:
                {
                    int n = Mathf.Max(4096, tool == Tool.GalaxySmall ? cap / 24 : tool == Tool.GalaxyMedium ? cap / 12 : cap / 6);
                    float f = tool == Tool.GalaxySmall ? 0.3f : tool == Tool.GalaxyMedium ? 1f : 2f;
                    var g = GalaxySpec.Scaled(GalaxySpec.MilkyWayLike(n, seed), f);
                    g.Position = pos; g.Velocity = vel; g.SpinAxis = spin;
                    GalaxyBuilder.Add(g, b);
                    break;
                }
                case Tool.Globular:
                    // um corpo representa o aglomerado inteiro (meio milhão de estrelas)
                    b.Pos.Add(new Vector4(pos.x, pos.y, pos.z, 5e-5f));
                    b.Vel.Add(new Vector4(vel.x, vel.y, vel.z, BodyType.Globular + 0.999f * (float)rnd.NextDouble()));
                    break;
                case Tool.BHSmall:
                case Tool.BHMedium:
                case Tool.BHLarge:
                {
                    float m = tool == Tool.BHSmall ? 1e-4f : tool == Tool.BHMedium ? 1e-2f : 0.1f;
                    b.BHPos.Add(new Vector4(pos.x, pos.y, pos.z, m));
                    b.BHVel.Add(new Vector4(vel.x, vel.y, vel.z, BodyType.BlackHole));
                    break;
                }
                case Tool.GasSmall:
                case Tool.GasMedium:
                case Tool.GasLarge:
                {
                    int n = Mathf.Max(2048, tool == Tool.GasSmall ? cap / 48 : tool == Tool.GasMedium ? cap / 24 : cap / 12);
                    float mass = tool == Tool.GasSmall ? 0.1f : tool == Tool.GasMedium ? 1f : 10f;
                    GalaxyBuilder.AddGasCloud(b, n, mass, ToolRadius(tool), 2e4f, pos, vel, spin, seed);
                    break;
                }
            }
            bool ok = _sim.Spawn(b);
            _sandboxMsg = ok
                ? Loc.F(Loc.T("{0} criado(a): {1} corpos", "{0} created: {1} bodies"), ToolName(tool), Loc.Count(b.Count))
                : Loc.T("Não cabe: escolha uma precisão maior ou esvazie o espaço", "No room: pick a higher precision or clear the space");
            _sandboxMsgTime = Time.time;
            return ok;
        }

        Vector3 WorldToUniverse(Vector3 w) => _universe.InverseTransformPoint(w);

        /// <summary>Velocidade (kly/Myr) a partir da seta: a ponta mostra onde o objeto estará em 100 milhões de anos.</summary>
        Vector3 VelocityFromArrow(Vector3 anchorW, Vector3 tipW) => (WorldToUniverse(tipW) - WorldToUniverse(anchorW)) / VelTime;

        void ShowPlacement(bool show, Vector3 at, Vector3 tip, bool arrow)
        {
            _placeMarker.gameObject.SetActive(show);
            _velGo.SetActive(show && arrow);
            if (!show) return;
            _placeMarker.position = at;
            _placeMarker.localScale = Vector3.one * (2f * ToolRadius(_tool) * _universe.lossyScale.x);
            if (arrow)
            {
                _velMesh.vertices = new[] { at, tip };
                _velMesh.bounds = new Bounds(at, Vector3.one * 100f);
            }
        }

        // ---------- VR ----------

        /// <summary>Gatilho direito fora do painel com um objeto escolhido. Devolve true se o gatilho foi usado aqui.</summary>
        bool SandboxVR(AppInput.Hand R)
        {
            if (!IsSandboxScenario || _tool == Tool.None || !R.Valid) { if (!_mousePlacing) ShowPlacement(false, default, default, false); _placing = false; return false; }
            var rot = _rig.rotation * R.Rotation;
            var tip = _rig.TransformPoint(R.Position) + rot * Vector3.forward * 0.06f;
            if (!_placing)
            {
                if (R.TriggerDown && !_panel.PointerValid)
                {
                    _placing = true;
                    _anchorWorld = tip;
                    _spinLocal = _universe.InverseTransformDirection(rot * Vector3.up);
                }
                ShowPlacement(!_panel.PointerValid, tip, tip, false);
                return _placing;
            }
            _tipWorld = tip;
            ShowPlacement(true, _anchorWorld, _tipWorld, true);
            if (!R.Trigger)
            {
                _placing = false;
                SpawnTool(_tool, WorldToUniverse(_anchorWorld), VelocityFromArrow(_anchorWorld, _tipWorld), _spinLocal);
            }
            return true;
        }

        // ---------- monitor ----------

        /// <summary>Plano pelo centro do universo, de frente para a câmera.</summary>
        bool MousePlanePoint(Vector2 mouse, out Vector3 world)
        {
            var ray = _cam.ScreenPointToRay(mouse);
            var plane = new Plane(-_cam.transform.forward, _universe.position);
            world = default;
            if (!plane.Raycast(ray, out float t)) return false;
            world = ray.GetPoint(t);
            return true;
        }

        /// <summary>Botão esquerdo fora do painel com um objeto escolhido. Devolve true se o mouse foi usado aqui.</summary>
        bool SandboxDesktop(Vector2 mouse, bool held, bool pressed, bool onPanel)
        {
            if (!IsSandboxScenario || _tool == Tool.None) { _mousePlacing = false; if (!_placing) ShowPlacement(false, default, default, false); return false; }
            bool hit = MousePlanePoint(mouse, out var w);
            if (!_mousePlacing)
            {
                if (pressed && !onPanel && hit)
                {
                    _mousePlacing = true;
                    _anchorWorld = w;
                    _spinLocal = _universe.InverseTransformDirection(_cam.transform.up);
                }
                ShowPlacement(hit && !onPanel, w, w, false);
                return _mousePlacing;
            }
            if (hit) _tipWorld = w;
            ShowPlacement(true, _anchorWorld, _tipWorld, true);
            if (!held)
            {
                _mousePlacing = false;
                SpawnTool(_tool, WorldToUniverse(_anchorWorld), VelocityFromArrow(_anchorWorld, _tipWorld), _spinLocal);
            }
            return true;
        }

        // ---------- painel ----------

        float DrawCreateTab(UiPanel p, float x, float w, float y, float hw, float tw)
        {
            if (!IsSandboxScenario)
            {
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Disponível no cenário Espaço vazio", "Available in the Empty space scenario"), 2.6f, UiPanel.TextDim);
                y += 6f;
                if (p.Button(new Rect(x, y, w, 9), Loc.T("Abrir o espaço vazio", "Open the empty space"), false, 2.8f)) LoadScenario(LargeMode ? Scenario.SandboxLarge : Scenario.Sandbox);
                return y + 12f;
            }
            p.Text(new Rect(x, y, w, 5), Loc.T("Objeto para colocar", "Object to place"), 3f, UiPanel.TextDim);
            y += 5.5f;
            var tools = new[] { Tool.GalaxySmall, Tool.GalaxyMedium, Tool.GalaxyLarge, Tool.GasSmall, Tool.GasMedium, Tool.GasLarge,
                                Tool.BHSmall, Tool.BHMedium, Tool.BHLarge, Tool.Globular, Tool.None };
            for (int i = 0; i < tools.Length; i++)
            {
                var r = new Rect(x + (i % 3) * (tw + 2f), y + (i / 3) * 10f, tw, 8.5f);
                if (p.Button(r, ToolName(tools[i]), _tool == tools[i], 2.2f)) { _tool = tools[i]; _placing = _mousePlacing = false; }
            }
            y += 40f;
            string how = _vr
                ? Loc.T("Gatilho: marca o lugar · arraste: velocidade · solte: cria", "Trigger: mark the spot · drag: velocity · release: create")
                : Loc.T("Clique: marca o lugar · arraste: velocidade · solte: cria", "Click: mark the spot · drag: velocity · release: create");
            p.Text(new Rect(x, y, w, 4.5f), how, 2.3f, UiPanel.TextDim);
            y += 4.5f;
            p.Text(new Rect(x, y, w, 4.5f), _vr
                ? Loc.T("A inclinação do controle define o eixo de rotação", "Controller tilt sets the spin axis")
                : Loc.T("O eixo de rotação aponta para cima na tela", "The spin axis points up on screen"), 2.3f, UiPanel.TextDim);
            y += 5f;
            if (_placing || _mousePlacing)
            {
                var v = VelocityFromArrow(_anchorWorld, _tipWorld);
                p.Text(new Rect(x, y, w, 4.5f), Loc.F(Loc.T("Velocidade: {0:0} km/s", "Speed: {0:0} km/s"), v.magnitude * Units.KmPerSecond), 2.6f, UiPanel.Accent);
            }
            else if (_sim != null)
                p.Text(new Rect(x, y, w, 4.5f), Loc.F(Loc.T("Espaço livre: {0} corpos", "Free space: {0} bodies"), Loc.Count(_sim.FreeGas + _sim.FreeOther + _sim.FreeBH)), 2.5f, UiPanel.TextDim);
            y += 5f;
            if (_sandboxMsg != "" && Time.time - _sandboxMsgTime < 6f) p.Text(new Rect(x, y, w, 4.5f), _sandboxMsg, 2.4f, UiPanel.Accent);
            y += 6f;
            if (p.Button(new Rect(x, y, w, 8), Loc.T("Esvaziar o espaço", "Clear the space"), false, 2.8f)) LoadScenario(_scenario);
            return y + 10f;
        }
    }
}
