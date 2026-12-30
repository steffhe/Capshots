// Soft light painted on a floor, wall or ceiling round a lamp (MapArtPass.LampLight): one additive
// quad that fades out from the middle (uv 0,0) to its rim (length 1). No textures and no real light.
// _Strength follows Containment 09's power (ContainmentAtmosphere).
Shader "Capshots/Light Pool"
{
    Properties { _Strength ("Strength", Range(0, 1)) = 1 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-50" "RenderType"="Transparent" }
        Pass
        {
            Name "LightPool"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half _Strength;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half3 color : COLOR; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.color = input.color.rgb * _Strength;
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half fade = saturate(1.0 - dot(input.uv, input.uv));
                // Soft in the cel shading too: hard steps drew big rings on walls and ceilings
                return half4(input.color * (fade * fade), 0.0h);
            }
            ENDHLSL
        }
    }
}
