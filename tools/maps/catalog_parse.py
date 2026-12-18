"""Decrypt + parse I Am Setsuna parameter files for the map catalog: FloorData, FloorDataMessage,
<scene>Placement. (Separate from placement.py, which another tool owns.)

Layouts mirror the decompiled game (ParameterManager.MakeFloorDataInfo / MakeFloorMessageData,
ObjectPlacementManager.CreatePlacementParameter). All structs are Pack=4 (padding relative to the
struct start), strings are ByValTStr (ASCII, NUL-terminated in a fixed width), bool marshals as 4-byte BOOL.
"""
import struct

KEY = b'8xTD|EgD|b?07QDj'
IV = b'/]s@*CxLzM!9Qd%('


def decrypt(data):
    """ParameterManager.DecryptParameter. A few orphan placement files (no FloorData entry) are stored
    plain; their size isn't a multiple of 16, so they're returned as-is."""
    if len(data) % 16:
        return data
    from Crypto.Cipher import AES
    out = AES.new(KEY, AES.MODE_CBC, IV).decrypt(data)
    return out[:-out[-1]]


class R:
    def __init__(self, b, p=0):
        self.b, self.p, self.base = b, p, p

    def mark(self):
        self.base = self.p

    def align(self):
        self.p = self.base + ((self.p - self.base + 3) & ~3)

    def s(self, n):
        v = self.b[self.p:self.p + n]; self.p += n
        return v.split(b'\0', 1)[0].decode('ascii', 'replace')

    def i(self):
        v = struct.unpack_from('<i', self.b, self.p)[0]; self.p += 4; return v

    def h(self):
        v = struct.unpack_from('<h', self.b, self.p)[0]; self.p += 2; return v

    def f(self):
        v = struct.unpack_from('<f', self.b, self.p)[0]; self.p += 4; return v

    def v3(self):
        return [round(self.f(), 3) for _ in range(3)]


def base_group(r):  # BaseGroupParams, 68 bytes
    return {'id': r.s(20), 'enableFlg': r.s(20), 'invalidFlg': r.s(20), 'minProgress': r.i(), 'maxProgress': r.i()}


def base_obj(r):  # BaseObjectParameters, 60 bytes
    return {'script': r.s(20), 'argument1': r.s(16), 'argument2': r.s(16), 'argument3': r.f(), 'argument4': r.f()}


def mapjump_obj(r):  # MapJumpObjectParams, 136
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'soundName': r.s(20), 'jumpMapName': r.s(16),
         'jumpToTransform': r.s(16), 'collisionType': r.s(8), 'pos': r.v3(), 'rot': r.v3(), 'scale': r.v3(),
         'jumpType': r.h()}
    r.align(); assert r.p - st == 136
    return d


def gimmick_obj(r):  # GimmickObjectParams, 176
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'common': base_obj(r), 'initState': r.s(20), 'pos': r.v3(), 'rot': r.v3(),
         'scale': r.v3(), 'enableConditions': r.h()}
    r.align(); d['noActionTime'] = r.f(); d['enableWait'] = r.f(); d['reactionNumType'] = r.h(); r.align()
    d['reactionRange'] = r.f(); d['reactionAngle'] = r.f()
    assert r.p - st == 176
    return d


def point_obj(r):  # SavePoint / ShiningPoint / ItemBox ObjectParams, 144
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'common': base_obj(r), 'pos': r.v3(), 'rot': r.v3(), 'scale': r.v3(),
         'enableConditions': r.h()}
    r.align(); d['reactionRange'] = r.f(); d['reactionAngle'] = r.f()
    assert r.p - st == 144
    return d


def enemy_group(r):  # EnemyGroup, 152
    return {'common': base_group(r), 'groupScript': r.s(20), 'playBgm': r.s(20), 'battleMoveRange': r.f(),
            'moveRange': r.f(), 'moveCenterPos': r.v3(), 'aimPos': r.v3(), 'respawnOff': r.i(), 'isRarePop': r.i(),
            'memberCount': r.i()}


def enemy_obj(r):  # EnemyObjectParams, 132
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'common': base_obj(r), 'pos': r.v3(), 'rot': r.v3(), 'strengthLv': r.i(),
         'isEncount': r.i(), 'deadType': r.h()}
    r.align(); assert r.p - st == 132
    return d


def npc_obj(r):  # NPCObjectParams, 148
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'common': base_obj(r), 'initState': r.s(20), 'pos': r.v3(), 'rot': r.v3(),
         'enableConditions': r.h()}
    r.align(); d['invalidCol'] = r.i()
    assert r.p - st == 148
    return d


def event_obj(r):  # EventColliderObjectParams, 76
    return {'id': r.s(20), 'script': r.s(20), 'pos': r.v3(), 'rot': r.v3(), 'scale': r.v3()}


def bgm_obj(r):  # BGMColliderObjectParams, 112
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'districtName': r.s(16), 'bgm': r.s(20), 'pos': r.v3(), 'rot': r.v3(),
         'scale': r.v3(), 'soundType': r.h()}
    r.align(); assert r.p - st == 112
    return d


def gcam_obj(r):  # GimmickCameraParams, 112
    r.mark(); st = r.p
    d = {'id': r.s(20), 'uniqueId': r.s(16), 'pos': r.v3(), 'rot': r.v3(), 'scale': r.v3(), 'aimPos': r.v3(),
         'cameraRot': r.v3(), 'distance': r.f(), 'fieldView': r.f(), 'cameraMoveTime': r.f(), 'cameraMoveType': r.h()}
    r.align(); assert r.p - st == 112
    return d


def counted(r):
    return {'common': base_group(r), 'memberCount': r.i()}


# ARRANGETYPE -> (name, group reader, member reader, member count is an int32 after the group?)
SECTIONS = {
    0: ('mapJump', base_group, mapjump_obj, True),
    1: ('gimmick', counted, gimmick_obj, False),
    2: ('itemBox', counted, point_obj, False),
    3: ('savePoint', counted, point_obj, False),
    4: ('shiningPoint', counted, point_obj, False),
    5: ('enemy', enemy_group, enemy_obj, False),
    6: ('npc', lambda r: {'common': base_group(r), 'moveRange': r.f(), 'moveCenterPos': r.v3()}, npc_obj, True),
    7: ('eventCollider', base_group, event_obj, True),
    8: ('bgmCollider', base_group, bgm_obj, True),
    9: ('gimmickCamera', base_group, gcam_obj, True),
}


def parse_placement(b):
    """{section: [{group, members}]} following CreatePlacementParameter; '_end' = bytes consumed."""
    out = {}
    r = R(b)
    while r.p < len(b):
        typ, num = struct.unpack_from('<hh', b, r.p)
        if num <= 0:
            r.p += 4; continue
        if typ == 100:
            break
        name, gread, mread, int_count = SECTIONS[typ]
        r.p += 4
        groups = []
        for _ in range(num):
            g = gread(r)
            if 'common' not in g:
                g = {'common': g}
            n = r.i() if int_count else g['memberCount']
            groups.append({'group': g, 'members': [mread(r) for _ in range(n)]})
        out[name] = groups
    out['_end'] = r.p
    return out


def parse_floor_messages(b, japanese=False):
    """ParameterManager.MakeFloorMessageData, including its id arithmetic. Returns (by message id, districts)."""
    p = 2
    n = struct.unpack_from('<h', b, p)[0]; p += 2
    d, district = {}, {}
    for _ in range(n):
        mid = struct.unpack_from('<i', b, p)[0]; p += 4
        p += 2
        ln = struct.unpack_from('<h', b, p)[0]; p += 2
        if not japanese:
            p += ln
            ln = struct.unpack_from('<h', b, p)[0]; p += 2
        text = b[p:p + ln].decode('utf-16-le', 'replace'); p += ln
        if japanese:
            ln = struct.unpack_from('<h', b, p)[0]; p += 2 + ln
        if mid >= 30000:
            district[mid] = text
            continue
        val = {'name': 'No_data', 'shortName': 'No_data', 'desc': 'No_data'}
        if mid >= 20000:
            mid -= 20000; val['shortName'] = text
        if mid >= 10000:
            mid -= 10000; val['desc'] = text
        else:
            val['name'] = text
        if mid in d:
            val['name'] = d[mid]['name']
        d[mid] = val
    return d, district


def parse_floor_data(b, messages):
    """ParameterManager.MakeFloorDataInfo: int16 count, then per floor MarshalFloorDataInfo (88 bytes),
    2 skipped bytes, and four int16-length ASCII strings (sceneName, switchSceneName, bgm, ambient)."""
    p = 0
    n = struct.unpack_from('<h', b, p)[0]; p += 2
    floors = []
    for _ in range(n):
        r = R(b, p)
        f = {'id': r.s(16), 'switchMinProgress': r.i(), 'switchMaxProgress': r.i(), 'messageId': r.i(),
             'lookAtPos': r.v3(), 'eulerAngles': r.v3(), 'position': r.v3(), 'fieldView': r.f(),
             'lookAtPosDistance': r.f(), 'type': r.h(), 'groundType': r.h(), 'projectionType': r.h()}
        r.align(); f['reverb'] = r.f(); f['farClip'] = r.f()
        assert r.p - p == 88, r.p - p
        p = r.p + 2
        m = messages.get(f['messageId'])
        f['mapName'] = m['name'] if m else None
        f['hiraMapName'] = m['desc'] if m else None
        for k in ('sceneName', 'switchSceneName', 'bgm', 'ambient'):
            ln = struct.unpack_from('<h', b, p)[0]; p += 2
            f[k] = b[p:p + ln].decode('ascii'); p += ln
        floors.append(f)
    assert p == len(b), (p, len(b))
    return floors
