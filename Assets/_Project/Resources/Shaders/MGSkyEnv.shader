// MGSkyEnv - 반사용 하늘. SkyReflection이 큐브맵 여섯 면에 한 번씩 그린다.
// 프로퍼티는 MGSky와 같아야 한다(머티리얼 값을 통째로 복사해 온다).
Shader "MG/SkyEnv"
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
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "SkyEnv"
            Cull Off
            ZWrite Off
            ZTest Always

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #define MG_SKY_ENV
            #include "MGSkyCore.hlsl"

            float4 _MG_EnvFace; // x = 면 번호(+X -X +Y -Y +Z -Z), y = 1 / 면 크기(px)

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings OUT;
                OUT.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
                return OUT;
            }

            // 픽셀 자리에서 큐브맵 방향을 직접 만든다. 행렬을 쓰지 않아 플랫폼별 상하 뒤집힘이 없다.
            float4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.positionCS.xy * _MG_EnvFace.y * 2.0 - 1.0;
                float face = _MG_EnvFace.x;
                float3 dir;
                if (face < 0.5)      dir = float3(1.0, -p.y, -p.x);
                else if (face < 1.5) dir = float3(-1.0, -p.y, p.x);
                else if (face < 2.5) dir = float3(p.x, 1.0, p.y);
                else if (face < 3.5) dir = float3(p.x, -1.0, -p.y);
                else if (face < 4.5) dir = float3(p.x, -p.y, 1.0);
                else                 dir = float3(-p.x, -p.y, -1.0);
                return MGSkyColor(normalize(dir));
            }
            ENDHLSL
        }
    }
}
