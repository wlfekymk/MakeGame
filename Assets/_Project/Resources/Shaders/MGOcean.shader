// MGOcean - 바다 평면 전용 커스텀 URP 셰이더.
//
// WorldMapManager.CreateOceanMaterial()이 Resources.Load<Shader>("Shaders/MGOcean")로 로드해
// 사용하고, 로드가 실패하면 기존 URP Lit 경로로 폴백한다(게임은 이 셰이더 없이도 돌아가야 한다).
//
// 설계 계약(WorldMapManager 쪽 주석과 맞물린다):
//  * [v3 개정] 반투명(Transparent) 전환 - "물속이 보이는 바다" 사용자 요청.
//    예전 계약은 "불투명 유지 + _CameraDepthTexture 금지"였다. 두 금지를 **의도적으로 해제**한다:
//      - Opaque 유지의 근거였던 ShorelineBand(해수면 +0.05m 반투명 띠)와의 정렬 문제는,
//        이 셰이더가 살아 있는 동안 WorldMapManager가 띠 생성 자체를 건너뛰는 것으로 해소했다
//        (깊이 기반 해안 거품이 띠의 역할을 대체한다. 셰이더 폴백 시에는 띠가 그대로 생긴다).
//      - _CameraDepthTexture 금지의 근거였던 "파이프라인 에셋에서 꺼져 있을 수 있다"는
//        URP 에셋 실측(m_RequireDepthTexture: 1, Opaque Texture도 켜짐)으로 해제됐다.
//        SampleSceneDepth(DeclareDepthTexture.hlsl)로 씬 깊이를 읽어 물 기둥 깊이
//        (씬 아이 깊이 - 수면 아이 깊이)를 구하고, 깊이 흡수색/알파/해안 거품에 쓴다.
//        만약 에셋 설정이 다시 꺼지면 깊이 텍스처가 기본값으로 잡혀 거품/깊이색이 사라질 뿐
//        렌더 자체는 망가지지 않는다(우아한 열화).
//  * [v3] 반투명 전환의 알려진 부작용(의도된 트레이드오프, WorldMapManager 쪽 주석과 동일):
//      - Transparent 큐는 URP Forward에서 메인 라이트 그림자를 받지 않는다. 이 셰이더는 원래
//        그림자 수신을 넣지 않았으므로(아래 라이팅 주석) 실질 변화 없음.
//      - 반투명끼리는 소트 순서 문제가 생길 수 있으나, 바다는 월드에 평면 1장뿐이라 실질 무해.
//      - 뎁스 프리패스에 끼지 않아 _CameraDepthTexture에는 수면이 없다(수중 지형이 그대로 보임 - 의도).
//  * Cull Off - 잠수 중 아래에서 올려다볼 때 수면 뒷면이 보여야 한다. 뒷면 렌더 시에는
//    SV_IsFrontFace로 노멀을 뒤집고, 깊이차가 음수가 될 수 있으므로 클램프한다(아티팩트 방지).
//  * [파도 v4 - OceanWaves.cs 단일 소스] 파도 파라미터(진폭·파수·각속도·방향)는 더 이상 이 파일에
//    상수로 박혀 있지 않다. C#의 MakeGame.Systems.OceanWaves가 Shader.SetGlobalVector로 밀어주는
//    전역 6개(_MG_WaveAmp / _MG_WaveK / _MG_WavePhase / _MG_WaveDirX / _MG_WaveDirZ / _MG_SeaState)를
//    읽는다. 같은 수를 C#도 읽어 부력·뗏목 흔들림·수영 수면 판정을 계산하므로, 파라미터를 한 곳
//    (OceanWaves의 상수 표)만 고치면 물리와 시각이 함께 움직인다.
//    ※ 이 전역들은 반드시 Properties 블록 **밖**·UnityPerMaterial CBUFFER **밖**에 선언한다.
//      Properties에 넣으면 머티리얼 프로퍼티가 되어 전역 설정이 무시되고(머티리얼 값이 이긴다),
//      CBUFFER 안에 넣으면 SRP Batcher 레이아웃과 충돌한다.
//    ※ 드라이버(OceanWaves)가 없으면 전역이 0이라 바다가 평평하게 보인다(우아한 열화). 런타임에는
//      SubsystemRegistration 시점에 기본값이 즉시 밀리므로 실제로 0인 프레임은 없다. 에디터
//      씬 뷰(비플레이)에서만 평평하게 보인다.
//  * [파도 v6] **수면이 실제로 오르내린다.** 예전에는 바다 격자 한 칸이 625m라 정점에 파도를 실을 수
//    없었고, 그래서 뗏목은 출렁이는데 수면은 평평했다. 이제 WorldMapManager가 카메라를 따라다니는
//    방사형 격자(GetOceanRadialMesh, 발밑 0.6m 간격)를 쓰므로 정점이 OceanWaves와 같은 파고를
//    그대로 탄다. 두 가지로 감쇠한다:
//      - 섬 근처(_MG_OceanIslands): 물가와 쇄파 리본은 y = 0 평면이 전제라 파고를 0으로 눕힌다.
//        감쇠식은 OceanWaves.VisualWaveMask와 **같은 식**이다. 한쪽만 고치면 수중 판정이 어긋난다.
//      - 원거리(180~420m): 격자 간격이 파장을 못 따라가는 곳에서는 노멀만 남긴다.
//  * [파도 v6] ZWrite On - 수면이 오르내리면 마루가 뒤의 수면을 가려야 한다. 불투명 패스가 끝난 뒤에
//    쓰므로 _CameraDepthTexture(물 기둥 계산)에는 영향이 없다. Offset 1,1은 물가에서 같은 평면에
//    놓이는 쇄파 리본(MGShoreBreak)이 수면에 잘리지 않게 하는 여유다.
//  * [물 v6] 잔물결은 water_n 텍스처 4겹이다(사인 2겹은 줄무늬로 보였다). 텍스처가 없으면
//    _WaterNormalOn = 0이라 예전 사인 잔물결로 돌아간다.
//  * [난바다 물결] 수면은 세 층이다. 너울(정점이 움직이는 큰 파도 네 개), 중간 물결(water_swell 두 겹, 마루가 옆으로
//    긴 파장 4~20m), 잔물결(water_n 두 겹). 중간 물결의 높이가 골을 어둡게, 등성이를 밝게 하고 잔물결의 세기도 정한다.
//    water_swell이 없으면 _WaterSwellOn = 0이라 water_n을 크게 늘인 두 겹이 대신한다. 읽는 횟수는 어느 쪽이든 네 번이다.
//  * 파도 시간은 셰이더 내장 _Time이 아니라 C#(Update)이 매 프레임 넣는 _MG_WaveTime을 쓴다.
//    Time.time은 Time.timeScale = 0에서 멈추므로 타이틀 화면에서 바다가 정지하는 기존 동작이
//    그대로 유지된다(UV 스크롤도 같은 이유로 C#에서 멈춘다).
//  * [비 파문 - RainWetness.cs가 단일 소스] 비가 올 때 수면에 빗방울 파문 노멀을 더한다.
//    읽는 전역은 _MG_RainIntensity(비 세기 0~1) / _MG_RainTime(파문 시계 s) / _MG_RippleParams
//    (x 타일링 1/m · y 속도 회/s · z sRGB 보정 스위치 · w 세기 배율) / _MG_RippleMap(파문 텍스처)이다.
//    ※ MGShoreline(모래 캡)이 읽는 것과 **같은 전역·같은 텍스처**다. 두 셰이더가 같은 수를 보므로
//      물가를 사이에 두고 모래 위 파문과 수면 파문의 위상/속도가 어긋나지 않는다.
//    ※ 이 전역들도 Properties 블록 **밖**·CBUFFER **밖**이다(위 파도 v4와 같은 규약).
//    합성 규칙(기존 계산과 싸우지 않게 하는 것이 요점):
//      - 파문은 **slope에 더하기만** 한다. 큰 파도 기울기(waveSlope)와 잔물결(MGRippleSlope)이
//        이미 쌓아 둔 같은 단위(dH/dx, dH/dz)의 양이고, 최종 노멀은 한 번만 normalize된다.
//      - 화이트캡 판정은 예전 그대로 **waveSlope만** 본다(파문을 넣으면 비 오는 날 바다가 통째로
//        하얘진다 - 잔물결을 뺀 것과 같은 이유다). 깊이 거품·투명도 계산도 한 글자도 건드리지 않는다.
//      - 거칠기에 반비례시킨다(1 - 0.75·seaRough). 잔잔한 수면에서는 파문이 또렷하고, 파도가 거칠면
//        1m 넘는 파고에 묻히는 것이 자연스럽다. 폭풍(거칠기 1)에서도 25%는 남겨 완전히 사라지지는 않는다.
//      - 앞면 전용(frontGate) + 거리 감쇠(90m). 파문은 파장 수십 cm라 원거리에서는 알리아싱만 남는다.
//    텍스처가 없으면(RainWetness가 검은 텍스처를 바인딩) A = 0 → 진폭 0 → 파문만 조용히 빠진다.
//  * [물 v6] _BaseMap(water.png)은 더 이상 읽지 않는다. C#이 URP Lit 폴백과 같은 코드로
//    mainTexture를 넣으므로 프로퍼티만 남겨 둔다. 텍스처 읽기 예산: 예전보다 +4회 이내(PM 한도).
Shader "MG/Ocean"
{
    Properties
    {
        [MainTexture] _BaseMap("수면 그레인 텍스처(water.png)", 2D) = "white" {}
        [MainColor] _BaseColor("전체 틴트(호환용, 기본 흰색)", Color) = (1, 1, 1, 1)
        // 기존 바다색 (0.1, 0.35, 0.55) 근처에서 갈라놓은 두 색. 프레넬로 블렌드한다.
        _DeepColor("깊은 바다색(수평선 쪽)", Color) = (0.05, 0.24, 0.48, 1)
        _ShallowColor("얕은 바다색(내려다볼 때, 청록)", Color) = (0.13, 0.46, 0.57, 1)
        // [v3] 깊이 흡수: 물 기둥이 _DepthFadeDeep보다 깊으면 이 색으로 수렴한다(사실상 불투명).
        _AbyssColor("아주 깊은 물 흡수색(짙은 파랑)", Color) = (0.02, 0.11, 0.30, 1)
        _FoamColor("해안 거품색", Color) = (0.92, 0.96, 0.97, 1)
        _DepthFadeShallow("흡수 시작 깊이(m, 이보다 얕으면 청록)", Float) = 2.0
        _WaterNormalMap("잔물결(RG 기울기 / B 높이 / A 마루)", 2D) = "bump" {}
        _WaterNormalOn("잔물결 텍스처가 있는가(C#이 1을 넣는다)", Range(0.0, 1.0)) = 0.0
        _WaterSwellMap("난바다 중간 물결(water_swell: RG 기울기 / B 높이 / A 마루)", 2D) = "gray" {}
        _WaterSwellOn("중간 물결 텍스처가 있는가(C#이 1을 넣는다)", Range(0.0, 1.0)) = 0.0
        _FoamMap("거품(shore_foam: R 마스크 / G 디졸브 / B 디테일 / A 덩어리)", 2D) = "black" {}
        _ShoreFoamMap("물가 거품(shore_lace: R 두께 순위). MGShoreline과 같은 그림", 2D) = "black" {}
        _Absorption("빛 흡수율(1/m, RGB). 붉은빛이 먼저 사라져 청록이 된다", Vector) = (0.42, 0.10, 0.075, 0)
        _Turbidity("물의 탁함(1/m). 클수록 바닥이 빨리 가려진다", Range(0.02, 1.0)) = 0.16
        _DepthFadeDeep("흡수 완료 깊이(m, 이보다 깊으면 짙은 파랑/불투명)", Float) = 12.0
        _FoamDepth("해안 거품 최대 깊이(m)", Float) = 0.7
        _FresnelPower("프레넬 지수(클수록 깊은색이 수평선에 몰린다)", Range(0.5, 8.0)) = 3.0
        _Smoothness("스페큘러 매끄러움", Range(0.0, 1.0)) = 0.85
        _SpecularStrength("스페큘러 세기", Range(0.0, 4.0)) = 2.0
        _RefractionStrength("굴절 세기(얕은 물이 일렁이는 정도). 0이면 끈다", Range(0.0, 1.0)) = 0.55
        // 실제 물의 프레넬(F0 = 0.02, 5제곱)을 쓰므로 1에 가까운 값이 자연스럽다.
        _SkyReflection("하늘 반사 세기(프레넬에 곱해진다). 0이면 끈다", Range(0.0, 1.0)) = 0.85
        _CrestColor("파도 마루 투과광 색(역광에서 물이 비쳐 보이는 색)", Color) = (0.35, 0.78, 0.72, 1)
        _CrestGlow("파도 마루 투과광 세기(0이면 끈다)", Range(0.0, 3.0)) = 1.15
        _WaveAmplitude("큰 파도 노멀 세기 배율(1 = OceanWaves가 밀어준 진폭 그대로)", Range(0.0, 2.0)) = 1.0
        _RippleStrength("잔물결 노멀 퍼터베이션 세기", Range(0.0, 2.0)) = 1.0
        _MG_WaveTime("파도 시간(C#이 매 프레임 Time.time을 넣는다)", Float) = 0.0
        // 세기 근거(rain_ripple.png 실측): 파문 함수의 출력 |n|은 평균 0.028 · p99 0.40 · 최대 0.89이다.
        // 0.45를 곱하면 기울기가 p99 0.18 / 최대 0.40이 되어, 큰 파도 기울기(최대 0.15)와 잔물결
        // (최대 0.36)에 **묻히지 않으면서 압도하지도 않는** 크기가 된다. 런타임 튜닝 손잡이는
        // RainWetness.rippleStrength(전역 _MG_RippleParams.w)이고 이 값과 곱해진다.
        _RainRippleStrength("빗방울 파문 노멀 세기(수면)", Range(0.0, 2.0)) = 0.45
        _RainRippleFadeDistance("파문이 사라지는 카메라 거리(m)", Float) = 90.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            // 카메라를 따라다녀 정렬 거리가 늘 짧다. 같은 큐면 비·연기·불꽃보다 나중에 그려져 덮어 버린다.
            "Queue" = "Transparent-1"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // 반투명 바다: 알파 블렌드, 깊이는 쓴다(헤더 [파도 v6]. 수중 지형은 불투명 텍스처로 비친다),
            // 양면 렌더(잠수 중 아래에서 수면 뒷면이 보여야 한다).
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            Offset 1, 1
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            // 구름 그림자(SkySystem이 태양광 쿠키로 깐다)를 수면도 받는다.
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            // [v3] 씬 깊이(_CameraDepthTexture) 샘플러. URP 에셋에서 Depth Texture가 켜져 있음을
            // 실측으로 확인하고 도입했다(헤더의 계약 개정 주석 참고).
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            // [실사감 D1] 굴절용 불투명 텍스처. URP 에셋의 Opaque Texture가 켜져 있어야 한다
            // (PC_RPAsset은 켜져 있다. Mobile_RPAsset은 꺼져 있으므로 그 파이프라인에서는
            //  굴절이 의미 없는 값을 읽는다 - 그쪽으로 빌드하게 되면 _RefractionStrength를 0으로 둘 것).
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            // SRP Batcher 호환: Properties의 스칼라/색은 전부 UnityPerMaterial 안에 둔다.
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _DeepColor;
                half4 _ShallowColor;
                half4 _AbyssColor;
                half4 _FoamColor;
                float _DepthFadeShallow;
                float _DepthFadeDeep;
                float _FoamDepth;
                half _FresnelPower;
                half _Smoothness;
                half _SpecularStrength;
                half _RefractionStrength;
                half _SkyReflection;
                half4 _CrestColor;
                half _CrestGlow;
                half _WaveAmplitude;
                half _RippleStrength;
                float _MG_WaveTime;
                half _RainRippleStrength;
                float _RainRippleFadeDistance;
                float4 _Absorption;
                float _Turbidity;
                half _WaterNormalOn;
                half _WaterSwellOn;
            CBUFFER_END

            TEXTURE2D(_WaterNormalMap);
            SAMPLER(sampler_WaterNormalMap);
            TEXTURE2D(_WaterSwellMap); // 샘플러는 위의 것을 함께 쓴다(반복, 밉, 이방성이 같다)
            TEXTURE2D(_ShoreFoamMap); SAMPLER(sampler_ShoreFoamMap);
            TEXTURE2D(_FoamMap);
            SAMPLER(sampler_FoamMap);

            // [파도 v6] 카메라 근처 섬(OceanWaves.cs가 민다). xy = 중심 XZ, z = 지형 반지름, w = 유효 1/0.
            // 여덟 칸을 매번 전부 채운다. 전역이라 CBUFFER 밖이다.
            #define MG_OCEAN_ISLANDS 8
            float4 _MG_OceanIslands[MG_OCEAN_ISLANDS];

            // ---- [파도 v4] OceanWaves.cs가 Shader.SetGlobalVector로 밀어주는 파도 파라미터 ----
            // 성분 4개가 각 float4의 x/y/z/w 채널에 하나씩 들어간다(C# 쪽 Vector4 채널 매핑과 동일).
            // CBUFFER(UnityPerMaterial) 밖 = 전역 상수 버퍼. SRP Batcher는 머티리얼 프로퍼티만
            // UnityPerMaterial에 있으면 되므로 이 선언은 배칭을 깨지 않는다.
            float4 _MG_WaveAmp;     // A_i (m)
            float4 _MG_WaveK;       // k_i = 2π / 파장 (rad/m)
            float4 _MG_WavePhase;   // 누적 위상 ∫ω_i dt (rad). ω × 시간으로 구하면 비가 올 때 파도가 질주한다
            float4 _MG_WaveDirX;    // D_i.x (단위벡터)
            float4 _MG_WaveDirZ;    // D_i.z (단위벡터)
            float4 _MG_SeaState;    // x = 바다 거칠기 0~1, y = 평균 해수면 y(m)

            // ---- [깊은 그림자] DeepEncounter.cs가 미는 전역. 난바다에서 배 밑을 지나는 거대한 그림자 ----
            float4 _MG_DeepShadow;    // xy = 중심 XZ, z = 몸길이의 절반(m), w = 짙기 0~1(0이면 아래 분기가 빠진다)
            float4 _MG_DeepShadowDir; // xy = 머리 방향 XZ, z = 꼬리 젓기 -1~1, w = 밤 0~1
            float4 _MG_TrenchSpots[3]; // DeepTrench.cs가 민다. xy = 해구 중심 XZ, z = 반지름(m), w = 있으면 1

            // ---- [비 파문] RainWetness.cs가 미는 전역(위 헤더의 계약) ----
            float _MG_MoonGlint;      // 밤에 달빛 길을 더 밝히는 배수(낮에는 0). DayNightCycle이 넣는다
            float _MG_RainIntensity;  // 비 세기 0~1(0이면 아래 분기가 통째로 빠진다)
            float _MG_RainTime;       // 파문 시계(초). timeScale = 0에서 멈춘다(타이틀 정지 계약)
            float4 _MG_RippleParams;  // x 타일링(1/m) · y 속도(회/s) · z sRGB 보정 · w 세기 배율

            // 전역 텍스처. RainWetness가 부트스트랩에서 반드시 무언가를 바인딩한다(실패 시 검정).
            TEXTURE2D(_MG_RippleMap);
            SAMPLER(sampler_MG_RippleMap);

            // 뒷면(수중) 물 색 비율: 올려다볼 때 0.30(하늘이 밝게 든다) → 스치는 각 0.80(수평선은
            // 하늘 반사처럼 사실상 불투명). 프레넬 색 블렌드와 같은 항(fresnel)을 재사용한다.
            #define MG_ALPHA_DOWN  0.30
            #define MG_ALPHA_GRAZE 0.80

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                float  waveMask   : TEXCOORD3; // 섬 근처에서 0으로 눕는 파고 배율
            };

            // ---- [파도 v4] Gerstner 성분 4개 합성(수평 압축항 Q = 0 → 방향성 정현파 합) ----
            // 파라미터는 전부 전역이다. C#(OceanWaves.SampleWaveOffset / SampleSlope)이 아래 두 식을
            // **문자 그대로 같은 형태로** 구현하고, 같은 전역값을 쓰므로 두 쪽 결과가 일치한다.
            //   h(p,t)  = Σ A_i · sin( k_i · dot(D_i, p) + φ_i )
            //   ∂h/∂p   = Σ D_i · (A_i · k_i) · cos( k_i · dot(D_i, p) + φ_i ),  φ_i = ∫ω_i dt
            // Q를 0으로 둔 이유: Q > 0이면 C#은 높이를 역산하는 반복이 필요하고, 픽셀 셰이딩과
            // 위상도 어긋난다.

            // 성분 i의 위상 θ_i = k_i·dot(D_i, p) + φ_i 를 4개 한꺼번에 구한다.
            float4 MGWavePhase(float2 p)
            {
                return _MG_WaveK * (_MG_WaveDirX * p.x + _MG_WaveDirZ * p.y) + _MG_WavePhase;
            }

            // 파고(평균 해수면 기준 편차, m). 정점 변위에 쓴다.
            float MGWaveHeight(float2 p)
            {
                return dot(_MG_WaveAmp, sin(MGWavePhase(p)));
            }

            // 파고 함수의 해석적 기울기(dH/dx, dH/dz). 프래그먼트에서 큰 파도의 노멀 성분으로 쓴다.
            float2 MGWaveSlope(float4 phase)
            {
                float4 c = _MG_WaveAmp * _MG_WaveK * cos(phase);
                return float2(dot(_MG_WaveDirX, c), dot(_MG_WaveDirZ, c));
            }

            // ---- 잔물결 노멀 퍼터베이션 2겹: 스크롤 방향/스케일/속도를 서로 다르게. ----
            // 텍스처 없이 해석적 사인 기울기로 만든다(파이프라인 에셋 의존 없음). 사인은 밉맵이 없어
            // 원거리에서 알리아싱 반짝임이 생기므로, 겹마다 카메라 거리 기반으로 세기를 감쇠시킨다.
            float2 MGRippleSlope(float2 p, float t, float viewDist)
            {
                // 1겹: 파장 ~2.9m, 근거리 디테일. 120m 근방에서 사라진다.
                float2 dir1 = float2(0.799, 0.602);
                float2 dir2 = float2(-0.242, 0.970);
                float fade1 = saturate(1.0 - viewDist / 120.0);
                float2 s = dir1 * (0.22 * fade1) * cos(dot(p, dir1) * 2.17 + t * 2.30);

                // 2겹: 파장 ~11.4m, 중거리 물비늘. 500m 근방에서 사라진다.
                float fade2 = saturate(1.0 - viewDist / 500.0);
                s += dir2 * (0.14 * fade2) * cos(dot(p, dir2) * 0.55 + t * 1.35);
                return s;
            }

            // [파도 v6] 섬 근처 파고 감쇠. OceanWaves.VisualWaveMask와 같은 식이어야 한다.
            float MGWaveMask(float2 p)
            {
                float m = 1.0;
                [unroll]
                for (int i = 0; i < MG_OCEAN_ISLANDS; i++)
                {
                    float r = max(_MG_OceanIslands[i].z, 1.0);
                    float k = smoothstep(1.02, 1.50, distance(p, _MG_OceanIslands[i].xy) / r);
                    m = min(m, lerp(1.0, k, _MG_OceanIslands[i].w));
                }
                return m;
            }

            // [물 v6] 잔물결 한 겹. 축을 angle만큼 돌려 읽고 기울기를 되돌린다(겹마다 각이 달라 반복이 안 읽힌다).
            // 반환 xy = 기울기(표준편차 단위), z = 마루 값. 원거리는 밉이 평균(0)으로 수렴시켜 알리아싱이 없다.
            float3 MGWaterLayer(float2 p, float tileMeters, float2 cs, float metersPerSecond, float t)
            {
                float2 q = float2(cs.x * p.x + cs.y * p.y, -cs.y * p.x + cs.x * p.y);
                q.x -= metersPerSecond * t;
                float4 c = SAMPLE_TEXTURE2D(_WaterNormalMap, sampler_WaterNormalMap, q / tileMeters);
                float2 n = (c.rg * 2.0 - 1.0) * 3.5;
                return float3(cs.x * n.x - cs.y * n.y, cs.y * n.x + cs.x * n.y, c.a);
            }

            // 중간 물결 한 겹. xy = 기울기(표준편차 단위), z = 높이(표준편차 단위, 평균 0), w = 부서질 만큼 뾰족한 마루.
            // cs는 나아가는 방향이다. 바람을 따라 돌리지 않는다. 원점을 축으로 돌면 먼 섬에서는 무늬가 미끄러진다.
            float4 MGSwellLayer(float2 p, float tileMeters, float2 cs, float metersPerSecond, float t)
            {
                float2 q = float2(cs.x * p.x + cs.y * p.y, -cs.y * p.x + cs.x * p.y);
                q.x -= metersPerSecond * t;
                float4 c = SAMPLE_TEXTURE2D(_WaterSwellMap, sampler_WaterNormalMap, q / tileMeters);
                float2 n = (c.rg * 2.0 - 1.0) * 3.5;
                return float4(cs.x * n.x - cs.y * n.y, cs.y * n.x + cs.x * n.y, c.b * 6.0 - 3.0, c.a);
            }

            // 한낮의 윤슬. 높은 해는 수면의 작은 거울 조각마다 따로 비쳐 점으로 흩어진다. 화소 크기를 따라가는 월드 격자
            // 두 단계를 섞어 칸마다 점을 하나 찍고 저마다의 박자로 켜고 끈다. chance는 점이 켜져 있을 몫이다.
            float MGSunSparkle(float2 p, float pixelMeters, float chance, float t)
            {
                float2 q = float2(0.914 * p.x + 0.407 * p.y, (0.914 * p.y - 0.407 * p.x) * 0.5); // 물결 마루를 따라 길쭉하다
                float level = log2(max(pixelMeters * 2.6, 0.015));
                float blend = frac(level);
                float total = 0.0;
                [unroll]
                for (int i = 0; i < 2; i++)
                {
                    float2 g = q / exp2(floor(level) + i);
                    float2 id = floor(g);
                    float3 h = frac(fmod(id, 1024.0).xyx * float3(0.1031, 0.1030, 0.0973) + 0.37 * (floor(level) + i)); // 씨앗은 격자 크기에 매인다
                    h += dot(h, h.yzx + 33.33);
                    float2 r = frac((h.xx + h.yz) * h.zy);
                    float spot = smoothstep(0.34, 0.08, length(g - id - (0.25 + 0.5 * r)));
                    float beat = abs(frac(r.x * 7.3 + r.y * 3.1 + t * (0.5 + 0.5 * r.y)) * 2.0 - 1.0);
                    total += (i == 0 ? 1.0 - blend : blend) * spot * (0.35 + 0.65 * r.y * r.y)
                        * smoothstep(0.92 - chance, 1.02 - chance, beat);
                }
                return total * smoothstep(0.0, 0.03, chance);
            }

            // [v3] 해안 거품 가장자리를 흔드는 잔물결 노이즈(-1~1 근방). 파장 서로 다른 사인 2겹의
            // 곱/합 - 등깊이선(등고선)이 그대로 드러나는 "자로 잰 라인"을 부수는 용도라 저렴해도 충분하다.
            float MGFoamNoise(float2 p, float t)
            {
                float n = sin(p.x * 1.71 + t * 1.90) * sin(p.y * 2.33 - t * 1.40);
                n += 0.6 * sin((p.x + p.y) * 3.07 + t * 2.60);
                return n * 0.625; // 대략 -1~1로 정규화.
            }

            // ---- [비 파문] 빗방울 파문의 기울기(dH/dx, dH/dz). MGShoreline과 **같은 식·같은 전역** ----
            // 텍스처 계약: RG = 접선공간 노멀 xy(0.5 = 평평) / B = 파문별 위상 오프셋 / A = 세기 마스크.
            // 수명 곡선 t(1-t)·4는 0에서 솟아 0.5에서 1이 되고 1에서 닫히는 포물선이라 frac이 감길 때
            // 튀지 않는다(C0 연속). 수면은 법선이 거의 +Y라 접선공간 xy를 그대로 XZ 기울기로 쓴다.
            //
            // [sRGB 방어] 데이터 텍스처라 Linear 임포트가 전제다. sRGB로 임포트되면 0.5가 0.214로
            // 읽혀 파문이 한쪽으로 기운 판이 되는데, .meta는 셰이더의 편집 범위 밖이다. RainWetness가
            // 런타임에 Texture.isDataSRGB를 조회해 _MG_RippleParams.z에 1을 넣으면 여기서
            // pow(c, 1/2.2)로 저장값을 되돌린다(0.214 → 0.496 ≈ 0.5). A 채널은 감마 변환 대상이 아니다.
            float2 MGRainRippleSlope(float2 p, float t)
            {
                float tiling = max(_MG_RippleParams.x, 0.001);
                float speed = _MG_RippleParams.y;
                float srgb = saturate(_MG_RippleParams.z);

                float4 r0 = SAMPLE_TEXTURE2D(_MG_RippleMap, sampler_MG_RippleMap, p * tiling);
                float3 c0 = lerp(r0.rgb, pow(saturate(r0.rgb), 1.0 / 2.2), srgb);
                float t0 = frac(t * speed + c0.b);
                float2 n = (c0.rg * 2.0 - 1.0) * (r0.a * t0 * (1.0 - t0) * 4.0);

                // 둘째 겹: 타일링을 0.47배로 어긋내 1024² 한 장의 반복 격자를 깬다.
                float4 r1 = SAMPLE_TEXTURE2D(_MG_RippleMap, sampler_MG_RippleMap,
                    p * (tiling * 0.47) + float2(0.37, -0.23));
                float3 c1 = lerp(r1.rgb, pow(saturate(r1.rgb), 1.0 / 2.2), srgb);
                float t1 = frac(t * speed * 0.83 + c1.b + 0.5);
                n += (c1.rg * 2.0 - 1.0) * (r1.a * t1 * (1.0 - t1) * 4.0);

                return n * (0.5 * max(_MG_RippleParams.w, 0.0));
            }

            // 씬 깊이(m). 해저 메시가 없는 먼바다는 far plane(1000m)으로 읽히는데, 그대로 쓰면 수평선 근처가
            // "얕은 물"로 계산되어 거품이 끼고 반사가 약해진다. 아무것도 없는 자리는 끝없이 깊은 것으로 본다.
            float MGSceneEyeDepth(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool isEmpty = raw < 1e-7;
                #else
                    bool isEmpty = raw > 0.9999999;
                #endif
                return isEmpty ? 1e6 : LinearEyeDepth(raw, _ZBufferParams);
            }

            // 깊은 그림자의 짙기(0~1). 몸통, 가슴지느러미, 꼬리지느러미를 물에 번진 윤곽으로 그린다.
            float MGDeepShadow(float2 p)
            {
                float2 q = (p - _MG_DeepShadow.xy) / max(_MG_DeepShadow.z, 1.0);
                float u = dot(q, _MG_DeepShadowDir.xy);
                float v = abs(dot(q, float2(-_MG_DeepShadowDir.y, _MG_DeepShadowDir.x)));
                // 몸통: 앞쪽 3분의 1이 가장 넓고 꼬리자루로 갈수록 가늘다.
                float b = saturate((u + 0.92) / 1.90);
                float body = 0.245 * pow(max(b, 0.0), 0.85) * sqrt(saturate((0.99 - u) * 2.6)) + 0.012;
                float s = (1.0 - smoothstep(-0.07, 0.07, v - body)) * smoothstep(-1.02, -0.85, u) * (1.0 - smoothstep(0.90, 1.06, u));
                // 가슴지느러미: 뒤로 젖혀진 긴 날개.
                float w = u - (0.40 - 0.42 * (v - 0.16));
                s = max(s, (1.0 - smoothstep(0.03, 0.12, abs(w))) * (1.0 - smoothstep(0.48, 0.66, v)) * 0.9);
                // 꼬리지느러미: 젓는 동안 앞뒤로 조금 줄었다 늘어난다.
                float k = u + 0.93 + 0.30 * v - 0.03 * _MG_DeepShadowDir.z;
                s = max(s, (1.0 - smoothstep(0.03, 0.12, abs(k))) * (1.0 - smoothstep(0.24, 0.38, v)) * 0.9);
                return saturate(s) * _MG_DeepShadow.w;
            }

            // 화면의 한 자리에서 물을 지나 보이는 색. column은 시선이 지나는 물의 길이(m).
            half3 MGSeeThrough(float2 uv, float column, half3 body, float murk, half rainGray, float openSea)
            {
                float path = min(column, 80.0);
                // 난바다에서 수면 아래의 물체는 햇빛이 물결에 흩어진 뒤에 닿고, 그 빛이 다시 물을 지나 올라온다. 수면을 막
                // 벗어난 자리에서 0으로 시작해 금세 다 차므로 물 밖과의 경계는 끊기지 않는다. 없으면 희뿌연 유리처럼 뜬다.
                float sunk = openSea * (1.0 - exp(-2.5 * path));
                path += 2.4 * sunk;
                half3 transmit = exp(-path * _Absorption.rgb);
                transmit = lerp(transmit, dot(transmit, half3(0.2126, 0.7152, 0.0722)).xxx, rainGray);
                return lerp(SampleSceneColor(uv) * transmit * (1.0 - 0.30 * sunk), body, 1.0 - exp(-path * murk));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;

                // [파도 v6] OceanWaves(부력·수영)와 같은 식으로 정점을 올린다. 감쇠 두 가지는 헤더 참고.
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);

                float mask = MGWaveMask(positionWS.xz);
                float farFade = 1.0 - smoothstep(180.0, 420.0, distance(positionWS.xz, _WorldSpaceCameraPos.xz));
                positionWS.y += MGWaveHeight(positionWS.xz) * mask * farFade * _WaveAmplitude;

                OUT.waveMask = mask;
                OUT.positionWS = positionWS;
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                float t = _MG_WaveTime;
                float3 toCamera = _WorldSpaceCameraPos - IN.positionWS;
                float viewDist = length(toCamera);
                float3 viewDir = toCamera / max(viewDist, 0.0001);
                float2 posXZ = IN.positionWS.xz;
                float frontGate = isFrontFace ? 1.0 : 0.0;

                // 바다 거칠기(0 맑음 ~ 1 폭풍). OceanWaves가 날씨에서 보간해 밀어준다.
                float seaRough = saturate(_MG_SeaState.x);

                // ---- 노멀: 너울 기울기 + 중간 물결 2겹 + 잔물결 2겹 ----
                // 섬 근처에서도 큰 파도의 음영은 40% 남긴다(완전히 0이면 석호가 유리판이 된다).
                float4 wavePhase = MGWavePhase(posXZ);
                float2 waveSlope = MGWaveSlope(wavePhase) * (_WaveAmplitude * lerp(0.4, 1.0, IN.waveMask));
                float2 slope = waveSlope;
                float crestSeed = 0.0;
                // 마루의 높이(-1~1). 위상을 조금 늦춰 거품이 마루 뒤로 끌리게 한다.
                float crestH = dot(_MG_WaveAmp, sin(wavePhase - 0.30)) / max(dot(_MG_WaveAmp, float4(1, 1, 1, 1)), 0.001);
                // 중간 물결: 기울기, 골 0 ~ 등성이 1, 드문 물머리. swell은 물가에서 약하고 난바다에서 1이다.
                float2 midSlope = 0.0;
                float ridge = 0.5;
                float breaker = 0.0;
                float swell = _WaterSwellOn * _WaterNormalOn * lerp(0.4, 1.0, IN.waveMask);

                if (_WaterNormalOn > 0.5)
                {
                    // 타일 3.7 / 11.3m(잔물결), 43 / 127m(중간 물결), 가중치는 기울기 표준편차. 서로 나누어떨어지지 않는
                    // 크기와 각도라 합성 무늬가 되풀이되지 않는다.
                    float3 w1 = MGWaterLayer(posXZ,   3.7, float2(0.955,  0.296), 0.35, t);
                    float3 w2 = MGWaterLayer(posXZ,  11.3, float2(0.853, -0.523), 0.70, t);
                    float2 fine;
                    UNITY_BRANCH
                    if (_WaterSwellOn > 0.5)
                    {
                        // 빠르기는 파장에서 나온다(깊은 물, 제곱근(g × 파장 / 2π)). 파장은 약 6.6m와 20m다.
                        float4 s1 = MGSwellLayer(posXZ,  43.0, float2(0.914,  0.407), 3.2, t);
                        float4 s2 = MGSwellLayer(posXZ, 127.0, float2(0.985, -0.174), 5.5, t);
                        // 짧은 쪽은 긴 쪽의 등성이에서 세고 골에서 약하다. 물결이 무리를 지어 43m 반복이 읽히지 않는다.
                        float group = lerp(0.65, 1.35, saturate(0.5 + 0.25 * s2.z));
                        midSlope = (s1.xy * (0.060 * group) + s2.xy * 0.056) * (swell * (1.0 + seaRough));
                        ridge = saturate(0.5 + 0.22 * group * s1.z + 0.16 * s2.z);
                        // 잔물결은 바람을 받는 등성이에 몰린다.
                        fine = (w1.xy * 0.045 + w2.xy * 0.052) * lerp(1.0, 0.45 + ridge, swell);
                        crestSeed = saturate(w2.z * 0.5 + s1.w * 0.7 + 0.04);
                        // 맑은 날에도 세 층의 마루가 겹친 자리는 드물게 부서진다. 뾰족한 마루 값(s1.w) 대신 높이로 골라야
                        // 몇 초에 걸쳐 피었다 진다. 뾰족한 값은 폭이 몇 cm라 칼같은 조각이 한순간만 번쩍인다.
                        breaker = smoothstep(1.85, 2.75, s1.z * 0.55 + s2.z * 0.40 + crestH * 0.90);
                    }
                    else
                    {
                        float3 w3 = MGWaterLayer(posXZ,  37.0, float2(0.622,  0.783), 1.40, t);
                        float3 w4 = MGWaterLayer(posXZ, 143.0, float2(0.362, -0.932), 2.60, t);
                        fine = w1.xy * 0.050 + w2.xy * 0.060 + w3.xy * 0.050 + w4.xy * 0.036;
                        crestSeed = saturate(w2.z * 0.5 + w3.z * 0.7);
                    }
                    slope += fine * (_RippleStrength * (0.75 + 0.9 * seaRough)) + midSlope;
                }
                else
                {
                    slope += MGRippleSlope(posXZ, t, viewDist) * (_RippleStrength * (1.0 + 0.8 * seaRough));
                }

                // [비 파문] 조건이 전역 하나라 워프가 갈라지지 않는다. 화이트캡 판정(waveSlope)에는 안 섞는다.
                // 부호가 빼기인 이유: 최종 노멀이 (-slope.x, 1, -slope.y)라 접선공간 xy를 더하려면 빼야 한다.
                UNITY_BRANCH
                if (_MG_RainIntensity > 0.001)
                {
                    float rippleFade = saturate(1.0 - viewDist / max(_RainRippleFadeDistance, 1.0));
                    float rippleAmt = saturate(_MG_RainIntensity) * rippleFade
                        * (1.0 - 0.75 * seaRough) * frontGate;
                    slope -= MGRainRippleSlope(posXZ, _MG_RainTime) * (_RainRippleStrength * rippleAmt);
                }

                float3 normalWS = normalize(float3(-slope.x, 1.0, -slope.y));
                // 뒷면(물속에서 올려다보기)은 노멀을 뒤집어야 프레넬/라이팅이 성립한다.
                normalWS = isFrontFace ? normalWS : -normalWS;

                float2 screenUV = IN.positionCS.xy / _ScaledScreenParams.xy;
                float surfaceEyeDepth = max(-TransformWorldToView(IN.positionWS).z, 0.01);
                float sceneEyeDepth = MGSceneEyeDepth(screenUV);

                // 수직 수심(m). 시선 방향 물 기둥은 스치는 각에서 무한정 길어지므로 거품 판정에는 이쪽을 쓴다.
                // 같은 시선 위의 두 점이라 닮은꼴 비례로 바닥 높이가 그대로 나온다.
                float camHeight = max(_WorldSpaceCameraPos.y - IN.positionWS.y, 0.0);
                float verticalDepth = max(sceneEyeDepth / surfaceEyeDepth - 1.0, 0.0) * camHeight;
                // 눈높이보다 솟은 마루는 위 비례가 0이 되어 얕은 물로 읽힌다. 그러면 하늘 반사가 꺼져 수평선에 검은 줄이 생긴다.
                if (IN.positionWS.y >= _WorldSpaceCameraPos.y)
                    verticalDepth = max(sceneEyeDepth - surfaceEyeDepth, 0.0);

                // ---- 굴절: 노멀만큼 화면 좌표를 밀어 물속 풍경을 다시 읽는다 ----
                // 아주 얕은 곳(0.3m 이하)에서는 왜곡을 줄여 물가 선이 찢기지 않게 한다. 밀린 자리가 수면보다
                // 앞(물 밖 물체)이면 원래 좌표로 되돌린다.
                // 뒷면(물속에서 올려다보기)은 더 크게 흔든다. 물 밖 나무가 또렷한 그림자로 비치지 않게 한다.
                float refractScale = 0.045 * _RefractionStrength
                    * (isFrontFace ? saturate(verticalDepth / 0.3) : 2.2)
                    / max(surfaceEyeDepth * 0.12, 1.0);
                // 난바다에서는 밀 것이 물에 잠긴 물체뿐이다. 잔물결만큼 다 밀면 몸 가장자리가 톱니처럼 갈라지므로 덜 민다.
                float openSea = smoothstep(0.03, 0.25, IN.waveMask);
                refractScale *= 1.0 - 0.7 * openSea * frontGate;
                float2 refractUV = clamp(screenUV + normalWS.xz * refractScale, 0.002, 0.998);
                float refractedDepth = MGSceneEyeDepth(refractUV);
                if (refractedDepth < surfaceEyeDepth)
                {
                    refractUV = screenUV;
                    refractedDepth = sceneEyeDepth;
                }
                float waterColumn = max(refractedDepth - surfaceEyeDepth, 0.0);

                float nDotV = saturate(dot(normalWS, viewDir));
                float farT = saturate(viewDist / 600.0);

                // ---- 반사용 노멀 ----
                // 잔물결을 그대로 쓰면 먼 수면에서 물결 앞뒷면의 반사가 흰색과 남색으로 갈라져 거칠어 보인다.
                // 멀수록 기울기를 눕히고, 눕힌 만큼은 아래 거칠기(sigma)로 옮겨 평균 밝기로 되돌린다.
                // 햇빛 길은 부서지는 반짝임이 필요하므로 원래 노멀(normalWS)을 계속 쓴다.
                float calm = smoothstep(8.0, 178.0, viewDist);
                // 중간 물결은 멀리서도 반 넘게 남긴다. 함께 눕히면 먼바다가 마루 없는 얼룩무늬 천이 된다.
                // 난바다의 너울은 음영을 조금 키운다. 실제 기울기(2~5도)만으로는 수면이 평평하게 읽힌다.
                float2 softSlope = waveSlope * (1.0 + 0.5 * swell * IN.waveMask - 0.65 * calm)
                    + midSlope * (1.0 - 0.45 * calm) + (slope - waveSlope - midSlope) * lerp(0.75, 0.16, calm);
                float3 softNormalWS = normalize(float3(-softSlope.x, 1.0, -softSlope.y));
                softNormalWS = isFrontFace ? softNormalWS : -softNormalWS;

                // 물의 프레넬. 거친 수면을 평균한 근사식(Bruneton 2010)이라 수평선이 거울처럼 하얘지지 않는다.
                float sigma = 0.05 + 0.08 * calm + 0.05 * seaRough;
                float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(softNormalWS, viewDir)), 5.0 * exp(-2.69 * sigma))
                    / (1.0 + 22.7 * pow(sigma, 1.5));

                // ---- 거품 ----
                float2 drift = float2(0.021, -0.013) * t;
                half4 fx = SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, posXZ * 0.16 + drift + normalWS.xz * 0.06);
                float foamNoise = MGFoamNoise(posXZ, t);

                // (1) 물가: 얕을수록 짙고, 바깥쪽은 파도 주기(7.5초)로 밀려오는 띠가 된다.
                // 지형 삼각형의 곧은 변이 거품 선으로 드러나지 않도록 큰 덩어리(fx.a)와 잔물결로 수심을 흔든다.
                float foamDepth = verticalDepth + foamNoise * 0.14 + (fx.a - 0.5) * 0.30;
                float edge = 1.0 - smoothstep(0.0, max(_FoamDepth, 0.001), foamDepth);
                float pulse = 0.5 + 0.5 * sin(foamDepth * 7.0 + t * 0.838 + crestSeed * 2.5 + foamNoise * 0.6);
                // 난바다에는 물가가 없다. 거기서 얕게 읽히는 것은 수면 바로 아래의 물체(상어, 뗏목, 난파물)이므로, 몸 전체를
                // 거품으로 덮지 않고 물과 맞닿은 가는 선만 남긴다. 덮으면 물체 자리가 희게 뚫린 것처럼 보인다.
                float shoreAmt = saturate(edge * edge * 0.95 + edge * 0.60 * pulse) * frontGate * (1.0 - openSea);
                edge *= 1.0 - openSea;
                float touch = 1.0 - smoothstep(0.0, 0.30, waterColumn + (fx.a - 0.5) * 0.16);
                shoreAmt = max(shoreAmt, touch * 0.55 * openSea * frontGate);

                // (2) 화이트캡: 거친 바다에서 큰 파도의 마루에만. 기울기로 고르면 파도의 앞면과 뒷면이 한 번씩 하얘져
                // 마루는 비고 옆면이 깜빡인다. 그래서 높이(crestH)로 고른다.
                // 잔물결 마루(crestSeed)로 덩어리를 쪼갠다.
                float waveSteep = length(waveSlope);
                float capAmt = smoothstep(0.38, 0.85, crestH) * smoothstep(0.35, 1.0, seaRough) * IN.waveMask * frontGate
                    * lerp(1.0, 0.45 + 0.9 * crestSeed, _WaterNormalOn);
                capAmt = max(capAmt, breaker * 0.75 * openSea * frontGate);
                float gentle = 1.0 - smoothstep(0.30, 0.60, seaRough); // 잔잔한 바다의 물머리는 가장자리부터 레이스로 풀린다

                // 알파 페이드가 아니라 디졸브로 지워 거품이 레이스처럼 풀어진다(MGShoreline과 같은 방식).
                // 텍스처가 없으면 fx = 0이라 뒤의 단색 항만 남는다.
                float foamAmt = saturate(capAmt);
                float threshold = 1.0 - foamAmt;
                float lace = saturate(fx.r * lerp(0.55, 1.0, fx.a) * (1.5 + 0.8 * crestSeed))
                    * smoothstep(threshold, threshold + lerp(0.22, 0.50, gentle), fx.g) * lerp(1.0, smoothstep(0.0, 0.45, foamAmt), gentle);
                float foam = saturate(max(lace, foamAmt * foamAmt * foamAmt * lerp(0.55, 0.08, gentle))); // 잔잔한 날에는 고른 띠 없이 무늬만 남긴다

                // 물가는 부서지는 거품과 같은 실 무늬로 푼다. 흰 파도용 그림(꽉 찬 덩어리)을 쓰면 얕은 물 위에
                // 흰 판이 떠 있는 것처럼 보였다. 크기와 방향이 다른 두 장을 겹쳐 두꺼운 곳과 얇은 곳을 만든다.
                float2 laceUV = posXZ * 0.16 + drift + normalWS.xz * 0.06;
                float2 laceUV2 = mul(float2x2(0.80, 0.60, -0.60, 0.80), posXZ) * 0.43 + 0.37 - drift * 1.6;
                float4 laceGrad = float4(ddx(laceUV), ddy(laceUV));
                float4 laceGrad2 = float4(ddx(laceUV2), ddy(laceUV2));
                UNITY_BRANCH
                if (shoreAmt > 0.002)
                {
                    float rim = 1.0 - saturate(shoreAmt * lerp(0.45, 1.10, fx.a));
                    float web = SAMPLE_TEXTURE2D_GRAD(_ShoreFoamMap, sampler_ShoreFoamMap, laceUV, laceGrad.xy, laceGrad.zw).r;
                    float web2 = SAMPLE_TEXTURE2D_GRAD(_ShoreFoamMap, sampler_ShoreFoamMap, laceUV2, laceGrad2.xy, laceGrad2.zw).r;
                    float thick = smoothstep(rim, rim + 0.42, web) * (0.45 + 0.75 * smoothstep(rim, rim + 0.55, web2));
                    foam = max(foam, saturate(max(thick, shoreAmt * shoreAmt * shoreAmt * 0.22)));
                }
                // 수면이 모래와 만나는 선은 지형 삼각형의 곧은 변이다. 물이 아주 얕은 첫 몇 cm에서 거품을 녹여
                // 거품이 네모난 판으로 잘려 보이지 않게 한다. 뿌리는 얼룩으로 흩뜨린다.
                foam *= lerp(1.0, smoothstep(0.0, 0.16, verticalDepth + (fx.a - 0.5) * 0.10), saturate(edge * 4.0));

                // ---- 빛 ----
                Light mainLight = GetMainLight();
                #if defined(_LIGHT_COOKIES)
                    mainLight.color *= SampleMainLightCookie(IN.positionWS);
                #endif
                half ndotl = saturate(dot(softNormalWS, mainLight.direction));
                half3 ambient = SampleSH(softNormalWS);

                // water.png(10m 타일)를 곱하던 자리. 격자 반복이 보이고 읽기도 1회 들어서, 그 텍스처의
                // 평균색(선형)만 남기고 결은 잔물결 마루(crestSeed)로 준다. 바다 전체 밝기는 예전과 같다.
                half3 grain = half3(0.595, 0.653, 0.715) * (0.94 + 0.14 * crestSeed);

                float depthT = saturate((waterColumn - _DepthFadeShallow)
                    / max(_DepthFadeDeep - _DepthFadeShallow, 0.001)) * frontGate;
                // 얕은 물의 청록은 밝은 모래가 물을 비춰 나는 색이다. 난바다에서 가까이 읽히는 것은 바닥이 아니라 물에 잠긴
                // 물체이므로 깊은 물색을 쓴다. 청록을 쓰면 상어 몸이 밝은 유리 조각처럼 보인다.
                depthT = max(depthT, smoothstep(0.45, 0.90, IN.waveMask) * frontGate);
                half3 deepBody = lerp(_AbyssColor.rgb, _DeepColor.rgb, 0.4);
                // 비바람이 치면 바닥의 모래가 일어 물가가 흐려지고, 얕은 물의 청록이 가라앉는다. 바닥이 꺼지는 자리의
                // 곧은 경계도 함께 묻힌다. 맑고 잔잔한 날은 0이다.
                float churn = max(saturate(_MG_RainIntensity), seaRough) * frontGate;
                half3 waterColor = lerp(lerp(_ShallowColor.rgb, deepBody, 0.45 * churn), deepBody, depthT) * grain * _BaseColor.rgb;
                // 비가 오면 물 색의 채도를 낮춰 잿빛 하늘 아래에서 바다만 남보라로 뜨지 않게 한다.
                half rainGray = 0.72 * saturate(_MG_RainIntensity);
                waterColor = lerp(waterColor, dot(waterColor, half3(0.2126, 0.7152, 0.0722)) * half3(0.90, 1.03, 1.05), rainGray);
                half3 body = waterColor * (ambient + mainLight.color * ndotl);
                // 골은 둘레의 물에 하늘이 가려 어둡고, 등성이는 얇아 빛이 비치며 하늘을 더 비춘다. 평균은 거의 1이다.
                float relief = swell * openSea * frontGate;
                body *= lerp(1.0, 0.68 + 0.62 * ridge + 0.16 * crestH, relief);

                // 해구 위의 물은 검푸르다. 물 위에서 해구를 찾는 단서다.
                float pit = 0.0;
                [unroll]
                for (int s = 0; s < 3; s++)
                    pit = max(pit, _MG_TrenchSpots[s].w * (1.0 - smoothstep(0.55, 1.25, distance(posXZ, _MG_TrenchSpots[s].xy) / max(_MG_TrenchSpots[s].z, 1.0))));
                body *= 1.0 - half3(0.55, 0.62, 0.48) * (pit * frontGate);

                // 배 밑을 지나는 거대한 그림자. 물결이 윤곽을 흔들고, 밤에는 놀란 플랑크톤이 둘레에서 푸르게 빛난다.
                UNITY_BRANCH
                if (_MG_DeepShadow.w > 0.001 && isFrontFace)
                {
                    float shade = MGDeepShadow(posXZ + softNormalWS.xz * 7.0) * openSea;
                    body *= 1.0 - 0.80 * shade;
                    body += half3(0.010, 0.085, 0.105) * (shade * (1.0 - shade) * 4.0 * _MG_DeepShadowDir.w * (0.35 + 1.1 * fx.g));
                }

                // 파도 마루 투과광: 해를 마주 볼 때 서 있는 얇은 물이 청록으로 비친다. 잔잔한 날은 0이다.
                half crestBackLit = saturate(dot(-viewDir, mainLight.direction));
                body += _CrestColor.rgb * mainLight.color * (crestBackLit * crestBackLit * crestBackLit
                    * saturate(waveSteep * 7.0) * seaRough * _CrestGlow * frontGate);

                // 햇빛 길. 물결 기울기를 베크만 분포로 보면 해가 낮을수록 반사가 해 아래로 길게 늘어난다
                // (블린-퐁의 거듭제곱은 그 늘어남이 약하다). 가까이서는 노멀이 물결을 직접 그리므로 분포를
                // 좁게, 멀리서는 밉이 뭉갠 물결만큼 넓게 잡는다. s/(1+s/5)는 블룸이 터지지 않게 하는 상한 5다.
                float3 halfDir = normalize(mainLight.direction + viewDir);
                float ndh = max(dot(normalWS, halfDir), 0.05);
                float ndh2 = ndh * ndh;
                float slopeVar = lerp(0.0016 + 0.006 * (1.0 - _Smoothness), 0.040, sqrt(farT)) + 0.015 * seaRough;
                float lobe = exp(-(1.0 - ndh2) / (ndh2 * slopeVar)) / (slopeVar * ndh2 * ndh2);
                float sunFresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(viewDir, halfDir)), 5.0);
                float spec = 0.15 * _SpecularStrength * lobe * sunFresnel / (4.0 * max(nDotV, 0.25));
                spec *= lerp(1.0, 0.45 + 1.5 * crestSeed, farT * _WaterNormalOn); // 먼 길도 잘게 부서진다
                float glow = spec / (1.0 + spec / 5.0);
                half3 glint = mainLight.color * ((1.0 + _MG_MoonGlint) * glow);
                // 해가 높으면 수면이 해를 2%만 비춰 반짝임이 흰빛에 못 미친다. 그 약한 햇빛 색을 남색 물에 넓게 더하면 분홍
                // 갈색 천처럼 보이므로, 같은 빛을 흰 점으로 모으고 바탕은 옅은 흰빛만 남긴다. 낮은 해와 달의 빛길은 그대로다.
                float highSun = smoothstep(0.30, 0.65, mainLight.direction.y) * saturate(1.0 - _MG_MoonGlint) * frontGate;
                float2 stepX = ddx(posXZ), stepY = ddy(posXZ);
                float pixelMeters = sqrt(length(stepX) * length(stepY));
                UNITY_BRANCH
                if (highSun > 0.001)
                {
                    // 눈앞의 물결은 면이 넓게 보여 점이 몰린다. 가까울수록 점을 줄이고 작게 한다.
                    float farDots = smoothstep(5.0, 45.0, viewDist);
                    float sparkle = MGSunSparkle(posXZ, pixelMeters * lerp(0.75, 1.0, farDots), min(glow * 3.2, lerp(0.14, 0.3, farDots)), t);
                    half3 white = dot(mainLight.color, half3(0.2126, 0.7152, 0.0722)) * half3(0.94, 1.0, 1.04);
                    glint = lerp(glint, white * ((glow * 0.16 + sparkle * 4.5) * (1.0 - 0.85 * saturate(_MG_RainIntensity))), highSun);
                }
                glint *= step(0.001, ndotl);

                half3 foamColor = _FoamColor.rgb * (0.80 + 0.30 * fx.b) * (ambient + mainLight.color * (0.25 + 0.75 * ndotl));
                // 남색 바다 위에서는 한낮의 햇빛 색도 크림색으로 읽힌다. 물가의 거품은 부서지는 파도 띠(MGShoreBreak)와 같아야 하므로 둔다.
                foamColor = lerp(foamColor, dot(foamColor, half3(0.2126, 0.7152, 0.0722)) * half3(0.97, 1.0, 1.03), 0.85 * highSun * openSea);

                half3 color;
                half alpha;
                if (isFrontFace)
                {
                    // 바닥에서 올라온 빛은 물을 지나며 붉은빛부터 사라지고(비어-람베르트), 물 자체의 색이 쌓인다.
                    // 불투명 텍스처는 이미 안개를 먹었으므로 물 색에만 안개를 건다(이중 안개 방지).
                    half3 bodyFogged = MixFog(body, IN.fogFactor);
                    float murk = _Turbidity * (1.0 + 1.6 * churn);
                    half3 seen = MGSeeThrough(refractUV, waterColumn, bodyFogged, murk, rainGray, openSea);
                    // 깊이 그림은 물체의 가장자리에서 계단이 진다. 앞뒤가 크게 갈리는 자리만 둘레 네 곳과 평균한다.
                    // 색도 제 깊이와 짝지어 함께 평균해야 한다. 깊이만 평균하면 뒤의 빈 하늘색이 비쳐 물체에 청록 테가 생긴다.
                    float2 texel = 1.25 / _ScaledScreenParams.xy;
                    float2 uv1 = refractUV + texel * float2(1.0, 0.4), uv2 = refractUV + texel * float2(-0.4, 1.0);
                    float2 uv3 = refractUV + texel * float2(-1.0, -0.4), uv4 = refractUV + texel * float2(0.4, -1.0);
                    float4 columns = float4(MGSceneEyeDepth(uv1), MGSceneEyeDepth(uv2), MGSceneEyeDepth(uv3), MGSceneEyeDepth(uv4)) - surfaceEyeDepth;
                    // 수면보다 앞에 있는 것(물 밖으로 나온 지느러미)은 물속 색이 아니므로 섞지 않는다.
                    float4 wet = step(0.0, columns);
                    columns = clamp(columns, 0.0, 80.0);
                    float nearest = min(min(columns.x, columns.y), min(columns.z, columns.w));
                    float farthest = max(max(columns.x, columns.y), max(columns.z, columns.w));
                    float seam = saturate((max(farthest, min(waterColumn, 80.0)) - min(nearest, waterColumn)) * 1.5 - 0.3) * (1.0 - saturate(viewDist / 15.0 - 2.0));
                    half3 blended = seen
                        + MGSeeThrough(uv1, columns.x, bodyFogged, murk, rainGray, openSea) * wet.x
                        + MGSeeThrough(uv2, columns.y, bodyFogged, murk, rainGray, openSea) * wet.y
                        + MGSeeThrough(uv3, columns.z, bodyFogged, murk, rainGray, openSea) * wet.z
                        + MGSeeThrough(uv4, columns.w, bodyFogged, murk, rainGray, openSea) * wet.w;
                    color = lerp(seen, blended / (1.0 + dot(wet, float4(1, 1, 1, 1))), seam);

                    // 난바다의 잠긴 물체는 윤곽을 안쪽으로 한 겹 깎아 물색에 녹인다. 불투명 그림은 절반 크기라 가장자리 두
                    // 화소쯤에 뒤의 밝은 하늘색이 섞여 있고, 그대로 두면 거친 테로 보인다. 둘레 여덟 곳 가운데 물체가 덮은
                    // 비율이 절반이면 물색, 모두 덮으면 물체색이다.
                    float2 uv5 = refractUV + texel * float2(1.5, -1.5), uv6 = refractUV + texel * float2(1.5, 1.5);
                    float2 uv7 = refractUV + texel * float2(-1.5, 1.5), uv8 = refractUV + texel * float2(-1.5, -1.5);
                    float4 outer = clamp(float4(MGSceneEyeDepth(uv5), MGSceneEyeDepth(uv6), MGSceneEyeDepth(uv7), MGSceneEyeDepth(uv8)) - surfaceEyeDepth, 0.0, 80.0);
                    float centre = min(waterColumn, 80.0);
                    float rimNear = min(min(min(outer.x, outer.y), min(outer.z, outer.w)), min(nearest, centre));
                    float cover = (dot(1.0 - saturate((columns - rimNear) * 1.5 - 0.3), float4(1, 1, 1, 1))
                        + dot(1.0 - saturate((outer - rimNear) * 1.5 - 0.3), float4(1, 1, 1, 1))
                        + 1.0 - saturate((centre - rimNear) * 1.5 - 0.3)) / 9.0;
                    // 가장 먼 것이 읽힌 자리의 색이 물체 뒤의 물색이다.
                    float2 uvFar = refractUV;
                    float rimFar = centre;
                    if (outer.x > rimFar) { rimFar = outer.x; uvFar = uv5; }
                    if (outer.y > rimFar) { rimFar = outer.y; uvFar = uv6; }
                    if (outer.z > rimFar) { rimFar = outer.z; uvFar = uv7; }
                    if (outer.w > rimFar) { rimFar = outer.w; uvFar = uv8; }
                    half3 behindObject = MGSeeThrough(uvFar, rimFar, bodyFogged, murk, rainGray, openSea);
                    half3 softened = lerp(behindObject, seen, smoothstep(0.45, 1.0, cover));
                    color = lerp(color, softened, openSea * (1.0 - saturate(viewDist / 15.0 - 2.0)));

                    // 하늘 반사. Forward+에서는 오브젝트별 프로브(unity_SpecCube0)가 보장되지 않아
                    // URP가 매 카메라에 넣는 전역 환경 큐브맵을 읽는다. 아래로 꺾인 반사는 위로 접는다.
                    float edgeFade = saturate(verticalDepth / 0.08); // 물가 선에서 반사가 칼같이 끊기지 않게
                    if (_SkyReflection > 0.001)
                    {
                        float3 r = reflect(-viewDir, softNormalWS);
                        r.y = abs(r.y) + sigma * 0.6; // 거친 수면은 평균적으로 조금 더 높은 하늘을 비춘다
                        r = normalize(r);
                        half mip = PerceptualRoughnessToMipmapLevel(lerp(0.04, 0.30, max(seaRough, farT * 0.6)));
                        half4 enc = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap,
                            sampler_GlossyEnvironmentCubeMap, r, mip);
                        half3 sky = DecodeHDREnvironment(enc, _GlossyEnvironmentCubeMap_HDR);
                        color = lerp(color, MixFog(sky, IN.fogFactor), saturate(fresnel * _SkyReflection * lerp(1.0, 0.72 + 0.52 * ridge, relief)) * edgeFade);
                    }

                    // 분홍 하늘이 남색 물에 섞이면 바다 전체가 자줏빛이 된다. 초록이 붉은빛과 푸른빛보다 모자란 만큼만
                    // 붉은빛을 덜고 초록을 채워 청록이 도는 노을 바다로 돌린다. 금빛 반사와 낮, 밤 바다는 그대로다.
                    half magenta = max(min(color.r, color.b * 1.15) - color.g, 0.0) * ComputeFogIntensity(IN.fogFactor);
                    color += half3(-0.45, 0.62, 0.0) * magenta;

                    color += glint * (edgeFade * ComputeFogIntensity(IN.fogFactor));
                    color = lerp(color, MixFog(foamColor, IN.fogFactor), foam * 0.92);
                    alpha = 1.0; // 배경까지 직접 합성했으므로 하드웨어 블렌딩은 통과만 한다.
                }
                else
                {
                    // 스넬의 창(수중에서 올려다보기): 바깥은 지름 약 97도의 원 안으로만 보이고 그 밖은
                    // 전반사다. viewDir.y의 절댓값이 수직축과 이루는 각의 코사인이다(임계 0.660).
                    // 노멀로 경계를 흔들어 원이 일렁이게 한다. 전반사 구간은 물 밖이 전혀 비치지 않아야
                    // 하므로 완전히 덮고, 색은 수중 안개에 맞춰 검은 천장이 되지 않게 한다.
                    half cosTheta = saturate(abs(viewDir.y) + dot(normalWS.xz, viewDir.xz) * 0.35);
                    half snell = smoothstep(0.60, 0.70, cosTheta);
                    half grazing = pow(1.0 - nDotV, _FresnelPower);

                    color = lerp(body, _DeepColor.rgb * grain * (ambient + mainLight.color * ndotl), grazing) + glint * 0.35;
                    color = MixFog(color, IN.fogFactor);
                    // 창 안쪽은 물결만큼 일그러진 물 밖 풍경이다. 불투명 텍스처를 밀어 읽어 윤곽을 흐트러뜨린다.
                    half3 above = lerp(SampleSceneColor(refractUV), color, lerp(MG_ALPHA_DOWN, MG_ALPHA_GRAZE, grazing));
                    // 눈앞의 수면은 물빛에 녹인다. 근평면에 잘린 자리(MGWaterBackdrop의 물빛)와 이어져 보인다.
                    half sink = 0.75 + 0.25 * saturate(1.2 - viewDist * 0.8);
                    color = lerp(lerp(color, unity_FogColor.rgb, sink), above, snell);
                    alpha = 1.0;
                }

                return half4(color, alpha * _BaseColor.a);
            }
            ENDHLSL
        }
        // ShadowCaster/DepthOnly 패스는 넣지 않는다 - 바다 렌더러는 shadowCastingMode.Off이고
        // (CreateOcean 주석 참고), Transparent 큐라 뎁스 프리패스에 낄 이유도 없다.
        // (씬 깊이를 "읽는" 쪽이므로 스스로 깊이를 남기면 오히려 물 기둥 계산이 0으로 무너진다.)
    }

    Fallback "Universal Render Pipeline/Lit"
}
