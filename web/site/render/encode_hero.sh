#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Encode the rendered hero intro (PNG frames f000..f072) into the site assets:
# poster (first frame, LCP), end (last frame, reduced motion), intro video in
# H.264 (everywhere) and AV1 (smaller, where supported), each in 1600 and 960.
set -euo pipefail
SRC=${1:?frames dir}
OUT=${2:-$(dirname "$0")/../public/cinema/hero}
mkdir -p "$OUT"
LAST=$(ls "$SRC"/f*.png | sort | tail -1)
q() { ffmpeg -hide_banner -loglevel error -y "$@"; }
still() { # in out-base width
  q -i "$1" -vf "scale=$3:-2:flags=lanczos" -c:v libwebp -quality 82 "$2.webp"
  q -i "$1" -vf "scale=$3:-2:flags=lanczos,format=yuv420p" -c:v libaom-av1 -still-picture 1 -crf 28 -cpu-used 4 "$2.avif"
}
still "$SRC/f000.png" "$OUT/poster" 1600
still "$SRC/f000.png" "$OUT/poster-960" 960
still "$LAST" "$OUT/end" 1600
for W in 1600 960; do
  SUF=$([ $W = 1600 ] && echo "" || echo "-$W")
  q -framerate 24 -i "$SRC/f%03d.png" -vf "scale=$W:-2:flags=lanczos,format=yuv420p" -c:v libx264 -preset slow -crf 22 -tune film -movflags +faststart -an "$OUT/intro$SUF.mp4"
  q -framerate 24 -i "$SRC/f%03d.png" -vf "scale=$W:-2:flags=lanczos,format=yuv420p" -c:v libsvtav1 -crf 34 -preset 5 -an "$OUT/intro$SUF.webm"
done
ls -la "$OUT"
