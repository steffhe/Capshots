// The soft round sprites of shots and blasts (SoftSprites, and GunFlash's flare, coloured by _Tint): glows, dust, smoke and scorch in one mesh and
// one draw call. Colours are premultiplied: alpha 0 adds light, alpha above 0 covers what's behind.
// uv: the corner (-1 to 1) and the sprite's size, for a sprite that faces the camera; size 0 for one
// lying on a surface, whose corners are already in place.
Shader "Capshots/Soft Sprite"
{
    Properties { _Tint("Tint (linear)", Vector) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-40" "RenderType"="Transparent" }
        Pass
        {
            Name "SoftSprite"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Shaders/Toon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float3 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 view = TransformWorldToView(TransformObjectToWorld(input.positionOS.xyz));
                // Never a veil right in front of the eyes
                half near = input.uv.z > 0.0 ? saturate((-view.z - 0.4) / 1.2) : 1.0h;
                view.xy += input.uv.xy * input.uv.z;
                output.positionCS = TransformWViewToHClip(view);
                // Drawn as if up to 0.3 m nearer, so a glow inside a drone's body isn't hidden by it
                float4 nearer = TransformWViewToHClip(view + float3(0.0, 0.0, min(input.uv.z * 0.6, 0.3)));
                if (nearer.w > 0.1) output.positionCS.z = nearer.z / nearer.w * output.positionCS.w;
                output.color = input.color * _Tint * near;
                output.uv = input.uv.xy;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half fade = saturate(1.0 - dot(input.uv, input.uv));
                // Cel shading: a flat core in a flat halo
                half drawn = 0.3h * ToonEdge(0.15, fade) + 0.45h * ToonEdge(0.6, fade);
                return input.color * lerp(fade * fade, drawn, ToonHard());
            }
            ENDHLSL
        }
    }
}
