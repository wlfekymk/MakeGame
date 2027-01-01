# water_swell.png - 난바다의 중간 물결(무이음). Tools/textures 규약: 결정적(시드 고정), numpy + Pillow만 사용.
# water_normal.png는 방향이 흩어진 잔물결이라, 크게 늘여 쓰면 마루 없이 얼룩으로만 보인다. 이 그림은 바람을 따라
# 마루가 옆으로 길게 이어지는 물결이다. 타일 하나에 5~18개가 들어간다.
# 채널 계약(MGOcean이 읽는다, Linear 임포트 필수):
#   RG = 기울기 dH/dx, dH/dz 를 표준편차로 나눈 값 / 3.5 를 0~1로 옮긴 것(0.5 = 평평). +X가 바람 방향
#   B  = 높이(0.5 = 평균, 표준편차 1 = 1/6)   A = 부서질 만큼 뾰족한 마루(0~1)
# 사용: python3 water_swell.py <출력.png>
import sys
import numpy as np
from PIL import Image

N = 512
rng = np.random.default_rng(20270101)
f = np.fft.fftfreq(N) * N
kx, kz = np.meshgrid(f, f)
k = np.hypot(kx, kz)
k[0, 0] = 1.0
# 바람이 만든 물결의 분포: 꼭대기 파수에서 뾰족하고 짧은 쪽으로 천천히 준다. 짧을수록 방향이 벌어진다.
peak = 6.5
shape = k ** -2.0 * np.exp(-1.25 * (peak / k) ** 4) * np.exp(-(k / 70.0) ** 2)
angle = np.arctan2(kz, kx)
spread = np.maximum(np.cos(angle), 0.0) ** np.clip(18.0 * (peak / k) ** 1.1, 2.0, 18.0)
spec = shape * spread * (rng.standard_normal((N, N)) + 1j * rng.standard_normal((N, N)))
spec[0, 0] = 0
h = np.fft.ifft2(spec).real
spec = np.fft.fft2(h)
slope = np.sqrt((np.fft.ifft2(1j * kx * spec).real ** 2).mean())
# 마루를 모으고 골을 넓힌다: 물 알갱이가 마루 쪽으로 쏠리는 만큼 수평으로 당긴다(뒤집히지 않을 만큼만).
dx = np.fft.ifft2(1j * kx / k * spec).real / slope * 0.34
dz = np.fft.ifft2(1j * kz / k * spec).real / slope * 0.34
grid = np.arange(N) * (2 * np.pi / N)
X, Z = np.meshgrid(grid, grid)


def sample(a, x, z):
    u, v = np.mod(x, 2 * np.pi) * N / (2 * np.pi), np.mod(z, 2 * np.pi) * N / (2 * np.pi)
    i, j = np.floor(u).astype(int), np.floor(v).astype(int)
    fu, fv = u - i, v - j
    i, j, i1, j1 = i % N, j % N, (i + 1) % N, (j + 1) % N
    return (a[j, i] * (1 - fu) + a[j, i1] * fu) * (1 - fv) + (a[j1, i] * (1 - fu) + a[j1, i1] * fu) * fv


px, pz = X.copy(), Z.copy()
for _ in range(12):
    px, pz = X - sample(dx, px, pz), Z - sample(dz, px, pz)
H = sample(h, px, pz)
H = (H - H.mean()) / H.std()
S = np.fft.fft2(H) * np.exp(-(k / 120.0) ** 2)
S[0, 0] = 0
H = np.fft.ifft2(S).real
sx, sz = np.fft.ifft2(1j * kx * S).real, np.fft.ifft2(1j * kz * S).real
scale = np.sqrt((sx ** 2 + sz ** 2).mean() / 2)
sx, sz = sx / scale, sz / scale
bend = -np.fft.ifft2(-k ** 2 * np.exp(-(k / 45.0) ** 2) * S).real
crest = np.clip((bend / bend.std() - 1.2) / 3.0, 0, 1) * np.clip(H / 1.5, 0, 1)
enc = lambda v: np.clip(0.5 + 0.5 * v / 3.5, 0, 1)
# 그림의 윗줄이 Unity에서는 v가 큰 쪽이라 세로 기울기의 부호를 뒤집는다.
out = np.stack([enc(sx), enc(-sz), np.clip(0.5 + H / 6, 0, 1), crest], -1)
Image.fromarray((out * 255 + 0.5).astype(np.uint8), "RGBA").save(sys.argv[1], optimize=True)
print("기울기 x/z", sx.std(), sz.std(), "잘림", (np.abs(sx) > 3.5).mean(), "마루", (crest > 0.3).mean())
