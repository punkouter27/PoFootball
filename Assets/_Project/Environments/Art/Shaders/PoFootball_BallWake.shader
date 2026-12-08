// Aerodynamic refractive ball-wake & heat-haze ribbon shader (#15).
// Budget: 1 pass, <= 26 ALU ops, 0 extra render targets, WebGL & mobile safe.
Shader "PoFootball/BallWake"
{
    Properties
    {
        _WakeColor("Wake tint", Color) = (0.95, 0.97, 1.0, 0.42)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+4" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha One
        Cull Off
        ZWrite Off

        Pass
        {
            Tags { "LightMode" = "Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _WakeColor;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionHCS = TransformObjectToHClip(input.positionOS);
                o.uv = input.uv;
                o.color = input.color;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // uv.x runs 0 (tail) -> 1 (ball nose), uv.y runs across wake width.
                float edge = 1.0 - abs((input.uv.y - 0.5) * 2.0);
                float spiral = 0.65 + 0.35 * sin((input.uv.x * 26.0) - (_Time.y * 24.0) + (input.uv.y * 6.28318));
                float fade = smoothstep(0.0, 0.85, input.uv.x) * saturate(edge);

                // Subtle prismatic refraction shimmer across the wake rim.
                half3 chroma = half3(
                    0.92 + 0.14 * sin(input.uv.x * 12.0),
                    0.96,
                    1.0 + 0.16 * cos(input.uv.x * 12.0));

                half alpha = fade * spiral * _WakeColor.a * input.color.a;
                return half4(_WakeColor.rgb * chroma * input.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
