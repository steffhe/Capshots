// A transparent spawn-protection field with a cyan rim and a soft rising band.
Shader "Capshots/Spawn Shield"
{
    Properties
    {
        _Strength ("Strength", Range(0, 1)) = 1
        _Sweep ("Sweep Height", Float) = -1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+5" "RenderType" = "Transparent" }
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
                float _Strength;
                float _Sweep;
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
                half height : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.height = input.positionOS.y + 0.5;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half facing = saturate(dot(normalize(input.normalWS), GetWorldSpaceNormalizeViewDir(input.positionWS)));
                half rim = (1.0h - facing) * (1.0h - facing);
                half band = 1.0h - smoothstep(0.0h, 0.09h, abs(input.height - _Sweep));
                // Cel shading: the same rim and band in flat tones
                rim = lerp(rim, 0.3h * ToonEdge(0.22, rim) + 0.5h * ToonEdge(0.55, rim), ToonHard());
                band = lerp(band, ToonEdge(0.5, band), ToonHard());
                half3 tint = lerp(half3(0.12h, 0.58h, 0.90h), half3(0.73h, 0.95h, 1.0h), rim);
                return half4(tint, _Strength * (0.028h + 0.74h * rim + band * (0.065h + 0.11h * rim)));
            }
            ENDHLSL
        }
    }
}
