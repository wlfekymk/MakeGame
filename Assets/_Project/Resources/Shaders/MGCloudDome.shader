// MGCloudDome - 하늘 구름 돔. SkySystem이 Resources.Load<Shader>("Shaders/MGCloudDome")로 로드한다.
//
// 무엇을 그리는가:
//  * 반구 메시 위에서, **시선 방향이 구름 평면(_CloudHeight)과 만나는 지점**의 커버리지를 샘플한다.
//    메시 UV를 쓰지 않는 이유가 여기 있다 - 평면 투영이라야 구름이 지평선에서 수렴하는 원근이 생긴다.
//    돔 텍스처를 그냥 감으면 머리 위와 지평선의 구름 크기가 같아져 "천장에 붙인 벽지"가 된다.
//  * 구름층에 두께(_CloudThickness)가 있다. 시선이 층을 지나는 동안 10~20번 멈춰 그 자리가 구름 속인지
//    본다. 밑면은 평평하고, 커버리지가 큰 곳일수록 위로 높이 솟는다. 그래서 멀리 있는 구름은 옆면이
//    보이는 뭉게구름이 되고, 바로 위의 구름은 어두운 밑면이 보인다. 불투명해지면 바로 멈춘다.
//  * 바닥 면적은 텍스처 한 장과 문턱값으로만 정한다. 라이트 쿠키(구름 그림자)와 같은 규칙이다.
//  * 태양 쪽 구름 가장자리가 밝아지는 실버라이닝은 전방산란 근사다(Nubis가 Henyey-Greenstein으로
//    하는 일의 값싼 판). pow(시선·태양)이 그 역할을 한다.
//
// 렌더 순서: Transparent-100(2900). URP는 불투명 → 스카이박스 → 반투명 순서라, 스카이박스보다
// 뒤여야 하늘 위에 그려지고, 다른 반투명(파도 리본·비)보다는 앞이어야 그것들에 가려진다.
// ZWrite Off / ZTest LEqual - 앞의 지형이 구름을 제대로 가린다.
// Cull Off - 돔 안쪽에서 보므로 앞면만 버려도 되지만, 그러려면 메시 와인딩이 맞아야 한다.
// 반구 안쪽에서는 어느 시선이든 면을 정확히 한 번만 지나므로 양면을 그려도 이중으로 그려지지
// 않는다. 와인딩 실수 하나로 하늘이 통째로 사라지는 위험을 없애는 쪽을 택했다.
//
// 안개: 돔은 카메라에서 항상 같은 거리(900m)라 URP 포그를 그대로 쓰면 하늘 전체가 균일하게
// 안개색이 된다. 대신 **고도각**으로 안개를 섞는다 - 지평선 쪽 구름이 대기에 잠기는 그림이 맞다.
//
// 그림자와의 관계: 커버리지 텍스처는 SkySystem이 만든 것 한 장이고, 태양 라이트 쿠키도 같은
// 원본에서 나온다. 스크롤도 같은 전역(_MG_CloudScroll, 미터)을 쓴다. 다만 좌표계는 다르다
// (여긴 월드 XZ, 쿠키는 조명 공간) - 이유는 SkySystem 클래스 주석에 적어 뒀다.
Shader "MG/CloudDome"
{
    Properties
    {
        _CoverageTex("구름 커버리지(R = 두께, G = 둘레의 양). SkySystem이 런타임에 만들어 넣는다", 2D) = "black" {}
        _Coverage("구름 양(0~1). SkySystem이 날씨에 맞춰 매 프레임 넣는다", Range(0,1)) = 0.34
        _CloudEdge("구름 문턱값. SkySystem이 백분위 표에서 뽑아 넣는다(직접 만지지 말 것)", Range(0,1)) = 0.62
        _CloudHeight("구름층 높이(m)", Float) = 900
        _CloudThickness("구름층 두께(m)", Float) = 420
        _TileMeters("커버리지 한 장이 덮는 월드 크기(m)", Float) = 2600
        _PuffTex("둥근 덩어리 무늬(3D). SkySystem이 만들어 넣는다", 3D) = "white" {}
        _PuffMeters("덩어리 무늬 한 장이 덮는 크기(m)", Float) = 640
        _CloudColor("햇빛 받는 면 색", Color) = (1.0, 0.98, 0.95, 1)
        _ShadowColor("구름 밑면 색", Color) = (0.42, 0.46, 0.55, 1)
        _Opacity("최대 불투명도", Range(0,1)) = 0.92
        _Silver("실버라이닝 세기", Range(0,3)) = 1.1
        _Overcast("비구름 정도(0~1). SkySystem이 비 세기를 넣는다", Range(0,1)) = 0
        _Flash("번개 섬광(0~1). SkySystem이 넣는다", Range(0,1)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-100"
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "CloudDome"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _CoverageTex_ST;
                float _Coverage;
                float _CloudEdge;
                float _CloudHeight;
                float _CloudThickness;
                float _TileMeters;
                float _PuffMeters;
                half4 _CloudColor;
                half4 _ShadowColor;
                float _Opacity;
                float _Silver;
                float _Overcast;
                float _Flash;
            CBUFFER_END

            // 구름이 흐른 거리(m). SkySystem이 전역으로 넣는다 - 라이트 쿠키와 **같은 값**이다.
            float4 _MG_CloudScroll;
            // 구름이 달밤의 색으로 넘어간 정도(0 낮과 노을, 1 깊은 밤). DayNightCycle이 전역으로 넣는다.
            float _MG_Moonlit;
            // 해와 달이 자리를 바꾸느라 빛이 줄어든 정도(0 평소, 1 바뀌는 순간). 같은 곳에서 넣는다.
            float _MG_LightSwap;

            TEXTURE2D(_CoverageTex);
            SAMPLER(sampler_CoverageTex);
            TEXTURE3D(_PuffTex);
            SAMPLER(sampler_PuffTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                return OUT;
            }

            // 시선이 높이 h의 수평면과 만나는 지점을 커버리지 UV로 바꾼다.
            float2 PlaneUV(float3 camPos, float3 dir, float h, float tile)
            {
                float t = h / max(dir.y, 0.0001);
                float2 hit = camPos.xz + dir.xz * t - _MG_CloudScroll.xy;
                return hit / max(tile, 1.0);
            }

            // 커버리지에서 구름의 꼭대기(x)와 밑면(y)의 높이를 구한다(층 두께에 대한 비율). x가 0 이하면 구름이 없다.
            // G에는 둘레까지 넓게 본 구름의 양이 있다. 큰 무리의 한가운데만 높이 솟고, 외딴 조각은 낮고 얇다.
            // 키가 모두 같으면 크기만 다른 버섯이 줄지어 선 것처럼 보인다.
            float2 CloudSpan(float2 uv, float lod, float shift)
            {
                float2 field = SAMPLE_TEXTURE2D_LOD(_CoverageTex, sampler_CoverageTex, uv, lod).rg;
                float over = field.r - _CloudEdge + shift;
                float mass = saturate((field.g - _CloudEdge + shift) * 4.5 + 0.62);
                float tall = lerp(0.20, 1.0, mass * mass);
                float top = over <= 0.0 ? over * 6.0 : (sqrt(saturate(over / 0.40)) * smoothstep(-0.02, 0.10, over) * 0.94 + 0.05) * tall;
                // 밑면은 가장자리로 갈수록 말려 올라간다.
                float foot = 0.16 * tall * (1.0 - smoothstep(0.0, 0.10, over));
                return float2(top, foot);
            }

            // 깎기 전의 구름 속 정도(0~1). 위로 갈수록 좁아지고 밑면은 부드럽게 닫힌다.
            float CloudBody(float2 span, float h)
            {
                return saturate((span.x - h) * 2.6 / max(span.x, 0.35)) * saturate((h - span.y) * 9.0 + 0.1);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 camPos = _WorldSpaceCameraPos;
                float3 dir = normalize(IN.positionWS - camPos);

                // 지평선 아래는 하늘이 아니다. 여기서 자르지 않으면 dir.y가 0을 지나며
                // 평면 교점이 무한대로 튀어 화면 전체에 줄무늬가 생긴다.
                if (dir.y < 0.015)
                    discard;

                Light mainLight = GetMainLight();

                // ---- 구름층을 지나며 쌓는다 ----
                // 빈 하늘은 큰 걸음으로 건너뛰고, 구름에 닿으면 한 걸음 물러나 6분의 1 걸음으로 다시 지난다.
                // 걸음이 크면 가장자리가 옆줄로 끊겨 보이므로 구름 속에서는 반드시 잔걸음이어야 한다.
                float2 uvBase = PlaneUV(camPos, dir, _CloudHeight, _TileMeters);
                float2 uvSpan = PlaneUV(camPos, dir, _CloudHeight + _CloudThickness, _TileMeters) - uvBase;
                float3 basePos = float3(uvBase.x * _TileMeters, 0.0, uvBase.y * _TileMeters);
                float3 spanPos = float3(uvSpan.x * _TileMeters, _CloudThickness, uvSpan.y * _TileMeters);
                float path = length(spanPos);
                float bigStep = 1.0 / lerp(26.0, 13.0, saturate(dir.y * 1.6));
                float smallStep = bigStep / 6.0;
                float smallMeters = smallStep * path;
                // 이웃한 2x2 점이 한 걸음을 네 등분해 나눠 맡는다. 뒤에서 네 점의 빛을 평균하면 걸음을 네 배로 잘게 한 것과 비슷해져,
                // 점마다 제각각 어긋나게 했을 때 먼 구름에 보이던 빗살 같은 줄이 없어진다. 읽는 횟수는 늘지 않는다.
                uint2 cell = uint2(IN.positionCS.xy) & 1u;
                float dither = (cell.x * 2u + cell.y + InterleavedGradientNoise(floor(IN.positionCS.xy * 0.5), 0)) * 0.25;
                // 화면 한 점보다 잘은 무늬는 읽지 않는다(멀리서 지글거림 방지).
                float dist = _CloudHeight / dir.y;
                float pixelMeters = dist * 0.0011 / max(dir.y, 0.12);
                float lod = clamp(log2(max(max(pixelMeters, smallMeters) * 256.0 / max(_TileMeters, 1.0), 1.0)), 0.0, 3.0);
                float lod3 = clamp(log2(max(pixelMeters / 20.0, 1.0)), 0.0, 4.0);
                float2 sunStep = mainLight.direction.xz / max(_TileMeters, 1.0);
                float sunRise = max(abs(mainLight.direction.y), 0.12) / max(_CloudThickness, 1.0);

                // 텍스처 한 장이 4.2km마다 되풀이된다. 훨씬 넓은 무늬로 구름이 몰린 하늘과 트인 하늘을 갈라 반복을 감춘다.
                float2 region = PlaneUV(camPos, dir, _CloudHeight + _CloudThickness * 0.4, _TileMeters * 3.7);
                float macro = (SAMPLE_TEXTURE2D_LOD(_CoverageTex, sampler_CoverageTex, region + float2(0.13, 0.71), 2.0).g - 0.5) * 0.55;

                float through = 1.0;     // 아직 뚫고 지나가는 빛의 비율
                float lightSum = 0.0;    // 구름이 받은 햇빛
                float foldSum = 0.0;     // 덩어리의 볼록한 정도. 낮은 빛에서 속살을 그릴 때 쓴다
                float heightSum = 0.0;   // 구름을 만난 평균 높이(밑면은 어둡고 위는 하늘빛을 더 받는다)
                float h = _Overcast < 0.98 ? bigStep * dither : 1.0; // 비구름이 다 덮으면 아래의 층만 그린다
                float counted = smallStep * dither; // 여기까지는 이미 쌓았다. 되돌아가도 두 번 세지 않는다
                float fineUntil = -1.0;  // 이 높이까지는 잔걸음으로 간다
                [loop]
                for (int i = 0; i < 84; i++)
                {
                    if (h >= 1.0 || through < 0.05)
                        break;

                    float2 uv = uvBase + uvSpan * h;
                    if (h > fineUntil)
                    {
                        // 큰 걸음 사이로 작은 구름이 빠지면 점무늬가 되므로 조금 넓게 잡아 찾는다.
                        if (CloudSpan(uv, lod + 1.0, macro).x + 0.26 <= h * 0.9)
                        {
                            h += bigStep;
                            continue;
                        }
                        // 구름에 닿았다. 지나친 자리로 돌아가 잔걸음을 시작한다.
                        fineUntil = h + bigStep;
                        h = max(h - bigStep * 0.8, counted);
                        continue;
                    }

                    // 둥근 덩어리 무늬로 윤곽을 옆으로 밀고 겉을 깎는다. 높이만 솟은 모양은 산봉우리처럼 뾰족해지지만,
                    // 높이마다 다르게 밀면 옆구리가 부풀고 처져 뭉게구름이 된다. 밀어도 닿지 않을 곳은 무늬를 읽지 않는다.
                    float2 span = CloudSpan(uv, lod, macro);
                    if (span.x + 0.2 <= h)
                    {
                        h += smallStep;
                        counted = h;
                        continue;
                    }
                    float3 p = basePos + spanPos * h;
                    float puff = SAMPLE_TEXTURE3D_LOD(_PuffTex, sampler_PuffTex, p / _PuffMeters, lod3).r;
                    // 무늬는 꼭대기를 들쭉날쭉하게, 밑면을 울퉁불퉁하게 한다. 아래쪽을 덜 밀어야 갓이 벌어진 버섯이 되지 않는다.
                    float push = puff - 0.45;
                    float body = CloudBody(span + float2(push * 0.30 * saturate(h * 2.2), -push * 0.16), h);
                    if (body > 0.0)
                    {
                        fineUntil = max(fineUntil, h + smallStep * 3.0);
                        // 가까운 구름의 겉에만 잔 무늬를 한 겹 더한다.
                        if (lod3 < 1.5 && body < 0.9)
                            puff = puff * 0.68 + SAMPLE_TEXTURE3D_LOD(_PuffTex, sampler_PuffTex, p * 3.7 / _PuffMeters, lod3 + 1.2).r * 0.32;
                        float dense = saturate((body - (1.0 - puff) * 0.98) * 2.3);
                        if (dense > 0.0)
                        {
                            // 해 쪽으로 세 번 나아가며 얼마나 두꺼운 구름을 지나 온 빛인지 잰다.
                            float shade = 0.0;
                            float reach = 45.0;
                            [loop]
                            for (int k = 0; k < 3; k++)
                            {
                                float hs = h + sunRise * reach;
                                if (hs >= 1.0)
                                    break;
                                shade += CloudBody(CloudSpan(uv + sunStep * reach, lod, macro), hs) * reach;
                                reach *= 2.3;
                            }
                            shade = shade * 0.0075 + (1.0 - puff) * 0.55; // 골이 진 자리는 조금 더 어둡다
                            // 구름 속에서 여러 번 튕긴 빛이 남으므로 완전히 어두워지지 않는다.
                            float lit = max(exp(-shade), 0.45 * exp(-shade * 0.28));

                            float take = through * (1.0 - exp(-dense * smallMeters * 0.024));
                            lightSum += take * lit;
                            heightSum += take * h;
                            foldSum += take * puff;
                            through -= take;
                        }
                    }
                    h += smallStep;
                    counted = h;
                }

                float cover = 1.0 - through;
                float inside = max(cover, 1e-4);
                half lit01 = lightSum / inside;
                half high01 = heightSum / inside;
                half folds = saturate((foldSum / inside - 0.35) * 1.8);
                // 2x2 점의 평균. 미분은 옆 점과의 차이이므로 그 절반을 더하면 가운데 값이 된다. 구름이 없는 점과는 섞지 않는다.
                half2 toMiddle = 0.5 - half2(cell);
                half3 look = half3(lit01, high01, folds);
                half together = saturate(1.0 - (abs(ddx(cover)) + abs(ddy(cover))) * 1.5) * step(0.05, cover);
                look += (ddx(look) * toMiddle.x + ddy(look) * toMiddle.y) * together;
                lit01 = saturate(look.x);
                high01 = saturate(look.y);
                folds = saturate(look.z);

                // ---- 색 ----
                // 해가 낮으면 빛이 구름 아랫면을 스친다. 그늘색을 산호빛으로 바꿔 노을에 물든 배를 만든다.
                // 낮(해가 높음)과 밤(라이트가 높이 뜬 달)에는 0이다.
                half low = 1.0 - smoothstep(0.10, 0.32, abs(mainLight.direction.y));
                // 달은 해가 진 자리보다 높이 뜬다. 바뀌는 순간 그늘색이 튀지 않게 낮은 빛의 색에서 서서히 벗어난다.
                half moonlit = (half)saturate(_MG_Moonlit);
                half moonUp = step(mainLight.color.r, mainLight.color.b);
                low = max(low, moonUp * (1.0 - moonlit));
                half3 under = lerp(_ShadowColor.rgb, half3(0.58, 0.36, 0.45), low * 0.8);

                // 햇빛 색을 그대로 받는다 - 노을이면 구름이 주황이 되고 밤이면 어두워진다.
                // SH 앰비언트를 더해 그늘진 면이 새까맣게 죽지 않게 한다.
                // 낮에는 햇빛의 노란 기를 뺀다. 그대로 곱하면 밝은 곳은 흰색으로 날아가고 중간 밝기만
                // 살굿빛으로 남아, 구름 아랫면이 때 탄 것처럼 보인다.
                half sunLum = dot(mainLight.color, half3(0.2126, 0.7152, 0.0722));
                half3 cloudLight = lerp(half3(0.97, 1.0, 1.05) * sunLum, mainLight.color, low);
                cloudLight = lerp(cloudLight, mainLight.color, moonUp); // 달빛은 그대로
                // 낮은 해와 달은 구름을 뒤에서 비춘다. 밝고 어두움을 한낮만큼 벌리면 안은 평평하고 둘레만 하얀
                // 오려 낸 그림이 되므로, 차이를 줄이고 덩어리 사이의 골로 속살을 보인다.
                // 해가 높아도 해 쪽을 보면 같은 일이 생기므로 보는 방향도 함께 센다.
                half sunDot = saturate(dot(dir, mainLight.direction));
                half dusk = max(low, moonUp);
                half behind = max(dusk, smoothstep(0.35, 0.85, sunDot) * 0.85);
                // 해를 등진 한낮의 구름도 골을 조금 넣어 하얀 판으로 보이지 않게 한다.
                half shape = lerp(saturate(lit01 * 0.72 + folds * 0.28), saturate(lit01 * 0.45 + folds * 0.55), behind);
                // 바탕색도 같은 모양을 따라야 역광 구름의 둘레만 하얗게 남지 않는다.
                // 빛의 방향이 한 프레임에 바뀌므로, 그때는 밝은 쪽과 그늘 쪽을 가르지 않는다.
                half side = lerp(smoothstep(0.12, 0.72, lerp(lit01, shape, behind)), 0.5, (half)saturate(_MG_LightSwap));
                half3 body = lerp(under, _CloudColor.rgb, side);
                half3 color = body * (cloudLight * lerp(lerp(0.62, 0.70, behind), lerp(1.32, 1.12, behind), shape)
                    + SampleSH(half3(0, 1, 0)) * lerp(0.95, 1.30, high01));

                // 한낮의 구름은 톤매핑의 끝에 몰려 절반 넘게 같은 흰색이 됐다(후보 4의 71번). 조금 어둡게 두어야 굴곡이 남는다.
                color *= lerp(0.78, 1.0, dusk);

                // ---- 달밤 ----
                // 낮처럼 칠하면 달빛이 온 구름에 고르게 묻고 골이 푸른 얼룩으로 남아, 하얀 테를 두른 종이를 오려 붙인 듯했다(0.8.04의 45, 90번).
                // 밤의 구름은 달을 등진 쪽이 밤하늘보다 조금 밝은 잿빛 실루엣이고, 달 둘레의 얇은 곳만 환하게 비쳐 든다.
                half facing = 0.5 - 0.5 * dot(dir, mainLight.direction); // 1 = 달을 등지고 본 구름. 달빛을 정면으로 받는다
                half thinness = saturate(through * 1.3 + lit01 * 0.9 - 0.10);
                half halo = pow(sunDot, 6.0) * 0.55 + pow(sunDot, 40.0) * 1.3;
                half front = lerp(0.22, 0.85, facing) * smoothstep(0.10, 0.85, lit01 * 0.7 + folds * 0.3);
                half3 moonCloud = half3(0.94, 0.98, 1.0) * cloudLight * (front + halo * thinness)
                    + SampleSH(half3(0, 1, 0)) * lerp(0.22, 0.66, saturate(high01 * 0.3 + folds * 0.7));
                color = lerp(color, moonCloud, moonlit);

                // 실버라이닝: 태양 쪽을 볼 때 얇은 가장자리가 타오른다. 전방산란 근사다.
                color += pow(sunDot, 12.0) * through * _Silver * cloudLight * (1.0 - moonlit);

                // ---- 새털구름 ----
                // 훨씬 높은 곳의 얇은 얼음 구름. 한 방향으로 길게 늘인 무늬 두 겹을 곱해 빗질한 결을 만든다.
                // 뭉게구름만 떠 있으면 하늘에 깊이가 없다. 뭉게구름 뒤에 깔리므로 비어 있는 만큼만 보인다.
                float2 high = PlaneUV(camPos, dir, 5200.0, 1.0);
                float2 comb = float2(high.x * 0.8 + high.y * 0.6, high.y * 0.8 - high.x * 0.6);
                float2 wide = SAMPLE_TEXTURE2D_LOD(_CoverageTex, sampler_CoverageTex, comb / 31000.0, 1.0).rg;
                comb.y += wide.r * 1500.0; // 결이 자로 그은 듯 곧지 않게 휜다
                float strand = SAMPLE_TEXTURE2D(_CoverageTex, sampler_CoverageTex, comb / float2(26000.0, 5200.0)).r;
                half cirrus = smoothstep(0.42, 0.95, strand) * smoothstep(0.46, 0.66, wide.g) * smoothstep(0.05, 0.30, dir.y)
                    * 0.36 * (1.0 - _Overcast);
                half3 thin = cloudLight * lerp(0.95, 1.15, pow(sunDot, 4.0)) + SampleSH(half3(0, 1, 0)) * 0.5;

                // 밤에는 얇은 가장자리를 하늘에 풀어, 오려 낸 윤곽이 남지 않게 한다.
                half alpha = lerp(cover, cover * smoothstep(0.0, 0.95, cover), moonlit) * lerp(_Opacity, 1.0, moonlit);
                half behindIt = (1.0 - alpha) * cirrus;
                color = lerp(thin, color, alpha / max(alpha + behindIt, 1e-4)); // 둘 다 없는 곳도 새털구름 색이라 비가 다가올 때 경계가 지지 않는다
                alpha += behindIt;
                if (alpha <= 0.004 && _Overcast <= 0.0)
                    discard;

                // 비구름: 해가 비치지 않는 두꺼운 층이다. 햇빛 색 대신 비 안개색의 밝기만 바꿔 쓴다.
                // 두 겹의 두께 차이로 짙고 옅은 덩어리를 남겨 회색 판이 되지 않게 한다.
                if (_Overcast > 0.0)
                {
                    float c1 = SAMPLE_TEXTURE2D(_CoverageTex, sampler_CoverageTex, uvBase).r;
                    float c2 = SAMPLE_TEXTURE2D(_CoverageTex, sampler_CoverageTex,
                        PlaneUV(camPos, dir, _CloudHeight * 1.7, _TileMeters * 1.9) + float2(0.37, 0.61)).r;
                    float density = c1 - _CloudEdge + _Overcast * 0.30;
                    half deck = saturate(density * 1.6) * 0.55 + (1.0 - c2) * 0.45;
                    half3 storm = unity_FogColor.rgb * lerp(1.12, 0.50, deck);
                    storm += half3(0.80, 0.88, 1.0) * (_Flash * lerp(0.75, 0.20, deck));
                    color = lerp(color, storm, _Overcast);
                    alpha = lerp(alpha, max(alpha, saturate(density * 6.0)), _Overcast);
                }

                // ---- 지평선 안개 ----
                // 돔은 어디서나 거리가 같아 URP 포그가 균일하게 먹는다. 고도각으로 대신 섞는다.
                half haze = 1.0 - saturate((dir.y - 0.02) / 0.30);
                color = lerp(color, unity_FogColor.rgb, haze * haze * 0.92);
                alpha *= smoothstep(0.015, 0.07, dir.y);

                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    // 폴백 없음 - 이 셰이더가 없으면 SkySystem이 돔 자체를 만들지 않는다(구름만 사라지고
    // 구름 그림자는 라이트 쿠키라 그대로 남는다. 우아한 열화, MGOcean과 같은 선택).
}
