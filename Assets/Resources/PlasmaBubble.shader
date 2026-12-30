// A thin, transparent plasma shell. The centre stays readable behind the bright rim.
Shader "Capshots/Plasma Bubble"
{
    Properties
    {
        _Color ("Blast tint and fade", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half rim = 1.0h - saturate(dot(normalize(input.normalWS), view));
                rim *= rim;
                rim = lerp(rim, 0.35h * ToonEdge(0.2, rim) + 0.5h * ToonEdge(0.55, rim), ToonHard());
                half opacity = _Color.a * (0.12h + 0.68h * rim);
                return half4(_Color.rgb * (1.25h + 1.75h * rim), opacity);
            }
            ENDHLSL
        }
    }
}
