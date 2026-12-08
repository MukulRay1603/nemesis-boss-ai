"""Shapes Woosh-generated sounds (Sony AI, text to audio) into Nemesis game sounds.

Woosh writes 5 s takes at 48 kHz. For each game sound this cuts the useful part to the game's timing
(telegraph 0.45 s, attack 0.30 s, dodge 0.50 s), adds short fades, low-passes it (the same soft rule
as tools/make_audio.py: nothing harsh above about 5 to 6 kHz), and matches its loudest 50 ms to the
synthesized version it replaces, so the in-game mix does not change. Some sounds are pitch-shifted
copies of another take, so the set sounds like one family.

    python tools/woosh_sfx.py [RAW_DIR]

RAW_DIR holds raw_<name>.wav from the generation run (default D:/AI-Tests/woosh-sfx-Nemesis/outputs).
The raw takes and the model are not in this repo: the Woosh weights are CC BY-NC 4.0 (non-commercial,
credit required). See docs/ASSETS.md.
"""
import os
import sys
import wave

import numpy as np
from scipy import signal

SR = 44100
OUT = os.path.join(os.path.dirname(__file__), "..", "Unity Project", "Assets", "Resources", "Audio")
RAW = sys.argv[1] if len(sys.argv) > 1 else r"D:/AI-Tests/woosh-sfx-Nemesis/outputs"

# The boss's wind-ups stay synthesized: the Woosh take sat around 170 Hz, too low for laptop and phone
# speakers, and the wind-up is the cue the player dodges on.
# game name: (raw take, start s, end s, fade-in s, fade-out s, pitch semitones, low-pass Hz)
PLAN = {
    "boss_swing":          ("boss_swing", 0.27, 0.72, 0.010, 0.12, 0, 6000),
    "player_swing":        ("boss_swing", 0.29, 0.66, 0.008, 0.10, 3, 6500),
    "hit_boss":            ("hit_boss", 0.24, 0.70, 0.003, 0.15, 0, 2800),
    "hit_player":          ("hit_boss", 0.24, 0.74, 0.003, 0.18, -3, 2500),
    "hit_special":         ("hit_special", 0.00, 1.10, 0.003, 0.25, 0, 3200),
    "dash":                ("dash", 0.95, 1.33, 0.015, 0.10, 0, 6000),
    "boss_dodge":          ("dash", 0.93, 1.38, 0.015, 0.12, -3, 5500),
}


def read(path):
    with wave.open(path, "rb") as w:
        sr, ch, n, sw = w.getframerate(), w.getnchannels(), w.getnframes(), w.getsampwidth()
        raw = w.readframes(n)
    if sw == 2:
        x = np.frombuffer(raw, np.int16).astype(np.float64) / 32768.0
    elif sw == 4:
        x = np.frombuffer(raw, np.int32).astype(np.float64) / 2147483648.0
    else:
        raise ValueError(f"{path}: {sw * 8}-bit not handled")
    if ch > 1:
        x = x.reshape(-1, ch).mean(axis=1)
    return sr, x


def read_any(path):
    """torchaudio may write 32-bit float wavs, which the wave module cannot read."""
    try:
        return read(path)
    except (wave.Error, ValueError):
        from scipy.io import wavfile
        sr, x = wavfile.read(path)
        x = x.astype(np.float64)
        if x.ndim > 1:
            x = x.mean(axis=1)
        return sr, x


def loudest_50ms(x, sr):
    n = int(0.05 * sr)
    if len(x) < n:
        return np.sqrt((x ** 2).mean())
    c = np.convolve(x ** 2, np.ones(n) / n, mode="valid")
    return np.sqrt(c.max())


def shape(name, take, a, b, fin, fout, semis, lp):
    sr, x = read_any(os.path.join(RAW, f"raw_{take}.wav"))
    x = signal.resample_poly(x, SR, sr) if sr != SR else x
    # Pitch shift by resampling: up = shorter, down = longer (cut window is taken before the shift).
    seg = x[int(a * SR):int(b * SR)].copy()
    if semis:
        r = 2 ** (semis / 12)
        seg = signal.resample(seg, int(round(len(seg) / r)))
    sos = signal.butter(4, lp, "low", fs=SR, output="sos")
    seg = signal.sosfiltfilt(sos, seg)
    sos = signal.butter(2, 40, "high", fs=SR, output="sos")      # no DC or rumble
    seg = signal.sosfiltfilt(sos, seg)
    k = int(fin * SR); seg[:k] *= np.linspace(0, 1, k) ** 2
    k = int(fout * SR); seg[-k:] *= np.linspace(1, 0, k) ** 2
    # Match the loudest 50 ms of the synthesized sound it replaces (read before overwriting).
    target_path = os.path.join(OUT, name + ".wav")
    ref = loudest_50ms(read(target_path)[1], SR) if os.path.exists(target_path) else 0.25
    seg *= ref / max(loudest_50ms(seg, SR), 1e-9)
    peak = np.abs(seg).max()
    if peak > 0.95:
        seg *= 0.95 / peak
    return seg


def write(name, x):
    data = (np.clip(x, -1, 1) * 32767).astype(np.int16)
    with wave.open(os.path.join(OUT, name + ".wav"), "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes(data.tobytes())


if __name__ == "__main__":
    shaped = {n: shape(n, *p) for n, p in PLAN.items()}     # all read first, then all written
    for n, x in shaped.items():
        write(n, x)
        X = np.abs(np.fft.rfft(x)); f = np.fft.rfftfreq(len(x), 1 / SR)
        print(f"{n:22s} {len(x) / SR:4.2f} s  peak {20 * np.log10(np.abs(x).max()):5.1f} dB  "
              f"centroid {int((X * f).sum() / X.sum()):5d} Hz")
