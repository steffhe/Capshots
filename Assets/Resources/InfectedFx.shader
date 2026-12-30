// Outbreak's infected attack and power markings, drawn on one flat quad each (InfectedFx): uv runs 0-1
// across the quad, so r = 0 at its centre and 1 at its edge. Additive and unlit, no textures, one pass:
// cheap on WebGL and phones, and it glows (blooming with HDR colours) without hiding the floor.
// _Params: x = progress 0-1, y = style, z = seed (offsets the spin), w = alpha.
// Styles: 0 danger zone (bright rim with spinning ticks, faint fill and a charge disc that fills to the
//   rim as the attack lands, pulsing faster near the end), 1 target (the danger zone plus crosshairs),
//   2 shock ring (a thin bright ring at r = progress with a soft trail inside it), 3 sigil (a spinning
//   broken hexagon: Corruptor shields, elites, a Latcher's pin).
Shader "Capshots/Infected Fx"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 0.2, 0.3, 1)
        _Params ("Progress, style, seed, alpha", Vector) = (0, 0, 0, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+8" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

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
                float4 _Params;
            CBUFFER_END
            // Set by InfectedFx: 1, or slower under Reduced Motion
            float _InfectedFxMotion;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 p : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.p = input.uv * 2.0 - 1.0;
                return output;
            }

            // 1 on a band of the given half-width round radius 'at', soft at its edges (crisp in the cel shading)
            half Band(half r, half at, half width)
            {
                half band = saturate(1.0h - abs(r - at) / width);
                // Cel shading: a clean line (no derivatives: it is called inside branches)
                return lerp(band, smoothstep(0.15h, 0.4h, band), ToonHard());
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.p;
                half r = length(p);
                clip(1.0h - r);
                half progress = saturate(_Params.x);
                half style = _Params.y;
                float t = (_Time.y + _Params.z) * max(_InfectedFxMotion, 0.25);
                half angle = atan2(p.y, p.x);
                half a = 0.0h;

                if (style < 1.5h)
                {
                    // Pulses quicken from about 2 to 9 a second as the hit gets close
                    half pulse = 0.75h + 0.25h * sin(t * (12.0h + 45.0h * progress * progress));
                    half rim = Band(r, 0.95h, 0.05h) * pulse;
                    // Eight ticks inside the rim, turning
                    half ticks = step(0.55h, frac((angle / 6.2831853h) * 8.0h + t * 0.35h)) * Band(r, 0.86h, 0.035h);
                    half fill = 0.07h + 0.08h * progress;
                    // The charge: a disc growing to the rim, brightest at its edge
                    half charge = step(r, progress) * (0.06h + 0.12h * progress * progress) + Band(r, progress, 0.04h) * 0.8h;
                    a = rim + ticks * 0.6h + fill + charge;
                    if (style > 0.5h)
                    {
                        // Crosshairs and a centre dot where a bolt will land
                        half2 q = abs(p);
                        half cross = (step(q.x, 0.03h) + step(q.y, 0.03h)) * step(0.3h, r) * step(r, 0.7h);
                        a += cross * 0.8h + step(r, 0.08h) * 0.9h;
                    }
                }
                else if (style < 2.5h)
                {
                    // A shock ring: sharp front, soft wash behind it
                    half front = Band(r, progress, 0.035h);
                    half wash = step(r, progress) * saturate(r / max(progress, 0.01h)) * 0.35h;
                    a = front + wash;
                }
                else
                {
                    // A broken hexagon, turning: six sides with a gap at each corner
                    float spin = t * 0.8h;
                    float2 s = float2(cos(spin) * p.x - sin(spin) * p.y, sin(spin) * p.x + cos(spin) * p.y);
                    half sector = (atan2(s.y, s.x) + 3.14159265h) / 1.0471976h;
                    half f = frac(sector);
                    half hex = length(s) * cos((f - 0.5h) * 1.0471976h);
                    half gaps = step(0.1h, f) * step(f, 0.9h);
                    a = Band(hex, 0.8h, 0.05h) * (0.35h + 0.65h * gaps) + Band(r, 0.98h, 0.02h) * 0.4h
                        + step(hex, 0.8h) * 0.06h * (0.6h + 0.4h * sin(t * 4.0h));
                }

                return half4(_Color.rgb, saturate(a * _Color.a * _Params.w));
            }
            ENDHLSL
        }
    }
}
