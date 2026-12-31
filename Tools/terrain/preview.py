#!/usr/bin/env python3
"""섬 지형 미리보기. 게임의 IslandTerrainShape.cs를 그대로 컴파일해 돌리므로 값이 게임과 같다.

    python3 Tools/terrain/preview.py [월드 시드] [출력 폴더]

만드는 것
  sheet.png   섬 8종 평면도(음영, 높이 색, 45도 넘는 곳은 붉은색, 길이 닿는지)
  view_*.png  시작 섬을 남쪽 상공, 시작 자리(방위 304도), 해변 쪽에서 본 음영 그림
표준 출력에는 최고 높이, 경사, 걸어서 닿는 면적, 여객기와 뗏목 해변 조건을 적는다.
필요한 것: dotnet SDK, numpy, matplotlib, scipy.
"""
import subprocess
import sys
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
from scipy.ndimage import label, map_coordinates

HERE = Path(__file__).resolve().parent
SEED = sys.argv[1] if len(sys.argv) > 1 else "12345"
OUT = Path(sys.argv[2]) if len(sys.argv) > 2 else HERE / "_preview"
EYE = 1.6


def polar(bearing, distance):
    a = np.radians(bearing)
    return np.sin(a) * distance, np.cos(a) * distance


class Island:
    """높이 격자 하나와 그 위의 계산."""

    def __init__(self, line):
        p = line.split()
        self.form, self.radius, self.n, self.cell = p[1], float(p[2]), int(p[3]), float(p[4])
        self.ns, self.cave = p[5], [float(v) for v in p[7:]] if p[6] == "True" else None
        self.h = np.fromfile(OUT / f"h{p[0]}.bin", np.float32).reshape(self.n, self.n)
        gz, gx = np.gradient(self.h, self.cell)
        self.gx, self.gz = gx, gz
        self.slope = np.degrees(np.arctan(np.hypot(gx, gz)))

    def at(self, x, z, field=None):
        i = np.atleast_1d((np.asarray(z) + self.radius) / self.cell)
        j = np.atleast_1d((np.asarray(x) + self.radius) / self.cell)
        v = map_coordinates(self.h if field is None else field, [i, j], order=1, mode="constant", cval=-9.0)
        return v if np.ndim(x) else float(v[0])

    def report(self):
        land = self.h > 0
        walk = (self.slope <= 42) & (self.h > -0.6)
        lab, _ = label(walk)
        c = self.n // 2
        reach = lab == lab[c, c]
        top = np.unravel_index(self.h.argmax(), self.h.shape)
        near = reach[max(0, top[0] - 8):top[0] + 9, max(0, top[1] - 8):top[1] + 9].any()
        yy, xx = np.mgrid[:self.n, :self.n] * self.cell - self.radius
        scatter = np.hypot(xx, yy) < {80: 40, 110: 72, 150: 112, 200: 160}[int(self.radius)]
        flat = ((self.slope < 6) & (self.h > 1.5)).sum() * self.cell ** 2
        s = self.slope[land]
        print(f"{self.form:10s} R{self.radius:.0f} 최고 {self.h.max():4.1f}m 뭍 {land.sum() * self.cell ** 2:6.0f}m2 "
              f"산포원 뭍 {land[scatter].mean():.0%} 45도 넘음 {(s > 45).mean():.0%} 애매(40~55) {((s > 40) & (s < 55)).mean():.0%} "
              f"걸어서 닿음 {(reach & land).sum() / land.sum():.0%} 정상 {'O' if near else 'X'} 평지 {flat:.0f}m2 {self.ns}ns")
        return reach

    def view(self, eye, bearing, pitch, fov, size, path):
        """높이 격자를 광선으로 훑어 음영 그림을 만든다."""
        w, hh = size
        t = np.tan(np.radians(fov) / 2)
        u = (np.arange(w) + .5) / w * 2 - 1
        v = 1 - (np.arange(hh) + .5) / hh * 2
        U, V = np.meshgrid(u * t * w / hh, v * t)
        b, q = np.radians(bearing), np.radians(pitch)
        f = np.array([np.sin(b) * np.cos(q), np.sin(q), np.cos(b) * np.cos(q)])
        r = np.array([np.cos(b), 0, -np.sin(b)])
        up = np.cross(f, r)
        d = f + U[..., None] * r + V[..., None] * up
        d /= np.linalg.norm(d, axis=-1, keepdims=True)
        img = np.where(d[..., 1:2] > 0, [.66, .78, .9], [.3, .5, .62]) * np.ones((hh, w, 3))
        s = np.full((hh, w), .3)
        done = np.zeros((hh, w), bool)
        sun = np.array([np.sin(np.radians(350)) * .8, .45, np.cos(np.radians(350)) * .8])
        sun /= np.linalg.norm(sun)
        for _ in range(420):
            p = eye + d * s[..., None]
            g = p[..., 1] - self.at(p[..., 0], p[..., 2])
            hit = ~done & (g < 0.02) & (p[..., 1] > -.02)
            if hit.any():
                x, y, z = p[hit].T
                n = np.stack([-self.at(x, z, self.gx), np.ones(len(x)), -self.at(x, z, self.gz)], -1)
                ny = 1 / np.linalg.norm(n, axis=-1)
                lit = np.clip((n * ny[:, None]) @ sun, 0, 1)
                col = np.where(y[:, None] < 1.5, [.86, .78, .6], np.where(ny[:, None] < .74, [.55, .52, .48], [.38, .48, .26]))
                img[hit] = col * (.38 + .75 * lit[:, None])
                done |= hit
            s = np.where(done, s, s + np.clip(g * .35, .12, 6))
        plt.imsave(path, np.clip(img, 0, 1))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    build = OUT / "_build"
    subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-o", str(build / "bin"),
                    f"--property:BaseIntermediateOutputPath={build}/obj/"], cwd=HERE / "preview_app",
                   check=True, stdout=subprocess.DEVNULL)
    subprocess.run(["dotnet", str(build / "bin" / "TerrainPreview.dll"), str(OUT), SEED], check=True)
    islands = [Island(line) for line in (OUT / "index.txt").read_text().splitlines()]

    fig, axes = plt.subplots(2, 4, figsize=(20, 10.4))
    for ax, isl in zip(axes.flat, islands):
        reach = isl.report()
        n = np.stack([-isl.gx, np.ones_like(isl.h), -isl.gz], -1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        lit = np.clip(n @ np.array([-.5, .6, .62]), 0, 1)
        k = np.clip(isl.h / 40, 0, 1)[..., None]
        col = np.where(isl.h[..., None] < 1.5, [.88, .8, .62], (1 - k) * np.array([.42, .58, .3]) + k * np.array([.8, .78, .74]))
        col = col * (.35 + .8 * lit[..., None])
        col = np.where((isl.slope > 45)[..., None], col * [1.15, .72, .66], col)
        col = np.where(((isl.h > 0) & ~reach & (isl.slope <= 42))[..., None], [.55, .3, .75], col)
        sea = isl.h < 0
        col[sea] = np.stack([np.clip(.45 + isl.h * .05, .1, 1), np.clip(.72 + isl.h * .05, .25, 1), np.clip(.8 + isl.h * .04, .4, 1)], -1)[sea]
        e = [-isl.radius, isl.radius] * 2
        ax.imshow(np.clip(col, 0, 1), origin="lower", extent=e)
        ax.contour(np.linspace(e[0], e[1], isl.n), np.linspace(e[0], e[1], isl.n), isl.h, [5, 10, 15, 20, 25, 30, 35, 40], colors="k", linewidths=.35)
        trees = np.loadtxt(OUT / f"trees{islands.index(isl)}.txt", ndmin=2)
        broad = trees[:, 0] < 4
        ax.scatter(trees[broad, 1], trees[broad, 3], s=9, c="#1d5a20", linewidths=0)
        ax.scatter(trees[~broad, 1], trees[~broad, 3], s=9, c="#d8e05a", linewidths=0)
        ax.plot(0, 0, "w+")
        if isl.cave:
            ax.plot(isl.cave[0], isl.cave[1], "c^")
        ax.set_title(f"{isl.form} R{isl.radius:.0f} max {isl.h.max():.0f}m trees {len(trees)}")
    plt.tight_layout()
    plt.savefig(OUT / "sheet.png", dpi=70)

    s = islands[0]
    print("여객기 해변(방위 124도):", [(d, round(s.at(*polar(124, d)), 2)) for d in range(24, 53, 4)])
    print("뗏목 해변(방위 304도):", [(d, round(s.at(*polar(304, d)), 2)) for d in range(60, 80, 3)])
    eye = s.at(0, 0) + EYE
    print("시작 자리 올려본 각:", [(b, round(max(float(np.degrees(np.arctan((s.at(*polar(b, d)) - eye) / d))) for d in range(4, 78, 2)), 1)) for b in range(256, 361, 8)])
    size = (960, 540)
    s.view(np.array([0, eye, 0]), 304, 0, 60, size, OUT / "view_61.png")
    s.view(np.array([0, eye, 0]), 124, 0, 60, size, OUT / "view_wreck.png")
    s.view(np.array([10., 62., -190.]), 357, -16, 45, size, OUT / "view_08.png")


if __name__ == "__main__":
    main()
