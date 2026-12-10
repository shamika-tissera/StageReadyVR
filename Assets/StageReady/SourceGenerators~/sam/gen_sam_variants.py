# Stage Ready - builds 30 texture atlases + morph parameters from the MakeHuman "Sam" character.
# Each variant gets its own skin tone, beard style, hair/eyebrow/eye colour, shirt and jeans colour and shoes;
# Unity (SRSamCrowd.cs) adds face and body shape changes from the JSON written here.
import json, os, sys, colorsys
import numpy as np
from PIL import Image
from scipy import ndimage

SRC = sys.argv[1] if len(sys.argv) > 1 else '/home/claude/dl/sam/sam/textures'
MASKS = '/home/claude/tools'
OUT = sys.argv[2] if len(sys.argv) > 2 else '/mnt/user-data/outputs/StageReady/Assets/StageReady/Characters/Sam'
os.makedirs(os.path.join(OUT, 'Atlases'), exist_ok=True)
rng = np.random.default_rng(1234)
A = 1024  # atlas size

def load(name, size, mode='RGB'):
    im = Image.open(os.path.join(SRC, name)).convert(mode)
    return np.asarray(im.resize((size, size), Image.LANCZOS)).astype(np.float32) / 255.0

# ---------------------------------------------------------------- colour helpers
def srgb_to_lin(c): return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def lin_to_srgb(c): return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.power(np.clip(c, 0, None), 1 / 2.4) - 0.055)
M = np.array([[0.4124, 0.3576, 0.1805], [0.2126, 0.7152, 0.0722], [0.0193, 0.1192, 0.9505]])
WP = np.array([0.95047, 1.0, 1.08883])
def rgb_to_lab(rgb):
    xyz = srgb_to_lin(rgb) @ M.T / WP
    f = np.where(xyz > 0.008856, np.cbrt(xyz), 7.787 * xyz + 16 / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], -1)
def lab_to_rgb(lab):
    fy = (lab[..., 0] + 16) / 116; fx = fy + lab[..., 1] / 500; fz = fy - lab[..., 2] / 200
    f = np.stack([fx, fy, fz], -1)
    xyz = np.where(f ** 3 > 0.008856, f ** 3, (f - 16 / 116) / 7.787) * WP
    return np.clip(lin_to_srgb(xyz @ np.linalg.inv(M).T), 0, 1)
def hexc(h): return np.array([int(h[i:i + 2], 16) for i in (1, 3, 5)], np.float32) / 255

# ---------------------------------------------------------------- source textures
skin0 = load('middleage_lightskinned_male_diffuse.png', 1024)
cloth0 = load('male_casualsuit06_diffuse.png', 1024)
hair0 = load('short02_diffuse.png', 512, 'RGBA')
brow0 = load('eyebrow012.png', 256, 'RGBA')
eye0 = load('blue_eye.png', 256)
shoe0 = load('shoes05_diffuse.png', 256)
beard_m = {k: ndimage.gaussian_filter(np.load(f'{MASKS}/mask_{k}.npy'), 2.0) for k in ('beard', 'mustache', 'goatee')}
scalp_m = ndimage.gaussian_filter(np.load(f'{MASKS}/mask_scalp.npy'), 3.0) if os.path.exists(f'{MASKS}/mask_scalp.npy') else None

# remove the MakeHuman logos from the T-shirt (copy clean shirt from 150 px lower, at 2048 scale)
for (x0, x1, y0, y1) in [(380, 690, 245, 330), (870, 1430, 262, 405), (1495, 1550, 315, 365)]:
    x0, x1, y0, y1 = [v // 2 for v in (x0, x1, y0, y1)]
    patch = cloth0[y0 + 80:y1 + 80, x0:x1].copy()
    m = np.ones((y1 - y0, x1 - x0, 1), np.float32)
    m[:6] *= np.linspace(0, 1, 6)[:, None, None]; m[-6:] *= np.linspace(1, 0, 6)[:, None, None]
    m[:, :6] *= np.linspace(0, 1, 6)[None, :, None]; m[:, -6:] *= np.linspace(1, 0, 6)[None, :, None]
    cloth0[y0:y1, x0:x1] = cloth0[y0:y1, x0:x1] * (1 - m) + patch * m

H = cloth0.shape[0]
rows = np.arange(H)[:, None]
blue = (cloth0[..., 2] > cloth0[..., 0] + 0.09)
jeans_mask = ndimage.gaussian_filter(((rows >= int(0.43 * H)) & blue).astype(np.float32), 1.5)[..., None]
shirt_mask = ((rows < int(0.44 * H)) * np.ones((1, H)))[..., None].astype(np.float32)
shirt_lum = cloth0[:int(0.44 * H)].mean()
jeans_lum = cloth0[jeans_mask[..., 0] > 0.5].mean()

# ---------------------------------------------------------------- variant palettes
SKIN = [  # name, L scale, a shift, b shift
    ('fair', 1.04, -1.5, -2.5), ('light', 1.0, 0, 0), ('medium', 0.88, 1.5, 4.0),
    ('olive', 0.8, -0.5, 6.0), ('brown', 0.56, 4.0, 7.0), ('deep', 0.38, 3.5, 3.5)]
HAIR = {'black': '#151210', 'darkbrown': '#3a2618', 'brown': '#5e3f26', 'lightbrown': '#8a6440',
        'blonde': '#c9a86a', 'auburn': '#7a3a1c', 'grey': '#8d8a86', 'white': '#cfcbc5', 'salt': '#605a55'}
HAIR_BY_SKIN = {'fair': ['blonde', 'lightbrown', 'auburn', 'brown', 'grey', 'white'],
                'light': ['brown', 'darkbrown', 'blonde', 'black', 'grey', 'salt', 'auburn'],
                'medium': ['darkbrown', 'black', 'brown', 'salt', 'grey'],
                'olive': ['black', 'darkbrown', 'salt', 'grey', 'brown'],
                'brown': ['black', 'darkbrown', 'salt', 'grey'],
                'deep': ['black', 'black', 'salt', 'grey']}
EYES = {'blue': None, 'brown': 28, 'darkbrown': 20, 'green': 95, 'hazel': 45, 'grey': -1}
EYES_BY_SKIN = {'fair': ['blue', 'green', 'grey', 'hazel'], 'light': ['blue', 'brown', 'green', 'hazel', 'grey'],
                'medium': ['brown', 'hazel', 'darkbrown', 'green'], 'olive': ['brown', 'darkbrown', 'hazel'],
                'brown': ['darkbrown', 'brown'], 'deep': ['darkbrown', 'brown']}
SHIRTS_CASUAL = ['#f2f2ee', '#1c2a4a', '#7a1f2b', '#2f5233', '#c9952b', '#6a9cc9', '#4b4b50', '#5b3a6e', '#1f6b6e',
                 '#b8332e', '#6b6b3a', '#d98aa0', '#e6d5b8', '#2b2b2e', '#3f6fb0', '#8f5a3c']
SHIRTS_FORMAL = ['#1b2238', '#202024', '#3a3d44', '#f1f1ee', '#4a1e26', '#2c3b52', '#5a5e66', '#dfe6ee', '#26332a']
JEANS = {'blue': None, 'darkblue': '#1d2a48', 'black': '#1a1a1d', 'grey': '#55575c', 'khaki': '#9a8664',
         'charcoal': '#2d2e33', 'navy': '#20263a', 'brown': '#4a3526', 'olive': '#4d4f33'}
BEARDS = ['none', 'none', 'none', 'stubble', 'stubble', 'short', 'short', 'mustache', 'goatee', 'full']
SHOES = ['orig', 'orig', 'black', 'brown', 'grey']

def recolor_skin(img, tone):
    _, ls, da, db = tone
    lab = rgb_to_lab(img)
    lab[..., 0] = np.clip(lab[..., 0] * ls, 0, 100)
    lab[..., 1] += da; lab[..., 2] += db
    return lab_to_rgb(lab)

def recolor_to(img_rgb, target_hex, keep_detail=1.0, ref_lum=None):
    lum = img_rgb @ np.array([0.299, 0.587, 0.114])
    ref = ref_lum if ref_lum is not None else max(lum.mean(), 1e-3)
    t = hexc(target_hex)
    k = np.clip(1 + (lum / ref - 1) * keep_detail, 0, 3)[..., None]
    return np.clip(t * k, 0, 1)

def tint_hair(rgba, hex_col):
    out = rgba.copy()
    lum = rgba[..., :3] @ np.array([0.299, 0.587, 0.114])
    ref = np.median(lum[rgba[..., 3] > 0.5]) if (rgba[..., 3] > 0.5).any() else 0.3
    out[..., :3] = np.clip(hexc(hex_col) * (0.55 + 0.45 * lum[..., None] / ref) * (lum[..., None] / ref) ** 0.25, 0, 1)
    return out

def dilate_alpha_colors(rgba, iters=12):
    # spread colour into transparent texels so mipmaps don't fringe dark
    rgb, a = rgba[..., :3].copy(), rgba[..., 3]
    known = a > 0.05
    for _ in range(iters):
        blur = ndimage.uniform_filter(rgb * known[..., None], (5, 5, 1))
        w = ndimage.uniform_filter(known.astype(np.float32), 5)
        fill = (~known) & (w > 0.01)
        rgb[fill] = blur[fill] / w[fill][:, None]
        known = known | fill
    out = rgba.copy(); out[..., :3] = rgb
    return out

def iris_recolor(img, hue):
    if hue is None: return img
    hsv = np.array(Image.fromarray((img * 255).astype(np.uint8)).convert('HSV')).astype(np.float32) / 255
    sat_m = np.clip((hsv[..., 1] - 0.12) / 0.15, 0, 1)
    if hue < 0:  # grey eyes
        hsv[..., 1] *= 1 - 0.8 * sat_m
    else:
        hsv[..., 0] = hsv[..., 0] * (1 - sat_m) + (hue / 360.0) * sat_m
        hsv[..., 2] *= 1 - 0.35 * sat_m * (1 if hue < 60 else 0.3)
    rgb = Image.fromarray((np.clip(hsv, 0, 1) * 255).astype(np.uint8), 'HSV').convert('RGB')
    return np.asarray(rgb).astype(np.float32) / 255

def beard_layer(style, size):
    noise = ndimage.gaussian_filter(rng.random((size, size)), 0.6)
    strands = np.clip((noise - noise.mean()) * 4 + 0.6, 0, 1)
    b, m, g = beard_m['beard'], beard_m['mustache'], beard_m['goatee']
    if style == 'none': return np.zeros((size, size))
    if style == 'stubble': return np.clip(b * 0.42 * (0.55 + 0.45 * strands), 0, 1)
    if style == 'short': return np.clip(b * 0.78 * (0.6 + 0.4 * strands) + m * 0.15, 0, 1)
    if style == 'full': return np.clip(np.maximum(b, m) * 0.93 * (0.75 + 0.25 * strands), 0, 1)
    if style == 'mustache': return np.clip(m * 0.9 * (0.7 + 0.3 * strands) + b * 0.18 * strands, 0, 1)
    if style == 'goatee': return np.clip(g * 0.9 * (0.7 + 0.3 * strands) + b * 0.2 * strands, 0, 1)

def place(atlas, img, u0, v0, u1, v1, pad=4):
    x0, x1 = int(u0 * A), int(u1 * A); y0, y1 = int((1 - v1) * A), int((1 - v0) * A)
    w, h = x1 - x0 - 2 * pad, y1 - y0 - 2 * pad
    ch = img.shape[2]
    im = Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8), 'RGBA' if ch == 4 else 'RGB').resize((w, h), Image.LANCZOS)
    arr = np.asarray(im.convert('RGBA')).astype(np.float32) / 255
    arr = np.pad(arr, ((pad, pad), (pad, pad), (0, 0)), mode='edge')
    atlas[y0:y1, x0:x1] = arr

CELLS = {'skin': (0, 0.5, 0.5, 1), 'clothes': (0.5, 0.5, 1, 1), 'hair': (0, 0, 0.5, 0.5),
         'shoes': (0.5, 0.25, 0.75, 0.5), 'eyes': (0.75, 0.25, 1, 0.5), 'brows': (0.5, 0, 0.75, 0.25)}

variants = []
N = 30
tone_cycle = [SKIN[i % len(SKIN)] for i in range(N)]
rng.shuffle(tone_cycle)
for i in range(N):
    vid = f'V{i + 1:02d}'
    formal = i < 9          # V01-V09 dress for the board room
    tone = tone_cycle[i]
    older = rng.random() < (0.55 if formal else 0.3)
    hair_name = rng.choice(HAIR_BY_SKIN[tone[0]])
    if older and rng.random() < 0.6: hair_name = rng.choice(['grey', 'salt', 'white'])
    bald = rng.random() < (0.2 if older else 0.08)
    beard = rng.choice(BEARDS)
    if formal and beard == 'full': beard = 'short'
    eye_name = rng.choice(EYES_BY_SKIN[tone[0]])
    shirt = rng.choice(SHIRTS_FORMAL if formal else SHIRTS_CASUAL)
    jeans = rng.choice(['charcoal', 'navy', 'black', 'grey'] if formal else list(JEANS.keys()))
    shoes = 'black' if formal else rng.choice(SHOES)

    # --- skin with beard and scalp colour
    skin = recolor_skin(skin0, tone)
    hair_col = hexc(HAIR[hair_name])
    beard_col = hair_col * (0.75 if hair_name not in ('grey', 'white') else 0.95)
    a = beard_layer(beard, skin.shape[0])[..., None]
    skin = skin * (1 - a) + (skin * 0.35 + beard_col * 0.65) * a
    if scalp_m is not None:
        s = scalp_m[..., None] * (0.55 if bald else 0.85)
        skin = skin * (1 - s) + (skin * 0.4 + hair_col * 0.6) * s

    # --- clothes
    cloth = cloth0.copy()
    shirt_rgb = recolor_to(cloth0, shirt, 1.0, shirt_lum)
    cloth = cloth * (1 - shirt_mask) + shirt_rgb * shirt_mask
    if JEANS[jeans]:
        jr = recolor_to(cloth0, JEANS[jeans], 0.8, jeans_lum)
        cloth = cloth * (1 - jeans_mask) + jr * jeans_mask

    # --- hair, brows, eyes, shoes
    hair = dilate_alpha_colors(tint_hair(hair0, HAIR[hair_name]))
    brow_hex = HAIR[hair_name] if hair_name not in ('blonde',) else '#8a6a40'
    brows = dilate_alpha_colors(tint_hair(brow0, brow_hex))
    brows[..., 3] = np.clip(brows[..., 3] * 1.15, 0, 1)
    eyes = iris_recolor(eye0, EYES[eye_name])
    shoe = shoe0.copy()
    if shoes == 'black': shoe = np.clip(shoe * np.array([0.28, 0.28, 0.3]), 0, 1)
    elif shoes == 'brown': shoe = recolor_to(shoe0, '#5a3a22', 0.9)
    elif shoes == 'grey': shoe = recolor_to(shoe0, '#7a7c80', 0.9)

    atlas = np.zeros((A, A, 4), np.float32); atlas[..., 3] = 1
    place(atlas, skin, *CELLS['skin']); place(atlas, cloth, *CELLS['clothes'])
    place(atlas, hair, *CELLS['hair']); place(atlas, shoe, *CELLS['shoes'])
    place(atlas, eyes, *CELLS['eyes']); place(atlas, brows, *CELLS['brows'])
    Image.fromarray((atlas * 255).astype(np.uint8), 'RGBA').save(os.path.join(OUT, 'Atlases', f'Sam_{vid}.png'), optimize=True)

    r = lambda lo, hi: float(np.round(rng.uniform(lo, hi), 3))
    variants.append({
        'id': vid, 'atlas': f'Sam_{vid}', 'formal': bool(formal), 'bald': bool(bald),
        'skin': tone[0], 'hair': str(hair_name), 'beard': str(beard), 'eyes': str(eye_name),
        'shirt': str(shirt), 'jeans': str(jeans), 'shoes': str(shoes),
        # face / body shape (applied in Unity, see SRSamCrowd.ApplyMorph)
        'headScale': r(0.95, 1.05), 'faceWidth': r(0.92, 1.09), 'jawWidth': r(0.86, 1.15),
        'chin': r(-0.8, 1.0), 'noseLength': r(-0.6, 1.0), 'noseWidth': r(0.88, 1.22),
        'cheeks': r(-0.6, 1.0), 'brow': r(-0.6, 1.0), 'forehead': r(0.94, 1.07),
        'bodyWeight': r(0.0, 1.0) if not older else r(0.3, 1.0), 'shoulders': r(0.94, 1.08),
    })
json.dump({'variants': variants}, open(os.path.join(OUT, 'sam_variants.json'), 'w'), indent=1)
print('wrote', len(variants), 'variants')
for v in variants: print(v['id'], v['skin'], v['hair'], 'bald' if v['bald'] else '', v['beard'], v['eyes'], v['shirt'], v['jeans'])
