# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Stills for the social media kit (brand/social): the site's own sets
# photographed for formats the site does not have. Every scene gives a tall
# master (1440 x 2560, cropped to 9:16, 4:5 and 1:1) and a wide one
# (2400 x 1350, cropped to 16:9, 1.91:1 and 2:1); the racks also a panorama
# for profile banners. Next to each picture goes a JSON with the anchors the
# templates need: Afi's face, panel screens, the module's label, its sockets.
#   python social.py OUT SCENE [scale] [samples] [frame ...]
# Scenes: racks console campaign builds module nodes zero fleet afi (afi: alone, transparent)
import sys
import os
import math
sys.path.insert(0, os.path.dirname(__file__))
OUT, SCENE = sys.argv[1], sys.argv[2]
SCALE = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0
SAMPLES = int(sys.argv[4]) if len(sys.argv) > 4 else 32
ONLY = sys.argv[5:]
os.makedirs(OUT, exist_ok=True)
SIZE = {'solo': (1600, 1600), 'tall': (1440, 2560), 'wide': (2400, 1350), 'pano': (3024, 1008)}

if SCENE == 'racks':
    # the hero set is built by hero.py itself; 'none' builds it without rendering
    sys.argv = [sys.argv[0], OUT, 'none', '1', str(SAMPLES)]
    import hero as H  # noqa: E402
else:
    sys.argv = [sys.argv[0], OUT, 'still', '0', '1', str(SAMPLES)]
    import base  # noqa: E402
import bpy  # noqa: E402
import lib  # noqa: E402
import infra  # noqa: E402
import panels  # noqa: E402
import module as modmod  # noqa: E402
import afi as afimod  # noqa: E402
from mathutils import Vector  # noqa: E402

FACE = afimod.face_anchor_local()
rad = math.radians
AFI, PANELS, MODS = None, {}, {}


def frame(target, at, dist, el, az, lens=50, focus=None, fstop=5.6):
    """The camera looks at target from an orbit; target lands at `at` (0..1 of the frame, y down)."""
    return dict(target=target, at=at, dist=dist, el=el, az=az, lens=lens, focus=focus, fstop=fstop)


def afi(scale, loc, rot):
    global AFI
    AFI = afimod.build('afi', lib.satin('afi', '#80b5ff', 0.4))
    AFI.scale = (scale,) * 3
    AFI.location = loc
    AFI.rotation_euler = (0, 0, rad(rot))


def edge(mod, color, power):
    lib.set_emit(mod['edge'], power)
    mod['edge'].node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb(color)


def dock(mod, states):
    """Seals in the sockets by state; 'unknown' leaves the socket empty with a faint waiting light."""
    for i, st in enumerate(states):
        g = mod['glows'][i]
        if st == 'unknown':
            g.node_tree.nodes['Principled BSDF'].inputs['Emission Color'].default_value = lib.hexrgb('#e3e9f4')
            lib.set_emit(g, 0.7)
            continue
        sl = modmod.seal(f"{mod['root'].name}_seal{i}", st)
        modmod.place_seal(sl, mod, i, 1.0, Vector((0, 0, 5)))
        lib.set_emit(g, 3.0 if st == 'fixed' else 0.0)


def studio(target=(0, 0, 1), k=1.0):
    lib.area('key', (-5, -6, 9), target, (5, 3), 1200 * k, '#edf1f7')
    lib.area('rim', (1, 7, 4), target, (14, 0.6), 2100 * k, '#d3ddee')
    lib.area('fill', (0, -12, 3), target, (10, 6), 80 * k, '#ffffff')
    lib.area('kick', (7, -2, 1.0), target, (0.3, 4), 240 * k, '#e3e9f4')


if SCENE == 'racks':
    H.intro_state(3.0)
    AFI = H.afi
    F = {
        'tall': frame((1.35, 0, 1.7), (0.52, 0.64), 8.6, 12, 32, 58),
        'wide': frame((2.3, 0, 1.45), (0.735, 0.53), 15.0, 12, 33, 50),
        'pano': frame((2.0, 0, 1.9), (0.70, 0.48), 17.0, 9, 26, 50),
    }
elif SCENE == 'console':
    # the installed-base view on a panel, Afi beside it: the forty days and the evidence record
    base.setup(rough=0.42)
    p = PANELS['A'] = panels.panel('A', w=3.5, h=3.5)
    p.location, p.rotation_euler = (0, 0.6, 0), (rad(-4), 0, rad(-9))
    afi(0.8, (1.93, -0.7, 0), 10)
    studio((0, 0.4, 1.4))
    F = {
        'tall': frame((0.1, 0.4, 1.65), (0.465, 0.655), 11.6, 9, 6, 70),
        'wide': frame((0.15, 0.4, 1.6), (0.70, 0.50), 12.8, 8, 2, 56),
    }
elif SCENE == 'campaign':
    base.setup(rough=0.42)
    p = PANELS['A'] = panels.panel('A', w=2.9, h=3.3)
    p.location, p.rotation_euler = (0.2, 1.4, 0), (rad(-4), 0, rad(-7))
    for i, (x, y, r) in enumerate(((-1.5, -0.7, 16), (1.6, -1.0, -16), (-2.1, 2.9, 14), (2.7, 2.7, -14))):
        m = MODS[f'm{i}'] = modmod.module(f'c{i}', loc=(x, y), rot=r, n=1)
        m['root'].scale = (0.62,) * 3
        bpy.context.view_layer.update()
        dock(m, ['unknown' if i == 1 else 'fixed'])
        edge(m, '#e4eaf4' if i == 1 else '#4f8cff', 0.6 if i == 1 else 1.8)
    studio((0, 0.6, 1.2))
    F = {
        'tall': frame((0.1, 0.8, 1.45), (0.5, 0.65), 12.0, 14, 3, 72),
        'wide': frame((0.1, 0.8, 1.45), (0.735, 0.48), 13.8, 12, 2, 54),
    }
elif SCENE == 'builds':
    base.setup(rough=0.36)
    for k, loc, r in (('A', (-0.75, -0.7, 0), 12), ('B', (1.25, 1.6, 0), -12)):
        p = PANELS[k] = panels.panel(k, w=2.7, h=2.3)
        p.location, p.rotation_euler = loc, (rad(-5), 0, rad(r))
    studio((0, 0.4, 1.1))
    F = {
        'tall': frame((0.15, 0.4, 1.3), (0.5, 0.65), 11.4, 16, 0, 68),
        'wide': frame((0.2, 0.4, 1.25), (0.725, 0.53), 14.6, 13, -2, 56),
    }
elif SCENE in ('module', 'nodes'):
    base.setup(rough=0.46)
    m = MODS['M'] = modmod.module('mod', loc=(0, 0), rot=-10)
    bpy.context.view_layer.update()
    dock(m, ['fixed', 'fixed', 'fixed', 'unknown'] if SCENE == 'module' else ['fixed', 'affected', 'stale', 'unknown'])
    edge(m, '#e3e9f4', 1.4)
    if SCENE == 'module':
        afi(0.95, (-0.45, 1.4, 0), -4)
    lib.area('key', (-2.4, -4.2, 9), (0, 0, 0.4), (3, 2), 700, '#eff3f9')
    lib.area('rim', (4.6, 7.8, 5), (0, 0.8, 1.2), (10, 0.6), 1200, '#c8d6ef')
    lib.area('rimL', (-3.4, 4.8, 3), (0, 0.3, 0.6), (0.5, 3), 260, '#d8e0ef')
    lib.area('fill', (-3, -14, 5), (0, 0, 1.0), (10, 8), 60, '#ffffff')
    F = {
        'tall': frame((0, 0.3, 0.35), (0.5, 0.67), 8.4, 27, -6, 72),
        'wide': frame((0, 0.3, 0.35), (0.725, 0.58), 10.6, 24, -4, 56),
    }
elif SCENE == 'zero':
    base.setup(rough=0.38)
    z = lib.ring_plate('zero', 2.3, 3.4, 0.95, 1.05, 1.3, lib.brushed('zero', '#525b69', 0.24, 0.85), bevel=0.1)
    z.location, z.rotation_euler = (0, 0, 4.0), (0, 0, rad(-22))
    plinth, plane = lib.anodized('plinth', '#12151b', 0.44), lib.anodized('plane', '#0c0f13', 0.6)
    lib.rbox('plinth', (7.0, 3.4, 0.6), (0, 0, 0.3), plinth, bevel=0.06, segs=3)
    lib.rbox('plane_back', (40.0, 0.5, 26.0), (2.0, 7.0, 13.0), plane, bevel=0.04, segs=2)
    afi(1.25, (2.2, -1.0, 0.6), -6)
    lib.area('key', (-6, -7, 9), (0, 0, 3.8), (5, 3), 2600, '#edf1f7')
    lib.area('sweep', (-3, -5, 5), (0, 0, 4), (0.6, 10), 1200, '#eff3f9')
    lib.area('rim', (5, 5, 8), (0, 0, 3.5), (1.0, 10), 1700, '#d3ddee')
    lib.area('fill', (2, -14, 4), (0, 0, 3), (10, 6), 60, '#ffffff')
    F = {
        'tall': frame((0.2, 0, 3.7), (0.5, 0.65), 25.5, 6, 2, 78),
        'wide': frame((0.3, 0, 3.7), (0.72, 0.52), 23, 6, 2, 62),
    }
elif SCENE == 'fleet':
    # the installation kinds side by side: a data-centre row, a customer's rack, a workstation
    base.setup(rough=0.42)
    R = [infra.rack(f'dc{i}', units=7, base=(-2.6 + i * 1.56, 2.6)) for i in range(3)]
    R.append(infra.rack('srv', units=6, base=(-1.7, -0.9)))
    W = infra.workstation('ws', base=(1.35, -1.5))
    lib.set_emit(infra.mats()['led'], 1.2)
    for i, r in enumerate(R):
        for _o, m in r['oks']:
            lib.set_emit(m, 2.6 if i < 3 else 0.0)
    lib.set_emit(W['st'], 0.0)
    afi(0.6, (-1.75, -0.95, R[3]['top']), 14)
    studio((0, 0.4, 1.2), 1.25)
    F = {
        'tall': frame((0.35, 0, 1.3), (0.5, 0.66), 14.6, 13, 10, 72),
        'wide': frame((0.35, 0, 1.3), (0.735, 0.54), 16.4, 11, 8, 54),
    }

elif SCENE == 'afi':
    # alone on a transparent film for avatars, stickers and flat cards: evenly lit, so it reads at 24 px
    s0 = lib.reset((1600, 1600), SAMPLES)
    s0.render.film_transparent = True
    s0.view_settings.view_transform = 'Standard'  # AgX would wash the brand blue out
    s0.view_settings.look = 'None'
    s0.render.image_settings.color_mode = 'RGBA'
    afi(1.0, (0, 0, 0), 0)
    lib.area('key', (-4, -5, 6), (0, 0, 0.5), (3, 2), 430, '#eff3f9')
    lib.area('rim', (3, 4, 3), (0, 0, 0.6), (5, 0.5), 500, '#c8d6ef')
    lib.area('fill', (1.5, -7, 1.2), (0, 0, 0.4), (6, 5), 190, '#e6eeff')
    lib.area('under', (0, -3.5, -2.4), (0, 0, 0.2), (5, 3), 130, '#a9c9ff')
    F = {'solo': frame((0, 0, 0.47), (0.5, 0.5), 3.9, 6, 0, 85, fstop=22)}

if SCENE not in ('racks', 'afi'):
    base.grade()
if AFI and SCENE != 'afi':
    lib.area('afi_soft', AFI.location + Vector((-2.2, -3.4, 2.4)), AFI.location + Vector((0, 0, 0.4)), (1.6, 1.6), 38, '#ffffff')

s = bpy.context.scene
for name, f in F.items():
    if ONLY and name not in ONLY:
        continue
    w, h = SIZE[name]
    s.render.resolution_x, s.render.resolution_y = int(w * SCALE), int(h * SCALE)
    cam = lib.camera(lib.orbit(f['target'], f['dist'], f['el'], f['az']), f['target'], lens=f['lens'], fstop=f['fstop'],
                     focus=(AFI if SCENE == 'racks' and AFI else f['dist'] - 0.6))
    cam.data.sensor_fit = 'HORIZONTAL'
    cam.data.shift_x = 0.5 - f['at'][0]
    cam.data.shift_y = (f['at'][1] - 0.5) * h / w
    if name == 'pano':  # from this low the left rim light would burn a white patch into the floor
        bpy.data.objects['rimL'].data.energy = 160
        bpy.data.objects['rim'].data.energy *= 0.7
    bpy.context.view_layer.update()
    a = {'w': w, 'h': h}
    if AFI:
        a['face'] = [lib.r4(v) for v in lib.project([AFI.matrix_world @ q for q in FACE])]
    for k, p in PANELS.items():
        a[k] = panels.quad(p)['q']
        # what stands in front of the screen: the templates cut it out of the live view
        front = {'afi': [AFI]} if AFI else {}
        front.update({q: [o for o in bpy.data.objects if o.name == q + '_body'] for q in PANELS if q != k})
        a[k + '_occ'] = panels.occluders(p, front)
    if SCENE == 'fleet':  # where the installation cards hang: the data-centre row, the rack, the workstation
        a['tags'] = [lib.r4(v) for v in lib.project([Vector((0.0, 2.6, 3.5)), Vector((-1.75, -1.5, 1.1)), Vector((1.6, -2.0, 0.5))])]
    for k, m in MODS.items():
        a[k] = modmod.label_quad(m)['q']
        a[k + '_s'] = [modmod.socket_point(m, i, 0.0) for i in range(len(m['sx']))]
    lib.save_json(os.path.join(OUT, f'{SCENE}-{name}.json'), a)
    s.render.filepath = os.path.join(OUT, f'{SCENE}-{name}.png')
    bpy.ops.render.render(write_still=True)
