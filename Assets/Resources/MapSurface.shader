// The maps' walls, floors and props (MapSurface.cs): Simple Lit's lighting with one detail texture that
// carries relief, tone and gloss, so concrete, planks and tiles catch the light. No extra draw calls,
// tangents or keywords. _BaseMap: rg = slope, b = tone (0.8 = unchanged), a = gloss.
// _SpecColor.a = smoothness; _SpecColor.r above 0.5: the albedo is darkened by the vertex colour (corner
// shading baked into the mesh, MapSurface.Shaded).
// _Cutoff above 0.5: the pattern follows world position (metres) instead of the mesh's UVs.
// Below LOD 300 (Low quality, MapSurface.ApplyQuality) only the tone is drawn.
// Cel shading (ToonLook): flat colour in light bands, with ink along box edges (uv3, ToonEdgeInk).
Shader "Capshots/Map Surface"
{
    Properties
    {
        [MainTexture] _BaseMap("Detail", 2D) = "linearGrey" {}
        [MainColor] _BaseColor("Color", Color) = (1, 1, 1, 1)
        _SpecColor("Gloss in alpha", Color) = (0, 0, 0, 0.1)
        [HideInInspector] _EmissionColor("Emission", Color) = (0, 0, 0, 1)
        _Cutoff("World projected", Float) = 0
        _Smoothness("Smoothness", Range(0, 1)) = 0.1
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("Z Write", Float) = 1
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitInput.hlsl"
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
    #include "Assets/Shaders/Toon.hlsl"

    struct Attributes
    {
        float4 positionOS : POSITION;
        float3 normalOS : NORMAL;
        float2 uv : TEXCOORD0;
        float4 edges : TEXCOORD3;
        half4 color : COLOR;
        UNITY_VERTEX_INPUT_INSTANCE_ID
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float3 positionWS : TEXCOORD0;
        half3 normalWS : TEXCOORD1;
        float3 uvFog : TEXCOORD2;
        half shade : TEXCOORD3;
        float4 edges : TEXCOORD4;
        UNITY_VERTEX_INPUT_INSTANCE_ID
        UNITY_VERTEX_OUTPUT_STEREO
    };

    Varyings Vert(Attributes input)
    {
        Varyings o = (Varyings)0;
        UNITY_SETUP_INSTANCE_ID(input);
        UNITY_TRANSFER_INSTANCE_ID(input, o);
        UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
        o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
        o.positionCS = TransformWorldToHClip(o.positionWS);
        o.normalWS = TransformObjectToWorldNormal(input.normalOS);
        o.uvFog = float3(input.uv, ComputeFogFactor(o.positionCS.z));
        o.shade = _SpecColor.r > 0.5 ? input.color.r : 1.0;
        o.edges = input.edges;
        return o;
    }

    // The slope's direction on the surface, from how the UVs run across the screen
    half3 Relief(half3 normal, float3 position, float2 uv, half2 slope)
    {
        float3 dpx = ddx(position), dpy = ddy(position);
        float2 dux = ddx(uv), duy = ddy(uv);
        float3 perpY = cross(dpy, normal), perpX = cross(normal, dpx);
        float3 t = perpY * dux.x + perpX * duy.x;
        float3 b = perpY * dux.y + perpX * duy.y;
        float size = max(dot(t, t), dot(b, b));
        if (size < 1e-20) return normal;
        float side = dot(dpx, perpY) < 0 ? -1 : 1;
        return normalize(normal + (half3)((t * slope.x + b * slope.y) * (side * rsqrt(size))));
    }

    half4 ToonShade(Varyings input, half3 normal, half3 paint)
    {
        float3 p = input.positionWS;
        float4 shadowCoord = float4(0, 0, 0, 0);
        #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
        shadowCoord = TransformWorldToShadowCoord(p);
        #endif
        Light key = GetMainLight(shadowCoord, p, half4(1, 1, 1, 1));
        half ramp = ToonSunRamp(dot(normal, key.direction), key.shadowAttenuation * key.distanceAttenuation);
        // Less even than on the drones: the ambient light's direction is what tells walls from floors
        half3 light = ToonFill(SampleSH(normal), SampleSH(half3(0, 0, 0)), ramp, 0.25h) + key.color * ramp;
        #if defined(_ADDITIONAL_LIGHTS)
            InputData inputData = (InputData)0;
            inputData.positionWS = p;
            inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
            uint count = GetAdditionalLightsCount();
            LIGHT_LOOP_BEGIN(count)
                Light lamp = GetAdditionalLight(lightIndex, p);
                light += lamp.color * (lamp.distanceAttenuation * ToonLampRamp(saturate(dot(normal, lamp.direction))));
            LIGHT_LOOP_END
        #endif
        half3 colour = ToonPaint(ToonSaturate(paint, 0.22h)) * ToonLit(light) * (1.0h - ToonEdgeInk(input.edges, p));
        return half4(MixFog(colour, InitializeInputDataFog(float4(p, 1.0), input.uvFog.z)), 1);
    }

    half4 Shade(Varyings input, bool detailed)
    {
        UNITY_SETUP_INSTANCE_ID(input);
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
        half3 normal = normalize(input.normalWS);
        float3 p = input.positionWS;
        half3 facing = abs(normal);
        float2 flat2 = facing.y > 0.6 ? p.xz : facing.x > facing.z ? p.zy : p.xy;
        float2 uv = (_Cutoff > 0.5 ? flat2 : input.uvFog.xy) * _BaseMap_ST.xy;

        half4 detail = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
        half smoothness = _SpecColor.a;
        UNITY_BRANCH
        if (_CapshotsToon > 0.0)
        {
            half amount = ToonAmount(), hard = ToonHard();
            half tone = lerp(detail.b * 1.25h, 1.0h, 0.35h * amount + 0.4h * hard);
            // Corner shading as one clean darker band
            half corner = lerp(input.shade, lerp(0.76h, 1.0h, ToonEdge(0.9, input.shade)), hard);
            half3 bumped = detailed ? Relief(normal, p, uv, (detail.rg * 2.0 - 1.0) * (1.0h - 0.5h * amount - 0.5h * hard)) : normal;
            return ToonShade(input, bumped, _BaseColor.rgb * (tone * corner));
        }
        half3 albedo = _BaseColor.rgb * (detail.b * 1.25 * input.shade);
        if (detailed)
        {
            smoothness *= detail.a;
            normal = Relief(normal, p, uv, detail.rg * 2.0 - 1.0);
        }

        InputData inputData = (InputData)0;
        inputData.positionWS = p;
        inputData.positionCS = input.positionCS;
        inputData.normalWS = normal;
        inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(p);
        #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
        inputData.shadowCoord = TransformWorldToShadowCoord(p);
        #endif
        inputData.fogCoord = InitializeInputDataFog(float4(p, 1.0), input.uvFog.z);
        inputData.bakedGI = SampleSH(normal);
        inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
        inputData.shadowMask = half4(1, 1, 1, 1);

        SurfaceData surface = (SurfaceData)0;
        surface.albedo = albedo;
        surface.alpha = 1;
        surface.occlusion = 1;
        surface.specular = detailed ? smoothness * smoothness * 0.45 : 0;
        surface.smoothness = smoothness;
        half4 color = UniversalFragmentBlinnPhong(inputData, surface);

        // A faint sheen of the surroundings (MapReflection), mostly at a glancing angle
        if (detailed && _SpecColor.a > 0.12)
        {
            half edge = 1.0 - saturate(dot(normal, inputData.viewDirectionWS));
            half fresnel = smoothness * (0.008 + 0.28 * edge * edge * edge * edge);
            color.rgb += GlossyEnvironmentReflection(reflect(-inputData.viewDirectionWS, normal), 1.0 - smoothness, 1.0) * fresnel;
        }
        color.rgb = MixFog(color.rgb, inputData.fogCoord);
        return half4(color.rgb, 1);
    }

    half4 FragDetailed(Varyings input) : SV_Target { return Shade(input, true); }
    half4 FragPlain(Varyings input) : SV_Target { return Shade(input, false); }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "SimpleLit" }
        LOD 300

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 2.0
            #define _SPECULAR_COLOR 1
            #pragma vertex Vert
            #pragma fragment FragDetailed
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Simple Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Simple Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Simple Lit/DEPTHNORMALS"
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "SimpleLit" }
        LOD 100

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment FragPlain
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Simple Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Simple Lit/DEPTHONLY"
    }
    Fallback Off
}
