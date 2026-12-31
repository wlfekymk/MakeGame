// MGSeaGarden - 바닷속 군락(산호, 해면, 말미잘, 해초, 잔돌). SeabedGarden이 Graphics.RenderMeshInstanced로 그린다.
//
// 모델(Tools/blender/units/reef.py)의 UV는 그림 좌표가 아니다.
//   u = 끝에 가까운 정도(0~1). 끝 색에 쓴다.  v = 부위(0 산 것, 0.25 아랫면, 0.5 어두운 속, 1 돌).
// 무늬(reef_detail: R 폴립, G 뇌산호의 골, B 얼룩)는 모델 좌표로 세 방향에서 입힌다.
// 포기마다 다른 색은 밑동의 월드 좌표로 정하므로 따로 넣는 값이 없다.
Shader "MG/SeaGarden"
{
    Properties
    {
        [NoScaleOffset] _DetailMap("무늬(R 폴립, G 골, B 얼룩)", 2D) = "gray" {}
        _ColorA("몸 색 1", Color) = (0.6, 0.4, 0.3, 1)
        _ColorB("몸 색 2", Color) = (0.6, 0.4, 0.3, 1)
        _ColorC("몸 색 3", Color) = (0.6, 0.4, 0.3, 1)
        _TipColor("끝 색(a = 세기)", Color) = (0.9, 0.85, 0.75, 0.6)
        _DetailMix("무늬 비중(폴립, 골, 얼룩), w = 요철 깊이(m)", Vector) = (1, 0, 0.3, 0.004)
        _DetailSize("무늬 한 장의 폭(m)", Float) = 0.45
        _SwayAmount("흔들림(m)", Float) = 0
        _SwayHeight("이 높이에서 가장 크게 흔들린다(m)", Float) = 1
        _Glow("스스로 내는 빛(검정이면 없음)", Color) = (0, 0, 0, 1)
        _Through("빛이 비쳐 드는 정도", Range(0, 1)) = 0.2
        _BaseShade("밑동이 어두운 높이(m)", Float) = 0.2
        _FadeEnd("사라지는 거리(m)", Float) = 36
        _SeaLevel("해수면(m)", Float) = 0
        _TopHeight("포기 높이(m, 크기 1일 때)", Float) = 0.5
        _EyeAbove("눈이 수면 위로 나온 높이(m). 물속이면 0", Float) = 0
        _WaterReach("시선이 지나는 물의 길이가 이보다 길면 사라진다(m)", Float) = 40
        _GardenTime("흔들림 시계", Float) = 0
        [Enum(Off, 0, Back, 2)] _Cull("그리는 면", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _ColorA;
            half4 _ColorB;
            half4 _ColorC;
            half4 _TipColor;
            half4 _Glow;
            float4 _DetailMix;
            float _DetailSize;
            float _SwayAmount;
            float _SwayHeight;
            float _Through;
            float _BaseShade;
            float _FadeEnd;
            float _SeaLevel;
            float _TopHeight;
            float _EyeAbove;
            float _WaterReach;
            float _GardenTime;
            float _Cull;
        CBUFFER_END

        // 전역 바람(WindSystem): xy 방향, z 세기. 물살은 바람 쪽으로 흐른다고 본다(MGKelpSway와 같다).
        float4 _MG_Wind;

        struct MGSeaAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float2 uv         : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        // 흔들림과 거리 끝의 줄어듦까지 넣은 월드 위치. 모든 패스가 이것을 쓴다.
        float3 MGSeaPosition(float3 positionOS)
        {
            float3 origin = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
            float3 offset = TransformObjectToWorld(positionOS) - origin;
            float eyeDistance = distance(origin, _WorldSpaceCameraPos);
            // 물 밖에서는 시선이 지나는 물이 길수록 물빛에 묻힌다. 묻혀 안 보이는 것은 줄여 없앤다.
            // 포기 꼭대기의 수심으로 재어, 수면 가까이 솟은 다시마가 먼저 사라지지 않게 한다. SeabedGarden.WaterPath와 같은 식.
            float size = length(float3(UNITY_MATRIX_M._m01, UNITY_MATRIX_M._m11, UNITY_MATRIX_M._m21));
            float under = max(_SeaLevel - origin.y - _TopHeight * size, 0.3);
            float waterPath = eyeDistance * under / (under + _EyeAbove);
            offset *= saturate(min((_FadeEnd - eyeDistance) / 6.0, (_WaterReach - waterPath) / 3.0));

            float bend = saturate(max(offset.y, 0.0) / max(_SwayHeight, 0.01));
            bend = bend * bend * _SwayAmount;
            float2 flow = _MG_Wind.z > 0.0001 ? _MG_Wind.xy : float2(0.874, 0.485);
            float2 across = float2(-flow.y, flow.x);
            // 너울이 지나가듯 이웃한 포기가 차례로 눕는다. 잎 안에서는 높이만큼 늦게 따라온다.
            float swell = dot(origin.xz, flow) * 0.55 - offset.y * 0.8;
            float t = _GardenTime;
            offset.xz += bend * (flow * (0.35 + 0.75 * sin(t * 1.15 - swell))
                + across * (0.35 * sin(t * 1.9 + dot(origin.xz, float2(1.7, -1.1)) - offset.y * 1.5)));
            offset.y -= bend * 0.18 * (0.5 + 0.5 * sin(t * 1.15 - swell));
            return origin + offset;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            // 해저 바닥과 같이 햇빛 그림자는 받지 않는다. 손전등과 횃불 빛은 받는다.
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_DetailMap);
            SAMPLER(sampler_DetailMap);

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 restWS     : TEXCOORD2;   // 흔들리기 전, 밑동에서 잰 위치(m)
                float3 restNormal : TEXCOORD3;
                float4 look       : TEXCOORD4;   // x 끝, y 부위, z 포기 난수, w 안개
                float3 fromEye    : TEXCOORD5;   // 카메라에서 잰 위치. 월드 좌표는 원점에서 멀면 눈금이 2mm라 미분에 쓸 수 없다
            };

            Varyings vert(MGSeaAttributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 origin = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
                float size = length(float3(UNITY_MATRIX_M._m01, UNITY_MATRIX_M._m11, UNITY_MATRIX_M._m21));
                OUT.positionWS = MGSeaPosition(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.fromEye = OUT.positionWS - _WorldSpaceCameraPos;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.restWS = IN.positionOS.xyz * size;
                OUT.restNormal = IN.normalOS;
                float pick = frac(sin(dot(floor(origin.xz * 16.0), float2(12.9898, 78.233))) * 43758.5453);
                OUT.look = float4(IN.uv, pick, ComputeFogFactor(OUT.positionCS.z));
                return OUT;
            }

            half4 frag(Varyings IN, bool facing : SV_IsFrontFace) : SV_Target
            {
                float3 toEye = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float3 normalWS = normalize(IN.normalWS);
                // 잎은 한 겹이라 뒤에서 볼 때 보는 쪽으로 뒤집는다.
                normalWS = _Cull < 0.5 && dot(normalWS, toEye) < 0.0 ? -normalWS : normalWS;

                // ---- 무늬: 세 방향에서 입혀 이음매가 없다 ----
                float3 at = IN.restWS / max(_DetailSize, 0.01) + IN.look.z * 7.0;
                float3 weight = abs(IN.restNormal);
                weight *= weight;
                weight *= weight;
                weight /= weight.x + weight.y + weight.z + 1e-5;
                half3 detail = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, at.zy).rgb * weight.x
                    + SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, at.xz).rgb * weight.y
                    + SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, at.xy).rgb * weight.z;

                half stone = smoothstep(0.70, 0.90, IN.look.y);
                half inside = smoothstep(0.10, 0.50, IN.look.y) * (1.0 - stone);
                half3 mixing = lerp(_DetailMix.xyz, half3(0.10, 0.0, 0.90), stone);
                half height = dot(detail, mixing) / max(dot(mixing, half3(1, 1, 1)), 0.01);

                // ---- 색 ----
                half3 body = IN.look.z < 0.40 ? _ColorA.rgb : (IN.look.z < 0.72 ? _ColorB.rgb : _ColorC.rgb);
                body *= 0.80 + 0.40 * frac(IN.look.z * 13.7);
                body = lerp(body, _TipColor.rgb, IN.look.x * IN.look.x * _TipColor.a);
                // 돌에는 분홍 석회조와 풀빛 이끼가 얼룩으로 낀다.
                half3 rock = lerp(half3(0.30, 0.29, 0.24), half3(0.44, 0.27, 0.28), smoothstep(0.52, 0.70, detail.b));
                rock = lerp(half3(0.20, 0.23, 0.12), rock, smoothstep(0.22, 0.42, detail.b));
                half3 albedo = lerp(body, rock, stone);
                albedo *= lerp(1.0, 0.45 + 1.0 * height, saturate(dot(_DetailMix.xyz, half3(1, 1, 1))));
                albedo *= 1.0 - 0.85 * inside;
                half shade = lerp(0.42, 1.0, smoothstep(-0.02, max(_BaseShade, 0.02), IN.restWS.y));

                // ---- 요철: 무늬의 화면 기울기로 노멀을 눕힌다. 멀어지면 끈다. ----
                float bumpFade = saturate(1.0 - distance(IN.positionWS, _WorldSpaceCameraPos) / 9.0);
                float3 dpdx = ddx(IN.fromEye), dpdy = ddy(IN.fromEye);
                float lift = _DetailMix.w * bumpFade;
                float dhdx = ddx(height) * lift, dhdy = ddy(height) * lift;
                float3 r1 = cross(dpdy, normalWS), r2 = cross(normalWS, dpdx);
                float det = dot(dpdx, r1);
                float3 slope = (det < 0.0 ? -1.0 : 1.0) * (dhdx * r1 + dhdy * r2);
                normalWS = normalize(max(abs(det), 1e-9) * normalWS - slope);

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = toEye;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo * shade;
                surfaceData.smoothness = 0.22;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = shade;
                surfaceData.alpha = 1.0;

                half3 color = UniversalFragmentPBR(inputData, surfaceData).rgb;

                // 얇은 잎과 촉수는 반대쪽 빛이 비쳐 든다.
                Light sun = GetMainLight();
                half behind = saturate(0.35 - dot(normalWS, sun.direction)) * _Through * (1.0 - stone);
                color += albedo * shade * sun.color * behind;

                // 빛나는 산호는 끝과 폴립의 솟은 곳이 밝고, 골과 밑동은 어둡게 남는다.
                half live = (1.0 - stone) * (1.0 - inside);
                color += _Glow.rgb * (live * shade * (0.05 + 0.22 * height * height + 0.40 * IN.look.x * IN.look.x * (0.4 + height)));

                // 붉은빛은 깊을수록 먼저 사라진다.
                float under = max(0.0, _SeaLevel - IN.positionWS.y);
                color *= exp(-under * half3(0.045, 0.012, 0.006));

                return half4(MixFog(color, IN.look.w), 1.0);
            }
            ENDHLSL
        }

        // 물결 빛무늬와 바다의 물 깊이가 씬 깊이를 읽으므로 두 깊이 패스가 있어야 산호 위에도 맞게 앉는다.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            float4 DepthVert(MGSeaAttributes IN) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                return TransformWorldToHClip(MGSeaPosition(IN.positionOS.xyz));
            }

            half4 DepthFrag(float4 positionCS : SV_POSITION) : SV_Target
            {
                return positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex NormalsVert
            #pragma fragment NormalsFrag
            #pragma multi_compile_instancing

            struct NormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            NormalsVaryings NormalsVert(MGSeaAttributes IN)
            {
                NormalsVaryings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                OUT.positionCS = TransformWorldToHClip(MGSeaPosition(IN.positionOS.xyz));
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 NormalsFrag(NormalsVaryings IN) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
