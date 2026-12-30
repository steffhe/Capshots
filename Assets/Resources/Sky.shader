// The sky of every match map, set by MapLook from the map's preset: a gradient from the map palette
// with a sun disc and soft drifting clouds, and for the moon (Prototype) black space with stars, a faint galaxy band and the
// Earth lit by the sun. Procedural, so there is no cubemap to download.
Shader "Capshots/Sky"
{
    Properties
    {
        _TopColor ("Top", Color) = (0.37, 0.53, 0.71, 1)
        _HorizonColor ("Horizon", Color) = (0.73, 0.78, 0.84, 1)
        _GroundColor ("Below horizon", Color) = (0.29, 0.35, 0.41, 1)
        _SunColor ("Sun", Color) = (1, 0.96, 0.9, 1)
        _SunDirection ("Toward the sun", Vector) = (0.3, 0.6, 0.4, 0)
        _SunSize ("Sun radius (radians)", Float) = 0.03
        _SunGlow ("Sun glow", Float) = 0.35
        _Clouds ("Clouds", Range(0, 1)) = 0
        _Stars ("Stars", Range(0, 1)) = 0
        _LobbyLite ("Low cost preview planet", Float) = 0
        _PlanetDirection ("Toward the planet", Vector) = (0.4, 0.35, 0.85, 0)
        _PlanetSize ("Planet radius (radians, 0 for none)", Float) = 0
        _PlanetOcean ("Planet ocean", Color) = (0.25, 0.45, 0.72, 1)
        _PlanetLand ("Planet land", Color) = (0.45, 0.52, 0.38, 1)
        _PlanetAtmosphere ("Planet atmosphere", Color) = (0.45, 0.7, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "DaySky.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _TopColor, _HorizonColor, _GroundColor, _SunColor;
            float4 _SunDirection, _PlanetDirection;
            float _SunSize, _SunGlow, _Stars, _PlanetSize;
            float _LobbyLite, _Clouds;
            half4 _PlanetOcean, _PlanetLand, _PlanetAtmosphere;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 direction : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            float Hash(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float3 Hash3(float3 p)
            {
                return float3(Hash(p), Hash(p + 17.13), Hash(p + 41.7));
            }

            float Noise(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1, 0, 0)), f.x),
                                 lerp(Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), f.x),
                                 lerp(Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            // Fractal noise: five octaves of Noise, for the planet's coasts and clouds
            float Fbm(float3 p)
            {
                float sum = 0.0, amp = 0.5;
                for (int k = 0; k < 5; k++)
                {
                    sum += amp * Noise(p);
                    p = p * 2.03 + 1.7;
                    amp *= 0.5;
                }
                return sum / 0.96875;
            }

            float Stars(float3 d)
            {
                float3 p = d * 150.0;
                float3 cell = floor(p);
                float h = Hash(cell);
                if (h < 0.982) return 0.0;
                float3 at = Hash3(cell) * 0.5 + 0.25;
                float brightness = 0.25 + 0.75 * (h - 0.982) / 0.018;
                return smoothstep(0.26, 0.0, length(frac(p) - at)) * brightness;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float3 sun = normalize(_SunDirection.xyz);

                // The gradient: horizon to top above, horizon to the darker ground below
                float y = d.y;
                float3 colour = y >= 0.0
                    ? lerp(_HorizonColor.rgb, _TopColor.rgb, pow(saturate(y), 0.45))
                    : lerp(_HorizonColor.rgb, _GroundColor.rgb, saturate(-y * 5.0));

                if (_Clouds > 0.0)
                {
                    half4 clouds = DayClouds(d, sun);
                    colour = lerp(colour, clouds.rgb, clouds.a * _Clouds);
                }

                // Space: stars and a faint galaxy band
                float hidden = 0.0;
                if (_Stars > 0.0)
                {
                    float across = dot(d, normalize(float3(0.3, 0.82, -0.48))) / 0.24;
                    float band = exp(-across * across);
                    colour += band * (0.35 + 0.65 * Noise(d * 7.0)) * 0.05 * _Stars * float3(0.62, 0.7, 0.9);
                    colour += Stars(d) * _Stars * (1.0 + band);
                }

                // The planet: a lit sphere with oceans, land and clouds, and a thin atmosphere
                if (_PlanetSize > 0.0)
                {
                    float3 toward = normalize(_PlanetDirection.xyz);
                    float3 right = normalize(cross(toward, float3(0, 1, 0)));
                    float3 up = cross(right, toward);
                    float2 uv = float2(dot(d, right), dot(d, up)) / sin(_PlanetSize);
                    float r = length(uv);
                    if (dot(d, toward) > 0.0 && r < 1.12)
                    {
                        float3 flat = right * uv.x + up * uv.y;
                        if (r < 1.0)
                        {
                            float3 normal = normalize(flat - toward * sqrt(1.0 - r * r));
                            // A soft day/night line with a faint night side
                            float sunUp = dot(normal, sun);
                            float light = smoothstep(-0.12, 0.45, sunUp) * 1.05 + 0.03;
                            // The low-quality lobby keeps Earth and its terminator, but avoids the
                            // full multi-octave procedural continent/cloud evaluation per pixel.
                            if (_LobbyLite > 0.5)
                            {
                                float landLite = smoothstep(0.48, 0.60, Noise(normal * 5.0 + 4.0));
                                float3 surfaceLite = lerp(_PlanetOcean.rgb, _PlanetLand.rgb, landLite);
                                colour = surfaceLite * light + _PlanetAtmosphere.rgb * pow(r, 6.0) * light * 0.6;
                            }
                            else
                            {
                            // Continents: fractal noise, warped so coasts wind instead of blotting
                            float3 warp = float3(Noise(normal * 2.1 + 1.3), Noise(normal * 2.1 + 7.1), Noise(normal * 2.1 + 13.7)) - 0.5;
                            float height = Fbm(normal * 2.3 + warp * 0.9 + 4.0);
                            float land = smoothstep(0.53, 0.55, height);
                            float latitude = abs(normal.y);
                            // Land: green, drying to sand away from the coasts, mottled; ice near the poles
                            float dry = smoothstep(0.55, 0.68, Fbm(normal * 3.7 + 20.0)) * (1.0 - smoothstep(0.45, 0.75, latitude));
                            float3 ground = lerp(_PlanetLand.rgb, float3(0.66, 0.58, 0.4), dry);
                            ground *= 0.82 + 0.36 * Noise(normal * 22.0);
                            float ice = smoothstep(0.8, 0.88, latitude + (height - 0.53) * 0.4);
                            // Ocean: lighter in the shallows along the coasts
                            float shallow = smoothstep(0.46, 0.53, height);
                            float3 ocean = lerp(_PlanetOcean.rgb * 0.72, _PlanetOcean.rgb * 1.15 + float3(0.0, 0.06, 0.06), shallow);
                            float3 surface = lerp(ocean, ground, land);
                            surface = lerp(surface, float3(0.9, 0.93, 0.97), ice);
                            // Clouds: wispy, stretched along the lines of latitude
                            float cloud = smoothstep(0.52, 0.78, Fbm(normal * float3(3.0, 6.5, 3.0) + warp * 1.6 + 11.0));
                            surface = lerp(surface, float3(0.94, 0.95, 0.98), cloud * 0.9);
                            // The sun glinting off open water
                            float3 halfway = normalize(sun - d);
                            float glint = pow(saturate(dot(normal, halfway)), 70.0) * (1.0 - land) * (1.0 - cloud) * saturate(sunUp * 4.0);
                            float rim = pow(r, 6.0);
                            colour = surface * light + glint * 0.7 + _PlanetAtmosphere.rgb * rim * light * 0.6;
                            }
                            hidden = 1.0;
                        }
                        else
                        {
                            float facing = saturate(dot(normalize(flat), sun) + 0.35);
                            float halo = 1.0 - (r - 1.0) / 0.12;
                            halo *= halo;
                            colour += _PlanetAtmosphere.rgb * halo * facing * 0.45;
                        }
                    }
                }

                // The sun's disc and glow, in front of everything but the planet
                float facingSun = dot(d, sun);
                float disc = smoothstep(cos(_SunSize), cos(_SunSize * 0.7), facingSun);
                colour += (_SunColor.rgb * disc * 4.0 + _SunColor.rgb * pow(saturate(facingSun), 64.0) * _SunGlow) * (1.0 - hidden);

                return half4(colour, 1.0);
            }
            ENDHLSL
        }
    }
}
