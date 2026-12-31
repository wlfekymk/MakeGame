// MGDistantIsland - 수평선 위 먼 섬의 윤곽. DistantIslands가 메시와 색을 만든다.
//
// 색은 안개색(unity_FogColor)에 배수를 곱해 만든다. 하늘 지평선도 같은 안개색이라 시간과 날씨가
// 바뀌어도 윤곽이 하늘에서 따로 놀지 않는다. 진하기는 정점 알파로 온다.
// 순서: 구름 돔(2900) 뒤, 바다(3000) 앞. 앞의 실제 지형은 깊이 비교로 윤곽을 가린다.
Shader "MG/DistantIsland"
{
    Properties
    {
        _Tint("안개색에 곱할 배수", Color) = (0.42, 0.55, 0.70, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-90" "IgnoreProjector" = "True" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "DistantIsland"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half alpha : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.alpha = IN.color.a;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return half4(unity_FogColor.rgb * _Tint.rgb, IN.alpha * _Tint.a);
            }
            ENDHLSL
        }
    }
}
