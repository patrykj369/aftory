# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Writes the "aftory" wordmark with Afi behind the "o" as outlined SVG files, so
# it looks the same without Inter installed. Same proportions as the site's
# header (web/site/src/components/Wordmark.tsx and .brand .wm in styles.css).
#   python scripts/wordmark.py      (needs fonttools and brotli; npm ci in web/site)
import json
from pathlib import Path
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

ROOT = Path(__file__).resolve().parent.parent
FONT = ROOT / 'web/site/node_modules/@fontsource-variable/inter/files/inter-latin-wght-normal.woff2'
afi = json.loads((ROOT / 'assets/mascot/afi.json').read_text(encoding='utf8'))
font = instantiateVariableFont(TTFont(FONT), {'wght': 800})
upm = font['head'].unitsPerEm
EM = 200  # px per em in the file
SPACING, AFI, PEEK = -0.045, 0.86, 0.66  # em, from .brand .wm
hhea = font['hhea']
# where the baseline sits in a line box of 1 em, as the browser places it
base = 0.5 + (hhea.ascent + hhea.descent) / 2 / upm
cut = (0.315 - base) * EM                       # Afi is hidden below the top of the "o"
top = (0.315 - PEEK + 0.02 * AFI - base) * EM   # top of Afi's 160 x 160 box

glyphs, cmap = font.getGlyphSet(), font.getBestCmap()
x, d, o_mid = 0.0, [], 0.0
for ch in 'aftory':
    g = glyphs[cmap[ord(ch)]]
    pen = SVGPathPen(glyphs, ntos=lambda v: f'{v:.2f}'.rstrip('0').rstrip('.'))
    k = EM / upm
    g.draw(TransformPen(pen, (k, 0, 0, -k, x, 0)))
    d.append(pen.getCommands())
    adv = g.width * k + SPACING * EM
    if ch == 'o':
        o_mid = x + adv / 2
    x += adv
size = AFI * EM
left = o_mid - size / 2
s = size / 160
y0, y1 = top + 27 * s, 0.215 * EM               # top of Afi, descender of the "y"
pad = 0.02 * EM
box = (-pad, y0 - pad, x - SPACING * EM + 2 * pad, y1 - y0 + 2 * pad)
eyes = ''.join('<rect ' + ' '.join(f'{k}="{v}"' for k, v in a.items()) + '/>' for _t, a in afi['faces']['idle'])
out = ROOT / 'assets/wordmark'
out.mkdir(parents=True, exist_ok=True)
# light text for dark backgrounds, ink text for light ones; one-colour versions for stamps and print
for name, text, body, ink in (('light', '#F2F6FC', '#80B5FF', '#0B1220'), ('dark', '#0B1220', '#2968E8', '#F2F6FC'),
                              ('mono-white', '#FFFFFF', '#FFFFFF', None), ('mono-black', '#000000', '#000000', None)):
    face = f'<g fill="{ink}">{eyes}</g>'
    mask = ''
    if ink is None:  # one colour: the eyes are holes
        mask = f'<mask id="e"><rect width="160" height="160" fill="#fff"/><g fill="#000">{eyes}</g></mask>'
        face = ''
    svg = (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{box[0]:.2f} {box[1]:.2f} {box[2]:.2f} {box[3]:.2f}" role="img" aria-label="aftory">'
           f'<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 --><defs><clipPath id="c"><rect x="{left:.2f}" y="{top:.2f}" width="{size:.2f}" height="{cut - top:.2f}"/></clipPath>{mask}</defs>'
           f'<g clip-path="url(#c)"><g transform="translate({left:.2f} {top:.2f}) scale({s:.4f})"{" mask=\"url(#e)\"" if mask else ""}><path d="{afi["body"]}" fill="{body}"/>{face}</g></g>'
           f'<path fill="{text}" d="{"".join(d)}"/></svg>\n')
    (out / f'aftory-{name}.svg').write_text(svg, encoding='utf8')
    print(name, [round(v, 1) for v in box])
