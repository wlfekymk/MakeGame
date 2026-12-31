// MGSunScatter - 해 쪽 대기의 빛 번짐과 빛줄기. SunScatterFX가 로드해 후처리 직전에 화면 전체에 더한다.
//
//  1) 대기 산란: 해를 마주 볼수록, 멀수록 햇빛 색이 더해진다. 안개는 색이 하나뿐이라 해 쪽과 반대쪽이
//     똑같이 보이는데, 이 항이 그 차이를 만든다. 하늘, 바다, 섬에 같은 식을 쓰므로 수평선이 이어진다.
//  2) 빛줄기: 화면에서 해 위치로 몇 걸음 걸으며 하늘이 보이는 비율을 센다. 나무나 절벽에 가린 쪽은
//     비율이 낮아 그늘 줄기가 생긴다. 절반 해상도에서 14번 읽는다.
//  3) 숲 빛줄기: 해가 높으면 화면에 해가 없어 2)가 생기지 않는다. 대신 시선을 따라 14번 멈춰 해 그림자
//     맵을 읽고, 햇빛이 드는 구간의 비율을 센다. 카메라 둘레가 그늘로 덮인 정도(숲 지붕)를 곱하므로
//     트인 곳에서는 0이다. 2)와 3)은 한 프레임에 하나만 돈다.
//
// 바다는 반투명이라 깊이 텍스처에 없다. 그대로 두면 바다 자리의 거리가 해저나 하늘로 잡히므로
// 해수면과의 교점 거리로 대신한다.
Shader "Hidden/MG/SunScatter"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        // 0: 빛줄기. 절반 해상도 단일 채널 버퍼에 그린다. 노을과 아침에만 등록된다.
        Pass
        {
            Name "SunShafts"
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            #define SHAFT_STEPS 14

            float4 _MG_ScatterSunDir;    // xyz = 해 방향, w = 해수면 높이
            float4 _MG_ShaftTexel;       // xy = 1 / 빛줄기 버퍼 크기

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings OUT;
                OUT.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                return OUT;
            }

            float SkyMask(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    return raw <= 0.000001 ? 1.0 : 0.0;
                #else
                    return raw >= 0.999999 ? 1.0 : 0.0;
                #endif
            }

            float4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.positionCS.xy * _MG_ShaftTexel.xy;
                float3 cam = _WorldSpaceCameraPos;
                float3 sunDir = _MG_ScatterSunDir.xyz;
                float3 dir = normalize(ComputeWorldSpacePosition(uv, 0.5, UNITY_MATRIX_I_VP) - cam);
                float mu = dot(dir, sunDir);

                // 해가 화면 밖으로 조금 나가도 줄기는 이어지다가 서서히 사라진다.
                float facing = dot(-UNITY_MATRIX_V[2].xyz, sunDir);
                if (facing <= 0.05 || mu <= 0.0)
                    return 0.0;

                float2 sunUV = ComputeNormalizedDeviceCoordinates(cam + sunDir * 500.0, UNITY_MATRIX_VP);
                float2 over = max(abs(sunUV - 0.5) - 0.5, 0.0);
                float onScreen = saturate(1.0 - max(over.x, over.y) * 3.0);
                if (onScreen <= 0.0)
                    return 0.0;

                float2 delta = (sunUV - uv) / SHAFT_STEPS;
                float jitter = InterleavedGradientNoise(IN.positionCS.xy, 0);
                float open = 0.0;
                float total = 0.0;
                for (int i = 0; i < SHAFT_STEPS; i++)
                {
                    float2 p = uv + delta * (i + jitter);
                    float w = 1.0 - 0.6 * (i / (float)SHAFT_STEPS);
                    if (all(p > 0.0) && all(p < 1.0))
                        open += SkyMask(p) * w;
                    total += w;
                }

                float shaft = open / total;
                return shaft * shaft * pow(mu, 10.0) * onScreen;
            }
            ENDHLSL
        }

        // 1: 대기 산란을 계산하고 빛줄기를 늘려 얹어 화면에 더한다. 깊이 1회와 빛줄기 1회만 읽는다.
        Pass
        {
            Name "SunScatter"
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float4 _MG_ScatterSunDir;    // xyz = 해 방향, w = 해수면 높이
            float4 _MG_ScatterColor;     // rgb = 햇빛 색(선형)
            float4 _MG_ScatterParams;    // x = 산란 세기, y = 거리 밀도(1/m), z = 빛줄기 세기, w = 숲 빛줄기 세기
            float4 _MG_ShaftTexel;       // xy = 1 / 빛줄기 버퍼 크기

            // 빛줄기 패스를 건너뛴 프레임에는 _MG_ScatterParams.z가 0이라 읽지 않는다.
            TEXTURE2D_X(_MG_ShaftTex);

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings OUT;
                OUT.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                return OUT;
            }

            float SkyMask(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    return raw <= 0.000001 ? 1.0 : 0.0;
                #else
                    return raw >= 0.999999 ? 1.0 : 0.0;
                #endif
            }

            float4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.positionCS.xy / _ScaledScreenParams.xy;
                float raw = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, raw);
                #endif

                float3 cam = _WorldSpaceCameraPos;
                float3 toPixel = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP) - cam;
                float dist = length(toPixel);
                float3 dir = toPixel / max(dist, 1e-4);

                float3 sunDir = _MG_ScatterSunDir.xyz;
                float above = cam.y - _MG_ScatterSunDir.w;
                if (dir.y < -0.0001)
                    dist = min(dist, above / -dir.y);
                else if (SkyMask(uv) > 0.5)
                    dist = 1000.0 * exp(-dir.y * 7.0); // 위로 갈수록 대기가 얇다. dir.y = 0에서 바다와 이어진다.

                float mu = dot(dir, sunDir);
                float phase = pow(saturate(mu * 0.5 + 0.5), 8.0) * 0.45 + pow(saturate(mu), 48.0) * 0.55;
                float amount = 1.0 - exp(-max(dist, 0.0) * _MG_ScatterParams.y);
                float light = phase * amount * _MG_ScatterParams.x;

                // ---- 빛줄기(절반 해상도 패스의 결과) ----
                // 가까운 물체에 그대로 더하면 눈앞의 나무가 빛나 보인다. 사이에 낀 공기가 적은 만큼 줄인다.
                if (_MG_ScatterParams.z > 0.001)
                {
                    float air = saturate(dist / 250.0);
                    air = max(air * air, 0.01);
                    light += SAMPLE_TEXTURE2D_X(_MG_ShaftTex, sampler_LinearClamp, uv).r * air * _MG_ScatterParams.z;
                }

                // ---- 숲 빛줄기 ----
                // 시작 위치를 4x4 칸마다 어긋나게 했으므로 같은 넓이를 평균하면 점무늬가 사라진다.
                // 칸의 모서리에 맞춰 읽어야 열여섯 칸의 몫이 똑같다. 어긋나면 산비탈에 세로줄이 남는다.
                if (_MG_ScatterParams.w > 0.001)
                {
                    float2 o = _MG_ShaftTexel.xy;
                    float2 corner = round(uv / o) * o;
                    // 거리가 다른 물체의 몫은 덜 센다. 그대로 섞으면 나무줄기 둘레에 밝은 테두리가 생긴다.
                    float eye = LinearEyeDepth(raw, _ZBufferParams);
                    float beam = 0.0;
                    float total = 0.0;
                    [unroll]
                    for (int i = 0; i < 4; i++)
                    {
                        float2 at = corner + o * float2((i & 1) * 2 - 1, (i >> 1) * 2 - 1);
                        float other = LinearEyeDepth(SampleSceneDepth(at), _ZBufferParams);
                        float w = 1.0 / (0.02 + abs(other - eye) / max(min(eye, other), 0.1));
                        beam += SAMPLE_TEXTURE2D_X(_MG_ShaftTex, sampler_LinearClamp, at).r * w;
                        total += w;
                    }
                    // 해를 마주 볼수록 밝다. 등지고 보는 숲까지 밝히면 줄기가 아니라 잿빛 먼지로 보인다.
                    float forward = 0.08 + 0.92 * pow(saturate(mu * 0.5 + 0.5), 3.0);
                    // 하늘 앞에서는 절반만 더한다. 그대로 더하면 구름과 하늘이 탁해진다.
                    forward *= 1.0 - 0.5 * SkyMask(uv);
                    light += beam / total * forward * _MG_ScatterParams.w;
                }

                return float4(_MG_ScatterColor.rgb * light, 0.0);
            }
            ENDHLSL
        }

        // 2: 숲 빛줄기. 0번과 같은 절반 해상도 버퍼에 그린다. 해가 높을 때 0번 대신 등록된다.
        Pass
        {
            Name "ForestShafts"
            Blend Off
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            #define BEAM_STEPS 14
            #define BEAM_RANGE 42.0
            #define CANOPY_POINTS 32

            float4 _MG_ShaftTexel;       // xy = 1 / 빛줄기 버퍼 크기
            float4 _MG_ScatterSunDir;    // w = 해수면 높이

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                nointerpolation float canopy : TEXCOORD0;
            };

            // 그 자리에 햇빛이 드는지(1 = 든다). 그림자 맵 한 번만 읽는다. 맵 밖은 든다고 본다.
            float SunAt(float3 positionWS)
            {
                #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    float4 coord = TransformWorldToShadowCoord(positionWS);
                    if (BEYOND_SHADOW_FAR(coord))
                        return 1.0;
                    return SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, coord.xyz);
                #else
                    return 1.0;
                #endif
            }

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings OUT;
                OUT.positionCS = GetFullScreenTriangleVertexPosition(vertexID);

                // 카메라 둘레 9m에 점을 나선으로 뿌려 그늘진 비율을 잰다. 꼭짓점 셋에서만 도는 계산이다.
                float shade = 0.0;
                for (int i = 0; i < CANOPY_POINTS; i++)
                {
                    float a = i * 2.39996;
                    float radius = 9.0 * sqrt((i + 0.5) / CANOPY_POINTS);
                    shade += 1.0 - SunAt(_WorldSpaceCameraPos + float3(cos(a) * radius, 0.4, sin(a) * radius));
                }
                OUT.canopy = smoothstep(0.15, 0.48, shade / CANOPY_POINTS);
                return OUT;
            }

            float4 frag(Varyings IN) : SV_Target
            {
                if (IN.canopy <= 0.0)
                    return 0.0;

                float2 uv = IN.positionCS.xy * _MG_ShaftTexel.xy;
                float raw = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, raw);
                #endif
                float3 cam = _WorldSpaceCameraPos;
                float3 toPixel = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP) - cam;
                float dist = length(toPixel);
                float3 dir = toPixel / max(dist, 1e-4);
                // 바다는 깊이 텍스처에 없다. 수면에서 끊지 않으면 물속의 빛줄기가 수면 위로 비친다.
                float above = cam.y - _MG_ScatterSunDir.w;
                if (dir.y < -0.0001 && above > 0.0)
                    dist = min(dist, above / -dir.y);
                float range = min(dist, BEAM_RANGE);

                // 4x4 순서 무늬. 합성할 때 같은 4x4를 평균한다.
                uint2 cell = uint2(IN.positionCS.xy) & 3u;
                uint across = cell.x ^ cell.y;
                uint order = ((across & 1u) << 3) | ((cell.y & 1u) << 2) | (across & 2u) | ((cell.y & 2u) >> 1);
                float jitter = (order + 0.5) / 16.0;

                float lit = 0.0;
                float total = 0.0;
                for (int i = 0; i < BEAM_STEPS; i++)
                {
                    float along = range * (i + jitter) / BEAM_STEPS;
                    // 먼 쪽 끝과 숲 지붕 위는 서서히 줄인다. 지붕 위까지 세면 잎 사이 하늘이 허옇게 뜬다.
                    float weight = saturate((1.0 - along / BEAM_RANGE) * 2.0) * saturate((12.0 - dir.y * along) / 6.0);
                    lit += SunAt(cam + dir * along) * weight;
                    total += weight;
                }
                // 줄기는 그늘 속에 햇빛이 조금 섞일 때만 보인다. 시선의 대부분에 해가 드는 트인 곳까지 세면
                // 화면 전체가 허옇게 뜨므로(0.6.01의 107번), 햇빛 비율이 0.35 안팎일 때 가장 밝게 한다.
                float share = lit / max(total, 1e-3);
                // 햇빛이 조금만 섞인 시선은 빼야 줄기와 그늘이 갈린다. 모두 더하면 숲 전체에 뿌연 막이 낀다(후보 4의 168번).
                float clear = saturate((share - 0.10) / 0.90);
                float beam = clear * clear * (1.0 - smoothstep(0.35, 0.85, share)) * 4.0;
                return saturate(beam * (total / BEAM_STEPS) * sqrt(range / BEAM_RANGE)) * IN.canopy;
            }
            ENDHLSL
        }
    }
}
