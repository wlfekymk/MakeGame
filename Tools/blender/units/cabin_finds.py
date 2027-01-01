#!/usr/bin/env python3
"""여객기 객실의 작은 수거 물건 두 가지: 구겨진 은빛 담요(cabin_blanket_a), 정비사 공구 가방(cabin_toolbag_a).

Blender 없이 돈다:  python3 Tools/blender/units/cabin_finds.py
좌표는 잔해 모델과 같은 파일 기준(미터, Y가 위)이고 원점은 바닥이다. 담요는 얇은 막 한 장이라 꺾인 면마다 법선을 따로 준다.
"""
import hashlib
import math
import os
import random

MODELS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "Assets/_Project/Resources/Models")


def sub(a, b):
    return tuple(x - y for x, y in zip(a, b))


def cross(a, b):
    return a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]


def unit(v):
    n = math.sqrt(sum(x * x for x in v)) or 1.0
    return tuple(x / n for x in v)


def quad(part, a, b, c, d, out=None):
    """네 점짜리 면. out을 주면 그쪽을 보도록 감는다."""
    if out and sum(x * y for x, y in zip(cross(sub(b, a), sub(c, a)), out)) < 0:
        a, b, c, d = d, c, b, a
    part += [(a, b, c), (a, c, d)]


def box(part, c, s, yaw=0.0, pitch=0.0, roll=0.0, taper=1.0):
    """상자. taper = 윗면의 크기 비율. 회전은 pitch(x), roll(z), yaw(y) 순서."""
    def turn(p):
        x, y, z = p
        y, z = y * math.cos(pitch) - z * math.sin(pitch), y * math.sin(pitch) + z * math.cos(pitch)
        x, y = x * math.cos(roll) - y * math.sin(roll), x * math.sin(roll) + y * math.cos(roll)
        x, z = x * math.cos(yaw) + z * math.sin(yaw), -x * math.sin(yaw) + z * math.cos(yaw)
        return x + c[0], y + c[1], z + c[2]
    p = {}
    for i in (-1, 1):
        for j in (-1, 1):
            for k in (-1, 1):
                t = taper if j > 0 else 1.0
                p[i, j, k] = turn((i * s[0] / 2 * t, j * s[1] / 2, k * s[2] / 2 * t))
    for axis in range(3):
        for sign in (-1, 1):
            u, w = [a for a in range(3) if a != axis]
            ring = []
            for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                key = [0, 0, 0]
                key[axis], key[u], key[w] = sign, a, b
                ring.append(p[tuple(key)])
            mid = tuple(sum(q[n] for q in ring) / 4 for n in range(3))
            quad(part, *ring, out=sub(mid, c))


def tube(part, pts, radius, sides=8, closed=False):
    """점들을 잇는 둥근 관."""
    n = len(pts)
    rings = []
    for i, q in enumerate(pts):
        a, b = (pts[i - 1], pts[(i + 1) % n]) if closed else (pts[max(0, i - 1)], pts[min(n - 1, i + 1)])
        d = unit(sub(b, a))
        u = unit(cross(d, (0, 1, 0) if abs(d[1]) < 0.9 else (1, 0, 0)))
        w = cross(d, u)
        rings.append([tuple(q[k] + radius * (math.cos(t) * u[k] + math.sin(t) * w[k]) for k in range(3))
                      for t in (2 * math.pi * s / sides for s in range(sides))])
    for i in range(n if closed else n - 1):
        r, s = rings[i], rings[(i + 1) % n]
        for j in range(sides):
            k = (j + 1) % sides
            mid = tuple((r[j][m] + r[k][m]) / 2 - pts[i][m] for m in range(3))
            quad(part, r[j], r[k], s[k], s[j], out=mid)
    if not closed:
        for ring, q, other in ((rings[0], pts[0], pts[1]), (rings[-1], pts[-1], pts[-2])):
            for j in range(0, sides):
                tri = (q, ring[j], ring[(j + 1) % sides])
                if sum(x * y for x, y in zip(cross(sub(tri[1], q), sub(tri[2], q)), sub(q, other))) < 0:
                    tri = (q, tri[2], tri[1])
                part.append(tri)


def blanket():
    """바닥에 뭉쳐 떨어진 얇은 은박 담요. 접힌 금은 삼각파를 여러 방향으로 겹쳐 만든다."""
    rng = random.Random(77)
    folds = []
    for n in range(9):
        a = rng.uniform(0, math.pi)
        folds.append((math.cos(a), math.sin(a), rng.uniform(4.5, 7.5) if n < 4 else rng.uniform(10, 17), rng.random(),
                      0.050 if n < 4 else 0.015))
    nx, nz = 24, 30
    grid = []
    for i in range(nx + 1):
        row = []
        for j in range(nz + 1):
            u, v = i / nx * 2 - 1, j / nz * 2 - 1
            x = u * 0.28 * (1 + 0.10 * math.sin(v * 5.1 + 0.6) + 0.05 * math.sin(v * 13))
            z = v * 0.38 * (1 + 0.09 * math.sin(u * 4.3 + 2.0) + 0.04 * math.sin(u * 11))
            edge = max(abs(u), abs(v)) ** 3
            pile = math.exp(-((u + 0.15) ** 2 * 2.0 + (v - 0.1) ** 2 * 1.5))
            h = 0.0
            for dx, dz, freq, phase, amp in folds:
                t = (x * dx + z * dz) * freq + phase
                h += amp * (1 - 2 * abs(t - math.floor(t) - 0.5) * 2)
            y = 0.020 + 0.10 * pile * (1 - edge) + h * (0.35 + 0.35 * pile) * (1 - 0.6 * edge)
            row.append((x + rng.uniform(-.004, .004), max(0.006, y), z + rng.uniform(-.004, .004)))
        grid.append(row)
    foil = []
    for i in range(nx):
        for j in range(nz):
            a, b, c, d = grid[i][j], grid[i][j + 1], grid[i + 1][j + 1], grid[i + 1][j]
            foil += [(a, b, c), (a, c, d)] if (i + j) % 2 else [(a, b, d), (b, c, d)]
    return "cabin_blanket_a", [("blanket_foil", foil)]


def toolbag():
    """입이 벌어진 주황색 공구 가방. 반사띠, 손잡이, 삐져나온 공구, 옆에 풀린 구리선."""
    cloth, band, steel, grip, wire = [], [], [], [], []
    w, h, d, lip = 0.28, 0.20, 0.46, 0.016
    for side in (-1, 1):                                    # 옆판 둘이 바깥으로 벌어져 속이 보인다
        box(cloth, (side * w / 2, h / 2 + 0.01, 0), (lip, h, d), roll=-side * 0.14)
        box(band, (side * (w / 2 + 0.006), h * 0.52, 0), (lip + 0.006, 0.036, d + 0.004), roll=-side * 0.14)
        box(cloth, (0, h / 2 + 0.01, side * d / 2), (w + 0.02, h, lip))
        box(band, (0, h * 0.52, side * (d / 2 + 0.003)), (w + 0.026, 0.036, lip + 0.006))
        arch = [(side * (0.155 + 0.02 * math.sin(t)), h + 0.005 + 0.085 * math.sin(t), -0.12 * math.cos(t))
                for t in (math.pi * k / 10 for k in range(11))]
        tube(cloth, arch, 0.011, 6)
    box(cloth, (0, 0.012, 0), (w, 0.024, d))
    # 스패너
    box(steel, (0.03, 0.20, -0.10), (0.026, 0.28, 0.010), pitch=0.35, roll=0.25)
    for s in (-1, 1):
        box(steel, (0.03 - 0.045 + s * 0.016, 0.345, -0.052 + 0.0), (0.014, 0.05, 0.014), pitch=0.35, roll=0.25 - s * 0.3)
    box(steel, (0.03 - 0.036, 0.322, -0.058), (0.046, 0.024, 0.014), pitch=0.35, roll=0.25)
    # 드라이버 둘과 망치 자루
    tube(grip, [(-0.05, 0.16, 0.08), (-0.075, 0.27, 0.11)], 0.019, 8)
    tube(grip, [(0.06, 0.15, 0.13), (0.085, 0.245, 0.16)], 0.016, 8)
    tube(steel, [(0.0, 0.10, 0.02), (0.02, 0.235, 0.0)], 0.014, 8)
    box(steel, (0.021, 0.245, 0.0), (0.038, 0.036, 0.13), yaw=0.5)
    # 구리선 뭉치: 통로 쪽 바닥
    for k in range(4):
        cx, cz, ry = -0.235 + 0.004 * k, -0.14 + 0.005 * (k % 2), 0.066 - 0.004 * (k % 3)
        tube(wire, [(cx + ry * math.cos(t), 0.008 + 0.011 * k + 0.004 * math.sin(3 * t + k), cz + ry * math.sin(t))
                    for t in (2 * math.pi * n / 18 for n in range(18))], 0.006, 5, closed=True)
    tube(wire, [(-0.17, 0.02, -0.12), (-0.18, 0.05, -0.05), (-0.23, 0.02, 0.0), (-0.25, 0.008, 0.06)], 0.005, 5)
    return "cabin_toolbag_a", [("bag_cloth", cloth), ("bag_band", band), ("tool_steel", steel), ("tool_grip", grip), ("tool_wire", wire)]


def write(name, parts):
    """OBJ와 mtl, 처음이면 .meta도 쓴다. 면마다 법선을 하나씩 준다."""
    lines, mtl, nv, nn, count = [f"mtllib {name}.mtl"], [], 0, 0, 0
    for part, tris in parts:
        lines += [f"o {part}", f"usemtl {part}"]
        mtl += [f"newmtl {part}", "Kd 0.8 0.8 0.8"]
        v, vt, vn, faces = [], [], [], []
        for t in tris:
            n = cross(sub(t[1], t[0]), sub(t[2], t[0]))
            if sum(x * x for x in n) < 1e-16:
                continue
            n = unit(n)
            flat = max(range(3), key=lambda k: abs(n[k]))
            uv = [k for k in range(3) if k != flat]
            base = nv + len(v) + 1
            v += [f"v {p[0]:.6f} {p[1]:.6f} {p[2]:.6f}" for p in t]
            vt += [f"vt {p[uv[0]] * 2:.6f} {p[uv[1]] * 2:.6f}" for p in t]
            vn.append(f"vn {n[0]:.4f} {n[1]:.4f} {n[2]:.4f}")
            faces.append("f " + " ".join(f"{base + k}/{base + k}/{nn + len(vn)}" for k in range(3)))
        lines += v + vt + vn + faces
        nv, nn, count = nv + len(v), nn + len(vn), count + len(faces)
    path = os.path.join(MODELS, name)
    open(path + ".obj", "w", newline="\n").write("\n".join(lines) + "\n")
    open(path + ".mtl", "w", newline="\n").write("\n".join(mtl) + "\n")
    for ext in (".obj", ".mtl"):
        if not os.path.exists(path + ext + ".meta"):
            text = open(os.path.join(MODELS, "crash_duffel_a" + ext + ".meta"), newline="").read()
            old = text.split("guid: ", 1)[1][:32]
            open(path + ext + ".meta", "w", newline="").write(
                text.replace(old, hashlib.md5(("LostSurvivor/model/" + name + ext).encode()).hexdigest()))
    print(name, "삼각형", count)


if __name__ == "__main__":
    for item in (blanket(), toolbag()):
        write(*item)
