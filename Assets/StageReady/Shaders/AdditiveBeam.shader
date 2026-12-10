// Stage Ready - soft additive light beam (spotlight cones in the haze, sun shafts).
// Mesh UV.y runs 0 at the light to 1 at the far end. Edges fade by view angle.
Shader "StageReady/AdditiveBeam"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.9, 0.75, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0.5
        _EdgeSoftness ("Edge Softness", Range(0.1, 8)) = 2
        _LengthFade ("Length Fade", Range(0.1, 8)) = 1.4
        _StartFade ("Start Fade", Range(0, 0.5)) = 0.05
        _NoiseSpeed ("Dust Drift Speed", Float) = 0.15
        _NoiseStrength ("Dust Drift Strength", Range(0, 1)) = 0.25
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Beam"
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
                half _Intensity;
                half _EdgeSoftness;
                half _LengthFade;
                half _StartFade;
                float _NoiseSpeed;
                half _NoiseStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.positionWS = p.positionWS;
                OUT.uv = IN.uv;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float3 n = normalize(IN.normalWS);
                float3 v = normalize(_WorldSpaceCameraPos - IN.positionWS);
                half facing = pow(saturate(abs(dot(n, v))), _EdgeSoftness);
                half along = pow(saturate(1.0 - IN.uv.y), _LengthFade) * saturate(IN.uv.y / max(_StartFade, 0.001));
                float3 q = IN.positionWS * 0.7 + _Time.y * _NoiseSpeed;
                half drift = 1.0h - _NoiseStrength * (0.5h + 0.5h * sin(q.x * 3.1 + sin(q.y * 2.3) + q.z * 1.7));
                half3 c = _Color.rgb * _Color.a * _Intensity * facing * along * drift;
                return half4(c, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
