"""Cut the Icarus engine loops from the public-domain DVIDS F110 hush-house recording.

usage: python tools/engine_loops.py <recording audio, 48 kHz wav> <output folder>

The recording is DVIDS video 512154 (Audio/CREDITS.md). Decode its audio track first, for example
ffmpeg -i <video> -vn -c:a pcm_f32le f110.wav. Every clip is a fixed section of that track, filtered
with fixed filters, set by linear gain and written as mono 48 kHz PCM24. The loops are crossfaded at
their seam over 0.5 s at the offset where the seam correlates best.
"""
import sys
from pathlib import Path

import numpy as np
import soundfile as sf
from scipy.ndimage import median_filter, uniform_filter1d
from scipy.signal import butter, istft, resample_poly, sosfiltfilt, stft

SR = 48000
FADE_S = 0.5


def section(x, start_s, end_s):
    return x[int(start_s * SR):int(end_s * SR)].copy()


def band(x, lo=None, hi=None, order=4):
    if lo:
        x = sosfiltfilt(butter(order, lo, "highpass", fs=SR, output="sos"), x)
    if hi:
        x = sosfiltfilt(butter(order, hi, "lowpass", fs=SR, output="sos"), x)
    return x


def eq(x, curve):
    """Zero-phase EQ: the gain at each frequency is curve's (Hz, dB) points, interpolated over log frequency."""
    f = np.fft.rfftfreq(len(x), 1 / SR)
    hz, db = np.array(curve, dtype=float).T
    gain = 10 ** (np.interp(np.log10(np.maximum(f, 1.0)), np.log10(hz), db) / 20)
    return np.fft.irfft(np.fft.rfft(x) * gain, len(x))


def remove_tones(x, keep_db=0.0):
    """Clamp every spectral line standing above the broadband floor down to keep_db over that floor.

    The floor is the magnitude median over 300 Hz of frequency, averaged over 1 s of time, so the
    roar keeps its own grain and only the steady engine-order lines go.
    """
    f, _, Z = stft(x, SR, nperseg=4096, noverlap=3072)
    mag = np.abs(Z)
    bins = max(3, int(300 / (f[1] - f[0])) | 1)
    floor = median_filter(mag, size=(bins, 1), mode="nearest")
    floor = uniform_filter1d(floor, size=int(SR / 1024), axis=1, mode="nearest")
    limit = floor * 10 ** (keep_db / 20)
    scale = np.minimum(1.0, limit / np.maximum(mag, 1e-12))
    _, y = istft(Z * scale, SR, nperseg=4096, noverlap=3072)
    return y[:len(x)]


def steady(x, seconds=1.5):
    """Hold every frequency's level steady over seconds: each STFT bin is divided by its slow envelope
    and set to its mean, so lines that beat or swell over a loop hold still while the roar keeps its
    fast grain."""
    _, _, Z = stft(x, SR, nperseg=4096, noverlap=3072)
    mag = np.abs(Z)
    slow = uniform_filter1d(mag, size=max(1, int(seconds * SR / 1024)), axis=1, mode="nearest")
    scale = np.clip(mag.mean(axis=1, keepdims=True) / np.maximum(slow, 1e-12), 0.25, 4.0)
    _, y = istft(Z * scale, SR, nperseg=4096, noverlap=3072)
    return y[:len(x)]


def seamless(x, length_s):
    """A loop of about length_s: the tail past the loop point is crossfaded into the head.

    The loop point is searched within 60 ms for the best correlation of tail and head, so tonal
    lines meet in phase, and the crossfade is normalised by that correlation, so neither the lines
    nor the roar change level through it.
    """
    n, fade = int(length_s * SR), int(FADE_S * SR)
    head = x[:fade]
    best, loop_at = -2.0, n
    for k in range(n - int(0.06 * SR), n + int(0.06 * SR)):
        tail = x[k:k + fade]
        c = float(np.dot(head, tail) / (np.linalg.norm(head) * np.linalg.norm(tail) + 1e-12))
        if c > best:
            best, loop_at = c, k
    w = np.linspace(0, 1, fade)
    gain = np.sqrt(w ** 2 + (1 - w) ** 2 + 2 * best * w * (1 - w))
    y = x[:loop_at].copy()
    y[:fade] = (head * w + x[loop_at:loop_at + fade] * (1 - w)) / gain
    return y


def true_peak(x):
    return float(np.max(np.abs(resample_poly(x, 4, 1))))


def level(x, rms_db, peak_db=-1.0):
    """Linear gain to rms_db, lowered if the 4x oversampled peak would pass peak_db."""
    g = 10 ** (rms_db / 20) / np.sqrt(np.mean(x ** 2))
    g = min(g, 10 ** (peak_db / 20) / true_peak(x))
    return x * g


def envelope(n, attack_s, decay_s):
    t = np.arange(n) / SR
    return np.minimum(1.0, t / attack_s) * np.exp(-np.maximum(0.0, t - attack_s) / decay_s)


# The game plays the spool at pitch 1 + (rpm ratio - 0.3) / 0.7, from 1.04 at idle to 2 at full rpm
# (Turbojet.Animate). The spool is slowed so the recording's 1,793 Hz fan line plays at 1,220 Hz at
# full rpm, the owner's pitch, and 636 Hz at idle.
SPOOL_SLOW = (1793, 610)

# Exhaust curves: the recording's hush-house roar is flat to 12 kHz and thin below 250 Hz; heard from
# 40 m in the open a jet exhaust falls off above 3 kHz and carries its weight at 60 to 250 Hz.
ROAR = [(30, 14), (60, 22), (120, 20), (250, 11), (600, 4), (1500, 0), (3500, -8), (8000, -15), (16000, -20)]
REHEAT = [(30, 14), (60, 20), (120, 19), (250, 10), (600, 3), (1500, 0), (3500, -10), (8000, -20), (16000, -26)]
# The cockpit hears reheat through the airframe: no sub-bass, the combustion texture at 120 Hz to 1 kHz.
REHEAT_COCKPIT = [(30, -18), (60, -6), (120, 3), (250, 4), (600, 3), (1500, -6), (3000, -12), (6000, -18), (12000, -25)]


def clips(x):
    """Each clip, from its section of the recording: 71-80 s and 225-234 s hold the steadiest dry
    power (the fan line at 1,793 Hz moves under 0.7 dB), 285-303 s the steady reheat."""
    spool = resample_poly(steady(band(section(x, 71.5, 80.5), lo=450), 0.4), *SPOOL_SLOW)
    turbine = seamless(eq(spool, [(500, 0), (900, 2), (2500, 2), (5000, 0)]), 25.0)
    turbine_cockpit = seamless(eq(spool, [(100, 0), (600, 0), (1200, 0), (2500, -5), (6000, -13)]), 25.0)

    dry = steady(remove_tones(section(x, 225.0, 234.7)))
    # two low lines the tone removal leaves at 135 and 176 Hz still swell at idle, so they sit 3 dB lower
    dry = eq(dry, [(20, 0), (125, 0), (135, -3), (145, 0), (166, 0), (176, -3), (186, 0), (20000, 0)])
    exhaust_low = seamless(eq(band(dry, lo=25), [(40, 6), (80, 10), (160, 10), (400, 3), (1000, 0), (2500, -2), (8000, -9), (16000, -14)]), 9.0)

    exhaust_high = seamless(eq(section(x, 285.0, 291.6), ROAR), 6.0)

    reheat_hold = section(x, 292.0, 303.0)
    reheat = seamless(eq(reheat_hold, REHEAT), 10.4)
    reheat_cockpit = seamless(eq(reheat_hold, REHEAT_COCKPIT), 10.4)

    burst = section(x, 303.2, 304.0)
    n = len(burst)
    light = (band(burst, lo=60, hi=260, order=2) * 5.0 * envelope(n, 0.008, 0.14)
             + burst * envelope(n, 0.015, 0.3)
             + band(burst, lo=2000, order=2) * 0.3 * envelope(n, 0.003, 0.03))
    light *= np.minimum(1.0, (n - np.arange(n)) / (0.05 * SR))

    return {
        "engine_turbine_f110.wav": level(turbine, -12),
        "engine_turbine_cockpit_f110.wav": level(turbine_cockpit, -12),
        "engine_exhaust_low_f110.wav": level(exhaust_low, -12),
        "engine_exhaust_high_f110.wav": level(exhaust_high, -12),
        "engine_reheat_f110.wav": level(reheat, -10),
        "engine_reheat_cockpit_f110.wav": level(reheat_cockpit, -18),
        "engine_reheat_light_f110.wav": level(eq(light, REHEAT), -10),
    }


def main():
    source, out = Path(sys.argv[1]), Path(sys.argv[2])
    x, sr = sf.read(source, dtype="float64")
    if sr != SR:
        raise SystemExit(f"{source} is {sr} Hz; the sections are cut at {SR} Hz")
    x = x.mean(axis=1) if x.ndim > 1 else x
    out.mkdir(parents=True, exist_ok=True)
    for name, clip in clips(x).items():
        sf.write(out / name, clip.astype(np.float32), SR, subtype="PCM_24")
        rms = 20 * np.log10(np.sqrt(np.mean(clip ** 2)))
        print(f"{name}: {len(clip) / SR:.2f} s, RMS {rms:.1f} dBFS, true peak {20 * np.log10(true_peak(clip)):.1f} dBTP")


if __name__ == "__main__":
    main()
