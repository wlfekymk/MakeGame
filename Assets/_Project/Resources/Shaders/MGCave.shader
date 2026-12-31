// MG/Cave - 걸어 들어가는 동굴의 벽, 천장, 바닥, 종유석, 물웅덩이 전용 셰이더.
//
// 왜 따로 만들었나: 하늘빛(앰비언트)과 하늘 반사는 어디서나 똑같이 들어와서, Lit으로 그리면 굴 안쪽이 바깥
// 그늘만큼 밝다. 여기서는 정점마다 구해 둔 "드는 하늘빛"을 곱해 입구에서 안쪽으로 갈수록 어두워지게 한다.
// 태양과 횃불, 모닥불 같은 광원은 Lit과 똑같이 받는다.
//
// 정점 값(IslandCaves.ToMesh): UV0.x = 드는 하늘빛 0~1, UV0.y = 젖은 정도 0~1. UV0.y가 2면 웅덩이 수면이다.
Shader "MG/Cave"
{
    Properties
    {
        [MainTexture] _BaseMap("바위 무늬", 2D) = "gray" {}
        [Normal] _BumpMap("바위 노멀맵", 2D) = "bump" {}
        _StrataMap("옆면의 지층 무늬 - strata.png", 2D) = "gray" {}
        [Normal] _StrataBumpMap("옆면의 지층 노멀맵 - strata_n.png", 2D) = "bump" {}
        _GroundMap("바닥 흙 무늬(RGB) + 넓은 얼룩(A) - ground.png", 2D) = "white" {}
        _RockColor("바위색", Color) = (0.5, 0.5, 0.52, 1)
        _EarthColor("바닥 흙색", Color) = (0.47, 0.38, 0.28, 1)
        _FloorMoss("빛 드는 바닥의 이끼와 풀", Range(0, 1)) = 0
        _Shimmer("벽과 천장에 어른거리는 물빛(해식 동굴)", Range(0, 2)) = 0
        _CausticsMap("물빛 그물 - caustics.png", 2D) = "black" {}
        _RockTile("바위 무늬 한 칸(m)", Float) = 3.0
        _BumpScale("바위 요철 세기", Range(0.0, 2.0)) = 1.4
        _Bounce("되비친 빛의 바닥값", Range(0.0, 0.3)) = 0.12
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // 모든 패스가 같은 CBUFFER를 써야 SRP Batcher가 묶는다.
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _RockColor;
            half4 _EarthColor;
            half _FloorMoss;
            half _Shimmer;
            float _RockTile;
            half _BumpScale;
            half _Bounce;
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
            TEXTURE2D(_StrataMap);    SAMPLER(sampler_StrataMap);
            TEXTURE2D(_StrataBumpMap); SAMPLER(sampler_StrataBumpMap);
            TEXTURE2D(_GroundMap);    SAMPLER(sampler_GroundMap);
            TEXTURE2D(_CausticsMap);  SAMPLER(sampler_CausticsMap);

            float _MG_CaveSkyGain;
            float4 _MG_CaveFill; // 바위끼리 여러 번 되비춘 빛(CaveLight가 시각과 날씨에 맞춰 넣는다)

            // 되비친 물빛 한 방향. 서로 다르게 흐르는 두 겹이 겹친 곳만 밝고, 가는 선이 아니라 뭉근한 얼룩으로 읽는다.
            half MGShimmer(float2 at)
            {
                at *= 0.24;
                half a = SAMPLE_TEXTURE2D_BIAS(_CausticsMap, sampler_CausticsMap, at + _Time.y * float2(0.021, 0.013), 3.5).g;
                half b = SAMPLE_TEXTURE2D_BIAS(_CausticsMap, sampler_CausticsMap, at.yx * 0.83 - _Time.y * float2(0.016, 0.022), 3.5).g;
                return saturate(sqrt(max(a * b, 1e-6)) * 2.0);
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4 fogAndVertexLight : TEXCOORD2;
                half2 lightAndDamp : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // 정점: 월드 위치와 법선, 구워 둔 빛과 젖음을 넘긴다(무늬 좌표는 픽셀에서 월드 위치로 만든다).
            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.lightAndDamp = IN.uv;
                OUT.fogAndVertexLight.x = ComputeFogFactor(OUT.positionCS.z);
                OUT.fogAndVertexLight.yzw = VertexLighting(OUT.positionWS, OUT.normalWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                half daylight = saturate(IN.lightAndDamp.x);
                half damp = saturate(IN.lightAndDamp.y);
                half water = step(1.5, IN.lightAndDamp.y);

                // ---- 바위: 세 방향 투영 ----
                // 지층은 옆에서 본 띠라 비스듬한 윗면에 찍으면 등고선처럼 퍼진다. 45도까지는 위에서 투영한 무늬가 이기게 한다.
                float3 w = pow(abs(N) * float3(1.0, 1.35, 1.0), 4.0);
                w /= (w.x + w.y + w.z);
                float3 p = IN.positionWS / _RockTile;
                // 옆면은 지층 무늬(한 장 6m). 지층은 섬 전체가 한쪽으로 6도쯤 기운다. 지형, 바위, 동굴이 같은 식을 쓴다.
                float bedY = IN.positionWS.y + dot(IN.positionWS.xz, float2(0.07, 0.09));
                float3 q = float3(IN.positionWS.x, bedY, IN.positionWS.z) / 6.0;
                half3 rock =
                    SAMPLE_TEXTURE2D(_StrataMap, sampler_StrataMap, q.zy).rgb * w.x +
                    SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, p.xz).rgb * w.y +
                    SAMPLE_TEXTURE2D(_StrataMap, sampler_StrataMap, q.xy).rgb * w.z;
                half2 rx = UnpackNormalScale(SAMPLE_TEXTURE2D(_StrataBumpMap, sampler_StrataBumpMap, q.zy), _BumpScale).xy;
                half2 ry = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, p.xz), _BumpScale).xy;
                half2 rz = UnpackNormalScale(SAMPLE_TEXTURE2D(_StrataBumpMap, sampler_StrataBumpMap, q.xy), _BumpScale).xy;
                float3 bump = float3(0.0, rx.y, rx.x) * w.x + float3(ry.x, 0.0, ry.y) * w.y + float3(rz.x, rz.y, 0.0) * w.z;

                // 가로로 누운 지층과 세로로 흘러내린 물자국. 넓은 무늬라 바위 결의 되풀이도 숨긴다.
                float side = IN.positionWS.x * 0.7 + IN.positionWS.z * 0.72;
                half strata = SAMPLE_TEXTURE2D(_GroundMap, sampler_GroundMap, float2(side * 0.012, bedY * 0.085)).a;
                half streak = SAMPLE_TEXTURE2D(_GroundMap, sampler_GroundMap, float2(side * 0.11, IN.positionWS.y * 0.014 + 0.37)).a;
                half blotch = SAMPLE_TEXTURE2D(_GroundMap, sampler_GroundMap, IN.positionWS.xz * 0.045 + IN.positionWS.y * 0.02).a;
                half steep = 1.0 - smoothstep(0.55, 0.85, abs((half)N.y));

                // 무늬의 선형 평균이 약 0.56이라 1.28을 곱해 바깥 절벽(MG/Terrain)과 밝기를 맞춘다.
                half3 albedo = _RockColor.rgb * min(rock * 1.28, 1.8);
                albedo *= lerp(half3(1, 1, 1), lerp(half3(0.72, 0.66, 0.60), half3(1.16, 1.10, 1.00), smoothstep(0.32, 0.62, strata)), 0.55);

                // ---- 바닥: 흙과 자갈 ----
                half floorMask = smoothstep(0.62, 0.90, (half)N.y + (blotch - 0.5) * 0.35);
                half3 earthTex = SAMPLE_TEXTURE2D(_GroundMap, sampler_GroundMap, IN.positionWS.xz / 2.6).rgb;
                half3 earth = _EarthColor.rgb * earthTex * lerp(0.75, 1.15, blotch);
                // 천장이 크게 뚫린 굴은 빛이 드는 바닥이 이끼와 풀로 덮인다.
                earth = lerp(earth, half3(0.13, 0.19, 0.055) * (0.55 + earthTex.g * 1.3), _FloorMoss * smoothstep(0.22, 0.55, daylight + (blotch - 0.5) * 0.35));
                albedo = lerp(albedo, earth, floorMask * 0.88);
                bump *= lerp(1.0, 0.45, floorMask);

                // ---- 이끼: 빛이 들고 바위가 드러난 옆면과 윗면에만 ----
                half moss = smoothstep(0.16, 0.55, daylight) * smoothstep(-0.25, 0.45, (half)N.y) * (1.0 - floorMask)
                    * smoothstep(0.42, 0.66, blotch * 0.6 + streak * 0.4);
                albedo = lerp(albedo, half3(0.10, 0.145, 0.045) * (0.6 + rock.g), moss * 0.75);

                // ---- 젖음: 물자국과 웅덩이 둘레 ----
                half wet = saturate(damp * 0.55 + steep * smoothstep(0.52, 0.70, streak) * 0.8);
                albedo *= lerp(1.0, 0.58, wet);
                half smoothness = lerp((half)0.12, (half)0.62, wet);
                half specular = lerp((half)0.015, (half)0.03, wet);
                // 하늘이 보이지 않는 안쪽까지 하늘을 비추면 바위 결의 모서리만 푸른 실처럼 떠오른다.
                smoothness *= lerp(0.3, 1.0, saturate(daylight * 4.0 + water));
                float3 normalWS = normalize(N + bump);

                // 수면: 바닥이 비치는 어두운 물. 거의 평평하다.
                albedo = lerp(albedo, half3(0.035, 0.050, 0.048), water);
                smoothness = lerp(smoothness, 0.93, water);
                specular = lerp(specular, 0.022, water);
                normalWS = normalize(lerp(normalWS, float3(bump.x * 0.03, 1.0, bump.z * 0.03), water));

                // ---- URP 조명 ----
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogAndVertexLight.x);
                inputData.vertexLighting = IN.fogAndVertexLight.yzw;
                // 플레이어가 굴 안에 있으면 하늘빛 전체가 줄어 있다(DayNightCycle). 여기서는 구운 값으로 이미 줄이므로 되돌린다.
                inputData.bakedGI = SampleSH(normalWS) * max(_MG_CaveSkyGain, 1.0);
                // 안쪽까지 닿는 빛은 흙과 바위에 여러 번 되비친 빛이라 하늘처럼 파랗지 않다. 밝기는 그대로 둔다.
                half skyLum = dot(inputData.bakedGI, half3(0.2126, 0.7152, 0.0722));
                inputData.bakedGI = lerp(skyLum * half3(1.10, 0.99, 0.86), inputData.bakedGI, smoothstep(0.15, 0.7, daylight));
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.specular = specular.xxx;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = max(daylight, _Bounce); // 하늘빛과 하늘 반사에만 걸린다
                surfaceData.alpha = 1.0;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);

                // 되비친 빛: 입구와 구멍에서 멀수록 줄지만 낮에는 벽의 굴곡이 읽힐 만큼 남는다. 위를 보는 면이 조금 더 밝다.
                half reached = 0.45 + 0.55 * saturate(daylight * 6.0);
                color.rgb += albedo * _MG_CaveFill.rgb * (reached * (0.80 + 0.30 * (half)normalWS.y));

                // ---- 물빛: 입구의 물에 비친 햇빛이 벽과 천장에 일렁인다. 서로 다르게 흐르는 두 겹이 겹친 곳만 밝다 ----
                UNITY_BRANCH
                if (_Shimmer > 0.001)
                {
                    // 벽에서도 늘어나지 않게 세 방향에서 입힌다. 되비친 빛은 초점이 풀려 있으므로 밉을 올려 흐리게 읽는다.
                    float3 side = abs(N);
                    side *= side;
                    side /= side.x + side.y + side.z;
                    half web = MGShimmer(IN.positionWS.zy) * side.x + MGShimmer(IN.positionWS.xz) * side.y
                        + MGShimmer(IN.positionWS.xy) * side.z;
                    half reach = smoothstep(0.05, 0.45, daylight) * saturate(1.15 - 0.11 * max(IN.positionWS.y, 0.0)) * smoothstep(0.75, 0.2, (half)N.y);
                    // 물을 거친 빛이라 햇빛의 노란 기와 바위색을 따르지 않고 옅은 청록으로 번진다.
                    half gray = dot(albedo, half3(0.30, 0.59, 0.11)) * dot(_MainLightColor.rgb, half3(0.30, 0.59, 0.11));
                    color.rgb += gray * half3(0.62, 0.98, 1.0) * (web * 0.60 * reach * _Shimmer);
                }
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
    // 컴파일이 안 되면 IslandCaves가 isSupported로 걸러 바위 재질로 대신한다.
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
