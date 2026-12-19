// Emissive rainbow surface (Prism world): hue flows with world height and time, fresnel edge boost.
Shader "Spectra/Spectrum"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 12)) = 3.5
        _Scale ("Bands per metre", Range(0.005, 0.5)) = 0.045
        _Speed ("Flow Speed", Range(0, 2)) = 0.12
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Intensity, _Scale, _Speed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            half3 Hue(float t) { return saturate(half3(abs(t * 6 - 3) - 1, 2 - abs(t * 6 - 2), 2 - abs(t * 6 - 4))); }

            Varyings vert (Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 obj = i.positionWS - UNITY_MATRIX_M._m03_m13_m23;
                float t = frac(obj.y * _Scale + (obj.x + obj.z) * _Scale * 0.35 - _Time.y * _Speed);
                half ndv = saturate(abs(dot(normalize(i.normalWS), normalize(GetWorldSpaceViewDir(i.positionWS)))));
                half3 c = Hue(t) * _Intensity * (0.75 + 0.9 * pow(1 - ndv, 2));
                c = MixFog(c, saturate(i.fog * 0.6 + 0.4));
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
