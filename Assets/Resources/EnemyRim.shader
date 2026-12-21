// A narrow warm band on the shell of a living opponent, drawn by DroneBody.
Shader "Capshots/Enemy Rim"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            half _CapshotsTouchRim;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half facing = saturate(dot(normalize(input.normalWS), GetWorldSpaceNormalizeViewDir(input.positionWS)));
                // Keep the existing depth test. Widen the visible contour at low render heights.
                half mobile = _CapshotsTouchRim * saturate((1280.0 - _ScaledScreenParams.y) / 640.0);
                half band = 1.0h - smoothstep(0.12h, 0.40h + 0.16h * mobile, facing);
                // The dark outer contour reads against sky, and the warm inner band reads in shadow.
                half3 tint = lerp(half3(0.14h, 0.045h, 0.055h), half3(0.96h, 0.48h, 0.29h),
                    smoothstep(0.04h, 0.24h, facing));
                return half4(tint, (0.68h + 0.13h * mobile) * band);
            }
            ENDHLSL
        }
    }
}
