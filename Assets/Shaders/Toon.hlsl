// The game's cel shading: the light bands, stepped reflections and ink lines shared by the drone, cap, gun,
// map, effect and sky shaders. _CapshotsToon is one global strength set by ToonLook: 1 is the game's look, 0 the plain one,
// 0 to 0.5 brings in soft bands, 0.5 to 1 hardens them and draws the ink. Include after URP's Core.hlsl.
#ifndef CAPSHOTS_TOON_INCLUDED
#define CAPSHOTS_TOON_INCLUDED

float _CapshotsToon;

half ToonAmount() { return (half)saturate(_CapshotsToon * 2.0); }
half ToonHard() { return (half)saturate(_CapshotsToon * 2.0 - 1.0); }

// 0 below the edge and 1 above it: soft at half strength, about a pixel wide at full
half ToonEdge(float edge, float x)
{
    float w = max(lerp(0.16, 0.004, ToonHard()), fwidth(x) * 0.75);
    return (half)smoothstep(edge - w, edge + w, x);
}

// Light (angle times shadow, 0 to 1) in three tones: shadow, middle and lit
half ToonRamp(float lit)
{
    half stepped = 0.5h * ToonEdge(0.14, lit) + 0.42h * ToonEdge(0.5, lit);
    return lerp((half)lit, stepped, ToonAmount());
}

// Sunlight on scenery: the angle in tones, but a cast shadow keeps its narrow soft edge. Cut hard, that edge
// shows the shadow map's texels as saw teeth.
half ToonSunRamp(half angle, half shadow)
{
    half hard = ToonHard();
    half soft = ToonRamp(saturate(angle) * shadow);
    return lerp(soft, ToonRamp(saturate(angle)) * smoothstep(0.1h, 0.9h, shadow), hard);
}

// Very bright light held back a little, so pale walls in full sun keep their colour and lines
half3 ToonLit(half3 light)
{
    half peak = max(max(light.r, light.g), light.b);
    half held = min(peak, 1.05h + (peak - 1.05h) * 0.45h);
    return light * lerp(1.0h, held / max(peak, 0.001h), ToonHard());
}

// The same without screen derivatives, for the light loop
half ToonLampRamp(half lit)
{
    half w = lerp(0.16h, 0.03h, ToonHard());
    half stepped = 0.5h * smoothstep(0.14h - w, 0.14h + w, lit) + 0.42h * smoothstep(0.5h - w, 0.5h + w, lit);
    return lerp(lit, stepped, ToonAmount());
}

// How far towards the sun a drone, cap or gun looks for shadows: clear of its own body, so only its
// surroundings shade it and its cap doesn't cut its head in two
#define TOON_FIGURE_CLEAR 0.9

// Sunlight on a drone, cap or gun in two tones: the shade keeps enough of it to stay the paint's own colour
half ToonFigureRamp(half angle, half shadow)
{
    half stepped = lerp(0.42h, 0.92h, ToonEdge(0.1, angle));
    return shadow * lerp(saturate(angle), stepped, ToonAmount());
}

// The same with the edge widened by 'soft' (0 to 1): fabric turns into the shade gently, paint and metal crisply
half ToonFigureRamp(half angle, half shadow, half soft)
{
    half w = max(max(lerp(0.16h, 0.004h, ToonHard()), 0.2h * soft), (half)fwidth(angle) * 0.75h);
    half stepped = lerp(0.42h, 0.92h, smoothstep(0.1h - w, 0.1h + w, angle));
    return shadow * lerp(saturate(angle), stepped, ToonAmount());
}

// Ambient light on them: even all round, a step darker and cooler underneath, so they have a shape out of
// the sun too. The underside keeps more of the light coming up from the ground, so it takes the ground's colour.
half3 ToonFigureFill(half3 fill, half3 even, half up)
{
    half amount = ToonAmount();
    half top = ToonEdge(-0.3, up);
    fill = lerp(fill, even, lerp(0.55h, 0.85h, top) * amount);
    return fill * lerp(half3(1.0h, 1.0h, 1.0h), lerp(half3(0.74h, 0.74h, 0.92h), half3(0.97h, 0.98h, 1.0h), top), amount);
}

// Sunlight on them a touch warmer, against the cool shade
half3 ToonFigureWarmth()
{
    return lerp(half3(1.0h, 1.0h, 1.0h), half3(1.035h, 1.0h, 0.95h), ToonAmount());
}

// Ambient light: more even over the surface, and cooler where the sun doesn't reach. Never brighter
// overall, so dark places stay dark.
half3 ToonFill(half3 fill, half3 even, half ramp, half evenness)
{
    half amount = ToonAmount();
    fill = lerp(fill, even, evenness * amount);
    half3 tint = lerp(half3(0.82h, 0.93h, 1.15h), half3(0.9h, 0.9h, 0.9h), ramp);
    return fill * lerp(half3(1.0h, 1.0h, 1.0h), tint, amount);
}

// Rounds to whole steps with a clean edge
float ToonSteps(float x)
{
    float w = clamp(max(lerp(0.5, 0.03, ToonHard()), fwidth(x) * 0.75), 0.001, 0.5);
    return floor(x) + smoothstep(0.5 - w, 0.5 + w, frac(x));
}

// A reflection in a few flat tones, like drawn metal. contrast (0 to 1, the metal): deeper gaps between the
// bands, so polished metal reads as bands of light rather than a soft sheen.
half3 ToonReflection(half3 colour, half contrast)
{
    float peak = max(max(colour.r, colour.g), colour.b);
    float stepped = max(ToonSteps(peak * 3.0) / 3.0, peak * lerp(0.55, 0.3, (float)contrast));
    return colour * (half)lerp(1.0, stepped / max(peak, 0.001), ToonAmount());
}

half3 ToonReflection(half3 colour) { return ToonReflection(colour, 0.0h); }

// One crisp highlight, smaller the smoother the surface
half ToonHighlight(half3 normal, half3 halfway, half smoothness)
{
    float x = saturate(dot((float3)normal, (float3)halfway));
    float edge = lerp(0.90, 0.994, smoothness);
    float w = max((1.0 - edge) * lerp(0.8, 0.08, ToonHard()), fwidth(x) * 0.75);
    return (half)smoothstep(edge - w, edge + w, x);
}

half3 ToonSaturate(half3 colour, half extra)
{
    half grey = dot(colour, half3(0.2126h, 0.7152h, 0.0722h));
    return max(0.0h, lerp(half3(grey, grey, grey), colour, 1.0h + extra * ToonHard()));
}

// Near-black paint a little lighter and cooler, so dark things keep their shape and ink in the shade. It's
// the paint, not the light, so dark places stay dark.
half3 ToonPaint(half3 paint)
{
    half grey = dot(paint, half3(0.2126h, 0.7152h, 0.0722h));
    return paint + half3(0.026h, 0.032h, 0.044h) * (saturate(1.0h - grey / 0.16h) * ToonHard());
}

// How many pixels a line that is this wide at 1080p gets, never thin enough to shimmer
float ToonPixels(float pixels)
{
    return max(1.2, pixels * _ScaledScreenParams.y / 1080.0);
}

// The shell pushed out along its normals and drawn inside out, as an outline of a constant width on
// screen, but never wider than 'widest' metres, so a far drone isn't swallowed by its own ink
float4 ToonOutline(float3 positionWS, float3 normalWS, float pixels, float widest)
{
    half hard = ToonHard();
    if (hard <= 0.0h) return float4(2.0, 2.0, 2.0, 1.0); // off screen
    float w = TransformWorldToHClip(positionWS).w;
    float pixel = 2.0 * w / max(abs(UNITY_MATRIX_P._m11) * _ScaledScreenParams.y, 0.001);
    return TransformWorldToHClip(positionWS + normalWS * (min(pixel * ToonPixels(pixels), widest) * hard));
}

// How much ink is on this point of a map or scenery face: a line about 1.6 pixels wide where two faces meet
// (one from each). edges (uv3): how far up to four edges are, in the mesh's units plus 1; 0 for a mesh
// without lines (SetDressing.SceneryMesh, OfficeMap.InkEdges, Editor/MapInkProcessor). All four are 1 or more
// where there are lines: a mesh with no uv3 at all (a drone) can get its ordinary uv here, with 0 in z, and
// would be inked over half of every part.
half ToonEdgeInk(float4 edges, float3 positionWS)
{
    float4 to = edges - 1.0;
    float4 pixel = max(fwidth(to), 0.00001);
    float4 width = min(pixel * (ToonPixels(1.1) * 0.68), 0.035);
    float4 lines = saturate((width - to) / pixel + 0.5) * saturate(width / pixel);
    float drawn = max(max(lines.x, lines.y), max(lines.z, lines.w));
    return (half)(step(0.5, min(min(edges.x, edges.y), min(edges.z, edges.w))) * drawn * saturate(1.4 - distance(positionWS, GetCameraPositionWS()) / 50.0) * ToonHard() * 0.85);
}

// Deep navy rather than black, so the lines sit in the palette
static const half3 ToonInk = half3(0.018h, 0.024h, 0.052h);

#endif
