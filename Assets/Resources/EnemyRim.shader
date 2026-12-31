// A narrow warm band on the shell of a living opponent, drawn by DroneBody. At full cel shading (ToonLook)
// every drone wears it, in its own colour (player or infected) and with a line round the outside. A friend
// (shown only while the ink is on) is in its own colour from the start; an opponent's band turns from the
// enemy orange to its own colour as the cel shading hardens.
Shader "Capshots/Enemy Rim"
{
    Properties
    {
        _Line("The drone's colour (alpha 0: the enemy orange)", Color) = (0, 0, 0, 0)
        _Friend("A friend: its own colour at any strength", Float) = 0
    }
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
            #include "Assets/Shaders/Toon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Line;
                half _Friend;
            CBUFFER_END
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
                half inner = 0.12h, outer = 0.40h + 0.16h * mobile, middle = 0.5h * (inner + outer);
                // Cel shading: a crisp edge
                half band = 1.0h - smoothstep(lerp(inner, middle - 0.02h, ToonHard()), lerp(outer, middle + 0.02h, ToonHard()), facing);
                // The dark outer contour reads against sky, and the warm inner band reads in shadow.
                half own = _Line.a * max(ToonHard(), _Friend);
                half3 tint = lerp(lerp(half3(0.14h, 0.045h, 0.055h), ToonInk, own), lerp(half3(0.96h, 0.48h, 0.29h), _Line.rgb, own),
                    smoothstep(0.04h, 0.24h, facing));
                return half4(tint, (0.68h + 0.13h * mobile) * band);
            }
            ENDHLSL
        }

        // Cel shading: the line round the drone's own ink, switched on by ToonLook above half strength
        Pass
        {
            Tags { "LightMode" = "CapshotsInk" }
            Cull Front
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Line;
                half _Friend;
            CBUFFER_END

            float4 Vert(float4 positionOS : POSITION, float3 normalOS : NORMAL) : SV_POSITION
            {
                // A friend's line a little narrower than an opponent's, so opponents stand out most
                return ToonOutline(TransformObjectToWorld(positionOS.xyz), TransformObjectToWorldNormal(normalOS), lerp(4.3, 3.7, _Friend), 0.05);
            }

            half4 Frag() : SV_Target { return half4(lerp(half3(0.96h, 0.40h, 0.16h), _Line.rgb, _Line.a), 1.0h); }
            ENDHLSL
        }
    }
}
