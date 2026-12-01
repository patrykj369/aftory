# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Shared entry for the panoramic scenes: argument parsing, the dark floor and
# the still/sequence runner. Usage of every scene script:
#   python <scene>.py OUT [still P | seq N] [scale] [samples]
import sys
import os
import bpy
import lib

OUT = sys.argv[1]
MODE = sys.argv[2] if len(sys.argv) > 2 else 'still'
ARG = float(sys.argv[3]) if len(sys.argv) > 3 else 1.0
SCALE = float(sys.argv[4]) if len(sys.argv) > 4 else 0.5
SAMPLES = int(sys.argv[5]) if len(sys.argv) > 5 else 16


def setup(w=1600, h=800, floor='#090b0f', rough=0.55):
    s = lib.reset((int(w * SCALE), int(h * SCALE)), SAMPLES)
    # a satin floor: reflections stay soft pools of light, never blown-out hot spots
    lib.rbox('floor', (80, 80, 1), (0, 0, -0.5), lib.anodized('floor', '#07090d', max(rough, 0.56)), bevel=0)
    return s


_GRADED = []


def grade():
    """One lighting grade for every product scene (v14): the overhead key and top
    lights are softer (no hot spots on the floor), and a thin cobalt rim from
    behind draws the silhouettes, so dark objects read by their edges."""
    if _GRADED:
        return
    _GRADED.append(True)
    for o in bpy.data.objects:
        if o.type != 'LIGHT':
            continue
        n = o.name.split('.')[0]
        if n in ('key', 'top'):
            o.data.energy *= 0.62
        elif n == 'fill':
            o.data.energy *= 1.6
    # high and steep, so its reflection on the floor stays behind the set
    rim = lib.area('cobalt_rim', (0, 12, 7.5), (0, 1.5, 0.9), (18, 0.4), 520, '#80b5ff')
    rim.data.spread = 0.6


def run(name, state, anchors):
    grade()
    if MODE == 'still':
        state(ARG)
        lib.fix_shift()
        bpy.context.scene.render.filepath = os.path.join(OUT, f'{name}_p{ARG:.2f}.png')
        bpy.ops.render.render(write_still=True)
    else:
        lib.run_sequence(OUT, int(ARG), state, anchors)
