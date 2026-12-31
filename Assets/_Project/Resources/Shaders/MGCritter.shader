// MGCritter - 해변의 게, 나비, 얕은 물의 물고기 떼. WildlifeCritters가 Graphics.RenderMeshInstanced로 한꺼번에 그린다.
//
// 모델(wildlife_far.py)의 UV는 그림 좌표가 아니다. u = 움직이는 정도, v = 색 칸(등, 배, 무늬, 눈).
// 개체마다 다른 값은 _MGPose 하나다: x 움직임 위상, y 움직임 세기(0~1), z 색 고르기(0~1), w 안 씀.
Shader "MG/Critter"
{
    Properties
    {
        _Kind("0 게 / 1 나비 / 2 물고기", Float) = 0
        _Color0("등", Color) = (1, 1, 1, 1)
        _Color0B("등(둘째 색)", Color) = (1, 1, 1, 1)
        _Color0C("등(셋째 색)", Color) = (1, 1, 1, 1)
        _Color1("배", Color) = (1, 1, 1, 1)
        _Color2("무늬", Color) = (0.5, 0.5, 0.5, 1)
        _Color3("눈", Color) = (0.02, 0.02, 0.02, 1)
        _Smoothness("매끄러움", Range(0.0, 1.0)) = 0.3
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

        CBUFFER_START(UnityPerMaterial)
            half4 _Color0;
            half4 _Color0B;
            half4 _Color0C;
            half4 _Color1;
            half4 _Color2;
            half4 _Color3;
            float _Kind;
            half _Smoothness;
        CBUFFER_END

        UNITY_INSTANCING_BUFFER_START(MGCritterProps)
            UNITY_DEFINE_INSTANCED_PROP(float4, _MGPose)
        UNITY_INSTANCING_BUFFER_END(MGCritterProps)

        void MGCritterDeform(inout float3 p, inout float3 n, float move)
        {
            float4 pose = UNITY_ACCESS_INSTANCED_PROP(MGCritterProps, _MGPose);
            float side = p.x > 0.0 ? 1.0 : -1.0;
            if (_Kind < 0.5)
            {
                // 게: 이웃한 다리가 번갈아 들리며 옆으로 내딛는다.
                float phase = pose.x + p.z * 80.0 + (side > 0.0 ? 0.0 : 1.5708);
                float s, c;
                sincos(phase, s, c);
                p.y += move * pose.y * 0.016 * max(0.0, c);
                p.x += move * pose.y * 0.014 * s;
            }
            else if (_Kind < 1.5)
            {
                // 나비: 몸통을 축으로 두 날개를 함께 접었다 편다.
                float angle = (0.45 + 0.85 * sin(pose.x) * pose.y) * step(0.001, move);
                float s, c;
                sincos(angle, s, c);
                float across = abs(p.x);
                p = float3(side * across * c, p.y + across * s, p.z);
                n = float3(-side * s * n.y + n.x * c, n.y * c + abs(n.x) * s, n.z);
            }
            else
            {
                // 물고기: 꼬리로 갈수록 크게 물결친다.
                p.x += (0.004 + 0.022 * move) * pose.y * sin(pose.x + p.z * 22.0);
            }
        }

        half3 MGCritterColor(float cell)
        {
            float pick = UNITY_ACCESS_INSTANCED_PROP(MGCritterProps, _MGPose).z;
            half3 back = pick < 0.45 ? _Color0.rgb : (pick < 0.75 ? _Color0B.rgb : _Color0C.rgb);
            half3 color = cell < 0.25 ? back : (cell < 0.5 ? _Color1.rgb : (cell < 0.75 ? _Color2.rgb : _Color3.rgb));
            return color * (0.86 + 0.28 * frac(pick * 7.31));
        }

        float MGHash(float2 p)
        {
            return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
        }

        // 게 등과 나비 날개의 옅은 얼룩(밝기 차이 약 15%). 텍스처 없이 모델 좌표로 만든다. 물고기는 매끈하게 둔다.
        half MGMottle(float2 p)
        {
            p *= _Kind < 0.5 ? 170.0 : 130.0;
            float2 cell = floor(p), f = p - cell;
            f = f * f * (3.0 - 2.0 * f);
            float n = lerp(lerp(MGHash(cell), MGHash(cell + float2(1, 0)), f.x),
                lerp(MGHash(cell + float2(0, 1)), MGHash(cell + float2(1, 1)), f.x), f.y);
            return _Kind > 1.5 ? 1.0 : 0.90 + 0.18 * n;
        }

        struct MGDepthAttributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float2 uv         : TEXCOORD0;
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
            MGCritterDeform(IN.positionOS.xyz, IN.normalOS, IN.uv.x);
            OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
            OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
            return OUT;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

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
            // 하늘 반사도 Forward+에서는 프로브 아틀라스로 온다.
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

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
                half3 color       : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float fogFactor   : TEXCOORD3;
                float2 restXZ     : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                OUT.restXZ = IN.positionOS.xz;
                MGCritterDeform(IN.positionOS.xyz, IN.normalOS, IN.uv.x);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.color = MGCritterColor(IN.uv.y);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, bool facing : SV_IsFrontFace) : SV_Target
            {
                // 날개와 지느러미는 한 겹이라, 뒷면에서는 보는 쪽으로 법선을 뒤집는다.
                float3 normalWS = normalize(IN.normalWS);
                float3 toEye = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                normalWS = dot(normalWS, toEye) < 0.0 && !facing ? -normalWS : normalWS;
                half3 albedo = IN.color * MGMottle(IN.restXZ);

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
            Cull Off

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
                MGCritterDeform(IN.positionOS.xyz, IN.normalOS, IN.uv.x);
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
            Cull Off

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
            Cull Off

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
