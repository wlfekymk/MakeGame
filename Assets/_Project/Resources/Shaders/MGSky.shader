// MGSky - 하늘(스카이박스). DayNightCycle이 Resources.Load<Shader>("Shaders/MGSky")로 로드해 매 프레임 값을 넣는다.
//
// 왜 Skybox/Procedural을 대체했나: 내장 셰이더는 색조 하나로 하늘 전체를 물들여, 노을이면 천정까지
// 주황이 되고 밤에는 별도 달도 없는 남색 판이 된다. 여기서는 천정색과 지평선색을 따로 받는다.
//
// 지켜야 하는 약속:
//  * 지평선(dir.y <= 0)의 색은 **안개색과 정확히 같다**(_GroundColor). 바다가 안개로 사라지는 색과
//    하늘이 시작되는 색이 같아야 수평선에 이음매가 안 생긴다. 그래서 _Exposure도 곱하지 않는다.
//    방향성 있는 노을빛은 SunScatterFX(화면 패스)가 하늘과 바다와 섬에 **한꺼번에** 얹는다.
//  * _Exposure는 StormEffects가 번개 섬광 때 곱해 쓰는 프로퍼티다. 이름을 바꾸지 말 것.
//  * 해와 달의 방향은 라이트가 아니라 프로퍼티로 받는다. 리플렉션 큐브맵을 구울 때는 카메라 패스의
//    조명 상수가 없을 수 있고, 밤에는 디렉셔널 라이트가 '달'이라 해의 위치를 알 수 없기 때문이다.
Shader "MG/Sky"
{
    Properties
    {
        _ZenithColor("천정색", Color) = (0.16, 0.42, 0.78, 1)
        _GroundColor("지평선색(= 안개색)", Color) = (0.70, 0.81, 0.92, 1)
        _MidColor("노을 중간색(산호~자홍). _Golden만큼 섞인다", Color) = (0.86, 0.36, 0.46, 1)
        _GlowColor("해 주변 산란색", Color) = (1, 0.85, 0.65, 1)
        _SunDiscColor("해 원반색", Color) = (1, 0.95, 0.85, 1)
        _SunDir("해 방향(월드)", Vector) = (0, 1, 0, 0)
        _MoonDir("달 방향(월드)", Vector) = (0, -1, 0, 0)
        _Exposure("노출 배수(번개가 곱해 쓴다)", Float) = 1
        _SunSize("해 원반 반지름(라디안)", Float) = 0.022
        _Glow("해 주변 산란 세기", Float) = 0.5
        _Golden("노을 정도(0~1)", Range(0,1)) = 0
        _Night("밤 정도(0~1). 별과 달이 이 값으로 나타난다", Range(0,1)) = 0
        _Overcast("흐린 정도(0~1). 해, 달, 별을 가린다", Range(0,1)) = 0
        _StarRotation("별 회전(라디안)", Float) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Sky"
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #include "MGSkyCore.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.dirWS = IN.positionOS.xyz;
                return OUT;
            }

            float4 frag(Varyings IN) : SV_Target
            {
                return MGSkyColor(normalize(IN.dirWS));
            }
            ENDHLSL
        }
    }

    // 폴백 없음 - 로드하지 못하면 DayNightCycle이 예전 Skybox/Procedural 경로를 그대로 쓴다.
}
