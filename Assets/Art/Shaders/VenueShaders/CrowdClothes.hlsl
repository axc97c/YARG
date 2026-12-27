#ifndef CROWD_CLOTHES_INCLUDED
#define CROWD_CLOTHES_INCLUDED

// Gives the clothes of a person in the crowd another colour, and white hair too. Skin and other hair stay as they are.
float3 DyeClothes(float3 c, float random)
{
    float high = max(c.r, max(c.g, c.b)), chroma = high - min(c.r, min(c.g, c.b));
    float saturation = chroma / max(high, 1e-4);
    float hue = chroma < 1e-5 ? 0
        : high == c.r ? frac((c.g - c.b) / chroma / 6 + 1)
        : high == c.g ? ((c.b - c.r) / chroma + 2) / 6
        : ((c.r - c.g) / chroma + 4) / 6;

    // Colours change to others, most of them only a little, so that jeans mostly stay jeans.
    float turn = random * 2 - 1;
    float coloured = smoothstep(0.1, 0.35, saturation) * smoothstep(0.12, 0.2, hue) * (1 - smoothstep(0.88, 0.94, hue));
    float3 turned = high * lerp(1, saturate(abs(frac(hue + 0.5 * turn * abs(turn) + float3(0, 2, 1) / 3) * 6 - 3) - 1), saturation);

    // White and grey ones get a tint.
    float2 tint = frac(random * float2(37.7, 91.3));
    float plain = 1 - smoothstep(0.1, 0.3, saturation);
    float3 tinted = c * lerp(1, saturate(abs(frac(tint.x + float3(0, 2, 1) / 3) * 6 - 3) - 1), tint.y * 0.8);

    return lerp(lerp(c, tinted, plain), turned, coloured);
}

#endif
