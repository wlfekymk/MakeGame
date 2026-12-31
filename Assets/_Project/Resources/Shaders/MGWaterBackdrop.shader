// MGWaterBackdrop - 물속에서 올려다볼 때 수면 너머(하늘, 구름, 섬)를 물빛으로 먼저 덮는 화면 크기 쿼드.
//
// 수면(MGOcean)은 물결 메시라서 카메라에 아주 가까우면 근평면에 잘리고, 먼 곳은 수평선보다 조금 못 미쳐 끝난다.
// 그 틈으로 물 밖 하늘이 그대로 드러나 화면이 가로로 갈라져 보였다. 수면보다 먼저 물빛을 깔아 두면
// 틈에는 물빛이 남고, 수면이 그려지는 곳은 수면이 다시 덮는다. 머리 위(스넬의 창)는 물 밖이 보여야 하므로 비운다.
// 물 밖에서도 눈이 수면에 바짝 붙으면 발치의 수면이 근평면에 잘려 화면 아래에 하늘색 띠가 드러난다. 그때는 바다색을 깐다.
// 켜고 끄기와 값 넣기는 UnderwaterVisuals가 한다. 이 셰이더가 없으면 틈이 보일 뿐 다른 것은 그대로다.
Shader "MG/WaterBackdrop"
{
    Properties
    {
        _SeaLevel("해수면 y(C#이 넣는다)", Float) = 0.0
        _EyeUnder("보이는 수면에서 눈까지의 깊이(m). 물 밖이면 음수(C#이 넣는다)", Float) = 1.0
        _SkimColor("수면 바로 아래의 물속 안개색(C#이 넣는다)", Color) = (0.06, 0.31, 0.46, 1)
        _BodyBlend("물속 안개색(0)에서 바다색(1)으로 옮겨 간 정도(C#이 넣는다)", Float) = 0.0
        _BodyColor("물 밖에서 까는 바다색(MGOcean의 깊은 물색과 같게)", Color) = (0.019, 0.137, 0.327, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            // 구름(2900)과 먼 섬(2910) 다음, 바다 수면(2999)보다 먼저.
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WaterBackdrop"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float _MG_RainIntensity; // RainWetness.cs

            CBUFFER_START(UnityPerMaterial)
                float _SeaLevel;
                float _EyeUnder;
                half4 _BodyColor;
                half4 _SkimColor;
                float _BodyBlend;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            // MGCaustics와 같은 화면 덮기: 쿼드의 [-0.5, 0.5]를 그대로 클립 좌표로 편다.
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = float4(IN.positionOS.xy * 2.0, UNITY_NEAR_CLIP_VALUE, 1.0);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 screenUV = IN.positionCS.xy / _ScaledScreenParams.xy;
                float rawDepth = SampleSceneDepth(screenUV);
                float3 positionWS = ComputeWorldSpacePosition(screenUV, rawDepth, UNITY_MATRIX_I_VP);
                float3 dir = normalize(positionWS - _WorldSpaceCameraPos);

                float eyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float isSky = step(_ProjectionParams.z * 0.98, eyeDepth);

                if (_EyeUnder <= 0.0)
                {
                    // 수면이 근평면보다 가까워 잘리는 방향. 물결 때문에 조금 넉넉히 잡는다(수면이 있으면 곧 덮인다).
                    float forward = dot(dir, -UNITY_MATRIX_V[2].xyz);
                    float cut = step(-_EyeUnder * forward, _ProjectionParams.y * 2.0 * max(-dir.y, 0.0)) * step(dir.y, -0.02);
                    // 물속의 손이나 가까운 바닥은 물길만큼만 흐려진다.
                    float below = max(isSky, step(positionWS.y, _SeaLevel) * (1.0 - exp(-0.2 * eyeDepth))) * cut;
                    Light mainLight = GetMainLight();
                    half3 water = _BodyColor.rgb;
                    water = lerp(water, dot(water, half3(0.2126, 0.7152, 0.0722)) * half3(0.90, 1.03, 1.05), 0.72 * saturate(_MG_RainIntensity));
                    water *= SampleSH(half3(0, 1, 0)) + mainLight.color * saturate(mainLight.direction.y);
                    // 눈이 수면에 닿을수록 물속 안개색에 가까워져, 드나드는 순간 색이 튀지 않는다.
                    water = lerp(_SkimColor.rgb, water, saturate(_BodyBlend));
                    return half4(water, below);
                }

                // 물속의 물체는 덮지 않는다. 아무것도 없거나 수면 위로 솟은 것만 덮는다(0.25m는 물결의 여유).
                float beyond = max(isSky, step(_SeaLevel + 0.25, positionWS.y));
                // MGOcean의 스넬의 창과 같은 각. 그 밖은 전반사라 물 밖이 비치지 않는다.
                half window = (half)smoothstep(0.60, 0.70, dir.y);
                return half4(unity_FogColor.rgb, (half)beyond * (1.0 - window));
            }
            ENDHLSL
        }
    }

    Fallback Off
}
