#!/usr/bin/env bash
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Encode a rendered sequence (PNG f000..fNNN plus anchors.json) for the site:
# WebP frames for scrubbing, key.webp (the still for compact screens and
# reduced motion), and the anchors next to the component code.
#   encode_seq.sh SRC NAME [KEY_INDEX] [QUALITY]
set -euo pipefail
SRC=${1:?frames dir}; NAME=${2:?name}; Q=${4:-74}
HERE=$(cd "$(dirname "$0")" && pwd)
OUT="$HERE/../public/cinema/$NAME"
mkdir -p "$OUT"
N=$(ls "$SRC"/f*.png | wc -l)
KEY=${3:-$((N - 1))}
for f in "$SRC"/f*.png; do
  b=$(basename "$f" .png)
  ffmpeg -hide_banner -loglevel error -y -i "$f" -c:v libwebp -quality "$Q" -compression_level 6 "$OUT/$b.webp"
done
cp "$OUT/$(printf 'f%03d' "$KEY").webp" "$OUT/key.webp"
cp "$SRC/anchors.json" "$HERE/../src/cinema/$NAME.json"
du -sh "$OUT"
