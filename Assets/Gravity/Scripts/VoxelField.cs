using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gravity
{
    /// <summary>
    /// Modo voxels (opcional): deposita os corpos numa grade esparsa de blocos 4×4×4 (Voxels.compute) e desenha por ray
    /// marching (GravityVolume.shader) num cubo filho do universo. A grade grossa tem 64³ blocos, mas só os blocos com
    /// matéria recebem lugar (até MaxBricks): a resolução efetiva é 256³ onde há matéria, sem gastar memória no vazio.
    /// </summary>
    public sealed class VoxelField : IDisposable
    {
        const int Grid = 64, Cells = Grid * Grid * Grid, Block = 1024, Ch = 8;
        public const int MaxBricks = 32768;
        const float Scale = 1e6f;

        readonly ComputeShader _cs;
        readonly int _kClear, _kMark, _kCopy, _kScanB, _kScanS, _kScanA, _kAssign, _kPool, _kDep;
        ComputeBuffer _occ, _map, _sums, _pool, _dummyLayer;
        readonly Material _mat;
        readonly GameObject _cube;

        public Vector3 BoxCenter;
        public float BoxSize = 600f;
        public float Brightness = 1f, Opacity = 0.5f;

        public VoxelField(Transform universe)
        {
            _cs = Resources.Load<ComputeShader>("Voxels");
            _kClear = _cs.FindKernel("VClear"); _kMark = _cs.FindKernel("VMark"); _kCopy = _cs.FindKernel("VCopy");
            _kScanB = _cs.FindKernel("ScanBlocks"); _kScanS = _cs.FindKernel("ScanSums"); _kScanA = _cs.FindKernel("ScanAdd");
            _kAssign = _cs.FindKernel("VAssign"); _kPool = _cs.FindKernel("VClearPool"); _kDep = _cs.FindKernel("VDeposit");
            _occ = new ComputeBuffer(Cells, 4); _map = new ComputeBuffer(Cells, 4); _map.SetData(new uint[Cells]);
            _sums = new ComputeBuffer(Block, 4);
            _pool = new ComputeBuffer(MaxBricks * 64 * Ch, 4);
            _dummyLayer = new ComputeBuffer(1, 4);

            _mat = new Material(Shader.Find("Gravity/Volume"));
            _cube = new GameObject("Voxels");
            _cube.transform.SetParent(universe, false);
            _cube.AddComponent<MeshFilter>().sharedMesh = CubeMesh();
            var mr = _cube.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _cube.SetActive(false);
        }

        public bool Visible { get => _cube.activeSelf; set => _cube.SetActive(value); }

        static Mesh CubeMesh()
        {
            var v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
            int[] t = { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
            var m = new Mesh { name = "Caixa" };
            m.vertices = v; m.triangles = t;
            m.bounds = new Bounds(Vector3.zero, Vector3.one);
            return m;
        }

        /// <summary>Refaz a grade com as posições atuais (enfileirado na GPU).</summary>
        public void Compute(NBodySim sim, ComputeBuffer layerValues, Layer layer, bool logScale)
        {
            var boxMin = BoxCenter - Vector3.one * (BoxSize * 0.5f);
            var r = LayerField.RangeFor(layer, logScale);
            foreach (int k in new[] { _kClear, _kMark, _kCopy, _kScanB, _kScanS, _kScanA, _kAssign, _kPool, _kDep })
            {
                _cs.SetBuffer(k, "_Pos", sim.Pos); _cs.SetBuffer(k, "_Vel", sim.Vel); _cs.SetBuffer(k, "_GasExtra", sim.GasExtra);
                _cs.SetBuffer(k, "_LayerValue", layer != Layer.Normal && layerValues != null ? layerValues : _dummyLayer);
                _cs.SetBuffer(k, "_Occ", _occ); _cs.SetBuffer(k, "_BrickMap", _map); _cs.SetBuffer(k, "_BlockSums", _sums);
                _cs.SetBuffer(k, "_Pool", _pool);
            }
            _cs.SetInt("_N", sim.Count);
            _cs.SetInt("_NGas", sim.NGas);
            _cs.SetInt("_MaxBricks", MaxBricks);
            _cs.SetVector("_BoxMin", boxMin);
            _cs.SetFloat("_BoxSize", BoxSize);
            _cs.SetFloat("_Scale", Scale);
            _cs.SetInt("_Layer", (int)layer);
            _cs.SetFloat("_RangeMin", r.Min); _cs.SetFloat("_RangeMax", r.Max); _cs.SetFloat("_LogScale", logScale ? 1f : 0f);
            _cs.SetInt("_ScanCount", Cells);
            _cs.SetInt("_NumBlocks", Cells / Block);
            int g = sim.Count / NBodySim.Tile;
            _cs.Dispatch(_kClear, Cells / 256, 1, 1);
            _cs.Dispatch(_kMark, g, 1, 1);
            _cs.Dispatch(_kCopy, Cells / 256, 1, 1);
            _cs.Dispatch(_kScanB, Cells / Block, 1, 1);
            _cs.Dispatch(_kScanS, 1, 1, 1);
            _cs.Dispatch(_kScanA, Cells / Block, 1, 1);
            _cs.Dispatch(_kAssign, Cells / 256, 1, 1);
            _cs.Dispatch(_kPool, MaxBricks * 64 * Ch / 256, 1, 1);
            _cs.Dispatch(_kDep, g, 1, 1);

            _cube.transform.localPosition = BoxCenter;
            _cube.transform.localRotation = Quaternion.identity;
            _cube.transform.localScale = Vector3.one * BoxSize;
            _mat.SetBuffer("_BrickMap", _map);
            _mat.SetBuffer("_Pool", _pool);
            _mat.SetFloat("_BoxSize", BoxSize);
            _mat.SetFloat("_Scale", Scale);
            _mat.SetInt("_Layer", (int)layer);
            _mat.SetFloat("_LogScale", logScale ? 1f : 0f);
            _mat.SetFloat("_RangeMin", r.Min); _mat.SetFloat("_RangeMax", r.Max);
            _mat.SetFloat("_Brightness", Brightness);
            _mat.SetFloat("_Opacity", Opacity);
            _mat.SetFloat("_DustKappa", DustField.Kappa);
        }

        public void Dispose()
        {
            foreach (var b in new[] { _occ, _map, _sums, _pool, _dummyLayer }) b?.Release();
            if (_cube != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(_cube); else UnityEngine.Object.DestroyImmediate(_cube); }
        }
    }
}
