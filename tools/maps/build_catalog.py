"""Build research/maps/catalog.json + world_graph.txt from parameter files, bundles and Lua events.

usage: python -I build_catalog.py <mod dir> <game dir>
Reads <mod>/research/params (raw AES parameter files), <mod>/research/events (decompiled Lua),
<mod>/research/maps/colliders_raw.json (from colliders.py). Writes only to <mod>/research/maps.
"""
import collections, glob, json, os, re, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from catalog_parse import decrypt, parse_placement, parse_floor_messages, parse_floor_data

MOD, GAME = sys.argv[1], sys.argv[2]
PARAMS = os.path.join(MOD, 'research', 'params')
OUT = os.path.join(MOD, 'research', 'maps')
BUNDLES = os.path.join(GAME, 'SETSUNA_Data', 'StreamingAssets', 'x86_64')
JUMP_TYPES = {0: 'NONE', 1: 'WMAP', 2: 'TOUCH', 3: 'DOOR', 4: 'TRANS', 5: 'MOVE', 6: 'DOOR_SE', 7: 'TOUCH2'}
GROUND = {1: 'snow', 2: 'sand', 3: 'wood', 4: 'stone', 5: 'powder snow'}
SHOPS = {'ShopNpc_Item', 'ShopNpc_Magic', 'ShopNpc_Cooking', 'ShopNpc_Accessory'}


def rd(name):
    return decrypt(open(os.path.join(PARAMS, name), 'rb').read())


def cond(c):
    """BaseGroupParams -> readable gate, or None when always placed (ObjectPlacementManager.IsPlacement)."""
    parts = []
    if c['invalidFlg'] not in ('-1', ''):
        parts.append('hidden once flag %s is set' % c['invalidFlg'])
    if not (c['minProgress'] < 0 and c['maxProgress'] < 0):
        parts.append('progress %d..%d' % (c['minProgress'], c['maxProgress']))
        if c['enableFlg'] not in ('-1', ''):
            parts.append('needs flag %s' % c['enableFlg'])
    return '; '.join(parts) or None


def gate(c):
    return {k: c[k] for k in ('enableFlg', 'invalidFlg', 'minProgress', 'maxProgress')}


msgs, districts = parse_floor_messages(rd('FloorDataMessage'))
floors = parse_floor_data(rd('FloorData'), msgs)
by_id = {f['id']: f for f in floors}
colliders = json.load(open(os.path.join(OUT, 'colliders_raw.json')))

placements = {}
for f in floors:
    fn = os.path.join(PARAMS, f['sceneName'] + 'Placement')
    if f['sceneName'] not in placements and os.path.exists(fn):
        placements[f['sceneName']] = parse_placement(rd(f['sceneName'] + 'Placement'))

# Lua events that call ChangeScene("MA_..", x, y, z, rotY)
scripted = collections.defaultdict(list)
for path in glob.glob(os.path.join(MOD, 'research', 'events', '**', '*.lua'), recursive=True):
    for m in re.finditer(r'ChangeScene\("(MA_\d{4}_\d{2})",\s*([-\d.]+),\s*([-\d.]+),\s*([-\d.]+),\s*([-\d.]+)\)',
                         open(path, encoding='utf-8', errors='replace').read()):
        ev = os.path.splitext(os.path.basename(path))[0]
        rec = {'event': ev, 'pos': [float(m.group(2)), float(m.group(3)), float(m.group(4))], 'rotY': float(m.group(5))}
        if rec not in scripted[m.group(1)]:
            scripted[m.group(1)].append(rec)

# arrival points per scene: uniqueId -> list of (pos, gate)
arrivals = {}
for scene, p in placements.items():
    a = collections.defaultdict(list)
    for g in p.get('mapJump', []):
        for m in g['members']:
            if 'MJP' in m['id']:
                a[m['uniqueId']].append({'pos': m['pos'], 'condition': cond(g['group']['common'])})
    arrivals[scene] = a


def family(fid):
    return fid[:7]


def features(f):
    p = placements.get(f['sceneName'], {})
    ft = {'enemyGroups': len(p.get('enemy', [])), 'npcs': sum(len(g['members']) for g in p.get('npc', [])),
          'shops': sorted({m['common']['script'] for g in p.get('npc', []) for m in g['members']} & SHOPS),
          'savePoints': sum(len(g['members']) for g in p.get('savePoint', [])),
          'itemBoxes': sum(len(g['members']) for g in p.get('itemBox', [])),
          'shiningPoints': sum(len(g['members']) for g in p.get('shiningPoint', [])),
          'gimmicks': sum(len(g['members']) for g in p.get('gimmick', [])),
          'eventColliders': sum(len(g['members']) for g in p.get('eventCollider', []))}
    return ft


feat = {f['id']: features(f) for f in floors}
fam_shops = collections.defaultdict(set)
for f in floors:
    fam_shops[family(f['id'])] |= set(feat[f['id']]['shops'])


def exits_of(f):
    out = []
    p = placements.get(f['sceneName'], {})
    for g in p.get('mapJump', []):
        c = g['group']['common']
        for m in g['members']:
            if 'MJA' not in m['id']:
                continue
            dest = m['jumpMapName']
            df = by_id.get(dest)
            ok = None
            if df:
                ok = m['jumpToTransform'] in arrivals.get(df['sceneName'], {})
            out.append({'group': c['id'], 'uniqueId': m['uniqueId'], 'pos': m['pos'], 'rotY': m['rot'][1],
                        'size': m['scale'], 'collision': m['collisionType'],
                        'jumpType': JUMP_TYPES.get(m['jumpType'], str(m['jumpType'])),
                        'to': dest, 'toName': df['mapName'] if df else None, 'arrivalPoint': m['jumpToTransform'],
                        'arrivalPos': (arrivals[df['sceneName']][m['jumpToTransform']][0]['pos']
                                       if ok else None),
                        'arrivalPointExists': ok, 'gate': gate(c), 'condition': cond(c), 'sound': m['soundName']})
    return out


exits = {f['id']: exits_of(f) for f in floors}
connects_to_world = {fid for fid, ex in exits.items() if any(e['to'] in ('MA_0000_01', 'MA_0000_11') for e in ex)}


fam_people = collections.Counter()
fam_enemies = collections.Counter()
for f in floors:
    fam_people[family(f['id'])] += feat[f['id']]['npcs']
    fam_enemies[family(f['id'])] += feat[f['id']]['enemyGroups']


def kind(f):
    """Rules in order (catalog_notes.md): id family, name, family contents (shops/people/enemies), world exit, ground."""
    fid, ft, name = f['id'], feat[f['id']], f['mapName'] or ''
    fam = family(fid)
    to_world = fid in connects_to_world
    if fam == 'MA_0000':
        return 'world map', 'MA_0000 family (Common.SCENE_NAME_WORLD_MAP)'
    if 'Airship' in name:
        return 'airship', 'name says Airship'
    if 'Ferry' in name or 'Ship' in name:
        return 'other (ship)', 'name says Ferry/Ship'
    if fam_shops[fam] or (fam_people[fam] >= 15 and not fam_enemies[fam]):
        if to_world or fid.endswith('_01'):
            return 'town', 'town family (shopkeeper, or 15+ people and no enemies), main floor' + (
                '; has %d enemy group(s), check their gates' % ft['enemyGroups'] if ft['enemyGroups'] else '')
        return 'interior', 'town family, side floor reached through the main floor'
    if f['groundType'] == 3 and not to_world:
        return 'interior', 'wood footsteps, no world-map exit'
    if fam_enemies[fam]:
        if f['groundType'] in (4, 5):
            return 'dungeon', 'family has enemies; stone/powder-snow footsteps'
        return 'field', 'family has enemies; snow footsteps'
    if to_world:
        return 'field', 'no enemies; opens onto the world map (small world-map spot)'
    return 'other', 'no enemies, no world-map exit'


catalog = {}
for f in floors:
    fid = f['id']
    d = os.path.join(BUNDLES, f['sceneName'][:7], f['sceneName'])
    sw = f['switchSceneName'] if f['switchSceneName'] not in ('0', '') else None
    k, why = kind(f)
    cl = colliders.get(f['sceneName'], {})
    catalog[fid] = {
        'id': fid, 'name': f['mapName'], 'messageId': f['messageId'],
        'kind': k, 'kindReason': why,
        'sceneName': f['sceneName'],
        'switchScene': ({'scene': sw, 'minProgress': f['switchMinProgress'], 'maxProgress': f['switchMaxProgress']}
                        if sw and not (f['switchMinProgress'] == 0 and f['switchMaxProgress'] == 0) else None),
        'bundle': os.path.relpath(d, GAME).replace('\\', '/'), 'bundleBytes': os.path.getsize(d) if os.path.exists(d) else None,
        'placementFile': f['sceneName'] + 'Placement' if f['sceneName'] in placements else None,
        'groundType': GROUND.get(f['groundType'], f['groundType']), 'floorType': f['type'],
        'orthographic': f['projectionType'] == 2, 'bgm': f['bgm'],
        'colliders': cl.get('counts'), 'bundleObjectCount': cl.get('objects'),
        'contents': feat[fid],
        'exits': exits[fid],
        'arrivalPoints': {u: v for u, v in sorted(arrivals.get(f['sceneName'], {}).items())},
        'scriptedArrivals': scripted.get(fid, []),
    }
    variant_of = [x['id'] for x in floors if x['switchSceneName'] == f['sceneName'] and x['id'] != fid
                  and not (x['switchMinProgress'] == 0 and x['switchMaxProgress'] == 0)]
    if variant_of:
        catalog[fid]['sceneUsedAsVariantOf'] = variant_of
        k0, _ = kind(by_id[variant_of[0]])
        catalog[fid]['kind'] = k0
        catalog[fid]['kindReason'] = 'same as %s, which loads this scene in a progress window' % variant_of[0]
    if sw:
        cs = colliders.get(sw, {})
        catalog[fid]['switchSceneColliders'] = cs.get('counts')

# reachability over placed exits (ignoring gates) from the world map
graph = {fid: {e['to'] for e in c['exits'] if e['to'] in catalog} for fid, c in catalog.items()}
seen, todo = set(), ['MA_0000_01']
while todo:
    x = todo.pop()
    if x in seen:
        continue
    seen.add(x); todo.extend(graph[x])
incoming = collections.defaultdict(set)
for a, bs in graph.items():
    for b in bs:
        incoming[b].add(a)
for fid, c in catalog.items():
    flags = []
    if fid not in seen:
        flags.append('not reachable from the world map through exits')
    if not c['exits']:
        flags.append('no exits')
    if c.get('sceneUsedAsVariantOf'):
        flags.append('its scene is what %s loads in a progress window' % ', '.join(c['sceneUsedAsVariantOf']))
    if c['scriptedArrivals'] and fid not in seen:
        flags.append('entered only by story events')
    if not incoming[fid]:
        flags.append('no exit leads here')
    if any(e['arrivalPointExists'] is False for e in c['exits']):
        flags.append('an exit names an arrival point missing at its destination')
    if any(e['to'] not in catalog for e in c['exits']):
        flags.append('an exit leads to a floor id not in FloorData')
    c['flags'] = flags
    c['enteredFrom'] = sorted(incoming[fid])

orphans = sorted(os.path.basename(p)[:-9] for p in glob.glob(os.path.join(PARAMS, 'ma_*Placement'))
                 if os.path.basename(p)[:-9] not in {f['sceneName'] for f in floors})
bundle_files = sorted(os.path.basename(p) for p in glob.glob(os.path.join(BUNDLES, 'ma_*', 'ma_*')))
used = {f['sceneName'] for f in floors} | {f['switchSceneName'] for f in floors}
meta = {'floorCount': len(floors), 'districts': {str(k): v for k, v in districts.items()},
        'orphanPlacementFiles': orphans, 'bundlesWithoutFloorEntry': [b for b in bundle_files if b not in used],
        'jumpTypes': JUMP_TYPES, 'reachableFromWorldMap': len(seen)}
json.dump({'meta': meta, 'floors': catalog}, open(os.path.join(OUT, 'catalog.json'), 'w', encoding='utf-8'),
          indent=1, ensure_ascii=False)

# ---- world_graph.txt
def fmt(v):
    return '(%g, %g)' % (v[0], v[2])

L = ['I Am Setsuna field map graph. Generated by mod/tools/maps/build_catalog.py; do not edit by hand.',
     'Positions are world (x, z) in the floor\'s own scene. "via" = jump type (WMAP needs a confirm on the world map,',
     'TOUCH/TOUCH2 walk in, DOOR/DOOR_SE door, MOVE gate walk, TRANS teleport switched on by a gimmick).',
     'Gates come from the exit group: progress range, needed flag, hiding flag. Floors: %d; reachable from the world map: %d.' % (len(floors), len(seen)), '']
for fid, c in catalog.items():
    L.append('%s  [%s]  %s' % (c['name'], fid, c['kind']))
    if c['switchScene']:
        L.append('  scene swaps to %s at progress %d..%d' % (c['switchScene']['scene'], c['switchScene']['minProgress'], c['switchScene']['maxProgress']))
    for e in c['exits']:
        s = '  -> %s (%s) at %s via %s, arrive %s' % (e['toName'], e['to'], fmt(e['pos']), e['jumpType'], e['arrivalPoint'])
        if e['condition']:
            s += '  [%s]' % e['condition']
        if e['arrivalPointExists'] is False:
            s += '  [arrival point missing]'
        L.append(s)
    for s in c['scriptedArrivals']:
        L.append('  <- scripted arrival by event %s at %s' % (s['event'], fmt(s['pos'])))
    for fl in c['flags']:
        L.append('  ! ' + fl)
    L.append('')
open(os.path.join(OUT, 'world_graph.txt'), 'w', encoding='utf-8').write('\n'.join(L))
print('floors', len(floors), 'reachable', len(seen))
print(collections.Counter(c['kind'] for c in catalog.values()))
print(json.dumps(meta, indent=0)[:1500])
