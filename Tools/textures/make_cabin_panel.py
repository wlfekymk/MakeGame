#!/usr/bin/env python3
"""
여객기 객실의 벽판, 짐칸, 머리받침 덮개에 쓰는 바랜 플라스틱 그림(cabin_panel, 512 x 512, 한 장이 1.5m).

    python3 Tools/textures/make_cabin_panel.py

때는 작고 옅게만 둔다. 구름 같은 큰 얼룩이나 노멀맵을 쓰면 객실이 대리석처럼 보인다(0.8.00에서 나온 문제).
사방이 이어지고, 난수 씨앗이 고정이라 다시 구우면 같은 그림이 나온다.
"""
import os

import numpy as np
from PIL import Image

N = 512
OUT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "../../Assets/_Project/Resources/Textures/cabin_panel.png"))
rng = np.random.default_rng(4126)


def soft(radius):
    """사방이 이어지는 흐린 잡음(평균 0, 표준편차 1). radius = 얼룩의 픽셀 크기."""
    f = np.hypot(np.fft.fftfreq(N)[:, None], np.fft.fftfreq(N)[None])
    n = np.fft.ifft2(np.fft.fft2(rng.normal(size=(N, N))) * np.exp(-(f * radius * 3) ** 2)).real
    return (n - n.mean()) / n.std()


tone = 0.965 + 0.006 * soft(1.0) + 0.007 * soft(9.0)
yy, xx = np.mgrid[0:N, 0:N]
for _ in range(60):                                          # 작은 손때와 긁힌 자국(길이 1~5cm)
    x, y, turn = rng.random() * N, rng.random() * N, rng.random() * np.pi
    dx, dy = (xx - x + N / 2) % N - N / 2, (yy - y + N / 2) % N - N / 2
    u, v = dx * np.cos(turn) + dy * np.sin(turn), dy * np.cos(turn) - dx * np.sin(turn)
    tone -= rng.uniform(0.02, 0.07) * np.exp(-(u / rng.uniform(3, 9)) ** 2 - (v / rng.uniform(0.6, 1.6)) ** 2)
grime = np.clip(soft(5.0) - 1.6, 0, 1)
rgb = np.stack([tone - grime * k for k in (0.035, 0.045, 0.060)], -1)
Image.fromarray((np.clip(rgb, 0, 1) * 255 + 0.5).astype(np.uint8)).save(OUT)
print("OK", OUT, "밝기", round(float(rgb.min()), 2), round(float(rgb.max()), 2))
