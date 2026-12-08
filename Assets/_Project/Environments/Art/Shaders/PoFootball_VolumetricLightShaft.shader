// Volumetric stadium floodlight god-ray shafts (#13).
// Bounded budget: 1 pass, <= 28 ALU ops, 0 texture samplers, WebGL & mobile safe.
Shader "PoFootball/VolumetricLightShaft"
{
    Properties
    {
        _Color("Shaft color", Color) = (1.0, 0.96, 0.86, 0.16)
        _Density("Scattering density", Range(0, 1)) = 0.35
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+3" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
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
                half4 _Color;
                float _Density;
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
                // Conical beam widening from uv.y = 0 (tower) to uv.y = 1 (field).
                float beamWidth = lerp(0.08, 0.48, input.uv.y);
                float radial = abs(input.uv.x - 0.5) / max(beamWidth, 0.01);
                float coneMask = saturate(1.0 - radial);
                coneMask *= coneMask;

                float axialFade = smoothstep(0.0, 0.12, input.uv.y) * (1.0 - smoothstep(0.55, 1.0, input.uv.y));
                float dustWave = 0.85 + 0.15 * sin((input.uv.y * 14.0) - (_Time.y * 1.4) + (input.uv.x * 6.0));
                half alpha = saturate(coneMask * axialFade * dustWave * _Density * _Color.a) * input.color.a;
                return half4(_Color.rgb * input.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
