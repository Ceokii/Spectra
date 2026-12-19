"""SPECTRA - procedural 3D asset kit for Blender 5.x.

Usage (Blender python / MCP):
    import sys; sys.path.insert(0, r"C:/path/to/Spectra/Tools/Blender")
    import spectra_models as sm; sm.build_all(); sm.export_all()

Conventions
  * metres, Blender Z-up. Forward (flight direction) = Blender +Y.
  * Ring-shaped pieces lie in the XZ plane; angle 0 = bottom (-Z), positive towards +X.
  * Material slot names are the contract with Unity (see Assets/Scripts/Editor/SpectraModelPostprocessor.cs):
      M_Body    - swappable per sector (limestone / basalt / bronze / frost glass / obsidian)
      M_Trim    - brushed titanium
      M_Glow    - emissive, tinted at runtime
      M_Crystal - core crystal
      M_Carbon  - cockpit polymer
      M_Screen  - cockpit display glass
"""
import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

from pathlib import Path
MODEL_DIR = str(Path(__file__).resolve().parents[2] / "Assets/Art/Models")
TEX_DIR = str(Path(__file__).resolve().parents[2] / "Assets/Art/Textures")
COLLECTION = "SPECTRA_Kit"

# ----------------------------------------------------------------------------------------------
# scene / material helpers
# ----------------------------------------------------------------------------------------------
MATERIAL_TEXTURES = {
    "M_Body": "Panel",
    "M_Trim": "Titanium",
    "M_Carbon": "Carbon",
}


def kit_collection():
    col = bpy.data.collections.get(COLLECTION)
    if col is None:
        col = bpy.data.collections.new(COLLECTION)
        bpy.context.scene.collection.children.link(col)
    return col


def clear_kit():
    col = bpy.data.collections.get(COLLECTION)
    if col:
        for o in list(col.objects):
            bpy.data.objects.remove(o, do_unlink=True)
    for m in list(bpy.data.meshes):
        if m.users == 0:
            bpy.data.meshes.remove(m)


def load_tex(name, non_color):
    path = os.path.join(TEX_DIR, name + ".png")
    img = bpy.data.images.get(name + ".png") or bpy.data.images.load(path, check_existing=True)
    img.colorspace_settings.name = "Non-Color" if non_color else "sRGB"
    return img


def get_material(name):
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    tex_set = MATERIAL_TEXTURES.get(name)
    if tex_set:
        base = nt.nodes.new("ShaderNodeTexImage")
        base.image = load_tex(tex_set + "_BaseColor", False)
        nt.links.new(base.outputs["Color"], bsdf.inputs["Base Color"])
        mask = nt.nodes.new("ShaderNodeTexImage")
        mask.image = load_tex(tex_set + "_MaskMap", True)
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(mask.outputs["Color"], sep.inputs["Color"])
        nt.links.new(sep.outputs[0], bsdf.inputs["Metallic"])
        inv = nt.nodes.new("ShaderNodeMath")
        inv.operation = "SUBTRACT"
        inv.inputs[0].default_value = 1.0
        nt.links.new(mask.outputs["Alpha"], inv.inputs[1])
        nt.links.new(inv.outputs[0], bsdf.inputs["Roughness"])
        nrm_tex = nt.nodes.new("ShaderNodeTexImage")
        nrm_tex.image = load_tex(tex_set + "_Normal", True)
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(nrm_tex.outputs["Color"], nmap.inputs["Color"])
        nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    elif name == "M_Glow":
        bsdf.inputs["Base Color"].default_value = (0.02, 0.02, 0.02, 1)
        bsdf.inputs["Emission Color"].default_value = (0.75, 0.9, 1.0, 1)
        bsdf.inputs["Emission Strength"].default_value = 6.0
    elif name == "M_Crystal":
        bsdf.inputs["Base Color"].default_value = (0.85, 0.95, 1.0, 1)
        bsdf.inputs["Roughness"].default_value = 0.05
        bsdf.inputs["Transmission Weight"].default_value = 0.9
        bsdf.inputs["Emission Color"].default_value = (0.6, 0.85, 1.0, 1)
        bsdf.inputs["Emission Strength"].default_value = 1.5
    elif name == "M_Screen":
        bsdf.inputs["Base Color"].default_value = (0.01, 0.012, 0.016, 1)
        bsdf.inputs["Roughness"].default_value = 0.08
    return mat


def make_object(name, bm, materials, parent=None):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in materials:
        me.materials.append(get_material(m))
    ob = bpy.data.objects.new(name, me)
    kit_collection().objects.link(ob)
    if parent:
        ob.parent = parent
    for p in me.polygons:
        p.use_smooth = False
    return ob


def apply_modifiers(ob):
    deps = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(deps)
    me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=deps)
    old = ob.data
    ob.modifiers.clear()
    ob.data = me
    if old.users == 0:
        bpy.data.meshes.remove(old)


def add_bevel(ob, width, segments=2, angle=40):
    mod = ob.modifiers.new("Bevel", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    mod.angle_limit = math.radians(angle)
    mod.harden_normals = True
    mod.miter_outer = "MITER_ARC"
    return mod


def shade_auto(ob, angle=35):
    """Flat by default, smooth across shallow angles (keeps bevels soft, faces crisp)."""
    for p in ob.data.polygons:
        p.use_smooth = True
    mod = ob.modifiers.new("Smooth", "SMOOTH_BY_ANGLE") if hasattr(bpy.types, "SmoothByAngleModifier") else None
    if mod is None:
        try:
            ob.data.set_sharp_from_angle(angle=math.radians(angle))
        except Exception:
            pass
    else:
        mod.angle = math.radians(angle)


def uv_cube(ob, size):
    """World-scale box projection: 1 UV unit = `size` metres (seamless textures tile nicely)."""
    me = ob.data
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    uv = me.uv_layers.active.data
    mw = ob.matrix_world
    for poly in me.polygons:
        n = poly.normal
        ax = max(range(3), key=lambda i: abs(n[i]))
        for li in poly.loop_indices:
            co = mw @ me.vertices[me.loops[li].vertex_index].co
            if ax == 0:
                u, v = co.y * (1 if n.x > 0 else -1), co.z
            elif ax == 1:
                u, v = co.x * (-1 if n.y > 0 else 1), co.z
            else:
                u, v = co.x, co.y * (1 if n.z > 0 else -1)
            uv[li].uv = (u / size, v / size)


def set_material_by_normal(ob, slot, predicate):
    for p in ob.data.polygons:
        if predicate(p):
            p.material_index = slot


# ----------------------------------------------------------------------------------------------
# primitive builders (bmesh)
# ----------------------------------------------------------------------------------------------
def polar(r, a):
    """XZ plane, angle 0 = bottom, positive towards +X."""
    return Vector((r * math.sin(a), 0.0, -r * math.cos(a)))


def bm_annulus(bm, r0, r1, a0, a1, depth, segs, y0=None, mat=0):
    """Closed annular sector solid. Full ring when a1-a0 >= 2pi."""
    full = (a1 - a0) >= 2 * math.pi - 1e-6
    n = segs if full else segs + 1
    y_front = -depth * 0.5 if y0 is None else y0
    y_back = y_front + depth
    rings = []
    for r in (r0, r1):
        for y in (y_front, y_back):
            row = []
            for i in range(n):
                a = a0 + (a1 - a0) * i / segs
                p = polar(r, a)
                p.y = y
                row.append(bm.verts.new(p))
            rings.append(row)
    inner_f, inner_b, outer_f, outer_b = rings
    faces = []

    def quad(a, b, c, d):
        f = bm.faces.new((a, b, c, d))
        f.material_index = mat
        faces.append(f)

    cnt = n if full else n - 1
    for i in range(cnt):
        j = (i + 1) % n
        quad(inner_f[i], outer_f[i], outer_f[j], inner_f[j])      # front (-Y)
        quad(inner_b[j], outer_b[j], outer_b[i], inner_b[i])      # back (+Y)
        quad(outer_f[i], outer_b[i], outer_b[j], outer_f[j])      # outer
        quad(inner_f[j], inner_b[j], inner_b[i], inner_f[i])      # inner
    if not full:
        quad(inner_f[0], inner_b[0], outer_b[0], outer_f[0])
        quad(outer_f[-1], outer_b[-1], inner_b[-1], inner_f[-1])
    return faces


def bm_box(bm, center, size, mat=0, rot=None):
    m = Matrix.Translation(Vector(center))
    if rot is not None:
        m = m @ rot
    m = m @ Matrix.Diagonal(Vector((size[0], size[1], size[2], 1.0)))
    res = bmesh.ops.create_cube(bm, size=1.0, matrix=m)
    for v in res["verts"]:
        for f in v.link_faces:
            f.material_index = mat
    return res["verts"]


def bm_cylinder(bm, center, radius, depth, segs, axis="Z", mat=0, radius2=None):
    rot = {"Z": Matrix.Identity(4), "Y": Matrix.Rotation(math.radians(90), 4, "X"),
           "X": Matrix.Rotation(math.radians(90), 4, "Y")}[axis]
    m = Matrix.Translation(Vector(center)) @ rot
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=segs, radius1=radius,
                                radius2=radius if radius2 is None else radius2, depth=depth, matrix=m)
    for v in res["verts"]:
        for f in v.link_faces:
            f.material_index = mat
    return res["verts"]


def bm_torus(bm, center, major, minor, segs, segs_minor, axis="Y", mat=0):
    """Torus whose ring lies in the plane perpendicular to `axis`."""
    verts = []
    for i in range(segs):
        a = 2 * math.pi * i / segs
        row = []
        for j in range(segs_minor):
            b = 2 * math.pi * j / segs_minor
            r = major + minor * math.cos(b)
            h = minor * math.sin(b)
            if axis == "Y":
                p = Vector((r * math.sin(a), h, -r * math.cos(a)))
            elif axis == "Z":
                p = Vector((r * math.cos(a), r * math.sin(a), h))
            else:
                p = Vector((h, r * math.cos(a), r * math.sin(a)))
            row.append(bm.verts.new(p + Vector(center)))
        verts.append(row)
    for i in range(segs):
        for j in range(segs_minor):
            f = bm.faces.new((verts[i][j], verts[(i + 1) % segs][j],
                              verts[(i + 1) % segs][(j + 1) % segs_minor], verts[i][(j + 1) % segs_minor]))
            f.material_index = mat
            f.smooth = True


# ----------------------------------------------------------------------------------------------
# GATE KIT  (radii in metres; core orbits at R_ORBIT)
# ----------------------------------------------------------------------------------------------
R_HUB_IN, R_HUB_OUT = 1.15, 1.6
R_SEC_IN, R_SEC_OUT = 1.6, 5.2
R_RIM_OUT = 5.8
R_ORBIT = 3.4
APERTURE_R = 0.78
GATE_DEPTH = 0.7
SECTOR = math.radians(30)


def build_gate_sector():
    bm = bmesh.new()
    a = SECTOR * 0.5 - math.radians(0.6)   # tiny gap between neighbouring slots reads as a seam
    bm_annulus(bm, R_SEC_IN, R_SEC_OUT, -a, a, GATE_DEPTH, 10, mat=0)
    # raised inlays (glow channels) on both faces
    for r0, r1 in ((R_SEC_IN + 0.25, R_SEC_IN + 0.33), (R_SEC_OUT - 0.55, R_SEC_OUT - 0.47)):
        bm_annulus(bm, r0, r1, -a + 0.03, a - 0.03, GATE_DEPTH + 0.06, 10, mat=1)
    ob = make_object("Gate_Sector", bm, ["M_Body", "M_Glow"])
    add_bevel(ob, 0.04, 2)
    apply_modifiers(ob)
    uv_cube(ob, 2.5)
    shade_auto(ob)
    return ob


def build_gate_aperture():
    bm = bmesh.new()
    a = SECTOR * 0.5 - math.radians(0.6)
    bm_annulus(bm, R_SEC_IN, R_SEC_OUT, -a, a, GATE_DEPTH, 14, mat=0)
    ob = make_object("Gate_Aperture", bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.04, 2)
    apply_modifiers(ob)
    # cutter: cylinder through the slab, its material (glow) is transferred onto the hole wall
    cbm = bmesh.new()
    bm_cylinder(cbm, polar(R_ORBIT, 0), APERTURE_R, 3.0, 48, axis="Y", mat=0)
    cutter = make_object("Cutter", cbm, ["M_Glow"])
    boolean = ob.modifiers.new("Hole", "BOOLEAN")
    boolean.operation = "DIFFERENCE"
    boolean.solver = "EXACT"
    boolean.object = cutter
    boolean.material_mode = "TRANSFER"
    apply_modifiers(ob)
    bpy.data.objects.remove(cutter, do_unlink=True)
    # trim collars around the hole, front and back + glowing lip
    bm2 = bmesh.new()
    bm2.from_mesh(ob.data)
    c = polar(R_ORBIT, 0)
    for y in (-GATE_DEPTH * 0.5 - 0.03, GATE_DEPTH * 0.5 + 0.03):
        bm_torus(bm2, c + Vector((0, y, 0)), APERTURE_R + 0.04, 0.05, 48, 8, axis="Y", mat=2)
    bm_torus(bm2, c, APERTURE_R - 0.02, 0.035, 48, 6, axis="Y", mat=1)
    bm2.to_mesh(ob.data)
    bm2.free()
    uv_cube(ob, 2.5)
    shade_auto(ob)
    return ob


def build_gate_hub():
    bm = bmesh.new()
    bm_annulus(bm, R_HUB_IN, R_HUB_OUT, 0, 2 * math.pi, 1.1, 48, mat=0)
    bm_annulus(bm, R_HUB_IN - 0.06, R_HUB_IN + 0.02, 0, 2 * math.pi, 1.2, 48, mat=1)   # glowing inner lip
    for i in range(12):
        ang = 2 * math.pi * i / 12 + math.radians(15)
        p = polar((R_HUB_IN + R_HUB_OUT) * 0.5 + 0.05, ang)
        rot = Matrix.Rotation(ang, 4, "Y").inverted()
        bm_box(bm, p, (0.12, 1.3, 0.38), mat=2, rot=rot)
    ob = make_object("Gate_Hub", bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.03, 2)
    apply_modifiers(ob)
    uv_cube(ob, 2.0)
    shade_auto(ob)
    return ob


def build_gate_rim():
    bm = bmesh.new()
    bm_annulus(bm, R_SEC_OUT, R_RIM_OUT, 0, 2 * math.pi, 1.3, 96, mat=0)
    bm_annulus(bm, R_RIM_OUT - 0.18, R_RIM_OUT - 0.1, 0, 2 * math.pi, 1.36, 96, mat=1)
    for i in range(24):
        ang = 2 * math.pi * i / 24 + math.radians(7.5)
        big = i % 2 == 0
        radial = 0.5 if big else 0.28
        p = polar(R_RIM_OUT + radial * 0.5 - 0.05, ang)
        rot = Matrix.Rotation(ang, 4, "Y").inverted()
        bm_box(bm, p, (1.3 if big else 0.35, 1.5 if big else 1.1, radial), mat=2, rot=rot)
    ob = make_object("Gate_Rim", bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.05, 2)
    apply_modifiers(ob)
    uv_cube(ob, 3.0)
    shade_auto(ob)
    return ob


# ----------------------------------------------------------------------------------------------
# PLAYER CORE (with ring animation)
# ----------------------------------------------------------------------------------------------
def bm_bipyramid(bm, center, radius, half_len, sides, mat, band=0.22):
    """Elongated gem: two pyramids joined by a short prism band (band = fraction of half_len)."""
    c = Vector(center)
    tip_f = bm.verts.new(c + Vector((0, half_len, 0)))
    tip_b = bm.verts.new(c - Vector((0, half_len * 0.8, 0)))
    ring_f, ring_b = [], []
    for i in range(sides):
        a = 2 * math.pi * i / sides
        off = Vector((radius * math.cos(a), 0, radius * math.sin(a)))
        ring_f.append(bm.verts.new(c + off + Vector((0, half_len * band, 0))))
        ring_b.append(bm.verts.new(c + off * 0.92 - Vector((0, half_len * band, 0))))
    for i in range(sides):
        j = (i + 1) % sides
        bm.faces.new((ring_f[i], ring_f[j], tip_f)).material_index = mat
        bm.faces.new((ring_b[j], ring_b[i], tip_b)).material_index = mat
        bm.faces.new((ring_b[i], ring_b[j], ring_f[j], ring_f[i])).material_index = mat


def build_core():
    root = bpy.data.objects.new("SpectraCore", None)
    kit_collection().objects.link(root)
    bm = bmesh.new()
    bm_bipyramid(bm, (0, 0, 0), 0.3, 0.62, 6, 0)
    crystal = make_object("Core_Crystal", bm, ["M_Crystal"], parent=root)
    bm = bmesh.new()
    bm_bipyramid(bm, (0, 0, 0), 0.15, 0.32, 6, 0)
    heart = make_object("Core_Heart", bm, ["M_Glow"], parent=root)
    bm = bmesh.new()
    bm_torus(bm, (0, 0, 0), 0.52, 0.022, 64, 8, axis="Y", mat=0)
    for k in range(4):
        a = k * math.pi / 2
        bm_box(bm, (0.52 * math.sin(a), 0, -0.52 * math.cos(a)), (0.07, 0.07, 0.07), mat=1)
    ring_a = make_object("Core_RingA", bm, ["M_Trim", "M_Glow"], parent=root)
    bm = bmesh.new()
    bm_torus(bm, (0, 0, 0), 0.43, 0.018, 64, 8, axis="X", mat=0)
    ring_b = make_object("Core_RingB", bm, ["M_Trim"], parent=ring_a)
    for o in (crystal, heart):
        for p in o.data.polygons:
            p.use_smooth = False
    # 4 second seamless loop @ 30 fps
    scn = bpy.context.scene
    scn.render.fps = 30
    frames = 120
    for ob, axis, turns in ((ring_a, 1, 1), (ring_b, 0, 2), (crystal, 1, -1)):
        ob.rotation_mode = "XYZ"
        ob.animation_data_clear()
        for f, t in ((1, 0.0), (frames + 1, 1.0)):
            e = [0.0, 0.0, 0.0]
            e[axis] = 2 * math.pi * turns * t
            ob.rotation_euler = e
            ob.keyframe_insert("rotation_euler", index=axis, frame=f)
        set_linear(ob)
    heart.animation_data_clear()
    for f, s in ((1, 1.0), (31, 1.18), (61, 1.0), (91, 1.18), (121, 1.0)):
        heart.scale = (s, s, s)
        heart.keyframe_insert("scale", frame=f)
    return root


def set_linear(ob):
    ad = ob.animation_data
    if not ad or not ad.action:
        return
    try:
        curves = ad.action.fcurves
    except AttributeError:   # Blender 5 layered actions
        curves = [fc for layer in ad.action.layers for strip in layer.strips
                  for bag in strip.channelbags for fc in bag.fcurves]
    for fc in curves:
        for kp in fc.keyframe_points:
            kp.interpolation = "LINEAR"


# ----------------------------------------------------------------------------------------------
# COCKPIT (eye point = origin, player looks along +Y)
# ----------------------------------------------------------------------------------------------
def build_cockpit():
    root = bpy.data.objects.new("Cockpit", None)
    kit_collection().objects.link(root)
    bm = bmesh.new()
    # console: curved shelf in front of the player
    segs = 16
    rows = []
    prof = [(0.38, -0.62), (0.44, -0.48), (0.62, -0.40), (0.74, -0.46), (0.74, -0.70)]  # (forward, height)
    for i in range(segs + 1):
        a = math.radians(-58 + 116 * i / segs)
        row = []
        for fwd, z in prof:
            row.append(bm.verts.new(Vector((fwd * 1.15 * math.sin(a), fwd * math.cos(a) + 0.02, z))))
        rows.append(row)
    for i in range(segs):
        for j in range(len(prof) - 1):
            bm.faces.new((rows[i][j], rows[i + 1][j], rows[i + 1][j + 1], rows[i][j + 1]))
    bmesh.ops.solidify(bm, geom=list(bm.faces), thickness=0.025)
    console = make_object("Cockpit_Console", bm, ["M_Carbon"], parent=root)
    # side sills + slim A-pillars (no roof hoop: keeps the view open, still gives VR a stable frame)
    bm = bmesh.new()
    for sx in (-1, 1):
        bm_box(bm, (0.66 * sx, 0.05, -0.62), (0.07, 1.25, 0.1), mat=1)
        pts = []
        for k in range(9):
            t = k / 8
            ang = math.radians(-12 + 92 * t)
            pts.append(Vector((0.66 * sx * (1 - 0.1 * math.sin(math.pi * t * 0.5)), 0.62 * math.cos(ang) - 0.04,
                               -0.6 + 0.95 * math.sin(ang) * 0.8)))
        for k in range(8):
            a, b = pts[k], pts[k + 1]
            d = b - a
            rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
            bm_box(bm, (a + b) * 0.5, (0.032, 0.045, d.length + 0.008), mat=1, rot=rot)
    frame = make_object("Cockpit_Frame", bm, ["M_Carbon", "M_Trim"], parent=root)
    add_bevel(frame, 0.01, 1)
    apply_modifiers(frame)
    # displays (three tilted panes) + glow edge
    bm = bmesh.new()
    for ang, w in ((-34, 0.26), (0, 0.34), (34, 0.26)):
        a = math.radians(ang)
        c = Vector((0.6 * math.sin(a), 0.6 * math.cos(a) - 0.05, -0.405))
        rot = (Matrix.Rotation(-a, 4, "Z") @ Matrix.Rotation(math.radians(-62), 4, "X"))
        bm_box(bm, c, (w, 0.008, 0.16), mat=0, rot=rot)
    screens = make_object("Cockpit_Screens", bm, ["M_Screen"], parent=root)
    bm = bmesh.new()
    for i in range(segs):
        a0 = math.radians(-58 + 116 * i / segs)
        a1 = math.radians(-58 + 116 * (i + 1) / segs)
        p0 = Vector((0.74 * 1.15 * math.sin(a0), 0.74 * math.cos(a0) + 0.02, -0.455))
        p1 = Vector((0.74 * 1.15 * math.sin(a1), 0.74 * math.cos(a1) + 0.02, -0.455))
        d = p1 - p0
        rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
        bm_box(bm, (p0 + p1) * 0.5, (0.012, 0.012, d.length), mat=0, rot=rot)
    glow = make_object("Cockpit_GlowStrip", bm, ["M_Glow"], parent=root)
    # steering yoke that mirrors the real wheel (pivot at its hub)
    yoke_root = bpy.data.objects.new("Cockpit_WheelPivot", None)
    kit_collection().objects.link(yoke_root)
    yoke_root.parent = root
    yoke_root.location = (0, 0.36, -0.52)
    yoke_root.rotation_euler = (math.radians(-65), 0, 0)
    bm = bmesh.new()
    bm_torus(bm, (0, 0, 0), 0.165, 0.016, 48, 8, axis="Z", mat=0)
    bm_cylinder(bm, (0, 0, 0), 0.045, 0.05, 24, axis="Z", mat=1)
    for a in (0, 2.4, 3.9):
        bm_box(bm, (0.085 * math.cos(a), 0.085 * math.sin(a), 0), (0.16, 0.024, 0.016), mat=1,
               rot=Matrix.Rotation(a, 4, "Z"))
    bm_box(bm, (0, 0.165, 0.0), (0.03, 0.014, 0.02), mat=2)     # top-centre marker
    wheel = make_object("Cockpit_Wheel", bm, ["M_Carbon", "M_Trim", "M_Glow"], parent=yoke_root)
    for o in (console, frame, screens, wheel):
        uv_cube(o, 0.15)
    return root


# ----------------------------------------------------------------------------------------------
# ENVIRONMENT KIT
# ----------------------------------------------------------------------------------------------
def build_monolith(name, w, d, h, seed):
    rnd = random.Random(seed)
    bm = bmesh.new()
    bm_box(bm, (0, 0, h * 0.5), (w, d, h), mat=0)
    # stepped crown
    bm_box(bm, (0, 0, h + 0.6), (w * 0.82, d * 0.82, 1.2), mat=0)
    bm_box(bm, (0, 0, h + 1.5), (w * 0.55, d * 0.55, 0.6), mat=2)
    # glowing slits: one vertical, a few horizontal bands
    bm_box(bm, (0, -d * 0.5 - 0.02, h * 0.55), (0.16, 0.08, h * 0.7), mat=1)
    for k in range(rnd.randint(2, 4)):
        z = h * rnd.uniform(0.15, 0.9)
        bm_box(bm, (0, 0, z), (w + 0.08, d + 0.08, 0.12), mat=1)
    ob = make_object(name, bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.12, 2)
    apply_modifiers(ob)
    uv_cube(ob, 6.0)
    shade_auto(ob)
    return ob


def build_arch():
    """Portal spanning the flight path (opening 26 x 22 m)."""
    bm = bmesh.new()
    W, H, D = 40.0, 32.0, 6.0
    bm_box(bm, (-(W - 7) * 0.5, 0, H * 0.5), (7, D, H), mat=0)
    bm_box(bm, ((W - 7) * 0.5, 0, H * 0.5), (7, D, H), mat=0)
    bm_box(bm, (0, 0, H - 2.5), (W, D, 5), mat=0)
    bm_box(bm, (0, 0, H + 1.0), (W - 6, D - 1.5, 2.0), mat=0)
    # stepped inner frame
    bm_box(bm, (0, -D * 0.5 - 0.6, H - 5.5), (W - 13, 1.2, 1.2), mat=2)
    for sx in (-1, 1):
        bm_box(bm, (sx * (W - 14.2) * 0.5, -D * 0.5 - 0.6, (H - 5) * 0.5), (1.2, 1.2, H - 5), mat=2)
        bm_box(bm, (sx * (W - 15.6) * 0.5, -D * 0.5 - 1.25, (H - 5) * 0.5), (0.18, 0.18, H - 6), mat=1)
    bm_box(bm, (0, -D * 0.5 - 1.25, H - 6.2), (W - 15.4, 0.18, 0.18), mat=1)
    ob = make_object("Env_Arch", bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.15, 2)
    apply_modifiers(ob)
    uv_cube(ob, 6.0)
    shade_auto(ob)
    return ob


def build_pillar():
    bm = bmesh.new()
    sides = 24
    h = 30.0
    rows = []
    for z in (1.6, h - 2.0):
        row = []
        for i in range(sides * 2):
            a = math.pi * i / sides
            r = 1.55 if i % 2 == 0 else 1.38   # flutes
            row.append(bm.verts.new((r * math.cos(a), r * math.sin(a), z)))
        rows.append(row)
    n = len(rows[0])
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((rows[0][i], rows[0][j], rows[1][j], rows[1][i]))
    bm.faces.new(list(reversed(rows[0])))
    bm.faces.new(rows[1])
    bm_box(bm, (0, 0, 0.8), (4.0, 4.0, 1.6), mat=0)
    bm_box(bm, (0, 0, h - 1.0), (4.2, 4.2, 2.0), mat=0)
    bm_box(bm, (0, 0, h - 2.15), (3.6, 3.6, 0.3), mat=1)
    ob = make_object("Env_Pillar", bm, ["M_Body", "M_Glow"])
    add_bevel(ob, 0.08, 2)
    apply_modifiers(ob)
    uv_cube(ob, 6.0)
    shade_auto(ob)
    return ob


def build_gear_ring():
    bm = bmesh.new()
    teeth = 48
    r_in, r_out, r_tooth = 12.5, 14.6, 15.6
    depth = 2.2
    bm_annulus(bm, r_in, r_out, 0, 2 * math.pi, depth, 192, mat=0)
    for i in range(teeth):
        a = 2 * math.pi * i / teeth
        p = polar((r_out + r_tooth) * 0.5 - 0.1, a)
        bm_box(bm, p, (1.0, depth * 0.85, r_tooth - r_out + 0.2), mat=0, rot=Matrix.Rotation(a, 4, "Y").inverted())
    for i in range(6):
        a = 2 * math.pi * i / 6
        p = polar((r_in + 3.0) * 0.5, a)
        bm_box(bm, p, (1.2, depth * 0.6, r_in - 3.0 + 0.5), mat=2, rot=Matrix.Rotation(a, 4, "Y").inverted())
    bm_annulus(bm, 2.0, 3.2, 0, 2 * math.pi, depth * 1.2, 32, mat=0)
    bm_annulus(bm, r_in + 0.4, r_in + 0.55, 0, 2 * math.pi, depth + 0.08, 192, mat=1)
    ob = make_object("Env_GearRing", bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.06, 1)
    apply_modifiers(ob)
    uv_cube(ob, 5.0)
    shade_auto(ob)
    # slow rotation loop (20 s @ 30 fps), exported as an animation clip
    ob.rotation_mode = "XYZ"
    ob.animation_data_clear()
    for f, t in ((1, 0.0), (601, 1.0)):
        ob.rotation_euler = (0, 2 * math.pi * t, 0)
        ob.keyframe_insert("rotation_euler", index=1, frame=f)
    set_linear(ob)
    return ob


def build_shards():
    rnd = random.Random(7)
    bm = bmesh.new()
    for k in range(7):
        h = rnd.uniform(8, 22)
        r = rnd.uniform(0.9, 2.0)
        base = Vector((rnd.uniform(-5, 5), rnd.uniform(-4, 4), 0))
        tilt = Matrix.Rotation(rnd.uniform(-0.45, 0.45), 4, "X") @ Matrix.Rotation(rnd.uniform(-0.45, 0.45), 4, "Y")
        ring_lo, ring_hi = [], []
        for i in range(6):
            a = 2 * math.pi * i / 6 + rnd.uniform(-0.1, 0.1)
            ring_lo.append(bm.verts.new(base + tilt @ Vector((r * math.cos(a), r * math.sin(a), -2))))
            ring_hi.append(bm.verts.new(base + tilt @ Vector((r * 0.8 * math.cos(a), r * 0.8 * math.sin(a), h * 0.8))))
        tip = bm.verts.new(base + tilt @ Vector((rnd.uniform(-0.3, 0.3), rnd.uniform(-0.3, 0.3), h)))
        for i in range(6):
            j = (i + 1) % 6
            bm.faces.new((ring_lo[i], ring_lo[j], ring_hi[j], ring_hi[i]))
            bm.faces.new((ring_hi[i], ring_hi[j], tip))
        bm.faces.new(list(reversed(ring_lo)))
    ob = make_object("Env_Shards", bm, ["M_Body"])
    add_bevel(ob, 0.05, 1, angle=20)
    apply_modifiers(ob)
    uv_cube(ob, 6.0)
    return ob


def build_prism():
    bm = bmesh.new()
    side, length = 40.0, 90.0
    tri = [Vector((side * 0.5 * math.cos(math.radians(90 + 120 * i)), 0,
                   side * 0.5 * math.sin(math.radians(90 + 120 * i)))) for i in range(3)]
    front = [bm.verts.new(p + Vector((0, -length * 0.5, 0))) for p in tri]
    back = [bm.verts.new(p + Vector((0, length * 0.5, 0))) for p in tri]
    bm.faces.new(front)
    bm.faces.new(list(reversed(back)))
    for i in range(3):
        j = (i + 1) % 3
        bm.faces.new((front[j], front[i], back[i], back[j]))
    for p in tri:   # glowing edges
        d = Vector((0, 1, 0))
        bm_box(bm, p * 1.02, (0.5, length + 0.4, 0.5), mat=1)
    ob = make_object("Env_Prism", bm, ["M_Body", "M_Glow"])
    add_bevel(ob, 0.4, 2, angle=30)
    apply_modifiers(ob)
    uv_cube(ob, 8.0)
    shade_auto(ob)
    return ob


def build_slab():
    bm = bmesh.new()
    bm_box(bm, (0, 0, 0), (22, 22, 1.6), mat=0)
    bm_box(bm, (0, 0, -1.1), (16, 16, 0.6), mat=2)
    bm_box(bm, (0, 0, -1.45), (12, 12, 0.1), mat=1)
    ob = make_object("Env_Slab", bm, ["M_Body", "M_Glow", "M_Trim"])
    add_bevel(ob, 0.1, 2)
    apply_modifiers(ob)
    uv_cube(ob, 6.0)
    shade_auto(ob)
    return ob


# ----------------------------------------------------------------------------------------------
# build / layout / export
# ----------------------------------------------------------------------------------------------
BUILDERS = {
    "Gate_Sector": build_gate_sector,
    "Gate_Aperture": build_gate_aperture,
    "Gate_Hub": build_gate_hub,
    "Gate_Rim": build_gate_rim,
    "SpectraCore": build_core,
    "Cockpit": build_cockpit,
    "Env_Monolith_A": lambda: build_monolith("Env_Monolith_A", 6, 4, 36, 1),
    "Env_Monolith_B": lambda: build_monolith("Env_Monolith_B", 10, 6, 22, 2),
    "Env_Monolith_C": lambda: build_monolith("Env_Monolith_C", 4, 4, 52, 3),
    "Env_Arch": build_arch,
    "Env_Pillar": build_pillar,
    "Env_GearRing": build_gear_ring,
    "Env_Shards": build_shards,
    "Env_Prism": build_prism,
    "Env_Slab": build_slab,
}


def build_all():
    clear_kit()
    built = {}
    for name, fn in BUILDERS.items():
        built[name] = fn()
    layout_preview(built)
    return built


def layout_preview(built):
    """Spread objects out for previews in the .blend (export resets locations)."""
    x = 0.0
    for name, ob in built.items():
        ob.location = (x, 0, 0)
        bb = [ob.matrix_world @ Vector(c) for c in ob.bound_box] if ob.type == "MESH" else []
        width = (max(v.x for v in bb) - min(v.x for v in bb)) if bb else 3.0
        x += max(width, 3.0) + 4.0


def hierarchy(ob):
    out = [ob]
    for c in ob.children:
        out += hierarchy(c)
    return out


def export_all(names=None):
    os.makedirs(MODEL_DIR, exist_ok=True)
    for name in BUILDERS:
        if names and name not in names:
            continue
        ob = bpy.data.objects.get(name)
        if ob is None:
            continue
        saved = ob.location.copy()
        ob.location = (0, 0, 0)
        bpy.ops.object.select_all(action="DESELECT")
        for o in hierarchy(ob):
            o.select_set(True)
        bpy.context.view_layer.objects.active = ob
        has_anim = any(o.animation_data and o.animation_data.action for o in hierarchy(ob))
        bpy.ops.export_scene.fbx(
            filepath=os.path.join(MODEL_DIR, name + ".fbx"),
            use_selection=True,
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_UNITS",
            axis_forward="-Z",
            axis_up="Y",
            bake_space_transform=True,
            object_types={"EMPTY", "MESH"},
            use_mesh_modifiers=True,
            mesh_smooth_type="FACE",
            use_tspace=True,
            add_leaf_bones=False,
            bake_anim=has_anim,
            bake_anim_use_all_actions=False,
            bake_anim_use_nla_strips=False,
            bake_anim_force_startend_keying=True,
            bake_anim_simplify_factor=0.0,
            path_mode="STRIP",
            embed_textures=False,
        )
        ob.location = saved
        print("exported", name, "anim" if has_anim else "")
