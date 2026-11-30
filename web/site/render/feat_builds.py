# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Release registry: "Same version. Different build."
# Two product panels stand in the set like an open book: release 4.2.1 as
# build-431 and as build-432. The page shows Aftory's release view on each
# (live HTML on the screen quads). The camera comes round from the front to a
# low angle along the gap, so the two digests sit one behind the other and do
# not line up. Usage: python feat_builds.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import panels
from mathutils import Vector

s = base.setup(floor='#090b0f', rough=0.3)
A = panels.panel('A')
B = panels.panel('B')
A.location, A.rotation_euler = (-1.85, 0.2, 0.0), (math.radians(-6), 0, math.radians(16))
B.location, B.rotation_euler = (1.85, 0.2, 0.0), (math.radians(-6), 0, math.radians(-16))
lib.rbox('plinth', (8.6, 3.0, 0.08), (0, 0.4, 0.04), lib.anodized('plinth', '#0f1218', 0.42), bevel=0.02, segs=2)

lib.area('key', (-6, -4, 8), (0, 0, 1), (5, 3), 1300, '#edf1f7')
lib.area('top', (0, 0.6, 6.5), (0, 0.6, 0), (9, 0.35), 700, '#e4eaf4')
lib.area('rim', (0, 6, 3.2), (0, 0, 1), (12, 0.6), 2200, '#d3ddee')
lib.area('kickR', (6.5, 0.5, 1.0), (0, 0, 1), (0.3, 4), 160, '#e3e9f4')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 80, '#ffffff')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=4.0, focus=None)
cam.data.shift_x = -0.17  # the panels sit right of centre, the copy reads in the dark left third


def state(p):
    c = lib.ease(p)
    t = Vector((lib.mix(0, -0.6, c), 0.2, lib.mix(1.15, 1.2, c)))
    cam.location = lib.orbit(t, lib.mix(13.9, 10.2, c), lib.mix(10, 6, c), lib.mix(0, -38, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - Vector((-1.85, 0.2, 1.1))).length


def anchors():
    return {'A': panels.quad(A), 'B': panels.quad(B)}


base.run('builds', state, anchors)
