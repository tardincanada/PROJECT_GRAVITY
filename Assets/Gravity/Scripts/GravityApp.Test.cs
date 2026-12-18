using System.IO;
using UnityEngine;

namespace Gravity
{
    /// <summary>Ganchos para os testes automáticos (Editor/SimTest): avançar a simulação e fotografar a vista do monitor.</summary>
    public partial class GravityApp
    {
        public NBodySim Sim => _sim;
        public int Precision { get => _precision; set => _precision = Mathf.Clamp(value, 0, PrecisionBodies.Length - 1); }

        public void TestStep(int steps)
        {
            _sim?.Step(Dt, steps);
            _speedIndex = NormalSpeed;
            _effSpeed = Speeds[NormalSpeed];
        }

        /// <summary>Desenha a vista do monitor (com o painel) num arquivo PNG.</summary>
        public void TestRender(string path, int width, int height, float yaw, float pitch, float dist, bool panel = true)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            _cam.targetTexture = rt;
            _yaw = yaw; _pitch = pitch; _camDist = dist;
            var rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _cam.transform.localRotation = rot;
            _cam.transform.localPosition = _universe.position - rot * Vector3.forward * _camDist;
            _particles.Apply();
            _boundary.gameObject.SetActive(_showBoundary);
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
