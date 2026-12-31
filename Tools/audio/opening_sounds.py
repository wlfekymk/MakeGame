#!/usr/bin/env python3
"""불시착 오프닝 효과음을 합성한다(외부 음원 없음, 난수 시드 고정). 필요: numpy, scipy, ffmpeg

    python3 Tools/audio/opening_sounds.py
"""
import os
import subprocess

import numpy as np
from scipy.signal import butter, sosfilt

SR = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Audio/Opening")
rng = np.random.default_rng(20261231)


def t_(sec):
    return np.arange(int(SR * sec)) / SR


def noise(sec):
    return rng.standard_normal(int(SR * sec))


def band(x, lo, hi, order=2):
    if lo <= 0:
        return sosfilt(butter(order, hi, "low", fs=SR, output="sos"), x)
    return sosfilt(butter(order, [lo, hi], "band", fs=SR, output="sos"), x)


def unit(x):
    return x / (np.std(x) + 1e-9)


def tone(freq):
    """시간에 따라 변하는 주파수 배열을 사인파로."""
    return np.sin(2 * np.pi * np.cumsum(freq) / SR)


def loopable(x, fade=0.5):
    n = int(SR * fade)
    k = np.linspace(0, 1, n)
    head = x[:n] * np.sqrt(k) + x[-n:] * np.sqrt(1 - k)
    return np.concatenate([head, x[n:-n]])


def save(name, x, peak=0.89):
    x = np.tanh(x / (np.max(np.abs(x)) + 1e-9) * 1.4)
    x = x / np.max(np.abs(x)) * peak
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name + ".ogg")
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ar", str(SR), "-ac", "1", "-i", "-",
                    "-fflags", "+bitexact", "-flags:a", "+bitexact", "-c:a", "libvorbis", "-q:a", "5", path],
                   input=x.astype(np.float32).tobytes(), check=True)
    print(name, "%.2fs" % (len(x) / SR), os.path.getsize(path))


# 순항하는 제트 엔진(이어 붙는 반복음)
t = t_(8.5)
jet = unit(band(noise(8.5), 40, 260)) * 0.9 + unit(band(noise(8.5), 300, 1800)) * 0.35
jet += unit(band(noise(8.5), 2200, 6000)) * 0.08 + tone(np.full(len(t), 96.0)) * 0.35 + tone(np.full(len(t), 1240.0)) * 0.03
save("jet_loop", loopable(jet), 0.6)

# 엔진 폭발
t = t_(3.6)
boom = unit(band(noise(3.6), 0, 120)) * np.exp(-t * 1.9) * 1.5 + tone(70 * np.exp(-t * 2.2) + 26) * np.exp(-t * 2.4) * 2.4
boom += unit(band(noise(3.6), 200, 5000)) * np.exp(-t * 9) * 1.3 + unit(band(noise(3.6), 120, 900)) * np.exp(-t * 1.6) * 0.45
save("explosion", boom * np.minimum(1, t / 0.002))

# 추락: 바람이 거세지고 엔진 음이 오르내리며 경고음이 울린다. 폭발(3.6초)부터 착수(11.8초) 직후까지 8.4초
t = t_(8.4)
k = t / t[-1]
dive = unit(band(noise(8.4), 60, 420)) * (0.5 + 0.7 * k) + unit(band(noise(8.4), 700, 3600)) * (0.10 + 0.55 * k ** 1.6)
whine = 520 + 380 * k ** 1.4 + 60 * np.sin(2 * np.pi * 0.55 * t)
dive += (tone(whine) * 0.20 + tone(whine * 1.503) * 0.10) * (0.35 + 0.65 * k)
flutter = 0.5 + 0.5 * np.sign(np.sin(2 * np.pi * (11 + 6 * k) * t))
dive += unit(band(noise(8.4), 90, 700)) * flutter * 0.35
beep = ((t % 0.62) < 0.34) * (t > 0.8)
beep = np.convolve(beep, np.ones(300) / 300, "same")
dive += beep * (np.sign(tone(np.full(len(t), 780.0))) * 0.10 + tone(np.full(len(t), 1040.0)) * 0.14)
save("dive", dive * np.minimum(1, t / 0.5) * np.minimum(1, (t[-1] - t) / 0.06), 0.8)

# 물에 부딪침
t = t_(3.0)
sp = unit(band(noise(3), 0, 160)) * np.exp(-t * 3.2) * 1.5 + tone(58 * np.exp(-t * 3) + 30) * np.exp(-t * 3.4) * 1.8
sp += unit(band(noise(3), 500, 7000)) * np.exp(-t * 1.7) * 0.75 * np.minimum(1, t / 0.03)
save("splash", sp)

# 물을 가르며 미끄러짐: 착수부터 해변까지 3.7초
t = t_(3.7)
gust = 0.75 + 0.25 * np.abs(np.sin(2 * np.pi * 1.7 * t))
sl = unit(band(noise(3.7), 250, 5200)) * gust * 0.7 + unit(band(noise(3.7), 40, 220)) * 0.8
groan = 150 + 50 * np.sin(2 * np.pi * 0.8 * t) + 25 * np.sin(2 * np.pi * 3.1 * t)
sl += np.tanh(tone(groan) * 3 + tone(groan * 2.71) * 2) * (t / t[-1]) ** 2 * 0.55
save("slide", sl * np.minimum(1, t / 0.15) * np.minimum(1, (t[-1] - t) / 0.03), 0.85)

# 해변 충돌: 큰 타격, 찢어지는 금속, 흩어지는 파편
t = t_(3.4)
cr = tone(82 * np.exp(-t * 4) + 28) * np.exp(-t * 3) * 2.6 + unit(band(noise(3.4), 0, 300)) * np.exp(-t * 3.6) * 1.6
cr += unit(band(noise(3.4), 800, 9000)) * np.exp(-t * 7) * 1.1
for _ in range(26):
    at = rng.uniform(0.02, 1.7)
    f = rng.uniform(320, 3400)
    d = np.clip(t - at, 0, None)
    cr += (t >= at) * np.sin(2 * np.pi * f * d) * np.exp(-d * rng.uniform(9, 26)) * rng.uniform(0.10, 0.42)
save("crash", cr)

# 귀울림과 심장 박동: 충돌 직후부터 눈을 뜰 때까지
t = t_(7.5)
ring = (tone(np.full(len(t), 3150.0)) * 0.16 + tone(np.full(len(t), 3157.0)) * 0.10) * np.exp(-t * 0.55)
heart = np.zeros(len(t))
for i in range(7):
    for off, amp in ((0.0, 1.0), (0.24, 0.65)):
        d = np.clip(t - (0.5 + i * 0.98 + off), 0, None)
        heart += (d > 0) * np.sin(2 * np.pi * (52 * d - 14 * d ** 2)) * np.exp(-d * 17) * amp * (1 - i / 8)
low = unit(band(noise(7.5), 0, 110)) * 0.06
save("ringing", (ring + heart * 0.8 + low) * np.minimum(1, t / 0.05) * np.minimum(1, (t[-1] - t) / 1.2), 0.7)

# 태풍 바람(이어 붙는 반복음): 낮게 울리는 바람 위로 기체 틈새의 휘파람이 오르내린다. 주기는 모두 8초의 약수
t = t_(8.5)
w = 2 * np.pi / 8.0
swell = 0.72 + 0.20 * np.sin(w * 2 * t) + 0.12 * np.sin(w * 5 * t + 1.1)
gale = unit(band(noise(8.5), 35, 240)) * swell + unit(band(noise(8.5), 260, 1500)) * swell ** 2 * 0.55
for centre, depth, amp, n in ((620, 170, 0.30, 3), (980, 260, 0.18, 4)):
    howl = tone(centre + depth * np.sin(w * n * t + centre))
    gale += howl * band(noise(8.5), 0, 9) / 0.012 * 0.35 * amp * swell ** 3
gale += unit(band(noise(8.5), 3000, 9000)) * 0.12 * swell
save("gale_loop", loopable(gale), 0.75)
