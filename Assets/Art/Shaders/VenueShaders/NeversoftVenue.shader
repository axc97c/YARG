// Venue surfaces from Guitar Hero World Tour to Warriors of Rock: the game's baked lighting (vertex colours and lightmap)
// plus the chart-driven venue lights. Also draws its neon signs (flipbooks, additive glows) and sky.
Shader "YARG/Venue/NeversoftVenue"
{
    Properties
    {
        _BaseMap ("Base", 2D) = "white" {}
        _LayerMap ("Layer 1", 2D) = "white" {}
        _LayerMask ("Layer 1 mask", 2D) = "white" {}
        _LayerMap2 ("Layer 2", 2D) = "white" {}
        _LayerMask2 ("Layer 2 mask", 2D) = "white" {}
        _LightMap ("Lightmap", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _LayerColor ("Layer 1 tint", Color) = (1, 1, 1, 1)
        _LayerColor2 ("Layer 2 tint", Color) = (1, 1, 1, 1)
        _Layers ("Layers used", Float) = 0
        [Toggle] _Multiply ("Layer 1 multiplies the base", Float) = 0
        _Tiles ("Flipbook columns, rows, FPS, first frame", Vector) = (1, 1, 0, 0)
        _Scroll ("Texture movement: U, V, turning, per second", Vector) = (0, 0, 0, 0)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0
        _BakedScale ("Baked light brightness", Float) = 1
        _Glow ("Extra brightness", Float) = 0
        [Toggle] _Lit ("Lit by venue lights", Float) = 0
        [Enum(None, 0, Billboard, 1, Crowd, 2)] _Billboard ("Turns to the camera", Float) = 0
        [Toggle] _Sky ("Sky panorama", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 0
        [Enum(Off, 0, On, 1)] _ZWrite ("Depth write", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
        TEXTURE2D(_LayerMap); SAMPLER(sampler_LayerMap);
        TEXTURE2D(_LayerMask);
        TEXTURE2D(_LayerMap2);
        TEXTURE2D(_LayerMask2);
        TEXTURE2D(_LightMap); SAMPLER(sampler_LightMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor, _LayerColor, _LayerColor2, _Tiles, _Scroll;
            float _Layers, _Multiply, _Cutoff, _BakedScale, _Glow, _Lit, _Billboard, _Sky, _SrcBlend, _DstBlend, _ZWrite, _Cull;
        CBUFFER_END

        struct Attributes
        {
            float4 position : POSITION;
            float3 normal : NORMAL; // for billboards, the middle of the quad
            float4 color : COLOR;
            float4 baseLight : TEXCOORD0; // each of these is two UV sets
            float4 layer : TEXCOORD1;     // texture, mask
            float4 layer2 : TEXCOORD2;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float4 color : COLOR;
            float4 baseLight : TEXCOORD0;
            float4 layer : TEXCOORD1;
            float3 positionWS : TEXCOORD2;
            float3 normalWS : TEXCOORD3;
            float3 positionOS : TEXCOORD4;
            float4 layer2 : TEXCOORD5;
        };

        // The game's UVs start at the top of the image, Unity's at the bottom.
        float4 Flip(float4 uv) { return float4(uv.x, 1 - uv.y, uv.z, 1 - uv.w); }

        Varyings Vertex(Attributes v)
        {
            Varyings o;
            o.positionOS = v.position.xyz;
            o.positionWS = TransformObjectToWorld(v.position.xyz);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(v.normal);
            o.color = float4(SRGBToLinear(v.color.rgb), v.color.a);

            float frame = floor(_Time.y * _Tiles.z + _Tiles.w);
            float2 cell = float2(fmod(frame, _Tiles.x), fmod(floor(frame / _Tiles.x), _Tiles.y));
            if (_Billboard > 0)
            {
                float3 middle = TransformObjectToWorld(v.normal);
                float3 toCamera = _WorldSpaceCameraPos - middle;
                float2 forward = normalize(toCamera.xz + float2(0, 1e-4));
                float2 offset = v.position.xy - v.normal.xy;
                float3 random = frac(dot(v.normal.xz, float2(7.31, 3.17)) * float3(1, 5.3, 11.9));
                if (_Billboard > 1)
                {
                    // The people in the sheet repeat, so half are mirrored and some stand in darker spots.
                    if (random.y < 0.5) offset.x = -offset.x;
                    o.color.rgb *= lerp(0.5, 1.2, random.z);
                }
                o.positionWS = middle + float3(forward.y * offset.x, offset.y, -forward.x * offset.x);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                if (_Billboard > 1)
                {
                    // People look at the stage, which is at the origin, and move out of step with each other.
                    // The sheet's top half has the steps of their movement; the bottom half shows them from behind.
                    float steps = _Tiles.x * _Tiles.y / 2;
                    float step = fmod(frame + floor(random.x * steps), steps);
                    bool behind = dot(toCamera.xz, TransformObjectToWorld(float3(0, 0, 0)).xz - middle.xz) < 0;
                    cell = float2(fmod(step, _Tiles.x), floor(step / _Tiles.x) + (behind ? _Tiles.y / 2 : 0));
                }
            }

            float2 uv = v.baseLight.xy + frac(_Scroll.xy * _Time.y);
            float turn, turnCos;
            sincos(_Scroll.z * _Time.y, turn, turnCos);
            uv = mul(float2x2(turnCos, -turn, turn, turnCos), uv - 0.5) + 0.5;
            o.baseLight = Flip(float4((uv + cell) / _Tiles.xy, v.baseLight.zw));
            o.layer = Flip(v.layer);
            o.layer2 = Flip(v.layer2);
            return o;
        }

        // Colour and opacity before lighting.
        float4 Surface(Varyings i)
        {
            float4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.baseLight.xy) * _BaseColor;
            if (_Layers > 0)
            {
                float4 layer = SAMPLE_TEXTURE2D(_LayerMap, sampler_LayerMap, i.layer.xy) * _LayerColor;
                if (_Multiply > 0) c *= layer;
                else c.rgb = lerp(c.rgb, layer.rgb, saturate(layer.a * SAMPLE_TEXTURE2D(_LayerMask, sampler_LayerMap, i.layer.zw).r));
            }
            if (_Layers > 1)
            {
                float4 layer = SAMPLE_TEXTURE2D(_LayerMap2, sampler_LayerMap, i.layer2.xy) * _LayerColor2;
                c.rgb = lerp(c.rgb, layer.rgb, saturate(layer.a * SAMPLE_TEXTURE2D(_LayerMask2, sampler_LayerMap, i.layer2.zw).r));
            }
            clip(c.a - _Cutoff);
            return c;
        }

        float4 Fragment(Varyings i, bool front : SV_IsFrontFace) : SV_Target
        {
            if (_Sky > 0)
            {
                float3 d = normalize(i.positionOS);
                float2 uv = float2(atan2(d.x, d.z) / TWO_PI + 0.5, asin(d.y) / PI + 0.5);
                return float4(SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, uv, 0).rgb * _BaseColor.rgb, 1);
            }

            float4 c = Surface(i);
            float3 light = i.color.rgb * SAMPLE_TEXTURE2D(_LightMap, sampler_LightMap, i.baseLight.zw).rgb * _BakedScale;
            #if defined(_ADDITIONAL_LIGHTS)
            if (_Lit > 0)
            {
                float3 normal = normalize(i.normalWS) * (front ? 1 : -1);
                float shade = 1;
                uint count = GetAdditionalLightsCount();
                for (uint k = 0; k < count; k++)
                {
                    Light l = GetAdditionalLight(k, i.positionWS, half4(1, 1, 1, 1)); // with the shadows of the band
                    // A real shadow would be lost in the baked light and the other lamps, so it darkens those as well.
                    float strength = Luminance(l.color) * l.distanceAttenuation * (_Billboard > 0 ? 1 : saturate(dot(normal, l.direction)));
                    shade *= lerp(1, l.shadowAttenuation, 0.7 * saturate(8 * strength));
                    l.distanceAttenuation *= l.shadowAttenuation;
                    light += 0.5 * l.color * l.distanceAttenuation * (_Billboard > 1 ? 0.45 : _Billboard > 0 ? 1 : saturate(dot(normal, l.direction))); // on top of baked light
                }
                light *= shade;
            }
            #endif
            return float4(c.rgb * light * (1 + _Glow), saturate(c.a)); // some tints have an opacity of 2
        }

        float4 DepthFragment(Varyings i) : SV_Target
        {
            Surface(i);
            return 0;
        }

        // Billboards have no normal of their own, so theirs points at the camera.
        float4 DepthNormalsFragment(Varyings i, bool front : SV_IsFrontFace) : SV_Target
        {
            Surface(i);
            float3 normal = _Billboard > 0 ? _WorldSpaceCameraPos - i.positionWS : i.normalWS * (front ? 1 : -1);
            return float4(NormalizeNormalPerPixel(normal), 0);
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite [_ZWrite]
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
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment DepthNormalsFragment
            ENDHLSL
        }
    }
}
