# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Finale: the hero's set again, as the last calm frame: the row of server
# racks with Afi on the first, every evidence light lime (the story's end state is the page's message, not this picture). The
# camera turns slowly round them as the page reaches the end.
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import infra
import afi as afimod
from mathutils import Vector

s = base.setup(1600, 900, floor='#090b09', rough=0.3)
RACKS = [infra.rack(f'rack{i}', units=7, base=(i * 1.56, 0.0)) for i in range(4)]
RK = RACKS[0]
infra.groove_path('pin', [(-9.0, -4.2), (-3.2, -1.6), (-1.0, -1.0), (5.6, -1.0)])
M = infra.mats()
a = afimod.build('afi', lib.satin('afi', '#c9ec72', 0.4))
a.scale = (0.62, 0.62, 0.62)
a.location = (-0.15, -0.05, RK['top'])
a.rotation_euler = (0, 0, math.radians(20))
lib.area('key', (-7, -4, 9), (0, 0, 1.5), (6, 4), 1500, '#f4f6f2')
lib.area('rim', (6, 8, 5), (1, 1, 2), (10, 0.6), 2400, '#cfe8d6')
lib.area('rimL', (-4, 4, 4), (0, 0, 1.6), (0.5, 6), 900, '#dfe8e2')
lib.area('fill', (-2, -14, 5), (0, 0, 1.5), (10, 8), 60, '#ffffff')
cam = lib.camera((0, -14, 3), (1.4, 1.2, 2.2), lens=50, fstop=4.0, focus=a)
cam.data.shift_x = -0.16  # the row sits right; the closing copy reads on the left
FACE = afimod.face_anchor_local()
T = Vector((2.3, 0.0, 1.5))


def state(p):
    e = lib.ease(p)
    cam.location = lib.orbit(T, lib.mix(16.0, 14.0, e), lib.mix(16, 11, e), lib.mix(-20, 12, e))
    lib.look_at(cam, T)
    lib.set_emit(M['path'], 1.6)
    lib.set_emit(M['led'], 1.2)
    for R in RACKS:
        for _o, m in R['oks']:
            lib.set_emit(m, 2.6)


def anchors():
    lib.bpy.context.view_layer.update()
    return {'face': [lib.r4(v) for v in lib.project([a.matrix_world @ q for q in FACE])]}


base.run('finale', state, anchors)
