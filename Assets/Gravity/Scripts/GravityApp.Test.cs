using System.IO;
using UnityEngine;

namespace Gravity
{
    /// <summary>Ganchos para os testes automáticos (Editor/SimTest): avançar a simulação e fotografar a vista do monitor.</summary>
    public partial class GravityApp
    {
        public NBodySim Sim => _sim;
        public int Precision { get => _precision; set => _precision = Mathf.Clamp(value, 0, PrecisionBodies.Length - 1); }

        public Layer TestLayer { get => _particles.Layer; set => _particles.Layer = value; }
        public bool TestLogScale { get => _particles.LogScale; set => _particles.LogScale = value; }
        public bool TestDust { get => _particles.ShowDust; set => _particles.ShowDust = value; }
        public void TestTab(int tab) => _tab = (Tab)tab;
        public bool TestVoxels { get => _voxelView; set => _voxelView = value; }
        public BlackHoleView TestBH => _bhView;
        public StarLifeView TestStar => _starView;

        /// <summary>Leva o modo estrela até o tempo t (anos) e ajusta o zoom, como se o jogo tivesse rodado até lá.</summary>
        public void TestStarTo(double t)
        {
            float dt = Mathf.Max(0f, (float)(t - _starView.Time));
            float r = _starView.Step(dt, 1f);
            _universe.localScale = Vector3.one * (1.1f / r);
        }
        public int TestBand { get => _particles.Band; set { _particles.Band = value; _bhView.Band = value; } }
        public void TestTool(Tool t) => _tool = t;

        /// <summary>Avança até o tempo dado (Myr), com o passo escolhido como no jogo (Courant lido a cada 10 passos).</summary>
        public void TestAdvanceTo(double timeMyr)
        {
            if (_sim == null) return;
            while (_sim.TimeMyr < timeMyr - 1e-6)
            {
                _sim.ReadCourantNow();
                float dt = ChooseDt(_sim);
                int n = Mathf.Max(1, Mathf.Min(10, Mathf.FloorToInt((float)((timeMyr - _sim.TimeMyr) / dt + 1e-4))));
                if ((timeMyr - _sim.TimeMyr) < dt) dt = (float)(timeMyr - _sim.TimeMyr);
                _sim.Step(dt, n);
            }
            _speedIndex = NormalSpeed;
            _effSpeed = Speeds[NormalSpeed];
        }

        public void TestStep(int steps)
        {
            _sim?.Step(Dt, steps);
            _speedIndex = NormalSpeed;
            _effSpeed = Speeds[NormalSpeed];
        }

        /// <summary>Desenha a vista do monitor (com o painel) num arquivo PNG.</summary>
        public void TestRender(string path, int width, int height, float yaw, float pitch, float dist, bool panel = true)
        {
            if (_sim != null) { _sim.RequestBlackHoleInfo(); UnityEngine.Rendering.AsyncGPUReadback.WaitAllRequests(); }
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            _cam.targetTexture = rt;
            _yaw = yaw; _pitch = pitch; _camDist = dist;
            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _cam.transform.localRotation = rot;
            _cam.transform.localPosition = _universe.position - rot * Vector3.forward * _camDist;
            UpdateLayer();
            _boundary.gameObject.SetActive(_showBoundary && _scenario != Scenario.BlackHole && _scenario != Scenario.StarLife);
            if (_scenario == Scenario.BlackHole) { _bhView.UpdateView(0f, 0f); _particles.gameObject.SetActive(false); }
            if (_scenario == Scenario.StarLife) _particles.gameObject.SetActive(false);
            _panelVisible = panel;
            _panel.PointerValid = false;
            PlacePanel();
            DrawPanel();
            _cam.Render();

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            _cam.targetTexture = null;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            DestroyImmediate(tex);
            rt.Release();
            DestroyImmediate(rt);
        }
    }
}
