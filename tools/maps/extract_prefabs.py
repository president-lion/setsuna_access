"""Extract gimmick prefab bundles (mg_*, wg_*) from assets.cpk.
usage: python -I extract_prefabs.py <assets.cpk> <out_dir>"""
import os, sys
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import cpk

buf = open(sys.argv[1], 'rb').read()
hdr = cpk.read_utf(buf, 0x10)[0]
toc, content = hdr['TocOffset'], hdr['ContentOffset']
add = min(toc, content) if content else toc
n = 0
for f in cpk.read_utf(buf, toc + 0x10):
    name = '/'.join(x for x in (f.get('DirName'), f.get('FileName')) if x)
    base = name.split('/')[-1]
    if not (base.startswith('mg_') or base.startswith('wg_') or base.startswith('eff_magim')):
        continue
    off = f['FileOffset'] + add
    data = buf[off:off + f['FileSize']]
    if data[:8] == b'CRILAYLA':
        data = cpk.crilayla(data)
    open(os.path.join(sys.argv[2], base), 'wb').write(data)
    n += 1
print('extracted', n)
