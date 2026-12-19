// Additive light shaft (god-ray column). UV.v = 0 at the source, 1 at the far end. Faces seen edge-on fade out,
// so the column reads as volumetric light without any post effect. Colour from _Color (property blocks per sector).
Shader "Spectra/Beam"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1.5, 1.3, 1.0, 1)
        _Falloff ("Length Falloff", Range(0.2, 6)) = 1.6
        _Edge ("Edge Softness", Range(0.5, 6)) = 2.0
        _Flicker ("Shimmer", Range(0, 1)) = 0.25
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Falloff, _Edge, _Flicker;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewWS : TEXCOORD2;
                float dist : TEXCOORD3;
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
                o.uv = v.uv;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(p.positionWS);
                o.dist = length(o.viewWS);
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half ndv = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                half edge = pow(ndv, _Edge);                       // bright core, invisible silhouette
                half along = pow(saturate(1 - i.uv.y), _Falloff) * saturate(i.uv.y * 20);
                half shimmer = 1 - _Flicker * (0.5 + 0.5 * sin(i.uv.y * 40 - _Time.y * 3 + i.uv.x * 25));
                half nearFade = saturate((i.dist - 6) / 30);         // never blinds the player up close
                half3 c = _Color.rgb * edge * along * shimmer * nearFade;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
