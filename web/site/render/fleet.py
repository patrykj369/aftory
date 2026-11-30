# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Fleet: the kinds of installation Aftory follows, in one set: a cloud tenant
# (a row of racks in a data centre), a customer's server rack and a
# workstation, staged in depth on the right of the frame (the section title
# reads on the left). The camera turns slowly as the page scrolls; each one
# carries its live installation card (customer, version, state, last
# evidence) from the page. They stand for kinds of environment, not hardware
# anyone sells. Usage: python fleet.py OUT [still P | seq N] [scale] [samples]
import sys
import os
sys.path.insert(0, os.path.dirname(__file__))
import base
import lib
import infra
from mathutils import Vector

s = base.setup(floor='#0b0d0b', rough=0.3)
DC = [infra.rack(f'dc{i}', units=7, base=(-3.4 + i * 1.56, 4.8)) for i in range(3)]  # the cloud tenant: racks in a data centre
RK = infra.rack('rk', units=6, base=(1.5, 1.2))
WS = infra.workstation('ws', base=(3.6, -0.3))
M = infra.mats()
# status lights as in the copy: cloud fixed, server affected, workstation stale
for _o, m in RK['oks']:
    b = m.node_tree.nodes['Principled BSDF']
    b.inputs['Emission Color'].default_value = lib.hexrgb('#e8a25a')
wsb = WS['st'].node_tree.nodes['Principled BSDF']
wsb.inputs['Emission Color'].default_value = lib.hexrgb('#8c8f86')

lib.area('key', (-2, -8, 9), (1, 2, 1), (8, 4), 1300, '#f2f4f0')
lib.area('rim', (0, 8, 4), (0, 0, 1), (18, 0.6), 2600, '#dbe6de')
lib.area('fill', (0, -14, 3), (0, 0, 1), (12, 6), 70, '#ffffff')
lib.area('dc_rim', (-1.9, 8.6, 4), (-1.9, 4.8, 1.5), (6, 0.5), 1200, '#d7e4da')
cam = lib.camera((0, -10, 2), (0, 0, 1.1), lens=40, fstop=4.0, focus=None)
cam.data.shift_x = -0.16  # the set sits right; the section title reads on the left


def state(p):
    c = lib.ease(p)
    t = Vector((0.6, 2.0, 1.3))
    cam.location = lib.orbit(t, lib.mix(23.5, 22.0, c), lib.mix(12, 10, c), lib.mix(-20, 0, c))
    lib.look_at(cam, t)
    cam.data.dof.focus_distance = (cam.location - t).length
    lib.set_emit(M['led'], 1.2)
    for R in DC:
        for _o, m in R['oks']:
            lib.set_emit(m, 2.6)
    for _o, m in RK['oks']:
        lib.set_emit(m, 6.0)
    lib.set_emit(WS['st'], 1.2)


def anchors():
    P = lambda v: lib.r4(lib.project([Vector(v)])[0])
    return {'cloud': P((-1.84, 4.2, DC[0]['top'] + 0.3)), 'server': P((1.5, 0.6, RK['top'] + 0.3)), 'ws': P((3.6, -0.5, 2.1))}


base.run('fleet', state, anchors)
