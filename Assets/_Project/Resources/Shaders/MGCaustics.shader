// MGCaustics - 수중 카우스틱(수면 굴절 빛무늬) 가산 합성 전용 URP 셰이더.
//
// UnderwaterVisuals가 Resources.Load<Shader>("Shaders/MGCaustics")로 로드해 카메라 자식의
// 오버레이 쿼드에 쓰고, 로드가 실패하면 카우스틱 전체를 조용히 생략한다(게임은 이 셰이더
// 없이도 돌아가야 한다 - MGOcean/MGKelpSway/MGGrass와 같은 폴백 계약).
//
// ── 구현 방식: "해저에 깔린 데칼 메시"가 아니라 "깊이 재투영 오버레이" ─────────────────
// 과제 후보는 (a) 해저 머티리얼 교체와 (b) 해저 위에 띄운 얇은 데칼 메시였고, 여기서는
// (b)의 변형인 **화면 크기 오버레이 쿼드 1장 + _CameraDepthTexture 재투영**을 택했다.
// 기존 머티리얼을 하나도 건드리지 않는다는 점에서 (b)와 같은 관용구(RockCap/CrashSoilOverlay -
// "기존 재질 불변 + 가산 오버레이")이고, 다음 세 가지가 평면 데칼 메시보다 명백히 낫다:
//   (1) **바위·산호·동굴·난파선에도 얹힌다.** 해저 위 0.05m에 띄운 평면 데칼은 원리적으로
//       평면 위에만 그려진다 - 그 위에 선 바위/산호는 카우스틱이 없는 채로 남고, 데칼은
//       오히려 바위에 가려진다. 과제 요구는 "지형·바위·산호 위"라 평면으로는 절반만 만족한다.
//   (2) **섬 해안 경사면(수몰 지형)에도 얹힌다.** 잠수의 대부분은 섬 테두리 얕은 물인데
//       그 지면은 SeabedGenerator의 스커트가 아니라 섬 메시(Island_) 본체이고,
//       TrySampleSeabed는 스커트 범위만 답한다 - 평면 데칼은 정작 가장 많이 보는 자리에
//       높이를 못 맞춘다. 깊이 재투영은 "화면에 그려진 무엇이든" 대상으로 삼으므로 무관하다.
//   (3) **비용이 진짜로 상수다.** 드로우콜 1 · 정점 4 · 정점당 지형 높이 샘플 0.
//       40×40m 격자 데칼(예: 2m 간격이면 정점 441)은 플레이어가 움직일 때마다 높이를
//       다시 샘플링해 메시를 갱신해야 하지만, 이쪽은 갱신할 메시 자체가 없다.
// 대가(의도된 트레이드오프): 프래그먼트가 화면 픽셀 수만큼 돈다. 다만 텍스처 2회 샘플 +
// 산술 수십 개짜리 아주 싼 셰이더이고, 수중일 때만 렌더러가 켜지므로 물 밖 비용은 0이다.
//
// ── 깊이 텍스처 계약과 우아한 열화 ──────────────────────────────────────────────
// _CameraDepthTexture는 MGOcean v3가 이미 쓰고 있고(URP 에셋 m_RequireDepthTexture: 1 실측),
// 같은 include(DeclareDepthTexture.hlsl) · 같은 샘플 방식(_ScaledScreenParams로 만든 screenUV)
// 을 그대로 복사했다. 만약 에셋 설정이 꺼져 깊이가 기본값으로 잡히면 아이 깊이가 근평면
// 근처(<0.5m)나 원평면으로 나오는데, 아래 게이트 두 개가 그 경우를 전부 0으로 떨어뜨린다 -
// 카우스틱이 사라질 뿐 화면이 망가지지 않는다(MGOcean과 같은 열화 계약).
//
// ── 그 밖의 설계 계약 ──────────────────────────────────────────────────────────
//  * 가산 합성(Blend One One, ZWrite Off). 알파 0의 곱셈 항이 없으므로 어두운 곳은 그대로 두고
//    빛무늬만 얹는다 - 기존 지형/바위/산호 머티리얼은 한 줄도 바뀌지 않는다.
//  * ZTest Always + 정점에서 클립 좌표 직접 출력(오브젝트 변환 무시) = 화면 전체 쿼드.
//    깊이 비교는 프래그먼트가 직접 읽은 씬 깊이로 하므로 하드웨어 ZTest는 쓸 일이 없다.
//  * Queue "Transparent"(3000) - 바다 수면(MGOcean, 2999)보다 나중에 그린다. 수면은 불투명하게 덮으므로
//    먼저 그리면 번진 햇빛이 수평선 아래에만 남아 물속 배경에 가로 경계선이 생긴다.
//    입자보다는 먼저 그려지게 C#이 쿼드를 카메라에서 멀리 둔다(같은 큐는 먼 것부터 그린다).
//  * 애니메이션: 카우스틱 텍스처 한 장을 배율·속도·방향이 다르게 두 번 흘려 min()으로 합친다.
//    프레임 시퀀스(수십 MB)를 만들지 않고도 계속 변형되는 그물망이 나오는 표준 트릭이다.
//    [개정] min은 선이 뚝뚝 끊겨 바닥이 갈라진 금처럼 보였다. 지금은 기하평균에 밝은 쪽을 조금 더한다.
//  * 시간은 셰이더 내장 _Time이 아니라 C#(UnderwaterVisuals)이 매 프레임 넣는 _MG_CausticsTime.
//    Time.timeScale = 0에서 멈추는 프로젝트 관례(MGOcean _MG_WaveTime과 동일).
//  * 수심 감쇠: 빛무늬가 닿은 **지면의 수심**으로 감쇠한다(카메라 수심이 아니다) - 얕은 모래는
//    밝고 깊은 골은 어둡다. 해수면 위 지면(수심 < 0)은 완전히 0이라 물 밖으로 새지 않는다.
//    카메라가 물 밖일 때는 C#이 렌더러 자체를 끄므로 이중으로 막힌다.
//  * CBUFFER(UnityPerMaterial)에 Properties 스칼라/색 전부 - SRP Batcher 호환(MGOcean과 동일).
//  * ShadowCaster/DepthOnly 패스 없음 - 가산 오버레이가 그림자를 드리울 이유가 없다.
Shader "MG/Caustics"
{
    Properties
    {
        [MainTexture] _CausticsMap("카우스틱 그물망 텍스처(caustics.png, 무이음)", 2D) = "black" {}
        _CausticsColor("빛무늬 색(수중이라 청록 기조)", Color) = (0.70, 0.92, 0.78, 1)
        _Intensity("가산 세기", Range(0.0, 3.0)) = 0.42
        _TileSize("월드 타일 크기(m, 텍스처 1장이 덮는 폭)", Float) = 3.6
        _ScrollSpeed("흐름 속도 배율(1 = 기본)", Range(0.0, 3.0)) = 1.0
        _SeaLevel("해수면 y(C#이 WorldMapManager.seaLevel을 넣는다)", Float) = 0.0
        _FadeDepth("빛무늬가 사라지는 지면 수심(m)", Float) = 26.0
        _MaxDistance("카우스틱을 그리는 최대 거리(m)", Float) = 45.0
        _SunFactor("햇빛 계수(C#이 낮=1, 밤=0으로 넣는다)", Range(0.0, 1.0)) = 1.0
        _ScatterColor("물에 번진 햇빛 색(위쪽일수록 밝다)", Color) = (0.16, 0.42, 0.44, 1)
        _ScatterAmount("물에 번진 햇빛 세기", Range(0.0, 1.0)) = 0.5
        _EyeUnder("보이는 수면에서 눈까지의 깊이(m, C#이 넣는다)", Float) = 1.0
        _MG_SunDir("햇빛 진행 방향(C#이 넣는다)", Vector) = (0, -1, 0, 0)
        _MG_CausticsTime("카우스틱 시간(C#이 매 프레임 Time.time을 넣는다)", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            // 바다 수면(2999) 다음. 이유는 머리말 참고.
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CausticsOverlay"
            Tags { "LightMode" = "UniversalForward" }

            // 가산 합성 - 어두운 곳은 그대로 두고 빛만 더한다.
            Blend One One
            ZWrite Off
            // 화면 전체 쿼드라 하드웨어 깊이 비교는 무의미하다(직접 읽은 씬 깊이로 판단한다).
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // 씬 깊이(_CameraDepthTexture) 샘플러 - MGOcean v3가 쓰는 것과 같은 include다.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            // SRP Batcher 호환: Properties의 스칼라/색은 전부 UnityPerMaterial 안에 둔다
            // (텍스처 오브젝트 자체는 CBUFFER 밖이 규칙이다).
            CBUFFER_START(UnityPerMaterial)
                float4 _CausticsMap_ST;
                half4 _CausticsColor;
                half _Intensity;
                float _TileSize;
                half _ScrollSpeed;
                float _SeaLevel;
                float _FadeDepth;
                float _MaxDistance;
                half _SunFactor;
                half4 _ScatterColor;
                half _ScatterAmount;
                float4 _MG_SunDir;
                float _EyeUnder;
                float _MG_CausticsTime;
            CBUFFER_END

            TEXTURE2D(_CausticsMap);
            SAMPLER(sampler_CausticsMap);

            // 두 겹의 흐름: 배율(1.0 / 0.68)과 방향/속도가 서로 소인수가 아니게 어긋나 있어
            // 겹친 무늬가 눈에 띄는 주기로 되풀이되지 않는다.
            #define MG_CAU_SCALE2 0.73
            #define MG_CAU_DRIFT1 float2( 0.031, 0.019)
            #define MG_CAU_DRIFT2 float2(-0.017, 0.027)

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            // 오브젝트 변환을 **의도적으로 무시**하고 클립 좌표를 직접 낸다. 쿼드 메시의 로컬
            // 좌표가 [-0.5, 0.5]²라 ×2가 곧 NDC [-1,1]² - 카메라 FOV/자세와 무관하게 언제나
            // 화면을 정확히 덮는다(프러스텀 컬링은 C#이 메시 바운즈를 크게 잡아 막는다).
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = float4(IN.positionOS.xy * 2.0, UNITY_NEAR_CLIP_VALUE, 1.0);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // 화면 UV: SV_POSITION의 픽셀 좌표를 화면 크기로 나눈다(MGOcean과 같은 방식).
                float2 screenUV = IN.positionCS.xy / _ScaledScreenParams.xy;

                float rawDepth = SampleSceneDepth(screenUV);
                float eyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);

                // 게이트 1: 근평면 코앞(깊이 텍스처가 꺼져 기본값이 잡힌 경우 포함)과 원거리는 버린다.
                // **조기 return이 아니라 곱셈 게이트**인 이유: 아래에서 ddx/ddy를 쓰는데, 화면
                // 2x2 쿼드 안에서 일부 픽셀만 먼저 빠져나가면 남은 픽셀의 미분이 정의되지 않는다
                // (HLSL 규칙). 전 픽셀이 같은 경로를 돌게 두고 마지막에 0을 곱한다.
                float validGate = step(0.5, eyeDepth) * step(eyeDepth, _MaxDistance);

                // 씬 깊이 → 월드 위치 재투영. URP 표준 경로(코어 Common.hlsl)이고,
                // screenUV와 rawDepth가 같은 규약이라 플랫폼별 Y 뒤집힘이 서로 상쇄된다.
                // 카메라를 원점으로 둔 좌표를 먼저 구한다. 이 세계는 원점에서 20km 떨어진 곳까지 쓰는데, 거기서 월드 좌표의
                // 눈금은 2mm라 코앞에서 옆 점과의 간격(2~3mm)과 비슷하다. 월드 좌표로 기울기를 구하면 점마다 0이 섞여
                // 빛무늬에 검은 점이 모래알처럼 박힌다(0.7.02의 157, 159번). 미분은 모두 fromEye로 한다.
                float3 fromEye = ComputeViewSpacePosition(screenUV, rawDepth, UNITY_MATRIX_I_P);
                fromEye = mul((float3x3)UNITY_MATRIX_I_V, float3(fromEye.xy, -fromEye.z)); // 이 함수는 앞쪽을 +z로 돌려준다
                fromEye = clamp(fromEye, -100000.0, 100000.0);
                float3 positionWS = _WorldSpaceCameraPos + fromEye;
                // NaN/inf 소독: 깊이 텍스처가 없거나 원평면 픽셀이면 재투영이 발산할 수 있고,
                // 그 좌표로 만든 UV/미분은 NaN이 되어 가산 합성에서 흰 점으로 남는다.
                // clamp(=min(max(...)))는 대부분의 GPU에서 NaN을 두 번째 피연산자로 씻어 낸다.
                positionWS = clamp(positionWS, -100000.0, 100000.0);

                // 게이트 2: 빛무늬가 닿은 지면의 수심. 해수면 위 지면에는 절대 그리지 않는다.
                float groundDepth = _SeaLevel - positionWS.y;
                validGate *= step(0.0001, groundDepth);

                // 수심 감쇠 - 얕을수록 밝다. 제곱으로 떨어뜨려 얕은 구간을 넓게 남긴다.
                float depthFade = saturate(1.0 - groundDepth / max(_FadeDepth, 0.001));
                depthFade *= depthFade;

                // ---- 그물망: 같은 텍스처를 배율/방향이 다르게 두 번 흘려 합친다. ----
                // 좌표를 물결로 휘어 다각형 그물의 곧은 변을 없애고, 둘째 겹은 약 37도 돌려 격자가 겹치지 않게 한다.
                float t = _MG_CausticsTime * _ScrollSpeed;
                float invTile = 1.0 / max(_TileSize, 0.001);
                float2 p = positionWS.xz;
                p += float2(0.16 * sin(p.y * 1.9 + t * 0.9) + 0.05 * sin(p.y * 4.3 - p.x * 2.1 + t * 1.3),
                            0.16 * sin(p.x * 1.7 - t * 0.8) + 0.05 * sin(p.x * 4.7 + p.y * 1.6 + t * 1.1));
                float2 q = float2(0.796 * p.x - 0.605 * p.y, 0.605 * p.x + 0.796 * p.y);
                float2 uv1 = p * invTile + MG_CAU_DRIFT1 * t;
                float2 uv2 = q * (invTile * MG_CAU_SCALE2) + MG_CAU_DRIFT2 * t;
                // 밉을 2 이상으로 묶어 선을 물결 폭만큼 부드럽게 한다(512px 텍스처 기준).
                float texels = max(length(ddx(fromEye)), length(ddy(fromEye))) * invTile * 512.0;
                // 깊을수록 물결이 만든 초점이 풀려 무늬가 흐려진다.
                float lod = clamp(log2(max(texels, 1e-4)), 2.0 + saturate(groundDepth / 14.0) * 1.8, 8.0);
                half c1 = SAMPLE_TEXTURE2D_LOD(_CausticsMap, sampler_CausticsMap, uv1, lod).g;
                half c2 = SAMPLE_TEXTURE2D_LOD(_CausticsMap, sampler_CausticsMap, uv2, lod).g;
                // sRGB로 읽혀 선이 가늘어진 것을 되돌린 뒤 합친다.
                c1 = pow(max(c1, 1e-5), 0.4545);
                c2 = pow(max(c2, 1e-5), 0.4545);
                half web = saturate((sqrt(c1 * c2) + 0.35 * max(c1, c2)) * 1.15);
                web *= sqrt(web); // 어두운 쪽을 눌러 바닥 전체가 뿌옇게 밝아지지 않게 한다
                // 온 바닥에 같은 그물이 깔리지 않게, 물결이 모이는 자리와 비는 자리를 천천히 옮긴다.
                float gather = sin(p.x * 0.43 + p.y * 0.21 + t * 0.35) + sin(p.y * 0.37 - p.x * 0.29 - t * 0.27)
                    + 0.6 * sin(p.x * 0.91 - p.y * 0.77 + t * 0.5);
                web *= 0.30 + 0.70 * smoothstep(-1.3, 1.5, gather);

                // ---- 표면 기울기: 화면 미분으로 월드 노멀을 복원해 수직 벽을 죽인다. ----
                // 카우스틱은 위에서 내려오는 빛이라 수평면에 가장 진하고 절벽 면에는 거의 없다.
                // cross의 부호는 플랫폼 Y 방향에 따라 뒤집힐 수 있으므로, 보이는 면은 늘 카메라를 향한다는
                // 점으로 방향을 정한다. 그러면 천장과 안쪽으로 기운 동굴 벽(노멀이 아래쪽)은 0이 된다.
                float3 ddxWS = ddx(fromEye);
                float3 ddyWS = ddy(fromEye);
                float3 faceCross = cross(ddyWS, ddxWS);
                faceCross *= dot(faceCross, -fromEye) < 0.0 ? -1.0 : 1.0;
                float crossLen = length(faceCross);
                // 퇴화(두 미분이 평행 → 외적 0)면 normalize가 NaN이 된다. 가산 합성에서 NaN 한 픽셀은
                // 흰 점으로 남으므로 길이를 직접 검사해 0으로 떨어뜨린다.
                half flatness = crossLen > 1e-8 ? (half)saturate(faceCross.y / crossLen) : (half)0.0;
                // 가파른 면은 깊이 미분의 오차가 점무늬로 보이므로 약 63도에서 완전히 끄고 37도부터 온전히 켠다.
                flatness = smoothstep(0.45, 0.80, flatness);

                // ---- 실루엣 보호: 깊이가 급변하는 픽셀(물체 가장자리)은 미분이 폭발해
                //      노멀/월드 위치가 무의미해진다. 미분 크기가 거리 대비 과하면 통째로 끈다. ----
                float derivMag = length(ddxWS) + length(ddyWS);
                half edgeFade = (half)saturate(1.0 - derivMag / (eyeDepth * 0.05 + 0.05));

                // 거리 페이드: 먼 곳의 가산 빛이 수중 안개를 뚫고 빛나 보이는 것을 막는다.
                half distFade = (half)smoothstep(_MaxDistance, _MaxDistance * 0.35, eyeDepth);

                half strength = web * _Intensity * (half)depthFade * flatness * edgeFade * distFade
                    * _SunFactor * (half)validGate;
                half3 color = _CausticsColor.rgb * strength;

                // ---- 물에 번진 햇빛: 위를 볼수록 밝고 아래로 갈수록 가라앉아, 물이 한 가지 색으로 칠한 벽처럼 보이지 않는다.
                // 눈에서 물체(위쪽은 수면)까지 지나온 물의 길이만큼 쌓인다. 세기는 눈의 수심에 따라 줄어든다.
                float3 ray = fromEye;
                float3 dir = ray / max(length(ray), 0.001);
                float eyeUnder = max(0.02, _EyeUnder); // 물결까지 넣은 눈의 수심
                float seen = length(ray);
                // 올려다본 시선은 수면에서 꺾인다. 낮은 각은 전반사라 수면에 비친 물속이 이어지므로 그 뒤의 길이도 센다.
                // 빼먹으면 수면 바로 아래에서 수평선 위쪽만 어두워져 가로 경계선이 생긴다.
                float toSurface = dir.y > 1e-4 ? min(eyeUnder / dir.y, 60.0) : 60.0;
                float first = min(seen, toSurface);
                half mirrored = (half)(step(toSurface, seen) * (1.0 - smoothstep(0.60, 0.70, dir.y)));
                half glow = (half)pow(saturate(dir.y * 0.5 + 0.5), 2.5);
                half glowBelow = (half)pow(saturate(0.5 - dir.y * 0.5), 2.5);
                // 해 쪽으로는 한 번 더 밝다. 물에 들어온 빛은 꺾여 서므로 해보다 높은 곳이 밝다.
                float3 toSun = normalize(float3(-_MG_SunDir.x * 0.75, max(0.66, -_MG_SunDir.y), -_MG_SunDir.z * 0.75));
                half beam = (half)pow(saturate(dot(dir, toSun)), 6.0);
                half beamBelow = (half)pow(saturate(dot(float3(dir.x, -dir.y, dir.z), toSun)), 6.0);
                half near01 = (half)(1.0 - exp(-first * 0.075));
                half full01 = (half)(1.0 - exp(-60.0 * 0.075));
                half scatter = (half)exp(-eyeUnder * 0.055)
                    * (near01 * (glow + 0.8 * beam) + mirrored * max(full01 - near01, 0.0) * (glowBelow + 0.8 * beamBelow));
                color += _ScatterColor.rgb * (scatter * _ScatterAmount * _SunFactor);

                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback "Universal Render Pipeline/Lit"
}
