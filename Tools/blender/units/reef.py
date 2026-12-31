"""바닷속 군락(산호, 해면, 말미잘, 해초, 잔돌)의 모델과 무늬 그림을 만든다. Blender 없이 numpy만 쓴다.

가까운 판과 먼 판(_lod1)을 쓴다. 산호와 해면은 코앞에서 보는 고운 판(_hi)도 있다. 고운 판은 가까운 판과 같은 모양을 잘게 나눈 것이다. UV는 그림 좌표가 아니다. MG/SeaGarden 셰이더가 이렇게 읽는다.
  u = 끝에 가까운 정도(0 밑동, 1 끝). 끝 색과 흔들림에 쓴다.
  v = 부위(0 산 것, 1 돌, 0.5 어두운 속).
실행: python3 reef.py <Assets/_Project/Resources 폴더>
"""
import hashlib
import os
import re
import sys

import numpy as np
from PIL import Image

UP = np.array([0.0, 1.0, 0.0])


class Model:
    """점, 노멀, UV, 삼각형을 모은다. detail이 0이면 먼 판, 2면 코앞에서 보는 고운 판이다."""

    def __init__(self, seed, detail):
        self.rng = np.random.default_rng(seed)
        self.fine = np.random.default_rng(seed + 5000)  # 고운 판에만 쓰는 난수. 모양의 난수를 밀지 않는다
        self.detail = detail
        self.v, self.n, self.t, self.f, self.count = [], [], [], [], 0

    def add(self, points, uv, faces, lift=0.0):
        """점 묶음을 더한다. 같은 자리의 점은 노멀을 고르게 한다. lift는 노멀을 위로 눕히는 정도다."""
        p, f = np.asarray(points, float), np.asarray(faces, int)
        face = np.cross(p[f[:, 1]] - p[f[:, 0]], p[f[:, 2]] - p[f[:, 0]])
        n = np.zeros_like(p)
        for k in range(3):
            np.add.at(n, f[:, k], face)
        _, inverse = np.unique(np.round(p * 1e5).astype(int), axis=0, return_inverse=True)
        total = np.zeros((inverse.max() + 1, 3))
        np.add.at(total, inverse.ravel(), n)
        n = total[inverse.ravel()]
        n /= np.linalg.norm(n, axis=1)[:, None] + 1e-12
        n = n * (1 - lift) + UP * lift
        n /= np.linalg.norm(n, axis=1)[:, None] + 1e-12
        self.v.append(p)
        self.n.append(n)
        self.t.append(np.asarray(uv, float))
        self.f.append(f + self.count)
        self.count += len(p)

    def tube(self, path, radii, tips, sides=5, close=True, part=0.0):
        """휘어진 막대. close면 끝을 둥글게 닫는다."""
        path = [np.asarray(p, float) for p in path]
        radii, tips = list(radii), list(tips)
        if self.detail == 2:
            path, radii, tips = self.refine(path, radii, tips)
            sides = round(sides * 1.7) + 1
            if close:  # 끝을 반구로 둥글린다
                along = path[-1] - path[-2]
                along /= np.linalg.norm(along)
                end, wide = path[-1], radii[-1]
                for turn in (0.45, 0.85, 1.2):
                    path.append(end + along * wide * 1.1 * np.sin(turn))
                    radii.append(wide * np.cos(turn))
                    tips.append(tips[-1])
        if close:
            along = path[-1] - path[-2]
            path.append(path[-1] + along / np.linalg.norm(along) * radii[-1] * 0.7)
            radii.append(radii[-1] * 0.05)
            tips.append(tips[-1])
        pts, uv, faces = [], [], []
        side = None
        for i, p in enumerate(path):
            along = path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]
            along /= np.linalg.norm(along)
            side = np.cross(along, [0.31, 0.1, 0.95]) if side is None else side - along * (side @ along)
            side /= np.linalg.norm(side)
            up = np.cross(along, side)
            for s in range(sides):
                b = 2 * np.pi * s / sides
                pts.append(p + radii[i] * (np.cos(b) * side + np.sin(b) * up))
                uv.append((tips[i], part))
        for i in range(len(path) - 1):
            for s in range(sides):
                a, b = i * sides + s, i * sides + (s + 1) % sides
                faces += [(a, b, a + sides), (b, b + sides, a + sides)]
        self.add(pts, uv, faces)

    def refine(self, path, radii, tips, between=2):
        """마디 사이를 부드러운 곡선으로 나누고 굵기를 조금씩 흔든다."""
        n = len(path)
        p = np.array(path)
        ends = np.vstack([2 * p[0] - p[1], p, 2 * p[-1] - p[-2]])
        out, wide, tip = [], [], []
        for i in range(n - 1):
            a, b, c, e = ends[i:i + 4]
            for j in range(between):
                t = j / between
                out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - e) * t * t + (3 * b - a - 3 * c + e) * t ** 3))
                wide.append((radii[i] + (radii[i + 1] - radii[i]) * t) * (1 + (self.fine.uniform(-0.09, 0.09) if i or j else 0)))
                tip.append(tips[i] + (tips[i + 1] - tips[i]) * t)
        return out + [p[-1]], wide + [radii[-1]], tip + [tips[-1]]

    def dome(self, center, size, rough=0.1, rings=8, sides=16, part=0.0, lobes=2.5, below=0.35):
        """울퉁불퉁한 반구. 밑은 below만큼 모래에 묻힌다."""
        center, size = np.asarray(center, float), np.asarray(size, float)
        waves = [(self.rng.normal(size=3) * lobes, self.rng.uniform(0, 6.28)) for _ in range(5)]
        ripples = []
        if self.detail == 2:
            rings, sides = round(rings * 1.8), round(sides * 1.8)
            ripples = [(self.fine.normal(size=3) * lobes * 3.2, self.fine.uniform(0, 6.28)) for _ in range(5)]
        pts, uv, faces = [], [], []
        for r in range(rings + 1):
            a = (np.pi * 0.5 + below) * r / rings
            for s in range(sides):
                b = 2 * np.pi * s / sides
                d = np.array([np.sin(a) * np.cos(b), np.cos(a), np.sin(a) * np.sin(b)])
                k = 1 + rough * sum(np.sin(w @ d + q) for w, q in waves) / 2.2
                k += (0.004 + rough * 0.07) * sum(np.sin(w @ d + q) for w, q in ripples)
                pts.append(center + d * size * k)
                uv.append((np.clip(np.cos(a), 0, 1) ** 1.5, part))
        for r in range(rings):
            for s in range(sides):
                a, b = r * sides + s, r * sides + (s + 1) % sides
                if r > 0:
                    faces.append((a, b, a + sides))
                faces.append((b, b + sides, a + sides))
        self.add(pts, uv, faces)

    def stick(self, path, thick, tip):
        """세모 단면의 짧은 막대. 고운 판에서도 더 나누지 않는다."""
        keep, self.detail = self.detail, 1
        self.tube(path, [thick, thick * 0.55], [tip, min(1, tip + 0.2)], 3)
        self.detail = keep

    def blade(self, root, lean, height, width, steps, curl=0.0, tip0=0.0, tip1=1.0, belly=0.0, lift=0.7):
        """얇은 잎 한 장. 셰이더가 양면으로 그린다."""
        root, lean = np.asarray(root, float), np.asarray(lean, float)
        across = np.cross(lean if np.linalg.norm(lean) > 1e-6 else [1, 0, 0], UP)
        across /= np.linalg.norm(across)
        turn = self.rng.uniform(-0.8, 0.8)
        pts, uv, faces = [], [], []
        for i in range(steps + 1):
            k = i / steps
            mid = root + UP * height * (k - 0.25 * k * k * np.linalg.norm(lean)) + lean * height * (k * k + curl * np.sin(k * 5))
            twist = turn * k
            side = across * np.cos(twist) + np.cross(UP, across) * np.sin(twist)
            w = width * (1 - k ** 3 * 0.85) if belly == 0 else width * (np.sin(np.pi * (0.12 + 0.86 * k)) ** 0.8)
            pts += [mid - side * w / 2, mid + side * w / 2]
            uv += [(tip0 + (tip1 - tip0) * k, 0)] * 2
            if i:
                a = 2 * i - 2
                faces += [(a, a + 1, a + 2), (a + 1, a + 3, a + 2)]
        self.add(pts, uv, faces, lift)

    def write(self, path):
        """OBJ로 쓴다."""
        v, n, t, f = np.vstack(self.v), np.vstack(self.n), np.vstack(self.t), np.vstack(self.f)
        # Unity는 OBJ를 읽을 때 x를 뒤집고 감는 방향도 함께 바꾸므로 그대로 쓴다.
        with open(path, 'w', newline='\n') as out:
            out.write('# reef.py\no %s\n' % os.path.basename(path)[:-4])
            out.writelines('v %.4f %.4f %.4f\n' % tuple(r) for r in v)
            out.writelines('vt %.3f %.3f\n' % tuple(r) for r in t)
            out.writelines('vn %.3f %.3f %.3f\n' % tuple(r) for r in n)
            out.writelines('f %d/%d/%d %d/%d/%d %d/%d/%d\n' % (a, a, a, b, b, b, c, c, c) for a, b, c in f + 1)
        return len(f), v.min(0), v.max(0)


def flat(angle):
    return np.array([np.cos(angle), 0.0, np.sin(angle)])


# ── 종류 ────────────────────────────────────────────────────────────────────

def footing(m, size):
    """산호가 붙어 자란 돌."""
    d = m.detail
    m.dome((0, -0.03, 0), (size, size * 0.42, size * 0.85), 0.22, 4 if d else 2, 9 if d else 6, part=1.0)


def staghorn(m):
    """가지 산호. 밑동에서 여러 가지가 비스듬히 솟고, 가지마다 잔가지가 난다."""
    d, r = m.detail, m.rng
    footing(m, 0.20)
    for i in range(13 if d else 11):
        a = i * 2.4 + r.uniform(-0.3, 0.3)
        out = r.uniform(0.15, 1.0)
        way = flat(a) * out + UP * r.uniform(0.75, 1.15)
        way /= np.linalg.norm(way)
        length = r.uniform(0.34, 0.56)
        bend = flat(a + r.uniform(-1, 1)) * 0.06
        root = flat(a) * 0.09 * out + UP * 0.03
        steps = 4 if d else 2
        path = [root + way * length * k + (bend + UP * 0.10 * out) * k * k for k in np.linspace(0, 1, steps + 1)]
        thick = 0.024 if d else 0.029
        m.tube(path, np.linspace(thick, thick * 0.52, steps + 1), np.linspace(0, 1, steps + 1) ** 2, 5 if d else 3, close=bool(d))
        for j in range(4 if d else 2):
            k = r.uniform(0.3, 0.88)
            at = path[0] + (path[-1] - path[0]) * k + bend * k * (k - 1)
            twig = way * 0.75 + flat(r.uniform(0, 6.28)) * 0.75 + UP * 0.25
            twig /= np.linalg.norm(twig)
            reach = r.uniform(0.09, 0.19)
            m.tube([at, at + twig * reach * 0.55, at + twig * reach + UP * 0.02][::1 if d else 2],
                   [thick * 0.66, thick * 0.55, thick * 0.40][::1 if d else 2], [k * k * 0.5, 0.6, 1][::1 if d else 2],
                   4 if d else 3, close=bool(d))


def table(m):
    """탁자 산호. 기둥 위에 얇고 물결치는 판 두 장."""
    d, r = m.detail, m.rng
    footing(m, 0.17)
    for at, radius, high in (((0, 0), 0.62, 0.36), ((0.30, 0.16), 0.36, 0.52)):
        rings, sides = ((10, 84) if d == 2 else (6, 34)) if d else (2, 15)
        phase = r.uniform(0, 6.28, 3)
        for under in (0, 1):
            pts, uv, faces = [], [], []
            for i in range(rings + 1):
                k = i / rings
                for s in range(sides):
                    b = 2 * np.pi * s / sides
                    edge = 1 + 0.10 * np.sin(3 * b + phase[0]) + 0.06 * np.sin(7 * b + phase[1]) + 0.03 * np.sin(13 * b + phase[2]) * bool(d)
                    if d == 2:  # 가장자리에 자라나는 잔가지
                        edge += 0.022 * k ** 6 * np.sin(29 * b + phase[0]) + 0.018 * k ** 6 * np.sin(42 * b)
                    rad = radius * k * edge
                    y = high + 0.10 * k * k * radius / 0.6 + 0.016 * np.sin(9 * b + phase[1]) * k
                    if under:
                        y = max(0.0, y - 0.018 - (high - 0.02) * (1 - k) ** 5 * 1.0)
                        rad = max(rad, 0.05 * radius / 0.6)
                    pts.append((at[0] * (1 - under * (1 - k) ** 4) + rad * np.cos(b), y, at[1] * (1 - under * (1 - k) ** 4) + rad * np.sin(b)))
                    uv.append(((k ** 5) if not under else k ** 5 * 0.7, 0.0 if not under else 0.25))
            for i in range(rings):
                for s in range(sides):
                    a, b = i * sides + s, i * sides + (s + 1) % sides
                    quad = [(a, b, a + sides), (b, b + sides, a + sides)]
                    faces += [q[::-1] for q in quad] if under else quad
            m.add(pts, uv, faces)


def brain(m):
    """뇌산호. 골은 셰이더의 무늬로 판다."""
    d = m.detail
    m.dome((0, 0.02, 0), (0.42, 0.36, 0.40), 0.05, 9 if d else 4, 20 if d else 9)


def lobes(m):
    """덩이 산호. 돌 둘레에 크고 작은 덩이가 겹친다."""
    d, r = m.detail, m.rng
    footing(m, 0.42)
    for i in range(9):
        a = i * 2.4
        far = 0.34 * np.sqrt(i / 9)
        s = r.uniform(0.13, 0.22) * (1.15 - far)
        m.dome(flat(a) * far + UP * (0.20 - far * 0.42), (s, s * r.uniform(0.9, 1.4), s), 0.06, 6 if d else 2, 11 if d else 6)


def fan(m):
    """부채 산호. 한 평면에서 촘촘히 갈라진다."""
    d, r = m.detail, m.rng
    footing(m, 0.13)

    def grow(at, angle, length, thick, level, tip):
        steps = 2 if d and level < 2 else 1
        path = [at]
        for k in range(steps):
            angle += r.uniform(-0.13, 0.13)
            path.append(path[-1] + np.array([np.sin(angle), np.cos(angle), r.uniform(-0.10, 0.10)]) * length / steps)
        m.tube(path, np.linspace(thick, thick * 0.72, len(path)), np.linspace(tip, tip + 0.2, len(path)), 3, close=False)
        if d == 2 and level > 1:  # 가지 옆으로 짧은 잔가지가 돋아 그물처럼 보인다
            way = path[-1] - path[0]
            for k in (0.3, 0.72):
                side = 1 if m.fine.uniform() < 0.5 else -1
                twig = angle + side * m.fine.uniform(0.7, 1.05)
                root = path[0] + way * k
                reach = m.fine.uniform(0.022, 0.05)
                end = root + np.array([np.sin(twig), np.cos(twig), m.fine.uniform(-0.15, 0.15)]) * reach
                pts = [root, end]
                m.stick(pts, thick * 0.5, tip + 0.2)
        if level < (5 if d else 3):
            spread = r.uniform(0.26, 0.44)
            for sign in (-1, 1):
                grow(path[-1], angle * 0.94 + sign * spread, length * r.uniform(0.74, 0.92), thick * 0.72, level + 1, min(1, tip + 0.2))

    for start in (-0.42, 0.05, 0.5):
        grow(np.array([start * 0.06, 0.0, 0.0]), start, 0.20 if d else 0.27, 0.017 if d else 0.022, 0, 0.0)


def tubes(m):
    """대롱 해면. 위가 열려 속이 어둡다."""
    d, r = m.detail, m.rng
    footing(m, 0.17)
    for i in range(8):
        a = i * 2.4
        root = flat(a) * 0.05 * np.sqrt(i)
        high, wide = r.uniform(0.22, 0.60) * (1 - i * 0.04), r.uniform(0.042, 0.062)
        lean = flat(a) * r.uniform(0.02, 0.16)
        steps, sides = (5, 10) if d else (2, 5)
        wide_sides = round(sides * 1.7) + 1 if d == 2 else sides  # tube가 고운 판에서 나누는 수와 같다
        path = [root + UP * high * k + lean * k * k for k in np.linspace(0, 1, steps + 1)]
        bulge = [wide * (0.68 + 0.36 * np.sin(k * 2.3) + 0.05 * np.sin(k * 9 + i)) for k in np.linspace(0, 1, steps + 1)]
        m.tube(path, bulge, np.linspace(0, 1, steps + 1) ** 3, sides, close=False)
        top = path[-1]
        inner = [bulge[-1], bulge[-1] * 0.72, bulge[-1] * 0.5]
        sides = wide_sides
        along = path[-1] - path[-2]
        along /= np.linalg.norm(along)
        rim = [top, top - along * 0.012, root + UP * high * 0.55 + lean * 0.55 ** 2]  # 기운 대롱의 가운데를 따라 내려간다
        side = np.array([1.0, 0, 0]) - along * along[0]
        side /= np.linalg.norm(side)
        up = np.cross(side, along)  # 입구를 대롱이 기운 만큼 기울여 벽 끝과 맞춘다
        pts, uv, faces = [], [], []
        for p, w, part in zip(rim, inner, (0.0, 0.5, 0.5)):
            for s in range(sides):
                b = 2 * np.pi * s / sides
                pts.append(p + w * (np.cos(b) * side + np.sin(b) * up))
                uv.append((1.0 if part == 0 else 0.0, part))
        for k in range(2):
            for s in range(sides):
                a0, b0 = k * sides + s, k * sides + (s + 1) % sides
                faces += [(a0, b0, a0 + sides), (b0, b0 + sides, a0 + sides)]
        m.add(pts, uv, faces)


def fingers(m):
    """손가락 산호. 뭉툭한 가지가 빽빽하다."""
    d, r = m.detail, m.rng
    footing(m, 0.26)
    for i in range(19 if d else 12):
        a = i * 2.4
        far = 0.062 * np.sqrt(i)
        root = flat(a) * far + UP * 0.02
        high = r.uniform(0.16, 0.32) * (1.15 - far * 1.6)
        lean = flat(a) * far * 0.8
        steps = 3 if d else 1
        path = [root + UP * high * k + lean * k for k in np.linspace(0, 1, steps + 1)]
        w = r.uniform(0.030, 0.043) * (1 if d else 1.2)
        m.tube(path, [w * (0.85 + 0.25 * k) for k in np.linspace(0, 1, steps + 1)], np.linspace(0, 1, steps + 1) ** 2, 7 if d else 4)


def anemone(m):
    """말미잘. 촉수가 물결에 흔들린다."""
    d, r = m.detail, m.rng
    m.dome((0, -0.01, 0), (0.13, 0.10, 0.13), 0.05, 3 if d else 2, 9 if d else 6, part=0.25)
    count = 62 if d else 24
    for i in range(count):
        a, k = i * 2.4, np.sqrt((i + 0.5) / count)
        root = flat(a) * 0.115 * k + UP * (0.085 - 0.06 * k * k)
        way = flat(a) * k * 1.1 + UP * (1.1 - 0.5 * k)
        way /= np.linalg.norm(way)
        length = r.uniform(0.10, 0.17)
        path = [root, root + way * length * 0.55, root + way * length + UP * 0.03]
        thick = 0.0085 if d else 0.013
        m.tube(path if d else path[::2], ([thick, thick * 0.8, thick * 0.9] if d else [thick, thick * 0.8]),
               ([0, 0.5, 1] if d else [0, 1]), 4 if d else 3, close=bool(d))


def grass(m):
    """바다풀. 폭 0.6m 한 포기에 가는 잎이 모여 난다."""
    d, r = m.detail, m.rng
    for i in range(36 if d else 15):
        root = flat(r.uniform(0, 6.28)) * 0.30 * np.sqrt(r.uniform())
        lean = flat(r.uniform(0, 6.28)) * r.uniform(0.05, 0.42)
        m.blade(root - UP * 0.02, lean, r.uniform(0.26, 0.58), 0.019 if d else 0.038, 4 if d else 2)


def weed(m):
    """덤불 해조. 줄기마다 작은 잎이 어긋나게 난다."""
    d, r = m.detail, m.rng
    for i in range(8 if d else 5):
        a = i * 2.4
        lean = flat(a) * r.uniform(0.12, 0.45)
        high = r.uniform(0.35, 0.72)
        root = flat(a) * 0.05
        spots = np.linspace(0, 1, 4 if d else 2)
        path = [root + UP * high * k + lean * high * k * k for k in spots]
        m.tube(path, np.linspace(0.007, 0.003, len(path)), spots, 3, close=False)
        for j in range(13 if d else 5):
            k = 0.15 + 0.85 * j / (12 if d else 4)
            at = root + UP * high * k + lean * high * k * k
            m.blade(at, flat(j * 2.4 + i) * r.uniform(0.7, 1.3), r.uniform(0.07, 0.12) * (1 if d else 1.7),
                    0.034 if d else 0.07, 2 if d else 1, tip0=k * 0.8, tip1=min(1, k * 0.8 + 0.2), belly=1 if d else 0, lift=0.5)


def kelp(m):
    """키 큰 갈조. 줄기를 따라 긴 잎이 늘어선다. 높이 약 3m."""
    d, r = m.detail, m.rng
    footing(m, 0.16)
    for i in range(4 if d else 3):
        a = i * 1.7
        lean = flat(a) * r.uniform(0.03, 0.12)
        high = r.uniform(2.1, 3.1)
        root = flat(a) * 0.08
        spots = np.linspace(0, 1, 7 if d else 3)
        path = [root + UP * high * k + lean * high * k + flat(k * 4 + i) * 0.07 * k for k in spots]
        m.tube(path, np.linspace(0.014, 0.006, len(path)), spots, 4 if d else 3, close=False)
        blades = 20 if d else 10
        for j in range(blades):
            k = 0.10 + 0.90 * j / (blades - 1)
            at = root + UP * high * k + lean * high * k + flat(k * 4 + i) * 0.07 * k
            m.blade(at, flat(j * 2.4 + i) * r.uniform(0.8, 1.5), r.uniform(0.45, 0.80), 0.062 if d else 0.10,
                    4 if d else 2, curl=0.05, tip0=k * 0.85, tip1=min(1, k * 0.85 + 0.15), belly=1, lift=0.4)


def rubble(m):
    """이끼와 석회조가 낀 잔돌 무리."""
    d, r = m.detail, m.rng
    for i in range(7 if d else 5):
        a = i * 2.4
        s = r.uniform(0.07, 0.20) * (1.1 - i * 0.07)
        m.dome(flat(a) * 0.17 * np.sqrt(i) + UP * s * 0.1, (s, s * r.uniform(0.55, 0.85), s * r.uniform(0.7, 1)), 0.20,
               4 if d else 2, 8 if d else 5, part=1.0, lobes=2.0)


def star(m):
    """불가사리."""
    d = m.detail
    sides, rings = 20 if d else 10, 3 if d else 1
    pts, uv, faces = [(0, 0.034, 0)], [(0, 0)], []
    for i in range(1, rings + 1):
        k = i / rings
        for s in range(sides):
            b = 2 * np.pi * s / sides
            arm = 0.5 + 0.5 * np.cos(5 * b)
            rad = k * (0.045 + 0.105 * arm ** 1.6)
            pts.append((rad * np.cos(b), 0.034 * (1 - k ** 2.2) + 0.002, rad * np.sin(b)))
            uv.append((k * arm, 0))
    for s in range(sides):
        faces.append((0, 1 + (s + 1) % sides, 1 + s))
        for i in range(rings - 1):
            a, b = 1 + i * sides + s, 1 + i * sides + (s + 1) % sides
            faces += [(a, b, a + sides), (b, b + sides, a + sides)]
    m.add(pts, uv, faces)


def urchin(m):
    """성게."""
    d, r = m.detail, m.rng
    m.dome((0, 0.04, 0), (0.055, 0.05, 0.055), 0.0, 4 if d else 2, 9 if d else 5, below=0.9)
    count = 70 if d else 26
    for i in range(count):
        y = 1 - 1.25 * (i + 0.5) / count
        way = flat(i * 2.4) * np.sqrt(max(0, 1 - y * y)) + UP * y
        root = way * 0.045 + UP * 0.04
        m.tube([root, root + way * r.uniform(0.08, 0.14)], [0.0042 if d else 0.007, 0.0008], [0.3, 1], 3, close=False)


KINDS = dict(staghorn=staghorn, table=table, brain=brain, lobes=lobes, fan=fan, tubes=tubes, fingers=fingers,
             anemone=anemone, grass=grass, weed=weed, kelp=kelp, rubble=rubble, star=star, urchin=urchin)


# 코앞에서 보는 고운 판도 만드는 종류
CLOSE = ('staghorn', 'table', 'brain', 'lobes', 'fan', 'tubes', 'fingers')


# ── 무늬 그림 ─────────────────────────────────────────────────────────────────

def blur(a, s):
    """되풀이되는 그림을 흐린다."""
    f = np.fft.fftfreq(len(a)) * 2 * np.pi
    g = np.exp(-0.5 * s * s * (f[:, None] ** 2 + f[None] ** 2))
    return np.real(np.fft.ifft2(np.fft.fft2(a) * g))


def level(a, low=1, high=99):
    lo, hi = np.percentile(a, (low, high))
    return np.clip((a - lo) / (hi - lo), 0, 1)


def picture(path, size=512):
    """R 폴립 알갱이, G 뇌산호의 골, B 얼룩. 셋 다 높이로도 쓴다."""
    rng = np.random.default_rng(77)
    # 폴립: 고르게 흩뿌린 점마다 가운데가 파인 작은 고리
    cells = 30
    grid = np.stack(np.meshgrid(np.arange(cells), np.arange(cells)), -1).reshape(-1, 2).astype(float)
    grid[:, 0] += 0.5 * (grid[:, 1] % 2)
    spots = (grid + rng.uniform(-0.22, 0.22, grid.shape)) * size / cells
    y, x = np.mgrid[0:size, 0:size]
    near = np.full((size, size), 1e9)
    for sx, sy in spots:
        dx, dy = np.abs(x - sx), np.abs(y - sy)
        near = np.minimum(near, np.minimum(dx, size - dx) ** 2 + np.minimum(dy, size - dy) ** 2)
    k = np.sqrt(near) / (size / cells * 0.5)
    polyp = np.clip(1.15 - k, 0, 1) ** 0.7 * (1 - 0.75 * np.exp(-(k / 0.30) ** 2))
    # 골: 잡음을 띠 통과로 거르고 되먹이면 구불구불한 미로가 남는다
    a = rng.normal(size=(size, size))
    for _ in range(24):
        a = np.tanh(2.6 * (blur(a, 5.0) - blur(a, 9.0)) / 0.18 if _ else level(blur(a, 5) - blur(a, 9)) * 2 - 1)
    groove = level(blur(a, 1.6))
    lump = sum(level(blur(rng.normal(size=(size, size)), s)) * w for s, w in ((28, 0.5), (11, 0.3), (4, 0.2)))
    out = np.stack([level(blur(polyp, 0.7)), groove, level(lump)], -1)
    Image.fromarray((out * 255).astype(np.uint8)).save(path)


def meta(source, target, changes=()):
    """이미 있는 .meta를 본떠 새 파일의 .meta를 만든다. 이미 있으면 그대로 둔다."""
    if os.path.exists(target + '.meta'):
        return
    text = open(source + '.meta', encoding='utf-8').read()
    guid = hashlib.md5(('makegame-' + os.path.basename(target)).encode()).hexdigest()
    text = re.sub(r'guid: \w+', 'guid: ' + guid, text, count=1)
    for old, new in changes:
        text = re.sub(old, new, text)
    open(target + '.meta', 'w', encoding='utf-8', newline='\n').write(text)


def main(resources):
    """모든 모델과 그림을 쓴다."""
    for i, (name, make) in enumerate(KINDS.items()):
        for detail, suffix in ((1, ''), (0, '_lod1'), (2, '_hi')):
            if detail == 2 and name not in CLOSE:
                continue
            m = Model(900 + i, detail)
            make(m)
            path = '%s/Models/reef_%s%s.obj' % (resources, name, suffix)
            count, low, high = m.write(path)
            meta(resources + '/Models/fern_a_lod1.obj', path)
            print('%-16s %5d  %s %s' % (name + suffix, count, np.round(low, 2), np.round(high, 2)))
    picture(resources + '/Textures/reef_detail.png')
    # 색이 아니라 높이라서 sRGB를 끈다.
    meta(resources + '/Textures/rock.png', resources + '/Textures/reef_detail.png',
         [(r'maxTextureSize: \d+', 'maxTextureSize: 512'), (r'sRGBTexture: 1', 'sRGBTexture: 0')])


if __name__ == '__main__':
    main(sys.argv[1])
