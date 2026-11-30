# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The release module: the object that stands for one release of the
# customer's software (4.2.1) in the feature, integration and finale scenes.
# A low slab of brushed graphite with a dark face plate. The back half of the
# face is the label area: the page draws the version, build and sha256 there
# as live text (nothing is written into the render). Along the front run four
# sockets; runtime evidence arrives as a seal that docks into a socket, and an
# empty socket is a gap in the evidence. The state of a seal is its colour:
# fixed (cobalt blue), affected (white), stale (matte grey); unknown is an empty socket.
import math
import bpy
import lib
from mathutils import Vector

W, D, H = 3.0, 1.9, 0.34          # body
SOCK_X = (-0.9, -0.3, 0.3, 0.9)   # socket centres along the front
SOCK_Y = -0.42
SOCK_R = 0.2
LABEL = (-1.32, 1.32, 0.02, 0.78)  # x0, x1, y0, y1 of the live label on the face
_M = {}


def mats():
    if _M:
        return _M
    _M['body'] = lib.brushed('mod_body', '#383e48', 0.26, 0.8)
    _M['face'] = lib.anodized('mod_face', '#0e1117', 0.5)
    _M['label'] = lib.matte('mod_label', '#030304', 0.75, 0.08)
    _M['sock'] = lib.matte('mod_sock', '#020203', 0.9, 0.02)
    _M['ring'] = lib.brushed('mod_ring', '#636c7d', 0.22, 0.7)
    _M['fixed'] = lib.satin('seal_fixed', '#80b5ff', 0.36)
    _M['affected'] = lib.satin('seal_affected', '#eef3fb', 0.4)
    _M['stale'] = lib.matte('seal_stale', '#5a6680', 0.62, 0.3)
    return _M


def _flat_caps(o):
    for f in o.data.polygons:
        if abs(f.normal.z) > 0.9:
            f.use_smooth = False
    return o


def module(name, loc=(0, 0), rot=0.0, z=0.0, n=4):
    """Builds a module under one empty (n sockets, from the right); returns {root, top, sx, glows, edge}."""
    m = mats()
    root = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(root)
    root.location = (loc[0], loc[1], z)
    root.rotation_euler = (0, 0, math.radians(rot))

    def part(o):
        o.parent = root
        return o
    part(lib.rbox(name + '_body', (W, D, H), (0, 0, H / 2), m['body'], bevel=0.05, segs=4))
    part(lib.rbox(name + '_face', (W - 0.16, D - 0.16, 0.03), (0, 0, H + 0.005), m['face'], bevel=0.012, segs=2))
    x0, x1, y0, y1 = LABEL
    part(lib.rbox(name + '_label', (x1 - x0, y1 - y0, 0.01), ((x0 + x1) / 2, (y0 + y1) / 2, H + 0.017), m['label'], bevel=0.004, segs=1))
    glows = []
    sx = SOCK_X[len(SOCK_X) - n:]
    for i, x in enumerate(sx):
        part(_flat_caps(lib.cyl(f'{name}_ring{i}', SOCK_R + 0.035, 0.03, (x, SOCK_Y, H + 0.01), m['ring'], bevel=0.0)))
        part(_flat_caps(lib.cyl(f'{name}_sock{i}', SOCK_R, 0.034, (x, SOCK_Y, H + 0.012), m['sock'], bevel=0.0)))
        g = lib.emissive(f'{name}_glow{i}', '#4f8cff', 0.0)
        part(_flat_caps(lib.cyl(f'{name}_gl{i}', SOCK_R + 0.022, 0.006, (x, SOCK_Y, H + 0.024), g, bevel=0.0, verts=64)))  # a lit ring between socket and bezel
        glows.append(g)
    # a thin light line along the front edge: white while waiting, blue once evidence arrives
    edge = lib.emissive(name + '_edge', '#e4eaf4', 0.0)
    part(lib.rbox(name + '_edge', (W - 0.3, 0.012, 0.012), (0, -D / 2 - 0.004, 0.07), edge, bevel=0.0, segs=1))
    return {'root': root, 'top': H + 0.02, 'glows': glows, 'edge': edge, 'sx': sx}


def seal(name, state):
    """A runtime-evidence seal; place it with place_seal."""
    m = mats()
    o = lib.cyl(name, SOCK_R - 0.03, 0.16, (0, 0, -50), m[state], bevel=0.03, verts=64)
    return o


def socket_world(mod, i, lift=0.0):
    return mod['root'].matrix_world @ Vector((mod['sx'][i], SOCK_Y, H + 0.08 + lift))


def place_seal(o, mod, i, x, start):
    """x in [0, 1]: 0 at start (world point), 1 docked in socket i; arcs in and drops straight down."""
    bpy.context.view_layer.update()
    end = socket_world(mod, i)
    above = end + Vector((0, 0, 0.9))
    if x <= 0:
        o.location = (0, 0, -50)
        return
    if x < 0.7:
        u = lib.ease(x / 0.7)
        p = start.lerp(above, u)
        p.z += math.sin(math.pi * u) * 0.6
    else:
        p = above.lerp(end, lib.ease((x - 0.7) / 0.3))
    o.location = p
    o.rotation_euler = mod['root'].rotation_euler


def label_quad(mod):
    """Projected corners of the live label (tl, tr, br, bl as seen from the front) plus depth."""
    bpy.context.view_layer.update()
    x0, x1, y0, y1 = LABEL
    z = H + 0.023
    mw = mod['root'].matrix_world
    pts = lib.project([mw @ Vector(v) for v in ((x0, y1, z), (x1, y1, z), (x1, y0, z), (x0, y0, z))])
    return {'q': [lib.r4(p) for p in pts], 'z': round(sum(p[2] for p in pts) / 4, 3)}


def socket_point(mod, i, lift=0.35):
    return lib.r4(lib.project([socket_world(mod, i, lift)])[0])
