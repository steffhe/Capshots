// The daytime clouds, shared by the sky (Sky.shader) and the windows that mirror it (MapWindow.shader).
// Three samples of one small texture that DayClouds.cs paints: no noise is worked out per pixel.
#ifndef CAPSHOTS_DAY_SKY_INCLUDED
#define CAPSHOTS_DAY_SKY_INCLUDED

TEXTURE2D(_DayCloudTex);
SAMPLER(sampler_DayCloudTex);

// rgb: the clouds' colour, a: how much they cover, in direction d. sun: toward the sun
half4 DayClouds(float3 d, float3 sun)
{
    // A flat layer overhead, bent down a little towards the horizon
    float up = max(d.y, 0.0);
    float2 at = d.xz / (up + 0.30) * 0.15 + _Time.y * float2(0.0011, 0.0005);
    half shape = SAMPLE_TEXTURE2D(_DayCloudTex, sampler_DayCloudTex, at).r;
    half fine = SAMPLE_TEXTURE2D(_DayCloudTex, sampler_DayCloudTex, at * 4.3 + 0.37).g;
    // Thinner towards the sun: that side is lit
    half ahead = SAMPLE_TEXTURE2D(_DayCloudTex, sampler_DayCloudTex, at + sun.xz * 0.022).r;
    half density = shape + (fine - 0.5) * 0.32;
    half cover = smoothstep(0.53, 0.67, density) * smoothstep(0.02, 0.20, d.y);
    half lit = saturate(0.62 + (shape - ahead) * 3.2 - (density - 0.62) * 0.9);
    half3 colour = lerp(half3(0.50, 0.57, 0.67), half3(0.90, 0.91, 0.92), lit);
    return half4(colour, cover * 0.88);
}

#endif
