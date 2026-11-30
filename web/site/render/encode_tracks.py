# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
# Encode one rendered framing track of a scrubbed scene into the site's quality
# profiles and record it in src/cinema/tracks.json.
#
#   python encode_tracks.py NAME SRC_DIR [QUALITY]
#
# SRC_DIR holds the master frames f000.png.. and anchors.json from one render
# (any AFTORY_ASPECT, rendered at the track's largest height, AFTORY_H). Every
# profile is a downscale of that master (Lanczos), never an upscale. Profiles:
#   the scene's own framing (16:9, 2:1):  heights 540, 900, 1440
#   21:9 track (aspect 2.2-3.0):          heights 1080, 1440
#   32:9 track (aspect > 3.0):            height 1440
# Frames land in public/cinema/NAME/a<aspect*100>-h<height>/fNNN.webp. For the
# scene's own framing the anchors are copied to src/cinema/NAME.json and the
# middle profile's last frame becomes key.webp (compact screens, reduced
# motion). Wide tracks need no anchors of their own: the page derives them
# (x' = 0.5 + (x - 0.5) * base / aspect, verified against Blender exports).
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SITE = os.path.join(HERE, '..')


def heights(aspect, base):
    if abs(aspect - base) < 0.02:
        return [540, 900, 1440]
    return [1080, 1440] if aspect <= 3.0 else [1440]


def main():
    name, src = sys.argv[1], sys.argv[2]
    q = sys.argv[3] if len(sys.argv) > 3 else '76'
    a = json.load(open(os.path.join(src, 'anchors.json')))
    mw, mh = a['w'], a['h']
    aspect = mw / mh
    man_path = os.path.join(SITE, 'src', 'cinema', 'tracks.json')
    man = json.load(open(man_path)) if os.path.exists(man_path) else {}
    entry = man.setdefault(name, {'base': None, 'n': a['n'], 'tracks': []})
    is_base = entry['base'] is None or abs(entry['base'] - aspect) < 0.02
    if entry['base'] is None:
        entry['base'] = round(aspect, 4)
    frames = sorted(f for f in os.listdir(src) if f.startswith('f') and f.endswith('.png'))
    assert len(frames) == a['n'], f'{len(frames)} frames, anchors say {a["n"]}'
    variants = []
    for h in heights(aspect, entry['base']):
        if h > mh:
            print(f'skip h{h}: master is only {mh} px high (no upscaling)')
            continue
        w = int(round(h * aspect / 2) * 2)
        tag = f'a{round(aspect * 100)}-h{h}'
        out = os.path.join(SITE, 'public', 'cinema', name, tag)
        os.makedirs(out, exist_ok=True)
        for f in frames:
            subprocess.run(['ffmpeg', '-hide_banner', '-loglevel', 'error', '-y', '-i', os.path.join(src, f),
                            '-vf', f'scale={w}:{h}:flags=lanczos', '-c:v', 'libwebp', '-quality', q,
                            '-compression_level', '6', os.path.join(out, f[:-4] + '.webp')], check=True)
        variants.append({'dir': f'{name}/{tag}', 'w': w, 'h': h})
        print(name, tag, w, 'x', h)
    entry['tracks'] = [t for t in entry['tracks'] if abs(t['aspect'] - aspect) >= 0.02]
    entry['tracks'].append({'aspect': round(aspect, 4), 'variants': variants})
    entry['tracks'].sort(key=lambda t: t['aspect'])
    if is_base:
        json.dump(a, open(os.path.join(SITE, 'src', 'cinema', f'{name}.json'), 'w'), separators=(',', ':'))
        mid = variants[len(variants) // 2] if variants else None
        if mid:
            key = os.path.join(SITE, 'public', 'cinema', mid['dir'], frames[-1][:-4] + '.webp')
            subprocess.run(['cp', key, os.path.join(SITE, 'public', 'cinema', name, 'key.webp')], check=True)
    json.dump(man, open(man_path, 'w'), indent=1)


if __name__ == '__main__':
    main()
