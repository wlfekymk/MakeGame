#ifndef MG_TURF_DETAIL_INCLUDED
#define MG_TURF_DETAIL_INCLUDED

// 풀밭 바닥의 가까운 무늬(잔풀, 낙엽, 잔돌, 흙)와, 바닥에 까는 짧은 풀이 읽는 지면색.
// 텍스처와 스위치는 IslandMeshGenerator.PushTurfDetail이 전역으로 넣는다. 만드는 곳: Tools/textures/turf_detail.py.
//
// 무늬는 평균이 1인 배율이라 멀어져 밉이 뭉개지면 저절로 1이 된다. 그래서 먼 풀밭의 색은 바뀌지 않는다.
// 지형(MGTerrain)과 모래에 섞이는 풀 띠(MGShoreline)가 같은 함수를 불러야 띠가 매끈한 판으로 남지 않는다.

TEXTURE2D(_MG_TurfMap);       SAMPLER(sampler_MG_TurfMap);
TEXTURE2D(_MG_TurfNormalMap); SAMPLER(sampler_MG_TurfNormalMap);
float _MG_TurfOn;

#define MG_TURF_TILE 2.4            // 무늬 한 장(m)
#define MG_TURF_END 42.0            // 이 거리부터는 읽지 않는다(m)
#define MG_TURF_GRASS_MEAN 0.600    // 무늬 알파(풀 비율)의 평균

// 월드 xz의 무늬 배율(rgb)과 풀 비율(a). dx, dy는 xz의 화면 미분, pick은 두 겹 가운데 고르는 얼룩 값(0~1).
// 같은 장이 되풀이되는 것이 보이지 않게, 돌리고 옮긴 두 겹을 얼룩 경계에서 갈아 끼운다.
half4 MGTurfAlbedo(float2 xz, float2 dx, float2 dy, half pick, out float2 slope)
{
    const float2x2 turn = float2x2(0.4226, -0.9063, 0.9063, 0.4226);
    float s = 1.0 / MG_TURF_TILE;
    float2 uvB = mul(turn, xz) * s + 0.37, dxB = mul(turn, dx) * s, dyB = mul(turn, dy) * s;
    half second = smoothstep(0.46, 0.54, pick);

    half4 a = SAMPLE_TEXTURE2D_GRAD(_MG_TurfMap, sampler_MG_TurfMap, xz * s, dx * s, dy * s);
    half4 b = SAMPLE_TEXTURE2D_GRAD(_MG_TurfMap, sampler_MG_TurfMap, uvB, dxB, dyB);
    float2 na = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_MG_TurfNormalMap, sampler_MG_TurfNormalMap, xz * s, dx * s, dy * s)).xy;
    float2 nb = UnpackNormal(SAMPLE_TEXTURE2D_GRAD(_MG_TurfNormalMap, sampler_MG_TurfNormalMap, uvB, dxB, dyB)).xy;
    slope = lerp(na, mul(nb, turn), second); // 돌린 겹의 기울기는 반대로 돌려 월드 축으로 되돌린다

    half4 t = lerp(a, b, second);
    return half4(t.rgb * 3.0, t.a);
}

// 무늬를 얼마나 섞을지. 가까우면 1, MG_TURF_END에서 0.
half MGTurfFade(float3 positionWS)
{
    return (1.0 - smoothstep(MG_TURF_END * 0.7, MG_TURF_END, distance(positionWS, GetCameraPositionWS()))) * saturate(_MG_TurfOn);
}

#endif
