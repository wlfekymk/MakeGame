#!/usr/bin/env python3
"""고래의 울음과 숨 뿜는 소리를 합성한다(외부 음원 없음, 난수 시드 고정). 필요: numpy, ffmpeg

    python3 Tools/audio/deep_sounds.py
"""
import os
import subprocess

import numpy as np

SR = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Audio/Deep")
rng = np.random.default_rng(20270101)


def band(x, lo, hi):
    """주파수 영역에서 부드럽게 자르는 대역 통과."""
    f = np.fft.rfftfreq(len(x), 1 / SR)
    g = 1 / (1 + (f / hi) ** 6)
    if lo > 0:
        g = g * (1 - 1 / (1 + (f / lo) ** 6))
    return np.fft.irfft(np.fft.rfft(x) * g, len(x))


def glide(points, n):
    """(시각 0~1, 주파수) 점을 매끈하게 잇는다."""
    t = np.linspace(0, 1, n)
    f = np.interp(t, [p[0] for p in points], [p[1] for p in points])
    k = np.hanning(n // 12 | 1)
    pad = len(k) // 2
    return np.convolve(np.pad(f, pad, mode="edge"), k / k.sum(), "valid")[:n]


def moan(sec, points, harmonics, growl):
    n = int(SR * sec)
    f = glide(points, n) * (1 + 0.006 * np.sin(2 * np.pi * 4.3 * np.arange(n) / SR))
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = sum(a * np.sin(ph * (i + 1) + 0.7 * i) for i, a in enumerate(harmonics))
    x *= 1 + growl * np.sin(2 * np.pi * 23 * np.arange(n) / SR)
    env = np.minimum(np.linspace(0, 1, n) / 0.18, 1) * np.minimum((1 - np.linspace(0, 1, n)) / 0.35, 1)
    return x * np.sin(env * np.pi / 2) ** 2


def echo(x, tail):
    """깊은 물의 긴 울림: 지수로 잦아드는 잡음과 겹친다."""
    n = int(SR * tail)
    ir = rng.standard_normal(n) * np.exp(-np.arange(n) / SR * 2.6)
    ir = band(ir, 40, 900)
    m = len(x) + n
    wet = np.fft.irfft(np.fft.rfft(x, m) * np.fft.rfft(ir, m), m)
    dry = np.pad(x, (0, n))
    return dry + 0.75 * wet / (np.std(wet) + 1e-9) * np.std(dry)


def save(name, x, peak):
    x = x / np.max(np.abs(x)) * peak
    fade = int(SR * 0.05)
    x[-fade:] *= np.linspace(1, 0, fade)
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name + ".ogg")
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(SR), "-ac", "1", "-i", "-",
                    "-fflags", "+bitexact", "-flags:a", "+bitexact", "-c:a", "libvorbis", "-q:a", "5", path],
                   input=x.astype(np.float32).tobytes(), check=True)
    print(name, "%.2fs" % (len(x) / SR), os.path.getsize(path))


# 울음: 낮게 깔린 신음 뒤에 높아졌다 내려오는 한 마디가 답한다.
song = np.zeros(int(SR * 6.6))
for at, part in ((0.0, moan(2.9, [(0, 95), (0.35, 128), (0.7, 118), (1, 72)], [1, 0.55, 0.30, 0.16, 0.10], 0.22)),
                 (3.0, moan(1.7, [(0, 210), (0.4, 330), (0.75, 395), (1, 300)], [1, 0.30, 0.12, 0.05], 0.04) * 0.55),
                 (4.5, moan(2.0, [(0, 165), (0.3, 140), (1, 62)], [1, 0.60, 0.34, 0.20, 0.10], 0.30) * 0.85)):
    i = int(at * SR)
    song[i:i + len(part)] += part[:len(song) - i]
save("whale_call", echo(song, 2.6), 0.85)

# 숨: 터져 나오는 바람과 물보라, 이어지는 짧은 들숨.
n = int(SR * 3.2)
t = np.arange(n) / SR
burst = np.where(t < 0.05, t / 0.05, np.exp(-(t - 0.05) * 2.9))
x = band(rng.standard_normal(n), 180, 2600) * burst + 0.5 * band(rng.standard_normal(n), 60, 260) * burst
drops = band(rng.standard_normal(n), 2500, 8000) * np.exp(-((t - 0.9) / 0.55) ** 2) * (0.4 + 0.6 * (rng.random(n) > 0.985))
breath = band(rng.standard_normal(n), 350, 1500) * np.exp(-((t - 1.75) / 0.28) ** 2)
save("whale_blow", x + 0.20 * drops + 0.22 * breath, 0.85)
