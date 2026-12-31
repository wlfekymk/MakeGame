// MG/GroundPatch - 지면 위에 얹는 부드러운 덮개(바위땅, 불시착 흙자국) 전용 셰이더.
//
// 왜 따로 만들었나: 덮개는 지형 삼각형을 골라 만든 메시라, 불투명하게 그리면 3~14m짜리 삼각형 변이
// 그대로 경계선이 된다. 여기서는 삼각형을 넉넉히 잡아 두고, 실제 경계는 픽셀마다 정해 녹인다.
//   · _PatchMode 0(바위땅): 정점에 구운 부호값(TEXCOORD2.x, 0이 경계)을 쓴다.
//   · _PatchMode 1(흙자국): 잔해 좌표계에서 세기를 식으로 바로 구한다(CrashSiteSculptor.SoilStrength와 같은 식).
//   두 경우 모두 얼룩과 무늬 밝기로 경계를 흩뜨려 자갈이나 흙이 풀밭으로 스며드는 모양이 된다.
//
// 규약
//   · 섬 지면(Geometry)을 모두 그린 다음 섞고, 깊이는 쓰지 않는다. 그림자와 깊이 패스도 없다(밑의 지형이 담당).
//   · _BaseColor, _Smoothness는 SurfaceWetness가 비에 젖을 때 바꾸는 값이라 이름을 바꾸면 안 된다.
//   · 깊이 패스가 없으므로 렌더러의 Depth Priming을 켜면 사라질 수 있다. 켜기 전에 확인할 것.
//   · 로드에 실패하면 C#이 예전 방식(삼각형 덮개 + URP Lit)을 그대로 쓴다.
Shader "MG/GroundPatch"
{
    Properties
    {
        [MainTexture] _BaseMap("표면 무늬", 2D) = "white" {}
        [MainColor] _BaseColor("기준색", Color) = (0.5, 0.5, 0.5, 1)
        [Normal] _BumpMap("표면 노멀맵", 2D) = "bump" {}
        _NoiseMap("얼룩(A) - ground.png", 2D) = "gray" {}
        _Smoothness("매끈함", Range(0.0, 1.0)) = 0.15
        _BumpScale("요철 세기", Range(0.0, 2.0)) = 1.0
        _PatchTile("무늬 한 칸(m)", Float) = 4.0
        _TexGain("무늬 밝기 배율(평균을 1 근처로)", Float) = 1.0
        _PatchMode("0 = 정점 부호값, 1 = 흙자국 식", Float) = 0
        _ToneMul("두 번째 톤(기준색에 곱하는 선형 배율)", Vector) = (1, 1, 1, 0)
        _SoilFrame("흙자국 원점 xz, 기수 방향 xz", Vector) = (0, 0, 0, 1)
        _SoilShape("꼬리 끝, 기수 끝, 옆 폭", Vector) = (-35, 20, 11.5, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+10" "IgnoreProjector" = "True" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off
            ZTest LEqual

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

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _Smoothness;
                half _BumpScale;
                float _PatchTile;
                half _TexGain;
                half _PatchMode;
                half4 _ToneMul;
                float4 _SoilFrame;
                float4 _SoilShape;
            CBUFFER_END

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);   SAMPLER(sampler_BumpMap);
            TEXTURE2D(_NoiseMap);  SAMPLER(sampler_NoiseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 field      : TEXCOORD2; // x = 경계까지의 부호값(양수 = 안쪽)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4 fogAndVertexLight : TEXCOORD2;
                float field       : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // 정점: 월드 위치, 법선, 경계 부호값을 넘긴다.
            Varyings vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.field = IN.field.x;
                OUT.fogAndVertexLight.x = ComputeFogFactor(OUT.positionCS.z);
                OUT.fogAndVertexLight.yzw = VertexLighting(OUT.positionWS, OUT.normalWS);
                return OUT;
            }

            // 흙자국 세기(0~1). CrashSiteSculptor.SoilStrength와 같은 식이다.
            half SoilStrength(float2 xz)
            {
                float2 p = xz - _SoilFrame.xy;
                float along = dot(p, _SoilFrame.zw);
                float across = p.x * _SoilFrame.w - p.y * _SoilFrame.z;
                float envelope = smoothstep(0.0, 8.0, along - _SoilShape.x)
                    * (1.0 - smoothstep(0.0, 6.0, along - (_SoilShape.y - 6.0)));
                return (half)(envelope * (1.0 - smoothstep(0.0, 1.0, abs(across) / _SoilShape.z)));
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float2 xz = IN.positionWS.xz;
                const float2x2 rot = float2x2(0.7986, -0.6018, 0.6018, 0.7986);

                // 크기와 방향이 다른 두 겹을 얼룩으로 섞어, 멀리서 무늬가 줄지어 되풀이되지 않게 한다.
                float2 uvA = xz / _PatchTile;
                float2 uvB = mul(rot, xz) * (0.27 / _PatchTile);
                half broad = SAMPLE_TEXTURE2D(_NoiseMap, sampler_NoiseMap, mul(rot, xz) / 47.0).a;
                half small = SAMPLE_TEXTURE2D(_NoiseMap, sampler_NoiseMap, xz.yx / 9.3 + 0.37).a;
                half layer = lerp((half)0.25, (half)0.55, smoothstep(0.30, 0.62, broad));

                half3 texA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvA).rgb;
                half3 texB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvB).rgb;
                half3 tex = lerp(texA, texB, layer);
                half rawLum = dot(tex, half3(0.333, 0.333, 0.334));
                tex *= _TexGain;
                // 무늬 밝기에서 평균을 뺀 값. 밝은 알갱이가 경계 밖으로 조금 더 튀어나온다.
                half grain = clamp(rawLum * lerp((half)1.28, (half)1.1, _PatchMode) - 0.72, -0.5, 0.5);

                // ---- 덮는 정도 ----
                half ragged = (broad - 0.45) * 0.45 + (small - 0.45) * 0.55;
                half coverage;
                half tone;
                if (_PatchMode > 0.5)
                {
                    half strength = SoilStrength(xz);
                    half s = strength + ragged * 0.60 + grain * 0.25;
                    coverage = smoothstep(0.08, 0.62, s) * saturate(strength * 8.0); // 모래로 넓게 풀린다
                    tone = 1.0 - smoothstep(0.16, 0.66, s);
                }
                else
                {
                    half s = (half)IN.field + ragged * 0.13 + grain * 0.07;
                    coverage = smoothstep(-0.035, 0.035, s);
                    // 가파른 면은 지형 셰이더가 세 방향 투영 바위로 이미 그리므로 비켜 준다.
                    coverage *= smoothstep(0.70, 0.82, (half)N.y);
                    tone = smoothstep(0.20, 0.75, broad * 0.6 + small * 0.4) * 0.6;
                }
                clip(coverage - 0.004);

                // 바위땅은 균열의 명암을 살린다. 밝게 바꾼 무늬는 햇빛 아래에서 균열이 묻혀 모래처럼 보였다.
                tex *= lerp((half)0.25 + rawLum * 1.32, (half)1.0, _PatchMode);

                half3 albedo = _BaseColor.rgb * tex * lerp(half3(1, 1, 1), _ToneMul.rgb, tone);
                // 수십 미터 단위의 밝기 차이. 넓은 바위땅이 한 장짜리 무늬로 보이지 않게 한다.
                albedo *= lerp((half)0.82, (half)1.14, broad);

                half3 nA = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvA), _BumpScale);
                // 요철은 촘촘한 겹만 쓴다. 15m로 늘린 겹에 요철을 주면 몇 미터짜리 모래 물결처럼 보인다.
                float3 normalWS = normalize(N + float3(nA.x, 0.0, nA.y));

                // 마른 땅은 하늘을 비추지 않는다. 젖으면 _Smoothness가 올라와 바위만 은은하게 매끈해진다.
                half smoothness = _Smoothness * lerp((half)0.45, (half)0.28, _PatchMode);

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
                surfaceData.specular = half3(0.015, 0.015, 0.015);
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = 1.0;
                surfaceData.alpha = 1.0;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return half4(color.rgb, coverage);
            }
            ENDHLSL
        }
    }

    // 덮개라 안 그려져도 밑의 지형이 남는다. 분홍색 대신 조용히 빠지게 한다.
    Fallback Off
}
