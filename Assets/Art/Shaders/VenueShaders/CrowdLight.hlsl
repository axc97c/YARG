#ifndef CROWD_LIGHT_INCLUDED
#define CROWD_LIGHT_INCLUDED

// The light on the crowd, the same for the 3D people and for the cards. LiveCrowd and CrowdBeams set all of this.
#define CROWD_BEAMS 6

static const float CARD_HEIGHT = 2.5, CARD_FEET = 0.15; // the feet are this far above the end of a card

float _CrowdBrightness; // of the venue's own crowd
float _CrowdLevel;      // of the baked light, which follows the lighting cues
float4 _CrowdStage;     // where the stage is; w: whether people keep the light off each other
float4 _CrowdEdges;     // light of the stage around the edges of people
float4 _CrowdBeamFrom[CROWD_BEAMS], _CrowdBeamAlong[CROWD_BEAMS], _CrowdBeamColor[CROWD_BEAMS]; // along: to the end; w: the radius there

// place: baked light at the feet and at the top of the card, how crowded it is there, brightness of this person.
// up: height above the feet of somebody of normal size. edge: how much this is an edge that light from behind catches.
float3 CrowdLight(float3 positionWS, float up, float4 place, float edge)
{
    float3 light = lerp(place.x, place.y, saturate((up + CARD_FEET) / CARD_HEIGHT)) * _CrowdLevel;
    #if defined(_ADDITIONAL_LIGHTS)
    uint count = GetAdditionalLightsCount();
    for (uint k = 0; k < count; k++)
    {
        Light l = GetAdditionalLight(k, positionWS);
        light += 0.5 * 0.45 * l.color * l.distanceAttenuation;
    }
    #endif
    for (int i = 0; i < CROWD_BEAMS; i++)
    {
        float3 to = positionWS - _CrowdBeamFrom[i].xyz, along = _CrowdBeamAlong[i].xyz;
        float far = dot(to, along) / max(dot(along, along), 1e-4);
        float across = length(to - along * far) / max(far * _CrowdBeamAlong[i].w, 1e-3);
        light += _CrowdBeamColor[i].rgb * (far > 0 ? smoothstep(1.1, 0.2, across) * saturate(2.2 - far) : 0);
    }
    light *= place.w * lerp(1, smoothstep(0.6, 1.6, up), 0.7 * place.z * _CrowdStage.w);

    // Brightest on those between the camera and the stage, and a little everywhere so that nobody is all black
    float2 toStage = normalize(_CrowdStage.xz - positionWS.xz + 1e-4), view = normalize(positionWS.xz - _WorldSpaceCameraPos.xz + 1e-4);
    light += _CrowdEdges.rgb * ((0.08 + edge * lerp(0.3, 1.2, saturate(dot(toStage, view)))) * smoothstep(0.6, 1.4, up));
    return light * _CrowdBrightness;
}

#endif
