// Corpos da simulação como pontos de luz somados (aditivo). Lê posição e tipo direto dos buffers da GPU.
// Cada corpo é um quadrado de 4 vértices virado para o olho; funciona no VR com "single pass instanced" e "multi-pass".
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

            StructuredBuffer<float4> _Pos;
            StructuredBuffer<float4> _Vel;
            float _StarSize;      // raio do brilho de uma estrela, em kly
            float _MinAngle;      // raio mínimo como fração da distância ao olho (para não sumir de longe)
            float _Brightness;
            float _ShowDark;      // 1 = mostra a matéria escura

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

                bool dark = type < 0.5;
                if (type < -0.5 || (dark && _ShowDark < 0.5))
                {
                    o.pos = float4(0, 0, -10, 1);   // fora do recorte: não desenha
                    return o;
                }

                float3 wp = mul(unity_ObjectToWorld, float4(p.xyz, 1)).xyz;
                float scale = length(float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20));
                float dist = distance(wp, _WorldSpaceCameraPos);
                float size = _StarSize * (dark ? 2.5 : (type > 1.5 ? 0.8 : 1.0));
                float r0 = size * scale;
                float rad = max(r0, dist * _MinAngle);
                float dim = r0 / rad;   // aumentado de longe, o brilho se espalha (um pouco menos que o fluxo, para as caudas continuarem visíveis)

                float3 right = UNITY_MATRIX_V[0].xyz;
                float3 up = UNITY_MATRIX_V[1].xyz;
                wp += (right * corner.x + up * corner.y) * rad;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.uv = corner;

                half3 col;
                if (dark) col = half3(0.35, 0.18, 0.65) * 0.35;
                else if (type > 1.5) col = lerp(half3(1.0, 0.72, 0.45), half3(1.0, 0.85, 0.62), rnd);   // bojo: estrelas velhas
                else
                {
                    // disco: mistura de estrelas jovens azuladas e velhas amareladas
                    col = rnd < 0.35 ? half3(0.55, 0.70, 1.0) : (rnd < 0.8 ? half3(0.95, 0.93, 0.88) : half3(1.0, 0.78, 0.55));
                }
                o.col = col * (_Brightness * dim);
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
