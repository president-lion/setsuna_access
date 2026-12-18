"""Dump a floor bundle's solid collider triangles for the C# WalkGrid comparison test.

usage: python -I dump_tris.py <out_dir> <floor bundle> [...]
Writes <out_dir>/<floor>.tris: i32 count, then count x (9 f32 corners, u8 ground flag). Same selection as bake.py.
"""
import os, struct, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import colliders

out = sys.argv[1]
for bundle in sys.argv[2:]:
    cs = colliders.collect(bundle)
    solid = [c for c in cs if c.active and not c.trigger and c.layer not in colliders.PLAYER_IGNORES and len(c.tris)]
    T = np.concatenate([c.tris for c in solid]).astype('<f4')
    G = np.concatenate([np.full(len(c.tris), c.layer == colliders.HIT_GROUND, np.uint8) for c in solid])
    with open(os.path.join(out, os.path.basename(bundle) + '.tris'), 'wb') as f:
        f.write(struct.pack('<i', len(T)))
        for t, g in zip(T.reshape(len(T), 9), G):
            f.write(t.tobytes()); f.write(bytes([g]))
    print(os.path.basename(bundle), len(T), int(G.sum()))
