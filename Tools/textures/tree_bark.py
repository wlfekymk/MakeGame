#!/usr/bin/env python3
"""활엽수 껍질(tree_bark), 야자 줄기(palm_bark), 바나나 헛줄기(banana_bark) 텍스처를 만든다. 외부 그림을 쓰지 않는다.

실행: python3 Tools/textures/tree_bark.py   (필요: numpy, pillow)
색을 텍스처가 직접 갖는다(재질 색은 흰색). 무이음이고 시드가 고정이라 다시 돌리면 같은 그림이 나온다.
tree_bark는 가로 0.9m x 세로 1.8m, palm_bark는 세로 1.1m를 덮는다(재질의 타일이 1 x 0.5).
banana_bark는 줄기 한 바퀴와 전체 높이를 한 장에 담는다. 맨 아래 DRY만큼은 늘어진 마른 잎집용이다(fruit_plants.py와 함께 쓴다).
"""
import os

import numpy as np
from PIL import Image

import normal_set as N
from normal_set import OUT, blur, norm01, pvn, save_normal, write_meta

S = N.SIZE


def bend(a, dx, dy):
    """그림을 (dx, dy)칸만큼 밀어 읽는다(가장자리가 이어진다). 곧은 결을 구불거리게 한다."""
    y, x = np.mgrid[:S, :S]
    x = x + dx * S; y = y + dy * S
    x0, y0 = np.floor(x).astype(int), np.floor(y).astype(int); fx, fy = x - x0, y - y0
    g = lambda j, i: a[j % S, i % S]
    return (g(y0, x0) * (1 - fx) + g(y0, x0 + 1) * fx) * (1 - fy) + (g(y0 + 1, x0) * (1 - fx) + g(y0 + 1, x0 + 1) * fx) * fy


def grid(nx, ny, seed):
    """가로 nx칸, 세로 ny칸의 무이음 값 노이즈(0~1). ny가 작을수록 세로로 긴 결이 된다."""
    r = np.random.default_rng(seed).random((ny, nx))
    def axis(n):
        t = np.arange(S) / S * n; i = np.floor(t).astype(int); f = t - i
        return i % n, (i + 1) % n, f * f * (3 - 2 * f)
    x0, x1, fx = axis(nx); y0, y1, fy = axis(ny); fy = fy[:, None]
    return (r[np.ix_(y0, x0)] * (1 - fx) + r[np.ix_(y0, x1)] * fx) * (1 - fy) + (r[np.ix_(y1, x0)] * (1 - fx) + r[np.ix_(y1, x1)] * fx) * fy


def furrow(nx, ny, seed, width):
    """세로로 길게 갈라졌다 다시 만나는 골. 골 바닥 0, 등 1."""
    n = .72 * grid(nx, ny, seed) + .28 * grid(nx * 2, ny * 3, seed + 100)
    return np.clip(np.abs(n - np.median(n)) / width, 0, 1)


def mix(a, b, k):
    return np.asarray(a, float) * (1 - k[..., None]) + np.asarray(b, float) * k[..., None]


def save(name, rgb, height, slope):
    path = os.path.join(OUT, name + ".png")
    Image.fromarray(np.clip(np.round(rgb), 0, 255).astype(np.uint8), "RGB").save(path)
    write_meta(path, False)
    save_normal(name, height, slope)
    print(name, "평균 sRGB", np.round(rgb.reshape(-1, 3).mean(0)))


DRY = .10   # banana_bark 아래쪽에서 마른 잎집 그림이 차지하는 비율


def tree():
    """세로로 갈라진 껍질. 골은 어두운 갈색, 등은 회갈색, 군데군데 지의류와 이끼가 낀다."""
    dx = (pvn(S, 5, 31, 4) - .5) * .07; dy = (pvn(S, 4, 32, 3) - .5) * .10
    deep = bend(furrow(16, 3, 33, .15), dx, dy) ** .7
    thin = bend(furrow(36, 7, 34, .12), dx * 1.2, dy)
    snap = np.clip(np.abs(bend(grid(12, 22, 39), dx, dy) - .5) / .035, 0, 1)      # 등을 가로로 끊는 잔금
    grain = norm01(grid(170, 26, 35) + .6 * pvn(S, 64, 40, 2)); broad = norm01(pvn(S, 3, 36, 4))
    h = deep * (.72 + .18 * thin + .10 * snap) + .14 * grain
    c = mix((56, 49, 41), (138, 127, 110), np.clip(deep * .88 + (thin - 1) * .20 + (snap - 1) * .10 + (grain - .5) * .30, 0, 1))
    c *= (.84 + .28 * broad)[..., None]
    lichen = np.clip((pvn(S, 6, 37, 5) - .60) / .06, 0, 1) * deep * (.5 + .5 * grain)
    c = mix(c, (150, 154, 134), lichen * .5)
    moss = np.clip((pvn(S, 4, 38, 5) - .60) / .10, 0, 1) * (1 - .5 * deep)
    save("tree_bark", mix(c, (92, 98, 58), moss * .4), blur(h, 1), .50)


def palm():
    """잎이 떨어진 자국이 고리로 남은 회갈색 줄기."""
    y = np.arange(S)[:, None] / S + (pvn(S, 4, 41, 3) - .5) * .035
    n = 11
    p = (y * n) % 1.0
    k = np.floor(y * n).astype(int) % n
    tone = np.random.default_rng(42).random(n)[k]
    ridge = np.exp(-((p - .5) / .13) ** 2)
    slit = np.clip(1 - np.abs(p - .30) / .06, 0, 1)
    grain = norm01(pvn(S, 32, 43, 3)); split = np.clip((grid(60, 24, 44) - .80) / .10, 0, 1) * (1 - ridge)
    broad = norm01(pvn(S, 3, 45, 4))
    h = ridge * .7 - slit * .5 - split * .2 + grain * .22
    c = mix((116, 104, 86), (150, 139, 119), np.clip(ridge * .8 + (grain - .5) * .4, 0, 1))
    c = mix(c, (70, 60, 48), np.clip(slit * .75 + split * .45, 0, 1))
    c *= (.92 + .16 * tone)[..., None] * (.88 + .22 * broad)[..., None]
    save("palm_bark", c, blur(h, 1), .34)


def banana():
    """겹겹이 감싼 잎집. 끝이 뾰족한 잎집이 어긋나게 포개지고, 가장자리는 말라 갈색이며 아래로 갈수록 거뭇하다."""
    y = 1 - np.arange(S)[:, None] / S                                             # 0 아래, 1 위
    t = np.clip((y - DRY) / (1 - DRY), 0, 1); u = np.arange(S)[None] / S + (pvn(S, 3, 51, 3) - .5) * .05
    fibre = norm01(grid(150, 7, 52) + .7 * grid(64, 4, 53)); broad = norm01(pvn(S, 4, 54, 4)); fine = norm01(pvn(S, 40, 55, 3))
    r = np.random.default_rng(56); n = 13
    c = mix(np.broadcast_to(np.array((126., 134, 72)), (S, S, 3)), (102, 112, 58), fibre); h = np.zeros((S, S))
    for k in range(n):                                                            # 안쪽(위)부터 바깥쪽(아래)으로 덮는다
        top = 1.02 - .92 * k / (n - 1) + r.uniform(-.03, .03)
        d = np.abs((u - k * .382 + .5) % 1 - .5)
        e = top - (r.uniform(.75, 1.05) * d ** 1.25) - t + (fine - .5) * .012     # 잎집 안쪽이면 양수
        inside = np.clip(e / .006, 0, 1); age = np.clip(k / (n - 1) + r.uniform(-.15, .15), 0, 1)
        green = mix(np.broadcast_to(np.array((122., 130, 70)), (S, S, 3)), (124, 106, 72), np.full((S, S), age ** 1.2))
        body = green * (.80 + .30 * fibre)[..., None]
        body = mix(body, (118, 86, 54), np.clip(1 - e / (.035 + .05 * age), 0, 1) * (.45 + .5 * fibre))    # 마른 가장자리
        c = c * (1 - .50 * np.exp(-np.clip(-e, 0, 1) / .014) * (1 - inside))[..., None]                    # 가장자리 아래 그늘
        c = mix(c, body, inside); h = np.maximum(h, 0) * (1 - inside) + inside * (.12 * k + .10 * fibre + .10 * np.exp(-np.clip(e, 0, 1) / .02))
    blotch = np.clip((bend(grid(18, 5, 57), broad * .06, fine * .05) * .6 + broad * .4 - .56) / .10, 0, 1) * (.35 + .65 * (1 - t))
    c = mix(c, (58, 44, 34), blotch * .62 * (.5 + .5 * fibre))
    c = mix(c, (64, 54, 42), np.clip(1 - t / .22, 0, 1) * (.35 + .35 * broad)) * (.88 + .22 * broad)[..., None]
    dry = mix(np.broadcast_to(np.array((146., 118, 80)), (S, S, 3)), (78, 58, 40), np.clip(fibre * .8 + broad * .3, 0, 1))
    low = np.clip((DRY - y) / .004, 0, 1) * np.ones((1, S))
    save("banana_bark", mix(c, 0, low) + dry * low[..., None], blur(h * (1 - low) + .3 * fibre * low, 1), .40)


if __name__ == "__main__":
    tree()
    palm()
    banana()
