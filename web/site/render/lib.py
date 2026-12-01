# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Shared library for the site's rendered scenes (Blender 5.3, Cycles on CPU).
# Everything is built from code: no downloaded models, textures or HDRIs, so
# every asset on the site is original and reproducible.
#
#   materials  graphite anodised aluminium, brushed dark metal, satin plastic,
#              dark technical glass, cobalt emission (used sparingly), engraving
#   lights     key / rim / fill area lights with physical sizes, plus practicals
#   camera     a 35 mm-sensor camera with a focal length and optional DOF
#   anchors    world points projected to the frame per rendered frame, so the
#              page can place live HTML/SVG (Afi's face, labels) on the render
import math
import json
import os
import bpy
import addon_utils
from mathutils import Vector
from bpy_extras.object_utils import world_to_camera_view

LIME = (0.82, 0.933, 0.569)  # #D1EE91 (sRGB) -> converted below


def srgb(c):
    """sRGB 0..1 -> linear for shader colours."""
    return tuple(((v / 12.92) if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4) for v in c) + (1.0,)


def hexrgb(h):
    h = h.lstrip('#')
    return srgb(tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)))


# Framing tracks. AFTORY_ASPECT widens the frame (e.g. 2.39 for 21:9, 3.56 for
# 32:9) while keeping the scene's own vertical field of view and camera shift
# in world terms, so the scene's base frame is exactly the centre of the wide
# one and its anchors map with x' = 0.5 + (x - 0.5) * BASE_ASPECT / ASPECT.
# AFTORY_H sets the frame height in pixels (quality profile); the width follows.
WIDE = {'base': None, 'aspect': None}


def reset(res=(1920, 1080), samples=64, fps=30):
    base = res[0] / res[1]
    a = float(os.environ.get('AFTORY_ASPECT', '0') or 0)
    hh = int(os.environ.get('AFTORY_H', '0') or 0)
    if a or hh:
        h = hh or res[1]
        res = (int(round(h * (a or base) / 2) * 2), h)
    WIDE['base'] = base
    WIDE['aspect'] = (a or None) if a and abs(a - base) > 1e-3 else None
    bpy.ops.wm.read_factory_settings(use_empty=True)
    addon_utils.enable('cycles', default_set=True)
    s = bpy.context.scene
    s.render.engine = 'CYCLES'
    s.cycles.device = 'CPU'
    gpu = os.environ.get('AFTORY_GPU', '').upper()  # OPTIX, CUDA, HIP, ONEAPI or METAL: render on that GPU
    if gpu:
        prefs = bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type = gpu
        prefs.get_devices()
        for d in prefs.devices:
            d.use = d.type == gpu
        if any(d.use for d in prefs.devices):
            s.cycles.device = 'GPU'
        print('render device:', s.cycles.device, [d.name for d in prefs.devices if d.use])
    s.cycles.samples = samples
    s.cycles.use_adaptive_sampling = True
    s.cycles.adaptive_threshold = 0.02
    s.cycles.use_denoising = True
    s.cycles.denoiser = 'OPENIMAGEDENOISE'
    s.cycles.max_bounces = 8
    s.cycles.glossy_bounces = 4
    s.cycles.transmission_bounces = 8
    s.cycles.diffuse_bounces = 3
    s.cycles.caustics_reflective = False
    s.cycles.caustics_refractive = False
    s.cycles.blur_glossy = 1.0
    s.render.resolution_x, s.render.resolution_y = res
    s.render.resolution_percentage = 100
    s.render.fps = fps
    s.render.use_persistent_data = True
    s.render.film_transparent = False
    s.view_settings.view_transform = 'AgX'
    try:
        s.view_settings.look = 'AgX - Medium High Contrast'
    except TypeError:
        pass
    s.render.image_settings.file_format = 'PNG'
    s.render.image_settings.color_depth = '8'
    w = bpy.data.worlds.new('world')
    w.use_nodes = True
    w.node_tree.nodes['Background'].inputs[0].default_value = (0.0010, 0.0013, 0.0022, 1)
    w.node_tree.nodes['Background'].inputs[1].default_value = 1.0
    s.world = w
    return s


# ---------------------------------------------------------------- materials
def _mat(name):
    m = bpy.data.materials.get(name)
    if m:
        return m, None
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    return m, m.node_tree.nodes['Principled BSDF']


def _micro(m, bsdf, scale=180.0, strength=0.04, stretch=None):
    """Fine surface structure: noise bump, optionally stretched (brushing)."""
    nt = m.node_tree
    tc = nt.nodes.new('ShaderNodeTexCoord')
    mp = nt.nodes.new('ShaderNodeMapping')
    if stretch:
        mp.inputs['Scale'].default_value = stretch
    nz = nt.nodes.new('ShaderNodeTexNoise')
    nz.inputs['Scale'].default_value = scale
    nz.inputs['Detail'].default_value = 6
    bump = nt.nodes.new('ShaderNodeBump')
    bump.inputs['Strength'].default_value = strength
    nt.links.new(tc.outputs['Object'], mp.inputs['Vector'])
    nt.links.new(mp.outputs['Vector'], nz.inputs['Vector'])
    nt.links.new(nz.outputs['Fac'], bump.inputs['Height'])
    nt.links.new(bump.outputs['Normal'], bsdf.inputs['Normal'])
    return nz


def anodized(name='anodized', color='#232a36', rough=0.34):
    """Graphite anodised aluminium: metallic, soft highlights, faint grain."""
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb(color)
        b.inputs['Metallic'].default_value = 0.85
        b.inputs['Roughness'].default_value = rough
        b.inputs['Coat Weight'].default_value = 0.15
        b.inputs['Coat Roughness'].default_value = 0.25
        _micro(m, b, 260, 0.025)
    return m


def brushed(name='brushed', color='#353b44', rough=0.26, aniso=0.75):
    """Brushed dark metal: anisotropic highlight stretched along the brushing."""
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb(color)
        b.inputs['Metallic'].default_value = 1.0
        b.inputs['Roughness'].default_value = rough
        b.inputs['Anisotropic'].default_value = aniso
        _micro(m, b, 90, 0.05, stretch=(1.0, 60.0, 1.0))
    return m


def satin(name='satin', color='#80b5ff', rough=0.42):
    """Satin plastic (Afi): soft wide highlight, a thin clear coat, a touch of subsurface."""
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb(color)
        b.inputs['Roughness'].default_value = rough
        b.inputs['Coat Weight'].default_value = 0.35
        b.inputs['Coat Roughness'].default_value = 0.32
        b.inputs['Subsurface Weight'].default_value = 0.08
        b.inputs['Subsurface Radius'].default_value = (0.3, 0.35, 0.2)
        b.inputs['Subsurface Scale'].default_value = 0.05
        b.inputs['Sheen Weight'].default_value = 0.15
        _micro(m, b, 400, 0.01)
    return m


def techglass(name='techglass', color='#0c0f13', rough=0.06, trans=0.85):
    """Dark technical glass: mostly transmissive, tinted, polished."""
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb(color)
        b.inputs['Roughness'].default_value = rough
        b.inputs['Transmission Weight'].default_value = trans
        b.inputs['IOR'].default_value = 1.5
        b.inputs['Coat Weight'].default_value = 0.0
    return m


def emissive(name='lime', color='#80b5ff', strength=0.0):
    """Cobalt emission. Strength is animated from code, 0 means 'not lit'."""
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb('#161b23')
        b.inputs['Roughness'].default_value = 0.4
        b.inputs['Emission Color'].default_value = hexrgb(color)
        b.inputs['Emission Strength'].default_value = strength
    return m


def matte(name='matte', color='#090b0f', rough=0.55, spec=0.35):
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb(color)
        b.inputs['Roughness'].default_value = rough
        b.inputs['Specular IOR Level'].default_value = spec
        _micro(m, b, 120, 0.02)
    return m


def ink(name='ink', color='#11151b'):
    m, b = _mat(name)
    if b:
        b.inputs['Base Color'].default_value = hexrgb(color)
        b.inputs['Roughness'].default_value = 0.5
    return m


# ---------------------------------------------------------------- geometry
def link(o, coll=None):
    (coll or bpy.context.scene.collection).objects.link(o)
    return o


def rbox(name, size, loc, mat, bevel=0.04, segs=3, rot=(0, 0, 0)):
    """A box with a real chamfer/round (bevel modifier), never a sharp cube."""
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    o = bpy.context.object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    if bevel:
        m = o.modifiers.new('bevel', 'BEVEL')
        m.width = bevel
        m.segments = segs
        m.limit_method = 'ANGLE'
        m.harden_normals = True
    o.data.materials.append(mat)
    for p in o.data.polygons:
        p.use_smooth = True
    return o


def poly_prism(name, pts, depth, z0, mat, scale=1.0, offset=(0, 0)):
    """Extrude a 2D polygon (list of (x, y)) into a prism from z0 to z0+depth."""
    import bmesh
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    vs = [bm.verts.new(((x * scale) + offset[0], (y * scale) + offset[1], z0)) for x, y in pts]
    f = bm.faces.new(vs)
    bmesh.ops.recalc_face_normals(bm, faces=[f])
    r = bmesh.ops.extrude_face_region(bm, geom=[f])
    top = [e for e in r['geom'] if isinstance(e, bmesh.types.BMVert)]
    for v in top:
        v.co.z += depth
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    link(o)
    if mat:
        o.data.materials.append(mat)
    return o


# ---------------------------------------------------------------- lights & camera
def area(name, loc, target, size=(2, 2), power=500, color='#ffffff', shape='RECTANGLE'):
    d = bpy.data.lights.new(name, 'AREA')
    d.shape = shape
    d.size, d.size_y = size
    d.energy = power
    d.color = hexrgb(color)[:3]
    o = link(bpy.data.objects.new(name, d))
    o.location = loc
    o.visible_camera = False
    look_at(o, target)
    return o


def point(name, loc, power=50, color='#80b5ff', radius=0.1):
    d = bpy.data.lights.new(name, 'POINT')
    d.energy = power
    d.shadow_soft_size = radius
    d.color = hexrgb(color)[:3]
    o = link(bpy.data.objects.new(name, d))
    o.location = loc
    # practical lights light the set but are never seen as blobs
    o.visible_camera = False
    o.visible_glossy = False
    o.visible_transmission = False
    return o


def look_at(o, target):
    d = Vector(target) - o.location
    o.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()


def camera(loc, target, lens=50, fstop=None, focus=None):
    c = bpy.data.cameras.new('cam')
    c.lens = lens
    c.sensor_width = 36
    if WIDE['aspect']:
        # same vertical field of view as the base frame: the base frame's sensor height
        c.sensor_fit = 'VERTICAL'
        c.sensor_height = 36 / WIDE['base']
    c.clip_start = 0.05
    c.clip_end = 400
    o = link(bpy.data.objects.new('cam', c))
    o.location = loc
    look_at(o, target)
    if fstop:
        c.dof.use_dof = True
        c.dof.aperture_fstop = fstop
        if isinstance(focus, (int, float)):
            c.dof.focus_distance = focus
        elif focus is not None:
            c.dof.focus_object = focus
    bpy.context.scene.camera = o
    return o


def orbit(target, dist, elev_deg, azim_deg):
    """Camera position around a target: elevation above the floor, azimuth from the front (-Y)."""
    e, a = math.radians(elev_deg), math.radians(azim_deg)
    t = Vector(target)
    return (t.x + dist * math.cos(e) * math.sin(a), t.y - dist * math.cos(e) * math.cos(a), t.z + dist * math.sin(e))


# ---------------------------------------------------------------- anchors
def project(points):
    """Project world points to normalised frame coordinates (x right, y down), plus depth."""
    s = bpy.context.scene
    out = []
    for p in points:
        v = world_to_camera_view(s, s.camera, Vector(p))
        out.append([round(v.x, 5), round(1 - v.y, 5), round(v.z, 4)])
    return out


def key(o, path, frame, value=None, index=-1, interp='BEZIER'):
    if value is not None:
        setattr_path(o, path, value)
    o.keyframe_insert(data_path=path, frame=frame, index=index)
    fc = None
    ad = getattr(o, 'animation_data', None)
    if ad and ad.action:
        for f in _fcurves(ad.action):
            if f.data_path == path:
                for k in f.keyframe_points:
                    if k.co.x == frame:
                        k.interpolation = interp
    return fc


def _fcurves(action):
    # Blender 5 uses layered actions; fall back to the legacy list when present.
    if hasattr(action, 'fcurves'):
        try:
            return list(action.fcurves)
        except Exception:
            pass
    out = []
    for layer in getattr(action, 'layers', []):
        for strip in layer.strips:
            for cb in strip.channelbags:
                out.extend(cb.fcurves)
    return out


def setattr_path(o, path, value):
    parts = path.split('.')
    for p in parts[:-1]:
        o = getattr(o, p)
    setattr(o, parts[-1], value)


def save_json(path, data):
    with open(path, 'w') as f:
        json.dump(data, f, separators=(',', ':'))


# ---------------------------------------------------------------- timing
def clamp01(x):
    return 0.0 if x < 0 else 1.0 if x > 1 else x


def seg(t, a, b):
    """Progress of t through [a, b], clamped."""
    return clamp01((t - a) / (b - a)) if b > a else float(t >= b)


def ease(x):
    """Ease in-out (cubic)."""
    x = clamp01(x)
    return 4 * x ** 3 if x < 0.5 else 1 - (-2 * x + 2) ** 3 / 2


def ease_out(x):
    x = clamp01(x)
    return 1 - (1 - x) ** 3


def mix(a, b, x):
    return a + (b - a) * x


def set_emit(mat, v):
    mat.node_tree.nodes['Principled BSDF'].inputs['Emission Strength'].default_value = v


_SHIFT = {}


def fix_shift():
    """Camera shift is a fraction of the sensor's fitted side: the width for the
    scene's own (auto-fit) frame, the height in a wide track (vertical fit).
    Rescale the shift the scene set so the picture moves by the same amount."""
    if not WIDE['aspect']:
        return
    c = bpy.context.scene.camera.data
    k = WIDE['base']
    last = _SHIFT.get('applied')
    if last is None or abs(c.shift_x - last) > 1e-9:
        _SHIFT['orig'] = c.shift_x
    c.shift_x = _SHIFT['orig'] * k
    _SHIFT['applied'] = c.shift_x
    # shift_y is in the same unit (the larger side): keep it in world terms too
    lasty = _SHIFT.get('applied_y')
    if lasty is None or abs(c.shift_y - lasty) > 1e-9:
        _SHIFT['orig_y'] = c.shift_y
    c.shift_y = _SHIFT['orig_y'] * k
    _SHIFT['applied_y'] = c.shift_y


def run_sequence(out, n, state, anchors=None, first=0, last=None, name='f'):
    """Render a deterministic sequence: state(p) sets the scene for p in [0, 1].
    Frames that already exist are skipped (resumable). Anchors go to anchors.json."""
    import os
    os.makedirs(out, exist_ok=True)
    s = bpy.context.scene
    data = {'n': n, 'w': s.render.resolution_x, 'h': s.render.resolution_y, 'frames': []}
    last = n - 1 if last is None else last
    for i in range(n):
        p = i / (n - 1) if n > 1 else 0.0
        state(p)
        fix_shift()
        if anchors:
            bpy.context.view_layer.update()
            data['frames'].append(anchors())
        path = os.path.join(out, f'{name}{i:03d}.png')
        if out and first <= i <= last and not os.path.exists(path) and os.environ.get('ANCHORS_ONLY') != '1':
            s.render.filepath = path
            bpy.ops.render.render(write_still=True)
    if anchors:
        save_json(os.path.join(out, 'anchors.json'), data)


def r4(v):
    return [round(v[0], 4), round(v[1], 4)]


# ---------------------------------------------------------------- more shapes
def cyl(name, r, depth, loc, mat, rot=(0, 0, 0), verts=48, bevel=0.02):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    if bevel:
        b = o.modifiers.new('bevel', 'BEVEL')
        b.width = bevel
        b.segments = 3
        b.limit_method = 'ANGLE'
        b.harden_normals = True
        o.data.shade_smooth() if hasattr(o.data, 'shade_smooth') else None
    for p in o.data.polygons:
        p.use_smooth = True
    if mat:
        o.data.materials.append(mat)
    return o


def rod(name, a, b, r, mat, verts=24):
    """A cylinder from point a to point b."""
    a, b = Vector(a), Vector(b)
    d = b - a
    o = cyl(name, r, d.length, (a + b) / 2, mat, verts=verts, bevel=0)
    o.rotation_mode = 'QUATERNION'
    o.rotation_quaternion = d.to_track_quat('Z', 'Y')
    return o


def ring_plate(name, rx, ry, wx, wy, depth, mat, n=128, bevel=0.06):
    """A flat elliptical ring (outer rx/ry, wall wx/wy) extruded by depth along +Y, standing upright."""
    import bmesh
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    outer, inner = [], []
    for k in range(n):
        t = 2 * math.pi * k / n
        outer.append(bm.verts.new((rx * math.cos(t), 0, ry * math.sin(t))))
        inner.append(bm.verts.new(((rx - wx) * math.cos(t), 0, (ry - wy) * math.sin(t))))
    faces = []
    for k in range(n):
        k2 = (k + 1) % n
        faces.append(bm.faces.new((outer[k], outer[k2], inner[k2], inner[k])))
    r = bmesh.ops.extrude_face_region(bm, geom=faces)
    for v in [e for e in r['geom'] if isinstance(e, bmesh.types.BMVert)]:
        v.co.y += depth
    bmesh.ops.translate(bm, verts=bm.verts[:], vec=(0, -depth / 2, 0))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    link(o)
    bv = o.modifiers.new('bevel', 'BEVEL')
    bv.width = bevel
    bv.segments = 4
    bv.limit_method = 'ANGLE'
    bv.harden_normals = True
    for p in me.polygons:
        p.use_smooth = True
    if mat:
        me.materials.append(mat)
    return o
