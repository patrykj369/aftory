# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Evidence: "Every state has a reason."
# The release module (4.2.1, live label from the page) and an Aftory panel in
# one set. Runtime evidence from a customer's installation arrives as a seal
# that arcs in and docks into the module's first socket; the socket and the
# front edge turn blue. The camera then moves to the panel, where the evidence
# record (live HTML) fills the view.
# Usage: python feat_evidence.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import panels
import module as modmod
from mathutils import Vector

s = base.setup(floor='#090b0f', rough=0.42)
MOD = modmod.module('mod', loc=(2.2, -0.8), rot=-8)
SEAL = modmod.seal('seal', 'fixed')
START = Vector((-5.0, -2.5, 3.2))
P = panels.panel('A', w=3.6, h=2.2)
P.location, P.rotation_euler = (0.6, 2.4, 0.0), (math.radians(-5), 0, math.radians(-6))

lib.area('key', (-2, -3, 9), (1.4, 0.6, 0.5), (4, 3), 900, '#edf1f7')
lib.area('rim', (0, 6, 3.5), (0, 0, 1), (12, 0.6), 2000, '#d3ddee')
lib.area('kick', (6, -1, 1.0), (0, 0, 1), (0.3, 4), 220, '#e3e9f4')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 70, '#ffffff')
lib.area('top', (0.6, 1.0, 5), (2.2, -0.8, 0), (3, 2), 160, '#ffffff')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=3.2, focus=None)
cam.data.shift_x = -0.12


def along(pts, x):
    v = [Vector((a, b, 0.035)) for a, b in pts]
    L = [(q - p).length for p, q in zip(v, v[1:])]
    d = x * sum(L)
    for (p, q), l in zip(zip(v, v[1:]), L):
        if d <= l:
            return p.lerp(q, d / l), q - p
        d -= l
    return v[-1], v[-1] - v[-2]


def state(p):
    c = lib.ease(p)
    t = Vector((lib.mix(1.6, 0.9, c), lib.mix(-0.6, 2.2, c), lib.mix(0.45, 1.2, c)))
    cam.location = lib.orbit(t, lib.mix(6.4, 7.8, c), lib.mix(30, 8, c), lib.mix(-12, 4, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    x = lib.seg(p, 0.08, 0.42)
    modmod.place_seal(SEAL, MOD, 0, x, START)
    on = lib.ease(lib.seg(p, 0.42, 0.5))
    lib.set_emit(MOD['glows'][0], 3.0 * on)
    lib.set_emit(MOD['edge'], 0.8 + 1.4 * on)
    MOD['edge'].node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb('#e4eaf4' if on < 0.5 else '#4f8cff')


def anchors():
    return {'A': panels.quad(P), 'M': modmod.label_quad(MOD), 'src': modmod.socket_point(MOD, 0)}


base.run('evidence', state, anchors)
