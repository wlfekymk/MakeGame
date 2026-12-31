#!/usr/bin/env python3
"""섬 환경음(파도·바람·새·밤벌레·모닥불·동굴)을 합성한다. 외부 녹음 없음, 난수 시드 고정.

    python3 Tools/audio/island_ambience.py [이름 ...]      필요: numpy, scipy, ffmpeg

모든 반복음은 원형으로 만든다: 잡음은 역푸리에 변환으로 만들어 처음과 끝이 이어지고, 소리 하나하나는
끝을 넘어가면 앞으로 감아 더한다. 그래서 이음매를 가리는 페이드가 필요 없다.
"""
import os
import subprocess
import sys

import numpy as np
from scipy.signal import butter, sosfilt

SR = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Audio/Ambience")


def seed(name):
    return np.random.default_rng([20270101] + [ord(c) for c in name])


def ring_noise(rng, n, shape):
    """shape(주파수 배열) 모양의 스펙트럼을 가진, 이어 붙는 잡음."""
    f = np.fft.rfftfreq(n, 1 / SR)
    spec = shape(np.maximum(f, 1.0)) * np.exp(2j * np.pi * rng.random(len(f)))
    spec[0] = 0
    x = np.fft.irfft(spec, n)
    return x / np.std(x)


def hump(center, octaves):
    return lambda f: np.exp(-0.5 * (np.log2(f / center) / octaves) ** 2) / np.sqrt(f)


def ring_mod(rng, n, cycles, lo, hi):
    """lo~hi 사이를 천천히 오가는, 이어 붙는 곡선."""
    t = np.arange(n) / n
    x = sum(np.sin(2 * np.pi * (c * t + rng.random())) / (i + 1) ** 0.5 for i, c in enumerate(cycles))
    x = (x - x.min()) / (x.max() - x.min())
    return lo + (hi - lo) * x


def add(out, start, sig, pan=0.0, gain=1.0):
    """sig를 start초에 원형으로 더한다. pan -1(왼쪽)~1(오른쪽)."""
    n = out.shape[1]
    i = (int(start * SR) + np.arange(len(sig))) % n
    a = (pan + 1) * np.pi / 4
    np.add.at(out[0], i, sig * gain * np.cos(a))
    np.add.at(out[1], i, sig * gain * np.sin(a))


def ring_reverb(rng, x, seconds, dark, wet):
    n = x.shape[1]
    m = min(n, int(seconds * 1.5 * SR))
    env = 10 ** (-3 * np.arange(m) / SR / seconds)
    sos = butter(1, dark, "low", fs=SR, output="sos")
    out = np.empty_like(x)
    for c in range(2):
        ir = np.zeros(n)
        ir[:m] = sosfilt(sos, rng.standard_normal(m)) * env
        ir /= np.sqrt(np.sum(ir ** 2))
        out[c] = x[c] + wet * np.fft.irfft(np.fft.rfft(x[c]) * np.fft.rfft(ir), n)
    return out


def surf(rng):
    """모래 해변의 파도. 밀려오는 낮은 울림, 부서지는 소리, 모래를 쓸고 내려가는 거품 소리를 파도마다 겹친다."""
    sec = 66
    n = sec * SR
    out = np.zeros((2, n))
    t0 = 0.0
    waves = []
    while t0 < sec - 4:
        waves.append(t0)
        t0 += rng.uniform(5.6, 8.6)
    for t0 in waves:
        size, pan = rng.uniform(0.55, 1.0), rng.uniform(-0.45, 0.45)
        L = int(11 * SR)
        t = np.arange(L) / SR
        peak = rng.uniform(2.6, 3.4)
        rise = np.where(t < peak, np.exp(-((t - peak) / 1.15) ** 2), np.exp(-(t - peak) / 1.5))
        crash = np.where(t < peak, np.exp(-((t - peak) / 0.38) ** 2), np.exp(-(t - peak) / 0.85))
        wash = np.clip((t - peak) / 0.8, 0, 1) * np.exp(-np.maximum(t - peak - 0.8, 0) / 1.9)
        end = np.clip((11 - t) / 1.5, 0, 1)
        for side in (-1, 1):
            low = ring_noise(rng, L, hump(170, 1.1)) * rise * 0.75
            mid = ring_noise(rng, L, hump(750, 1.3)) * crash * 0.95
            fizz = ring_noise(rng, L, hump(3800, 1.0)) * wash * 0.30
            add(out, t0, (low + mid + fizz) * end, np.clip(pan + side * 0.6, -1, 1), size * 0.7)
    for c in range(2):  # 먼바다의 낮은 울림
        out[c] += ring_noise(rng, n, hump(210, 1.4)) * ring_mod(rng, n, [2, 5, 9], 0.10, 0.2)
    return out


def wind(rng):
    """나뭇잎 사이로 부는 바람. 낮은 바람 소리와 야자 잎이 부딪치는 소리가 같은 돌풍을 따른다."""
    n = 54 * SR
    out = np.zeros((2, n))
    gust = ring_mod(rng, n, [2, 3, 5, 8], 0.0, 1.0)
    for c in range(2):
        g = np.clip(np.roll(gust, int(c * 0.35 * SR)), 0, 1)
        flutter = ring_mod(rng, n, [97, 141, 223, 307], 0.45, 1.0)
        out[c] = (ring_noise(rng, n, hump(260, 0.9)) * (0.25 + 0.6 * g)
                  + ring_noise(rng, n, hump(620, 0.45)) * 0.35 * g ** 2
                  + ring_noise(rng, n, hump(4200, 0.75)) * (0.05 + 0.32 * g ** 1.5) * flutter)
    return out


def tone(freq, amp):
    ph = 2 * np.pi * np.cumsum(freq) / SR
    return (np.sin(ph) + 0.12 * np.sin(2 * ph) + 0.04 * np.sin(3 * ph)) * amp


def ease(L, a=0.12, b=0.35):
    x = np.linspace(0, 1, L)
    return np.sin(np.pi / 2 * np.clip(x / a, 0, 1)) ** 2 * np.sin(np.pi / 2 * np.clip((1 - x) / b, 0, 1)) ** 2


def glide(points, sec):
    L = int(sec * SR)
    return np.interp(np.linspace(0, 1, L), np.linspace(0, 1, len(points)), points)


def birds(rng):
    """낮의 섬 새. 가까운 작은 새, 숲속의 비둘기, 휘파람 새, 멀리 도는 갈매기."""
    sec = 72
    out = np.zeros((2, sec * SR))

    def songbird(t0, pan, g):  # 짧은 지저귐. 개체마다 같은 가락을 조금씩 바꿔 반복한다
        base = rng.uniform(2900, 4200)
        tune = [(rng.uniform(.8, 1.25), rng.uniform(.8, 1.3), rng.uniform(.05, .12)) for _ in range(rng.integers(3, 6))]
        for r in range(rng.integers(2, 4)):
            t = t0 + r * rng.uniform(1.5, 2.3)
            for a, b, d in tune:
                f = glide([base * a, base * b * rng.uniform(.97, 1.03), base * b * .96], d)
                add(out, t, tone(f, ease(len(f))), pan, g)
                t += d + rng.uniform(.035, .08)

    def dove(t0, pan, g):  # 구, 구우 - 구
        f0 = rng.uniform(430, 520)
        for off, d, k in ((0, .22, 1.0), (.36, .62, 1.12), (1.15, .32, 1.0), (1.6, .32, .98)):
            f = glide([f0 * k * .94, f0 * k, f0 * k * .95], d) * (1 + .006 * np.sin(2 * np.pi * 24 * np.arange(int(d * SR)) / SR))
            add(out, t0 + off, tone(f, ease(len(f), .25, .45)), pan, g)

    def whistler(t0, pan, g):  # 길게 휘는 휘파람
        f0 = rng.uniform(1500, 1950)
        for off, pts, d in ((0, [1, 1.02, 1.0], .42), (.55, [1.18, 1.5, 1.34], .5), (1.2, [1.34, 1.0], .34)):
            f = glide([f0 * p for p in pts], d)
            add(out, t0 + off, tone(f, ease(len(f), .15, .4)), pan, g)

    def gull(t0, pan, g):
        for k in range(rng.integers(3, 6)):
            d = rng.uniform(.28, .42)
            f = glide([780, 1250 - 40 * k, 1120 - 40 * k, 820], d)
            am = 1 + .35 * np.sin(2 * np.pi * 62 * np.arange(len(f)) / SR)
            ph = 2 * np.pi * np.cumsum(f) / SR
            s = sum(np.sin(h * ph) * a for h, a in ((1, .6), (2, 1), (3, .55), (4, .25)))
            add(out, t0 + k * .5, s * am * ease(len(f), .15, .5) * .4, pan, g)

    for t0 in np.arange(1, sec, 8.5):
        songbird(t0 + rng.uniform(0, 4), rng.uniform(-.9, .9), rng.uniform(.10, .30))
    for t0 in (5, 22, 41, 58):
        dove(t0 + rng.uniform(0, 5), rng.uniform(-.7, .7), rng.uniform(.18, .28))
    for t0 in (13, 34, 63):
        whistler(t0 + rng.uniform(0, 4), rng.uniform(-.8, .8), rng.uniform(.12, .2))
    for t0 in (28, 52):
        gull(t0, rng.uniform(-.6, .6), .07)
    return ring_reverb(rng, out, 1.5, 3500, .4)


def night(rng):
    """밤의 섬. 여러 마리 귀뚜라미, 풀벌레의 고른 울음, 드문드문 우는 청개구리."""
    sec = 60
    n = sec * SR
    out = np.zeros((2, n))
    t = np.arange(n) / SR
    for _ in range(7):
        f0 = rng.uniform(3600, 5000)
        rate = round(rng.uniform(1.3, 2.4) * sec) / sec  # 정수 번 울어야 끝과 처음이 이어진다
        phase = (t * rate + rng.random()) % 1.0
        pulse = np.zeros(n)
        for k in range(3):
            pulse += np.exp(-((phase - .1 - k * .038 * rate) / (.0095 * rate)) ** 2)
        calm = np.clip(ring_mod(rng, n, [1, 2, 3], -.35, 1.0), 0, 1)
        s = np.sin(2 * np.pi * round(f0 * sec) / sec * t) * pulse * calm
        add(out, 0, s, rng.uniform(-1, 1), rng.uniform(.05, .22))
    for c in range(2):  # 멀리 깔린 풀벌레 떼
        trill = .6 + .4 * np.sin(2 * np.pi * 31 * t + c)
        out[c] += ring_noise(rng, n, lambda f: np.exp(-.5 * ((f - 5600) / 420) ** 2)) * trill * ring_mod(rng, n, [1, 3, 4], .012, .03)
        out[c] += ring_noise(rng, n, hump(240, .9)) * .018
    for _ in range(3):  # 청개구리 "코, 키"
        pan, g, f0 = rng.uniform(-.9, .9), rng.uniform(.035, .09), rng.uniform(1050, 1250)
        t0 = rng.uniform(0, sec)
        for k in range(rng.integers(7, 12)):
            a = glide([f0, f0 * 1.01], .1)
            b = glide([f0 * 1.62, f0 * 1.95], .19)
            add(out, t0, tone(a, ease(len(a))), pan, g)
            add(out, t0 + .15, tone(b, ease(len(b))), pan, g)
            t0 += rng.uniform(2.1, 3.2)
    return ring_reverb(rng, out, 1.1, 5000, .3)


def campfire(rng):
    """모닥불. 낮게 이글거리는 소리 위에 장작이 튀는 소리."""
    sec = 28
    n = sec * SR
    out = np.zeros((2, n))
    body = (ring_noise(rng, n, hump(130, .9)) * .12 + ring_noise(rng, n, hump(900, 1.0)) * .035) * ring_mod(rng, n, [9, 23, 41, 67], .5, 1.0)
    out += body
    dens = np.interp(np.arange(sec), np.arange(0, sec, 4), rng.uniform(5, 16, 7))
    for s in range(sec):
        for t0 in s + rng.random(rng.poisson(dens[s])):
            d = rng.uniform(.002, .014)
            L = int(d * 6 * SR)
            pop = rng.standard_normal(L) * np.exp(-np.arange(L) / SR / d)
            lo = rng.uniform(700, 3500)
            pop = sosfilt(butter(1, [lo, min(lo * 3.5, 15000)], "band", fs=SR, output="sos"), pop)
            g = min(rng.pareto(2.2) * .16 + .05, .95)
            add(out, t0, pop, 0, g)
    return out


def cave(rng):
    """동굴. 낮은 공기 울림과 길게 울리는 물방울."""
    sec = 58
    n = sec * SR
    out = np.zeros((2, n))
    for t0 in np.cumsum(rng.uniform(1.0, 5.2, 18)):
        if t0 > sec:
            break
        f0, d = rng.uniform(700, 1900), rng.uniform(.05, .12)
        f = glide([f0, f0 * 1.05, f0 * rng.uniform(1.3, 1.8)], d)
        add(out, t0, tone(f, np.exp(-np.arange(len(f)) / SR / (d * .3))), rng.uniform(-.8, .8), rng.uniform(.15, .55))
    out = ring_reverb(rng, out, 3.4, 2600, .9)
    for c in range(2):
        out[c] += ring_noise(rng, n, hump(85, .7)) * ring_mod(rng, n, [1, 2, 5], .03, .07)
        out[c] += ring_noise(rng, n, hump(420, .25)) * ring_mod(rng, n, [2, 3, 7], .004, .016)
    return out


# 이름: (만드는 함수, 목표 음량 LUFS, 모노 여부)
SOUNDS = {
    "surf": (surf, -21, False), "wind": (wind, -23, False), "birds": (birds, -27, False),
    "night": (night, -27, False), "campfire": (campfire, -23, True), "cave": (cave, -27, False),
}


def loudness(x):
    import pyloudnorm
    return pyloudnorm.Meter(SR).integrated_loudness(x.T)


def save(path, x, lufs, mono=False, quality="4"):
    """목표 음량에 맞추고, 튀는 봉우리는 부드럽게 눌러 ogg로 저장한다."""
    if mono:
        x = x[:1]
    x = x * 10 ** ((lufs - loudness(x)) / 20)
    top = .84
    over = np.abs(x) > top * .7
    x = np.where(over, np.sign(x) * (top * .7 + top * .3 * np.tanh((np.abs(x) - top * .7) / (top * .3))), x)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(SR), "-ac", str(len(x)), "-i", "-",
                    "-fflags", "+bitexact", "-flags:a", "+bitexact", "-c:a", "libvorbis", "-q:a", quality, path],
                   input=x.T.astype(np.float32).tobytes(), check=True)
    print("%-22s %6.1fs %6.1f LUFS  peak %.2f  %d KB" % (
        os.path.basename(path), x.shape[1] / SR, loudness(x), np.abs(x).max(), os.path.getsize(path) // 1024))


if __name__ == "__main__":
    for name in sys.argv[1:] or SOUNDS:
        make, lufs, mono = SOUNDS[name]
        save(os.path.join(OUT, name + ".ogg"), make(seed(name)), lufs, mono)
