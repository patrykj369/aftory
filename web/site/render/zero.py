# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# License "Monumental Zero": what Aftory costs for noncommercial use, as an
# object. A thick zero of brushed graphite metal with chamfered edges stands
# on a low plinth between architectural planes; Afi sits at its foot. As the
# page scrolls the zero turns through a limited angle while a strip of light
# moves across it. The license facts are live text on the page.
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import afi as afimod
from mathutils import Vector

s = base.setup(floor='#090b0f', rough=0.38)
metal = lib.brushed('zero', '#525b69', 0.24, 0.85)
plinth = lib.anodized('plinth', '#12151b', 0.44)
plane = lib.anodized('plane', '#0c0f13', 0.6)

zero = lib.ring_plate('zero', 2.3, 3.4, 0.95, 1.05, 1.3, metal, bevel=0.1)
zero.location = (0, 0, 3.4 + 0.6)
lib.rbox('plinth', (7.0, 3.4, 0.6), (0, 0, 0.3), plinth, bevel=0.06, segs=3)
lib.rbox('plane_l', (0.5, 9.0, 11.0), (-7.5, 3.0, 5.5), plane, bevel=0.04, segs=2)
lib.rbox('plane_back', (24.0, 0.5, 12.0), (2.0, 7.0, 6.0), plane, bevel=0.04, segs=2)
lib.rbox('plane_step', (6.0, 4.0, 0.3), (6.5, 3.0, 0.15), plinth, bevel=0.04, segs=2)
afi_m = lib.satin('afi', '#80b5ff', 0.4)
a = afimod.build('afi', afi_m)
a.scale = (0.9, 0.9, 0.9)
a.location = (2.6, -0.9, 0.6)
a.rotation_euler = (0, 0, math.radians(-12))

lib.area('key', (-6, -7, 9), (0, 0, 3.8), (5, 3), 2600, '#edf1f7')
sweep = lib.area('sweep', (-8, -3, 4), (0, 0, 4), (0.6, 10), 0, '#eff3f9')
lib.area('rim', (5, 5, 8), (0, 0, 3.5), (1.0, 10), 1700, '#d3ddee')
lib.area('fill', (2, -14, 4), (0, 0, 3), (10, 6), 60, '#ffffff')
cam = lib.camera((0, -16, 4), (0, 0, 3.6), lens=45, fstop=4.0, focus=None)
FACE = afimod.face_anchor_local()


def state(p):
    zero.rotation_euler = (0, 0, math.radians(lib.mix(-32, 18, lib.ease(p))))
    w = lib.seg(p, 0.15, 0.85)
    sweep.location = (lib.mix(-9, 9, lib.ease(w)), -5, 5)
    lib.look_at(sweep, (0, 0, 4))
    sweep.data.energy = 1400 * math.sin(math.pi * w)
    c = lib.ease(p)
    t = Vector((lib.mix(1.2, 0.8, c), 0, lib.mix(3.9, 3.6, c)))
    cam.location = lib.orbit(t, lib.mix(22, 19.5, c), lib.mix(8, 12, c), lib.mix(-14, 8, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length


def anchors():
    return {'face': [lib.r4(v) for v in lib.project([a.matrix_world @ q for q in FACE])],
            'zero': lib.r4(lib.project([Vector((0, 0, 7.6))])[0])}


base.run('zero', state, anchors)
