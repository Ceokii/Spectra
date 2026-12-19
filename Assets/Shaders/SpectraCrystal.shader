// The player Core: faceted energy crystal. Fresnel rim, inner glow and travelling sparkle bands, tinted at runtime.
Shader "Spectra/Crystal"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.6, 0.85, 1, 1)
        _Energy ("Energy", Range(0, 4)) = 1.2
        _Rim ("Rim Power", Range(0.5, 8)) = 2.5
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Crystal"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite On
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Energy;
                half _Rim;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewWS : TEXCOORD1;
                float3 posOS : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(p.positionWS);
                o.posOS = v.positionOS.xyz;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.normalWS);
                float3 v = normalize(i.viewWS);
                half ndv = saturate(dot(n, v));
                half rim = pow(1.0 - ndv, _Rim);
                // glints: environment reflection of the facets
                float3 r = reflect(-v, n);
                half3 env = GlossyEnvironmentReflection(r, 0.05, 1.0);
                Light mainLight = GetMainLight();
                half spec = pow(saturate(dot(r, mainLight.direction)), 64.0);
                // travelling energy bands along the crystal axis
                half bands = 0.5 + 0.5 * sin(i.posOS.z * 28.0 - _Time.y * 9.0);
                half3 core = _Tint.rgb * (_Energy * (0.55 + 0.45 * bands));
                half3 c = core * (0.35 + 0.65 * ndv) + _Tint.rgb * rim * 2.5 * _Energy + env * 0.6 + spec * mainLight.color * 2.0;
                half a = saturate(0.55 + rim * 0.45);
                return half4(c * a, a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
