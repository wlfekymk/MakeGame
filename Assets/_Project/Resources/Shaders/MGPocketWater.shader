// MGPocketWater - 난파선 공기방처럼 막힌 곳에 고인 잔잔한 물의 수면.
//
// 단색 반투명 판으로 그리면 물속이 뿌연 판에 가려 보인다. MGOcean과 같은 방식으로, 물속 풍경을 물결만큼 밀어 읽고
// 시선이 지나는 물의 길이만큼 붉은빛부터 덜어 낸다. 위에서는 등불이 비치고, 아래에서는 비스듬한 쪽이 거울처럼 막힌다.
// 메시(deepwreck_water)는 위아래 면이 따로 있어 노멀의 방향으로 어느 쪽에서 보는지 안다. DeepWreckSpawner가 재질을 만든다.
Shader "MG/PocketWater"
{
    Properties
    {
        _Absorption("빛 흡수율(1/m, RGB)", Vector) = (0.38, 0.085, 0.07, 0)
        _Turbidity("탁함(1/m)", Range(0.0, 1.0)) = 0.07
        _Ripple("물결 기울기", Range(0.0, 0.3)) = 0.05
        _Refraction("굴절로 밀리는 정도", Range(0.0, 0.2)) = 0.022
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "PocketWater"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            float _MG_WaveTime; // OceanWaves

            CBUFFER_START(UnityPerMaterial)
                float4 _Absorption;
                float _Turbidity;
                float _Ripple;
                float _Refraction;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            // 갇힌 물의 잔물결. 방향과 길이가 다른 사인 다섯 개의 기울기.
            float2 PocketSlope(float2 p, float t)
            {
                float2 s = float2(0.80, 0.60) * cos(dot(p, float2(0.80, 0.60)) * 4.3 + t * 1.1);
                s += float2(-0.45, 0.89) * cos(dot(p, float2(-0.45, 0.89)) * 6.1 + t * 1.5 + 1.7);
                s += float2(0.97, -0.24) * (0.7 * cos(dot(p, float2(0.97, -0.24)) * 9.7 - t * 1.9 + 0.6));
                s += float2(-0.71, -0.71) * (0.5 * cos(dot(p, float2(-0.71, -0.71)) * 15.3 + t * 2.6 + 4.1));
                s += float2(0.20, 0.98) * (0.4 * cos(dot(p, float2(0.20, 0.98)) * 22.0 - t * 3.1 + 2.9));
                return s;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float above = IN.normalWS.y >= 0.0 ? 1.0 : 0.0;
                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float2 slope = PocketSlope(IN.positionWS.xz, _MG_WaveTime) * _Ripple;
                float3 upWS = normalize(float3(-slope.x, 1.0, -slope.y));
                float3 normalWS = above > 0.5 ? upWS : -upWS;
                float nDotV = saturate(dot(normalWS, viewDir));

                float2 screenUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                float surfaceDepth = max(-TransformWorldToView(IN.positionWS).z, 0.01);
                float straightDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                // 밀리는 정도는 수면에서 멀수록 커진다. 벽과 닿는 곳에서는 거의 밀지 않아 물가 선과 문틀이 곧게 이어진다. 수면보다 앞의 물체가 읽히면 밀지 않는다.
                float push = _Refraction * saturate((straightDepth - surfaceDepth) * 0.8) / max(surfaceDepth, 0.6);
                float2 bentUV = clamp(screenUV + slope * (push / max(_Ripple, 0.001)) * 0.35, 0.002, 0.998);
                float bentDepth = LinearEyeDepth(SampleSceneDepth(bentUV), _ZBufferParams);
                bool blocked = bentDepth < surfaceDepth;
                bentUV = blocked ? screenUV : bentUV;
                bentDepth = blocked ? straightDepth : bentDepth;
                float column = clamp(bentDepth - surfaceDepth, 0.0, 40.0);
                half3 behind = SampleSceneColor(bentUV);

                // 방 안에는 비칠 하늘이 없다. 둘레의 어두운 빛만 비춘다.
                half3 room = SampleSH(float3(0.0, 1.0, 0.0)) * 0.30;

                half3 highlight = half3(0, 0, 0);
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = IN.positionWS;
                    inputData.normalizedScreenSpaceUV = screenUV;
                    uint lightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light light = GetAdditionalLight(lightIndex, IN.positionWS);
                        float ndh = saturate(dot(normalWS, normalize(light.direction + viewDir)));
                        highlight += light.color * (light.distanceAttenuation * pow(ndh, 220.0) * 1.2);
                    LIGHT_LOOP_END
                #endif

                half3 color;
                if (above > 0.5)
                {
                    half3 transmit = exp(-column * _Absorption.rgb);
                    half opacity = 1.0 - exp(-column * _Turbidity);
                    color = lerp(behind * transmit, unity_FogColor.rgb * 0.8, opacity);
                    half fresnel = 0.02 + 0.70 * pow(1.0 - nDotV, 5.0);
                    color = lerp(color, room, fresnel);
                    // 벽에 닿은 물의 밝은 선. 물이 어디까지 찼는지 읽힌다. 시선을 따라 잰 길이는 비스듬할수록 늘어나 선이
                    // 사라지므로, 벽의 그 자리가 수면에서 몇 m 아래인지로 잰다. 밀지 않은 깊이를 써서 선이 끊기지 않는다.
                    float below = max(straightDepth / surfaceDepth - 1.0, 0.0) * max(_WorldSpaceCameraPos.y - IN.positionWS.y, 0.0);
                    below = max(below + (slope.x + slope.y) * 0.04, 0.0);
                    half3 wall = min(behind, 0.12);
                    color += (wall * 3.0 + room * 1.2 + unity_FogColor.rgb * 0.25) * exp(-below * 45.0);
                    // 그 아래로는 수면에 비친 벽빛이 옅게 번진다.
                    color += (wall * 0.5 + room * 0.4) * exp(-below * 7.0);
                    color += highlight;
                }
                else
                {
                    // 약 49도보다 비스듬하면 물 밖이 비치지 않고 물속이 거울처럼 되비친다.
                    half window = smoothstep(0.58, 0.72, nDotV);
                    half3 mirror = unity_FogColor.rgb * (1.10 + 1.6 * (slope.x + slope.y)) + room * 0.25;
                    color = lerp(MixFog(mirror, IN.fogFactor), behind * 0.92, window);
                }
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
