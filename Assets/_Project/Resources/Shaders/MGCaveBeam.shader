// MGCaveBeam - 동굴 천장 구멍에서 내려오는 빛기둥. CaveLight가 원뿔대 메시에 쓴다.
//
// 앞뒤 면을 모두 더하기로 그리고, 옆에서 본 가장자리와 위아래 끝을 부드럽게 지워 원뿔 모양이 드러나지 않게 한다.
// 바닥이나 바위와 만나는 자리는 깊이로 녹이고, 카메라가 가까우면 사라져 화면을 덮지 않는다.
Shader "MG/CaveBeam"
{
    Properties
    {
        _BeamColor("빛 색 x 세기(선형)", Vector) = (0.2, 0.2, 0.2, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "CaveBeam"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BeamColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float along       : TEXCOORD2;
                float outside     : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.along = IN.uv.y;
                // 기둥 안에 서서 보면 벽의 결이 화면을 가르는 굵은 세로 띠가 된다. 안으로 들어갈수록 지운다.
                // 기둥은 위가 반지름 1, 5.4 아래가 2.5인 원뿔대다(CaveLight.CreateBeamMesh).
                float3 eye = TransformWorldToObject(_WorldSpaceCameraPos);
                float around = length(eye.xz) / lerp(1.0, 2.5, saturate(-eye.y / 5.4));
                OUT.outside = lerp(0.12, 1.0, smoothstep(0.9, 1.7, around));
                return OUT;
            }

            float4 frag(Varyings IN) : SV_Target
            {
                float3 toEye = _WorldSpaceCameraPos - IN.positionWS;
                float dist = length(toEye);
                float facing = abs(dot(normalize(IN.normalWS), toEye / max(dist, 1e-4)));
                float body = facing * facing * facing * smoothstep(0.0, 0.22, IN.along) * pow(saturate(1.0 - IN.along), 1.2);

                // 바닥과 바위에 닿는 자리를 0.6m에 걸쳐 녹인다.
                float2 uv = GetNormalizedScreenSpaceUV(IN.positionCS);
                float behind = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                body *= saturate(behind / 0.6) * smoothstep(0.6, 2.4, dist);

                // 바위 틈으로 갈라져 드는 줄기. 기둥 둘레를 따라 밝고 어두운 결이 천천히 바뀐다.
                float around = atan2(IN.normalWS.z, IN.normalWS.x);
                float ray = sin(around * 5.0 + _Time.y * 0.11) * sin(around * 8.0 - _Time.y * 0.07 + 1.3);
                body *= 0.75 + 0.45 * ray;

                // 떠다니는 먼지. 느리게 내려앉는 옅은 얼룩이다.
                float3 p = IN.positionWS * 2.3 + float3(0.0, _Time.y * 0.12, _Time.y * 0.05);
                float dust = sin(p.x * 1.7 + sin(p.y * 1.3)) * sin(p.z * 1.9 + sin(p.x * 1.1)) * sin(p.y * 1.5 + p.z);
                body *= IN.outside;
                return float4(_BeamColor.rgb * (body * (0.9 + 0.2 * dust)), 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
