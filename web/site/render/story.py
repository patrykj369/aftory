# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Story "forty days": the hero set (a row of server racks with Afi) widens
# into the customer's three installations and the Aftory console standing in
# the set. The console's screen is left dark here: the page lays Aftory's live
# installed-base view on it (anchor P, four corners per frame), with the
# states from src/demo/story.ts. This file only shows the physical side:
# where the release travels, where evidence comes back from, and the status
# lights of the machines.
#
#   0.00-0.20  pull back from the hero (the customer's server room); the
#              data centre row (the cloud installation), the workstation and
#              the console come into view; the lights go back to day 0
#   day 0      4.2.1 is published: the console, nothing known yet
#   day 2      the pipeline ships it: white pulses run to all three
#   day 5      runtime evidence runs back to the console; blue on arrival
#   day 9      a change on the server: it goes back to 4.2.0 (amber)
#   day 40     the workstation's evidence runs out (its light dims)
#   end        wide: published to three, confirmed on one
#
# Every frame is a pure function of p in [0, 1]. Usage:
#   python story.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import math
HERE = os.path.dirname(__file__)
sys.path.insert(0, HERE)
OUT = sys.argv[1]
MODE = sys.argv[2] if len(sys.argv) > 2 else 'still'
ARG = float(sys.argv[3]) if len(sys.argv) > 3 else 0.0
SCALE = float(sys.argv[4]) if len(sys.argv) > 4 else 0.5
SAMPLES = int(sys.argv[5]) if len(sys.argv) > 5 else 16
sys.argv = [sys.argv[0], OUT, 'none', str(SCALE * 0.75), str(SAMPLES)]  # 1440x810 at scale 1
import hero as H  # noqa: E402
import bpy  # noqa: E402
import lib  # noqa: E402
import infra  # noqa: E402
import panels  # noqa: E402
from mathutils import Vector  # noqa: E402

afi, cam, RACKS = H.afi, H.cam, H.RACKS
M = infra.mats()

# ---------------------------------------------------------------- the wider set
WS = infra.workstation('ws', base=(-5.6, 1.0))
# the cloud installation: a row of racks in a data centre, further back
CLOUD = [infra.rack(f'dc{i}', units=7, base=(4.2 + i * 1.56, 4.8)) for i in range(3)]
CON = panels.panel('console', w=5.0, h=2.9, t=0.16)
CON.location = (-4.4, 6.4, 0.0)
CON.rotation_euler = (math.radians(-4), 0, math.radians(12))
# routes (floor x, y); the hero already has IN (origin -> rack) and OUT (rack -> cloud)
white_m = lib.emissive('path_dist', '#e4eaf4', 0.0)
R_WS = [(-3.2, -1.6), (-4.05, -0.9), (-4.05, 0.05)]
R_CON = [(0.8, 0.75), (0.8, 3.6), (-4.1, 5.6)]
R_DC = [(5.6, -1.0), (7.6, 1.0), (7.6, 3.9), (5.8, 3.9)]
P_DC = infra.groove_path('pdc', R_DC)
P_WS = infra.groove_path('pws', R_WS, mat=lib.emissive('path_ws', '#e4eaf4', 0.0))
P_CON = infra.groove_path('pcon', R_CON, mat=lib.emissive('path_con', '#80b5ff', 0.0))
R_IN = [(-9.0, -4.2), (-3.2, -1.6), (-1.0, -1.0), (5.6, -1.0)]
NEW = [o for o in bpy.data.objects if o.name.startswith(('ws_', 'console', 'pws_', 'pcon_', 'dc', 'pdc_'))]

pulse_w = lib.emissive('pulse_w', '#edf1f8', 9.0)
pulse_l = lib.emissive('pulse_l', '#80b5ff', 9.0)


def pulse(name, mat):
    o = lib.rbox(name, (0.34, 0.1, 0.05), (0, 0, -50), mat, bevel=0.02, segs=2)
    o.rotation_mode = 'XYZ'
    return o


DIST = {k: pulse('pd_' + k, pulse_w) for k in ('server', 'cloud', 'ws')}
EVID = {k: pulse('pe_' + k, pulse_l) for k in ('server', 'cloud', 'ws')}

# routes as 3D polylines (z just above the floor; the cloud adds the beam)
def poly(pts, z=0.035):
    return [Vector((x, y, z)) for x, y in pts]


ROUTE_DIST = {
    'server': poly(R_IN[:3]),
    'cloud': poly(R_IN) + poly(R_DC[1:]),
    'ws': poly(R_IN[:2]) + poly(R_WS[1:]),
}
ROUTE_EVID = {
    'cloud': list(reversed(poly(R_DC))) + [Vector((5.6, -1.0, 0.035)), Vector((0.8, -1.0, 0.035))] + poly(R_CON),
    'server': poly(R_CON),
    'ws': list(reversed(poly(R_WS))) + poly(R_IN[1:3]) + poly(R_CON),
}


def along(pts, x):
    """Point and heading at fraction x of a polyline's length."""
    L = [(b - a).length for a, b in zip(pts, pts[1:])]
    d = max(0.0, min(1.0, x)) * sum(L)
    for (a, b), l in zip(zip(pts, pts[1:]), L):
        if d <= l or l == L[-1] and b == pts[-1]:
            f = d / l if l else 0
            return a.lerp(b, min(1, f)), (b - a)
        d -= l
    return pts[-1], pts[-1] - pts[-2]


def place_pulse(o, pts, x):
    if x <= 0 or x >= 1:
        o.location = (0, 0, -50)
        return
    v, dv = along(pts, x)
    o.location = v
    if abs(dv.z) > abs(dv.x) + abs(dv.y):
        o.rotation_euler = (0, math.radians(90), 0)
    else:
        o.rotation_euler = (0, 0, math.atan2(dv.y, dv.x))


# ---------------------------------------------------------------- lights for the wider set
SETL = [lib.area('set_key', (-4, -6, 16), (-1, 3, 0), (20, 14), 800, '#edf1f7'),
        lib.area('set_rim', (-2, 14, 6), (-1, 3, 1), (22, 0.8), 2600, '#cfdaec'),
        lib.area('con_key', (-8, 2, 5), (-4.4, 6.4, 1.5), (3, 2), 260, '#eaeef6')]
SET_E = [o.data.energy for o in SETL]
warm = lib.area('warm', (3.0, -4.0, 3.5), (2.3, 0, 1.4), (4, 3), 0, '#f2c493')
HERO_L = [bpy.data.objects[n] for n in ('kick', 'rim', 'fill', 'rimL')]
dc_rim = lib.area('dc_rim', (5.8, 8.5, 4), (5.8, 4.8, 1.5), (7, 0.5), 0, '#cfdaec')
HERO_E = [o.data.energy for o in HERO_L]

# ---------------------------------------------------------------- states (mirror of src/demo/story.ts)
KEYS = ('cloud', 'server', 'ws')
BEATS = [('unknown',) * 3, ('pending',) * 3, ('fixed',) * 3, ('fixed', 'affected', 'fixed'), ('fixed', 'affected', 'stale')]
# when each beat becomes true in the picture (same table as Hero.tsx SWITCH)
SWITCH = [[0.22, 0.22, 0.22], [0.47, 0.48, 0.49], [0.64, 0.652, 0.664], [0.79, 0.79, 0.79], [0.88, 0.88, 0.88]]
COL = {'pending': ('#e4eaf4', 1.6), 'fixed': ('#4f8cff', 2.6), 'affected': ('#eef3fb', 2.6), 'stale': ('#7d8ca6', 1.0), 'unknown': ('#000000', 0.0)}


def state_at(p, i):
    st = BEATS[0][i]
    for k, b in enumerate(BEATS):
        if p >= SWITCH[k][i]:
            st = b[i]
    return st


def set_status(mat, st, mixin=1.0):
    c, e = COL[st]
    b = mat.node_tree.nodes['Principled BSDF']
    b.inputs['Emission Color'].default_value = lib.hexrgb(c if st != 'unknown' else '#80b5ff')
    b.inputs['Emission Strength'].default_value = e * mixin


def track(p, keys):
    if p <= keys[0][0]:
        return keys[0][1]
    for (p0, v0), (p1, v1) in zip(keys, keys[1:]):
        if p <= p1:
            x = lib.ease((p - p0) / (p1 - p0)) if p1 > p0 else 1
            return tuple(a + (b - a) * x for a, b in zip(v0, v1))
    return keys[-1][1]


HOME = (0.8, 2.4, 1.8, 27.0, 19, 6, 0.0)
CONC = (-4.3, 6.0, 1.5, 13.0, 10, 14, -0.2)  # the console sits right; the day's caption reads on the left
CAM = [
    (0.00, (*H.target, 13.4, H.EL, H.AZ, -0.15)),
    (0.05, (*H.target, 13.0, H.EL + 2, H.AZ - 4, -0.13)),
    (0.19, HOME), (0.22, HOME),
    (0.28, CONC), (0.33, CONC),
    (0.37, (0.2, 1.0, 1.4, 25.0, 24, 14, -0.15)),
    (0.48, (1.2, 1.6, 1.6, 25.0, 22, 2, -0.15)),
    (0.53, (5.6, 4.6, 1.6, 12.0, 12, 16, -0.15)),
    (0.58, (0.0, 3.0, 1.4, 21.0, 22, 8, -0.15)),
    (0.63, CONC), (0.67, CONC),
    (0.71, (2.3, 0.0, 1.5, 12.5, 9, -10, -0.17)),
    (0.78, (2.3, 0.0, 1.5, 12.0, 10, 6, -0.17)),
    (0.81, (0.8, 2.4, 1.8, 28.0, 19, 6, -0.15)),
    (0.84, (-4.6, 0.8, 1.0, 9.0, 16, 10, -0.17)),
    (0.89, (-4.6, 0.8, 1.0, 8.5, 17, 16, -0.17)),
    (0.95, (0.6, 2.6, 1.6, 31.0, 21, 4, 0.0)),
    (1.00, (0.6, 2.6, 1.6, 31.0, 21, 4, 0.0)),
]


def state(p):
    H.intro_state(3.0)
    tx, ty, tz, d, el, az, sx = track(p, CAM)
    t = Vector((tx, ty, tz))
    cam.location = lib.orbit(t, d, el, az)
    lib.look_at(cam, t)
    cam.data.shift_x = sx
    cam.data.shift_y = -0.02 * (1 - lib.seg(p, 0, 0.1))
    cam.data.dof.focus_object = None
    cam.data.dof.focus_distance = d
    cam.data.dof.aperture_fstop = lib.mix(3.5, 5.6, lib.seg(p, 0.02, 0.15))

    # hero -> set lights; the wider set appears while the camera pulls back
    w = lib.seg(p, 0.06, 0.18)
    for o, e in zip(HERO_L, HERO_E):
        o.data.energy = e * lib.mix(1, 0.45, w)
    for o, e in zip(SETL, SET_E):
        o.data.energy = e * w
    for o in NEW:
        o.hide_render = p < 0.03

    # back to day 0: the hero's lime fades, the paths go dark
    back = 1 - lib.ease(lib.seg(p, 0.03, 0.12))
    for o in [dc_rim]:
        o.data.energy = 1400 * w
    # day 2: the pipeline ships 4.2.1 (white pulses; routes stay faintly lit behind them)
    for i, k in enumerate(KEYS):
        x = lib.seg(p, 0.38 + i * 0.012, 0.47 + i * 0.01)
        place_pulse(DIST[k], ROUTE_DIST[k], x)
    lit_d = lib.ease(lib.seg(p, 0.38, 0.49)) * (1 - lib.ease(lib.seg(p, 0.56, 0.62)))
    ev = lib.ease(lib.seg(p, 0.60, 0.665))
    col = '#e4eaf4' if p < 0.56 else '#4f8cff'
    for mn in ('path', 'path_ws'):
        mt = M['path'] if mn == 'path' else bpy.data.materials['path_ws']
        mt.node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb(col)
    lib.set_emit(M['path'], max(1.6 * back, 0.9 * lit_d, 1.4 * ev))
    lib.set_emit(bpy.data.materials['path_ws'], max(0.9 * lit_d, 1.4 * ev * (1 - lib.ease(lib.seg(p, 0.86, 0.89)))))
    # day 5: evidence runs back to the console (lime pulses); the console route lights on arrival
    for i, k in enumerate(KEYS):
        x = lib.seg(p, 0.565 + i * 0.012, 0.64 + i * 0.012)
        place_pulse(EVID[k], ROUTE_EVID[k], x)
    lib.set_emit(bpy.data.materials['path_con'], 1.6 * ev)

    # status lights from the states (the hero's lime fades back to day 0 first)
    s_cloud, s_srv, s_ws = (state_at(p, i) for i in range(3))
    for r, R in enumerate(RACKS):
        for u, (_o, m) in enumerate(R['oks']):
            if p <= 0.12:
                set_status(m, 'fixed', 0 if (r, u) == H.UNKNOWN else back * 2.6 / 4.0)
            else:
                set_status(m, s_srv)
    for R in CLOUD:
        for _o, m in R['oks']:
            set_status(m, s_cloud)
    set_status(WS['st'], s_ws)
    # day 9: the server is lit warm while it goes back to 4.2.0
    warm.data.energy = 700 * lib.ease(lib.seg(p, 0.70, 0.74)) * (1 - lib.ease(lib.seg(p, 0.79, 0.82)))
    # Afi's body is unchanged; the face is drawn live on the page


def console_point(fx, fy):
    """A point on the console screen at fractions (fx from left, fy from top), projected."""
    bpy.context.view_layer.update()
    w, h, y = CON['sw'], CON['sh'], CON['sy']
    H0 = (h + 2 * 0.09) / 2
    v = CON.matrix_world @ Vector((-w / 2 + fx * w, y, H0 + h / 2 - fy * h))
    return lib.r4(lib.project([v])[0])


ROW_Y = {'cloud': 0.42, 'server': 0.58, 'ws': 0.74}
TOPS = {'cloud': Vector((5.8, 4.2, CLOUD[0]['top'] + 0.3)), 'server': Vector((2.3, -0.4, RACKS[0]['top'] + 0.3)), 'ws': Vector(WS['tower']) + Vector((0, 0, 0.3))}
BASES = {'cloud': Vector((5.8, 4.0, 0.4)), 'server': Vector((2.3, -1.2, 0.4)), 'ws': Vector((-5.6, 0.2, 0.3))}


OCC = None


def anchors():
    global OCC
    if OCC is None:
        OCC = panels.groups_by_prefix(('rack', 'dc', 'ws_', 'afi'))
    bpy.context.view_layer.update()
    out = {}
    mw = afi.matrix_world
    out['face'] = [lib.r4(v) for v in lib.project([mw @ q for q in H.FACE])]
    out['rel'] = lib.r4(lib.project([Vector((-7.0, -3.3, 0.6))])[0])
    for k in KEYS:
        out[k] = lib.r4(lib.project([BASES[k]])[0])
        out[k + '_d'] = lib.r4(lib.project([TOPS[k]])[0])
        out[k + '_c'] = console_point(0.5, ROW_Y[k])
    out['chg_c'] = console_point(0.5, ROW_Y['server'])
    out['core'] = console_point(0.5, 0.5)
    out['P'] = panels.quad(CON)
    out['PO'] = panels.occluders(CON, OCC)
    return out


if MODE == 'still':
    state(ARG)
    bpy.context.scene.render.filepath = os.path.join(OUT, f'story_p{ARG:.3f}.png')
    bpy.ops.render.render(write_still=True)
elif MODE == 'seq':
    lib.run_sequence(OUT, int(ARG), state, anchors)
