# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Record the hero's encoded framing tracks in src/cinema/hero-tracks.json, from
# what is in public/cinema/hero/<track>/poster-<width>.webp. Track folders:
# base (16:9), a239 (21:9), a356 (32:9). Run after encode_hero.sh.
import json
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.join(HERE, '..', 'public', 'cinema', 'hero')
ASPECT = {'base': 1.7778, 'a239': 2.39, 'a356': 3.56}
out = []
for d, a in ASPECT.items():
    p = os.path.join(ROOT, d)
    if not os.path.isdir(p):
        continue
    ws = sorted(int(m.group(1)) for f in os.listdir(p) if (m := re.fullmatch(r'poster-(\d+)\.webp', f)))
    need = ('end-{}.webp', 'end-{}.avif', 'poster-{}.avif', 'intro-{}.mp4', 'intro-{}.webm')
    ws = [w for w in ws if all(os.path.exists(os.path.join(p, n.format(w))) for n in need)]
    if ws:
        out.append({'aspect': a, 'dir': d, 'widths': ws})
json.dump(out, open(os.path.join(HERE, '..', 'src', 'cinema', 'hero-tracks.json'), 'w'), separators=(',', ':'))
print(out)
