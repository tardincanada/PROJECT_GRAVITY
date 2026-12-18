using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Gravidade de N corpos na GPU (soma direta, NBody.compute). Guarda os buffers de posição/massa,
    /// velocidade/tipo e aceleração; o desenho lê os mesmos buffers, sem cópia para a CPU.
    /// </summary>
    public sealed class NBodySim : IDisposable
    {
        public const int Tile = 256;

        public readonly int Count;     // corpos nos buffers (múltiplo de 256)
        public readonly int Active;    // corpos de verdade
        public ComputeBuffer Pos, Vel, Acc;
        public float Softening;        // kly
        public double TimeMyr;
        public long Steps;

        readonly ComputeShader _cs;
        readonly int _kAcc, _kKD, _kK, _kPot;

        static readonly int IdPos = Shader.PropertyToID("_Pos"), IdVel = Shader.PropertyToID("_Vel"), IdAcc = Shader.PropertyToID("_Acc");
        static readonly int IdN = Shader.PropertyToID("_N"), IdEps2 = Shader.PropertyToID("_Eps2"), IdG = Shader.PropertyToID("_G"), IdDt = Shader.PropertyToID("_Dt");

        public static bool Supported => SystemInfo.supportsComputeShaders;

        public NBodySim(List<Vector4> pos, List<Vector4> vel, float softening)
        {
            _cs = Resources.Load<ComputeShader>("NBody");
            if (_cs == null) throw new Exception("NBody.compute não encontrado em Resources");
            _kAcc = _cs.FindKernel("Accel"); _kKD = _cs.FindKernel("KickDrift"); _kK = _cs.FindKernel("Kick"); _kPot = _cs.FindKernel("Potential");

            Active = pos.Count;
            Count = Math.Max(Tile, (Active + Tile - 1) / Tile * Tile);
            var p = new Vector4[Count];
            var v = new Vector4[Count];
            pos.CopyTo(p); vel.CopyTo(v);
            for (int i = Active; i < Count; i++) { p[i] = new Vector4(1e6f, 1e6f, 1e6f, 0f); v[i] = new Vector4(0, 0, 0, BodyType.Padding); }

            Pos = new ComputeBuffer(Count, 16); Pos.SetData(p);
            Vel = new ComputeBuffer(Count, 16); Vel.SetData(v);
            Acc = new ComputeBuffer(Count, 16);
            Softening = softening;

            foreach (int k in new[] { _kAcc, _kKD, _kK, _kPot })
            {
                _cs.SetBuffer(k, IdPos, Pos); _cs.SetBuffer(k, IdVel, Vel); _cs.SetBuffer(k, IdAcc, Acc);
            }
            SetConstants(0f);
            _cs.Dispatch(_kAcc, Count / Tile, 1, 1);   // aceleração inicial para o primeiro meio passo
        }

        void SetConstants(float dt)
        {
            _cs.SetInt(IdN, Count);
            _cs.SetFloat(IdEps2, Softening * Softening);
            _cs.SetFloat(IdG, Units.G);
            _cs.SetFloat(IdDt, dt);
        }

        /// <summary>Avança n passos de dt Myr (enfileirados na GPU; não espera terminar).</summary>
        public void Step(float dt, int n = 1)
        {
            if (n <= 0) return;
            SetConstants(dt);
            int groups = Count / Tile;
            for (int i = 0; i < n; i++)
            {
                _cs.Dispatch(_kKD, groups, 1, 1);
                _cs.Dispatch(_kAcc, groups, 1, 1);
                _cs.Dispatch(_kK, groups, 1, 1);
            }
            TimeMyr += dt * n;
            Steps += n;
        }

        /// <summary>Energia cinética e potencial (lê da GPU; lento, só para testes).</summary>
        public void Energy(out double kinetic, out double potential)
        {
            SetConstants(0f);
            _cs.Dispatch(_kPot, Count / Tile, 1, 1);
            var p = new Vector4[Count]; var v = new Vector4[Count]; var a = new Vector4[Count];
            Pos.GetData(p); Vel.GetData(v); Acc.GetData(a);
            kinetic = 0; potential = 0;
            for (int i = 0; i < Count; i++)
            {
                double m = p[i].w;
                if (m <= 0) continue;
                kinetic += 0.5 * m * ((double)v[i].x * v[i].x + (double)v[i].y * v[i].y + (double)v[i].z * v[i].z);
                potential += 0.5 * m * a[i].w;
            }
        }

        public void Read(Vector4[] pos, Vector4[] vel)
        {
            if (pos != null) Pos.GetData(pos);
            if (vel != null) Vel.GetData(vel);
        }

        public void Dispose()
        {
            Pos?.Release(); Vel?.Release(); Acc?.Release();
            Pos = Vel = Acc = null;
        }
    }
}
