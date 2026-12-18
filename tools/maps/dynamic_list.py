"""Summarise research/maps/objects/*.json: per floor, the placed objects that change walking at runtime
(state-dependent) and the solid placed objects a scene-only grid lacks. usage: python -I dynamic_list.py <objects_dir>"""
import json, os, sys
from collections import Counter, defaultdict

d = sys.argv[1]
dyn = defaultdict(list)
solid = defaultdict(Counter)
kinds = Counter()
for f in sorted(os.listdir(d)):
    doc = json.load(open(os.path.join(d, f)))
    sc = doc['scene']
    for o in doc['objects']:
        kinds[o['kind']] += 1
        has_solid = bool(o.get('solid')) or any(o.get('states', {}).values())
        if has_solid:
            solid[sc][o['kind'] if o['kind'] != 'other' else o.get('subkind', 'other')] += 1
        if o.get('changesWalkability'):
            c = o['condition']
            cond = '' if c['static'] else ' [placed only: progress %s-%s%s%s]' % (
                c['minProgress'], c['maxProgress'], '' if c['enableFlg'] in ('-1', '') else ', flag ' + c['enableFlg'],
                '' if c['invalidFlg'] in ('-1', '') else ', not flag ' + c['invalidFlg'])
            if c.get('alwaysPlaced'):
                cond = ' [solid while %s%s%s]' % ('always' if c['minProgress'] < 0 and c['maxProgress'] < 0 else
                                                   'progress %s..<%s' % (c['minProgress'], c['maxProgress']),
                                                   '' if c['enableFlg'] in ('-1', '') else ', flag ' + c['enableFlg'],
                                                   '' if c['invalidFlg'] in ('-1', '') else ', until flag ' + c['invalidFlg'])
            label = o['kind'] + ('/' + o['subkind'] if o.get('subkind') else '')
            how = o.get('trigger') or ''
            dyn[sc].append('%s %s (%s) at %s%s%s' % (label, o['id'], o.get('group'), [round(v, 1) for v in o['pos']],
                                                     ' trigger ' + how if how else '', cond))
print('KINDS', dict(kinds))
print()
for sc in sorted(dyn):
    print('##', sc)
    for line in dyn[sc]:
        print('-', line)
print()
print('SOLID (absent from scene bundles):')
for sc in sorted(solid):
    print(sc, dict(solid[sc]))
