"""줍는 코코넛의 모델과 그림을 만든다.

    python3 pickups.py <Assets/_Project/Resources 경로>

모델은 유니티 기본 구와 같은 규격(모든 점이 -0.5~0.5)이다. 그래서 크기, 충돌, 놓는 높이 계산이 그대로 맞는다.
껍질째 마른 열매가 옆으로 누운 모습이고, 세 줄의 무딘 모와 꼭지 받침이 있다. 바닥은 y = -0.5에 닿는다.
그림은 coconut.png(아래 86%가 껍질, 위 띠가 꼭지 받침)와 요철 coconut_n.png다.
CreateColorMaterial이 그림을 1.5배로 되풀이하므로 모델의 UV는 1.5로 나눠 적는다.
"""
import os
import sys

import numpy as np
from PIL import Image

from ground_props import meta, mix, smooth

TILING = 1.5
TINT = (0.80, 0.69, 0.56)    # 게임이 곱하는 색. IslandResourceSpawner.CoconutHuskColor와 같아야 한다
BODY = 0.86                 # 그림에서 껍질이 차지하는 높이
W, H = 512, 1024


def wave(rng, b, count, rough):
    """둘레로 이어지는 잔물결. 섬유 다발의 얕은 골을 만든다."""
    return sum(rng.normal() * np.sin(k * b + rng.uniform(0, 6.28)) for k in range(count, count + 4)) * rough


def coconut(path, seed, width, tilt):
    """열매 하나를 쓴다. 긴 축은 x이고, 꼭지가 +x쪽으로 tilt도만큼 들린다."""
    rng = np.random.default_rng(seed)
    sides, rings = 28, 16
    around = 2 * np.pi * np.arange(sides + 1) / sides
    around[-1] = 0
    dent, lean = rng.uniform(0, 6.28, 2)
    lean = lean * 0.1 - 0.3          # 세 모 가운데 둘이 땅을 짚고 눕는다(모 하나로 서면 팽이처럼 보인다)
    pts, uv, faces = [], [], []

    def radius(t, b):
        """길이 t(0 = 뾰족한 끝, 1 = 꼭지)와 둘레 b에서의 굵기."""
        fat = np.sin(np.pi * t ** 0.86) ** 0.66
        ridge = 1 + 0.085 * np.cos(3 * b + lean) * np.sin(np.pi * t) ** 0.5 + 0.02 * np.cos(6 * b + 2 * lean)
        sag = 1 - 0.07 * np.exp(-((t - 0.55) / 0.22) ** 2) * smooth(0.3, 1.0, np.cos(b - dent))       # 마르며 꺼진 자리
        return fat * ridge * sag

    fibre = wave(rng, around, 7, 0.006)
    for r in range(rings + 1):
        t = 0.5 - 0.5 * np.cos(np.pi * r / rings)
        for s in range(sides + 1):
            k = width * radius(t, around[s]) * (1 + fibre[s] * np.sin(np.pi * t))
            pts.append((t - 0.5 + 0.02 * np.sin(3 * t), k * np.cos(around[s]), k * np.sin(around[s])))
            uv.append((s / sides, t * BODY))
    for r in range(rings):
        for s in range(sides):
            p, q = r * (sides + 1) + s, (r + 1) * (sides + 1) + s
            if r > 0:
                faces.append((p, p + 1, q))
            if r < rings - 1:
                faces.append((p + 1, q + 1, q))
    groups = [(0, len(pts))]

    # 꼭지 받침: 마른 꽃받침 여섯 조각이 끝을 덮고 가장자리가 조금 들린다. 가운데에 부러진 자루가 남아 있다.
    first, lobes = len(pts), 24
    end = pts[-1][0]
    rows = ((0.0, 0.030), (0.045, 0.030), (0.10, 0.018), (0.165, -0.012))
    for i, (reach, _) in enumerate(rows):
        for s in range(lobes + 1):
            b = 2 * np.pi * (s % lobes) / lobes
            lobe = 1 + (0.30 * abs(np.cos(3 * b)) ** 0.6 - 0.18) * (i / 3) ** 2
            k = reach * lobe
            # 받침은 열매의 둥근 끝을 따라 내려간다.
            t = 1 - np.interp(k, width * np.array([radius(x, b) for x in np.linspace(1, 0.7, 24)]), np.linspace(0, 0.3, 24))
            lift = 0.012 + (0.016 * abs(np.cos(3 * b)) if i == 3 else 0.006)
            x = t - 0.5 + 0.02 * np.sin(3 * t) + lift
            pts.append((min(x, end + 0.02), k * np.cos(b), k * np.sin(b)))
            uv.append((s / lobes, 0.99 - 0.115 * i / 3))
    for i in range(3):
        for s in range(lobes):
            p, q = first + i * (lobes + 1) + s, first + (i + 1) * (lobes + 1) + s
            if i:
                faces.append((p, p + 1, q))
            faces.append((p + 1, q + 1, q))
    cap = [(a, c, b) for a, b, c in faces if a >= first]
    faces = [f for f in faces if f[0] < first] + [(a, b, c) for a, c, b in cap]
    groups.append((first, len(pts)))
    first = len(pts)
    for i, (x, k) in enumerate(((0.0, 0.040), (0.034, 0.032), (0.036, 0.0))):
        for s in range(7):
            b = 2 * np.pi * (s % 6) / 6
            pts.append((end + x + (0.012 * np.cos(b) if i == 1 else 0), k * np.cos(b), k * np.sin(b)))
            uv.append((s / 6 * 0.3, 0.985 - 0.03 * (i == 0)))
    for i in range(2):
        for s in range(6):
            p, q = first + i * 7 + s, first + (i + 1) * 7 + s
            faces.append((p, p + 1, q))
            if i == 0:
                faces.append((p + 1, q + 1, q))
    groups.append((first, len(pts)))

    v = np.array(pts)
    a = np.radians(tilt)
    v = v @ np.array([[np.cos(a), np.sin(a), 0], [-np.sin(a), np.cos(a), 0], [0, 0, 1]])
    v[:, 0] -= (v[:, 0].max() + v[:, 0].min()) / 2
    v[:, 0] *= min(1, 0.5 / np.abs(v[:, 0]).max())
    v[:, 1] += -0.5 - v[:, 1].min()
    assert np.abs(v).max() <= 0.5001, np.abs(v).max(0)

    f = np.array(faces)
    # 모두 바깥을 보게 맞춘다(받침은 열매의 중심에서 본 바깥).
    middle = (v[:groups[0][1]].max(0) + v[:groups[0][1]].min(0)) / 2
    normal = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
    wrong = np.einsum('ij,ij->i', normal, v[f].mean(1) - middle) < 0
    f[wrong] = f[wrong][:, ::-1]
    normal[wrong] *= -1
    n = np.zeros_like(v)
    for k in range(3):
        np.add.at(n, f[:, k], normal)
    for start, stop in groups:
        _, inverse = np.unique(np.round(v[start:stop] * 1e5).astype(int), axis=0, return_inverse=True)
        total = np.zeros((inverse.max() + 1, 3))
        np.add.at(total, inverse.ravel(), n[start:stop])
        n[start:stop] = total[inverse.ravel()]
    n /= np.linalg.norm(n, axis=1)[:, None] + 1e-12
    # 아랫면은 땅에서 되비친 빛을 받는다. 게임에는 그 빛이 없어 새까매지므로 아래를 보는 노멀을 옆으로 눕힌다.
    n[:, 1] = np.where(n[:, 1] < 0, n[:, 1] * 0.35, n[:, 1])
    n /= np.linalg.norm(n, axis=1)[:, None] + 1e-12
    with open(path, 'w', newline='\n') as out:
        out.write('# pickups.py\no %s\n' % os.path.basename(path)[:-4])
        for row in v:
            out.write('v %.4f %.4f %.4f\n' % tuple(row))
        for row in uv:
            out.write('vt %.4f %.4f\n' % (row[0] / TILING, row[1] / TILING))
        for row in n:
            out.write('vn %.3f %.3f %.3f\n' % tuple(row))
        for a, b, c in f + 1:
            out.write('f %d/%d/%d %d/%d/%d %d/%d/%d\n' % (a, a, a, b, b, b, c, c, c))
    print('%-20s %4d' % (os.path.basename(path)[:-4], len(f)))


def noise(rng, beta, across=1.0, along=1.0, low=1):
    """사방으로 이어지는 잡음(평균 0, 표준편차 1). along이 작으면 세로로 길게 늘어난다."""
    fx, fy = np.meshgrid(np.fft.fftfreq(W, 1.0 / W), np.fft.fftfreq(H, 1.0 / H) / 2)
    r = np.hypot(fx / across, fy / along)
    r[0, 0] = 1
    amp = np.where(r >= low, r ** (-beta), 0)
    amp[0, 0] = 0
    out = np.fft.ifft2(amp * np.exp(2j * np.pi * rng.random((H, W)))).real
    return (out - out.mean()) / out.std()


def picture(folder):
    """마른 껍질 그림. 긴 섬유가 세로로 흐르고, 바랜 데와 썩어 짙은 데, 벗겨져 속 섬유가 드러난 데가 섞인다."""
    rng = np.random.default_rng(81)
    v = 1 - (np.arange(H)[:, None] + 0.5) / H
    broad, patch = noise(rng, 1.7), noise(rng, 1.5, 1.0, 0.7)
    strand = noise(rng, 0.8, 5.0, 0.16, 3)          # 섬유 다발
    thread = noise(rng, 0.35, 6.0, 0.12, 8)         # 실오라기
    fine = noise(rng, 0.3, low=40)
    bare = smooth(0.75, 1.15, noise(rng, 1.35, 1.0, 0.45, 2) + 0.20 * strand)      # 겉껍질이 벗겨진 자리
    rot = smooth(0.6, 1.7, patch + 0.15 * strand)
    scar = smooth(1.5, 2.1, noise(rng, 1.0, 1.4, 1.0, 6))
    h = strand * (0.55 + 0.9 * bare) + thread * (0.35 + 0.6 * bare) + fine * 0.18 - bare * 1.2 - scar * 0.8
    c = mix((0.560, 0.475, 0.360), (0.405, 0.325, 0.235), np.clip(0.5 + 0.24 * broad, 0, 1))
    c = c * (1 - bare[..., None]) + np.array((0.475, 0.365, 0.240)) * bare[..., None]
    c = c * (1 - rot[..., None] * 0.62) + np.array((0.185, 0.145, 0.110)) * rot[..., None] * 0.62
    c = c * (1 + 0.075 * strand + 0.085 * thread + 0.05 * fine - 0.35 * scar)[..., None]
    shade = smooth(0.10, 0.0, v) * 0.35 + smooth(0.79, BODY, v) * 0.40              # 뾰족한 끝과 받침 밑은 어둡다
    c = c * (1 - shade)[..., None]
    # 누운 열매의 아래쪽(둘레의 가운데)은 모래가 묻고 모래빛이 비쳐 밝은 갈색이다.
    u = (np.arange(W)[None, :] + 0.5) / W
    under = smooth(0.21, 0.03, np.abs(u - 0.5) + 0.02 * broad + 0.012 * strand)[..., None]
    dusty = c * 1.35 + np.array((0.075, 0.055, 0.035))
    c = c * (1 - under) + dusty * under
    cap = (v > BODY + 0.005).astype(float)[..., None]
    sepal = mix((0.40, 0.325, 0.235), (0.235, 0.18, 0.13), np.clip(0.5 + 0.3 * noise(rng, 1.2, 3.0, 0.5, 2), 0, 1))
    c = c * (1 - cap) + sepal * (1 + 0.08 * thread)[..., None] * cap
    c = c / np.array(TINT)
    n = np.dstack([(np.roll(h, 1, 1) - np.roll(h, -1, 1)) * 0.27, (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.27, np.ones((H, W))])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray((np.clip(c, 0.02, 1) * 255).astype(np.uint8)).save(folder + '/coconut.png')
    Image.fromarray(((n * 0.5 + 0.5) * 255).astype(np.uint8)).save(folder + '/coconut_n.png')


def main(resources):
    """모델 두 개와 그림 두 장을 쓴다."""
    for name, seed, width, tilt in (('a', 11, 0.375, 7.0), ('b', 29, 0.36, -4.0)):
        path = resources + '/Models/pickup_coconut_%s.obj' % name
        coconut(path, seed, width, tilt)
        meta(resources + '/Models/prop_pebble_a.obj', path)
    picture(resources + '/Textures')
    size = ((r'maxTextureSize: \d+', 'maxTextureSize: 1024'),)
    meta(resources + '/Textures/rock.png', resources + '/Textures/coconut.png', size)
    meta(resources + '/Textures/rock_n.png', resources + '/Textures/coconut_n.png', size)


if __name__ == '__main__':
    main(sys.argv[1])
