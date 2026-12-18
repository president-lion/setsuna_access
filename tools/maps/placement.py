"""Parse I Am Setsuna <scene>Placement files (ObjectPlacementManager.CreatePlacementParameter).

Layout = the game's Marshal.PtrToStructure structs (Pack=4, ANSI ByValTStr, 4-byte BOOL), section by
section: int16 ARRANGETYPE, int16 groupCount, then groups. usage: import, or
python -I placement.py <params_dir>  -> prints a summary.
"""
import os
import struct
import sys

KEY = b'8xTD|EgD|b?07QDj'
IV = b'/]s@*CxLzM!9Qd%('

TYPES = {0: 'mapjump', 1: 'gimmick', 2: 'itembox', 3: 'savepoint', 4: 'shiningpoint', 5: 'enemy',
         6: 'npc', 7: 'event', 8: 'bgm', 9: 'gimmickcamera', 100: 'end'}


def decrypt(raw):
    from Crypto.Cipher import AES
    d = AES.new(KEY, AES.MODE_CBC, IV).decrypt(raw)
    pad = d[-1]
    if 1 <= pad <= 16 and d[-pad:] == bytes([pad]) * pad:
        d = d[:-pad]
    return d


class R:
    def __init__(self, b, i=0):
        self.b, self.i = b, i

    def s(self, n):
        raw = self.b[self.i:self.i + n]
        self.i += n
        raw = raw.split(b'\0', 1)[0]
        try:
            return raw.decode('ascii')
        except UnicodeDecodeError:
            return raw.decode('cp932', 'replace')

    def i32(self):
        v = struct.unpack_from('<i', self.b, self.i)[0]; self.i += 4; return v

    def i16(self):
        v = struct.unpack_from('<h', self.b, self.i)[0]; self.i += 2; return v

    def i16p(self):  # short followed by Pack=4 padding when the next field is 4-aligned
        v = self.i16(); self.i += 2; return v

    def f(self):
        v = struct.unpack_from('<f', self.b, self.i)[0]; self.i += 4; return v

    def v3(self):
        return [round(self.f(), 4) for _ in range(3)]

    def bool(self):
        return self.i32() != 0


def group(r):
    return dict(id=r.s(20), enableFlg=r.s(20), invalidFlg=r.s(20), minProgress=r.i32(), maxProgress=r.i32())


def common(r):
    return dict(script=r.s(20), argument1=r.s(16), argument2=r.s(16), argument3=round(r.f(), 4), argument4=round(r.f(), 4))


def mapjump(r):
    return dict(id=r.s(20), uniqueId=r.s(16), soundName=r.s(20), jumpMapName=r.s(16), jumpToTransform=r.s(16),
                collisionType=r.s(8), pos=r.v3(), rot=r.v3(), scale=r.v3(), jumpType=r.i16p())


def gimmick(r):
    return dict(id=r.s(20), uniqueId=r.s(16), common=common(r), initState=r.s(20), pos=r.v3(), rot=r.v3(), scale=r.v3(),
                enableConditions=r.i16p(), noActionTime=round(r.f(), 4), enableWait=round(r.f(), 4),
                reactionNumType=r.i16p(), reactionRange=round(r.f(), 4), reactionAngle=round(r.f(), 4))


def boxlike(r):  # ItemBox / SavePoint / ShiningPoint object params share a layout
    return dict(id=r.s(20), uniqueId=r.s(16), common=common(r), pos=r.v3(), rot=r.v3(), scale=r.v3(),
                enableConditions=r.i16p(), reactionRange=round(r.f(), 4), reactionAngle=round(r.f(), 4))


def enemy(r):
    return dict(id=r.s(20), uniqueId=r.s(16), common=common(r), pos=r.v3(), rot=r.v3(), strengthLv=r.i32(),
                isEncount=r.bool(), deadType=r.i16p())


def npc(r):
    return dict(id=r.s(20), uniqueId=r.s(16), common=common(r), initState=r.s(20), pos=r.v3(), rot=r.v3(),
                enableConditions=r.i16p(), invalidCol=r.bool())


def event(r):
    return dict(id=r.s(20), script=r.s(20), pos=r.v3(), rot=r.v3(), scale=r.v3())


def bgm(r):
    return dict(id=r.s(20), uniqueId=r.s(16), districtName=r.s(16), bgm=r.s(20), pos=r.v3(), rot=r.v3(), scale=r.v3(),
                soundType=r.i16p())


def gcam(r):
    return dict(id=r.s(20), uniqueId=r.s(16), pos=r.v3(), rot=r.v3(), scale=r.v3(), aimPos=r.v3(), cameraRot=r.v3(),
                distance=round(r.f(), 4), fieldView=round(r.f(), 4), cameraMoveTime=round(r.f(), 4), cameraMoveType=r.i16p())


def enemy_group(r):
    g = dict(common=group(r), groupScript=r.s(20), playBgm=r.s(20), battleMoveRange=round(r.f(), 4), moveRange=round(r.f(), 4),
             moveCenterPos=r.v3(), aimPos=r.v3(), respawnOff=r.bool(), isRarePop=r.bool())
    return g, r.i32()


def counted_group(extra=None):
    def fn(r):
        g = dict(common=group(r))
        if extra:
            g.update(extra(r))
        return g, r.i32()
    return fn


def npc_group(r):
    g = dict(common=group(r), moveRange=round(r.f(), 4), moveCenterPos=r.v3())
    return g, r.i32()


# (group reader, member reader). For mapjump/event/npc/bgm/camera the count is an int after the group;
# for gimmick/itembox/savepoint/shiningpoint/enemy it is memberCount, the group's last int: both read the same.
READERS = {
    0: (counted_group(), mapjump),
    1: (counted_group(), gimmick),
    2: (counted_group(), boxlike),
    3: (counted_group(), boxlike),
    4: (counted_group(), boxlike),
    5: (enemy_group, enemy),
    6: (npc_group, npc),
    7: (counted_group(), event),
    8: (counted_group(), bgm),
    9: (counted_group(), gcam),
}


def parse(data):
    out = {}
    r = R(data)
    while r.i < len(data):
        t, n = struct.unpack_from('<hh', data, r.i)
        if t == 100:
            break
        if n <= 0:
            r.i += 4
            continue
        if t not in READERS:
            raise ValueError('unknown ARRANGETYPE %d at %x' % (t, r.i))
        r.i += 4
        gread, mread = READERS[t]
        groups = []
        for _ in range(n):
            g, cnt = gread(r)
            g['members'] = [mread(r) for _ in range(cnt)]
            groups.append(g)
        out[TYPES[t]] = groups
    return out


def load(path):
    raw = open(path, 'rb').read()
    if raw[:2] in (b'\0\0',) and raw[4:7] in (b'MJP', b'MJA'):
        return parse(raw)
    return parse(decrypt(raw))


if __name__ == '__main__':
    d = sys.argv[1]
    for f in sorted(os.listdir(d)):
        if f.endswith('Placement'):
            p = load(os.path.join(d, f))
            print(f, {k: sum(len(g['members']) for g in v) for k, v in p.items()})
