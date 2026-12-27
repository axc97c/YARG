// Drifting smoke, shared by the haze in the air and the light beams of converted venues.
#ifndef YARG_VENUE_HAZE
#define YARG_VENUE_HAZE

// From LightManager.Haze.cs: 0 without haze, up to 1
float _VenueHaze;

float HazeHash(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float HazeNoise(float3 p)
{
    float3 cell = floor(p), f = p - cell;
    f = f * f * (3 - 2 * f);
    return lerp(
        lerp(lerp(HazeHash(cell), HazeHash(cell + float3(1, 0, 0)), f.x),
             lerp(HazeHash(cell + float3(0, 1, 0)), HazeHash(cell + float3(1, 1, 0)), f.x), f.y),
        lerp(lerp(HazeHash(cell + float3(0, 0, 1)), HazeHash(cell + float3(1, 0, 1)), f.x),
             lerp(HazeHash(cell + float3(0, 1, 1)), HazeHash(cell + float3(1, 1, 1)), f.x), f.y), f.z);
}

// About 0 to 1, with clouds of around 2 m
float Smoke(float3 p)
{
    p = p * 0.5 + _Time.y * float3(0.12, -0.05, 0.08);
    return 0.65 * HazeNoise(p) + 0.35 * HazeNoise(p * 2.7 + 5);
}

#endif
