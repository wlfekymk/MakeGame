// MGFoliage - 야자잎·덤불·풀포기 전용 URP 셰이더.
//
// IslandMeshGenerator.Vegetation의 GetFoliageMaterial이 Resources.Load<Shader>("Shaders/MGFoliage")로
// 로드한다. 로드가 실패하면 예전 URP Lit 머티리얼을 그대로 쓴다(MGOcean/MGGrass와 같은 폴백 계약).
//
// URP Lit과 다른 점은 셋이다. 나머지(그림자·SSAO·모닥불 같은 추가 광원·구름 그림자)는
// UniversalFragmentPBR을 그대로 불러 Lit과 같은 결과를 낸다.
//  (1) 빛 투과: 해를 등진 잎이 새까맣지 않고 황록으로 비친다.
//  (2) 잎 흔들림: 뿌리에서 먼 정점일수록 크게 떤다. 나무 전체의 기울기는 FoliageSway(트랜스폼)가
//      맡고 여기서는 잎끝의 떨림만 더한다. 바람은 전역 _MG_Wind 하나를 쓴다.
//  (3) 색 변주: 월드 원점 해시로 그루마다 짙은 잎 / 올리브 / 푸른 잎 / 누런 잎 / 마른 잎을 나누고, 한 그루
//      안에서도 가지 뭉치마다 조금씩 다르다.
//  (4) 수관의 깊이: 안쪽과 아래쪽은 겹친 잎에 가려 어둡다. 큰 나무는 _CrownCenter와 _CrownSize(모델 좌표의
//      수관 타원체)로 재고, 나머지는 밑동에서의 거리로 잰다.
//
// 그림자·깊이·노멀 패스가 모두 같은 정점 변위 함수를 쓴다. 하나라도 빠지면 그림자나 접지 음영이
// 잎과 어긋난다. 프로퍼티 이름은 URP Lit과 같다(SurfaceWetness가 _BaseColor/_Smoothness를 바꾼다).
Shader "MG/Foliage"
{
    Properties
    {
        [MainTexture] _BaseMap("잎 텍스처", 2D) = "white" {}
        [MainColor] _BaseColor("잎 색", Color) = (0.42, 0.66, 0.25, 1)
        _BumpMap("노멀맵", 2D) = "bump" {}
        _BumpScale("노멀 세기", Float) = 1.0
        _Smoothness("매끄러움", Range(0.0, 1.0)) = 0.15

        _TransColor("투과광 색(알베도에 곱한다)", Color) = (1.10, 1.22, 0.42, 1)
        _Translucency("투과광 세기", Range(0.0, 2.0)) = 0.75
        _FlutterRadius("잎끝까지의 거리(m) - 여기서 흔들림이 최대다", Float) = 2.8
        _FlutterAmplitude("잎끝 흔들림(m, 바람 세기 1 기준)", Range(0.0, 0.5)) = 0.09
        _ColorVariation("그루별 색 변주(0이면 끈다)", Range(0.0, 1.0)) = 1.0

        // 잎 아틀라스(foliage_atlas)용. 기본값은 불투명 텍스처를 쓰는 예전 잎과 같은 결과를 낸다.
        _Cutoff("알파 자르기(0이면 모두 그린다)", Range(0.0, 1.0)) = 0.0
        _LeafFlatten("텍스처를 평균색으로 누르는 정도", Range(0.0, 1.0)) = 0.6
        _NearFade("눈앞에서 옅어지기 시작하는 거리(m, 0이면 끈다)", Float) = 0.0
        _FadeEnd("사라지는 거리(m, 0이면 끈다)", Float) = 0.0
        _RootShade("밑동을 어둡게 하는 높이(m)", Float) = 0.6
        _CrownCenter("수관 타원체의 가운데(모델 좌표)", Vector) = (0, 0, 0, 0)
        _CrownSize("수관 타원체의 반지름(모델 좌표, w = 0이면 끈다)", Vector) = (1, 1, 1, 0)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("컬링", Float) = 2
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

        // 모든 패스가 같은 CBUFFER를 봐야 SRP Batcher가 묶는다.
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _TransColor;
            half _BumpScale;
            half _Smoothness;
            half _Translucency;
            float _FlutterRadius;
            float _FlutterAmplitude;
            half _ColorVariation;
            half _Cutoff;
            half _LeafFlatten;
            float _FadeEnd;
            float _RootShade;
            float _NearFade;
            float4 _CrownCenter;
            float4 _CrownSize;
        CBUFFER_END

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        // 전역 바람(WindSystem): xy 방향, z 세기, w 누적 위상. CBUFFER 밖에 둔다.
        float4 _MG_Wind;

        // 잎끝 떨림. 위상을 "원점에서 뻗은 방향"에서 만들어 잎마다 따로 떨되, 이웃 정점끼리는
        // 이어져 있어 잎이 찢기지 않는다. 가운데(방향이 급변하는 곳)는 가중치가 0이다.
        float3 MGFoliageDisplace(float3 positionWS)
        {
            float3 originWS = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);

            // 인스턴싱 식물은 _FadeEnd의 82%부터 밑동으로 줄어들어 툭 사라지지 않는다.
            if (_FadeEnd > 0.0)
                positionWS = lerp(originWS, positionWS,
                    1.0 - smoothstep(0.82, 0.98, distance(originWS, _WorldSpaceCameraPos) / _FadeEnd));
            float2 arm = positionWS.xz - originWS.xz;
            float reach = length(arm);
            float w = smoothstep(0.12, 1.0, reach / max(_FlutterRadius, 0.01));
            w *= saturate((positionWS.y - originWS.y) * 4.0); // 땅에 닿은 밑동은 고정

            float2 dir = arm / max(reach, 0.001);
            float strength = min(_MG_Wind.z, 2.4);
            float phase = _MG_Wind.w * 3.1 + dot(originWS.xz, float2(0.73, 1.37));
            float a = sin(phase + dot(dir, float2(2.3, 3.9)));
            float b = sin(phase * 1.73 + dot(dir, float2(-4.1, 1.7)) + reach * 1.2);

            float amp = _FlutterAmplitude * w * strength;
            positionWS.y += amp * (0.65 * a + 0.35 * b);
            positionWS.xz += _MG_Wind.xy * (amp * 0.45 * (b + 0.5));
            return positionWS;
        }

        struct MGDepthAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float2 uv         : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct MGDepthVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 normalWS   : TEXCOORD0;
            float2 uv         : TEXCOORD1;
        };

        // 네 패스가 같은 자리를 잘라야 그림자와 접지 음영이 잎과 맞는다.
        void MGLeafClip(half alpha)
        {
            clip(alpha - _Cutoff);
        }

        // 눈앞을 가린 잎은 점점이 옅어진다. 화면을 그리는 패스만 부르고, 그림자는 그대로 둔다.
        void MGNearClip(float4 positionCS)
        {
            if (_NearFade > 0.0)
            {
                float eyeDepth = LinearEyeDepth(positionCS.z, _ZBufferParams);
                float noise = frac(52.9829189 * frac(dot(floor(positionCS.xy), float2(0.06711056, 0.00583715))));
                clip(smoothstep(0.4, 1.0, eyeDepth / _NearFade) - noise - 0.002);
            }
        }

        MGDepthVaryings MGDepthVert(MGDepthAttributes IN)
        {
            MGDepthVaryings OUT;
            UNITY_SETUP_INSTANCE_ID(IN);
            OUT.positionCS = TransformWorldToHClip(MGFoliageDisplace(TransformObjectToWorld(IN.positionOS.xyz)));
            OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
            OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
            return OUT;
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
            // URP Lit(17.x)의 ForwardLit과 같은 키워드. _CLUSTER_LIGHT_LOOP = Forward+ 추가 광원.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            // 반사는 URP에 맡기지 않고 frag에서 잎에 맞게 직접 더한다(아래 '물막 반사').
            #define _SPECULAR_SETUP 1

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3; // w = 종법선 부호. 접선이 없는 메시면 xyz가 0에 가깝다
                float4 tintFog    : TEXCOORD4; // xyz = 그루별 색 배율, w = 안개
                float2 crown      : TEXCOORD5; // x = 겹친 잎 사이로 드는 빛 0~1, y = 가까운 정도 0~1
            };

            float MGHash(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);

                float3 positionWS = MGFoliageDisplace(TransformObjectToWorld(IN.positionOS.xyz));
                OUT.positionWS = positionWS;
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.tangentWS = float4(mul((float3x3)UNITY_MATRIX_M, IN.tangentOS.xyz),
                    IN.tangentOS.w * GetOddNegativeScale());

                // 흔들리는 나무도 뿌리 위치는 그대로라 색이 깜빡이지 않는다. 0.1m로 반올림해 오차를 막는다.
                float2 o = floor(float2(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m23) * 10.0 + 0.5);
                float pick = MGHash(o);
                float3 tint = float3(0.68, 0.76, 0.74);                                       // 짙은 잎
                tint = lerp(tint, float3(0.96, 0.95, 0.70), smoothstep(0.22, 0.28, pick));    // 올리브
                tint = lerp(tint, float3(0.82, 0.94, 0.92), smoothstep(0.42, 0.48, pick));    // 푸른 기가 도는 잎
                tint = lerp(tint, float3(1.06, 1.04, 0.84), smoothstep(0.62, 0.70, pick));    // 햇잎
                tint = lerp(tint, float3(1.24, 1.12, 0.58), smoothstep(0.88, 0.93, pick));    // 누런 잎
                tint = lerp(tint, float3(1.38, 0.88, 0.56), step(0.978, pick));               // 마른 잎
                tint *= 1.0 + (MGHash(o + 23.7) * 2.0 - 1.0) * 0.14;
                // 가지 뭉치(1~2m)마다 밝기와 누런 기가 다르다. 모델 좌표로 재서 흔들려도 그대로다.
                float3 twig = IN.positionOS.xyz * float3(2.1, 2.9, 2.3) + pick * 40.0;
                float clump = sin(twig.x + 1.3 * sin(twig.z)) * sin(twig.y + 1.7 * sin(twig.x * 0.7)) * sin(twig.z + twig.y * 0.6);
                tint *= 1.0 + clump * float3(0.26, 0.18, 0.10);
                tint = lerp(float3(1.0, 1.0, 1.0), tint, _ColorVariation);

                // 안쪽(줄기 쪽)과 밑동은 빛이 덜 든다. 나무 키와 무관하게 높이 0.6m 위는 밑동으로 보지 않는다.
                float3 originWS = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
                float outer = saturate(length(positionWS.xz - originWS.xz) / max(_FlutterRadius, 0.01));
                float lift = saturate((positionWS.y - originWS.y) / max(_RootShade, 0.01));
                float open = lerp(0.70, 1.0, smoothstep(0.05, 0.75, outer)) * lerp(0.72, 1.0, lift);
                if (_CrownSize.w > 0.5)
                {
                    // 수관 겉면이 1, 가운데가 0. 겉에서도 아랫면은 윗가지에 하늘이 가린다.
                    float3 inside = (IN.positionOS.xyz - _CrownCenter.xyz) / max(_CrownSize.xyz, 0.01);
                    open = lerp(0.42, 1.0, smoothstep(0.30, 0.95, length(inside))) * lerp(0.66, 1.0, smoothstep(-0.75, 0.45, inside.y));
                }
                OUT.crown = float2(open, 1.0 - smoothstep(4.0, 16.0, distance(positionWS, _WorldSpaceCameraPos)));
                tint *= lerp(0.64, 1.06, open);
                OUT.tintFog = float4(tint, ComputeFogFactor(OUT.positionCS.z));
                return OUT;
            }

            half4 frag(Varyings IN, bool isFront : SV_IsFrontFace) : SV_Target
            {
                // 잎맥 무늬는 가까이서 빗금처럼 도드라지므로, 텍스처의 평균색(높은 밉) 쪽으로 60% 눌러 은은하게 남긴다.
                half4 leafSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                MGLeafClip(leafSample.a);
                MGNearClip(IN.positionCS);
                half3 leafTex = leafSample.rgb;
                // 아틀라스 잎은 누르지 않는다. 대신 가까이에서 둘레 평균과의 차이를 키워 잎맥을 또렷하게 한다.
                half3 leafMean = SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, IN.uv, _LeafFlatten > 0.01 ? 7.0 : 4.0).rgb;
                half vein = _LeafFlatten > 0.01 ? 0.0 : 0.55 * IN.crown.y;
                half3 albedo = max(lerp(leafTex, leafMean, _LeafFlatten) + (leafTex - leafMean) * vein, leafTex * 0.35);
                // 실제 잎의 초록은 탁하다. 채도를 덜어 형광빛을 없앤다.
                albedo = lerp(dot(albedo, half3(0.2126, 0.7152, 0.0722)).xxx, albedo, 0.90) * _BaseColor.rgb * IN.tintFog.xyz;
                // 잎 뒷면은 앞면보다 옅고 어둡다. 법선은 모델이 준 바깥 방향을 그대로 쓴다(뒤집으면 수관이 얼룩진다).
                albedo *= isFront ? half3(1.0, 1.0, 1.0) : half3(0.80, 0.84, 0.74);

                // 접선이 없는 메시(OBJ 임포트 설정에 따라 있을 수 있다)에서는 노멀맵을 건너뛴다.
                float3 normalWS = normalize(IN.normalWS);
                float3 smoothNormalWS = normalWS;
                float tangentLen = length(IN.tangentWS.xyz);
                if (tangentLen > 0.01)
                {
                    half3 n = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale * (1.0 + 0.6 * IN.crown.y));
                    float3 tangentWS = IN.tangentWS.xyz / tangentLen;
                    float3 bitangentWS = cross(normalWS, tangentWS) * IN.tangentWS.w;
                    normalWS = normalize(tangentWS * n.x + bitangentWS * n.y + normalWS * n.z);
                }

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    inputData.shadowCoord = ComputeScreenPos(TransformWorldToHClip(IN.positionWS));
                #else
                    inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                #endif
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                // 잎 법선은 수관 바깥쪽을 향하게 눕혀 둔 값이라, 아래나 뒤에서 본 잎은 법선이 카메라 반대쪽이다.
                // URP는 그런 면을 스치는 각으로 보고 프레넬을 최대로 올려 잎 전체를 하늘색으로 덮는다(비에 젖으면
                // 흰 잎이 된다). 그래서 URP의 반사는 끄고(specular 0, smoothness 0) 아래에서 따로 더한다.
                surfaceData.specular = half3(0, 0, 0);
                surfaceData.smoothness = 0.0;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = 0.92 * lerp(0.70, 1.0, IN.crown.x); // 겹친 잎 사이로 들어오는 하늘빛은 일부 가려진다
                surfaceData.alpha = 1.0;

                half3 color = UniversalFragmentPBR(inputData, surfaceData).rgb;
                // 잎은 얇아서 덤불 안쪽과 아래를 보는 잎에도 둘레의 하늘빛이 비쳐 든다. 화면 차폐(SSAO)가 겹쳐도 새까만
                // 구멍이 되지 않게 하는 바닥값이라 차폐를 곱하지 않는다.
                color += albedo * SampleSH(float3(0.0, 1.0, 0.0)) * (0.10 * lerp(0.6, 1.0, IN.crown.x));

                // ---- 빛 투과 ----
                // 두 성분: 잎 뒷면에 닿은 빛이 전체로 번지는 것(diffuse)과, 해를 마주 볼 때 잎이
                // 타오르는 것(역광). 그림자에 든 잎은 빛이 없으므로 그림자를 곱한다.
                Light mainLight = GetMainLight(inputData.shadowCoord, IN.positionWS, half4(1, 1, 1, 1));
                half back = saturate(-dot(smoothNormalWS, mainLight.direction)); // 요철을 빼야 투과광에 빗금이 생기지 않는다
                half toSun = saturate(dot(-inputData.viewDirectionWS, mainLight.direction));
                // 등진 잎이 모두 고르게 밝으면 수관이 평평해지므로 안쪽은 줄인다. 다만 그림자에 든 잎도 이웃 잎이 거른 빛을 받는다.
                half through = back * 0.46 + toSun * toSun * toSun * (0.50 + 1.30 * back);
                color += albedo * _TransColor.rgb * mainLight.color
                    * (through * _Translucency * lerp(0.32, 1.0, mainLight.shadowAttenuation) * lerp(0.60, 1.0, IN.crown.x));

                // ---- 물막 반사 ----
                // 법선을 보는 쪽으로 뒤집어 각을 재고, 하늘은 위로 꺾인 반사에서만 비춘다. 반사율은 물(0.02)에서 시작해
                // 스치는 각에서도 0.16을 넘지 않아, 젖은 잎은 색이 짙어지고 좁은 면만 반짝인다.
                float3 viewDirWS = inputData.viewDirectionWS;
                float3 facingWS = dot(normalWS, viewDirWS) < 0.0 ? -normalWS : normalWS;
                half gloss = min(_Smoothness * 0.9 + 0.16 * IN.crown.y, 0.45); // 가까운 잎은 마른 날에도 낮게 윤이 난다
                half film = saturate((_Smoothness - 0.15) / 0.35); // 마른 잎 0, 흠뻑 젖은 잎 1
                half rim = pow(1.0 - saturate(dot(facingWS, viewDirWS)), 5.0);
                half fresnel = lerp(0.015, 0.02, film) + rim * lerp(0.03, 0.14, film);
                float3 mirrorWS = reflect(-viewDirWS, facingWS);
                half skyward = smoothstep(0.05, 0.75, mirrorWS.y);
                half ao = 0.85 * IN.crown.x;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                    ao *= GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV).indirectAmbientOcclusion;
                #endif
                half4 envCode = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap, sampler_GlossyEnvironmentCubeMap,
                    mirrorWS, PerceptualRoughnessToMipmapLevel(1.0 - gloss));
                color += DecodeHDREnvironment(envCode, _GlossyEnvironmentCubeMap_HDR) * (fresnel * skyward * ao);

                // 햇빛 반짝임(블린-퐁, 거칠기에 맞춰 정규화). 젖을수록 좁고 밝다.
                half shine = exp2(1.0 + 10.0 * gloss);
                half ndh = saturate(dot(facingWS, normalize(viewDirWS + mainLight.direction)));
                half lit = saturate(dot(facingWS, mainLight.direction)) * mainLight.shadowAttenuation;
                color += mainLight.color * (pow(ndh, shine) * (shine + 8.0) * 0.04 * lerp(0.02 + 0.015 * IN.crown.y, 0.035, film) * lit);

                return half4(MixFog(color, IN.tintFog.w), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            ShadowVaryings ShadowVert(MGDepthAttributes IN)
            {
                ShadowVaryings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 positionWS = MGFoliageDisplace(TransformObjectToWorld(IN.positionOS.xyz));
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                OUT.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS)));
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }

            half4 ShadowFrag(ShadowVaryings IN) : SV_Target
            {
                MGLeafClip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex MGDepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            half4 DepthFrag(MGDepthVaryings IN) : SV_Target
            {
                MGLeafClip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a);
                MGNearClip(IN.positionCS);
                return IN.positionCS.z;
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
            #pragma vertex MGDepthVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing

            half4 DepthNormalsFrag(MGDepthVaryings IN) : SV_Target
            {
                MGLeafClip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).a);
                MGNearClip(IN.positionCS);
                return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
