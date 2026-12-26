Shader "Hidden/StarComposite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        // Pass 0: reconstruct the visible, direct star and cluster image.
        Pass
        {
            Name "StarBuffersToHDR"
            Blend One Zero
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment FragDirect
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            StructuredBuffer<uint> _StarLuminance;
            StructuredBuffer<uint> _StarDepthColor;

            int _Width;
            int _Height;
            float _StorageScaleInv;
            float _FixedScale;
            float _ColorMin;
            float _ColorMax;

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float2 uv = float2(
                    input.vertexID == 1 ? 2.0 : 0.0,
                    input.vertexID == 2 ? 2.0 : 0.0);

                output.positionCS = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                return output;
            }

            float3 GetStarColor(float bpRp)
            {
                const float3 blue = float3(0.55, 0.70, 1.00);
                const float3 white = float3(1.00, 1.00, 1.00);
                const float3 orange = float3(1.00, 0.55, 0.25);

                if (bpRp < 0.8)
                {
                    float t = saturate((bpRp + 0.5) / 1.3);
                    return lerp(blue, white, t);
                }

                float t = saturate((bpRp - 0.8) / 2.0);
                return lerp(white, orange, t);
            }

            // Cluster age gradient:
            // 0.0 = young blue
            // 0.5 = intermediate white
            // 1.0 = old orange
            float3 GetClusterAgeColor(float ageNormalized)
            {
                const float3 youngBlue = float3(0.35, 0.65, 1.00);
                const float3 middleWhite = float3(1.00, 1.00, 1.00);
                const float3 oldOrange = float3(1.00, 0.55, 0.25);

                if (ageNormalized < 0.5)
                {
                    float t = saturate(ageNormalized * 2.0);
                    return lerp(youngBlue, middleWhite, t);
                }

                float t = saturate((ageNormalized - 0.5) * 2.0);
                return lerp(middleWhite, oldOrange, t);
            }

            // The low 8 bits contain:
            // Bit 7 = cluster marker.
            // Bits 0-6 = normalized color.
            float3 DecodeColor(uint packedDepthColor)
            {
                uint encodedColor = packedDepthColor & 0xFFu;

                bool isCluster = (encodedColor & 0x80u) != 0u;

                float normalizedColor =
                    (float)(encodedColor & 0x7Fu) / 127.0;

                if (isCluster)
                    return GetClusterAgeColor(normalizedColor);

                float bpRp = lerp(
                    _ColorMin,
                    _ColorMax,
                    saturate(normalizedColor));

                return GetStarColor(bpRp);
            }

            uint PixelIndex(uint2 pixel, uint eye)
            {
                return (eye * (uint)_Height + pixel.y) * (uint)_Width + pixel.x;
            }

            half4 FragDirect(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                uint eye = (uint)unity_StereoEyeIndex;
                uint2 pixel = uint2(input.positionCS.xy);

                if (pixel.x >= (uint)_Width || pixel.y >= (uint)_Height)
                    return half4(0, 0, 0, 1);

                uint index = PixelIndex(pixel, eye);
                uint luminanceInteger = _StarLuminance[index];

                if (luminanceInteger == 0)
                    return half4(0, 0, 0, 1);

                uint packedDepthColor = _StarDepthColor[index];

                float luminance =
                    ((float)luminanceInteger / _FixedScale) * _StorageScaleInv;

                float3 rgb = DecodeColor(packedDepthColor) * luminance;

                return half4(rgb, 1.0);
            }

            ENDHLSL
        }

        // Pass 1: build a separate star and cluster bloom source.
        Pass
        {
            Name "StarBloomSource"
            Blend One Zero
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment FragBloom
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            StructuredBuffer<uint> _StarBloomLuminance;
            StructuredBuffer<uint> _StarDepthColor;

            int _Width;
            int _Height;
            float _StorageScaleInv;
            float _FixedScale;
            float _ColorMin;
            float _ColorMax;

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float2 uv = float2(
                    input.vertexID == 1 ? 2.0 : 0.0,
                    input.vertexID == 2 ? 2.0 : 0.0);

                output.positionCS = float4(uv * 2.0 - 1.0, 0.0, 1.0);
                return output;
            }

            float3 GetStarColor(float bpRp)
            {
                const float3 blue = float3(0.55, 0.70, 1.00);
                const float3 white = float3(1.00, 1.00, 1.00);
                const float3 orange = float3(1.00, 0.55, 0.25);

                if (bpRp < 0.8)
                {
                    float t = saturate((bpRp + 0.5) / 1.3);
                    return lerp(blue, white, t);
                }

                float t = saturate((bpRp - 0.8) / 2.0);
                return lerp(white, orange, t);
            }

            float3 GetClusterAgeColor(float ageNormalized)
            {
                const float3 youngBlue = float3(0.35, 0.65, 1.00);
                const float3 middleWhite = float3(1.00, 1.00, 1.00);
                const float3 oldOrange = float3(1.00, 0.55, 0.25);

                if (ageNormalized < 0.5)
                {
                    float t = saturate(ageNormalized * 2.0);
                    return lerp(youngBlue, middleWhite, t);
                }

                float t = saturate((ageNormalized - 0.5) * 2.0);
                return lerp(middleWhite, oldOrange, t);
            }

            float3 DecodeColor(uint packedDepthColor)
            {
                uint encodedColor = packedDepthColor & 0xFFu;

                bool isCluster = (encodedColor & 0x80u) != 0u;

                float normalizedColor =
                    (float)(encodedColor & 0x7Fu) / 127.0;

                if (isCluster)
                    return GetClusterAgeColor(normalizedColor);

                float bpRp = lerp(
                    _ColorMin,
                    _ColorMax,
                    saturate(normalizedColor));

                return GetStarColor(bpRp);
            }

            uint PixelIndex(uint2 pixel, uint eye)
            {
                return (eye * (uint)_Height + pixel.y) * (uint)_Width + pixel.x;
            }

            half4 FragBloom(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                uint eye = (uint)unity_StereoEyeIndex;
                uint2 pixel = uint2(input.positionCS.xy);

                if (pixel.x >= (uint)_Width || pixel.y >= (uint)_Height)
                    return half4(0, 0, 0, 1);

                uint index = PixelIndex(pixel, eye);
                uint bloomInteger = _StarBloomLuminance[index];

                if (bloomInteger == 0)
                    return half4(0, 0, 0, 1);

                uint packedDepthColor = _StarDepthColor[index];

                float bloomLuminance =
                    ((float)bloomInteger / _FixedScale) * _StorageScaleInv;

                float3 rgb = DecodeColor(packedDepthColor) * bloomLuminance;

                return half4(rgb, 1.0);
            }

            ENDHLSL
        }
    }
}