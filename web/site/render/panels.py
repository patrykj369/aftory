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
