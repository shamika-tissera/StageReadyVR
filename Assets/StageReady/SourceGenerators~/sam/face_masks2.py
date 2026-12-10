import numpy as np, sys
sys.path.insert(0, '/home/claude/tools')
from fbxmesh import load
from PIL import Image, ImageDraw
geos, clusters = load('/home/claude/dl/sam/sam/sam.fbx')
body = geos['male_muscle_13290']; V = body['v']
wh = np.zeros(len(V)); wn = np.zeros(len(V))
for bone, idx, w in clusters['male_muscle_13290']:
    if bone == 'head': wh[idx] += w
    if bone == 'neck_01': wn[idx] += w
x, y, z = V[:,0], V[:,1], V[:,2]
ax = np.abs(x)
def ss(e0, e1, t):
    t = np.clip((t - e0) / (e1 - e0), 0, 1); return t*t*(3-2*t)
region = np.clip(wh + wn, 0, 1)
# full beard: below cheekbones, front of ears, down to upper neck
beard = ss(171.5, 169.0, y) * ss(156.0, 159.5, y) * ss(0.5, 3.0, z) * region
beard *= ss(7.9, 6.9, ax) * (1 - ss(166.5, 168.5, y) * ss(6.0, 7.0, ax))
nose = ss(2.8, 2.0, ax) * ss(168.4, 169.2, y) * ss(14.6, 15.6, z)
beard = np.clip(beard - nose * 1.5, 0, 1)
lips = ss(3.0, 2.2, ax) * ss(165.2, 165.9, y) * ss(168.2, 167.5, y) * ss(13.0, 14.0, z)
beard = np.clip(beard - lips * 1.2, 0, 1)
side = ss(3.0, 4.2, z) * ss(7.2, 5.8, z) * ss(174.0, 172.0, y) * ss(167.0, 169.0, y) * ss(5.8, 6.6, ax) * ss(7.8, 7.2, ax) * region
beard = np.maximum(beard, side)
must = ss(3.6, 2.6, ax) * ss(167.2, 167.9, y) * ss(169.3, 168.7, y) * ss(12.5, 14.0, z)
goatee = ss(3.4, 2.4, ax) * ss(159.8, 161.0, y) * ss(165.9, 165.3, y) * ss(9.0, 11.5, z)
goatee = np.maximum(goatee, must)
scalp = ss(176.5, 179.0, y) * np.clip(wh, 0, 1) * (1 - ss(10.0, 12.5, z) * ss(181.5, 179.5, y))
scalp = np.maximum(scalp, ss(174.0, 176.0, y) * ss(4.5, 2.0, z) * ss(5.0, 6.5, ax) * np.clip(wh, 0, 1))
masks = {'beard': beard, 'mustache': must, 'goatee': goatee, 'scalp': scalp}
# rasterize into UV space (2048)
S = 1024
uv = body['uv']; uvi = body['uvidx']; ct = body['corner_tris']; cv = body['corner_v']
out = {}
for name, m in masks.items():
    img = np.zeros((S, S), np.float32)
    # draw each triangle with average weight via PIL polygons, sorted by weight for simplicity
    im = Image.new('F', (S, S), 0.0); d = ImageDraw.Draw(im)
    tri_w = m[cv[ct]].mean(1)
    for t, w in zip(ct, tri_w):
        if w <= 0.01: continue
        p = uv[uvi[t]]
        d.polygon([(p[0,0]*S, (1-p[0,1])*S), (p[1,0]*S, (1-p[1,1])*S), (p[2,0]*S, (1-p[2,1])*S)], fill=float(w))
    a = np.array(im)
    out[name] = a
    np.save(f'/home/claude/tools/mask_{name}.npy', a)
# preview: overlay on skin texture
skin = Image.open('/home/claude/dl/sam/sam/textures/middleage_lightskinned_male_diffuse.png').convert('RGB').resize((S, S))
arr = np.array(skin).astype(float)
arr[..., 0] = arr[..., 0] * (1 - out['beard']) + 255 * out['beard']
arr[..., 2] = arr[..., 2] * (1 - out['goatee']) + 255 * out['goatee']
Image.fromarray(arr.clip(0,255).astype(np.uint8)).crop((560, 250, 1024, 950)).save('/home/claude/dl/view/mask_uv.png')
# front orthographic render of head vertices
sel = (y > 155) & (z > -3)
order = np.argsort(z[sel])
px = ((x[sel][order] + 12) * 20).astype(int); py = ((190 - y[sel][order]) * 20).astype(int)
cimg = np.full((700, 480, 3), 40, np.uint8)
col = np.stack([180 + 75*beard[sel][order], 160 - 100*beard[sel][order], 140 + 100*goatee[sel][order]], -1).clip(0,255).astype(np.uint8)
for X, Y, C in zip(px, py, col):
    if 0 <= X < 478 and 0 <= Y < 698: cimg[Y:Y+3, X:X+3] = C
Image.fromarray(cimg).save('/home/claude/dl/view/mask_front.png')
# side view
order = np.argsort(-x[sel])
pz = ((z[sel][order] + 14) * 20).astype(int); py = ((190 - y[sel][order]) * 20).astype(int)
simg = np.full((700, 700, 3), 40, np.uint8)
col = np.stack([180 + 75*beard[sel][order], 160 - 100*beard[sel][order], 140 + 100*goatee[sel][order]], -1).clip(0,255).astype(np.uint8)
for X, Y, C in zip(pz, py, col):
    if 0 <= X < 698 and 0 <= Y < 698: simg[Y:Y+3, X:X+3] = C
Image.fromarray(simg).save('/home/claude/dl/view/mask_side.png')
print({k: float(v.max()) for k, v in out.items()})
