// MGBossCreature - 보스 3종(거대 상어·대왕 곰치·심해 괴수) 전용 URP 셰이더.
//
// BossVisual이 Resources.Load<Shader>("Shaders/MGBossCreature")로 로드한다. 로드가 실패하면
// BossCreature가 예전 URP Lit 재질을 그대로 쓴다(MGOcean/MGFoliage와 같은 폴백 계약).
//
// 보스에는 뼈대가 없다. 움직임은 전부 여기 정점 변형이 만든다. 좌표는 몸통 중심(_Pivot) 기준 m이고
// 값은 BossVisual의 표가 넣는다(모델을 다시 만들면 boss_sculpt.py가 찍는 BOSS_RIG와 맞출 것).
//  · 물고기(_Mode 0): 머리에서 꼬리로 흐르는 물결. 단면을 휜 중심선에 수직으로 다시 세우므로 몸이
//    밀려 찌그러지지 않는다. 턱은 경첩을 축으로 돌리고, 도는 쪽으로 몸이 휜다.
//  · 고래(_Mode 2): 꼬리를 위아래로 젓는다. _Extra.x는 꼬리를 드는 높이. 턱은 쓰지 않는다.
//  · 문어(_Mode 1): 팔 뿌리에서 먼 정점일수록 크게 물결치고 외투막이 숨을 쉰다.
// 법선도 같은 식으로 돌린다. 그림자·깊이·노멀 패스가 모두 같은 함수를 쓴다.
// 판정 상자는 콜라이더라 여기서 바뀌지 않는다.
Shader "MG/BossCreature"
{
    Properties
    {
        [MainTexture] _BaseMap("색(A = 발광 마스크)", 2D) = "white" {}
        [MainColor] _BaseColor("색 배율", Color) = (1, 1, 1, 1)
        _BumpMap("노멀맵", 2D) = "bump" {}
        _BumpScale("노멀 세기", Float) = 1.0
        _Smoothness("매끄러움", Range(0.0, 1.0)) = 0.45
        [HDR] _GlowColor("발광 색", Color) = (0, 0, 0, 0)
        _RimGlow("몸 가장자리의 발광(0이면 없음)", Range(0.0, 1.0)) = 0

        _Mode("0 물고기 / 1 문어 / 2 고래", Float) = 0
        _Pivot("몸통 중심(모델 좌표)", Vector) = (0, 0, 0, 0)
        _Wave("위상, 진폭(m), 파수(rad/m), 숨 위상", Vector) = (0, 0, 1, 0)
        _Span("시작 z(또는 r), 끝 z(또는 r), 머리 쪽 비율, 지수", Vector) = (1, -1, 0.1, 2)
        _Jaw("경첩 y, 경첩 z, 벌린 각의 절반(rad), 더 돌릴 각(rad, +가 벌림)", Vector) = (0, 0, 0, 0)
        _Extra("도는 쪽 휨(m) 또는 팔 모음, 턱 길이(m), 가슴지느러미 시작 x, 가슴지느러미 폭(m)", Vector) = (0, 1, 99, 0)
        _Crown("팔 뿌리 중심(피벗 기준)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // 모든 패스가 같은 CBUFFER를 봐야 SRP Batcher가 묶는다.
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _GlowColor;
            float4 _Pivot;
            float4 _Wave;
            float4 _Span;
            float4 _Jaw;
            float4 _Extra;
            float4 _Crown;
            float _Mode;
            half _BumpScale;
            half _Smoothness;
            half _RimGlow;
        CBUFFER_END

        // 휜 중심선의 옆 치우침(m).
        float MGSpineOffset(float z)
        {
            float t = saturate((_Span.x - z) / (_Span.x - _Span.y));
            float env = _Span.z + (1.0 - _Span.z) * pow(t, _Span.w);
            return _Wave.y * env * sin(_Wave.z * z + _Wave.x) + _Extra.x * t * t;
        }

        void MGFish(inout float3 p, inout float3 n, inout float3 g)
        {
            // 턱: 위아래 턱 사이의 이등분면 아래쪽만 돌린다. 경첩 뒤로는 서서히 풀려 목살이 이어진다.
            float2 r = float2(p.y - _Jaw.x, p.z - _Jaw.y);
            float ch, sh;
            sincos(_Jaw.z, sh, ch);
            // 입꼬리 근처는 벌어진 각만큼 넓게 풀어, 다물 때 살이 접히지 않고 줄어들게 한다.
            float corner = length(r) * sh * (1.0 - smoothstep(0.15 * _Extra.y, 0.45 * _Extra.y, r.y));
            float soft = max(0.045 * _Extra.y, corner);
            float w = 1.0 - smoothstep(-soft, soft, r.x * ch + r.y * sh);
            w *= smoothstep(-0.40 * _Extra.y, 0.12 * _Extra.y, r.y);
            float s, c;
            sincos(_Jaw.w * w, s, c);
            p.yz = float2(_Jaw.x, _Jaw.y) + float2(r.x * c - r.y * s, r.y * c + r.x * s);
            n.yz = float2(n.y * c - n.z * s, n.z * c + n.y * s);
            g.yz = float2(g.y * c - g.z * s, g.z * c + g.y * s);

            // 가슴지느러미가 천천히 위아래로 젓는다.
            float f = saturate((abs(p.x) - _Extra.z) * 0.6);
            p.y += _Extra.w * f * f * sin(_Wave.w);

            // 헤엄 물결.
            float d = MGSpineOffset(p.z);
            float slope = (MGSpineOffset(p.z + 0.05) - MGSpineOffset(p.z - 0.05)) * 10.0;
            float inv = rsqrt(1.0 + slope * slope);
            float2 along = float2(slope, 1.0) * inv;   // (x, z) 중심선 방향
            float2 across = float2(inv, -slope * inv); // (x, z) 옆 방향
            p.xz = float2(d, p.z) + across * p.x;
            n.xz = across * n.x + along * n.z;
            g.xz = across * g.x + along * g.z;
        }

        // 고래: 물고기의 옆 물결을 위아래로 돌린 것. 꼬리지느러미가 수평이라 이 방향으로 젓는다.
        void MGWhale(inout float3 p, inout float3 n, inout float3 g)
        {
            float f = saturate((abs(p.x) - _Extra.z) * 0.6);
            float reach = max(abs(p.x) - _Extra.z, 0.0);
            p.y += _Extra.w * f * reach * reach * sin(_Wave.w);

            float d = MGSpineOffset(p.z);
            float slope = (MGSpineOffset(p.z + 0.05) - MGSpineOffset(p.z - 0.05)) * 10.0;
            float inv = rsqrt(1.0 + slope * slope);
            float2 along = float2(slope, 1.0) * inv;   // (y, z) 중심선 방향
            float2 across = float2(inv, -slope * inv); // (y, z) 위 방향
            p.yz = float2(d, p.z) + across * p.y;
            n.yz = across * n.y + along * n.z;
            g.yz = across * g.y + along * g.z;
        }

        void MGTentacle(inout float3 p, inout float3 n)
        {
            float2 v = p.xz - _Crown.xz;
            float r = max(length(v), 0.001);
            float2 dir = v / r;
            // 팔만 고른다: 옆으로 멀거나, 앞쪽이거나, 외투막보다 낮은 정점.
            float arm = max(max(smoothstep(1.8, 2.4, abs(p.x)), smoothstep(0.9, 2.0, v.y)),
                1.0 - smoothstep(_Crown.w, _Crown.w + 0.3, p.y));

            // 숨: 외투막이 부풀었다 줄어든다.
            float breath = (1.0 - arm) * smoothstep(0.3, -0.8, v.y) * 0.045 * sin(_Wave.w);
            p.xy += float2(p.x, p.y - 0.1) * breath;

            float reach = max(_Span.y - _Span.x, 0.01);
            float e = saturate((r - _Span.x) / reach);
            float w = pow(e, _Span.w) * arm;
            float dw = e > 0.0 ? _Span.w * pow(e, _Span.w - 1.0) / reach * arm : 0.0;
            float ang = atan2(dir.y, dir.x);
            float a = _Wave.x + 1.7 * sin(ang * 3.0) + 0.9 * cos(ang * 2.0); // 팔마다 다른 박자
            float s1, c1, s2, c2;
            sincos(_Wave.z * r - a, s1, c1);
            sincos(_Wave.z * 0.8 * r - a + 1.3, s2, c2);
            float up = _Wave.y * w * s1;
            float side = _Wave.y * 0.65 * w * s2;
            float dUp = _Wave.y * (dw * s1 + w * _Wave.z * c1);
            float dSide = _Wave.y * 0.65 * (dw * s2 + w * _Wave.z * 0.8 * c2);

            float2 tan2 = float2(-dir.y, dir.x);
            float k = 1.0 - 0.22 * _Extra.x * w;       // 속도를 낼 때 팔을 모은다
            p.xz = _Crown.xz + dir * r * k + tan2 * side;
            p.y += up - 0.5 * _Extra.x * w;
            n.xz -= dir * (dUp * n.y + dSide * dot(n.xz, tan2));
        }

        // 모든 패스가 부르는 단 하나의 변형 함수(오브젝트 공간).
        void MGBossDeform(inout float3 positionOS, inout float3 normalOS, inout float3 tangentOS)
        {
            float3 p = positionOS - _Pivot.xyz;
            if (_Mode < 0.5)
                MGFish(p, normalOS, tangentOS);
            else if (_Mode < 1.5)
                MGTentacle(p, normalOS);
            else
                MGWhale(p, normalOS, tangentOS);
            positionOS = p + _Pivot.xyz;
            normalOS = normalize(normalOS);
        }

        struct MGDepthAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct MGDepthVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 normalWS   : TEXCOORD0;
        };

        MGDepthVaryings MGDepthVert(MGDepthAttributes IN)
        {
            MGDepthVaryings OUT;
            UNITY_SETUP_INSTANCE_ID(IN);
            float3 tangentOS = 0;
            MGBossDeform(IN.positionOS.xyz, IN.normalOS, tangentOS);
            OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
            OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
            return OUT;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            // URP Lit(17.x)의 ForwardLit과 같은 키워드. _CLUSTER_LIGHT_LOOP = Forward+ 추가 광원.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            // 하늘 반사도 Forward+에서는 프로브 아틀라스로 온다. 없으면 비에 젖은 잎의 반사가 빈다.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3; // w = 종법선 부호. 접선이 없는 메시면 xyz가 0에 가깝다
                float2 fogRadius  : TEXCOORD4; // x = 안개, y = 팔 뿌리에서의 거리(발광 물결)
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);

                MGBossDeform(IN.positionOS.xyz, IN.normalOS, IN.tangentOS.xyz);
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionWS = positionWS;
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.tangentWS = float4(mul((float3x3)UNITY_MATRIX_M, IN.tangentOS.xyz),
                    IN.tangentOS.w * GetOddNegativeScale());

                OUT.fogRadius = float2(ComputeFogFactor(OUT.positionCS.z), length(IN.positionOS.xz - _Pivot.xz - _Crown.xz));
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 albedo = tex.rgb * _BaseColor.rgb;

                // 접선이 없는 메시(OBJ 임포트 설정에 따라 있을 수 있다)에서는 노멀맵을 건너뛴다.
                float3 normalWS = normalize(IN.normalWS);
                float tangentLen = length(IN.tangentWS.xyz);
                if (tangentLen > 0.01)
                {
                    half3 n = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale);
                    float3 tangentWS = IN.tangentWS.xyz / tangentLen;
                    float3 bitangentWS = cross(normalWS, tangentWS) * IN.tangentWS.w;
                    normalWS = normalize(tangentWS * n.x + bitangentWS * n.y + normalWS * n.z);
                }

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    inputData.shadowCoord = ComputeScreenPos(TransformWorldToHClip(IN.positionWS));
                #else
                    inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                #endif
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.smoothness = _Smoothness;
                surfaceData.normalTS = half3(0, 0, 1);
                surfaceData.occlusion = 1.0;
                surfaceData.alpha = 1.0;
                // 발광점은 몸에서 팔 끝으로 물결치듯 밝아진다. 가려져도 0이 되지 않아 어둠 속에서 윤곽이 남는다.
                half pulse = 0.55 + 0.45 * sin(_Wave.w * 1.5 - IN.fogRadius.y * 1.4);
                // 몸의 가장자리도 옅게 빛나, 등이 없어도 가까이 가면 어둠 속에서 몸집이 드러난다.
                half rim = 1.0 - saturate(dot(normalWS, inputData.viewDirectionWS));
                surfaceData.emission = _GlowColor.rgb * (tex.a * pulse + _RimGlow * rim * rim * rim * (0.6 + 0.4 * pulse));

                half3 color = UniversalFragmentPBR(inputData, surfaceData).rgb;

                return half4(MixFog(color, IN.fogRadius.x), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 ShadowVert(MGDepthAttributes IN) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 tangentOS = 0;
                MGBossDeform(IN.positionOS.xyz, IN.normalOS, tangentOS);
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS)));
            }

            half4 ShadowFrag() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex MGDepthVert
            #pragma fragment DepthFrag
            #pragma multi_compile_instancing

            half4 DepthFrag(MGDepthVaryings IN) : SV_Target
            {
                return IN.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex MGDepthVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_instancing

            half4 DepthNormalsFrag(MGDepthVaryings IN) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(IN.normalWS), 0.0);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
