// MGCracks - 캐는 중인 바위에 가는 금(BreakDebris가 만든다).
//
// 바위 렌더러의 두 번째 재질로 얹어 같은 메시를 한 번 더 그린다. 그림 없이 3차원 세포 무늬의 경계를 선으로 쓰므로
// uv와 상관없이 면을 가로질러 이어진다. 밑그림에 곱하기만 하고 깊이는 쓰지 않는다.
Shader "MG/Cracks"
{
    Properties
    {
        _Amount("금의 정도(0~1)", Range(0.0, 1.0)) = 0.5
        _Scale("1m에 들어가는 세포 수", Float) = 6.5
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "AlphaTest+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Amount;
                float _Scale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 cell       : TEXCOORD0;
                float  fade       : TEXCOORD1;
            };

            float3 CrackHash(float3 p)
            {
                p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)), dot(p, float3(113.5, 271.9, 124.6)));
                return frac(sin(p) * 43758.5453);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 originWS = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.cell = (positionWS - originWS) * _Scale + 17.0;
                OUT.fade = 1.0 - smoothstep(9.0, 16.0, distance(positionWS, _WorldSpaceCameraPos));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // 선이 곧지 않게 조금 일그러뜨린다.
                float3 p = IN.cell + 0.09 * sin(IN.cell.yzx * 7.3) + 0.05 * sin(IN.cell.zxy * 17.1);
                float3 corner = floor(p);
                float3 local = p - corner;
                int x, y, z;
                float best = 64.0;
                float3 nearest = 0.0;
                for (x = -1; x <= 1; x++)
                    for (y = -1; y <= 1; y++)
                        for (z = -1; z <= 1; z++)
                        {
                            float3 cellStep = float3(x, y, z);
                            float3 toSeed = cellStep + CrackHash(corner + cellStep) - local;
                            float d = dot(toSeed, toSeed);
                            if (d < best)
                            {
                                best = d;
                                nearest = toSeed;
                            }
                        }

                // 가장 가까운 씨앗과 이웃 씨앗의 가운데 면까지의 거리. 선의 굵기가 고르다.
                float edge = 8.0;
                for (x = -1; x <= 1; x++)
                    for (y = -1; y <= 1; y++)
                        for (z = -1; z <= 1; z++)
                        {
                            float3 cellStep = float3(x, y, z);
                            float3 toSeed = cellStep + CrackHash(corner + cellStep) - local;
                            float3 apart = toSeed - nearest;
                            float gap = dot(apart, apart);
                            if (gap > 0.0001)
                                edge = min(edge, dot(0.5 * (nearest + toSeed), apart) / sqrt(gap));
                        }

                // 금은 바위를 고르게 덮지 않고 군데군데 끊긴다. 정도가 커질수록 이어지고 굵어진다.
                float patchy = sin(IN.cell.x * 1.7 + 1.1 * sin(IN.cell.z * 1.3)) * sin(IN.cell.y * 1.9 + 0.7) + 0.6 * sin(IN.cell.z * 2.3 + IN.cell.x);
                float open = smoothstep(-0.25, 0.55, patchy + lerp(-0.35, 0.75, _Amount));
                float width = lerp(0.016, 0.040, _Amount) * open;
                float blur = clamp(fwidth(edge), 0.006, 0.2);
                half crack = (1.0 - smoothstep(width * 0.4, width + blur, edge)) * open * IN.fade * lerp(0.62, 0.85, _Amount);
                return half4((1.0 - crack).xxx, 1.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
