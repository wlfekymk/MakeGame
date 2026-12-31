// MG/Terrain - 섬 지면(지형 본체, 초지 덮개) 전용 셰이더.
//
// 왜 따로 만들었나: URP Lit은 섬 전체에 펼친 UV로 무늬 한 장을 되풀이해서, 가까이서는 밋밋하고
// 멀리서는 바둑판처럼 보인다. 이 셰이더는 월드 좌표로 무늬를 찍어 다음 세 가지를 더한다.
//   1. 같은 지면 무늬를 크기와 방향이 다르게 두 번 섞어 반복이 눈에 띄지 않게 한다.
//   2. 수십 미터 단위의 넓은 얼룩으로 마른 풀과 우거진 풀의 색 차이를 만든다.
//   3. 가파른 면은 바위로 바뀐다. 바위는 세 방향에서 투영해 절벽에서도 늘어나지 않는다.
//   4. 비가 오면 평평하고 움푹한 곳부터 물이 고여 하늘을 비춘다. 비탈은 물이 흘러내려 덜 젖는다.
//
// 규약
//   · _BaseColor, _Smoothness는 SurfaceWetness가 비에 젖을 때 직접 바꾸는 값이라 이름을 바꾸면 안 된다.
//   · 바위색은 그 경로에 들어가지 않으므로 전역 _MG_Wetness로 같은 배율(0.70)만큼 어둡게 한다.
//   · 조명은 URP의 UniversalFragmentPBR을 그대로 써서 그림자, SSAO, 추가 광원이 Lit과 같게 나온다.
//   · C#(IslandMeshGenerator.TryApplyTerrainShader)이 로드에 실패하면 URP Lit이 그대로 남는다.
Shader "MG/Terrain"
{
    Properties
    {
        [MainTexture] _BaseMap("지면 곱셈 무늬(RGB) + 넓은 얼룩(A) - ground.png", 2D) = "white" {}
        [MainColor] _BaseColor("지면색(아키타입 groundColor)", Color) = (0.541, 0.659, 0.310, 1)
        [Normal] _BumpMap("지면 노멀맵", 2D) = "bump" {}
        _RockMap("바위 무늬", 2D) = "gray" {}
        [Normal] _RockBumpMap("바위 노멀맵", 2D) = "bump" {}
        _StrataMap("옆면의 지층 무늬 - strata.png", 2D) = "gray" {}
        [Normal] _StrataBumpMap("옆면의 지층 노멀맵 - strata_n.png", 2D) = "bump" {}
        _RockColor("바위색", Color) = (0.5, 0.5, 0.52, 1)

        _Smoothness("매끈함", Range(0.0, 1.0)) = 0.15
        _BumpScale("지면 요철 세기", Range(0.0, 2.0)) = 1.0
        _RockBumpScale("바위 요철 세기", Range(0.0, 2.0)) = 1.2
        _GroundTile("지면 무늬 한 칸(m)", Float) = 3.2
        _RockTile("바위 무늬 한 칸(m)", Float) = 4.0
        _MacroTile("넓은 얼룩 한 칸(m)", Float) = 90.0
        _MacroStrength("넓은 얼룩 세기", Range(0.0, 1.0)) = 0.8
        _EarthStrength("흙빛 섞임 세기", Range(0.0, 1.0)) = 0.65
        _PuddleAmount("웅덩이 넓이(0 = 없음)", Range(0.0, 1.0)) = 0.31
        _RockSlopeStart("바위가 나타나기 시작하는 법선 y", Range(0.0, 1.0)) = 0.80
        _RockSlopeEnd("완전히 바위가 되는 법선 y", Range(0.0, 1.0)) = 0.60
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // 모든 패스가 같은 CBUFFER를 써야 SRP Batcher가 묶는다.
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _RockColor;
            half _Smoothness;
            half _BumpScale;
            half _RockBumpScale;
            float _GroundTile;
            float _RockTile;
            float _MacroTile;
            half _MacroStrength;
            half _EarthStrength;
            half _PuddleAmount;
            half _RockSlopeStart;
            half _RockSlopeEnd;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            // 구름 그림자는 태양의 라이트 쿠키로 들어온다(SkySystem). 이 줄이 없으면 지면에서만 사라진다.
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            // Forward+에서는 하늘 반사가 프로브 아틀라스 경로로 들어온다. 이 줄들이 없으면 젖은 땅에 하늘이 비치지 않는다.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_instancing
            // 반사율(F0)을 직접 정한다. 기본 0.04에서는 마른 흙도 낮은 각도에서 하늘을 비춰 물처럼 보였다.
            #define _SPECULAR_SETUP 1
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);      SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);      SAMPLER(sampler_BumpMap);
            TEXTURE2D(_RockMap);      SAMPLER(sampler_RockMap);
            TEXTURE2D(_RockBumpMap);  SAMPLER(sampler_RockBumpMap);
            TEXTURE2D(_StrataMap);    SAMPLER(sampler_StrataMap);
            TEXTURE2D(_StrataBumpMap); SAMPLER(sampler_StrataBumpMap);
            #include "MGTurfDetail.hlsl"

            float _MG_Wetness; // RainWetness.cs가 미는 전역(0 마름 ~ 1 흠뻑)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4 fogAndVertexLight : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // 정점: 월드 위치와 법선만 넘긴다(무늬 좌표는 픽셀에서 월드 위치로 만든다).
            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.fogAndVertexLight.x = ComputeFogFactor(OUT.positionCS.z);
                OUT.fogAndVertexLight.yzw = VertexLighting(OUT.positionWS, OUT.normalWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float2 xz = IN.positionWS.xz;

                // ---- 지면: 크기와 방향이 다른 두 겹을 얼룩 값으로 섞어 반복을 숨긴다 ----
                float2 uvA = xz / _GroundTile;
                // 약 37도 돌리고 0.31배로 키운 두 번째 겹(두 겹의 주기가 겹치지 않는 비율).
                const float2x2 rot = float2x2(0.7986, -0.6018, 0.6018, 0.7986);
                float2 uvB = mul(rot, xz) * (0.31 / _GroundTile);
                float2 uvM = xz / _MacroTile;

                half macro = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvM).a;
                half mid = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, mul(rot, uvM) * 5.3).a;
                // 주기가 서로 맞지 않는 세 번째 얼룩. 흙과 웅덩이 자리가 바둑판처럼 되풀이되지 않게 한다.
                half blotch = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvM.yx * 2.37 + 0.41).a;

                half3 groundA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvA).rgb;
                half3 groundB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvB).rgb;
                half layer = lerp((half)0.30, (half)0.70, smoothstep(0.35, 0.65, mid));
                half3 groundTex = lerp(groundA, groundB, layer);

                // 넓은 얼룩: 마른 쪽은 누렇고 밝게, 우거진 쪽은 짙은 초록으로.
                half lush = saturate(macro * 0.65 + mid * 0.35);
                half3 tint = lerp(half3(1.04, 1.00, 0.80), half3(0.46, 0.66, 0.54), smoothstep(0.24, 0.56, lush));
                half3 groundAlbedo = _BaseColor.rgb * groundTex * lerp(half3(1, 1, 1), tint, _MacroStrength);
                // 십여 미터짜리 짙은 얼룩을 더하고 채도를 낮춘다. 한낮에 풀밭이 고른 연두색 판으로 보였다.
                // MGShoreline의 MGGroundAlbedo가 같은 식을 쓴다. 고치면 함께 고친다.
                groundAlbedo *= lerp((half)1.06, (half)0.70, smoothstep(0.36, 0.60, mid * 0.6 + (1.0 - blotch) * 0.4));
                groundAlbedo = lerp(dot(groundAlbedo, half3(0.2126, 0.7152, 0.0722)).xxx, groundAlbedo, 0.86);

                // 흙빛: 풀이 성긴 자리. 지면색의 밝기만 가져와 흙색을 입히므로 현무암 섬에서도 튀지 않는다.
                half earth = smoothstep(0.58, 0.72, mid * 0.4 + blotch * 0.6) * _EarthStrength;
                // 가까운 바닥의 잔풀, 낙엽, 잔돌. 흙빛은 풀이 없는 자리에 더 진하게 앉는다(평균은 그대로).
                float2 turfSlope = 0.0;
                half turfFade = MGTurfFade(IN.positionWS) * smoothstep(-0.1, 0.6, IN.positionWS.y);
                float2 turfDx = ddx(xz);
                float2 turfDy = ddy(xz);
                UNITY_BRANCH
                if (turfFade > 0.004)
                {
                    half turfPick = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, xz / 23.0, turfDx / 23.0, turfDy / 23.0).a;
                    half4 turf = MGTurfAlbedo(xz, turfDx, turfDy, turfPick, turfSlope);
                    groundAlbedo *= lerp((half3)1.0, turf.rgb, turfFade);
                    earth = saturate(earth * (1.0 + (MG_TURF_GRASS_MEAN - turf.a) * 1.1 * turfFade));
                    turfSlope *= turfFade;
                }
                half groundLum = dot(groundAlbedo, half3(0.2126, 0.7152, 0.0722));
                groundAlbedo = lerp(groundAlbedo, groundLum * half3(1.45, 0.92, 0.52), earth);
                // 물속에는 풀이 없다. 해저 바닥(SeabedGenerator.UnderwaterSandColor)과 같은 모래색으로 바꾼다.
                groundAlbedo = lerp(groundAlbedo, half3(0.204, 0.180, 0.117) * groundTex.g, 1.0 - smoothstep(-0.9, -0.1, IN.positionWS.y));

                half3 nA = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvA), _BumpScale);
                half3 nB = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvB), _BumpScale);
                // 돌린 겹의 기울기는 반대로 돌려 월드 축으로 되돌린다.
                float2 slope = lerp(nA.xy, mul(nB.xy, rot), layer);
                float3 normalWS = normalize(N + float3(slope.x + turfSlope.x, 0.0, slope.y + turfSlope.y));
                half3 albedo = groundAlbedo;

                // ---- 바위: 경사가 급한 곳만. 경계는 얼룩으로 흩뜨린다 ----
                // 얼룩을 크게 섞어, 비탈의 풀이 띠가 아니라 군데군데 벗겨진 모양으로 바위에 이어진다.
                half slopeY = (half)N.y + (mid - 0.5) * 0.22 + (blotch - 0.5) * 0.16;
                // 비탈이 갑자기 꺾이는 언덕마루에서는 경계가 지면 삼각형을 따라 톱니가 된다. 잔 얼룩 두 겹으로 흐트러뜨린다.
                half fineA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, xz / 6.1).a;
                half fineB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, xz.yx / 1.9 + 0.3).a;
                slopeY += ((saturate((fineA - 0.27) * 2.4) - 0.5) * 0.6 + (saturate((fineB - 0.27) * 2.4) - 0.5) * 0.4) * 0.42;
                half rockMask = 1.0 - smoothstep(_RockSlopeEnd, _RockSlopeStart, slopeY);
                half wetness = saturate((half)_MG_Wetness);

                UNITY_BRANCH
                if (rockMask > 0.003)
                {
                    // 지층은 옆에서 본 띠라 비스듬한 윗면에 찍으면 등고선처럼 퍼진다. 45도까지는 위에서 투영한 무늬가 이기게 한다.
                    float3 w = pow(abs(N) * float3(1.0, 1.35, 1.0), 4.0);
                    w /= (w.x + w.y + w.z);
                    // 분기 안에서는 밉 계산용 미분을 직접 넘겨야 이음매가 생기지 않는다.
                    float3 p = IN.positionWS / _RockTile;
                    float3 dx = ddx(IN.positionWS) / _RockTile;
                    float3 dy = ddy(IN.positionWS) / _RockTile;
                    // 옆면은 지층 무늬(한 장 6m). 지층은 섬 전체가 한쪽으로 6도쯤 기운다. 지형, 바위, 동굴이 같은 식을 쓴다.
                    float bedY = IN.positionWS.y + dot(IN.positionWS.xz, float2(0.07, 0.09));
                    float3 q = float3(IN.positionWS.x, bedY, IN.positionWS.z) / 6.0;
                    float3 qx = ddx(q);
                    float3 qy = ddy(q);

                    half3 rock =
                        SAMPLE_TEXTURE2D_GRAD(_StrataMap, sampler_StrataMap, q.zy, qx.zy, qy.zy).rgb * w.x +
                        SAMPLE_TEXTURE2D_GRAD(_RockMap, sampler_RockMap, p.xz, dx.xz, dy.xz).rgb * w.y +
                        SAMPLE_TEXTURE2D_GRAD(_StrataMap, sampler_StrataMap, q.xy, qx.xy, qy.xy).rgb * w.z;
                    half2 rx = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_StrataBumpMap, sampler_StrataBumpMap, q.zy, qx.zy, qy.zy), _RockBumpScale).xy;
                    half2 ry = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_RockBumpMap, sampler_RockBumpMap, p.xz, dx.xz, dy.xz), _RockBumpScale).xy;
                    half2 rz = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_StrataBumpMap, sampler_StrataBumpMap, q.xy, qx.xy, qy.xy), _RockBumpScale).xy;
                    float3 rockNormal = normalize(N
                        + float3(0.0, rx.y, rx.x) * w.x
                        + float3(ry.x, 0.0, ry.y) * w.y
                        + float3(rz.x, rz.y, 0.0) * w.z);

                    // 지층: 살짝 기운 가로띠와 세로 물자국. 바위 모델(MG/Rock), 동굴(MG/Cave)과 같은 방식이라 서로 이어져 보인다.
                    float side = IN.positionWS.x * 0.7 + IN.positionWS.z * 0.72;
                    half strata = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, float2(side * 0.012, bedY * 0.085),
                        dx.xz * 0.02, dy.xz * 0.02).a;
                    half streak = SAMPLE_TEXTURE2D_GRAD(_BaseMap, sampler_BaseMap, float2(side * 0.11, IN.positionWS.y * 0.014 + 0.37),
                        dx.xz * 0.1, dy.xz * 0.1).a;
                    rock *= lerp(half3(0.80, 0.76, 0.71), half3(1.09, 1.05, 1.00), smoothstep(0.32, 0.62, strata))
                        * lerp((half)1.0, (half)0.72, smoothstep(0.54, 0.72, streak));

                    // 무늬의 선형 평균이 약 0.56이다. 1.28을 곱해 평균을 0.72(지면 무늬와 비슷한 밝기)로 맞춘다.
                    half3 rockAlbedo = _RockColor.rgb * min(rock * 1.28, 1.8) * lerp(1.0, 0.70, wetness);
                    albedo = lerp(albedo, rockAlbedo, rockMask);
                    normalWS = normalize(lerp(normalWS, rockNormal, rockMask));
                }

                // ---- 비 젖음 ----
                // SurfaceWetness가 _BaseColor와 _Smoothness를 이미 고르게 바꿔 둔 위에서, 평평한 곳은 더
                // 젖게 하고 비탈은 덜 젖게 한다. wetness가 0이면 색은 원래 값 그대로다(매끈함은 마른 땅에서도 낮춘다).
                half flatness = smoothstep(0.86, 0.985, (half)N.y) * (1.0 - rockMask);
                // 웅덩이: 얼룩 값이 낮은 자리부터, 땅이 어느 정도 젖은 뒤에 고인다.
                half puddleLevel = _PuddleAmount * smoothstep(0.35, 1.0, wetness);
                half puddle = smoothstep(0.0, 0.10, puddleLevel - (mid * 0.35 + blotch * 0.65)) * flatness * step(0.001, puddleLevel);

                // 흙과 풀은 거칠고 틈이 많아 젖어도 하늘을 비추지 않고 색만 짙어진다. 비추는 것은 웅덩이뿐이다.
                // 바위 면은 조금 더 매끈하지만 유리처럼 보이지 않을 만큼만 올린다.
                half smoothness = _Smoothness * lerp((half)0.25, (half)0.55, rockMask * wetness);
                smoothness = lerp(smoothness, 0.88, puddle);
                half specular = lerp((half)0.012, (half)0.022, puddle);
                albedo *= lerp(1.0, lerp(1.18, 0.92, flatness), wetness * (1.0 - rockMask));
                albedo *= lerp(1.0, 0.60, puddle);
                // 고인 물은 땅의 요철을 덮어 거의 평평하다.
                normalWS = normalize(lerp(normalWS, N, puddle * 0.92));

                // ---- URP 조명 ----
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogAndVertexLight.x);
                inputData.vertexLighting = IN.fogAndVertexLight.yzw;
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.specular = specular.xxx;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = 1.0;
                surfaceData.alpha = 1.0;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return half4(color.rgb, 1.0);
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

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            // SSAO가 읽는 법선. 요철을 넣지 않은 기하 법선이면 충분하다(Lit의 단순 경로와 같다).
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }

    // 필요한 패스를 모두 직접 갖고 있으므로 Lit 패스에 기대지 않는다.
    // 컴파일이 안 되면 C#이 isSupported로 걸러 URP Lit을 유지한다.
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
