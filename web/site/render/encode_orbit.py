# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Assemble the integrations scene from orbit.py's raw output:
#   python encode_orbit.py RAW_DIR [CORE_W] [TILE_W]
# RAW_DIR holds core.png + core.json (orbit.py core) and plaque/p00..p35.png
# (orbit.py plaque). Writes public/cinema/orbit/core.webp (the cut-out cropped
# to its visible pixels plus a margin, at most CORE_W wide, default 1600),
# src/cinema/orbit-core.json (anchors re-normalised to the crop) and
# public/cinema/orbit/plaque.webp (the 36 turning steps as a 6 x 6 sheet, each
# tile TILE_W wide, default 480). Downscales only. Needs Pillow.
import json
import os
import sys
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
SITE = os.path.join(HERE, '..')
raw = sys.argv[1]
core_w = int(sys.argv[2]) if len(sys.argv) > 2 else 1600
tile_w = int(sys.argv[3]) if len(sys.argv) > 3 else 480
out = os.path.join(SITE, 'public', 'cinema', 'orbit')
os.makedirs(out, exist_ok=True)

# core: crop to the visible pixels
im = Image.open(os.path.join(raw, 'core.png')).convert('RGBA')
meta = json.load(open(os.path.join(raw, 'core.json')))
W, H = im.size
x0, y0, x1, y1 = im.getchannel('A').point(lambda a: 255 if a > 6 else 0).getbbox()
m = int(0.02 * W)
x0, y0, x1, y1 = max(0, x0 - m), max(0, y0 - m), min(W, x1 + m), min(H, y1 + m)
crop = im.crop((x0, y0, x1, y1))
cw, ch = crop.size
if cw > core_w:
    crop = crop.resize((core_w, round(ch * core_w / cw)), Image.LANCZOS)
crop.save(os.path.join(out, 'core.webp'), 'WEBP', quality=82, method=6)
rn = lambda p: [round((p[0] * W - x0) / cw, 4), round((p[1] * H - y0) / ch, 4)]
meta2 = {'w': crop.size[0], 'h': crop.size[1], 'face': [rn(p) for p in meta['face']],
         'M': {'q': [rn(p) for p in meta['M']['q']], 'z': meta['M']['z']}}
json.dump(meta2, open(os.path.join(SITE, 'src', 'cinema', 'orbit-core.json'), 'w'))

# plaque: 36 steps into a 6 x 6 sheet
tiles = [Image.open(os.path.join(raw, 'plaque', f'p{i:02d}.png')).convert('RGBA') for i in range(36)]
tw, th = tiles[0].size
if tw > tile_w:
    tiles = [t.resize((tile_w, round(th * tile_w / tw)), Image.LANCZOS) for t in tiles]
tw, th = tiles[0].size
sheet = Image.new('RGBA', (tw * 6, th * 6), (0, 0, 0, 0))
for i, t in enumerate(tiles):
    sheet.paste(t, ((i % 6) * tw, (i // 6) * th))
sheet.save(os.path.join(out, 'plaque.webp'), 'WEBP', quality=80, method=6)
print('core', crop.size, 'sheet', sheet.size)
