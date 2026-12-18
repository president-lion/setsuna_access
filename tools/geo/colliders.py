"""Collider extraction for I Am Setsuna floor bundles (UnityPy).

collect(path) -> list of Collider records with world-space triangles. Shared by bake.py.
Layer numbers come from the game's TagManager (mainData): 0 Default, 8 Player, 18 Enemy, 19 NPC,
20 Object, 22 HitGround, 23 HitWall. The PhysicsManager collision matrix says the Player layer collides
with every layer except 1, 2, 4, 5, 8 (TransparentFX, Ignore Raycast, Water, UI, Player).
"""
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

HIT_GROUND, HIT_WALL = 22, 23
PLAYER_IGNORES = {1, 2, 4, 5, 8}          # layers the Player capsule passes through (collision matrix)
TYPES = ('MeshCollider', 'BoxCollider', 'SphereCollider', 'CapsuleCollider', 'TerrainCollider')


class Collider:
    __slots__ = ('name', 'kind', 'layer', 'active', 'trigger', 'convex', 'tris', 'path')

    def __repr__(self):
        return '%s %s L%d %d tris%s%s' % (self.kind, self.name, self.layer, len(self.tris),
                                          '' if self.active else ' INACTIVE', ' trigger' if self.trigger else '')


def _local(tr):
    p, r, s = tr.m_LocalPosition, tr.m_LocalRotation, tr.m_LocalScale
    x, y, z, w = r.x, r.y, r.z, r.w
    R = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    L = np.eye(4)
    L[:3, :3] = R @ np.diag([s.x, s.y, s.z])
    L[:3, 3] = [p.x, p.y, p.z]
    return L


def _world(tr):
    """World matrix and hierarchy path; also whether every GameObject up the chain is active."""
    m = np.eye(4)
    names = []
    active = True
    while tr is not None:
        m = _local(tr) @ m
        go = tr.m_GameObject.read()
        names.append(go.m_Name)
        active = active and bool(go.m_IsActive)
        tr = tr.m_Father.read() if tr.m_Father and tr.m_Father.path_id else None
    return m, '/'.join(reversed(names)), active


def _transform(go):
    for entry in go.m_Component:
        ptr = entry[1] if isinstance(entry, tuple) else getattr(entry, 'component', entry)
        if ptr.type.name == 'Transform':
            return ptr.read()
    return None


_BOX_TRIS = np.array([[0, 2, 1], [1, 2, 3], [4, 5, 6], [5, 7, 6], [0, 1, 4], [1, 5, 4],
                      [2, 6, 3], [3, 6, 7], [0, 4, 2], [2, 4, 6], [1, 3, 5], [3, 7, 5]])


def _box(center, size):
    c = np.array([center.x, center.y, center.z]); h = np.array([size.x, size.y, size.z]) / 2
    V = np.array([[c[0] + sx * h[0], c[1] + sy * h[1], c[2] + sz * h[2]]
                  for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)])
    # index = sx*4 + sy*2 + sz with sx,sy,sz in {0,1}; winding fixed below by outward test
    return V[_BOX_TRIS]


def _sphere_tris(c, r, n=8):
    """Low-poly UV sphere (for clearance only; precise enough at 0.5 m cells)."""
    th = np.linspace(0, np.pi, n + 1); ph = np.linspace(0, 2 * np.pi, 2 * n + 1)
    P = np.array([[[c[0] + r * np.sin(t) * np.cos(p), c[1] + r * np.cos(t), c[2] + r * np.sin(t) * np.sin(p)]
                   for p in ph] for t in th])
    T = []
    for i in range(n):
        for j in range(2 * n):
            a, b, cc, d = P[i, j], P[i + 1, j], P[i + 1, j + 1], P[i, j + 1]
            T.append([a, b, cc]); T.append([a, cc, d])
    return np.array(T)


def _capsule_tris(c, r, h, axis, n=8):
    """Capsule as a sphere-swept segment approximated by spheres along the axis."""
    half = max(h / 2 - r, 0)
    ax = np.zeros(3); ax[axis] = 1
    out = []
    k = max(1, int(np.ceil(2 * half / max(r, 0.05))))
    for t in np.linspace(-half, half, k + 1):
        out.append(_sphere_tris(np.array(c) + ax * t, r, n))
    return np.concatenate(out)


def _outward(T):
    """Make winding consistent so cross(b-a,c-a) points away from the shape's centroid (for primitives)."""
    cen = T.reshape(-1, 3).mean(0)
    n = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    flip = ((T.mean(1) - cen) * n).sum(1) < 0
    T = T.copy()
    T[flip] = T[flip][:, [0, 2, 1]]
    return T


_mesh_cache = {}


def _mesh_tris(ptr):
    key = (id(getattr(ptr, "assets_file", None)), ptr.file_id, ptr.path_id)
    if key in _mesh_cache:
        return _mesh_cache[key]
    h = MeshHandler(ptr.read())
    h.process()
    V = np.array(h.m_Vertices, dtype=np.float64).reshape(-1, 3)
    F = [t for sub in h.get_triangles() for t in sub]
    F = np.array(F, dtype=np.int64).reshape(-1, 3) if F else np.zeros((0, 3), np.int64)
    T = V[F]
    _mesh_cache[key] = T
    return T


DEFAULT_RESOURCES = r'E:/modgames/setsuna/I.am.Setsuna/SETSUNA_Data/Resources/unity default resources'


def collect(path, log=None, default_resources=DEFAULT_RESOURCES):
    # Some floors use Unity's built-in Plane/Cube meshes for colliders (ma_1004_03), which live in
    # 'unity default resources'; load it alongside so those references resolve.
    import os
    env = UnityPy.load(path, default_resources) if os.path.exists(default_resources) else UnityPy.load(path)
    out = []
    _mesh_cache.clear()
    for o in env.objects:
        if o.type.name not in TYPES or o.assets_file is not None and 'unity default resources' in str(getattr(o.assets_file, 'name', '')):
            continue
        try:
            c = o.read()
            go = c.m_GameObject.read()
            tr = _transform(go)
            M, hpath, active = _world(tr)
        except Exception as e:  # pragma: no cover
            if log: log('skip %s %s: %s' % (o.type.name, o.path_id, e))
            continue
        rec = Collider()
        rec.name = go.m_Name; rec.path = hpath; rec.kind = o.type.name; rec.layer = go.m_Layer
        rec.active = active and bool(getattr(c, 'm_Enabled', 1))
        rec.trigger = bool(getattr(c, 'm_IsTrigger', False))
        rec.convex = bool(getattr(c, 'm_Convex', False))
        if o.type.name == 'MeshCollider':
            if not c.m_Mesh or not c.m_Mesh.path_id:
                continue
            try:
                T = _mesh_tris(c.m_Mesh)
            except Exception as e:
                if log: log('mesh of %s unreadable: %s' % (hpath, e))
                continue
        elif o.type.name == 'BoxCollider':
            T = _outward(_box(c.m_Center, c.m_Size))
        elif o.type.name == 'SphereCollider':
            ce = c.m_Center; T = _sphere_tris((ce.x, ce.y, ce.z), c.m_Radius)
        elif o.type.name == 'CapsuleCollider':
            ce = c.m_Center; T = _capsule_tris((ce.x, ce.y, ce.z), c.m_Radius, c.m_Height, c.m_Direction)
        else:
            if log: log('TerrainCollider %s not supported' % hpath)
            T = np.zeros((0, 3, 3))
        if len(T):
            flat = np.c_[T.reshape(-1, 3), np.ones(len(T) * 3)]
            W = (M @ flat.T).T[:, :3].reshape(-1, 3, 3)
            if np.linalg.det(M[:3, :3]) < 0:       # mirrored transform flips winding
                W = W[:, [0, 2, 1]]
            T = W
        rec.tris = T
        out.append(rec)
    return out


if __name__ == '__main__':
    import sys, collections
    for p in sys.argv[1:]:
        cs = collect(p)
        agg = collections.Counter()
        for c in cs:
            agg[(c.kind, c.layer, c.active, c.trigger, c.convex)] += len(c.tris)
        print(p.replace('\\', '/').split('/')[-1], len(cs))
        for k, v in sorted(agg.items()):
            print('   ', k, v)
