// MGSkyCore - 하늘색 계산. 화면에 보이는 하늘(MGSky)과 반사용 큐브맵(MGSkyEnv)이 함께 쓴다.
// 한곳에 두어야 물에 비친 하늘과 실제 하늘이 갈라지지 않는다. Core.hlsl을 먼저 포함해야 한다.
#ifndef MG_SKY_CORE_INCLUDED
#define MG_SKY_CORE_INCLUDED

CBUFFER_START(UnityPerMaterial)
    float4 _ZenithColor;
    float4 _GroundColor;
    float4 _MidColor;
    float4 _GlowColor;
    float4 _SunDiscColor;
    float4 _SunDir;
    float4 _MoonDir;
    float _Exposure;
    float _SunSize;
    float _Glow;
    float _Golden;
    float _Night;
    float _Overcast;
    float _StarRotation;
CBUFFER_END

float Hash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

float3 Hash33(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}

float ValueNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = lerp(Hash13(i), Hash13(i + float3(1, 0, 0)), f.x);
    float b = lerp(Hash13(i + float3(0, 1, 0)), Hash13(i + float3(1, 1, 0)), f.x);
    float c = lerp(Hash13(i + float3(0, 0, 1)), Hash13(i + float3(1, 0, 1)), f.x);
    float d = lerp(Hash13(i + float3(0, 1, 1)), Hash13(i + float3(1, 1, 1)), f.x);
    return lerp(lerp(a, b, f.y), lerp(c, d, f.y), f.z);
}

// 방향을 정육면체 면에 펼쳐 2차원 칸마다 별을 하나까지 둔다. 3차원 격자로 하면 구면이 별의
// 중심을 거의 지나지 않아 별이 사라진다. 별의 크기는 화면 픽셀보다 작아지면 카메라가 돌 때
// 깜박이므로 pixel로 최소 크기를 보장하고, 커진 만큼 어둡게 한다.
float3 StarLayer(float3 dir, float cells, float threshold, float pixel)
{
    float3 a = abs(dir);
    float3 face = a.x > a.y && a.x > a.z ? float3(dir.yz / a.x, sign(dir.x))
                : (a.y > a.z ? float3(dir.zx / a.y, sign(dir.y) * 2.0)
                             : float3(dir.xy / a.z, sign(dir.z) * 3.0));
    float2 p = face.xy * cells;
    float3 cell = float3(floor(p), face.z * 37.0 + 200.0);
    float3 rnd = Hash33(cell);
    float lum = Hash13(cell + 17.0);
    if (lum < threshold)
        return 0.0;

    float dist = length(p - floor(p) - (0.25 + rnd.xy * 0.5));
    float radius = max(0.05, pixel * cells * 1.3);
    float shrink = 0.05 / radius;
    float core = saturate(1.0 - dist / radius);
    float mag = (lum - threshold) / (1.0 - threshold);
    float bright = lerp(0.5, 5.0, mag * mag * mag) * shrink;
    float twinkle = 0.82 + 0.18 * sin(_Time.y * (1.5 + rnd.x * 3.0) + rnd.y * 40.0);
    float3 tint = lerp(float3(1.0, 0.82, 0.66), float3(0.70, 0.82, 1.0), rnd.z);
    return tint * (core * core * bright * twinkle);
}

// 한 방향의 하늘색. MG_SKY_ENV를 정의하면 반사용이다: 해 원반과 별을 뺀다. 해의 반짝임은 물과
// 젖은 표면이 라이트로 따로 계산하고, 별은 128px 큐브맵에서 깜박이는 점으로만 남기 때문이다.
float4 MGSkyColor(float3 dir)
{
    float3 sunDir = normalize(_SunDir.xyz);
    float3 moonDir = normalize(_MoonDir.xyz);
    float up = saturate(dir.y);
    float clear = 1.0 - saturate(_Overcast);

    // ---- 하늘 바탕: 안개색(지평선) -> 천정색 ----
    // 두 단계로 섞는다. 지평선 띠는 얇고, 그 위로 천정색이 천천히 짙어진다.
#ifdef MG_SKY_ENV
    float3 horizon = _GroundColor.rgb;
#else
    // 화면의 하늘은 지금 켜진 안개색을 바로 쓴다. 물 밖에서는 _GroundColor와 같은 값이고, 물속에서는
    // UnderwaterAmbience가 넣은 수중 안개색이라 해저가 끝난 자리에 물 밖의 밝은 수평선이 비치지 않는다.
    float3 horizon = unity_FogColor.rgb;
#endif
    float3 zenith = _ZenithColor.rgb;
    float3 middle = lerp(horizon, zenith, 0.55);
    float3 sky = lerp(middle, zenith, 1.0 - exp(-up * 2.6));
    sky = lerp(horizon, sky, 1.0 - exp(-up * 9.0));

    // 노을 중간띠. 주황과 남보라를 바로 섞으면 회색이 끼므로 사이에 산호~자홍을 넣는다.
    // 해 반대쪽에서는 약하게 해서 보랏빛이 남는다.
    float2 flat = dir.xz / max(length(dir.xz), 1e-4);
    float2 sunFlat = sunDir.xz / max(length(sunDir.xz), 1e-4);
    float toward = dot(flat, sunFlat) * 0.5 + 0.5;
    float mid = exp(-pow((up - 0.27) / 0.16, 2.0));
    sky = lerp(sky, _MidColor.rgb, mid * _Golden * lerp(0.35, 0.75, toward) * clear);

    // ---- 노을: 해 쪽은 금빛으로 데우고 반대쪽 낮은 하늘에는 옅은 살구빛을 둔다 ----
    float mu = dot(dir, sunDir);
    float band = exp(-up * 3.8) * (1.0 - exp(-up * 22.0));
    sky += _GlowColor.rgb * (band * toward * toward * _Golden * 0.75 * clear);
    sky += float3(0.44, 0.20, 0.17) * (band * (1.0 - toward) * _Golden * 0.35 * clear);

    // ---- 해 주변 산란(넓은 무리 + 좁은 무리) ----
    float sunAbove = smoothstep(-0.10, 0.04, sunDir.y);
    float wide = pow(saturate(mu), 6.0);
    float tight = pow(saturate(mu), 180.0);
    float lift = 1.0 - exp(-up * 22.0);
    sky += _GlowColor.rgb * ((wide * 0.16 + tight * 0.85) * _Glow * sunAbove * clear * lift);

    float pixel = max(length(ddx(dir)), length(ddy(dir)));

    // ---- 해 원반(가장자리가 살짝 어두운 실제 해의 모양) ----
    float sunAngle = acos(clamp(mu, -1.0, 1.0));
    float edge = max(pixel, 0.0012);
    float disc = 1.0 - smoothstep(_SunSize - edge, _SunSize + edge, sunAngle);
    float limb = 0.55 + 0.45 * sqrt(saturate(1.0 - pow(sunAngle / max(_SunSize, 1e-4), 2.0)));
#ifndef MG_SKY_ENV
    // 노을의 해는 둘레의 금빛보다 조금만 밝고 더 노랗게 둔다. 너무 밝으면 톤매핑에서 색이 빠져
    // 구름 사이로 푸른빛 도는 흰 조각처럼 보인다.
    sky += _SunDiscColor.rgb * lerp(float3(1.0, 1.0, 1.0), float3(1.0, 0.80, 0.42), _Golden)
        * (disc * limb * lerp(9.0, 2.1, _Golden) * smoothstep(-0.02, 0.01, dir.y) * clear);
#endif

    // ---- 밤: 별, 은하수, 달 ----
    float night = saturate(_Night) * clear;
    if (night > 0.001 && dir.y > 0.0)
    {
        float sr, cr;
        sincos(_StarRotation, sr, cr);
        // 기울어진 축으로 돌린다. y축으로만 돌리면 지평선에서 뜨고 지는 별이 없다.
        float3 tilt = float3(dir.x, dir.y * 0.8192 - dir.z * 0.5736, dir.y * 0.5736 + dir.z * 0.8192);
        float3 sd = float3(tilt.x * cr - tilt.z * sr, tilt.y, tilt.x * sr + tilt.z * cr);

        float moonMu = dot(dir, moonDir);
        float horizonFade = smoothstep(0.02, 0.30, dir.y);
        // 달 가까이에서는 달빛에 별이 묻힌다.
        float moonWash = 1.0 - 0.85 * pow(saturate(moonMu), 24.0);

        float3 stars = StarLayer(sd, 26.0, 0.72, pixel) + StarLayer(sd.zxy, 60.0, 0.86, pixel) * 0.45;

        float galaxyAxis = dot(sd, normalize(float3(0.45, 0.62, -0.64)));
        float galaxy = exp(-galaxyAxis * galaxyAxis * 26.0);
        float cloudy = ValueNoise(sd * 5.0) * 0.6 + ValueNoise(sd * 13.0) * 0.4;
        galaxy *= smoothstep(0.25, 0.85, cloudy);
        stars += float3(0.070, 0.080, 0.125) * galaxy;

    #ifndef MG_SKY_ENV
        sky += stars * (night * horizonFade * moonWash);
    #endif

        const float moonSize = 0.030;
        float moonAngle = acos(clamp(moonMu, -1.0, 1.0));
        float moonDisc = 1.0 - smoothstep(moonSize - edge, moonSize + edge, moonAngle);
        float maria = 0.72 + 0.28 * smoothstep(0.30, 0.62, ValueNoise(dir * 95.0));
        float moonLimb = 0.70 + 0.30 * sqrt(saturate(1.0 - pow(moonAngle / moonSize, 2.0)));
        sky = lerp(sky, float3(1.35, 1.38, 1.45) * maria * moonLimb, moonDisc * night);
        float halo = pow(saturate(moonMu), 420.0) * 0.22 + pow(saturate(moonMu), 28.0) * 0.035;
        sky += float3(0.55, 0.68, 1.0) * (halo * night * (1.0 - moonDisc));
    }

    // 지평선 아래와 지평선 딱 위는 노출을 곱하지 않은 안개색이다(파일 맨 위 약속).
    float above = 1.0 - exp(-up * 30.0);
    float3 color = lerp(horizon, sky * _Exposure, above);
    return float4(max(color, 0.0), 1.0);
}

#endif
