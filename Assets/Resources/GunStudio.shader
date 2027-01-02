Shader "Capshots/GunStudio"
{
    Properties
    {
        [MainColor] _BaseColor("Finish", Color) = (1,1,1,1)
        _Metallic("Metallic", Range(0,1)) = 0
        _Smoothness("Smoothness", Range(0,1)) = 0.5
        _Panel("Inset panel", Float) = 0
        _WorldGun("World lighting", Float) = 0
        [PerRendererData] _CapshotsPreviewSweep("Preview highlight", Float) = 0
        // A pattern laid over the paint: its inks and how much they cover (SurfacePatterns.Cover)
        _Coating("Pattern on", Float) = 0
        [NoScaleOffset] _Pattern("Pattern", 2D) = "black" {}
        // Repeats per unit of uv (drones, _PatternUV 1) or per metre of gun, where it's laid on from the side each face is turned to
        _PatternTiling("Pattern tiling", Float) = 1
        _PatternUV("Pattern by uv", Float) = 0
        _InkMetal("Ink metallic", Range(0,1)) = 0
        _InkGlow("Ink glow", Float) = 0
        // How strongly the paint turns from violet to cyan with the view
        _Film("Colour film", Range(0,1)) = 0
        _Brush("Brushed finish", Float) = 0
        _Grip("Grip texture", Float) = 0
        // 0 on drones: their meshes have no recess data in uv3, and could get their ordinary uv instead
        _Recess("Recesses in uv3", Float) = 1
        // GunParts.Merge: uv3 holds each point's place in its own part (xyz) and its recess (w), uv2 the part's size
        _Merged("Merged parts", Float) = 0
        [NoScaleOffset] _Studio("Studio", Cube) = "" {}
        [HDR] _EmissionColor("Emission", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "GunStudio"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _EmissionColor;
                half _Coating, _Metallic, _Smoothness, _Panel, _WorldGun, _Brush, _Grip, _Recess, _Merged;
                half _PatternUV, _InkMetal, _InkGlow, _Film;
                float _PatternTiling;
                float _CapshotsPreviewSweep;
            CBUFFER_END
            TEXTURECUBE(_Studio);
            SAMPLER(sampler_Studio);
            TEXTURE2D(_Pattern);
            SAMPLER(sampler_Pattern);

            struct Input
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float3 partSize : TEXCOORD2;
                float4 cavity : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float4 local : TEXCOORD2;
                half3 fill : TEXCOORD3;
                float4 shadowCoord : TEXCOORD4;
                float3 place : TEXCOORD5; // on the pattern
            };
            Output Vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.local = _Merged > 0.5h ? float4(v.cavity.xyz, saturate(v.cavity.w) * _Recess)
                    : float4(v.positionOS, saturate(v.cavity.x) * _Recess);
                // In metres from the part's middle, the same whether it's drawn by itself (stretched by its transform) or merged
                float4x4 model = GetObjectToWorldMatrix();
                float3 stretch = float3(length(model._m00_m10_m20), length(model._m01_m11_m21), length(model._m02_m12_m22));
                if (_Merged > 0.5h) stretch *= v.partSize;
                o.place = (_PatternUV > 0.5h ? float3(v.uv, 0) : o.local.xyz * stretch) * _PatternTiling;
                o.fill = max(0.0h, SampleSH(o.normalWS));
                #if defined(_ADDITIONAL_LIGHTS_VERTEX)
                    o.fill += VertexLighting(o.positionWS, o.normalWS);
                #endif
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    o.shadowCoord = GetShadowCoord(GetVertexPositionInputs(v.positionOS));
                #else
                    o.shadowCoord = TransformWorldToShadowCoord(o.positionWS + _MainLightPosition.xyz * (TOON_FIGURE_CLEAR * ToonAmount()));
                #endif
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                // Anchor the preview rig to the camera, including its reflection strips.
                // Rotating a gun still moves highlights, turning the entire camera does not.
                if (_WorldGun <= 0.5h)
                {
                    n = mul((float3x3)UNITY_MATRIX_V, n);
                    v = mul((float3x3)UNITY_MATRIX_V, v);
                }
                half3 r = reflect(-v, n);
                half facing = saturate(dot(n, v));
                half rim = 1.0h - facing;
                half3 paint = _BaseColor.rgb;
                half metallic = _Metallic;
                half3 inkGlow = 0;
                UNITY_BRANCH
                if (_Coating > .5h)
                {
                    half turn = saturate(rim * 1.65h + r.y * .22h);
                    paint = lerp(paint, lerp(half3(.42,.045,.58), half3(.025,.63,.86), turn), _Film * (.32h + .43h * rim));
                    float2 uv = i.place.xy, dx = ddx(i.place.xy), dy = ddy(i.place.xy);
                    if (_PatternUV < .5h)
                    {
                        // From the side this face is turned to. Its own flat direction, so a part's faces don't blend into each other.
                        float3 px = ddx(i.place), py = ddy(i.place), side = abs(cross(px, py));
                        if (side.x >= side.y && side.x >= side.z) { uv = i.place.zy; dx = px.zy; dy = py.zy; }
                        else if (side.y >= side.z) { uv = i.place.zx; dx = px.zx; dy = py.zx; }
                    }
                    half4 ink = SAMPLE_TEXTURE2D_GRAD(_Pattern, sampler_Pattern, uv, dx, dy);
                    paint = lerp(paint, ink.rgb, ink.a);
                    metallic = lerp(metallic, _InkMetal, ink.a);
                    inkGlow = ink.rgb * (ink.a * _InkGlow);
                }
                half3 studio = SAMPLE_TEXTURECUBE_LOD(_Studio, sampler_Studio, r, (1 - _Smoothness) * 2.0h).rgb;
                // World guns receive scene shadows. A stable key keeps thumbnails, inspection
                // and the camera gun readable even when the overlay has no usable shadow map.
                half3 illumination;
                half3 keyDirection = normalize(half3(-.48h, .76h, .44h));
                half3 keyColor = half3(1.0h, .97h, .92h);
                if (_WorldGun > 0.5h)
                {
                    #if defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                        Light key = GetMainLight(TransformWorldToShadowCoord(i.positionWS + _MainLightPosition.xyz * (TOON_FIGURE_CLEAR * ToonAmount())));
                    #else
                        Light key = GetMainLight(i.shadowCoord);
                    #endif
                    keyDirection = key.direction;
                    keyColor = key.color * (key.distanceAttenuation * key.shadowAttenuation);
                    illumination = i.fill + keyColor * saturate(dot(n, keyDirection));
                    UNITY_BRANCH
                    if (_CapshotsToon > 0.0)
                    {
                        half ramp = ToonFigureRamp(dot(n, keyDirection), key.distanceAttenuation * key.shadowAttenuation);
                        illumination = ToonFigureFill(i.fill, SampleSH(half3(0, 0, 0)), n.y) + key.color * ToonFigureWarmth() * ramp;
                    }
                    #if defined(_ADDITIONAL_LIGHTS)
                        InputData inputData = (InputData)0;
                        inputData.positionWS = i.positionWS;
                        inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                        uint count = GetAdditionalLightsCount();
                        LIGHT_LOOP_BEGIN(count)
                            Light lamp = GetAdditionalLight(lightIndex, i.positionWS);
                            illumination += lamp.color * (lamp.distanceAttenuation * ToonLampRamp(saturate(dot(n, lamp.direction))));
                        LIGHT_LOOP_END
                    #endif
                    illumination = min(illumination, 1.65h);
                }
                else
                {
                    illumination = .46h + .18h * n.y * (1.0h - .7h * ToonAmount()) + .42h * ToonRamp(saturate(dot(n, keyDirection)));
                }

                half fresnel = rim * rim * rim * rim * rim;
                float grain = i.local.y * 360.0 + i.local.z * 7.0;
                half brushed = 1.0h + _Brush * .045h * sin(grain) * saturate(1.0 - fwidth(grain) * .36);
                half3 diffuse = paint * illumination;
                half3 spec = lerp(half3(.045h,.045h,.045h), paint, metallic);
                spec = lerp(spec, half3(.94h,.96h,1.0h), fresnel);
                half3 reflectionLight = lerp(half3(1,1,1), max(0.35h, saturate(illumination * 1.5h)), _WorldGun);
                half3 reflection = ToonReflection(studio, metallic) * reflectionLight * spec * (.50h + _Smoothness * 1.8h) * brushed;
                // A tight key highlight tinted by the metal (white on glaze and stone) sells the material.
                // Full precision: half pow() bands and sparkles at these exponents on mobile WebGL.
                float3 h = normalize((float3)keyDirection + (float3)v);
                float power = exp2(10.0 * _Smoothness + 1.0);
                half highlight = (half)(pow(saturate(dot((float3)n, h)), power) * min((power + 8.0) * .035, 6.0)) * saturate(dot(n, keyDirection));
                highlight = lerp(highlight, 1.2h * ToonHighlight(n, (half3)h, _Smoothness) * step(0.001h, dot(n, keyDirection)), ToonAmount());
                half3 surface = diffuse * (1.0h - .85h * metallic) + reflection + spec * keyColor * highlight * brushed;

                if (_CapshotsPreviewSweep != 0)
                {
                    half softBand = saturate(1 - abs(r.x - _CapshotsPreviewSweep) * 4);
                    surface += softBand * softBand * _Smoothness * (.07h + .16h * _Metallic) * half3(.82,.9,1);
                }

                // An inset seam on the side panels. Fade below pixel size instead of shimmering.
                float edge = max(abs(i.local.y), abs(i.local.z));
                float width = max(fwidth(edge), 0.001);
                half groove = 1 - smoothstep(0.009, 0.012 + width, abs(edge - 0.41));
                surface *= 1 - _Panel * groove * saturate(1 - 9 * width) * 0.42h;
                // Darken recessed cuts without baking a second texture. Leave emissive strips alone.
                surface *= 1.0h - .46h * i.local.w;
                // Material-uniform branch keeps derivatives coherent on WebGL.
                UNITY_BRANCH
                if (_Grip > 0.0h)
                {
                    float tread = i.local.y * 15.0;
                    float footprint = fwidth(tread);
                    half ridge = 1.0h - smoothstep(.06, .18 + footprint, abs(frac(tread) - .5));
                    surface *= 1.0h - .24h * ridge * saturate(1.0 - 2.5 * footprint);
                }
                return half4(surface + inkGlow + _EmissionColor.rgb, 1);
            }
            ENDHLSL
        }
        // The cel shading's outline, switched on by ToonLook above half strength
        Pass
        {
            Name "Ink"
            Tags { "LightMode"="CapshotsInk" }
            Cull Front
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Toon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _EmissionColor;
                half _Coating, _Metallic, _Smoothness, _Panel, _WorldGun, _Brush, _Grip, _Recess, _Merged;
                half _PatternUV, _InkMetal, _InkGlow, _Film;
                float _PatternTiling;
                float _CapshotsPreviewSweep;
            CBUFFER_END

            struct Input
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            float4 Vert(Input v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                return ToonOutline(TransformObjectToWorld(v.positionOS), TransformObjectToWorldNormal(v.normalOS), 1.5, 0.022);
            }
            half4 Frag() : SV_Target { return half4(ToonInk, 1); }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
    Fallback "Universal Render Pipeline/Lit"
}
