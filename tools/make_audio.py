"""Synthesizes every sound and the music for Nemesis from code (numpy + scipy), so there are
no downloaded assets and no licences to track. Writes 16-bit WAVs to
Unity Project/Assets/Resources/Audio/. Deterministic: the same seed gives the same files.

    python tools/make_audio.py

Sounds (mono, 44.1 kHz), energy-blade style:
    boss_windup, boss_windup_special, boss_swing, boss_dodge, hit_player, hit_special,
    player_swing, hit_boss, dash, phase_up, win, lose, ui_click,
    blade_hum (2 s seamless loop; the game bends its pitch and volume with blade speed)
Music (stereo, 44.1 kHz, 120 bpm, 16 bars = 32 s, loops seamlessly):
    music_base       pads, bass, soft drums (always on during a fight)
    music_intensity  driving drums and an arpeggio, same length and key (faded in by phase)
"""
import os
import wave

import numpy as np
from scipy import signal

SR = 44100
OUT = os.path.join(os.path.dirname(__file__), "..", "Unity Project", "Assets", "Resources", "Audio")
rng = np.random.default_rng(1603)


# ── helpers ──────────────────────────────────────────────────────────────
def t_axis(dur):
    return np.arange(int(dur * SR)) / SR


def env_ad(n, attack, decay_pow=1.0):
    a = max(1, int(attack * SR))
    e = np.ones(n)
    e[:a] = np.linspace(0, 1, a)
    tail = np.linspace(1, 0, n - a) ** decay_pow
    e[a:] = tail
    return e


def exp_env(n, tau):
    return np.exp(-np.arange(n) / (tau * SR))


def noise(n):
    return rng.standard_normal(n)


def bp(x, lo, hi, order=2):
    b, a = signal.butter(order, [lo / (SR / 2), hi / (SR / 2)], "band")
    return signal.lfilter(b, a, x)


def lp(x, f, order=2):
    b, a = signal.butter(order, f / (SR / 2), "low")
    return signal.lfilter(b, a, x)


def hp(x, f, order=2):
    b, a = signal.butter(order, f / (SR / 2), "high")
    return signal.lfilter(b, a, x)


def sweep_filter(x, f0, f1, kind="low", steps=48):
    """Time-varying filter: process in blocks with a cutoff moving from f0 to f1 (log)."""
    out = np.zeros_like(x)
    edges = np.linspace(0, len(x), steps + 1).astype(int)
    zi = None
    for i in range(steps):
        f = f0 * (f1 / f0) ** (i / max(1, steps - 1))
        b, a = signal.butter(2, min(f, SR / 2 - 100) / (SR / 2), kind)
        if zi is None:
            zi = signal.lfilter_zi(b, a) * 0
        seg, zi = signal.lfilter(b, a, x[edges[i]:edges[i + 1]], zi=zi)
        out[edges[i]:edges[i + 1]] = seg
    return out


def sine_sweep(dur, f0, f1, curve=1.0):
    n = int(dur * SR)
    k = np.linspace(0, 1, n) ** curve
    f = f0 + (f1 - f0) * k
    return np.sin(2 * np.pi * np.cumsum(f) / SR)


def saw(freq, n, harmonics=24):
    t = np.arange(n) / SR
    out = np.zeros(n)
    for h in range(1, harmonics + 1):
        if freq * h > SR / 2 - 1000:
            break
        out += ((-1) ** (h + 1)) * np.sin(2 * np.pi * freq * h * t) / h
    return out * (2 / np.pi)


def square(freq, n, harmonics=15):
    t = np.arange(n) / SR
    out = np.zeros(n)
    for h in range(1, 2 * harmonics, 2):
        if freq * h > SR / 2 - 1000:
            break
        out += np.sin(2 * np.pi * freq * h * t) / h
    return out * (4 / np.pi)


def norm(x, peak=0.9):
    m = np.max(np.abs(x)) or 1.0
    return x / m * peak


def soft_clip(x, drive=1.5):
    return np.tanh(x * drive) / np.tanh(drive)


def reverb(x, mix=0.25, decay=0.45, sr=SR):
    """Small Schroeder reverb (4 combs + 2 allpasses)."""
    out = np.zeros(len(x))
    for d in (1557, 1617, 1491, 1422):
        y = np.zeros(len(x))
        buf = np.zeros(d)
        g = decay ** (d / 1500)
        # lfilter form of a feedback comb: y[n] = x[n] + g*y[n-d]
        b = np.zeros(d + 1); b[0] = 1
        a = np.zeros(d + 1); a[0] = 1; a[d] = -g
        y = signal.lfilter(b, a, x)
        out += y
    out /= 4
    for d, g in ((225, 0.5), (556, 0.5)):
        b = np.zeros(d + 1); b[0] = -g; b[d] = 1
        a = np.zeros(d + 1); a[0] = 1; a[d] = -g
        out = signal.lfilter(b, a, out)
    return (1 - mix) * x + mix * out


def write(name, x, stereo=None, fade_in=True):
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, name + ".wav")
    if stereo is None:
        if fade_in:                              # 2 ms fade-in: no click at the first sample (not for loops)
            k = int(0.002 * SR)
            x = x.copy(); x[:k] *= np.linspace(0, 1, k)
        data = (np.clip(x, -1, 1) * 32767).astype(np.int16)
        ch = 1
    else:
        data = (np.clip(np.stack([x, stereo], axis=1), -1, 1) * 32767).astype(np.int16).reshape(-1)
        ch = 2
    with wave.open(path, "wb") as w:
        w.setnchannels(ch)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(data.tobytes())
    print(f"{name:22s} {len(x) / SR:5.2f} s  {os.path.getsize(path) // 1024:5d} KB")


def fade_tail(x, ms=15):
    n = int(ms / 1000 * SR)
    x = x.copy()
    x[-n:] *= np.linspace(1, 0, n)
    return x


# ── sound effects ────────────────────────────────────────────────────────
def boss_windup(special=False):
    dur = 0.5
    n = int(dur * SR)
    # rising filtered noise plus a rising tone: reads as "charging"
    nz = sweep_filter(noise(n), 300, 3500 if not special else 2200, "low")
    f0, f1 = (110, 330) if not special else (55, 220)
    tone = sine_sweep(dur, f0, f1, 1.6) + 0.5 * sine_sweep(dur, f0 * 1.5, f1 * 1.5, 1.6)
    e = np.linspace(0, 1, n) ** 1.8
    x = 0.55 * nz * e + 0.45 * tone * e
    if special:
        growl = saw(55, n) * (0.5 + 0.5 * np.sin(2 * np.pi * 18 * t_axis(dur)))
        x += 0.5 * lp(growl, 700) * e
    return fade_tail(norm(soft_clip(x, 1.4), 0.7))


def whoosh(dur, f0, f1, peak_at=0.4, level=0.7):
    n = int(dur * SR)
    k = np.linspace(0, 1, n)
    e = np.where(k < peak_at, (k / peak_at) ** 2, ((1 - k) / (1 - peak_at)) ** 1.5)
    x = sweep_filter(noise(n), f0, f1, "low") * e
    x = bp(x, 150, 7000)
    return fade_tail(norm(x, level))


def impact(dur, body_hz, crunch=0.5, level=0.9, ring_hz=None):
    n = int(dur * SR)
    t = t_axis(dur)
    thump = np.sin(2 * np.pi * np.cumsum(body_hz * (1 + 2.5 * np.exp(-t / 0.02))) / SR) * exp_env(n, 0.09)
    snap = hp(noise(n), 1500) * exp_env(n, 0.012)
    grit = bp(noise(n), 400, 2500) * exp_env(n, 0.05) * crunch
    x = 1.0 * thump + 0.5 * snap + grit
    if ring_hz:
        ring = sum(np.sin(2 * np.pi * ring_hz * m * t) / (i + 1) for i, m in enumerate((1, 2.76, 5.4)))
        x += 0.35 * ring * exp_env(n, 0.35)
    return fade_tail(norm(soft_clip(reverb(x, 0.18), 1.6), level))


def slash():
    dur = 0.32
    n = int(dur * SR)
    t = t_axis(dur)
    zing = sine_sweep(dur, 2400, 900, 0.5) * exp_env(n, 0.07)
    shimmer = bp(noise(n), 3000, 9000) * exp_env(n, 0.04)
    thump = np.sin(2 * np.pi * 140 * t) * exp_env(n, 0.04)
    return fade_tail(norm(reverb(0.6 * zing + 0.5 * shimmer + 0.6 * thump, 0.2), 0.8))


def phase_up():
    dur = 1.6
    n = int(dur * SR)
    t = t_axis(dur)
    boom = np.sin(2 * np.pi * np.cumsum(38 + 60 * np.exp(-t / 0.08)) / SR) * exp_env(n, 0.5)
    riser = sweep_filter(noise(n), 200, 6000, "low") * np.clip(1 - t / dur, 0, 1) ** 0.5 * exp_env(n, 0.6)
    chord = sum(saw(f, n, 12) for f in (73.4, 87.3, 110.0)) * exp_env(n, 0.7)
    x = boom + 0.35 * riser + 0.25 * lp(chord, 900)
    return fade_tail(norm(soft_clip(reverb(x, 0.35, 0.6), 1.3), 0.9), 60)


def sting(freqs, step, dur_each, decay=0.6, level=0.8):
    total = step * (len(freqs) - 1) + dur_each
    n = int(total * SR)
    x = np.zeros(n)
    for i, f in enumerate(freqs):
        m = int(dur_each * SR)
        s = (saw(f, m, 10) * 0.4 + np.sin(2 * np.pi * f * np.arange(m) / SR)) * env_ad(m, 0.01, 1) * exp_env(m, decay)
        o = int(i * step * SR)
        x[o:o + m] += lp(s, 3000)
    return fade_tail(norm(reverb(x, 0.35, 0.6), level), 80)


def ui_click():
    dur = 0.06
    n = int(dur * SR)
    x = np.sin(2 * np.pi * 1800 * t_axis(dur)) * exp_env(n, 0.012)
    return fade_tail(norm(x, 0.5), 5)


# ── energy blade (3.1 sound pass: Ray asked for "slash, light saber", not "bonk") ──
def blade_tone(f_curve, n, buzz=0.35):
    """Humming energy blade: a low fundamental with a detuned twin, odd harmonics and a soft
    buzz, its pitch following f_curve (Hz per sample)."""
    ph = 2 * np.pi * np.cumsum(f_curve) / SR
    x = np.sin(ph) + 0.6 * np.sin(ph * 1.007) + 0.35 * np.sin(3 * ph) + 0.18 * np.sin(5 * ph)
    b = np.sign(np.sin(ph * 2.0)) * buzz                       # square-ish buzz an octave up
    x = x + lp(b, 1800)
    flutter = 1 + 0.12 * np.sin(2 * np.pi * 31 * np.arange(n) / SR) + 0.05 * noise(n).cumsum() / np.sqrt(n)
    return x * flutter


def blade_hum():
    """Seamless 2 s loop of the idle blade hum (pitch and volume are moved in game by blade speed)."""
    dur = 2.0; n = int(dur * SR)
    f = np.full(n, 92.5)                                       # integer cycles per loop: 185 cycles in 2 s
    ph = 2 * np.pi * np.cumsum(f) / SR
    x = np.sin(ph) + 0.5 * np.sin(ph * 2) * 0.4 + 0.3 * np.sin(3 * ph) + 0.15 * np.sin(5 * ph)
    x += 0.25 * np.sin(2 * np.pi * 93.0 * np.arange(n) / SR)  # 186 cycles: slow beating, still seamless
    x *= 1 + 0.08 * np.sin(2 * np.pi * 4.0 * np.arange(n) / SR)
    x = lp(np.tile(x, 2), 2500)[n:]                            # filter over two copies: loop stays seamless
    return norm(x, 0.6)


def blade_swing(dur, f_lo, f_hi, level, air=0.35):
    """A swing: the hum swells and bends up then down (as if passing the ear), with a little air."""
    n = int(dur * SR)
    k = np.linspace(0, 1, n)
    bend = np.sin(np.pi * np.clip(k / 0.85, 0, 1)) ** 1.3
    f = f_lo + (f_hi - f_lo) * bend
    amp = (np.sin(np.pi * np.clip(k / 0.9, 0, 1)) ** 1.6)
    x = blade_tone(f, n) * amp
    whoosh_ = sweep_filter(noise(n), 600, 5000, "low") * amp * air
    x = reverb(x + bp(whoosh_, 300, 6000), 0.15, 0.4)
    return fade_tail(norm(x, level), 20)


def crackle(n, density=0.004, lo=1800, hi=9000):
    """Sparse random spikes through a band-pass: an electric sizzle."""
    s = (rng.random(n) < density) * rng.standard_normal(n) * 2.5
    s += noise(n) * 0.4
    return lp(bp(s, lo, hi), 7000)


def blade_hit(dur, level, heavy=False):
    """Blade meets body: a hot sizzle with a pitch-dropping zap, no thump."""
    n = int(dur * SR)
    t = t_axis(dur)
    zap = blade_tone(np.linspace(240 if heavy else 320, 70, n) ** 1.0, n, buzz=0.6) * exp_env(n, 0.12 if heavy else 0.07)
    sizzle = crackle(n, 0.01 if heavy else 0.006) * exp_env(n, 0.25 if heavy else 0.12)
    flash = hp(noise(n), 3000) * exp_env(n, 0.01)
    x = 1.1 * zap + 0.6 * sizzle + 0.3 * flash
    if heavy:   # clash: bright metallic partials and a longer crackling tail
        ring = sum(np.sin(2 * np.pi * f * t) * a for f, a in ((523, 1), (1187, 0.6), (2290, 0.4)))
        x += 0.35 * ring * exp_env(n, 0.3) + 0.5 * crackle(n, 0.003, 800, 5000) * exp_env(n, 0.5)
    return fade_tail(norm(soft_clip(reverb(x, 0.22, 0.5), 1.3), level), 40)


def blade_windup(special):
    """Wind-up: the blade charges, its hum rising and trembling; the special adds a crackling surge."""
    dur = 0.5; n = int(dur * SR)
    k = np.linspace(0, 1, n)
    f = (70 if special else 95) + (90 if special else 70) * k ** 1.7
    trem = 1 + (0.35 if special else 0.15) * np.sin(2 * np.pi * (8 + 22 * k) * t_axis(dur))
    x = blade_tone(f, n, buzz=0.5 if special else 0.3) * trem * k ** 1.2
    if special:
        x += 0.4 * crackle(n, 0.004 + 0.01 * k.mean()) * k ** 2
    return fade_tail(norm(reverb(x, 0.15), 0.7 if special else 0.6), 15)


def dash_whoosh():
    """Dash: a quick airy rush with a faint blade trail."""
    n = int(0.28 * SR)
    k = np.linspace(0, 1, n)
    amp = np.sin(np.pi * k) ** 2
    air = bp(sweep_filter(noise(n), 1200, 7000, "low"), 400, 9000) * amp
    trail = blade_tone(np.linspace(150, 210, n), n, 0.2) * amp * 0.25
    return fade_tail(norm(air + trail, 0.5), 15)


# ── music ────────────────────────────────────────────────────────────────
BPM = 120
BEAT = 60 / BPM
BARS = 16
LOOP = BARS * 4 * BEAT
N = int(round(LOOP * SR))
# D minor: Dm | Bb | Gm | A, two bars each, played twice
CHORDS = [(146.83, 174.61, 220.00), (116.54, 146.83, 174.61), (98.00, 116.54, 146.83), (110.00, 138.59, 164.81)]
ROOTS = [73.42, 58.27, 49.00, 55.00]


def place(buf, x, at):
    i = int(round(at * SR)) % N
    end = i + len(x)
    if end <= N:
        buf[i:end] += x
    else:                      # wrap so the loop is seamless
        k = N - i
        buf[i:] += x[:k]
        buf[:end - N] += x[k:]


def loop_reverb(x, mix, decay):
    """Reverb on two copies, keep the second: the tail of the loop's end runs into its start."""
    return reverb(np.tile(x, 2), mix, decay)[N:]


def kick(level=1.0):
    d = 0.35; n = int(d * SR); t = t_axis(d)
    x = np.sin(2 * np.pi * np.cumsum(45 + 110 * np.exp(-t / 0.03)) / SR) * exp_env(n, 0.12)
    x += 0.3 * hp(noise(n), 2000) * exp_env(n, 0.004)
    return soft_clip(x, 1.5) * level


def snare(level=1.0):
    d = 0.25; n = int(d * SR); t = t_axis(d)
    x = bp(noise(n), 900, 7000) * exp_env(n, 0.06) + 0.5 * np.sin(2 * np.pi * 185 * t) * exp_env(n, 0.05)
    return x * level


def hat(level=1.0, open_=False):
    d = 0.2 if open_ else 0.05; n = int(d * SR)
    return hp(noise(n), 7000) * exp_env(n, 0.06 if open_ else 0.012) * level


def music_base():
    L = np.zeros(N); R = np.zeros(N)
    bar = 4 * BEAT
    for b in range(BARS):
        ci = (b // 2) % 4
        # pad: detuned saws, slow attack, low-passed
        m = int(2 * bar * SR) if b % 2 == 0 else 0
        if m:
            pad = np.zeros(m)
            for f in CHORDS[ci]:
                pad += saw(f * 0.5, m, 16) + saw(f * 0.5 * 1.004, m, 16)
            pad = lp(pad, 1100) * env_ad(m, 0.6, 0.6) * 0.12
            place(L, pad, b * bar); place(R, np.roll(pad, 300), b * bar)
        # bass: eighth notes on the root, accented on beats
        for e in range(8):
            d = BEAT / 2; k = int(d * SR)
            note = saw(ROOTS[ci], k, 20) * env_ad(k, 0.005, 1.5)
            note = lp(note, 500 + 300 * (e % 2 == 0)) * (0.30 if e % 2 == 0 else 0.2)
            place(L, note, b * bar + e * d); place(R, note, b * bar + e * d)
        # soft drums: kick on 1 and 3, snare on 4 of every second bar, hats on eighths
        for beat in (0, 2):
            k = kick(0.5); place(L, k, b * bar + beat * BEAT); place(R, k, b * bar + beat * BEAT)
        if b % 2 == 1:
            s = snare(0.25); place(L, s, b * bar + 3 * BEAT); place(R, s, b * bar + 3 * BEAT)
        for e in range(8):
            h = hat(0.06 if e % 2 else 0.1)
            place(L if e % 2 else R, h, b * bar + e * BEAT / 2)
    L = loop_reverb(L, 0.22, 0.55); R = loop_reverb(R, 0.22, 0.55)
    peak = max(np.max(np.abs(L)), np.max(np.abs(R)))
    return L / peak * 0.8, R / peak * 0.8


def music_intensity():
    L = np.zeros(N); R = np.zeros(N)
    bar = 4 * BEAT
    for b in range(BARS):
        ci = (b // 2) % 4
        # driving drums: four on the floor, snare on 2 and 4, sixteenth hats, toms on the last bar of 4
        for beat in range(4):
            k = kick(0.9); place(L, k, b * bar + beat * BEAT); place(R, k, b * bar + beat * BEAT)
        for beat in (1, 3):
            s = snare(0.6); place(L, s, b * bar + beat * BEAT); place(R, s, b * bar + beat * BEAT)
        for e in range(16):
            h = hat(0.12 if e % 4 == 2 else 0.07, open_=(e % 8 == 6))
            place(L if e % 2 else R, h, b * bar + e * BEAT / 4)
        if b % 4 == 3:
            for i, f in enumerate((180, 150, 120, 95)):
                d = 0.2; n = int(d * SR)
                tom = np.sin(2 * np.pi * np.cumsum(f * (1 + 0.6 * np.exp(-t_axis(d) / 0.03))) / SR) * exp_env(n, 0.08) * 0.5
                place(L, tom, b * bar + 3 * BEAT + i * BEAT / 4); place(R, tom, b * bar + 3 * BEAT + i * BEAT / 4)
        # arpeggio: sixteenth plucks over the chord, up two octaves, panned
        arp = [CHORDS[ci][0] * 2, CHORDS[ci][1] * 2, CHORDS[ci][2] * 2, CHORDS[ci][1] * 2]
        for e in range(16):
            d = BEAT / 4; k = int(d * SR)
            f = arp[e % 4] * (2 if e % 8 == 7 else 1)
            p = lp(square(f, k, 9), 2600) * exp_env(k, 0.05) * 0.16
            pan = 0.5 + 0.35 * np.sin(e * 0.8)
            place(L, p * (1 - pan) * 2, b * bar + e * d); place(R, p * pan * 2, b * bar + e * d)
    L = loop_reverb(L, 0.18, 0.5); R = loop_reverb(R, 0.18, 0.5)
    peak = max(np.max(np.abs(L)), np.max(np.abs(R)))
    return soft_clip(L / peak, 1.2) * 0.75, soft_clip(R / peak, 1.2) * 0.75


def main():
    write("boss_windup", blade_windup(False))
    write("boss_windup_special", blade_windup(True))
    write("boss_swing", blade_swing(0.38, 95, 165, 0.8))
    write("boss_dodge", whoosh(0.35, 250, 2000, 0.5, 0.45))
    write("hit_player", blade_hit(0.5, 0.8))
    write("hit_special", blade_hit(1.0, 0.95, heavy=True))
    write("player_swing", blade_swing(0.3, 120, 210, 0.65))
    write("hit_boss", blade_hit(0.4, 0.7))
    write("dash", dash_whoosh())
    write("blade_hum", blade_hum(), fade_in=False)
    write("phase_up", phase_up())
    write("win", sting([293.66, 369.99, 440.0, 587.33], 0.12, 1.4, 0.7))      # D major, rising
    write("lose", sting([440.0, 349.23, 293.66, 220.0], 0.18, 1.6, 0.8))      # falling D minor
    write("ui_click", ui_click())
    write("music_base", *music_base())
    write("music_intensity", *music_intensity())


if __name__ == "__main__":
    main()
