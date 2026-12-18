using UnityEngine;
using UnityEngine.Rendering;

namespace Gravity
{
    /// <summary>
    /// Desenha os corpos da simulação. Fica num objeto filho do "universo" (escala = metros por kly).
    /// A malha só tem os índices dos quadrados; a posição de cada corpo vem do buffer da GPU no shader.
    /// </summary>
    public class ParticleRenderer : MonoBehaviour
    {
        Mesh _mesh;
        Material _mat;
        int _count;

        public float StarSize = 0.35f;     // kly
        public float MinAngle = 0.0011f;   // ~0,06° (um pouco mais que um pixel do Quest 3)
        public float Brightness = 0.55f;
        public bool ShowDark;

        public void Bind(NBodySim sim)
        {
            if (_mat == null)
            {
                _mat = new Material(Shader.Find("Gravity/Particles"));
                gameObject.AddComponent<MeshFilter>();
                var mr = gameObject.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            if (_mesh == null || _count != sim.Count)
            {
                if (_mesh != null) Kill(_mesh);
                _count = sim.Count;
                _mesh = new Mesh { name = "Corpos", indexFormat = IndexFormat.UInt32 };
                _mesh.vertices = new Vector3[_count * 4];
                var idx = new int[_count * 6];
                for (int i = 0, v = 0, k = 0; i < _count; i++, v += 4, k += 6)
                {
                    idx[k] = v; idx[k + 1] = v + 1; idx[k + 2] = v + 2;
                    idx[k + 3] = v; idx[k + 4] = v + 2; idx[k + 5] = v + 3;
                }
                _mesh.SetIndices(idx, MeshTopology.Triangles, 0, false);
                _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 20000f);
                GetComponent<MeshFilter>().sharedMesh = _mesh;
            }
            _mat.SetBuffer("_Pos", sim.Pos);
            _mat.SetBuffer("_Vel", sim.Vel);
            Apply();
        }

        public void Apply()
        {
            if (_mat == null) return;
            _mat.SetFloat("_StarSize", StarSize);
            _mat.SetFloat("_MinAngle", MinAngle);
            _mat.SetFloat("_Brightness", Brightness);
            _mat.SetFloat("_ShowDark", ShowDark ? 1f : 0f);
        }

        void OnDestroy()
        {
            if (_mesh != null) Kill(_mesh);
            if (_mat != null) Kill(_mat);
        }

        static void Kill(Object o)
        {
            if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o);
        }
    }
}
