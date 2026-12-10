// Stage Ready - animated LED wall (URP, unlit, single-pass-instanced VR friendly).
// Shows a slide texture with a crossfade from the previous slide, scrolling scanlines,
// a slow refresh bar, a subtle shimmer and an LED pixel grid that fades out with distance.
Shader "StageReady/LEDScreen"
{
    Properties
    {
        _BaseMap ("Slide", 2D) = "white" {}
        _PrevMap ("Previous Slide", 2D) = "black" {}
        _Blend ("Crossfade (0 = previous, 1 = current)", Range(0, 1)) = 1
        _Brightness ("Brightness", Range(0, 3)) = 1.15
        _ScanlineDensity ("Scanline Density (lines)", Float) = 220
        _ScanlineSpeed ("Scanline Scroll Speed", Float) = 6
        _ScanlineStrength ("Scanline Strength", Range(0, 1)) = 0.12
        _BarSpeed ("Refresh Bar Speed", Float) = 0.12
        _BarStrength ("Refresh Bar Strength", Range(0, 1)) = 0.10
        _ShimmerStrength ("Shimmer Strength", Range(0, 0.5)) = 0.05
        _GridCells ("LED Grid Cells (across)", Float) = 384
        _GridAspect ("Grid Aspect (height / width)", Float) = 0.5625
        _GridStrength ("LED Grid Strength", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "LEDScreen"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_PrevMap); SAMPLER(sampler_PrevMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _PrevMap_ST;
                half _Blend;
                half _Brightness;
                float _ScanlineDensity;
                float _ScanlineSpeed;
                half _ScanlineStrength;
                float _BarSpeed;
                half _BarStrength;
                half _ShimmerStrength;
                float _GridCells;
                float _GridAspect;
                half _GridStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float fogFactor : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = p.positionCS;
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);
                float2 uv = IN.uv;
                float t = _Time.y;

                half3 cur = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, TRANSFORM_TEX(uv, _BaseMap)).rgb;
                half3 prev = SAMPLE_TEXTURE2D(_PrevMap, sampler_PrevMap, TRANSFORM_TEX(uv, _PrevMap)).rgb;
                half3 col = lerp(prev, cur, _Blend);

                // Scrolling scanlines.
                half scan = 0.5h + 0.5h * sin((uv.y * _ScanlineDensity + t * _ScanlineSpeed) * 6.2831853);
                col *= 1.0h - _ScanlineStrength * scan;

                // Slow bright refresh bar travelling down the screen.
                float barPos = frac(-t * _BarSpeed);
                float d = abs(uv.y - barPos);
                d = min(d, 1.0 - d);
                col *= 1.0h + _BarStrength * exp(-d * d * 900.0);

                // Gentle shimmer.
                half shimmer = sin(t * 7.0 + uv.x * 37.0) * sin(t * 3.1 + uv.y * 53.0);
                col *= 1.0h + _ShimmerStrength * shimmer;

                // LED pixel grid, faded out when cells get smaller than a screen pixel (no moire).
                float2 cells = uv * float2(_GridCells, _GridCells * _GridAspect);
                float2 f = abs(frac(cells) - 0.5) * 2.0;
                half grid = (1.0h - smoothstep(0.55, 1.0, f.x)) * (1.0h - smoothstep(0.55, 1.0, f.y));
                float footprint = max(fwidth(cells.x), fwidth(cells.y));
                half gridFade = saturate(1.0 - footprint * 1.5);
                col *= lerp(1.0h, lerp(0.35h, 1.15h, grid), _GridStrength * gridFade);

                col *= _Brightness;
                col = MixFog(col, IN.fogFactor);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
