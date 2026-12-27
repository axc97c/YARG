// The lights of the phones that some people in the crowd of a converted venue hold up; see LiveCrowd.
Shader "YARG/Venue/LiveCrowdPhones"
{
    Properties
    {
        [HideInInspector] _Nearby ("Where and how far around it there are 3D people instead of cards", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+110" }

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

            float4 _Nearby, _CrowdStage;
            float4 _PhoneAt[64]; // of each dancer, from the feet; w: brightness

            struct Attributes
            {
                float3 feet : POSITION;
                float4 corner : TEXCOORD0; // the same as of the cards
                float2 clothes : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 corner : TEXCOORD0;
                nointerpolation float3 color : TEXCOORD1;
            };

            Varyings Vertex(Attributes v)
            {
                Varyings o;
                float3 feet = TransformObjectToWorld(v.feet);
                float4 at = _PhoneAt[(int) (v.corner.w + 0.5)];
                float3 phone = at.xyz * float3(v.corner.z, abs(v.corner.z), abs(v.corner.z));
                float2 toCamera = normalize(_WorldSpaceCameraPos.xz - feet.xz + float2(0, 1e-4));
                float2 forward = normalize(feet.xz - _CrowdStage.xz + float2(0, 1e-4)); // the way that LiveCrowd turns them
                if (distance(feet, _Nearby.xyz) >= _Nearby.w)
                {
                    // On a card, which only has their front or back
                    forward = dot(toCamera, feet.xz - _CrowdStage.xz) < 0 ? -toCamera : toCamera;
                    phone.z = 0;
                }
                float3 middle = feet + float3(forward.y * phone.x + forward.x * phone.z, phone.y, -forward.x * phone.x + forward.y * phone.z);
                middle += normalize(_WorldSpaceCameraPos - middle) * 0.1; // in front of the hand

                // Far away they stay visible as a point.
                float far = distance(middle, _WorldSpaceCameraPos), radius = max(0.08, far * 0.004);
                float3 right = float3(-toCamera.y, 0, toCamera.x), up = normalize(cross(right, middle - _WorldSpaceCameraPos));
                o.corner = float2(v.corner.x, v.corner.y * 2 - 1);
                o.positionCS = at.w > 0 ? TransformWorldToHClip(middle + (right * o.corner.x + up * o.corner.y) * radius) : float4(0, 0, 0, 1);
                float twinkle = 0.75 + 0.25 * sin(_Time.y * 1.7 + v.clothes.x * 60);
                o.color = lerp(float3(1, 0.86, 0.7), float3(0.8, 0.92, 1), frac(v.clothes.x * 7.3)) * (at.w * twinkle);
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                float r = length(i.corner);
                return float4(i.color * (2.5 * smoothstep(0.24, 0.12, r) + 0.45 * pow(saturate(1 - r), 3)), 0);
            }
            ENDHLSL
        }
    }
}
