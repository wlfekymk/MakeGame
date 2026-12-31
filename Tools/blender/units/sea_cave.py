"""
sea_cave.py - 바닷속 동굴 두 종(cave_a 돔, cave_b 굽은 굴)의 모양을 새로 만든다.

예전 모델(cave.py)은 두께가 고른 껍질이라 끝이 잘린 관처럼 보였다. 여기서는 바위 무더기를 먼저 쌓고 그 속을
파낸다. 빈 곳의 크기와 자리는 예전과 같아 UnderwaterCaveSpawner의 산호, 조개, 보물, 공기 자리를 그대로 쓴다.
벽은 바닥(y = 0) 아래 3m까지 내려가, 비탈진 바다 밑에서도 밑동이 뜨지 않는다. 바닥은 열려 있다.

    python3 Tools/blender/units/sea_cave.py      (pip: bpy scikit-image scipy)
"""

import os
import sys

import bpy
import numpy as np
from scipy.ndimage import gaussian_filter
from scipy.spatial import cKDTree
from skimage.measure import marching_cubes

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rock_forms3 as rf  # noqa: E402
from sculpt import fbm, keep_largest, smax, smin  # noqa: E402

DEEP = -3.0     # 벽이 내려가는 깊이
GOALS = {"cave_a": (7000, 2600, 700), "cave_b": (8600, 3000, 800)}


def ellipsoid(P, center, semi):
    """타원체까지의 거리 어림값. 안쪽이 음수다."""
    q = np.sqrt((((P - center) / semi) ** 2).sum(1))
    return (q - 1.0) * float(min(semi))


def flat_floor(P, floor=0.0):
    """바닥 아래에서는 바닥 높이의 모양이 그대로 내려가게 하는 좌표."""
    Q = P.copy()
    Q[:, 1] = np.maximum(Q[:, 1], floor)
    return Q


def pile(P, rows, seed):
    """바위 덩어리를 쌓는다. rows = (가운데, 크기, 방향, 기울기)."""
    parts = [rf.block(P, c, s, seed + i * 11, yaw=y, tilt=t, chips=12, jitter=0.15, k=0.12, taper=0.07) for i, (c, s, y, t) in enumerate(rows)]
    return rf.union(parts, 0.10)


def dome(P):
    """cave_a: 큰 덩어리들이 기대어 만든 둥근 방. 입구는 +Z."""
    Q = flat_floor(P)
    solid = smin(ellipsoid(Q, (0, 0.2, -0.1), (5.35, 5.75, 4.95)), pile(Q, [
        ((-4.3, 1.4, 0.9), (4.2, 6.6, 4.8), 12, (3, 7)), ((4.4, 1.0, -0.7), (4.4, 6.2, 5.4), -9, (-4, -8)),
        ((0.3, 1.6, -3.9), (6.6, 6.6, 3.8), 6, (9, 2)), ((-3.3, 0.6, 4.2), (2.9, 4.9, 3.2), 25, (-6, 5)),
        ((3.5, 0.2, 4.3), (3.0, 4.0, 3.4), -20, (-5, -7)), ((-0.4, 4.1, 3.3), (6.0, 2.2, 3.0), 5, (-8, 4)),
        ((1.9, 4.6, -0.8), (4.6, 2.9, 4.4), 18, (3, -6)), ((-5.9, -0.2, -2.2), (2.4, 2.6, 2.8), 40, (0, 9)),
        ((5.9, -0.2, 2.2), (2.2, 2.0, 2.6), 15, (0, -9))], 910), 0.35)
    solid = rf.weather(solid - 0.22 * np.maximum(-P[:, 1], 0), P, 930, 0.75, 0.16, 0.22, 0.07, 2.0, 0.20)
    H = flat_floor(P, 0.35)
    room = smin(ellipsoid(H, (0, 0.35, -0.10), (4.10, 4.15, 3.60)), ellipsoid(P, (0, 3.78, -0.60), (2.30, 1.50, 2.10)), 0.30)
    # 입구: 위가 둥글고 바깥으로 갈수록 벌어진다.
    A = flat_floor(P, 0.85)
    wide = 1.0 + 0.10 * np.clip((P[:, 2] - 2.5) / 3.0, 0, 2)
    gate = (np.sqrt((A[:, 0] / (1.95 * wide)) ** 2 + ((A[:, 1] - 0.85) / (2.15 * wide)) ** 2) - 1.0) * 1.95
    gate = np.maximum(gate, 1.2 - P[:, 2])
    hollow = smin(room, gate, 0.35)
    hollow = hollow + fbm(P, 0.8, 951, 3) * 0.20 + fbm(P, 2.6, 955, 2) * 0.06
    return smax(solid, -hollow, 0.16)


def bend(t):
    """굽은 굴의 가운데 길(예전 path_b에 z 1.5를 더한 것)."""
    a = np.pi * t
    return np.stack([-4.5 * np.cos(a), 4.0 - 5.0 * np.sin(a)], 1)


def tunnel(P):
    """cave_b: 나란한 두 입구가 뒤에서 이어지는 굽은 굴. 가운데에 넓은 방이 있다."""
    Q = flat_floor(P)
    solid = pile(Q, [
        ((-5.7, 0.8, 0.6), (4.0, 5.4, 6.4), 8, (2, 7)), ((5.8, 0.6, 0.4), (4.0, 5.0, 6.6), -7, (-3, -8)),
        ((0.0, 1.0, -2.9), (8.6, 6.0, 4.2), 3, (7, 2)), ((-3.4, 1.9, -0.9), (5.4, 5.0, 4.6), 32, (4, 5)),
        ((3.6, 1.7, -0.8), (5.4, 5.4, 4.6), -28, (3, -5)), ((0.0, 0.9, 2.6), (4.6, 4.2, 4.6), 11, (-7, 3)),
        ((-4.4, 3.3, 2.4), (5.4, 2.4, 4.0), 6, (-6, 5)), ((4.6, 3.1, 2.3), (5.6, 2.2, 4.0), -10, (-5, -4)),
        ((-7.2, -0.1, 4.0), (2.2, 3.4, 2.6), 28, (-4, 6)), ((7.2, 0.0, 3.7), (2.2, 3.0, 2.8), -18, (-4, -7)),
        ((0.2, 0.0, 4.9), (2.5, 2.5, 2.2), 45, (-6, 2)), ((-0.9, 3.7, -1.9), (4.8, 4.0, 3.6), 24, (6, -7)),
        ((2.6, 3.3, -0.4), (3.4, 2.6, 3.2), -35, (-4, 9)), ((-3.2, -0.2, -4.6), (3.0, 2.8, 2.4), 20, (8, 0))], 970)
    t = np.linspace(0, 1, 90)
    way = bend(t)
    lead = np.linspace(0.12, 4.0, 24)           # 두 끝은 곧게 바깥까지 뚫는다
    way = np.concatenate([way, np.stack([np.full(24, -4.5), 4 + lead], 1), np.stack([np.full(24, 4.5), 4 + lead], 1)])
    swell = np.concatenate([np.exp(-((t - 0.5) / 0.20) ** 2), np.zeros(48)])
    flare = np.concatenate([np.zeros(90), lead, lead]) * 0.10
    side, which = cKDTree(way).query(P[:, [0, 2]])
    H = flat_floor(P, 1.2)
    w = 1.85 + 1.20 * swell[which] + flare[which]
    h = 1.85 + 0.42 * swell[which] + flare[which]
    hollow = (np.sqrt((side / w) ** 2 + ((H[:, 1] - 1.2) / h) ** 2) - 1.0) * np.minimum(w, h)
    # 지붕이 뚫리지 않게 굴 둘레에 0.7m 두께를 채운다. 입구에서는 관처럼 보이지 않게 뺀다.
    solid = smin(solid, hollow - 0.70 + 3.0 * np.maximum(P[:, 2] - 2.4, 0), 0.30)
    solid = rf.weather(solid - 0.22 * np.maximum(-P[:, 1], 0), P, 990, 0.65, 0.14, 0.20, 0.07, 1.8, 0.18)
    hollow = hollow + fbm(P, 0.8, 1011, 3) * 0.16 + fbm(P, 2.6, 1015, 2) * 0.05
    return smax(solid, -hollow, 0.14)


SHAPES = {"cave_a": (dome, (-8.6, 8.2, -7.5, 7.6)), "cave_b": (tunnel, (-9.8, 9.8, -7.4, 7.8))}


def points(me):
    """메시의 정점 배열."""
    p = np.empty(len(me.vertices) * 3)
    me.vertices.foreach_get("co", p)
    return p.reshape(-1, 3)


def build(name):
    """동굴 하나를 가까운 판부터 먼 판까지 만들어 저장한다."""
    make, (x0, x1, z0, z1) = SHAPES[name]
    step = 0.095
    ax = [np.arange(x0, x1, step), np.arange(DEEP - 0.3, 7.4, step), np.arange(z0, z1, step)]
    G = np.stack(np.meshgrid(*ax, indexing="ij"), -1).reshape(-1, 3)
    d = np.concatenate([make(c) for c in np.array_split(G, 12)]).reshape([len(a) for a in ax]).astype(np.float32)
    for k in (0, 2):
        for e in (0, -1):
            cut = [slice(None)] * 3
            cut[k] = e
            if d[tuple(cut)].min() < 0:
                print("  경고: 격자 끝에 닿음", name, k, e)
            d[tuple(cut)] = np.maximum(d[tuple(cut)], step)
    v, f, _, _ = marching_cubes(d, 0.0, spacing=(step,) * 3)
    v = v + [a[0] for a in ax]
    v, f = keep_largest(v, f)
    soft = gaussian_filter(d, 0.16 / step)
    me = bpy.data.meshes.new(name)
    me.from_pydata(v.tolist(), [], f.tolist())
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    bpy.context.view_layer.objects.active = o
    near = None
    for level, goal in enumerate(GOALS[name]):
        m = o.modifiers.new("d", "DECIMATE")
        m.ratio = min(1.0, goal / len(o.data.polygons))
        bpy.ops.object.modifier_apply(modifier="d")
        me = o.data
        p = points(me)
        tri = np.array([t.vertices[:] for t in me.polygons])
        normals = rf.corner_normals(me, 38 if level == 0 else 55)
        if near is None:
            edge = np.clip(0.5 + rf._sample(soft, (p - [a[0] for a in ax]) / step) / 0.16, 0, 1)
            uv = np.stack([rf.bake_ao(p, tri, -99.0, 48, 3.0), edge], 1)
            near = (cKDTree(p), uv)
        else:
            uv = near[1][near[0].query(p, k=4)[1]].mean(1)
        path = rf.write(name, level, p, tri, normals, uv)
        print(os.path.basename(path), len(p), len(tri), p.min(0).round(2), p.max(0).round(2), "그늘", uv[:, 0].mean().round(2))


if __name__ == "__main__":
    for each in sys.argv[1:] or SHAPES:
        build(each)
