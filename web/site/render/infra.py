# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# The customer's infrastructure where releases end up, as studio objects:
# server racks (on premises or in a data centre) and a workstation. Generic machined forms, no vendor shapes or logos. Status lights are
# emissive and animated from code; they show where evidence arrived, never a
# verdict by themselves.
import math
import bpy
import lib
from mathutils import Vector

M = {}


def mats():
    if not M:
        M['shell'] = lib.anodized('rk_shell', '#161a17', 0.36)
        M['bezel'] = lib.brushed('rk_bezel', '#59615a', 0.3, 0.8)
        M['slot'] = lib.matte('rk_slot', '#030403', 0.7, 0.1)
        M['bay'] = lib.anodized('rk_bay', '#222723', 0.3)
        M['led'] = lib.emissive('rk_led', '#e8efe9', 0.0)
        M['ok'] = lib.emissive('rk_ok', '#D1EE91', 0.0)
        M['deck'] = lib.anodized('cl_deck', '#1a1e1b', 0.32)
        M['blade'] = lib.brushed('cl_blade', '#323833', 0.26, 0.7)
        M['under'] = lib.emissive('cl_under', '#e9efe9', 0.0)
        M['path'] = lib.emissive('path', '#b8e35f', 0.0)
        M['groove'] = lib.matte('groove', '#050605', 0.6, 0.2)
    return M


def rack(name, units=7, w=1.5, d=1.1, uh=0.34, base=(0, 0)):
    """A rack on the floor at base (x, y), front facing -Y. Returns dict with top z and led objects."""
    m = mats()
    x0, y0 = base
    h = units * uh + 0.32
    lib.rbox(name + '_sideL', (0.07, d, h), (x0 - w / 2 + 0.035, y0, h / 2), m['shell'], bevel=0.02, segs=2)
    lib.rbox(name + '_sideR', (0.07, d, h), (x0 + w / 2 - 0.035, y0, h / 2), m['shell'], bevel=0.02, segs=2)
    lib.rbox(name + '_top', (w, d, 0.1), (x0, y0, h - 0.05), m['shell'], bevel=0.03, segs=3)
    lib.rbox(name + '_plinth', (w, d, 0.14), (x0, y0, 0.07), m['shell'], bevel=0.02, segs=2)
    lib.rbox(name + '_back', (w - 0.1, 0.05, h - 0.2), (x0, y0 + d / 2 - 0.05, h / 2), m['shell'], bevel=0.0)
    leds, oks = [], []
    yf = y0 - d / 2 + 0.06
    for u in range(units):
        z = 0.16 + uh * (u + 0.5)
        lib.rbox(f'{name}_u{u}', (w - 0.16, d - 0.12, uh - 0.035), (x0, y0 + 0.02, z), m['shell'], bevel=0.012, segs=2)
        lib.rbox(f'{name}_bz{u}', (w - 0.17, 0.03, uh - 0.05), (x0, yf - 0.01, z), m['bezel'], bevel=0.008, segs=2)
        # vent slots on the left half
        for k in range(11):
            lib.rbox(f'{name}_s{u}_{k}', (0.022, 0.02, uh * 0.52), (x0 - w / 2 + 0.2 + k * 0.05, yf - 0.03, z), m['slot'], bevel=0)
        # drive bays on the right half
        for k in range(3):
            lib.rbox(f'{name}_b{u}_{k}', (0.17, 0.02, uh * 0.5), (x0 + 0.02 + k * 0.2, yf - 0.03, z), m['bay'], bevel=0.006, segs=1)
        leds.append(lib.rbox(f'{name}_l{u}', (0.1, 0.02, 0.022), (x0 + w / 2 - 0.2, yf - 0.035, z + 0.05), m['led'], bevel=0.004, segs=1))
        ok_m = lib.emissive(f'{name}_ok{u}', '#b8e35f', 0.0)
        oks.append((lib.rbox(f'{name}_k{u}', (0.1, 0.02, 0.022), (x0 + w / 2 - 0.2, yf - 0.035, z - 0.04), ok_m, bevel=0.004, segs=1), ok_m))
    return {'top': h, 'leds': leds, 'oks': oks, 'front_y': yf, 'x': x0, 'y': y0}


def groove_path(name, pts, z=0.0, width=0.06, mat=None):
    """A light path set into the floor along a polyline (pairs of points in x, y)."""
    m = dict(mats())
    if mat is not None:
        m['path'] = mat
    segs = []
    for i in range(len(pts) - 1):
        (ax, ay), (bx, by) = pts[i], pts[i + 1]
        L = math.hypot(bx - ax, by - ay)
        ang = math.atan2(by - ay, bx - ax)
        cx, cy = (ax + bx) / 2, (ay + by) / 2
        lib.rbox(f'{name}_g{i}', (L + width * 2, width * 2.4, 0.02), (cx, cy, z + 0.002), m['groove'], bevel=0, rot=(0, 0, ang))
        segs.append(lib.rbox(f'{name}_p{i}', (L + width, width, 0.02), (cx, cy, z + 0.006), m['path'], bevel=0.004, segs=1, rot=(0, 0, ang)))
    return segs


def workstation(name, base=(0, 0)):
    """A desk with a monitor and a compact tower beside it; returns its status light material."""
    m = mats()
    x0, y0 = base
    for sx in (-1, 1):
        lib.rbox(f'{name}_leg{sx}', (0.06, 0.9, 0.9), (x0 + sx * 1.0, y0, 0.45), m['shell'], bevel=0.015, segs=2)
    lib.rbox(name + '_top', (2.3, 1.0, 0.06), (x0, y0, 0.93), m['bezel'], bevel=0.02, segs=2)
    lib.rbox(name + '_mon', (1.3, 0.06, 0.78), (x0 - 0.15, y0 + 0.2, 1.48), m['shell'], bevel=0.025, segs=3)
    lib.rbox(name + '_scr', (1.22, 0.01, 0.7), (x0 - 0.15, y0 + 0.165, 1.48), lib.emissive(name + '_scr', '#cfd8d0', 0.04), bevel=0.004, segs=1)
    lib.rbox(name + '_neck', (0.1, 0.1, 0.18), (x0 - 0.15, y0 + 0.26, 1.04), m['bezel'], bevel=0.02, segs=2)
    lib.rbox(name + '_twr', (0.42, 0.9, 0.95), (x0 + 1.55, y0, 0.475), m['shell'], bevel=0.03, segs=3)
    lib.rbox(name + '_twf', (0.4, 0.02, 0.9), (x0 + 1.55, y0 - 0.455, 0.475), m['bezel'], bevel=0.008, segs=2)
    st = lib.emissive(name + '_st', '#D1EE91', 0.0)
    lib.rbox(name + '_led', (0.24, 0.02, 0.025), (x0 + 1.55, y0 - 0.47, 0.82), st, bevel=0.004, segs=1)
    lib.rbox(name + '_led2', (0.03, 0.02, 0.03), (x0 + 1.55, y0 - 0.47, 0.74), m['led'], bevel=0.004, segs=1)
    return {'st': st, 'top': 1.9, 'x': x0, 'y': y0, 'tower': (x0 + 1.55, y0 - 0.5, 0.82)}

