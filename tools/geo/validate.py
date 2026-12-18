"""Check baked grids against where the party really walked.

usage: python -I validate.py <grid_dir> <UserData/SetsunaAccess dir>

Sources: nav.log / nav.log.old (player positions, walk start/end, "walked a step the probes refuse",
stuck/bump spots; the scene comes from the preceding "map:" line) and trails/<scene>.txt (world-map
walked squares: x z level y). A walked position should match a standable level (|dy| < 0.6) in its
square; a stuck spot should be near a wall (low clearance) or have a blocked step.
"""
import collections
import glob
import os
import re
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from bake import read_sgrd, CS, DIRS  # noqa: E402

P = r'\((-?\d+\.?\d*),(-?\d+\.?\d*),(-?\d+\.?\d*)\)'
WALKED = [re.compile(r'player ' + P), re.compile(r'walk start .* from ' + P), re.compile(r'walk end: .* at ' + P),
          re.compile(r'walked a step the probes refuse, at ' + P), re.compile(r'flood from ' + P),
          re.compile(r'clipped into a wall at ' + P)]
STUCK = re.compile(r'walk stuck #\d+ at ' + P)


def parse_logs(d):
    walked = collections.defaultdict(list)   # scene -> [(x,y,z,src)]
    stuck = collections.defaultdict(list)
    for name in ('nav.log.old', 'nav.log'):
        path = os.path.join(d, name)
        if not os.path.exists(path):
            continue
        scene = None
        for line in open(path, encoding='utf-8', errors='replace'):
            m = re.search(r'map: .*scene (\w+)\)', line)
            if m:
                scene = m.group(1).lower(); continue
            if scene is None:
                continue
            for rx in WALKED:
                m = rx.search(line)
                if m and float(m.group(2)) > -99:      # (0,-100,0) is the mod's 'no position' marker
                    walked[scene].append(tuple(float(v) for v in m.groups()) + (line.split(' ', 2)[1][:12],))
            m = STUCK.search(line)
            if m:
                stuck[scene].append(tuple(float(v) for v in m.groups()))
    for t in glob.glob(os.path.join(d, 'trails', '*.txt')):
        scene = os.path.basename(t)[:-4].lower()
        for line in open(t):
            p = line.split()
            if len(p) >= 4 and float(p[3]) > -99:
                x, z, y = int(p[0]), int(p[1]), float(p[3])
                walked[scene].append(((x + 0.5) * CS, y, (z + 0.5) * CS, 'trail'))
    return walked, stuck


def levels_at(g, x, z):
    cx = int(np.floor(x / g['cs'])) - g['x0']; cz = int(np.floor(z / g['cs'])) - g['z0']
    if not (0 <= cx < g['nx'] and 0 <= cz < g['nz']):
        return []
    c = cz * g['nx'] + cx
    return list(range(g['start'][c], g['start'][c + 1]))


def check(g, x, y, z):
    lv = levels_at(g, x, z)
    if not lv:
        return 'no ground', None
    best = min(lv, key=lambda i: abs(g['y'][i] - y))
    dy = g['y'][best] - y
    if abs(dy) > 0.6:
        return 'height off %.1f' % dy, best
    f = g['flags'][best]
    if f & 1:
        return 'ok', best
    why = []
    if not f & 2: why.append('steep')
    if not f & 4: why.append('low headroom')
    if not f & 8: why.append('in wall (clear %.1f)' % (g['clear'][best] / 10))
    return ', '.join(why), best


def target(g, i, dx, dz):
    nx = g['nx']; c = int(np.searchsorted(g['start'], i, side='right') - 1)
    tx, tz = c % nx + dx, c // nx + dz
    if not (0 <= tx < nx and 0 <= tz < g['nz']):
        return None
    t = tz * nx + tx
    best = None
    for j in range(g['start'][t], g['start'][t + 1]):
        if g['y'][j] <= g['y'][i] + g['consts'][4]:
            best = j
    return best


def flood(g, seeds, key='steps'):
    seen = set(seeds); stack = list(seeds)
    while stack:
        i = stack.pop()
        s = g[key][i]
        for d, (dx, dz) in enumerate(DIRS):
            if s >> d & 1:
                j = target(g, i, dx, dz)
                if j is not None and j not in seen:
                    seen.add(j); stack.append(j)
    return seen


def main():
    gdir, udir = sys.argv[1], sys.argv[2]
    walked, stuck = parse_logs(udir)
    for scene in sorted(set(walked) | set(stuck)):
        path = os.path.join(gdir, scene + '.sgrd')
        if not os.path.exists(path):
            print(scene, 'no grid'); continue
        g = read_sgrd(path)
        res = collections.Counter(); bad = []
        clears = []
        for x, y, z, src in walked[scene]:
            r, i = check(g, x, y, z)
            key = r.split(' (')[0] if not r.startswith('height') else 'height off'
            res[key] += 1
            if i is not None and r == 'ok':
                clears.append(g['clear'][i] / 10)
            if r != 'ok':
                bad.append((src, x, y, z, r))
        print('%s: %d walked positions: %s' % (scene, len(walked[scene]), dict(res)))
        if clears:
            c = np.array(clears)
            print('   clearance at walked ok positions: min %.1f, p5 %.1f, median %.1f' % (c.min(), np.percentile(c, 5), np.median(c)))
        for b in bad[:12]:
            print('   BAD %s (%.1f,%.1f,%.1f): %s' % b)
        # connectivity: everything walked should be reachable from the first walked position via allowed steps
        for key in ('steps', 'steps_g'):
            ids = []
            for x, y, z, src in walked[scene]:
                r, i = check(g, x, y, z)
                if r == 'ok' or (i is not None and key == 'steps_g' and g['flags'][i] & 16):
                    ids.append(i)
            if not ids:
                continue
            comp = flood(g, [ids[0]], key)
            miss = [i for i in set(ids) if i not in comp]
            print('   %s flood from first walked square: %d levels reached; walked squares outside it: %d of %d'
                  % (key, len(comp), len(miss), len(set(ids))))
        for x, y, z in stuck[scene]:
            r, i = check(g, x, y, z)
            near = [j for dx in (-1, 0, 1) for dz in (-1, 0, 1) for j in levels_at(g, x + dx * CS, z + dz * CS)
                    if abs(g['y'][j] - y) < 1.0]
            mc = min((g['clear'][j] / 10 for j in near), default=None)
            print('   STUCK (%.1f,%.1f,%.1f): own square %s, clear %s, min clearance around %s' % (
                x, y, z, r, None if i is None else g['clear'][i] / 10, mc))


if __name__ == '__main__':
    main()
