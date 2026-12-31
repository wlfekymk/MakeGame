"""
sculpt.py - 유기체용 음함수(SDF) 조형 도구. 보스처럼 이음매 없이 이어져야 하는 몸을 만든다.

mgbuild 의 파츠 조립(튜브·블레이드를 겹쳐 꽂기)은 딱딱한 물건에는 맞지만 생물에서는 지느러미
뿌리마다 꺾인 선이 남고 턱이 몸에 붙은 막대로 보였다. 여기서는 몸 전체를 거리장 하나로 만들고
  격자 샘플 -> 마칭 큐브(고해상) -> 감면(게임용) -> 고해상 표면의 법선·색을 텍스처로 굽기
순서로 간다. 좌표는 mgbuild 와 같은 Unity 축(X 오른쪽 / Y 위 / Z 정면)이다.

의존성: numpy, scikit-image, bpy. 난수는 전부 시드 고정이다.
"""

import os

import bpy
import numpy as np
from skimage.measure import marching_cubes

F = np.float32


# ── 스칼라장 도구 ───────────────────────────────────────────────────────────
def smin(a, b, k):
    """부드러운 합집합. k(m)만큼 살이 차올라 이음매가 사라진다."""
    h = np.maximum(k - np.abs(a - b), 0.0) / k
    return np.minimum(a, b) - h * h * k * 0.25


def smax(a, b, k):
    return -smin(-a, -b, k)


def sstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def value_noise(p, freq, seed):
    """3차원 값 노이즈(-1~1). p = (N,3)."""
    q = np.asarray(p, dtype=np.float64) * freq + 1000.0
    i = np.floor(q).astype(np.int64)
    f = q - i
    f = f * f * (3.0 - 2.0 * f)
    out = np.zeros(len(q))
    for c in range(8):
        d = np.array([c & 1, (c >> 1) & 1, (c >> 2) & 1])
        n = i + d
        h = (n[:, 0] * 73856093) ^ (n[:, 1] * 19349663) ^ (n[:, 2] * 83492791) ^ (seed * 2654435761)
        h = (h ^ (h >> 13)) * 1274126177
        v = ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
        out += v * np.prod(np.where(d == 1, f, 1.0 - f), axis=1)
    return out * 2.0 - 1.0


def fbm(p, freq, seed, octaves=4):
    out, amp, tot = 0.0, 1.0, 0.0
    for o in range(octaves):
        out = out + amp * value_noise(p, freq * 2.0 ** o, seed + o * 17)
        tot += amp
        amp *= 0.5
    return out / tot


def curve(xs, table):
    """단면표를 매끈하게 보간한다(단조 3차). table = [(z, v0, v1, ...)] z 오름차순."""
    from scipy.interpolate import PchipInterpolator
    t = np.array(table, dtype=float)
    return [PchipInterpolator(t[:, 0], t[:, k], extrapolate=False)(np.clip(xs, t[0, 0], t[-1, 0])).astype(F)
            for k in range(1, t.shape[1])]


def poly_sdf(u, v, pts):
    """2차원 다각형의 부호 거리(안쪽이 음수). 지느러미 평면 형태에 쓴다."""
    pts = np.asarray(pts, dtype=float)
    d = np.full(u.shape, 1e9)
    inside = np.zeros(u.shape, dtype=bool)
    n = len(pts)
    for i in range(n):
        a, b = pts[i], pts[(i + 1) % n]
        e = b - a
        wu, wv = u - a[0], v - a[1]
        t = np.clip((wu * e[0] + wv * e[1]) / max(e @ e, 1e-12), 0.0, 1.0)
        d = np.minimum(d, (wu - e[0] * t) ** 2 + (wv - e[1] * t) ** 2)
        cross = (a[1] > v) != (b[1] > v)
        with np.errstate(divide="ignore", invalid="ignore"):
            hit = u < (b[0] - a[0]) * (v - a[1]) / (b[1] - a[1]) + a[0]
        inside ^= cross & hit
    d = np.sqrt(d)
    return np.where(inside, -d, d).astype(F)


def smooth_outline(pts, n=10):
    """성긴 윤곽선을 닫힌 Catmull-Rom 곡선으로 촘촘하게 만든다."""
    p = np.asarray(pts, dtype=float)
    m = len(p)
    out = []
    for i in range(m):
        a, b, c, d = p[i - 1], p[i], p[(i + 1) % m], p[(i + 2) % m]
        for k in range(n):
            t = k / n
            out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t
                              + (3 * b - 3 * c + d - a) * t ** 3))
    return np.array(out)


class Field:
    """격자 위의 거리장. 작은 부품은 제 둘레 상자에서만 계산해 시간을 아낀다."""

    def __init__(self, lo, hi, step):
        self.lo = np.array(lo, dtype=float)
        self.step = step
        n = np.ceil((np.array(hi) - self.lo) / step).astype(int) + 1
        self.ax = [(self.lo[k] + step * np.arange(n[k])).astype(F) for k in range(3)]
        self.d = np.full(tuple(n), 10.0, dtype=F)

    def grid(self, sl=(slice(None),) * 3):
        return np.meshgrid(*[self.ax[k][sl[k]] for k in range(3)], indexing="ij")

    def box(self, lo, hi):
        """월드 상자에 걸치는 격자 조각."""
        s = []
        for k in range(3):
            a = int(np.clip(np.floor((lo[k] - self.lo[k]) / self.step), 0, self.d.shape[k] - 1))
            b = int(np.clip(np.ceil((hi[k] - self.lo[k]) / self.step) + 1, a + 1, self.d.shape[k]))
            s.append(slice(a, b))
        return tuple(s)

    def blob(self, c, semi, k=0.1, carve=False):
        """타원체를 녹여 붙이거나(carve=False) 파낸다."""
        c, semi = np.asarray(c, float), np.asarray(semi, float)
        m = semi + k * 1.5 + self.step * 3
        s = self.box(c - m, c + m)
        X, Y, Z = self.grid(s)
        q = np.sqrt(((X - c[0]) / semi[0]) ** 2 + ((Y - c[1]) / semi[1]) ** 2 + ((Z - c[2]) / semi[2]) ** 2)
        e = ((q - 1.0) * semi.min()).astype(F)
        self.d[s] = smax(self.d[s], -e, k) if carve else smin(self.d[s], e, k)

    def chain(self, path, radii, k=0.1, flat=1.0):
        """굵기가 변하는 관(촉수). flat<1 이면 위아래로 눌린다."""
        path = np.asarray(path, float)
        for (a, b), (ra, rb) in zip(zip(path, path[1:]), zip(radii, radii[1:])):
            r = max(ra, rb) + k * 1.5 + self.step * 3
            s = self.box(np.minimum(a, b) - r, np.maximum(a, b) + r)
            X, Y, Z = self.grid(s)
            e = b - a
            t = np.clip(((X - a[0]) * e[0] + (Y - a[1]) * e[1] + (Z - a[2]) * e[2]) / (e @ e), 0.0, 1.0)
            q = np.sqrt((X - a[0] - e[0] * t) ** 2 + ((Y - a[1] - e[1] * t) / flat) ** 2 + (Z - a[2] - e[2] * t) ** 2)
            self.d[s] = smin(self.d[s], (q - (ra + (rb - ra) * t)).astype(F), k)

    def mesh(self):
        """등위면 0 을 뽑는다. 반환 (정점, 삼각형)."""
        v, f, _, _ = marching_cubes(self.d, 0.0, spacing=(self.step,) * 3)
        return v + self.lo, f


# ── 블렌더 쪽 ───────────────────────────────────────────────────────────────
def keep_largest(v, f):
    """떨어져 나온 부스러기를 버리고 가장 큰 덩어리만 남긴다."""
    from scipy.sparse import coo_matrix
    from scipy.sparse.csgraph import connected_components
    e = np.concatenate([f[:, [0, 1]], f[:, [1, 2]]])
    _, lab = connected_components(coo_matrix((np.ones(len(e)), (e[:, 0], e[:, 1])), shape=(len(v),) * 2), directed=False)
    keep = lab == np.bincount(lab).argmax()
    idx = np.cumsum(keep) - 1
    return v[keep], idx[f[keep[f[:, 0]]]]


def to_object(name, v, f, color=None):
    """정점 배열을 오브젝트로. color=(N,4) 는 선형 색 속성 'Col' 이 된다."""
    me = bpy.data.meshes.new(name)
    me.from_pydata(v.tolist(), [], f.tolist())
    me.polygons.foreach_set("use_smooth", np.ones(len(me.polygons), dtype=bool))
    if color is not None:
        at = me.color_attributes.new("Col", "FLOAT_COLOR", "POINT")
        at.data.foreach_set("color", np.asarray(color, dtype=F).ravel())
    me.update()
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    return o


def vertex_normals(o):
    n = np.empty(len(o.data.vertices) * 3, dtype=F)
    o.data.vertices.foreach_get("normal", n)
    return n.reshape(-1, 3)


def activate(objs, active):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = active


def _uv_overlaps(uv, n=2048):
    """uv(면, 3, 2)를 격자에 찍어 서로 겹치는 삼각형 중 나중에 찍힌 쪽의 번호를 돌려준다."""
    owner = np.full((n, n), -1, dtype=np.int32)
    bad = set()
    for i, (a, b, c) in enumerate(uv * n):
        lo = np.clip(np.floor(np.minimum(np.minimum(a, b), c)).astype(int), 0, n - 1)
        hi = np.clip(np.ceil(np.maximum(np.maximum(a, b), c)).astype(int), 1, n)
        det = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
        if abs(det) < 1e-9:
            continue
        x, y = np.arange(lo[0], hi[0]) + 0.5 - a[0], (np.arange(lo[1], hi[1]) + 0.5 - a[1])[:, None]
        w1 = (x * (c[1] - a[1]) - y * (c[0] - a[0])) / det
        w2 = (y * (b[0] - a[0]) - x * (b[1] - a[1])) / det
        m = (w1 > 1e-6) & (w2 > 1e-6) & (w1 + w2 < 1.0 - 1e-6)
        cell = owner[lo[1]:hi[1], lo[0]:hi[0]]
        if (cell[m] >= 0).any():
            bad.add(i)
        else:
            cell[m] = i
    return sorted(bad)


def unwrap(o, margin=0.003):
    """겹치지 않는 고유 UV. 굽기 전용이라 이음매 위치는 중요하지 않다.

    smart_project 는 입안과 턱밑처럼 방향이 비슷한 면을 한 조각에 겹쳐 펼 때가 있다. 겹친 면은 하나씩
    떼어 따로 배치한다. 안 그러면 한 부위의 색이 다른 부위에 얼룩으로 찍힌다.
    """
    activate([o], o)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=1.22, island_margin=margin, area_weight=0.2)
    bpy.ops.object.mode_set(mode="OBJECT")
    lay = o.data.uv_layers.active.data
    uv = np.empty(len(lay) * 2, dtype=np.float32)
    lay.foreach_get("uv", uv)
    uv = uv.reshape(-1, 3, 2)
    for k, i in enumerate(_uv_overlaps(uv)):
        uv[i] += (2.0 + k, 2.0)
    lay.foreach_set("uv", uv.ravel())
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(rotate=True, scale=True, shape_method="CONCAVE", margin_method="FRACTION", margin=margin)
    bpy.ops.object.mode_set(mode="OBJECT")
    lay.id_data.uv_layers.active.data.foreach_get("uv", uv.reshape(-1))
    left = len(_uv_overlaps(uv))
    print(f"UV 겹침 {left}면", flush=True)


def bake(high, low, size, out_prefix, bump, extrusion, alpha=False):
    """고해상 표면의 색과 법선(+잔주름 bump)을 low 의 UV 로 굽는다.

    bump = [(노이즈 배율, 높이 m)] - 격자보다 가는 피부결은 셰이더 노이즈로 법선에만 얹는다.
    산출: <out_prefix>.png(색, alpha=True 면 A 에 발광 마스크) / <out_prefix>_n.png(접선 공간, OpenGL +Y).
    """
    sc = bpy.context.scene
    sc.render.engine = "CYCLES"
    sc.cycles.samples = 1
    sc.cycles.use_denoising = False
    sc.view_settings.view_transform = "Standard"
    sc.render.bake.use_selected_to_active = True
    sc.render.bake.cage_extrusion = extrusion
    sc.render.bake.max_ray_distance = extrusion * 2.0
    sc.render.bake.margin = 12

    hm = bpy.data.materials.new("bake_high")
    hm.use_nodes = True
    nt = hm.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    col = nt.nodes.new("ShaderNodeAttribute")
    col.attribute_name = "Col"
    em = nt.nodes.new("ShaderNodeEmission")
    bs = nt.nodes.new("ShaderNodeBsdfDiffuse")
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    prev = None
    for scale, height in bump:
        no = nt.nodes.new("ShaderNodeTexNoise")
        no.inputs["Scale"].default_value = scale
        no.inputs["Detail"].default_value = 3.0
        nt.links.new(geo.outputs["Position"], no.inputs["Vector"])
        bp = nt.nodes.new("ShaderNodeBump")
        bp.inputs["Distance"].default_value = height
        nt.links.new(no.outputs[0], bp.inputs["Height"])
        if prev:
            nt.links.new(prev.outputs[0], bp.inputs["Normal"])
        prev = bp
    if prev:
        nt.links.new(prev.outputs[0], bs.inputs["Normal"])
    high.data.materials.clear()
    high.data.materials.append(hm)

    lm = bpy.data.materials.new("bake_low")
    lm.use_nodes = True
    low.data.materials.clear()
    low.data.materials.append(lm)
    slot = lm.node_tree.nodes.new("ShaderNodeTexImage")
    lm.node_tree.nodes.active = slot
    activate([high, low], low)

    def run(src, kind, data):
        img = bpy.data.images.new("bake", size, size, alpha=False, float_buffer=True, is_data=data)
        slot.image = img
        nt.links.new(src.outputs[0], out.inputs["Surface"])
        bpy.ops.object.bake(type=kind)
        px = np.empty(size * size * 4, dtype=F)
        img.pixels.foreach_get(px)
        bpy.data.images.remove(img)
        return px.reshape(size, size, 4)[::-1]

    nt.links.new(col.outputs["Color"], em.inputs["Color"])
    rgb = run(em, "EMIT", True)[..., :3]
    glow = None
    if alpha:
        nt.links.new(col.outputs["Alpha"], em.inputs["Color"])
        glow = run(em, "EMIT", True)[..., 0]
    nrm = run(bs, "NORMAL", True)[..., :3]

    # 광선이 빗나간 텍셀(순수한 0)은 더 멀리서 쏜 광선으로 한 번 더 굽고, 그래도 비면 가장 가까운 칠해진
    # 텍셀로 메운다. 바로 메우면 UV에서만 가까운 엉뚱한 부위의 색이 들어온다. 칠은 0.004 아래로 내려가지 않는다.
    from scipy.ndimage import distance_transform_edt
    miss = rgb.max(axis=2) < 1e-6
    if miss.any():
        sc.render.bake.cage_extrusion = extrusion * 3.0
        sc.render.bake.max_ray_distance = extrusion * 6.0
        nt.links.new(col.outputs["Color"], em.inputs["Color"])
        rgb = np.where(miss[..., None], run(em, "EMIT", True)[..., :3], rgb)
        nrm = np.where(miss[..., None], run(bs, "NORMAL", True)[..., :3], nrm)
        miss = rgb.max(axis=2) < 1e-6
    _, near = distance_transform_edt(miss, return_indices=True)
    rgb = rgb[near[0], near[1]]
    if glow is not None:
        glow = np.where(miss, 0.0, glow)
    nrm = np.where((miss | (nrm[..., 2] < 0.5))[..., None], np.array([0.5, 0.5, 1.0]), nrm)

    from PIL import Image
    s = np.clip(rgb, 0.0, 1.0)
    s = np.where(s <= 0.0031308, s * 12.92, 1.055 * s ** (1 / 2.4) - 0.055)
    a = [s] if glow is None else [s, np.clip(glow, 0, 1)[..., None]]
    os.makedirs(os.path.dirname(out_prefix), exist_ok=True)
    Image.fromarray((np.concatenate(a, axis=2) * 255 + 0.5).astype(np.uint8)).save(out_prefix + ".png", optimize=True)
    Image.fromarray((np.clip(nrm, 0, 1) * 255 + 0.5).astype(np.uint8)).save(out_prefix + "_n.png", optimize=True)
