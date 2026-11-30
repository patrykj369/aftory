# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Features / Evidence: "Every state has a reason."
# A customer's server and an Aftory panel in one set. The camera starts at the
# server's front, where the runtime check reads the running build; a lime
# pulse runs along the floor to the panel, and the camera follows it until the
# evidence record on the panel (live HTML) fills the view.
# Usage: python feat_evidence.py OUT [still P | seq N] [scale] [samples]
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
RK = infra.rack('srv', units=6, base=(-3.2, 0.6))
P = panels.panel('A', w=3.6, h=2.2)
P.location, P.rotation_euler = (1.6, 1.0, 0.0), (math.radians(-5), 0, math.radians(-14))
ROUTE = [(-2.2, -0.2), (-0.4, -0.6), (1.2, 0.2)]
path_m = lib.emissive('ev_path', '#D1EE91', 0.0)
infra.groove_path('ev', ROUTE, mat=path_m)
pulse_m = lib.emissive('ev_pulse', '#D1EE91', 9.0)
pulse = lib.rbox('pulse', (0.34, 0.1, 0.05), (0, 0, -50), pulse_m, bevel=0.02, segs=2)
M = infra.mats()

lib.area('key', (-6, -5, 8), (0, 0, 1), (5, 3), 1100, '#f2f4f0')
lib.area('rim', (0, 6, 3.5), (0, 0, 1), (12, 0.6), 2000, '#dbe6de')
lib.area('kick', (6, -1, 1.0), (0, 0, 1), (0.3, 4), 220, '#e8efe9')
lib.area('fill', (0, -12, 3), (0, 0, 1), (10, 6), 70, '#ffffff')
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
    t = Vector((lib.mix(-3.0, 1.4, c), lib.mix(0.2, 1.0, c), lib.mix(1.3, 1.15, c)))
    cam.location = lib.orbit(t, lib.mix(6.5, 7.4, c), lib.mix(10, 6, c), lib.mix(18, -6, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    lib.set_emit(M['led'], 1.2)
    for _o, m in RK['oks']:
        lib.set_emit(m, 2.6 * lib.ease(lib.seg(p, 0.05, 0.15)))
    x = lib.seg(p, 0.15, 0.6)
    if 0 < x < 1:
        v, dv = along(ROUTE, x)
        pulse.location = v
        pulse.rotation_euler = (0, 0, math.atan2(dv.y, dv.x))
    else:
        pulse.location = (0, 0, -50)
    lib.set_emit(path_m, 1.4 * lib.ease(lib.seg(p, 0.2, 0.62)))


def anchors():
    return {'A': panels.quad(P), 'src': lib.r4(lib.project([Vector((-2.5, 0.0, 1.4))])[0])}


base.run('evidence', state, anchors)
