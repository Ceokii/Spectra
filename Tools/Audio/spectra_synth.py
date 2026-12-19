"""SPECTRA - original procedural music & SFX renderer (numpy/scipy, no samples).

python spectra_synth.py [music|sfx|all]
Writes OGG (music stems) and WAV (SFX) into Assets/Audio.
Every music track is rendered as two synchronous, seamlessly looping stems:
    <Track>_Base.ogg  - pads, bass, textures         (always on)
    <Track>_Drive.ogg - drums, arps, bells           (faded in by speed / resonance in game)
"""
import math
import os
import sys

import numpy as np
import soundfile as sf
from scipy import signal

SR = 44100
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
MUSIC_DIR = os.path.join(ROOT, "Assets", "Audio", "Music")
SFX_DIR = os.path.join(ROOT, "Assets", "Audio", "SFX")
RNG = np.random.default_rng(2026)


# ==============================================================================================
# basic DSP
# ==============================================================================================
def midi_hz(m):
    return 440.0 * 2.0 ** ((m - 69) / 12.0)


def t_axis(n):
    return np.arange(n, dtype=np.float64) / SR


def saw(phase):
    return 2.0 * (phase - np.floor(phase + 0.5))


def tri(phase):
    return 2.0 * np.abs(saw(phase)) - 1.0


def square(phase, pw=0.5):
    return np.where((phase % 1.0) < pw, 1.0, -1.0)


def adsr(n, a, d, s, r, sustain_len=None):
    """Envelope of n samples. a,d,r in seconds, s level."""
    a_n, d_n, r_n = int(a * SR), int(d * SR), int(r * SR)
    s_n = max(0, n - a_n - d_n - r_n) if sustain_len is None else int(sustain_len * SR)
    env = np.concatenate([
        np.linspace(0, 1, max(a_n, 1), endpoint=False),
        np.linspace(1, s, max(d_n, 1), endpoint=False),
        np.full(s_n, s),
        np.linspace(s, 0, max(r_n, 1)),
    ])
    if len(env) < n:
        env = np.pad(env, (0, n - len(env)))
    return env[:n]


def exp_env(n, tau):
    return np.exp(-t_axis(n) / tau)


def lowpass(x, cutoff, order=2):
    cutoff = min(max(cutoff, 20.0), SR * 0.45)
    sos = signal.butter(order, cutoff, "low", fs=SR, output="sos")
    return signal.sosfilt(sos, x, axis=0)


def highpass(x, cutoff, order=2):
    sos = signal.butter(order, min(cutoff, SR * 0.45), "high", fs=SR, output="sos")
    return signal.sosfilt(sos, x, axis=0)


def bandpass(x, lo, hi, order=2):
    sos = signal.butter(order, [lo, min(hi, SR * 0.45)], "band", fs=SR, output="sos")
    return signal.sosfilt(sos, x, axis=0)


def sweep_lowpass(x, cut_curve, block=1024):
    """Time-varying 2-pole lowpass (block-wise coefficients, continuous state)."""
    y = np.zeros_like(x)
    zi = None
    for i in range(0, len(x), block):
        c = float(np.clip(cut_curve[min(i, len(cut_curve) - 1)], 30, SR * 0.45))
        sos = signal.butter(2, c, "low", fs=SR, output="sos")
        if zi is None:
            zi = np.zeros((sos.shape[0], 2) + x.shape[1:])
        seg, zi = signal.sosfilt(sos, x[i:i + block], axis=0, zi=zi)
        y[i:i + block] = seg
    return y


def pan(mono, p):
    """Equal power pan, p in [-1, 1]."""
    a = (p + 1) * math.pi / 4
    return np.stack([mono * math.cos(a), mono * math.sin(a)], -1)


def stereo(mono):
    return np.stack([mono, mono], -1)


def make_ir(seconds, damp=0.6, predelay=0.02, seed=1):
    rng = np.random.default_rng(seed)
    n = int(seconds * SR)
    t = t_axis(n)
    env = np.exp(-t * (6.9 / seconds))
    ir = rng.standard_normal((n, 2)) * env[:, None]
    # darker tail
    dark = lowpass(ir, 2500)
    mix = np.clip(t / seconds * 1.5, 0, 1)[:, None] * damp
    ir = ir * (1 - mix) + dark * mix
    ir = np.concatenate([np.zeros((int(predelay * SR), 2)), ir])
    return ir / np.sqrt(np.sum(ir ** 2) / 2)


def reverb(x, seconds=3.0, wet=0.3, seed=1, damp=0.6):
    ir = make_ir(seconds, damp, seed=seed)
    w = np.stack([signal.fftconvolve(x[:, c], ir[:, c])[:len(x) + len(ir)] for c in range(2)], -1)
    out = np.zeros_like(w)
    out[:len(x)] = x * (1 - wet * 0.5)
    return out + w * wet * 0.35


def pingpong(x, delay_s, feedback=0.45, wet=0.3, repeats=6, tone=3000):
    n = int(delay_s * SR)
    out = np.zeros((len(x) + n * repeats, 2))
    out[:len(x)] += x
    tap = lowpass(x.mean(axis=1), tone)
    for k in range(1, repeats + 1):
        g = wet * feedback ** (k - 1)
        ch = k % 2
        out[k * n:k * n + len(x), ch] += tap * g
    return out


def add_padded(a, b, gain=1.0):
    n = max(len(a), len(b))
    out = np.zeros((n,) + a.shape[1:])
    out[:len(a)] += a
    out[:len(b)] += b * gain
    return out


def fold_loop(x, n_loop):
    """Seamless loop: everything past the loop end (reverb/delay tails) wraps onto the start."""
    out = x[:n_loop].copy()
    tail = x[n_loop:]
    i = 0
    while i < len(tail):
        seg = tail[i:i + n_loop]
        out[:len(seg)] += seg
        i += n_loop
    return out


def softclip(x, drive=1.0):
    return np.tanh(x * drive) / np.tanh(drive)


def normalize(x, peak_db=-1.0, rms_db=None):
    if rms_db is not None:
        rms = np.sqrt(np.mean(x ** 2)) + 1e-9
        x = x * (10 ** (rms_db / 20) / rms)
    pk = np.max(np.abs(x)) + 1e-9
    lim = 10 ** (peak_db / 20)
    if pk > lim:
        x = softclip(x / pk * 1.1, 1.2) * lim
    return x


def fade_edges(x, ms=4):
    n = int(ms * SR / 1000)
    if len(x) > 2 * n:
        r = np.linspace(0, 1, n)[:, None] if x.ndim == 2 else np.linspace(0, 1, n)
        x[:n] *= r
        x[-n:] *= r[::-1]
    return x


# ==============================================================================================
# instruments (each returns a mono or stereo numpy array for one note)
# ==============================================================================================
def inst_pad(freq, dur, vel=0.5, bright=0.5, voices=6, detune=0.12, seed=0):
    n = int((dur + 1.6) * SR)
    t = t_axis(n)
    rng = np.random.default_rng(seed)
    left = np.zeros(n)
    right = np.zeros(n)
    for v in range(voices):
        cents = (v - (voices - 1) / 2) / ((voices - 1) / 2 + 1e-9) * detune * 100
        f = freq * 2 ** (cents / 1200)
        ph = rng.uniform(0, 1)
        w = saw(f * t + ph) * 0.6 + tri(f * 0.5 * t + ph) * 0.4
        p = (v / max(voices - 1, 1)) * 2 - 1
        left += w * math.cos((p + 1) * math.pi / 4)
        right += w * math.sin((p + 1) * math.pi / 4)
    x = np.stack([left, right], -1) / voices
    env = adsr(n, 0.9, 0.6, 0.85, 1.6, sustain_len=max(0.0, dur - 1.5))
    x = lowpass(x, 400 + bright * 2600, 2)
    return x * env[:, None] * vel


def inst_bass(freq, dur, vel=0.7, grit=0.3):
    n = int((dur + 0.12) * SR)
    t = t_axis(n)
    x = np.sin(2 * np.pi * freq * t) * 0.8 + saw(freq * t) * grit
    x = lowpass(x, freq * 6, 2)
    env = adsr(n, 0.005, 0.15, 0.75, 0.08, sustain_len=max(0.0, dur - 0.16))
    return x * env * vel


def inst_pluck(freq, dur, vel=0.5, tone=0.6, seed=0):
    n = int((dur + 0.6) * SR)
    t = t_axis(n)
    rng = np.random.default_rng(seed)
    ph = rng.uniform(0, 1)
    raw = saw(freq * t + ph) * 0.6 + square(freq * 1.002 * t + ph, 0.35) * 0.4
    bright = lowpass(raw, 1200 + 5000 * tone)
    dark = lowpass(raw, 500)
    fenv = exp_env(n, 0.07 + 0.1 * tone)
    x = dark + (bright - dark) * fenv
    return x * exp_env(n, 0.28) * adsr(n, 0.002, 0.0, 1.0, 0.05) * vel


def inst_bell(freq, dur, vel=0.4, ratio=3.5, index=2.5, decay=1.6):
    n = int((dur + decay * 2) * SR)
    t = t_axis(n)
    menv = exp_env(n, decay * 0.35)
    mod = np.sin(2 * np.pi * freq * ratio * t) * index * menv
    x = np.sin(2 * np.pi * freq * t + mod) * 0.8 + np.sin(2 * np.pi * freq * 2.0 * t) * 0.15 * exp_env(n, decay * 0.5)
    return x * exp_env(n, decay) * adsr(n, 0.002, 0, 1, 0.05) * vel


def inst_glass(freq, dur, vel=0.4):
    """Inharmonic glassy partials."""
    n = int((dur + 2.5) * SR)
    t = t_axis(n)
    x = np.zeros(n)
    for k, (r, a, d) in enumerate(((1.0, 1.0, 2.2), (2.76, 0.45, 1.3), (5.4, 0.25, 0.7), (8.93, 0.12, 0.4))):
        x += np.sin(2 * np.pi * freq * r * t + k) * a * exp_env(n, d)
    return x * adsr(n, 0.004, 0, 1, 0.05) * vel * 0.5


def drum_kick(vel=1.0, tone=50.0, punch=1.0):
    n = int(0.55 * SR)
    t = t_axis(n)
    f = tone + 110 * np.exp(-t / 0.035) * punch
    ph = np.cumsum(f) / SR
    body = np.sin(2 * np.pi * ph) * exp_env(n, 0.22)
    click = highpass(RNG.standard_normal(n) * exp_env(n, 0.004), 1500) * 0.3
    return softclip((body + click) * vel, 1.5)


def drum_snare(vel=0.8, tone=190.0, snap=1.0):
    n = int(0.45 * SR)
    t = t_axis(n)
    body = np.sin(2 * np.pi * tone * t) * exp_env(n, 0.06) * 0.6
    noise = bandpass(RNG.standard_normal(n), 1200, 9000) * exp_env(n, 0.12) * snap
    return (body + noise) * vel * 0.8


def drum_clap(vel=0.7):
    n = int(0.5 * SR)
    noise = bandpass(RNG.standard_normal(n), 900, 5000)
    env = np.zeros(n)
    for k, off in enumerate((0, 0.011, 0.023, 0.034)):
        i = int(off * SR)
        env[i:] += exp_env(n - i, 0.012 if k < 3 else 0.16)
    return noise * env * vel * 0.6


def drum_hat(vel=0.4, open_=False):
    n = int((0.35 if open_ else 0.08) * SR)
    x = highpass(RNG.standard_normal(n), 7000)
    return x * exp_env(n, 0.09 if open_ else 0.018) * vel * 0.5


def drum_metal(vel=0.5, f=410.0):
    """Mechanical clank (sector 3)."""
    n = int(0.6 * SR)
    t = t_axis(n)
    x = np.zeros(n)
    for r, d in ((1.0, 0.25), (1.47, 0.18), (2.09, 0.12), (2.98, 0.08), (4.11, 0.05)):
        x += np.sin(2 * np.pi * f * r * t) * exp_env(n, d)
    x += bandpass(RNG.standard_normal(n), 2000, 8000) * exp_env(n, 0.01) * 0.6
    return x * vel * 0.3


# ==============================================================================================
# sequencing
# ==============================================================================================
class Track:
    def __init__(self, bpm, bars, beats_per_bar=4, tail=6.0):
        self.bpm = bpm
        self.spb = 60.0 / bpm
        self.n_loop = int(round(bars * beats_per_bar * self.spb * SR))
        self.bars = bars
        self.bpb = beats_per_bar
        self.n = self.n_loop + int(tail * SR)
        self.buses = {}

    def bus(self, name):
        if name not in self.buses:
            self.buses[name] = np.zeros((self.n, 2))
        return self.buses[name]

    def add(self, bus, beat, audio, gain=1.0, pan_=0.0):
        start = int(round(beat * self.spb * SR))
        if audio.ndim == 1:
            audio = pan(audio, pan_)
        b = self.bus(bus)
        end = min(self.n, start + len(audio))
        if start < self.n:
            b[start:end] += audio[:end - start] * gain

    def beats(self):
        return self.bars * self.bpb


SCALES = {
    "major": [0, 2, 4, 5, 7, 9, 11],
    "minor": [0, 2, 3, 5, 7, 8, 10],
    "dorian": [0, 2, 3, 5, 7, 9, 10],
    "lydian": [0, 2, 4, 6, 7, 9, 11],
    "phrygian": [0, 1, 3, 5, 7, 8, 10],
    "mixolydian": [0, 2, 4, 5, 7, 9, 10],
}


def degree(root, scale, d):
    s = SCALES[scale]
    octave, idx = divmod(d, 7)
    return root + s[idx] + 12 * octave


def chord(root, scale, d, size=4, spread=0):
    notes = [degree(root, scale, d + 2 * k) for k in range(size)]
    if spread:
        notes[0] -= 12
    return notes


# ----------------------------------------------------------------------------------------------
def render_track(spec):
    tr = Track(spec["bpm"], spec["bars"])
    root, scale = spec["root"], spec["scale"]
    prog = spec["prog"]
    chord_beats = spec.get("chord_beats", 8)
    rng = np.random.default_rng(spec["seed"])
    total = tr.beats()
    n_chords = int(total // chord_beats)

    for ci in range(n_chords):
        beat0 = ci * chord_beats
        d = prog[ci % len(prog)]
        notes = chord(root, scale, d, 4)
        # ---------------- pads
        for k, m in enumerate(notes):
            tr.add("pad", beat0, inst_pad(midi_hz(m), chord_beats * tr.spb, vel=0.16, bright=spec.get("pad_bright", 0.45),
                                         seed=ci * 10 + k), gain=1.0)
        tr.add("pad", beat0, inst_pad(midi_hz(notes[0] - 12), chord_beats * tr.spb, vel=0.10, bright=0.25,
                                     voices=3, seed=ci), gain=1.0)
        # ---------------- bass
        bass_m = degree(root, scale, d) - 24
        while bass_m < 28:
            bass_m += 12
        pattern = spec.get("bass", "pulse")
        if pattern == "pulse":
            for b in range(chord_beats):
                for off, v in ((0.0, 0.8), (0.5, 0.45)):
                    tr.add("bass", beat0 + b + off, inst_bass(midi_hz(bass_m), tr.spb * 0.42, vel=v, grit=0.25))
        elif pattern == "long":
            tr.add("bass", beat0, inst_bass(midi_hz(bass_m), chord_beats * tr.spb * 0.95, vel=0.7, grit=0.1))
        elif pattern == "syncopated":
            for b, v in ((0, 0.9), (0.75, 0.5), (1.5, 0.7), (2.5, 0.6), (3.0, 0.8), (3.75, 0.5)):
                for bar in range(chord_beats // 4):
                    tr.add("bass", beat0 + bar * 4 + b, inst_bass(midi_hz(bass_m + (12 if b == 3.75 else 0)), tr.spb * 0.3, vel=v, grit=0.45))
        elif pattern == "octaves":
            for b in range(chord_beats * 2):
                m = bass_m + (12 if b % 2 else 0)
                tr.add("bass", beat0 + b * 0.5, inst_bass(midi_hz(m), tr.spb * 0.4, vel=0.75 if b % 2 == 0 else 0.55, grit=0.35))
        # ---------------- arp / melodic drive layer
        arp = spec.get("arp")
        if arp:
            rate = arp.get("rate", 0.5)
            pool = [m + 12 for m in notes] + [notes[0] + 24]
            steps = int(chord_beats / rate)
            for s in range(steps):
                if arp.get("density", 1.0) < 1.0 and rng.random() > arp["density"]:
                    continue
                order = arp.get("order", "updown")
                if order == "updown":
                    seq = pool + pool[-2:0:-1]
                    m = seq[s % len(seq)]
                else:
                    m = pool[rng.integers(len(pool))]
                inst = arp.get("inst", "pluck")
                b = beat0 + s * rate
                if inst == "pluck":
                    a = inst_pluck(midi_hz(m), rate * tr.spb, vel=0.22, tone=arp.get("tone", 0.6), seed=s)
                elif inst == "bell":
                    a = inst_bell(midi_hz(m + 12), rate * tr.spb, vel=0.12, decay=1.2)
                else:
                    a = inst_glass(midi_hz(m + 12), rate * tr.spb, vel=0.16)
                tr.add("arp", b, a, pan_=math.sin(s * 0.7) * 0.6)
        # ---------------- sparse bells (base layer, melodic hooks)
        if spec.get("bells", True) and ci % 2 == 1:
            for k in range(3):
                m = degree(root, scale, d + int(rng.integers(0, 7))) + 24
                tr.add("bells", beat0 + rng.choice([0.5, 1.5, 2.5, 3.5, 4.5, 5.5]) , inst_bell(midi_hz(m), 1.0, vel=0.07, decay=2.2),
                       pan_=float(rng.uniform(-0.7, 0.7)))

    # ---------------- drums (drive layer)
    drums = spec.get("drums")
    for bar in range(tr.bars):
        b0 = bar * 4
        last_bar = bar == tr.bars - 1
        if drums == "four":
            for b in range(4):
                tr.add("kick", b0 + b, drum_kick(0.9))
                tr.add("hat", b0 + b + 0.5, drum_hat(0.35, open_=(b == 3)), pan_=0.25)
            tr.add("snare", b0 + 1, drum_clap(0.6))
            tr.add("snare", b0 + 3, drum_clap(0.6))
            for s in range(16):
                if s % 2 == 1:
                    tr.add("hat", b0 + s * 0.25, drum_hat(0.18), pan_=-0.3)
        elif drums == "broken":
            for b, v in ((0, 1.0), (1.75, 0.7), (2.5, 0.85)):
                tr.add("kick", b0 + b, drum_kick(v, tone=46))
            tr.add("snare", b0 + 1, drum_snare(0.7, snap=0.8))
            tr.add("snare", b0 + 3, drum_snare(0.75, snap=0.9))
            for s in range(8):
                tr.add("hat", b0 + s * 0.5, drum_hat(0.28 if s % 2 else 0.18), pan_=0.3)
        elif drums == "mech":
            for b in range(4):
                tr.add("kick", b0 + b, drum_kick(0.85, tone=52))
            for s in range(16):
                if s in (2, 6, 7, 10, 14) or (s == 15 and bar % 2):
                    tr.add("perc", b0 + s * 0.25, drum_metal(0.5, 380 + 60 * (s % 3)), pan_=(-0.5 if s % 2 else 0.5))
            tr.add("snare", b0 + 2, drum_snare(0.6, tone=160))
            for s in range(16):
                tr.add("hat", b0 + s * 0.25, drum_hat(0.15 + 0.1 * (s % 4 == 2)), pan_=0.2)
        elif drums == "half":
            tr.add("kick", b0, drum_kick(0.8, tone=44))
            tr.add("kick", b0 + 2.75, drum_kick(0.5, tone=44))
            tr.add("snare", b0 + 2, drum_snare(0.55, tone=170, snap=0.6))
            for s in range(8):
                tr.add("hat", b0 + s * 0.5 + 0.25, drum_hat(0.12), pan_=-0.25)
        elif drums == "soft":
            tr.add("kick", b0, drum_kick(0.55, tone=48, punch=0.6))
            tr.add("kick", b0 + 2, drum_kick(0.45, tone=48, punch=0.6))
            for s in range(4):
                tr.add("hat", b0 + s + 0.5, drum_hat(0.12), pan_=0.3)
        if drums and last_bar:
            for s in range(4):
                tr.add("snare", b0 + 3 + s * 0.25, drum_snare(0.25 + 0.12 * s, snap=0.7))

    # ---------------- texture: filtered noise swells every 8 bars
    if spec.get("texture", True):
        for bar in range(0, tr.bars, 8):
            n = int(8 * 4 * tr.spb * SR)
            noise = RNG.standard_normal((n, 2))
            cut = 300 + 2200 * np.sin(np.linspace(0, np.pi, n)) ** 2
            sw = sweep_lowpass(noise, cut) * 0.05 * np.sin(np.linspace(0, np.pi, n))[:, None]
            tr.add("tex", bar * 4, sw)

    # ---------------- mix
    def b(name):
        return tr.buses.get(name, np.zeros((tr.n, 2)))

    kick = b("kick")
    # sidechain envelope from kick
    kenv = np.abs(kick.mean(axis=1))
    kenv = signal.sosfilt(signal.butter(1, 8, "low", fs=SR, output="sos"), kenv)
    kenv = kenv / (kenv.max() + 1e-9)
    duck = 1.0 - spec.get("duck", 0.45) * kenv
    pads = b("pad") * duck[:, None]
    bass = b("bass") * duck[:, None]
    base = pads * 1.4 + bass * 0.9 + b("tex") + b("bells") * 1.1
    base = reverb(base, spec.get("verb", 3.2), wet=spec.get("verb_wet", 0.32), seed=spec["seed"])
    arp = b("arp")
    if spec.get("delay", True):
        arp = pingpong(arp, tr.spb * 0.75, feedback=0.45, wet=0.35)
    drive = b("kick") * 0.9 + lowpass(b("snare"), 7000) * 0.42 + lowpass(b("hat"), 11000) * 0.3 + b("perc") * 0.6
    drive = add_padded(drive, reverb(arp, 2.4, wet=0.3, seed=spec["seed"] + 1), 0.85)
    drive = add_padded(drive, reverb(b("snare"), 1.6, wet=0.25, seed=5), 0.25)

    base = fold_loop(base, tr.n_loop)
    drive = fold_loop(drive, tr.n_loop)
    base = highpass(base, 28)
    drive = highpass(drive, 30)
    # each stem gets its own loudness target; summed at full volume they land around -14 dBFS RMS
    has_drums = spec.get("drums") is not None
    base = normalize(base, -1.5, rms_db=-16.5)
    drive = normalize(drive, -1.5, rms_db=-18.5 if has_drums else -22.0)
    return base.astype(np.float32), drive.astype(np.float32)


TRACKS = {
    "Menu": dict(bpm=72, bars=16, root=50, scale="lydian", prog=[0, 4, 5, 3], chord_beats=8, seed=11,
                 bass="long", arp=dict(inst="glass", rate=1.0, order="random", density=0.55), drums=None,
                 verb=4.5, verb_wet=0.42, pad_bright=0.35),
    "S1_Calibration": dict(bpm=100, bars=32, root=57, scale="major", prog=[0, 4, 5, 3], chord_beats=8, seed=21,
                           bass="pulse", arp=dict(inst="pluck", rate=0.5, order="updown", tone=0.5), drums="soft"),
    "S2_Blend": dict(bpm=108, bars=32, root=49, scale="dorian", prog=[0, 3, 6, 4], chord_beats=8, seed=31,
                     bass="syncopated", arp=dict(inst="bell", rate=0.75, order="random", density=0.8), drums="broken",
                     pad_bright=0.35),
    "S3_Rhythm": dict(bpm=118, bars=32, root=52, scale="phrygian", prog=[0, 1, 0, 6], chord_beats=8, seed=41,
                      bass="octaves", arp=dict(inst="pluck", rate=0.25, order="updown", tone=0.75, density=0.85),
                      drums="mech", duck=0.55),
    "S4_Inversion": dict(bpm=96, bars=24, root=58, scale="lydian", prog=[0, 2, 5, 4], chord_beats=8, seed=51,
                         bass="long", arp=dict(inst="glass", rate=0.5, order="random", density=0.7), drums="half",
                         verb=4.0, verb_wet=0.4),
    "S5_Prism": dict(bpm=124, bars=40, root=53, scale="minor", prog=[0, 5, 2, 6, 3, 4], chord_beats=8, seed=61,
                     bass="pulse", arp=dict(inst="pluck", rate=0.25, order="updown", tone=0.85), drums="four",
                     duck=0.55, pad_bright=0.6),
    "Results": dict(bpm=80, bars=16, root=55, scale="major", prog=[0, 5, 3, 4], chord_beats=8, seed=71,
                    bass="long", arp=dict(inst="bell", rate=1.0, order="updown"), drums=None, verb=4.0,
                    verb_wet=0.4),
}


def write_ogg(path, x):
    """libsndfile's vorbis encoder crashes on one huge write; feed it in 1 s blocks."""
    with sf.SoundFile(path, "w", SR, x.shape[1], format="OGG", subtype="VORBIS", compression_level=0.3) as f:
        for i in range(0, len(x), SR):
            f.write(x[i:i + SR])


def render_music(only=None):
    os.makedirs(MUSIC_DIR, exist_ok=True)
    for name, spec in TRACKS.items():
        if only and name not in only:
            continue
        base, drive = render_track(spec)
        write_ogg(os.path.join(MUSIC_DIR, f"{name}_Base.ogg"), base)
        write_ogg(os.path.join(MUSIC_DIR, f"{name}_Drive.ogg"), drive)
        print(f"music {name}: {len(base) / SR:.1f}s")


# ==============================================================================================
# SFX
# ==============================================================================================
def write_sfx(name, x, peak=-1.0):
    os.makedirs(SFX_DIR, exist_ok=True)
    if x.ndim == 1:
        x = stereo(x)
    x = fade_edges(normalize(x.astype(np.float64), peak))
    sf.write(os.path.join(SFX_DIR, name + ".wav"), x.astype(np.float32), SR, subtype="PCM_16")


def noise(n, seed=None):
    r = RNG if seed is None else np.random.default_rng(seed)
    return r.standard_normal(n)


def sfx_whoosh(dur=0.9, lo=300, hi=4000, seed=1):
    n = int(dur * SR)
    t = np.linspace(0, 1, n)
    env = np.sin(np.pi * t ** 0.6) ** 2
    cut = lo + (hi - lo) * np.sin(np.pi * t) ** 1.5
    x = sweep_lowpass(np.stack([noise(n, seed), noise(n, seed + 1)], -1), cut, 512)
    x = highpass(x, lo * 0.5)
    panc = np.linspace(-0.6, 0.6, n)
    return np.stack([x[:, 0] * (1 - panc) * env, x[:, 1] * (1 + panc) * env], -1)


def render_damage_sfx():
    """Damage feedback, v2: soft and low. No glass shatter, no buzz, no clipping (the v1 crash was harsh)."""
    # --- crash: muffled body thump + low airy whump + a short soft low bell (reads as "bump", not "explosion")
    n = int(1.4 * SR)
    t = t_axis(n)
    thump = np.sin(2 * np.pi * np.cumsum(52 + 40 * np.exp(-t / 0.05)) / SR) * exp_env(n, 0.22)
    whump = lowpass(noise(n, 61), 420, 4) * exp_env(n, 0.14) * 0.9
    bell = inst_bell(midi_hz(45), 1.2, vel=0.18, ratio=2.0, index=0.6, decay=0.6)[:n]
    bell = np.pad(bell, (0, max(0, n - len(bell))))[:n]
    x = thump * 0.9 + whump + bell * 0.35
    x = lowpass(x, 2200, 2)
    write_sfx("Crash", reverb(stereo(x), 1.4, 0.18, seed=6)[:n], -9)

    # --- wrong colour: gentle descending two-note "bloop" (soft sine/triangle, no dissonance)
    n = int(0.7 * SR)
    t = t_axis(n)
    x = np.zeros(n)
    for off, m in ((0.0, 64), (0.13, 59)):
        i = int(off * SR)
        k = n - i
        tt = t[:k]
        f = midi_hz(m)
        tone = (np.sin(2 * np.pi * f * tt) * 0.8 + tri(f * 2 * tt) * 0.12) * adsr(k, 0.01, 0.12, 0.25, 0.25, 0.1)
        x[i:] += tone
    write_sfx("WrongColor", reverb(stereo(lowpass(x, 2500)), 1.0, 0.2, seed=7)[:n], -11)

    # --- integrity warning: soft low "heartbeat" pulse (loopable 1.2 s), quiet
    n = int(1.2 * SR)
    t = t_axis(n)
    beat = np.zeros(n)
    for off in (0.0, 0.24):
        i = int(off * SR)
        m = int(0.3 * SR)
        beat[i:i + m] += np.sin(2 * np.pi * np.cumsum(70 + 30 * np.exp(-t[:m] / 0.03)) / SR) * exp_env(m, 0.08)
    write_sfx("IntegrityWarning", lowpass(beat, 400), -16)
    print("damage sfx done")


def render_sfx():
    # --- gate chimes: C major scale degrees 1..7 (pitched to sector key in game)
    for i, m in enumerate([60, 62, 64, 65, 67, 69, 71]):
        f = midi_hz(m + 12)
        x = add_padded(inst_bell(f, 0.3, vel=0.8, ratio=3.0, index=1.6, decay=1.1), inst_glass(f * 2, 0.3, vel=0.35))
        x = reverb(stereo(x), 2.2, wet=0.35, seed=3)
        write_sfx(f"Chime_{i + 1}", x[: int(2.6 * SR)], -3)

    write_sfx("GatePass_Whoosh", reverb(sfx_whoosh(0.8, 250, 5200, 3), 1.2, 0.2, seed=4), -4)

    render_damage_sfx()

    # --- gear shift: mechanical clunk + tonal blip (pitched per colour in game)
    n = int(0.35 * SR)
    t = t_axis(n)
    clunk = bandpass(noise(n), 200, 2500) * exp_env(n, 0.02) + np.sin(2 * np.pi * 90 * t) * exp_env(n, 0.05) * 0.6
    blip = np.sin(2 * np.pi * 880 * t + 2 * np.sin(2 * np.pi * 1760 * t) * exp_env(n, 0.05)) * exp_env(n, 0.09) * 0.4
    write_sfx("GearShift", clunk + np.roll(blip, int(0.02 * SR)), -3)

    # --- resonance: rising shimmer chord
    n = int(3.0 * SR)
    t = t_axis(n)
    x = np.zeros((n, 2))
    for k, m in enumerate([60, 64, 67, 71, 74, 79]):
        f = midi_hz(m + 12)
        tone = inst_bell(f, 0.5, vel=0.35, ratio=2.0, index=1.0, decay=1.8)[:n]
        tone = np.pad(tone, (int(k * 0.07 * SR), 0))[:n]
        x += pan(tone, -0.6 + 0.24 * k)
    riser = sweep_lowpass(stereo(noise(n)), 400 + 7000 * np.linspace(0, 1, n) ** 2) * np.linspace(0, 1, n)[:, None] * 0.15
    write_sfx("Resonance", reverb(x + riser * np.exp(-np.linspace(0, 1, n) * 0)[:, None], 3.0, 0.35, seed=8)[:n], -2)


    # --- engine hum loop (2 s, seamless: integer cycles)
    n = 2 * SR
    t = t_axis(n)
    f0 = 55.0
    hum = saw(f0 * t) * 0.4 + np.sin(2 * np.pi * f0 * 2 * t) * 0.3 + square(f0 * 0.5 * t, 0.3) * 0.15
    hum = lowpass(np.concatenate([hum, hum]), 600)[n:]
    air = bandpass(noise(n * 2), 300, 2500)[n:] * 0.18
    lfo = 1 + 0.15 * np.sin(2 * np.pi * 2 * t)
    write_sfx("EngineLoop", stereo((hum + air) * lfo), -6)

    # --- wind loop (4 s), crossfaded seam
    n = 4 * SR
    w = sweep_lowpass(np.stack([noise(n * 2, 21), noise(n * 2, 22)], -1),
                      900 + 600 * np.sin(np.linspace(0, 4 * np.pi, n * 2)), 512)
    a, bpart = w[:n], w[n:]
    xf = np.linspace(0, 1, n)[:, None]
    write_sfx("WindLoop", a * xf + bpart * (1 - xf), -8)

    # --- turbulence rumble loop (3 s)
    n = 3 * SR
    r = lowpass(np.stack([noise(n * 2, 31), noise(n * 2, 32)], -1), 180, 4)
    am = 1 + 0.6 * np.sin(2 * np.pi * 7 * t_axis(n * 2))[:, None] * np.sin(2 * np.pi * 0.5 * t_axis(n * 2))[:, None]
    r = r * am
    xf = np.linspace(0, 1, n)[:, None]
    write_sfx("TurbulenceLoop", r[:n] * xf + r[n:] * (1 - xf), -4)

    # --- UI
    n = int(0.12 * SR)
    t = t_axis(n)
    write_sfx("UI_Move", np.sin(2 * np.pi * 1320 * t) * exp_env(n, 0.025) * 0.5 + highpass(noise(n), 5000) * exp_env(n, 0.004) * 0.2, -9)
    n = int(0.5 * SR)
    t = t_axis(n)
    sel = sum(np.sin(2 * np.pi * midi_hz(m) * t) * exp_env(n, 0.18) for m in (84, 88, 91))
    write_sfx("UI_Select", reverb(stereo(sel * 0.3), 1.0, 0.25)[:n], -6)
    back = np.sin(2 * np.pi * np.cumsum(np.linspace(700, 380, n)) / SR) * exp_env(n, 0.08)
    write_sfx("UI_Back", back * 0.5, -8)
    write_sfx("UI_Start", reverb(sfx_whoosh(1.4, 150, 7000, 41) + stereo(inst_bell(midi_hz(79), 0.5, 0.3)[: int(1.4 * SR)]),
                                 2.0, 0.3)[: int(2.2 * SR)], -2)

    # --- countdown
    for name, f, d in (("Countdown_Tick", 880, 0.18), ("Countdown_Go", 1320, 0.6)):
        n = int((d + 0.4) * SR)
        t = t_axis(n)
        x = np.sin(2 * np.pi * f * t) * adsr(n, 0.003, 0.05, 0.5, 0.3, sustain_len=d) + \
            np.sin(2 * np.pi * f * 2 * t) * 0.2 * exp_env(n, 0.1)
        write_sfx(name, reverb(stereo(x * 0.6), 1.2, 0.25)[:n], -5)

    # --- hint appear (soft glass)
    write_sfx("HintAppear", reverb(stereo(inst_glass(midi_hz(91), 0.2, 0.5)), 1.8, 0.35)[: int(2.0 * SR)], -9)

    # --- stingers
    def stinger(notes, dur, bright=0.5, seed=0, bell=True):
        n = int((dur + 2.5) * SR)
        x = np.zeros((n, 2))
        for k, m in enumerate(notes):
            p = inst_pad(midi_hz(m), dur, vel=0.25, bright=bright, seed=seed + k)
            x[:len(p)] += p[:n]
            if bell:
                bl = inst_bell(midi_hz(m + 12), dur, vel=0.25, decay=1.5)
                i = int(k * 0.06 * SR)
                x[i:i + len(bl)] += pan(bl, -0.5 + k * 0.3)[: n - i]
        return reverb(x, 3.0, 0.35, seed=seed)[:n]

    write_sfx("Stinger_SectorStart", stinger([62, 69, 74, 78], 1.2, 0.5, 1), -2)
    write_sfx("Stinger_SectorClear", stinger([60, 67, 72, 76, 79], 1.8, 0.65, 2), -1.5)
    write_sfx("Stinger_Failure", stinger([57, 60, 63, 66], 1.6, 0.25, 3, bell=False), -2)
    fan = stinger([53, 60, 65, 69, 72, 77], 3.0, 0.7, 4)
    write_sfx("Stinger_RunComplete", fan, -1)
    print("sfx done")


if __name__ == "__main__":
    what = sys.argv[1] if len(sys.argv) > 1 else "all"
    if what in ("music", "all"):
        render_music(sys.argv[2:] or None)
    if what in ("sfx", "all"):
        render_sfx()
    if what == "damage":
        render_damage_sfx()
