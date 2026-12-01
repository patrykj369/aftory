# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Integrations "Orbital Ecosystem": the parts that the page composes.
#   plaque  one brushed metal plaque turning a full circle about its vertical
#           axis in 36 steps, on a transparent background; the page shows the
#           step that matches each plaque's place on the orbit, so its light
#           changes with its orientation, and draws the integration's symbol
#           and name live on top (no text in textures)
#   core    the release module with every socket proven and Afi behind it,
#           seen slightly from above, as a cut-out (label and face live)
# Usage: python orbit.py OUT plaque|core [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
OUT, WHAT = sys.argv[1], sys.argv[2]
SCALE = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0
SAMPLES = int(sys.argv[4]) if len(sys.argv) > 4 else 24
import bpy
import lib
from mathutils import Vector

os.makedirs(OUT, exist_ok=True)
if WHAT == 'plaque':
    s = lib.reset((int(320 * SCALE), int(240 * SCALE)), SAMPLES)
    s.render.film_transparent = True
    s.render.image_settings.color_mode = 'RGBA'
    m = lib.brushed('plaque', '#727d90', 0.24, 0.75)
    g = lib.matte('engr', '#0d1015', 0.7, 0.2)
    root = bpy.data.objects.new('root', None)
    bpy.context.scene.collection.objects.link(root)
    lib.rbox('plaque', (2.4, 0.16, 1.6), (0, 0, 0), m, bevel=0.12, segs=5).parent = root
    for y in (-0.085, 0.085):  # an engraved border on both faces
        for (sx, sz, x, z) in ((2.0, 0.03, 0, 0.62), (2.0, 0.03, 0, -0.62), (0.03, 1.24, -1.0, 0), (0.03, 1.24, 1.0, 0)):
            lib.rbox(f'b{y}{x}{z}', (sx, 0.012, sz), (x, y, z), g, bevel=0.004, segs=1).parent = root
    # brushed metal shows what it reflects: a broad soft card in front gives the face its sheen
    lib.area('key', (-4, -5, 4), (0, 0, 0), (3, 3), 900, '#edf1f7')
    lib.area('card', (0.6, -12, 1.6), (0, 0, 0), (10, 5), 2600, '#eaeef6')
    lib.area('rim', (4, 3, 2), (0, 0, 0), (1, 4), 500, '#d3ddee')
    lib.area('top', (0, 0, 5), (0, 0, 0), (4, 2), 400, '#ffffff')
    lib.camera((0, -9, 0.9), (0, 0, 0), lens=85)
    for i in (range(36) if len(sys.argv) < 6 else [int(sys.argv[5])]):
        root.rotation_euler = (0, 0, math.radians(i * 10))
        s.render.filepath = os.path.join(OUT, f'p{i:02d}.png')
        bpy.ops.render.render(write_still=True)
else:
    s = lib.reset((int(1200 * SCALE), int(900 * SCALE)), SAMPLES)
    s.render.film_transparent = True
    s.render.image_settings.color_mode = 'RGBA'
    import module as modmod
    import afi as afimod
    MOD = modmod.module('mod', loc=(0.0, 0.0), rot=0)
    for i in range(4):
        sl = modmod.seal(f'seal{i}', 'fixed')
        modmod.place_seal(sl, MOD, i, 1.0, Vector((0, 0, 5)))
        lib.set_emit(MOD['glows'][i], 3.0)
    lib.set_emit(MOD['edge'], 2.2)
    MOD['edge'].node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb('#4f8cff')
    am = lib.satin('afi', '#80b5ff', 0.4)
    a = afimod.build('afi', am)
    a.scale = (0.95, 0.95, 0.95)
    a.location = (-0.3, 1.25, 0.0)
    lib.area('key', (-9, -4, 9), (0, 0, 1), (7, 4), 2200, '#eff3f9')
    lib.area('rim', (8, 9, 4), (0, 0, 1), (10, 0.6), 2400, '#c8d6ef')
    lib.area('rim2', (-8, 9, 4), (0, 0, 1), (10, 0.6), 1400, '#c8d6ef')
    lib.area('fill', (0, -14, 5), (0, 0, 1), (10, 10), 90, '#ffffff')
    cam = lib.camera(lib.orbit((0, 0.3, 0.5), 10, 28, 0), (0, 0.3, 0.5), lens=50)
    mw = a.matrix_world
    bpy.context.view_layer.update()
    face = [lib.r4(p) for p in lib.project([a.matrix_world @ q for q in afimod.face_anchor_local()])]
    lib.save_json(os.path.join(OUT, 'core.json'), {'w': s.render.resolution_x, 'h': s.render.resolution_y, 'face': face, 'M': modmod.label_quad(MOD)})
    s.render.filepath = os.path.join(OUT, 'core.png')
    bpy.ops.render.render(write_still=True)
