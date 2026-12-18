
Shader "Custom/WorldScanWave"
{
    Properties
    {
        _Tint ("Tint", Color) = (1, 1, 1, 0.08)
        _NoiseScale ("Cloud Scale", Range(1, 30)) = 10
        _CloudContrast ("Cloud Contrast", Range(0.1, 1)) = 0.65
        _EdgeStrength ("Edge Brightness", Range(0, 1)) = 0.3
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
        }

        Pass
        {
            Name "WorldScanWave"

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM

            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _NoiseScale;
                float _CloudContrast;
                float _EdgeStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;

                VertexPositionInputs positions =
                    GetVertexPositionInputs(input.positionOS.xyz);

                output.positionHCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.positionOS = input.positionOS.xyz;
                output.normalWS =
                    TransformObjectToWorldNormal(input.normalOS);

                return output;
            }

            // 3D procedural noise
            float Hash3(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yxz + 33.33);

                return frac((p.x + p.y) * p.z);
            }

            float Noise3D(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);

                f = f * f * (3.0 - 2.0 * f);

                float n000 = Hash3(i + float3(0,0,0));
                float n100 = Hash3(i + float3(1,0,0));
                float n010 = Hash3(i + float3(0,1,0));
                float n110 = Hash3(i + float3(1,1,0));

                float n001 = Hash3(i + float3(0,0,1));
                float n101 = Hash3(i + float3(1,0,1));
                float n011 = Hash3(i + float3(0,1,1));
                float n111 = Hash3(i + float3(1,1,1));

                float x00 = lerp(n000, n100, f.x);
                float x10 = lerp(n010, n110, f.x);
                float x01 = lerp(n001, n101, f.x);
                float x11 = lerp(n011, n111, f.x);

                float y0 = lerp(x00, x10, f.y);
                float y1 = lerp(x01, x11, f.y);

                return lerp(y0, y1, f.z);
            }

            // Several layers of noise create cloudy variation.
            float FBM(float3 p)
            {
                float result = 0.0;
                float amplitude = 0.5;
                float totalAmplitude = 0.0;

                [unroll]
                for (int i = 0; i < 3; i++)
                {
                    result += Noise3D(p) * amplitude;
                    totalAmplitude += amplitude;

                    p = p * 2.03 + 17.17;
                    amplitude *= 0.5;
                }

                return result / totalAmplitude;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Cloudy surface pattern.
                float noise = FBM(input.positionOS * _NoiseScale);

                float cloud = smoothstep(
                    _CloudContrast * 0.35,
                    _CloudContrast,
                    noise
                );

                float cloudOpacity = lerp(0.2, 1.0, cloud);

                // Soft bright edge around the spherical wave.
                float3 normalWS = normalize(input.normalWS);
                float3 viewDirWS =
                    GetWorldSpaceNormalizeViewDir(input.positionWS);

                float rim = pow(
                    1.0 - saturate(abs(dot(normalWS, viewDirWS))),
                    2.0
                );

                float brightness = 1.0 + rim * _EdgeStrength;

                half alpha = saturate(
                    _Tint.a * cloudOpacity * brightness
                );

                half3 color = _Tint.rgb * brightness;

                return half4(color, alpha);
            }

            ENDHLSL
        }
    }
}
