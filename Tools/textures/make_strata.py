"""절벽 옆면에 입히는 지층 무늬(strata.png, strata_n.png)를 만든다. 사방으로 이어지고 한 장이 6m다.

가로로 쌓인 지층마다 튀어나온 정도와 색이 다르고, 지층마다 세로 틈으로 갈라져 덩어리가 된다.
실행: python3 make_strata.py <출력 폴더>
"""
import sys

import numpy as np
from PIL import Image

SIZE, METERS = 2048, 6.0
rng = np.random.default_rng(41)


def noise(beta, low=1, high=SIZE, stretch=1.0):
    """이어지는 잡음. beta가 클수록 넓은 무늬이고, stretch가 크면 가로로 늘어진다. 평균 0, 표준편차 1."""
    f = np.fft.fftfreq(SIZE, 1.0 / SIZE)
    fx, fy = np.meshgrid(f, f)
    r = np.hypot(fx * stretch, fy)
    r[0, 0] = 1
    amp = np.where((r >= low) & (r <= high), r ** (-beta), 0)
    amp[0, 0] = 0
    out = np.fft.ifft2(amp * np.exp(2j * np.pi * rng.random((SIZE, SIZE)))).real
    return (out - out.mean()) / out.std()


def smooth(a, b, x):
    """a에서 0, b에서 1인 매끈한 계단."""
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def spectrum_blur(h, radius):
    """이어지는 흐림."""
    f = np.fft.fftfreq(SIZE)
    fx, fy = np.meshgrid(f, f)
    return np.fft.ifft2(np.fft.fft2(h) * np.exp(-2 * (np.pi * radius) ** 2 * (fx ** 2 + fy ** 2))).real


def layers(thick_low, thick_high, warp, blocky):
    """두께가 제각각인 지층을 쌓는다. 지층마다, 또 지층 안의 덩어리마다 튀어나온 정도가 다르다."""
    yy, xx = np.meshgrid(np.arange(SIZE), np.arange(SIZE), indexing='ij')
    y = (yy + warp) % SIZE
    cuts = [0.0]
    while cuts[-1] < SIZE:
        cuts.append(cuts[-1] + np.exp(rng.uniform(np.log(thick_low), np.log(thick_high))) * SIZE / METERS)
    cuts = np.array(cuts) * SIZE / cuts[-1]
    index = np.clip(np.searchsorted(cuts, y, side='right') - 1, 0, len(cuts) - 2)
    out, tone = np.zeros((2, SIZE, SIZE))
    shift = noise(1.2, 2, 200) * 16
    for i in range(len(cuts) - 1):
        inside = index == i
        blocks = max(3, int(SIZE / ((cuts[i + 1] - cuts[i]) * rng.uniform(1.8, 4.5) + 60)))
        joints = np.sort((np.arange(blocks) + rng.uniform(-0.42, 0.42, blocks)) * SIZE / blocks)
        x = (xx[inside] + shift[inside] + (y[inside] - cuts[i]) * rng.uniform(-0.5, 0.5)) % SIZE
        k = np.searchsorted(joints, x) % blocks
        level = rng.uniform(-1, 1)
        out[inside] = level + blocky * rng.uniform(-1, 1, blocks)[k]
        tone[inside] = rng.uniform(-1, 1) + 0.3 * rng.uniform(-1, 1, blocks)[k]
    return out, tone


def main(folder):
    """색과 노멀 그림을 만들어 폴더에 쓴다."""
    bend = noise(1.8, 1, 16, 0.6) * 15
    rough = noise(1.05, 12, 500, 0.6) * 5
    big, tone = layers(0.20, 0.75, bend + rough, 0.55)
    mid, tone2 = layers(0.06, 0.25, bend * 1.1 + rough * 0.9, 0.45)
    fine, _ = layers(0.015, 0.05, bend + rough * 0.6, 0.5)
    # 지층 모서리를 닳게 한다. 자리마다 닳은 정도가 달라 선이 끊겼다 이어진다.
    wear = smooth(-1.2, 1.2, noise(1.4, 3, 60))
    big = spectrum_blur(big, 2) * (1 - wear) + spectrum_blur(big, 9) * wear
    mid = spectrum_blur(mid, 1.5) * (1 - wear) + spectrum_blur(mid, 6) * wear
    faded = smooth(-0.8, 0.9, noise(1.5, 2, 30, 0.6))
    grain = noise(0.75, 30, SIZE)
    lumps = noise(1.5, 4, 160, 0.7)
    h = big * 13 + mid * 9.0 * (0.35 + 0.65 * faded) + fine * 3.4 * faded + lumps * 4.0 + grain * 0.9

    # 튀어나온 데는 밝고 파인 데는 어둡게. 위에서 빛을 받는 턱은 조금 더 밝다.
    hollow = 0.45 * np.tanh((h - spectrum_blur(h, 5)) / 5) + 0.7 * np.tanh((h - spectrum_blur(h, 26)) / 13)
    ledge = np.tanh((h - np.roll(h, 5, 0)) / 7)
    light = 0.735 + 0.045 * tone + 0.05 * tone2 + 0.026 * grain + 0.03 * noise(1.6, 1, 14) + 0.30 * np.minimum(hollow, 0.35) + 0.05 * ledge
    rusty = np.clip(0.5 + 0.3 * tone + 0.16 * noise(1.5, 2, 40, 0.35), 0, 1)[..., None]
    color = light[..., None] * (np.array([0.985, 0.995, 1.0]) * (1 - rusty) + np.array([1.055, 0.985, 0.90]) * rusty)
    Image.fromarray((np.clip(color, 0.05, 1) * 255).astype(np.uint8)).save(folder + '/strata.png')

    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.17
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.17
    n = np.dstack([-gx, gy, np.ones_like(h)])   # 그림은 위에서 아래로, 노멀은 위쪽이 +y
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)).save(folder + '/strata_n.png')


main(sys.argv[1])
