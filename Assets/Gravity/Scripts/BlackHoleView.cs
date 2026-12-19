using UnityEngine;
using UnityEngine.Rendering;

namespace Gravity
{
    /// <summary>
    /// Modo "buraco negro de perto": uma esfera grande em volta da câmera, desenhada pelo shader Gravity/BlackHole, que
    /// segue cada raio de luz na geometria de Schwarzschild. O buraco fica na origem do "universo" (o mesmo objeto que o
    /// jogador segura e aumenta com os grips); a escala do universo é em metros por M (massa do buraco, raio do horizonte 2 M).
    /// </summary>
    public class BlackHoleView : MonoBehaviour
    {
        Material _mat;
        Transform _universe;
        Camera _cam;
        public float DiskOuter = 20f;
        public bool Redshift = true;
        public bool Disk = true;
        public float Exposure = 1f;
        public int Band = 2;
        public float TimeM;   // tempo em unidades de M (a turbulência do disco gira com ele)

        public void Init(Transform universe, Camera cam)
        {
            _universe = universe; _cam = cam;
            _mat = new Material(Shader.Find("Gravity/BlackHole"));
            gameObject.AddComponent<MeshFilter>().sharedMesh = Sphere();
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        static Mesh Sphere()
        {
            const int lat = 24, lon = 48;
            var v = new Vector3[(lat + 1) * (lon + 1)];
            var t = new int[lat * lon * 6];
            for (int i = 0, k = 0; i <= lat; i++)
                for (int j = 0; j <= lon; j++, k++)
                {
                    float th = Mathf.PI * i / lat, ph = 2 * Mathf.PI * j / lon;
                    v[k] = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                }
            for (int i = 0, n = 0; i < lat; i++)
                for (int j = 0; j < lon; j++)
                {
                    int a = i * (lon + 1) + j, b = a + lon + 1;
                    t[n++] = a; t[n++] = b; t[n++] = a + 1; t[n++] = a + 1; t[n++] = b; t[n++] = b + 1;
                }
            var m = new Mesh { name = "Céu" };
            m.vertices = v; m.triangles = t;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return m;
        }

        /// <summary>Chamado a cada quadro antes de desenhar: esfera em volta da câmera e matriz mundo → buraco.</summary>
        public void UpdateView(float dtSeconds, float speedFactor)
        {
            if (_mat == null) return;
            TimeM += dtSeconds * 18f * speedFactor;
            transform.position = _cam.transform.position;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one * Mathf.Min(400f, _cam.farClipPlane * 0.8f);
            _mat.SetMatrix("_WorldToHole", _universe.worldToLocalMatrix);
            _mat.SetFloat("_DiskOuter", DiskOuter);
            _mat.SetFloat("_Redshift", Redshift ? 1f : 0f);
            _mat.SetFloat("_DiskOn", Disk ? 1f : 0f);
            _mat.SetFloat("_Time0", TimeM);
            _mat.SetFloat("_Exposure", Exposure);
            _mat.SetInt("_Band", Band);
        }
    }
}
