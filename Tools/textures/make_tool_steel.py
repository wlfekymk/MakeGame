#!/usr/bin/env python3
"""
tool_steel.png / tool_steel_n.png - 손에 드는 도구의 쇠. 숫돌에 간 자국, 거뭇한 때, 점점이 오른 녹.

    python3 Tools/textures/make_tool_steel.py

한 장이 0.25m를 덮고 세로로 이어진다. 오른쪽 띠는 갈린 날끝 자리다(handtools.py의 metal_uv와 약속).
"""

import hashlib
import os

import numpy as np
from PIL import Image

N = 1024
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Assets", "_Project", "Resources", "Textures")
rng = np.random.default_rng(8110)


def noise(su, sv, tilt=0.0):
    """이어지는 잡음. su, sv는 가로세로 결의 길이(픽셀)이고 tilt만큼 결을 기울인다. 평균 0, 표준편차 1."""
    f = np.fft.fftfreq(N)
    fv, fu = np.meshgrid(f, f, indexing="ij")
    a, b = fu * np.cos(tilt) + fv * np.sin(tilt), -fu * np.sin(tilt) + fv * np.cos(tilt)
    spec = np.fft.fft2(rng.normal(size=(N, N))) * np.exp(-2 * np.pi ** 2 * ((a * su) ** 2 + (b * sv) ** 2))
    out = np.fft.ifft2(spec).real
    return (out - out.mean()) / out.std()


def hammer(count):
    """망치로 두드린 얕은 자국. 가까운 두 중심까지의 거리 차로 만든 이어지는 세포 무늬(0~1)."""
    pts = rng.random((count, 2)) * N
    y, x = np.mgrid[0:N, 0:N].astype(np.float32)
    near = np.full((2, N, N), 1e9, np.float32)
    for py, px in pts:
        dy, dx = np.abs(y - py), np.abs(x - px)
        d = np.hypot(np.minimum(dy, N - dy), np.minimum(dx, N - dx))
        near[1] = np.minimum(near[1], np.maximum(d, near[0]))
        near[0] = np.minimum(near[0], d)
    return 1 - step(near[1] - near[0], 0, 80)


def step(x, lo, hi):
    """lo에서 hi까지 부드럽게 0 -> 1."""
    t = np.clip((x - lo) / (hi - lo), 0, 1)
    return t * t * (3 - 2 * t)


def save(name, rgb):
    """PNG로 쓰고, .meta가 없으면 steel의 설정에 새 GUID를 주어 만든다."""
    path = os.path.join(OUT, name + ".png")
    Image.fromarray((np.clip(rgb, 0, 1) * 255 + 0.5).astype(np.uint8)).save(path, optimize=True)
    if not os.path.exists(path + ".meta"):
        text = open(os.path.join(OUT, name.replace("tool_steel", "steel") + ".png.meta"), encoding="utf-8").read()
        old = text.split("guid: ", 1)[1][:32]
        guid = hashlib.md5(("LostSurvivor/texture/" + name).encode()).hexdigest()
        open(path + ".meta", "w", encoding="utf-8", newline="\n").write(text.replace(old, guid))


def main():
    """간 자국, 긁힘, 때, 녹을 겹쳐 색과 노멀을 만든다."""
    grind = 0.7 * noise(60, 0.8, 0.10) + 0.5 * noise(34, 0.7, -0.16)
    scratch = step(noise(46, 0.7, 0.55), 2.3, 3.0) + step(noise(70, 0.7, -0.75), 2.4, 3.1)
    dents = hammer(260)
    stain = step(noise(26, 20) + 0.45 * noise(6, 6), 0.5, 2.0)
    pits = step(noise(1.8, 1.8) + 1.3 * noise(40, 40), 3.3, 4.4)
    halo = step(0.6 * noise(9, 9) + 1.3 * noise(40, 40), 2.2, 3.8)

    base = 0.84 + 0.035 * grind + 0.035 * noise(90, 90) + 0.07 * scratch + 0.05 * (dents - 0.5)
    rgb = base[..., None] * np.array((1.0, 0.99, 0.975))
    for amount, color in ((0.40 * stain, (0.50, 0.47, 0.44)), (0.45 * halo, (0.52, 0.38, 0.27)), (0.60 * pits, (0.34, 0.21, 0.14))):
        rgb = rgb * (1 - amount[..., None]) + np.array(color) * amount[..., None]
    height = 0.10 * grind - 0.30 * scratch - 0.45 * pits + 1.6 * dents

    # 오른쪽 띠(u 0.86부터)는 숫돌로 세운 날끝이다. 밝고, 때와 녹이 없고, 잔 줄만 있다. 재질 색의 어두움을 거의 되돌린다
    strip = (np.arange(N) / N > 0.86)[None, :, None]
    edge = np.clip(0.95 + 0.04 * noise(24, 0.8, 0.25), 0, 1.0)[..., None] * np.array((1.0, 1.0, 1.0))
    rgb = np.where(strip, edge, rgb * 0.74)
    height = np.where(strip[..., 0], 0.12 * noise(24, 0.8, 0.25), height)
    save("tool_steel", rgb)

    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * 0.5
    dy = (np.roll(height, 1, 0) - np.roll(height, -1, 0)) * 0.5
    n = np.dstack((-dx, -dy, np.ones_like(dx)))
    save("tool_steel_n", n / np.linalg.norm(n, axis=2, keepdims=True) * 0.5 + 0.5)


if __name__ == "__main__":
    main()
