#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Render every scrubbed scene and the hero in all framing tracks, then encode
# them into the site (public/cinema, src/cinema). Resumable: frames that exist
# are skipped, so it can be stopped and started again.
#   PY=path/to/bpy/python MASTERS=dir [AFTORY_GPU=OPTIX] [SAMPLES=24] render_all.sh [scene ...]
# Tracks: the scene's own framing, 21:9 (2.39) and 32:9 (3.56), all 1440 px high.
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
PY=${PY:?bpy python}
M=${MASTERS:?masters dir}
SAMPLES=${SAMPLES:-24}
H=1440
ALL="story hero evidence nodes campaign builds fleet zero finale orbit"
SCENES=${*:-$ALL}
declare -A SCRIPT=([evidence]=feat_evidence [nodes]=feat_nodes [campaign]=feat_campaign [builds]=feat_builds [fleet]=fleet [zero]=zero [finale]=finale)
declare -A FRAMES=([story]=180 [evidence]=40 [nodes]=40 [campaign]=40 [builds]=40 [fleet]=40 [zero]=32 [finale]=30)
cd "$HERE"
for s in $SCENES; do
  for A in base 2.39 3.56; do
    tag=${A/./}; out="$M/$s/$tag"; mkdir -p "$out"
    asp=$([ "$A" = base ] && echo "" || echo "$A")
    t0=$(date +%s)
    case $s in
      story) AFTORY_ASPECT=$asp AFTORY_H=$H "$PY" story.py "$out" seq 180 1.0 "$SAMPLES" ;;
      hero)  AFTORY_ASPECT=$asp AFTORY_H=$H "$PY" hero.py "$out" intro 1.0 "$SAMPLES" ;;
      orbit) [ "$A" = base ] || continue
             "$PY" orbit.py "$out" core 2.0 "$SAMPLES"; "$PY" orbit.py "$out/plaque" plaque 1.5 "$SAMPLES" ;;
      *)     AFTORY_ASPECT=$asp AFTORY_H=$H "$PY" "${SCRIPT[$s]}.py" "$out" seq "${FRAMES[$s]}" 1.0 "$SAMPLES" ;;
    esac
    echo "$s $A rendered in $(( $(date +%s) - t0 )) s"
    case $s in
      hero)  w=$([ "$A" = base ] && echo "960 1600 2560" || ([ "$A" = 2.39 ] && echo "2560 3440" || echo "5120"))
             hd=$([ "$A" = base ] && echo base || echo "a$tag")
             bash encode_hero.sh "$out" "$HERE/../public/cinema/hero/$hd" "$w"
             if [ "$A" = base ]; then cp "$out/anchors.json" "$HERE/../src/cinema/hero-anchors.json"; fi
             "$PY" hero_tracks.py ;;
      orbit) "${PYPIL:-python3}" encode_orbit.py "$out" || echo "orbit: run encode_orbit.py $out with Pillow" ;;
      *)     "$PY" encode_tracks.py "$s" "$out" ;;
    esac
  done
done
