# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Campaigns: "Close only what is proven."
# The campaign view (live HTML) on a tall Aftory panel, with the four
# installations it covers standing in an arc around it. Three light lime as
# runtime evidence comes in; the fourth sends nothing and stays dark, so the
# panel's "close as verified" stays blocked. The camera circles from the
# installations to the panel.
# Usage: python feat_campaign.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import infra
import panels
from mathutils import Vector

s = base.setup(floor='#0b0d0b', rough=0.3)
P = panels.panel('A', w=2.6, h=3.2)
P.location, P.rotation_euler = (0.6, 1.2, 0.0), (math.radians(-4), 0, math.radians(-8))
INST = []
for i, (x, y) in enumerate(((-4.0, -0.6), (-2.9, 2.6), (4.3, 2.6), (5.2, -0.6))):
    INST.append(infra.rack(f'c{i}', units=4, base=(x, y)))
M = infra.mats()

lib.area('key', (-6, -6, 8), (0, 0, 1), (5, 3), 1100, '#f2f4f0')
lib.area('rim', (2, 7, 4), (0, 0, 1), (14, 0.6), 2200, '#dbe6de')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 70, '#ffffff')
lib.area('kick', (7, -2, 1.0), (0, 0, 1), (0.3, 4), 260, '#e8efe9')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=3.5, focus=None)
cam.data.shift_x = -0.14


def state(p):
    c = lib.ease(p)
    t = Vector((lib.mix(-3.2, 0.5, c), lib.mix(0.8, 1.0, c), lib.mix(1.0, 1.6, c)))
    cam.location = lib.orbit(t, lib.mix(8.0, 10.5, c), lib.mix(14, 8, c), lib.mix(-34, 4, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    lib.set_emit(M['led'], 1.2)
    for i, r in enumerate(INST):
        on = 0 if i == 3 else lib.ease(lib.seg(p, 0.12 + i * 0.13, 0.2 + i * 0.13))
        for _o, m in r['oks']:
            lib.set_emit(m, 2.6 * on)


def anchors():
    out = {'A': panels.quad(P)}
    for i, r in enumerate(INST):
        out[f's{i}'] = lib.r4(lib.project([Vector((r['x'], r['y'] - 0.6, r['top'] + 0.25))])[0])
    return out


base.run('campaign', state, anchors)
