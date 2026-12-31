#!/usr/bin/env python3
"""시작 섬에 숲을 심어 그려 본다. 지형과 나무 자리는 게임 코드(IslandTerrainShape, ForestField)의 결과 그대로이고,
바닥 식물은 ForestDecor.cs와 같은 식을 옮긴 것이다. 풀, 바위, 자원은 그리지 않는다.
실행: python3 flora_scene.py 출력폴더 [그림 이름...]   (필요: bpy, dotnet SDK)"""
import math, os, random, re, subprocess, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import flora_preview as F

CS = open(os.path.join(F.ROOT, "Assets/_Project/Scripts/Systems/ForestDecor.cs"), encoding="utf-8").read()
SP = []
for m in re.finditer(r'new Species \{ model = "(\w+)",\s*layer = Layer\.(\w+),(.*?)\},', CS):
    g = lambda k, d=0.0: float((re.search(k + r" = ([\d.]+)f", m[3]) or [0, d])[1])
    SP.append((m[1], m[2], g("forest"), g("meadow"), g("minScale"), g("maxScale")))
PICK = list(range(11)) + list(range(34, len(SP)))   # ForestDecor.NextPick과 같게
START = [tuple(float(v) for v in m) for m in re.findall(r"new Vector3\((-?[\d.]+)f, ([\d.]+)f, (\d+)f\)", CS.split("StartView =")[1].split("};")[0])]
M32 = 0xFFFFFFFF


def mix(h):
    h ^= h >> 16; h = h * 0x7FEB352D & M32; h ^= h >> 15; h = h * 0x846CA68B & M32; return h ^ (h >> 16)


def H(x, z, s): return (mix((x * 73856093 & M32) ^ (z * 19349663 & M32) ^ (s * 0x9E3779B9 & M32)) & 0xFFFFFF) / 0x1000000


def noise(x, z, w, s):
    x /= w; z /= w; a, b = math.floor(x), math.floor(z); u, v = x - a, z - b; u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v)
    return (H(a, b, s) * (1 - u) + H(a + 1, b, s) * u) * (1 - v) + (H(a, b + 1, s) * (1 - u) + H(a + 1, b + 1, s) * u) * v


lerp = lambda a, b, t: a + (b - a) * max(0, min(1, t))


TERRAIN = os.path.join(F.ROOT, "Tools/terrain")
CANOPY = ["tree_a", "tree_b", "tree_c", "tree_d", "palm_g", "palm_f", "palm_e", "palm_j"]


class Island:
    """preview_app이 쓴 높이, 숲 정도, 비워 둘 거리, 나무 자리."""

    def __init__(self, out, index=0):
        build = os.path.join(out, "_build")
        subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-o", build + "/bin", f"--property:BaseIntermediateOutputPath={build}/obj/"],
                       cwd=os.path.join(TERRAIN, "preview_app"), check=True, stdout=subprocess.DEVNULL)
        subprocess.run(["dotnet", build + "/bin/TerrainPreview.dll", out, "12345"], check=True)
        p = open(os.path.join(out, "index.txt")).read().splitlines()[index].split()
        self.r, self.n, self.cell = float(p[2]), int(p[3]), float(p[4]); m = int(self.r * 2) + 1
        self.h = np.fromfile(os.path.join(out, f"h{index}.bin"), np.float32).reshape(self.n, self.n)
        self.f = np.fromfile(os.path.join(out, f"forest{index}.bin"), np.float32).reshape(m, m, 2)
        self.trees = np.loadtxt(os.path.join(out, f"trees{index}.txt"), ndmin=2)

    def at(self, a, cell, x, z):
        i, j = (z + self.r) / cell, (x + self.r) / cell; i0, j0 = int(i), int(j); u, v = i - i0, j - j0
        return (a[i0, j0] * (1 - v) + a[i0, j0 + 1] * v) * (1 - u) + (a[i0 + 1, j0] * (1 - v) + a[i0 + 1, j0 + 1] * v) * u

    def ground(self, x, z): return float(self.at(self.h, self.cell, x, z))

    def steep(self, x, z): return math.hypot(self.ground(x + .5, z) - self.ground(x - .5, z), self.ground(x, z + .5) - self.ground(x, z - .5))

    def mesh(self, s):
        import bpy
        n = self.n; g = np.arange(n) * self.cell - self.r; X, Z = np.meshgrid(g, g)
        v = np.stack([X, Z, self.h], -1).reshape(-1, 3); k = np.arange(n * n).reshape(n, n)
        q = np.stack([k[:-1, :-1], k[:-1, 1:], k[1:, 1:], k[1:, :-1]], -1).reshape(-1, 4)
        me = bpy.data.meshes.new("land"); me.from_pydata(v.tolist(), [], q.tolist()); me.polygons.foreach_set("use_smooth", [True] * len(q))
        gz, gx = np.gradient(self.h, self.cell); up = 1 / np.sqrt(1 + gx ** 2 + gz ** 2); c = np.ones((n, n, 4), np.float32)
        t = np.clip((self.h - 1.4) / .8, 0, 1)[..., None]; grass = np.array([.10, .155, .035]); sand = np.array([.62, .50, .33]); rock = np.array([.20, .18, .15])
        col = sand * (1 - t) + grass * t; w = np.clip((.80 - up) / .08, 0, 1)[..., None]; c[..., :3] = col * (1 - w) + rock * w
        me.color_attributes.new("c", "FLOAT_COLOR", "POINT").data.foreach_set("color", c.reshape(-1))
        m = bpy.data.materials.new("land"); m.use_nodes = True; at = m.node_tree.nodes.new("ShaderNodeVertexColor"); at.layer_name = "c"
        b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Roughness"].default_value = .95; m.node_tree.links.new(at.outputs[0], b.inputs["Base Color"]); me.materials.append(m)
        s.collection.objects.link(bpy.data.objects.new("land", me))
        w = bpy.data.objects["g"].data.materials[0].node_tree.nodes["Principled BSDF"]; w.inputs["Base Color"].default_value = (.03, .22, .28, 1); w.inputs["Roughness"].default_value = .15


def plant(isl, salt, density, solid):
    out = []; st = 16 / 11; n = int(isl.r / st) - 2
    for gz in range(-n, n):
        for gx in range(-n, n):
            x = (gx + .5 + (H(gx, gz, salt) - .5) * .9) * st; z = (gz + .5 + (H(gx, gz, salt + 1) - .5) * .9) * st
            if x * x + z * z < 30 or x * x + z * z > (isl.r - 3) ** 2: continue
            f, free = isl.at(isl.f, 1, x, z)
            trail = abs(noise(x, z, 24, salt + 7) - .5)
            if free < .2 or trail < .045: continue
            clump = noise(x, z, 6, salt + 9); ch = lerp(.055 + .16 * max(0, clump - .62), lerp(.70, .98, clump), f) * density
            y = isl.ground(x, z)
            if y >= 2.25 and H(gx, gz, salt + 2) >= ch: continue
            if y < 2.25:   # 모래로 뻗는 덩굴(풀 경계를 1.9m로 본다)
                q = noise(x, z, 6.5, salt + 11); e = max(0, min(1, (q - .45) / .25))
                if H(gx, gz, salt + 2) < .6 * e * e * (3 - 2 * e) and y - 1.9 > lerp(0, -.55, (q - .45) / .35): out.append((11, x, y, z, H(gx, gz, salt + 4) * 6.283, lerp(SP[11][4], SP[11][5], H(gx, gz, salt + 5))))
                continue
            if isl.steep(x, z) > .96 or (np.hypot(solid[:, 0] - x, solid[:, 1] - z) < .6).any(): continue
            w = [lerp(s[3], s[2], f) * (.35 + 1.3 * ((clump * 3 + i * .37) % 1)) for i, s in ((i, SP[i]) for i in PICK)]
            at = H(gx, gz, salt + 3) * sum(w); k = 0
            for k, v in zip(PICK, w):
                at -= v
                if at < 0: break
            if (free < 1.8 or trail < .045 * 2.8) and SP[k][1] != "Low": k = 0
            out.append((k, x, y, z, H(gx, gz, salt + 4) * 6.283, lerp(SP[k][4], SP[k][5], H(gx, gz, salt + 5))))
    return out


VIEWS = {  # 자리 x z, 방위, 위로 각, 눈높이
    "beach": (37, 21, 223, 0, 1.6), "start": (0, 0, 304, 0, 1.6), "west": (4, -3, 262, 6, 1.6), "forest": (26, 24, 20, 5, 1.6), "north": (8, 6, 20, 2, 1.6),
    "slope": (-38, -25, 60, -8, 1.7), "sea": (-95, 75, 128, -4, 14), "back": (70, -95, 322, -9, 40),
}


def main(out, names):
    s = F.scene(); r = random.Random(11); salt = 1234567; isl = Island(out); isl.mesh(s); lib = {}
    def L(n):
        if n not in lib: lib[n] = F.load(n)
        return lib[n]
    solid = [(t[1], t[3]) for t in isl.trees]
    for k, x, y, z, yaw, sc, lean, toward in isl.trees:
        F.put(L(CANOPY[int(k)]), x, z, y, math.radians(yaw), sc, math.radians(lean), math.radians(toward))
        if k < 4:
            h = {0: 10.4, 1: 12.7, 2: 7.7, 3: 14.6}[int(k)] * sc
            for v in range(3): F.put(L("vine_" + "ab"[v % 2]), x + math.sin(v * 2 + yaw) * h * .2, z + math.cos(v * 2 + yaw) * h * .2, y + h * .62, v, r.uniform(.9, 1.4))
    for _ in range(12):     # IslandMeshGenerator의 야자 무리(난수라 자리는 다르다)
        a, d = r.uniform(0, 6.28), r.uniform(12, 36); cx, cz = math.sin(a) * d, math.cos(a) * d
        for _ in range(4):
            a, d = r.uniform(0, 6.28), 13 * math.sqrt(r.random()); x, z = cx + math.sin(a) * d, cz + math.cos(a) * d
            if math.hypot(x, z) < 12 or isl.steep(x, z) > .84 or isl.at(isl.f, 1, x, z)[1] < .9: continue
            b = math.degrees(math.atan2(x - 37, z - 21)) % 360; d = math.hypot(x - 37, z - 21)
            if abs(b - 223) < 50 and d < 78 and (d < 25 or 1.6 + .135 * d < 9): continue
            solid.append((x, z)); F.put(L(r.choice(["palm_a", "palm_d", "palm_e", "palm_f", "palm_h", "palm_c"])), x, z, isl.ground(x, z), a, r.uniform(.7, 1))
    pl = plant(isl, salt, 1.0, np.array(solid)); print("큰 나무", len(isl.trees), "바닥 식물", len(pl))
    for k, x, y, z, yaw, sc in pl: F.put(L(SP[k][0]), x, z, y, yaw, sc)
    for off, d, k in START:
        a = math.radians(304 + off); x, z = math.sin(a) * d, math.cos(a) * d; F.put(L(SP[int(k)][0]), x, z, isl.ground(x, z), off, .95)
    for name in names or VIEWS:
        x, z, head, up, eye = VIEWS[name]; a = math.radians(head); y = max(0, isl.ground(x, z) if math.hypot(x, z) < 78 else 0) + eye
        F.shoot(s, os.path.join(out, name + ".png"), (x, z, y), (x + math.sin(a) * 10, z + math.cos(a) * 10, y + math.tan(math.radians(up)) * 10), 91, (1120, 630))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2:])
