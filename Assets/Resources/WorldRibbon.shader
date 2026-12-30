Shader "Capshots/World Ribbon"
{
    Properties { _Color ("Tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "WorldRibbon"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Toon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; half across : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color * _Color;
                output.across = input.uv.y * 2.0h - 1.0h;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                // One analytic cross-section: a luminous core inside a soft, player-coloured
                // shoulder. No textures, extra passes, additive halos or bloom dependency.
                half d = abs(input.across);
                half edge = 1.0h - smoothstep(0.48h, 1.0h, d);
                half core = 1.0h - smoothstep(0.06h, 0.46h, d);
                // Cel shading: a flat core in a flat band
                edge = lerp(edge, 1.0h - ToonEdge(0.8, d), ToonHard());
                core = lerp(core, 1.0h - ToonEdge(0.32, d), ToonHard());
                half alpha = input.color.a * edge * lerp(0.64h, 1.0h, core);
                half3 rgb = lerp(input.color.rgb, max(input.color.rgb, half3(0.94h, 0.94h, 0.94h)), core * 0.28h);
                return half4(rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
