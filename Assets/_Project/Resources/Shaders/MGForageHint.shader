// MGForageHint - 채집할 수 있는 것을 은은하게 알리는 덧그림 셰이더(ForageHint가 쓴다).
//
//  · _Glint 0: 채집물의 메시를 한 번 더 그려 제 색을 조금 밝힌다. 가장자리일수록 밝다. 이미 그려진 색에
//    곱하므로(_SrcBlend가 DstColor) 색과 금이 그대로 남고, 어두운 밤에 스스로 빛나 보이지 않는다.
//  · _Glint 1: 작은 사각형에 부드러운 반짝임을 그린다(uv는 -1~1).
// 깊이는 쓰지 않는다. 반짝임의 밝기는 그때의 햇빛과 하늘빛을 따라가 낮에 묻히지 않고 밤에 튀지 않는다.
// 수면(Transparent-1)보다 먼저 그려 물 밖에서 물속 채집물의 빛이 떠 보이지 않는다.
Shader "MG/ForageHint"
{
    Properties
    {
        _Color("빛 색", Color) = (1.0, 0.90, 0.68, 1)
        _SrcBlend("윤곽은 DstColor(2), 반짝임은 One(1)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-100" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] One
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            // RenderMeshInstanced로 그리므로 없으면 모두 원점에 그려진다.
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _SrcBlend;
            CBUFFER_END

            // 물건마다 MaterialPropertyBlock으로 넣는 값이라 머티리얼의 CBUFFER 밖에 둔다(MGGrass와 같다).
            float _Strength;
            float _Glint;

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
                float3 uvFog      : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uvFog = float3(IN.uv, ComputeFogFactor(OUT.positionCS.z));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // 둘레의 밝기. 해를 마주한 면과 하늘만 본 면의 사이쯤이다.
                half3 around = _MainLightColor.rgb * 0.45 + SampleSH(half3(0.0, 1.0, 0.0));
                half lum = dot(around, half3(0.2126, 0.7152, 0.0722));

                half light;
                if (_Glint > 0.5)
                {
                    float2 p = IN.uvFog.xy;
                    float r = length(p);
                    half dot0 = exp(-r * r * 16.0);
                    half halo = exp(-r * r * 5.0) * 0.22;
                    half ray = exp(-abs(p.x) * 26.0) * exp(-abs(p.y) * 3.4) + exp(-abs(p.y) * 26.0) * exp(-abs(p.x) * 3.4);
                    light = (dot0 + halo + ray * 0.35) * saturate((1.0 - r) * 3.0) * (0.22 + 1.1 * lum);
                }
                else
                {
                    float3 v = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                    half facing = saturate(dot(normalize(IN.normalWS), v));
                    half edge = 1.0 - facing;
                    half breathe = 0.80 + 0.20 * sin(_Time.y * 2.0 + IN.positionWS.x * 0.5);
                    light = (0.20 + 1.5 * edge * edge * edge) * breathe;
                }
                // 더하는 빛이라 안개 색은 검정으로 둔다. 안개가 짙을수록 옅어지기만 한다.
                return half4(MixFogColor(_Color.rgb * (light * _Strength), half3(0.0, 0.0, 0.0), IN.uvFog.z), 0.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
