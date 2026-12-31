// MGBlast - 다이너마이트 폭발 입자 전용 URP 셰이더. BlastEffect가 Resources.Load<Shader>("Shaders/MGBlast")로 쓴다.
//
// 큰 입자가 땅을 뚫고 들어가면 만나는 자리가 가로선으로 잘려 보인다. 카메라에서 본 입자와 그 뒤 땅의 거리 차이로
// 서서히 투명해지게 해 이 선을 없앤다(소프트 파티클). URP 기본 입자 셰이더의 같은 기능은 키워드라서 빌드에서 빠질 수 있어 쓰지 않는다.
//  * 색 = 입자 색 x 텍스처 x _BaseColor. _BaseColor는 1을 넘는 선형 값이므로 C#에서 SetVector로 넣는다.
//  * _DstBlend가 OneMinusSrcAlpha(10)면 뒤를 가리고 One(1)이면 빛을 더한다.
Shader "MG/Blast"
{
    Properties
    {
        _BaseMap("입자 모양(알파)", 2D) = "white" {}
        [HDR] _BaseColor("밝기 배수(선형)", Color) = (1, 1, 1, 1)
        _SoftDistance("땅에 닿기 전 투명해지는 거리(m, 카메라 방향)", Float) = 2.0
        [HideInInspector] _DstBlend("섞는 방식", Float) = 10
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Blast"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha [_DstBlend]
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float _SoftDistance;
                float _DstBlend;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
                float  eyeDepth   : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.color = IN.color;
                OUT.uv = IN.uv;
                OUT.eyeDepth = -TransformWorldToView(positionWS).z;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float4 puff = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * IN.color;
                float2 screenUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float soft = smoothstep(0.0, 1.0, saturate((sceneEye - IN.eyeDepth) / max(_SoftDistance, 0.001)));
                // 카메라 바로 앞의 큰 입자는 화면을 통째로 덮으므로 함께 흐리게 한다.
                float near = saturate((IN.eyeDepth - 0.4) / 1.2);
                return half4(puff.rgb * _BaseColor.rgb, puff.a * _BaseColor.a * soft * near);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
