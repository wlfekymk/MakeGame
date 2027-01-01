// MG/Rock - 섬 바위 모델(rock_*, rockform_*) 전용 셰이더.
//
// 왜 따로 만들었나: 바위마다 UV로 무늬 한 장을 입히면 크기에 따라 결이 늘어나거나 뭉개지고, 서로 겹쳐 놓은
// 바위의 이음매가 드러난다. 월드 좌표로 무늬를 찍으면 바위끼리, 그리고 뒤의 절벽(MG/Terrain)과 결이 이어진다.
//   1. 모델에 구워 둔 그늘짐과 모서리 값으로 틈은 어둡게, 닳은 모서리는 밝게 칠한다.
//   2. 지층과 물자국은 절벽, 동굴과 같은 식을 쓴다.
//   3. 하늘을 보는 면에는 흙과 풀이 앉고, 바닷물이 닿는 높이는 젖어 짙다.
//
// 정점 값(Tools/blender/units/rock_forms3.py): UV0.x = 그늘짐(1이 트인 곳), UV0.y = 도드라짐(0.5가 평평한 곳).
Shader "MG/Rock"
{
    Properties
    {
        [MainTexture] _BaseMap("바위 무늬", 2D) = "gray" {}
        [Normal] _BumpMap("바위 노멀맵", 2D) = "bump" {}
        _StrataMap("옆면의 지층 무늬 - strata.png", 2D) = "gray" {}
        [Normal] _StrataBumpMap("옆면의 지층 노멀맵 - strata_n.png", 2D) = "bump" {}
        _GroundMap("바닥 흙 무늬(RGB) + 넓은 얼룩(A) - ground.png", 2D) = "white" {}
        _RockColor("바위색", Color) = (0.5, 0.5, 0.52, 1)
        _TopColor("윗면에 앉는 흙과 풀 색", Color) = (0.35, 0.40, 0.22, 1)
        _TopAmount("윗면 덮임", Range(0.0, 1.0)) = 0.6
        _RockTile("바위 무늬 한 칸(m)", Float) = 3.2
        _BumpScale("바위 요철 세기", Range(0.0, 2.0)) = 1.3
        // 깊은 바다 바닥(DeepTrench)만 쓴다. 평평한 곳에는 모래가 앉고, 조류가 끼어 검게 젖는 처리를 하지 않는다.
        _SeaSandMap("해저 모래 무늬", 2D) = "white" {}
        [Normal] _SeaSandBumpMap("해저 모래 노멀맵", 2D) = "bump" {}
        _SeaSandColor("해저 모래색", Color) = (0.5, 0.48, 0.42, 1)
        _SeaBed("모래 무늬의 기준점 xz, 1m당 칸 수, 켜기(0 또는 1)", Vector) = (0, 0, 1, 0)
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
            half4 _TopColor;
            half _TopAmount;
            float _RockTile;
            half _BumpScale;
            half4 _SeaSandColor;
            float4 _SeaBed;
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
            TEXTURE2D(_SeaSandMap);   SAMPLER(sampler_SeaSandMap);
            TEXTURE2D(_SeaSandBumpMap);

            float _MG_Wetness; // RainWetness.cs가 미는 전역(0 마름 ~ 1 흠뻑)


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
                half2 shadeAndEdge : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // 정점: 월드 위치와 법선, 구워 둔 그늘짐과 도드라짐을 넘긴다(무늬 좌표는 픽셀에서 월드 위치로 만든다).
            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.shadeAndEdge = IN.uv;
                OUT.fogAndVertexLight.x = ComputeFogFactor(OUT.positionCS.z);
                OUT.fogAndVertexLight.yzw = VertexLighting(OUT.positionWS, OUT.normalWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                half shade = saturate(IN.shadeAndEdge.x);
                half edge = saturate(IN.shadeAndEdge.y) * 2.0 - 1.0; // -1 파인 틈 ~ +1 튀어나온 모서리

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

                // ---- 틈과 모서리 ----
                albedo *= lerp((half)0.52, (half)1.06, smoothstep(0.05, 0.75, shade));
                albedo *= 1.0 + edge * (edge > 0.0 ? 0.30 : 0.45);
                albedo *= lerp((half)1.0, (half)0.74, steep * smoothstep(0.54, 0.72, streak));

                // ---- 윗면에 앉은 흙과 풀. 파인 곳부터 쌓이고 모서리는 드러난다 ----
                half sea = (half)_SeaBed.w;
                half wetness = saturate((half)_MG_Wetness) * (1.0 - sea);
                half cover = smoothstep(0.62, 0.90, (half)N.y + (blotch - 0.5) * 0.7 - edge * 0.18) * _TopAmount
                    * smoothstep(0.8, 2.4, IN.positionWS.y);
                half3 topTex = SAMPLE_TEXTURE2D(_GroundMap, sampler_GroundMap, IN.positionWS.xz / 1.9).rgb;
                albedo = lerp(albedo, _TopColor.rgb * topTex, cover);
                bump *= lerp(1.0, 0.5, cover);

                // ---- 물이 닿는 높이: 해수면 위 0.7m까지 짙고 매끈하다. 그 아래는 조류가 낀다 ----
                half tide = 1.0 - smoothstep(0.25, 0.95, IN.positionWS.y + (blotch - 0.5) * 0.9);
                tide *= 1.0 - sea;
                albedo = lerp(albedo, albedo * half3(0.42, 0.46, 0.38), tide);

                half wet = saturate(max(tide, wetness * lerp(0.55, 1.0, saturate((half)N.y))));
                albedo *= lerp((half)1.0, (half)0.72, wetness * (1.0 - tide));
                half smoothness = lerp((half)0.10, (half)0.48, wet) * (1.0 - cover * 0.7);
                half specular = lerp((half)0.014, (half)0.028, wet);

                // ---- 깊은 바다 바닥: 경사가 풀리는 곳부터 모래가 얼룩지게 앉는다. N.y 0.95부터는 옆의 모래 메시와 같은 모래다 ----
                UNITY_BRANCH
                if (_SeaBed.w > 0.5)
                {
                    float2 sandUV = (IN.positionWS.xz - _SeaBed.xy) * _SeaBed.z;
                    half lie = smoothstep(0.68, 0.86, (half)N.y + (blotch - 0.5) * 0.40 * saturate((0.95 - (half)N.y) * 8.0));
                    half3 sand = SAMPLE_TEXTURE2D(_SeaSandMap, sampler_SeaSandMap, sandUV).rgb * _SeaSandColor.rgb;
                    half3 grain = UnpackNormalScale(SAMPLE_TEXTURE2D(_SeaSandBumpMap, sampler_SeaSandMap, sandUV), 1.0);
                    albedo = lerp(albedo, sand, lie);
                    bump = lerp(bump, float3(grain.x, 0.0, grain.y) / max(grain.z, 0.3), lie);
                    specular = lerp(specular, (half)0.04, lie);
                }
                float3 normalWS = normalize(N + bump);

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
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.specular = specular.xxx;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = lerp((half)0.35, (half)1.0, shade);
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
    // 컴파일이 안 되면 RockLook이 isSupported로 걸러 URP Lit으로 대신한다.
    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
