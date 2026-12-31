"""바위 윗면과 바위땅에 위에서 입히는 무늬(rocktop.png, rocktop_n.png)를 만든다. 사방으로 이어지고 한 장이 4m다.

비바람에 닳은 바위 겉면이다. 넓은 굴곡, 오목하게 팬 자리, 잔구멍, 드문 금, 마른 이끼 얼룩으로 이루어지고
줄이 그물처럼 이어지지 않는다. 밝기 평균은 옛 바위 그림(rock.png)과 같게 맞춰 재질 색을 다시 고르지 않아도 된다.
실행: python3 make_rocktop.py <출력 폴더>
"""
import sys

import numpy as np
from PIL import Image

SIZE = 2048
MEAN = 0.768   # sRGB 밝기 평균
rng = np.random.default_rng(77)


def noise(beta, low=1, high=SIZE):
    """이어지는 잡음. beta가 클수록 넓은 무늬다. 평균 0, 표준편차 1."""
    f = np.fft.fftfreq(SIZE, 1.0 / SIZE)
    fx, fy = np.meshgrid(f, f)
    r = np.hypot(fx, fy)
    r[0, 0] = 1
    amp = np.where((r >= low) & (r <= high), r ** (-beta), 0)
    amp[0, 0] = 0
    out = np.fft.ifft2(amp * np.exp(2j * np.pi * rng.random((SIZE, SIZE)))).real
    return (out - out.mean()) / out.std()


def smooth(a, b, x):
    """a에서 0, b에서 1인 매끈한 계단."""
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def blur(h, radius):
    """이어지는 흐림."""
    f = np.fft.fftfreq(SIZE)
    fx, fy = np.meshgrid(f, f)
    return np.fft.ifft2(np.fft.fft2(h) * np.exp(-2 * (np.pi * radius) ** 2 * (fx ** 2 + fy ** 2))).real


def cracks(low, width):
    """잡음이 0을 지나는 자리를 따라가는 가는 금. 자리마다 굵기가 달라 군데군데 끊긴다."""
    field = noise(2.7, low, 400)
    gx, gy = np.roll(field, -1, 1) - field, np.roll(field, -1, 0) - field
    away = np.abs(field) / (np.hypot(gx, gy) + 1e-3)   # 금에서 떨어진 거리(픽셀)
    open_here = smooth(0.35, 1.3, noise(1.8, 1, 10))
    return np.exp(-(away / width) ** 2) * open_here


def pits(count, small, large):
    """빗물이 판 오목한 구멍들의 깊이."""
    out = np.zeros((SIZE, SIZE))
    for _ in range(count):
        r = np.exp(rng.uniform(np.log(small), np.log(large)))
        cy, cx = rng.integers(0, SIZE, 2)
        n = int(r * 2.2)
        yy, xx = np.mgrid[-n:n + 1, -n:n + 1]
        angle, squash = rng.uniform(0, np.pi), rng.uniform(0.55, 1)
        u = xx * np.cos(angle) + yy * np.sin(angle)
        v = (-xx * np.sin(angle) + yy * np.cos(angle)) / squash
        bowl = np.exp(-((u * u + v * v) / (r * r)) ** 1.6) * min(1.0, r / 14)
        iy, ix = np.ix_((cy + np.arange(-n, n + 1)) % SIZE, (cx + np.arange(-n, n + 1)) % SIZE)
        out[iy, ix] = np.maximum(out[iy, ix], bowl)
    return out


def main(folder):
    """색과 노멀 그림을 만들어 폴더에 쓴다."""
    broad = noise(1.9, 2, 60)
    lumps = noise(1.55, 6, 260)
    grain = noise(0.85, 40, SIZE)
    # 비스듬히 떨어져 나간 얇은 켜. 문턱을 넘은 곳이 한 단 높다.
    flake = smooth(-0.10, 0.10, noise(1.7, 3, 420)) + 0.7 * smooth(-0.08, 0.08, noise(1.7, 5, 500) - 0.7)
    holes = pits(2600, 3, 26)
    split = np.maximum(cracks(2, 3.2), 0.6 * cracks(5, 1.8))
    h = broad * 7 + lumps * 5 + flake * 6 + grain * 1.1 - holes * 9 - split * 11

    hollow = 0.5 * np.tanh((h - blur(h, 5)) / 5) + 0.7 * np.tanh((h - blur(h, 30)) / 14)
    lichen = smooth(0.75, 1.5, noise(1.25, 5, 700)) * smooth(-0.3, 1.0, noise(1.8, 1, 9))
    light = 0.03 * noise(1.7, 1, 12) + 0.035 * lumps + 0.032 * grain + 0.26 * np.minimum(hollow, 0.35) - 0.10 * split
    light = light - light.mean() + MEAN + 0.07 * lichen
    warm = np.clip(0.5 + 0.22 * noise(1.5, 1, 40), 0, 1)[..., None]
    tint = np.array([0.975, 0.995, 1.01]) * (1 - warm) + np.array([1.045, 0.99, 0.925]) * warm
    tint = tint * (1 - 0.5 * lichen[..., None]) + np.array([1.0, 1.02, 0.90]) * 0.5 * lichen[..., None]
    Image.fromarray((np.clip(light[..., None] * tint, 0.05, 1) * 255).astype(np.uint8)).save(folder + '/rocktop.png')

    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.17
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.17
    n = np.dstack([-gx, gy, np.ones_like(h)])   # 그림은 위에서 아래로, 노멀은 위쪽이 +y
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)).save(folder + '/rocktop_n.png')


main(sys.argv[1])
