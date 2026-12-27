// Haze in the air of converted venues, lit by the stage lights, and the low fog of the chart's fog cues.
// LightManager.Haze.cs draws it over the whole screen, after the venue and before its light beams.
Shader "YARG/Venue/VenueHaze"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+50" }

        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "VenueHaze.hlsl"

            #define MOST_LIGHTS 16
            #define FOG_STEPS 8

            float4 _HazeLights[MOST_LIGHTS];     // position, cosine of half the cone's angle
            float4 _HazeDirections[MOST_LIGHTS]; // direction
            float4 _HazeColors[MOST_LIGHTS];     // colour times brightness
            int _HazeLightCount;
            float4 _HazeStage;      // middle of the band's feet
            float4 _HazeStageLight; // light that reaches the band
            float _StageFog;        // 0 to 1

            float4 Vertex(float3 position : POSITION) : SV_POSITION
            {
                return float4(position.xy, UNITY_NEAR_CLIP_VALUE, 1);
            }

            float4 Fragment(float4 pixel : SV_POSITION) : SV_Target
            {
                float2 uv = pixel.xy / _ScaledScreenParams.xy;
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif
                float3 eye = _WorldSpaceCameraPos;
                float3 ray = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP) - eye;
                float reach = length(ray);
                ray /= reach;
                reach = min(reach, 60);

                // The light that the haze along the ray scatters from each lamp has an exact solution. The smoke is taken
                // where the ray comes closest to the lamp, which is where most of that light comes from.
                float3 light = 0;
                for (int i = 0; i < _HazeLightCount; i++)
                {
                    float3 lamp = _HazeLights[i].xyz - eye;
                    float along = dot(lamp, ray);
                    float gap = sqrt(max(dot(lamp, lamp) - along * along, 0) + 0.6);
                    // No more of the ray than what fits in the lamp's cone
                    float edge = _HazeLights[i].w;
                    float scattered = min(atan((reach - along) / gap) + atan(along / gap), 2 * acos(max(edge, -1))) / gap;
                    // A little behind the closest point, in the direction that the lamp shines
                    float3 p = eye + ray * clamp(along + dot(_HazeDirections[i].xyz, ray) * gap, 0, reach);
                    float cone = smoothstep(edge - 0.6 * (1 - edge), edge + 0.6 * (1 - edge),
                        dot(normalize(p - _HazeLights[i].xyz), _HazeDirections[i].xyz));
                    light += _HazeColors[i].rgb * (scattered * lerp(0.01, 1, cone) * (0.25 + 1.5 * smoothstep(0.25, 0.75, Smoke(p - _HazeStage.xyz))));
                }

                // Thin haze everywhere, which also takes a little from what is behind it
                float veil = 1 - exp(-reach * 0.012 * _VenueHaze);
                float3 color = light * (0.0025 * _VenueHaze) + _HazeStageLight.rgb * (veil * 0.03);
                // Bright lamps must not turn the dark parts of the venue grey
                color /= 1 + 6 * max(color.r, max(color.g, color.b));
                float cover = veil * 0.35;

                if (_StageFog > 0)
                {
                    // From where the ray enters the layer above the stage to where it leaves it or hits something
                    const float top = 1.3;
                    float height = eye.y - _HazeStage.y;
                    float slope = abs(ray.y) < 1e-4 ? 1e-4 : ray.y;
                    float2 ends = (float2(top, -0.3) - height) / slope;
                    float from = clamp(min(ends.x, ends.y), 0, reach), to = clamp(max(ends.x, ends.y), 0, reach);
                    float stride = (to - from) / FOG_STEPS;
                    float offset = InterleavedGradientNoise(pixel.xy, 0);
                    float thickness = 0;
                    for (int s = 0; s < FOG_STEPS; s++)
                    {
                        float3 p = eye + ray * (from + (s + offset) * stride) - _HazeStage.xyz;
                        float smoke = Smoke(p * float3(1, 2, 1));
                        // Billows of different heights that thin out unevenly away from the band
                        float fall = saturate(1 - p.y / (top * smoothstep(0.1, 0.7, smoke)));
                        thickness += fall * smoothstep(0.25, 0.7, smoke)
                            * smoothstep(11, 2, length(p.xz) + 5 * (smoke - 0.5)) * smoothstep(0.3, 1.5, from + (s + offset) * stride);
                    }
                    float fog = 1 - exp(-thickness * stride * 0.55 * _StageFog * _VenueHaze);
                    color = color * (1 - fog) + _HazeStageLight.rgb * (fog * 0.25);
                    cover = 1 - (1 - cover) * (1 - fog * 0.85);
                }

                return float4(color, cover);
            }
            ENDHLSL
        }
    }
}
