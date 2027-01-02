// Cel shading: what the maps' windows and glass walls wear instead of URP Lit while its strength is above 0
// (ToonLook.FollowGlass swaps the shader on their materials). The tint lies flat, and at full strength slanted
// streaks of light are drawn across the panes, sliding a little as you walk past. The streaks are faint and
// fade with distance, so they never hide a drone. Reads Lit's own properties; cosmetic.
// Shards are drawn instanced (OfficeGlass), and a build drops a shader's instanced version unless a saved
// material asks for it: Resources/GlassShard.mat is there for that, or the shards are invisible in builds.
Shader "Capshots/Toon Glass"
{
    Properties
    {
        [MainTexture] _BaseMap("Pattern", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1, 1, 1, 0.2)
        [HideInInspector] _Color("Color (built-in)", Color) = (1, 1, 1, 1)
        [HideInInspector] _Smoothness("Smoothness", Range(0, 1)) = 0.5
        [HideInInspector] _Metallic("Metallic", Range(0, 1)) = 0
        [HideInInspector] _EmissionColor("Emission", Color) = (0, 0, 0, 1)
        [HideInInspector] _Cull("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 uvFog : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uvFog = float3(input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            // A wide streak with a thin one beside it, every few metres along the pane; some are left out
            half Streaks(float3 p, half3 n)
            {
                float3 along = abs(n.x) > abs(n.z) ? float3(0, 0, 1) : float3(1, 0, 0);
                float at = (dot(p, along) + p.y * 0.6 + dot(GetCameraPositionWS(), along) * 0.25) / 2.7;
                float w = max(fwidth(at), 0.002), t = frac(at);
                half wide = (half)(saturate((t - 0.2) / w + 0.5) * saturate((0.36 - t) / w + 0.5));
                half thin = (half)(saturate((t - 0.42) / w + 0.5) * saturate((0.46 - t) / w + 0.5));
                half drawn = (half)step(0.4, frac(sin(floor(at) * 12.9898) * 437.585));
                half close = (half)saturate(1.5 - distance(p, GetCameraPositionWS()) / 24.0);
                return (wide + thin) * drawn * close * (half)step(abs(n.y), 0.5) * ToonHard();
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                half4 glass = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uvFog.xy) * _BaseColor;
                // Clear panes veil what's behind them less; frosted film and cracks keep their cover
                glass.a *= lerp(1.0h, 0.5h, ToonHard() * smoothstep(0.45h, 0.25h, glass.a));
                Light key = GetMainLight();
                half3 lit = SampleSH(n) + key.color * saturate(dot(n, key.direction));
                half3 flatLight = SampleSH(half3(0, 0, 0)) + key.color * 0.45h;
                half3 colour = glass.rgb * lerp(lit, flatLight, ToonAmount());
                half streak = Streaks(input.positionWS, n) * 0.13h * (1.0h - glass.a);
                colour = lerp(colour, flatLight, streak / max(streak + glass.a, 0.001h));
                half fog = InitializeInputDataFog(float4(input.positionWS, 1.0), input.uvFog.z);
                return half4(MixFog(colour, fog), saturate(glass.a + streak));
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
