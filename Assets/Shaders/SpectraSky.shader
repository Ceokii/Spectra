// Procedural sky v2: three-colour gradient, sun with halo, clouds, aurora, stars, a giant planet with rings
// and three layers of distant mountain silhouettes (style per sector) fading into the horizon haze.
Shader "Spectra/Sky"
{
    Properties
    {
        _TopColor ("Top", Color) = (0.25, 0.35, 0.55, 1)
        _HorizonColor ("Horizon", Color) = (0.95, 0.82, 0.68, 1)
        _BottomColor ("Bottom", Color) = (0.2, 0.18, 0.16, 1)
        [HDR] _SunColor ("Sun", Color) = (3, 2.6, 2.2, 1)
        _SunDirection ("Sun Direction", Vector) = (0.3, 0.4, 0.8, 0)
        _SunSize ("Sun Size", Range(0.0005, 0.02)) = 0.0016
        _Clouds ("Cloud Amount", Range(0, 1)) = 0.35
        _Aurora ("Aurora", Range(0, 1)) = 0.25
        _Stars ("Stars", Range(0, 2)) = 0
        _MountainColor ("Mountain Color", Color) = (0.3, 0.28, 0.3, 1)
        _Mountains ("Mountain Height", Range(0, 2)) = 1
        _MountainStyle ("Mountain Style 0 hills 1 peaks 2 mesas 3 spires", Range(0, 3)) = 0
        _PlanetDirection ("Planet Direction", Vector) = (-0.5, 0.35, 0.8, 0)
        _PlanetSize ("Planet Size", Range(0, 0.4)) = 0
        _PlanetColor ("Planet Color", Color) = (0.8, 0.7, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor, _HorizonColor, _BottomColor, _SunColor, _MountainColor, _PlanetColor;
                float4 _SunDirection, _PlanetDirection;
                float _SunSize, _Clouds, _Aurora, _Stars, _Mountains, _MountainStyle, _PlanetSize;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            float hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float hash1(float p) { return frac(sin(p * 91.345) * 47453.5453); }
            float noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(hash(i), hash(i + float2(1, 0)), u.x), lerp(hash(i + float2(0, 1)), hash(i + float2(1, 1)), u.x), u.y);
            }
            float noise1(float x)
            {
                float i = floor(x), f = frac(x);
                return lerp(hash1(i), hash1(i + 1), f * f * (3 - 2 * f));
            }
            float fbm(float2 p)
            {
                float s = 0, a = 0.5;
                for (int k = 0; k < 4; k++) { s += a * noise(p); p *= 2.03; a *= 0.5; }
                return s;
            }
            float fbm1(float x)
            {
                float s = 0, a = 0.5;
                for (int k = 0; k < 4; k++) { s += a * noise1(x); x *= 2.11; a *= 0.5; }
                return s;
            }

            half3 spectrum(float t) { return saturate(half3(abs(t * 6 - 3) - 1, 2 - abs(t * 6 - 2), 2 - abs(t * 6 - 4))); }

            // silhouette height (in sin(elevation) units) of one mountain layer at azimuth x
            float Ridge(float x, float style)
            {
                float hills = fbm1(x);
                float peaks = pow(1 - abs(fbm1(x * 1.3) * 2 - 1), 3) * 1.3;
                float m = fbm1(x * 0.8);
                float mesas = smoothstep(0.42, 0.5, m) * (0.75 + 0.25 * noise1(x * 6)) + m * 0.15;
                float spires = pow(noise1(x * 4.0), 7) * 3.0 + hills * 0.35;
                float h = hills;
                h = lerp(h, peaks, saturate(style));
                h = lerp(h, mesas, saturate(style - 1));
                h = lerp(h, spires, saturate(style - 2));
                return h;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d = normalize(i.dir);
                float y = d.y;
                half3 col = y > 0 ? lerp(_HorizonColor.rgb, _TopColor.rgb, pow(saturate(y), 0.55))
                                  : lerp(_HorizonColor.rgb, _BottomColor.rgb, pow(saturate(-y), 0.35));
                col += _HorizonColor.rgb * 0.25 * exp(-abs(y) * 18.0);

                // stars (fade in near the zenith, twinkle)
                if (_Stars > 0)
                {
                    float2 sp = d.xz / (abs(d.y) + 0.35) * 160;
                    float2 cell = floor(sp);
                    float h = hash(cell);
                    float2 c = frac(sp) - (0.25 + 0.5 * float2(hash(cell + 3.1), hash(cell + 7.7)));
                    float star = smoothstep(0.06, 0.0, length(c)) * step(0.93, h);
                    star *= 0.6 + 0.4 * sin(_Time.y * (2 + h * 5) + h * 40);
                    col += star * _Stars * saturate(y * 3) * lerp(half3(1, 0.9, 0.8), half3(0.7, 0.85, 1), hash(cell + 1.3)) * 2.0;
                }

                // giant planet with a tilted ring
                if (_PlanetSize > 0)
                {
                    float3 pd = normalize(_PlanetDirection.xyz);
                    float3 right = normalize(cross(float3(0, 1, 0), pd));
                    float3 up = cross(pd, right);
                    float2 q = float2(dot(d, right), dot(d, up)) / _PlanetSize;
                    float front = step(0, dot(d, pd));
                    float r = length(q);
                    float disc = smoothstep(1.0, 0.985, r) * front;
                    float3 n = float3(q, sqrt(saturate(1 - r * r)));
                    float lit = saturate(dot(n, normalize(float3(0.6, 0.5, 0.6)))) * 0.85 + 0.15;
                    float bands = 0.75 + 0.25 * sin(q.y * 18 + fbm(q * 3) * 4);
                    half3 planet = _PlanetColor.rgb * lit * bands + _PlanetColor.rgb * pow(1 - n.z, 3) * 0.8;
                    col = lerp(col, planet, disc);
                    float2 rq = float2(q.x, (q.y - q.x * 0.25) * 4.0);
                    float rr = length(rq);
                    float ring = smoothstep(1.35, 1.4, rr) * smoothstep(2.3, 2.2, rr) * (0.55 + 0.45 * sin(rr * 40)) * front;
                    float behind = (q.y - q.x * 0.25) > 0 ? disc : 0;   // upper half of the ring passes behind the planet
                    col = lerp(col, _PlanetColor.rgb * 1.2 + 0.1, ring * 0.6 * (1 - behind));
                }

                // clouds
                float2 cp = d.xz / max(0.08, d.y + 0.25) * 1.3 + float2(_Time.x * 0.6, 0);
                float cl = smoothstep(0.45, 0.85, fbm(cp)) * _Clouds * saturate(y * 4.0);
                col = lerp(col, _HorizonColor.rgb * 1.08 + 0.05, cl * 0.5);

                // aurora
                float band = sin(d.x * 3.0 + fbm(d.xz * 2.0 + _Time.x) * 4.0) * 0.5 + 0.5;
                float aur = smoothstep(0.25, 0.75, y) * pow(band, 6.0) * _Aurora;
                col += spectrum(frac(d.x * 0.25 + 0.5)) * aur * 0.35;

                // sun
                float3 sd = normalize(_SunDirection.xyz);
                float sdot = saturate(dot(d, sd));
                float disc = smoothstep(1.0 - _SunSize, 1.0 - _SunSize * 0.6, sdot);
                col += _SunColor.rgb * (disc * 2.2 + pow(sdot, 400.0) * 0.35 + pow(sdot, 14.0) * 0.08);

                // distant mountain layers (far -> near), lit rim on the sun side, hazy toward the horizon
                if (_Mountains > 0 && y < 0.3)
                {
                    float az = atan2(d.x, d.z);
                    float wrapW = (az + PI) / (2 * PI);     // blend two windings so there is no seam at +-180 deg
                    float sunSide = pow(saturate(dot(normalize(d.xz + 1e-4), normalize(sd.xz + 1e-4)) * 0.5 + 0.5), 4);
                    [unroll] for (int L = 0; L < 3; L++)
                    {
                        float freq = 2.5 + L * 2.2;
                        float r0 = Ridge(az * freq + L * 17.3, _MountainStyle);
                        float r1 = Ridge((az - 2 * PI) * freq + L * 17.3, _MountainStyle);
                        float h = lerp(r0, r1, wrapW) * (0.05 + 0.035 * (2 - L)) * _Mountains - 0.012 - L * 0.006;
                        float cover = smoothstep(h + 0.0015, h - 0.0015, y);
                        float haze = 0.62 - L * 0.24;                                    // far layers sink into the haze
                        half3 mc = lerp(_MountainColor.rgb, _HorizonColor.rgb, haze);
                        mc *= 0.9 + 0.25 * saturate((y - h + 0.05) * 12);                // slightly lighter toward the top
                        float rim = smoothstep(h - 0.006, h, y) * sunSide;
                        mc += _SunColor.rgb * rim * 0.12;
                        col = lerp(col, mc, cover);
                    }
                }
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
