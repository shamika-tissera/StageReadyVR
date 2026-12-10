# Procedural placeholder sounds for Stage Ready (mono, 44.1 kHz, 16-bit).
import os, numpy as np
from scipy import signal
from scipy.io import wavfile

SR = 44100
OUT = "/mnt/user-data/outputs/StageReady/Assets/StageReady/Audio"
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(3)

def bp(x, lo, hi, order=2):
    sos = signal.butter(order, [lo, hi], btype="band", fs=SR, output="sos"); return signal.sosfilt(sos, x)
def lp(x, f, order=2):
    sos = signal.butter(order, f, btype="low", fs=SR, output="sos"); return signal.sosfilt(sos, x)
def hp(x, f, order=2):
    sos = signal.butter(order, f, btype="high", fs=SR, output="sos"); return signal.sosfilt(sos, x)

def reverb(x, t60=1.4, wet=0.35):
    n = int(SR * t60)
    ir = rng.standard_normal(n) * np.exp(-6.9 * np.arange(n) / n)
    ir = lp(ir, 5000); ir /= np.sqrt(np.sum(ir ** 2))
    y = signal.fftconvolve(x, ir)[: len(x)]
    return (1 - wet) * x + wet * y

def make_loop(x, fade=1.0):
    """Crossfade tail into head so the clip loops seamlessly."""
    f = int(SR * fade)
    head, tail = x[:f], x[-f:]
    w = np.linspace(0, 1, f)
    blended = tail * (1 - w) + head * w
    return np.concatenate([blended, x[f:-f]])

def norm(x, peak=0.8):
    return x / (np.max(np.abs(x)) + 1e-9) * peak

def write(name, x, peak=0.8):
    wavfile.write(os.path.join(OUT, name), SR, (norm(x, peak) * 32767).astype(np.int16))

VOWELS = [(730, 1090), (270, 2290), (530, 1840), (660, 1720), (300, 870), (570, 840), (440, 1020), (490, 1350)]

def voice(duration, f0, density=0.75):
    """One babbling talker: syllables of formant-filtered glottal pulses with pauses."""
    n = int(duration * SR); out = np.zeros(n); t = 0.0
    while t < duration:
        if rng.random() > density:
            t += rng.uniform(0.3, 1.2); continue
        syl = rng.uniform(0.09, 0.26); m = int(syl * SR); s = int(t * SR)
        if s + m >= n: break
        tt = np.arange(m) / SR
        f = f0 * (1 + 0.08 * np.sin(2 * np.pi * rng.uniform(2, 5) * tt) + rng.uniform(-0.1, 0.1))
        phase = 2 * np.pi * np.cumsum(f) / SR
        src = signal.sawtooth(phase) + 0.15 * rng.standard_normal(m)
        F1, F2 = VOWELS[rng.integers(len(VOWELS))]
        y = bp(src, F1 * 0.8, F1 * 1.2) + 0.6 * bp(src, F2 * 0.85, F2 * 1.15)
        y *= np.hanning(m) ** 0.8
        out[s:s + m] += y
        t += syl + rng.uniform(0.01, 0.08)
    return out

def babble(duration, voices, seed):
    global rng
    rng = np.random.default_rng(seed)
    x = np.zeros(int(duration * SR))
    for v in range(voices):
        f0 = rng.uniform(95, 140) if rng.random() < 0.5 else rng.uniform(170, 240)
        x += voice(duration, f0) * rng.uniform(0.3, 1.0)
    x = lp(x, 3200); x = hp(x, 120)
    return reverb(x, 1.6, 0.45)

# 1) Crowd murmur loop (~200 people in a hall)
m = babble(21, 36, 1)
write("crowd_murmur_loop.wav", make_loop(m, 1.0), 0.7)

# 2) Board room murmur loop (a few quiet voices, drier room)
b = babble(17, 5, 2)
b = lp(b, 2600)
write("boardroom_murmur_loop.wav", make_loop(b, 1.0), 0.6)

# 3) Crowd hush: murmur fades out, a couple of "shh"
rng = np.random.default_rng(4)
h = babble(4.5, 30, 5)
env = np.clip(1 - np.linspace(0, 1, len(h)) * 1.6, 0, 1) ** 1.5
h *= env
for start in [0.6, 1.1, 1.5]:
    s = int(start * SR); L = int(0.7 * SR)
    sh = hp(bp(rng.standard_normal(L), 2500, 7000), 2000) * np.hanning(L) * 0.5
    h[s:s + L] += sh
write("crowd_hush.wav", reverb(h, 1.4, 0.3), 0.7)

# 4) Applause: many clappers, rise, sustain, decay
rng = np.random.default_rng(6)
dur = 8.0; n = int(dur * SR); a = np.zeros(n)
clap_len = int(0.012 * SR)
clap = rng.standard_normal(clap_len) * np.exp(-np.arange(clap_len) / (0.003 * SR))
for p in range(70):
    rate = rng.uniform(3.5, 6.5); t = rng.uniform(0.0, 0.8)
    tone = rng.uniform(900, 2200)
    c = bp(clap, tone * 0.6, tone * 1.6)
    stop = rng.uniform(5.5, 7.8)
    while t < stop:
        s = int(t * SR)
        if s + clap_len < n: a[s:s + clap_len] += c * rng.uniform(0.5, 1.0)
        t += 1 / rate * rng.uniform(0.85, 1.15)
env = np.minimum(np.linspace(0, 1, n) / 0.12, 1.0)
a *= env
a = reverb(a, 1.8, 0.4)
fo = int(0.8 * SR); a[-fo:] *= np.linspace(1, 0, fo) ** 2
write("applause.wav", a, 0.8)

# 5) Cue chime: two soft bell tones
dur = 2.2; t = np.arange(int(dur * SR)) / SR; c = np.zeros_like(t)
for start, f in [(0.0, 1318.5), (0.32, 1046.5)]:
    tt = np.clip(t - start, 0, None); on = (t >= start)
    for k, (mult, amp, dec) in enumerate([(1, 1, 1.2), (2.76, 0.35, 0.6), (5.4, 0.12, 0.3)]):
        c += on * amp * np.sin(2 * np.pi * f * mult * tt) * np.exp(-tt / dec * 2.2)
c *= np.minimum(t / 0.004, 1)
write("cue_chime.wav", reverb(c, 1.0, 0.2), 0.6)

# 6) Air-conditioning hum loop
rng = np.random.default_rng(8)
n = int(11 * SR); w = rng.standard_normal(n)
brown = np.cumsum(w); brown -= signal.savgol_filter(brown, 4001, 1)
hum = lp(brown, 400) * 1.0 + lp(w, 1200) * 0.2
tt = np.arange(n) / SR
hum += 0.02 * np.sin(2 * np.pi * 120 * tt) + 0.01 * np.sin(2 * np.pi * 240 * tt)
hum = hp(hum, 40)
write("ac_hum_loop.wav", make_loop(hum, 1.0), 0.5)

# 7) Typing loop (laptop keys with pauses)
rng = np.random.default_rng(9)
dur = 12.0; n = int(dur * SR); ty = np.zeros(n); t = 0.2
kl = int(0.025 * SR)
while t < dur - 0.5:
    burst = rng.integers(4, 18)
    for k in range(burst):
        s = int(t * SR)
        click = rng.standard_normal(kl) * np.exp(-np.arange(kl) / (0.004 * SR))
        click = bp(click, rng.uniform(1800, 3000), rng.uniform(4500, 7000)) + 0.3 * bp(click, 300, 900)
        if s + kl < n: ty[s:s + kl] += click * rng.uniform(0.4, 1.0)
        t += rng.uniform(0.07, 0.19)
    t += rng.uniform(0.4, 1.8)
write("typing_loop.wav", make_loop(reverb(ty, 0.5, 0.15), 0.3), 0.6)

# 8) Drone rotor hum loop
n = int(4 * SR); tt = np.arange(n) / SR
d = np.zeros(n)
for f in [180, 187, 362, 371]:
    d += np.sin(2 * np.pi * f * tt + rng.uniform(0, 6)) * (1 / (1 + f / 400))
d += 0.25 * bp(rng.standard_normal(n), 300, 2500)
d *= 1 + 0.1 * np.sin(2 * np.pi * 7 * tt)
write("drone_hum_loop.wav", make_loop(d, 0.25), 0.5)
print(sorted(os.listdir(OUT)))
