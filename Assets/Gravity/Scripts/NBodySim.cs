using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gravity
{
    /// <summary>Parâmetros do gás (SPH) de um cenário.</summary>
    public struct GasParams
    {
        public float Cell;        // tamanho da célula da grade de vizinhos (kly)
        public float HMin, HMax;  // limites do raio de suavização h (kly); HMax ≤ MaxR × Cell / 2
        public int MaxR;          // raio máximo da busca de vizinhos, em células
        public bool Cooling;
        public bool StarFormation;
        public bool Supernovae;
        public float TFloor;      // piso de temperatura (K)

        public static GasParams Default(float cell) => new GasParams
        {
            Cell = cell, HMin = cell * 0.15f, HMax = cell * 1.5f, MaxR = 3, Cooling = true, StarFormation = true, Supernovae = true, TFloor = 1e4f,
        };
    }

    /// <summary>
    /// Gravidade de N corpos na GPU (soma direta, NBody.compute) e gás por SPH (Gas.compute).
    /// O gás ocupa os primeiros NGas corpos. O desenho lê os mesmos buffers, sem cópia para a CPU.
    /// </summary>
    public sealed class NBodySim : IDisposable
    {
        public const int Tile = 256;
        public const float Gamma = 5f / 3f;
        /// <summary>Temperatura (K) por unidade de u, gás ionizado (μ = 0,6).</summary>
        public const float UToK = 4.3552e6f;
        const float CoolLog = 26.2197f;
        const int TableSize = 1 << 17;
        const int ScanBlock = 1024;

        public readonly int Count;     // corpos nos buffers (múltiplo de 256)
        public readonly int Active;    // corpos de verdade
        public readonly int NGas;      // corpos de gás (os primeiros)
        public ComputeBuffer Pos, Vel, Acc, GasState, GasAcc, GasExtra, BHState;
        public readonly int NBH, BHStart;   // buracos negros: os últimos corpos de verdade
        public float Softening;
        public GasParams Gas;
        public double TimeMyr;
        public long Steps;


        readonly ComputeShader _cs, _gas, _bh;
        readonly int _kBHGather, _kBHMerge, _kBHFeedback;
        readonly int _kAcc, _kKD, _kK, _kPot, _kDrift, _kKClose, _kKOpen, _kActClear, _kActBuild, _kAccAct;
        ComputeBuffer _activeList, _activeCount, _args, _boomCount;
        int _kActArgs;
        ComputeBuffer _bin, _dtGas, _binMax;
        readonly int _kClear, _kCount, _kScanB, _kScanS, _kScanA, _kScatter, _kDens, _kForce, _kFbNorm, _kFbApply;
        ComputeBuffer _cellCount, _blockSums, _local, _key, _sorted, _dtMin;
        bool _readPending;

        public static bool Supported => SystemInfo.supportsComputeShaders;

        public NBodySim(List<Vector4> pos, List<Vector4> vel, float softening, int nGas = 0, List<Vector4> gasState = null, GasParams gas = default, List<float> gasZ = null, int nBH = 0)
        {
            _cs = Resources.Load<ComputeShader>("NBody");
            _gas = Resources.Load<ComputeShader>("Gas");
            _bh = Resources.Load<ComputeShader>("BlackHoles");
            if (_cs == null || _gas == null || _bh == null) throw new Exception("NBody, Gas ou BlackHoles.compute não encontrado em Resources");
            _kBHGather = _bh.FindKernel("BHGather"); _kBHMerge = _bh.FindKernel("BHMerge"); _kBHFeedback = _bh.FindKernel("BHFeedback");
            _kAcc = _cs.FindKernel("Accel"); _kKD = _cs.FindKernel("KickDrift"); _kK = _cs.FindKernel("Kick"); _kPot = _cs.FindKernel("Potential");
            _kDrift = _cs.FindKernel("DriftAll"); _kKClose = _cs.FindKernel("KickClose"); _kKOpen = _cs.FindKernel("KickOpen");
            _kActClear = _cs.FindKernel("ActiveClear"); _kActBuild = _cs.FindKernel("ActiveBuild"); _kAccAct = _cs.FindKernel("AccelActive"); _kActArgs = _cs.FindKernel("ActiveArgs");
            _kClear = _gas.FindKernel("HashClear"); _kCount = _gas.FindKernel("HashCount"); _kScanB = _gas.FindKernel("ScanBlocks");
            _kScanS = _gas.FindKernel("ScanSums"); _kScanA = _gas.FindKernel("ScanAdd"); _kScatter = _gas.FindKernel("HashScatter");
            _kDens = _gas.FindKernel("Density"); _kForce = _gas.FindKernel("Forces");
            _kFbNorm = _gas.FindKernel("FeedbackNorm"); _kFbApply = _gas.FindKernel("FeedbackApply");

            Active = pos.Count;
            NBH = nBH;
            BHStart = Active - nBH;
            NGas = nGas;
            Gas = gas;
            Count = Math.Max(Tile, (Active + Tile - 1) / Tile * Tile);
            var p = new Vector4[Count];
            var v = new Vector4[Count];
            pos.CopyTo(p); vel.CopyTo(v);
            for (int i = Active; i < Count; i++) { p[i] = new Vector4(1e6f, 1e6f, 1e6f, 0f); v[i] = new Vector4(0, 0, 0, BodyType.Padding); }

            Pos = new ComputeBuffer(Count, 16); Pos.SetData(p);
            Vel = new ComputeBuffer(Count, 16); Vel.SetData(v);
            Acc = new ComputeBuffer(Count, 16);
            Softening = softening;

            int ng = Math.Max(1, NGas);
            GasState = new ComputeBuffer(ng, 16);
            GasAcc = new ComputeBuffer(ng, 16);
            GasAcc.SetData(new Vector4[ng]);
            GasExtra = new ComputeBuffer(ng, 16);
            var extra = new Vector4[ng];
            if (gasZ != null) for (int i = 0; i < Math.Min(NGas, gasZ.Count); i++) extra[i].x = gasZ[i];
            GasExtra.SetData(extra);
            if (NGas > 0 && gasState != null) GasState.SetData(gasState, 0, 0, NGas);
            else GasState.SetData(new Vector4[ng]);
            _cellCount = new ComputeBuffer(TableSize, 4);
            _blockSums = new ComputeBuffer(TableSize / ScanBlock, 4);
            _local = new ComputeBuffer(ng, 4); _key = new ComputeBuffer(ng, 4); _sorted = new ComputeBuffer(ng, 4);
            _dtMin = new ComputeBuffer(1, 4);
            _bin = new ComputeBuffer(Count, 4); _bin.SetData(new uint[Count]);
            _dtGas = new ComputeBuffer(ng, 4); _dtGas.SetData(new float[ng]);
            _boomCount = new ComputeBuffer(1, 4); _boomCount.SetData(new uint[1]);
            _binMax = new ComputeBuffer(1, 4); _binMax.SetData(new uint[1]);
            _activeList = new ComputeBuffer(Count, 4); _activeCount = new ComputeBuffer(1, 4);
            _args = new ComputeBuffer(3, 4, ComputeBufferType.IndirectArguments); _args.SetData(new uint[] { 1, 1, 1 });
            _cs.SetBuffer(_kActArgs, "_ActiveCount", _activeCount); _cs.SetBuffer(_kActArgs, "_Args", _args);
            BHState = new ComputeBuffer(Math.Max(1, NBH), 16);
            BHState.SetData(new Vector4[Math.Max(1, NBH)]);
            foreach (int k in new[] { _kBHGather, _kBHMerge, _kBHFeedback })
            {
                _bh.SetBuffer(k, "_Pos", Pos); _bh.SetBuffer(k, "_Vel", Vel); _bh.SetBuffer(k, "_GasState", GasState);
                _bh.SetBuffer(k, "_GasExtra", GasExtra); _bh.SetBuffer(k, "_BHState", BHState);
            }

            foreach (int k in new[] { _kAcc, _kKD, _kK, _kPot, _kDrift, _kKClose, _kKOpen, _kActClear, _kActBuild, _kAccAct })
            {
                _cs.SetBuffer(k, "_Pos", Pos); _cs.SetBuffer(k, "_Vel", Vel); _cs.SetBuffer(k, "_Acc", Acc);
                _cs.SetBuffer(k, "_GasState", GasState); _cs.SetBuffer(k, "_GasAcc", GasAcc); _cs.SetBuffer(k, "_GasExtra", GasExtra);
                _cs.SetBuffer(k, "_Bin", _bin); _cs.SetBuffer(k, "_DtGas", _dtGas); _cs.SetBuffer(k, "_BinMax", _binMax);
                _cs.SetBuffer(k, "_ActiveList", _activeList); _cs.SetBuffer(k, "_ActiveCount", _activeCount);
            }
            foreach (int k in new[] { _kClear, _kCount, _kScanB, _kScanS, _kScanA, _kScatter, _kDens, _kForce, _kFbNorm, _kFbApply })
            {
                _gas.SetBuffer(k, "_Pos", Pos); _gas.SetBuffer(k, "_Vel", Vel);
                _gas.SetBuffer(k, "_GasState", GasState); _gas.SetBuffer(k, "_GasAcc", GasAcc);
                _gas.SetBuffer(k, "_CellCount", _cellCount); _gas.SetBuffer(k, "_BlockSums", _blockSums);
                _gas.SetBuffer(k, "_Local", _local); _gas.SetBuffer(k, "_Key", _key); _gas.SetBuffer(k, "_Sorted", _sorted);
                _gas.SetBuffer(k, "_GasExtra", GasExtra); _gas.SetBuffer(k, "_Bin", _bin); _gas.SetBuffer(k, "_DtGas", _dtGas); _gas.SetBuffer(k, "_BoomCount", _boomCount);
            }
            InitBlocks();   // forças iniciais, faixas de passo e o primeiro meio chute
        }

        void SetConstants(float dt)
        {
            _cs.SetInt("_N", Count);
            _cs.SetFloat("_Eps2", Softening * Softening);
            _cs.SetFloat("_G", Units.G);
            _cs.SetFloat("_Dt", dt);
            _cs.SetInt("_NGas", NGas);
            _cs.SetFloat("_UToK", UToK);
            _cs.SetFloat("_UFloor", (Gas.TFloor > 0 ? Gas.TFloor : 1e4f) / UToK);
            _cs.SetFloat("_CoolLog", CoolLog);
            _cs.SetFloat("_Cooling", Gas.Cooling ? 1f : 0f);
            _cs.SetFloat("_SFDensity", 9.5e-6f);   // ~0,1 átomo de hidrogênio por cm³
            _cs.SetFloat("_SFTemp", 3e4f);
            _cs.SetFloat("_SFEff", Gas.StarFormation ? 0.05f : 0f);
            _cs.SetFloat("_GCDensity", 3e-3f);   // ~30 átomos de H por cm³
            _cs.SetFloat("_GCProb", 0.03f);
            if (NGas > 0)
            {
                _gas.SetInt("_NGas", NGas);
                _gas.SetInt("_TableSize", TableSize);
                _gas.SetInt("_NumBlocks", TableSize / ScanBlock);
                _gas.SetFloat("_Cell", Gas.Cell);
                _gas.SetInt("_MaxR", Math.Max(1, Gas.MaxR));
                _gas.SetFloat("_HMin", Gas.HMin);
                _gas.SetFloat("_HMax", Gas.HMax);
                _gas.SetFloat("_Eta", 1.2f);
                _gas.SetFloat("_Gamma", Gamma);
                _gas.SetFloat("_Alpha", 1f);
                _gas.SetFloat("_Beta", 2f);
                _gas.SetFloat("_Courant", 0.25f);
                _gas.SetFloat("_SNDelay", 10f);
                _gas.SetFloat("_SNEnergy", Gas.Supernovae ? 2.8f : 0f);   // 10^51 erg por 100 Msol, metade vira calor
                _gas.SetFloat("_SNYield", 1f);
                _gas.SetFloat("_SNRadius", Math.Max(2f, Gas.HMin * 2f));
                _gas.SetFloat("_CoolOff", 30f);
                _gas.SetFloat("_Dt", dt);
            }
        }

        /// <summary>Vizinhos, densidade, pressão e viscosidade do gás (GasAcc).</summary>
        void GasForces()
        {
            int g = (NGas + Tile - 1) / Tile;
            _gas.Dispatch(_kClear, TableSize / Tile, 1, 1);
            _gas.Dispatch(_kCount, g, 1, 1);
            _gas.Dispatch(_kScanB, TableSize / ScanBlock, 1, 1);
            _gas.Dispatch(_kScanS, 1, 1, 1);
            _gas.Dispatch(_kScanA, TableSize / ScanBlock, 1, 1);
            _gas.Dispatch(_kScatter, g, 1, 1);
            _gas.Dispatch(_kDens, g, 1, 1);
            _gas.Dispatch(_kForce, g, 1, 1);
            if (Gas.Supernovae)
            {
                _gas.Dispatch(_kFbNorm, g, 1, 1);
                _gas.Dispatch(_kFbApply, g, 1, 1);
            }
        }

        /// <summary>Acreção, atrito dinâmico e fusões dos buracos negros; energia devolvida ao gás.</summary>
        void BlackHoleStep(float dt, float t)
        {
            _bh.SetInt("_N", Count);
            _bh.SetInt("_NGas", NGas);
            _bh.SetInt("_BHStart", BHStart);
            _bh.SetInt("_NBH", NBH);
            _bh.SetFloat("_G", Units.G);
            _bh.SetFloat("_Dt", dt);
            _bh.SetFloat("_Time", t);
            _bh.SetFloat("_Gamma", Gamma);
            _bh.SetFloat("_HBH", Math.Max(1f, Gas.HMin * 2f));
            _bh.SetFloat("_RDF", 3f);
            _bh.SetFloat("_TDF", 30f);
            _bh.SetFloat("_Alpha", 100f);
            _bh.SetFloat("_TSalpeter", 45f);
            _bh.SetFloat("_FeedbackE", BlackHoleFeedback ? 5000f : 0f);   // 0,05 × 0,1 × c² (c = 1000 kly/Myr)
            _bh.SetFloat("_CoolOff", 10f);
            _bh.SetFloat("_MergeDist", Math.Max(1f, Softening * 2f));
            _bh.SetInt("_Seed", (int)((long)(t * 1000f + 13) & 0x7fffffff));
            _bh.Dispatch(_kBHGather, NBH, 1, 1);
            _bh.Dispatch(_kBHMerge, 1, 1, 1);
            if (NGas > 0) _bh.Dispatch(_kBHFeedback, (NGas + Tile - 1) / Tile, 1, 1);
        }

        public bool BlackHoleFeedback = true;

        // ---------- sandbox: espaço reservado, corpos criados durante a simulação ----------

        /// <summary>Corpos já usados em cada região reservada (gás no começo, buracos negros no fim, o resto no meio).</summary>
        public int GasUsed { get; private set; }
        public int OtherUsed { get; private set; }
        public int BHUsed { get; private set; }
        public bool IsSandbox { get; private set; }
        public int FreeGas => NGas - GasUsed;
        public int FreeOther => BHStart - NGas - OtherUsed;
        public int FreeBH => NBH - BHUsed;
        public int UsedBodies => IsSandbox ? GasUsed + OtherUsed + BHUsed : Active;

        /// <summary>Simulação vazia com lugar para capacity corpos: gasCap de gás no começo e bhCap buracos negros no fim.</summary>
        public static NBodySim CreateEmpty(int capacity, int gasCap, int bhCap, float softening, GasParams gas)
        {
            var p = new List<Vector4>(capacity); var v = new List<Vector4>(capacity);
            for (int i = 0; i < capacity; i++) { p.Add(new Vector4(1e6f, 1e6f, 1e6f, 0f)); v.Add(new Vector4(0, 0, 0, BodyType.Padding)); }
            var s = new List<Vector4>(gasCap);
            for (int i = 0; i < gasCap; i++) s.Add(new Vector4(1e4f / UToK, 1e-12f, gas.HMin, gas.HMin));
            var sim = new NBodySim(p, v, softening, gasCap, s, gas, null, bhCap);
            sim.IsSandbox = true;
            return sim;
        }

        /// <summary>
        /// Coloca corpos novos nos lugares livres (sandbox). Devolve false se não couber. Os corpos novos começam na faixa de
        /// passo 0 e recebem a primeira aceleração no fim do passo grande atual (até 0,5 milhão de anos andando em linha reta).
        /// </summary>
        public bool Spawn(Bodies b)
        {
            if (!IsSandbox || b.GasPos.Count > FreeGas || b.Pos.Count > FreeOther || b.BHPos.Count > FreeBH) return false;
            void Write(List<Vector4> pos, List<Vector4> vel, int start)
            {
                int n = pos.Count;
                if (n == 0) return;
                Pos.SetData(pos, 0, start, n);
                Vel.SetData(vel, 0, start, n);
                Acc.SetData(new Vector4[n], 0, start, n);
                _bin.SetData(new uint[n], 0, start, n);
            }
            int g = b.GasPos.Count;
            if (g > 0)
            {
                Write(b.GasPos, b.GasVel, GasUsed);
                var st = new Vector4[g]; var ex = new Vector4[g]; var dts = new float[g];
                for (int i = 0; i < g; i++)
                {
                    var s = b.GasState[i];
                    float h = Mathf.Clamp(s.z, Gas.HMin, Gas.HMax);
                    st[i] = new Vector4(s.x, s.y, h, h);
                    ex[i] = new Vector4(i < b.GasZ.Count ? b.GasZ[i] : 0f, 0, 0, 0);
                    dts[i] = 1e6f;
                }
                GasState.SetData(st, 0, GasUsed, g);
                GasExtra.SetData(ex, 0, GasUsed, g);
                GasAcc.SetData(new Vector4[g], 0, GasUsed, g);
                _dtGas.SetData(dts, 0, GasUsed, g);
                GasUsed += g;
            }
            Write(b.Pos, b.Vel, NGas + OtherUsed);
            OtherUsed += b.Pos.Count;
            Write(b.BHPos, b.BHVel, BHStart + BHUsed);
            BHUsed += b.BHPos.Count;
            return true;
        }

        /// <summary>
        /// Gravidade por árvore (grupos distantes como um corpo só): ligada a partir de ~40 mil corpos, onde já é
        /// mais rápida que a soma direta. Pode ser trocada a qualquer momento (os testes comparam as duas).
        /// </summary>
        public bool UseTree
        {
            get => _useTree;
            set
            {
                _useTree = value;
                if (value && _tree == null) _tree = new TreeGravity(Count);
            }
        }
        bool _useTree;
        TreeGravity _tree;
        public float TreeTheta { get => _tree != null ? _tree.Theta : 0.6f; set { if (_tree != null) _tree.Theta = value; } }

        /// <summary>Recalcula só a gravidade (testes).</summary>
        public void RecomputeGravity() { SetConstants(0f); SetBlock(0); Gravity(); }

        void Gravity()
        {
            // subpassos no meio do passo grande têm poucos ativos: até ~500 mil corpos a soma direta só dos ativos sai
            // mais barata que reajustar e percorrer a árvore; no fim do passo grande (todos ativos) a árvore ganha
            bool allActive = _treeSub == 0 || _treeSub >= (1 << K);
            if (_useTree && _tree != null && (allActive || Count >= 524288)) _tree.Compute(Pos, Vel, Acc, Softening, _bin, _treeSub, K, allActive);
            else
            {
                _cs.Dispatch(_kActClear, 1, 1, 1);
                _cs.Dispatch(_kActBuild, Count / Tile, 1, 1);
                _cs.Dispatch(_kActArgs, 1, 1, 1);
                _cs.DispatchIndirect(_kAccAct, _args);
            }
        }
        public bool BlackHolePhysics = true;   // acreção, atrito e fusões (desligado: o buraco negro só tem gravidade)

        /// <summary>Resumo dos buracos negros (lido da GPU com atraso): quantos restam, maior massa (Msol), maior fração de Eddington.</summary>
        public int BHAlive { get; private set; }
        public float BHMaxMassSun { get; private set; }
        public float BHMaxEdd { get; private set; }
        bool _bhPending;

        public void RequestBlackHoleInfo()
        {
            if (NBH == 0 || _bhPending || !SystemInfo.supportsAsyncGPUReadback) return;
            _bhPending = true;
            AsyncGPUReadback.Request(Pos, NBH * 16, BHStart * 16, r =>
            {
                _bhPending = false;
                if (r.hasError || Pos == null) return;
                var d = r.GetData<Vector4>();
                int alive = 0; float mmax = 0;
                for (int i = 0; i < d.Length; i++) if (d[i].w > 0) { alive++; mmax = Mathf.Max(mmax, d[i].w); }
                BHAlive = alive; BHMaxMassSun = mmax * 1e10f;
            });
            AsyncGPUReadback.Request(BHState, r =>
            {
                if (r.hasError || BHState == null) return;
                var d = r.GetData<Vector4>();
                float e = 0; for (int i = 0; i < d.Length; i++) e = Mathf.Max(e, d[i].y);
                BHMaxEdd = e;
            });
        }

        // ---------- passos individuais (faixas) ----------

        /// <summary>Faixas de passo: o passo grande (DtMax) se divide em até 2^K partes (0,5 Ma / 64 ≈ 0,008 Ma).</summary>
        public const int K = 5;
        public float DtMax = 0.5f;
        /// <summary>Faixa mais funda em uso (passo mais curto = DtMax / 2^KAllowed); cresce no máximo uma por passo grande.</summary>
        public int KAllowed { get; private set; }
        int _sub;           // unidades percorridas no passo grande atual
        int _lastBinMax;    // maior faixa lida da GPU (com atraso)
        bool _binPending;

        /// <summary>Quanto tempo o próximo AdvanceActive avança (Myr).</summary>
        public float NextAdvanceMyr => DtMax / (1 << KAllowed);

        /// <summary>O próximo AdvanceActive fecha o passo grande: todos os corpos calculam forças e a árvore é reordenada (caro).</summary>
        public bool NextIsFull => _sub + (1 << (K - KAllowed)) >= (1 << K);

        void SetBlock(int sub)
        {
            foreach (var cs in new[] { _cs, _gas })
            {
                cs.SetInt("_Sub", sub);
                cs.SetInt("_K", K);
            }
            _cs.SetInt("_KAllowed", KAllowed);
            _cs.SetFloat("_DtMax", DtMax);
            _cs.SetFloat("_EtaGrav", 0.25f);
            _cs.SetFloat("_Eps", Softening);
            _treeSub = sub;
        }
        int _treeSub;

        /// <summary>Começo: todos calculam forças, escolhem a faixa e dão o primeiro meio chute.</summary>
        void InitBlocks()
        {
            KAllowed = K;
            _sub = 0;
            SetConstants(0f);
            SetBlock(0);
            Gravity();
            if (NGas > 0) GasForces();
            _binMax.SetData(new uint[1]);
            _cs.Dispatch(_kKOpen, Count / Tile, 1, 1);
            var m = new uint[1]; _binMax.GetData(m);
            _lastBinMax = (int)m[0];
            KAllowed = Math.Min(K, _lastBinMax);
        }

        /// <summary>
        /// Avança até o próximo subpasso em que alguém termina o passo (NextAdvanceMyr): todos andam, só quem termina
        /// calcula forças e recebe os chutes. Devolve o tempo avançado (Myr). Enfileirado na GPU, não espera.
        /// </summary>
        public float AdvanceActive()
        {
            int units = 1 << K;
            int stride = 1 << (K - KAllowed);
            float dt = DtMax * stride / units;
            SetConstants(dt);
            _cs.Dispatch(_kDrift, Count / Tile, 1, 1);
            _sub += stride;
            TimeMyr += dt;
            float t = (float)TimeMyr;
            SetBlock(_sub);
            _cs.SetFloat("_Time", t);
            _cs.SetInt("_Seed", (int)(Steps & 0x7fffffff));
            Gravity();
            if (NGas > 0) { _gas.SetFloat("_Time", t - dt); GasForces(); }
            if (NBH > 0 && BlackHolePhysics) BlackHoleStep(dt, t);
            _cs.Dispatch(_kKClose, Count / Tile, 1, 1);
            bool boundary = _sub >= units;
            if (boundary)
            {
                // fim do passo grande: todo mundo escolhe faixa de novo; a faixa mais funda pode crescer uma
                KAllowed = Math.Min(K, _lastBinMax + 1);
                _cs.SetInt("_KAllowed", KAllowed);
                _binMax.SetData(new uint[1]);
            }
            _cs.Dispatch(_kKOpen, Count / Tile, 1, 1);
            if (boundary)
            {
                _sub = 0;
                RequestBinMax();
            }
            Steps++;
            return dt;
        }

        void RequestBinMax()
        {
            if (_binPending) return;
            if (!SystemInfo.supportsAsyncGPUReadback) { var m = new uint[1]; _binMax.GetData(m); _lastBinMax = (int)m[0]; return; }
            _binPending = true;
            AsyncGPUReadback.Request(_binMax, r =>
            {
                _binPending = false;
                if (r.hasError || _binMax == null) return;
                _lastBinMax = (int)r.GetData<uint>()[0];
            });
        }

        /// <summary>Lê a faixa mais funda agora (espera a GPU; testes).</summary>
        public void SyncBins()
        {
            var m = new uint[1]; _binMax.GetData(m); _lastBinMax = (int)m[0];
        }

        /// <summary>Avança pelo menos dt × n Myr (compatibilidade: testes e o jogo usam AdvanceActive).</summary>
        public void Step(float dt, int n = 1)
        {
            double target = TimeMyr + (double)dt * n - 1e-6;
            while (TimeMyr < target) AdvanceActive();
        }

        /// <summary>Passo mais curto em uso (Myr), para o painel.</summary>
        public float CourantDt => NextAdvanceMyr;
        public float ReadCourantNow() { SyncBins(); return NextAdvanceMyr; }
        /// <summary>Energia cinética, potencial e térmica (lê da GPU; lento, só para testes).</summary>
        public void Energy(out double kinetic, out double potential, out double thermal)
        {
            SetConstants(0f);
            _cs.Dispatch(_kPot, Count / Tile, 1, 1);
            var p = new Vector4[Count]; var v = new Vector4[Count]; var a = new Vector4[Count];
            Pos.GetData(p); Vel.GetData(v); Acc.GetData(a);
            kinetic = 0; potential = 0; thermal = 0;
            for (int i = 0; i < Count; i++)
            {
                double m = p[i].w;
                if (m <= 0) continue;
                kinetic += 0.5 * m * ((double)v[i].x * v[i].x + (double)v[i].y * v[i].y + (double)v[i].z * v[i].z);
                potential += 0.5 * m * a[i].w;
            }
            if (NGas > 0)
            {
                var s = new Vector4[NGas]; GasState.GetData(s, 0, 0, NGas);
                for (int i = 0; i < NGas; i++) thermal += p[i].w * s[i].x;
            }
        }

        public void Energy(out double kinetic, out double potential) => Energy(out kinetic, out potential, out _);

        public void Read(Vector4[] pos, Vector4[] vel)
        {
            if (pos != null) Pos.GetData(pos);
            if (vel != null) Vel.GetData(vel);
        }

        public void Dispose()
        {
            _tree?.Dispose(); _tree = null;
            foreach (var b in new[] { Pos, Vel, Acc, GasState, GasAcc, GasExtra, BHState, _bin, _dtGas, _binMax, _activeList, _activeCount, _args, _boomCount, _cellCount, _blockSums, _local, _key, _sorted, _dtMin }) b?.Release();
            Pos = Vel = Acc = GasState = GasAcc = GasExtra = BHState = null;
            _cellCount = _blockSums = _local = _key = _sorted = _dtMin = null;
        }
    }
}
