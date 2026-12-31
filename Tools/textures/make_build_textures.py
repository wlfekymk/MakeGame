#!/usr/bin/env python3
"""건축 재질용 텍스처(밧줄, 강철, 대리석)와 노멀맵을 만든다.

가장자리가 이어지는(Repeat) 512x512 그림이다. 색은 머티리얼 색이 곱해지므로 밝은 무채색에 가깝게 둔다.
사용법: python3 Tools/textures/make_build_textures.py   (필요: numpy, pillow)
"""
import hashlib
import os

import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets/_Project/Resources/Textures")
N = 512
rng = np.random.default_rng(20261231)
V, U = np.meshgrid(np.arange(N) / N, np.arange(N) / N, indexing="ij")


def noise(fx, fy, octaves=4):
    """이어지는 노이즈(0~1). 주파수 공간에서 만들어 가장자리가 저절로 맞는다."""
    out = np.zeros((N, N))
    ky = np.fft.fftfreq(N) * N
    kx = np.fft.fftfreq(N) * N
    for o in range(octaves):
        s = 2 ** o
        g = np.exp(-((kx[None, :] / (fx * s)) ** 2 + (ky[:, None] / (fy * s)) ** 2))
        x = np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * g).real
        out += (x - x.mean()) / x.std() / s
    return np.clip(out / 5 + 0.5, 0, 1)


def save(name, rgb, height, strength):
    """알베도와 노멀맵을 저장하고, 기존 금속 텍스처의 임포트 설정으로 .meta를 만든다."""
    Image.fromarray((np.clip(rgb, 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, name + ".png"))
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) * strength
    dy = (np.roll(height, 1, 0) - np.roll(height, -1, 0)) * strength  # 위쪽이 +Y
    n = np.stack([-dx, -dy, np.ones_like(dx)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)).save(os.path.join(OUT, name + "_n.png"))
    for src, dst in (("metal", name), ("metal_n", name + "_n")):
        meta = os.path.join(OUT, dst + ".png.meta")
        if os.path.exists(meta):
            continue
        text = open(os.path.join(OUT, src + ".png.meta"), encoding="utf-8").read()
        old = text.split("guid: ", 1)[1][:32]
        text = text.replace(old, hashlib.md5(("LostSurvivor/tex/" + dst).encode()).hexdigest())
        open(meta, "w", encoding="utf-8", newline="\n").write(text)


def rope():
    """나란히 감은 노끈 세 줄. u 방향으로 꼬임이 네 번 반복된다."""
    c = (V * 3) % 1.0
    prof = np.sqrt(np.clip(1 - (2 * c - 1) ** 2, 0, 1))
    twist = (U * 8 + (c - 0.5) * 1.1 + np.floor(V * 3) * 0.37) % 1.0
    strand = np.sqrt(np.clip(1 - (2 * twist - 1) ** 2, 0, 1))
    fibre = noise(60, 60, 2)
    h = prof * (0.55 + 0.45 * strand) + fibre * 0.05
    tone = 0.28 + 0.62 * prof ** 0.6 * (0.45 + 0.55 * strand) + (fibre - 0.5) * 0.28
    rgb = np.stack([tone, tone * 0.96, tone * 0.88], -1)
    save("rope", rgb, h, 9)


def steel():
    """세로로 옅은 결이 난 강판. 넓은 얼룩과 옅은 때가 있어 새 쇠처럼 보이지 않는다."""
    brush = noise(150, 5, 2)
    blot = noise(2.5, 2.5, 5)
    grime = np.clip(noise(5, 3, 5) - 0.58, 0, 1) * 1.1
    tone = 0.93 + (brush - 0.5) * 0.025 + (blot - 0.5) * 0.12 - grime * 0.22
    rgb = np.stack([tone, tone, tone * 1.01], -1)
    height = brush * 0.03 + blot * 0.5
    save("steel", rgb, height, 0.8)

    # 건축용 강판: 면마다 한 장씩 붙으므로 테두리에 눌린 이음선을 넣어 널판이 아니라 철판으로 읽히게 한다.
    edge = np.minimum(np.minimum(U, 1 - U) / 0.045, np.minimum(V, 1 - V) / 0.018)
    groove = np.exp(-((edge - 1.0) / 0.22) ** 2)
    save("steel_plate", rgb * (1 - groove * 0.5)[..., None], height - groove * 1.6, 0.8)


def marble():
    """흰 바탕에 굵기가 다른 회색 결. 높낮이는 거의 없다(갈아 낸 돌)."""
    warp, warp2 = noise(1.6, 1.6, 5) - 0.5, noise(2, 2, 5) - 0.5
    a = np.abs(np.sin(np.pi * (U + V + warp * 0.95)))
    b = np.abs(np.sin(np.pi * (2 * U - V + warp2 * 0.9)))
    mask = np.clip(noise(2, 2, 2) * 2.0 - 0.6, 0, 1)
    vein = (np.exp(-a * 16) * 0.40 + np.exp(-a * 4) * 0.16) * (0.25 + 0.75 * mask) + np.exp(-b * 22) * 0.16 * (1 - mask)
    tone = 0.98 - vein - (noise(3, 3, 4) - 0.5) * 0.10
    save("marble", np.stack([tone, tone * 0.997, tone * 0.995 + vein * 0.03], -1), noise(6, 6, 2) * 0.3, 1.0)


if __name__ == "__main__":
    rope()
    steel()
    marble()
