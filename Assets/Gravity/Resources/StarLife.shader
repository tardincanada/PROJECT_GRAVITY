// Nascimento e morte de uma estrela (unidades do objeto: UA). Desenha, aditivo:
//  parcelas de gás (0) e poeira (1): caem da nuvem girando até o raio de pouso e depois giram no disco (Kepler);
//  ejetos (2): depois da morte, a casca da supernova (filamentos, cor esfriando) ou da nebulosa planetária (ampulheta);
//  a estrela (cor pela temperatura, tamanho pelo raio, clarão da supernova), os feixes do pulsar e os planetas.
Shader "Gravity/StarLife"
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
            #define EYE_POS (mul(UNITY_MATRIX_I_V, float4(0, 0, 0, 1)).xyz)

            StructuredBuffer<float4> _A;
            StructuredBuffer<float4> _B;
            StructuredBuffer<float4> _Planets;
            uint _N;
            int _PlanetCount;
            float _SinceDeath;
            float _Time0, _Orbit, _StarMass, _TCollapse, _TDisk, _TDeath, _TMS, _Supernova, _GiantR, _SnowLine, _Exposure;

            struct appdata { float4 vertex : POSITION; uint vid : SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 col : COLOR; float shape : TEXCOORD1; float4 light : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            float Hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float Noise(float3 x)
            {
                float3 i = floor(x), f = frac(x); f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x), lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x), lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            float3 Blackbody(float T)
            {
                T = clamp(T, 1000, 40000) / 100.0;
                float3 c;
                c.r = T <= 66 ? 1.0 : saturate(1.292936 * pow(T - 60, -0.1332047592));
                c.g = T <= 66 ? saturate(0.39008157 * log(T) - 0.63184144) : saturate(1.1298909 * pow(T - 60, -0.0755148492));
                c.b = T >= 66 ? 1.0 : (T <= 19 ? 0.0 : saturate(0.54320679 * log(T - 10) - 1.19625409));
                return c;
            }

            v2f Hide(v2f o) { o.pos = float4(0, 0, -10, 1); return o; }

            // quadrado virado para o olho, centro c (objeto), raio r (objeto); raio mínimo angular para não sumir de longe
            v2f Sprite(v2f o, float3 c, float r, float minAng, float2 corner, float3 col, bool keepBright = false)
            {
                float3 wp = mul(unity_ObjectToWorld, float4(c, 1)).xyz;
                float scale = length(float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20));
                float dist = distance(wp, EYE_POS);
                float r0 = r * scale;
                float rad = max(r0, dist * minAng);
                if (!keepBright) col *= r0 >= rad ? 1.0 : (r0 / rad);
                wp += (UNITY_MATRIX_V[0].xyz * corner.x + UNITY_MATRIX_V[1].xyz * corner.y) * rad;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                o.uv = corner;
                o.col = half4(col * _Exposure, 1);
                return o;
            }

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                uint pid = v.vid >> 2, c = v.vid & 3;
                float2 corner = float2((c == 1 || c == 2) ? 1.0 : -1.0, (c >= 2) ? 1.0 : -1.0);
                float T = _Time0;
                o.shape = 0;

                if (pid < _N)
                {
                    float4 A = _A[pid], B = _B[pid];
                    float kind = floor(B.w), rnd = frac(B.w);
                    if (kind > 1.5)
                    {
                        // ejetos: só depois da morte
                        float s = _SinceDeath;
                        if (s <= 0) return Hide(o);
                        float cz = A.x, ph = A.y, vel = A.z, r2 = A.w;
                        float sz = sqrt(saturate(1 - cz * cz));
                        float3 dir = float3(sz * cos(ph), cz, sz * sin(ph));
                        float rr;
                        float3 col;
                        float bright;
                        if (_Supernova > 0.5)
                        {
                            // casca com dedos de Rayleigh-Taylor (ruído na direção) e uma camada mais lenta por dentro
                            float n = Noise(dir * 6.0 + 3.1) * 0.6 + Noise(dir * 17.0) * 0.4;
                            float inner = r2 < 0.25 ? 0.55 : 1.0;
                            rr = vel * s * inner * (0.75 + 0.5 * n);
                            // cor: azul-branco muito quente nos primeiros dias, amarelo, depois laranja/vermelho (hidrogênio)
                            // e verde-azulado (oxigênio) nos filamentos, apagando em séculos
                            float hot = exp(-s / 0.08);
                            float3 neb = r2 < 0.5 ? float3(1.0, 0.25, 0.15) : (r2 < 0.75 ? float3(0.25, 1.0, 0.7) : float3(1.0, 0.6, 0.2));
                            col = lerp(neb, float3(0.7, 0.85, 1.0), hot);
                            bright = (0.3 + 3.0 * hot) * (0.4 + 0.6 * n) / (1.0 + s / 300.0);
                            float size = max(rr * 0.035, 0.05);
                            return Sprite(o, dir * rr, size, 0.004, corner, col * bright);
                        }
                        else
                        {
                            // nebulosa planetária: ampulheta (mais rápida nos polos), anel brilhante, azul-esverdeado dentro e vermelho fora
                            float bip = 1.0 + 1.2 * cz * cz;
                            float n = Noise(dir * 9.0);
                            rr = vel * s * bip * (0.85 + 0.3 * n);
                            col = r2 < 0.45 ? float3(0.2, 0.9, 0.8) : float3(1.0, 0.3, 0.35);
                            bright = 0.9 * exp(-s / 40000.0) * (0.5 + n);
                            return Sprite(o, dir * rr, max(rr * 0.03, 0.02), 0.003, corner, col * bright);
                        }
                    }
                    // gás e poeira
                    if (_SinceDeath > 0) return Hide(o);
                    float r0 = A.x, cz0 = A.y, ph0 = A.z, rland = A.w;
                    float tland = B.x;
                    float3 p;
                    float alpha = 1.0;
                    if (T < tland)
                    {
                        // caindo: o raio encolhe em queda livre, a parcela desce para o plano e gira cada vez mais rápido
                        float s = saturate(T / tland);
                        float r = max(rland, r0 * pow(1.0 - s, 2.0 / 3.0));
                        float f = saturate((r - rland) / max(r0 - rland, 1e-3));
                        float cz = cz0 * sqrt(f);
                        float swirl = clamp(sqrt(r0 / rland), 0.0, 8.0);
                        float ph = ph0 + swirl * (1.0 - f);
                        float sz = sqrt(saturate(1 - cz * cz));
                        p = float3(sz * cos(ph), cz, sz * sin(ph)) * r;
                    }
                    else
                    {
                        // no disco: órbita de Kepler (relógio das órbitas); o gás escoa para dentro devagar
                        float age = T - tland;
                        float r = rland * (kind < 0.5 ? (1.0 - 0.35 * saturate(age / max(_TDisk - _TCollapse, 1))) : 1.0);
                        r = max(r, 0.05);
                        float period = pow(r, 1.5) / sqrt(max(_StarMass, 0.05));
                        float sz0 = sqrt(saturate(1 - cz0 * cz0));
                        float ph = ph0 + 6.2832 * _Orbit / max(period, 0.02) + rnd * 6.2832;
                        float h = (kind < 0.5 ? 0.06 : 0.015) * r * (2 * B.y * 10 - 1);
                        p = float3(cos(ph) * r, h, sin(ph) * r);
                        // o gás some quando o disco se dissipa; a poeira vira planetas antes disso
                        if (kind < 0.5) alpha = saturate(1.0 - (T - _TDisk) / max(0.5 * (_TDisk - _TCollapse), 1));
                        else alpha = saturate(1.0 - (T - _TCollapse) / max(_TDisk - _TCollapse, 1));
                        alpha = max(alpha, 0);
                    }
                    if (alpha <= 0.002) return Hide(o);
                    float rp = length(p.xz);
                    float3 col;
                    if (kind < 0.5)
                    {
                        // gás: frio e escuro longe, morno (rosado) perto da estrela
                        float warm = saturate(3.0 / max(rp, 0.1));
                        col = lerp(float3(0.25, 0.3, 0.6), float3(1.0, 0.55, 0.5), warm) * 0.35;
                    }
                    else col = rp > _SnowLine ? float3(0.75, 0.85, 1.0) * 0.5 : float3(0.85, 0.55, 0.3) * 0.5;   // poeira: gelo além da linha de neve
                    float size = max(0.004 * max(length(p), rland), 0.01) * (kind < 0.5 ? 3.0 : 1.2);
                    return Sprite(o, p, size, 0.0025, corner, col * alpha);
                }

                uint k = pid - _N;
                // feixes do pulsar (dois últimos lugares): giram em torno de um eixo inclinado
                if (k >= 126)
                {
                    float s = _SinceDeath;
                    if (_Supernova < 0.5 || s < 0.5 || _PlanetCount <= 0 || _Planets[1].x <= 0) return Hide(o);
                    float ang = _Orbit * 40.0;
                    float3 axis = normalize(float3(sin(ang) * 0.6, 1, cos(ang) * 0.6)) * (k == 126 ? 1 : -1);
                    float len = 0.6 * (_Planets[0].w > 0 ? 1 : 1) * min(3000.0 * s, 2e5) * 0.3;
                    float3 c0 = axis * len * (corner.y * 0.5 + 0.5);
                    float3 wp = mul(unity_ObjectToWorld, float4(c0, 1)).xyz;
                    float3 side = normalize(cross(mul((float3x3)unity_ObjectToWorld, axis), wp - EYE_POS));
                    float scale = length(float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20));
                    wp += side * corner.x * len * scale * 0.03 * (1 - (corner.y * 0.5 + 0.5) * 0.7);
                    o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1));
                    o.uv = float2(corner.x, 0);
                    o.shape = 2;
                    o.col = half4(float3(0.6, 0.8, 1.0) * 0.6 * _Exposure, 1);
                    return o;
                }
                if ((int)k >= _PlanetCount) return Hide(o);
                float4 P = _Planets[k * 2], Q = _Planets[k * 2 + 1];
                if (k == 0)
                {
                    // a estrela: temperatura → cor, luminosidade → brilho (log), raio → tamanho
                    float Teff = Q.x, L = Q.y;
                    if (Teff <= 0)
                    {
                        // buraco negro: um ponto escuro não aparece em aditivo; um anel fino de luz desviada
                        o.shape = 3;
                        return Sprite(o, P.xyz, 0.002, 0.01, corner, float3(0.5, 0.4, 0.8));
                    }
                    float3 col = Blackbody(min(Teff, 40000)) * (1.5 + 0.6 * log10(1 + L));
                    if (Teff > 50000) col = float3(0.7, 0.85, 1.0) * 1.2;   // estrela de nêutrons / anã branca muito quente
                    float s = _SinceDeath;
                    float flash = (_Supernova > 0.5 && s > 0 && s < 3) ? 40.0 * exp(-s / 0.15) : 0;
                    o.shape = 1;
                    return Sprite(o, P.xyz, max(P.w, 0.002) * (1 + flash * 2), 0.03 * (1 + flash * 0.5), corner, col * (1 + flash), true);
                }
                // planetas
                float type = Q.x;
                float3 col = type > 2.5 ? float3(0.95, 0.75, 0.45) : (type > 1.5 ? float3(0.5, 0.85, 1.0) : (type > 0.5 ? float3(0.6, 0.6, 0.65) : float3(0.45, 0.4, 0.35)));
                if (Q.z > 0.5) col = lerp(col, float3(0.35, 0.75, 1.0), 0.45);   // na zona habitável: azul de oceano
                o.shape = 4;
                // direção da estrela no espaço da vista (x à direita, y para cima, z para o olho): ilumina a esfera
                float3 sw = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz - mul(unity_ObjectToWorld, float4(P.xyz, 1)).xyz;
                o.light = float4(normalize(mul((float3x3)UNITY_MATRIX_V, sw)), type);
                o = Sprite(o, P.xyz, P.w * 4.26e-5 * 300.0, 0.009 + 0.002 * min(P.w, 6.0), corner, col * 1.4, true);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r2 = dot(i.uv, i.uv);
                if (i.shape > 1.5 && i.shape < 2.5) { float a = exp(-i.uv.x * i.uv.x * 6.0); return half4(i.col.rgb * a, 1); }   // feixe
                if (r2 > 1) discard;
                if (i.shape > 3.5)
                {
                    // planeta: esfera iluminada pela estrela; lado da noite escuro; gigantes gasosos com faixas
                    float3 n = float3(i.uv, sqrt(saturate(1 - r2)));
                    float lit = saturate(dot(n, i.light.xyz));
                    float3 c = i.col.rgb;
                    if (i.light.w > 2.5) c *= 0.8 + 0.25 * sin(i.uv.y * 14.0 + sin(i.uv.x * 3.0));
                    float rim = pow(1 - n.z, 3) * 0.25;   // borda fina (atmosfera)
                    float edge = smoothstep(1.0, 0.9, sqrt(r2));
                    return half4((c * (0.06 + 1.1 * lit) + i.col.rgb * rim * lit) * edge, 1);
                }
                if (i.shape > 0.5 && i.shape < 1.5)
                {
                    // estrela: núcleo, halo e quatro raios de luz (difração), para não confundir com um planeta
                    float rr = sqrt(r2);
                    float core = exp(-r2 * 40.0) * 2.0 + exp(-r2 * 6.0) * 0.6;
                    float rays = (exp(-abs(i.uv.x) * 60.0) + exp(-abs(i.uv.y) * 60.0)) * saturate(1 - rr) * 0.6;
                    return half4(i.col.rgb * (core + rays), 1);
                }
                float a;
                if (i.shape > 2.5 && i.shape < 3.5) a = exp(-pow((sqrt(r2) - 0.55) * 8.0, 2.0));   // anel do buraco negro
                else if (i.shape > 3.5) a = saturate(1.2 - r2 * 1.4) + exp(-r2 * 6.0) * 0.5;      // planeta: disco nítido
                else if (i.shape > 0.5) a = exp(-r2 * 3.0) + 0.5 * exp(-r2 * 30.0);               // estrela: núcleo e halo
                else a = exp(-r2 * 5.0) - 0.0067;
                return half4(i.col.rgb * a, 1);
            }
            ENDCG
        }
    }
}
