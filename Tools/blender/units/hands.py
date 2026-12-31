#!/usr/bin/env python3
"""
hand_* - 1인칭 오른손과 팔. 도구를 쥔 자세 4종(칼, 손도끼, 창, 낚싯대)과 빈손 1종.

    python3 Tools/blender/units/hands.py            # 전부 굽는다(약 2분)
    python3 Tools/blender/units/hands.py knife      # 하나만

산출물
  Assets/_Project/Resources/Models/hand_<이름>.obj       서브메시 1개, UV는 이 모델 전용
  Assets/_Project/Resources/Textures/hand_<이름>.png     살과 소매의 색(그늘 포함), _n.png 노멀맵

방식: 손가락과 팔을 거리 함수(캡슐들의 부드러운 합집합)로 만들어 격자에서 표면을 뽑고, 삼각형을 줄인
메시에 원래 표면의 주름과 색을 굽는다. 뼈대가 없는 고정 자세다. 손목 각도는 쥐는 자세(POSES)에서 팔꿈치
쪽으로 계산하므로, HandToolModels.cs의 자세를 바꾸면 여기도 같은 값으로 맞추고 다시 구워야 한다.

좌표: 원점은 쥐는 지점, 자루 축은 +Y, +Z는 날 쪽이다. 안쪽 계산은 Unity 좌표(왼손계)로 하고,
OBJ에 쓸 때 x 부호와 면 방향을 뒤집는다(Unity OBJ 임포터가 x를 다시 뒤집는다).
크기는 1인칭 표시 크기(실제 손의 HAND 배) 그대로다. 쥐는 물체가 아니므로 밑면 y=0 규약은 따르지 않는다.
"""

import hashlib
import math
import os
import sys

import numpy as np

_UNITS_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(_UNITS_DIR))

HAND = 0.80          # 실제 손 크기에 곱하는 1인칭 표시 배율
ELBOW = (0.47, -0.39, 0.06)  # 카메라 공간에서 팔꿈치가 향하는 곳(화면 밖 오른쪽)
ELBOWS = {"spear": (0.54, -0.33, 0.08), "rod": (0.53, -0.34, 0.07), "open": (0.52, -0.36, 0.08)}
LEANS = {"spear": 0.52, "rod": 0.52}  # 자루가 누울수록 손이 자루에 더 비스듬하다
PARTS = [(-9.0, 0.02, 4000), (0.02, 0.120, 900), (0.120, 0.175, 1150), (0.175, 9.0, 1200)]   # 손목에서의 거리(m)와 삼각형 수: 손, 팔뚝, 소매 단, 소매
TEX = 1024

# 이름: (자루 반지름 앞뒤/좌우(표시 크기), 손 위치, 각도, 자루 둘레로 돌린 각도). 위치와 각도는 HandToolModels.cs와 같다.
POSES = {
    "knife": ((0.0122, 0.0082), (0.205, -0.170, 0.47), (18, -24, 10), 8),
    "axe": ((0.0135, 0.0112), (0.215, -0.180, 0.48), (14, -26, 10), 8),
    "spear": ((0.0103, 0.0103), (0.235, -0.175, 0.46), (32, -18, 8), -4),
    "rod": ((0.0088, 0.0088), (0.220, -0.180, 0.45), (42, -16, 8), -4),
    "open": (None, (0.200, -0.165, 0.46), (-10, -32, 52), 0),   # 빈손: 손바닥을 아래로 뻗은 자세
}


def euler(x, y, z):
    """Unity의 Quaternion.Euler와 같은 회전 행렬."""
    x, y, z = np.radians((x, y, z))
    cx, sx, cy, sy, cz, sz = math.cos(x), math.sin(x), math.cos(y), math.sin(y), math.cos(z), math.sin(z)
    return (np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
            @ np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]))


def yaw(deg):
    return euler(0, deg, 0)


# ── 거리 함수 ────────────────────────────────────────────────────────────────
def capsule(P, a, b, ra, rb):
    """양 끝 굵기가 다른 캡슐까지의 거리와, 축을 따라간 위치(0~1)."""
    a, b = np.asarray(a, np.float32), np.asarray(b, np.float32)
    d = b - a
    t = np.clip(((P - a) @ d) / (d @ d), 0, 1)
    return np.linalg.norm(P - a - t[:, None] * d, axis=1) - (ra + (rb - ra) * t), t


def smin(a, b, k):
    """부드러운 합집합."""
    h = np.clip(0.5 + 0.5 * (b - a) / k, 0, 1)
    return b + (a - b) * h - k * h * (1 - h)


class Hand:
    """손 하나의 뼈대 점들과 표면. 단위는 실제 손 크기(m)."""

    FINGER_Y = (0.0325, 0.0115, -0.0098, -0.0300)
    FINGER_R = (0.0094, 0.0098, 0.0092, 0.0080)
    FINGER_L = (0.97, 1.05, 0.99, 0.80)

    def __init__(self, handle, forearm, twist, lean=0.0):
        """handle: 자루 반지름(z, x) 또는 None(빈손). forearm: 손목에서 팔꿈치 방향. twist: 자루 둘레 회전. lean: 자루에 대한 손의 기울기."""
        self.lean = lean
        self.handle = None if handle is None else (handle[0] / HAND, handle[1] / HAND)
        self.R = yaw(twist)              # 손 공간 -> 도구 공간
        self.f = self.R.T @ np.asarray(forearm, float)
        self.f /= np.linalg.norm(self.f)
        self._grip() if handle is not None else self._open()

    def _grip(self):
        rh = (self.handle[0] + self.handle[1]) * 0.5
        self.fingers = []
        for y, r, s in zip(self.FINGER_Y, self.FINGER_R, self.FINGER_L):
            pts = []
            # MCP -> PIP -> DIP -> 끝: 자루를 감는 극좌표. 끝 두 마디는 납작한 자루에도 살이 닿게 그 방향의 자루 반지름을 쓴다.
            wrap = s ** 0.45
            for ang, off, touch in ((38, 0.0265, 0), (38 + 70 * wrap, 0.0200, 0), (38 + 134 * wrap, r * 0.95 + 0.0010, 1), (38 + 194 * wrap, r * 0.84 - 0.0008, 1)):
                a = math.radians(ang)
                rim = 1 / math.hypot(math.cos(a) / self.handle[1], math.sin(a) / self.handle[0])
                rad = off + (rim if touch else rh)
                pts.append((math.cos(a) * rad, y, math.sin(a) * rad))
            slope = (0.0325 - y) * 0.10
            pts = [(p[0], p[1] - i * slope * 0.35, p[2]) for i, p in enumerate(pts)]
            self.fingers.append((pts, r))
        x = rh + 0.014
        self.wrist = np.array((x - 0.004, -0.006, -0.074))
        self.palm = [((x - 0.001, 0.008 - i * 0.0125, -0.058), self.fingers[i][0][0], 0.0140, 0.0125 - 0.0006 * i) for i in range(4)]
        # 엄지 두덩(크게 불룩하다)과 새끼 쪽 두덩, 엄지와 검지 사이의 살
        self.pads = [((x - 0.012, -0.010, -0.053), (-0.007, 0.032, -0.028), 0.0190, 0.0165),
                     ((x - 0.014, -0.022, -0.049), (x - 0.013, -0.034, -0.024), 0.0170, 0.0145),
                     ((0.004, 0.036, -0.030), (x + 0.002, 0.036, 0.006), 0.0110, 0.0095)]
        # 엄지: 검지 위를 넘어 바깥에서 검지와 중지를 비스듬히 누른다
        o = rh + 0.0320
        self.thumb = [(-0.002, 0.037, -0.036), (-0.018, 0.0510, -0.025), (-o * 0.72, 0.0500, -0.009), (-o * 0.90, 0.0335, 0.0120)]
        # 자루는 손바닥을 비스듬히 지난다. 손 전체를 기울여 손목이 꺾이지 않고 팔로 이어지게 한다
        def lean(q):
            return (q[0], q[1] + self.lean * q[2], q[2])
        self.fingers = [([lean(q) for q in pts], r) for pts, r in self.fingers]
        self.palm = [(lean(a), lean(b), ra, rb) for a, b, ra, rb in self.palm]
        self.pads = [(lean(a), lean(b), ra, rb) for a, b, ra, rb in self.pads]
        self.thumb = [lean(q) for q in self.thumb]
        self.wrist = np.array(lean(self.wrist))

    def _open(self):
        """빈손: 손가락을 자연스럽게 벌려 앞(+Z)으로 뻗고 조금 구부렸다. 손등이 +X, 엄지가 +Y."""
        self.fingers = []
        for i, (y, r, s) in enumerate(zip(self.FINGER_Y, self.FINGER_R, self.FINGER_L)):
            p = np.array((0.004, y, 0.020 - 0.004 * abs(i - 1)))
            pts, bend = [tuple(p)], 8 + i * 4
            for L, b in ((0.043, 15 + i * 3), (0.027, 16 + i * 2), (0.020, 0)):
                a, spread = math.radians(bend), (1.4 - i) * 0.10
                p = p + np.array((-math.sin(a), spread, math.cos(a))) * L * s
                pts.append(tuple(p))
                bend += b
            self.fingers.append((pts, r))
        self.wrist = np.array((0.0, -0.002, -0.073))
        self.palm = [((0.0, 0.017 - i * 0.0115, -0.060), self.fingers[i][0][0], 0.0135, 0.0120) for i in range(4)]
        self.pads = [((-0.004, 0.012, -0.056), (-0.012, 0.040, -0.034), 0.0160, 0.0135),
                     ((-0.004, -0.022, -0.056), (-0.003, -0.031, -0.002), 0.0140, 0.0115)]
        self.thumb = [(-0.012, 0.040, -0.034), (-0.020, 0.058, -0.012), (-0.027, 0.068, 0.018), (-0.033, 0.070, 0.038)]

    # ── 표면 ──
    def sample(self, Pt, detail=True):
        """도구 공간 점들의 (거리, 색). 색은 0~1 sRGB."""
        P = (Pt @ self.R).astype(np.float32)   # R^T * p
        n = len(P)
        red, crease, nail = np.zeros(n, np.float32), np.zeros(n, np.float32), np.zeros(n, np.float32)
        back, grime = np.zeros(n, np.float32), np.zeros(n, np.float32)      # 볕에 탄 바깥쪽, 때가 끼는 자리
        d = None
        for a, b, ra, rb in self.palm + self.pads:
            c, _ = capsule(P, a, b, ra, rb)
            d = c if d is None else smin(d, c, 0.012)

        chains = [(pts, r, False) for pts, r in self.fingers] + [(self.thumb, 0.0112, True)]
        first = None
        for pts, r, thumb in chains:
            pts = [np.array(p) for p in pts]
            first = pts[0] if first is None else first
            radii = [r * 1.12, r * 1.03, r * 0.95, r * 0.84]
            if thumb:
                radii = [r * 1.18, r * 1.00, r * 0.98, r * 0.82]
            f = None
            for i in range(3):
                c, _ = capsule(P, pts[i], pts[i + 1], radii[i], radii[i + 1])
                f = c if f is None else smin(f, c, 0.0035)
            for i in (1, 2):    # 마디: 살짝 불거지고 가로 주름이 잡힌다
                j = P - pts[i]
                dist = np.linalg.norm(j, axis=1)
                axis = pts[i + 1] - pts[i - 1]
                axis /= np.linalg.norm(axis)
                along = j @ axis
                out = pts[i] - (pts[i - 1] + pts[i + 1]) * 0.5      # 굽은 바깥쪽 = 손등 쪽
                out = out / (np.linalg.norm(out) + 1e-9)
                dorsal = np.clip((j @ out) / r, 0, 1) * (dist < r * 1.9)
                f = f - 0.0007 * np.exp(-(dist / (r * 1.25)) ** 4) * dorsal
                if detail:
                    for o in (-0.0026, 0.0, 0.0024):
                        w = np.exp(-((along - o) / 0.00055) ** 2) * dorsal
                        f = f + w * 0.00055
                        crease = np.maximum(crease, w)
                red = np.maximum(red, np.exp(-(dist / (r * 1.3)) ** 2) * (0.35 + 0.65 * dorsal))
                back = np.maximum(back, np.clip(dorsal * 1.4, 0, 1) * np.exp(-(dist / (r * 1.7)) ** 4))
                grime = np.maximum(grime, np.exp(-(dist / (r * 0.95)) ** 2) * dorsal)
            # 손톱: 끝마디 바깥쪽의 납작한 판
            tip, dip = pts[3], pts[2]
            ax = (tip - dip) / np.linalg.norm(tip - dip)
            out = dip - (pts[1] + tip) * 0.5
            out -= ax * (out @ ax)
            out /= np.linalg.norm(out) + 1e-9
            side = np.cross(ax, out)
            j = P - (tip + ax * r * 0.10)
            u, v, w = (j @ ax) / (r * 0.78), (j @ side) / (r * 0.66), (j @ out)
            plate = (np.abs(u) ** 3.2 + np.abs(v) ** 3.2) ** (1 / 3.2)
            mask = np.clip((1.0 - plate) / 0.12, 0, 1) * (w > r * 0.25)
            rim = np.exp(-((plate - 1.04) / 0.07) ** 2) * (w > r * 0.25)
            under = np.exp(-((u - 0.80) / 0.15) ** 2) * (np.abs(v) < 1.0) * (w > r * 0.05)
            if self.handle and pts[0] is first:      # 쥔 손의 검지 끝은 엄지 두덩에 묻힌다. 손톱을 두면 살 위에 네모로 비친다
                mask, rim, under = mask * 0, rim * 0, under * 0
            f = f - mask * 0.00035 + rim * 0.0004
            nail = np.maximum(nail, mask)
            # 손톱 밑(끝 가장자리)과 둘레에 낀 흙
            grime = np.maximum(grime, np.maximum(under * 1.0, rim * 0.45))
            crease = np.maximum(crease, rim * 0.6)
            red = np.maximum(red, np.exp(-(np.linalg.norm(P - tip, axis=1) / (r * 1.5)) ** 2) * 0.7)
            d = smin(d, f, 0.0065 if not thumb else 0.010)

        # 손등: 손가락뼈 머리와 힘줄
        for pts, r in self.fingers:
            m = np.array(pts[0])
            out = np.array((1.0, 0, 0.35)) / 1.06
            k = np.exp(-(np.linalg.norm(P - m - out * r * 0.9, axis=1) / 0.0088) ** 2)
            d = d - 0.0021 * k
            red = np.maximum(red, k * 0.8)
            c, t = capsule(P, m + out * 0.0118, self.wrist + np.array((0.017, m[1] * 0.35, 0.012)), 0.0016, 0.0010)
            d = d - 0.0009 * np.exp(-(np.clip(c, 0, 1) / 0.0022) ** 2)

        # 손목과 팔뚝: 납작한 손목(캡슐 둘)에서 굵은 팔뚝으로
        f = self.f
        side = np.array((0.0, 1.0, 0.0)) - f * f[1]
        side = side / np.linalg.norm(side)
        W = self.wrist
        L = 0.78          # 휘두를 때 소매 끝이 화면에 들어오지 않는 길이
        arm = None
        for s in (-1, 1):
            a = W + side * 0.0115 * s + f * 0.006
            m = W + f * 0.13 + side * 0.016 * s
            e = W + f * L + side * 0.016 * s
            c1, _ = capsule(P, a, m, 0.0185, 0.0290)
            c2, _ = capsule(P, m, e, 0.0290, 0.0345)
            c = smin(c1, c2, 0.02)
            arm = c if arm is None else smin(arm, c, 0.016)
        k = np.exp(-(np.linalg.norm(P - W - np.array((0.016, -0.018, 0.0)), axis=1) / 0.010) ** 2)
        arm = arm - 0.0022 * k      # 자뼈 머리
        d = smin(d, arm, 0.020)

        rng_noise = _noise3(P * 95.0) * 0.6 + _noise3(P * 260.0) * 0.4
        fine = _noise3(P * 1100.0)
        if detail:
            d = d + (fine - 0.5) * 0.00022
        # 핏줄
        along = (P - W) @ f
        vein = np.zeros(n, np.float32)
        for q, (y0, y1) in enumerate(((0.010, -0.004), (-0.006, 0.010))):
            a = W + np.array((0.014, 0, 0.030)) + np.array((0, y0, 0))
            b = W + f * 0.13 + side * y1 + np.cross(side, f) * (0.027 if np.cross(side, f)[0] > 0 else -0.027)
            wob = np.stack([np.zeros(n), np.sin(along * 90 + q * 2) * 0.0022, np.zeros(n)], 1).astype(np.float32)
            c, _ = capsule(P + wob, a, b, 0.0004, 0.0004)
            vein = np.maximum(vein, np.exp(-(np.clip(c, 0, 1) / 0.0021) ** 2))
        d = d - vein * 0.0005

        # 색: 볕에 그을린 살. 손등은 조금 진하고 마디와 손끝은 붉다.
        base = np.array((0.665, 0.460, 0.335), np.float32)
        tan = np.array((0.525, 0.335, 0.220), np.float32)
        radial0 = P - W - along[:, None] * f
        outer = np.clip((P[:, 0] - W[0] - f[0] * along) / 0.016 + 0.25, 0, 1)      # 손등과 팔 바깥쪽
        outer = np.maximum(outer, np.clip(radial0 @ side / 0.022, 0, 1) * np.clip(along / 0.03 + 0.5, 0, 1))   # 화면에 보이는 엄지 쪽 팔
        back = np.maximum(back, outer) * (0.75 + 0.35 * rng_noise)
        col = base * (1 - 0.80 * np.clip(back, 0, 1))[:, None] + tan * (0.80 * np.clip(back, 0, 1))[:, None]
        col = col * (0.90 + 0.20 * rng_noise)[:, None] * (0.965 + 0.07 * fine)[:, None]
        col += red[:, None] * np.array((0.050, -0.045, -0.045), np.float32)
        col += vein[:, None] * np.array((-0.045, -0.015, 0.005), np.float32)
        col *= (1 - 0.30 * np.clip(crease, 0, 1))[:, None]
        nailcol = np.array((0.660, 0.490, 0.385), np.float32)
        col = col * (1 - nail[:, None]) + nailcol * nail[:, None]
        dirt = np.clip(_noise3(P * 38.0 + 7.0) * 0.6 + _noise3(P * 130.0 + 3.0) * 0.55 - 0.60, 0, 1) * 1.5 * (1 - nail * 0.5)
        col = col * (1 - 0.45 * np.clip(dirt, 0, 0.8))[:, None] + np.array((0.20, 0.145, 0.095), np.float32) * (0.40 * np.clip(dirt, 0, 0.8))[:, None]

        g = np.clip(grime * (0.35 + 1.1 * _noise3(P * 210.0 + 5.0)), 0, 1) * 0.85
        col = col * (1 - g)[:, None] + np.array((0.150, 0.105, 0.070), np.float32) * g[:, None]
        # 팔에 말라붙은 흙: 쓸린 방향으로 길게 끌린 얼룩. 갈라진 긁힌 자국은 베인 상처로 읽혀 넣지 않는다
        q = np.stack([along * 26.0, radial0 @ side * 95.0, radial0 @ np.cross(side, f) * 95.0], 1).astype(np.float32)
        mud = np.clip((_noise3(q + 13.0) * 0.62 + _noise3(q * 3.1 + 5.0) * 0.38 - 0.545) * 5.0, 0, 1) * (0.45 + 0.7 * _noise3(P * 420.0))
        mud = np.clip(mud * np.clip(along / 0.02 + 0.8, 0, 1), 0, 0.20)[:, None]
        col = col * (1 - mud) + np.array((0.345, 0.250, 0.165), np.float32) * mud

        # 걷어 올린 소매: 팔뚝 가운데부터. 접힌 단 두 겹과 주름.
        radial = P - W - along[:, None] * f
        ang = np.arctan2(radial @ np.cross(side, f), radial @ side)
        start = 0.128 + 0.004 * np.sin(ang * 2 + 0.7) + 0.0015 * np.sin(ang * 5)
        # 해진 단: 올이 풀려 끝이 들쭉날쭉하고 군데군데 이가 빠졌다
        ring = np.stack([np.cos(ang), np.sin(ang), np.zeros(n)], 1).astype(np.float32)
        fray = _noise3(ring * 9.0 + 4.0)
        start = start + 0.0050 * np.clip(fray - 0.55, 0, 1) * 2 + 0.0022 * (_noise3(ring * 55.0 + 2.0) - 0.5)
        s = along - start
        # 천 주름: 고르게 반복되면 주름관처럼 보이므로 비스듬히 끌린 노이즈로 만든다
        fold = np.stack([s * 34.0 + 0.9 * np.sin(ang + 0.6), np.cos(ang) * 1.5, np.sin(ang) * 1.5], 1).astype(np.float32)
        wrinkle = 0.0040 * (_noise3(fold + 9.0) - 0.5) + 0.0016 * (_noise3(fold * 2.7 + 17.0) - 0.5)
        cuff = np.where(s < 0.034, 0.0052 + 0.0010 * np.sin(np.clip(s / 0.034, 0, 1) * math.pi), 0.0036)
        cuff = cuff + wrinkle * np.where(s < 0.034, 0.35, 1.0) - 0.0006 * np.exp(-((s - 0.017) / 0.0007) ** 2)
        weave = np.sin(ang * 230) * np.sin(along * 5200)
        stitch = np.exp(-((s - 0.0045) / 0.0006) ** 2) * (np.sin(ang * 90) > -0.2)
        sleeve = arm - cuff - (weave * 0.00012 if detail else 0) - stitch * 0.0004
        sleeve = np.maximum(sleeve, -s * 0.85)
        cloth = sleeve < d
        d = np.minimum(d, sleeve)
        ccol = np.array((0.400, 0.475, 0.500), np.float32) * (0.88 + 0.24 * rng_noise)[:, None] * (1 + 0.05 * weave)[:, None]
        # 가까이에서 흐려 보이지 않게 주름의 밝기와 성긴 실의 굵기 차이를 색에도 넣는다
        slub = np.stack([along * 900.0, np.cos(ang) * 6.0, np.sin(ang) * 6.0], 1).astype(np.float32)
        warp = np.stack([along * 14.0, np.cos(ang) * 60.0, np.sin(ang) * 60.0], 1).astype(np.float32)
        ccol = ccol * (1 + wrinkle * 55.0 + 0.16 * (_noise3(slub) - 0.5) + 0.16 * (_noise3(warp) - 0.5))[:, None]
        seam = (0.60 * np.exp(-((s - 0.017) / 0.0008) ** 2))[:, None]
        ccol = ccol * (1 - seam) + np.array((0.215, 0.265, 0.300), np.float32) * seam + (stitch * 0.16)[:, None]
        stain = np.clip(_noise3(P * 24.0 + 11.0) - 0.52, 0, 1) * 2.2
        ccol = ccol * (1 - 0.5 * np.clip(stain, 0, 0.7))[:, None] + np.array((0.30, 0.24, 0.17), np.float32) * (0.35 * np.clip(stain, 0, 0.7))[:, None]
        # 소매에 말라붙은 모래와 땀 얼룩, 바랜 단 끝
        sand = np.clip(np.exp(-np.clip(s, 0, 1) / 0.022) * 0.55 + (_noise3(P * 52.0 + 21.0) - 0.70) * 1.6, 0, 1) * (0.55 + 0.7 * _noise3(P * 620.0))
        sand = np.clip(sand, 0, 0.75)[:, None]
        ccol = ccol * (1 - sand) + np.array((0.560, 0.480, 0.350), np.float32) * sand
        ccol = ccol + (np.exp(-(s / 0.0016) ** 2) * 0.10)[:, None]
        col[cloth] = ccol[cloth]
        return d, np.clip(col, 0, 1)

    def surface(self, voxel):
        """격자에서 표면을 뽑는다. (정점, 면, 바깥 법선, 색)"""
        from skimage.measure import marching_cubes
        end = self.wrist + self.f * 0.76
        pts = np.array([p for f, _ in self.fingers for p in f] + list(self.thumb) + [tuple(self.wrist), tuple(end)])
        pts = pts @ self.R.T
        lo, hi = pts.min(0) - 0.055, pts.max(0) + 0.055
        ax = [np.arange(a, b, voxel, dtype=np.float32) for a, b in zip(lo, hi)]
        # 거친 격자로 표면 근처만 골라 계산을 줄인다
        step = 6
        vol = np.full([len(a) for a in ax], 0.02, np.float32)
        ca = [a[step // 2::step] for a in ax]
        C = np.stack(np.meshgrid(*ca, indexing="ij"), -1).reshape(-1, 3)
        cd = self.sample(C, detail=False)[0].reshape([len(a) for a in ca])
        near = np.abs(cd) < voxel * step * 1.1 + 0.004
        full = np.where(cd < 0, -0.02, 0.02)
        idx = [np.minimum(np.arange(len(a)) // step, len(c) - 1) for a, c in zip(ax, ca)]
        N = near[np.ix_(*idx)]
        vol[:] = full[np.ix_(*idx)]
        ii = np.argwhere(N)
        for s in range(0, len(ii), 400000):
            q = ii[s:s + 400000]
            P = np.stack([ax[k][q[:, k]] for k in range(3)], 1)
            vol[q[:, 0], q[:, 1], q[:, 2]] = self.sample(P)[0]
        # 팔꿈치 쪽은 화면 밖이므로 평평하게 자른다
        v, f, _, _ = marching_cubes(vol, 0.0)
        v = v * voxel + lo
        eps = 0.0004
        col = np.zeros_like(v)
        nor = np.zeros_like(v)
        for s in range(0, len(v), 200000):
            p = v[s:s + 200000]
            d0, c = self.sample(p)
            col[s:s + 200000] = c
            for k in range(3):
                o = np.zeros(3); o[k] = eps
                nor[s:s + 200000, k] = self.sample(p + o)[0] - self.sample(p - o)[0]
        nor /= np.linalg.norm(nor, axis=1, keepdims=True) + 1e-9
        # 접힌 곳의 그늘: 표면에서 조금 떨어진 점이 다시 살에 가까우면 어둡게
        occ = np.zeros(len(v))
        for h in (0.003, 0.007, 0.014):
            for s in range(0, len(v), 200000):
                q = v[s:s + 200000] + nor[s:s + 200000] * h
                dd = self.sample(q, detail=False)[0]
                if self.handle:
                    r = np.hypot(q[:, 0] / self.handle[1], q[:, 2] / self.handle[0])
                    dd = np.minimum(dd, (r - 1) * min(self.handle))
                occ[s:s + 200000] += np.clip(1 - dd / h, 0, 1) / 3
        col = col * (1 - 0.55 * np.clip(occ, 0, 1) ** 1.3)[:, None] * np.stack(
            [np.ones(len(v)), 1 - 0.10 * occ, 1 - 0.12 * occ], 1)
        fn = np.cross(v[f[:, 1]] - v[f[:, 0]], v[f[:, 2]] - v[f[:, 0]])
        if (fn * nor[f[:, 0]]).sum() < 0:
            f = f[:, ::-1]
        return v * HAND, f, nor, np.clip(col, 0, 1)


def _noise3(P):
    """값이 부드럽게 변하는 3차원 노이즈(0~1). 정수 격자의 해시를 보간한다."""
    i = np.floor(P).astype(np.int64)
    f = (P - i).astype(np.float32)
    f = f * f * (3 - 2 * f)
    out = np.zeros(len(P), np.float32)
    for dx in (0, 1):
        for dy in (0, 1):
            for dz in (0, 1):
                h = ((i[:, 0] + dx) * 73856093 ^ (i[:, 1] + dy) * 19349663 ^ (i[:, 2] + dz) * 83492791) & 0xFFFFFFFF
                h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
                h = ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
                w = (f[:, 0] if dx else 1 - f[:, 0]) * (f[:, 1] if dy else 1 - f[:, 1]) * (f[:, 2] if dz else 1 - f[:, 2])
                out += w * h.astype(np.float32)
    return out


def make(name):
    """자세 이름에 맞는 손을 만든다."""
    handle, pos, eul, twist = POSES[name]
    R = euler(*eul)
    f = R.T @ (np.array(ELBOWS.get(name, ELBOW)) - np.array(pos))
    return Hand(handle, f, twist, LEANS.get(name, 0.36))


# ── 게임용 메시로 굽기 ───────────────────────────────────────────────────────
def bake(name):
    """고해상도 표면을 만들고, 줄인 메시에 색과 노멀을 구워 OBJ와 PNG로 내보낸다."""
    import bpy
    import mgbuild as mg

    v, f, _, col = make(name).surface(0.0008)
    v = v * np.array((-1.0, 1.0, 1.0))      # Unity 좌표 -> OBJ 좌표
    f = f[:, ::-1]
    mg.reset_scene()
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 1

    def mesh_object(label):
        me = bpy.data.meshes.new(label)
        me.from_pydata(v.tolist(), [], f.tolist())
        me.polygons.foreach_set("use_smooth", np.ones(len(me.polygons), bool))
        ob = bpy.data.objects.new(label, me)
        bpy.context.collection.objects.link(ob)
        return ob

    high, low = mesh_object("high"), mesh_object("hand")
    attr = high.data.color_attributes.new("c", "FLOAT_COLOR", "POINT")
    lin = np.where(col > 0.04045, ((col + 0.055) / 1.055) ** 2.4, col / 12.92)
    attr.data.foreach_set("color", np.c_[lin, np.ones(len(lin))].astype(np.float32).ravel())
    hm = bpy.data.materials.new("high")
    hm.use_nodes = True
    nt = hm.node_tree
    em, vc = nt.nodes.new("ShaderNodeEmission"), nt.nodes.new("ShaderNodeVertexColor")
    vc.layer_name = "c"
    nt.links.new(vc.outputs[0], em.inputs[0])
    nt.links.new(em.outputs[0], next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL").inputs[0])
    high.data.materials.append(hm)

    bpy.context.view_layer.objects.active = low
    mod = low.modifiers.new("d", "DECIMATE")
    mod.ratio = min(1.0, 90000 / len(f))
    bpy.ops.object.modifier_apply(modifier="d")
    # 부위마다 정한 수까지 따로 줄인다. 한꺼번에 줄이면 주름진 소매가 면을 다 가져가 손끝이 각진다.
    # 정점 그룹 값이 1인 곳은 건드리지 않으므로 줄일 부위만 0으로 둔다.
    hand = make(name)
    wrist, ax = hand.R @ hand.wrist * HAND, hand.R @ hand.f
    for lo, hi, count in PARTS:
        P = np.empty(len(low.data.vertices) * 3)
        low.data.vertices.foreach_get("co", P)
        along = (P.reshape(-1, 3) * (-1.0, 1.0, 1.0) - wrist) @ ax / HAND
        here = (along >= lo) & (along < hi)
        group = low.vertex_groups.new(name="keep")
        group.add(np.nonzero(~here)[0].tolist(), 1.0, "REPLACE")
        have = sum(all(here[k] for k in q.vertices) for q in low.data.polygons)
        mod = low.modifiers.new("d2", "DECIMATE")
        mod.vertex_group, mod.invert_vertex_group = "keep", True
        mod.ratio = 1 - max(0, have - count) / len(low.data.polygons)
        bpy.ops.object.modifier_apply(modifier="d2")
        low.vertex_groups.clear()
    mg.triangulate(low)
    unfold(low, high)
    low.data.polygons.foreach_set("use_smooth", np.ones(len(low.data.polygons), bool))
    bpy.ops.object.select_all(action="DESELECT")
    low.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    # 조각이 나쁘게 놓이면 그림의 절반이 비어 살결이 흐려진다. 채움이 모자라면 나누는 각도를 바꿔 다시 편다.
    for angle in (62, 54, 58, 50, 46):
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=0.006)
        bpy.ops.object.mode_set(mode="OBJECT")
        uv = np.empty(len(low.data.loops) * 2)
        low.data.uv_layers.active.data.foreach_get("uv", uv)
        a, b, c = uv.reshape(-1, 3, 2).transpose(1, 0, 2)
        fill = np.abs((b - a)[:, 0] * (c - a)[:, 1] - (b - a)[:, 1] * (c - a)[:, 0]).sum() / 2
        print(f"UV {angle}: {fill:.2f}")
        if fill > 0.48:
            break

    lm = bpy.data.materials.new("low")
    lm.use_nodes = True
    low.data.materials.append(lm)
    node = lm.node_tree.nodes.new("ShaderNodeTexImage")
    lm.node_tree.nodes.active = node
    high.select_set(True)
    bpy.context.view_layer.objects.active = low
    for suffix, kind in (("", "EMIT"), ("_n", "NORMAL")):
        img = bpy.data.images.new("hand" + suffix, TEX, TEX)
        img.colorspace_settings.name = "sRGB" if kind == "EMIT" else "Non-Color"
        node.image = img
        bpy.ops.object.bake(type=kind, use_selected_to_active=True, cage_extrusion=0.006, max_ray_distance=0.013,
                            margin=32, normal_space="TANGENT")
        fill_missed(img, kind)
        img.filepath_raw = os.path.join(mg.TEXTURES_DIR, f"hand_{name}{suffix}.png")
        img.file_format = "PNG"
        img.save()
        write_meta(img.filepath_raw, os.path.join(mg.TEXTURES_DIR, "boss_a%s.png.meta" % suffix), "tex")

    high.select_set(False)
    out = os.path.join(mg.MODELS_DIR, f"hand_{name}.obj")
    mg.export_obj(low, out)
    mg.inject_usemtl(out)
    write_meta(out, os.path.join(mg.MODELS_DIR, "raft_motor.obj.meta"), "model")
    write_meta(out[:-4] + ".mtl", os.path.join(mg.MODELS_DIR, "raft_motor.mtl.meta"), "model")
    print(f"HAND {name}: {len(f)} -> {len(low.data.polygons)} tris")


def fill_missed(img, kind):
    """굽는 광선이 표면을 못 찾은 곳은 검게 남아 소매의 얼룩으로 보인다. 둘레의 값으로 메운다."""
    px = np.empty(TEX * TEX * 4, np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(TEX, TEX, 4)
    bad = px[..., :3].max(-1) < 0.03 if kind == "EMIT" else px[..., 2] < 0.45
    total = int(bad.sum())
    for _ in range(TEX):
        if not bad.any() or bad.all():
            break
        w = (~bad).astype(np.float32)
        acc, cnt = np.zeros_like(px[..., :3]), np.zeros_like(w)
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            acc += np.roll(px[..., :3] * w[..., None], (dy, dx), (0, 1))
            cnt += np.roll(w, (dy, dx), (0, 1))
        edge = bad & (cnt > 0)
        px[edge, :3] = acc[edge] / cnt[edge][:, None]
        bad &= ~edge
    px[..., 3] = 1.0
    img.pixels.foreach_set(px.ravel())
    print(f"FILLED {kind} {total}")


def unfold(low, high):
    """감축하다 접힌 삼각형을 편다. 그대로 두면 구울 때 살갗에 별 모양 흠이 남는다."""
    import bmesh
    from mathutils.bvhtree import BVHTree
    bm = bmesh.new()
    bm.from_mesh(low.data)
    tree = BVHTree.FromPolygons([v.co for v in high.data.vertices], [tuple(q.vertices) for q in high.data.polygons])
    for _ in range(40):
        bmesh.ops.dissolve_degenerate(bm, dist=1e-5, edges=bm.edges[:])
        bmesh.ops.triangulate(bm, faces=[q for q in bm.faces if len(q.verts) > 3])
        bm.normal_update()
        # 이웃 면과 맞서거나 원래 살갗의 방향과 맞서는 면이 접힌 면이다.
        folded = {v for e in bm.edges if len(e.link_faces) == 2 and e.link_faces[0].normal.dot(e.link_faces[1].normal) < -0.3 for v in e.verts}
        folded |= {v for q in bm.faces if q.normal.dot(tree.find_nearest(q.calc_center_median())[1]) < -0.2 for v in q.verts}
        folded = [v for v in folded if not v.is_boundary]
        if not folded:
            break
        # 접힌 꼭짓점을 이웃의 가운데로 옮긴 뒤 원래 표면에 다시 붙인다.
        goal = {v: sum((e.other_vert(v).co for e in v.link_edges), v.co * 0) / len(v.link_edges) for v in folded}
        for v, co in goal.items():
            v.co = tree.find_nearest(co)[0]
    print("UNFOLD left", len(folded))
    bm.to_mesh(low.data)
    bm.free()


def write_meta(path, template, kind):
    """같은 종류의 기존 .meta 설정을 쓰고 GUID만 새로 준다. 텍스처는 1024로 제한한다."""
    if os.path.exists(path + ".meta"):
        return
    text = open(template, encoding="utf-8").read()
    old = text.split("guid: ", 1)[1][:32]
    text = text.replace(old, hashlib.md5(("LostSurvivor/" + kind + "/" + os.path.basename(path)).encode()).hexdigest())
    if kind == "tex":
        text = text.replace("maxTextureSize: 2048", "maxTextureSize: 1024")
    open(path + ".meta", "w", encoding="utf-8", newline="\n").write(text)


if __name__ == "__main__":
    for n in sys.argv[1:] or POSES:
        bake(n)
