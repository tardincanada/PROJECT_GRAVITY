using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Painel de comandos. No VR fica preso ao controle esquerdo (como uma prancheta na mão) e é operado
    /// pelo raio do controle direito com o gatilho. No monitor fica no lado esquerdo da tela e funciona com o mouse.
    /// </summary>
    public partial class GravityApp
    {
        UiPanel _panel;
        bool _panelVisible = true;
        bool _mouseHeldPrev, _pressOnPanel;
        Mesh _rayMesh;
        GameObject _rayGo;
        Transform _cursor;   // ponto onde o raio toca o painel (VR)

        const float PanelW = 100f, PanelH = 210f;

        void BuildPanel()
        {
            Font font = null;
            try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (font == null) try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }

            var go = new GameObject("Painel");
            _panel = go.AddComponent<UiPanel>();
            _panel.Width = PanelW; _panel.Height = PanelH;
            var boxMat = new Material(Shader.Find("Gravity/Overlay")) { renderQueue = 4000 };
            var textMat = new Material(Shader.Find("Gravity/Overlay")) { renderQueue = 4001 };
            textMat.SetFloat("_IsText", 1f);
            if (font != null) textMat.mainTexture = font.material.mainTexture;
            _panel.Init(font, boxMat, textMat);

            _rayGo = new GameObject("Raio do controle");
            _rayMesh = new Mesh { name = "Raio" };
            _rayMesh.MarkDynamic();
            _rayMesh.vertices = new Vector3[2];
            _rayMesh.colors = new[] { new Color(1f, 1f, 1f), new Color(0.3f, 0.6f, 1f) };
            _rayMesh.SetIndices(new[] { 0, 1 }, MeshTopology.Lines, 0);
            _rayGo.AddComponent<MeshFilter>().sharedMesh = _rayMesh;
            // raio e cursor por cima do painel (o painel também é desenhado por cima de tudo)
            var rayMat = new Material(Shader.Find("Gravity/Overlay")) { renderQueue = 4002 };
            _rayGo.AddComponent<MeshRenderer>().sharedMaterial = rayMat;
            var cur = new GameObject("Cursor");
            _cursor = cur.transform;
            cur.AddComponent<MeshFilter>().sharedMesh = SphereMesh(new Color(1f, 0.85f, 0.3f));
            cur.AddComponent<MeshRenderer>().sharedMaterial = new Material(Shader.Find("Gravity/Overlay")) { renderQueue = 4003 };
            _cursor.localScale = Vector3.one * 0.009f;
            cur.SetActive(false);
            _rayGo.SetActive(false);
        }

        // ---------- Posição ----------

        void PlacePanel()
        {
            bool show = _panelVisible && (!_vr || _input.Left.Valid);
            _panel.gameObject.SetActive(show);
            if (!show) return;
            if (_vr)
            {
                // acima do controle esquerdo, virado para os olhos
                var L = _input.Left;
                var hp = _rig.TransformPoint(L.Position);
                var hq = _rig.rotation * L.Rotation;
                Vector3 head = _cam.transform.position;
                var pos = hp + hq * new Vector3(0f, 0.06f, 0.02f) + Vector3.up * 0.13f;
                var look = pos - head;
                _panel.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look.normalized : Vector3.forward, Vector3.up));
                _panel.transform.localScale = Vector3.one * 0.0019f;   // 100 unidades = 19 cm de largura
            }
            else
            {
                // preso à câmera, no lado esquerdo da tela
                const float d = 0.5f;
                float halfH = d * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float halfW = halfH * _cam.aspect;
                float unit = Mathf.Min(2f * halfH * 0.96f / PanelH, 2f * halfW * 0.4f / PanelW);
                float margin = halfH * 0.03f;
                float x = -halfW + PanelW * unit * 0.5f + margin;
                var ct = _cam.transform;
                _panel.transform.SetPositionAndRotation(ct.position + ct.rotation * new Vector3(x, 0f, d), ct.rotation);
                _panel.transform.localScale = Vector3.one * unit;
            }
        }

        // ---------- Ponteiro ----------

        /// <summary>Mouse: cliques no painel; arrastar fora dele gira a vista. Devolve true se o arraste deve girar.</summary>
        bool DesktopPointer()
        {
            _rayGo.SetActive(false);
            _cursor.gameObject.SetActive(false);
            if (!AppInput.MouseState(out var mp, out bool held)) { _panel.PointerValid = false; return false; }
            bool pressed = held && !_mouseHeldPrev;
            _mouseHeldPrev = held;
            var ray = _cam.ScreenPointToRay(mp);
            Vector2 pp = default;
            bool onPanel = _panelVisible && _panel.gameObject.activeSelf && _panel.Raycast(ray, out pp, out _);
            if (pressed) _pressOnPanel = onPanel;
            _panel.PointerValid = onPanel;
            _panel.Pointer = pp;
            _panel.PressedThisFrame = pressed && onPanel;
            _panel.Held = held && onPanel && _pressOnPanel;
            if (SandboxDesktop(mp, held, pressed && !onPanel, onPanel)) return false;
            return held && !_pressOnPanel;
        }

        void VRPointer(AppInput.Hand R)
        {
            if (!R.Valid) { _panel.PointerValid = false; _rayGo.SetActive(false); _cursor.gameObject.SetActive(false); return; }
            var o = _rig.TransformPoint(R.AimValid ? R.AimPosition : R.Position);
            var dir = (_rig.rotation * (R.AimValid ? R.AimRotation : R.Rotation)) * Vector3.forward;
            var ray = new Ray(o, dir);
            Vector2 pp = default; float dist = 0f;
            bool onPanel = _panel.gameObject.activeSelf && _panel.Raycast(ray, out pp, out dist);
            _panel.PointerValid = onPanel;
            _panel.Pointer = pp;
            _panel.PressedThisFrame = onPanel && R.TriggerDown;
            _panel.Held = onPanel && R.Trigger;
            _rayGo.SetActive(true);
            _cursor.gameObject.SetActive(onPanel);
            if (onPanel) _cursor.position = o + dir * dist;
            _rayMesh.vertices = new[] { o, o + dir * (onPanel ? dist : 0.6f) };
            _rayMesh.bounds = new Bounds(o, Vector3.one * 4f);
        }

        // ---------- Conteúdo ----------

        enum Tab { Simulation, Layers, Create }
        Tab _tab = Tab.Simulation;

        void DrawPanel()
        {
            if (!_panel.gameObject.activeSelf) return;
            var p = _panel;
            p.Begin();
            p.Box(new Rect(0, 0, PanelW, PanelH), UiPanel.Bg, 0.1f);
            float x = 5f, w = PanelW - 10f, y = 4f;
            float hw = (w - 2f) / 2f, tw = (w - 2 * 2f) / 3f;

            p.Text(new Rect(x, y, w, 8), "Project Gravity", 5.2f, UiPanel.Accent, TextAnchor.MiddleLeft);
            y += 10f;

            // ---- tempo (sempre visível) ----
            p.Text(new Rect(x, y, w, 5), Loc.T("Tempo decorrido", "Elapsed time"), 3f, UiPanel.TextDim);
            y += 5.5f;
            string timeText = StarMode ? FormatYears((float)_starView.Time)
                : (_sim != null && Cosmic)
                ? Loc.F(Loc.T("z = {0:0.0} · universo com {1}", "z = {0:0.0} · universe {1} old"), 1f / Cosmology.ScaleFactor(Cosmology.TStart + _sim.TimeMyr) - 1f, Loc.Time(Cosmology.TStart + _sim.TimeMyr))
                : _sim != null ? Loc.Time(_sim.TimeMyr)
                : _scenario == Scenario.BlackHole ? Loc.F(Loc.T("{0:N0} M de tempo (GM/c³)", "{0:N0} M of time (GM/c³)"), _bhView.TimeM) : "-";
            p.Text(new Rect(x, y, w, 7), timeText, Cosmic ? 3.3f : 4.6f, UiPanel.TextCol);
            y += 8.5f;
            string speed = _paused ? Loc.T("Pausado", "Paused")
                : StarMode ? Loc.F(Loc.T("Ritmo automático ×{0:0.##} ({1} por segundo)", "Auto pace ×{0:0.##} ({1} per second)"), Speeds[_speedIndex] / Speeds[NormalSpeed], FormatYears(_starView.Model.Timescale(_starView.Time) * 0.25f * Speeds[_speedIndex] / Speeds[NormalSpeed]))
                : _scenario == Scenario.BlackHole ? Loc.F(Loc.T("Ritmo do disco: ×{0:0.##}", "Disk pace: ×{0:0.##}"), Speeds[_speedIndex] / Speeds[NormalSpeed])
                : Loc.Speed(Speeds[_speedIndex]);
            p.Text(new Rect(x, y, w, 5), speed, 3f, UiPanel.TextCol);
            y += 5f;
            bool slow = !_paused && _sim != null && _effSpeed < Speeds[_speedIndex] * 0.85f && Time.frameCount > 30;
            p.Text(new Rect(x, y, w, 4.5f), slow ? Loc.T("A GPU alcança ", "GPU keeps up with ") + Loc.Speed(_effSpeed) : "", 2.6f, UiPanel.Accent);
            y += 5.5f;
            float bw = (w - 3 * 2f) / 4f;
            if (p.Button(new Rect(x, y, bw, 9), _paused ? Loc.T("Seguir", "Play") : Loc.T("Pausar", "Pause"), _paused, 3f)) _paused = !_paused;
            if (p.Button(new Rect(x + (bw + 2f), y, bw, 9), "-", false, 5f)) _speedIndex = Mathf.Max(0, _speedIndex - 1);
            if (p.Button(new Rect(x + 2 * (bw + 2f), y, bw, 9), "+", false, 5f)) _speedIndex = Mathf.Min(Speeds.Length - 1, _speedIndex + 1);
            if (p.Button(new Rect(x + 3 * (bw + 2f), y, bw, 9), Loc.T("Normal", "Normal"), !_paused && _speedIndex == NormalSpeed, 3f))
            { _speedIndex = NormalSpeed; _paused = false; }
            y += 12f;

            // ---- abas ----
            if (p.Button(new Rect(x, y, tw, 8), Loc.T("Simulação", "Simulation"), _tab == Tab.Simulation, 2.8f)) _tab = Tab.Simulation;
            if (p.Button(new Rect(x + tw + 2f, y, tw, 8), Loc.T("Camadas", "Layers"), _tab == Tab.Layers, 2.8f)) _tab = Tab.Layers;
            if (p.Button(new Rect(x + 2 * (tw + 2f), y, tw, 8), Loc.T("Criar", "Create"), _tab == Tab.Create, 2.8f)) _tab = Tab.Create;
            y += 9f;
            p.Box(new Rect(x, y, w, 0.4f), UiPanel.ButtonOn, 0f);
            y += 3f;

            if (_tab == Tab.Simulation) y = DrawSimulationTab(p, x, w, y, hw, tw);
            else if (_tab == Tab.Layers) y = DrawLayersTab(p, x, w, y, hw, tw);
            else y = DrawCreateTab(p, x, w, y, hw, tw);

            // ---- situação ----
            y = PanelH - 14f;
            string status;
            if (_error != null) status = _error;
            else if (_sim == null) status = "";
            else
            {
                status = Loc.F(Loc.T("{0} corpos · {1:0.##} passos por quadro", "{0} bodies · {1:0.##} steps per frame"), Loc.Count(_sim.UsedBodies), _stepBudget);
                if (_sim.NGas > 0) status += Loc.F(Loc.T(" · passo {0:0.###} Ma", " · step {0:0.###} Myr"), _dt);
            }
            p.Text(new Rect(x, y, w, 5), status, 2.5f, _error != null ? new Color(1f, 0.5f, 0.4f) : UiPanel.TextDim);
            y += 5f;
            string hint = _vr
                ? Loc.T("Grip: segurar o universo · dois grips: zoom", "Grip: hold the universe · both grips: zoom")
                : Loc.T("Arraste: girar · roda: zoom · espaço: pausar", "Drag: rotate · wheel: zoom · space: pause");
            p.Text(new Rect(x, y, w, 5), hint, 2.4f, UiPanel.TextDim);
            p.End();
        }

        float DrawSimulationTab(UiPanel p, float x, float w, float y, float hw, float tw)
        {
            p.Text(new Rect(x, y, w, 5), Loc.T("Modo", "Mode"), 3f, UiPanel.TextDim);
            y += 5.5f;
            bool bhMode = _scenario == Scenario.BlackHole;
            float mw = (w - 3 * 1.5f) / 4f;
            if (p.Button(new Rect(x, y, mw, 9), Loc.T("1 milhão a.l.", "1 million ly"), !LargeMode && !bhMode && !StarMode, 2.0f) && (LargeMode || bhMode || StarMode)) LoadScenario(Scenario.Collision);
            if (p.Button(new Rect(x + (mw + 1.5f), y, mw, 9), Loc.T("50 milhões a.l.", "50 million ly"), LargeMode, 2.0f) && !LargeMode) { _precision = 0; LoadScenario(Scenario.Cluster); }
            if (p.Button(new Rect(x + 2 * (mw + 1.5f), y, mw, 9), Loc.T("Buraco negro", "Black hole"), bhMode, 2.0f) && !bhMode) LoadScenario(Scenario.BlackHole);
            if (p.Button(new Rect(x + 3 * (mw + 1.5f), y, mw, 9), Loc.T("Estrela", "Star"), StarMode, 2.0f) && !StarMode) LoadScenario(Scenario.StarLife);
            y += 11f;
            if (bhMode) return DrawBlackHoleControls(p, x, w, y, hw, tw);
            if (StarMode) return DrawStarControls(p, x, w, y, hw, tw);
            p.Text(new Rect(x, y, w, 5), Loc.T("Cenário", "Scenario"), 3f, UiPanel.TextDim);
            y += 5.5f;
            if (!LargeMode)
            {
                if (p.Button(new Rect(x, y, hw, 9), Loc.T("Galáxia", "Galaxy"), _scenario == Scenario.Isolated, 2.7f)) LoadScenario(Scenario.Isolated);
                if (p.Button(new Rect(x + hw + 2f, y, hw, 9), Loc.T("Colisão", "Collision"), _scenario == Scenario.Collision, 2.7f)) LoadScenario(Scenario.Collision);
                y += 11f;
                if (p.Button(new Rect(x, y, hw, 9), Loc.T("Gás primordial", "Primordial gas"), _scenario == Scenario.Primordial, 2.6f)) LoadScenario(Scenario.Primordial);
                if (p.Button(new Rect(x + hw + 2f, y, hw, 9), Loc.T("Espaço vazio", "Empty space"), _scenario == Scenario.Sandbox, 2.6f)) { LoadScenario(Scenario.Sandbox); _tab = Tab.Create; }
            }
            else
            {
                if (p.Button(new Rect(x, y, tw, 9), Loc.T("12 galáxias", "12 galaxies"), _scenario == Scenario.Cluster, 2.5f)) LoadScenario(Scenario.Cluster);
                if (p.Button(new Rect(x + tw + 2f, y, tw, 9), Loc.T("Teia cósmica", "Cosmic web"), _scenario == Scenario.CosmicWeb, 2.5f)) LoadScenario(Scenario.CosmicWeb);
                if (p.Button(new Rect(x + 2 * (tw + 2f), y, tw, 9), Loc.T("Espaço vazio", "Empty space"), _scenario == Scenario.SandboxLarge, 2.5f)) { LoadScenario(Scenario.SandboxLarge); _tab = Tab.Create; }
                y += 11f;
            }
            y += 11f;
            if (p.Button(new Rect(x, y, hw, 9), Loc.T("Recomeçar", "Restart"), false, 2.8f)) LoadScenario(_scenario);
            if (p.Button(new Rect(x + hw + 2f, y, hw, 9), Loc.T("Centralizar", "Recenter"), false, 2.8f)) ResetView();
            y += 11f;
            // semente: o mesmo número repete o mesmo começo; "Nova" sorteia outro universo
            float sw4 = (w - 3 * 2f) / 4f;
            p.Text(new Rect(x, y, sw4 * 1.6f, 8), Loc.F(Loc.T("Semente {0}", "Seed {0}"), Seed), 2.6f, UiPanel.TextCol);
            if (p.Button(new Rect(x + sw4 * 1.6f + 2f, y, sw4 * 0.7f, 8), "-", false, 4f)) { Seed = Mathf.Max(0, Seed - 1); LoadScenario(_scenario); }
            if (p.Button(new Rect(x + sw4 * 2.3f + 4f, y, sw4 * 0.7f, 8), "+", false, 4f)) { Seed++; LoadScenario(_scenario); }
            if (p.Button(new Rect(x + sw4 * 3f + 6f, y, sw4, 8), Loc.T("Nova", "New"), false, 2.8f)) { Seed = UnityEngine.Random.Range(1, 100000); LoadScenario(_scenario); }
            y += 10f;
            if (_scenario == Scenario.Primordial)
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Hidrogênio 75%, hélio 25%, lítio em traços", "Hydrogen 75%, helium 25%, traces of lithium"), 2.5f, UiPanel.TextDim);
            y += 5f;
            if (_sim != null && _sim.NBH > 0)
            {
                string bh = Loc.F(Loc.T("Buracos negros: {0} · maior {1} · acreção {2:0}% de Eddington", "Black holes: {0} · largest {1} · accretion {2:0}% of Eddington"),
                    _sim.BHAlive, FormatSolarMass(_sim.BHMaxMassSun), _sim.BHMaxEdd * 100f);
                p.Text(new Rect(x, y, w, 4.5f), bh, 2.3f, UiPanel.TextDim);
            }
            y += 6f;

            p.Text(new Rect(x, y, w, 5), Loc.T("Precisão (corpos simulados)", "Precision (simulated bodies)"), 3f, UiPanel.TextDim);
            y += 5.5f;
            var prec = Precisions;
            float pw = (w - (prec.Length - 1) * 2f) / prec.Length;
            for (int i = 0; i < prec.Length; i++)
            {
                string label = prec[i] >= 1000000 ? Loc.T("1 milhão", "1 million") : Loc.F(Loc.T("{0} mil", "{0}k"), prec[i] / 1024);
                if (p.Button(new Rect(x + i * (pw + 2f), y, pw, 9), label, _precision == i, 2.8f) && _precision != i)
                {
                    _precision = i;
                    LoadScenario(_scenario);
                }
            }
            y += 12f;

            p.Text(new Rect(x, y, w, 5), Loc.T("Mostrar", "Show"), 3f, UiPanel.TextDim);
            y += 5.5f;
            if (p.Button(new Rect(x, y, tw, 9), Loc.T("Mat. escura", "Dark matter"), _particles.ShowDark, 2.6f)) _particles.ShowDark = !_particles.ShowDark;
            if (p.Button(new Rect(x + tw + 2f, y, tw, 9), Loc.T("Poeira", "Dust"), _particles.ShowDust, 2.6f)) _particles.ShowDust = !_particles.ShowDust;
            if (p.Button(new Rect(x + 2 * (tw + 2f), y, tw, 9), (LargeMode ? Loc.T("Limite 50 Mly", "50 Mly edge") : Loc.T("Limite 1 Mly", "1 Mly edge")), _showBoundary, 2.6f)) _showBoundary = !_showBoundary;
            y += 12f;

            if (p.Button(new Rect(x, y, hw, 8), "Português", Loc.Lang == Loc.Pt, 2.8f)) Loc.Lang = Loc.Pt;
            if (p.Button(new Rect(x + hw + 2f, y, hw, 8), "English", Loc.Lang == Loc.En, 2.8f)) Loc.Lang = Loc.En;
            return y + 10f;
        }

        float DrawLayersTab(UiPanel p, float x, float w, float y, float hw, float tw)
        {
            p.Text(new Rect(x, y, w, 5), Loc.T("O que a cor mostra", "What the color shows"), 3f, UiPanel.TextDim);
            y += 5.5f;
            for (int i = 0; i < 7; i++)
            {
                var l = (Layer)i;
                var r = new Rect(x + (i % 3) * (tw + 2f), y + (i / 3) * 11f, tw, 9);
                if (p.Button(r, LayerField.Name(l), _particles.Layer == l, 2.5f)) _particles.Layer = l;
            }
            y += 34f;

            y = DrawBandRow(p, x, w, y);
            p.Text(new Rect(x, y, w, 5), Loc.T("Desenho", "Rendering"), 3f, UiPanel.TextDim);
            y += 5.5f;
            if (p.Button(new Rect(x, y, hw, 8), Loc.T("Partículas", "Particles"), !_voxelView, 2.8f)) _voxelView = false;
            if (p.Button(new Rect(x + hw + 2f, y, hw, 8), Cosmic ? Loc.T("Voxels (não na teia)", "Voxels (not in web)") : Loc.T("Voxels", "Voxels"), _voxelView && !Cosmic, 2.4f) && !Cosmic) _voxelView = true;
            y += 10f;
            if (_voxelView && _voxels != null)
            {
                float qw = (w - 3 * 2f) / 4f;
                p.Text(new Rect(x, y, qw * 2, 8), Loc.T("Brilho", "Brightness"), 2.6f, UiPanel.TextDim);
                if (p.Button(new Rect(x + qw * 2 + 4f, y, qw, 8), "-", false, 4f)) _voxels.Brightness /= 1.5f;
                if (p.Button(new Rect(x + qw * 3 + 6f, y, qw, 8), "+", false, 4f)) _voxels.Brightness *= 1.5f;
                y += 9.5f;
                p.Text(new Rect(x, y, qw * 2, 8), Loc.T("Opacidade", "Opacity"), 2.6f, UiPanel.TextDim);
                if (p.Button(new Rect(x + qw * 2 + 4f, y, qw, 8), "-", false, 4f)) _voxels.Opacity /= 1.5f;
                if (p.Button(new Rect(x + qw * 3 + 6f, y, qw, 8), "+", false, 4f)) _voxels.Opacity *= 1.5f;
                y += 10f;
            }

            p.Text(new Rect(x, y, w, 5), Loc.T("Escala", "Scale"), 3f, UiPanel.TextDim);
            y += 5.5f;
            if (p.Button(new Rect(x, y, hw, 8), Loc.T("Linear", "Linear"), !_particles.LogScale, 2.8f)) _particles.LogScale = false;
            if (p.Button(new Rect(x + hw + 2f, y, hw, 8), Loc.T("Logarítmica", "Logarithmic"), _particles.LogScale, 2.8f)) _particles.LogScale = true;
            y += 12f;

            var layer = _particles.Layer;
            if (layer == Layer.Normal)
            {
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Estrelas: azul jovem, amarelo velho", "Stars: blue young, yellow old"), 2.5f, UiPanel.TextDim);
                y += 5f;
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Gás: azul frio, rosa morno, laranja quente", "Gas: blue cold, pink warm, orange hot"), 2.5f, UiPanel.TextDim);
                y += 5f;
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Pontos dourados: aglomerados globulares", "Golden dots: globular clusters"), 2.5f, UiPanel.TextDim);
                return y + 6f;
            }
            // legenda: barra de cores com os extremos e a unidade
            p.Gradient(new Rect(x, y, w, 4f), LayerField.Ramp);
            y += 5f;
            var range = LayerField.RangeFor(layer, _particles.LogScale);
            p.Text(new Rect(x, y, w * 0.5f, 4.5f), FormatValue(range.Min, _particles.LogScale), 2.5f, UiPanel.TextCol, TextAnchor.MiddleLeft);
            p.Text(new Rect(x + w * 0.5f, y, w * 0.5f, 4.5f), FormatValue(range.Max, _particles.LogScale), 2.5f, UiPanel.TextCol, TextAnchor.MiddleRight);
            y += 5f;
            p.Text(new Rect(x, y, w, 4.5f), LayerField.Unit(layer), 2.5f, UiPanel.TextDim);
            y += 5f;
            if (layer == Layer.Temperature)
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Só o gás tem temperatura", "Only gas has a temperature"), 2.4f, UiPanel.TextDim);
            else if (layer == Layer.Speed)
                p.Text(new Rect(x, y, w, 4.5f), Loc.T("Em relação ao centro da simulação", "Relative to the simulation center"), 2.4f, UiPanel.TextDim);
            return y + 6f;
        }

        float DrawBlackHoleControls(UiPanel p, float x, float w, float y, float hw, float tw)
        {
            p.Text(new Rect(x, y, w, 5), Loc.T("Buraco negro de perto (Schwarzschild)", "Black hole up close (Schwarzschild)"), 3f, UiPanel.TextDim);
            y += 5.5f;
            if (p.Button(new Rect(x, y, tw, 9), Loc.T("Disco", "Disk"), _bhView.Disk, 2.7f)) _bhView.Disk = !_bhView.Disk;
            if (p.Button(new Rect(x + tw + 2f, y, tw, 9), Loc.T("Redshift", "Redshift"), _bhView.Redshift, 2.7f)) _bhView.Redshift = !_bhView.Redshift;
            if (p.Button(new Rect(x + 2 * (tw + 2f), y, tw, 9), Loc.T("Centralizar", "Recenter"), false, 2.7f)) ResetView();
            y += 11f;
            float qw = (w - 3 * 2f) / 4f;
            p.Text(new Rect(x, y, qw * 2, 8), Loc.T("Exposição", "Exposure"), 2.6f, UiPanel.TextDim);
            if (p.Button(new Rect(x + qw * 2 + 4f, y, qw, 8), "-", false, 4f)) _bhView.Exposure /= 1.5f;
            if (p.Button(new Rect(x + qw * 3 + 6f, y, qw, 8), "+", false, 4f)) _bhView.Exposure *= 1.5f;
            y += 10f;
            y = DrawBandRow(p, x, w, y);
            float dist = _universe.InverseTransformPoint(_cam.transform.position).magnitude;
            p.Text(new Rect(x, y, w, 4.5f), Loc.F(Loc.T("Você está a {0:0.0} M do centro (horizonte: 2 M)", "You are {0:0.0} M from the center (horizon: 2 M)"), dist), 2.5f, UiPanel.Accent);
            y += 5f;
            string[] info =
            {
                Loc.T("Sombra escura: a luz que entra no horizonte não sai", "Dark shadow: light entering the horizon never leaves"),
                Loc.T("Anel fino: luz que deu voltas na esfera de fótons (3 M)", "Thin ring: light that circled the photon sphere (3 M)"),
                Loc.T("Disco de 6 M a 20 M; o lado que vem até você é mais claro", "Disk from 6 M to 20 M; the side coming at you is brighter"),
                Loc.T("e mais azul (Doppler); perto do horizonte, mais vermelho", "and bluer (Doppler); near the horizon, redder"),
                Loc.T("Estrelas do fundo aparecem distorcidas (lente)", "Background stars look distorted (lensing)"),
            };
            foreach (var s in info) { p.Text(new Rect(x, y, w, 4.5f), s, 2.3f, UiPanel.TextDim); y += 4.6f; }
            y += 3f;
            if (p.Button(new Rect(x, y, hw, 8), "Português", Loc.Lang == Loc.Pt, 2.8f)) Loc.Lang = Loc.Pt;
            if (p.Button(new Rect(x + hw + 2f, y, hw, 8), "English", Loc.Lang == Loc.En, 2.8f)) Loc.Lang = Loc.En;
            return y + 10f;
        }

        /// <summary>Faixa do espectro (rádio, infravermelho, visível, ultravioleta, raios X), com uma linha explicando o que aparece.</summary>
        float DrawBandRow(UiPanel p, float x, float w, float y)
        {
            p.Text(new Rect(x, y, w, 5), Loc.T("Faixa do espectro", "Spectral band"), 3f, UiPanel.TextDim);
            y += 5.5f;
            string[] names = { Loc.T("Rádio", "Radio"), Loc.T("IV", "IR"), Loc.T("Visível", "Visible"), "UV", Loc.T("Raios X", "X-rays") };
            float bw = (w - 4 * 1.5f) / 5f;
            for (int i = 0; i < 5; i++)
                if (p.Button(new Rect(x + i * (bw + 1.5f), y, bw, 8), names[i], _particles.Band == i, 2.3f)) { _particles.Band = i; _bhView.Band = i; }
            y += 9.5f;
            string[] what =
            {
                Loc.T("Hidrogênio neutro frio (21 cm); estrelas somem", "Cold neutral hydrogen (21 cm); stars vanish"),
                Loc.T("Estrelas velhas e poeira morna; a poeira quase não tapa", "Old stars and warm dust; dust barely blocks"),
                Loc.T("O que o olho veria", "What the eye would see"),
                Loc.T("Estrelas jovens e quentes; a poeira tapa mais", "Young hot stars; dust blocks more"),
                Loc.T("Gás de milhões de graus e buracos negros comendo", "Million-degree gas and feeding black holes"),
            };
            p.Text(new Rect(x, y, w, 4.5f), what[Mathf.Clamp(_particles.Band, 0, 4)] + (_particles.Band != 2 ? Loc.T(" (cores falsas)", " (false colors)") : ""), 2.3f, UiPanel.Accent);
            return y + 6f;
        }

        float DrawStarControls(UiPanel p, float x, float w, float y, float hw, float tw)
        {
            var m = _starView.Model;
            float t = (float)_starView.Time;
            p.Text(new Rect(x, y, w, 5), Loc.T("Nascimento e morte de uma estrela", "Birth and death of a star"), 3f, UiPanel.TextDim);
            y += 5.5f;
            // parâmetros: muda e recomeça
            float lw = w * 0.5f, bw = (w - lw - 2 * 2f) / 2f;
            void Row(string label, string value, ref int idx, int count)
            {
                p.Text(new Rect(x, y, lw, 8), label + ": " + value, 2.5f, UiPanel.TextCol);
                if (p.Button(new Rect(x + lw + 2f, y, bw, 8), "-", false, 4f) && idx > 0) { idx--; LoadScenario(Scenario.StarLife); }
                if (p.Button(new Rect(x + lw + bw + 4f, y, bw, 8), "+", false, 4f) && idx < count - 1) { idx++; LoadScenario(Scenario.StarLife); }
                y += 9.5f;
            }
            Row(Loc.T("Massa da estrela", "Star mass"), Loc.F("{0:0.#} Msol", StarMasses[StarMassIdx]), ref StarMassIdx, StarMasses.Length);
            Row(Loc.T("Metalicidade", "Metallicity"), Loc.F(Loc.T("{0:0.#} × Sol", "{0:0.#} × Sun"), StarMetals[StarMetalIdx]), ref StarMetalIdx, StarMetals.Length);
            string[] rot = { Loc.T("muito baixa", "very low"), Loc.T("baixa", "low"), Loc.T("média", "medium"), Loc.T("alta", "high"), Loc.T("muito alta", "very high") };
            Row(Loc.T("Rotação da nuvem", "Cloud rotation"), rot[StarRotIdx], ref StarRotIdx, StarRotations.Length);
            float sw4 = (w - 3 * 2f) / 4f;
            p.Text(new Rect(x, y, sw4 * 1.6f, 8), Loc.F(Loc.T("Semente {0}", "Seed {0}"), Seed), 2.5f, UiPanel.TextCol);
            if (p.Button(new Rect(x + sw4 * 1.6f + 2f, y, sw4 * 0.7f, 8), "-", false, 4f)) { Seed = Mathf.Max(0, Seed - 1); LoadScenario(Scenario.StarLife); }
            if (p.Button(new Rect(x + sw4 * 2.3f + 4f, y, sw4 * 0.7f, 8), "+", false, 4f)) { Seed++; LoadScenario(Scenario.StarLife); }
            if (p.Button(new Rect(x + sw4 * 3f + 6f, y, sw4, 8), Loc.T("Nova", "New"), false, 2.8f)) { Seed = UnityEngine.Random.Range(1, 100000); LoadScenario(Scenario.StarLife); }
            y += 10f;
            if (p.Button(new Rect(x, y, hw, 8), Loc.T("Recomeçar", "Restart"), false, 2.8f)) LoadScenario(Scenario.StarLife);
            if (p.Button(new Rect(x + hw + 2f, y, hw, 8), Loc.T("Centralizar", "Recenter"), false, 2.8f)) ResetView();
            y += 10.5f;

            // situação
            p.Text(new Rect(x, y, w, 5), m.Phase(t), 3.2f, UiPanel.Accent);
            y += 5.5f;
            float L = StarLifeView.Luminosity(m, t);
            p.Text(new Rect(x, y, w, 4.5f), Loc.F(Loc.T("Estrela: {0:0.##} Msol · {1:N0} K · {2} sóis de brilho", "Star: {0:0.##} Msun · {1:N0} K · {2} suns bright"),
                m.MassAt(t), m.TeffAt(t), L >= 1000 ? L.ToString("0.#e+0", Loc.Culture) : L.ToString("0.##", Loc.Culture)), 2.3f, UiPanel.TextCol);
            y += 4.6f;
            float rs = m.RadiusAt(t);
            p.Text(new Rect(x, y, w, 4.5f), rs > 0.05f ? Loc.F(Loc.T("Raio: {0:0.##} UA", "Radius: {0:0.##} AU"), rs) : Loc.F(Loc.T("Raio: {0:0.##} raios do Sol", "Radius: {0:0.##} solar radii"), rs / 0.00465f), 2.3f, UiPanel.TextDim);
            y += 4.6f;
            p.Text(new Rect(x, y, w, 4.5f), Loc.F(Loc.T("Vida na sequência principal: {0}", "Main-sequence life: {0}"), FormatYears(m.TMainSeq)), 2.3f, UiPanel.TextDim);
            y += 5.5f;
            // planetas
            int shown = 0, alive = 0, letter = 0;
            foreach (var pl in m.Planets) if ((pl.Alive || pl.Ejected) && pl.Mass > 0.05f * StarModel.EarthMass) alive++;
            p.Text(new Rect(x, y, w, 4.5f), alive == 0
                ? (m.Metallicity <= 0.01f ? Loc.T("Sem metais não há poeira: nenhum planeta", "No metals, no dust: no planets") : Loc.T("Planetas ainda em formação", "Planets still forming"))
                : Loc.F(Loc.T("Planetas: {0}", "Planets: {0}"), alive), 2.5f, UiPanel.TextCol);
            y += 4.8f;
            foreach (var pl in m.Planets)
            {
                if (!(pl.Alive || pl.Ejected) || pl.Mass <= 0.05f * StarModel.EarthMass) continue;
                string id = StarLifeView.Letter(letter++);   // a mesma letra do rótulo ao lado do planeta
                if (shown >= 9) continue;
                shown++;
                float me = pl.Mass / StarModel.EarthMass;
                string kind = pl.Mass >= 50 * StarModel.EarthMass ? Loc.T("gigante gasoso", "gas giant") : (pl.Icy && me >= 10 ? Loc.T("gigante de gelo", "ice giant") : (me >= 2 ? Loc.T("super-Terra", "super-Earth") : Loc.T("rochoso", "rocky")));
                string massTxt = me >= 50 ? Loc.F(Loc.T("{0:0.##} Júpiter", "{0:0.##} Jupiter"), pl.Mass / StarModel.JupiterMass) : Loc.F(Loc.T("{0:0.##} Terras", "{0:0.##} Earths"), me);
                string extra = pl.Ejected ? Loc.T(" · escapando", " · escaping") : (StarLifeView.IsHabitable(m, pl.A) ? Loc.T(" · zona habitável", " · habitable zone") : "");
                p.Text(new Rect(x, y, w, 4.2f), Loc.F("{4} · {0:0.##} UA · {1} · {2}{3}", pl.A, kind, massTxt, extra, id), 2.2f, StarLifeView.IsHabitable(m, pl.A) ? new Color(0.5f, 1f, 0.6f) : UiPanel.TextDim);
                y += 3.6f;
            }
            return y + 2f;
        }

        static string FormatYears(float y)
        {
            if (y >= 1e9f) return Loc.F(Loc.T("{0:0.##} bilhões de anos", "{0:0.##} billion years"), y / 1e9f);
            if (y >= 1e6f) return Loc.F(Loc.T("{0:0.##} milhões de anos", "{0:0.##} million years"), y / 1e6f);
            if (y >= 1e3f) return Loc.F(Loc.T("{0:N0} mil anos", "{0:N0} thousand years"), y / 1e3f);
            if (y >= 1f) return Loc.F(Loc.T("{0:0} anos", "{0:0} years"), y);
            return Loc.F(Loc.T("{0:0} dias", "{0:0} days"), y * 365.25f);
        }

        static string FormatSolarMass(float m)
        {
            if (m >= 1e9f) return Loc.F(Loc.T("{0:0.0} bilhões Msol", "{0:0.0} billion Msun"), m / 1e9f);
            return Loc.F(Loc.T("{0:0} milhões Msol", "{0:0} million Msun"), m / 1e6f);
        }

        static string FormatValue(float v, bool log)
        {
            if (v == 0f) return "0";
            if (log || v < 0.001f || v >= 1e5f)
            {
                int e = Mathf.RoundToInt(Mathf.Log10(v));
                if (Mathf.Abs(v - Mathf.Pow(10f, e)) < 1e-3f * v) return "10^" + e;
                return v.ToString("0.#e+0", Loc.Culture);
            }
            return v < 1f ? v.ToString("0.####", Loc.Culture) : Loc.F("{0:N0}", v);
        }
    }
}