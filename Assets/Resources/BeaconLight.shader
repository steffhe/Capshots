// A see-through column of light for objective beacons (BeaconPillar: Domination points, dropped caps).
// Drawn on an open cylinder whose uv.y runs from the floor (0) to the top (1): softest at the silhouette,
// brightest low down, fading away towards the top, with faint bands drifting upwards. Additive, so it
// glows (and blooms with HDR colours) without hiding what's behind it.
Shader "Capshots/Beacon Light"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 1, 1, 0.5)
        _Softness ("Edge softness", Float) = 1.6
        _Rise ("Band speed", Float) = 0.6
        _Bands ("Band count", Float) = 3
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Blend SrcAlpha One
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
                half _Softness;
                half _Rise;
                half _Bands;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                // 1 facing the camera (the middle of the column), 0 at its silhouette
                half facing = abs(dot(normalize(input.normalWS), view));
                half core = pow(facing, _Softness);

                half y = input.uv.y;
                // Bright at the foot, gone by the top
                half height = smoothstep(0.0h, 0.05h, y) * pow(saturate(1.0h - y), 1.7h);
                half foot = 1.0h + 1.5h * saturate(1.0h - y * 8.0h);

                float t = _Time.y;
                half bands = 0.5h + 0.5h * sin((y * _Bands - t * _Rise) * 6.2831853);
                half streaks = 0.5h + 0.5h * sin(input.uv.x * 6.2831853 * 6.0 + y * 4.0 - t * 0.8);
                // Cel shading: a flat core in a flat column, with clean bands
                core = lerp(core, 0.3h * ToonEdge(0.2, core) + 0.5h * ToonEdge(0.6, core), ToonHard());
                bands = lerp(bands, ToonEdge(0.5, bands), ToonHard());
                half shimmer = lerp(1.0h, bands, 0.35h) * lerp(1.0h, streaks, 0.2h * (1.0h - ToonHard()));

                half alpha = saturate(_Color.a * core * height * foot * shimmer);
                return half4(_Color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
