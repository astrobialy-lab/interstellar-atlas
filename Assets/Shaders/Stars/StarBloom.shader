Shader "Hidden/StarBloom"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        // Pass 0: apply dust transmittance to the star bloom source before blurring.
        Pass
        {
            Name "ApplyDustTransmittance"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One Zero

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment FragApplyTransmittance
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D_X(_StarTransmittance);

            half4 FragApplyTransmittance(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 source = SAMPLE_TEXTURE2D_X(
                    _BlitTexture, sampler_LinearClamp, input.texcoord).rgb;

                float transmittance = SAMPLE_TEXTURE2D_X(
                    _StarTransmittance, sampler_PointClamp, input.texcoord).r;

                return half4(source * transmittance, 1.0);
            }
            ENDHLSL
        }

        // Pass 1: normalized 2x downsample (four equal samples).
        Pass
        {
            Name "Downsample"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One Zero

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment FragDownsample
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 FragDownsample(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 texel = _BlitTexture_TexelSize.xy;
                float2 uv = input.texcoord;

                float3 c0 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + texel * float2(-0.5, -0.5)).rgb;
                float3 c1 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + texel * float2( 0.5, -0.5)).rgb;
                float3 c2 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + texel * float2(-0.5,  0.5)).rgb;
                float3 c3 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + texel * float2( 0.5,  0.5)).rgb;

                return half4((c0 + c1 + c2 + c3) * 0.25, 1.0);
            }
            ENDHLSL
        }

        // Pass 2: normalized five-tap Gaussian horizontal blur.
        Pass
        {
            Name "BlurHorizontal"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One Zero

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment FragBlurHorizontal
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 FragBlurHorizontal(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 stepUV = float2(_BlitTexture_TexelSize.x, 0.0);
                float2 uv = input.texcoord;

                float3 result =
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - 2.0 * stepUV).rgb * 0.06136 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - stepUV).rgb * 0.24477 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb * 0.38774 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + stepUV).rgb * 0.24477 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + 2.0 * stepUV).rgb * 0.06136;

                return half4(result, 1.0);
            }
            ENDHLSL
        }

        // Pass 3: normalized five-tap Gaussian vertical blur.
        Pass
        {
            Name "BlurVertical"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One Zero

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment FragBlurVertical
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 FragBlurVertical(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 stepUV = float2(0.0, _BlitTexture_TexelSize.y);
                float2 uv = input.texcoord;

                float3 result =
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - 2.0 * stepUV).rgb * 0.06136 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - stepUV).rgb * 0.24477 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb * 0.38774 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + stepUV).rgb * 0.24477 +
                    SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + 2.0 * stepUV).rgb * 0.06136;

                return half4(result, 1.0);
            }
            ENDHLSL
        }
    }
}
