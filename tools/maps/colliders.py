"""Count colliders per type and GameObject layer in every ma_ floor bundle.

usage: python -I colliders.py <StreamingAssets/x86_64> <out.json>
Layer names are from mainData's TagManager: 4 Water, 15 MapTexture, 16 RenderNear, 17 RenderAreaParameter,
21 HitCollision, 22 HitGround, 23 HitWall.
"""
import json, os, sys, time
import UnityPy

LAYERS = {0: 'Default', 4: 'Water', 15: 'MapTexture', 16: 'RenderNear', 17: 'RenderAreaParameter', 8: 'Player', 18: 'Enemy', 19: 'NPC', 20: 'Object', 21: 'HitCollision', 22: 'HitGround', 23: 'HitWall'}
KINDS = ('MeshCollider', 'BoxCollider', 'SphereCollider', 'CapsuleCollider', 'TerrainCollider')

root, out = sys.argv[1], sys.argv[2]
res = json.load(open(out)) if os.path.exists(out) else {}
for d in sorted(os.listdir(root)):
    if not d.startswith('ma_'):
        continue
    for f in sorted(os.listdir(os.path.join(root, d))):
        if f in res:
            continue
        t = time.time()
        path = os.path.join(root, d, f)
        entry = {'counts': {}, 'objects': 0, 'scene_names': [], 'error': None}
        try:
            env = UnityPy.load(path)
            n = 0
            for o in env.objects:
                n += 1
                tn = o.type.name
                if tn in KINDS:
                    try:
                        c = o.read()
                        go = c.m_GameObject.read()
                        layer = LAYERS.get(go.m_Layer, str(go.m_Layer))
                        trig = bool(getattr(c, 'm_IsTrigger', False))
                    except Exception as e:
                        layer, trig = 'unreadable', False
                    key = '%s/%s%s' % (tn, layer, ' (trigger)' if trig else '')
                    entry['counts'][key] = entry['counts'].get(key, 0) + 1
            entry['objects'] = n
            entry['scene_names'] = [os.path.basename(k) for k in env.files.keys()][:5]
        except Exception as e:
            entry['error'] = repr(e)
        entry['seconds'] = round(time.time() - t, 1)
        res[f] = entry
        json.dump(res, open(out, 'w'), indent=1)
        print(f, entry['seconds'], entry['error'] or sum(entry['counts'].values()), flush=True)
