// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What can be checked of the live pictures without a graphics card: the camera
// shows what a shot asks for next to the text in every window, the states in
// the picture are those of the story, and every still picture exists.
import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { beats } from '../demo/story';
import { copy } from '../i18n';
import { DAYS, FLEET, LOST, STORY, VERDICT, dayNumber, installation } from './hall';
import { column, frame, isTall, room, track, type Shot } from './shots';
import { TONE, agx, tone } from './tables';
import { graphics } from './mode';
import { SERVICES } from './models';
import { pace } from './part';
import { CHAPTERS, FEATURES, FINALE, INSTALL, ORBIT, RUN, ZEROS } from './studio';

const TRACKS: Record<string, readonly Shot[]> = { STORY, VERDICT, FLEET, FEATURES, ORBIT, INSTALL, ZEROS, FINALE };
const WINDOWS = [[1280, 720], [1366, 650], [1440, 900], [1920, 1080], [2560, 1440], [3440, 1440], [1024, 768], [1180, 820], [820, 1180], [430, 932], [390, 844], [390, 664], [360, 640]] as const;
const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8');

describe('pace of the pictures', () => {
  it('is even on a fast screen when the graphics card cannot keep up, and never below about 55 a second', () => {
    expect(pace(8.33, 11.5, 1)).toBe(2);
    expect(pace(6.06, 11.5, 1)).toBe(3);
    for (const beat of [4.17, 6.06, 6.94, 8.33, 11.1, 13.3, 16.67]) for (const ms of [1, 6, 9, 14, 40]) for (const now of [1, 2, 3, 4]) expect(pace(beat, ms, now) * beat).toBeLessThanOrEqual(18.5);
  });
  it('is every refresh at 60 a second, with a fast card, and where nobody knows how long it takes', () => {
    expect(pace(16.67, 30, 1)).toBe(1); expect(pace(8.33, 3, 1)).toBe(1); expect(pace(8.33, 0, 2)).toBe(1); expect(pace(0, 9, 1)).toBe(1);
  });
  it('is not given up for a small change', () => {
    expect(pace(8.33, 6.4, 2)).toBe(2); expect(pace(8.33, 4.5, 2)).toBe(1);
  });
});

describe('film tone', () => {
  it('is the same looked up in the table as worked out', () => {
    const { size: n, floor, stops } = TONE, { data } = tone().image as { data: Uint8Array };
    const step = (v: number) => Math.min(n - 1.001, (Math.log2(v / floor + 1) / stops) * (n - 1));
    for (const c of [[0, 0, 0], [0.004, 0.004, 0.004], [0.002, 0.005, 0.012], [0.03, 0.09, 0.4], [0.18, 0.18, 0.18], [0.2, 0.46, 1], [0.7, 0.84, 1], [4, 4, 4], [2, 6, 16], [31, 31, 31]] as const) {
      const at = c.map(step), seen = [0, 0, 0];
      for (let i = 0; i < 8; i++) {
        const near = at.map((x, k) => Math.floor(x) + ((i >> k) & 1)), k = at.reduce((w, x, j) => w * ((i >> j) & 1 ? x % 1 : 1 - (x % 1)), 1), o = ((near[2]! * n + near[1]!) * n + near[0]!) * 4;
        for (let j = 0; j < 3; j++) seen[j]! += data[o + j]! * k;
      }
      agx(c[0], c[1], c[2]).forEach((v, j) => expect(Math.abs(seen[j]! - v * 255), `${c} ${j}`).toBeLessThan(1.6));
    }
  });
});

describe('camera', () => {
  it('fits what a shot asks for into the free part of every window', () => {
    for (const [name, shots] of Object.entries(TRACKS)) for (const [w, h] of WINDOWS) for (const s of shots) {
      const win = { w, h }, m = isTall(w, h) && s.tall ? { ...s, ...s.tall } : s, f = frame(s, win);
      const [x0, y0, x1, y1] = m.rect ?? room(win, m.text), up = 2 * Math.tan((f.fov * Math.PI) / 360) * Math.exp(f.ld), across = (up * w) / h, where = `${name} u=${s.u} ${w}x${h}`;
      expect(m.w / across, where).toBeLessThanOrEqual(x1 - x0 + 1e-6);
      expect(m.h / up, where).toBeLessThanOrEqual(y1 - y0 + 1e-6);
      expect(Math.max(m.w / across / (x1 - x0), m.h / up / (y1 - y0)), where).toBeCloseTo(1, 6);
      expect([-f.sx, f.sy], where).toEqual([x0 + x1 - 1, y0 + y1 - 1].map((x) => expect.closeTo(x, 6)));
    }
  });

  it('leaves the column of text free where it stands beside the picture', () => {
    for (const [w, h] of WINDOWS.filter(([a, b]) => !isTall(a, b))) {
      expect(room({ w, h }, true)[0] * w, `${w}x${h}`).toBeGreaterThan(Math.min(column(w, h), w * 0.5));
      expect((1 - room({ w, h }, 'right')[2]) * w, `${w}x${h}`).toBeGreaterThan(Math.min(column(w, h), w * 0.5));
    }
  });

  it('goes through every shot and never beyond two neighbouring ones', () => {
    for (const [name, shots] of Object.entries(TRACKS)) for (const [w, h] of [[1440, 900], [390, 844]] as const) {
      const at = track(shots, { w, h }), rows = shots.map((s) => at(s.u));
      shots.forEach((s, i) => {
        expect(rows[i]!.at[0], `${name} ${i}`).toBeCloseTo((isTall(w, h) && s.tall?.at ? s.tall.at : s.at)[0], 6);
        const next = shots[i + 1];
        if (!next) return;
        expect(next.u, `${name} ${i}`).toBeGreaterThan(s.u);
        for (let k = 1; k < 10; k++) {
          const v = at(s.u + ((next.u - s.u) * k) / 10);
          for (const f of ['az', 'el', 'd', 'fov', 'sx', 'sy'] as const) {
            const [a, b] = [rows[i]![f], rows[i + 1]![f]];
            expect(v[f], `${name} ${i} ${f}`).toBeGreaterThanOrEqual(Math.min(a, b) - 1e-6);
            expect(v[f], `${name} ${i} ${f}`).toBeLessThanOrEqual(Math.max(a, b) + 1e-6);
          }
        }
      });
    }
  });

  it('goes from the last day into the result in one take', () => {
    // where a shot is on the page, in hundredths of the window's height, by the heights the sections have
    const css = read('../stage.css'), tall = (part: string) => Number(css.match(new RegExp(`\\.part--${part} \\{ --tall: (\\d+)vh`))![1]), story = tall('story');
    const last = STORY[STORY.length - 1]!.u * (story - 100), first = story + VERDICT[0]!.u * (tall('verdict') - 100);
    expect(last).toBeGreaterThan(DAYS[DAYS.length - 1]![0] * (story - 100));
    expect(first).toBeGreaterThan(last + 50);
    expect(VERDICT[1]!.u).toBe(0);
  });

  it('puts the text below the picture in the same windows as the style sheet', () => {
    const ratios = [...`${read('../stage.css')}${read('../components/Part.tsx')}`.matchAll(/(?:max|min)-aspect-ratio: ([\d/]+)/g)].map((m) => m[1]);
    expect(new Set(ratios)).toEqual(new Set(['20/21']));
    expect(isTall(2000, 2100)).toBe(true);
    expect(isTall(2001, 2100)).toBe(false);
  });
});

describe('the story in the picture', () => {
  it('shows the states and versions of the story while each day is told', () => {
    expect(DAYS).toHaveLength(beats.length);
    beats.forEach((b, i) => {
      const [from, to] = DAYS[i]!, end = to - 0.001;
      expect([0, 1, 2].map((n) => installation(end, n).state), `day ${b.day}`).toEqual(b.nodes);
      expect([0, 1, 2].map((n) => installation(end, n).version), `day ${b.day}`).toEqual(b.versions);
      expect([dayNumber(from + 0.01), dayNumber(end)], `day ${b.day}`).toEqual([b.day, b.day]);
      if (i) expect([0, 1, 2].map((n) => installation(from, n).state), `before day ${b.day}`).toEqual(beats[i - 1]!.nodes);
    });
  });

  it('comes to one installation of three, with the names and reasons the page gives', () => {
    const last = beats[beats.length - 1]!, day5 = beats.length - LOST.length - 1;
    expect(beats[day5]!.nodes).toEqual(['fixed', 'fixed', 'fixed']);
    LOST.forEach((_, i) => expect(beats[day5 + 1 + i]!.nodes.filter((s) => s === 'fixed')).toHaveLength(2 - i));
    for (const t of Object.values(copy)) {
      expect(t.verdict.of).toBe(last.nodes.length);
      expect(t.verdict.proof.map(([s]) => s)).toEqual(last.nodes);
      expect(t.verdict.proof.map(([, name]) => name)).toEqual(t.days.nodes);
      expect(t.verdict.proof[1]![2]).toContain(last.versions[1]);
    }
  });

  it('counts the days upwards', () => {
    for (let p = 0, last = 0; p <= 1; p += 0.005) { expect(dayNumber(p)).toBeGreaterThanOrEqual(last); last = dayNumber(p); }
  });

  it('has a caption for every day and chapter in both languages', () => {
    for (const t of Object.values(copy)) {
      expect(t.days.steps).toHaveLength(DAYS.length);
      expect([t.features.chapters.length, t.features.scenes.length]).toEqual([CHAPTERS.length, CHAPTERS.length]);
    }
    for (const spans of [DAYS, CHAPTERS]) spans.forEach(([a, b], i) => { expect(b).toBeGreaterThan(a); if (i) expect(a).toBeGreaterThan(spans[i - 1]![1]); });
  });
});

describe('the server in the picture', () => {
  it('starts the services of the package, in the order the package starts them', () => {
    const compose = read('../../../../deploy/compose.yaml'), services = compose.slice(compose.indexOf('\nservices:')).split(/\n(?=\S)/)[1]!;
    const names = SERVICES.map(([k]) => k);
    expect(names).toEqual([...services.matchAll(/^ {2}([a-z]+):$/gm)].map((m) => m[1]));
    for (const t of Object.values(copy)) expect(Object.keys(t.install.services)).toEqual(names);
    expect(RUN.up).toHaveLength(names.length);
    RUN.up.forEach((at, i) => { if (i) expect(at).toBeGreaterThan(RUN.up[i - 1]!); });
  });

  it('does what a command does only when the command is written', () => {
    const typing = Number(read('../styles.css').match(/animation: typed calc\(var\(--n\) \* (\d+)ms\)/)![1]) / 1000;
    for (const t of Object.values(copy)) {
      expect(t.install.cmds).toHaveLength(RUN.type.length);
      t.install.cmds.forEach(([c], i) => {
        const written = RUN.type[i]! + c.length * typing;
        expect(written, c).toBeLessThanOrEqual([RUN.unpack, RUN.env, RUN.load, RUN.invite][i]! + 0.05);
        expect(written, c).toBeLessThan(RUN.type[i + 1] ?? RUN.end);
      });
    }
  });

  it('is installed with the commands of the install guide', () => {
    const guide = read('../../../../deploy/guide/INSTALL.md');
    for (const t of Object.values(copy)) for (const [c] of t.install.cmds) {
      const plain = c.replace(/<[^>]+>/g, '0.1.0');
      expect(guide, c).toContain(plain);
    }
  });
});

describe('still pictures', () => {
  it('exist for every scene, theme, window shape, format and language, and no others do', () => {
    const files = (dir: string) => readdirSync(fileURLToPath(new URL(`../../public/stage/${dir}`, import.meta.url))).sort();
    const all = (names: string[]) => names.flatMap((n) => ['wide', 'tall'].flatMap((s) => ['avif', 'webp'].map((x) => `${n}-${s}.${x}`))).sort();
    const written = ['verdict', 'fleet', 'orbit', 'finale', ...DAYS.map((_, i) => `day${i}`), ...CHAPTERS.map((_, i) => `chapter${i}`)];
    expect(files('.')).toEqual(['any', 'en', 'light', 'pl']);
    expect(files('light')).toEqual(['any', 'en', 'pl']);
    for (const theme of ['.', 'light']) {
      expect(files(`${theme}/any`)).toEqual(all(['hero', 'install', 'zero']));
      for (const lang of ['en', 'pl']) expect(files(`${theme}/${lang}`), `${theme} ${lang}`).toEqual(all(written));
    }
  });
});

describe('graphics card', () => {
  const canvas = (renderer: string, unmasked = '') => ({
    getContext: () => ({
      RENDERER: 1, getParameter: (k: number) => (k === 1 ? renderer : unmasked), getExtension: () => ({ UNMASKED_RENDERER_WEBGL: 2 }),
    }),
  }) as unknown as HTMLCanvasElement;
  it('is asked for by name, so that a picture drawn by the processor stays a still one', () => {
    expect(graphics(canvas('WebKit WebGL', 'ANGLE (NVIDIA, NVIDIA GeForce RTX 4060 Direct3D11 vs_5_0 ps_5_0, D3D11)'))).not.toBeNull();
    expect(graphics(canvas('Mali-G78'))).not.toBeNull();
    expect(graphics(canvas('WebKit WebGL', 'ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device), SwiftShader driver)'))).toBeNull();
    expect(graphics(canvas('WebKit WebGL', 'ANGLE (Microsoft, Microsoft Basic Render Driver Direct3D11 vs_5_0 ps_5_0, D3D11)'))).toBeNull();
    expect(graphics(canvas('llvmpipe (LLVM 15.0.7, 256 bits)'))).toBeNull();
    expect(graphics({ getContext: () => null } as unknown as HTMLCanvasElement)).toBeNull();
  });
});

describe('shaders', () => {
  it('let no invalid number out: the glow would spread one bad pixel over half the picture', () => {
    const glsl = read('./glsl.ts');
    expect(glsl).toContain('min(max(c, vec3(0.0)), vec3(64.0))');
    expect(glsl).not.toMatch(/outColor = (?!done\()/);
  });
});
