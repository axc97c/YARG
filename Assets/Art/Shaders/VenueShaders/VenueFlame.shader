// The flame jets of the chart's pyro cue in converted venues, on a quad that LightManager.Pyro.cs puts at each pyro.
Shader "YARG/Venue/VenueFlame"
{
    Properties
    {
        _Level ("Size and brightness", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+110" }

        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "VenueHaze.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Level;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 position : TEXCOORD0; // -1 to 1 across, 0 to 1 up
                float3 foot : TEXCOORD1;
            };

            Varyings Vertex(float3 position : POSITION)
            {
                Varyings o;
                o.position = position.xy;
                o.foot = TransformObjectToWorld(float3(0, 0, 0));
                // 7 m high, of which 2 m are usually below the stage, 2.4 m wide, and turned to the camera
                float2 toCamera = normalize(_WorldSpaceCameraPos.xz - o.foot.xz + float2(0, 1e-4));
                float3 p = o.foot + float3(toCamera.y, 0, -toCamera.x) * position.x * 1.2 + float3(0, position.y * 7, 0);
                o.positionCS = TransformWorldToHClip(p);
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                float up = i.position.y / max(_Level, 1e-3);
                // Fire that rushes upwards and licks more to the sides the higher it gets
                float3 p = float3(i.position.x * 1.2, i.position.y * 7 - _Time.y * 9, _Time.y * 1.5) + i.foot;
                float noise = 0.6 * HazeNoise(p * 1.6) + 0.4 * HazeNoise(p * 4.1);
                float side = abs(i.position.x + (noise - 0.5) * 0.7 * up);
                float width = lerp(0.12, 0.6, sqrt(saturate(up))) * (1 - 0.6 * up * up);
                float heat = saturate(1 - side / width) * smoothstep(1, 0.35, up + (noise - 0.5) * 0.8) * smoothstep(0, 0.02, i.position.y);
                heat *= 0.5 + noise;
                if (_VenueHaze > 0)
                {
                    float behind = LinearEyeDepth(SampleSceneDepth(i.positionCS.xy / _ScaledScreenParams.xy), _ZBufferParams);
                    heat *= saturate(2 * (behind - i.positionCS.w));
                }
                float3 color = 3 * _Level * float3(heat, heat * heat * 0.55, heat * heat * heat * 0.25);
                return float4(color, saturate(heat) * 0.5 * _Level);
            }
            ENDHLSL
        }
    }
}
