#!/usr/bin/env python3
"""flora.py 모델의 미리보기. python3 flora_preview.py 출력.png 이름 [이름...]  (필요: bpy)"""
import math, os, sys
import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from flora import BIGLEAF  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
RES = os.path.join(ROOT, "Assets/_Project/Resources")


def material(name, atlas, col=(1, 1, 1), tile=None):
    m = bpy.data.materials.new(name); m.use_nodes = True; nt = m.node_tree; b = nt.nodes["Principled BSDF"]
    t = nt.nodes.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(os.path.join(RES, "Textures", atlas), check_existing=True)
    b.inputs["Roughness"].default_value = .7
    if tile:
        uv = nt.nodes.new("ShaderNodeUVMap"); mp = nt.nodes.new("ShaderNodeMapping"); mp.inputs["Scale"].default_value = (*tile, 1); nm = nt.nodes.new("ShaderNodeNormalMap")
        tn = nt.nodes.new("ShaderNodeTexImage"); tn.image = bpy.data.images.load(os.path.join(RES, "Textures", atlas[:-4] + "_n.png"), check_existing=True); tn.image.colorspace_settings.name = "Non-Color"
        nt.links.new(uv.outputs[0], mp.inputs[0]); nt.links.new(mp.outputs[0], t.inputs[0]); nt.links.new(mp.outputs[0], tn.inputs[0]); nt.links.new(tn.outputs[0], nm.inputs["Color"]); nt.links.new(nm.outputs[0], b.inputs["Normal"])
    if atlas.startswith(("foliage", "bigleaf")):
        tr = nt.nodes.new("ShaderNodeBsdfTranslucent"); mx = nt.nodes.new("ShaderNodeMixShader"); mx.inputs[0].default_value = .35
        clip = nt.nodes.new("ShaderNodeMath"); clip.operation = "GREATER_THAN"; clip.inputs[1].default_value = .45
        tp = nt.nodes.new("ShaderNodeBsdfTransparent"); m2 = nt.nodes.new("ShaderNodeMixShader"); L = nt.links.new
        L(t.outputs["Color"], b.inputs["Base Color"]); L(t.outputs["Color"], tr.inputs["Color"]); L(b.outputs[0], mx.inputs[1]); L(tr.outputs[0], mx.inputs[2])
        L(t.outputs["Alpha"], clip.inputs[0]); L(clip.outputs[0], m2.inputs[0]); L(tp.outputs[0], m2.inputs[1]); L(mx.outputs[0], m2.inputs[2])
        L(m2.outputs[0], nt.nodes["Material Output"].inputs["Surface"])
    else:
        g = nt.nodes.new("ShaderNodeMix"); g.data_type = "RGBA"; g.blend_type = "MULTIPLY"; g.inputs[0].default_value = 1; g.inputs[7].default_value = (*col, 1)
        nt.links.new(t.outputs["Color"], g.inputs[6]); nt.links.new(g.outputs[2], b.inputs["Base Color"])
    return m


def scene():
    bpy.ops.wm.read_factory_settings(use_empty=True); s = bpy.context.scene
    s.render.engine = "CYCLES"; s.cycles.samples = 24; s.cycles.use_denoising = False; s.cycles.transparent_max_bounces = 24; s.cycles.max_bounces = 4
    w = bpy.data.worlds.new("w"); s.world = w; w.use_nodes = True; w.node_tree.nodes["Background"].inputs[0].default_value = (.45, .62, .85, 1); w.node_tree.nodes["Background"].inputs[1].default_value = .9
    l = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); l.data.energy = 4; l.data.angle = .02; l.rotation_euler = (math.radians(42), 0, math.radians(35)); s.collection.objects.link(l)
    s.view_settings.view_transform = "Standard"
    me = bpy.data.meshes.new("g"); me.from_pydata([(-300, -300, 0), (300, -300, 0), (300, 300, 0), (-300, 300, 0)], [], [(0, 1, 2, 3)]); g = bpy.data.objects.new("g", me); s.collection.objects.link(g)
    m = bpy.data.materials.new("g"); m.use_nodes = True; m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.18, .20, .07, 1); me.materials.append(m)
    return s


MATS = {}


def load(name, folder=None):
    """모델을 읽어 (메시 목록)을 돌려준다. +Y 위 OBJ를 Blender 축으로 돌린다."""
    if not MATS:
        MATS["leaf"] = material("leaf", "foliage_atlas.png"); MATS["big"] = material("big", "bigleaf_atlas.png", tile=(1, 1)); MATS["bark"] = material("bark", "tree_bark.png", tile=(1, .5)); MATS["palm"] = material("palm", "palm_bark.png", tile=(1, .5)); MATS["bamboo"] = material("bamboo", "bamboo.png", (.62, .66, .30))
    before = set(bpy.data.objects); bpy.ops.wm.obj_import(filepath=os.path.join(folder or os.path.join(RES, "Models"), name + ".obj")); out = []
    for o in set(bpy.data.objects) - before:
        m = "bamboo" if "culm" in o.name else ("palm" if name.startswith("palm") else "bark") if "trunk" in o.name else "big" if name.startswith(BIGLEAF) else "leaf"
        o.data.materials.clear(); o.data.materials.append(MATS[m]); out.append((o.data, o.matrix_world.copy())); bpy.data.objects.remove(o)
    return out


def put(meshes, x, y, z=0, yaw=0, scale=1, lean=0, toward=0):
    from mathutils import Matrix
    for me, mw in meshes:
        o = bpy.data.objects.new("i", me); o.matrix_world = Matrix.Translation((x, y, z)) @ Matrix.Rotation(lean, 4, Vector((-math.cos(toward), math.sin(toward), 0))) @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Scale(scale, 4) @ mw; bpy.context.scene.collection.objects.link(o)


def shoot(s, out, eye, target, fov=55, size=(1200, 675)):
    c = bpy.data.objects.new("c", bpy.data.cameras.new("c")); s.collection.objects.link(c); s.camera = c; c.location = eye
    c.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat("-Z", "Y").to_euler(); c.data.angle = math.radians(fov)
    s.render.resolution_x, s.render.resolution_y = size; s.render.filepath = out; bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    out, names = sys.argv[1], sys.argv[2:]; s = scene(); x = 0; h = 1
    for n in names:
        ms = load(n); pts = [mw @ v.co for me, mw in ms for v in me.vertices]; w = max(abs(p.x) for p in pts) + .2; h = max(h, max(p.z for p in pts)); x += w; put(ms, x, 0); x += w
    f = 2 * math.atan(max(x / 2, h * .55 * 1.78) * 1.04 / 30); shoot(s, out, (x / 2, -30, h * .5), (x / 2, 0, h * .46), math.degrees(f))
