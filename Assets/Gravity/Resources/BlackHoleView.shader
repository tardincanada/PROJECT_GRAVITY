// Buraco negro de perto (Schwarzschild), traçado de raios por pixel.
// Unidades: massa M = 1 (raio do horizonte = 2, órbita estável mais interna = 6, esfera de fótons = 3).
// Cada raio fica num plano que passa pelo centro; nele a luz obedece d²u/dφ² = 3u² − u (u = 1/r), integrado por RK4.
// O disco de acreção é fino, no plano equatorial (y = 0), de r = 6 a _DiskOuter, girando como Kepler.
// Redshift: 1 + z = u^t (1 − Ω·L_y), com u^t = 1/√(1 − 3/r) (gravitacional + Doppler); intensidade ∝ g⁴, cor ∝ g·T.
// O fundo são estrelas distantes procedurais vistas na direção de saída do raio (efeito de lente).
Shader "Gravity/BlackHole"
{
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Opaque" }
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

            float4x4 _WorldToHole;     // mundo → coordenadas do buraco (em M; y = eixo do disco)
            float _DiskOuter;
            float _Redshift;           // 1 = com redshift; 0 = sem (para comparar)
            float _DiskOn;
            float _Time0;              // tempo para a turbulência do disco girar
            float _Exposure;
            int _Band;                 // 0 rádio, 1 infravermelho, 2 visível, 3 ultravioleta, 4 raios X

            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float Hash(float3 p)
            {
                p = frac(p * 0.3183099 + 0.1);
                p *= 17.0;
                return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            // estrelas distantes: células numa grade 3D de direções; cada célula pode ter uma estrela, desenhada pela
            // distância angular (redonda em qualquer direção); olha as 27 células vizinhas para não cortar estrelas na borda
            float3 Stars(float3 d)
            {
                float3 col = 0;
                [unroll]
                for (int layer = 0; layer < 2; layer++)
                {
                    float scale = layer == 0 ? 60.0 : 140.0;
                    float size = layer == 0 ? 0.0016 : 0.0011;   // raio angular (rad)
                    float3 q = d * scale;
                    float3 c0 = floor(q);
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        float3 c = c0 + float3(dx, dy, dz);
                        float h = Hash(c + layer * 31.7);
                        if (h < (layer == 0 ? 0.93 : 0.96)) continue;
                        float3 sd = normalize(c + 0.5 + (float3(Hash(c + 1.3), Hash(c + 2.7), Hash(c + 4.1)) - 0.5) * 0.8);
                        float ang = acos(clamp(dot(sd, d), -1, 1));
                        float b = exp(-pow(ang / size, 2.0)) * (0.3 + 1.5 * Hash(c + 9.2)) * (layer == 0 ? 1.2 : 0.6);
                        float t = Hash(c + 5.5);
                        float3 tint = t < 0.3 ? float3(0.7, 0.8, 1.0) : (t < 0.8 ? float3(1.0, 0.97, 0.9) : float3(1.0, 0.75, 0.5));
                        col += tint * b;
                    }
                }
                // faixa leitosa fraca (uma galáxia de fundo) para ajudar a ver a distorção
                float band = exp(-pow(dot(d, normalize(float3(0.3, 0.9, 0.2))) * 5.0, 2.0));
                col += float3(0.05, 0.045, 0.07) * band;
                return col;
            }
            // cor de corpo negro aproximada (Tanner Helland), T em K
            float3 Blackbody(float T)
            {
                T = clamp(T, 1000, 40000) / 100.0;
                float3 c;
                c.r = T <= 66 ? 1.0 : saturate(1.292936 * pow(T - 60, -0.1332047592));
                c.g = T <= 66 ? saturate(0.39008157 * log(T) - 0.63184144) : saturate(1.1298909 * pow(T - 60, -0.0755148492));
                c.b = T >= 66 ? 1.0 : (T <= 19 ? 0.0 : saturate(0.54320679 * log(T - 10) - 1.19625409));
                return c;
            }

            // d²u/dφ² = 3u² − u  →  sistema (u, w = du/dφ)
            float2 Deriv(float2 s) { return float2(s.y, 3.0 * s.x * s.x - s.x); }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 cam = mul(_WorldToHole, float4(EYE_POS, 1)).xyz;
                float3 dir = normalize(mul((float3x3)_WorldToHole, i.world - EYE_POS));
                float r0 = length(cam);
                if (r0 <= 2.0) return half4(0, 0, 0, 1);   // dentro do horizonte: nada sai

                // plano do raio: contém o centro, a câmera e a direção
                float3 e1 = cam / r0;
                float3 n = cross(e1, dir);
                if (dot(n, n) < 1e-10) n = abs(e1.y) < 0.9 ? cross(e1, float3(0, 1, 0)) : cross(e1, float3(1, 0, 0));
                n = normalize(n);
                float3 e2 = cross(n, e1);
                float cr = dot(dir, e1), ct = dot(dir, e2);   // ct ≥ 0 por construção
                // parâmetro de impacto b = r·sen(ângulo)/√(1−2/r) para fóton local; aqui o raio começa como reta:
                // u = 1/r, du/dφ = −u·cr/ct
                float2 s = float2(1.0 / r0, -(1.0 / r0) * cr / max(ct, 1e-6));
                float b = 1.0 / sqrt(max(s.y * s.y + s.x * s.x * (1 - 2 * s.x), 1e-12));   // (du/dφ)² + u²(1−2u) = 1/b²
                float Ly = b * n.y;                     // momento angular do fóton em torno do eixo do disco (E = 1)

                float phi = 0;
                float3 prev = cam;
                float3 col = 0;
                bool hitHorizon = false, hitDisk = false;
                [loop]
                for (int k = 0; k < 600; k++)
                {
                    // passo menor perto do buraco
                    float h = clamp(0.06 / max(s.x * 4.0, 0.15), 0.004, 0.06);
                    float uPrev = s.x, phiPrev = phi;
                    float2 k1 = Deriv(s), k2 = Deriv(s + 0.5 * h * k1), k3 = Deriv(s + 0.5 * h * k2), k4 = Deriv(s + h * k3);
                    s += h / 6.0 * (k1 + 2 * k2 + 2 * k3 + k4);
                    phi += h;
                    if (s.x >= 0.5) { hitHorizon = true; break; }   // r ≤ 2: caiu no horizonte
                    if (s.x <= 1e-4)
                    {
                        // foi para longe: o ângulo de saída é onde u passa por zero (interpolado; sem isso as estrelas
                        // saíam até 3° fora do lugar, variando de pixel para pixel, e pareciam deformadas)
                        if (s.x < 0) phi = phiPrev + (phi - phiPrev) * uPrev / (uPrev - s.x);
                        break;
                    }
                    float r = 1.0 / s.x;
                    float3 p = (cos(phi) * e1 + sin(phi) * e2) * r;
                    if (_DiskOn > 0.5 && prev.y * p.y < 0)
                    {
                        // cruzou o plano do disco: interpola o ponto
                        float f = prev.y / (prev.y - p.y);
                        float3 q = lerp(prev, p, f);
                        float rq = length(q.xz);
                        if (rq >= 6.0 && rq <= _DiskOuter)
                        {
                            float omega = 1.0 / pow(rq, 1.5);                 // Kepler (M = 1)
                            float ut = 1.0 / sqrt(1.0 - 3.0 / rq);
                            // o raio é seguido da câmera para trás: o fóton de verdade tem o momento angular oposto (−Ly)
                            float g = 1.0 / (ut * (1.0 + omega * Ly));       // ν_obs / ν_emit
                            if (_Redshift < 0.5) g = 1.0;
                            // perfil de temperatura de disco fino (Novikov–Thorne simplificado), pico ~ 10 mil K
                            float prof = pow(rq / 6.0, -0.75) * pow(saturate(1.0 - sqrt(6.0 / rq)), 0.25);
                            float Te = 5500.0 * prof / 0.49;   // pico de ~5,5 mil K (prof máximo ≈ 0,49 em r ≈ 9,5): o disco parece alaranjado; o lado que vem até você fica mais azul
                            // turbulência girando com o disco
                            float ang = atan2(q.z, q.x) + omega * _Time0;
                            float turb = 0.65 + 0.35 * sin(ang * 7.0 + rq * 1.7) * sin(ang * 3.0 - rq * 0.9);
                            float I = pow(prof / 0.49, 4.0) * pow(g, 4.0) * turb * 2.5;
                            col = Blackbody(Te * g) * I;
                            // outras faixas (cores falsas): a parte quente de dentro domina nos raios X e no UV; a fria de fora no IV
                            float tr = Te * g / 5500.0;
                            if (_Band == 4) col = float3(0.55, 0.7, 1.0) * I * pow(tr, 6.0) * 2.0;
                            else if (_Band == 3) col = float3(0.6, 0.6, 1.0) * I * pow(tr, 3.0);
                            else if (_Band == 1) col = float3(1.0, 0.45, 0.25) * I * pow(max(tr, 0.05), -1.5) * 0.4;
                            else if (_Band == 0) col = float3(0.3, 1.0, 0.8) * I * 0.05;
                            hitDisk = true;
                            break;
                        }
                    }
                    prev = p;
                    if (phi > 12.0) break;
                }
                if (!hitDisk && !hitHorizon)
                {
                    // direção de saída: a do último ponto (quase radial longe do buraco)
                    float3 outDir = normalize(cos(phi) * e1 + sin(phi) * e2);
                    col = Stars(outDir) * (_Band == 4 || _Band == 0 ? 0.0 : (_Band == 1 ? 1.5 : (_Band == 3 ? 0.5 : 1.0)));
                }
                col *= _Exposure;
                col = col / (1.0 + col);   // tom suave: o centro do disco não satura em branco puro
                return half4(col, 1);
            }
            ENDCG
        }
    }
}
