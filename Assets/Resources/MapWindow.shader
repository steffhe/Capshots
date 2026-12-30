// Dark window glass on the daytime maps (MapSurface.Window: Downtown's buildings, Test Site 07's windows
// and cars). It mirrors the sky and its clouds (DaySky.hlsl) over a dim skyline, stronger at a glancing
// angle and slightly wavy like real panes. No textures of its own, no real reflections, no extra draws.
// Cel shading (ToonLook): the mirrored sky in flat bands with crisp clouds, and ink along the edges.
// The properties match Simple Lit's, whose shadow and depth passes it uses.
Shader "Capshots/Map Window"
{
    Properties
    {
        [HideInInspector] _BaseMap("Unused", 2D) = "white" {}
        [MainColor] _BaseColor("Glass", Color) = (0.19, 0.29, 0.38, 1)
        [HideInInspector] _SpecColor("Unused", Color) = (0, 0, 0, 0)
        [HideInInspector] _EmissionColor("Unused", Color) = (0, 0, 0, 1)
        [HideInInspector] _Cutoff("Unused", Float) = 0
        [HideInInspector] _Smoothness("Unused", Float) = 0
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _ZWrite("Z Write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "UniversalMaterialType" = "SimpleLit" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Shaders/Toon.hlsl"
            #include "DaySky.hlsl"

            float4 _DayTop, _DayHorizon, _DaySun;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 edges : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float fog : TEXCOORD2;
                float4 edges : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                o.edges = input.edges;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 normal = normalize(input.normalWS);
                float3 p = input.positionWS;
                half3 view = GetWorldSpaceNormalizeViewDir(p);

                // Slightly uneven glass
                half3 wavy = normalize(normal + 0.006 * sin(p.yzx * 1.7 + p.zxy * 0.9));
                float3 r = reflect(-view, wavy);
                half hard = ToonHard();
                float climb = pow(saturate(r.y), 0.45);
                climb = lerp(climb, ToonSteps(climb * 4.0) / 4.0, hard);
                half3 sky = lerp(_DayHorizon.rgb, _DayTop.rgb, climb);
                half4 clouds = DayClouds(r, _DaySun.xyz);
                clouds.a = lerp(clouds.a, 0.8h * ToonEdge(0.45, clouds.a), hard);
                sky = lerp(sky, clouds.rgb, clouds.a);
                // The buildings across the street, as a dim band below an uneven roof line
                float2 side = abs(r.xz), across = r.xz / max(max(side.x, side.y), 0.001);
                float along = (side.x > side.y ? across.y * sign(r.x) : across.x * sign(r.z)) * 6.0;
                half roofs = 0.08 + 0.08 * frac(sin(floor(along) * 12.99) * 43.76);
                sky = lerp(_DayTop.rgb * 0.22, sky, smoothstep(roofs - 0.03, roofs + 0.03, r.y));

                half edge = 1.0 - saturate(dot(normal, view));
                half mirror = 0.24 + 0.36 * edge * edge * edge;
                // Darker glass than the wall it sits in, so the windows still read from the side
                half3 colour = lerp(_BaseColor.rgb * SampleSH(normal) * 0.75, sky * half3(0.80, 0.92, 1.0), mirror);
                colour *= 1.0h - ToonEdgeInk(input.edges, p);
                float fog = InitializeInputDataFog(float4(p, 1.0), input.fog);
                return half4(MixFog(colour, fog), 1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Simple Lit/SHADOWCASTER"
        UsePass "Universal Render Pipeline/Simple Lit/DEPTHONLY"
        UsePass "Universal Render Pipeline/Simple Lit/DEPTHNORMALS"
    }
    Fallback Off
}
