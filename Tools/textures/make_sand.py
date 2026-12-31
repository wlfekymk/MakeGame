"""해변 모래 그림 세 장을 만든다. 모두 사방으로 이어진다.

sand.png     색(RGB, 한 장 4m). 알파는 오목한 정도(0.5 = 평평, 낮을수록 오목). 알갱이, 조개 부스러기, 검은 광물 알갱이.
sand_n.png   밟히고 바람에 무뎌진 마른 모래의 요철(노멀, 한 장 4m).
sand_ripple.png  바람과 물이 만든 물결 자국(노멀, 한 장 3m, 데이터 그림). 실제처럼 줄이 갈라지고 끊긴다.
색의 평균은 옛 sand.png와 같게 맞춰 재질 색을 다시 고르지 않아도 된다.
실행: python3 make_sand.py <출력 폴더>
"""
import sys

import numpy as np
from PIL import Image

SIZE = 2048
METERS = 4.0
MEAN = np.array([0.884, 0.850, 0.789])   # 옛 그림의 sRGB 평균
rng = np.random.default_rng(4107)


def noise(beta, low=1, high=SIZE):
    """이어지는 잡음. beta가 클수록 넓은 무늬다. 평균 0, 표준편차 1."""
    f = np.fft.fftfreq(SIZE, 1.0 / SIZE)
    fx, fy = np.meshgrid(f, f)
    r = np.hypot(fx, fy)
    r[0, 0] = 1
    amp = np.where((r >= low) & (r <= high), r ** (-beta), 0)
    amp[0, 0] = 0
    out = np.fft.ifft2(amp * np.exp(2j * np.pi * rng.random((SIZE, SIZE)))).real
    return (out - out.mean()) / out.std()


def smooth(a, b, x):
    """a에서 0, b에서 1인 매끈한 계단."""
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def blur(h, radius):
    """이어지는 흐림."""
    f = np.fft.fftfreq(SIZE)
    fx, fy = np.meshgrid(f, f)
    return np.fft.ifft2(np.fft.fft2(h) * np.exp(-2 * (np.pi * radius) ** 2 * (fx ** 2 + fy ** 2))).real


def dents(count, small, large, long_side):
    """발이나 손이 눌러 생긴 오목한 자리. 둘레로 밀려난 모래가 낮은 둑이 된다. 반지름은 m, 깊이는 m로 돌려준다."""
    out = np.zeros((SIZE, SIZE))
    px = SIZE / METERS
    for _ in range(count):
        r = rng.uniform(small, large) * px
        cy, cx = rng.integers(0, SIZE, 2)
        n = int(r * long_side * 2.0)
        yy, xx = np.mgrid[-n:n + 1, -n:n + 1]
        angle, stretch = rng.uniform(0, 2 * np.pi), rng.uniform(1.0, long_side)
        u = (xx * np.cos(angle) + yy * np.sin(angle)) / stretch
        v = -xx * np.sin(angle) + yy * np.cos(angle)
        d = np.hypot(u, v) / r
        d = d * (1 + 0.06 * np.sin(np.arctan2(v, u) * 2 + rng.uniform(0, 6)) + 0.05 * np.sin(np.arctan2(v, u) * 5 + rng.uniform(0, 6)))
        lean = 1 + 0.5 * np.clip(u / r, -1, 1)
        bowl = -np.exp(-(d / 0.72) ** 3) * lean + 0.38 * np.exp(-((d - 1.12) / 0.24) ** 2)
        iy, ix = np.ix_((cy + np.arange(-n, n + 1)) % SIZE, (cx + np.arange(-n, n + 1)) % SIZE)
        # 새로 눌린 자리는 먼저 있던 자국을 지운다.
        keep = np.clip((d - 0.75) / 0.6, 0.15, 1)
        out[iy, ix] = out[iy, ix] * keep + bowl * (r / px) * rng.uniform(0.10, 0.21)
    return out


def specks(count, small, large, flat):
    """흩어진 알갱이. (높이, 마스크, 알갱이마다 다른 0~1 값)."""
    height, mask, pick = np.zeros((SIZE, SIZE)), np.zeros((SIZE, SIZE)), np.zeros((SIZE, SIZE))
    for _ in range(count):
        r = np.exp(rng.uniform(np.log(small), np.log(large)))
        cy, cx = rng.integers(0, SIZE, 2)
        n = int(r * 1.6) + 2
        yy, xx = np.mgrid[-n:n + 1, -n:n + 1]
        angle, squash = rng.uniform(0, np.pi), rng.uniform(0.45, 1)
        u = xx * np.cos(angle) + yy * np.sin(angle)
        v = (-xx * np.sin(angle) + yy * np.cos(angle)) / squash
        d = np.hypot(u, v) * (1 + 0.16 * np.sin(np.arctan2(v, u) * rng.integers(2, 5) + rng.uniform(0, 6)))
        m = np.clip(r - d + 0.5, 0, 1)
        iy, ix = np.ix_((cy + np.arange(-n, n + 1)) % SIZE, (cx + np.arange(-n, n + 1)) % SIZE)
        height[iy, ix] = np.maximum(height[iy, ix], m * np.sqrt(np.clip(1 - (d / r) ** 2, 0, 1)) * r * flat)
        mask[iy, ix] = np.maximum(mask[iy, ix], m)
        pick[iy, ix] = np.where(m > 0.3, rng.random(), pick[iy, ix])
    return height, mask, pick


def normal_map(h, meters):
    """높이(m)에서 노멀 그림을 만든다. 초록은 위쪽이 밝은 Unity 약속."""
    k = SIZE / meters / 2
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * k
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * k
    n = np.dstack([-gx, gy, np.ones_like(h)])
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    print("기울기 표준편차 %.3f" % gx.std())
    return Image.fromarray(np.uint8(np.clip(n * 0.5 + 0.5, 0, 1) * 255 + 0.5))


def ripples(waves, spread):
    """물결 자국의 높이(-1~1). 방향과 간격이 조금씩 다른 파를 섞으면 줄이 저절로 갈라지고 끊긴다."""
    f = np.fft.fftfreq(SIZE, 1.0 / SIZE)
    fx, fy = np.meshgrid(f, f)
    r = np.hypot(fx, fy)
    turn = np.arctan2(np.abs(fx), np.abs(fy) + 1e-9)
    amp = np.exp(-((r - waves) / (waves * 0.13)) ** 2) * np.exp(-(turn / spread) ** 2)
    field = np.fft.ifft2(amp * np.exp(2j * np.pi * rng.random((SIZE, SIZE))))
    phase = np.angle(field)
    # 마루는 좁고 골은 넓으며, 한쪽 비탈이 더 가파르다.
    crest = (0.5 + 0.5 * np.cos(phase + 0.35 * np.sin(phase))) ** 1.5
    strength = np.clip(np.abs(field) / np.abs(field).mean(), 0, 1.0) ** 0.7
    return (crest - crest.mean()) * strength


def main(folder):
    """세 장을 만들어 폴더에 쓴다."""
    px = SIZE / METERS
    # ---- 마른 모래의 높이(m) ----
    relief = noise(1.9, 2, 60) * 0.0058 + noise(1.7, 14, 220) * 0.0011
    relief += dents(62, 0.05, 0.14, 1.7) * 0.42
    relief = blur(relief, 5.5)
    crumbs = np.maximum(noise(1.2, 60, 420) - 0.6, 0) * smooth(0.0, 1.2, noise(1.8, 2, 20)) * 0.0006
    grain = noise(0.25, 330, SIZE)
    bits_h, bits, bits_pick = specks(5200, 0.8, 2.6, 0.55)
    shell_h, shell, shell_pick = specks(210, 2.6, 8.5, 0.30)
    h = relief + crumbs + grain * 0.00016 + (bits_h + shell_h) / px
    normal_map(h, METERS).save(folder + "/sand_n.png", optimize=True)

    # ---- 색 ----
    hollow = np.tanh((relief - blur(relief, 26)) / 0.0045)
    tone = 1 + 0.022 * hollow + 0.030 * noise(1.5, 2, 90) + 0.050 * grain + 0.022 * noise(0.5, 120, 700)
    color = np.ones((SIZE, SIZE, 3)) * tone[..., None]
    # 알갱이마다 색이 다르다: 석영은 희고, 장석은 붉고, 검은 광물이 드문드문 섞인다.
    warm = noise(0.2, 300, SIZE) * 0.020
    color *= np.dstack([1 + warm, np.ones_like(warm), 1 - warm * 1.5])
    dark = smooth(2.35, 3.1, noise(0.15, 420, SIZE)) * 0.45
    color *= (1 - dark)[..., None]
    streak = smooth(0.6, 1.9, noise(1.4, 3, 160)) * 0.06          # 무거운 검은 모래가 골에 모인 얼룩
    color *= 1 - streak[..., None] * np.array([0.9, 1.0, 1.05])
    bit_color = np.where(bits_pick[..., None] < 0.45, np.array([0.55, 0.50, 0.46]),
                         np.where(bits_pick[..., None] < 0.8, np.array([1.13, 1.12, 1.12]), np.array([0.90, 0.72, 0.60])))
    color = color * (1 - bits[..., None]) + bit_color * bits[..., None]
    shell_color = np.where(shell_pick[..., None] < 0.62, np.array([1.13, 1.14, 1.16]),
                           np.where(shell_pick[..., None] < 0.84, np.array([1.05, 0.90, 0.82]), np.array([0.62, 0.57, 0.53])))
    color = color * (1 - shell[..., None]) + shell_color * shell[..., None]
    color *= (MEAN / color.reshape(-1, 3).mean(0))
    for _ in range(3):                                            # 1을 넘어 잘린 만큼 평균을 다시 맞춘다
        color = np.clip(color, 0, 1)
        color *= MEAN / color.reshape(-1, 3).mean(0)
    depth = np.clip(0.5 + 0.5 * hollow, 0, 1)
    rgba = np.dstack([np.clip(color, 0, 1), depth])
    Image.fromarray(np.uint8(rgba * 255 + 0.5), "RGBA").save(folder + "/sand.png", optimize=True)
    print("평균", rgba.reshape(-1, 4).mean(0).round(3), "선형 평균", (np.clip(color, 0, 1) ** 2.2).reshape(-1, 3).mean(0).round(3))

    # ---- 물결 자국: 한 장 3m에 30줄(간격 10cm), 높이 1.1cm ----
    normal_map(blur(ripples(30, 0.20), 2.0) * 0.0115, 3.0).save(folder + "/sand_ripple.png", optimize=True)


if __name__ == "__main__":
    main(sys.argv[1])
