// Cel shading: what drones, caps, props and plain scenery wear instead of URP Lit while the cel shading
// strength is above 0 (ToonLook swaps the shader on their shared materials). It reads Lit's own properties,
// so colours, skins, property blocks and spawn protection's ghost work the same. Normal maps are left out.
Shader "Capshots/Toon Surface"
{
    Properties
    {
        [MainTexture] _BaseMap("Pattern", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1, 1, 1, 1)
        [HideInInspector] _Color("Color (built-in)", Color) = (1, 1, 1, 1)
        _Smoothness("Smoothness", Range(0, 1)) = 0.5
        _Metallic("Metallic", Range(0, 1)) = 0
        [HideInInspector] _EmissionColor("Emission", Color) = (0, 0, 0, 1)
        [HideInInspector] _Cutoff("Cutoff", Float) = 0.5
        [HideInInspector] _Cull("Cull", Float) = 2
        // Lit's clear coat isn't used here: 1 marks a drone, cap or gun (ToonLook.Follow)
        [HideInInspector] _ClearCoatMask("Figure", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            float _CapshotsLowDetail; // 1 on Low quality (ToonLook)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 edges : TEXCOORD3; // scenery's lines (ToonEdgeInk); drones and caps have none
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 uvFog : TEXCOORD2;
                float4 edges : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uvFog = float3(input.uv * _BaseMap_ST.xy + _BaseMap_ST.zw, ComputeFogFactor(o.positionCS.z));
                o.edges = input.edges;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half3 paint = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uvFog.xy).rgb * _BaseColor.rgb;
                paint = ToonSaturate(paint, 0.15h);
                paint = lerp(ToonPaint(paint), paint, _ClearCoatMask);

                float4 shadowCoord = float4(0, 0, 0, 0);
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                shadowCoord = TransformWorldToShadowCoord(input.positionWS + _MainLightPosition.xyz * (TOON_FIGURE_CLEAR * _ClearCoatMask));
                #endif
                Light key = GetMainLight(shadowCoord, input.positionWS, half4(1, 1, 1, 1));
                half shadow = key.shadowAttenuation * key.distanceAttenuation;
                half angle = dot(n, key.direction);
                half3 fill = SampleSH(n), even = SampleSH(half3(0, 0, 0));
                // Figures: matte fabric (low smoothness, not metal) shades softly; glossy paint gets a broad highlight
                half matte = saturate(1.0h - _Smoothness / 0.3h) * (1.0h - _Metallic);
                half ramp = ToonSunRamp(angle, shadow);
                half3 light = ToonFill(fill, even, ramp, 0.6h) + key.color * ramp;
                light = lerp(light, ToonFigureFill(fill, even, n.y) + key.color * ToonFigureWarmth() * ToonFigureRamp(angle, shadow, matte), _ClearCoatMask);
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                    uint count = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(count)
                        Light lamp = GetAdditionalLight(lightIndex, input.positionWS);
                        light += lamp.color * (lamp.distanceAttenuation * ToonLampRamp(saturate(dot(n, lamp.direction))));
                    LIGHT_LOOP_END
                #endif

                half3 colour = paint * lerp(ToonLit(light), light, _ClearCoatMask) * (1.0h - 0.7h * _Metallic);

                // The surroundings in a few flat tones: the whole look of metal, a rim on anything glossy
                half edge = 1.0h - saturate(dot(n, v));
                half fresnel = edge * edge * edge * edge;
                // Read only where it shows: facing the view, anything but metal mirrors next to nothing.
                // Low quality never reads it: metal takes the average of the light around it instead.
                half3 surroundings = even * _Metallic;
                UNITY_BRANCH
                if (_CapshotsLowDetail < 0.5 && (_Metallic > 0.0h || fresnel * _Smoothness > 0.01h))
                    surroundings = GlossyEnvironmentReflection(reflect(-v, n), 1.0h - _Smoothness, 1.0h);
                half3 mirrored = ToonReflection(surroundings, _Metallic * _ClearCoatMask);
                colour += mirrored * lerp(half3(1, 1, 1) * (fresnel * lerp(0.3h, 0.12h, _ClearCoatMask) * _Smoothness), paint + fresnel * 0.4h, _Metallic);

                half highlight = ToonHighlight(n, SafeNormalize(key.direction + v), _Smoothness * lerp(1.0h, 0.72h, _ClearCoatMask * (1.0h - _Metallic))) * step(0.001h, dot(n, key.direction));
                colour += key.color * (highlight * shadow * _Smoothness) * lerp(half3(0.4h, 0.4h, 0.4h), paint, _Metallic);

                colour *= 1.0h - ToonEdgeInk(input.edges, input.positionWS) * (1.0h - _ClearCoatMask);
                half fog = InitializeInputDataFog(float4(input.positionWS, 1.0), input.uvFog.z);
                return half4(MixFog(colour, fog), 1);
            }
            ENDHLSL
        }

        // Switched on by ToonLook above half strength, and off for scenery and thin decals
        Pass
        {
            Name "Ink"
            Tags { "LightMode" = "CapshotsInk" }
            Cull Front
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
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 positionFog : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                o.positionFog.xyz = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = ToonOutline(o.positionFog.xyz, TransformObjectToWorldNormal(input.normalOS), 2.0, 0.022);
                o.positionFog.w = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half fog = InitializeInputDataFog(float4(input.positionFog.xyz, 1.0), input.positionFog.w);
                return half4(MixFog(ToonInk, fog), 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Lit/DEPTHNORMALS"
    }
    Fallback "Universal Render Pipeline/Lit"
}
