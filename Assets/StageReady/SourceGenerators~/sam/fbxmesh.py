# Extract geometry (positions, polygon indices, UVs) and skin clusters from a binary FBX.
import numpy as np, sys
sys.path.insert(0, '/home/claude/tools')
from fbxparse import read_fbx, find

def load(path):
    nodes = read_fbx(path)
    top = {n['name']: n for n in nodes}
    objs = top['Objects']['children']
    conns = [c['props'] for c in top['Connections']['children']]
    byid = {o['props'][0]: o for o in objs}
    parent_of = {}
    children_of = {}
    for p in conns:
        if p[0] in ('OO', 'OP'):
            children_of.setdefault(p[2], []).append(p[1])
            parent_of.setdefault(p[1], []).append(p[2])
    geos = {}
    for o in objs:
        if o['name'] != 'Geometry': continue
        name = o['props'][1].split('\x00')[0]
        v = find(o, 'Vertices')[0]['props'][0].reshape(-1, 3)
        pvi = find(o, 'PolygonVertexIndex')[0]['props'][0]
        uvl = find(o, 'LayerElementUV')
        uv = uvidx = None
        if uvl:
            uv = find(uvl[0], 'UV')[0]['props'][0].reshape(-1, 2)
            ui = find(uvl[0], 'UVIndex')
            uvidx = ui[0]['props'][0] if ui else None
            mapping = find(uvl[0], 'MappingInformationType')[0]['props'][0]
        # triangulate polygons (fan), keep per-corner indices
        tris, corner_tris = [], []
        start = 0
        for i, idx in enumerate(pvi):
            if idx < 0:
                poly = list(range(start, i + 1))
                for k in range(1, len(poly) - 1):
                    corner_tris.append((poly[0], poly[k], poly[k + 1]))
                start = i + 1
        corner_tris = np.array(corner_tris)
        vidx = np.where(pvi < 0, ~pvi, pvi)
        g = {'name': name, 'id': o['props'][0], 'v': v, 'corner_tris': corner_tris, 'corner_v': vidx,
             'uv': uv, 'uvidx': uvidx}
        geos[name] = g
    # skin clusters: geometry <- skin deformer <- clusters ; cluster -> bone model
    clusters = {}
    for o in objs:
        if o['name'] == 'Deformer' and o['props'][2] == 'Cluster':
            idx = find(o, 'Indexes'); w = find(o, 'Weights')
            if not idx: continue
            bone = None
            for cid in children_of.get(o['props'][0], []):
                m = byid.get(cid)
                if m and m['name'] == 'Model': bone = m['props'][1].split('\x00')[0]
            # parent skin
            skin = parent_of.get(o['props'][0], [None])[0]
            geo = parent_of.get(skin, [None])[0] if skin else None
            gname = byid[geo]['props'][1].split('\x00')[0] if geo in byid else None
            clusters.setdefault(gname, []).append((bone, idx[0]['props'][0], w[0]['props'][0]))
    return geos, clusters

if __name__ == '__main__':
    geos, clusters = load(sys.argv[1])
    for n, g in geos.items():
        v = g['v']
        print(n, 'verts', len(v), 'min', v.min(0).round(3), 'max', v.max(0).round(3), 'uv', None if g['uv'] is None else (len(g['uv']), g['uv'].min(0).round(3), g['uv'].max(0).round(3)), 'uvidx', None if g['uvidx'] is None else len(g['uvidx']), 'corners', len(g['corner_v']))
    for gname, cl in clusters.items():
        print(gname, [c[0] for c in cl][:60])
