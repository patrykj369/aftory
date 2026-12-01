# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Finale: the last calm frame. The release module of 4.2.1: three sockets hold
# blue evidence seals, the fourth stays empty with a slow waiting light. Afi
# stands beside it on the floor. The module's label is live HTML from the page.
# The camera turns slowly round them as the page reaches the end.
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import module as modmod
import afi as afimod
from mathutils import Vector

s = base.setup(1600, 900, floor='#08090c', rough=0.46)
MOD = modmod.module('mod', loc=(1.4, 0.2), rot=-6)
# Three installations proved the fix; the fourth has sent nothing yet. The finale
# shows both: the module is not complete, and the gap stays visible (an empty
# socket with a slow waiting light), never painted over as "all green".
SEALS = [modmod.seal(f'seal{i}', 'fixed') for i in range(3)]
GAP = 3
a = afimod.build('afi', lib.satin('afi', '#80b5ff', 0.4))
a.scale = (0.95, 0.95, 0.95)
a.location = (0.9, 1.7, 0.0)
a.rotation_euler = (0, 0, math.radians(-4))
lib.area('key', (-1, -4, 9), (1.2, 0.2, 0.4), (3, 2), 700, '#eff3f9')
lib.area('rim', (6, 8, 5), (1, 1, 2), (10, 0.6), 1200, '#c8d6ef')
lib.area('rimL', (-2, 5, 3), (1, 0.5, 0.6), (0.5, 3), 260, '#d8e0ef')
lib.area('fill', (-2, -14, 5), (0, 0, 1.5), (10, 8), 60, '#ffffff')
cam = lib.camera((0, -14, 3), (1.0, 0.0, 0.45), lens=50, fstop=4.0, focus=a)
cam.data.shift_x = -0.16  # the row sits right; the closing copy reads on the left
FACE = afimod.face_anchor_local()
T = Vector((1.0, 0.0, 0.45))


def state(p):
    e = lib.ease(p)
    cam.location = lib.orbit(T, lib.mix(9.8, 9.0, e), lib.mix(30, 22, e), lib.mix(-22, 4, e))
    lib.look_at(cam, T)
    for i, sl in enumerate(SEALS):
        modmod.place_seal(sl, MOD, i, 1.0, Vector((0, 0, 5)))
        lib.set_emit(MOD['glows'][i], 3.0)
    g = MOD['glows'][GAP]
    g.node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb('#e3e9f4')
    lib.set_emit(g, 0.5 + 0.35 * math.sin(p * math.pi * 6) ** 2)
    # the front edge stays white: the release is not proven everywhere yet
    lib.set_emit(MOD['edge'], 1.4)
    MOD['edge'].node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb('#e3e9f4')


def anchors():
    lib.bpy.context.view_layer.update()
    out = {'face': [lib.r4(v) for v in lib.project([a.matrix_world @ q for q in FACE])], 'M': modmod.label_quad(MOD)}
    for i in range(4):
        out[f's{i}'] = modmod.socket_point(MOD, i, 0.05)
    return out


base.run('finale', state, anchors)
