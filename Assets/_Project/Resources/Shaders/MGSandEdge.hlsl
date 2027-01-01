#ifndef MG_SAND_EDGE_INCLUDED
#define MG_SAND_EDGE_INCLUDED

// 모래와 풀 땅의 경계. 모래 덮개(MGShoreline)가 그리는 풀 자국과, 그 위에 세우는 풀 포기(ForestDecor.SandEdgeGrass)가
// 같은 값을 쓴다. 숫자를 고치면 ForestDecor.SandEdge.cs와 Tools/textures/sand_edge_preview.py도 함께 고친다.
//
// 모래 → 마른 흙 → 듬성한 풀 → 풀 땅으로 몇 미터에 걸쳐 바뀐다.
//   MGSandEdge      : 풀 땅에 가까운 정도. 0 = 맨모래, 1 = 온전한 풀 땅.
//   MGSandEdgeGrass : 그 정도에서 이 자리에 풀이 있는가. 손바닥만 한 무더기로 끊어진다.
//   MGSandEdgeSoil  : 마른 흙이 모래를 덮은 정도.
// 아래 좌표로 _MG_GroundMap의 알파를 읽어 넘긴다. band = 풀 경계선 기준 높이(m, 모래 쪽이 음수), span = 재질의 _GrassFadeHeight.

#define MG_SAND_EDGE_UV0(xz) ((xz) * 0.021 + 0.19)   // 2~5m 굴곡
#define MG_SAND_EDGE_UV1(xz) ((xz).yx * 0.083)       // 1m 안팎
#define MG_SAND_EDGE_UV2(xz) ((xz) * 0.29 + 0.37)    // 0.3~0.8m 얼룩

// 풀 무더기(0.1~0.4m). 좌표를 물결로 휘어 같은 모양이 되풀이되는 것을 숨긴다.
float2 MGSandEdgeTuftUV(float2 xz)
{
    return float2(0.7986 * xz.x - 0.6018 * xz.y, 0.6018 * xz.x + 0.7986 * xz.y) * 0.57 + 0.11 * sin(xz.yx * float2(1.9, 2.3));
}

half MGSandEdge(float band, float span, half a0, half a1, half mapOn)
{
    // 경계선(band = 0)에서는 얼룩과 상관없이 1이라, 잘린 가장자리에 색 단차가 생기지 않는다.
    half reach01 = saturate(1.0 + band / (max(span, 0.001) * 2.4));
    half blot = smoothstep(0.1, 0.9, saturate((a0 * 0.55 + a1 * 0.45 - 0.27) * 2.4));
    blot = lerp((half)0.5, blot, saturate(mapOn));
    return saturate((reach01 - 0.10 - 0.32 * blot) / 0.58) * step(0.001, span);
}

// blade = 잔풀 무늬의 풀 비율, grain = 모래 그림의 알파, detail = 가까우면 1(멀면 무더기를 뭉뚱그린다).
half MGSandEdgeGrass(half edge, half a2, half tuftMap, half blade, half grain, half detail)
{
    half wide = saturate((a2 - 0.27) * 2.4);
    half tuft = saturate((tuftMap - 0.20) * 2.0);
    half grow = saturate((edge - 0.22) / 0.74);
    half rank = tuft * 0.44 + wide * 0.22 + blade * 0.26 + grain * 0.18 - 0.06;
    half limit = 1.06 - 1.28 * grow;
    half close = smoothstep(limit - 0.14, limit + 0.14, rank);
    half away = smoothstep(0.15, 0.85, grow + (wide - 0.5) * 0.5 * min(1.0, (1.0 - grow) * 4.0));
    return lerp(away, close, detail);
}

half MGSandEdgeSoil(half edge, half a2, half tuftMap, half grain)
{
    half rough = (saturate((a2 - 0.27) * 2.4) - 0.5) * 0.34 + (saturate((tuftMap - 0.20) * 2.0) - 0.5) * 0.22 + (grain - 0.5) * 0.6;
    return smoothstep(0.04, 0.55, edge + rough * saturate(edge * 5.0));
}

#endif
