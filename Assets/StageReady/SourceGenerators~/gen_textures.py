# Generates all Stage Ready textures and slides (procedural, no external assets).
import os, math, random
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = "/mnt/user-data/outputs/StageReady/Assets/StageReady"
TEX = os.path.join(ROOT, "Textures")
SLD = os.path.join(ROOT, "Slides")
os.makedirs(TEX, exist_ok=True); os.makedirs(os.path.join(SLD, "Hall"), exist_ok=True); os.makedirs(os.path.join(SLD, "BoardRoom"), exist_ok=True)
rng = np.random.default_rng(7)
random.seed(7)

FONT_DIR = "/usr/share/fonts/opentype/inter/"
def font(size, weight="Bold"):
    return ImageFont.truetype(FONT_DIR + f"Inter-{weight}.otf", size)

def save(img, name, folder=TEX):
    img.save(os.path.join(folder, name), optimize=True)

def tileable_noise(size, scale, octaves=4, seed=0):
    """Tileable value noise via FFT-filtered random field."""
    r = np.random.default_rng(seed)
    out = np.zeros((size, size))
    amp = 1.0
    for o in range(octaves):
        n = r.standard_normal((size, size))
        f = np.fft.fft2(n)
        fy = np.fft.fftfreq(size)[:, None]; fx = np.fft.fftfreq(size)[None, :]
        rad = np.sqrt(fx ** 2 + fy ** 2)
        cutoff = (scale * (2 ** o)) / size
        f *= np.exp(-(rad / max(cutoff, 1e-6)) ** 2)
        layer = np.real(np.fft.ifft2(f))
        layer = (layer - layer.mean()) / (layer.std() + 1e-9)
        out += layer * amp
        amp *= 0.5
    out = (out - out.min()) / (out.max() - out.min())
    return out

def to_img(arr):
    return Image.fromarray(np.clip(arr * 255, 0, 255).astype(np.uint8))

def colorize(n, c0, c1):
    c0 = np.array(c0) / 255.0; c1 = np.array(c1) / 255.0
    return n[..., None] * (c1 - c0) + c0

# ---------- Stage wood floor: planks (1024 = 2.4 m) ----------
def wood_planks(size, planks, base, var, seed, grain=0.35, vertical=False):
    r = np.random.default_rng(seed)
    img = np.zeros((size, size, 3))
    pw = size // planks
    grainN = tileable_noise(size, 3, 3, seed + 1)
    yy, xx = np.mgrid[0:size, 0:size]
    for p in range(planks):
        x0 = p * pw
        # each plank column split into boards of random length (tileable: wrap around)
        offset = r.integers(0, size)
        cuts = sorted(r.choice(np.arange(size // 6, size), 2, replace=False))
        tint = np.array(base) / 255 * (1 + r.uniform(-var, var, 3) * 0.6 + r.uniform(-var, var))
        for c in range(3):
            img[:, x0:x0 + pw, c] = tint[c]
        # board seams
        for cy in [offset % size, (offset + cuts[0]) % size, (offset + cuts[1]) % size]:
            img[max(cy - 1, 0):cy + 1, x0:x0 + pw] *= 0.55
        img[:, x0:x0 + 2] *= 0.6  # plank gaps
    # grain: stretched noise along plank direction
    g = tileable_noise(size, 2, 4, seed + 3)
    stretch = np.array(Image.fromarray((g * 255).astype(np.uint8)).resize((size // 16, size)).resize((size, size), Image.BILINEAR)) / 255.0
    lines = 0.5 + 0.5 * np.sin((xx / size * planks * 9 + stretch * 6) * math.pi)
    img *= (1 - grain * 0.35 + grain * 0.35 * lines[..., None]) * (0.85 + 0.3 * grainN[..., None])
    img = np.clip(img, 0, 1)
    out = to_img(img)
    if not vertical:
        out = out.rotate(90)
    return out

save(wood_planks(1024, 16, (150, 98, 58), 0.12, 11), "T_WoodStage.png")
save(wood_planks(512, 6, (92, 56, 34), 0.08, 21, grain=0.6, vertical=True), "T_WoodPanel.png")
save(wood_planks(512, 4, (98, 62, 40), 0.05, 31, grain=0.7, vertical=False), "T_WoodTable.png")

# ---------- Plaster ----------
n = tileable_noise(512, 6, 5, 41)
save(to_img(colorize(n * 0.5 + 0.5, (196, 184, 166), (226, 216, 200))), "T_Plaster.png")

# ---------- Red carpet with diamond pattern (512 = 1.5 m) ----------
yy, xx = np.mgrid[0:512, 0:512] / 512.0
d = (np.abs(((xx * 8) % 1) - 0.5) + np.abs(((yy * 8) % 1) - 0.5))
pat = (d < 0.12).astype(float) * 0.35 + ((d > 0.45) & (d < 0.5)).astype(float) * 0.25
fib = tileable_noise(512, 60, 2, 51)
carpet = np.zeros((512, 512, 3))
carpet[..., 0] = 0.42 + 0.08 * fib + pat * 0.18
carpet[..., 1] = 0.05 + 0.03 * fib + pat * 0.08
carpet[..., 2] = 0.07 + 0.03 * fib + pat * 0.04
save(to_img(carpet), "T_Carpet.png")

# grey board room carpet
fib2 = tileable_noise(512, 80, 2, 52); stripe = 0.5 + 0.5 * np.sin(yy * 2 * math.pi * 24)
g = 0.30 + 0.05 * fib2 + 0.03 * stripe
save(to_img(np.stack([g * 0.95, g * 0.97, g * 1.05], -1)), "T_CarpetGrey.png")

# ---------- Acoustic ceiling (512 = 1.2 m, 2x2 tiles) ----------
c = np.full((512, 512), 0.16)
c += tileable_noise(512, 30, 2, 61) * 0.04
for i in range(2):
    c[i * 256:i * 256 + 4, :] = 0.07; c[:, i * 256:i * 256 + 4] = 0.07
dots = ((((xx * 32) % 1 - 0.5) ** 2 + ((yy * 32) % 1 - 0.5) ** 2) < 0.03)
c[dots] *= 0.6
save(to_img(np.stack([c, c, c * 1.08], -1)), "T_AcousticCeiling.png")

# white ceiling tile for board room (512 = 1.2 m)
w = np.full((512, 512), 0.86) + tileable_noise(512, 40, 2, 62) * 0.05
for i in range(2):
    w[i * 256:i * 256 + 3, :] = 0.62; w[:, i * 256:i * 256 + 3] = 0.62
save(to_img(np.stack([w, w, w * 0.98], -1)), "T_CeilingTile.png")

# ---------- Curtain velvet ----------
cn = tileable_noise(512, 8, 4, 71)
strip = 0.5 + 0.5 * np.sin(xx * 2 * math.pi * 6 + cn * 2)
v = 0.55 + 0.25 * strip + 0.2 * cn
save(to_img(np.stack([0.52 * v, 0.05 * v, 0.07 * v], -1)), "T_Curtain.png")

# ---------- Backstage floor (painted concrete, 2 m) ----------
bn = tileable_noise(512, 10, 5, 81)
bg = 0.20 + 0.08 * bn
save(to_img(np.stack([bg, bg, bg * 1.05], -1)), "T_BackstageFloor.png")

# ---------- Board room wall (light warm grey with subtle texture) ----------
wn = tileable_noise(512, 20, 4, 82)
wv = 0.72 + 0.05 * wn
save(to_img(np.stack([wv, wv * 0.98, wv * 0.95], -1)), "T_WallPaint.png")

# ---------- Building facades (512 = 16 m: 5 floors x 8 bays) + emission ----------
def facade(seed, base, glass, lit_prob, floors=5, bays=8, warm=(255, 214, 150)):
    r = random.Random(seed)
    img = Image.new("RGB", (512, 512), base)
    emit = Image.new("RGB", (512, 512), (0, 0, 0))
    d = ImageDraw.Draw(img); de = ImageDraw.Draw(emit)
    fh = 512 / floors; bw = 512 / bays
    for f in range(floors):
        for b in range(bays):
            x0 = b * bw + bw * 0.14; x1 = (b + 1) * bw - bw * 0.14
            y0 = f * fh + fh * 0.18; y1 = (f + 1) * fh - fh * 0.12
            lit = r.random() < lit_prob
            if lit:
                k = r.uniform(0.6, 1.0)
                col = tuple(int(c * k) for c in warm)
                d.rectangle([x0, y0, x1, y1], fill=col)
                de.rectangle([x0, y0, x1, y1], fill=tuple(int(c * 0.9) for c in col))
            else:
                k = r.uniform(0.8, 1.2)
                d.rectangle([x0, y0, x1, y1], fill=tuple(int(min(255, c * k)) for c in glass))
    return img, emit

for name, seed, base, glass, lp in [("A", 1, (88, 86, 92), (52, 66, 86), 0.28), ("B", 2, (120, 108, 96), (60, 70, 84), 0.22), ("C", 3, (60, 64, 74), (40, 56, 78), 0.35)]:
    a, e = facade(seed, base, glass, lp)
    save(a, f"T_Facade_{name}.png"); save(e, f"T_Facade_{name}_Emit.png")

# ---------- Speaker grille ----------
gr = Image.new("RGB", (256, 256), (22, 22, 24)); dg = ImageDraw.Draw(gr)
for y in range(0, 256, 8):
    for x in range(0, 256, 8):
        dg.ellipse([x + 2, y + 2, x + 6, y + 6], fill=(8, 8, 9))
save(gr, "T_Grille.png")

# ---------- Signs ----------
def sign(w, h, bg, fg, text, size, name, border=None):
    im = Image.new("RGB", (w, h), bg); d = ImageDraw.Draw(im)
    f = font(size)
    bb = d.textbbox((0, 0), text, font=f)
    d.text(((w - (bb[2] - bb[0])) / 2 - bb[0], (h - (bb[3] - bb[1])) / 2 - bb[1]), text, font=f, fill=fg)
    if border: d.rectangle([4, 4, w - 5, h - 5], outline=border, width=6)
    save(im, name)

sign(512, 192, (18, 150, 70), (240, 255, 240), "EXIT", 120, "T_ExitSign.png", border=(230, 255, 230))
sign(512, 128, (20, 20, 22), (255, 214, 80), "STAGE  >", 84, "T_StageSign.png", border=(255, 214, 80))
sign(512, 128, (28, 28, 30), (230, 230, 230), "QUIET PLEASE", 64, "T_QuietSign.png")

# Vertical banner (256x1024)
ban = Image.new("RGB", (256, 1024), (0, 0, 0))
arr = np.zeros((1024, 256, 3))
t = np.linspace(0, 1, 1024)[:, None]
arr[..., 0] = 0.08 + 0.55 * t; arr[..., 1] = 0.10 + 0.05 * t; arr[..., 2] = 0.35 - 0.1 * t
ban = to_img(arr)
txt = Image.new("RGBA", (860, 256), (0, 0, 0, 0)); dt = ImageDraw.Draw(txt)
f = font(92); bb = dt.textbbox((0, 0), "STAGE READY", font=f)
dt.text(((860 - (bb[2] - bb[0])) / 2 - bb[0], (256 - (bb[3] - bb[1])) / 2 - bb[1]), "STAGE READY", font=f, fill=(255, 255, 255, 255))
txt = txt.rotate(90, expand=True)
ban.paste(txt, (0, 20), txt)
db = ImageDraw.Draw(ban)
db.ellipse([88, 900, 168, 980], outline=(255, 200, 90), width=8)
db.rectangle([0, 0, 255, 16], fill=(255, 200, 90)); db.rectangle([0, 1007, 255, 1023], fill=(255, 200, 90))
save(ban, "T_Banner.png")

# Podium logo (512x512)
lg = Image.new("RGB", (512, 512), (24, 26, 34)); dl = ImageDraw.Draw(lg)
dl.ellipse([136, 70, 376, 310], outline=(255, 200, 90), width=14)
f = font(120); bb = dl.textbbox((0, 0), "SR", font=f)
dl.text((256 - (bb[2] - bb[0]) / 2 - bb[0], 190 - (bb[3] - bb[1]) / 2 - bb[1]), "SR", font=f, fill=(255, 255, 255))
for i, line in enumerate(["STAGE READY", "SPEAKER SUMMIT 2026"]):
    f2 = font(46 if i == 0 else 30, "Bold" if i == 0 else "Medium")
    bb = dl.textbbox((0, 0), line, font=f2)
    dl.text((256 - (bb[2] - bb[0]) / 2 - bb[0], 350 + i * 64), line, font=f2, fill=(230, 230, 235))
save(lg, "T_PodiumLogo.png")

# Board room wall logo (512x256)
bl = Image.new("RGB", (512, 256), (235, 233, 228)); dbl = ImageDraw.Draw(bl)
dbl.rectangle([40, 78, 140, 178], fill=(34, 64, 120)); dbl.rectangle([70, 108, 110, 148], fill=(235, 233, 228))
dbl.text((166, 84), "STAGE READY", font=font(44), fill=(34, 40, 52))
dbl.text((172, 146), "HOLDINGS", font=font(34, "Medium"), fill=(90, 98, 112))
save(bl, "T_BoardLogo.png")

# Cue cards (256x160)
notes = [["1. Open with the story", "   - the empty auditorium", "2. Why practice matters", "   - 3 rehearsals rule"],
         ["3. Show the data slide", "   - pause after the chart", "4. Audience question", "   - 'Who has frozen?'"],
         ["5. Three takeaways", "6. Thank everyone", "   - organisers + crew", "7. Invite questions"]]
for i, lines in enumerate(notes):
    cc = Image.new("RGB", (256, 160), (250, 248, 240)); dc = ImageDraw.Draw(cc)
    dc.line([0, 22, 256, 22], fill=(220, 90, 90), width=2)
    for y in range(40, 160, 24): dc.line([0, y, 256, y], fill=(150, 180, 220), width=1)
    dc.text((10, 3), f"CARD {i + 1}/3", font=font(14), fill=(160, 40, 40))
    for j, l in enumerate(lines): dc.text((10, 24 + j * 24), l, font=font(16, "Medium"), fill=(30, 40, 90))
    save(cc, f"T_CueCard_{i + 1}.png")

# Notepad (256x256) yellow legal
npd = Image.new("RGB", (256, 256), (250, 238, 150)); dn = ImageDraw.Draw(npd)
dn.rectangle([0, 0, 256, 26], fill=(120, 40, 40))
dn.line([36, 26, 36, 256], fill=(220, 120, 120), width=2)
for y in range(46, 256, 18): dn.line([0, y, 256, y], fill=(150, 170, 210), width=1)
for j, l in enumerate(["Q3 review", "- margins?", "- hiring plan", "ask re: budget"]):
    dn.text((44, 30 + j * 18), l, font=font(13, "Medium"), fill=(40, 40, 110))
save(npd, "T_Notepad.png")

# Laptop screen (512x320) dashboard
ls = Image.new("RGB", (512, 320), (18, 22, 32)); dls = ImageDraw.Draw(ls)
dls.rectangle([0, 0, 512, 28], fill=(30, 36, 52)); dls.text((12, 6), "Q3 Board Pack.pdf", font=font(15, "Medium"), fill=(200, 210, 230))
for i, hgt in enumerate([120, 160, 90, 200, 170, 220]):
    dls.rectangle([40 + i * 60, 290 - hgt, 80 + i * 60, 290], fill=(70 + i * 20, 140, 230))
dls.line([30, 290, 490, 290], fill=(120, 130, 150), width=2)
save(ls, "T_LaptopScreen.png")

# Tech desk / mixer screen (512x256)
mx = Image.new("RGB", (512, 256), (10, 12, 16)); dm = ImageDraw.Draw(mx)
for i in range(16):
    lvl = random.randint(40, 200)
    dm.rectangle([14 + i * 31, 236 - lvl, 34 + i * 31, 236], fill=(60, 200, 90) if lvl < 160 else (230, 200, 60))
dm.text((12, 8), "FOH  MAIN MIX", font=font(18), fill=(200, 200, 200))
save(mx, "T_MixerScreen.png")

# ---------- Slides (1024x576) ----------
def slide_bg(c0, c1):
    a = np.zeros((576, 1024, 3)); t = np.linspace(0, 1, 1024)[None, :, None]; s = np.linspace(0, 1, 576)[:, None, None]
    c0 = np.array(c0) / 255; c1 = np.array(c1) / 255
    a[:] = c0 + (c1 - c0) * (0.6 * t + 0.4 * s)
    return to_img(a)

def title(d, text, y=56, size=60, fill=(255, 255, 255)):
    d.text((72, y), text, font=font(size), fill=fill)

ACC = (255, 196, 80)
def hall_slides():
    out = []
    im = slide_bg((14, 18, 48), (90, 20, 70)); d = ImageDraw.Draw(im)
    d.text((72, 170), "Stage Ready", font=font(110), fill=(255, 255, 255))
    d.text((76, 310), "Speaking with confidence", font=font(46, "Medium"), fill=(230, 220, 255))
    d.rectangle([76, 390, 300, 398], fill=ACC)
    d.text((76, 430), "Keynote rehearsal  |  Main Hall", font=font(28, "Medium"), fill=(200, 200, 220))
    out.append(im)
    im = slide_bg((12, 30, 50), (20, 60, 90)); d = ImageDraw.Draw(im); title(d, "Today's talk")
    for i, b in enumerate(["Why we freeze on stage", "Three habits of calm speakers", "Practising in VR", "Your next rehearsal"]):
        d.ellipse([84, 182 + i * 86, 108, 206 + i * 86], fill=ACC)
        d.text((134, 172 + i * 86), b, font=font(40, "Medium"), fill=(240, 245, 255))
    out.append(im)
    im = slide_bg((18, 18, 26), (36, 36, 54)); d = ImageDraw.Draw(im); title(d, "Confidence after each rehearsal")
    vals = [32, 48, 61, 72, 84]
    for i, v in enumerate(vals):
        x = 140 + i * 160; h = v * 3.6
        d.rectangle([x, 500 - h, x + 96, 500], fill=(80 + i * 30, 150 + i * 15, 255))
        d.text((x + 18, 500 - h - 46), f"{v}%", font=font(32), fill=(255, 255, 255))
        d.text((x + 6, 512), f"Run {i + 1}", font=font(26, "Medium"), fill=(190, 190, 210))
    d.line([110, 500, 940, 500], fill=(150, 150, 170), width=3)
    out.append(im)
    im = slide_bg((60, 16, 30), (20, 10, 40)); d = ImageDraw.Draw(im)
    d.text((72, 120), "“", font=font(200), fill=ACC)
    d.text((140, 220), "Speak to one person", font=font(70), fill=(255, 255, 255))
    d.text((140, 310), "at a time.", font=font(70), fill=(255, 255, 255))
    d.text((144, 430), "- a nervous speaker, after practice", font=font(30, "Medium"), fill=(220, 200, 220))
    out.append(im)
    im = slide_bg((10, 40, 40), (16, 70, 60)); d = ImageDraw.Draw(im); title(d, "Three takeaways")
    for i, (h, s) in enumerate([("Breathe", "Pause before\nyou begin"), ("Look up", "Find friendly\nfaces"), ("Slow down", "Silence is\nnot failure")]):
        x = 80 + i * 300
        d.rounded_rectangle([x, 170, x + 260, 480], radius=24, fill=(255, 255, 255))
        d.ellipse([x + 90, 196, x + 170, 276], fill=ACC)
        d.text((x + 120, 206), str(i + 1), font=font(48), fill=(30, 30, 30))
        d.text((x + 28, 300), h, font=font(42), fill=(20, 50, 50))
        d.multiline_text((x + 28, 362), s, font=font(28, "Medium"), fill=(70, 90, 90), spacing=8)
    out.append(im)
    im = slide_bg((14, 18, 48), (60, 30, 90)); d = ImageDraw.Draw(im)
    d.text((72, 190), "Thank you", font=font(120), fill=(255, 255, 255))
    d.text((78, 350), "Questions?", font=font(60, "Medium"), fill=ACC)
    out.append(im)
    return out

def board_slides():
    out = []
    im = slide_bg((240, 242, 246), (214, 222, 236)); d = ImageDraw.Draw(im)
    d.rectangle([0, 0, 24, 576], fill=(34, 64, 120))
    d.text((80, 190), "Q3 Strategy Review", font=font(80), fill=(24, 34, 60))
    d.text((84, 300), "Board of Directors  |  Confidential", font=font(34, "Medium"), fill=(80, 90, 120))
    out.append(im)
    im = slide_bg((246, 246, 248), (230, 234, 242)); d = ImageDraw.Draw(im)
    d.text((72, 50), "Revenue by region ($M)", font=font(56), fill=(24, 34, 60))
    for i, (r, v) in enumerate([("North", 42), ("South", 31), ("East", 55), ("West", 38)]):
        y = 170 + i * 92; w = v * 11
        d.rectangle([260, y, 260 + w, y + 58], fill=(34, 64, 120) if i != 2 else (230, 140, 40))
        d.text((80, y + 8), r, font=font(36, "Medium"), fill=(40, 50, 70))
        d.text((276 + w, y + 8), str(v), font=font(36), fill=(40, 50, 70))
    out.append(im)
    im = slide_bg((246, 246, 248), (230, 234, 242)); d = ImageDraw.Draw(im)
    d.text((72, 50), "Roadmap 2027", font=font(56), fill=(24, 34, 60))
    d.line([100, 330, 940, 330], fill=(34, 64, 120), width=6)
    for i, (q, t) in enumerate([("Q1", "Launch VR\ncoaching"), ("Q2", "Enterprise\npilots"), ("Q3", "Board room\npack"), ("Q4", "Global\nrollout")]):
        x = 140 + i * 230
        d.ellipse([x - 22, 308, x + 22, 352], fill=(230, 140, 40))
        d.text((x - 26, 230), q, font=font(44), fill=(34, 64, 120))
        d.multiline_text((x - 70, 380), t, font=font(30, "Medium"), fill=(50, 60, 80), spacing=6)
    out.append(im)
    im = slide_bg((24, 40, 76), (34, 64, 120)); d = ImageDraw.Draw(im)
    d.text((72, 60), "Our asks of the Board", font=font(60), fill=(255, 255, 255))
    for i, b in enumerate(["Approve the 2027 budget", "Two new regional hires", "Quarterly VR rehearsal reviews"]):
        d.text((90, 200 + i * 100), f"{i + 1}.  {b}", font=font(42, "Medium"), fill=(235, 240, 255))
    out.append(im)
    return out

for i, im in enumerate(hall_slides()):
    im.save(os.path.join(SLD, "Hall", f"Slide_Hall_{i + 1:02d}.png"), optimize=True)
for i, im in enumerate(board_slides()):
    im.save(os.path.join(SLD, "BoardRoom", f"Slide_Board_{i + 1:02d}.png"), optimize=True)
print("done")
