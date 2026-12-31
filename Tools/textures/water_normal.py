# water_normal.png - 바다 잔물결 노멀(무이음). Tools/textures 규약: 결정적(시드 고정), numpy + Pillow만 사용.
# 채널 계약(MGOcean이 읽는다, Linear 임포트 필수):
#   RG = 기울기 dH/dx, dH/dz 를 표준편차로 나눈 값 / 3.5 를 0~1로 옮긴 것(0.5 = 평평)
#   B  = 높이(0.5 = 평균)   A = 마루 날카로움(거품 씨앗, 0~1)
# 사용: python3 water_normal.py <출력.png>
import sys
import numpy as np
from PIL import Image

N = 1024
SEED = 20261231
rng = np.random.default_rng(SEED)
f = np.fft.fftfreq(N) * N                       # 타일당 파수(정수) = 자동으로 무이음
kx, ky = np.meshgrid(f, f)
k = np.hypot(kx, ky)
k[0, 0] = 1.0
# 큰 물결은 억제하고(타일 반복이 읽힌다) 3~120회/타일 대역에 기울기를 고르게 싣는다.
band = np.exp(-(3.2 / k) ** 4) * np.exp(-(k / 95.0) ** 2)
theta = np.arctan2(ky, kx)
spread = 0.35 + 0.65 * np.abs(np.cos(theta)) ** 1.5   # +X(바람) 방향 우세, 등방 성분도 남긴다
amp = k ** -2.0 * band * spread
amp[0, 0] = 0
spec = amp * (rng.standard_normal((N, N)) + 1j * rng.standard_normal((N, N)))
h = np.fft.ifft2(spec).real
h /= h.std()
# 마루는 뾰족하고 골은 둥글게: 수평으로 살짝 당기는 대신 높이의 완만한 비선형으로 흉내 낸다.
h = np.exp(0.38 * h)
h = (h - h.mean()) / h.std()
H = np.fft.fft2(h)
kx0, ky0 = np.meshgrid(f, f)
sx = np.fft.ifft2(1j * kx0 * H).real
sy = np.fft.ifft2(1j * ky0 * H).real
s = np.sqrt((sx ** 2 + sy ** 2).mean() / 2)
sx, sy = sx / s, sy / s
lap = -np.fft.ifft2(-(kx0 ** 2 + ky0 ** 2) * np.exp(-(k / 40.0) ** 2) * H).real
lap /= lap.std()
crest = np.clip((lap - 0.4) / 2.6, 0, 1)
enc = lambda v: np.clip(0.5 + 0.5 * v / 3.5, 0, 1)
out = np.stack([enc(sx), enc(sy), np.clip(0.5 + h / 7, 0, 1), crest], -1)
Image.fromarray((out * 255 + 0.5).astype(np.uint8), 'RGBA').save(sys.argv[1], optimize=True)
print('seam', np.abs(out[0] - out[-1]).mean(), 'inner', np.abs(out[1] - out[0]).mean(), 'clip', (np.abs(sx) > 3.5).mean())
