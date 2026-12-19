"""SPECTRA v2 - biome prop kit (five worlds). Blender 5.x, uses helpers from spectra_models.

    import sys; sys.path.insert(0, r"C:/path/to/Spectra/Tools/Blender")
    import importlib, spectra_biomes as sb; importlib.reload(sb); sb.build_all(); sb.export_all()

Material slot contract with Unity (SpectraBuilder):
    M_Body     sector stone (swapped per sector)        M_Rock  Poly Haven cliff rock, tinted per sector
    M_Glow     emissive, tinted per sector               M_Leaf  stylised foliage
    M_Trim     brushed titanium                          M_Beam  additive light shaft (UV.v = height 0..1)
    M_Spectrum rainbow emissive (S5)
Pivots: ground props stand on z=0, floating props are centred. Child objects whose name contains
"__spinY<deg/s>" or "__spinZ<deg/s>" are rotated in Unity around their own (Unity) Y / Z axis.
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector, noise

import spectra_models as sm

from pathlib import Path
MODEL_DIR = str(Path(__file__).resolve().parents[2] / "Assets/Art/Models/Biome")
COLLECTION = "SPECTRA_Biomes"


def col():
    c = bpy.data.collections.get(COLLECTION)
    if c is None:
        c = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(c)
    return c


def obj(name, bm, mats, parent=None, bevel=0.0, uv=4.0, smooth=True):
    ob = sm.make_object(name, bm, mats, parent=parent)
    for c in list(ob.users_collection):
        c.objects.unlink(ob)
    col().objects.link(ob)
    if bevel > 0:
        sm.add_bevel(ob, bevel, 1)
        sm.apply_modifiers(ob)
    sm.uv_cube(ob, uv)
    if "M_Beam" in mats:
        beam_uv(ob, mats.index("M_Beam"))
    if smooth:
        sm.shade_auto(ob)
    return ob


def empty(name, parent=None):
    e = bpy.data.objects.new(name, None)
    col().objects.link(e)
    if parent:
        e.parent = parent
    return e


def beam_uv(ob, slot):
    me = ob.data
    zs = [v.co.z for p in me.polygons if p.material_index == slot for v in (me.vertices[i] for i in p.vertices)]
    if not zs:
        return
    z0, z1 = min(zs), max(zs)
    uv = me.uv_layers.active.data
    for p in me.polygons:
        if p.material_index != slot:
            continue
        for li in p.loop_indices:
            co = me.vertices[me.loops[li].vertex_index].co
            uv[li].uv = (math.atan2(co.y, co.x) / (2 * math.pi) + 0.5, (co.z - z0) / max(1e-3, z1 - z0))


# ---------------------------------------------------------------------------------------------- primitives
def prism(bm, center, r, h, sides, mat, r_top=None, rot=0.0, cap_mat=None, jitter=0.0, rnd=None):
    """Vertical n-gon prism / frustum standing on center.z."""
    c = Vector(center)
    rt = r if r_top is None else r_top
    lo, hi = [], []
    for i in range(sides):
        a = rot + 2 * math.pi * i / sides
        j = (rnd.uniform(-jitter, jitter) if rnd else 0.0)
        lo.append(bm.verts.new(c + Vector(((r + j) * math.cos(a), (r + j) * math.sin(a), 0))))
        hi.append(bm.verts.new(c + Vector(((rt + j) * math.cos(a), (rt + j) * math.sin(a), h))))
    for i in range(sides):
        k = (i + 1) % sides
        bm.faces.new((lo[i], lo[k], hi[k], hi[i])).material_index = mat
    if rt > 1e-4:
        bm.faces.new(hi).material_index = mat if cap_mat is None else cap_mat
    else:
        pass
    bm.faces.new(list(reversed(lo))).material_index = mat
    return lo, hi


def spike(bm, base, r, h, sides, mat, tilt=(0, 0), rnd=None, rot=0.0):
    """Crystal: prism body + pointed tip, tilted (radians around X, Y)."""
    T = Matrix.Translation(Vector(base)) @ Matrix.Rotation(tilt[0], 4, "X") @ Matrix.Rotation(tilt[1], 4, "Y")
    lo, hi = [], []
    for i in range(sides):
        a = rot + 2 * math.pi * i / sides
        lo.append(bm.verts.new(T @ Vector((r * math.cos(a), r * math.sin(a), -1.0))))
        hi.append(bm.verts.new(T @ Vector((r * 0.92 * math.cos(a), r * 0.92 * math.sin(a), h * 0.78))))
    tip = bm.verts.new(T @ Vector((0, 0, h)))
    for i in range(sides):
        k = (i + 1) % sides
        bm.faces.new((lo[i], lo[k], hi[k], hi[i])).material_index = mat
        bm.faces.new((hi[i], hi[k], tip)).material_index = mat
    bm.faces.new(list(reversed(lo))).material_index = mat


def rock(bm, center, size, seed, mat, subdiv=2, squash=1.0, rough=0.35):
    """Noise-displaced icosphere (size = (x, y, z) radii)."""
    res = bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
    off = Vector((seed * 3.17, seed * 1.91, seed * 2.33))
    for v in res["verts"]:
        p = v.co.copy()
        n = noise.noise(p * 1.3 + off) * rough + noise.noise(p * 3.1 + off) * rough * 0.4
        p = p * (1.0 + n)
        # flatten facets a little: crisp, chunky rock silhouettes
        p = Vector((round(p.x * 6) / 6 * 0.3 + p.x * 0.7, round(p.y * 6) / 6 * 0.3 + p.y * 0.7, p.z))
        v.co = Vector((p.x * size[0], p.y * size[1], p.z * size[2] * squash)) + Vector(center)
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mat
    return res["verts"]


def torus_z(bm, center, major, minor, segs, segs_minor, mat):
    sm.bm_torus(bm, center, major, minor, segs, segs_minor, axis="Z", mat=mat)


def ring_y(bm, center, major, minor, segs, segs_minor, mat):
    """Ring standing upright, facing the flight direction (Blender Y)."""
    sm.bm_torus(bm, center, major, minor, segs, segs_minor, axis="Y", mat=mat)


def beam(bm, center, r, h, mat, sides=10):
    """Open-ended light shaft (no caps)."""
    c = Vector(center)
    lo, hi = [], []
    for i in range(sides):
        a = 2 * math.pi * i / sides
        lo.append(bm.verts.new(c + Vector((r * math.cos(a), r * math.sin(a), 0))))
        hi.append(bm.verts.new(c + Vector((r * 1.25 * math.cos(a), r * 1.25 * math.sin(a), h))))
    for i in range(sides):
        k = (i + 1) % sides
        bm.faces.new((lo[i], lo[k], hi[k], hi[i])).material_index = mat


# ============================================================================================== S1 sanctuary
def fluted_column(bm, base, h, r, mat_body, mat_glow, flutes=10):
    b = Vector(base)
    sm.bm_box(bm, b + Vector((0, 0, 0.6)), (r * 2.6, r * 2.6, 1.2), mat=mat_body)
    sm.bm_box(bm, b + Vector((0, 0, 1.4)), (r * 2.2, r * 2.2, 0.4), mat=mat_body)
    prism(bm, b + Vector((0, 0, 1.6)), r, h - 3.4, flutes * 2, mat_body, r_top=r * 0.88)
    sm.bm_box(bm, b + Vector((0, 0, h - 1.5)), (r * 2.3, r * 2.3, 0.5), mat=mat_body)
    sm.bm_box(bm, b + Vector((0, 0, h - 0.6)), (r * 2.8, r * 2.8, 1.2), mat=mat_body)
    sm.bm_box(bm, b + Vector((0, 0, h - 1.85)), (r * 2.0, r * 2.0, 0.15), mat=mat_glow)


def build_colonnade():
    bm = bmesh.new()
    n, gap, h = 6, 6.0, 16.0
    L = (n - 1) * gap
    sm.bm_box(bm, (0, 0, 0.5), (L + 6, 7, 1.0), mat=0)          # stylobate
    sm.bm_box(bm, (0, 0, 1.25), (L + 4.5, 5.6, 0.5), mat=0)
    for i in range(n):
        fluted_column(bm, (-L / 2 + i * gap, 0, 1.5), h, 0.95, 0, 1)
    sm.bm_box(bm, (0, 0, h + 2.3), (L + 4, 4.2, 1.6), mat=0)     # architrave
    sm.bm_box(bm, (0, 0, h + 3.5), (L + 5, 5.0, 0.9), mat=0)     # cornice
    sm.bm_box(bm, (0, -2.12, h + 2.3), (L + 3, 0.12, 0.25), mat=1)
    return obj("Bio_Colonnade", bm, ["M_Body", "M_Glow"], bevel=0.06, uv=5)


def build_ruin():
    rnd = random.Random(11)
    bm = bmesh.new()
    rock(bm, (0, 0, -1.5), (7, 6, 3.5), 3, 1, subdiv=2)
    fluted_column(bm, (0, 0, 0.5), 11.0, 1.0, 0, 2)
    # broken top: tilted short drum
    m = Matrix.Translation((0.5, 0.3, 12.2)) @ Matrix.Rotation(0.25, 4, "Y")
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=20, radius1=0.9, radius2=0.85, depth=2.2, matrix=m)
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = 0
    for k in range(4):   # fallen drums
        a = rnd.uniform(0, 6.28)
        m = Matrix.Translation((math.cos(a) * rnd.uniform(4, 7), math.sin(a) * rnd.uniform(3, 6), 0.8)) @ \
            Matrix.Rotation(a, 4, "Z") @ Matrix.Rotation(math.pi / 2, 4, "Y")
        res = bmesh.ops.create_cone(bm, cap_ends=True, segments=16, radius1=0.9, radius2=0.9, depth=rnd.uniform(1.5, 2.5), matrix=m)
        for f in {f for v in res["verts"] for f in v.link_faces}:
            f.material_index = 0
    return obj("Bio_Ruin", bm, ["M_Body", "M_Rock", "M_Glow"], uv=5)


def build_ziggurat():
    bm = bmesh.new()
    w, z = 46.0, 0.0
    for k in range(6):
        hh = 4.5
        sm.bm_box(bm, (0, 0, z + hh / 2), (w, w, hh), mat=0)
        sm.bm_box(bm, (0, 0, z + hh - 0.3), (w + 0.25, w + 0.25, 0.2), mat=1)
        z += hh
        w *= 0.78
    # stair on the front face
    for s in range(14):
        sm.bm_box(bm, (0, -23 + s * 1.3, s * 1.9 + 0.95), (6, 1.4, 1.9), mat=0)
    # shrine + beacon
    sm.bm_box(bm, (0, 0, z + 3), (6, 6, 6), mat=2)
    sm.bm_box(bm, (0, -3.05, z + 2.4), (2, 0.1, 3.6), mat=1)
    beam(bm, (0, 0, z + 6), 1.6, 220, 3)
    return obj("Bio_Ziggurat", bm, ["M_Body", "M_Glow", "M_Trim", "M_Beam"], bevel=0.08, uv=6)


def build_obelisk():
    bm = bmesh.new()
    sm.bm_box(bm, (0, 0, 1.0), (9, 9, 2), mat=0)
    sm.bm_box(bm, (0, 0, 2.6), (7, 7, 1.2), mat=0)
    prism(bm, (0, 0, 3.2), 2.6, 40, 4, 0, r_top=1.6, rot=math.pi / 4)
    # pyramidion
    prism(bm, (0, 0, 43.2), 1.6, 3.4, 4, 1, r_top=0.0, rot=math.pi / 4)
    for z in (12, 24, 34):
        prism(bm, (0, 0, z), 2.6 - (z - 3.2) / 40 * 1.0 + 0.06, 0.25, 4, 1, rot=math.pi / 4)
    return obj("Bio_Obelisk", bm, ["M_Body", "M_Glow"], bevel=0.05, uv=6)


def build_cypress():
    rnd = random.Random(5)
    bm = bmesh.new()
    rock(bm, (0, 0, -0.8), (5, 4, 1.6), 9, 1, subdiv=2)
    for k in range(4):
        x, y = rnd.uniform(-3, 3), rnd.uniform(-2.5, 2.5)
        h = rnd.uniform(9, 15)
        prism(bm, (x, y, 0), 0.25, 1.5, 6, 2)          # trunk
        res = bmesh.ops.create_icosphere(bm, subdivisions=2, radius=1.0)
        for v in res["verts"]:
            p = v.co
            taper = 1.0 - max(0.0, p.z) * 0.55
            nz = 1 + noise.noise(p * 2.5 + Vector((k, 0, 0))) * 0.18
            v.co = Vector((x + p.x * 1.5 * taper * nz, y + p.y * 1.5 * taper * nz, 1.2 + (p.z + 1) * h * 0.5))
        for f in {f for v in res["verts"] for f in v.link_faces}:
            f.material_index = 0
    return obj("Bio_Cypress", bm, ["M_Leaf", "M_Rock", "M_Trim"], uv=3)


def build_rock_island():
    bm = bmesh.new()
    res = bmesh.ops.create_icosphere(bm, subdivisions=3, radius=1.0)
    for v in res["verts"]:
        p = v.co.copy()
        n = noise.noise(p * 1.7 + Vector((4, 1, 2))) * 0.25
        z = p.z if p.z > 0 else p.z * (2.4 + noise.noise(p * 2.2) * 0.8)    # long hanging underside
        top = 0.25 if p.z > 0.15 else 1.0
        v.co = Vector((p.x * 16 * (1 + n), p.y * 16 * (1 + n), z * 8 * top))
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = 0
    # little temple on top
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        prism(bm, (5 * math.cos(a), 5 * math.sin(a), 1.6), 0.6, 7, 10, 1)
    sm.bm_box(bm, (0, 0, 9.2), (10.5, 10.5, 1.2), mat=1)
    sm.bm_box(bm, (0, 0, 8.5), (7, 7, 0.15), mat=2)
    beam(bm, (0, 0, -18), 2.2, 16, 3)          # glow falling from the underside
    return obj("Bio_RockIsland", bm, ["M_Rock", "M_Body", "M_Glow", "M_Beam"], uv=6)


def build_boulders():
    rnd = random.Random(21)
    bm = bmesh.new()
    for k in range(6):
        s = rnd.uniform(1.5, 5)
        rock(bm, (rnd.uniform(-8, 8), rnd.uniform(-6, 6), s * 0.3), (s, s * rnd.uniform(0.7, 1.1), s * 0.75), k + 30, 0)
    return obj("Bio_Boulders", bm, ["M_Rock"], uv=4)


# ============================================================================================== S2 basalt storm
def build_basalt_columns():
    rnd = random.Random(31)
    bm = bmesh.new()
    r = 1.6
    for qx in range(-4, 5):
        for qy in range(-3, 4):
            x = qx * r * 1.75
            y = qy * r * 1.5 + (qx % 2) * r * 0.75
            d = math.hypot(x, y)
            if d > 13 + rnd.uniform(-2, 2):
                continue
            h = max(1.0, (14 - d) * rnd.uniform(0.9, 2.2) + rnd.uniform(-2, 2))
            glow = rnd.random() < 0.12
            prism(bm, (x, y, -2), r * 0.98, h + 2, 6, 0, cap_mat=2 if glow else 0, rot=math.pi / 6)
    rock(bm, (0, 0, -1.5), (15, 13, 2.5), 2, 1, subdiv=2, rough=0.2)
    return obj("Bio_BasaltColumns", bm, ["M_Body", "M_Rock", "M_Glow"], uv=4, bevel=0.04)


def build_crystals():
    rnd = random.Random(41)
    bm = bmesh.new()
    rock(bm, (0, 0, -1), (5, 4, 2), 12, 2, subdiv=2)
    for k in range(9):
        h = rnd.uniform(4, 13) * (1.4 if k == 0 else 1)
        spike(bm, (rnd.uniform(-2.5, 2.5), rnd.uniform(-2, 2), 0.5), rnd.uniform(0.5, 1.2), h, 6, 0 if k % 3 else 1,
              tilt=(rnd.uniform(-0.5, 0.5), rnd.uniform(-0.5, 0.5)), rot=rnd.uniform(0, 1))
    return obj("Bio_Crystals", bm, ["M_Glow", "M_Body", "M_Rock"], uv=3, smooth=False)


def build_spire():
    bm = bmesh.new()
    rows, sides, H = 14, 9, 70.0
    rings = []
    for j in range(rows + 1):
        t = j / rows
        z = H * t
        r = 9 * (1 - t) ** 1.3 + 0.6
        ring = []
        for i in range(sides):
            a = 2 * math.pi * i / sides
            n = noise.noise(Vector((math.cos(a) * 2, math.sin(a) * 2, t * 5))) * 0.35
            ring.append(bm.verts.new(Vector((r * (1 + n) * math.cos(a) + math.sin(t * 4) * 2, r * (1 + n) * math.sin(a), z))))
        rings.append(ring)
    for j in range(rows):
        for i in range(sides):
            k = (i + 1) % sides
            bm.faces.new((rings[j][i], rings[j][k], rings[j + 1][k], rings[j + 1][i])).material_index = 0
    bm.faces.new(rings[-1]).material_index = 0
    # glowing fissure bands
    for z in (18, 33, 47):
        t = z / H
        prism(bm, (math.sin(t * 4) * 2, 0, z), 9 * (1 - t) ** 1.3 + 0.75, 0.5, sides, 1)
    return obj("Bio_Spire", bm, ["M_Rock", "M_Glow"], uv=7)


# ============================================================================================== S3 clockwork
def gear(bm, center, r, depth, teeth, mat, mat_hub, axis="Z", spokes=6):
    """Gear lying in the XY plane (axis Z) or standing in XZ (axis Y)."""
    c = Vector(center)
    rot = Matrix.Identity(4) if axis == "Z" else Matrix.Rotation(math.pi / 2, 4, "X")
    tmp = bmesh.new()
    sm.bm_annulus(tmp, r * 0.72, r, 0, 2 * math.pi, depth, max(24, teeth * 2), mat=mat)
    for i in range(teeth):
        a = 2 * math.pi * i / teeth
        sm.bm_box(tmp, sm.polar(r + r * 0.06, a), (2 * math.pi * r / teeth * 0.5, depth * 0.9, r * 0.14), mat=mat,
                  rot=Matrix.Rotation(a, 4, "Y").inverted())
    for i in range(spokes):
        a = 2 * math.pi * i / spokes
        sm.bm_box(tmp, sm.polar(r * 0.42, a), (r * 0.12, depth * 0.6, r * 0.62), mat=mat, rot=Matrix.Rotation(a, 4, "Y").inverted())
    sm.bm_annulus(tmp, r * 0.08, r * 0.2, 0, 2 * math.pi, depth * 1.4, 16, mat=mat_hub)
    # sm builds rings in the XZ plane (facing Y); turn to the requested axis
    to_axis = Matrix.Rotation(math.pi / 2, 4, "X") if axis == "Z" else Matrix.Identity(4)
    bmesh.ops.transform(tmp, matrix=Matrix.Translation(c) @ to_axis, verts=tmp.verts)
    me = bpy.data.meshes.new("tmp")
    tmp.to_mesh(me)
    tmp.free()
    bm.from_mesh(me)
    bpy.data.meshes.remove(me)


def build_gear_tower():
    root = empty("Bio_GearTower")
    bm = bmesh.new()
    prism(bm, (0, 0, 0), 5, 4, 8, 0, rot=math.pi / 8)
    prism(bm, (0, 0, 4), 2.2, 44, 8, 0, r_top=1.8, rot=math.pi / 8)
    for z in (10, 22, 34):
        prism(bm, (0, 0, z - 0.4), 3.0, 0.8, 8, 2, rot=math.pi / 8)
    prism(bm, (0, 0, 48), 3.6, 2.5, 8, 0, rot=math.pi / 8)
    sm.bm_box(bm, (0, 0, 51.5), (1.2, 1.2, 4.5), mat=1)
    obj("GT_Shaft", bm, ["M_Body", "M_Glow", "M_Trim"], parent=root, bevel=0.05, uv=4)
    for k, (z, r, sp) in enumerate(((10, 9, 14), (22, 6.5, -22), (34, 8, 10), (46, 5, -30))):
        g = bmesh.new()
        gear(g, (0, 0, 0), r, 1.0, int(r * 3.2), 0, 1, axis="Z")
        ob = obj(f"GT_Gear{k}__spinY{sp}", g, ["M_Body", "M_Trim"], parent=root, uv=3)
        ob.location = (0, 0, z)
    return root


def build_orrery():
    root = empty("Bio_Orrery")
    bm = bmesh.new()
    prism(bm, (0, 0, 0), 6, 2, 12, 0)
    prism(bm, (0, 0, 2), 0.8, 18, 12, 2)
    res = bmesh.ops.create_icosphere(bm, subdivisions=3, radius=3.2, matrix=Matrix.Translation((0, 0, 22)))
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = 1
    obj("OR_Base", bm, ["M_Body", "M_Glow", "M_Trim"], parent=root, uv=3)
    for k, (r, sp, tilt) in enumerate(((8, 20, 0.0), (12, -12, 0.25), (16, 8, -0.15))):
        g = bmesh.new()
        torus_z(g, (0, 0, 0), r, 0.25, 64, 6, 0)
        res = bmesh.ops.create_icosphere(g, subdivisions=2, radius=0.9 + k * 0.3, matrix=Matrix.Translation((r, 0, 0)))
        for f in {f for v in res["verts"] for f in v.link_faces}:
            f.material_index = 1
        bmesh.ops.transform(g, matrix=Matrix.Rotation(tilt, 4, "X"), verts=g.verts)
        ob = obj(f"OR_Ring{k}__spinY{sp}", g, ["M_Trim", "M_Glow"], parent=root, uv=2)
        ob.location = (0, 0, 22)
    return root


def build_pipeworks():
    rnd = random.Random(51)
    bm = bmesh.new()
    sm.bm_box(bm, (0, 0, 1), (26, 14, 2), mat=0)
    for k in range(3):   # tanks
        x = -8 + k * 8
        prism(bm, (x, 2, 2), 3, 9, 16, 2)
        res = bmesh.ops.create_icosphere(bm, subdivisions=2, radius=3, matrix=Matrix.Translation((x, 2, 11)) @ Matrix.Diagonal((1, 1, 0.5, 1)))
        for f in {f for v in res["verts"] for f in v.link_faces}:
            f.material_index = 2
        prism(bm, (x, 2, 6), 3.08, 0.4, 16, 1)
    for k in range(2):   # chimneys
        x = -10 + k * 20
        prism(bm, (x, -4, 2), 1.6, 24 + k * 6, 10, 0, r_top=1.2)
        prism(bm, (x, -4, 24 + k * 6 + 1.6), 1.5, 0.6, 10, 1)
    for k in range(6):   # pipes along the deck
        y = -6 + k * 1.1
        sm.bm_cylinder(bm, (0, y, 2.6 + (k % 2) * 0.8), 0.35, 26, 10, axis="X", mat=2)
    return obj("Bio_Pipeworks", bm, ["M_Body", "M_Glow", "M_Trim"], uv=4)


def build_clock_tower():
    root = empty("Bio_ClockTower")
    bm = bmesh.new()
    sm.bm_box(bm, (0, 0, 20), (8, 8, 40), mat=0)
    sm.bm_box(bm, (0, 0, 41), (10, 10, 2), mat=2)
    prism(bm, (0, 0, 42), 6.5, 12, 4, 0, r_top=0.0, rot=math.pi / 4)
    ring_y(bm, (0, -4.3, 32), 3.4, 0.25, 48, 6, 1)
    for i in range(12):
        a = 2 * math.pi * i / 12
        sm.bm_box(bm, Vector((0, -4.2, 32)) + sm.polar(2.8, a), (0.25, 0.2, 0.6), mat=1, rot=Matrix.Rotation(a, 4, "Y").inverted())
    for z in (8, 16, 24):
        sm.bm_box(bm, (0, -4.05, z), (1.2, 0.2, 4), mat=1)
    obj("CT_Body", bm, ["M_Body", "M_Glow", "M_Trim"], parent=root, bevel=0.06, uv=5)
    for k, (L, sp) in enumerate(((2.6, 36), (1.8, 6))):
        h = bmesh.new()
        sm.bm_box(h, (0, 0, L / 2), (0.28, 0.2, L), mat=0)
        ob = obj(f"CT_Hand{k}__spinZ{sp}", h, ["M_Glow"], parent=root, uv=1)
        ob.location = (0, -4.6 - k * 0.15, 32)
    return root


# ============================================================================================== S4 frost glass
def build_ice_spires():
    rnd = random.Random(61)
    bm = bmesh.new()
    rock(bm, (0, 0, -1.5), (10, 8, 2.5), 22, 2, subdiv=2, rough=0.2)
    for k in range(11):
        big = k < 3
        h = rnd.uniform(22, 40) if big else rnd.uniform(6, 16)
        r = rnd.uniform(1.6, 2.6) if big else rnd.uniform(0.7, 1.4)
        spike(bm, (rnd.uniform(-6, 6), rnd.uniform(-5, 5), 0.5), r, h, 6, 0,
              tilt=(rnd.uniform(-0.25, 0.25), rnd.uniform(-0.25, 0.25)), rot=rnd.uniform(0, 1))
    for k in range(5):   # glowing inner cores
        spike(bm, (rnd.uniform(-4, 4), rnd.uniform(-3, 3), 0.5), 0.35, rnd.uniform(8, 18), 4, 1,
              tilt=(rnd.uniform(-0.2, 0.2), rnd.uniform(-0.2, 0.2)))
    return obj("Bio_IceSpires", bm, ["M_Body", "M_Glow", "M_Rock"], uv=5, smooth=False)


def build_glass_dome():
    bm = bmesh.new()
    R, ribs, rows = 16.0, 16, 6
    prism(bm, (0, 0, 0), R + 1.5, 1.6, 32, 0)

    def P(ii, jj, k=1.0):
        a = 2 * math.pi * ii / ribs
        t = (math.pi / 2) * jj / rows
        return Vector((R * k * math.cos(t) * math.cos(a), R * k * math.cos(t) * math.sin(a), 1.6 + R * k * math.sin(t)))

    for i in range(ribs):              # meridian ribs
        for j in range(rows):
            p0, p1 = P(i, j), P(i, j + 1)
            d = p1 - p0
            rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
            sm.bm_box(bm, (p0 + p1) * 0.5, (0.35, 0.35, d.length + 0.3), mat=2, rot=rot)
    for j in (1, 3):                   # glowing latitude rings
        t = (math.pi / 2) * j / rows
        torus_z(bm, (0, 0, 1.6 + R * math.sin(t)), R * math.cos(t), 0.22, 48, 6, 1)
    for i in range(0, ribs, 2):        # frosted panels on half of the cells
        for j in range(rows - 1):
            bm.faces.new([bm.verts.new(P(a, b, 0.985)) for a, b in ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))]).material_index = 0
    spike(bm, (0, 0, 8), 2.0, 12, 6, 1)
    return obj("Bio_GlassDome", bm, ["M_Body", "M_Glow", "M_Trim"], uv=5, smooth=False)


def build_float_pyramid():
    root = empty("Bio_FloatPyramid")
    bm = bmesh.new()
    prism(bm, (0, 0, -14), 0.01, 14, 4, 0, r_top=9, rot=math.pi / 4)     # inverted, tip down
    prism(bm, (0, 0, 0), 9, 1.2, 4, 0, rot=math.pi / 4)
    prism(bm, (0, 0, 1.2), 7, 0.25, 4, 1, rot=math.pi / 4)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    obj("FP_Body", bm, ["M_Body", "M_Glow"], parent=root, uv=5, smooth=False)
    r = bmesh.new()
    torus_z(r, (0, 0, 0), 13, 0.3, 64, 6, 0)
    ob = obj("FP_Ring__spinY18", r, ["M_Glow"], parent=root, uv=2)
    ob.location = (0, 0, -3)
    return root


def build_twist_tower():
    bm = bmesh.new()
    z = 0.0
    for k in range(18):
        a = k * 0.17
        s = 8 - k * 0.22
        sm.bm_box(bm, (0, 0, z + 1.3), (s, s, 2.25), mat=0, rot=Matrix.Rotation(a, 4, "Z"))
        sm.bm_box(bm, (0, 0, z + 2.45), (s - 0.6, s - 0.6, 0.3), mat=1, rot=Matrix.Rotation(a, 4, "Z"))
        z += 2.6
    spike(bm, (0, 0, z + 0.5), 1.4, 9, 6, 1)
    return obj("Bio_TwistTower", bm, ["M_Body", "M_Glow"], uv=5, bevel=0.06)


# ============================================================================================== S5 prism void
def build_halo():
    root = empty("Bio_Halo")
    bm = bmesh.new()
    prism(bm, (0, 0, 0), 5, 3, 6, 0)
    sm.bm_box(bm, (0, 0, 8), (2.2, 2.2, 10), mat=0)
    obj("HA_Base", bm, ["M_Body", "M_Glow"], parent=root, uv=4)
    r = bmesh.new()
    sm.bm_annulus(r, 18, 20.5, 0, 2 * math.pi, 2.0, 96, mat=0)
    sm.bm_annulus(r, 17.6, 18.0, 0, 2 * math.pi, 2.2, 96, mat=1)
    sm.bm_annulus(r, 20.5, 20.9, 0, 2 * math.pi, 1.2, 96, mat=2)
    for i in range(12):
        a = 2 * math.pi * i / 12
        sm.bm_box(r, sm.polar(21.2, a), (2.4, 2.4, 1.2), mat=0, rot=Matrix.Rotation(a, 4, "Y").inverted())
    ob = obj("HA_Ring__spinZ9", r, ["M_Body", "M_Spectrum", "M_Glow"], parent=root, uv=4)
    ob.location = (0, 0, 34)
    return root


def build_prism_cluster():
    rnd = random.Random(71)
    bm = bmesh.new()
    rock(bm, (0, 0, -1.5), (8, 7, 2.2), 41, 2, subdiv=2)
    for k in range(8):
        spike(bm, (rnd.uniform(-4.5, 4.5), rnd.uniform(-4, 4), 0.5), rnd.uniform(0.9, 1.8), rnd.uniform(8, 26), 3,
              0 if k % 2 else 1, tilt=(rnd.uniform(-0.35, 0.35), rnd.uniform(-0.35, 0.35)), rot=rnd.uniform(0, 2))
    return obj("Bio_PrismCluster", bm, ["M_Spectrum", "M_Body", "M_Rock"], uv=5, smooth=False)


def build_float_shards():
    rnd = random.Random(81)
    bm = bmesh.new()
    for k in range(9):
        c = (rnd.uniform(-14, 14), rnd.uniform(-10, 10), rnd.uniform(-8, 8))
        t = (rnd.uniform(-3, 3), rnd.uniform(-3, 3))
        h = rnd.uniform(4, 11)
        spike(bm, c, rnd.uniform(0.8, 1.8), h, 5, 0 if k % 3 else 1, tilt=t, rot=rnd.uniform(0, 2))
        spike(bm, c, rnd.uniform(0.8, 1.6), h * 0.6, 5, 0, tilt=(t[0] + math.pi, t[1]), rot=rnd.uniform(0, 2))
    return obj("Bio_FloatShards", bm, ["M_Body", "M_Spectrum"], uv=5, smooth=False)


def build_neon_spire():
    bm = bmesh.new()
    prism(bm, (0, 0, 0), 4, 2, 6, 0)
    prism(bm, (0, 0, 2), 1.6, 60, 6, 0, r_top=0.25)
    for k in range(7):
        z = 8 + k * 7
        t = (z - 2) / 60
        prism(bm, (0, 0, z), 1.6 * (1 - t) + 0.25 * t + 0.1, 0.9, 6, 1)
    beam(bm, (0, 0, 62), 0.8, 160, 2)
    return obj("Bio_NeonSpire", bm, ["M_Body", "M_Spectrum", "M_Beam"], uv=5)


def build_light_beam():
    bm = bmesh.new()
    beam(bm, (0, 0, 0), 3.0, 300, 0, sides=12)
    return obj("Bio_LightBeam", bm, ["M_Beam"], uv=5)


# ============================================================================================== build / export
BUILDERS = {
    "Bio_Colonnade": build_colonnade, "Bio_Ruin": build_ruin, "Bio_Ziggurat": build_ziggurat,
    "Bio_Obelisk": build_obelisk, "Bio_Cypress": build_cypress, "Bio_RockIsland": build_rock_island,
    "Bio_Boulders": build_boulders,
    "Bio_BasaltColumns": build_basalt_columns, "Bio_Crystals": build_crystals, "Bio_Spire": build_spire,
    "Bio_GearTower": build_gear_tower, "Bio_Orrery": build_orrery, "Bio_Pipeworks": build_pipeworks,
    "Bio_ClockTower": build_clock_tower,
    "Bio_IceSpires": build_ice_spires, "Bio_GlassDome": build_glass_dome, "Bio_FloatPyramid": build_float_pyramid,
    "Bio_TwistTower": build_twist_tower,
    "Bio_Halo": build_halo, "Bio_PrismCluster": build_prism_cluster, "Bio_FloatShards": build_float_shards,
    "Bio_NeonSpire": build_neon_spire, "Bio_LightBeam": build_light_beam,
}


def clear():
    c = bpy.data.collections.get(COLLECTION)
    if c:
        for o in list(c.objects):
            bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)


def build_all(names=None):
    clear()
    built = {}
    for n, fn in BUILDERS.items():
        if names and n not in names:
            continue
        built[n] = fn()
    for i, ob in enumerate(built.values()):
        ob.location = ((i % 6) * 70, 300 + (i // 6) * 90, 0)
    return built


def tri_count(root):
    return sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in sm.hierarchy(root) if o.type == "MESH")


def export_all(names=None):
    os.makedirs(MODEL_DIR, exist_ok=True)
    for n in BUILDERS:
        if names and n not in names:
            continue
        ob = bpy.data.objects.get(n)
        if ob is None:
            continue
        saved = ob.location.copy()
        ob.location = (0, 0, 0)
        bpy.ops.object.select_all(action="DESELECT")
        for o in sm.hierarchy(ob):
            o.hide_set(False)
            o.select_set(True)
        bpy.context.view_layer.objects.active = ob
        bpy.ops.export_scene.fbx(
            filepath=os.path.join(MODEL_DIR, n + ".fbx"), use_selection=True, apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_UNITS", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
            object_types={"EMPTY", "MESH"}, use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
            add_leaf_bones=False, bake_anim=False, path_mode="STRIP", embed_textures=False)
        ob.location = saved
        print("exported", n, tri_count(ob), "tris")
