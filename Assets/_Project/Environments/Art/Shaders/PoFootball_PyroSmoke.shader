// Bounded volumetric/particle curl-noise pyro & tunnel smoke shader (#14).
// Budget: 1 pass, <= 22 ALU ops, 0 texture samplers, WebGL & mobile safe.
Shader "PoFootball/PyroSmoke"
{
    Properties
    {
        _BaseColor("Smoke tint", Color) = (0.88, 0.92, 0.96, 0.35)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+4" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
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
                half4 _BaseColor;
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
                float2 p = (input.uv - 0.5) * 2.0;
                float r = length(p);
                float curl = sin(p.x * 5.0 + _Time.y * 1.6) * cos(p.y * 5.0 - _Time.y * 1.2) * 0.16;
                float softDisc = saturate(1.0 - (r + curl));
                softDisc *= softDisc;

                half3 lit = _BaseColor.rgb * input.color.rgb * (0.82 + 0.18 * (0.5 - p.y));
                half alpha = softDisc * _BaseColor.a * input.color.a;
                return half4(lit, alpha);
            }
            ENDHLSL
        }
    }
}
