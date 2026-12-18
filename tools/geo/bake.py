"""Offline walkability baker for I Am Setsuna field floors.

usage: python -I bake.py <out_dir> <floor bundle> [<floor bundle> ...]   (or --all)

For each floor bundle (StreamingAssets/x86_64/ma_XXXX/ma_XXXX_YY) writes
    <out_dir>/<floor>.sgrd      the grid (format below)
    <out_dir>/<floor>.png       preview: top level per square, green = clear, red = near a wall,
                                 grey = not standable, blue tint = square has more than one level
    <out_dir>/<floor>.txt       one-line stats (JSON)

Rules (see research/maps/bake_report.md for the decompiled code they come from):
  * Ground = up-facing faces of HitGround (layer 22) colliders, sampled by a vertical line at each
    0.5 m square's centre. Every distinct surface is its own LEVEL (bridges over floors stay separate).
  * Blocking geometry for the body = faces with |normal.y| < 0.35 of every non-trigger collider on a
    layer the Player capsule collides with (HitGround, HitWall, Default, ...), between BAND_LO and BAND_HI
    above the level's ground.  Clearance = horizontal distance from the square's centre to the nearest
    such face, in decimetres, capped.
  * Headroom = distance from a level up to the next face of any blocking collider above the centre.
  * Steps (8 directions): the target level is the one the game's ground probe lands on: the highest
    surface in the neighbour square at or below y + 1.5 (BaseCharacter.UpdateHeight casts from 1.5 m
    above the feet).  Allowed when that surface is standable, rise <= MAX_RISE, drop <= MAX_DROP, and no
    blocking face lies within EDGE_R of the line between the two centres inside the body band.

SGRD file format, version 1, all little-endian:
    char[4]  magic "SGRD"
    u16      version (1)
    u16      reserved (0)
    f32      cellSize (0.5)
    i32      x0, z0           square index of column 0: square (x, z) covers
                              [x*cellSize, (x+1)*cellSize) x [z*cellSize, (z+1)*cellSize), i.e.
                              x = floor(worldX / cellSize) exactly like Nav.ToCell
    i32      nx, nz           columns; column index = (z - z0) * nx + (x - x0)
    f32      bandLo, bandHi, maxRise, maxDrop, probeUp, minHeadroom, minClear   (rule constants)
    u32      levelCount
    u32[nx*nz+1] start        levels of column c are start[c] .. start[c+1]-1, sorted by height
    levelCount x 12-byte records:
        f32  y                ground height at the square's centre
        u8   clear            clearance in 0.1 m against every blocking layer (HitGround, HitWall, ...);
                              30 = nothing within 3.0 m
        u8   clearG           the same against HitGround only (what the game's own movement code tests;
                              HitWall slabs only stop the body through physics, loosely)
        u8   head             headroom in 0.1 m to the next solid face above (255 = open / > 25.4 m)
        u8   flags            bit0 standable (bit1 & bit2 & bit3), bit1 walkable slope (normal.y >= 0.35),
                              bit2 headroom >= minHeadroom, bit3 clear >= minClear,
                              bit4 standable counting HitGround walls only
        u8   steps            bit d set = the step in direction d is allowed (all walls). Directions:
                              0 E(+x) 1 NE(+x,+z) 2 N(+z) 3 NW(-x,+z) 4 W(-x) 5 SW(-x,-z) 6 S(-z) 7 SE(+x,-z)
                              The target level is found again at load time with the game's rule:
                              the highest level in the neighbour column with y <= y + probeUp.
        u8   stepsG           the same counting HitGround walls only
        u16  reserved (0)
    A column with no levels has no HitGround below the probe: the decompiled UpdateHeight then sets the
    party's height to hitInfo.point.y of a missed raycast, which is 0 if Unity zeroes the struct on a miss
    (not verified in game; the world map's ground is at y=0 anyway). Such squares are left empty; the mod
    may treat them as flat, as it does now.
"""
import json
import os
import struct
import sys
import time

import numpy as np
from scipy.spatial import cKDTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import colliders  # noqa: E402

CS = 0.5
BAND_LO, BAND_HI = 0.3, 1.2      # body band above the ground: knee (game's 0.3 m forward ray) to chest
STEEP = 0.35                     # |normal.y| below this is a wall (walkable slope limit)
MAX_RISE, MAX_DROP = 1.0, 10.0   # per step; the ground probe reaches 1.5 up and 10 m down
PROBE_UP = 1.5
MIN_HEAD = 1.2
MIN_CLEAR = 0.15
EDGE_R = 0.12
SLICE = 0.2                      # wall faces are sliced horizontally every SLICE metres
SAMPLE = 0.1                     # and sampled every SAMPLE metres along each slice
CLEAR_CAP = 30                   # decimetres
MERGE = 0.05                     # surfaces closer than this in one column are one surface
REC = np.dtype([('y', '<f4'), ('clear', 'u1'), ('clear_g', 'u1'), ('head', 'u1'), ('flags', 'u1'),
                ('steps', 'u1'), ('steps_g', 'u1'), ('pad', '<u2')])
DIRS = [(1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1)]


def normals(T):
    n = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    a = np.linalg.norm(n, axis=1)
    ok = a > 1e-10
    n[ok] /= a[ok, None]
    return n, ok


# ---------------------------------------------------------------------------------------------
# vertical lines through square centres

def column_hits(T, x0, z0, nx, nz, chunk=200000):
    """All crossings of the vertical lines through square centres with triangles T.
    Returns (col, y, ny, tri_index)."""
    n, ok = normals(T)
    keep = ok & (np.abs(n[:, 1]) > 1e-6)
    idx = np.nonzero(keep)[0]
    outs = []
    for s in range(0, len(idx), chunk):
        ii = idx[s:s + chunk]
        P = T[ii]
        xmin, xmax = P[:, :, 0].min(1), P[:, :, 0].max(1)
        zmin, zmax = P[:, :, 2].min(1), P[:, :, 2].max(1)
        ix0 = np.ceil(xmin / CS - 0.5).astype(np.int64); ix1 = np.floor(xmax / CS - 0.5).astype(np.int64)
        iz0 = np.ceil(zmin / CS - 0.5).astype(np.int64); iz1 = np.floor(zmax / CS - 0.5).astype(np.int64)
        wx = np.maximum(ix1 - ix0 + 1, 0); wz = np.maximum(iz1 - iz0 + 1, 0)
        cnt = wx * wz
        if cnt.sum() == 0:
            continue
        t = np.repeat(np.arange(len(ii)), cnt)
        off = np.arange(cnt.sum()) - np.repeat(np.cumsum(cnt) - cnt, cnt)
        cx = ix0[t] + off % np.maximum(wx[t], 1)
        cz = iz0[t] + off // np.maximum(wx[t], 1)
        px = (cx + 0.5) * CS; pz = (cz + 0.5) * CS
        a = P[t, 0]; b = P[t, 1]; c = P[t, 2]
        # 2D barycentric in xz
        v0x, v0z = c[:, 0] - a[:, 0], c[:, 2] - a[:, 2]
        v1x, v1z = b[:, 0] - a[:, 0], b[:, 2] - a[:, 2]
        v2x, v2z = px - a[:, 0], pz - a[:, 2]
        d00 = v0x * v0x + v0z * v0z; d01 = v0x * v1x + v0z * v1z; d11 = v1x * v1x + v1z * v1z
        d20 = v2x * v0x + v2z * v0z; d21 = v2x * v1x + v2z * v1z
        den = d00 * d11 - d01 * d01
        good = np.abs(den) > 1e-14
        den = np.where(good, den, 1)
        u = (d11 * d20 - d01 * d21) / den; v = (d00 * d21 - d01 * d20) / den
        e = -1e-7
        inside = good & (u >= e) & (v >= e) & (u + v <= 1 - e)
        y = a[:, 1] + u * (c[:, 1] - a[:, 1]) + v * (b[:, 1] - a[:, 1])
        col = (cz - z0) * nx + (cx - x0)
        inb = (cx >= x0) & (cx < x0 + nx) & (cz >= z0) & (cz < z0 + nz)
        m = inside & inb
        outs.append((col[m], y[m], n[ii[t[m]], 1], ii[t[m]]))
    if not outs:
        return np.zeros(0, np.int64), np.zeros(0), np.zeros(0), np.zeros(0, np.int64)
    return tuple(np.concatenate(z) for z in zip(*outs))


# ---------------------------------------------------------------------------------------------
# wall faces sliced into horizontal point sets

def wall_slices(W):
    """Points on steep faces at heights k*SLICE: returns dict k -> (cKDTree on xz, count)."""
    if len(W) == 0:
        return {}
    ymin = W[:, :, 1].min(1); ymax = W[:, :, 1].max(1)
    k0 = np.ceil(ymin / SLICE).astype(np.int64); k1 = np.floor(ymax / SLICE).astype(np.int64)
    cnt = np.maximum(k1 - k0 + 1, 0)
    t = np.repeat(np.arange(len(W)), cnt)
    k = k0[t] + np.arange(cnt.sum()) - np.repeat(np.cumsum(cnt) - cnt, cnt)
    h = k * SLICE
    P = W[t]
    pts = []
    for i, j in ((0, 1), (1, 2), (2, 0)):
        yi, yj = P[:, i, 1], P[:, j, 1]
        cross = ((yi - h) * (yj - h) <= 0) & (yi != yj)
        s = np.where(cross, (h - yi) / np.where(yi != yj, yj - yi, 1), 0)
        q = P[:, i] + (P[:, j] - P[:, i]) * s[:, None]
        pts.append((cross, q))
    # first two crossing points per (tri, slice)
    A = np.where(pts[0][0][:, None], pts[0][1], np.where(pts[1][0][:, None], pts[1][1], pts[2][1]))
    B = np.where(pts[2][0][:, None], pts[2][1], np.where(pts[1][0][:, None], pts[1][1], pts[0][1]))
    anyc = pts[0][0] | pts[1][0] | pts[2][0]
    A, B, k = A[anyc], B[anyc], k[anyc]
    L = np.hypot(B[:, 0] - A[:, 0], B[:, 2] - A[:, 2])
    ns = np.ceil(L / SAMPLE).astype(np.int64) + 1
    r = np.repeat(np.arange(len(A)), ns)
    f = (np.arange(ns.sum()) - np.repeat(np.cumsum(ns) - ns, ns)) / np.maximum(np.repeat(ns, ns) - 1, 1)
    X = A[r, 0] + (B[r, 0] - A[r, 0]) * f
    Z = A[r, 2] + (B[r, 2] - A[r, 2]) * f
    K = k[r]
    order = np.argsort(K, kind='stable')
    X, Z, K = X[order], Z[order], K[order]
    out = {}
    ks, starts = np.unique(K, return_index=True)
    ends = np.r_[starts[1:], len(K)]
    for kk, a, b in zip(ks, starts, ends):
        out[int(kk)] = cKDTree(np.c_[X[a:b], Z[a:b]])
    return out


def nearest_in_band(slices, qx, qz, lo, hi, cap):
    """For query points (qx, qz) with height bands [lo, hi]: distance to the nearest wall point."""
    best = np.full(len(qx), np.inf)
    if not slices or len(qx) == 0:
        return best
    klo = np.ceil(lo / SLICE).astype(np.int64); khi = np.floor(hi / SLICE).astype(np.int64)
    order = np.argsort(klo, kind='stable')
    for k, tree in slices.items():
        m = np.nonzero((klo <= k) & (khi >= k))[0]
        if len(m) == 0:
            continue
        d, _ = tree.query(np.c_[qx[m], qz[m]], k=1, distance_upper_bound=cap)
        best[m] = np.minimum(best[m], d)
    return best


def compute_steps(lev, slices, clear, standable):
    col, y, cx, cz, nx, nz = lev['col'], lev['y'], lev['cx'], lev['cz'], lev['nx'], lev['nz']
    L = len(y)
    steps = np.zeros(L, np.uint8)
    lx = col % nx; lz = col // nx
    key_lv = col * 1e5 + y            # sorted (levels are ordered by column, then height)
    for d, (dx, dz) in enumerate(DIRS):
        tx, tz = lx + dx, lz + dz
        src = np.nonzero((tx >= 0) & (tx < nx) & (tz >= 0) & (tz < nz) & standable)[0]
        tcol = tz[src] * nx + tx[src]
        # the game's ground probe: highest surface in the target square at or below y + PROBE_UP
        j = np.searchsorted(key_lv, tcol * 1e5 + y[src] + PROBE_UP, side='right') - 1
        okj = j >= 0
        okj[okj] = col[j[okj]] == tcol[okj]
        src, j = src[okj], j[okj]
        dy = y[j] - y[src]
        good = standable[j] & (dy <= MAX_RISE) & (dy >= -MAX_DROP)
        src, j = src[good], j[good]
        # wall faces near the line between the centres, inside the body band of the nearer end
        seg = np.hypot(dx, dz) * CS
        blocked = np.zeros(len(src), bool)
        for frac, use_src in ((0.25, True), (0.5, True), (0.5, False), (0.75, False)):
            who = src if use_src else j
            need = clear[who] < seg * (frac if use_src else 1 - frac) + EDGE_R + 1e-6
            if not need.any():
                continue
            qi = np.nonzero(need)[0]
            qx = cx[src[qi]] + dx * CS * frac; qz = cz[src[qi]] + dz * CS * frac
            yy = y[who[qi]]
            dd = nearest_in_band(slices, qx, qz, yy + BAND_LO, yy + BAND_HI, EDGE_R + 0.01)
            blocked[qi] |= dd < EDGE_R
        steps[src[~blocked]] |= np.uint8(1 << d)
    return steps


# ---------------------------------------------------------------------------------------------

def bake(bundle, log=print, extra=None):
    """extra: optional list of colliders.Collider-like records (layer, tris, active, trigger) added on top of
    the bundle's own colliders, e.g. placed objects from research/maps/objects (see overlay.py)."""
    t0 = time.time()
    cs = colliders.collect(bundle, log=log) + list(extra or [])
    solid = [c for c in cs if c.active and not c.trigger and c.layer not in colliders.PLAYER_IGNORES and len(c.tris)]
    G = [c.tris for c in solid if c.layer == colliders.HIT_GROUND]
    if not G:
        raise RuntimeError('no HitGround colliders')
    G = np.concatenate(G)
    S = np.concatenate([c.tris for c in solid])
    nS, okS = normals(S)
    steep = okS & (np.abs(nS[:, 1]) < STEEP)
    W = S[steep]
    nG, okG = normals(G)
    Wg = G[okG & (np.abs(nG[:, 1]) < STEEP)]

    lo = G.reshape(-1, 3).min(0); hi = G.reshape(-1, 3).max(0)
    x0 = int(np.floor(lo[0] / CS)) - 1; z0 = int(np.floor(lo[2] / CS)) - 1
    nx = int(np.floor(hi[0] / CS)) + 2 - x0; nz = int(np.floor(hi[2] / CS)) + 2 - z0
    ncol = nx * nz

    # --- ground surfaces (HitGround, up-facing) and everything solid (for headroom)
    col, y, ny, _ = column_hits(G, x0, z0, nx, nz)
    up = ny > 0
    col, y, ny = col[up], y[up], ny[up]
    o = np.lexsort((y, col)); col, y, ny = col[o], y[o], ny[o]
    # merge near-duplicates within a column (coplanar overlapping faces, shared edges)
    keep = np.ones(len(y), bool)
    keep[1:] = ~((col[1:] == col[:-1]) & (y[1:] - y[:-1] < MERGE))
    # when merging keep the upper one but the steepest-safe normal: take max ny of the run
    run = np.cumsum(keep) - 1
    nyr = np.full(keep.sum(), -np.inf); np.maximum.at(nyr, run, ny)
    yr = np.full(keep.sum(), -np.inf); np.maximum.at(yr, run, y)
    col, y, ny = col[keep], yr, nyr
    L = len(y)

    scol, sy, sny, _ = column_hits(S, x0, z0, nx, nz)
    so = np.lexsort((sy, scol)); scol, sy = scol[so], sy[so]
    # headroom: first solid crossing above y + MERGE in the same column
    key_s = scol * 1e5 + sy            # columns are separated by 1e5 m in this key (heights < 5e4)
    key_l = col * 1e5 + y + MERGE
    pos = np.searchsorted(key_s, key_l, side='right')
    head = np.full(L, np.inf)
    okp = pos < len(sy)
    same = np.zeros(L, bool); same[okp] = scol[pos[okp]] == col[okp]
    head[same] = sy[pos[same]] - y[same]

    # --- clearance
    slices = wall_slices(W)
    cx = (col % nx + x0 + 0.5) * CS; cz = (col // nx + z0 + 0.5) * CS
    clear = nearest_in_band(slices, cx, cz, y + BAND_LO, y + BAND_HI, CLEAR_CAP / 10.0)

    walk = ny >= STEEP
    headok = head >= MIN_HEAD
    start = np.zeros(ncol + 1, np.int64)
    np.add.at(start, col + 1, 1)
    start = np.cumsum(start)
    lev = dict(col=col, y=y, cx=cx, cz=cz, nx=nx, nz=nz)

    clearok = clear >= MIN_CLEAR
    standable = walk & headok & clearok
    steps = compute_steps(lev, slices, clear, standable)
    # the same against HitGround walls only: the leader's own movement code (PlayerControl.WalkUpdate)
    # only tests HitGround; HitWall (world-map slabs) and other layers stop the body through physics only
    if len(Wg) == len(W):
        clear_g, standable_g, steps_g = clear, standable, steps
    else:
        slices_g = wall_slices(Wg)
        clear_g = nearest_in_band(slices_g, cx, cz, y + BAND_LO, y + BAND_HI, CLEAR_CAP / 10.0)
        standable_g = walk & headok & (clear_g >= MIN_CLEAR)
        steps_g = compute_steps(lev, slices_g, clear_g, standable_g)

    def dm(v, cap):
        return np.minimum(np.floor(np.nan_to_num(v, posinf=999) * 10), cap).astype(np.uint8)
    head_dm = dm(head, 255)
    head_dm[~np.isfinite(head)] = 255
    flags = (standable * 1 | walk * 2 | headok * 4 | clearok * 8 | standable_g * 16).astype(np.uint8)

    g = dict(x0=x0, z0=z0, nx=nx, nz=nz, start=start, y=y.astype(np.float32), clear=dm(clear, CLEAR_CAP),
             clear_g=dm(clear_g, CLEAR_CAP), head=head_dm, flags=flags, steps=steps, steps_g=steps_g)
    stats = dict(floor=os.path.basename(bundle), seconds=round(time.time() - t0, 1),
                 colliders=len(cs), solid=len(solid), ground_tris=int(len(G)), wall_tris=int(len(W)),
                 columns=int(ncol), levels=int(L), standable=int(standable.sum()),
                 standable_hitground_only=int(standable_g.sum()),
                 multi_level_columns=int((np.diff(start) > 1).sum()),
                 multi_standable_columns=int((np.bincount(col[standable], minlength=ncol) > 1).sum()),
                 layers=sorted({int(c.layer) for c in solid}),
                 inactive=[c.path for c in cs if not c.active][:20],
                 triggers=sorted({c.path for c in cs if c.trigger})[:20])
    return g, stats


def write_sgrd(path, g):
    with open(path, 'wb') as f:
        f.write(b'SGRD')
        f.write(struct.pack('<HHf4i', 1, 0, CS, g['x0'], g['z0'], g['nx'], g['nz']))
        f.write(struct.pack('<7f', BAND_LO, BAND_HI, MAX_RISE, MAX_DROP, PROBE_UP, MIN_HEAD, MIN_CLEAR))
        f.write(struct.pack('<I', len(g['y'])))
        f.write(g['start'].astype('<u4').tobytes())
        rec = np.zeros(len(g['y']), dtype=REC)
        rec['y'] = g['y']; rec['clear'] = g['clear']; rec['clear_g'] = g['clear_g']; rec['head'] = g['head']
        rec['flags'] = g['flags']; rec['steps'] = g['steps']; rec['steps_g'] = g['steps_g']
        f.write(rec.tobytes())


def read_sgrd(path):
    b = open(path, 'rb').read()
    assert b[:4] == b'SGRD'
    ver, _, cs, x0, z0, nx, nz = struct.unpack_from('<HHf4i', b, 4)
    consts = struct.unpack_from('<7f', b, 28)
    (n,) = struct.unpack_from('<I', b, 56)
    start = np.frombuffer(b, '<u4', nx * nz + 1, 60).astype(np.int64)
    rec = np.frombuffer(b, REC, n, 60 + 4 * (nx * nz + 1))
    out = dict(cs=cs, x0=x0, z0=z0, nx=nx, nz=nz, consts=consts, start=start)
    for k in REC.names:
        out[k] = rec[k].astype(np.float64) if k == 'y' else rec[k]
    return out


def preview(path, g):
    from PIL import Image
    nx, nz, start = g['nx'], g['nz'], g['start']
    cnt = np.diff(start)
    img = np.zeros((nz, nx, 3), np.uint8)
    has = cnt > 0
    # top standable level per column (else top level)
    std = (g['flags'] & 1) > 0
    colof = np.repeat(np.arange(nx * nz), cnt)
    top = np.full(nx * nz, -1)
    li = np.arange(len(g['y']))
    np.maximum.at(top, colof, li)
    tops = np.full(nx * nz, -1)
    np.maximum.at(tops, colof[std], li[std])
    pick = np.where(tops >= 0, tops, top)
    c = pick[has]
    s = std[c]
    cl = g['clear'][c].astype(float) / CLEAR_CAP
    rgb = np.zeros((len(c), 3))
    rgb[:, 0] = np.where(s, 255 * (1 - np.clip(cl * 2, 0, 1)) * 0.9 + 20, 90)
    rgb[:, 1] = np.where(s, 60 + 195 * np.clip(cl * 2, 0, 1), 90)
    rgb[:, 2] = np.where(s, 40, 90)
    multi = (np.bincount(colof[std], minlength=nx * nz) > 1)[has]
    rgb[multi, 2] = 230
    flat = img.reshape(-1, 3)
    flat[has] = rgb.astype(np.uint8)
    img = img[::-1]          # +z up
    im = Image.fromarray(img)
    scale = max(1, min(12, 1200 // max(nx, nz)))
    if scale > 1:
        im = im.resize((nx * scale, nz * scale), Image.NEAREST)
    im.save(path)


def all_floors():
    import glob
    root = r'E:/modgames/setsuna/I.am.Setsuna/SETSUNA_Data/StreamingAssets/x86_64'
    return sorted(p for p in glob.glob(root + '/ma_*/ma_*') if os.path.isfile(p))


def run_one(args):
    bundle, out = args
    name = os.path.basename(bundle)
    try:
        g, st = bake(bundle, log=lambda m: None)
        write_sgrd(os.path.join(out, name + '.sgrd'), g)
        preview(os.path.join(out, name + '.png'), g)
        open(os.path.join(out, name + '.txt'), 'w').write(json.dumps(st) + '\n')
        return name, st
    except Exception as e:
        import traceback
        return name, {'error': '%s: %s' % (type(e).__name__, e), 'trace': traceback.format_exc()[-800:]}


if __name__ == '__main__':
    out = sys.argv[1]
    os.makedirs(out, exist_ok=True)
    files = all_floors() if sys.argv[2:] == ['--all'] else sys.argv[2:]
    if len(files) > 1:
        import multiprocessing as mp
        with mp.Pool(min(8, len(files))) as pool:
            for name, st in pool.imap_unordered(run_one, [(f, out) for f in files]):
                print(name, json.dumps({k: st[k] for k in st if k not in ('inactive', 'triggers', 'trace')}), flush=True)
    else:
        name, st = run_one((files[0], out))
        print(name, json.dumps(st, indent=1))
