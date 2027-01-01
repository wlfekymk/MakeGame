// MGDeepGlow - 해구에서 스스로 빛나는 것들(해파리, 발광석, 초롱)의 작은 URP 셰이더.
//
// DeepTrench가 Resources.Load로 읽는다. 못 읽으면 발광석은 단색 재질로 넘어가고 해파리와 초롱은 만들지 않는다.
//  · 불투명(_SrcBlend One, _DstBlend Zero, _ZWrite 1): 발광석, 초롱. 면마다 밝기가 달라 깎인 돌로 읽힌다.
//  · 반투명(_SrcBlend One, _DstBlend OneMinusSrcAlpha, _ZWrite 0): 해파리. 가장자리가 밝고 속이 비친다.
// 그림자와 깊이 패스는 두지 않는다. 안개는 빛나는 만큼 덜 먹어, 물빛에 묻힌 뒤에도 점으로 남는다.
Shader "MG/DeepGlow"
{
    Properties
    {
        [HDR] _Color("몸 색", Color) = (0.05, 0.20, 0.24, 1)
        [HDR] _Glow("빛 색", Color) = (0.2, 1.4, 1.5, 1)
        _RimPower("가장자리 빛의 좁기", Float) = 2.0
        _Core("정면 밝기(0~1)", Range(0.0, 1.0)) = 0.35
        _Opacity("불투명도", Range(0.0, 1.0)) = 1.0
        _Pulse("x = 오므리는 정도, y = 빠르기, z = 모델 높이(m), w = 밝기 숨쉬기", Vector) = (0, 1, 1, 0.15)
        _SrcBlend("Src", Float) = 1
        _DstBlend("Dst", Float) = 0
        _ZWrite("ZWrite", Float) = 1
        _Cull("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _Glow;
                float4 _Pulse;
                half _RimPower;
                half _Core;
                half _Opacity;
                float _SrcBlend;
                float _DstBlend;
                float _ZWrite;
                float _Cull;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 fogBeat    : TEXCOORD2; // x = 안개, y = 밝기
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                // 물체마다 박자가 다르다. 자리를 씨앗으로 쓰면 움직이며 바뀌므로 크기를 씨앗으로 쓴다.
                float size = length(float3(UNITY_MATRIX_M._m00, UNITY_MATRIX_M._m10, UNITY_MATRIX_M._m20));
                float beat = _Time.y * _Pulse.y + frac(size * 91.7) * 6.2832;
                float3 p = IN.positionOS.xyz;
                // 갓은 오므렸다 펴고, 아래로 늘어진 촉수는 그 뒤를 늦게 따라간다.
                float below = saturate(1.0 - p.y / max(_Pulse.z, 0.01));
                float squeeze = sin(beat - below * 2.4);
                p.xz *= 1.0 + _Pulse.x * squeeze * (0.35 + 0.65 * below);
                p.x += _Pulse.x * 0.35 * below * below * sin(beat * 0.5 + p.y * 5.0);

                OUT.positionWS = TransformObjectToWorld(p);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.fogBeat = float2(ComputeFogFactor(OUT.positionCS.z), 1.0 + _Pulse.w * sin(beat * 0.7));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.normalWS);
                float3 v = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half facing = saturate(abs(dot(n, v)));
                half rim = pow(1.0 - facing, _RimPower);
                // 면의 방향마다 조금씩 다른 밝기. 둥근 몸에서는 부드러운 그늘이 된다.
                half facet = 0.72 + 0.28 * dot(n, normalize(float3(0.35, 0.80, -0.48)));
                half light = lerp(_Core * facet, 1.0, rim) * IN.fogBeat.y;
                half3 glow = _Glow.rgb * light;
                half alpha = saturate(_Opacity * (0.35 + 0.65 * rim));

                half3 body = MixFog(_Color.rgb * facet, IN.fogBeat.x) * alpha;
                half keep = ComputeFogIntensity(IN.fogBeat.x);
                return half4(body + glow * alpha * lerp(keep, 1.0, 0.12), alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
