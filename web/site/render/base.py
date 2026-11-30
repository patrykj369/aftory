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
    lib.rbox('floor', (80, 80, 1), (0, 0, -0.5), lib.anodized('floor', floor, rough), bevel=0)
    return s


def run(name, state, anchors):
    if MODE == 'still':
        state(ARG)
        lib.fix_shift()
        bpy.context.scene.render.filepath = os.path.join(OUT, f'{name}_p{ARG:.2f}.png')
        bpy.ops.render.render(write_still=True)
    else:
        lib.run_sequence(OUT, int(ARG), state, anchors)
