#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Encode a rendered hero intro (PNG frames f000..f072 of one framing track) into
# the site assets, at each given width (downscales only, never upscales):
#   poster-W.{webp,avif}  first frame (the LCP image)
#   end-W.{webp,avif}     last frame (reduced motion, and the start of the story)
#   intro-W.mp4 / .webm   the intro in H.264 (everywhere) and AV1 (where supported)
#   encode_hero.sh SRC OUT_DIR "960 1600 2560"
set -euo pipefail
SRC=${1:?frames dir}
OUT=${2:?out dir}
WIDTHS=${3:-"960 1600 2560"}
mkdir -p "$OUT"
LAST=$(ls "$SRC"/f*.png | sort | tail -1)
q() { ffmpeg -hide_banner -loglevel error -y "$@"; }
still() { # in out-base width
  q -i "$1" -vf "scale=$3:-2:flags=lanczos" -c:v libwebp -quality 82 "$2.webp"
  q -i "$1" -vf "scale=$3:-2:flags=lanczos,format=yuv420p" -c:v libaom-av1 -still-picture 1 -crf 28 -cpu-used 4 "$2.avif"
}
for W in $WIDTHS; do
  still "$SRC/f000.png" "$OUT/poster-$W" "$W"
  still "$LAST" "$OUT/end-$W" "$W"
  q -framerate 24 -i "$SRC/f%03d.png" -vf "scale=$W:-2:flags=lanczos,format=yuv420p" -c:v libx264 -preset slow -crf 22 -tune film -movflags +faststart -an "$OUT/intro-$W.mp4"
  q -framerate 24 -i "$SRC/f%03d.png" -vf "scale=$W:-2:flags=lanczos,format=yuv420p" -c:v libsvtav1 -crf 34 -preset 5 -an "$OUT/intro-$W.webm"
done
ls -la "$OUT"
