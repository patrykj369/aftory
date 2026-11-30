# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Physical "product panels": slabs of dark technical glass in a brushed metal
# frame, with real thickness and chamfers. The screen area is left nearly
# black in the render; the page lays the live Aftory interface (HTML) exactly
# on it, using the four projected corners exported per frame (quad anchors),
# so no interface text is ever baked into a texture.
import math
import bpy
import lib
from mathutils import Vector, Matrix

_M = {}


def mats():
    if not _M:
        _M['frame'] = lib.brushed('pn_frame', '#4b524c', 0.22, 0.8)
        _M['back'] = lib.anodized('pn_back', '#1c201d', 0.38)
        _M['screen'] = lib.emissive('pn_screen', '#cfd8d0', 0.05)
        b = _M['screen'].node_tree.nodes['Principled BSDF']
        b.inputs['Base Color'].default_value = lib.hexrgb('#050605')
        b.inputs['Roughness'].default_value = 0.08
        b.inputs['Coat Weight'].default_value = 1.0
        b.inputs['Coat Roughness'].default_value = 0.05
        _M['foot'] = lib.brushed('pn_foot', '#2f3530', 0.3, 0.7)
    return _M


def panel(name, w=3.2, h=2.0, t=0.14, border=0.09, foot=True):
    """A panel standing on its own foot; returns the root empty. Screen faces -Y."""
    m = mats()
    root = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(root)
    body = lib.rbox(name + '_body', (w, t, h), (0, 0, h / 2), m['back'], bevel=0.05, segs=4)
    body.parent = root
    fr = lib.rbox(name + '_frame', (w + 0.02, t * 0.6, h + 0.02), (0, -t * 0.25, h / 2), m['frame'], bevel=0.04, segs=4)
    fr.parent = root
    sc = lib.rbox(name + '_scr', (w - 2 * border, 0.02, h - 2 * border), (0, -t * 0.56, h / 2), m['screen'], bevel=0.004, segs=1)
    sc.parent = root
    if foot:
        f = lib.rbox(name + '_foot', (w * 0.42, 0.9, 0.08), (0, 0.15, -0.04), m['foot'], bevel=0.03, segs=3)
        f.parent = root
    root['sw'], root['sh'], root['sy'] = w - 2 * border, h - 2 * border, -t * 0.56 - 0.011
    return root


def quad(root, lift=0.0):
    """Projected screen corners (tl, tr, br, bl) in normalised frame coordinates, plus mean depth."""
    bpy.context.view_layer.update()
    w, h, y = root['sw'], root['sh'], root['sy']
    H = (h + 2 * 0.09) / 2  # screen centre height inside the panel
    loc = [Vector((-w / 2, y, H + h / 2)), Vector((w / 2, y, H + h / 2)), Vector((w / 2, y, H - h / 2)), Vector((-w / 2, y, H - h / 2))]
    pts = lib.project([root.matrix_world @ v for v in loc])
    return {'q': [lib.r4(p) for p in pts], 'z': round(sum(p[2] for p in pts) / 4, 3)}


def _hull(pts):
    """Convex hull of 2D points (monotone chain), counter-clockwise."""
    pts = sorted(set((round(x, 4), round(y, 4)) for x, y in pts))
    if len(pts) < 3:
        return pts

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    lo, hi = [], []
    for p in pts:
        while len(lo) >= 2 and cross(lo[-2], lo[-1], p) <= 0:
            lo.pop()
        lo.append(p)
    for p in reversed(pts):
        while len(hi) >= 2 and cross(hi[-2], hi[-1], p) <= 0:
            hi.pop()
        hi.append(p)
    return lo[:-1] + hi[:-1]


def occluders(root, groups):
    """Silhouettes of the objects in front of a panel's screen that overlap it on the frame.
    groups: {key: [objects]}; each group's world bounding-box corners make one convex
    polygon (racks are boxes, so their hull is their silhouette). The page cuts these
    out of the live view, so a rack in front of a panel hides that part of the screen."""
    bpy.context.view_layer.update()
    sq = quad(root)
    xs = [p[0] for p in sq['q']]
    ys = [p[1] for p in sq['q']]
    w, h, y = root['sw'], root['sh'], root['sy']
    H = (h + 2 * 0.09) / 2
    corners = [root.matrix_world @ Vector((sx * w / 2, y, H + sz * h / 2)) for sx in (-1, 1) for sz in (-1, 1)]
    zfar = max(p[2] for p in lib.project(corners))
    out = []
    for objs in groups.values():
        pts = []
        for o in objs:
            if o.name.startswith('afi'):  # a rounded body: its own outline, not its box
                mw = o.matrix_world
                ev = o.evaluated_get(bpy.context.evaluated_depsgraph_get())
                me = ev.to_mesh()
                pts += [mw @ v.co for v in list(me.vertices)[::7]]
                ev.to_mesh_clear()
            else:
                pts += [o.matrix_world @ Vector(c) for c in o.bound_box]
        pr = lib.project(pts)
        if not pr or min(p[2] for p in pr) <= 0.05 or min(p[2] for p in pr) >= zfar:
            continue
        px = [p[0] for p in pr]
        py = [p[1] for p in pr]
        if max(px) < min(xs) or min(px) > max(xs) or max(py) < min(ys) or min(py) > max(ys):
            continue
        out.append([[round(a, 4), round(b, 4)] for a, b in _hull([(p[0], p[1]) for p in pr])])
    return out


def groups_by_prefix(prefixes, split_ws=('ws',)):
    """Mesh objects whose name starts with one of prefixes, grouped by the part before
    the first '_' (one rack = one group); prefixes in split_ws keep each object apart."""
    g = {}
    for o in bpy.data.objects:
        if o.type != 'MESH':
            continue
        n = o.name
        if not any(n.startswith(p) for p in prefixes):
            continue
        k = n if n.split('_')[0] in split_ws else n.split('_')[0]
        g.setdefault(k, []).append(o)
    return g
