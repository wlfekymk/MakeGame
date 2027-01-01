"""해변과 숲 바닥의 작은 소품(조개, 자갈, 해초, 유목, 마른 야자 잎, 버섯)의 모델과 그림을 만든다.

Blender 없이 numpy와 scipy만 쓴다. 모델마다 가까운 판(300 삼각형 이하)과 먼 판(_lod1, 80 이하)을 쓴다.
그림 ground_props.png는 한 변 4칸짜리 모음이고, 노멀은 ground_props_n.png다.
실행: python3 ground_props.py <Assets/_Project/Resources 폴더>
"""
import hashlib
import os
import re
import sys

import numpy as np
from PIL import Image
from scipy.spatial import ConvexHull, HalfspaceIntersection

CELL = {name: i for i, name in enumerate((
    'shell', 'conch', 'drift', 'bark', 'weed', 'husk', 'stone', 'stone_warm',
    'stone_dark', 'coral', 'star', 'frond', 'moss', 'cap', 'leaf', 'stone_white'))}


# ── 도형 ────────────────────────────────────────────────────────────────────

class Model:
    """점, 그림 좌표, 삼각형을 모은다. detail이 0이면 먼 판이다."""

    def __init__(self, seed, detail):
        self.rng = np.random.default_rng(seed)
        self.detail = detail
        self.v, self.t, self.f, self.up = [], [], [], []
        self.fixed = {}         # 노멀을 직접 정한 묶음(각진 돌)

    def add(self, points, uv, faces, cell, both=False, up=False):
        """점 묶음을 더한다. uv는 0~1이고 cell 칸 안으로 줄인다. both면 뒷면도 만들고, up이면 두 면 모두 위쪽 빛을 받는다."""
        i = CELL[cell]
        uv = (np.clip(np.asarray(uv, float), 0, 1) * 0.94 + 0.03 + [i % 4, 3 - i // 4]) / 4
        for flip in ((False, True) if both else (False,)):
            base = sum(len(p) for p in self.v)
            self.v.append(np.asarray(points, float))
            self.t.append(uv)
            self.up.append(up)
            self.f.extend(tuple(base + k for k in (f[::-1] if flip else f)) for f in faces)

    def blob(self, center, size, cell, yaw=0.0, rough=0.16, rings=None, sides=None, flat=0.0):
        """울퉁불퉁한 덩어리(자갈, 코코넛). flat은 바닥을 자르는 높이다."""
        rings = rings or (4 if self.detail else 2)
        sides = sides or (7 if self.detail else 4)
        phase = self.rng.uniform(0, 6.28, 4)
        pts, uv, faces = [], [], []
        for r in range(rings + 1):
            a = np.pi * r / rings
            for s in range(sides + 1):
                b = 2 * np.pi * (s % sides) / sides
                d = np.array([np.sin(a) * np.cos(b), np.cos(a), np.sin(a) * np.sin(b)])
                k = 1 + rough * (np.sin(2.3 * d[0] + phase[0]) + np.sin(2.9 * d[1] + phase[1]) + np.sin(3.1 * d[2] + phase[2])) / 1.7
                pts.append(d * k * size)
                uv.append((s / sides, 1 - r / rings))
        for r in range(rings):
            for s in range(sides):
                p, q = r * (sides + 1) + s, (r + 1) * (sides + 1) + s
                if r > 0:
                    faces.append((p, p + 1, q))
                if r < rings - 1:
                    faces.append((p + 1, q + 1, q))
        pts = np.array(pts)
        pts[:, 1] = np.maximum(pts[:, 1], -flat) if flat else pts[:, 1]
        self.add(turn(pts, yaw) + center, uv, faces, cell)

    def stone(self, center, size, kind, yaw, facets):
        """깨진 돌 하나. 타원체를 평면 여러 개로 잘라 낸 각진 덩어리다. 큰 면 한둘은 깊게 깨져 나갔다.

        그림은 stone_bits.png의 네 칸 가운데 하나(kind)다. 면마다 다른 자리를 비춰 깨진 면의 밝기가 조금씩 다르다.
        """
        k = np.arange(facets) + 0.5
        polar, around = np.arccos(1 - 2 * k / facets), np.pi * (1 + 5 ** 0.5) * k + self.rng.uniform(0, 6.28)
        n = np.c_[np.sin(polar) * np.cos(around), np.cos(polar), np.sin(polar) * np.sin(around)] + self.rng.normal(0, 0.20, (facets, 3))
        n /= np.linalg.norm(n, axis=1)[:, None]
        reach = self.rng.uniform(0.84, 1.0, facets)
        reach[self.rng.permutation(facets)[:2]] = self.rng.uniform(0.58, 0.74, 2)
        corners = HalfspaceIntersection(np.c_[n, -reach], np.zeros(3)).intersections
        # 가까운 모서리는 하나로 합친다(바늘처럼 가는 면을 없앤다).
        kept = []
        for c in corners:
            if all(np.linalg.norm(c - q) > 0.16 for q in kept):
                kept.append(c)
        kept = np.array(kept)
        kept *= np.minimum(1.0, 1.22 / np.linalg.norm(kept, axis=1))[:, None]
        hull = ConvexHull(kept)
        soft = kept / np.linalg.norm(kept, axis=1)[:, None]
        pts, uv, faces, normals = [], [], [], []
        for tri, plane in zip(hull.simplices, hull.equations):
            face = plane[:3]
            if np.dot(np.cross(kept[tri[1]] - kept[tri[0]], kept[tri[2]] - kept[tri[0]]), face) < 0:
                tri = tri[::-1]
            if face[1] < -0.55:
                continue                        # 땅에 묻히는 밑면
            side = np.cross(face, [0.3, 1.0, 0.2])
            side /= np.linalg.norm(side)
            up = np.cross(side, face)
            key = int(abs(np.dot(np.round(face, 2), [37.0, 91.0, 53.0])) * 10) % 9973
            shift = 0.5 + 0.20 * np.array([np.sin(key), np.cos(key * 1.7)])
            base = len(pts)
            for v in tri:
                pts.append(kept[v] * size)
                flat = np.array([np.dot(kept[v] * size, side), np.dot(kept[v] * size, up)]) / 0.62 + shift
                uv.append((np.clip(flat, 0.02, 0.98) + [kind % 2, 1 - kind // 2]) / 2)
                normals.append((face * 0.50 + soft[v] * 0.50) / size)       # 모서리는 조금 닳았다
            faces.append((base, base + 1, base + 2))
        self.v.append(turn(pts, yaw) + center)
        self.t.append(np.array(uv))
        self.up.append(False)
        self.fixed[len(self.v) - 1] = turn(normals, yaw)
        first = sum(len(p) for p in self.v[:-1])
        self.f.extend(tuple(first + k for k in f) for f in faces)

    def tube(self, path, radii, cell, sides=None, repeat=1.0):
        """휘어진 막대(유목, 가지). 끝은 뾰족하게 닫는다."""
        sides = sides or (5 if self.detail else 3)
        path = np.asarray(path, float)
        pts, uv, faces = [], [], []
        for i, p in enumerate(path):
            along = path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]
            along /= np.linalg.norm(along)
            side = np.cross(along, [0.0, 1.0, 0.03])
            side /= np.linalg.norm(side)
            up = np.cross(side, along)
            for s in range(sides + 1):
                b = 2 * np.pi * (s % sides) / sides
                pts.append(p + radii[i] * (np.cos(b) * side + np.sin(b) * up))
                uv.append((s / sides, i / (len(path) - 1) * repeat))
        for i in range(len(path) - 1):
            for s in range(sides):
                p, q = i * (sides + 1) + s, (i + 1) * (sides + 1) + s
                faces += [(p, p + 1, q), (p + 1, q + 1, q)]
        self.add(pts, uv, faces, cell)

    def ribbon(self, path, widths, cell, tilt=0.0):
        """얇은 띠(해초, 마른 잎). 양면이다."""
        path = np.asarray(path, float)
        pts, uv, faces = [], [], []
        for i, p in enumerate(path):
            along = path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]
            side = np.cross(along, [0, 1, 0])
            side /= np.linalg.norm(side) + 1e-9
            side[1] += tilt
            pts += [p - side * widths[i] / 2, p + side * widths[i] / 2]
            uv += [(0, i / (len(path) - 1)), (1, i / (len(path) - 1))]
            if i:
                faces += [(2 * i - 2, 2 * i - 1, 2 * i), (2 * i - 1, 2 * i + 1, 2 * i)]
        self.add(pts, uv, faces, cell, both=True)

    def scallop(self, center, size, yaw, tilt=0.0, up=True, cell='shell'):
        """부채꼴 조개껍데기 한 짝. up이면 볼록한 쪽이 위다."""
        rays, rings = (9, 3) if self.detail and size > 0.09 else (5, 1) if self.detail else (4, 1)
        pts, uv, faces = [], [], []
        for r in range(rings + 1):
            k = r / rings
            for s in range(rays):
                a = (s / (rays - 1) - 0.5) * 2.5
                rib = 1 + (0.05 if s % 2 else -0.03) * k * (rays > 5)
                reach = k * rib * (1 - 0.12 * abs(a))
                y = 0.42 * np.sin(np.pi * min(1, 0.16 + k * 0.84)) + (0.03 if s % 2 else 0) * k
                pts.append((np.sin(a) * reach, y if up else 0.42 - y, np.cos(a) * reach - 0.4))
                uv.append((s / (rays - 1), k))
        for r in range(rings):
            for s in range(rays - 1):
                p, q = r * rays + s, (r + 1) * rays + s
                faces += [(p, q, p + 1), (p + 1, q, q + 1)]
        pts = np.array(pts) * size
        c, n = np.cos(tilt), np.sin(tilt)
        pts = pts @ np.array([[1, 0, 0], [0, c, n], [0, -n, c]])
        self.add(turn(pts, yaw) + center, uv, faces, cell, both=True)

    def conch(self, center, size, yaw):
        """뾰족한 고둥. 층층이 부푼 원뿔이 옆으로 누워 있고, 입 쪽 입술이 벌어진다."""
        rings, sides = (13, 8) if self.detail else (4, 4)
        pts, uv, faces = [], [], []
        for i in range(rings + 1):
            k = i / rings
            grow = 0.40 * k ** 1.15 if k < 0.8 else 0.40 * 0.77 * (1 - (k - 0.8) / 0.2 * 0.75)
            bulge = 1 + (0.13 * abs(np.sin(k * np.pi * 4.6)) if self.detail else 0.05)
            for s in range(sides + 1):
                b = 2 * np.pi * (s % sides) / sides
                lip = 1.45 if s % sides == 1 and 0.6 < k < 0.95 else 1.0
                pts.append((np.cos(b) * grow * bulge * lip, 0.30 + np.sin(b) * grow * bulge, k * 1.25 - 0.62 + 0.05 * s / sides))
                uv.append((s / sides, k))
        for i in range(rings):
            for s in range(sides):
                p, q = i * (sides + 1) + s, (i + 1) * (sides + 1) + s
                faces += [(p, p + 1, q), (p + 1, q + 1, q)]
        self.add(turn(np.array(pts) * size, yaw) + center, uv, faces, 'conch')

    def wander(self, start, yaw, length, steps, bend=0.5, height=0.0):
        """땅 위를 구불구불 가는 길."""
        path, p, a = [np.array(start, float)], np.array(start, float), yaw
        for _ in range(steps):
            a += self.rng.normal(0, bend)
            p = p + np.array([np.sin(a), 0, np.cos(a)]) * length / steps
            q = p.copy()
            q[1] = start[1] + height * self.rng.random()
            path.append(q)
        return np.array(path)

    def scatter(self, reach):
        """가운데로 모인 무작위 자리."""
        a, r = self.rng.uniform(0, 6.28), reach * self.rng.random() ** 0.8
        return np.array([np.cos(a) * r, 0, np.sin(a) * r])

    def write(self, path):
        """OBJ로 쓴다. 같은 자리의 점은 노멀을 고르게 한다(뒷면끼리는 따로)."""
        v, t, f = np.vstack(self.v), np.vstack(self.t), np.array(self.f)
        face = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
        n = np.zeros_like(v)
        for k in range(3):
            np.add.at(n, f[:, k], face)
        first = 0
        for k, (part, up) in enumerate(zip(self.v, self.up)):
            block = slice(first, first + len(part))
            if k in self.fixed:
                n[block] = self.fixed[k]
                first += len(part)
                continue
            keys = np.round(v[block] * 1e5).astype(int)
            _, inverse = np.unique(keys, axis=0, return_inverse=True)
            total = np.zeros((inverse.max() + 1, 3))
            np.add.at(total, inverse.ravel(), n[block])
            n[block] = total[inverse.ravel()]
            if up:
                # 얇은 잎은 앞뒷면이 같은 하늘빛을 받는다. 뒷면 노멀이 땅을 보면 새까매진다.
                n[block, 1] = np.abs(n[block, 1])
                n[block] = n[block] / (np.linalg.norm(n[block], axis=1)[:, None] + 1e-12) + [0, 0.8, 0]
            first += len(part)
        n /= np.linalg.norm(n, axis=1)[:, None] + 1e-12
        with open(path, 'w', newline='\n') as out:
            out.write('# ground_props.py\no %s\n' % os.path.basename(path)[:-4])
            for row in v:
                out.write('v %.4f %.4f %.4f\n' % tuple(row))
            for row in t:
                out.write('vt %.4f %.4f\n' % tuple(row))
            for row in n:
                out.write('vn %.3f %.3f %.3f\n' % tuple(row))
            for a, b, c in f + 1:
                out.write('f %d/%d/%d %d/%d/%d %d/%d/%d\n' % (a, a, a, b, b, b, c, c, c))
        return len(f)


def turn(p, yaw):
    """세로축으로 돌린다."""
    c, s = np.cos(yaw), np.sin(yaw)
    return np.asarray(p) @ np.array([[c, 0, -s], [0, 1, 0], [s, 0, c]])


# ── 소품 ────────────────────────────────────────────────────────────────────

def pebbles(m, kinds, count, reach, big):
    """깨진 돌 무리. 가운데 큰 돌 하나가 3분의 1쯤 묻혀 있고, 둘레로 갈수록 잔돌이 된다. kinds는 stone_bits.png의 칸이다."""
    for i in range(count if m.detail else 5):
        s = big * (1.15 if i == 0 else m.rng.uniform(0.6, 0.75) if i < 3 else m.rng.uniform(0.2, 0.46))
        at = m.scatter(reach) if i else np.zeros(3)
        away = np.hypot(at[0], at[2]) + 1e-6
        at *= max(1.0, (big * 0.8 + s) / away)
        size = np.array([s, s * m.rng.uniform(0.52, 0.72), s * m.rng.uniform(0.68, 0.95)])
        at[1] = size[1] * (0.12 if i < 3 else 0.3)      # 큰 돌일수록 깊이 묻힌다
        m.stone(at, size, kinds[int(m.rng.integers(len(kinds)))], m.rng.uniform(0, 6.28),
                (17 if i == 0 else 13 if i < 3 else 8) if m.detail else 7)


def shells(m):
    """조개껍데기와 부서진 조각이 모인 자리."""
    for i in range(9 if m.detail else 4):
        at = m.scatter(0.34)
        at[1] = 0.0
        m.scallop(at, m.rng.uniform(0.035, 0.085), m.rng.uniform(0, 6.28), m.rng.uniform(-0.3, 0.3), m.rng.random() < 0.6)
    if m.detail:
        for i in range(3):
            at = m.scatter(0.36)
            m.blob(at, np.array([0.02, 0.012, 0.016]), 'stone_white', 0, 0.2, 2, 4)


def big_shell(m):
    """큰 가리비 하나."""
    m.scallop(np.array([0, 0.0, 0]), 0.12, 0.6, 0.12)


def conch_shell(m):
    """고둥 하나와 작은 조각."""
    m.conch(np.array([0, 0, 0]), 0.17, 0.4)


def starfish(m):
    """불가사리."""
    if not m.detail:
        # 먼 판은 가운데가 찬 별 하나다.
        pts, uv = [(0, 0.045, 0)], [(0.5, 0.5)]
        for i in range(10):
            a, r = i * np.pi / 5, 0.165 if i % 2 == 0 else 0.065
            pts.append((np.sin(a) * r, 0.004, np.cos(a) * r))
            uv.append((0.5 + pts[-1][0] * 2.8, 0.5 + pts[-1][2] * 2.8))
        m.add(pts, uv, [(0, 1 + i, 1 + (i + 1) % 10) for i in range(10)], 'star')
        return
    arms, ring = 5, 3
    pts, uv, faces = [(0, 0.045, 0)], [(0.5, 0.5)], []
    for a in range(arms):
        base = a * 2 * np.pi / arms
        for r in range(1, ring + 1):
            k = r / ring
            bend = 0.16 * np.sin(a * 2.1) * k
            w = 0.045 * (1 - k * 0.72)
            d, s = np.array([np.sin(base + bend), 0, np.cos(base + bend)]), np.array([np.cos(base + bend), 0, -np.sin(base + bend)])
            mid = d * (0.035 + 0.125 * k)
            for off, y in ((-w, 0.0), (0, 0.042 * (1 - k * 0.7)), (w, 0.0)):
                pts.append(tuple(mid + s * off + [0, y, 0]))
                uv.append((0.5 + (mid + s * off)[0] * 2.8, 0.5 + (mid + s * off)[2] * 2.8))
    for a in range(arms):
        i = 1 + a * ring * 3
        j = 1 + ((a + 1) % arms) * ring * 3
        faces += [(0, i, i + 1), (0, i + 1, i + 2)] + ([(0, i + 2, j)] if m.detail else [])
        for r in range(ring - 1):
            p, q = i + r * 3, i + r * 3 + 3
            faces += [(p, q, p + 1), (p + 1, q, q + 1), (p + 1, q + 1, p + 2), (p + 2, q + 1, q + 2)]
    m.add(pts, uv, faces, 'star')


def coral_bits(m):
    """파도에 밀려온 흰 산호 가지."""
    for i in range(3):
        at = m.scatter(0.2) + [0, 0.02, 0]
        a, size = m.rng.uniform(0, 6.28), m.rng.uniform(0.10, 0.17)
        d = np.array([np.sin(a), 0, np.cos(a)])
        m.tube([at, at + d * size * 0.5 + [0, 0.02, 0], at + d * size], [0.017, 0.015, 0.004], 'coral', 5 if m.detail else 3)
        if m.detail:
            for k in range(2):
                b = a + (0.8 if k else -0.7)
                e = np.array([np.sin(b), 0.35, np.cos(b)])
                p = at + d * size * (0.35 + 0.25 * k)
                m.tube([p, p + e * size * 0.45], [0.012, 0.003], 'coral', 4)


def wrack(m, length, strands):
    """만조선에 밀려온 해초 띠. 길이 방향은 x축이다. 가는 잎이 엉키고 납작한 조각이 둘레에 흩어진다."""
    for i in range(strands if m.detail else 5):
        at = np.array([m.rng.uniform(-0.5, 0.5) * length, 0.008 + 0.022 * m.rng.random(), m.rng.normal(0, 0.09)])
        steps = 3 if m.detail else 2
        path = m.wander(at, np.pi / 2 + m.rng.normal(0, 0.28) + (np.pi if i % 2 else 0), m.rng.uniform(0.3, 0.75), steps, 0.24, 0.016)
        w = m.rng.uniform(0.016, 0.05) * (1 if m.detail else 3.2)
        m.ribbon(path, w * np.linspace(1.0, 0.4, steps + 1), 'weed', m.rng.uniform(-0.2, 0.2))
    if m.detail:
        for i in range(16):
            at = np.array([m.rng.uniform(-0.58, 0.58) * length, 0.008, m.rng.normal(0, 0.14)])
            path = m.wander(at, m.rng.uniform(0, 6.28), m.rng.uniform(0.06, 0.16), 1, 0.2, 0.012)
            m.ribbon(path, np.array([1.0, 0.6]) * m.rng.uniform(0.018, 0.045), 'weed', m.rng.uniform(-0.15, 0.15))
        path = m.wander([m.rng.uniform(-0.3, 0.3) * length, 0.02, 0.0], np.pi / 2 + m.rng.normal(0, 0.5), 0.3, 2, 0.2)
        m.tube(path, [0.007, 0.006, 0.002], 'drift', 3)


def driftwood(m, length, radius, branches):
    """바닷물에 바랜 나뭇가지."""
    steps = 5 if m.detail else 2
    path = m.wander([0, radius * 0.6, -length / 2], 0.0, length, steps, 0.16, radius * 0.7)
    m.tube(path, radius * np.linspace(1.0, 0.28, steps + 1), 'drift', 6 if m.detail else 3)
    for i in range(branches if m.detail else 1):
        p = path[min(steps, 1 + i)]
        a = (1 if i % 2 else -1) * m.rng.uniform(0.6, 1.1)
        d = np.array([np.sin(a), m.rng.uniform(0.15, 0.5), np.cos(a)]) * length * m.rng.uniform(0.2, 0.36)
        m.tube([p, p + d * 0.55 + [0, 0.01, 0], p + d], radius * np.array([0.6, 0.42, 0.12]), 'drift', 4 if m.detail else 3)


def twigs(m, cell, count, reach):
    """부러진 잔가지."""
    for i in range(count if m.detail else 3):
        at = m.scatter(reach) + [0, 0.012, 0]
        path = m.wander(at, m.rng.uniform(0, 6.28), m.rng.uniform(0.22, 0.6), 3 if m.detail else 1, 0.28, 0.03)
        m.tube(path, m.rng.uniform(0.007, 0.014) * np.linspace(1, 0.4, len(path)), cell, 4 if m.detail else 3)


def husks(m):
    """썩어 갈라진 코코넛 껍질. 줍는 코코넛과 헷갈리지 않게 온전한 열매는 두지 않는다."""
    m.scallop(np.array([0.0, -0.01, 0.0]), 0.17, 0.4, 0.2, False, 'husk')
    m.scallop(np.array([0.27, -0.01, 0.12]), 0.15, 1.9, -0.2, True, 'husk')
    m.scallop(np.array([-0.18, -0.01, 0.24]), 0.11, -0.8, 0.1, False, 'husk')


def dry_frond(m, length):
    """말라 떨어진 야자 잎. 납작하게 누운 줄기 양쪽으로 좁은 잎이 촘촘히 뻗고 끝이 땅에 닿는다."""
    steps = 6 if m.detail else 2
    path = m.wander([0, 0.05, -length / 2], 0.0, length, steps, 0.09, 0.05)
    path[:, 1] = 0.07 + 0.05 * np.sin(np.linspace(0, np.pi, steps + 1))
    m.tube(path, 0.020 * np.linspace(1.0, 0.25, steps + 1), 'frond', 4 if m.detail else 3)
    pairs = 24 if m.detail else 9
    for i in range(pairs):
        k = 0.15 + 0.84 * i / (pairs - 1)
        at = np.array([np.interp(k, np.linspace(0, 1, steps + 1), path[:, c]) for c in range(3)])
        for side in (-1, 1):
            if m.detail and m.rng.random() < 0.10:
                continue
            reach = length * 0.30 * np.sin(np.pi * min(1, 0.24 + k * 0.68)) * m.rng.uniform(0.75, 1.12)
            a = side * (1.02 - 0.55 * k + m.rng.normal(0, 0.09))
            d = np.array([np.sin(a), 0, np.cos(a)])
            droop = np.array([np.sin(a + side * 0.22), 0, np.cos(a + side * 0.22)])
            wide = np.array([-d[2], 0, d[0]]) * (m.rng.uniform(0.024, 0.032) if m.detail else 0.060)
            # 땅이 기울어도 묻히지 않게 끝까지 3~5cm 떠 있다.
            knee = at + d * reach * 0.40 + [0, m.rng.uniform(-0.01, 0.03), 0]
            low = at + d * reach * 0.40 + droop * reach * 0.35
            low[1] = m.rng.uniform(0.045, 0.075)
            tip = low + droop * reach * 0.25
            tip[1] = m.rng.uniform(0.03, 0.05)
            pts = [at - wide * 0.3, at + wide * 0.3, knee - wide, knee + wide, low - wide * 0.8, low + wide * 0.8, tip]
            m.add(pts, [(0.35, 0), (0.65, 0), (0, 0.4), (1, 0.4), (0.1, 0.75), (0.9, 0.75), (0.5, 1)],
                  [(0, 2, 1), (1, 2, 3), (2, 4, 3), (3, 4, 5), (4, 6, 5)], 'frond', both=True, up=True)


def leaves(m, count, reach):
    """마른 넓은 잎 몇 장."""
    for i in range(count if m.detail else 5):
        at = m.scatter(reach) + [0, 0.012, 0]
        a, s = m.rng.uniform(0, 6.28), m.rng.uniform(0.07, 0.14)
        curl = m.rng.uniform(0.1, 0.45) * s
        outline = [(0, 0, -1), (0.42, 0.6, -0.35), (0.40, 0.5, 0.35), (0, 0.2, 1), (-0.40, 0.7, 0.35), (-0.42, 0.5, -0.35), (0, 0.1, 0)]
        pts = turn(np.array([(x * s, y * curl, z * s) for x, y, z in outline]), a) + at
        uv = [(0.5 + x, 0.5 + z / 2) for x, _, z in outline]
        m.add(pts, uv, [(6, j, (j + 1) % 6) for j in range(6)], 'leaf', both=True)


def mossy_log(m):
    """이끼 앉은 썩은 통나무 토막."""
    steps = 4 if m.detail else 1
    path = m.wander([0, 0.10, -0.85], 0.0, 1.7, steps, 0.07, 0.02)
    sides = 7 if m.detail else 5
    m.tube(path, np.linspace(0.155, 0.12, steps + 1), 'bark', sides)
    top = path + [0.0, 0.018, 0]
    m.tube(top[:max(2, steps)], np.linspace(0.150, 0.115, max(2, steps)), 'moss', sides)
    for p in (path[0], path[-1]):
        m.blob(p, np.array([0.135, 0.135, 0.03]), 'drift', 0, 0.04, 3 if m.detail else 2, sides)
    if m.detail:
        for i in range(3):
            mushroom(m, path[1 + i % 3] + [0.13 * (1 if i % 2 else -1), 0.05 + 0.03 * i, 0.12 * i - 0.1], 0.035, False)


def mushroom(m, at, size, stem=True):
    """갓 하나와 대."""
    sides, rings = (7, 2) if m.detail else (4, 1)
    h = size * 1.5 if stem else 0.0
    if stem:
        m.tube([at, at + np.array([0.003, h, 0.004])], [size * 0.25, size * 0.2], 'shell', 4 if m.detail else 3)
    pts, uv, faces = [at + [0, h + size * 0.55, 0]], [(0.5, 0.5)], []
    for r in range(1, rings + 1):
        for s in range(sides):
            b, k = 2 * np.pi * s / sides, r / rings
            pts.append(at + [np.cos(b) * size * k, h + size * 0.55 * (1 - k * k), np.sin(b) * size * k])
            uv.append((0.5 + 0.48 * np.cos(b) * k, 0.5 + 0.48 * np.sin(b) * k))
    for s in range(sides):
        q = (s + 1) % sides
        faces.append((0, 1 + q, 1 + s))
        for r in range(rings - 1):
            a, b = 1 + r * sides, 1 + (r + 1) * sides
            faces += [(a + s, a + q, b + s), (a + q, b + q, b + s)]
    m.add(pts, uv, faces, 'cap', both=True)


def mushrooms(m):
    """버섯 무리."""
    for i in range(6 if m.detail else 3):
        mushroom(m, m.scatter(0.16), m.rng.uniform(0.025, 0.06))


PROPS = {
    'prop_pebble_a': lambda m: pebbles(m, [0, 0, 1, 2, 3], 11, 0.42, 0.055),
    'prop_pebble_b': lambda m: pebbles(m, [0, 0, 2, 1], 11, 0.50, 0.095),
    'prop_gravel_a': lambda m: pebbles(m, [0, 0, 1], 11, 0.62, 0.15),
    'prop_shells_a': shells,
    'prop_shells_b': shells,
    'prop_scallop_a': big_shell,
    'prop_conch_a': conch_shell,
    'prop_star_a': starfish,
    'prop_coral_a': coral_bits,
    'prop_wrack_a': lambda m: wrack(m, 1.7, 17),
    'prop_wrack_b': lambda m: wrack(m, 1.2, 14),
    'prop_drift_a': lambda m: driftwood(m, 1.5, 0.05, 3),
    'prop_drift_b': lambda m: driftwood(m, 0.8, 0.028, 2),
    'prop_husk_a': husks,
    'prop_frond_a': lambda m: dry_frond(m, 2.3),
    'prop_frond_b': lambda m: dry_frond(m, 1.7),
    'prop_twigs_a': lambda m: twigs(m, 'bark', 7, 0.45),
    'prop_leaves_a': lambda m: leaves(m, 12, 0.55),
    'prop_log_a': mossy_log,
    'prop_mush_a': mushrooms,
}


# ── 그림 ────────────────────────────────────────────────────────────────────

N = 256


def noise(rng, beta, sx=1.0, sy=1.0, low=1):
    """이어지는 잡음(평균 0, 표준편차 1). sx, sy가 크면 그 방향으로 잘게 갈라진다."""
    f = np.fft.fftfreq(N, 1.0 / N)
    fx, fy = np.meshgrid(f, f)
    r = np.hypot(fx / sx, fy / sy)
    r[0, 0] = 1
    amp = np.where(np.hypot(fx, fy) >= low, r ** (-beta), 0)
    out = np.fft.ifft2(amp * np.exp(2j * np.pi * rng.random((N, N)))).real
    return (out - out.mean()) / out.std()


def cell_picture(name, rng):
    """칸 하나의 색(0~1)과 높이."""
    y, x = np.mgrid[0:N, 0:N] / N
    y = 1 - y                      # v가 위로 자란다
    broad, fine = noise(rng, 1.5), noise(rng, 0.6, low=20)
    if name == 'shell':
        rib = np.cos(x * 2 * np.pi * 9)
        band = np.sin(y * 26 + broad * 0.6)
        h = rib * 0.9 + band * 0.25
        c = mix((0.90, 0.83, 0.73), (0.74, 0.55, 0.44), 0.30 + 0.16 * band + 0.14 * broad) * (1 + 0.09 * rib + 0.03 * fine)[..., None]
    elif name == 'conch':
        spots = smooth(0.5, 1.3, noise(rng, 1.3, 1.2, 1.0, 5))
        h = np.cos(y * 2 * np.pi * 22) * 0.6 + fine * 0.2
        c = mix((0.88, 0.76, 0.60), (0.50, 0.28, 0.17), spots * 0.85) * (1 + 0.07 * h)[..., None]
    elif name in ('drift', 'bark', 'husk'):
        grain = noise(rng, 0.9, 6.0, 0.6, 4)
        crack = smooth(1.0, 2.0, noise(rng, 1.1, 5.0, 0.5, 5))
        h = grain * 0.6 - crack * 2.2 + fine * 0.2
        a, b = {'drift': ((0.60, 0.56, 0.50), (0.42, 0.38, 0.33)), 'bark': ((0.36, 0.27, 0.19), (0.22, 0.16, 0.11)),
                'husk': ((0.50, 0.38, 0.25), (0.34, 0.24, 0.15))}[name]
        c = mix(a, b, 0.5 + 0.28 * grain) * (1 - 0.5 * crack + 0.05 * broad)[..., None]
    elif name == 'weed':
        h = np.cos((x - 0.5) * 9) * 0.8 + noise(rng, 1.0, 2.0, 0.8, 4) * 0.4
        c = mix((0.27, 0.21, 0.10), (0.42, 0.31, 0.14), 0.5 + 0.35 * broad) * (1 + 0.10 * h)[..., None]
    elif name.startswith('stone'):
        a, b = {'stone': ((0.52, 0.50, 0.47), (0.37, 0.36, 0.34)), 'stone_warm': ((0.56, 0.51, 0.44), (0.42, 0.37, 0.31)),
                'stone_dark': ((0.29, 0.29, 0.30), (0.19, 0.20, 0.21)), 'stone_white': ((0.78, 0.75, 0.69), (0.63, 0.59, 0.53))}[name]
        vein = np.exp(-(noise(rng, 1.6) * 5) ** 2)
        speck = smooth(1.2, 2.2, noise(rng, 0.3, low=30))
        h = broad * 0.5 + fine * 0.35 - speck * 0.5
        c = mix(a, b, 0.5 + 0.3 * broad) * (1 + 0.05 * fine - 0.18 * speck + 0.20 * vein)[..., None]
    elif name == 'coral':
        pores = smooth(0.5, 1.2, noise(rng, 0.5, low=14))
        h = -pores * 2.0
        c = mix((0.86, 0.82, 0.74), (0.66, 0.60, 0.50), pores * 0.7 + 0.1 * broad)
    elif name == 'star':
        bump = smooth(0.6, 1.5, noise(rng, 0.7, low=14))
        h = bump * 2.0
        c = mix((0.56, 0.24, 0.12), (0.74, 0.48, 0.28), bump * 0.8 + 0.1 * broad)
    elif name in ('frond', 'leaf'):
        mid = np.exp(-((x - 0.5) * 22) ** 2)
        vein = np.cos((y * 16 - np.abs(x - 0.5) * 12) * 2 * np.pi) if name == 'leaf' else noise(rng, 0.8, 7.0, 0.4, 4)
        h = mid * 1.6 + vein * 0.35
        a, b = ((0.55, 0.47, 0.33), (0.37, 0.30, 0.20)) if name == 'frond' else ((0.55, 0.38, 0.20), (0.33, 0.22, 0.12))
        c = mix(a, b, 0.5 + 0.35 * broad) * (1 + 0.10 * vein + 0.18 * mid)[..., None]
    elif name == 'moss':
        clump = noise(rng, 0.9, low=8)
        h = clump * 0.9 + fine * 0.6
        c = mix((0.22, 0.29, 0.09), (0.12, 0.17, 0.05), 0.5 - 0.35 * clump) * (1 + 0.10 * fine)[..., None]
    else:  # 버섯 갓
        r = np.hypot(x - 0.5, y - 0.5) * 2
        h = noise(rng, 0.8, low=8) * 0.3
        c = mix((0.50, 0.32, 0.18), (0.78, 0.65, 0.47), smooth(0.25, 1.0, r)) * (1 + 0.06 * fine)[..., None]
    return np.clip(c, 0.02, 1), h


def mix(a, b, k):
    """두 색을 섞는다."""
    k = np.clip(k, 0, 1)[..., None]
    return np.array(a) * (1 - k) + np.array(b) * k


def smooth(a, b, x):
    """a에서 0, b에서 1인 매끈한 계단."""
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def pictures(folder):
    """색과 노멀 모음 그림을 쓴다."""
    color, normal = np.zeros((N * 4, N * 4, 3)), np.zeros((N * 4, N * 4, 3))
    for name, i in CELL.items():
        c, h = cell_picture(name, np.random.default_rng(100 + i))
        n = np.dstack([(np.roll(h, 1, 1) - np.roll(h, -1, 1)) * 0.28, (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.28, np.ones((N, N))])
        n /= np.linalg.norm(n, axis=2, keepdims=True)
        at = (slice(i // 4 * N, i // 4 * N + N), slice(i % 4 * N, i % 4 * N + N))
        color[at], normal[at] = c, n * 0.5 + 0.5
    Image.fromarray((color * 255).astype(np.uint8)).save(folder + '/ground_props.png')
    Image.fromarray((normal * 255).astype(np.uint8)).save(folder + '/ground_props_n.png')


def stone_pictures(folder):
    """깨진 돌 그림. 2x2칸(회색, 누런색, 짙은색, 흰색)이고 칸마다 알갱이, 깨진 결, 금, 이끼가 다르다."""
    global N
    N, keep = 512, N
    color, normal = np.zeros((N * 2, N * 2, 3)), np.zeros((N * 2, N * 2, 3))
    tones = (((0.515, 0.475, 0.415), (0.345, 0.315, 0.27)), ((0.56, 0.49, 0.40), (0.39, 0.325, 0.25)),
             ((0.305, 0.285, 0.26), (0.195, 0.18, 0.162)), ((0.74, 0.71, 0.65), (0.57, 0.53, 0.47)))
    for i, (a, b) in enumerate(tones):
        rng = np.random.default_rng(300 + i)
        broad, mid, fine = noise(rng, 1.7), noise(rng, 1.15, 1.0, 1.0, 5), noise(rng, 0.35, low=45)
        chip = noise(rng, 1.3, 1.5, 1.0, 3)                            # 깨진 면의 층진 결
        step = np.round(chip * 1.6) / 1.6 * 0.75 + chip * 0.25
        crack = np.exp(-(noise(rng, 1.45, low=2) * 15) ** 2) * smooth(-0.2, 0.8, noise(rng, 1.5))
        grain = smooth(1.3, 2.1, noise(rng, 0.25, low=50))
        dark = smooth(1.2, 2.0, noise(rng, 0.25, low=40))
        lichen = smooth(1.25, 1.7, noise(rng, 1.3, low=4) + fine * 0.18) * (0.8 if i != 3 else 0.35)
        h = step * 1.3 + mid * 0.7 + fine * 0.30 - crack * 2.6 + lichen * 0.5 + grain * 0.4
        c = mix(a, b, 0.5 + 0.20 * broad + 0.20 * mid)
        c = c * (1 + 0.06 * fine + 0.09 * step + 0.22 * grain - 0.28 * dark - 0.42 * crack)[..., None]
        c = c * (1 - lichen[..., None] * 0.55) + np.array((0.46, 0.47, 0.36)) * lichen[..., None] * 0.55
        n = np.dstack([(np.roll(h, 1, 1) - np.roll(h, -1, 1)) * 0.34, (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.34, np.ones((N, N))])
        n /= np.linalg.norm(n, axis=2, keepdims=True)
        at = (slice(i // 2 * N, i // 2 * N + N), slice(i % 2 * N, i % 2 * N + N))
        color[at], normal[at] = np.clip(c, 0.02, 1), n * 0.5 + 0.5
    N = keep
    Image.fromarray((color * 255).astype(np.uint8)).save(folder + '/stone_bits.png')
    Image.fromarray((normal * 255).astype(np.uint8)).save(folder + '/stone_bits_n.png')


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
    for i, (name, make) in enumerate(PROPS.items()):
        counts = []
        for detail, suffix in ((1, ''), (0, '_lod1')):
            m = Model(500 + i, detail)
            make(m)
            path = '%s/Models/%s%s.obj' % (resources, name, suffix)
            counts.append(m.write(path))
            meta(resources + '/Models/fern_a_lod1.obj', path)
        print('%-16s %4d %4d' % (name, *counts))
    pictures(resources + '/Textures')
    stone_pictures(resources + '/Textures')
    size = [(r'maxTextureSize: \d+', 'maxTextureSize: 1024')]
    meta(resources + '/Textures/rock.png', resources + '/Textures/ground_props.png', size)
    meta(resources + '/Textures/rock_n.png', resources + '/Textures/ground_props_n.png', size)
    meta(resources + '/Textures/rock.png', resources + '/Textures/stone_bits.png', size)
    meta(resources + '/Textures/rock_n.png', resources + '/Textures/stone_bits_n.png', size)


if __name__ == '__main__':
    main(sys.argv[1])
