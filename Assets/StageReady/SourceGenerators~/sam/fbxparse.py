# Minimal binary FBX reader (structure only) - pure Python.
import struct, zlib, sys
def read_fbx(path):
    data = open(path,'rb').read()
    assert data[:20] == b'Kaydara FBX Binary  ', 'not binary FBX'
    ver = struct.unpack('<I', data[23:27])[0]
    big = ver >= 7500
    pos = 27
    def read_prop(p):
        t = chr(data[p]); p += 1
        if t == 'Y': return struct.unpack('<h', data[p:p+2])[0], p+2
        if t == 'C': return bool(data[p]), p+1
        if t == 'I': return struct.unpack('<i', data[p:p+4])[0], p+4
        if t == 'F': return struct.unpack('<f', data[p:p+4])[0], p+4
        if t == 'D': return struct.unpack('<d', data[p:p+8])[0], p+8
        if t == 'L': return struct.unpack('<q', data[p:p+8])[0], p+8
        if t in 'SR':
            n = struct.unpack('<I', data[p:p+4])[0]; p += 4
            v = data[p:p+n]; p += n
            return (v.decode('utf-8','replace') if t=='S' else v), p
        if t in 'fdlibc':
            n, enc, clen = struct.unpack('<III', data[p:p+12]); p += 12
            raw = data[p:p+clen]; p += clen
            if enc == 1: raw = zlib.decompress(raw)
            fmt = {'f':'f','d':'d','l':'q','i':'i','b':'?','c':'B'}[t]
            import array
            import numpy as np
            dt = {'f':np.float32,'d':np.float64,'l':np.int64,'i':np.int32,'b':np.bool_,'c':np.uint8}[t]
            return np.frombuffer(raw, dtype=dt, count=n).copy(), p
        raise ValueError('bad prop type %r at %d' % (t, p-1))
    def read_node(p):
        if big:
            end, nprops, plen = struct.unpack('<QQQ', data[p:p+24]); p += 24
        else:
            end, nprops, plen = struct.unpack('<III', data[p:p+12]); p += 12
        nlen = data[p]; p += 1
        name = data[p:p+nlen].decode(); p += nlen
        if end == 0: return None, p
        props = []
        for _ in range(nprops):
            v, p = read_prop(p); props.append(v)
        children = []
        sentinel = 25 if big else 13
        while p < end - sentinel or (p < end and data[p:p+sentinel] != b'\0'*sentinel):
            c, p = read_node(p)
            if c is None: break
            children.append(c)
        return {'name': name, 'props': props, 'children': children}, end
    nodes = []
    while pos < len(data):
        n, pos = read_node(pos)
        if n is None: break
        nodes.append(n)
    return nodes
def find(n, name):
    return [c for c in n['children'] if c['name'] == name]
if __name__ == '__main__':
    nodes = read_fbx(sys.argv[1])
    top = {n['name']: n for n in nodes}
    objs = top['Objects']
    for c in objs['children']:
        if c['name'] == 'Geometry':
            v = find(c, 'Vertices'); pv = find(c, 'PolygonVertexIndex')
            nv = len(v[0]['props'][0])//3 if v else 0
            idx = pv[0]['props'][0] if pv else []
            polys = int((idx < 0).sum()) if len(idx) else 0
            tris = int(len(idx) - 2*polys) if len(idx) else 0
            print('Geometry', c['props'][1], c['props'][2], 'verts', nv, 'polys', polys, 'tris~', tris)
    kinds = {}
    for c in objs['children']:
        k = c['name'] + ':' + (c['props'][2] if len(c['props'])>2 else '')
        kinds[k] = kinds.get(k, 0) + 1
    print(kinds)
    for c in objs['children']:
        if c['name']=='Model' and c['props'][2] in ('LimbNode','Null','Root'):
            print('bone', c['props'][1].split('\x00')[0], end='; ')
    print()
