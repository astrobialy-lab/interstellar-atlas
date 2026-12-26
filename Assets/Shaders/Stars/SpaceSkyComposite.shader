Shader "Hidden/SpaceSkyComposite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "AddStarsAndStableStarGlow"
            Blend One Zero
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D_X(_StarHDR);
            TEXTURE2D_X(_StarTransmittance);
            TEXTURE2D_X(_StarGlow0);
            TEXTURE2D_X(_StarGlow1);
            TEXTURE2D_X(_StarGlow2);

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 sceneColor = SAMPLE_TEXTURE2D_X(
                    _BlitTexture, sampler_LinearClamp, input.texcoord).rgb;

                float3 starColor = SAMPLE_TEXTURE2D_X(
                    _StarHDR, sampler_PointClamp, input.texcoord).rgb;

                float transmittance = SAMPLE_TEXTURE2D_X(
                    _StarTransmittance, sampler_PointClamp, input.texcoord).r;

                // The three glow levels are individually normalized. Their weights
                // sum to one, preserving the integrated bloom-source energy.
                float3 glow0 = SAMPLE_TEXTURE2D_X(
                    _StarGlow0, sampler_LinearClamp, input.texcoord).rgb;
                float3 glow1 = SAMPLE_TEXTURE2D_X(
                    _StarGlow1, sampler_LinearClamp, input.texcoord).rgb;
                float3 glow2 = SAMPLE_TEXTURE2D_X(
                    _StarGlow2, sampler_LinearClamp, input.texcoord).rgb;

                float3 starGlow = glow0 * 0.20 + glow1 * 0.30 + glow2 * 0.50;

                // Direct stars and their glow are added after URP post-processing.
                // Unity Bloom therefore cannot re-threshold the four individual splat pixels.
                return half4(
                    sceneColor + starColor * transmittance + starGlow,
                    1.0);
            }
            ENDHLSL
        }
    }
}
