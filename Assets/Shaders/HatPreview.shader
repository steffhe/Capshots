Shader "Capshots/Hat Preview"
{
    Properties
    {
        _BaseColor ("Preview Tint", Color) = (0.62, 0.62, 0.64, 0.35)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            Varyings vert(float3 positionOS : POSITION, float3 normalOS : NORMAL)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(normalOS, false);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // A slowly moving studio highlight keeps the glint visible even when the drone is still.
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float3 light = normalize(float3(-0.6 + 0.32 * sin(_Time.y * 1.5), 0.8, -0.45));
                float3 halfway = SafeNormalize(view + light);
                half facing = saturate(dot(SafeNormalize(input.normalWS), halfway));
                half glint = pow(facing, 36.0h);
                // Cel shading: one crisp glint and a darker edge, like the drawn caps
                glint = lerp(glint, ToonEdge(0.94, facing), ToonHard());
                half rim = 1.0h - ToonEdge(0.32, saturate(dot(SafeNormalize(input.normalWS), view)));
                half3 silver = half3(0.88h, 0.92h, 0.98h);
                return half4(lerp(_BaseColor.rgb, silver, 0.55h * glint) * (1.0h - 0.6h * rim * ToonHard()), _BaseColor.a);
            }
            ENDHLSL
        }
    }
}
