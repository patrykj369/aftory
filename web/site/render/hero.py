# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Hero: where a release ends up, as a product photograph: a row of the
# customer's server racks with Afi on the first, and the light path of the
# release running in along the row. Usage:
#   python hero.py OUT_DIR [still|intro|idle] [scale] [samples]
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
import bpy
import lib
import infra
import afi as afimod
from mathutils import Vector

OUT = sys.argv[1] if len(sys.argv) > 1 else '/tmp/hero'
MODE = sys.argv[2] if len(sys.argv) > 2 else 'still'
SCALE = float(sys.argv[3]) if len(sys.argv) > 3 else 0.5
SAMPLES = int(sys.argv[4]) if len(sys.argv) > 4 else 48
os.makedirs(OUT, exist_ok=True)

s = lib.reset((int(1920 * SCALE), int(1080 * SCALE)), SAMPLES)

# ---- set: a dark studio floor and a row of the customer's server racks, Afi on the first
lib.rbox('floor', (80, 80, 1), (0, 0, -0.5), lib.anodized('floor', '#090b0f', 0.3), bevel=0)
RACKS = [infra.rack(f'rack{i}', units=7, base=(i * 1.56, 0.0)) for i in range(4)]
RK = RACKS[0]
top = RK['top']
# the release comes in from off screen and runs along the front of the row
P_IN = infra.groove_path('pin', [(-9.0, -4.2), (-3.2, -1.6), (-1.0, -1.0), (5.6, -1.0)])

afi_m = lib.satin('afi', '#80b5ff', 0.4)
afi = afimod.build('afi', afi_m)
AFI_S = 0.62
afi.scale = (AFI_S, AFI_S, AFI_S)
afi.location = (-0.15, -0.05, top)
afi.rotation_euler = (0, 0, math.radians(30))

# ---- lights
lib.area('key', (-7, -5, 9), (0, 0, 1.5), (6, 4), 1700, '#eff3f9')
lib.area('rim', (3, 6, 5), (2.3, 0, 1.5), (12, 0.6), 2400, '#c8d6ef')
lib.area('fill', (-2, -14, 5), (0, 0, 1.5), (10, 8), 70, '#ffffff')
lib.area('kick', (9, -4, 1.0), (2.3, 0, 1.0), (5, 0.4), 420, '#d8e0ee')
lib.area('rimL', (-4, 4, 4), (0, 0, 1.6), (0.5, 6), 900, '#d8e0ef')
sweep = lib.area('sweep', (-14, 2, 7), (0, 0, 1), (0.8, 18), 0, '#edf1f8')
key_l = bpy.data.objects['key']
KEY_E = key_l.data.energy
M = infra.mats()
UNKNOWN = (2, 4)  # one unit of the third rack never reports: it stays dark (missing data is not "no impact")

# ---- camera: ~50 mm, low and to the right; the set sits right of the copy
target = Vector((2.3, 0.0, 1.5))
AZ, EL = 35, 13
cam = lib.camera(lib.orbit(target, 14.0, EL, AZ), target, lens=50, fstop=3.5, focus=afi)
cam.data.shift_x = -0.15
cam.data.shift_y = -0.02

FACE = afimod.face_anchor_local()


def place_camera(dist, az=AZ, el=EL):
    cam.location = lib.orbit(target, dist, el, az)
    lib.look_at(cam, target)


def intro_state(t):
    """Scene at t seconds of the hero intro (brief: 0-3 s). Pure function of t."""
    sw = lib.seg(t, 0.3, 0.9)
    sweep.location.x = lib.mix(-12, 14, lib.ease(sw))
    sweep.data.energy = 2600 * (1 - abs(2 * sw - 1)) ** 0.7 if 0 < sw < 1 else 0
    key_l.data.energy = KEY_E * lib.mix(0.22, 1.0, lib.ease(lib.seg(t, 0.4, 1.2)))
    place_camera(lib.mix(15.0, 13.4, lib.ease(lib.seg(t, 0.6, 1.4))))
    # 1.1-1.8 s the release travels in and along the row
    lib.set_emit(M['path'], 1.6 * lib.ease(lib.seg(t, 1.1, 1.8)))
    # servers idle: white status lights always on (they run); lime only where evidence arrived
    lib.set_emit(M["led"], 1.2)
    w = lib.seg(t, 1.5, 2.2)
    up = lib.ease_out(w)
    over = 0.035 * (1 - abs(2 * w - 1)) if 0 < w < 1 else 0
    afi.scale = (AFI_S * lib.mix(1.04, 1.0, up), AFI_S * lib.mix(1.04, 1.0, up), AFI_S * (lib.mix(0.93, 1.0, up) + over))
    # 2.0-3.0 s evidence lands rack by rack, unit by unit
    for r, R in enumerate(RACKS):
        for u, (_o, m) in enumerate(R['oks']):
            t0 = 2.0 + r * 0.16 + u * 0.03
            lib.set_emit(m, 0 if (r, u) == UNKNOWN else 2.6 * lib.ease(lib.seg(t, t0, t0 + 0.2)))


def anchors():
    lib.fix_shift()
    bpy.context.view_layer.update()
    mw = afi.matrix_world
    pts = [mw @ p for p in FACE]
    lit = Vector((RACKS[-1]['x'], RACKS[-1]['front_y'], 1.4))
    r4 = lambda v: [round(v[0], 4), round(v[1], 4)]
    return {'face': [r4(p) for p in lib.project(pts)], 'cell': r4(lib.project([lit])[0])}


def render(path):
    lib.fix_shift()
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)


if MODE == 'still':
    intro_state(3.0)
    render(os.path.join(OUT, 'hero_still.png'))
elif MODE == 'frame':
    t = float(sys.argv[5])
    intro_state(t)
    render(os.path.join(OUT, f'hero_t{t:.2f}.png'))
elif MODE in ('intro', 'anchors'):
    FPS = 24
    N = int(3.0 * FPS)
    first = int(sys.argv[5]) if len(sys.argv) > 5 else 0
    last = int(sys.argv[6]) if len(sys.argv) > 6 else N
    out = {'fps': FPS, 'frames': []}
    for f in range(0, N + 1):
        intro_state(f / FPS)
        out['frames'].append(anchors())
        if MODE == 'intro' and first <= f <= last and not os.path.exists(os.path.join(OUT, f'f{f:03d}.png')):
            render(os.path.join(OUT, f'f{f:03d}.png'))
    lib.save_json(os.path.join(OUT, 'anchors.json'), out)
