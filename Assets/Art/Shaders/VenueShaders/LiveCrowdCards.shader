// The crowd of a converted venue: a card for everyone that turns to the camera and shows one of the people in the
// picture that LiveCrowd draws.
Shader "YARG/Venue/LiveCrowdCards"
{
    Properties
    {
        [HideInInspector] _BaseMap ("Picture", 2D) = "black" {}
        [HideInInspector] _Nearby ("Where and how far around it there are 3D people instead", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "CrowdClothes.hlsl"
        #include "CrowdLight.hlsl"

        static const float2 DANCERS = float2(16, 4); // columns and rows; those from behind are below the others
        static const float PICTURE = 4096;

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST, _Nearby;
        CBUFFER_END

        struct Attributes
        {
            float3 feet : POSITION;
            float4 corner : TEXCOORD0; // -1 to 1, 0 to 1, size (negative is mirrored), dancer
            float4 place : TEXCOORD1;  // see CrowdLight
            float2 clothes : TEXCOORD2;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 positionWS : TEXCOORD1;
            float up : TEXCOORD2;
            nointerpolation float4 place : TEXCOORD3;
            nointerpolation float clothes : TEXCOORD4;
        };

        Varyings Vertex(Attributes v)
        {
            Varyings o;
            float3 feet = TransformObjectToWorld(v.feet);
            float2 forward = normalize(_WorldSpaceCameraPos.xz - feet.xz + float2(0, 1e-4));
            float size = abs(v.corner.z), across = v.corner.x * CARD_HEIGHT / 4 * v.corner.z;
            o.up = v.corner.y * CARD_HEIGHT - CARD_FEET;
            o.positionWS = feet + float3(forward.y * across, o.up * size, -forward.x * across);
            o.positionCS = distance(feet, _Nearby.xyz) < _Nearby.w ? float4(0, 0, 0, 1) : TransformWorldToHClip(o.positionWS);

            // People look at the stage.
            bool behind = dot(forward, _CrowdStage.xz - feet.xz) < 0;
            float2 cell = float2(fmod(v.corner.w, DANCERS.x), floor(v.corner.w / DANCERS.x) + (behind ? DANCERS.y : 0));
            // Seen from the front, their left is on the right.
            o.uv = float2((cell.x + 0.5 - v.corner.x / 2) / DANCERS.x, 1 - (cell.y + 1 - v.corner.y) / (DANCERS.y * 2));
            o.place = v.place;
            o.clothes = v.clothes.x;
            return o;
        }

        float4 Surface(Varyings i)
        {
            float4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
            // The picture is drawn on black, and far away people would thin out in its smaller versions.
            c.rgb /= max(c.a, 0.01);
            float2 across = ddx(i.uv) * PICTURE, down = ddy(i.uv) * PICTURE;
            c.a *= 1 + 0.25 * max(0, 0.5 * log2(max(dot(across, across), dot(down, down))));
            clip(c.a - 0.39);
            return c;
        }

        float4 Fragment(Varyings i) : SV_Target
        {
            float4 c = Surface(i);
            // Where there is nothing of the person a little higher up or to the side is an edge, at least a pixel wide.
            float2 width = max(float2(0.02, 0.03) / CARD_HEIGHT / float2(DANCERS.x / 2, DANCERS.y * 2), fwidth(i.uv));
            float2 bias = float2(width.x, 0);
            float around = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv + float2(0, width.y)).a * 2
                + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv + bias).a + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv - bias).a;
            float3 light = CrowdLight(i.positionWS, i.up, i.place, saturate(1 - around / 4));
            return float4(DyeClothes(c.rgb, i.clothes) * light, 1);
        }

        float4 DepthFragment(Varyings i) : SV_Target
        {
            Surface(i);
            return 0;
        }

        float4 DepthNormalsFragment(Varyings i) : SV_Target
        {
            Surface(i);
            return float4(NormalizeNormalPerPixel(_WorldSpaceCameraPos - i.positionWS), 0);
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment DepthFragment
            ENDHLSL
        }

        // The depth that the haze and the ambient occlusion read comes from this pass.
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment DepthNormalsFragment
            ENDHLSL
        }
    }
}
