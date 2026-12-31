#ifndef MG_SAND_EDGE_INCLUDED
#define MG_SAND_EDGE_INCLUDED

// 모래와 풀 땅의 경계. 모래 덮개(MGShoreline)와 경계 위로 뻗는 풀이 같은 값을 읽어 어긋나지 않게 한다.
//
// 쓰는 법: _MG_GroundMap의 알파를 아래 세 좌표에서 읽어 MGSandEdge에 넘긴다(정점 단계에서는 LOD 0으로).
//   band = 풀 경계선 기준 높이(m, 모래 쪽이 음수), span = 재질의 _GrassFadeHeight.
// 돌려주는 값은 0 = 모래, 1 = 풀 땅.

#define MG_SAND_EDGE_UV0(xz) ((xz) * 0.021 + 0.19)   // 2~5m 굴곡
#define MG_SAND_EDGE_UV1(xz) ((xz).yx * 0.083)       // 1m 안팎
#define MG_SAND_EDGE_UV2(xz) ((xz) * 0.29 + 0.37)    // 0.3~0.8m 얼룩

half MGSandEdge(float band, float span, half a0, half a1, half a2, half mapOn)
{
    // 경계선(band = 0)에서는 늘 완전한 풀 땅이라, 잘린 가장자리에 색 단차가 생기지 않는다.
    half reach01 = saturate(1.0 + band / (max(span, 0.001) * 2.4));
    half blot = saturate((a0 * 0.62 + a1 * 0.38 - 0.27) * 2.4) + (a2 - 0.5) * 0.55;
    blot = lerp((half)0.5, clamp(blot, 0.0, 1.0), saturate(mapOn));
    return smoothstep(0.0, 0.12, reach01 * 1.91 - 0.79 - blot) * step(0.001, span);
}

#endif
