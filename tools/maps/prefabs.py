"""Read gimmick prefab bundles (extracted from assets.cpk by extract_prefabs.py) with UnityPy:
hierarchy, colliders, attached game scripts and their serialized gimmickParam defaults, and the pose
at the end of every animation clip (the game shows a gimmick's state by playing its on/off clip to the
last frame, BaseGimmickObject.PlayGimmickAnimation).

Clips are Mecanim (non-legacy) clips: m_MuscleClip streamed/dense/constant curves bound through
m_ClipBindingConstant.genericBindings (path = CRC32 of the transform path below the Animator).

usage: python -I prefabs.py <prefab_dir> <out.json>
"""
import json
import math
import os
import struct
import sys
import zlib

import numpy as np
import UnityPy

COLLIDERS = {'BoxCollider', 'SphereCollider', 'CapsuleCollider', 'MeshCollider'}
LAYERS = {0: 'Default', 8: 'Player', 18: 'Enemy', 19: 'NPC', 20: 'Object', 21: 'HitCollision', 22: 'HitGround', 23: 'HitWall'}
ATTR_CURVES = {1: 3, 2: 4, 3: 3, 4: 3}  # Transform position, rotation (quat), scale, euler


def quat_matrix(x, y, z, w):
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def euler_matrix(ex, ey, ez):
    """Unity eulerAngles (degrees): applied Z, then X, then Y."""
    x, y, z = (math.radians(a) for a in (ex, ey, ez))
    rx = np.array([[1, 0, 0], [0, math.cos(x), -math.sin(x)], [0, math.sin(x), math.cos(x)]])
    ry = np.array([[math.cos(y), 0, math.sin(y)], [0, 1, 0], [-math.sin(y), 0, math.cos(y)]])
    rz = np.array([[math.cos(z), -math.sin(z), 0], [math.sin(z), math.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


def trs(p, rmat, s):
    m = np.eye(4)
    m[:3, :3] = rmat @ np.diag(s)
    m[:3, 3] = p
    return m


def decode_streamed(words, stop):
    """Value of each streamed curve at time `stop` (last key at or before it, cubic Hermite coefficients)."""
    b = struct.pack('<%dI' % len(words), *words)
    i = 0
    last = {}
    while i + 8 <= len(b):
        t, n = struct.unpack_from('<fI', b, i)
        i += 8
        for _ in range(n):
            idx, c0, c1, c2, c3 = struct.unpack_from('<I4f', b, i)
            i += 20
            if t <= stop + 1e-6:
                last[idx] = (t, c0, c1, c2, c3)
    out = {}
    for idx, (t, a, bb, c, d) in last.items():
        dt = max(0.0, stop - t) if t > -1e30 else 0.0
        out[idx] = ((a * dt + bb) * dt + c) * dt + d
    return out


def clip_end_values(clip):
    mc = clip['m_MuscleClip']
    c = mc['m_Clip']
    c = c.get('data', c)
    stop = mc['m_StopTime']
    vals = {}
    words = c['m_StreamedClip']['data']
    nstream = 0
    if words:
        sv = decode_streamed(words, stop)
        vals.update(sv)
        nstream = (max(sv) + 1) if sv else 0
    dense = c['m_DenseClip']
    dc = dense['m_CurveCount']
    if dc:
        arr = dense['m_SampleArray']
        lastrow = arr[-dc:]
        for k in range(dc):
            vals[nstream + k] = lastrow[k]
    const = c['m_ConstantClip']['data']
    for k, v in enumerate(const):
        vals[nstream + dc + k] = v
    return vals, stop


def mesh_world_tris(mesh_obj):
    try:
        objtxt = mesh_obj.read().export()
    except Exception:
        return None, None
    V, F = [], []
    for line in objtxt.splitlines():
        if line.startswith('v '):
            V.append([float(a) for a in line.split()[1:4]])
        elif line.startswith('f '):
            F.append([int(t.split('/')[0]) - 1 for t in line.split()[1:4]])
    if not V:
        return None, None
    V = np.array(V)
    V[:, 0] *= -1  # UnityPy's OBJ export mirrors x
    return V, np.array(F, dtype=int)


def analyse(path):
    env = UnityPy.load(path)
    objs = {}
    for o in env.objects:
        objs[o.path_id] = o
    tt = {}

    def get(pid):
        if pid not in tt:
            tt[pid] = objs[pid].read_typetree()
        return tt[pid]

    gos, trs_ = {}, {}
    for pid, o in objs.items():
        if o.type.name == 'GameObject':
            gos[pid] = get(pid)
        elif o.type.name == 'Transform':
            trs_[pid] = get(pid)
    tr_of_go = {t['m_GameObject']['m_PathID']: pid for pid, t in trs_.items()}
    roots = [pid for pid, t in trs_.items() if t['m_Father']['m_PathID'] == 0]

    def go_name(tpid):
        return gos[trs_[tpid]['m_GameObject']['m_PathID']]['m_Name']

    def full_path(tpid):
        names = []
        while tpid:
            names.append(go_name(tpid))
            tpid = trs_[tpid]['m_Father']['m_PathID']
        return '/'.join(reversed(names))

    # components
    comps = {}
    scripts = []
    animator_tr = None
    controller = None
    for gpid, g in gos.items():
        for entry in g['m_Component']:
            ref = entry[1] if isinstance(entry, (tuple, list)) else entry['component']
            cpid = ref['m_PathID']
            if cpid not in objs:
                continue
            tname = objs[cpid].type.name
            comps.setdefault(gpid, []).append((tname, cpid))
            if tname == 'Animator':
                animator_tr = tr_of_go.get(gpid)
                controller = get(cpid)['m_Controller']['m_PathID']
            if tname == 'MonoBehaviour':
                d = get(cpid)
                sp = d['m_Script']['m_PathID']
                sname = get(sp)['m_ClassName'] if sp in objs else '?'
                entry_ = {'class': sname, 'on': g['m_Name'], 'enabled': bool(d.get('m_Enabled', 1))}
                gp = d.get('gimmickParam') or d.get('param')
                if isinstance(gp, dict):
                    entry_['defaults'] = {k: gp[k] for k in ('enableConditions', 'reactionRange', 'reactionAngle', 'reactionNumType',
                                                              'noActionTime', 'enableWait', 'initState') if k in gp}
                for k in ('addAngle', 'time'):
                    if k in d:
                        entry_[k] = d[k]
                scripts.append(entry_)

    # local TRS per transform (base pose)
    def local(tpid, override=None):
        t = trs_[tpid]
        p = [t['m_LocalPosition'][a] for a in 'xyz']
        q = [t['m_LocalRotation'][a] for a in 'xyzw']
        s = [t['m_LocalScale'][a] for a in 'xyz']
        if override and tpid in override:
            o = override[tpid]
            p = o.get('p', p)
            q = o.get('q', q)
            s = o.get('s', s)
            if 'e' in o:
                return trs(p, euler_matrix(*o['e']), s)
        return trs(p, quat_matrix(*q), s)

    def to_root(tpid, override=None):
        """Matrix from this transform's space to the prefab root's space (root's own TRS excluded:
        the game overwrites root position/rotation from the placement)."""
        m = np.eye(4)
        while trs_[tpid]['m_Father']['m_PathID'] != 0:
            m = local(tpid, override) @ m
            tpid = trs_[tpid]['m_Father']['m_PathID']
        return m

    root = roots[0] if roots else None
    root_scale = [trs_[root]['m_LocalScale'][a] for a in 'xyz'] if root else [1, 1, 1]

    # path hashes below the animator
    hash_to_tr = {}
    if animator_tr:
        def walk(tpid, prefix):
            for ch in trs_[tpid]['m_Children']:
                c = ch['m_PathID']
                pth = (prefix + '/' if prefix else '') + go_name(c)
                hash_to_tr[zlib.crc32(pth.encode()) & 0xffffffff] = c
                walk(c, pth)
        hash_to_tr[0] = animator_tr
        walk(animator_tr, '')

    # colliders
    colliders = []
    for gpid, lst in comps.items():
        for tname, cpid in lst:
            if tname not in COLLIDERS:
                continue
            d = get(cpid)
            tpid = tr_of_go[gpid]
            c = {'type': tname.replace('Collider', '').lower(), 'go': gos[gpid]['m_Name'], 'path': full_path(tpid), '_tr': tpid,
                 'layer': gos[gpid]['m_Layer'], 'layerName': LAYERS.get(gos[gpid]['m_Layer'], str(gos[gpid]['m_Layer'])),
                 'isTrigger': bool(d['m_IsTrigger']), 'enabled': bool(d['m_Enabled'])}
            # active in hierarchy
            act, t = True, tpid
            while t:
                if not gos[trs_[t]['m_GameObject']['m_PathID']]['m_IsActive']:
                    act = False
                t = trs_[t]['m_Father']['m_PathID']
            c['active'] = act
            if tname == 'BoxCollider':
                c['center'] = [d['m_Center'][a] for a in 'xyz']
                c['size'] = [d['m_Size'][a] for a in 'xyz']
            elif tname == 'SphereCollider':
                c['center'] = [d['m_Center'][a] for a in 'xyz']
                c['radius'] = d['m_Radius']
            elif tname == 'CapsuleCollider':
                c['center'] = [d['m_Center'][a] for a in 'xyz']
                c['radius'] = d['m_Radius']
                c['height'] = d['m_Height']
                c['direction'] = d['m_Direction']
            else:
                mp = d['m_Mesh']['m_PathID']
                c['convex'] = bool(d.get('m_Convex'))
                if mp in objs:
                    V, F = mesh_world_tris(objs[mp])
                    c['mesh'] = get(mp)['m_Name']
                    if V is not None:
                        c['_V'], c['_F'] = V, F
            colliders.append(c)

    # clips
    clips = {}
    if controller and controller in objs:
        ac = get(controller)
        for cref in ac['m_AnimationClips']:
            cp = cref['m_PathID']
            if cp not in objs:
                continue
            clip = get(cp)
            try:
                vals, stop = clip_end_values(clip)
            except Exception as e:  # keep going; note it
                clips[clip['m_Name']] = {'error': str(e)}
                continue
            override, others = {}, []
            k = 0
            for bnd in clip['m_ClipBindingConstant']['genericBindings']:
                attr, cls = bnd['attribute'], bnd['classID']
                n = ATTR_CURVES.get(attr, 1) if cls == 4 else 1
                v = [vals.get(k + j) for j in range(n)]
                k += n
                tp = hash_to_tr.get(bnd['path'])
                if cls == 4 and tp is not None and None not in v:
                    o = override.setdefault(tp, {})
                    o[{1: 'p', 2: 'q', 3: 's', 4: 'e'}[attr]] = v
                elif cls != 4:
                    others.append({'path': full_path(tp) if tp else bnd['path'], 'classID': cls, 'attribute': attr, 'end': v[0]})
            clips[clip['m_Name']] = {'length': stop, '_override': override, 'nonTransformCurves': others,
                                     'moves': sorted({full_path(t) for t in override})}
    return {'scripts': scripts, 'rootScale': root_scale, 'colliders': colliders, 'clips': clips, '_to_root': to_root}


def collider_shape(c, M):
    """World-ish description of one collider under matrix M (collider transform -> target space)."""
    out = {k: c[k] for k in ('type', 'go', 'layerName', 'isTrigger', 'enabled', 'active') if k in c}
    if c['type'] == 'box':
        ce, sz = np.array(c['center']), np.array(c['size'])
        corners = np.array([[sx, sy, sz_] for sx in (-.5, .5) for sy in (-.5, .5) for sz_ in (-.5, .5)]) * sz + ce
        P = (M @ np.c_[corners, np.ones(8)].T).T[:, :3]
    elif c['type'] in ('sphere', 'capsule'):
        ce = (M @ np.r_[c['center'], 1])[:3]
        sc = np.abs(np.linalg.svd(M[:3, :3], compute_uv=False)).max()
        out['center'] = [round(float(a), 3) for a in ce]
        out['radius'] = round(float(c['radius'] * sc), 3)
        if c['type'] == 'capsule':
            out['height'] = round(float(c['height'] * sc), 3)
            axis = np.eye(3)[c['direction']]
            out['axis'] = [round(float(a), 3) for a in (M[:3, :3] @ axis) / (np.linalg.norm(M[:3, :3] @ axis) or 1)]
        r = out['radius']
        out['aabb'] = [round(float(ce[0] - r), 3), round(float(ce[1] - r), 3), round(float(ce[2] - r), 3),
                       round(float(ce[0] + r), 3), round(float(ce[1] + r), 3), round(float(ce[2] + r), 3)]
        return out
    else:
        if '_V' not in c:
            out['mesh'] = c.get('mesh')
            return out
        P = (M @ np.c_[c['_V'], np.ones(len(c['_V']))].T).T[:, :3]
        out['mesh'] = c.get('mesh')
        out['tris'] = int(len(c['_F']))
    out['aabb'] = [round(float(a), 3) for a in np.r_[P.min(0), P.max(0)]]
    out['xz'] = hull([(round(float(p[0]), 3), round(float(p[2]), 3)) for p in P])
    return out


def hull(pts):
    pts = sorted(set(pts))
    if len(pts) <= 2:
        return [list(p) for p in pts]

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, up = [], []
    for p in pts:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], p) <= 0:
            lo.pop()
        lo.append(p)
    for p in reversed(pts):
        while len(up) >= 2 and cross(up[-2], up[-1], p) <= 0:
            up.pop()
        up.append(p)
    return [list(p) for p in lo[:-1] + up[:-1]]


def mesh_tris_in(c, M):
    if '_V' not in c:
        return None
    P = (M @ np.c_[c['_V'], np.ones(len(c['_V']))].T).T[:, :3]
    return {'v': [[round(float(a), 3) for a in p] for p in P], 'f': c['_F'].tolist()}


def prefab_summary(a):
    """JSON-able summary in prefab-root space for every pose: 'base' plus each clip's last frame."""
    poses = {'base': None}
    for name, cl in a['clips'].items():
        if '_override' in cl:
            poses[name] = cl['_override']
    out = {'scripts': a['scripts'], 'rootScale': a['rootScale'],
           'clips': {k: {kk: vv for kk, vv in v.items() if not kk.startswith('_')} for k, v in a['clips'].items()},
           'poses': {}}
    for pname, ov in poses.items():
        lst = []
        for c in a['colliders']:
            M = a['_to_root'](c['_tr'], ov)
            s = collider_shape(c, M)
            s['path'] = c['path']
            if c['type'] == 'mesh' and c.get('_F') is not None and len(c['_F']) <= 4000:
                s['geometry'] = mesh_tris_in(c, M)
            lst.append(s)
        out['poses'][pname] = lst
    return out


def main():
    src, dst = sys.argv[1], sys.argv[2]
    res = {}
    for f in sorted(os.listdir(src)):
        if not (f.startswith('mg_') or f.startswith('wg_')):
            continue
        try:
            res[f] = prefab_summary(analyse(os.path.join(src, f)))
        except Exception as e:
            res[f] = {'error': repr(e)}
            print('ERR', f, e)
    json.dump(res, open(dst, 'w'), indent=1)
    print('wrote', len(res))


if __name__ == '__main__':
    main()
