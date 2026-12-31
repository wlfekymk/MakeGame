#!/usr/bin/env python3
"""
normal_set - 표면 요철(노멀맵) 일괄 생성 + 나무/돌/지면 알베도 재생성.

    python3 Tools/textures/normal_set.py

산출물 (Assets/_Project/Resources/Textures/):
  <이름>_n.png  재질 12종의 노멀맵. StructureVisualBuilder.CreateColorMaterial이 같은 이름으로 찾아 붙인다.
  ground.png    지면 곱셈 알베도(RGB) + 넓은 얼룩(A). MGTerrain 전용.
  ground_n.png  지면 노멀맵.
  wood.png, stone.png  256px 줄무늬/테라초였던 것을 512px 나뭇결/풍화석으로 교체(평균 밝기는 유지).

전부 무이음이고 시드 고정이라 다시 돌려도 같은 파일이 나온다.
노멀맵 규약: OpenGL(+Y 위). PNG의 0행이 V=1이므로 행 방향 기울기의 부호를 뒤집는다.
"""

import os
import uuid

import numpy as np
from PIL import Image

from surface_set import periodic_value_noise as pvn

SIZE = 512
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "_Project", "Resources", "Textures"))


def blur(a, n):
    """래핑 이항 블러 n회(가장자리가 이어진다)."""
    for _ in range(n):
        a = (np.roll(a, 1, 0) + 2 * a + np.roll(a, -1, 0)) / 4
        a = (np.roll(a, 1, 1) + 2 * a + np.roll(a, -1, 1)) / 4
    return a


def norm01(a):
    """0~1로 펼친다."""
    return (a - a.min()) / (a.max() - a.min())


def write_meta(path, normal):
    """메타가 없을 때만 만든다. guid는 파일 이름에서 정해져 다시 만들어도 같다."""
    meta = path + ".meta"
    if os.path.exists(meta):
        return
    with open(os.path.join(OUT, "bear_normal.png.meta"), encoding="utf-8") as f:
        text = f.read()
    guid = uuid.uuid5(uuid.NAMESPACE_URL, "makegame/" + os.path.basename(path)).hex
    text = text.replace("e53ab0b491bf49b0b09243b44cafd4bb", guid)
    if not normal:
        text = text.replace("sRGBTexture: 0", "sRGBTexture: 1").replace("textureType: 1", "textureType: 0")
    with open(meta, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def save_normal(name, height, slope):
    """높이맵을 노멀맵으로 저장한다. slope = 기울기 RMS 목표값(재질별 요철 세기)."""
    du = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / 2
    dv = -(np.roll(height, -1, 0) - np.roll(height, 1, 0)) / 2
    k = slope / np.sqrt((du ** 2 + dv ** 2).mean())
    # 극단 기울기는 부드럽게 눌러 반짝이는 점(스페큘러 앨리어싱)을 막는다.
    x, y = np.tanh(-du * k / 1.2) * 1.2, np.tanh(-dv * k / 1.2) * 1.2
    n = np.stack([x, y, np.ones_like(x)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    path = os.path.join(OUT, name + "_n.png")
    Image.fromarray(np.round((n * 0.5 + 0.5) * 255).astype(np.uint8), "RGB").save(path)
    write_meta(path, True)


def lum(name):
    """기존 알베도의 밝기를 높이로 읽는다."""
    return np.asarray(Image.open(os.path.join(OUT, name + ".png")).convert("L")) / 255.0


def stretch(noise, factor):
    """세로로 factor배 늘인 결(무이음 유지: 행을 정수 비율로 솎아 되풀이 보간)."""
    rows = noise[::factor]
    idx = np.arange(SIZE) / factor
    i0 = np.floor(idx).astype(int) % len(rows)
    f = (idx - np.floor(idx))[:, None]
    f = f * f * (3 - 2 * f)
    return rows[i0] * (1 - f) + rows[(i0 + 1) % len(rows)] * f


def make_wood():
    """세로 나뭇결: 구불거리는 나이테 띠 + 가는 섬유. 반환값은 높이."""
    warp = stretch(pvn(SIZE, 4, 21001, 3), 8)
    x = np.arange(SIZE)[None, :] / SIZE
    rings = 0.5 + 0.5 * np.sin(2 * np.pi * (x * 9 + (warp - 0.5) * 1.3))
    fibre = stretch(pvn(SIZE, 64, 21007, 2, 0.7), 16)
    blotch = stretch(pvn(SIZE, 4, 21013, 3), 2)
    h = 0.32 * rings ** 0.7 + 0.53 * fibre + 0.15 * blotch
    v = 0.714 + (h - h.mean()) * 0.42
    save_rgb("wood", np.stack([v * 1.03, v, v * 0.95], -1))
    return 0.35 * rings + 0.65 * fibre


def make_stone():
    """풍화석: 큰 얼룩 + 거친 알갱이 + 능선형 균열. 반환값은 높이."""
    base = pvn(SIZE, 5, 22001, 6, 0.6)
    ridge = 1 - np.abs(pvn(SIZE, 7, 22007, 5, 0.55) * 2 - 1)
    crack = np.clip((ridge - 0.955) / 0.045, 0, 1)
    grain = pvn(SIZE, 96, 22013, 2, 0.7)
    v = 0.690 + (base - base.mean()) * 0.42 + (grain - 0.5) * 0.13 - crack * 0.16
    v += 0.666 - v.mean()
    save_rgb("stone", np.stack([v * 1.01, v, v * 0.985], -1))
    return base * 1.0 + grain * 0.10 - crack * 0.14


def set_contrast(name, target):
    """알베도의 평균 밝기는 그대로 두고 명암 폭(표준편차)만 목표값에 맞춘다. 다시 돌려도 결과가 거의 같다."""
    path = os.path.join(OUT, name + ".png")
    a = np.asarray(Image.open(path).convert("RGB")) / 255.0
    mean = a.mean((0, 1))
    k = target / a.mean(2).std()
    if abs(k - 1) < 0.03:
        return
    save_rgb(name, mean + (a - mean) * k)


def set_mean(name, target):
    """알베도의 평균 밝기만 목표값으로 옮긴다(명암 폭 유지). 다시 돌려도 결과가 같다."""
    a = np.asarray(Image.open(os.path.join(OUT, name + ".png")).convert("RGB")) / 255.0
    if abs(a.mean() - target) > 0.004:
        save_rgb(name, a + (target - a.mean()))


def make_ground():
    """지면: 풀 뭉치와 흙이 섞인 잔무늬(RGB, 평균 약 0.82) + 넓은 얼룩(A, 0~1)."""
    clump = pvn(SIZE, 14, 23001, 5, 0.62)
    fine = pvn(SIZE, 90, 23007, 2, 0.8)
    soil = np.clip((pvn(SIZE, 9, 23013, 5, 0.6) - 0.56) / 0.12, 0, 1)
    v = 0.82 + (clump - clump.mean()) * 0.55 + (fine - 0.5) * 0.22
    rgb = np.stack([v * 0.97, v * 1.02, v * 0.88], -1)
    dirt = np.stack([v * 0.98, v * 0.86, v * 0.72], -1)
    rgb = rgb + (dirt - rgb) * (soil * 0.55)[..., None]
    rgb *= np.array([0.80, 0.83, 0.72]) / rgb.mean((0, 1))
    macro = norm01(pvn(SIZE, 4, 23019, 5, 0.5))
    rgba = np.concatenate([rgb, macro[..., None]], -1)
    path = os.path.join(OUT, "ground.png")
    Image.fromarray(np.round(np.clip(rgba, 0, 1) * 255).astype(np.uint8), "RGBA").save(path)
    write_meta(path, False)
    return clump + fine * 0.22 - soil * 0.12


def save_rgb(name, arr):
    """[0,1] RGB 저장."""
    Image.fromarray(np.round(np.clip(arr, 0, 1) * 255).astype(np.uint8), "RGB").save(os.path.join(OUT, name + ".png"))


def main():
    """전 재질을 만든다."""
    save_normal("wood", make_wood(), 0.20)
    save_normal("stone", blur(make_stone(), 1), 0.30)
    save_normal("ground", blur(make_ground(), 1), 0.32)
    # 바위와 나무는 명암을 또렷하게(평균 유지).
    for name, target in (("rock", 0.115), ("bark", 0.115), ("driftwood", 0.085), ("wood", 0.095), ("stone", 0.085)):
        set_contrast(name, target)
    # 바위는 곱셈 무늬인데 평균이 0.51이라 재질색을 4분의 1로 눌러 낮에도 검었다.
    set_mean("rock", 0.765)
    save_normal("noise", pvn(SIZE, 12, 24001, 5, 0.6), 0.10)
    save_normal("leaf", blur(lum("leaf"), 1) + stretch(pvn(SIZE, 48, 24007, 2), 4) * 0.05, 0.16)
    save_normal("sand", blur(lum("sand"), 1), 0.14)
    save_normal("rock", blur(lum("rock"), 2), 0.36)
    save_normal("metal", blur(lum("metal"), 2) + pvn(SIZE, 6, 24013, 2) * 0.35, 0.05)
    save_normal("bark", blur(lum("bark"), 2), 0.42)
    save_normal("bamboo", blur(lum("bamboo"), 2), 0.18)
    save_normal("driftwood", blur(lum("driftwood"), 2), 0.28)
    save_normal("frond", blur(lum("frond"), 1), 0.28)
    save_normal("thatch", blur(lum("thatch"), 2), 0.36)


if __name__ == "__main__":
    main()
