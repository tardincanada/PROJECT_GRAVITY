using System;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Grade de poeira (Dust.compute): massa de metais do gás numa grade 3D de 128³ em volta da região de interesse.
    /// O shader das estrelas soma a poeira no caminho até o olho (profundidade óptica) e apaga/avermelha a luz.
    /// Profundidade óptica no visível: τ ≈ N_H · (Z/Z☉) / 1,96·10²¹ cm⁻² (A_V ≈ N_H / 1,8·10²¹), que nas unidades do
    /// código é τ = 5082 · Σ(massa·Z por área, 10^10 Msol / kly²).
    /// </summary>
    public sealed class DustField : IDisposable
    {
        public const int Res = 128;
        public const float Kappa = 5082f;
        const float Scale = 1e8f;     // ponto fixo: 1 unidade = 100 Msol de (massa × Z)

        public ComputeBuffer Grid;
        public Vector3 Origin;
        public float Cell;
        readonly ComputeShader _cs;
        readonly int _kClear, _kDep;

        public DustField()
        {
            _cs = Resources.Load<ComputeShader>("Dust");
            _kClear = _cs.FindKernel("DustClear"); _kDep = _cs.FindKernel("DustDeposit");
            Grid = new ComputeBuffer(Res * Res * Res, 4);
            Grid.SetData(new uint[Res * Res * Res]);
            SetBox(Vector3.zero, 200f);
        }

        /// <summary>Cubo da grade: centro e lado (kly).</summary>
        public void SetBox(Vector3 center, float size)
        {
            Cell = size / Res;
            Origin = center - Vector3.one * (size * 0.5f);
        }

        public void Compute(NBodySim sim)
        {
            if (sim.NGas == 0) return;
            foreach (int k in new[] { _kClear, _kDep })
            {
                _cs.SetBuffer(k, "_Pos", sim.Pos); _cs.SetBuffer(k, "_Vel", sim.Vel); _cs.SetBuffer(k, "_GasExtra", sim.GasExtra);
                _cs.SetBuffer(k, "_Dust", Grid);
            }
            _cs.SetInt("_NGas", sim.NGas);
            _cs.SetInt("_DustRes", Res);
            _cs.SetVector("_DustOrigin", Origin);
            _cs.SetFloat("_DustCell", Cell);
            _cs.SetFloat("_DustScale", Scale);
            _cs.Dispatch(_kClear, Res * Res * Res / NBodySim.Tile, 1, 1);
            _cs.Dispatch(_kDep, (sim.NGas + NBodySim.Tile - 1) / NBodySim.Tile, 1, 1);
        }

        /// <summary>Parâmetros para o shader das partículas.</summary>
        public void Bind(Material m, bool on)
        {
            m.SetBuffer("_Dust", Grid);
            m.SetVector("_DustOrigin", Origin);
            m.SetFloat("_DustCell", Cell);
            m.SetInt("_DustRes", Res);
            m.SetFloat("_DustScale", Scale);
            m.SetFloat("_DustKappa", Kappa);
            m.SetFloat("_DustOn", on ? 1f : 0f);
        }

        public void Dispose() { Grid?.Release(); Grid = null; }
    }
}
