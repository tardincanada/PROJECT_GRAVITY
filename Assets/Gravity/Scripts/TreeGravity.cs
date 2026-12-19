using System;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Gravidade por árvore (Tree.compute): em vez de cada corpo somar todos os outros (N²), grupos distantes contam
    /// como um corpo só. O custo cresce como N·log N, o que permite centenas de milhares a milhões de corpos.
    /// θ controla a precisão: um grupo vira "um corpo" quando o tamanho dele é menor que θ × a distância.
    /// </summary>
    public sealed class TreeGravity : IDisposable
    {
        const int Threads = 256, Block = 1024, Bucket = 64;

        public float Theta = 0.6f;
        bool _sorted;

        readonly ComputeShader _cs;
        readonly int _kBClear, _kBounds, _kKeys, _kCount, _kScanB, _kScanS, _kScanA, _kScatter, _kGather, _kLeaves, _kLevel, _kAccel;
        readonly int _n, _numBlocks, _scanSize, _scanBlocks, _p;
        ComputeBuffer _bounds, _keyA, _idxA, _keyB, _idxB, _hist, _blockSums, _spos, _com, _min, _max;

        public TreeGravity(int count)
        {
            _cs = Resources.Load<ComputeShader>("Tree");
            if (_cs == null) throw new Exception("Tree.compute não encontrado em Resources");
            _kBClear = _cs.FindKernel("BoundsClear"); _kBounds = _cs.FindKernel("Bounds"); _kKeys = _cs.FindKernel("Keys");
            _kCount = _cs.FindKernel("RadixCount"); _kScanB = _cs.FindKernel("ScanBlocks"); _kScanS = _cs.FindKernel("ScanSums");
            _kScanA = _cs.FindKernel("ScanAdd"); _kScatter = _cs.FindKernel("RadixScatter"); _kGather = _cs.FindKernel("Gather");
            _kLeaves = _cs.FindKernel("Leaves"); _kLevel = _cs.FindKernel("BuildLevel"); _kAccel = _cs.FindKernel("TreeAccel");

            _n = count;
            _numBlocks = _n / Threads;
            _scanSize = (16 * _numBlocks + Block - 1) / Block * Block;
            _scanBlocks = _scanSize / Block;
            if (_scanBlocks > Block) throw new Exception("corpos demais para a árvore");
            int leaves = (_n + Bucket - 1) / Bucket;
            _p = 1; while (_p < leaves) _p <<= 1;

            _bounds = new ComputeBuffer(6, 4);
            _keyA = new ComputeBuffer(_n, 4); _idxA = new ComputeBuffer(_n, 4);
            _keyB = new ComputeBuffer(_n, 4); _idxB = new ComputeBuffer(_n, 4);
            _hist = new ComputeBuffer(_scanSize, 4);
            _blockSums = new ComputeBuffer(Block, 4);
            // folhas além dos corpos leem _SPos até P × 32: o buffer cobre isso
            _spos = new ComputeBuffer(Math.Max(_n, _p * Bucket), 16);
            _spos.SetData(new Vector4[Math.Max(_n, _p * Bucket)]);
            _com = new ComputeBuffer(2 * _p, 16); _min = new ComputeBuffer(2 * _p, 16); _max = new ComputeBuffer(2 * _p, 16);
        }

        void Bind(int k, ComputeBuffer pos, ComputeBuffer vel, ComputeBuffer acc, bool flip)
        {
            _cs.SetBuffer(k, "_Pos", pos); _cs.SetBuffer(k, "_Vel", vel); _cs.SetBuffer(k, "_Acc", acc);
            _cs.SetBuffer(k, "_Bounds", _bounds);
            _cs.SetBuffer(k, "_KeyIn", flip ? _keyB : _keyA); _cs.SetBuffer(k, "_IdxIn", flip ? _idxB : _idxA);
            _cs.SetBuffer(k, "_KeyOut", flip ? _keyA : _keyB); _cs.SetBuffer(k, "_IdxOut", flip ? _idxA : _idxB);
            _cs.SetBuffer(k, "_Hist", _hist); _cs.SetBuffer(k, "_BlockSums", _blockSums);
            _cs.SetBuffer(k, "_SPos", _spos);
            _cs.SetBuffer(k, "_NodeCom", _com); _cs.SetBuffer(k, "_NodeMin", _min); _cs.SetBuffer(k, "_NodeMax", _max);
        }

        /// <summary>Calcula a aceleração de todos os corpos (escreve em acc), enfileirado na GPU.</summary>
        public void Compute(ComputeBuffer pos, ComputeBuffer vel, ComputeBuffer acc, float softening, ComputeBuffer bin, int sub, int kBins, bool resort = true)
        {
            _cs.SetInt("_N", _n);
            _cs.SetInt("_NumBlocks", _numBlocks);
            _cs.SetInt("_ScanSize", _scanSize);
            _cs.SetInt("_ScanBlocksN", _scanBlocks);
            _cs.SetInt("_P", _p);
            _cs.SetFloat("_Eps2", softening * softening);
            _cs.SetFloat("_G", Units.G);
            _cs.SetFloat("_Theta2", Theta * Theta);
            _cs.SetInt("_Sub", sub);
            _cs.SetInt("_K", kBins);
            _cs.SetBuffer(_kAccel, "_Bin", bin);

            int groups = _n / Threads;
            // a ordem de Morton só é refeita de vez em quando; nos outros subpassos a árvore é só reajustada (massas e caixas
            // recalculadas com as posições novas, mesma ordem): ordenar é a parte cara
            if (resort || !_sorted)
            {
            _sorted = true;
            foreach (int k in new[] { _kBClear, _kBounds, _kKeys }) Bind(k, pos, vel, acc, false);
            _cs.Dispatch(_kBClear, 1, 1, 1);
            _cs.Dispatch(_kBounds, groups, 1, 1);
            _cs.Dispatch(_kKeys, groups, 1, 1);

            // 8 passadas de 4 bits; os buffers de entrada e saída trocam a cada passada (termina em A)
            for (int pass = 0; pass < 8; pass++)
            {
                bool flip = (pass & 1) == 1;
                foreach (int k in new[] { _kCount, _kScanB, _kScanS, _kScanA, _kScatter }) Bind(k, pos, vel, acc, flip);
                _cs.SetInt("_Shift", pass * 4);
                _cs.Dispatch(_kCount, groups, 1, 1);
                _cs.Dispatch(_kScanB, _scanBlocks, 1, 1);
                _cs.Dispatch(_kScanS, 1, 1, 1);
                _cs.Dispatch(_kScanA, _scanBlocks, 1, 1);
                _cs.Dispatch(_kScatter, groups, 1, 1);
            }
            }

            foreach (int k in new[] { _kGather, _kLeaves, _kLevel, _kAccel }) Bind(k, pos, vel, acc, false);
            _cs.Dispatch(_kGather, groups, 1, 1);
            _cs.Dispatch(_kLeaves, (_p + Threads - 1) / Threads, 1, 1);
            for (int start = _p / 2; start >= 1; start /= 2)
            {
                _cs.SetInt("_LevelStart", start);
                _cs.SetInt("_LevelCount", start);
                _cs.Dispatch(_kLevel, (start + Threads - 1) / Threads, 1, 1);
            }
            _cs.SetBuffer(_kAccel, "_Bin", bin);
            _cs.Dispatch(_kAccel, _n / Bucket, 1, 1);
        }

        public void Dispose()
        {
            foreach (var b in new[] { _bounds, _keyA, _idxA, _keyB, _idxB, _hist, _blockSums, _spos, _com, _min, _max }) b?.Release();
        }
    }
}
