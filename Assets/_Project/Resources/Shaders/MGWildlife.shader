// MGWildlife - 섬에 사는 생물(네발짐승·파충류·거북·새) 전용 URP 셰이더.
//
// WildlifeVisual이 Resources.Load<Shader>("Shaders/MGWildlife")로 로드하고 값을 넣는다. MGBossCreature와 같은
// 방식으로 뼈대 없이 정점 변형만으로 움직인다. 어느 정점이 다리·목·꼬리·날개인지는 **모델의 선 자세 좌표**로
// 가려내므로, 좌표는 wildlife_sculpt.py의 조형 좌표(두 발 사이 땅이 원점, m)를 그대로 쓴다.
//  · _Mode 0 네발짐승: 대각선 다리 둘씩 번갈아 내딛고, 목을 숙이거나 돌리고, 꼬리를 흔든다.
//  · _Mode 1 파충류·거북: 옆으로 뻗은 다리를 앞뒤로 젓고, 몸이 좌우로 물결친다. 턱을 여닫는다.
//  · _Mode 2 나는 새: 날개를 두 마디로 나눠 퍼덕인다.
//  · _Mode 3 게와 전갈: 다리 네 쌍을 번갈아 내딛고, 집게를 치켜들고, 꼬리를 앞으로 휘두른다.
//  · _Mode 4 사람: 두 다리를 엇갈려 걷고, 왼팔을 흔들고, 오른손의 창을 앞으로 겨눈다.
// 상어와 독사는 다리가 없는 파충류로 다룬다(_Spine.w를 크게 둔다).
// 그림자·깊이·노멀 패스가 모두 같은 함수를 쓴다.
Shader "MG/Wildlife"
{
    Properties
    {
        [MainTexture] _BaseMap("색", 2D) = "white" {}
        [MainColor] _BaseColor("색 배율", Color) = (1, 1, 1, 1)
        _BumpMap("노멀맵", 2D) = "bump" {}
        _BumpScale("노멀 세기", Float) = 1.0
        _Smoothness("매끄러움", Range(0.0, 1.0)) = 0.2

        _Mode("0 네발 / 1 파충류 / 2 나는 새 / 3 게와 전갈 / 4 사람", Float) = 0
        _Pivot("조형 원점의 모델 좌표", Vector) = (0, 0, 0, 0)
        _Gait("걸음 위상, 다리 진폭(rad), 발 드는 높이(m), 꼬리 위상", Vector) = (0, 0, 0, 0)
        _Legs("골반 높이(새: 날개 뿌리 x), 앞다리 z(팔꿈치 x), 뒷다리 z(날개 y), 경계 폭", Vector) = (0, 0, 0, 0.05)
        _Neck("목 뿌리 y, z, 휘는 길이, 숙임(rad)", Vector) = (0, 0, 1, 0)
        _Look("목 방향 y, z, 고개 돌림(rad), 숨 부풀기", Vector) = (0, 1, 0, 0)
        _Tail("꼬리 시작 z, 길이, 가장 낮은 y, 흔들림(m)", Vector) = (-1, 1, 0, 0)
        _Jaw("턱 경첩 y, z, 벌린 각의 절반(rad), 더 돌릴 각(rad)", Vector) = (0, 99, 0, 0)
        _Spine("몸 물결 진폭(m), 파수, 앞쪽 비율, 다리가 시작되는 x", Vector) = (0, 3, 0.2, 99)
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
            float4 _Pivot;
            float4 _Gait;
            float4 _Legs;
            float4 _Neck;
            float4 _Look;
            float4 _Tail;
            float4 _Jaw;
            float4 _Spine;
            float _Mode;
            half _BumpScale;
            half _Smoothness;
        CBUFFER_END

        // 벡터의 두 성분을 각도만큼 돌린다. (y, z)에 쓰면 +각이 앞쪽을 아래로 숙인다.
        float2 MGTurn(float2 v, float angle)
        {
            float s, c;
            sincos(angle, s, c);
            return float2(v.x * c - v.y * s, v.y * c + v.x * s);
        }

        // 목과 고개. 목 뿌리에서 멀수록 점점 더 돌아 부드럽게 휜다.
        float MGNeck(inout float3 p, inout float3 n, inout float3 g)
        {
            float w = smoothstep(0.0, _Neck.z, dot(p.yz - _Neck.xy, _Look.xy));
            float pitch = _Neck.w * w;
            p.yz = _Neck.xy + MGTurn(p.yz - _Neck.xy, pitch);
            n.yz = MGTurn(n.yz, pitch);
            g.yz = MGTurn(g.yz, pitch);
            float yaw = _Look.z * w;
            p.xz = float2(0.0, _Neck.y) + MGTurn(p.xz - float2(0.0, _Neck.y), -yaw);
            n.xz = MGTurn(n.xz, -yaw);
            g.xz = MGTurn(g.xz, -yaw);
            return w;
        }

        void MGQuadruped(inout float3 p, inout float3 n, inout float3 g)
        {
            float3 rest = p;
            float tail = saturate((_Tail.x - rest.z) / _Tail.y) * step(_Tail.z, rest.y);
            float neck = MGNeck(p, n, g);

            // 다리: 골반보다 낮은 정점. 앞왼발과 뒤오른발이 함께 나간다.
            float leg = (1.0 - smoothstep(_Legs.x - _Legs.w, _Legs.x + _Legs.w, rest.y)) * (1.0 - neck) * (1.0 - step(0.001, tail));
            float front = step(0.5 * (_Legs.y + _Legs.z), rest.z);
            float hipZ = lerp(_Legs.z, _Legs.y, front);
            float phase = _Gait.x + (rest.x > 0.0 ? 0.0 : 3.14159265) + front * 3.14159265;
            float s, c;
            sincos(phase, s, c);
            float angle = _Gait.y * s * leg;
            float2 hip = float2(_Legs.x, hipZ);
            float drop = saturate((_Legs.x - rest.y) / max(_Legs.x, 0.01));
            float2 swung = hip + MGTurn(p.yz - hip, angle);
            swung.x += (p.y - hip.x) * (1.0 - cos(angle));    // 다리가 돌며 들리는 만큼 내려 디딘 발이 땅에 붙어 있게 한다
            p.yz = lerp(p.yz, swung, leg);
            p.y += _Gait.z * drop * drop * max(0.0, -c) * leg;
            n.yz = MGTurn(n.yz, angle);
            g.yz = MGTurn(g.yz, angle);

            p.y += _Gait.z * 0.22 * abs(s) * (1.0 - leg);                              // 몸통이 걸음에 맞춰 오르내린다
            p.x += rest.x * _Look.w * (1.0 - leg) * (1.0 - neck);                      // 숨
            p.x += _Tail.w * tail * tail * sin(_Gait.w - tail * 1.5);
        }

        float MGSpine(float z)
        {
            float t = saturate((_Neck.y + _Neck.z - z) / (_Neck.y + _Neck.z - _Tail.x + _Tail.y));
            return _Spine.x * (_Spine.z + (1.0 - _Spine.z) * t) * sin(_Spine.y * z + _Gait.x)
                + _Tail.w * t * t * sin(_Gait.w);
        }

        void MGReptile(inout float3 p, inout float3 n, inout float3 g)
        {
            float3 rest = p;

            // 턱(보스 상어와 같은 방식).
            float2 r = float2(p.y - _Jaw.x, p.z - _Jaw.y);
            float ch, sh;
            sincos(_Jaw.z, sh, ch);
            float w = (1.0 - smoothstep(-0.03, 0.03, r.x * ch + r.y * sh)) * smoothstep(-0.30, 0.10, r.y);
            float jaw = _Jaw.w * w;
            p.yz = _Jaw.xy + MGTurn(r, jaw);
            n.yz = MGTurn(n.yz, jaw);
            g.yz = MGTurn(g.yz, jaw);

            float neck = MGNeck(p, n, g);

            // 다리: 몸통 옆으로 나온 정점을 어깨를 축으로 앞뒤로 젓는다.
            float leg = smoothstep(_Spine.w, _Spine.w + _Legs.w, abs(rest.x)) * (1.0 - neck);
            float side = rest.x > 0.0 ? 1.0 : -1.0;
            float front = step(0.5 * (_Legs.y + _Legs.z), rest.z);
            float s, c;
            sincos(_Gait.x + (side > 0.0 ? 0.0 : 3.14159265) + front * 3.14159265, s, c);
            float angle = _Gait.y * s * leg * side;
            float2 hip = float2(side * _Spine.w, lerp(_Legs.z, _Legs.y, front));
            p.xz = lerp(p.xz, hip + MGTurn(p.xz - hip, angle), leg);
            p.y += _Gait.z * leg * max(0.0, c);
            n.xz = MGTurn(n.xz, angle);
            g.xz = MGTurn(g.xz, angle);
            p.x += rest.x * _Look.w * (1.0 - leg) * (1.0 - neck);

            // 좌우 물결. 단면을 휜 중심선에 수직으로 다시 세운다.
            float slope = (MGSpine(p.z + 0.02) - MGSpine(p.z - 0.02)) * 25.0;
            float inv = rsqrt(1.0 + slope * slope);
            float2 along = float2(slope, 1.0) * inv;
            float2 across = float2(inv, -slope * inv);
            p.xz = float2(MGSpine(p.z), p.z) + across * p.x;
            n.xz = across * n.x + along * n.z;
            g.xz = across * g.x + along * g.z;
        }

        void MGFlying(inout float3 p, inout float3 n, inout float3 g)
        {
            float side = p.x > 0.0 ? 1.0 : -1.0;
            float ax = abs(p.x);
            float inner = _Gait.y * sin(_Gait.x) + _Gait.z;
            float outer = _Gait.y * 0.75 * sin(_Gait.x - 1.0) - _Gait.z * 1.4;
            float wing = smoothstep(_Legs.x - _Legs.w, _Legs.x + _Legs.w, ax);
            float tip = smoothstep(_Legs.y - 0.06, _Legs.y + 0.06, ax);
            float2 q = float2(ax - _Legs.x, p.y - _Legs.z);
            float2 elbow = float2(_Legs.y - _Legs.x, 0.0);
            q = lerp(q, elbow + MGTurn(q - elbow, outer * tip), tip);
            q = lerp(q, MGTurn(q, inner), wing);
            p.xy = float2(side * (q.x + _Legs.x), q.y + _Legs.z);
            float a = (inner * wing + outer * tip) * side;
            n.xy = MGTurn(n.xy, a);
            g.xy = MGTurn(g.xy, a);
            p.y -= _Gait.y * 0.05 * sin(_Gait.x) * (1.0 - wing);                       // 날개를 내리칠 때 몸이 뜬다
        }

        // 게와 전갈. 다리는 몸 가운데에서 본 방위각으로 몇 번째인지 가려낸다.
        //  _Legs  = 방위각의 중심 z, 맨 앞다리 방위각, 다리 사이 각(rad), 다리가 다 뻗은 x
        //  _Jaw   = 집게 경계선 z = x + y * |x|, 집게 뿌리 높이, 집게를 든 각(rad)
        //  _Neck, _Look = 꼬리 뿌리와 휘는 방향. _Neck.w가 앞으로 휘두른 각이다
        //  _Spine.w = 다리가 시작되는 x
        void MGArthropod(inout float3 p, inout float3 n, inout float3 g)
        {
            float3 rest = p;
            float ax = abs(rest.x);
            float claw = smoothstep(-0.12, 0.12, (rest.z - _Jaw.x - _Jaw.y * ax) / _Spine.w);
            float back = step(rest.z, _Neck.y + _Neck.z);
            float tail = back * smoothstep(0.0, _Neck.z, dot(p.yz - _Neck.xy, _Look.xy)) * step(ax, _Spine.w);
            float leg = saturate((ax - _Spine.w) / (_Legs.w - _Spine.w)) * (1.0 - claw);

            float index = round((_Legs.y - atan2(rest.z - _Legs.x, ax)) / _Legs.z);
            float s, c;
            sincos(_Gait.x + (index + (rest.x > 0.0 ? 0.0 : 1.0)) * 3.14159265, s, c);
            p.z += _Gait.y * s * leg;
            p.y += _Gait.z * max(0.0, c) * leg;

            // 몸통만 숨 쉬듯 오르내리고 발은 땅에 붙어 있다.
            p.y += _Look.w * _Spine.w * 1.4 * (1.0 - leg);

            // 집게: 어깨를 축으로 든다. 두 집게가 엇박자로 까딱인다.
            float2 shoulder = float2(_Jaw.z, _Jaw.x + _Jaw.y * _Spine.w);
            float lift = -(_Jaw.w + 0.05 * sin(_Gait.w * 0.7 + (rest.x > 0.0 ? 0.0 : 2.0))) * claw;
            p.yz = shoulder + MGTurn(p.yz - shoulder, lift);
            n.yz = MGTurn(n.yz, lift);
            g.yz = MGTurn(g.yz, lift);

            float curl = (_Neck.w + 0.05 * sin(_Gait.w)) * tail;
            p.yz = _Neck.xy + MGTurn(p.yz - _Neck.xy, curl);
            n.yz = MGTurn(n.yz, curl);
            g.yz = MGTurn(g.yz, curl);
            p.x += _Tail.w * tail * sin(_Gait.w * 0.8);
        }

        // 사람. 관절 자리는 조형 좌표에 맞춘 값이다(hazard_sculpt.py의 build_cannibal).
        //  _Legs = 골반 높이, 무릎 높이, 어깨 높이, 팔이 시작되는 |x|
        //  _Jaw  = 창을 쥔 손의 x, y, z와 겨눈 정도(0~1)
        void MGBiped(inout float3 p, inout float3 n, inout float3 g)
        {
            float3 rest = p;
            float ax = abs(rest.x);
            float head = smoothstep(0.0, _Neck.z, rest.y - _Neck.x) * (1.0 - smoothstep(0.22, 0.25, ax));
            float yaw = _Look.z * head;
            p.xz = float2(0.0, _Neck.y) + MGTurn(p.xz - float2(0.0, _Neck.y), -yaw);
            n.xz = MGTurn(n.xz, -yaw);
            g.xz = MGTurn(g.xz, -yaw);

            float arm = smoothstep(_Legs.w - 0.03, _Legs.w + 0.025, ax) * (1.0 - smoothstep(_Legs.z - 0.06, _Legs.z + 0.04, rest.y));
            float spear = 1.0 - smoothstep(0.040, 0.062, length(rest.xz - _Jaw.xz));
            arm = max(arm, spear);
            float s, c;

            // 다리. 치마는 가운데에서 부드럽게 나뉜다. 앞으로 나갈 때 무릎을 접는다.
            float leg = (1.0 - smoothstep(_Legs.x - 0.16, _Legs.x + 0.04, rest.y)) * (1.0 - arm);
            sincos(_Gait.x, s, c);
            float side = smoothstep(-0.07, 0.07, rest.x) * 2.0 - 1.0;
            float forward = max(0.0, -c * side);
            float bend = _Gait.z * 9.0 * forward * leg * (1.0 - smoothstep(_Legs.y - 0.05, _Legs.y + 0.05, rest.y));
            float2 knee = float2(_Legs.y, 0.02);
            p.yz = knee + MGTurn(p.yz - knee, bend);
            float angle = _Gait.y * s * side * leg;
            float2 hip = float2(_Legs.x, 0.0);
            float below = (p.y - hip.x) * (1.0 - cos(angle)) * leg;
            p.yz = hip + MGTurn(p.yz - hip, angle);
            p.y += below + _Gait.z * 0.3 * abs(s) * (1.0 - leg);
            n.yz = MGTurn(n.yz, angle + bend);
            g.yz = MGTurn(g.yz, angle + bend);

            // 창: 쥔 손을 축으로 앞으로 눕힌다. 그다음 팔 전체가 어깨를 축으로 돈다.
            float aim = 1.15 * _Jaw.w * spear;
            p.yz = _Jaw.yz + MGTurn(p.yz - _Jaw.yz, aim);
            float right = rest.x * _Jaw.x > 0.0 ? 1.0 : 0.0;
            float swing = (lerp(_Gait.y * 0.85 * -s, _Gait.y * 0.20 * s, right) - 0.30 * _Jaw.w * right + _Look.w) * arm;
            float2 shoulder = float2(_Legs.z, 0.0);
            p.yz = shoulder + MGTurn(p.yz - shoulder, swing);
            n.yz = MGTurn(n.yz, aim + swing);
            g.yz = MGTurn(g.yz, aim + swing);
            p.z += rest.z * _Look.w * 2.0 * (1.0 - arm) * smoothstep(1.05, 1.25, rest.y) * (1.0 - head);    // 숨
        }

        // 모든 패스가 부르는 단 하나의 변형 함수(오브젝트 공간).
        void MGWildlifeDeform(inout float3 positionOS, inout float3 normalOS, inout float3 tangentOS)
        {
            float3 p = positionOS - _Pivot.xyz;
            if (_Mode < 0.5)
                MGQuadruped(p, normalOS, tangentOS);
            else if (_Mode < 1.5)
                MGReptile(p, normalOS, tangentOS);
            else if (_Mode < 2.5)
                MGFlying(p, normalOS, tangentOS);
            else if (_Mode < 3.5)
                MGArthropod(p, normalOS, tangentOS);
            else
                MGBiped(p, normalOS, tangentOS);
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
            MGWildlifeDeform(IN.positionOS.xyz, IN.normalOS, tangentOS);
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
                float fogFactor   : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);

                MGWildlifeDeform(IN.positionOS.xyz, IN.normalOS, IN.tangentOS.xyz);
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionWS = positionWS;
                OUT.positionCS = TransformWorldToHClip(positionWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.tangentWS = float4(mul((float3x3)UNITY_MATRIX_M, IN.tangentOS.xyz),
                    IN.tangentOS.w * GetOddNegativeScale());

                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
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
                surfaceData.emission = 0;

                half3 color = UniversalFragmentPBR(inputData, surfaceData).rgb;

                return half4(MixFog(color, IN.fogFactor), 1.0);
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
                MGWildlifeDeform(IN.positionOS.xyz, IN.normalOS, tangentOS);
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
