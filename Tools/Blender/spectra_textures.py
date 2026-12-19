"""SPECTRA - procedural, seamlessly tiling PBR texture sets.

Run inside Blender (Text editor or MCP):  import runpy; runpy.run_path(r"C:/path/to/Spectra/Tools/Blender/spectra_textures.py", run_name="__main__")["build_all"]()
Every map is generated on a periodic grid (FFT noise / wrapped Worley), so all textures tile without seams.
Output per set (into Assets/Art/Textures):
  <Set>_BaseColor.png        sRGB albedo
  <Set>_Normal.png           tangent-space normal, OpenGL (+Y)
  <Set>_MaskMap.png          R = metallic, G = ambient occlusion, B = height, A = smoothness (URP Lit friendly)
"""
import os
import numpy as np
import bpy

from pathlib import Path
OUT_DIR = str(Path(__file__).resolve().parents[2] / "Assets/Art/Textures")
RES = 1024


# ----------------------------------------------------------------------------------------------
# periodic noise primitives
# ----------------------------------------------------------------------------------------------
def fbm(res, beta=2.0, seed=0, lo=1.0, hi=None, aniso=(1.0, 1.0)):
    """Spectral (1/f^beta) noise on a torus. aniso stretches the spectrum (streaks)."""
    rng = np.random.default_rng(seed)
    fx = np.fft.fftfreq(res) * res
    fy = np.fft.fftfreq(res) * res
    kx, ky = np.meshgrid(fx * aniso[0], fy * aniso[1])
    k = np.sqrt(kx * kx + ky * ky)
    k[0, 0] = 1.0
    amp = 1.0 / np.power(k, beta * 0.5)
    amp[k < lo] = 0.0
    if hi is not None:
        amp *= np.exp(-(k / hi) ** 2)
    phase = rng.uniform(0, 2 * np.pi, (res, res))
    spec = amp * np.exp(1j * phase)
    n = np.real(np.fft.ifft2(spec))
    n -= n.min()
    n /= max(n.max(), 1e-9)
    return n.astype(np.float32)


def worley(res, cells, seed=0, jitter=1.0):
    """Wrapped Worley noise. Returns (F1, F2, cell_id) normalised to cell size."""
    rng = np.random.default_rng(seed)
    pts = (np.stack(np.meshgrid(np.arange(cells), np.arange(cells)), -1).reshape(-1, 2)
           + 0.5 + (rng.uniform(-0.5, 0.5, (cells * cells, 2)) * jitter)) / cells
    ids = rng.uniform(0, 1, cells * cells).astype(np.float32)
    y, x = np.mgrid[0:res, 0:res].astype(np.float32) / res
    f1 = np.full((res, res), 9.0, np.float32)
    f2 = np.full((res, res), 9.0, np.float32)
    cid = np.zeros((res, res), np.float32)
    for (px, py), i in zip(pts, ids):
        dx = np.abs(x - px)
        dx = np.minimum(dx, 1.0 - dx)
        dy = np.abs(y - py)
        dy = np.minimum(dy, 1.0 - dy)
        d = np.sqrt(dx * dx + dy * dy) * cells
        closer = d < f1
        f2 = np.where(closer, f1, np.minimum(f2, d))
        cid = np.where(closer, i, cid)
        f1 = np.where(closer, d, f1)
    return f1, f2, cid


def blur(a, sigma):
    """Periodic gaussian blur via FFT."""
    res = a.shape[0]
    f = np.fft.fftfreq(res)
    kx, ky = np.meshgrid(f, f)
    g = np.exp(-2 * (np.pi * sigma) ** 2 * (kx * kx + ky * ky))
    return np.real(np.fft.ifft2(np.fft.fft2(a) * g)).astype(np.float32)


def normal_from_height(h, strength):
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5 * strength
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5 * strength
    n = np.stack([-dx, dy, np.ones_like(h)], -1)  # image rows grow downward -> +Y up for OpenGL
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * 0.5 + 0.5


def ao_from_height(h, radius=6.0, power=1.0):
    cav = blur(h, radius) - h
    ao = 1.0 - np.clip(cav * 6.0, 0, 1)
    return np.clip(ao, 0, 1) ** power


def lerp(a, b, t):
    t = np.asarray(t)[..., None] if np.ndim(t) == 2 and np.ndim(a) > 0 and np.shape(a)[-1:] == (3,) else t
    return a + (b - a) * t


def colorize(t, c0, c1):
    c0 = np.array(c0, np.float32)
    c1 = np.array(c1, np.float32)
    return c0 + (c1 - c0) * t[..., None]


def srgb(c):
    return np.clip(c, 0, 1)


# ----------------------------------------------------------------------------------------------
# texture sets
# ----------------------------------------------------------------------------------------------
def tex_limestone(r):
    y, x = np.mgrid[0:r, 0:r].astype(np.float32) / r
    big = fbm(r, 2.6, 11, hi=30)
    mid = fbm(r, 2.0, 12, lo=8, hi=160)
    pores = fbm(r, 0.6, 13, lo=200)
    warp = fbm(r, 2.4, 15, hi=10)
    # sedimentary strata: horizontal bands warped by low-frequency noise (period divides 1 -> tiles)
    strata = 0.5 + 0.5 * np.sin(2 * np.pi * (y * 9.0 + warp * 1.5))
    strata = strata ** 3
    # sparse ashlar joints: 2 courses, staggered head joints
    course = np.floor(y * 2.0)
    fy = (y * 2.0) % 1.0
    fx = (x * 2.0 + course * 0.5) % 1.0
    joint = np.minimum(np.minimum(fy, 1 - fy), np.minimum(fx, 1 - fx))
    joints = 1.0 - np.clip(1.0 - joint * 90.0, 0, 1)
    pits = (pores > 0.83).astype(np.float32) * 0.6
    h = 0.4 * big + 0.27 * mid + 0.06 * strata + 0.27 * joints - 0.05 * pits
    h = blur(h, 0.6)
    tone = 0.48 * big + 0.38 * mid + 0.14 * strata
    base = colorize(tone, (0.70, 0.66, 0.59), (0.88, 0.85, 0.79))
    base *= (0.62 + 0.38 * joints)[..., None]
    base *= (1.0 - 0.22 * pits)[..., None]
    smooth = 0.2 + 0.12 * mid - 0.08 * pits
    return base, h, 2.5, np.zeros_like(h), smooth


def tex_basalt(r):
    f1, f2, cid = worley(r, 7, 21, 0.9)
    edges = np.clip((f2 - f1) * 3.0, 0, 1)
    grain = fbm(r, 1.2, 22, lo=60)
    big = fbm(r, 2.4, 23, hi=24)
    wet = np.clip((fbm(r, 2.8, 24, hi=12) - 0.45) * 4.0, 0, 1)
    h = 0.6 * edges ** 0.5 + 0.2 * grain + 0.2 * big + 0.15 * cid
    base = colorize(0.5 * grain + 0.5 * cid, (0.045, 0.05, 0.06), (0.13, 0.14, 0.16))
    base *= (1.0 - 0.35 * wet)[..., None]
    base *= (0.65 + 0.35 * edges)[..., None]
    smooth = 0.35 + 0.55 * wet + 0.05 * grain
    return base, h, 4.0, np.zeros_like(h), smooth


def tex_bronze(r):
    streak = fbm(r, 1.6, 31, lo=4, aniso=(0.03, 1.0))       # brushed along X
    big = fbm(r, 2.6, 32, hi=20)
    patina_mask = np.clip((fbm(r, 1.7, 33, lo=3, hi=90) - 0.66) * 6.0, 0, 1) * 0.85
    scratches = (fbm(r, 0.4, 34, lo=180, aniso=(0.02, 1.0)) > 0.86).astype(np.float32)
    h = 0.15 * streak + 0.6 * big + 0.05 * scratches
    metal = colorize(0.6 * streak + 0.4 * big, (0.42, 0.30, 0.17), (0.72, 0.55, 0.34))
    patina = colorize(fbm(r, 1.5, 35), (0.17, 0.36, 0.30), (0.33, 0.55, 0.46))
    base = metal * (1 - patina_mask[..., None]) + patina * patina_mask[..., None]
    metallic = 1.0 - patina_mask
    smooth = (0.62 + 0.2 * streak - 0.1 * scratches) * (1 - patina_mask) + 0.25 * patina_mask
    return base, h + 0.4 * patina_mask, 1.6, metallic, smooth


def tex_frostglass(r):
    ripples = fbm(r, 2.2, 41, lo=2, hi=60)
    frost = fbm(r, 0.9, 42, lo=90)
    f1, f2, cid = worley(r, 4, 43, 1.0)
    veins = np.clip(1.0 - (f2 - f1) * 22.0, 0, 1) ** 2
    h = 0.75 * ripples + 0.15 * frost + 0.06 * veins
    base = colorize(0.7 * ripples + 0.3 * cid, (0.55, 0.74, 0.77), (0.80, 0.91, 0.93))
    base += veins[..., None] * np.array([0.04, 0.06, 0.06], np.float32)
    smooth = 0.6 + 0.3 * (1 - frost) - 0.1 * veins
    return base, h, 1.8, np.zeros_like(h), smooth


def tex_obsidian(r):
    conch = fbm(r, 2.0, 51, lo=3, hi=70)
    rings = 0.5 + 0.5 * np.sin(conch * 38.0)
    f1, f2, cid = worley(r, 3, 52, 1.0)
    veins = np.clip(1.0 - (f2 - f1) * 16.0, 0, 1) ** 2
    h = 0.75 * conch + 0.08 * rings
    base = colorize(conch, (0.012, 0.010, 0.016), (0.035, 0.03, 0.045))
    base += veins[..., None] * np.array([0.10, 0.04, 0.16], np.float32)
    smooth = 0.9 - 0.12 * veins + 0.04 * rings
    return base, h, 1.2, np.zeros_like(h), smooth


def tex_titanium(r):
    streak = fbm(r, 1.4, 61, lo=6, aniso=(0.02, 1.0))
    big = fbm(r, 2.5, 62, hi=16)
    h = 0.2 * streak + 0.1 * big
    base = colorize(0.5 * streak + 0.5 * big, (0.56, 0.57, 0.60), (0.74, 0.75, 0.78))
    smooth = 0.68 + 0.18 * streak
    return base, h, 0.8, np.ones_like(h), smooth


def tex_carbon(r):
    y, x = np.mgrid[0:r, 0:r].astype(np.float32) / r
    n = 32.0
    wx = np.sin(2 * np.pi * x * n)
    wy = np.sin(2 * np.pi * y * n)
    checker = ((np.floor(x * n * 2) + np.floor(y * n * 2)) % 2).astype(np.float32)
    weave = np.where(checker > 0.5, 0.5 + 0.5 * wx, 0.5 + 0.5 * wy)
    fine = fbm(r, 1.0, 71, lo=100)
    h = 0.8 * weave + 0.2 * fine
    base = colorize(weave * 0.6 + 0.4 * fine, (0.018, 0.019, 0.022), (0.06, 0.062, 0.07))
    smooth = 0.55 + 0.25 * weave
    return base, h, 2.0, np.zeros_like(h), smooth


def tex_panel(r):
    """Neutral grey sci-fi hull panels (greyscale so Unity can tint per sector)."""
    y, x = np.mgrid[0:r, 0:r].astype(np.float32) / r
    rng = np.random.default_rng(81)
    h = np.zeros((r, r), np.float32)
    tone = np.zeros((r, r), np.float32)
    # recursive rectangle subdivision on 8x8 grid -> panel layout that tiles
    grid = 8
    gx = np.floor(x * grid)
    gy = np.floor(y * grid)
    groups = rng.integers(0, 4, (grid, grid))
    pid = (gx + gy * grid).astype(np.int32)
    tone = rng.uniform(0.0, 1.0, grid * grid)[pid]
    fx = (x * grid) % 1.0
    fy = (y * grid) % 1.0
    border = np.minimum(np.minimum(fx, 1 - fx), np.minimum(fy, 1 - fy))
    merge_x = (groups[gy.astype(int) % grid, gx.astype(int) % grid] == 1)
    border_x = np.where(merge_x, np.minimum(fy, 1 - fy), border)
    groove = np.clip(border_x * 40.0, 0, 1)
    rivet = np.zeros_like(h)
    for cx, cy in ((0.08, 0.08), (0.92, 0.08), (0.08, 0.92), (0.92, 0.92)):
        d = np.sqrt((fx - cx) ** 2 + (fy - cy) ** 2)
        rivet = np.maximum(rivet, np.clip(1 - d / 0.03, 0, 1))
    grime = fbm(r, 2.0, 82, hi=80)
    h = 0.6 * groove + 0.25 * rivet + 0.15 * grime
    base = colorize(0.5 + 0.3 * (tone - 0.5) + 0.2 * grime, (0.42, 0.42, 0.43), (0.74, 0.74, 0.75))
    base *= (0.55 + 0.45 * groove)[..., None]
    smooth = 0.45 + 0.2 * tone - 0.15 * grime
    metallic = np.full_like(h, 0.85)
    return base, h, 3.0, metallic, smooth


SETS = {
    "Limestone": tex_limestone,
    "Basalt": tex_basalt,
    "Bronze": tex_bronze,
    "FrostGlass": tex_frostglass,
    "Obsidian": tex_obsidian,
    "Titanium": tex_titanium,
    "Carbon": tex_carbon,
    "Panel": tex_panel,
}


# ----------------------------------------------------------------------------------------------
# save through Blender images (keeps everything inside Blender, PNG 8-bit)
# ----------------------------------------------------------------------------------------------
def save_png(name, rgba, colorspace):
    r = rgba.shape[0]
    img = bpy.data.images.get(name)
    if img is None or img.size[0] != r:
        if img:
            bpy.data.images.remove(img)
        img = bpy.data.images.new(name, r, r, alpha=True, float_buffer=False)
    img.colorspace_settings.name = colorspace
    # Blender stores bottom row first
    img.pixels.foreach_set(np.ascontiguousarray(np.flipud(rgba)).astype(np.float32).ravel())
    path = os.path.join(OUT_DIR, name + ".png")
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return img


def build_set(name, fn, res=RES):
    base, h, nstr, metallic, smooth = fn(res)
    h = (h - h.min()) / max(h.max() - h.min(), 1e-6)
    ao = ao_from_height(h, 5.0)
    base = srgb(base * (0.75 + 0.25 * ao)[..., None])
    nrm = normal_from_height(h, nstr * res / 256.0)
    one = np.ones((res, res, 1), np.float32)
    save_png(f"{name}_BaseColor", np.concatenate([base, one], -1), "sRGB")
    save_png(f"{name}_Normal", np.concatenate([nrm, one], -1), "Non-Color")
    mask = np.stack([np.clip(metallic, 0, 1), ao, h, np.clip(smooth, 0, 1)], -1)
    save_png(f"{name}_MaskMap", mask, "Non-Color")
    print("texture set", name, "done")


def build_all(only=None):
    os.makedirs(OUT_DIR, exist_ok=True)
    for name, fn in SETS.items():
        if only and name not in only:
            continue
        build_set(name, fn)


if __name__ == "__main__" or True:
    pass
