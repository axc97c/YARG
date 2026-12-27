// The 3D people of a venue's crowd, whose bones are read from a texture with every frame of their moves. LiveCrowd draws
// them into the picture that the crowd's cards show, and as they are next to the camera.
Shader "YARG/Venue/LiveCrowd"
{
    Properties
    {
        _BaseMap ("Base", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0
        _Glow ("Extra brightness", Float) = 0
        [HideInInspector] _Poses ("Bones of each frame", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "CrowdClothes.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        Texture2D<float4> _Poses;

        float _Cutoff, _Glow;
        float _Bones, _Hand;
        float4 _MoveA, _MoveB; // two frames, how far it is between them, and how much this move counts
        float4 _Cell;          // middle and half size in the picture
        float _Behind;         // 1 shows the back
        float4 _Shade;         // light at the feet and at the top of a card, height of the card, height of the feet in it
        float _Clothes;        // see DyeClothes

        struct Attributes
        {
            float3 position : POSITION;
            float3 normal : NORMAL;
            float3 uv : TEXCOORD0; // z: which hand this belongs to, 0 for the body
            float4 bones : TEXCOORD1;
            float4 weights : TEXCOORD2;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 normal : TEXCOORD1; // relative to the person
            float3 position : TEXCOORD2;
            float3 positionWS : TEXCOORD3;
        };

        float3x4 Bone(float frame, float bone)
        {
            uint width, height;
            _Poses.GetDimensions(width, height);
            uint at = ((uint) frame * (uint) _Bones + (uint) bone) * 3;
            float3x4 m;
            for (uint i = 0; i < 3; i++) m[i] = _Poses.Load(int3((at + i) % width, (at + i) / width, 0));
            return m;
        }

        float3x4 Move(float4 move, float bone) { return lerp(Bone(move.x, bone), Bone(move.y, bone), move.z); }

        void Pose(Attributes v, out float3 position, out float3 normal)
        {
            float3x4 m = 0;
            for (int i = 0; i < 4; i++)
            {
                if (v.weights[i] <= 0) continue;
                float3x4 bone = Move(_MoveB, v.bones[i]);
                if (_MoveA.w > 0) bone = lerp(bone, Move(_MoveA, v.bones[i]), _MoveA.w);
                m += bone * v.weights[i];
            }
            position = mul(m, float4(v.position, 1));
            normal = normalize(mul((float3x3) m, v.normal));
        }

        bool Hidden(Attributes v) { return v.uv.z > 0 && abs(v.uv.z - _Hand) > 0.5; }

        // Lit from the stage in front of them, which leaves their backs dark with bright edges.
        float4 Surface(Varyings i)
        {
            float4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
            clip(c.a - _Cutoff);
            float3 n = normalize(i.normal);
            c.rgb *= 0.1 + 1.114 * saturate(dot(n, float3(0.272, 0.766, -0.583))) + 0.637 * saturate(dot(n, float3(-0.694, 0.423, -0.582)));
            return float4(c.rgb, 1);
        }
        ENDHLSL

        Pass
        {
            Name "Picture"
            Tags { "LightMode" = "LiveCrowdPicture" }

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment

            Varyings Vertex(Attributes v)
            {
                Varyings o = (Varyings) 0;
                Pose(v, o.position, o.normal);
                o.uv = v.uv.xy;
                float3 p = o.position;
                if (_Behind > 0) p.xz = -p.xz;
                // In a cell: -1 to 1
                o.positionWS = float3(p.x * 4 / _Shade.z, (p.y + _Shade.w) * 2 / _Shade.z - 1, 0);
                o.positionCS = float4(_Cell.xy + o.positionWS.xy * _Cell.zw, lerp(UNITY_NEAR_CLIP_VALUE, UNITY_RAW_FAR_CLIP_VALUE, saturate(p.z / 4 + 0.5)), 1);
                #if UNITY_UV_STARTS_AT_TOP
                o.positionCS.y = -o.positionCS.y;
                #endif
                if (Hidden(v)) o.positionCS = float4(0, 0, 0, 1);
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                clip(1 - abs(i.positionWS.xy));
                return Surface(i);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS

            Varyings Vertex(Attributes v)
            {
                Varyings o;
                Pose(v, o.position, o.normal);
                o.uv = v.uv.xy;
                o.positionWS = TransformObjectToWorld(o.position);
                o.positionCS = Hidden(v) ? float4(0, 0, 0, 1) : TransformWorldToHClip(o.positionWS);
                return o;
            }

            // The same light as on the cards in NeversoftVenue.shader
            float4 Fragment(Varyings i) : SV_Target
            {
                float4 c = Surface(i);
                c.rgb = DyeClothes(c.rgb, _Clothes);
                float3 light = lerp(_Shade.x, _Shade.y, saturate((i.position.y + _Shade.w) / _Shade.z));
                #if defined(_ADDITIONAL_LIGHTS)
                uint count = GetAdditionalLightsCount();
                for (uint k = 0; k < count; k++)
                {
                    Light l = GetAdditionalLight(k, i.positionWS);
                    light += 0.5 * 0.45 * l.color * l.distanceAttenuation;
                }
                #endif
                return float4(c.rgb * light * (1 + _Glow), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment

            Varyings Vertex(Attributes v)
            {
                Varyings o;
                Pose(v, o.position, o.normal);
                o.uv = v.uv.xy;
                o.positionWS = TransformObjectToWorld(o.position);
                o.positionCS = Hidden(v) ? float4(0, 0, 0, 1) : TransformWorldToHClip(o.positionWS);
                return o;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
