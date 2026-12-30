// A soft dark pool on the ground under a hovering drone (HoverVisuals), drawn just before the drone's own
// coloured glow so the glow sits on top. Round falloff from the quad's uv, no texture. Local and cosmetic.
Shader "Capshots/Contact Shadow"
{
    Properties { _BaseColor("Colour (alpha: strength)", Color) = (0.05, 0.06, 0.13, 0.4) }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv * 2.0 - 1.0;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half r = (half)length(input.uv);
                // A darker core with a soft shoulder, nothing at the quad's edge
                half a = (1.0h - smoothstep(0.25h, 1.0h, r)) * lerp(1.0h, 0.7h, smoothstep(0.0h, 0.5h, r));
                return half4(_BaseColor.rgb, _BaseColor.a * a);
            }
            ENDHLSL
        }
    }
}
