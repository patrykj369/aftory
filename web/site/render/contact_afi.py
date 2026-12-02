# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Afi alone on a transparent film, for the contact button in the page corner:
# the same satin Afi and studio light as the hero, seen a little from above
# and from the right so the body reads as 3D. The face is not rendered; the
# page draws the eyes live on top (they follow the pointer) using the three
# face points this script writes next to the image.
#   blender-python contact_afi.py <out.png> <out.json> [size] [samples]
import math
import sys
import bpy
from mathutils import Vector
import lib
import afi as afimod

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else sys.argv[1:]
out_png, out_json = args[0], args[1]
size = int(args[2]) if len(args) > 2 else 512
samples = int(args[3]) if len(args) > 3 else 96

s = lib.reset((size, size), samples)
s.render.film_transparent = True
s.render.image_settings.color_mode = 'RGBA'

m = lib.satin('afi', '#80b5ff', 0.4)
o = afimod.build('afi', m)
o.rotation_euler = (0, 0, math.radians(0))

lib.area('key', (-4, -5, 6), (0, 0, 0.5), (3, 2), 640, '#eff3f9')
lib.area('rim', (3, 4, 3), (0, 0, 0.6), (5, 0.5), 700, '#c8d6ef')
lib.area('fill', (2, -7, 1.5), (0, 0, 0.5), (6, 5), 14, '#ffffff')
lib.area('rimL', (-3, 3, 2.5), (0, 0, 0.6), (0.4, 4), 260, '#d8e0ef')

target = (0, 0, 0.47)
lib.camera(lib.orbit(target, 3.9, 11, 0), target, lens=85)
bpy.context.view_layer.update()

mw = o.matrix_world
face = lib.project([mw @ p for p in afimod.face_anchor_local()])
lib.save_json(out_json, {'size': size, 'face': [[round(p[0], 5), round(p[1], 5)] for p in face]})
s.render.filepath = out_png
bpy.ops.render.render(write_still=True)
