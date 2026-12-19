// Modo voxels: ray marching na grade esparsa de blocos 4×4×4 (Voxels.compute).
// Desenhado num cubo (faces de trás, funciona com a câmera dentro). Para cada pixel um raio atravessa a caixa
// somando brilho e descontando opacidade (frente para trás); blocos vazios são pulados de uma vez e o raio para
// quando fica opaco. Natural: luz das estrelas, brilho rosado do gás, poeira que apaga e avermelha.
// Camadas: cor pela barra da camada, opacidade pela densidade.
Shader "Gravity/Volume"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend One OneMinusSrcAlpha
        ZWrite Off
        Cull Front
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

            #define GRID 64
            #define CH 8

            StructuredBuffer<uint> _BrickMap;
            StructuredBuffer<uint> _Pool;
            float _BoxSize;       // kly
            float _Scale;         // ponto fixo por unidade de massa
            int _Layer;
            float _LogScale, _RangeMin, _RangeMax;
            float _Brightness;    // multiplicador do brilho (painel)
            float _Opacity;       // multiplicador da opacidade (painel)
            float _DustKappa;

            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 obj : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.obj = v.vertex.xyz;
                return o;
            }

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

            float Norm(float v)
            {
                return _LogScale > 0.5
                    ? (log10(max(v, 1e-30)) - log10(_RangeMin)) / (log10(_RangeMax) - log10(_RangeMin))
                    : (v - _RangeMin) / (_RangeMax - _RangeMin);
            }

            float Ch(uint b, uint vx, uint ch) { return _Pool[((b - 1) * 64 + vx) * CH + ch] / _Scale; }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // tudo em coordenadas da caixa: 0 a 1
                float3 cam = mul(unity_WorldToObject, float4(EYE_POS, 1)).xyz + 0.5;
                float3 dir = normalize(i.obj + 0.5 - cam);
                float3 inv = 1.0 / (abs(dir) > 1e-6 ? dir : 1e-6);
                float3 t0 = (0 - cam) * inv, t1 = (1 - cam) * inv;
                float tNear = max(max(max(min(t0.x, t1.x), min(t0.y, t1.y)), min(t0.z, t1.z)), 0);
                float tFar = min(min(max(t0.x, t1.x), max(t0.y, t1.y)), max(t0.z, t1.z));
                if (tFar <= tNear) discard;

                const float vox = 1.0 / (GRID * 4);
                float step = vox * 0.8;
                float dsKly = step * _BoxSize;
                float vol = pow(vox * _BoxSize, 3);     // kly³ por voxel
                float3 col = 0;
                float3 T = 1;      // transmitância por cor (a poeira tira mais azul que vermelho)
                float t = tNear + step * 0.5;
                [loop]
                for (int k = 0; k < 1024 && t < tFar; k++)
                {
                    float3 p = cam + dir * t;
                    float3 g = p * GRID;
                    uint3 bc = (uint3)clamp(floor(g), 0, GRID - 1);
                    uint b = _BrickMap[(bc.z * GRID + bc.y) * GRID + bc.x];
                    if (b == 0)
                    {
                        // bloco vazio: pula até a saída dele
                        float3 ta = (bc - g) * inv, tb = (bc + 1 - g) * inv;
                        float texit = min(min(max(ta.x, tb.x), max(ta.y, tb.y)), max(ta.z, tb.z)) / GRID;
                        t += max(texit, 0) + step * 0.25;
                        continue;
                    }
                    uint3 lv = (uint3)clamp(floor((g - bc) * 4), 0, 3);
                    uint vx = (lv.z * 4 + lv.y) * 4 + lv.x;
                    if (_Layer == 0)
                    {
                        float3 star = float3(Ch(b, vx, 0), Ch(b, vx, 1), Ch(b, vx, 2)) / vol;
                        float gas = Ch(b, vx, 3) / vol;
                        float dust = Ch(b, vx, 4) / vol;
                        float3 emis = star * 300.0 + gas * float3(1.0, 0.35, 0.55) * 60.0;
                        col += T * emis * dsKly * _Brightness;
                        T *= exp(-dust * _DustKappa * dsKly * _Opacity * float3(0.7, 1.0, 1.4));
                    }
                    else
                    {
                        float m = Ch(b, vx, 7);
                        if (m > 0)
                        {
                            float dens = m / vol;
                            float v = _Layer <= 3 ? Norm(dens * 10.0) : Ch(b, vx, 6) / m;
                            // densidades: opacidade pela posição na barra (funciona em qualquer escala, da galáxia à teia cósmica)
                            float a = _Layer <= 3 ? 1 - exp(-v * v * v * 0.25 * _Opacity) : 1 - exp(-dens * 40.0 * dsKly * _Opacity);
                            col += T * Ramp(v) * a * _Brightness;
                            T *= 1 - a;
                        }
                    }
                    if (max(T.r, max(T.g, T.b)) < 0.01) break;
                    t += step;
                }
                return half4(col, 1 - T.g);
            }
            ENDCG
        }
    }
}
