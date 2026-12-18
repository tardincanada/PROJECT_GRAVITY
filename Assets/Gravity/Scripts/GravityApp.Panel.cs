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

        const float PanelW = 100f, PanelH = 148f;

        void BuildPanel()
        {
            Font font = null;
            try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (font == null) try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }

            var go = new GameObject("Painel");
            _panel = go.AddComponent<UiPanel>();
            _panel.Width = PanelW; _panel.Height = PanelH;
            _panel.Init(font, _unlit);

            _rayGo = new GameObject("Raio do controle");
            _rayMesh = new Mesh { name = "Raio" };
            _rayMesh.MarkDynamic();
            _rayMesh.vertices = new Vector3[2];
            _rayMesh.colors = new[] { new Color(1f, 1f, 1f), new Color(0.3f, 0.6f, 1f) };
            _rayMesh.SetIndices(new[] { 0, 1 }, MeshTopology.Lines, 0);
            _rayGo.AddComponent<MeshFilter>().sharedMesh = _rayMesh;
            _rayGo.AddComponent<MeshRenderer>().sharedMaterial = _unlit;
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
                _panel.transform.localScale = Vector3.one * 0.0021f;   // 100 unidades = 21 cm de largura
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
            return held && !_pressOnPanel;
        }

        void VRPointer(AppInput.Hand R)
        {
            if (!R.Valid) { _panel.PointerValid = false; _rayGo.SetActive(false); return; }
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
            _rayMesh.vertices = new[] { o, o + dir * (onPanel ? dist : 0.6f) };
            _rayMesh.bounds = new Bounds(o, Vector3.one * 4f);
        }

        // ---------- Conteúdo ----------

        void DrawPanel()
        {
            if (!_panel.gameObject.activeSelf) return;
            var p = _panel;
            p.Begin();
            p.Box(new Rect(0, 0, PanelW, PanelH), UiPanel.Bg, 0.1f);
            float x = 5f, w = PanelW - 10f, y = 4f;

            p.Text(new Rect(x, y, w, 8), "Project Gravity", 5.2f, UiPanel.Accent, TextAnchor.MiddleLeft);
            y += 10f;

            // ---- tempo ----
            p.Text(new Rect(x, y, w, 5), Loc.T("Tempo decorrido", "Elapsed time"), 3f, UiPanel.TextDim);
            y += 5.5f;
            p.Text(new Rect(x, y, w, 7), _sim != null ? Loc.Time(_sim.TimeMyr) : "-", 4.6f, UiPanel.TextCol);
            y += 8.5f;
            string speed = _paused ? Loc.T("Pausado", "Paused") : Loc.Speed(Speeds[_speedIndex]);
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
            y += 13f;

            // ---- cenário ----
            p.Text(new Rect(x, y, w, 5), Loc.T("Cenário", "Scenario"), 3f, UiPanel.TextDim);
            y += 5.5f;
            float hw = (w - 2f) / 2f;
            if (p.Button(new Rect(x, y, hw, 9), Loc.T("Galáxia isolada", "Single galaxy"), _scenario == Scenario.Isolated, 2.8f)) LoadScenario(Scenario.Isolated);
            if (p.Button(new Rect(x + hw + 2f, y, hw, 9), Loc.T("Colisão", "Collision"), _scenario == Scenario.Collision, 2.8f)) LoadScenario(Scenario.Collision);
            y += 11f;
            if (p.Button(new Rect(x, y, hw, 9), Loc.T("Recomeçar", "Restart"), false, 2.8f)) LoadScenario(_scenario);
            if (p.Button(new Rect(x + hw + 2f, y, hw, 9), Loc.T("Centralizar", "Recenter"), false, 2.8f)) ResetView();
            y += 13f;

            // ---- precisão ----
            p.Text(new Rect(x, y, w, 5), Loc.T("Precisão (corpos simulados)", "Precision (simulated bodies)"), 3f, UiPanel.TextDim);
            y += 5.5f;
            float tw = (w - 2 * 2f) / 3f;
            for (int i = 0; i < PrecisionBodies.Length; i++)
            {
                string label = Loc.F(Loc.T("{0} mil", "{0}k"), PrecisionBodies[i] / 1024);
                if (p.Button(new Rect(x + i * (tw + 2f), y, tw, 9), label, _precision == i, 3f) && _precision != i)
                {
                    _precision = i;
                    LoadScenario(_scenario);
                }
            }
            y += 13f;

            // ---- visualização ----
            p.Text(new Rect(x, y, w, 5), Loc.T("Mostrar", "Show"), 3f, UiPanel.TextDim);
            y += 5.5f;
            if (p.Button(new Rect(x, y, hw, 9), Loc.T("Matéria escura", "Dark matter"), _particles.ShowDark, 2.8f)) _particles.ShowDark = !_particles.ShowDark;
            if (p.Button(new Rect(x + hw + 2f, y, hw, 9), Loc.T("Limite 1 Mly", "1 Mly boundary"), _showBoundary, 2.8f)) _showBoundary = !_showBoundary;
            y += 13f;

            // ---- idioma ----
            if (p.Button(new Rect(x, y, hw, 8), "Português", Loc.Lang == Loc.Pt, 2.8f)) Loc.Lang = Loc.Pt;
            if (p.Button(new Rect(x + hw + 2f, y, hw, 8), "English", Loc.Lang == Loc.En, 2.8f)) Loc.Lang = Loc.En;
            y += 11f;

            // ---- situação ----
            string status;
            if (_error != null) status = _error;
            else if (_sim == null) status = "";
            else status = Loc.F(Loc.T("{0} corpos · {1:0.##} passos por quadro", "{0} bodies · {1:0.##} steps per frame"), Loc.Count(_sim.Active), _stepBudget);
            p.Text(new Rect(x, y, w, 5), status, 2.5f, _error != null ? new Color(1f, 0.5f, 0.4f) : UiPanel.TextDim);
            y += 5f;
            string hint = _vr
                ? Loc.T("Grip: segurar o universo · dois grips: zoom", "Grip: hold the universe · both grips: zoom")
                : Loc.T("Arraste: girar · roda: zoom · espaço: pausar", "Drag: rotate · wheel: zoom · space: pause");
            p.Text(new Rect(x, y, w, 5), hint, 2.4f, UiPanel.TextDim);
            p.End();
        }
    }
}
