using System;
using UnityEngine;

namespace Gravity
{
    /// <summary>Camadas de visualização: o que a cor de cada corpo mostra.</summary>
    public enum Layer { Normal = 0, VisibleDensity = 1, DarkDensity = 2, TotalDensity = 3, Speed = 4, Temperature = 5, Metallicity = 6 }

    /// <summary>
    /// Calcula na GPU um valor por corpo para a camada escolhida (Layers.compute) e guarda as faixas de cor de cada camada.
    /// </summary>
    public sealed class LayerField : IDisposable
    {
        const int TableSize = 1 << 20;
        const float MassScale = 2e6f;   // 1 unidade de ponto fixo = 5 mil massas solares

        public ComputeBuffer Values;
        readonly ComputeShader _cs;
        readonly int _kClear, _kDep, _kEval;
        ComputeBuffer _grid;
        int _count;

        public LayerField()
        {
            _cs = Resources.Load<ComputeShader>("Layers");
            _kClear = _cs.FindKernel("GridClear"); _kDep = _cs.FindKernel("GridDeposit"); _kEval = _cs.FindKernel("Evaluate");
            _grid = new ComputeBuffer(TableSize * 2, 4);
        }

        /// <summary>Garante o buffer de valores do tamanho da simulação (o desenho precisa dele mesmo na camada normal).</summary>
        public void Ensure(NBodySim sim)
        {
            if (Values != null && _count == sim.Count) return;
            Values?.Release();
            _count = sim.Count;
            Values = new ComputeBuffer(_count, 4);
        }

        public void Compute(NBodySim sim, Layer layer, float cell)
        {
            Ensure(sim);
            if (layer == Layer.Normal) return;
            foreach (int k in new[] { _kClear, _kDep, _kEval })
            {
                _cs.SetBuffer(k, "_Pos", sim.Pos); _cs.SetBuffer(k, "_Vel", sim.Vel); _cs.SetBuffer(k, "_GasState", sim.GasState);
                _cs.SetBuffer(k, "_Grid", _grid); _cs.SetBuffer(k, "_Value", Values); _cs.SetBuffer(k, "_GasExtra", sim.GasExtra);
            }
            _cs.SetInt("_N", sim.Count);
            _cs.SetInt("_NGas", sim.NGas);
            _cs.SetInt("_TableSize", TableSize);
            _cs.SetFloat("_Cell", cell);
            _cs.SetFloat("_MassScale", MassScale);
            _cs.SetInt("_Layer", (int)layer);
            _cs.SetFloat("_OldStarZ", 1f);
            _cs.SetFloat("_UToK", NBodySim.UToK);
            _cs.SetFloat("_KmPerUnit", Units.KmPerSecond);
            int g = sim.Count / NBodySim.Tile;
            if (layer <= Layer.TotalDensity)
            {
                _cs.Dispatch(_kClear, TableSize * 2 / NBodySim.Tile, 1, 1);
                _cs.Dispatch(_kDep, g, 1, 1);
            }
            _cs.Dispatch(_kEval, g, 1, 1);
        }

        public void Dispose()
        {
            Values?.Release(); _grid?.Release();
            Values = null; _grid = null;
        }

        // ---------- faixas de cor ----------

        public struct Range { public float Min, Max; }

        /// <summary>Faixa da barra de cores (no valor da camada; em escala log, os extremos em potência de 10).</summary>
        /// <summary>Multiplica a faixa das camadas de densidade (a teia cósmica é milhões de vezes menos densa que uma galáxia).</summary>
        public static float DensityRangeScale = 1f;

        public static Range RangeFor(Layer layer, bool log)
        {
            var r = RangeBase(layer, log);
            if (layer >= Layer.VisibleDensity && layer <= Layer.TotalDensity) { r.Min *= DensityRangeScale; r.Max *= DensityRangeScale; }
            return r;
        }

        static Range RangeBase(Layer layer, bool log)
        {
            switch (layer)
            {
                case Layer.VisibleDensity: return log ? new Range { Min = 1e-6f, Max = 1e-1f } : new Range { Min = 0f, Max = 0.01f };
                case Layer.DarkDensity: return log ? new Range { Min = 1e-6f, Max = 1e-2f } : new Range { Min = 0f, Max = 0.003f };
                case Layer.TotalDensity: return log ? new Range { Min = 1e-6f, Max = 1e-1f } : new Range { Min = 0f, Max = 0.01f };
                case Layer.Speed: return log ? new Range { Min = 10f, Max = 1000f } : new Range { Min = 0f, Max = 600f };
                case Layer.Temperature: return log ? new Range { Min = 1e3f, Max = 1e7f } : new Range { Min = 0f, Max = 2e6f };
                case Layer.Metallicity: return log ? new Range { Min = 1e-3f, Max = 3f } : new Range { Min = 0f, Max = 2f };
            }
            return new Range { Min = 0, Max = 1 };
        }

        /// <summary>Unidade mostrada na legenda.</summary>
        public static string Unit(Layer layer)
        {
            switch (layer)
            {
                case Layer.VisibleDensity:
                case Layer.DarkDensity:
                case Layer.TotalDensity: return Loc.T("massas solares por ano-luz³", "solar masses per light-year³");
                case Layer.Speed: return "km/s";
                case Layer.Temperature: return "K";
                case Layer.Metallicity: return Loc.T("vezes a do Sol (metais / massa)", "times solar (metals / mass)");
            }
            return "";
        }

        public static string Name(Layer layer)
        {
            switch (layer)
            {
                case Layer.Normal: return Loc.T("Natural", "Natural");
                case Layer.VisibleDensity: return Loc.T("Dens. visível", "Visible dens.");
                case Layer.DarkDensity: return Loc.T("Dens. escura", "Dark dens.");
                case Layer.TotalDensity: return Loc.T("Dens. total", "Total dens.");
                case Layer.Speed: return Loc.T("Velocidade", "Speed");
                case Layer.Temperature: return Loc.T("Temperatura", "Temperature");
                case Layer.Metallicity: return Loc.T("Metalicidade", "Metallicity");
            }
            return "";
        }

        /// <summary>Cores da barra (as mesmas do shader GravityParticles).</summary>
        public static readonly Color[] Ramp =
        {
            new Color(0.10f, 0.05f, 0.35f), new Color(0.35f, 0.10f, 0.65f), new Color(0.80f, 0.20f, 0.45f),
            new Color(1.00f, 0.55f, 0.15f), new Color(1.00f, 0.95f, 0.60f),
        };
    }
}
