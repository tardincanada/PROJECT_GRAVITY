// Corpos da simulação como pontos de luz somados (aditivo). Lê posição, tipo, estado do gás e o valor da camada
// direto dos buffers da GPU. Cada corpo é um quadrado de 4 vértices virado para o olho; funciona no VR com
// "single pass instanced" e "multi-pass".
Shader "Gravity/Particles"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One One
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            // posição do olho tirada da matriz de vista: no VR é exatamente o olho que está desenhando (no Quest pelo Link,
            // _WorldSpaceCameraPos podia não bater com a matriz de cada olho e o desenho saía deslocado)
            #define EYE_POS (mul(UNITY_MATRIX_I_V, float4(0, 0, 0, 1)).xyz)

            StructuredBuffer<float4> _Pos;
            StructuredBuffer<float4> _Vel;
            StructuredBuffer<float4> _GasState;
            StructuredBuffer<float> _Value;
            uint _NGas;
            float _StarSize;      // raio do brilho de uma estrela, em kly
            float _MinAngle;      // raio mínimo como fração da distância ao olho (para não sumir de longe)
            float _Brightness;
            float _GasBrightness;
            float _ShowDark;      // 1 = mostra a matéria escura
            int _Layer;           // 0 natural; 1..5 camadas (cor pelo valor)
            float _LogScale;      // 1 = escala logarítmica
            float _RangeMin, _RangeMax;
            float _UToK;
            // poeira (DustField): massa de metais do gás numa grade 3D; τ = κ · Σ(ρ·Z) ds
            StructuredBuffer<uint> _Dust;
            float3 _DustOrigin;
            float _DustCell;
            uint _DustRes;
            float _DustScale;
            float _DustKappa;
            float _DustOn;
            int _Band;            // 0 rádio, 1 infravermelho, 2 visível, 3 ultravioleta, 4 raios X

            // profundidade óptica no visível entre o ponto a e o ponto b (espaço do objeto, kly)
            float DustTau(float3 a, float3 b)
            {
                float size = _DustCell * _DustRes;
                float3 lo = _DustOrigin, hi = _DustOrigin + size;
                float3 d = b - a;
                // recorta o segmento ao cubo da grade
                float3 inv = 1.0 / (abs(d) > 1e-6 ? d : 1e-6);
                float3 t0 = (lo - a) * inv, t1 = (hi - a) * inv;
                float tn = max(max(max(min(t0.x, t1.x), min(t0.y, t1.y)), min(t0.z, t1.z)), 0);
                float tf = min(min(min(max(t0.x, t1.x), max(t0.y, t1.y)), max(t0.z, t1.z)), 1);
                if (tf <= tn) return 0;
                const int STEPS = 14;
                float len = length(d) * (tf - tn);
                float ds = len / STEPS;
                float sum = 0;
                for (int k = 0; k < STEPS; k++)
                {
                    float3 q = a + d * lerp(tn, tf, (k + 0.5) / STEPS);
                    int3 c = (int3)floor((q - _DustOrigin) / _DustCell);
                    if (any(c < 0) || any(c >= (int)_DustRes)) continue;
                    sum += _Dust[(c.z * _DustRes + c.y) * _DustRes + c.x];
                }
                float vol = _DustCell * _DustCell * _DustCell;
                return _DustKappa * sum / _DustScale / vol * ds;
            }

            struct appdata
            {
                float4 vertex : POSITION;
                uint vid : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 col : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // mesma rampa de LayerField.Ramp
            half3 Ramp(float t)
            {
                const half3 c0 = half3(0.10, 0.05, 0.35), c1 = half3(0.35, 0.10, 0.65), c2 = half3(0.80, 0.20, 0.45);
                const half3 c3 = half3(1.00, 0.55, 0.15), c4 = half3(1.00, 0.95, 0.60);
                t = saturate(t) * 4;
                if (t < 1) return lerp(c0, c1, t);
                if (t < 2) return lerp(c1, c2, t - 1);
                if (t < 3) return lerp(c2, c3, t - 2);
                return lerp(c3, c4, t - 3);
            }

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                uint pid = v.vid >> 2;
                uint c = v.vid & 3;
                float4 p = _Pos[pid];
                float w = _Vel[pid].w;
                float type = floor(w);
                float rnd = frac(w);
                float2 corner = float2((c == 1 || c == 2) ? 1.0 : -1.0, (c >= 2) ? 1.0 : -1.0);

                bool dark = type > -0.5 && type < 0.5;
                bool gas = pid < _NGas && type > 2.5 && type < 3.5;
                bool young = type > 3.5 && type < 4.5;
                bool globular = type > 4.5 && type < 5.5;
                bool bh = type > 5.5;
                bool showDark = _ShowDark > 0.5 || _Layer == 2 || _Layer == 3;
                float value = _Layer > 0 ? _Value[pid] : 0;
                if (type < -0.5 || (dark && !showDark) || (_Layer > 0 && value < 0))
                {
                    o.pos = float4(0, 0, -10, 1);   // fora do recorte: não desenha
                    return o;
                }

                float3 wp = mul(unity_ObjectToWorld, float4(p.xyz, 1)).xyz;
                float scale = length(float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20));
                float dist = distance(wp, EYE_POS);
                float size = _StarSize * (dark ? 2.5 : (bh ? 3.0 : (globular ? 1.8 : (type > 1.5 && !gas ? 0.8 : 1.0))));
                float bright = _Brightness;
                float4 gs = gas ? _GasState[pid] : 0;
                if (gas) { size = max(_StarSize, gs.z * 0.7); bright = _GasBrightness * min(1.0, (1.2 * 1.2) / (size * size)); }   // gás rarefeito (h grande) fica mais tênue
                float r0 = size * scale;
                float rad = max(r0, dist * _MinAngle);
                float dim = r0 / rad;   // aumentado de longe, o brilho se espalha (um pouco menos que o fluxo, para as caudas continuarem visíveis)

                float3 right = UNITY_MATRIX_V[0].xyz;
                float3 up = UNITY_MATRIX_V[1].xyz;
                wp += (right * corner.x + up * corner.y) * rad;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.uv = corner;

                half3 col;
                if (_Layer > 0)
                {
                    float t = _LogScale > 0.5
                        ? (log10(max(value, 1e-30)) - log10(_RangeMin)) / (log10(_RangeMax) - log10(_RangeMin))
                        : (value - _RangeMin) / (_RangeMax - _RangeMin);
                    col = Ramp(t) * (dark ? 0.6 : 1.0);
                    // densidades: o que é pouco denso fica tênue, para os filamentos e nós aparecerem contra os vazios
                    if (_Layer <= 3) col *= 0.12 + 0.88 * saturate(t) * saturate(t);
                    bright = _Brightness * 0.8 * (gas ? min(1.0, (1.2 * 1.2) / (size * size)) : 1.0);
                }
                else if (gas)
                {
                    // gás: frio azulado, morno (hidrogênio ionizado) rosado, quente alaranjado
                    float T = gs.x * _UToK;
                    float lt = log10(max(T, 1));
                    col = lt < 4.5 ? half3(0.35, 0.55, 1.0) : (lt < 5.8 ? half3(1.0, 0.45, 0.65) : half3(1.0, 0.55, 0.25) * 0.6);
                }
                else if (young) col = half3(0.6, 0.8, 1.0) * 1.3;   // estrela nascida do gás: jovem, azul
                else if (globular) col = half3(1.0, 0.85, 0.55) * 4.0;   // aglomerado globular: muitas estrelas num ponto
                else if (bh) col = lerp(half3(0.6, 0.4, 1.0) * 1.5, half3(1.0, 0.8, 0.5) * 25.0, saturate(rnd * 3.0));   // buraco negro: violeta calmo, brilha forte quando engole gás (rnd = fração de Eddington)
                else if (dark) col = half3(0.35, 0.18, 0.65) * 0.35;
                else if (type > 1.5) col = lerp(half3(1.0, 0.72, 0.45), half3(1.0, 0.85, 0.62), rnd);   // bojo: estrelas velhas
                else
                {
                    // disco: mistura de estrelas jovens azuladas e velhas amareladas
                    col = rnd < 0.35 ? half3(0.55, 0.70, 1.0) : (rnd < 0.8 ? half3(0.95, 0.93, 0.88) : half3(1.0, 0.78, 0.55));
                }
                // faixas do espectro (cores falsas fora do visível): o que brilha em cada faixa e quanto a poeira tapa
                float bandTau = 1.0;
                if (_Layer == 0 && _Band != 2 && !dark)
                {
                    bool hotStar = young || (!gas && !bh && !globular && type < 1.5 && rnd < 0.35);
                    float T = gas ? gs.x * _UToK : 0;
                    float lt = log10(max(T, 1));
                    float dens = gas ? clamp(gs.y / 1e-5, 0.1, 10.0) : 1.0;
                    if (_Band == 0)
                    {
                        // rádio (21 cm): só o hidrogênio neutro frio; as estrelas somem; buraco negro engolindo gás solta jatos de rádio
                        col = gas ? (T < 3e4 ? half3(0.3, 1.0, 0.8) * 1.5 : 0) : (bh ? half3(1.0, 0.5, 0.2) * 20.0 * saturate(rnd * 3.0) : 0);
                        bandTau = 0;
                    }
                    else if (_Band == 1)
                    {
                        // infravermelho: estrelas velhas e frias dominam; poeira quente brilha no gás frio; a poeira quase não tapa
                        if (gas) col = T < 3e4 ? half3(1.0, 0.35, 0.2) * 0.8 : 0;
                        else if (bh) col *= 0.3;
                        else col = hotStar ? col * 0.4 : half3(1.0, 0.6, 0.4) * 1.2;
                        bandTau = 0.15;
                    }
                    else if (_Band == 3)
                    {
                        // ultravioleta: estrelas jovens e quentes; gás ionizado morno; a poeira tapa mais
                        if (gas) col = (lt > 4.4 && lt < 5.9) ? half3(0.7, 0.5, 1.0) * 0.8 : 0;
                        else if (bh) col = half3(0.6, 0.7, 1.0) * 20.0 * saturate(rnd * 3.0);
                        else col = hotStar ? half3(0.6, 0.7, 1.0) * 3.0 : col * 0.08;
                        bandTau = 2.5;
                    }
                    else
                    {
                        // raios X: gás com milhões de graus (supernovas, halo quente, choques de colisão) e buracos negros engolindo gás
                        if (gas) col = T > 1e6 ? half3(0.5, 0.7, 1.0) * saturate(lt - 5.8) * 3.0 * dens : 0;
                        else if (bh) col = half3(0.7, 0.8, 1.0) * 30.0 * saturate(rnd * 3.0);
                        else col = 0;
                        bandTau = 0;
                    }
                }
                // poeira entre a estrela e o olho: apaga e avermelha (o azul é absorvido mais que o vermelho)
                if (_DustOn > 0.5 && !gas && !dark && _Layer == 0 && bandTau > 0)
                {
                    float3 camObj = mul(unity_WorldToObject, float4(EYE_POS, 1)).xyz;
                    float tau = DustTau(p.xyz, camObj) * bandTau;
                    col *= exp(-tau * half3(0.7, 1.0, 1.4));
                }
                o.col = col * (bright * dim);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r2 = dot(i.uv, i.uv);
                if (r2 > 1) discard;
                float a = exp(-r2 * 5.0) - 0.0067;
                return half4(i.col * a, 1);
            }
            ENDCG
        }
    }
}
