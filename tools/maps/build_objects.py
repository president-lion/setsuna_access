"""Build research/maps/objects/<scene>.json: every object a floor's placement file puts in the scene, with
world position, the condition that places it, and for anything solid its collider footprint per state.

usage: python -I build_objects.py <params_dir> <prefab_dir> <out_dir>

Rules mirrored from the game (see research/maps/gimmicks.md for code references):
- A group is placed when ObjectPlacementManager.IsPlacement holds; gimmick groups whose id contains "COL" are
  always placed (their InvisibleCollision re-checks the condition every frame instead).
- Gimmick root transform = placement pos / eulerAngles; scale = placement scale unless (0,0,0) or (-1,-1,-1).
- A gimmick's resting collision is the last frame of the animator state it was told to play
  (BaseGimmickObject.Start -> PlayGimmickAnimation(isOn, 1f)); initState "AFTER" swaps the on/off states.
"""
import json
import math
import os
import struct
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import placement as P  # noqa: E402
import prefabs as PF  # noqa: E402

SOLID_LAYERS = {22, 23}  # HitGround, HitWall: PlayerControl walks by ray/sphere casts on these (wallLayerMask); other layers never stop a step
COLLIDER_CLASS = {'box': 65, 'sphere': 135, 'capsule': 136, 'mesh': 64}
ENABLED_CRC = 3305885265   # crc32("m_Enabled")
ACTIVE_CRC = 2086281974    # crc32("m_IsActive")
JUMP_TYPES = ['NONE', 'WMAP', 'TOUCH', 'DOOR', 'TRANS', 'MOVE', 'DOOR_SE', 'TOUCH2']
TRIGGERS = ['NONE', 'WITH_KEY', 'SWITCH', 'TOUCH', 'BUTTON', 'INVALID', 'DOOR_CL', 'STANDBY']
REACTION = ['NONE', 'ONCE', 'MULTIPLE']

_cache = {}


def prefab(name, pdir):
    if name not in _cache:
        path = os.path.join(pdir, name)
        _cache[name] = PF.analyse(path) if os.path.exists(path) else None
    return _cache[name]


def r3(v):
    return [round(float(a), 3) for a in v]


def condition(g, always=False):
    c = {'minProgress': g['minProgress'], 'maxProgress': g['maxProgress'], 'enableFlg': g['enableFlg'], 'invalidFlg': g['invalidFlg']}
    if always:
        c['alwaysPlaced'] = True
    c['static'] = (g['minProgress'] < 0 and g['maxProgress'] < 0 and g['invalidFlg'] in ('-1', ''))
    return c


def world_matrix(pos, rot, scale, root_scale, extra_yaw=0.0):
    s = scale if (scale != [0, 0, 0] and scale != [-1, -1, -1]) else root_scale
    return PF.trs(pos, PF.euler_matrix(rot[0], rot[1] + extra_yaw, rot[2]), s)


def shapes(a, W, pose=None, triggers=False, force_solid=False):
    """Colliders of prefab analysis `a` under world matrix W at the end of clip `pose` (None = prefab pose)."""
    ov, others = None, []
    if pose and pose in a['clips'] and '_override' in a['clips'][pose]:
        ov = a['clips'][pose]['_override']
        others = a['clips'][pose]['nonTransformCurves']
    out = []
    for c in a['colliders']:
        enabled, active = c['enabled'], c['active']
        for o in others:
            if o['path'] == c['path'] and o['classID'] == COLLIDER_CLASS[c['type']] and o['attribute'] == ENABLED_CRC:
                enabled = o['end'] >= 0.5
            if o['classID'] == 1 and o['attribute'] == ACTIVE_CRC and c['path'].startswith(str(o['path'])):
                active = active and o['end'] >= 0.5
        if not (enabled and active):
            continue
        solid = force_solid or (not c['isTrigger'] and c['layer'] in SOLID_LAYERS)
        if solid == triggers:
            continue
        s = PF.collider_shape(c, W @ a['_to_root'](c['_tr'], ov))
        s.pop('enabled', None)
        s.pop('active', None)
        s.pop('isTrigger', None)
        if c['type'] == 'mesh' and c.get('_F') is not None and not triggers:
            g = PF.mesh_tris_in(c, W @ a['_to_root'](c['_tr'], ov))
            if g and len(g['f']) <= 3000:
                s['geometry'] = g
        out.append(s)
    return out


def clip_for(a, want):
    """Clip name for an animator state: 'on' / 'off' / 'open' / 'close'."""
    names = list(a['clips'].keys())
    keys = {'on': ('_on',), 'off': ('_off',), 'open': ('open',), 'close': ('close',)}[want]
    for n in names:
        if any(k in n for k in keys):
            return n
    return names[0] if len(names) == 1 else None


def same(s1, s2):
    strip = lambda l: sorted(json.dumps({k: v for k, v in s.items() if k != 'geometry'}, sort_keys=True) for s in l)
    return strip(s1) == strip(s2)


def gimmick_object(g, m, pdir, always):
    gid = m['id']
    obj = {'kind': 'other', 'id': gid, 'uniqueId': m['uniqueId'], 'group': g['common']['id'], 'pos': m['pos'], 'rot': m['rot'],
           'scale': m['scale'], 'condition': condition(g['common'], always)}
    trig = m['enableConditions']
    if m['common']['script'] not in ('-1', ''):
        obj['script'] = m['common']['script']
    for k in ('argument1', 'argument2'):
        if m['common'][k] not in ('-1', ''):
            obj[k] = m['common'][k]
    if m['initState'] not in ('-1', ''):
        obj['initState'] = m['initState']
    if gid.startswith('eff'):
        obj.update(kind='other', subkind='effect', note='Effect only (no object, no collision).')
        return obj
    a = prefab(gid, pdir)
    if a is None:
        obj['note'] = 'prefab not found'
        return obj
    classes = [s['class'] for s in a['scripts']]
    defaults = next((s.get('defaults') for s in a['scripts'] if s.get('defaults')), {}) or {}
    eff_trig = trig if trig != -1 else defaults.get('enableConditions', 0)
    eff_react = m['reactionNumType'] if m['reactionNumType'] != -1 else defaults.get('reactionNumType', 0)
    if any(c in classes for c in ('DoorControl', 'BridgeControl', 'GimmickSwitch', 'AuroraControl', 'ItemBox')):
        obj['trigger'] = TRIGGERS[eff_trig] if 0 <= eff_trig < len(TRIGGERS) else eff_trig
        obj['reaction'] = REACTION[eff_react] if 0 <= eff_react < len(REACTION) else eff_react
        if m['uniqueId'] not in ('-1', ''):
            obj['stateFlag'] = {'type': 'GIMMICK', 'index': serial(m['uniqueId'])}
    W = world_matrix(m['pos'], m['rot'], m['scale'], a['rootScale'])
    obj['interact'] = shapes(a, W, triggers=True)
    after = m['initState'] == 'AFTER'

    if 'DoorControl' in classes:
        obj['kind'] = 'door'
        closed = shapes(a, W, clip_for(a, 'close'))
        opened = [] if gid == 'mg_door_16' else shapes(a, W, clip_for(a, 'open'))
        # isOn false (flag unset, or no uniqueId so never saved) plays motionOff = close; AFTER swaps them.
        obj['states'] = {'closed': closed, 'open': opened}
        obj['restingPose'] = 'open' if after else 'closed'
        if after:
            obj['note'] = 'initState AFTER: on/off motions swapped, so it rests OPEN when its flag is unset.'
        if obj.get('stateFlag') is None:
            obj['note'] = (obj.get('note', '') + ' No uniqueId: open state is not saved; it rests in restingPose on every map load.').strip()
        if obj['trigger'] == 'WITH_KEY':
            key = m['common']['argument1']
            obj['opens'] = ('when touched while holding key item %s' % key) if key not in ('-1', '') else \
                'never by touch (WITH_KEY with no key item id: always "locked" message); only an event or another placement group changes it'
        elif obj['trigger'] == 'DOOR_CL':
            obj['opens'] = 'automatically when the leader touches it facing it; closes again after the leader leaves (house door)'
        elif obj['trigger'] in ('NONE', 'TOUCH', 'BUTTON'):
            obj['opens'] = 'when touched' + (' and Confirm pressed' if obj['trigger'] == 'BUTTON' else '') + '; stays open (flag)'
        elif obj['trigger'] == 'SWITCH':
            obj['opens'] = 'by a switch (touching shows "operated elsewhere" message)'
        elif obj['trigger'] == 'INVALID':
            obj['opens'] = 'only by a story event (EventControl.GimmickStart on the group)'
        obj['changesWalkability'] = not same(closed, opened) and not (after and obj['trigger'] == 'INVALID')
    elif 'BridgeControl' in classes:
        roll = any(e for e in a['clips'].values() if e.get('_override') is not None) and gid.startswith(('mg_arct_04', 'mg_arct_05'))
        if gid.startswith('mg_coll_0'):
            obj['kind'] = 'barrier'
            obj['subkind'] = 'moving_bridge_guard'
            obj['states'] = {'rest': [], 'whileMoving': shapes(a, W)}
            obj['note'] = 'Collider is enabled only while its clip plays (about 0.1 s to 2.4 s after the bridge is switched); disabled at rest.'
            obj['changesWalkability'] = False
            return obj
        obj['kind'] = 'bridge'
        if roll:
            obj['subkind'] = 'rotating'
            st = {}
            for k in range(4):
                Wk = world_matrix(m['pos'], m['rot'], m['scale'], a['rootScale'], extra_yaw=90.0 * k)
                st['yaw+%d' % (90 * k)] = shapes(a, Wk, clip_for(a, 'on'))
            obj['states'] = st
            obj['opens'] = ('Each switch use turns the whole bridge +90 degrees about its placement point; the angle '
                            'offset is saved (event variable of GIMMICK flag %s), so the resting state is yaw+0/90/180/270.') % obj.get('stateFlag', {}).get('index')
            obj['changesWalkability'] = True
        else:
            on, off = clip_for(a, 'on'), clip_for(a, 'off')
            if len(a['clips']) < 2:
                off = on  # BridgeControl.Awake: fewer than 2 clips -> motionOff = motionOn
            unset_clip, set_clip = (on, off) if after else (off, on)
            s_unset, s_set = shapes(a, W, unset_clip), shapes(a, W, set_clip)
            obj['states'] = {'flagUnset': s_unset, 'flagSet': s_set}
            obj['opens'] = {'SWITCH': 'by its switch (a GimmickSwitch whose argument1 is this group)',
                            'INVALID': 'only by a story event (GimmickStart on the group)'}.get(obj['trigger'], obj['trigger'])
            obj['changesWalkability'] = not same(s_unset, s_set)
            if not obj['changesWalkability']:
                obj['note'] = 'Animation moves only meshes; the collision is the same in both states.'
    elif 'GimmickSwitch' in classes:
        sw_type = int(gid.split('_')[2]) if gid.split('_')[2].isdigit() else 0
        obj['kind'] = 'teleporter' if sw_type == 3 else 'switch'
        obj['switchType'] = {1: 'LEVER', 2: 'REMAINS', 3: 'TRANSFER'}.get(sw_type, sw_type)
        obj['target'] = m['common']['argument1']
        obj['solid'] = shapes(a, W)
        if obj['trigger'] == 'STANDBY':
            obj['note'] = 'Starts unpowered (STANDBY) until an event calls SetGimmickTrigger on its group.'
        obj['changesWalkability'] = False
    elif 'AuroraControl' in classes:
        obj['kind'] = 'barrier'
        obj['subkind'] = 'removable_wall'
        obj['states'] = {'present': shapes(a, W), 'removed': []}
        obj['opens'] = 'GameObject is deactivated once its GIMMICK flag is set (story event GimmickStart on the group).'
        obj['changesWalkability'] = True
    elif 'InvisibleCollision' in classes:
        obj['kind'] = 'barrier'
        obj['subkind'] = 'invisible_wall'
        act = shapes(a, W, force_solid=True)
        for c in act:
            c['layerName'] = 'HitGround'  # InvisibleCollision.Update moves it to HitGround while solid
        obj['states'] = {'active': act, 'inactive': []}
        obj['opens'] = ('Solid (layer HitGround) while the group condition holds, re-checked every frame: invalidFlg unset and '
                        '(min/max < 0 -> enableFlg set or "-1") or (minProgress <= progress < maxProgress and enableFlg set or "-1"); '
                        'otherwise a trigger on Default (walk through).')
        obj['changesWalkability'] = not (g['common']['minProgress'] < 0 and g['common']['maxProgress'] < 0
                                         and g['common']['enableFlg'] in ('-1', '') and g['common']['invalidFlg'] in ('-1', ''))
    else:
        solid = shapes(a, W)
        if gid.startswith('mg_wall'):
            obj['kind'] = 'barrier' if solid else 'other'
            obj['subkind'] = 'wall'
        elif gid.startswith(('mg_ship', 'wg_ship')):
            obj['subkind'] = 'ship'
        elif gid.startswith('mg_rock'):
            obj['subkind'] = 'fading_rock (visual only)'
        else:
            obj['subkind'] = 'scenery'
        obj['solid'] = solid
        obj['changesWalkability'] = bool(solid) and not obj['condition']['static']
        if 'FadeGimmick' in classes:
            obj['note'] = 'FadeGimmick: fades with camera distance; no collider.'
    return obj


def serial(uid):
    """Common.GetSerialNumber: the trailing integer of the id."""
    digits = ''
    for ch in reversed(uid):
        if ch.isdigit():
            digits = ch + digits
        else:
            break
    return int(digits) if digits else -1


def box_shape(pos, rot, scale, kind):
    W = PF.trs(pos, PF.euler_matrix(*rot), [s if s > 0 else 1.0 for s in scale])
    if kind == 'sphere':
        sc = max(abs(s) for s in scale if s > 0) if any(s > 0 for s in scale) else 1.0
        return {'type': 'sphere', 'center': r3(pos), 'radius': round(0.5 * sc, 3)}
    corners = np.array([[x, y, z] for x in (-.5, .5) for y in (-.5, .5) for z in (-.5, .5)])
    Pw = (W @ np.c_[corners, np.ones(8)].T).T[:, :3]
    return {'type': 'box', 'aabb': r3(np.r_[Pw.min(0), Pw.max(0)]),
            'xz': PF.hull([(round(float(p[0]), 3), round(float(p[2]), 3)) for p in Pw])}


def event_models(params_dir):
    d = P.decrypt(open(os.path.join(params_dir, 'EventCollisionSetParameter'), 'rb').read())
    n = struct.unpack_from('<h', d, 2)[0]
    out = {}
    for i in range(n):
        o = 4 + i * 28
        out[d[o:o + 20].split(b'\0')[0].decode()] = struct.unpack_from('<fh', d, o + 20)
    return out


def build(scene, data, pdir, evmodels):
    objs = []
    for g in data.get('mapjump', []):
        for m in g['members']:
            o = {'group': g['common']['id'], 'uniqueId': m['uniqueId'], 'pos': m['pos'], 'rot': m['rot'],
                 'condition': condition(g['common'])}
            if 'MJP' in m['id']:
                o.update(kind='arrival', id=m['id'])
            else:
                jt = JUMP_TYPES[m['jumpType']] if 0 <= m['jumpType'] < len(JUMP_TYPES) else m['jumpType']
                o.update(kind='teleporter' if jt == 'TRANS' else 'exit', id=m['id'], to=m['jumpMapName'],
                         toPoint=m['jumpToTransform'], jumpType=jt, collision=m['collisionType'], scale=m['scale'])
                if jt == 'TRANS':
                    o['note'] = 'No trigger (scale forced to 0); used by a TRANSFER switch whose argument1 is this uniqueId.'
                else:
                    o['trigger'] = box_shape(m['pos'], m['rot'], m['scale'], 'sphere' if m['collisionType'] == 'SPHERE' else 'box')
            objs.append(o)
    for g in data.get('gimmick', []):
        always = 'COL' in g['common']['id']
        for m in g['members']:
            objs.append(gimmick_object(g, m, pdir, always))
    for kind, key in (('chest', 'itembox'), ('save_point', 'savepoint'), ('sparkle', 'shiningpoint')):
        for g in data.get(key, []):
            for m in g['members']:
                o = {'kind': kind, 'id': m['id'], 'uniqueId': m['uniqueId'], 'group': g['common']['id'], 'pos': m['pos'],
                     'rot': m['rot'], 'condition': condition(g['common'])}
                for k in ('script', 'argument1', 'argument2'):
                    if m['common'][k] not in ('-1', ''):
                        o[k] = m['common'][k]
                if kind == 'chest':
                    o['flag'] = {'type': 'ITEM_BOX', 'index': serial(m['uniqueId'])}
                    o['locked'] = m['enableConditions'] == 1
                    if o['locked']:
                        o['keyItem'] = m['common']['argument1']
                a = prefab(m['id'], pdir)
                if a:
                    W = world_matrix(m['pos'], m['rot'], m['scale'], a['rootScale'])
                    o['solid'] = shapes(a, W)
                    o['interact'] = shapes(a, W, triggers=True)
                objs.append(o)
    for g in data.get('npc', []):
        for m in g['members']:
            o = {'kind': 'npc', 'id': m['id'], 'uniqueId': m['uniqueId'], 'group': g['common']['id'], 'pos': m['pos'], 'rot': m['rot'],
                 'condition': condition(g['common']), 'moveRange': g['moveRange']}
            if m['common']['script'] not in ('-1', ''):
                o['script'] = m['common']['script']
            if m['initState'] not in ('-1', ''):
                o['initState'] = m['initState']
            o['blocks'] = not m['invalidCol']
            if m['invalidCol']:
                o['note'] = 'invalidCol: capsule disabled, sphere only (does not block).'
            objs.append(o)
    for g in data.get('enemy', []):
        o = {'kind': 'enemy_group', 'id': g['common']['id'], 'condition': condition(g['common']), 'moveRange': g['moveRange'],
             'battleMoveRange': g['battleMoveRange'], 'respawnOff': g['respawnOff'], 'rarePopCandidate': g['isRarePop'],
             'members': []}
        if g['moveCenterPos'] not in ([0, 0, 0], [-1, -1, -1]):
            o['moveCenter'] = g['moveCenterPos']
        elif g['members']:
            o['moveCenter'] = r3(np.mean([mm['pos'] for mm in g['members']], axis=0))
        if g['groupScript'] not in ('-1', ''):
            o['script'] = g['groupScript']
        for mm in g['members']:
            lv = mm['strengthLv']
            o['members'].append({'enemyId': mm['id'], 'uniqueId': mm['uniqueId'], 'pos': mm['pos'], 'rot': mm['rot'],
                                 'level': lv if lv >= 0 else 'partyAverage+%d' % (10 * (-lv - 1))})
        o['pos'] = o.get('moveCenter')
        objs.append(o)
    for g in data.get('event', []):
        for m in g['members']:
            scale, model = evmodels.get(m['id'], (1.0, 1))
            sc = [m['scale'][i] if m['scale'][i] > 0 else scale for i in range(3)]
            objs.append({'kind': 'event_trigger', 'id': m['id'], 'group': g['common']['id'], 'pos': m['pos'], 'rot': m['rot'],
                         'script': m['script'], 'condition': condition(g['common']),
                         'trigger': box_shape(m['pos'], m['rot'], sc, 'sphere' if model == 2 else 'box')})
    for g in data.get('bgm', []):
        for m in g['members']:
            objs.append({'kind': 'other', 'subkind': 'bgm_zone', 'id': m['uniqueId'] or m['id'], 'group': g['common']['id'],
                         'pos': m['pos'], 'district': m['districtName'], 'bgm': m['bgm'], 'condition': condition(g['common'])})
    for g in data.get('gimmickcamera', []):
        for m in g['members']:
            objs.append({'kind': 'other', 'subkind': 'gimmick_camera', 'id': m['uniqueId'] or m['id'], 'group': g['common']['id'],
                         'pos': m['pos'], 'condition': condition(g['common'])})
    return objs


def main():
    params, pdir, out = sys.argv[1:4]
    os.makedirs(out, exist_ok=True)
    evm = event_models(params)
    summary = {}
    for f in sorted(os.listdir(params)):
        if not f.endswith('Placement'):
            continue
        scene = f[:-len('Placement')]
        raw = open(os.path.join(params, f), 'rb').read()
        doc = {'scene': scene}
        try:
            data = P.load(os.path.join(params, f))
            doc['objects'] = build(scene, data, pdir, evm)
        except Exception as e:
            doc['objects'] = []
            doc['error'] = ('file is stored unencrypted (%d bytes); the game\'s AES decrypt would throw on it, so it never '
                            'places anything' % len(raw)) if len(raw) % 16 else repr(e)
        json.dump(doc, open(os.path.join(out, scene + '.json'), 'w'), indent=1)
        kinds = {}
        for o in doc['objects']:
            kinds[o['kind']] = kinds.get(o['kind'], 0) + 1
        summary[scene] = kinds
    tot = {}
    for k in summary.values():
        for a, b in k.items():
            tot[a] = tot.get(a, 0) + b
    print(json.dumps(tot, indent=0))


if __name__ == '__main__':
    main()
