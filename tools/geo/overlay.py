"""Bake a floor with placed objects (doors, chests, pedestals, walls, bridges) added on top.

usage: python -I overlay.py <out_dir> <floor> [--progress N] [--set FLAGIDX,...] [--all-solid]

Objects come from research/maps/objects/<floor>.json (built by mod/tools/maps, see gimmicks.md); this script
does not parse placement files itself. Which objects count:
  * default: objects placed at every progress (condition.static) plus chests / switch pedestals / teleporter
    pads (always solid while placed; their windows cover the whole game in practice);
  * --progress N: objects whose [minProgress, maxProgress] contains N (enableFlg/invalidFlg are not
    evaluated: they need the save's flags) instead of only static ones;
  * gimmicks with 'states' use 'flagUnset' unless their stateFlag index is given with --set.
NPCs are ignored (they move and the game tests them separately, CheckNpcCollision).
Writes <out_dir>/<floor>.sgrd/.png/.txt like bake.py (use a different out_dir from the base grids).
"""
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bake  # noqa: E402
import colliders  # noqa: E402

OBJ_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'research', 'maps', 'objects')
LAYERS = {'HitGround': colliders.HIT_GROUND, 'HitWall': colliders.HIT_WALL}
ALWAYS = {'chest', 'switch', 'teleporter'}


def prism(shape):
    """Box shapes: extrude the xz footprint between aabb min y and max y (placed boxes are yaw-only)."""
    xz = np.array(shape['xz'], float)
    y0, y1 = shape['aabb'][1], shape['aabb'][4]
    n = len(xz)
    bot = np.c_[xz[:, 0], np.full(n, y0), xz[:, 1]]
    top = np.c_[xz[:, 0], np.full(n, y1), xz[:, 1]]
    T = []
    for i in range(1, n - 1):
        T.append([top[0], top[i], top[i + 1]]); T.append([bot[0], bot[i + 1], bot[i]])
    for i in range(n):
        j = (i + 1) % n
        T.append([bot[i], top[i], top[j]]); T.append([bot[i], top[j], bot[j]])
    return colliders._outward(np.array(T))


def mesh(shape):
    V = np.array(shape['geometry']['v'], float); F = np.array(shape['geometry']['f'], int)
    T = V[F]
    n = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    if n[:, 1].sum() < 0:          # winding of the exported soup is not guaranteed: floors must face up
        T = T[:, [0, 2, 1]]
    return T


def shapes_for(o, progress, set_flags):
    if o.get('states'):
        idx = (o.get('stateFlag') or {}).get('index')
        return o['states'].get('flagSet' if idx in set_flags else 'flagUnset', [])
    return o.get('solid', [])


def records(floor, progress=None, set_flags=(), log=print):
    path = os.path.join(OBJ_DIR, floor + '.json')
    if not os.path.exists(path):
        return []
    out = []
    for o in json.load(open(path)).get('objects', []):
        if o.get('kind') == 'npc':
            continue
        c = o.get('condition') or {}
        if progress is None:
            placed = c.get('static') or o.get('kind') in ALWAYS
        else:
            lo, hi = c.get('minProgress', -1), c.get('maxProgress', -1)
            placed = (lo < 0 and hi < 0) or lo <= progress <= hi
        if not placed:
            continue
        for s in shapes_for(o, progress, set_flags):
            if s.get('layerName') not in LAYERS:
                continue
            if s['type'] == 'box':
                T = prism(s)
            elif s['type'] == 'mesh' and 'geometry' in s:
                T = mesh(s)
            else:
                log('skipped %s %s %s' % (o.get('kind'), o.get('id'), s['type']))
                continue
            r = colliders.Collider()
            r.name = '%s/%s' % (o.get('id'), s.get('go')); r.path = r.name; r.kind = 'placed-' + s['type']
            r.layer = LAYERS[s['layerName']]; r.active = True; r.trigger = False; r.convex = False; r.tris = T
            out.append(r)
    return out


if __name__ == '__main__':
    out, floor = sys.argv[1], sys.argv[2]
    args = sys.argv[3:]
    progress = int(args[args.index('--progress') + 1]) if '--progress' in args else None
    sets = {int(v) for v in args[args.index('--set') + 1].split(',')} if '--set' in args else set()
    os.makedirs(out, exist_ok=True)
    bundle = [p for p in bake.all_floors() if os.path.basename(p) == floor][0]
    extra = records(floor, progress, sets)
    g, st = bake.bake(bundle, log=lambda m: None, extra=extra)
    st['placed_colliders'] = len(extra)
    bake.write_sgrd(os.path.join(out, floor + '.sgrd'), g)
    bake.preview(os.path.join(out, floor + '.png'), g)
    open(os.path.join(out, floor + '.txt'), 'w').write(json.dumps(st) + '\n')
    print(floor, json.dumps({k: v for k, v in st.items() if k not in ('inactive', 'triggers')}))
