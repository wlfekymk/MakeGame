// MGGrass v2 - Graphics.RenderMeshInstanced로 그리는 인스턴싱 잔디 전용 URP 셰이더.
//
// GrassFieldSystem이 Resources.Load<Shader>("Shaders/MGGrass")로 로드해 잔디/꽃 머티리얼에 쓰고,
// 로드가 실패하면 시스템 쪽에서 잔디 전체 생략으로 폴백한다(게임은 이 셰이더 없이도 돌아가야
// 한다 - MGOcean/MGKelpSway와 같은 폴백 계약).
//
// v2 변경(알파 컷아웃 카드 텍스처):
//  * _BaseMap(grass_card, 2×2 아틀라스) 샘플 + clip(alpha - 문턱) 컷아웃. 카드 한 장에 풀잎
//    수십 가닥이 그려져 있어 같은 인스턴스 수로 밀도감이 크게 오른다. 텍스처를 안 꽂으면
//    기본 "white"라 알파 1(클립 통과)·RGB 1이 되어 v1의 틴트 그라데이션 렌더로 자연 폴백한다.
//  * 아틀라스 셀 선택: 정점에서 인스턴스 월드 원점 해시로 잔디 3셀 중 택1
//    (0=(0,0) 촘촘한 초록 / 1=(1,0) 성긴+이삭 / 2=(0,1) 마른 풀 - UV를 0.5 스케일+오프셋).
//    _CellOverride(-1=해시 선택, 0~3=고정)로 꽃 머티리얼이 3=(1,1) 분홍 꽃 스파이크를 고정한다.
//  * 색 = 텍스처 색 × 틴트. 기존 _RootColor→_TipColor 그라데이션(+마른 풀/명도 지터)은
//    _TintStrength(0~1)로 흰색과 보간한 "틴트 승수"로 완화 적용한다 - 텍스처가 이미 뿌리→끝
//    색을 갖고 있으니 틴트는 톤 조절용이다. 꽃 머티리얼은 _TintStrength 0으로 틴트를 끈다.
//  * 원거리 밉에서 알파가 뭉개져 컷아웃이 사라지는 문제 완화: 카메라 거리로 clip 문턱을
//    0.5(40m 이내)→0.3(150m 밖)으로 보간한다(정점 1회 계산, 프래그먼트는 clip 한 번).
//
// v3 추가(음영 - 아틀라스 v3 텍스처와 한 쌍):
//  * 스페큘러 시트: 메인 라이트 블린-퐁 pow(N·H, 24) × UV.y 가중 × _SheenStrength(0.35) -
//    풀끝이 햇빛 각도에서 띠 모양으로 반짝인다.
//  * 투과(백라이트): saturate(-V·L)² × UV.y 가중 × _TranslucencyStrength(0.4) × 알베도 ×
//    라이트 색 가산 - 역광에서 풀끝이 비쳐 보인다.
//  * 인스턴스 색상(hue) 변주: 원점 해시 h(±6%)로 R×(1+h)·B×(1-h) 채널 승수(노랑↔청록 근사
//    회전, G 고정) - 기존 명도 지터에 더해 균일한 초록 카펫 느낌을 부순다.
//  * 원거리 페이드: clip 문턱을 150→300m에서 +1.0까지 올려 알파 높은 텍셀부터 차례로
//    사라진다 - GrassFieldSystem의 300m 하드 컷과 이어져 팝이 없다.
//
// 유지되는 설계 계약(GrassFieldSystem 쪽과 맞물린다):
//  * 카드 메시: 세로 쿼드 2~3장 교차(피벗 밑동, UV.y = 0(뿌리)~1(끝)). 높이 변주는 인스턴스 행렬
//    스케일로 들어온다 - 셰이더는 UV.y 가중만 쓰므로 스케일과 무관하게 "뿌리 고정, 끝이 크게"
//    굽는 형태가 유지된다(MGKelpSway의 y² 가중과 같은 발상, 기준만 UV).
//  * 인스턴싱: multi_compile_instancing + UNITY_VERTEX_INPUT_INSTANCE_ID / UNITY_SETUP_INSTANCE_ID.
//    RenderMeshInstanced 경로에서 UNITY_MATRIX_M이 인스턴스별 행렬로 풀린다(URP 17).
//    퍼 인스턴스 커스텀 데이터는 받지 않는다 - 셀/색 지터도 인스턴스 행렬의 월드 원점 해시뿐.
//  * 정점 바람: UV.y² 가중(뿌리 고정) × 월드 XZ 기반 스크롤 사인 3겹(파장 18m + 4m + 교차
//    플러터). 위상은 카드 원점(피벗) 기준 - 한 포기는 통째로 굽는다(MGKelpSway의 찢김 방지).
//    진폭 끝 기준 합계 ~0.12m × _WindStrength × 전역 세기. 콜라이더 없는 순수 장식이라
//    판정과 안 어긋난다.
//  * 방향·세기·위상은 **전역 _MG_Wind(WindSystem)** 에서 온다. 예전에는 셰이더 안의 상수였고,
//    그래서 폭풍이 와도 잔디는 잔잔했다. 지금은 바다·해초·비와 같은 바람 하나를 쓴다.
//    세기가 0.8을 넘으면 흔들림 위에 **눕는 성분(lean)** 이 얹힌다 - 사인만으로는 폭풍이
//    "빨리 흔들리는 잔잔한 바람"으로밖에 보이지 않는다.
//  * 밟힘: 원점과 _MG_PlayerPos의 수평 거리 < _TrampleRadius면 끝을 플레이어 반대 방향으로
//    밀고 눕힌다(부드러운 falloff, UV.y 가중). 눌린 만큼 바람은 죽인다.
//  * 시간은 셰이더 내장 _Time을 쓰지 않는다. 평소에는 _MG_Wind.w(WindSystem이 세기를 적분한
//    누적 위상)를 쓰고, 전역이 비어 있을 때만 _MG_WindTime(GrassFieldSystem이 넣는 Time.time)으로
//    되돌아간다. 둘 다 Time.timeScale = 0에서 멈추는 프로젝트 관례를 지킨다(MGOcean _MG_WaveTime과 동일).
//    _MG_PlayerPos도 C#이 매 프레임 넣는다(기본값은 지하 -10000이라 주입 전엔 밟힘이 없다).
//  * 라이팅: 메인 라이트 램버트 + SH 앰비언트 + URP 포그. Cull Off 양면 - 뒷면은
//    SV_IsFrontFace로 노멀을 뒤집고, 잔디 노멀은 위쪽으로 절반 굽혀 카드 명암 끊김을 편다.
//  * ShadowCaster/DepthOnly 패스는 넣지 않는다(수만 포기 그림자 캐스팅은 비용만 크다 -
//    MGOcean의 "패스 생략 - 우아한 열화"와 같은 선택).
//  * CBUFFER(UnityPerMaterial)에 Properties 스칼라/색/벡터 전부 - SRP Batcher 호환
//    (텍스처 오브젝트 자체는 CBUFFER 밖이 규칙이다).
Shader "MG/Grass"
{
    Properties
    {
        _BaseMap("잔디 카드 텍스처(2×2 아틀라스, 알파 컷아웃)", 2D) = "white" {}
        // [v4] 기본값 = 지형 초지색 MeadowGreen(0.541, 0.659, 0.310)의 어두운 변주 -
        // 카드 밑동이 지면색에 녹아들어 밑동-지면 색 틈이 사라진다.
        _RootColor("뿌리 틴트(채도를 낮춘 지면색의 어두운 변주)", Color) = (0.315, 0.362, 0.228, 1)
        _TipColor("끝 틴트(밝은 초록)", Color) = (0.498, 0.602, 0.381, 1)
        _DryTint("마른 풀 틴트(지터 혼합 목표)", Color) = (0.55, 0.52, 0.26, 1)
        _TintStrength("틴트 세기(0 = 텍스처 원색, 1 = 풀 틴트)", Range(0.0, 1.0)) = 0.65
        _SheenStrength("스페큘러 시트 세기(풀끝 블린-퐁 하이라이트)", Range(0.0, 1.0)) = 0.35
        _TranslucencyStrength("투과(백라이트) 세기(역광 비침)", Range(0.0, 1.0)) = 0.4
        _CellOverride("아틀라스 셀(-1 = 원점 해시로 잔디 3셀 택1, 0~3 = 고정)", Float) = -1.0
        _WindStrength("바람 세기(1 = 끝 진폭 0.12m)", Range(0.0, 2.0)) = 1.0
        _TrampleRadius("밟힘 반경(m)", Float) = 1.2
        _NearFadeEnd("이 거리(m)에서 키가 0이 된다(가까운 곳에만 더하는 풀). 0 = 끔", Float) = 0.0
        // [바닥 잔풀] 카드가 아니라 메시로 만든 짧은 풀. 한 묶음에 여러 가닥이 들어 있어, 가닥마다 제 밑동(UV1)을 기준으로
        // 흔들리고 눕고 색이 갈린다. 색은 그 자리의 지면색에서 온다.
        _Turf("바닥 잔풀 방식(0 = 카드, 1 = 가닥 메시, 2 = 솟은 포기)", Float) = 0.0
        _TurfGround("잔풀이 깔리는 지면색(지형 재질의 색)", Color) = (0.5, 0.6, 0.4, 1)
        _MG_WindTime("바람 시간(C#이 매 프레임 Time.time을 넣는다)", Float) = 0.0
        _MG_PlayerPos("플레이어 월드 위치(C#이 매 프레임 넣는다)", Vector) = (0, -10000, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // 얇은 카드의 뒷면도 그린다(잔디밭은 어느 방향에서든 보인다).
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            // RenderMeshInstanced 경로 필수 - 인스턴싱 배리언트가 없으면 전 포기가 원점에 겹친다.
            #pragma multi_compile_instancing
            // 나무·바위·건물 그림자를 풀밭도 받는다(없으면 그림자가 풀 위에서만 끊겨 풀이 떠 보인다).
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            // SRP Batcher 호환: Properties의 스칼라/색/벡터는 전부 UnityPerMaterial 안에 둔다.
            CBUFFER_START(UnityPerMaterial)
                half4 _RootColor;
                half4 _TipColor;
                half4 _DryTint;
                half _TintStrength;
                half _SheenStrength;
                half _TranslucencyStrength;
                float _CellOverride;
                half _WindStrength;
                float _TrampleRadius;
                float _NearFadeEnd;
                float _Turf;
                half4 _TurfGround;
                float _MG_WindTime;
                float4 _MG_PlayerPos;
            CBUFFER_END

            // ── 전역 바람 ────────────────────────────────────────────────────────────
            // WindSystem이 매 프레임 Shader.SetGlobalVector로 넣는다.
            //   xy = 방향(정규화된 월드 XZ), z = 세기(1 = 산들바람), w = 누적 위상
            //
            // **CBUFFER(UnityPerMaterial) 밖에 선언한다.** 그 안은 머티리얼이 소유하는 값 자리이고,
            // 안에 넣으면 SetGlobalVector가 머티리얼 값에 가려 먹지 않는다(SRP Batcher 규약).
            //
            // 위상(w)이 시간이 아니라 **세기를 적분한 값**인 이유는 WindSystem 주석에 있다:
            // 시간×세기로 스크롤하면 세기가 바뀌는 순간 패턴이 순간이동한다.
            float4 _MG_Wind;

            // 바닥 잔풀이 읽는 전역: 지면 얼룩(ShorelineWaves가 넣는다)과 비 젖음(RainWetness).
            TEXTURE2D(_MG_GroundMap);
            SAMPLER(sampler_MG_GroundMap);
            float _MG_GroundMapOn;
            float _MG_Wetness;

            // 월드 xz의 지면색과 흙이 드러난 정도(a). MGTerrain의 지면색 식에서 잔무늬만 평균값으로 바꾼 것이다.
            // MGTerrain, MGShoreline(MGGroundAlbedo)과 함께 고친다.
            half4 MGTurfGroundColor(float2 xz)
            {
                const float2x2 rot = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
                const float km = 1.0 / 90.0;
                half macro = SAMPLE_TEXTURE2D_LOD(_MG_GroundMap, sampler_MG_GroundMap, xz * km, 0).a;
                half mid = SAMPLE_TEXTURE2D_LOD(_MG_GroundMap, sampler_MG_GroundMap, mul(rot, xz) * (km * 5.3), 0).a;
                half blotch = SAMPLE_TEXTURE2D_LOD(_MG_GroundMap, sampler_MG_GroundMap, xz.yx * (km * 2.37) + 0.41, 0).a;
                half lush = saturate(macro * 0.65 + mid * 0.35);
                half3 tint = lerp(half3(1.04, 1.00, 0.80), half3(0.46, 0.66, 0.54), smoothstep(0.24, 0.56, lush));
                half3 c = _TurfGround.rgb * half3(0.618, 0.670, 0.491) * lerp(half3(1, 1, 1), tint, 0.8);
                c *= lerp((half)1.06, (half)0.70, smoothstep(0.36, 0.60, mid * 0.6 + (1.0 - blotch) * 0.4));
                c = lerp(dot(c, half3(0.2126, 0.7152, 0.0722)).xxx, c, 0.86);
                half earth = smoothstep(0.58, 0.72, mid * 0.4 + blotch * 0.6);
                return lerp(half4(_TurfGround.rgb * half3(0.42, 0.50, 0.33), 0.0), half4(c, earth), saturate(_MG_GroundMapOn));
            }

            // ── [실사감 F3] 크리처 밟힘 ─────────────────────────────────────────────
            // xyz = 월드 위치, w = 반경(m). w <= 0 이면 빈 칸이다.
            // GrassFieldSystem이 매 프레임 SetGlobalVectorArray로 **여덟 칸 전부** 채운다 -
            // 일부만 채우면 나머지 칸이 미정의 값으로 남아 잔디가 엉뚱한 곳에서 눕는다.
            // 전역이므로 CBUFFER(UnityPerMaterial) 밖이다(_MG_Wind와 같은 이유).
            #define MG_BENDER_COUNT 8
            float4 _MG_Benders[MG_BENDER_COUNT];

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            // ---- 바람장: 바람 방향을 따라 흐르는 스크롤 사인 3겹. 진폭 배분 합 1 → 끝 기준
            //      합계 진폭이 곧 MG_WIND_AMP(0.12m) × _WindStrength × 전역 세기가 된다. ----
            // 1겹: 파장 18m의 큰 물결(k = 2π/18). 전파 속도 ~3.5m/s → ω = k·c ≈ 1.22rad/s.
            // 2겹: 파장 4m의 잔떨림(k = 2π/4). 전파 속도 ~2m/s → ω ≈ 3.14rad/s.
            // 3겹: 1겹과 직교 방향의 약한 플러터 - 한 방향 사인만의 "줄 맞춰 흔들림"을 부순다.
            //
            // 세 겹의 방향은 예전에는 상수였다. 지금은 전역 바람 방향에서 유도한다:
            // 1겹 = 바람 방향, 2겹 = 거기서 20° 튼 방향, 3겹 = 직교. 방향 간의 각도 관계는
            // 그대로 유지되므로 예전과 같은 그림이 나오고, 바람이 돌면 셋이 함께 돈다.
            #define MG_WIND_AMP  0.12
            #define MG_WIND_ROT2 float2(0.940, 0.342)   // cos20°, sin20°
            #define MG_WIND_K1 0.349
            #define MG_WIND_K2 1.571
            #define MG_WIND_K3 0.897
            #define MG_WIND_W1 1.22
            #define MG_WIND_W2 3.14
            #define MG_WIND_W3 2.05
            #define MG_WIND_A1 0.55
            #define MG_WIND_A2 0.30
            #define MG_WIND_A3 0.15

            // 원점 XZ → 0~1 해시. 퍼 인스턴스 데이터 없이 셀/색 지터를 만드는 표준 정점 해시.
            float MGHash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            // 매크로 변주용 저주파 값 노이즈(파장 MG_MACRO_WAVELENGTH).
            //
            // 왜 필요한가: 지금 있는 색 지터는 전부 **포기 단위 고주파**다. 가까이서 보면 포기마다
            // 색이 다르지만, 30m만 떨어져도 평균으로 뭉개져 한 톤짜리 초록 카펫이 된다. 조사에서
            // "매크로 + 마이크로 이중 스케일"을 4순위로 꼽은 것이 정확히 이 문제다.
            // 텍스처를 쓰지 않는 이유: 정점 셰이더에서 해시 4번이면 되고, 잔디용 텍스처를 하나
            // 더 만들면 그것대로 로드·메모리·메타 파일이 따라온다.
            #define MG_MACRO_WAVELENGTH 26.0
            float MGMacro(float2 p)
            {
                float2 g = p / MG_MACRO_WAVELENGTH;
                float2 i = floor(g);
                float2 f = frac(g);
                f = f * f * (3.0 - 2.0 * f);   // smoothstep - 선형이면 격자 줄무늬가 보인다

                float a = MGHash(i);
                float b = MGHash(i + float2(1.0, 0.0));
                float c = MGHash(i + float2(0.0, 1.0));
                float d = MGHash(i + float2(1.0, 1.0));

                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float2 root       : TEXCOORD1; // 바닥 잔풀에서만: 이 가닥의 밑동(묶음 안의 xz)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // xy = 아틀라스 UV(0.5 스케일 + 셀 오프셋), z = 원래 UV.y(틴트 그라데이션용),
                // w = 거리 보간된 알파 clip 문턱(0.5→0.3).
                float4 uvData     : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                // 지터(마른 풀 혼합 + 명도) 적용이 끝난 뿌리/끝 틴트 - 프래그먼트는 lerp만 한다.
                half3 rootCol     : TEXCOORD2;
                half3 tipCol      : TEXCOORD3;
                float fogFactor   : TEXCOORD4;
                // 스페큘러 시트/투과의 시선 벡터 계산용 - 프래그먼트에서 카메라와 뺄셈 1회.
                float3 positionWS : TEXCOORD5;
                float  gust       : TEXCOORD6; // 돌풍 얼룩 0~1. 누운 풀이 하늘빛을 받아 밝아지는 띠에 쓴다
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                // 인스턴스 행렬 셋업 - 이 아래의 UNITY_MATRIX_M/TransformObjectToWorld가
                // RenderMeshInstanced의 인스턴스별 행렬로 풀린다.
                UNITY_SETUP_INSTANCE_ID(IN);

                // 카드 원점(밑동) 월드 위치 - 모델 계약상 피벗이 밑동이다. 위상/밟힘/지터의 기준.
                float3 originWS = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);

                // 바닥 잔풀은 묶음이 아니라 가닥이 한 포기다. 흙이 드러난 자리에서는 키가 줄어 바닥이 보인다.
                half4 turfGround = 0.0;
                float3 tuftWS = originWS; // 포기의 가운데. 색과 사라지는 거리는 잎이 아니라 포기마다 갈린다
                if (_Turf > 1.5)
                {
                    // 솟은 포기: 흙이 드러난 자리에서는 열에 아홉이 밑동으로 줄어 없어진다.
                    originWS = TransformObjectToWorld(float3(IN.root.x, 0.0, IN.root.y));
                    turfGround = MGTurfGroundColor(tuftWS.xz);
                    positionWS = lerp(positionWS, originWS, saturate(turfGround.a * 1.5) * step(MGHash(tuftWS.xz + 5.3), 0.9));
                }
                else if (_Turf > 0.5)
                {
                    originWS = TransformObjectToWorld(float3(IN.root.x, 0.0, IN.root.y));
                    turfGround = MGTurfGroundColor(originWS.xz);
                    positionWS = lerp(positionWS, originWS, turfGround.a * (0.55 + 0.45 * MGHash(originWS.xz + 5.3)));
                }

                // 가까운 곳에만 더하는 풀은 멀어질수록 밑동으로 줄어들어, 40m 경계에서 툭 나타나지 않는다.
                if (_Turf > 1.5)
                {
                    float fadeEnd = _NearFadeEnd * (0.72 + 0.28 * MGHash(tuftWS.xz + 71.9));
                    positionWS = lerp(positionWS, originWS, smoothstep(fadeEnd * 0.8, fadeEnd, distance(tuftWS, GetCameraPositionWS())));
                }
                else if (_NearFadeEnd > 0.0)
                    positionWS = lerp(positionWS, originWS, smoothstep(_NearFadeEnd * 0.65, _NearFadeEnd,
                        distance(originWS, GetCameraPositionWS())));

                // UV.y² 가중: 뿌리(0) 고정, 끝(1) 최대. 인스턴스 스케일 높이 변주와 무관하게 성립.
                float tipW = IN.uv.y * IN.uv.y;

                // ---- 밟힘: 원점-플레이어 수평 거리 기반. 카드 단위로 통째로 눕는다. ----
                float2 toPlayer = originWS.xz - _MG_PlayerPos.xz;
                float dist = length(toPlayer);
                // 부드러운 falloff: 반경 밖 0 → 플레이어 바로 밑 1 (smoothstep이라 경계 링이 없다).
                float press = 1.0 - smoothstep(0.0, max(_TrampleRadius, 0.001), dist);
                // 플레이어 반대 방향(수평). 바로 밑(dist≈0)에서도 0 나눗셈 없이 해시 방향으로 도망간다.
                float hDir = MGHash(originWS.xz + 17.31) * 6.2832;
                float2 pushDir = dist > 0.05 ? toPlayer / dist : float2(cos(hDir), sin(hDir));

                // ---- 크리처 밟힘: 플레이어와 **같은 규약**으로 계산해 가장 센 것 하나만 채택한다. ----
                // 합치지 않는 이유: 두 마리 사이에 낀 포기가 양쪽으로 두 배로 눕어 카드가 지면에
                // 눌어붙는다. "가장 가까이 있는 것에 눌린다"가 물리적으로도 맞다.
                [unroll]
                for (int bi = 0; bi < MG_BENDER_COUNT; bi++)
                {
                    float bRadius = _MG_Benders[bi].w;
                    float2 toBender = originWS.xz - _MG_Benders[bi].xz;
                    float bDist = length(toBender);
                    float bPress = 1.0 - smoothstep(0.0, max(bRadius, 0.001), bDist);

                    // ★ 이 줄이 빈 칸을 막는 **유일한** 방어선이다. 지우면 안 된다.
                    //   빈 칸은 위치가 (0,0,0)이라, 월드 원점에 있는 포기는 bDist = 0이 되어
                    //   위 smoothstep이 그대로 1을 돌려준다(max(0, 0.001) 때문에 0으로 안 나눈다).
                    //   step으로 반경이 0인 칸을 곱해 죽여야 원점 잔디가 눕지 않는다.
                    bPress *= step(0.001, bRadius);

                    // 수직 거리도 본다. 수평 거리만 보면 절벽 위의 곰이 20m 아래 풀밭을 눕힌다.
                    // 반경의 2배까지 허용하는 이유: 발밑이 아니라 몸 전체가 기준이고, 언덕에서
                    // 반경만큼만 허용하면 살짝 오르내리는 것만으로 밟힘이 깜빡인다.
                    bPress *= 1.0 - smoothstep(bRadius, bRadius * 2.0 + 0.5, abs(originWS.y - _MG_Benders[bi].y));

                    if (bPress > press)
                    {
                        press = bPress;
                        pushDir = bDist > 0.05 ? toBender / bDist : pushDir;
                    }
                }

                // ---- 바람: 스크롤 사인 3겹 합성(위상은 원점 기준 - 한 포기는 통째로 굽는다). ----
                //
                // 전역 바람이 아직 안 들어왔으면(WindSystem이 없는 씬, 첫 프레임) 예전 값으로
                // 되돌아간다. "쓰는 자리에서 보장한다"는 프로젝트 규칙 - 전역이 비었다고 잔디가
                // 통째로 멈춰 서면 그건 고장으로 보인다.
                float2 wDir  = _MG_Wind.xy;
                float  wStr  = _MG_Wind.z;
                float  wPhase = _MG_Wind.w;
                if (wStr < 0.0001)
                {
                    wDir = float2(0.848, 0.530);
                    wStr = 1.0;
                    wPhase = _MG_WindTime;   // 폴백 시계(GrassFieldSystem이 넣는 Time.time)
                }

                // 지나가는 돌풍: 바람 방향으로 흘러가는 얼룩(파장 26m)이 세기를 0.55~1.45배로 바꾼다.
                // 사인 3겹만으로는 밭 전체가 같은 세기로 떨려, "바람이 훑고 지나가는" 물결이 안 보였다.
                // 누적 위상(wPhase)으로 흘리므로 세기가 바뀌어도 얼룩이 순간이동하지 않는다.
                float gust = MGMacro(originWS.xz * 1.15 - wDir * (wPhase * 6.0));
                gust = smoothstep(0.15, 0.85, gust);
                wStr *= lerp(0.55, 1.45, gust);

                float2 dir2 = float2(wDir.x * MG_WIND_ROT2.x - wDir.y * MG_WIND_ROT2.y,
                                     wDir.x * MG_WIND_ROT2.y + wDir.y * MG_WIND_ROT2.x);
                float2 dir3 = float2(-wDir.y, wDir.x);

                float2 wind =
                      wDir * (MG_WIND_A1 * sin(dot(originWS.xz, wDir) * MG_WIND_K1 - wPhase * MG_WIND_W1))
                    + dir2 * (MG_WIND_A2 * sin(dot(originWS.xz, dir2) * MG_WIND_K2 - wPhase * MG_WIND_W2))
                    + dir3 * (MG_WIND_A3 * sin(dot(originWS.xz, dir3) * MG_WIND_K3 - wPhase * MG_WIND_W3));

                // 강풍에서는 흔들리기만 하는 게 아니라 **아예 눕는다.** 사인만으로는 폭풍이
                // "빨리 흔들리는 잔잔한 바람"으로밖에 보이지 않는다. 0.8 이하에서는 0이라
                // 평상시 그림은 예전과 완전히 같다.
                float lean = saturate(wStr - 0.8) * 0.55 + gust * 0.18;
                wind += wDir * lean;

                // 눌린 풀은 바람이 거의 안 통한다(누운 채로 또 흔들리는 부자연스러움 방지).
                wind *= (1.0 - 0.85 * press);

                // 진폭에 쓰는 세기는 상한을 둔다. 돌풍 최대치(앰비언트 2.1 × 1.55)를 그대로 곱하면
                // 변위가 잔디 키를 넘어 카드가 지면에 눌어붙는다.
                float ampStr = min(wStr, 2.4);
                float2 windOffset = wind * (tipW * MG_WIND_AMP * _WindStrength * ampStr);
                positionWS.xz += windOffset;

                // ★ 옆으로 간 만큼 끝을 낮춘다. 이걸 안 하면 바람이 셀수록 풀이 **길어진다** -
                //   변위는 순수 수평이라 카드가 늘어나기 때문이다. 뻣뻣한 막대가 기울 때의 관계
                //   (h → √(h² − d²))를 그대로 쓴다. d를 키의 92%로 잘라 완전히 눕지는 않게 한다.
                float bladeH = max(positionWS.y - originWS.y, 0.0);
                float lat = min(length(windOffset), bladeH * 0.92);
                positionWS.y -= bladeH - sqrt(max(bladeH * bladeH - lat * lat, 0.0));

                // 밟힘 변위: 끝을 바깥으로 0.45m까지 밀고, 밑동 위 높이의 최대 65%를 낮춰 눕힌다.
                // 월드 공간 변위라 인스턴스 스케일과 무관하게 "발밑에서 갈라지는 풀"이 된다.
                positionWS.xz += pushDir * (press * tipW * (_Turf > 1.5 ? 0.20 : (_Turf > 0.5 ? 0.06 : 0.45)));
                positionWS.y -= max(positionWS.y - originWS.y, 0.0) * (press * tipW * 0.65);

                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.positionWS = positionWS;
                OUT.gust = gust * saturate(wStr);

                // ---- 아틀라스 셀 선택: _CellOverride < 0이면 원점 해시로 잔디 3셀 중 택1. ----
                // 0=(0,0) 촘촘한 초록 / 1=(1,0) 성긴+이삭 / 2=(0,1) 마른 풀 / 3=(1,1) 분홍 꽃 -
                // 꽃 셀은 해시로는 절대 안 나오고 꽃 머티리얼(_CellOverride = 3)만 고정 선택한다.
                float cell = _CellOverride;
                if (cell < -0.5)
                    cell = min(floor(MGHash(originWS.xz + 57.19) * 3.0), 2.0);
                float2 cellOffset = float2(fmod(cell, 2.0), floor(cell * 0.5)) * 0.5;
                OUT.uvData.xy = IN.uv * 0.5 + cellOffset;
                OUT.uvData.z = IN.uv.y;

                // 원거리 밉에서 알파가 뭉개져 잔디가 "녹아 사라지는" 컷아웃 고질병 완화:
                // clip 문턱을 카메라 거리 40m(0.5) → 150m(0.3)으로 완화한다. 정점 1회 계산.
                // 여기에 원거리 페이드: 150→300m에서 문턱을 다시 +1.0까지 올려(최종 1.3 > 알파 최대)
                // 알파 높은 텍셀부터 차례로 사라지며 잔디가 녹듯 빠진다 - C# 쪽 300m 하드 컷과
                // 정확히 이어져 "섬 단위로 잔디가 툭 꺼지는" 팝이 없어진다.
                float camDist = distance(originWS, GetCameraPositionWS());
                OUT.uvData.w = lerp(0.5, 0.3, saturate((camDist - 40.0) / 110.0))
                    + saturate((camDist - 150.0) / 150.0);

                // 변위가 0.12m 수준이라 노멀 재계산은 생략(MGKelpSway와 같은 판단). 프래그먼트에서
                // 위로 절반 굽히므로 카드 노멀의 정밀도는 어차피 지배적이지 않다.
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);

                // ---- 원점 해시 틴트 지터: _DryTint 0~35% 혼합 + 명도 ±8% + 색상(hue) ±6%. ----
                // 해시 소금을 다르게 세 번 - 마른 정도/명도/색상이 서로 독립으로 흩어진다.
                // v2에서는 이 색이 알베도가 아니라 텍스처에 곱하는 "틴트 승수"다(_TintStrength로 완화).
                // 색상 변주는 정확한 HSV 회전 대신 RGB 채널 가중 승수로 근사: R×(1+h)·B×(1-h)는
                // h > 0에서 노랑 쪽, h < 0에서 청록 쪽으로 기운다(G 고정이라 초록 기조는 유지) -
                // 균일한 초록 카펫이 포기마다 미묘하게 다른 색으로 갈라진다.
                half dry = (half)(MGHash(originWS.xz) * 0.35);
                half bright = (half)(1.0 + (MGHash(originWS.xz + 41.7) * 2.0 - 1.0) * 0.08);
                half hue = (half)((MGHash(originWS.xz + 23.77) * 2.0 - 1.0) * 0.06);

                // ---- 매크로 변주(파장 26m) ----
                // 위의 지터가 "포기마다"라면 이건 "구역마다"다. 명도는 ±11%, 마른 정도는 최대 +0.22를
                // 더한다. 지터보다 폭이 큰 이유: 멀리서 보이는 것은 이쪽뿐이라 약하면 없는 것과 같다.
                half macro = (half)MGMacro(originWS.xz);
                half macroBright = (half)(0.89 + macro * 0.22);
                dry = saturate(dry + macro * macro * 0.22);

                half3 jitterMul = bright * macroBright * half3(1.0 + hue, 1.0, 1.0 - hue);
                OUT.rootCol = lerp(_RootColor.rgb, _DryTint.rgb, dry) * jitterMul;
                OUT.tipCol = lerp(_TipColor.rgb, _DryTint.rgb, dry) * jitterMul;

                // 포기 종류: 약 3할은 짙은 초록, 2할은 밝은 새잎(끝 쪽만). 위의 지터가 "같은 풀의 차이"라면
                // 이건 "다른 풀이 섞인 것"이라 폭이 크다. 틴트를 끈 꽃에는 걸리지 않는다.
                float kind = MGHash(originWS.xz + 91.3);
                half3 deep = lerp(half3(0.70, 0.82, 0.74), half3(1, 1, 1), (half)smoothstep(0.18, 0.42, kind));
                half3 fresh = lerp(half3(1, 1, 1), half3(1.30, 1.18, 0.80), (half)smoothstep(0.76, 0.90, kind));
                OUT.rootCol *= deep;
                OUT.tipCol *= deep * fresh;

                // 솟은 포기: 지면 밝기에 종류의 색을 얹고, 포기마다 누런 정도와 밝기를 크게 가른다. 밑동은 서로 가려 어둡다.
                if (_Turf > 1.5)
                {
                    half tuftLum = dot(turfGround.rgb, half3(0.2126, 0.7152, 0.0722)) * 3.333;
                    half yellow = (half)MGHash(tuftWS.xz + 23.77);
                    half3 leaf = lerp(turfGround.rgb, tuftLum * lerp(_TipColor.rgb, _DryTint.rgb, yellow * yellow * 0.65), 0.75);
                    leaf *= (0.72 + 0.56 * (half)MGHash(tuftWS.xz + 41.7)) * (0.9 + 0.2 * (half)MGHash(originWS.xz + 9.1))
                        * lerp(1.0, 0.70, saturate(_MG_Wetness));
                    OUT.rootCol = leaf * 0.30;
                    OUT.tipCol = leaf * 1.45;
                }
                // 바닥 잔풀: 그 자리의 지면색을 밑동은 어둡게, 끝은 밝게 쓴다. 옅은 짚색 가닥이 드문드문 섞인다.
                else if (_Turf > 0.5)
                {
                    half straw = smoothstep(0.86, 0.94, MGHash(originWS.xz + 131.7)) * 0.75;
                    half groundLum = dot(turfGround.rgb, half3(0.2126, 0.7152, 0.0722));
                    half3 blade = lerp(turfGround.rgb, groundLum * half3(1.45, 1.02, 0.46), straw);
                    blade *= bright * half3(1.0 + hue, 1.0, 1.0 - hue) * lerp(1.0, 0.70, saturate(_MG_Wetness));
                    OUT.rootCol = blade * 0.62;
                    OUT.tipCol = blade * deep * lerp(half3(1, 1, 1), fresh, 0.7) * 1.38;
                }

                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                // 카드 텍스처 샘플 + 알파 컷아웃(문턱은 정점에서 거리 보간해 내려온 값).
                // 텍스처 미지정이면 기본 white라 알파 1 - clip이 절대 걸리지 않는 v1 폴백 경로.
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uvData.xy);
                clip(tex.a - IN.uvData.w);

                // Cull Off 뒷면은 노멀을 뒤집어야 라이팅이 성립한다(MGOcean/MGKelpSway와 같은 규칙).
                float3 faceNormal = normalize(IN.normalWS);
                faceNormal = isFrontFace ? faceNormal : -faceNormal;
                // 잔디 관례: 노멀을 위쪽으로 절반 굽혀 카드 방향별 명암 대비를 죽인다 -
                // 교차 쿼드 2장이 각도에 따라 밝기가 튀는 "십자 무늬"가 밭 전체에서 사라진다.
                float3 normalWS = normalize(lerp(faceNormal, float3(0.0, 1.0, 0.0), 0.6));

                // 색 = 텍스처 색 × 틴트 승수. 틴트는 지터 적용이 끝난 뿌리/끝 색의 세로 그라데이션을
                // _TintStrength로 흰색과 보간한 것 - 0이면 텍스처 원색(꽃 머티리얼), 1이면 풀 틴트.
                half3 tint = lerp(half3(1.0, 1.0, 1.0),
                    lerp(IN.rootCol, IN.tipCol, saturate(IN.uvData.z)), _TintStrength);

                // 밑동 AO: 지면에 가까울수록 어둡다. 색(_RootColor)으로 밑동을 어둡게 하는 것과는
                // 다른 축이다 - 저건 "뿌리가 무슨 색인가"이고 이건 "빛이 얼마나 들어오는가"다.
                // 조사에서 "떠 있는 잔디"가 가장 흔한 실패 신호로 꼽혔고, 그 해법이 이 한 줄이다.
                //
                // ★ 하한이 0.80인 이유(검수에서 잡힌 것). _RootColor는 이미 지면색의 어두운 변주라
                //   밑동/끝 명도비가 그 자체로 0.85쯤 된다. 여기에 0.62를 더 곱하면 최종 비가 0.5까지
                //   떨어져 밑동이 거의 검게 뭉갠다. 두 감쇠가 **곱해진다**는 것을 감안한 값이다.
                //   uv.y 0에서 0.80배, 0.24 위로는 그대로 → 최종 비 0.68 수준.
                // [GTA 6 느낌] 밑은 어둡고 끝은 빛나는 대비가 목표라 0.70까지 낮추고 구간을 0.40으로 넓혔다
                // (최종 비 0.60 수준 - 위에서 경고한 0.5보다는 위다).
                half rootAO = lerp((half)0.70, (half)1.0, smoothstep(0.0, 0.40, IN.uvData.z));

                half3 albedo = tex.rgb * tint * rootAO;

                // 라이팅: 메인 라이트 램버트 + SH 앰비언트(URP Lit 간이형 - 수만 포기라
                // 프래그먼트는 최대한 싸야 한다). 여기에 v3 음영 2종을 가산한다:
                //  * 스페큘러 시트: 블린-퐁 pow(N·H, 24)를 UV.y(끝 쪽) 가중으로 - 풀끝이 햇빛
                //    각도에서 띠 모양으로 반짝인다(아틀라스 v3의 잎맥 하이라이트와 합쳐진다).
                //  * 투과(백라이트): 시선이 라이트를 마주볼 때(-V·L > 0, 제곱으로 좁힘) UV.y 가중
                //    투과광을 알베도×라이트 색으로 가산 - 역광에서 풀끝이 비쳐 보인다.
                // 둘 다 UV.y 가중이라 뿌리 쪽(어두운 AO 지대)은 건드리지 않는다.
                // 그림자 좌표는 픽셀마다 구한다(캐스케이드 경계가 포기 안에서 어긋나지 않는다).
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS), IN.positionWS, half4(1, 1, 1, 1));
                // 완전히 검게 떨어지지 않게 15%는 남긴다(잎 사이로 새는 빛).
                mainLight.color *= lerp(0.15, 1.0, mainLight.shadowAttenuation);
                half ndotl = saturate(dot(normalWS, mainLight.direction));

                float3 viewDir = normalize(GetCameraPositionWS() - IN.positionWS);
                half tipY = saturate(IN.uvData.z);

                float3 halfDir = normalize(viewDir + mainLight.direction);
                half sheen = (half)pow(saturate(dot(normalWS, halfDir)), 24.0)
                    * _SheenStrength * tipY * (0.7 + 0.9 * IN.gust);

                half backLit = saturate(dot(-viewDir, mainLight.direction));
                half transl = backLit * backLit * _TranslucencyStrength * tipY;

                half3 color = albedo * (SampleSH(normalWS) + mainLight.color * ndotl)
                    + mainLight.color * sheen
                    + albedo * half3(1.30, 1.22, 0.65) * mainLight.color * transl; // 잎을 지난 빛은 황록이다

                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
        // ShadowCaster/DepthOnly 패스는 넣지 않는다 - 수만 포기 그림자 캐스팅은 비용 대비 이득이
        // 없고, 패스가 없어도 잔디가 그림자/깊이에서 빠질 뿐 렌더는 망가지지 않는다(MGOcean 관례).
    }

    // Fallback Off: URP Lit으로 두면 Lit의 DepthNormals 패스가 대신 쓰여, 알파 컷아웃도 정점 바람도 없는
    // 네모난 카드가 SSAO와 깊이 텍스처에 들어갈 수 있다. 셰이더 로드 실패는 C#이 이미 처리한다.
    Fallback Off
}
