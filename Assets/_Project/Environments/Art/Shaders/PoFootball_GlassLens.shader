// Physically plausible broadcast glass & rain-lens refraction shader (#11).
// Bounded budget: 1 pass, <= 38 ALU ops, 0 grab passes (WebGL & mobile safe).
Shader "PoFootball/GlassLens"
{
    Properties
    {
        _Tint("Glass tint", Color) = (0.78, 0.90, 1.0, 0.14)
        _FresnelPower("Fresnel power", Range(1, 6)) = 3.2
        _RainIntensity("Rain droplet intensity", Range(0, 1)) = 0.0
        _RefractionStrength("Micro refraction strength", Range(0, 0.25)) = 0.08
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+5" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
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
                half4 _Tint;
                float _FresnelPower;
                float _RainIntensity;
                float _RefractionStrength;
            CBUFFER_END

            float GlassHash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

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
                float2 centered = (input.uv - 0.5) * 2.0;
                float edgeDist = saturate(length(centered));
                float fresnel = pow(edgeDist, _FresnelPower);

                // Analytic rain droplet lens beads sliding down the camera glass.
                float dropSpec = 0.0;
                if (_RainIntensity > 0.02)
                {
                    float2 grid = input.uv * float2(12.0, 7.0);
                    grid.y += _Time.y * (0.45 + 0.55 * _RainIntensity);
                    float2 cell = floor(grid);
                    float2 local = frac(grid) - 0.5;
                    float rnd = GlassHash(cell);
                    float radius = lerp(0.08, 0.24, rnd) * _RainIntensity;
                    float d = length(local);
                    float bead = smoothstep(radius, radius * 0.25, d);
                    float refractHighlight = saturate(dot(normalize(local + 1e-4), float2(-0.5, 0.85)));
                    dropSpec = bead * (0.35 + 0.65 * refractHighlight) * step(0.55, rnd);
                }

                // Subtle chromatic glass glint along upper-left lens bevel.
                float glint = saturate(dot(centered, float2(-0.6, 0.8))) * fresnel * _RefractionStrength * 6.0;
                half3 rgb = _Tint.rgb + half3(glint * 0.95, glint, glint * 1.15) + dropSpec.xxx * 0.65;
                half alpha = saturate((_Tint.a * fresnel) + (dropSpec * 0.42)) * input.color.a;
                return half4(rgb * input.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
