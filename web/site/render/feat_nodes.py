# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Installed base: "Nodes, not just customers."
# One customer installation, four nodes as four compact servers in a row,
# each with its own status light (from the copy: fixed, affected, stale,
# unknown). The camera tracks low along them; the Aftory panel behind shows
# the same installation as a topology (live HTML). The unknown node stays
# dark: a neighbour's evidence never stands in for it.
# Usage: python feat_nodes.py OUT [still P | seq N] [scale] [samples]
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
STATES = ['fixed', 'affected', 'stale', 'unknown']
COL = {'fixed': ('#b8e35f', 2.6), 'affected': ('#e8a25a', 2.6), 'stale': ('#8c8f86', 1.0), 'unknown': ('#000000', 0.0)}
NODES = []
for i, st in enumerate(STATES):
    x = -3.3 + i * 2.2
    r = infra.rack(f'n{i}', units=2, base=(x, -1.2))
    for _o, m in r['oks']:
        b = m.node_tree.nodes['Principled BSDF']
        b.inputs['Emission Color'].default_value = lib.hexrgb(COL[st][0] if st != 'unknown' else '#D1EE91')
    NODES.append((r, st))
P = panels.panel('A', w=4.6, h=2.6)
P.location, P.rotation_euler = (0.2, 3.6, 0.0), (math.radians(-4), 0, 0)
M = infra.mats()

lib.area('key', (-6, -6, 8), (0, 0, 1), (5, 3), 1100, '#f2f4f0')
lib.area('rim', (0, 7, 3.5), (0, 0, 1), (14, 0.6), 2200, '#dbe6de')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 70, '#ffffff')
lib.area('kick', (7, -2, 1.0), (0, 0, 1), (0.3, 4), 220, '#e8efe9')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=3.5, focus=None)
cam.data.shift_x = -0.14


def state(p):
    c = lib.ease(p)
    t = Vector((lib.mix(-3.4, 0.4, c), lib.mix(-1.0, 1.4, c), lib.mix(0.6, 0.9, c)))
    cam.location = lib.orbit(t, lib.mix(5.6, 13.0, c), lib.mix(9, 15, c), lib.mix(-28, 4, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    lib.set_emit(M['led'], 1.2)
    for i, (r, st) in enumerate(NODES):
        on = lib.ease(lib.seg(p, 0.08 + i * 0.12, 0.18 + i * 0.12))
        for _o, m in r['oks']:
            lib.set_emit(m, COL[st][1] * on)


def anchors():
    out = {'A': panels.quad(P)}
    for i, (r, st) in enumerate(NODES):
        out[f'n{i}'] = lib.r4(lib.project([Vector((r['x'], r['y'] - 0.6, r['top'] + 0.25))])[0])
    return out


base.run('nodes', state, anchors)
