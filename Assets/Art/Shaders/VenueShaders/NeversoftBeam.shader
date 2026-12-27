// Stage light beams in the haze, for the venues from Guitar Hero World Tour to Warriors of Rock. NeonLightManager
// gives them the colour and brightness of the chart's lighting cues.
Shader "YARG/Venue/NeversoftBeam"
{
    Properties
    {
        _EmissionColor ("Colour", Color) = (1, 0.93, 0.85, 1)
        _Emission_Multiplier ("Brightness from the lighting cues", Float) = 1
        _Strength ("Brightness", Float) = 0.35
        _Sway ("How much the lamps sway", Float) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+100" }

        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "VenueHaze.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _EmissionColor;
                float _Emission_Multiplier, _Strength, _Sway;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION; // of the lamp
                float3 beam : NORMAL;       // from there to the end of the beam
                float4 shape : TEXCOORD0;   // side (-1 or 1), how far along (0 or 1), radius at the lamp and at the end
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 shape : TEXCOORD1; // across and along the beam, brightness
                float radius : TEXCOORD2;
            };

            Varyings Vertex(Attributes v)
            {
                Varyings o;
                float3 lamp = TransformObjectToWorld(v.position.xyz);
                float3 beam = TransformObjectToWorldDir(v.beam, false);
                // The lamps sway slowly, each in its own time.
                float2 swing = sin(_Time.y * float2(0.5, 0.37) + dot(lamp, float3(1.7, 2.3, 3.1)) + float2(0, 2));
                float3 sideways = normalize(cross(beam, abs(beam.y) > 0.9 * length(beam) ? float3(0, 0, 1) : float3(0, 1, 0)));
                beam += (sideways * swing.x + normalize(cross(beam, sideways)) * swing.y * 0.5) * 0.15 * length(beam) * _Sway;

                // A flat strip along the beam that turns to the camera; seen from its end there is nothing to show.
                float3 middle = lamp + beam * v.shape.y;
                float3 across = cross(normalize(beam), normalize(_WorldSpaceCameraPos - middle));
                float facing = length(across);
                // In haze the beam has a soft edge outside its bright middle, and shows when it points at the camera too.
                o.radius = lerp(v.shape.z, v.shape.w, v.shape.y) * lerp(1, 1.5, _VenueHaze);
                o.positionWS = middle + across / max(facing, 1e-3) * v.shape.x * o.radius;
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.shape = float3(v.shape.x * o.radius, v.shape.y, smoothstep(lerp(0.35, 0.05, _VenueHaze), lerp(0.85, 0.5, _VenueHaze), facing));
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                float across = saturate(1 - abs(i.shape.x / i.radius));
                float along = (1 - i.shape.y) * smoothstep(0, 0.12, i.shape.y);
                float3 p = i.positionWS + _Time.y * float3(0.25, -0.1, 0.15);
                float smoke = 0.75 + 0.25 * sin(p.x * 2.1 + sin(p.y * 2.9)) * sin(p.z * 1.7 + sin(p.x * 3.3));
                float near = saturate(distance(i.positionWS, _WorldSpaceCameraPos) / 3 - 0.2);
                if (_VenueHaze > 0)
                {
                    // Clouds that drift through the light, which fades out where it meets the band or a wall
                    smoke = lerp(smoke, 0.5 + 2 * Smoke(i.positionWS), _VenueHaze);
                    float behind = LinearEyeDepth(SampleSceneDepth(i.positionCS.xy / _ScaledScreenParams.xy), _ZBufferParams);
                    near *= saturate(behind - i.positionCS.w);
                }
                return float4(_EmissionColor.rgb * (_Emission_Multiplier * _Strength * across * across * along * (1 - i.shape.y)
                    * smoke * near * i.shape.z), 0);
            }
            ENDHLSL
        }
    }
}
