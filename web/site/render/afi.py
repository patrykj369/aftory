# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Afi as a 3D figure, built from the canonical silhouette in assets/afi.svg.
#
# The outline (four cubic Béziers in a 160 x 160 box) is sampled and the inside
# is filled with rings around the figure's centre (the shape is star-shaped from
# there). Every ring is pushed forward and backward with a rounded profile, so
# the silhouette from the front is exactly the canonical one and the body has
# real volume: a soft gumdrop, not an extruded logo. The face is not modelled;
# the page draws it live on top (eyes follow things), at the anchors exported
# with each frame. Height is 1 unit, the base sits at z = 0.
import math
import bmesh
import bpy
from mathutils import Vector

# assets/afi.svg: M80 27 C102 27 134 60 136 83 C140 111 115 123 80 123 C45 123 20 111 24 83 C26 60 58 27 80 27Z
SEGS = [
    ((80, 27), (102, 27), (134, 60), (136, 83)),
    ((136, 83), (140, 111), (115, 123), (80, 123)),
    ((80, 123), (45, 123), (20, 111), (24, 83)),
    ((24, 83), (26, 60), (58, 27), (80, 27)),
]
H = 96.0  # 27..123
CX, CY = 80.0, 84.0  # inside point the rings shrink towards


def _bez(p0, p1, p2, p3, t):
    u = 1 - t
    return (u ** 3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t ** 3 * p3[0],
            u ** 3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t ** 3 * p3[1])


def outline(n=160):
    """Outline points in svg units, evenly spread by angle around the centre."""
    dense = []
    for s in SEGS:
        for i in range(400):
            dense.append(_bez(*s, i / 400))
    out = []
    for k in range(n):
        a = -math.pi / 2 + 2 * math.pi * k / n
        best, bd = None, 1e9
        for (x, y) in dense:
            ang = math.atan2(y - CY, x - CX)
            d = abs(math.atan2(math.sin(ang - a), math.cos(ang - a)))
            if d < bd:
                bd, best = d, (x, y)
        out.append(best)
    return out


def svg_to_local(x, y):
    """svg units -> Afi local space (x right, z up, height 1)."""
    return ((x - 80) / H, (123 - y) / H)


def build(name='afi', mat=None, depth_front=0.30, depth_back=0.24, rings=22, n=160):
    pts = outline(n)
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    cx, cz = svg_to_local(CX, CY)

    def prof(t, d):
        # rounded profile: full depth inside, closing like an ellipse at the edge
        return d * (1 - t ** 2.4) ** 0.5

    grid = {}
    for side, d, sign in (('f', depth_front, -1), ('b', depth_back, 1)):
        for r in range(rings + 1):
            t = r / rings
            for k, (x, y) in enumerate(pts):
                if r == rings and side == 'b':
                    grid[('b', r, k)] = grid[('f', r, k)]
                    continue
                lx, lz = svg_to_local(x, y)
                px, pz = cx + (lx - cx) * t, cz + (lz - cz) * t
                if r == 0 and k > 0:
                    grid[(side, r, k)] = grid[(side, r, 0)]
                    continue
                grid[(side, r, k)] = bm.verts.new((px, sign * prof(t, d), pz))
    for side in ('f', 'b'):
        for r in range(rings):
            for k in range(n):
                k2 = (k + 1) % n
                a, b_, c, d = grid[(side, r, k)], grid[(side, r, k2)], grid[(side, r + 1, k2)], grid[(side, r + 1, k)]
                vs = [a, b_, c, d] if a is not b_ else [a, c, d]
                if side == 'b':
                    vs = list(reversed(vs))
                try:
                    bm.faces.new(vs)
                except ValueError:
                    pass
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = True
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    sub = o.modifiers.new('sub', 'SUBSURF')
    sub.levels = 1
    sub.render_levels = 2
    if mat:
        o.data.materials.append(mat)
    return o


def face_anchor_local(depth_front=0.30):
    """Three points on the front surface around the face (centre, +x, +z), Afi local space."""
    def front(x, y):
        lx, lz = svg_to_local(x, y)
        cx, cz = svg_to_local(CX, CY)
        # approximate t of this point on the ring field
        pts = outline(160)
        ang = math.atan2(y - CY, x - CX)
        bx, by = min(pts, key=lambda p: abs(math.atan2(math.sin(math.atan2(p[1] - CY, p[0] - CX) - ang), math.cos(math.atan2(p[1] - CY, p[0] - CX) - ang))))
        R = math.hypot(bx - CX, by - CY)
        t = min(0.999, math.hypot(x - CX, y - CY) / R) if R else 0
        return Vector((lx, -depth_front * (1 - t ** 2.4) ** 0.5, lz))
    return [front(80, 82.5), front(100, 82.5), front(80, 62.5)]
