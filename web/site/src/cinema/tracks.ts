// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Framing tracks of the scrubbed scenes, from src/cinema/tracks.json (written by
// render/encode_tracks.py). A scene has its own framing (the base track, with
// the anchors Blender exported) and may have wider tracks (21:9, 32:9) rendered
// with the same vertical field of view: the base frame is exactly the centre
// of a wide one, so a wide track's anchors are the base anchors with
// x' = 0.5 + (x - 0.5) * base / aspect (checked against Blender's own export).
// A scene missing from the manifest uses its single legacy folder.
import { BASE_URL } from '../base';
import manifest from './tracks.json';
import { single, type Anchors, type Track } from './useScrub';

interface Entry { base: number; n: number; tracks: { aspect: number; variants: { dir: string; w: number; h: number }[] }[] }
const M = manifest as Record<string, Entry>;
const ROOT = `${BASE_URL}cinema/`;

const mapX = (v: unknown, k: number): unknown => {
  if (Array.isArray(v)) {
    if (typeof v[0] === 'number' && typeof v[1] === 'number') return [0.5 + ((v[0] as number) - 0.5) * k, ...v.slice(1)];
    return v.map((x) => mapX(x, k));
  }
  if (v && typeof v === 'object') return Object.fromEntries(Object.entries(v).map(([key, x]) => [key, typeof x === 'number' ? x : mapX(x, k)]));
  return v;
};
/** Anchors of a wider track from the base track's anchors. */
export const widen = (frames: Anchors[], base: number, aspect: number): Anchors[] => frames.map((f) => mapX(f, base / aspect) as Anchors);

/** Tracks for a scene; `frames` are the base anchors or a loader for them. */
export function tracksFor(name: string, w: number, h: number, frames: Anchors[] | (() => Promise<Anchors[]>)): Track[] {
  const e = M[name];
  if (!e || !e.tracks.length) return [single(`${ROOT}${name}`, w, h, frames)];
  const load = typeof frames === 'function' ? frames : () => Promise.resolve(frames);
  return e.tracks.map((t) => {
    const isBase = Math.abs(t.aspect - e.base) < 0.02;
    let memo: Promise<Anchors[]> | null = null;
    const anchors: Track['anchors'] = isBase ? frames : () => (memo ??= load().then((fr) => widen(fr, e.base, t.aspect)));
    return { aspect: t.aspect, anchors, variants: t.variants.map((v) => ({ dir: `${ROOT}${v.dir}`, w: v.w, h: v.h })) };
  });
}
