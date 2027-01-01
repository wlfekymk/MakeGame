// MGShoreline - 해변 모래 캡(DrySand / DampSand / WetSand) 전용 URP 셰이더.
//
// IslandMeshGenerator.BuildCapLayer가 Resources.Load<Shader>("Shaders/MGShoreline")로 로드해
// 모래 캡 3장의 머티리얼 셰이더를 갈아 끼운다. 로드가 실패하면 캡은 예전 그대로 URP Lit으로
// 남는다(게임은 이 셰이더 없이도 돌아가야 한다 - MGOcean/MGGrass와 같은 폴백 계약).
//
// ── 무엇을 그리는가 ────────────────────────────────────────────────────────────
// 파도가 밀려왔다 빠지는 해변을 2단으로 그린다.
//   (1) 젖은 모래: 파도가 닿았던 자리가 어두워지고(_WetDarken 0.6) 반들거린다(_WetSmoothness).
//       밀려올 때 0.5초 만에 젖고(_WetInSeconds), 빠진 뒤 지수 감쇠로 천천히 마른다(_DryOutSeconds 3초).
//   (2) 스와시 거품: 전선 근처의 얇은 흰 띠. **알파 페이드가 아니라 디졸브**(노이즈 임계)로
//       지워져 물이 모래에 스며드는 느낌이 난다.
// 둘 다 프래그먼트 계산이고 정점은 한 톨도 움직이지 않는다(캡 메시는 지형 메시의 복사본이라
// 움직이면 지형과 어긋난다). 드로우콜은 캡 머티리얼을 갈아 끼우는 것뿐이라 +0이다.
//
// ── 물가 거리장(shore SDF) 계약 ────────────────────────────────────────────────
// 파도 위상이 **해안선 모양을 따라 평행하게** 진행해야 한다(만은 오목하게, 곶은 늦게).
// 그래서 각 정점의 "물가(y=0 등고선)까지의 수평 거리"를 지형 생성 시점에 굽는다:
//   IslandMeshGenerator.BakeShoreField() → 지형 메시의 **UV2(TEXCOORD1)**
//     uv2.x = 물가까지의 부호 있는 수평 거리(m). + = 내륙(해발), - = 물속.
//     uv2.y = 그 정점의 해수면 기준 높이(m). 예비 채널(현재 셰이더는 x만 쓴다).
// BuildCapLayer가 캡 메시로 정점을 옮길 때 UV2도 같이 옮긴다. 런타임 비용 0이다.
//
// ── [B57] 잔디선 거리장(UV3 / TEXCOORD2) - 모래→초지 색 전이 ───────────────────
// BuildCapLayer가 캡 정점마다 **잔디/모래 경계선 기준 부호 높이(m)** 를 한 칸 더 굽는다:
//   uv3.x = y - 경계선 높이. 0 = 경계선, 음수 = 모래 쪽(캡이 실제로 존재하는 쪽).
// 이 값으로 캡 위쪽 가장자리 _GrassFadeHeight(0.9m) 구간을 _GroundColor(아키타입 초지색)로
// 녹인다. 경계에서 캡 색 = 초지색이 되므로 **잘린 가장자리에 색 단차가 남지 않는다.**
// 채널이 없으면(비-스와시 캡 / 예전 메시) 값이 0으로 들어와 페이드가 전부 걸리는 것이 아니라,
// C# 쪽에서 bandField를 넘긴 캡에만 채널이 생기므로 그때는 _GrassFadeHeight = 0과 같은
// 결과가 되도록 아래 frag에서 **음수 쪽만** 페이드한다(0 이상은 그대로 초지색 = 캡 밖).
// ※ 왜 UV2.y(예비 채널)를 쓰지 않았나: 그 값은 "정점의 해수면 기준 높이"라는 별개 계약이고,
//   잔디선은 섬마다·방위마다 다른 곡선이라 높이 하나로는 복원할 수 없다.
//
// 왜 정점 색이 아니라 UV2인가:
//   · 값이 **미터 단위 부호 있는 실수**이고 범위가 섬 크기에 비례한다(실측 -139m ~ +121m,
//     시작 섬 -13.8m ~ +37.1m). 정점 색은 Color32로 눌려 0~1 8비트라, 200m를 담으면
//     1LSB가 0.78m가 된다 - 스와시 폭(1~3m)이 3~4단계로 계단이 진다.
//   · UV2는 float2라 양자화가 없고, 부호도 그대로 실린다.
//   · 캡 머티리얼은 이 셰이더 로드 실패 시 URP Lit으로 남는데, URP Lit은 UV2를 라이트맵
//     좌표로만 보고 라이트맵이 없으면 무시한다(정점 색과 마찬가지로 무해).
//
// ── [비] 비 젖음 + 빗방울 파문 (RainWetness.cs가 단일 소스) ────────────────────
// 모래 캡은 이 월드에서 **플레이어가 밟는 지면의 대부분**이라, 비가 올 때 여기가 젖지 않으면
// 비는 영원히 "화면에 얹힌 빗줄기"로만 남는다. 스와시 젖음과 같은 표현(_WetDarken / _WetSmoothness)을
// 그대로 재사용하되 입력만 하나 더 받는다:
//   _MG_Wetness       : 젖음 0~1. 빨리 젖고 아주 천천히 마르는 비대칭 곡선(RainWetness가 적분한다).
//   _MG_RainIntensity : 지금 내리는 비의 세기 0~1. 파문 밀도/세기에만 쓴다(젖음과 달리 즉시 따라간다).
//   _MG_RainTime      : 파문 시계(초). timeScale = 0에서 멈춘다(타이틀 정지 계약, _MG_ShoreTime과 동일).
//   _MG_RippleParams  : x 타일링(1/m) · y 속도(회/s) · z sRGB 보정 스위치 · w 세기 배율.
//   _MG_RippleMap     : 파문 텍스처(RG = 접선공간 노멀 xy(0.5 = 평평) / B = 파문별 위상 / A = 마스크).
//
// ★ 스와시 젖음과 **max로 합성**한다 ★
//   둘 다 같은 _WetDarken(0.6)을 향하는 같은 축의 값이라, 곱하거나 더하면 파도가 닿은 자리가
//   비 올 때만 0.36배(= 0.6²)로 새까매진다. max면 어느 쪽이 켜져도 젖음의 상한이 정확히 한 번이다.
//   물리적으로도 맞다 - 이미 물이 고인 모래에 비가 더 온다고 더 젖지는 않는다.
//
// ★ 하늘 노출도 마스킹 (UV 채널 3 / TEXCOORD3) ★
//   비는 하늘이 보이는 곳에만 내린다. IslandMeshGenerator.BuildSkyExposureField가 지형 기하만 보고
//   정점마다 구운 0~1 값(1 = 하늘이 열림)을 여기서 곱한다. 절벽 아래·협곡 바닥이 마른 채 남는다.
//   채널을 굽지 않은 캡은 _SkyBaked = 0이라 **하늘이 전부 열린 것으로** 동작한다(무동작 폴백).
//   ※ 런타임에 짓는 건축물 아래는 정점 굽기로 잡을 수 없다(그건 WeatherSystem이 빗줄기 파티클을
//     끄는 것으로 이미 처리한다). 지면 젖음은 지형 기하만으로 충분하다고 보고 넣지 않았다.
//
// ★ 파문은 **젖은 곳에만** ★
//   빗방울 파문(rippleAmt)에 젖음을 곱한다. 마른 모래 위에 물자국 링이 뜨면 오히려 어색하고,
//   비가 그친 뒤에는 파문이 먼저 사라지고 젖음이 천천히 남는 순서가 자연스럽다.
//
// ★ 텍스처가 없을 때 ★
//   RainWetness가 로드 실패 시 Texture2D.blackTexture를 전역에 넣는다. 파문 진폭이 A 채널에
//   비례하므로 A = 0 → 진폭 0 → **파문만 조용히 빠지고 젖음은 그대로 동작한다**(_FoamMap과 같은 계약).
//
// ── 시간·파라미터 전역 (ShorelineWaves.cs가 단일 소스) ─────────────────────────
//   _MG_ShoreTime   : 파도 시계(초). C#이 매 프레임 Time.time을 넣는다. Time.timeScale = 0에서
//                     멈추므로 타이틀 화면에서 파도가 정지하는 프로젝트 계약이 그대로 유지된다
//                     (MGOcean _MG_WaveTime / MGGrass _MG_WindTime 선례).
//   _MG_ShoreParams : x = 주기(s), y = 스와시 전선 속도(m/s), z = 잔잔할 때 최대 도달거리(m),
//                     w = 거칠 때 최대 도달거리(m).
//   _MG_SeaState    : **OceanWaves.cs가 이미 밀고 있는 전역**(읽기만 한다).
//                     x = 바다 거칠기 0~1, y = 평균 해수면 y(m). 거칠수록 파도가 멀리 올라오고
//                     거품이 굵어진다.
// ※ 이 셋은 반드시 Properties 블록 **밖**·UnityPerMaterial CBUFFER **밖**에 선언한다.
//   Properties에 넣으면 머티리얼 프로퍼티가 되어 전역 설정이 무시되고(머티리얼 값이 이긴다),
//   CBUFFER 안에 넣으면 SRP Batcher 레이아웃과 충돌한다(MGOcean 헤더와 같은 규약).
// ※ 드라이버(ShorelineWaves)가 없으면 _MG_ShoreParams가 0이라 도달거리 0 = 젖음/거품 없음.
//   런타임에는 SubsystemRegistration 시점에 기본값이 즉시 밀리므로 실제로 0인 프레임은 없다.
//
// ── 거품 텍스처 계약 (Textures/shore_foam, 무이음 1024²) ───────────────────────
//   R = 거품 마스크 / G = 디졸브 노이즈 / B = 미세 디테일 / A = 큰 덩어리 마스크.
// 아직 파일이 없을 수 있다. _FoamMap의 기본값이 "black"이라 **텍스처가 없으면 R=0 → 거품 0**,
// 즉 젖음만 동작하고 거품은 조용히 생략된다(분기도 경고도 없다 - 우아한 열화).
//
// ── ShorelineBand / MGOcean 해안 거품과의 중복 방지 ────────────────────────────
//   · WorldMapManager.CreateShorelineBand(반경 0.95R 원형 반투명 고리, 해수면 +0.05m)는
//     MGOcean이 살아 있으면 **아예 생성되지 않는다**(oceanCustomShaderActive). 폴백 경로에서만
//     생기고, 그때도 안쪽 끝이 0.95R = 실측 물가(0.72~0.87R)보다 4m 이상 바다 쪽이라
//     스와시 구간(물가 ±3m)과 겹치지 않는다.
//   · 실제로 겹칠 뻔한 것은 MGOcean의 **깊이 기반 해안 거품**(물 기둥 0~0.7m)이다. 그쪽은
//     물가에서 바다 쪽으로 2m 남짓을 덮는다. 그래서 이 셰이더의 거품은 smoothstep(-0.30, 0.15, d)로
//     **물가 안쪽(모래 위)만** 담당한다 - 두 거품이 물가를 사이에 두고 한 줄로 이어진다.
//
// ── 셰이더 규약(기존 5종과 동일) ───────────────────────────────────────────────
//   · Properties의 스칼라/색/벡터는 전부 CBUFFER(UnityPerMaterial) - SRP Batcher 호환.
//     텍스처 오브젝트 자체는 CBUFFER 밖이 규칙이다.
//   · ShadowCaster 패스는 넣지 않는다. 모래 캡 렌더러는 shadowCastingMode.Off다
//     (BuildCapLayer - 지면에서 8cm 뜬 덮개가 자기 그림자를 드리우면 얼룩이 된다).
//     DepthOnly/DepthNormals는 직접 넣었다(SSAO와 바다 깊이 계산용).
//   · **그림자는 받는다.** 캡 렌더러의 receiveShadows = true이고 지형 본체/초지 캡은 URP Lit이라,
//     여기만 그림자를 안 받으면 야자수 그림자가 모래 경계에서 뚝 끊긴다.
//   · Opaque/Geometry 큐 - URP Lit이던 예전과 같은 자리에서 그려진다. 캡의 y 오프셋 0.08m과
//     렌더 순서를 한 글자도 건드리지 않으므로 z-파이팅 상황이 달라지지 않는다.
Shader "MG/Shoreline"
{
    Properties
    {
        // C#(StructureVisualBuilder.CreateColorMaterial → BuildCapLayer)이 넣는 값들.
        // [MainTexture]/[MainColor]라 material.mainTexture / material.color / mainTextureScale이
        // URP Lit 때와 **같은 의미로 그대로** 통한다(셰이더를 갈아 끼워도 값이 살아남는 근거).
        [MainTexture] _BaseMap("모래 텍스처(sand.png)", 2D) = "white" {}
        [MainColor] _BaseColor("모래색 - 아키타입 sandColor의 명도 단계", Color) = (0.761, 0.698, 0.502, 1)

        _FoamMap("스와시 거품(R 마스크 / G 디졸브 / B 디테일 / A 덩어리). 없으면 black = 거품 없음", 2D) = "black" {}
        _FoamColor("거품색", Color) = (0.86, 0.89, 0.90, 1)

        _WetDarken("젖은 모래 알베도 배율(1 = 안 어두워짐)", Range(0.30, 1.0)) = 0.60
        _DrySmoothness("마른 모래 매끄러움", Range(0.0, 1.0)) = 0.05
        _WetSmoothness("젖은 모래 매끄러움(반들거림)", Range(0.0, 1.0)) = 0.62
        _SpecularStrength("스페큘러 세기", Range(0.0, 2.0)) = 0.55

        _WetInSeconds("젖는 시간(s) - 스와시가 덮은 뒤 완전히 젖기까지", Range(0.05, 2.0)) = 0.50
        _DryOutSeconds("마르는 시간상수(s) - 지수 감쇠", Range(0.5, 8.0)) = 3.0

        _FoamLifeSeconds("거품 수명(s) - 전선 통과 후. 폭 = 이 값 × 전선 속도", Range(0.05, 3.0)) = 0.55
        _BackwashFoam("빠질 때 남는 잔거품 세기", Range(0.0, 1.0)) = 0.35
        _FoamTiling("거품 텍스처 타일링(1/m). 0.22 = 한 타일 4.5m", Float) = 0.22
        _FoamDissolveSoft("거품 가장자리가 풀리는 폭(두께 순위 단위)", Range(0.01, 0.60)) = 0.38

        _AlongshoreWobble("연안 방향 도달 시각 변주(주기 대비 비율)", Range(0.0, 0.5)) = 0.18

        // [B57] 모래 → 초지 색 전이. C#(BuildCapLayer)이 아키타입 groundColor를 넣는다.
        // 기본값은 열대섬 지면색(StructureVisualBuilder.MeadowGreen)이라 주입이 없어도 안전하다.
        _GroundColor("초지 지면색(캡 상단이 수렴할 색)", Color) = (0.541, 0.659, 0.310, 1)
        // 기본값 0 = 페이드 없음(안전한 무동작). C#은 잔디선 거리장(UV3)을 실제로 구운 캡에만
        // 0.9를 넣는다 - 채널이 없는 캡이 통째로 초지색이 되는 실패 모드를 구조로 막는다.
        _GrassFadeHeight("초지 페이드 높이(m) - 경계선 아래 이 구간에서 섞인다. 0 = 끔", Range(0.0, 3.0)) = 0.0

        // ── [비] 비 젖음 ────────────────────────────────────────────────────────
        // 스와시 젖음의 상한(1.0 = 파도가 닿은 자리와 완전히 같은 정도)에 대한 비율이다.
        // 0.85: 비에 젖은 모래는 물이 고인 스와시 자국보다 아주 조금 덜 어둡다.
        _RainWetMax("비 젖음의 최대치(스와시 젖음 대비 비율)", Range(0.0, 1.0)) = 0.85
        // 세기 근거(rain_ripple.png 실측): 파문 함수의 출력 |n|은 평균 0.028 · p99 0.40 · 최대 0.89.
        // 0.30을 곱하면 월드 노멀이 p99 7° / 최대 15° 기울어진다 - 젖은 모래에 빗방울 자국이
        // 오돌토돌 뜨는 정도이고, 지면이 물결치는 것처럼 보이지는 않는다.
        _RainRippleStrength("빗방울 파문 노멀 세기(모래 위)", Range(0.0, 1.0)) = 0.30
        // 기본값 0 = 하늘이 전부 열린 것으로 취급(= 비가 어디나 내린다). C#은 하늘 노출도 채널(UV3)을
        // **실제로 구운 캡에만** 1을 넣는다 - 채널이 없는 캡이 통째로 마른 채 남는 실패 모드를 막는다.
        // [표면·지형과의 약속] 모래 캡 3장의 바탕색이 하나로 합쳐지면 C#이 1을 넣는다. 그때부터 젖은 모래 쪽의
        // 어두움(0.78배)을 캡 경계가 아니라 높이에 따라 이어서 그린다. 0이면 아무 일도 하지 않는다.
        _ShoreTone("모래 명도를 높이로 잇는가(0 = 끔)", Range(0.0, 1.0)) = 0.0
        _SkyBaked("하늘 노출도 채널(UV3)을 구웠는가(C#이 1을 넣는다). 0 = 하늘 전부 열림", Range(0.0, 1.0)) = 0.0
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

            // 패스 세 개가 같은 CBUFFER를 봐야 SRP Batcher가 묶는다.
            // SRP Batcher 호환: Properties의 스칼라/색은 전부 UnityPerMaterial 안에 둔다.
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _FoamColor;
                half _WetDarken;
                half _DrySmoothness;
                half _WetSmoothness;
                half _SpecularStrength;
                float _WetInSeconds;
                float _DryOutSeconds;
                float _FoamLifeSeconds;
                half _BackwashFoam;
                float _FoamTiling;
                half _FoamDissolveSoft;
                half _AlongshoreWobble;
                half4 _GroundColor;
                float _GrassFadeHeight;
                half _RainWetMax;
                half _RainRippleStrength;
                float _SkyBaked;
                half _ShoreTone;
            CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            // 그림자 수신(위 규약 주석). URP Lit이 쓰는 것과 같은 배리언트 집합이다.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "MGSandEdge.hlsl"
            #include "MGTurfDetail.hlsl"


            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_FoamMap);
            SAMPLER(sampler_FoamMap);

            // ---- C#이 Shader.SetGlobal*로 밀어주는 전역(Properties/CBUFFER 밖 - 헤더 규약) ----
            float _MG_ShoreTime;    // ShorelineWaves.cs
            float4 _MG_ShoreParams; // ShorelineWaves.cs : (주기 s, 전선 속도 m/s, 도달 잔잔 m, 도달 거침 m)
            float4 _MG_SeaState;    // OceanWaves.cs(읽기 전용) : x = 거칠기 0~1, y = 해수면 y(m)

            // ---- [비] RainWetness.cs가 미는 전역(위 헤더의 계약). 머티리얼 프로퍼티가 아니다 ----
            float _MG_Wetness;        // 젖음 0~1(비대칭 곡선 - 빨리 젖고 천천히 마른다)
            float _MG_RainIntensity;  // 지금 내리는 비의 세기 0~1(파문 전용)
            float _MG_RainTime;       // 파문 시계(초). timeScale = 0에서 멈춘다
            float4 _MG_RippleParams;  // x 타일링(1/m) · y 속도(회/s) · z sRGB 보정 · w 세기 배율

            // 전역 텍스처. RainWetness가 부트스트랩에서 반드시 무언가를 바인딩한다(실패 시 검정) -
            // 미바인딩 슬롯은 플랫폼마다 읽히는 값이 달라 RG가 0.5가 아니면 지면에 기운 노멀이 깔린다.
            TEXTURE2D(_MG_RippleMap);
            SAMPLER(sampler_MG_RippleMap);

            // 모래 요철(Textures/sand_n). ShorelineWaves.cs가 찾아서 넣고, 없으면 세기 0을 민다.
            TEXTURE2D(_MG_SandNormalMap);
            SAMPLER(sampler_MG_SandNormalMap);
            float _MG_SandNormalStrength;
            // 물결 자국(Textures/sand_ripple). ShorelineWaves.cs가 찾아서 넣고, 없으면 0을 민다.
            TEXTURE2D(_MG_SandRippleMap);
            SAMPLER(sampler_MG_SandRippleMap);
            float _MG_SandRippleStrength;

            // 지면 무늬(Textures/ground). ShorelineWaves.cs가 넣는다. 초지로 녹는 띠를 MGTerrain과 같은 식으로 칠한다.
            TEXTURE2D(_MG_GroundMap);
            SAMPLER(sampler_MG_GroundMap);
            float _MG_GroundMapOn; // 1 = 텍스처 있음, 0 = 예전 단색 근사

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float2 shore      : TEXCOORD1; // 물가 거리장(x = 거리 m, y = 높이 m) - 위 계약 참고
                float2 band       : TEXCOORD2; // [B57] x = 잔디선 기준 부호 높이(m). 위 계약 참고
                float2 sky        : TEXCOORD3; // [비] x = 하늘 노출도 0~1(1 = 하늘이 열림). 위 계약 참고
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float2 shore      : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float3 positionWS : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                // [비] 보간기 하나에 둘을 묶는다(x = 잔디선 기준 부호 높이 m, y = 하늘 노출도 0~1).
                // 따로 두면 이 패스의 보간기가 7개가 되어 SM2.5 상한(8개)에 바짝 붙는다.
                float3 bandSky    : TEXCOORD5; // z = 섬 메시 끝에 가까운 정도 0~1
            };

            // 연안(해안선을 따라가는) 방향의 도달 시각 변주. -1~1.
            // 파장 63m/41m라 몇 미터 안에서는 거의 상수다 - "파도가 해안선과 평행하게 밀려온다"를
            // 깨지 않으면서, 섬 전체가 한 순간에 똑같이 젖는 인공적인 동기화만 부순다.
            float MGShoreWobble(float2 p)
            {
                return 0.6 * sin(p.x * 0.099 + p.y * 0.061)
                     + 0.4 * sin(p.x * -0.043 + p.y * 0.152 + 2.1);
            }

            // ---- [비] 빗방울 파문 노멀(접선공간 xy). 지면은 거의 수평이라 그대로 월드 XZ로 쓴다 ----
            // 텍스처 계약: RG = 노멀 xy(0.5 = 평평, Unity 규약) / B = 파문별 위상 오프셋 / A = 세기 마스크.
            // 수명 곡선 t(1-t)·4는 0에서 솟아 0.5에서 최대(1.0)가 되고 1에서 0으로 닫히는 포물선이라,
            // 파문이 생겼다 사라지는 한 주기가 **경계에서 C0 연속**이다(frac이 감길 때 튀지 않는다).
            //
            // [sRGB 방어] 이 텍스처는 데이터 텍스처(0.5 = 평평)라 반드시 Linear로 임포트돼야 하는데,
            // .meta는 이 셰이더의 편집 범위 밖이다. sRGB로 임포트되면 0.5가 0.214로 읽혀 파문 영역
            // 전체가 한쪽으로 기운 판이 된다. RainWetness가 런타임에 Texture.isDataSRGB를 조회해
            // _MG_RippleParams.z에 1을 넣어 주면 여기서 pow(c, 1/2.2)로 저장값을 되돌린다
            // (0.214 → 0.496 ≈ 0.5). A 채널은 유니티가 감마 변환하지 않으므로 보정 대상이 아니다.
            //
            // 2겹을 쓰는 이유: 1024² 한 장을 3m 간격으로 깔면 반복 격자가 눈에 띈다. 타일링을 0.47배로
            // 어긋낸 둘째 겹이 그 주기를 깨뜨린다(샘플 2회 - 비가 올 때만 도는 분기 안에 있다).
            float2 MGRainRipple(float2 posXZ)
            {
                float tiling = max(_MG_RippleParams.x, 0.001);
                float speed = _MG_RippleParams.y;
                float srgb = saturate(_MG_RippleParams.z);

                float2 uv0 = posXZ * tiling;
                float4 r0 = SAMPLE_TEXTURE2D(_MG_RippleMap, sampler_MG_RippleMap, uv0);
                float3 c0 = lerp(r0.rgb, pow(saturate(r0.rgb), 1.0 / 2.2), srgb);
                float t0 = frac(_MG_RainTime * speed + c0.b);
                float2 n = (c0.rg * 2.0 - 1.0) * (r0.a * t0 * (1.0 - t0) * 4.0);

                float2 uv1 = posXZ * (tiling * 0.47) + float2(0.37, -0.23);
                float4 r1 = SAMPLE_TEXTURE2D(_MG_RippleMap, sampler_MG_RippleMap, uv1);
                float3 c1 = lerp(r1.rgb, pow(saturate(r1.rgb), 1.0 / 2.2), srgb);
                float t1 = frac(_MG_RainTime * speed * 0.83 + c1.b + 0.5);
                n += (c1.rg * 2.0 - 1.0) * (r1.a * t1 * (1.0 - t1) * 4.0);

                return n * (0.5 * max(_MG_RippleParams.w, 0.0));
            }

            // 초지 바탕색. MGTerrain.shader의 groundAlbedo와 같은 식, 같은 기본값이다(한쪽만 고치면 띠가 다시 보인다).
            // 타일 3.2m / 얼룩 90m / 얼룩 세기 0.8 / 흙빛 0.65. 분기 안에서 부르므로 미분을 밖에서 받는다.
            half3 MGGroundAlbedo(float2 xz, float2 dx, float2 dy, half turfFade, out half blade)
            {
                blade = MG_TURF_GRASS_MEAN;
                const float2x2 rot = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
                const float ka = 1.0 / 3.2;
                const float kb = 0.31 / 3.2;
                const float km = 1.0 / 90.0;
                float2 rxz = mul(rot, xz);
                float2 rdx = mul(rot, dx);
                float2 rdy = mul(rot, dy);

                half macro = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap, xz * km, dx * km, dy * km).a;
                half mid = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap,
                    rxz * (km * 5.3), rdx * (km * 5.3), rdy * (km * 5.3)).a;
                half blotch = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap,
                    xz.yx * (km * 2.37) + 0.41, dx.yx * (km * 2.37), dy.yx * (km * 2.37)).a;
                half3 a = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap, xz * ka, dx * ka, dy * ka).rgb;
                half3 b = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap, rxz * kb, rdx * kb, rdy * kb).rgb;
                half3 tex = lerp(a, b, lerp((half)0.30, (half)0.70, smoothstep(0.35, 0.65, mid)));

                half lush = saturate(macro * 0.65 + mid * 0.35);
                half3 tint = lerp(half3(1.04, 1.00, 0.80), half3(0.46, 0.66, 0.54), smoothstep(0.24, 0.56, lush));
                half3 albedo = _GroundColor.rgb * tex * lerp(half3(1, 1, 1), tint, 0.8);
                albedo *= lerp((half)1.06, (half)0.70, smoothstep(0.36, 0.60, mid * 0.6 + (1.0 - blotch) * 0.4));
                albedo = lerp(dot(albedo, half3(0.2126, 0.7152, 0.0722)).xxx, albedo, 0.86);

                half earth = smoothstep(0.58, 0.72, mid * 0.4 + blotch * 0.6) * 0.65;
                // 가까운 바닥 무늬. 옆 땅(MGTerrain)과 같은 자리에서 같은 그림이 나와야 띠가 보이지 않는다.
                UNITY_BRANCH
                if (turfFade > 0.004)
                {
                    float2 turfSlope;
                    half turfPick = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap, xz / 23.0, dx / 23.0, dy / 23.0).a;
                    half4 turf = MGTurfAlbedo(xz, dx, dy, turfPick, turfSlope);
                    blade = lerp((half)MG_TURF_GRASS_MEAN, turf.a, turfFade);
                    albedo *= lerp((half3)1.0, turf.rgb, turfFade);
                    earth = saturate(earth * (1.0 + (MG_TURF_GRASS_MEAN - turf.a) * 1.1 * turfFade));
                }
                half lum = dot(albedo, half3(0.2126, 0.7152, 0.0722));
                return lerp(albedo, lum * half3(1.45, 0.92, 0.52), earth);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);

                OUT.positionWS = positionWS;
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.shore = IN.shore;
                OUT.bandSky = float3(IN.band.x, IN.sky.x, IN.band.y);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // d = 물가까지의 수평 거리(m). + 내륙 / - 물속.
                // 거리장은 정점마다 구운 값이라 삼각형 변을 따라 곧게 꺾인다. 수 미터 물결로 흔들어 젖은 선과
                // 거품이 다각형으로 읽히지 않게 한다. 물가 근처(12m 안)에서만 흔든다.
                float2 wp = IN.positionWS.xz;
                float ragged = 0.30 * sin(wp.x * 1.13 + 1.7 * sin(wp.y * 0.61))
                    + 0.22 * sin(wp.y * 1.71 + 1.3 * sin(wp.x * 0.83 + 2.0));
                float d = IN.shore.x + ragged * saturate(1.0 - abs(IN.shore.x) / 12.0);

                float period = max(_MG_ShoreParams.x, 0.5);
                float celerity = max(_MG_ShoreParams.y, 0.2);
                half sea = saturate(_MG_SeaState.x);
                // 거칠수록 파도가 더 멀리 올라온다(잔잔 z → 거침 w).
                float reach = max(lerp(_MG_ShoreParams.z, _MG_ShoreParams.w, sea), 0.05);

                // ---- 파도 위상 ----
                // 스와시 전선은 물가에서 내륙으로 celerity(m/s)로 올라간다 → d만큼 안쪽 지점은
                // d/celerity초 늦게 같은 파형을 겪는다. 설계식
                //   phase = frac(_MG_ShoreTime / period - shoreDistance / waveSpeed)
                // 와 같은 형태이며(waveSpeed = celerity × period), 지연을 초 단위로 먼저 빼서
                // "전선이 지나간 뒤 경과 시간 tau"를 그대로 얻는다(젖음/거품 곡선이 tau의 함수다).
                float tLocal = _MG_ShoreTime - max(d, 0.0) / celerity;
                tLocal += MGShoreWobble(IN.positionWS.xz) * period * _AlongshoreWobble;
                // 전선이 매끈한 호로 올라오면 젖은 자리가 칼로 자른 듯 보인다. 모래 얼룩만큼 앞뒤로 어긋나게 해
                // 물이 혀처럼 갈라져 번지게 한다. 젖음과 거품이 같은 시간을 쓰므로 함께 어긋난다.
                half tongue = SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, wp * 0.13).a * 0.6
                    + SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, wp.yx * 0.41 + 0.3).a * 0.4;
                tLocal += (tongue - 0.5) * 0.9;
                float phase = frac(tLocal / period);   // HLSL frac은 음수에서도 0~1을 준다
                float tau = phase * period;            // 전선 통과 후 경과 시간(s)

                // ---- (1) 젖음: 비대칭 곡선 - 밀려올 때 빠르고(0.3s) 빠질 때 느리다(지수 감쇠 3s) ----
                float wetIn = max(_WetInSeconds, 0.02);
                float dryTau = max(_DryOutSeconds, 0.10);
                float rise = saturate(tau / wetIn);                          // 0 → 1 (0.3초)
                float fall = exp(-max(tau - wetIn, 0.0) / dryTau);           // 그 뒤 지수 건조
                // 직전 주기의 잔여 습기. 이게 없으면 tau가 주기 끝에서 0으로 감길 때 젖음이
                // 뚝 끊겨 물가 전체에 깜빡이는 줄이 생긴다(두 항의 max라 C0 연속이다).
                float prevCycle = exp(-(tau + period - wetIn) / dryTau);
                float wetCycle = max(rise * fall, prevCycle);

                // 도달 한계. reach를 넘는 마른 모래는 이번 파도가 닿지 않는다(가장자리 0.45m 소프트).
                float reachFade = 1.0 - smoothstep(max(reach - 0.45, 0.0), reach + 0.10, d);
                // 해수면 아래는 늘 젖어 있다(물속 모래 캡 - 반투명 바다 너머로 비친다).
                float submerged = 1.0 - smoothstep(-0.35, 0.05, d);
                float wet = saturate(max(submerged, wetCycle * reachFade));

                // ---- (2) 스와시 거품 ----
                // 전선 근처(tau가 작을 때)의 얇은 띠. 폭 ≈ 전선 속도 × _FoamLifeSeconds.
                float foamFront = saturate(1.0 - tau / max(_FoamLifeSeconds, 0.05));
                // 빠질 때 남는 잔거품 - 훨씬 약하게, 디졸브로 서서히 지워진다(backwash).
                float backwash = _BackwashFoam * exp(-max(tau - _FoamLifeSeconds, 0.0) / (dryTau * 0.6));
                float foamAmt = max(foamFront, backwash);
                // 물가 **안쪽(모래 위)** 전용. 바다 쪽 거품은 MGOcean의 깊이 거품이 담당한다(헤더 참고).
                foamAmt *= smoothstep(-0.30, 0.15, d) * reachFade * lerp(0.85, 1.20, sea);

                // 디졸브(노이즈 임계). 알파 페이드가 아니라 임계를 올려 지우므로 물이 모래에
                // 스며들듯 얼룩덜룩하게 사라진다. 텍스처가 없으면 fx = 0 → 거품 0(조용한 생략).
                float2 foamUV = IN.positionWS.xz * _FoamTiling + float2(phase * 0.07, phase * -0.04);
                half4 fx = SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, foamUV);
                // R(shore_lace): 거품 두께의 순위. 양이 줄면 막에 구멍이 커지고 실만 남아 끊어진다. MGShoreBreak과 같은 방식이다.
                half threshold = 1.0 - saturate(foamAmt * lerp(0.65, 1.0, fx.a)); // A: 큰 얼룩 - 어느 구간은 성기게
                half foam = smoothstep(threshold, threshold + _FoamDissolveSoft, fx.r);
                half3 foamCol = _FoamColor.rgb * (0.82 + 0.30 * fx.b);    // B: 미세 디테일

                // ---- 합성 ----
                // 모래색은 아키타입 sandColor(× 명도 단계)를 그대로 쓴다 - 화산암섬의 검은 모래가
                // 노래지지 않는 근거는 여기 한 줄이다(_BaseColor를 다른 색으로 덮지 않는다).
                // 무늬는 월드 좌표로 찍는다. 같은 그림을 크기와 방향이 다르게 두 번 겹쳐 반복이 눈에 띄지 않게 한다.
                const float2x2 sandRot = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
                float2 sandUvA = wp * 0.25;
                float2 sandUvB = mul(sandRot, wp) * 0.0925 + 0.37;
                half4 sandTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, sandUvA);
                half4 sandWide = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, sandUvB);
                half edge0 = SAMPLE_TEXTURE2D(_MG_GroundMap, sampler_MG_GroundMap, MG_SAND_EDGE_UV0(wp)).a;
                half edge1 = SAMPLE_TEXTURE2D(_MG_GroundMap, sampler_MG_GroundMap, MG_SAND_EDGE_UV1(wp)).a;
                half edge2 = SAMPLE_TEXTURE2D(_MG_GroundMap, sampler_MG_GroundMap, MG_SAND_EDGE_UV2(wp)).a;
                // 얼룩을 -1~1로 편다. 지면 그림이 없으면 0이다.
                half blotWide = clamp((edge0 - 0.44) * 3.2, -1.0, 1.0) * _MG_GroundMapOn;
                half blotMid = clamp((edge1 - 0.44) * 3.2, -1.0, 1.0) * _MG_GroundMapOn;
                half blotFine = clamp((edge2 - 0.44) * 3.2, -1.0, 1.0) * _MG_GroundMapOn;

                // 0.85는 sand.png의 초록 평균. 넓은 겹은 밝기만 보탠다.
                half3 sand = sandTex.rgb * lerp(1.0, sandWide.g / 0.85, 0.7) * _BaseColor.rgb;
                // 마른 모래는 거의 희고 누런 기는 약하다. 자리마다 밝기와 따뜻함이 조금씩 다르다.
                half dryLum = dot(sand, half3(0.2126, 0.7152, 0.0722));
                sand = lerp(dryLum.xxx, sand, 0.80 + 0.12 * blotMid);
                sand *= 1.0 + 0.09 * blotWide + 0.06 * blotMid;

                // 물가에서 만조선까지는 늘 축축하고 단단하다. 경계는 물이 스민 만큼 들쭉날쭉하다.
                float tide = IN.shore.y + ragged * 0.22 + 0.20 * blotMid + 0.10 * blotFine;
                half damp = (1.0 - smoothstep(0.55, 1.15, tide)) * _ShoreTone;
                half dampCore = (1.0 - smoothstep(-0.1, 0.9, tide)) * _ShoreTone;
                sand *= lerp(1.0, 0.78, damp) * lerp(1.0, 0.88, dampCore);
                half dampLum = dot(sand, half3(0.2126, 0.7152, 0.0722));
                sand = max(dampLum + (sand - dampLum) * (1.0 + 0.06 * damp), 0.0) * lerp(half3(1.0, 1.0, 1.0), half3(1.05, 0.985, 0.95), damp);
                // 만조선: 마지막 물이 두고 간 검불과 부스러기가 끊어진 줄로 남는다.
                float wrack = (tide - 1.22) / 0.085;
                sand *= 1.0 - 0.30 * exp(-wrack * wrack) * smoothstep(0.35, 0.75, edge2 + 0.35 * blotMid) * _ShoreTone;

                // [B57] 모래 → 초지 색 전이. band = 잔디/모래 경계선 기준 부호 높이(m)이고 캡은
                // 경계선 아래(음수)에만 존재한다. 경계선에서 1(= 완전한 초지색), _GrassFadeHeight
                // 만큼 아래로 내려가면 0(= 순수 모래)이 되도록 smoothstep으로 섞는다.
                //   · 경계선에서 캡 색 = 지형 본체/초지 캡 색이라 **잘린 가장자리가 색 단차로
                //     읽히지 않는다** - 절단(기하)·전이대(잔디)에 이은 3층 방어의 마지막 층이다.
                //   · 초지색에도 모래 텍스처의 밝기 변화를 남긴다. 그대로 단색을 깔면 전이 구간만
                //     평평해져 오히려 눈에 띈다(B10에서 배운 것과 같은 함정).
                //   · 계수 0.55 + 0.32·g의 근거(실측): 지형 본체는 groundColor × leaf.png인데
                //     leaf의 평균 밝기가 0.82, sand.png의 G 평균이 0.85다. 0.55 + 0.32×0.85 = 0.82로
                //     **평균이 정확히 맞는다** - 단순히 텍스처를 그대로 곱하면(평균 0.85~1.14) 경계에
                //     3~34% 밝은 초록 테가 생긴다. 결(std)은 leaf의 3%에 대해 1.5%로 조금 얕다.
                //   · _GrassFadeHeight = 0(기본값 = 거리장을 안 구운 캡)이면 step이 0을 곱해
                //     페이드가 통째로 꺼진다 - 분기 없는 무동작 폴백이다.
                // 모래와 풀이 곧장 맞닿으면 인조 잔디를 잘라 깐 것처럼 보인다. 사이에 마른 흙을 깔고, 풀은 손바닥만 한
                // 무더기로 끊어지며 드물어지게 한다. 경계선에서는 늘 완전한 초지색이다. 식은 MGSandEdge.hlsl에 있다.
                half toGround = 0.0;
                half grass = 0.0;
                half edge = MGSandEdge(IN.bandSky.x, _GrassFadeHeight, edge0, edge1, _MG_GroundMapOn);
                half groundWet = saturate((half)_MG_Wetness);
                half groundFlat = smoothstep(0.86, 0.985, (half)normalize(IN.normalWS).y);
                float2 wpDx = ddx(wp);
                float2 wpDy = ddy(wp);
                float2 tuftUV = MGSandEdgeTuftUV(wp);
                float2 tuftDx = ddx(tuftUV);
                float2 tuftDy = ddy(tuftUV);
                UNITY_BRANCH
                if (edge > 0.002)
                {
                    half nearFade = MGTurfFade(IN.positionWS);
                    half blade = MG_TURF_GRASS_MEAN;
                    // [표면·지형 8e8948b] 초지 무늬 평균이 약 12% 짙어져(계산값) 0.82 → 0.72로 함께 내렸다.
                    half3 ground = _GroundColor.rgb * (0.48 + 0.28 * sandTex.g);
                    half tuftMap = 0.45;
                    if (_MG_GroundMapOn > 0.5)
                    {
                        ground = MGGroundAlbedo(wp, wpDx, wpDy, nearFade, blade);
                        tuftMap = SAMPLE_TEXTURE2D_GRAD(_MG_GroundMap, sampler_MG_GroundMap, tuftUV, tuftDx, tuftDy).a;
                    }
                    grass = MGSandEdgeGrass(edge, edge2, tuftMap, blade, sandTex.a, nearFade * _MG_GroundMapOn);
                    half soilAmount = MGSandEdgeSoil(edge, edge2, tuftMap, sandTex.a) * 0.90;

                    // 흙의 밝기는 그 섬의 모래와 지면에서 가져온다. 검은 모래 섬에서도 흙만 튀지 않는다.
                    half soilLum = lerp(dot(sand, half3(0.2126, 0.7152, 0.0722)), dot(ground, half3(0.2126, 0.7152, 0.0722)), 0.45);
                    half3 soil = soilLum * half3(1.40, 0.93, 0.54) * (0.34 + 0.62 * sandTex.a);
                    // 드문 풀은 말라서 누렇다. 초록에 누런색을 곱하면 형광 연두가 되므로, 밝기만 남기고 짚색으로 옮긴다.
                    half3 straw = dot(ground, half3(0.2126, 0.7152, 0.0722)) * half3(1.12, 0.81, 0.24);
                    ground = lerp(ground, straw, 0.78 * (1.0 - smoothstep(0.40, 1.0, edge)));

                    toGround = max(grass, soilAmount);
                    ground = lerp(soil, ground, grass / max(toGround, 0.001));
                    // 비 젖음도 옆 땅과 같게 한다: SurfaceWetness의 0.70배에 MGTerrain의 경사별 배율을 곱한다.
                    ground *= lerp(1.0, 0.70 * lerp(1.18, 0.92, groundFlat), groundWet);
                    sand = lerp(sand, ground, toGround);
                }

                // 초지 쪽으로 넘어간 구간은 젖은 모래도 거품도 아니다(잔디 위로 물이 올라오면
                // 거품 띠가 초록 위에 뜬다). 도달거리 컷이 대부분 막지만 경사가 급한 섬에서는
                // 잔디선이 도달거리 안에 들어올 수 있어 여기서 한 번 더 죽인다.
                half landMask = (half)(1.0 - toGround);
                wet *= landMask;
                foam *= landMask;

                // ---- [비] 비 젖음 ----
                // 하늘 노출도. 채널을 굽지 않은 캡(_SkyBaked = 0)은 하늘이 전부 열린 것으로 본다.
                half skyOpen = lerp((half)1.0, saturate((half)IN.bandSky.y), (half)saturate(_SkyBaked));
                // landMask를 곱하는 이유: 초지로 넘어간 구간의 젖음은 위의 ground가 옆 땅(MGTerrain)과 같은
                // 식으로 이미 받았다. 여기서 모래의 젖음까지 겹치면 잔디선에 어두운 테두리가 생긴다.
                half rainWet = saturate((half)_MG_Wetness) * skyOpen * _RainWetMax * landMask;

                // ★ max 합성 ★ 둘 다 같은 _WetDarken을 향하는 같은 축이라 곱/합이면 이중으로
                // 어두워진다(0.6² = 0.36). max면 어느 쪽이 켜져도 상한이 정확히 한 번 걸린다.
                float wetAll = max(wet, (float)rainWet);

                // 젖은 모래는 어두워지면서 색이 짙어진다(알갱이 사이의 물이 빛을 더 오래 머물게 한다). 마른 모래가
                // 희어진 만큼 채도를 1.20배로 되살려 젖은 자리에 갈색이 남게 한다. 밝기는 그대로다.
                half sandLum = dot(sand, half3(0.2126, 0.7152, 0.0722));
                half3 wetSand = max(sandLum + (sand - sandLum) * 1.20, 0.0) * _WetDarken;
                half3 albedo = lerp(sand, wetSand, wetAll);
                // 깊어질수록 해저 바닥(SeabedGenerator.UnderwaterSandColor)과 같은 색이 된다. 섬 밑동이 끝나는 원을 따라
                // 모래색이 뚝 끊겨 보였다. 물가의 색은 그대로다.
                half deep = max(1.0 - smoothstep(-3.0, -0.9, IN.shore.y), saturate(IN.bandSky.z) * (1.0 - smoothstep(-1.1, -0.6, IN.shore.y))) * _ShoreTone;
                albedo = lerp(albedo, sandTex.rgb * half3(0.204, 0.180, 0.117), deep);
                half smoothness = lerp(_DrySmoothness, _WetSmoothness, wetAll);
                albedo = lerp(albedo, foamCol, foam);
                smoothness = lerp(smoothness, 0.30, foam);               // 거품은 젖은 모래만큼 반짝이지 않는다

                // ---- 라이팅: 메인 라이트 램버트(그림자 수신) + SH 앰비언트 + 블린-퐁 스페큘러 ----
                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord, IN.positionWS, half4(1, 1, 1, 1));
                float3 normalWS = normalize(IN.normalWS);
                float3 baseNormalWS = normalWS;

                // ---- 모래 요철 ----
                // 해변은 거의 수평이라 접선공간 xy를 월드 XZ로 바로 더한다.
                // 물에 젖거나 축축한 모래는 다져져 매끈하고, 거품 아래와 먼 곳에서는 요철이 사라진다.
                half hollow = 1.0;
                UNITY_BRANCH
                if (_MG_SandNormalStrength > 0.001)
                {
                    // 분기 안이라 미분을 직접 넘긴다. 색 그림과 같은 좌표로 읽어야 알갱이와 요철이 맞는다.
                    half soft = (1.0 - 0.60 * damp) * (1.0 - 0.75 * wetAll);
                    float2 gA = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_MG_SandNormalMap, sampler_MG_SandNormalMap,
                        sandUvA, wpDx * 0.25, wpDy * 0.25)).xy;
                    float2 gB = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_MG_SandNormalMap, sampler_MG_SandNormalMap,
                        sandUvB, mul(sandRot, wpDx) * 0.0925, mul(sandRot, wpDy) * 0.0925)).xy;
                    float2 g = (gA * (0.80 + 0.30 * blotMid) + mul(gB, sandRot) * (0.75 - 0.35 * blotWide)) * soft;
                    hollow = 1.0 - 0.32 * saturate(1.0 - sandTex.a * 2.0) * soft - 0.22 * saturate(1.0 - sandWide.a * 2.0) * soft;

                    // 물결 자국은 온 해변이 아니라 바람 맞는 마른 자리 몇 군데와 얕은 물속에만 있다.
                    half ripple = smoothstep(0.10, 0.80, blotWide * 0.7 + blotMid * 0.45) * 0.8 * (1.0 - damp);
                    ripple = max(ripple, (1.0 - smoothstep(-0.55, -0.10, IN.shore.y)) * 0.8) * _MG_SandRippleStrength;
                    // 24도쯤 돌리고 크게 휘어 자로 그은 줄로 보이지 않게 한다.
                    const float2x2 windRot = float2x2(0.9135, -0.4067, 0.4067, 0.9135);
                    float2 bend = float2(0.0, 0.16 * sin(wp.x * 0.37 + 1.3 * sin(wp.y * 0.21)) + 0.07 * sin(wp.x * 1.1 + wp.y * 0.6));
                    float2 r2 = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_MG_SandRippleMap, sampler_MG_SandRippleMap,
                        (mul(windRot, wp) + bend) / 3.0, mul(windRot, wpDx) / 3.0, mul(windRot, wpDy) / 3.0)).xy;
                    g += mul(r2, windRot) * ripple;

                    float bump = _MG_SandNormalStrength * (1.0 - foam) * (1.0 - grass) // 흙에는 모래의 요철을 남긴다
                        * saturate(1.0 - distance(IN.positionWS, GetCameraPositionWS()) / 90.0);
                    normalWS = normalize(normalWS + float3(g.x, 0.0, g.y) * bump);
                    hollow = lerp(1.0, hollow, saturate(bump));
                }

                // ---- [비] 빗방울 파문 ----
                // 분기 조건을 **전역 하나**로만 잡는 것이 중요하다. _MG_RainIntensity는 드로우콜
                // 전체에서 상수라 워프가 갈라지지 않는다(비가 안 오는 동안 샘플 2회가 통째로 빠진다).
                // 세기 자체는 분기 안에서 픽셀별로 곱한다(젖은 곳·하늘이 열린 곳에만 파문이 뜬다).
                UNITY_BRANCH
                if (_MG_RainIntensity > 0.001)
                {
                    // 거품 위에는 얹지 않는다(흰 막이 이미 표면을 덮었다).
                    float rippleAmt = saturate(_MG_RainIntensity) * (float)skyOpen * wetAll
                        * (1.0 - (float)foam);
                    float2 rn = MGRainRipple(IN.positionWS.xz) * (_RainRippleStrength * rippleAmt);
                    normalWS = normalize(normalWS + float3(rn.x, 0.0, rn.y));
                }
                half ndotl = saturate(dot(normalWS, mainLight.direction));
                half shadow = mainLight.shadowAttenuation;

                half3 ambient = SampleSH(normalWS);
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(IN.positionCS.xy / _ScaledScreenParams.xy);
                    ambient *= ao.indirectAmbientOcclusion;
                    mainLight.color *= ao.directAmbientOcclusion;
                #endif
                half3 color = albedo * hollow * (ambient + mainLight.color * (ndotl * shadow));

                float3 viewDir = normalize(GetCameraPositionWS() - IN.positionWS);
                float3 halfDir = normalize(viewDir + mainLight.direction);
                half specPower = exp2(smoothness * 10.0 + 1.0);
                // 세기에 smoothness를 한 번 더 곱한다 - 마른 모래(0.05)는 사실상 무광,
                // 젖은 모래(0.62)에서만 물기 하이라이트가 뜬다.
                half spec = pow(saturate(dot(normalWS, halfDir)), specPower)
                    * _SpecularStrength * smoothness;
                color += mainLight.color * (spec * shadow) * step(0.001, ndotl);

                // ---- 초지로 넘어간 구간의 하늘 반사 ----
                // 옆 땅은 URP PBR이라 젖을수록 하늘을 비춘다. 같은 식(환경 BRDF)을 더해야 띠만 다르게 보이지 않는다.
                // 매끈함(×0.25)과 반사율(0.012)은 MGTerrain의 웅덩이가 아닌 땅 값이다(표면·지형 8a75da0).
                UNITY_BRANCH
                if (toGround > 0.01)
                {
                    half gs = lerp(0.15, 0.50, groundWet) * 0.25; // 0.50 = SurfaceWetness.WetSmoothness
                    half rough = (1.0 - gs) * (1.0 - gs);
                    half4 genc = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap, sampler_GlossyEnvironmentCubeMap,
                        reflect(-viewDir, normalWS), PerceptualRoughnessToMipmapLevel(1.0 - gs));
                    half gf = pow(1.0 - saturate(dot(normalWS, viewDir)), 4.0);
                    color += DecodeHDREnvironment(genc, _GlossyEnvironmentCubeMap_HDR)
                        * (lerp(0.012, saturate(gs + 0.012), gf) / (rough * rough + 1.0) * toGround);
                }

                // ---- 젖은 모래의 하늘 반사 ----
                // 물막이 남은 모래는 스치는 각에서 하늘을 비춘다. 요철이 아니라 원래 지형 노멀을 쓴다
                // (물막은 요철을 덮는다). 마른 모래와 거품 위에서는 0이다.
                // 비에 젖기만 한 모래는 물이 고인 물가의 절반만 비춘다.
                half film = saturate(max(wet * wet, 0.5 * rainWet * rainWet) * (1.0 - foam)) * step(0.0, d + 0.35);
                UNITY_BRANCH
                if (film > 0.01)
                {
                    // 물막은 평평하게 고이므로 위쪽을 섞는다. 지형 삼각형마다 반사가 끊기는 것도 함께 줄어든다.
                    float3 filmNormalWS = normalize(lerp(baseNormalWS, float3(0.0, 1.0, 0.0), 0.75));
                    float3 r = reflect(-viewDir, filmNormalWS);
                    r.y = abs(r.y);
                    half4 enc = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap, sampler_GlossyEnvironmentCubeMap,
                        r, PerceptualRoughnessToMipmapLevel(0.22));
                    half3 sky = DecodeHDREnvironment(enc, _GlossyEnvironmentCubeMap_HDR);
                    // 스치는 각에서도 35%까지만 비춘다. 그 이상이면 젖은 모래의 갈색이 하늘색에 묻힌다.
                    half fres = 0.02 + 0.33 * pow(1.0 - saturate(dot(filmNormalWS, viewDir)), 5.0);
                    color = lerp(color, sky, fres * film);
                }

                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
        // SSAO(DepthNormals)와 바다의 물 기둥 계산이 모래 캡을 보도록 깊이 패스 두 개를 둔다.
        // ShadowCaster는 여전히 없다(지면에서 8cm 뜬 덮개의 자기 그림자는 얼룩이 된다).
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 DepthVert(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS.xyz);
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

            HLSLPROGRAM
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct DNVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
            };

            DNVaryings DepthNormalsVert(float4 positionOS : POSITION, float3 normalOS : NORMAL)
            {
                DNVaryings OUT;
                OUT.positionCS = TransformObjectToHClip(positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(normalOS);
                return OUT;
            }

            half4 DepthNormalsFrag(DNVaryings IN) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    // Fallback Off: 깊이 패스를 아래에서 직접 그리므로 Lit 패스에 기대지 않는다.
    Fallback Off
}
