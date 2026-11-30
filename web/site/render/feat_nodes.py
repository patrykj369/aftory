# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Installed base: "Nodes, not just customers."
# The release module with four sockets, one per node of one customer
# installation. Runtime evidence arrives as seals in the colour of each node's
# state (from the copy: fixed, affected, stale); the fourth socket stays empty,
# unknown: a neighbour's evidence never stands in for it. The camera pulls back
# from the module to the Aftory panel, which shows the same installation as a
# topology (live HTML). The module's label is live HTML too.
# Usage: python feat_nodes.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import module as modmod
import panels
from mathutils import Vector

s = base.setup(floor='#0b0d0b', rough=0.42)
STATES = ['fixed', 'affected', 'stale', 'unknown']
GLOW = {'fixed': ('#b8e35f', 3.0), 'affected': ('#e8a25a', 2.6), 'stale': ('#8c8f86', 0.8), 'unknown': ('#000000', 0.0)}
MOD = modmod.module('mod', loc=(0.4, -1.0), rot=0)
SEALS = [modmod.seal(f'seal{i}', st) if st != 'unknown' else None for i, st in enumerate(STATES)]
FROM = [Vector((-6, -3, 3)), Vector((-2, 5, 4)), Vector((6, 3, 3.5)), None]
for g, st in zip(MOD['glows'], STATES):
    g.node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb(GLOW[st][0])
P = panels.panel('A', w=4.6, h=2.6)
P.location, P.rotation_euler = (0.6, 3.0, 0.0), (math.radians(-4), 0, 0)

lib.area('key', (-6, -6, 8), (0, 0, 1), (5, 3), 1100, '#f2f4f0')
lib.area('rim', (0, 7, 3.5), (0, 0, 1), (14, 0.6), 2200, '#dbe6de')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 70, '#ffffff')
lib.area('kick', (7, -2, 1.0), (0, 0, 1), (0.3, 4), 220, '#e8efe9')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=3.5, focus=None)
cam.data.shift_x = -0.16


def state(p):
    c = lib.ease(p)
    t = Vector((lib.mix(0.2, 0.6, c), lib.mix(-1.0, 1.2, c), lib.mix(0.35, 1.0, c)))
    cam.location = lib.orbit(t, lib.mix(5.4, 11.5, c), lib.mix(34, 14, c), lib.mix(-22, 4, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    for i, st in enumerate(STATES):
        x = lib.seg(p, 0.06 + i * 0.1, 0.26 + i * 0.1)
        if SEALS[i]:
            modmod.place_seal(SEALS[i], MOD, i, x, FROM[i])
        lib.set_emit(MOD['glows'][i], GLOW[st][1] * lib.ease(lib.seg(p, 0.26 + i * 0.1, 0.3 + i * 0.1)))
    lib.set_emit(MOD['edge'], 0.8)


def anchors():
    out = {'A': panels.quad(P), 'M': modmod.label_quad(MOD)}
    for i in range(4):
        out[f'n{i}'] = modmod.socket_point(MOD, i, 0.05)
    return out


base.run('nodes', state, anchors)
