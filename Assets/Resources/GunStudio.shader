Shader "Capshots/GunStudio"
{
    Properties
    {
        [MainColor] _BaseColor("Finish", Color) = (1,1,1,1)
        _Metallic("Metallic", Range(0,1)) = 0
        _Smoothness("Smoothness", Range(0,1)) = 0.5
        _Panel("Inset panel", Float) = 0
        [NoScaleOffset] _Studio("Studio", Cube) = "" {}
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Metallic, _Smoothness, _Panel;
            CBUFFER_END
            TEXTURECUBE(_Studio);
            SAMPLER(sampler_Studio);

            struct Input
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 local : TEXCOORD2;
            };
            Output Vert(Input v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Output o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.local = v.positionOS;
                return o;
            }
            half4 Frag(Output i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half3 v = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 r = reflect(-v, n);
                half3 studio = SAMPLE_TEXTURECUBE_LOD(_Studio, sampler_Studio, r, (1 - _Smoothness) * 3.5h).rgb;
                Light key = GetMainLight();
                half3 keyLight = saturate(key.color) * saturate(dot(n, key.direction));
                half3 paint = _BaseColor.rgb;
                half3 diffuse = paint * (0.48h + 0.18h * n.y + 0.51h * keyLight);
                half rim = 1.0h - saturate(dot(n, v));
                rim *= rim;
                rim *= rim;
                half3 metal = paint * (0.33h + 1.38h * studio + 0.27h * keyLight);
                half3 surface = lerp(diffuse, metal, _Metallic);
                surface += studio * (_Smoothness * _Smoothness * 0.12h + 0.32h * rim);

                // An inset seam on the side panels. Fade below pixel size instead of shimmering.
                float edge = max(abs(i.local.y), abs(i.local.z));
                float width = max(fwidth(edge), 0.001);
                half groove = 1 - smoothstep(0.009, 0.012 + width, abs(edge - 0.41));
                surface *= 1 - _Panel * groove * saturate(1 - 9 * width) * 0.42h;
                return half4(surface, 1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
    Fallback "Universal Render Pipeline/Lit"
}
