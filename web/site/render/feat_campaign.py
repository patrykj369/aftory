# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Campaigns: "Close only what is proven."
# The campaign view (live HTML) on a tall Aftory panel, with the four
# installations it covers around it, each a release module with one socket.
# Seals of runtime evidence dock into three; the fourth socket stays empty with
# a faint waiting light, so the panel's "close as verified" stays blocked. The
# camera circles from the installations to the panel.
# Usage: python feat_campaign.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import module as modmod
import panels
from mathutils import Vector

s = base.setup(floor='#090b0f', rough=0.42)
P = panels.panel('A', w=2.6, h=3.2)
P.location, P.rotation_euler = (0.6, 1.2, 0.0), (math.radians(-4), 0, math.radians(-8))
INST = []
for i, (x, y, r) in enumerate(((-3.1, -0.7, 24), (-2.5, 2.2, 12), (3.3, 2.2, -12), (3.8, -0.7, -24))):
    m = modmod.module(f'c{i}', loc=(x, y), rot=r, n=1)  # one installation, one seal
    m['root'].scale = (0.72, 0.72, 0.72)
    INST.append(m)
SEALS = [modmod.seal(f'cs{i}', 'fixed') for i in range(3)]
FROM = Vector((0.6, -6.0, 5.0))

lib.area('key', (-6, -6, 8), (0, 0, 1), (5, 3), 1100, '#edf1f7')
lib.area('rim', (2, 7, 4), (0, 0, 1), (14, 0.6), 2200, '#d3ddee')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 70, '#ffffff')
lib.area('kick', (7, -2, 1.0), (0, 0, 1), (0.3, 4), 260, '#e3e9f4')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=3.5, focus=None)
cam.data.shift_x = -0.14


def state(p):
    c = lib.ease(p)
    t = Vector((lib.mix(-3.0, 0.5, c), lib.mix(0.6, 1.0, c), lib.mix(0.6, 1.6, c)))
    cam.location = lib.orbit(t, lib.mix(7.5, 12.5, c), lib.mix(22, 10, c), lib.mix(-34, 2, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    for i, m in enumerate(INST):
        x = lib.seg(p, 0.1 + i * 0.13, 0.3 + i * 0.13)
        if i < 3:
            modmod.place_seal(SEALS[i], m, 0, x, FROM)
            lib.set_emit(m['glows'][0], 3.0 * lib.ease(lib.seg(p, 0.3 + i * 0.13, 0.34 + i * 0.13)))
            lib.set_emit(m['edge'], 0.8)
        else:  # nothing arrives: the socket waits, a faint white pulse
            g = m['glows'][0]
            g.node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb('#e4eaf4')
            lib.set_emit(g, 0.6 * (0.5 + 0.5 * math.sin(p * math.pi * 10)) * lib.seg(p, 0.5, 0.6))
            lib.set_emit(m['edge'], 0.4)


def anchors():
    out = {'A': panels.quad(P)}
    for i, m in enumerate(INST):
        out[f's{i}'] = modmod.socket_point(m, 0, 0.3)
    return out


base.run('campaign', state, anchors)
