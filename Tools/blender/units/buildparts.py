#!/usr/bin/env python3
"""
build_* - 건축 부품 모델. 부품 6종 x 재질 4단계와 보관 상자 4등급.

    python3 Tools/blender/units/buildparts.py            # 전부
    python3 Tools/blender/units/buildparts.py wall_2     # 이름에 들어간 것만

텍스처는 Tools/textures/make_building_atlas.py가 만들고, 그림 안의 자리(LAYOUT)를 여기서 그대로 읽는다.
재질 이름: w = build_wood, a = build_<재질>_a, b = build_<재질>_b. 서브메시는 파일에 나온 순서다.
300 삼각형이 넘는 부품은 먼 거리용 <이름>_far도 만든다(끈, 못, 요철을 빼고 널은 앞뒤 면만).
끝나면 부품별 재질 순서를 출력한다(BuildPieceModels.cs의 표와 같아야 한다).

좌표는 Unity 로컬 그대로 쓰고 OBJ로 쓸 때만 x를 뒤집는다. 원점 규약은 BuildPieceVisualBuilder.cs 맨 위 주석이 기준이다:
바닥은 윗면 중심, 벽은 밑면 중심(두께 z ±0.06), 계단은 앞 밑단, 지붕은 밑면 중심. 이 도구는 밑면 y=0 규약을 따르지 않는다.
문 구멍 x ±0.70, y 0~2.10. 창 구멍 x ±0.70, y 1.05~1.75. 콜라이더는 코드가 따로 만든다.
"""
import hashlib
import importlib.util
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
MODELS = os.path.join(ROOT, "Assets/_Project/Resources/Models")
_spec = importlib.util.spec_from_file_location("atlas", os.path.join(ROOT, "Tools/textures/make_building_atlas.py"))
atlas = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(atlas)
L = atlas.LAYOUT
X, Y, Z = np.eye(3)
TIERS = {1: "wood", 2: "stone", 3: "steel", 4: "marble"}
RISE, RUN, STEPS = 2.5 / 9, 2.0 / 9, 9
DOOR, DOOR_H, SILL, HEAD = 0.70, 2.10, 1.05, 1.75
FAR_LIMIT = 300                 # 먼 거리용 모델의 삼각형 한도
EAVE, TOP = 0.16, 0.91          # 지붕 윗면 높이(z=-1, z=+1)


def slope(z):
    return EAVE + (TOP - EAVE) * (z + 1) / 2


class Model:
    """재질별 삼각형 모음. 정점마다 위치, 법선, UV(m)를 가진다."""

    def __init__(self, seed):
        self.groups = {}
        self.rng = np.random.default_rng(seed)
        self.lite = False       # 먼 거리용. 난수는 가까운 모델과 똑같이 써서 널의 자리와 그림이 어긋나지 않는다
        self.mute = False

    def tri(self, mat, P, N, T):
        if self.mute:
            return
        P, N = np.asarray(P, float), np.asarray(N, float)
        c = np.cross(P[1] - P[0], P[2] - P[0])
        if np.linalg.norm(c) < 1e-9:
            return
        o = (0, 1, 2) if c @ N.sum(0) > 0 else (0, 2, 1)
        self.groups.setdefault(mat, []).append([(P[i], N[i], T[i]) for i in o])

    def quad(self, mat, P, T, N=None):
        """P와 T는 둘레 순서. N을 주지 않으면 평평한 면이다(바깥쪽을 알 수 있게 N 하나라도 줄 것)."""
        N = np.asarray(N, float)
        if N.ndim == 1:
            N = np.repeat(N[None], 4, 0)
        self.tri(mat, [P[0], P[1], P[2]], N[[0, 1, 2]], [T[0], T[1], T[2]])
        self.tri(mat, [P[0], P[2], P[3]], N[[0, 2, 3]], [T[0], T[2], T[3]])

    # ── 부재 ──
    def beam(self, mat, p0, p1, wdir, w, t, strip, bevel=0.005, v0=None, segs=1, jitter=0.0, ends="ends", skew=0.0, sides=True):
        """모서리를 깎은 각재. 축은 p0에서 p1, 넓은 면의 가로가 wdir, 두께 방향은 축 x wdir이다."""
        p0, p1, wdir = np.asarray(p0, float), np.asarray(p1, float), np.asarray(wdir, float)
        ax = p1 - p0
        length = np.linalg.norm(ax)
        ax /= length
        td = np.cross(ax, wdir)
        x0, y0, sw, sh = strip
        if v0 is None:
            v0 = self.rng.uniform(0, max(0.0, sh - length))
        k = min(1.0, (sh - 0.002) / length)
        us = min(sw, max(w, 0.02)) if w < sw else sw
        u0 = x0 + (self.rng.uniform(0, sw - us) if sw > us else 0)
        b = min(bevel, w * 0.3, t * 0.3)
        hw, ht = w / 2, t / 2
        # 모서리 8점: (폭, 두께, 법선, u)
        C = [(-hw + b, ht, td, u0 + us * b / w), (hw - b, ht, td, u0 + us * (1 - b / w)),
             (hw, ht - b, wdir, u0 + us), (hw, -ht + b, wdir, u0 + us - min(t, us)),
             (hw - b, -ht, -td, u0 + us * (1 - b / w)), (-hw + b, -ht, -td, u0 + us * b / w),
             (-hw, -ht + b, -wdir, u0 + min(t, us)), (-hw, ht - b, -wdir, u0)]
        rings = []
        for i in range(segs + 1):
            f = i / segs
            o = (self.rng.normal(0, jitter) * wdir + self.rng.normal(0, jitter) * td) if 0 < i < segs else 0
            g = 1 + (self.rng.normal(0, jitter * 2.5 / max(w, 0.05)) if jitter and 0 < i < segs else 0)
            ring = []
            for cw, ct, n, u in C:
                s = skew * cw if i == segs else 0
                ring.append((p0 + ax * (length * f + s) + o + wdir * cw * g + td * ct, n, (u, y0 + v0 + (length * f + s) * k)))
            rings.append(ring)
        if self.lite:
            a, c = rings[0], rings[-1]
            thin = t < 0.05 and w >= 0.05           # 얇은 널은 넓은 앞뒤만
            for j in ((0, 4) if thin and t < 0.038 else (0, 2, 4, 6)):    # 디딤판과 마루는 옆이 비면 검은 틈이 보인다
                q = (j + 1) % 8
                n = a[j][1]
                e = np.array(wdir if j in (0, 4) else td) * b
                g = 1 if (a[q][0] - a[j][0]) @ e > 0 else -1
                self.quad(mat, [a[j][0] - e * g, a[q][0] + e * g, c[q][0] + e * g, c[j][0] - e * g], [a[j][2], a[q][2], c[q][2], c[j][2]], n)
            if not thin:
                for ring, n in ((rings[0], -ax), (rings[-1], ax)):
                    P = [ring[k][0] for k in (0, 2, 4, 6)]
                    u, v = (L["ends"][0] if ends == "ends" else L["plain"])[:2]
                    self.quad(mat, P, [(u + 0.04, v + 0.04), (u + 0.11, v + 0.04), (u + 0.11, v + 0.11), (u + 0.04, v + 0.11)], n)
            if ends == "ends":
                self.rng.integers(4), self.rng.integers(4)
            else:
                self.rng.uniform(0.2, 2.3), self.rng.uniform(0.2, 2.3)
            return
        for a, c in zip(rings, rings[1:]):
            for j in range(8):
                q = (j + 1) % 8
                if not sides and j not in (0, 4):
                    continue
                self.quad(mat, [a[j][0], a[q][0], c[q][0], c[j][0]], [a[j][2], a[q][2], c[q][2], c[j][2]],
                          [a[j][1], a[q][1], c[q][1], c[j][1]])
        for ring, n in ((rings[0], -ax), (rings[-1], ax)):
            self.cap(mat, [r[0] for r in ring], n, wdir, td, (w, t), strip, ends)

    def cap(self, mat, pts, n, a, b, size, strip, ends):
        """부재의 마구리. 나무는 나이테 그림, 나머지는 같은 재질의 이음매 없는 자리를 쓴다."""
        c = np.mean(pts, 0)
        if ends == "ends":
            r = L["ends"][self.rng.integers(4)]
            m = max(size) * 1.02
            s = min(1.0, 0.20 / m)
            uv = [(r[0] + 0.125 + (p - c) @ a * s, r[1] + 0.125 + (p - c) @ b * s) for p in pts]
            uc = (r[0] + 0.125, r[1] + 0.125)
        else:
            r = L["plain"]
            s = min(1.0, 0.15 / max(size))
            y = r[1] + self.rng.uniform(0.2, 2.3)
            uv = [(r[0] + 0.08 + (p - c) @ a * s, y + (p - c) @ b * s) for p in pts]
            uc = (r[0] + 0.08, y)
        N = np.repeat(np.asarray(n, float)[None], 3, 0)
        for i in range(len(pts)):
            j = (i + 1) % len(pts)
            self.tri(mat, [c, pts[i], pts[j]], N, [uc, uv[i], uv[j]])

    def log(self, p0, p1, r0, r1, sides=9, segs=4, wobble=0.006, flat=None, far_cap=False):
        """껍질 벗긴 통나무. 굵기와 중심이 조금씩 흔들린다. flat을 주면 그 방향을 평평하게 깎는다."""
        p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
        ax = p1 - p0
        length = np.linalg.norm(ax)
        ax /= length
        a = np.cross(ax, Z if abs(ax[2]) < 0.9 else X)
        a /= np.linalg.norm(a)
        b = np.cross(ax, a)
        x0, y0, sw, sh = L["logs"][self.rng.integers(2)]
        v0 = self.rng.uniform(0, max(0, sh - length))
        k = min(1.0, (sh - 0.002) / length)
        lump = 1 + self.rng.normal(0, 0.045, sides)
        turn = self.rng.uniform(0, math.tau)
        rings = []
        for i in range(segs + 1):
            f = i / segs
            c = p0 + ax * length * f + (a * self.rng.normal(0, wobble) + b * self.rng.normal(0, wobble)) * (0 < i < segs)
            r = (r0 + (r1 - r0) * f) * (1 + self.rng.normal(0, 0.03))
            ring = []
            for j in range(sides + 1):
                t = turn + math.tau * j / sides
                d = a * math.cos(t) + b * math.sin(t)
                q = c + d * r * lump[j % sides]
                if flat is not None:
                    q = q - np.asarray(flat) * max(0.0, (q - c) @ np.asarray(flat) - r * 0.55)
                ring.append((q, d, (x0 + sw * j / sides, y0 + v0 + length * f * k)))
            rings.append(ring)
        if self.lite:
            step = [round(k * sides / 5) for k in range(6)]
            u, w = rings[0], rings[-1]
            for j, q in zip(step, step[1:]):
                self.quad("w", [u[j][0], u[q][0], w[q][0], w[j][0]], [u[j][2], u[q][2], w[q][2], w[j][2]], [u[j][1], u[q][1], w[q][1], w[j][1]])
            e = L["ends"][self.rng.integers(4)]
            self.rng.integers(4)
            for ring, n in ((rings[0], -ax), (rings[-1], ax)) if far_cap else ():
                P = [ring[j] for j in step[:5]]
                T = [(e[0] + 0.125 + 0.08 * math.cos(math.tau * k / 5), e[1] + 0.125 + 0.08 * math.sin(math.tau * k / 5)) for k in range(5)]
                for k in (1, 2, 3):
                    self.tri("w", [P[0][0], P[k][0], P[k + 1][0]], [n] * 3, [T[0], T[k], T[k + 1]])
            return
        for u, w in zip(rings, rings[1:]):
            for j in range(sides):
                self.quad("w", [u[j][0], u[j + 1][0], w[j + 1][0], w[j][0]], [u[j][2], u[j + 1][2], w[j + 1][2], w[j][2]],
                          [u[j][1], u[j + 1][1], w[j + 1][1], w[j][1]])
        for ring, n in ((rings[0], -ax), (rings[-1], ax)):
            self.cap("w", [q[0] for q in ring[:-1]], n, a, b, (2 * r0, 2 * r0), None, "ends")

    def rope(self, c, axis, radius, height, sides=10, squash=(1.0, 1.0)):
        """부재에 감은 노끈. 가운데가 살짝 부푼 띠이고, 감긴 줄은 그림과 노멀맵이 그린다."""
        c, axis = np.asarray(c, float), np.asarray(axis, float)
        a = np.cross(axis, Z if abs(axis[2]) < 0.9 else X)
        a /= np.linalg.norm(a)
        b = np.cross(axis, a)
        x0, y0, _, _ = L["rope"]
        rows = max(2, round(height / 0.0125))
        v0 = 0.0125 * self.rng.integers(0, int(2.4 / 0.0125) - rows)
        n = max(1, min(7, round(math.tau * radius / sides / 0.0125)))
        prof = [(-0.5, 0.0), (-0.42, 0.75), (0.0, 1.0), (0.42, 0.75), (0.5, 0.0)]
        ph = self.rng.uniform(0, 1)
        if self.lite:
            return
        for (h0, k0), (h1, k1) in zip(prof, prof[1:]):
            for j in range(sides):
                q = []
                for h, k, jj in ((h0, k0, j), (h0, k0, j + 1), (h1, k1, j + 1), (h1, k1, j)):
                    t = math.tau * (jj + ph) / sides
                    d = a * math.cos(t) * squash[0] + b * math.sin(t) * squash[1]
                    q.append((c + axis * (h * height + 0.004 * math.sin(t)) + d * (radius + 0.013 * k), d / np.linalg.norm(d) + axis * h * 0.8,
                              (x0 + 0.0125 * n * (jj - j), y0 + v0 + (h + 0.5) * rows * 0.0125)))
                self.quad("w", [p[0] for p in q], [p[2] for p in q], [p[1] / np.linalg.norm(p[1]) for p in q])

    def nail(self, c, n, r=0.007):
        """네모난 못대가리."""
        c, n = np.asarray(c, float), np.asarray(n, float)
        a = np.cross(n, Z if abs(n[2]) < 0.9 else X)
        b = np.cross(n, a)
        t = self.rng.uniform(0, 1.5)
        if self.lite:
            return
        pts = [c + (a * math.cos(t + i * math.pi / 2) + b * math.sin(t + i * math.pi / 2)) * r for i in range(4)]
        x0, y0, _, _ = L["iron"]
        for i in range(4):
            d = pts[i] + pts[(i + 1) % 4] - 2 * c
            m = n + d / np.linalg.norm(d) * 0.7
            self.tri("w", [c + n * 0.004, pts[i], pts[(i + 1) % 4]], [n, m, m], [(x0 + 0.05, y0 + 0.05), (x0 + 0.058, y0 + 0.05), (x0 + 0.05, y0 + 0.058)])

    def planks(self, spots, wdir, thick, v0=None, bevel=0.005, segs=2, jitter=0.0018, skew=0.03):
        """널 여러 장. spots = [(p0, p1, 폭)]. 이웃한 널은 서로 다른 그림을 쓴다."""
        last = -1
        for p0, p1, w in spots:
            i = int(self.rng.integers(5))
            if i == last:
                i = (i + 1 + int(self.rng.integers(3))) % 5
            last = i
            strip = L["planks"][i]
            if w > 0.13 and self.rng.random() < 0.5:         # 반은 좌우를 뒤집어 같은 결이 되풀이되지 않게
                self.beam("w", p0, p1, -np.asarray(wdir, float), w, thick, strip, bevel, v0, segs, jitter, skew=self.rng.normal(0, skew))
            else:
                self.beam("w", p0, p1, wdir, w, thick, strip, bevel, v0, segs, jitter, skew=self.rng.normal(0, skew))

    def panel(self, mat, region, pts, uv, n):
        """그림의 한 자리를 그대로 붙이는 평평한 면. uv는 자리 안의 좌표(m)."""
        r = L[region]
        self.quad(mat, pts, [(r[0] + u, r[1] + v) for u, v in uv], n)

    # ── 저장 ──
    def count(self):
        return sum(len(g) for g in self.groups.values())

    def write(self, name):
        path = os.path.join(MODELS, name + ".obj")
        out = ["# LostSurvivor buildparts.py", f"mtllib {name}.mtl", f"o {name}"]
        vi, ti, ni, faces = {}, {}, {}, []

        def key(table, prefix, val, fmt):
            s = prefix + " " + " ".join(fmt % (x + 0.0) for x in val)
            if s not in table:
                table[s] = len(table) + 1
            return table[s]
        for mat in sorted(self.groups):
            faces.append("usemtl " + mat)
            for t in self.groups[mat]:
                q = []
                for p, n, uv in reversed(t):
                    n = np.asarray(n, float) / np.linalg.norm(n)
                    q.append("%d/%d/%d" % (key(vi, "v", (-p[0], p[1], p[2]), "%.4f"), key(ti, "vt", (uv[0] / 2.5, uv[1] / 2.5), "%.5f"),
                                           key(ni, "vn", (-n[0], n[1], n[2]), "%.3f")))
                if len({a.split("/")[0] for a in q}) == 3:      # 반올림으로 두 점이 겹친 면은 버린다
                    faces.append("f " + " ".join(q))
        open(path, "w", newline="\n").write("\n".join(out + list(vi) + list(ti) + list(ni) + faces) + "\n")
        open(path[:-4] + ".mtl", "w", newline="\n").write("".join(f"newmtl {m}\nKd 0.8 0.8 0.8\n\n" for m in sorted(self.groups)))
        for f, src in ((path, "raft_motor.obj.meta"), (path[:-4] + ".mtl", "raft_motor.mtl.meta")):
            if not os.path.exists(f + ".meta"):
                text = open(os.path.join(MODELS, src), encoding="utf-8").read()
                old = text.split("guid: ", 1)[1][:32]
                text = text.replace(old, hashlib.md5(("LostSurvivor/build/" + os.path.basename(f)).encode()).hexdigest())
                open(f + ".meta", "w", encoding="utf-8", newline="\n").write(text)


def widths(m, total, n, gap):
    """너비가 고르지 않은 널 n장으로 total을 채운다. (가운데 위치, 폭)"""
    w = m.rng.uniform(0.86, 1.14, n)
    w = w / w.sum() * total
    e = np.r_[0, np.cumsum(w)] - total / 2
    return [((e[i] + e[i + 1]) / 2, w[i] - gap) for i in range(n)]


# ── 1단계: 나무 ──────────────────────────────────────────────────────────────
def wood_posts(m):
    for s in (-1, 1):
        m.log((0.94 * s, 0, 0), (0.94 * s, 2.5, 0), 0.062, 0.056, wobble=0.004)


def wood_boards(m, x0, x1, y0, y1, n, top=0.012, bottom=0.004):
    """세로 널벽과 안쪽 가로대."""
    c = (x0 + x1) / 2
    m.planks([((c + x, y0 + m.rng.uniform(0, bottom), 0.020 + m.rng.normal(0, 0.003)),
               (c + x, y1 - m.rng.uniform(0, top), 0.020 + m.rng.normal(0, 0.003)), w) for x, w in widths(m, x1 - x0, n, 0.0035)], X, 0.030, v0=y0 * 0.98)


def wood_plate(m):
    """벽 위 안쪽 가로대. 널 윗끝과 천장 사이 틈을 가린다."""
    m.log((-0.90, 2.465, -0.026), (0.90, 2.465, -0.026), 0.034, 0.031, 7, 3, 0.002)


def wood_wall(m):
    wood_posts(m)
    wood_boards(m, -0.885, 0.885, 0, 2.5, 9)
    wood_plate(m)
    for y in (0.45, 1.25, 2.05):
        m.log((-0.96, y, -0.030), (0.96, y + m.rng.normal(0, 0.012), -0.030), 0.031, 0.027, 7, 3, 0.003)
        for x, w in widths(m, 1.77, 9, 0):
            m.nail((x + m.rng.normal(0, 0.012), y + m.rng.normal(0, 0.008), 0.036), Z)
        for s in (-1, 1):
            m.rope((0.94 * s, y + 0.01, -0.004), Y, 0.064, 0.078)


def wood_frame(m, y0, y1, x=0.745):
    for s in (-1, 1):
        m.beam("w", (x * s, y0, 0), (x * s, y1, 0), X, 0.09, 0.115, L["planks"][m.rng.integers(5)], 0.009, segs=3, jitter=0.0015)


def wood_doorway(m):
    wood_posts(m)
    wood_frame(m, 0, DOOR_H + 0.01)
    for s in (-1, 1):
        wood_boards(m, min(0.79 * s, 0.885 * s), max(0.79 * s, 0.885 * s), 0, 2.2, 1)
    m.beam("w", (-0.97, DOOR_H + 0.065, 0), (0.97, DOOR_H + 0.065, 0), Y, 0.13, 0.13, L["planks"][3], 0.012, segs=4, jitter=0.002)
    wood_boards(m, -0.885, 0.885, 2.20, 2.5, 9, bottom=0.0)
    wood_plate(m)
    m.beam("w", (-0.70, 0.022, 0), (0.70, 0.022, 0), Z, 0.118, 0.044, L["planks"][1], 0.010, segs=3, jitter=0.0015)
    for s in (-1, 1):
        m.rope((0.94 * s, 0.95, 0), Y, 0.064, 0.09)
        m.rope((0.86 * s, DOOR_H + 0.065, 0), X, 0.088, 0.075, 8)
        for y in (0.3, 1.1, 1.8):
            m.nail((0.745 * s, y, 0.058), Z, 0.009)


def wood_window(m):
    wood_posts(m)
    wood_frame(m, 0, 2.5)
    for s in (-1, 1):
        wood_boards(m, min(0.79 * s, 0.885 * s), max(0.79 * s, 0.885 * s), 0, 2.5, 1)
        for y in (0.45, 2.05):
            m.rope((0.94 * s, y, 0), Y, 0.064, 0.08)
    wood_boards(m, -0.70, 0.70, 0, SILL - 0.06, 7, top=0.0)
    wood_boards(m, -0.70, 0.70, HEAD + 0.06, 2.5, 7, bottom=0.0)
    wood_plate(m)
    m.log((-0.72, 0.45, -0.030), (0.72, 0.45, -0.030), 0.031, 0.027, 7, 3, 0.003)
    m.log((-0.72, 2.12, -0.030), (0.72, 2.12, -0.030), 0.029, 0.027, 7, 3, 0.003)
    m.beam("w", (-0.84, SILL - 0.035, 0.01), (0.84, SILL - 0.035, 0.01), Z, 0.175, 0.07, L["planks"][2], 0.012, segs=3, jitter=0.0015)
    m.beam("w", (-0.84, HEAD + 0.05, 0), (0.84, HEAD + 0.05, 0), Y, 0.10, 0.135, L["planks"][0], 0.010, segs=3, jitter=0.0015)
    for x, _ in widths(m, 1.4, 7, 0):
        m.nail((x, 0.45, 0.036), Z)


def wood_floor(m):
    m.planks([((-1 + m.rng.uniform(0, 0.006), -0.022 - m.rng.uniform(0, 0.004), z), (1 - m.rng.uniform(0, 0.006), -0.022 - m.rng.uniform(0, 0.004), z), w)
              for z, w in widths(m, 2.0, 10, 0.008)], Z, 0.042, v0=0.25, jitter=0.0008, skew=0.01)
    for x in (-0.8, 0, 0.8):
        m.log((x, -0.100, -0.995), (x, -0.100, 0.995), 0.060, 0.056, 8, 3, 0.004, far_cap=True)
        for z, w in widths(m, 2.0, 10, 0):
            for o in (-0.05, 0.05):
                m.nail((x + m.rng.normal(0, 0.008), 0.000, z + o), Y, 0.0065)


def wood_stair(m):
    for i in range(STEPS):
        top, z = RISE * (i + 1), RUN * i
        m.planks([((-0.90, top - 0.020, z + RUN * 0.25 - 0.008), (0.90, top - 0.020, z + RUN * 0.25 - 0.008), RUN * 0.5 + 0.006),
                  ((-0.90, top - 0.020, z + RUN * 0.75), (0.90, top - 0.020, z + RUN * 0.75), RUN * 0.5 - 0.006)], Z, 0.040, v0=0.35, bevel=0.007)
        m.planks([((-0.86, top - RISE * 0.5 - 0.02, z + 0.014), (0.86, top - RISE * 0.5 - 0.02, z + 0.014), RISE - 0.03)], Y, 0.024, segs=1)
        for s in (-1, 1):
            m.planks([((0.868 * s, 0.0, z + RUN * 0.5), (0.868 * s, top - 0.038, z + RUN * 0.5), RUN - 0.005)], Z, 0.030, v0=0.0, segs=1, skew=0)
            for o in (0.06, 0.15):
                m.nail((0.868 * s, top, z + o), Y, 0.0065)
    m.planks([((x, 0, 1.985), (x, 2.46, 1.985), w) for x, w in widths(m, 1.70, 9, 0.006)], X, 0.028, v0=0.0, segs=1)


def gable(m, mat, region):
    """지붕 옆 삼각 벽과 높은 쪽 벽을 한 장씩 막는다."""
    for s in (-1, 1):
        m.panel(mat, region, [(0.985 * s, 0.0, -1), (0.985 * s, 0, 1), (0.985 * s, TOP + 0.012, 1), (0.985 * s, EAVE + 0.012, -1)],
                [(0, 0), (2, 0), (2, TOP), (0, EAVE)], X * s)
    m.panel(mat, region, [(-1, 0, 0.985), (1, 0, 0.985), (1, TOP - 0.03, 0.985), (-1, TOP - 0.03, 0.985)], [(0, 0), (2, 0), (2, TOP), (0, TOP)], Z)


def wood_ceiling(m, y=0.013):
    m.planks([((-1, y, z), (1, y, z), w) for z, w in widths(m, 2.0, 11, 0.004)], Z, 0.026, v0=0.2, bevel=0.003, segs=1, jitter=0, skew=0)


def wood_roof(m):
    wood_ceiling(m)
    for s in (-1, 1):
        m.planks([((0.985 * s, 0.02, z), (0.985 * s, slope(z) - 0.05, z), w) for z, w in widths(m, 1.96, 10, 0.006)], Z, 0.024, v0=0.0, segs=1, skew=0)
    m.planks([((x, 0.02, 0.985), (x, TOP - 0.05, 0.985), w) for x, w in widths(m, 1.96, 10, 0.006)], X, 0.024, v0=0.3, segs=1)
    m.log((-1, 0.075, -0.985), (1, 0.075, -0.985), 0.066, 0.060, 9, 4, 0.004)
    m.log((-1, TOP - 0.02, 1.0), (1, TOP - 0.02, 1.0), 0.062, 0.066, 9, 4, 0.004)
    # 이엉: 아래에서 위로 여섯 켜. 켜마다 끝이 들쭉날쭉하고 아래 켜 위로 겹친다.
    r = L["thatch"]
    d = np.array((0, TOP - EAVE, 2.0))
    d /= np.linalg.norm(d)
    n = np.array((0, d[2], -d[1]))
    full, courses, cols = 2.0 / d[2], 6, 20
    for c in range(courses):
        s0, s1 = full * c / courses - 0.035, full * (c + 1) / courses + (0.09 if c < courses - 1 else 0.02)
        v0 = m.rng.uniform(0.1, 1.9)
        xs = np.linspace(-1, 1, cols + 1)
        rag, puff = m.rng.uniform(-0.045, 0.03, cols + 1), m.rng.uniform(-0.008, 0.012, cols + 1)
        rag[[0, -1]], puff[[0, -1]] = -0.02, 0.0            # 옆 지붕과 끝이 맞아야 틈이 없다
        if m.lite:
            for i in range(4):
                x0, x1, u = -1 + 0.5 * i, -0.5 + 0.5 * i, r[0] + 0.01 + int(m.rng.integers(0, 40)) / 400
                o = np.array((0, EAVE - 0.01, -1.0)) + d * (s0 - 0.01)
                a, b, e = o + n * 0.015, o + d * 0.012 + n * 0.070, o + d * (s1 - s0 + 0.01) + n * 0.012
                nl = (n * 0.45 - d) / np.linalg.norm(n * 0.45 - d)
                m.quad("w", [a + X * x0, a + X * x1, b + X * x1, b + X * x0], [(u, v0 + 0.5), (u + 0.4, v0 + 0.5), (u + 0.4, v0 + 0.445), (u, v0 + 0.445)], nl)
                m.quad("w", [b + X * x0, b + X * x1, e + X * x1, e + X * x0], [(u, v0 + 0.445), (u + 0.4, v0 + 0.445), (u + 0.4, v0 + 0.445 - s1 + s0), (u, v0 + 0.445 - s1 + s0)], n)
            m.rng.integers(0, 40, cols - 4)
        for i in range(0 if m.lite else cols):
            q = []
            u = r[0] + int(m.rng.integers(0, 40)) / 40 * r[2] * 0.79
            for j, uu in ((i, u), (i + 1, u + r[2] / 5.05)):
                o = np.array((xs[j], EAVE - 0.01, -1.0))
                lip = 0.070 + puff[j]
                q.append((o + d * (s0 + rag[j]) + n * (lip - 0.055), o + d * (s0 + rag[j] + 0.012) + n * lip,
                          o + d * (s0 + s1) / 2 + n * (lip * 0.72 + 0.012), o + d * s1 + n * 0.012, uu))
            a, b = q
            nl = n * 0.45 - d
            nl /= np.linalg.norm(nl)
            for k, (na, nb) in enumerate(((nl, (n - d) / 1.414), ((n - d) / 1.414, n), (n, n))):
                hv = (0, 0.055, 0.055 + (s1 - s0) / 2, 0.055 + s1 - s0)
                m.quad("w", [a[k], b[k], b[k + 1], a[k + 1]], [(a[4], v0 - hv[k] + 0.5), (b[4], v0 - hv[k] + 0.5), (b[4], v0 - hv[k + 1] + 0.5), (a[4], v0 - hv[k + 1] + 0.5)], [na, na, nb, nb])
        for s in (-1, 1):       # 옆에서 본 켜의 두께
            o = np.array((1.0 * s, EAVE - 0.01, -1.0))
            P = [o + d * s0 + n * 0.0, o + d * s0 + n * 0.068, o + d * s1 + n * 0.012, o + d * s1 - n * 0.03]
            m.quad("w", P, [(r[0] + 0.02, v0), (r[0] + 0.09, v0), (r[0] + 0.06, v0 + 0.4), (r[0] + 0.02, v0 + 0.4)], X * s)
    for x in (-0.72, 0.72):
        m.rope((x, 0.075, -0.985), X, 0.068, 0.085)
        m.rope((x, TOP - 0.02, 1.0), X, 0.068, 0.085)


CHEST = [(1.00, 0.64, 0.60), (1.24, 0.72, 0.70), (1.48, 0.80, 0.80), (1.72, 0.90, 0.92)]


def chest(m, tier):
    """널로 짜고 쇠띠를 두른 궤짝. 뚜껑은 둥글고, 앞(+Z)에 걸쇠가 있다."""
    w, d, h = CHEST[tier]
    lid = 0.14
    body = h - lid
    rows = 3 if body < 0.62 else 4
    rh = (body - 0.03) / rows
    iron = L["iron"]
    for i in range(rows):
        y = 0.03 + rh * (i + 0.5)
        m.planks([((-w / 2 + 0.004, y, s * (d / 2 - 0.018)), (w / 2 - 0.004, y, s * (d / 2 - 0.018)), rh - 0.005) for s in (1, -1)], Y, 0.030, segs=1, jitter=0, skew=0)
        m.planks([((s * (w / 2 - 0.018), y, -d / 2 + 0.034), (s * (w / 2 - 0.018), y, d / 2 - 0.034), rh - 0.005) for s in (1, -1)], Y, 0.030, segs=1, jitter=0, skew=0)
    for s in (-1, 1):
        m.beam("w", (s * w * 0.36, 0.018, -d / 2 + 0.03), (s * w * 0.36, 0.018, d / 2 - 0.03), X, 0.09, 0.036, L["planks"][3], 0.006)
    # 둥근 뚜껑: 널 다섯 장
    n = 5
    R = d / 2 + 0.012
    ang = [math.pi * i / n for i in range(n + 1)]
    arc = [(-math.cos(a) * R, body + 0.012 + math.sin(a) * (lid - 0.014)) for a in ang]
    for i in range(n):
        (z0, y0), (z1, y1) = arc[i], arc[i + 1]
        v = np.array((0, y1 - y0, z1 - z0))
        ln = np.linalg.norm(v)
        c = np.array((0, (y0 + y1) / 2, (z0 + z1) / 2))
        m.planks([(c - X * (w / 2 + 0.012), c + X * (w / 2 + 0.012), ln * 0.99)], v / ln, 0.028, segs=1, jitter=0, skew=0)
    for s in (-1, 1):
        x = s * (w / 2 - 0.004)
        for i in range(n):
            m.quad("w", [(x, body - 0.01, arc[i][0]), (x, arc[i][1], arc[i][0]), (x, arc[i + 1][1], arc[i + 1][0]), (x, body - 0.01, arc[i + 1][0])],
                   [(L["planks"][2][0] + 0.02 + q, 0.7 + zz) for q, zz in ((0, arc[i][0]), (arc[i][1] - body, arc[i][0]), (arc[i + 1][1] - body, arc[i + 1][0]), (0, arc[i + 1][0]))], X * s)
    m.beam("w", (0, 0.024, 0), (0, 0.030, 0), X, w - 0.05, d - 0.05, L["planks"][1], 0.001)
    # 쇠띠
    for x in (-w * 0.33, w * 0.33):
        for s in (-1, 1):
            m.beam("w", (x, 0.01, s * (d / 2 + 0.001)), (x, body, s * (d / 2 + 0.001)), X, 0.050, 0.010, iron, 0.002, ends="ends")
        for i in range(n):
            (z0, y0), (z1, y1) = arc[i], arc[i + 1]
            o = np.array((0, (z1 - z0), -(y1 - y0)))
            o /= np.linalg.norm(o)
            m.beam("w", np.array((x, y0, z0)) + o * 0.016, np.array((x, y1, z1)) + o * 0.016, X, 0.050, 0.008, iron, 0.002)
        for y in (0.08, body * 0.5, body - 0.06):
            m.nail((x, y, d / 2 + 0.006), Z, 0.010)
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.beam("w", (sx * (w / 2 - 0.001), 0.01, sz * (d / 2 - 0.028)), (sx * (w / 2 - 0.001), body, sz * (d / 2 - 0.028)), Z, 0.060, 0.008, iron, 0.002)
        m.rope((sx * (w / 2 + 0.018), body * 0.62, 0), Z, 0.012, 0.22, 6)
    m.beam("w", (0, body - 0.13, d / 2 + 0.004), (0, body + 0.045, d / 2 + 0.010), X, 0.085, 0.014, iron, 0.003)
    m.beam("w", (0, body - 0.105, d / 2 + 0.018), (0, body - 0.035, d / 2 + 0.018), X, 0.046, 0.022, iron, 0.005)


# ── 2~4단계: 돌, 강철, 대리석 ────────────────────────────────────────────────
class Spec:
    """재질별 벽 구조 값."""

    def __init__(self, face, frame, depth, bevel):
        self.face, self.frame, self.depth, self.bevel = face, frame, depth, bevel


SPEC = {2: Spec(0.044, 0.22, 0.150, 0.012), 3: Spec(0.040, 0.085, 0.125, 0.004), 4: Spec(0.044, 0.14, 0.140, 0.007)}


def faces(m, tier, x0, x1, y0, y1):
    """벽면 앞뒤. 돌은 그림의 높낮이대로 실제 요철을 준다."""
    f = SPEC[tier].face
    for s in (-1, 1):
        u0, u1 = (x0 + 1, x1 + 1) if s > 0 else (1 - x0, 1 - x1)
        if tier == 2 and not m.lite:
            relief(m, "a", "wall", lambda x, y, h, s=s: (x, y, s * (f - 0.004 + h)), (x0, x1, y0, y1), lambda x, s=s: x + 1 if s > 0 else 1 - x, Z * s)
        else:
            m.panel("a", "wall", [(x0, y0, f * s), (x1, y0, f * s), (x1, y1, f * s), (x0, y1, f * s)], [(u0, y0), (u1, y0), (u1, y1), (u0, y1)], Z * s)


_heights = {}


def height_of(region, mat):
    """노멀맵과 같은 높이 그림(m). 무거워서 한 번만 만든다."""
    if region not in _heights:
        rng = np.random.default_rng(52)
        a = atlas.stone_cells("wall", rng)
        _, h = atlas.rock_face(rng, a, 0.022, atlas.STONES, (0.40, 0.375, 0.335))
        _heights["wall"] = atlas.blur(h, 0.004)
    return _heights[region]


def relief(m, mat, region, place, rect, umap, n, density=520):
    """촘촘한 격자를 높이대로 밀어낸 뒤 삼각형을 줄여 붙인다. 가장자리는 평면으로 눌러 이웃과 틈이 없다."""
    import bpy
    x0, x1, y0, y1 = rect
    H = height_of(region, mat)
    step = 0.0125
    nx, ny = max(2, int(round((x1 - x0) / step))), max(2, int(round((y1 - y0) / step)))
    xs, ys = np.linspace(x0, x1, nx + 1), np.linspace(y0, y1, ny + 1)
    V = []
    for y in ys:
        for x in xs:
            c = min(H.shape[1] - 1, max(0, int(umap(x) * atlas.PX)))
            r = min(H.shape[0] - 1, max(0, H.shape[0] - 1 - int(y * atlas.PX)))
            V.append((x, y, H[r, c]))
    F = [(j * (nx + 1) + i, j * (nx + 1) + i + 1, (j + 1) * (nx + 1) + i + 1, (j + 1) * (nx + 1) + i) for j in range(ny) for i in range(nx)]
    F = [t for q in F for t in ((q[0], q[1], q[2]), (q[0], q[2], q[3]))]
    me = bpy.data.meshes.new("r")
    me.from_pydata(V, [], F)
    ob = bpy.data.objects.new("r", me)
    bpy.context.collection.objects.link(ob)
    mod = ob.modifiers.new("d", "DECIMATE")
    mod.ratio = min(1.0, max(8, density * (x1 - x0) * (y1 - y0) / 2.5) / len(F))
    ev = ob.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
    P = np.array([v.co for v in ev.vertices])
    tol = 0.02
    for k, lo, hi in ((0, x0, x1), (1, y0, y1)):
        P[np.abs(P[:, k] - lo) < tol, k], P[np.abs(P[:, k] - hi) < tol, k] = lo, hi
    P[np.abs(P[:, 0]) > 0.9999, 0] *= 1.006                 # 이웃 벽과 살짝 겹쳐 이음매가 검게 비치지 않게
    r = L[region]
    ev.calc_loop_triangles()
    for t in ev.loop_triangles:
        q = P[list(t.vertices)]
        m.tri(mat, [place(*p) for p in q], [n, n, n], [(r[0] + min(2.0, max(0.0, umap(p[0]))), r[1] + p[1]) for p in q])
    ob.to_mesh_clear()
    bpy.data.objects.remove(ob)


def trim(m, p0, p1, wdir, w, t, bevel, mat="a", v0=None):
    """다듬은 돌, 형강, 대리석 몰딩에 쓰는 각재."""
    m.beam(mat, p0, p1, wdir, w, t, L["trim"], bevel, v0, ends="plain")


def quoins(m, x, y0, y1, side):
    """문과 창 옆에 어긋나게 쌓은 다듬은 돌."""
    y, i = y0, 0
    n = max(1, round((y1 - y0) / 0.30))
    hh = (y1 - y0) / n
    for i in range(n):
        w = (0.27 if i % 2 else 0.19) + m.rng.uniform(-0.012, 0.012)
        d = 0.148 + m.rng.uniform(-0.006, 0.008)
        m.beam("a", (x + side * w / 2, y + 0.002, 0), (x + side * w / 2, y + hh - 0.002, 0), X, w, d, L["plain"], 0.011, ends="plain")
        y += hh


def wall_ends(m, tier, top=True):
    f = SPEC[tier].face
    r = L["plain"]
    ys = np.linspace(0, 2.5, 41 if tier == 2 and not m.lite else 2)
    for s in (-1, 1):
        edge = []
        for y in ys:                    # 돌은 앞뒤 요철의 옆모습을 따라 막는다. 평평하게 막으면 이음매가 검은 선으로 보인다
            z = [f, f]
            if tier == 2:
                H = height_of("wall", "a")
                row = min(H.shape[0] - 1, max(0, H.shape[0] - 1 - int(y * atlas.PX)))
                z = [f - 0.007 + H[row, 0] for _ in (-1, 1)]
            edge.append(((s, y, -z[0]), (s, y, z[1]), y))
        for a, b in zip(edge, edge[1:]):
            m.quad("a", [a[0], a[1], b[1], b[0]], [(r[0] + 0.03, a[2]), (r[0] + 0.12, a[2]), (r[0] + 0.12, min(2.49, b[2])), (r[0] + 0.03, min(2.49, b[2]))], X * s)
    m.panel("a", "plain", [(-1, 2.5, -f), (-1, 2.5, f), (1, 2.5, f), (1, 2.5, -f)], [(0.03, 0), (0.12, 0), (0.12, 2), (0.03, 2)], Y)


def dress(m, tier, base=True):
    """벽의 뼈대: 강철은 H형강 기둥과 위아래 채널, 대리석은 기둥 모양 띠와 받침, 처마 몰딩."""
    s = SPEC[tier]
    if tier == 3:
        for q in (-1, 1):
            for z in (-1, 1):
                trim(m, (0.945 * q, 0, z * 0.055), (0.945 * q, 2.5, z * 0.055), X, 0.105, 0.012, 0.003, v0=0)
            trim(m, (0.945 * q, 0, 0), (0.945 * q, 2.5, 0), X, 0.012, 0.10, 0.002, v0=0)
        for z in (-1, 1):
            trim(m, (-0.89, 2.455, z * 0.047), (0.89, 2.455, z * 0.047), Y, 0.085, 0.014, 0.003)
            if base:
                trim(m, (-0.89, 0.045, z * 0.047), (0.89, 0.045, z * 0.047), Y, 0.085, 0.014, 0.003)
    if tier == 4:
        for q in (-1, 1):
            trim(m, (0.925 * q, 0.16, 0), (0.925 * q, 2.32, 0), X, 0.140, 0.116, 0.008)
            trim(m, (0.915 * q, 0.0, 0), (0.916 * q, 0.10, 0), X, 0.170, 0.146, 0.008)
            trim(m, (0.918 * q, 0.10, 0), (0.918 * q, 0.16, 0), X, 0.158, 0.132, 0.018)
            trim(m, (0.918 * q, 2.32, 0), (0.918 * q, 2.36, 0), X, 0.160, 0.134, 0.014)
        trim(m, (-1.002, 2.385, 0), (1.002, 2.385, 0), Y, 0.050, 0.124, 0.010)
        trim(m, (-1.002, 2.456, 0), (1.002, 2.456, 0), Y, 0.090, 0.150, 0.016)
        if base:
            trim(m, (-0.83, 0.065, 0), (0.83, 0.065, 0), Y, 0.130, 0.112, 0.012)


def hard_wall(m, tier):
    faces(m, tier, -1, 1, 0, 2.5)
    wall_ends(m, tier)
    dress(m, tier)


def opening(m, tier, y0, y1):
    """구멍 둘레의 틀. y0가 0이면 문이다."""
    s = SPEC[tier]
    if tier == 2:
        for q in (-1, 1):
            quoins(m, DOOR * q, y0, y1, q)
        for i, (a, b) in enumerate(((-0.93, -0.33), (-0.33, 0.33), (0.33, 0.93))):
            m.beam("a", (a + 0.002, y1 + 0.115, 0), (b - 0.002, y1 + 0.115, 0), Y, 0.23 if i != 1 else 0.25, 0.156 if i != 1 else 0.170, L["plain"], 0.012, ends="plain")
        if y0 > 0:
            m.beam("a", (-0.88, y0 - 0.05, 0), (0.88, y0 - 0.05, 0), Z, 0.200, 0.10, L["plain"], 0.014, ends="plain")
        else:
            m.beam("a", (-0.70, 0.022, 0), (0.70, 0.022, 0), Z, 0.140, 0.044, L["plain"], 0.012, ends="plain")
        return
    fw = s.frame
    for q in (-1, 1):
        trim(m, ((DOOR + fw / 2) * q, y0, 0), ((DOOR + fw / 2) * q, y1, 0), X, fw, s.depth, s.bevel)
    trim(m, (-DOOR - fw, y1 + fw / 2, 0), (DOOR + fw, y1 + fw / 2, 0), Y, fw, s.depth + 0.006, s.bevel)
    if tier == 4:
        trim(m, (-DOOR - fw - 0.03, y1 + fw + 0.018, 0), (DOOR + fw + 0.03, y1 + fw + 0.018, 0), Y, 0.036, 0.172, 0.010)
        trim(m, (0, y1 + 0.004, 0), (0, y1 + fw + 0.01, 0), X, 0.13, 0.165, 0.010)
    if y0 > 0:
        trim(m, (-DOOR - fw - 0.02, y0 - 0.035, 0), (DOOR + fw + 0.02, y0 - 0.035, 0), Z, 0.190, 0.07, s.bevel * 1.5)
    else:
        trim(m, (-0.70, 0.014, 0), (0.70, 0.014, 0), Z, 0.130, 0.028, s.bevel)


def reveal(m, tier, y0, y1):
    """구멍 안쪽 면은 틀이 덮으므로 벽면 위아래의 열린 곳만 막는다(돌은 틀이 얇은 곳이 있어 필요)."""
    f = SPEC[tier].face
    for q in (-1, 1):
        x = (DOOR + 0.012) * q
        m.panel("a", "plain", [(x, y0, -f), (x, y0, f), (x, y1, f), (x, y1, -f)], [(0.03, y0), (0.12, y0), (0.12, y1), (0.03, y1)], -X * q)


def hard_doorway(m, tier):
    for q in (-1, 1):
        faces(m, tier, min(DOOR * q, q), max(DOOR * q, q), 0, DOOR_H)
    faces(m, tier, -1, 1, DOOR_H, 2.5)
    wall_ends(m, tier)
    reveal(m, tier, 0, DOOR_H)
    dress(m, tier, base=False)
    opening(m, tier, 0, DOOR_H)


def hard_window(m, tier):
    for q in (-1, 1):
        faces(m, tier, min(DOOR * q, q), max(DOOR * q, q), SILL, HEAD)
    faces(m, tier, -1, 1, 0, SILL)
    faces(m, tier, -1, 1, HEAD, 2.5)
    wall_ends(m, tier)
    reveal(m, tier, SILL, HEAD)
    dress(m, tier)
    opening(m, tier, SILL, HEAD)


def hard_floor(m, tier):
    m.panel("b", "floor", [(-1, 0, -1), (1, 0, -1), (1, 0, 1), (-1, 0, 1)], [(0, 0), (2, 0), (2, 2), (0, 2)], Y)
    m.panel("b", "floor", [(-1, -0.17, -1), (1, -0.17, -1), (1, -0.17, 1), (-1, -0.17, 1)], [(0, 0), (2, 0), (2, 2), (0, 2)], -Y)
    for s in (-1, 1):
        for ax, o in ((X, Z), (Z, X)):
            P = [(-ax + o * s * 0.999 + Y * y) if i in (0, 3) else (ax + o * s * 0.999 + Y * y) for i, y in enumerate((-0.17, -0.17, 0, 0))]
            m.panel("b", "tread", P, [(0, 0.155), (2, 0.155), (2, 0.325), (0, 0.325)], o * s)
    if tier == 3:
        for s in (-1, 1):
            for ax, o in ((X, Z), (Z, X)):
                trim(m, -ax * 0.995 + o * s * 0.993 - Y * 0.101, ax * 0.995 + o * s * 0.993 - Y * 0.101, Y, 0.196, 0.018, 0.003, "b")
        for x in (-0.5, 0, 0.5):
            trim(m, (x, -0.185, -0.98), (x, -0.185, 0.98), X, 0.08, 0.03, 0.003, "b")
    if tier == 4:
        for s in (-1, 1):
            for ax, o in ((X, Z), (Z, X)):
                trim(m, -ax * 0.998 + o * s * 0.985 - Y * 0.030, ax * 0.998 + o * s * 0.985 - Y * 0.030, Y, 0.056, 0.040, 0.012, "b")


def hard_stair(m, tier):
    nose, bev = {2: (0.075, 0.014), 3: (0.022, 0.004), 4: (0.045, 0.012)}[tier]
    hw = 0.90
    r = L["tread"]
    for i in range(STEPS):
        top, z = RISE * (i + 1), RUN * i
        row = (i % 3) * 0.16
        # 디딤판: 윗면은 tread 그림을 가로로, 앞 모서리는 깎는다
        y1, z0, z1 = top, z - 0.012, z + RUN
        uv = lambda x, v: (r[0] + x + 1, r[1] + min(0.478, row + v))
        P = lambda x, y, zz: (x, y, zz)
        rows = [((y1, z1), Y, 0.158), ((y1, z0 + bev), Y, 0.0 + bev), ((y1 - bev, z0), -Z, 0.0), ((y1 - nose, z0), -Z, 0.05), ((y1 - nose, z + 0.012), -Y, 0.07)]
        for (a, na, va), (b, nb, vb) in zip(rows, rows[1:]):
            m.quad("b", [P(-hw, *a), P(hw, *a), P(hw, *b), P(-hw, *b)], [uv(-hw, va), uv(hw, va), uv(hw, vb), uv(-hw, vb)], [na, na, nb, nb])
        for s in (-1, 1):
            m.panel("b", "plain", [(hw * s, y1 - nose, z0), (hw * s, y1, z0), (hw * s, y1, z1), (hw * s, y1 - nose, z1)],
                    [(0.01, i * 0.25), (0.01 + nose, i * 0.25), (0.01 + nose, i * 0.25 + 0.23), (0.01, i * 0.25 + 0.23)], X * s)
        # 앞막이
        b0 = RISE * i
        m.panel("a", "wall", [(-0.88, b0, z + 0.010), (0.88, b0, z + 0.010), (0.88, top - nose, z + 0.010), (-0.88, top - nose, z + 0.010)],
                [(0.12, b0), (1.88, b0), (1.88, top - nose), (0.12, top - nose)], -Z)
        for s in (-1, 1):
            m.panel("a", "wall", [(0.88 * s, 0, z + 0.010), (0.88 * s, 0, z + RUN + 0.010), (0.88 * s, top - nose, z + RUN + 0.010), (0.88 * s, top - nose, z + 0.010)],
                    [(z, 0), (z + RUN, 0), (z + RUN, top - nose), (z, top - nose)], X * s)
    m.panel("a", "wall", [(-0.88, 0, 1.995), (0.88, 0, 1.995), (0.88, 2.5 - nose, 1.995), (-0.88, 2.5 - nose, 1.995)], [(0.12, 0), (1.88, 0), (1.88, 2.45), (0.12, 2.45)], Z)
    if tier == 3:
        for s in (-1, 1):
            trim(m, (0.892 * s, 0.10, 0.02), (0.892 * s, 2.5 - 0.17, 1.92), np.cross(X, np.array((0, 2.23, 1.90)) / math.hypot(2.23, 1.90)), 0.14, 0.014, 0.003)


def hard_roof(m, tier):
    d = np.array((0, TOP - EAVE, 2.0))
    d /= np.linalg.norm(d)
    n = np.array((0, d[2], -d[1]))
    full = 2.0 / d[2]
    at = lambda x, s, h=0.0: np.array((x, EAVE, -1.0)) + d * s + n * h
    if tier == 2:
        wood_ceiling(m)
    else:
        m.panel("a", "wall", [(-1, 0, -1), (1, 0, -1), (1, 0, 1), (-1, 0, 1)], [(0, 0.2), (2, 0.2), (2, 2.2), (0, 2.2)], -Y)
    gable(m, "a", "wall")
    if tier == 2:
        # 얇게 쪼갠 돌기와를 어긋나게 겹친다
        rows = 9
        for r in range(rows):
            s0, s1 = full * r / rows - 0.03, full * (r + 1) / rows + 0.05
            e = [-1.0]
            while e[-1] < 0.86:
                e.append(min(1.0, e[-1] + (m.rng.uniform(0.10, 0.16) if (r % 2 and len(e) == 1) else m.rng.uniform(0.20, 0.30))))
            e[-1] = 1.0
            for x0, x1 in zip(e, e[1:]):
                a, b = s0 + m.rng.uniform(-0.018, 0.012), s1
                h = 0.030 + m.rng.uniform(-0.004, 0.006)
                t = m.rng.uniform(-0.004, 0.004)
                g = 0.003
                P = [at(x0 + g, a, h + t), at(x1 - g, a, h - t), at(x1 - g, b, 0.002), at(x0 + g, b, 0.002)]
                q = L["plain"]
                v = m.rng.uniform(0, 2.1)
                k = 0.15 / 0.30
                U = [(q[0] + 0.005, q[1] + v), (q[0] + 0.005 + (x1 - x0) * k, q[1] + v), (q[0] + 0.005 + (x1 - x0) * k, q[1] + v + (b - a) * k), (q[0] + 0.005, q[1] + v + (b - a) * k)]
                mt = "a" if m.rng.random() < 0.55 else "b"
                m.quad(mt, P, U, n + m.rng.normal(0, 0.02, 3))
                if m.lite:
                    continue
                m.quad(mt, [P[0], P[1], P[1] - n * 0.026, P[0] - n * 0.026], [U[0], U[1], (U[1][0], U[1][1] + 0.013), (U[0][0], U[0][1] + 0.013)], -d)
        m.beam("w", (-1, 0.07, -0.985), (1, 0.07, -0.985), Y, 0.14, 0.11, L["planks"][1], 0.012, segs=3, jitter=0.002)
        m.beam("a", (-1, TOP + 0.005, 0.985), (1, TOP + 0.005, 0.985), Z, 0.17, 0.07, L["plain"], 0.014, ends="plain")
    elif tier == 3:
        # 골함석: 폭 2m에 물결 16개. 두 장이 가운데서 겹친다
        waves, k = 16, 2 if m.lite else 6
        xs = np.linspace(-1, 1, waves * k + 1)
        amp = 0.018
        r = L["wall"]
        for j, (s0, s1, lift) in enumerate(((-0.05, full * 0.53, 0.022), (full * 0.50, full + 0.02, 0.030))):
            for x0, x1 in zip(xs, xs[1:]):
                P, N, T = [], [], []
                for x, s in ((x0, s0), (x1, s0), (x1, s1), (x0, s1)):
                    ph = math.pi * waves * (x + 1)
                    P.append(at(x, s, lift + amp * math.cos(ph)))
                    v = n + X * amp * math.pi * waves * math.sin(ph)
                    N.append(v / np.linalg.norm(v))
                    T.append((r[0] + x + 1, r[1] + 0.95 + (s - s0) * 0.8 if j == 0 else r[1] + 0.02 + (s - s0) * 0.8))
                m.quad("a", P, T, N)
                if m.lite:
                    continue
                m.quad("a", [P[0], P[1], P[1] - n * 0.004, P[0] - n * 0.004], [T[0], T[1], T[1], T[0]], -d)
        trim(m, (-1, 0.08, -0.985), (1, 0.08, -0.985), Y, 0.15, 0.05, 0.004)
        trim(m, (-1, TOP + 0.02, 0.985), (1, TOP + 0.02, 0.985), Z, 0.16, 0.035, 0.006)
    else:
        # 넓은 대리석 기와와 이음매를 덮는 둥근 골
        r = L["wall"]
        rows = 4
        for i in range(rows):
            s0, s1 = full * i / rows - 0.03, full * (i + 1) / rows + 0.02
            P = [at(-1, s0, 0.034), at(1, s0, 0.034), at(1, s1, 0.010), at(-1, s1, 0.010)]
            v = 0.5 * i + 0.01
            m.quad("a", P, [(r[0], v), (r[0] + 2, v), (r[0] + 2, v + 0.48), (r[0], v + 0.48)], n)
            m.quad("a", [P[0], P[1], P[1] - n * 0.03, P[0] - n * 0.03], [(L["plain"][0] + 0.02, 0), (L["plain"][0] + 0.02, 2), (L["plain"][0] + 0.05, 2), (L["plain"][0] + 0.05, 0)], -d)
        for x in np.linspace(-0.875, 0.875, 8):
            if m.lite:
                e = [at(x + q, s, h) for q, h in ((-0.032, 0.012), (0, 0.055), (0.032, 0.012)) for s in (0, full)]
                for q in (0, 2):
                    m.quad("a", [e[q], e[q + 2], e[q + 3], e[q + 1]], [(L["plain"][0] + 0.02 + 0.03 * q + k * 0.05, v) for k, v in ((0, 0), (1, 0), (1, 2.1), (0, 2.1))], n + X * (q - 1) * 0.8)
                m.rng.uniform(0, 1.8, rows)
                continue
            for i in range(rows):
                s0, s1 = full * i / rows - 0.035, full * (i + 1) / rows + 0.02
                v0 = m.rng.uniform(0, 1.8)
                ring = []
                for j in range(6):
                    t = math.pi * j / 5
                    nn = X * -math.cos(t) + n * math.sin(t)
                    ring.append((at(x, s0, 0.024) + nn * 0.034, at(x, s1, 0.004) + nn * 0.030, nn, L["plain"][0] + 0.02 + j * 0.022))
                for a, b in zip(ring, ring[1:]):
                    m.quad("a", [a[0], b[0], b[1], a[1]], [(a[3], v0), (b[3], v0), (b[3], v0 + s1 - s0), (a[3], v0 + s1 - s0)], [a[2], b[2], b[2], a[2]])
                c = at(x, s0, 0.024)
                for a, b in zip(ring, ring[1:]):
                    m.tri("a", [c, a[0], b[0]], [-d] * 3, [(L["plain"][0] + 0.08, v0), (a[3], v0 + 0.03), (b[3], v0 + 0.03)])
        trim(m, (-1, 0.035, -0.975), (1, 0.035, -0.975), Y, 0.07, 0.11, 0.012)
        trim(m, (-1, 0.105, -0.985), (1, 0.105, -0.985), Y, 0.075, 0.15, 0.022)
        trim(m, (-1, TOP + 0.02, 0.985), (1, TOP + 0.02, 0.985), Z, 0.17, 0.06, 0.018)


WOOD = {"floor": wood_floor, "wall": wood_wall, "doorway": wood_doorway, "window": wood_window, "stair": wood_stair, "roof": wood_roof}
HARD = {"floor": hard_floor, "wall": hard_wall, "doorway": hard_doorway, "window": hard_window, "stair": hard_stair, "roof": hard_roof}


def main(only):
    table = []
    for p, piece in enumerate(WOOD):
        for tier in TIERS:
            name = f"build_{piece}_{tier}"
            if only and not any(o in name for o in only):
                continue
            near = None
            for far in (False, True):
                m = Model(100 * p + tier)
                m.lite = far
                if tier == 1:
                    WOOD[piece](m)
                else:
                    HARD[piece](m, tier)
                if far and near.count() <= FAR_LIMIT:
                    continue                                # 가까운 모델이 이미 가볍다
                assert near is None or sorted(m.groups) == sorted(near.groups), name
                near = near or m
                m.write(name + "_far" * far)
                table.append((name + "_far" * far, "".join(sorted(m.groups)), m.count()))
    for t in range(4):
        name = f"build_chest_{t + 1}"
        if only and not any(o in name for o in only):
            continue
        for far in (False, True):
            m = Model(900 + t)
            m.lite = far
            chest(m, t)
            m.write(name + "_far" * far)
            table.append((name + "_far" * far, "".join(sorted(m.groups)), m.count()))
    for row in table:
        print("PART %-18s %-4s %5d" % row)


if __name__ == "__main__":
    main(sys.argv[1:])
