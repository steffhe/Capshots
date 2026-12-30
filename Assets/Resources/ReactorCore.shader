// Containment 09's reactor core (map material "reactor_core", made by OfficeMap): a column of plasma
// seen through its glass, white-hot down the middle and amber at the rim, with filaments climbing
// round it. _EmissionColor follows the facility's power (ContainmentAtmosphere): a dull ember on
// emergency power. No textures, no real light, one opaque draw like any other glow.
// The properties match Simple Lit's, whose shadow and depth passes it uses.
Shader "Capshots/Reactor Core"
{
    Properties
    {
        [HideInInspector] _BaseMap("Unused", 2D) = "white" {}
        // The column's middle (x, z) and its radius
        _BaseColor("Axis", Vector) = (0, 0, 1, 1)
        [HideInInspector] _SpecColor("Unused", Color) = (0, 0, 0, 0)
        _EmissionColor("Power", Color) = (1, 1, 1, 1)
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
            #include "Packages/com.unity.render-pipelines.universal/Shaders/SimpleLitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float fog : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // Bright, thin, wandering threads: 1 on a thread, 0 between them
            half Threads(float3 q, float time)
            {
                float bend = sin(q.y * 0.9 - time * 1.1 + q.x * 2.1) + 0.6 * sin(q.y * 2.3 - time * 1.9 - q.z * 2.7);
                float a = sin(q.x * 3.1 + q.z * 1.3 + bend * 1.5);
                float b = sin(q.z * 3.7 - q.x * 1.1 - bend * 1.2 + q.y * 0.8 - time * 0.7);
                half t = saturate(1.0 - abs(a + b * 0.6) * 1.5);
                return t * t;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 p = input.positionWS;
                float3 dir = normalize(p - _WorldSpaceCameraPos);
                float2 from = (p.xz - _BaseColor.xy) / _BaseColor.z;
                float across = max(dot(dir.xz, dir.xz), 0.04);
                // Where the line of sight passes closest to the axis: 0 through the middle, 1 at the rim
                float along = max(-dot(from, dir.xz) / across, 0.0);
                float2 near = from + dir.xz * along;
                half rim = saturate(length(near));
                float height = p.y + dir.y * along * _BaseColor.z;

                float time = _Time.y;
                // Threads just inside the glass and a second, slower set deep in the column
                half outer = Threads(float3(from.x, p.y, from.y) * float3(1.6, 0.9, 1.6), time);
                half inner = Threads(float3(near.x * 1.9 + 4.0, height * 0.7, near.y * 1.9), time * 0.6);
                half surge = 0.86 + 0.14 * sin(p.y * 1.4 - time * 2.2);

                half middle = 1.0 - rim;
                half hot = middle * middle * surge;
                half3 colour = half3(0.34, 0.085, 0.018)
                    + half3(1.0, 0.36, 0.07) * (0.9 * hot + 0.75 * inner * (0.3 + middle))
                    + half3(1.0, 0.62, 0.24) * (0.8 * outer * (0.35 + 0.65 * middle))
                    + half3(1.0, 0.86, 0.6) * (0.9 * hot * hot);

                half power = saturate(_EmissionColor.r);
                colour *= lerp(0.02, 1.35, power);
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
