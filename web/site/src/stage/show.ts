// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Runs the stage behind the page. Sections marked with data-part name the part
// of the set they stand for; where the page is scrolled to says which part is
// shown and how far along it is. The page itself scrolls as any other does: the
// camera only follows it, on a short spring, so a step of the wheel becomes one
// smooth move. Nothing is drawn while the stage is covered or the tab is away,
// it rests at half rate while nothing moves, and it makes itself cheaper (or
// steps aside for still pictures) on a machine that cannot keep up.
import { Vector3, type Vector4 } from 'three';
import type { Copy } from '../i18n';
import { Engine, IN_TIME, TIERS } from './engine';
import { Hall, INTRO, dayNumber } from './hall';
import { guess } from './mode';
import { paint } from './paint';
import { pace, type Clock, type Part } from './part';
import { curve, frame, isTall, room, track, type View, type Win } from './shots';
import { Studio } from './studio';

interface Slot { el: HTMLElement; name: string; top: number; height: number; caps: HTMLElement[]; now: HTMLElement | null; key: string; told: boolean; win: Win; over: number }
/** `own`: the element sits in its section (and moves with it), not in the layer over the picture */
interface Mark { el: HTMLElement; own: boolean; low: boolean; aside: number; w: number; h: number }
const SPRING = 95;                 // how closely the camera follows the page (1/s²)
const NAP = 25;                    // seconds without scroll or pointer after which the picture stands still
const FULL = 13.5, ROOM = 9.5;     // milliseconds of the graphics card: too many for one picture, few enough to try a finer one

/** The best quality worth trying here; phones keep a step in hand for their battery. */
const wish = () => (window.matchMedia('(pointer: coarse)').matches ? 2 : 3);

export class Show {
  private e: Engine; private hall: Hall; private studio: Studio;
  private parts: Record<string, Part> = {};
  private slots: Slot[] = []; private tags = new Map<string, Mark>();
  private path = new Map<string, (u: number) => View>();
  private raf = 0; private last = 0; private t = 0; private intro = 0; private odd = false;
  private at = { name: '', u: 0, v: 0 };
  private ptr = { x: 0, y: 0, tx: 0, ty: 0, k: 0, on: false };
  private times: number[] = []; private slow = 0; private lost = 0; private rest = 0; private top = wish(); private judged = 0; private raised = -1;
  private beats: number[] = []; private asked = 0; private pace = 1; private turn = 0; private dt = 0;
  private closed = false; private ro: ResizeObserver; private v = new Vector3(); private hidden = false; private awaited = false; private vh = 0;

  constructor(private host: HTMLElement, canvas: HTMLCanvasElement, gl: WebGL2RenderingContext, copy: Copy, private onFail: (why: string) => void, day = false) {
    paint(day); this.e = new Engine(canvas, gl, day); this.e.tier = this.top;
    canvas.addEventListener('webglcontextlost', (ev) => { ev.preventDefault(); if (!this.closed) this.fail('the graphics card was taken away'); });
    this.size();
    this.hall = new Hall(this.e, copy); this.studio = new Studio(this.e, copy);
    for (const k of ['story', 'verdict', 'fleet'] as const) this.parts[k] = this.hall[k];
    document.querySelectorAll<HTMLElement>('[data-tag]').forEach((el) => this.tags.set(el.dataset.tag!, { el, own: !host.contains(el), low: false, aside: 0, w: 0, h: 0 }));
    this.ro = new ResizeObserver(() => { this.measure(); this.wake(); });
  }

  async open() {
    await this.e.prepare(this.hall);
    if (this.closed) return;
    this.hall.scene.children.forEach((o) => this.e.warm(o)); this.e.warmTrail();
    document.querySelectorAll<HTMLElement>('[data-part]').forEach((el) => this.slots.push({ el, name: el.dataset.part!, top: 0, height: 0, caps: [...el.querySelectorAll<HTMLElement>('[data-cap]')], now: el.querySelector('[data-now]'), key: '', told: false, win: { w: 0, h: 0 }, over: 0 }));
    this.measure();
    const slow = await this.settle();
    if (this.closed) return;
    if (slow) { this.fail(`${Math.round(slow)} ms for the plainest picture`); return; }
    this.ro.observe(document.body);
    // opened in the middle of the page: the lights are already on
    if (window.scrollY > window.innerHeight * 0.4) this.intro = INTRO + 9;
    window.addEventListener('scroll', this.wake, { passive: true }); window.addEventListener('resize', this.onResize, { passive: true });
    window.addEventListener('pointermove', this.onPointer, { passive: true }); document.addEventListener('visibilitychange', this.wake);
    document.documentElement.addEventListener('pointerleave', this.offPointer);
    this.frame(performance.now());
    this.host.classList.add('is-live');
    void this.furnish();
  }

  close() {
    if (this.closed) return;
    this.closed = true; cancelAnimationFrame(this.raf); this.ro.disconnect();
    window.removeEventListener('scroll', this.wake); window.removeEventListener('resize', this.onResize); window.removeEventListener('pointermove', this.onPointer);
    document.removeEventListener('visibilitychange', this.wake); document.documentElement.removeEventListener('pointerleave', this.offPointer);
    this.e.dispose();
  }
  private fail(why: string) { this.close(); this.onFail(why); }

  private wake = () => { if (!this.raf && !this.closed) { this.last = 0; this.raf = requestAnimationFrame(this.frame); } };
  private onResize = () => { this.size(); this.measure(); this.wake(); };
  private onPointer = (ev: PointerEvent) => {
    if (ev.pointerType !== 'mouse') return;
    this.ptr.tx = (ev.clientX / window.innerWidth) * 2 - 1; this.ptr.ty = 1 - (ev.clientY / window.innerHeight) * 2; this.ptr.on = true; this.rest = 0; this.wake();
  };
  private offPointer = () => { this.ptr.on = false; this.ptr.tx = this.ptr.ty = 0; };

  private size() {
    const w = this.host.clientWidth || window.innerWidth, h = this.host.clientHeight || window.innerHeight;
    // the address bar of a phone comes and goes: keep the picture's size through that
    if (Math.abs(w - this.e.w) < 2 && window.matchMedia('(pointer: coarse)').matches && Math.abs(h - this.e.h) < 140) return;
    this.e.resize(w, h, window.devicePixelRatio || 1); this.path.clear();
  }
  private measure() {
    const y = window.scrollY;
    // the style sheet says where a label hangs: over its point, below it, or beside it on the right
    this.tags.forEach((m) => { const [x = '', y = ''] = getComputedStyle(m.el).translate.split(' '); m.w = 0; m.low = parseFloat(y) > 0; m.aside = x.endsWith('%') ? 0 : parseFloat(x) || 0; });
    for (const s of this.slots) {
      const r = s.el.getBoundingClientRect(), pin = s.el.firstElementChild as HTMLElement;
      s.top = r.top + y; s.height = r.height;
      // where a text stands when its entrance is over, whatever moment of it this is
      const box = (q: string) => { const n = pin.querySelector<HTMLElement>(q); if (!n) return undefined; let top = 0, left = 0; for (let k: HTMLElement | null = n; k && k !== pin; k = k.offsetParent as HTMLElement | null) { top += k.offsetTop; left += k.offsetLeft; } return { top, left, bottom: top + n.offsetHeight, right: left + n.offsetWidth }; };
      const text = box('.part__copy, .caps'), right = s.el.classList.contains('part--right');
      // the lights of the result stand over their installations and under the counts: they need room too
      s.over = box('.verdict__sum')?.bottom ?? 84;
      const lights = s.name === 'verdict' ? Math.round((this.tags.get('v0')?.el.offsetHeight ?? 0) * 0.6) : 0;
      const win: Win = { w: this.e.w, h: this.e.h, seen: pin.offsetHeight, high: (box('.hero__copy, .orbit__head, .verdict__sum')?.bottom ?? NaN) + lights || undefined, low: box('.part__copy, .caps, .orbit__desc')?.top, beside: text && (right ? this.e.w - text.left : text.right) };
      if (JSON.stringify(win) !== JSON.stringify(s.win)) { s.win = win; this.path.clear(); }
    }
  }
  /** The camera's way through a part. Parts that run into each other share one, along the page. */
  private way({ name }: Slot): (u: number) => View {
    const known = this.path.get(name);
    if (known) return known;
    const take = this.slots.filter((s) => s.name === name || this.parts[s.name]?.after === name || this.parts[name]!.after === s.name), long = (s: Slot) => Math.max(1, s.height - this.vh);
    if (take.length < 2) { const w = track(this.parts[name]!.shots, take[0]!.win); this.path.set(name, w); return w; }
    const all = take.flatMap((s) => this.parts[s.name]!.shots.map((x) => [s.top + x.u * long(s), frame(x, s.win)] as const)), whole = curve(all.map(([y]) => y), all.map(([, f]) => f));
    for (const s of take) this.path.set(s.name, (u) => whole(s.top + u * long(s)));
    return this.path.get(name)!;
  }

  /** The rest of the set is made in small steps in the pauses between the pictures, faster if somebody waits for it. */
  private async furnish() {
    const { studio: s, e } = this;
    const pause = () => new Promise<void>((go) => { if (this.awaited || !window.requestIdleCallback) setTimeout(go, this.awaited ? 0 : 30); else window.requestIdleCallback(() => go(), { timeout: 200 }); });
    for (const _ of s.build()) { await pause(); if (this.closed) return; }
    await e.prepare(s);
    for (const o of s.scene.children) { if (this.closed) return; e.warm(o); await pause(); }
    if (this.closed) return;
    Object.assign(this.parts, s.parts); this.wake();
  }

  private frame = (now: number) => {
    this.raf = 0;
    if (this.closed || document.hidden) { this.hidden = true; return; }
    if (this.skip(now)) { this.raf = requestAnimationFrame(this.frame); return; }
    const y = window.scrollY, vh = window.innerHeight, gap = this.last ? Math.max(0, now - this.last) : 0, dt = this.last ? Math.min(0.05, gap / 1000) : 1 / 60;
    this.last = now;
    // the part that covers most of the window
    let best: Slot | null = null, most = 0;
    for (const s of this.slots) { const k = Math.min(s.top + s.height, y + vh) - Math.max(s.top, y); if (k > most) { most = k; best = s; } }
    if (!best || most < 2) { this.hideTags(); this.at.name = ''; return; }  // covered: the next scroll wakes it
    const goal = (y - best.top) / Math.max(1, best.height - vh), a = this.at;
    if (this.vh !== vh) { this.vh = vh; this.path.clear(); }
    const was = this.slots.find((s) => s.name === a.name);
    if (was && was !== best && (this.parts[best.name]?.after === was.name || this.parts[was.name]?.after === best.name)) {
      // one take: the camera is as far behind the page, and as fast, as it was
      const r = Math.max(1, was.height - vh), k = r / Math.max(1, best.height - vh);
      a.name = best.name; a.u = goal + (a.u - (y - was.top) / r) * k; a.v *= k;
    }
    if (a.name !== best.name) {
      a.name = best.name; a.u = goal; a.v = 0; this.e.cut();
      // somebody jumped here past the story: its opening is over
      const s = this.slots[0]!; if (best !== s && best.top > s.top) this.wipe(s, 1);
    } else {
      // a critically damped spring, stepped finely enough to stay smooth at any frame rate
      const n = Math.max(1, Math.ceil(dt / 0.008)), h = dt / n, c = 2 * Math.sqrt(SPRING);
      for (let i = 0; i < n; i++) { a.v += ((goal - a.u) * SPRING - a.v * c) * h; a.u += a.v * h; }
    }
    const part = this.parts[a.name];
    this.awaited = !part;
    if (!part) { this.host.classList.add('is-empty'); this.raf = requestAnimationFrame(this.frame); return; }
    this.host.classList.remove('is-empty');

    const p = this.ptr, k = 1 - Math.exp(-dt * 6), moved = Math.abs(p.tx - p.x) + Math.abs(p.ty - p.y);
    p.x += (p.tx - p.x) * k; p.y += (p.ty - p.y) * k; p.k += ((p.on ? 1 : 0) - p.k) * (1 - Math.exp(-dt * 3));
    const moving = Math.abs(goal - a.u) * best.height > 1.5 || moved > 0.004 || this.intro < INTRO + 1.5 || part.busy === true;
    this.rest = moving ? 0 : this.rest + dt;
    this.t += dt; this.dt += dt; if (a.name === 'story' && a.u < 0.03) this.intro += dt; else if (this.intro < INTRO) this.intro = INTRO;
    if (this.rest > NAP) { this.rest = 0; return; }  // nobody is there: the next scroll or pointer wakes it
    // nothing moves but the small life of the set: every other frame will do
    this.odd = !this.odd;
    if (this.rest > 0.4 && this.odd && this.pace < 2) { this.raf = requestAnimationFrame(this.frame); return; }
    if (this.rest > 1.5 && this.e.tier < this.top && !this.e.meter.ms) this.improve(part, a.u);

    this.draw(part, a.u);
    if (this.e.meter.ms) this.weigh(now); else if (moving && gap) this.govern(gap);
    if (!this.closed) this.raf = requestAnimationFrame(this.frame);
  };

  /** Whether this refresh of the screen passes without a picture, so that they come at an even pace. */
  private skip(now: number) {
    const gap = now - this.asked; this.asked = now;
    if (gap > 2 && gap < 40) { this.beats.push(gap); if (this.beats.length > 24) this.beats.shift(); }
    if (this.beats.length < 12) return false;
    const was = this.pace, beat = [...this.beats].sort((a, b) => a - b)[4]!;
    this.pace = pace(beat, this.e.meter.ms, was);
    if (was !== this.pace) { this.e.time = this.pace > 1 ? 0.78 * this.pace * beat : IN_TIME; this.host.dataset.pace = String(this.pace); }
    return ++this.turn % this.pace > 0;
  }

  private draw(part: Part, u: number) {
    const { e, ptr, t } = this, tall = isTall(e.w, e.h), slot = this.slots.find((s) => s.name === this.at.name)!;
    e.text = 1 - room(slot.win, true)[3];
    const view = this.way(slot)(u), sway = part.sway ?? 1;
    // the set breathes a little, and leans towards the pointer
    view.az += (Math.sin(t * 0.21) * 0.5 - ptr.x * 2.4) * sway; view.el += (Math.sin(t * 0.17 + 1) * 0.25 + ptr.y * -1.1) * sway;
    view.el = Math.max(0.4, view.el);
    e.use(part.world); e.look(view);
    const spot = e.shared.uSpot!.value as Vector4;
    this.v.set(ptr.x, ptr.y, 0.5).unproject(e.cam).sub(e.cam.position).normalize().multiplyScalar(view.d * 0.86).add(e.cam.position);
    spot.set(this.v.x, Math.max(0.15, this.v.y), this.v.z, ptr.k * 1.5 * (view.d / 6) ** 2);
    const clock: Clock = { t, dt: Math.min(1 / 30, this.dt), intro: this.intro, pointer: [ptr.x, ptr.y], tall };
    this.dt = 0;
    const { fade, shade } = part.update(u, clock);
    e.draw(part.world, t, fade, shade);
    this.label(part, u, clock, fade);
  }

  /** Labels and buttons over points of the set. */
  private label(part: Part, u: number, c: Clock, fade: number) {
    const { e, v } = this, on = new Set<string>(), slot = this.slots.find((s) => s.name === this.at.name)!, y = window.scrollY;
    // what sits in the section has moved with it: by this much against the picture
    const off = Math.max(0, slot.top - y) + Math.min(0, slot.top + slot.height - window.innerHeight - y);
    let floor = Infinity;  // labels beside a pile of things are listed from below: none lies on the one under it
    for (const tag of part.tags) {
      const m = this.tags.get(tag.key);
      if (!m) continue;
      if (fade < 0.6 && tag.show(u, c)) {
        const p = tag.at(u, c), k = e.h / (2 * Math.tan((e.cam.fov * Math.PI) / 360)); v.set(...p); const d = v.distanceTo(e.cam.position); e.project(v, v);
        if (!tag.free && !m.w) { m.w = m.el.offsetWidth; m.h = m.el.offsetHeight; }
        // a label stays inside the window and below the header, or below the text that stands over the picture
        const w = tag.free ? 0 : m.w / 2 + 10, x = m.aside ? Math.min(e.w - m.w - m.aside - 10, v.x) : Math.min(e.w - w, Math.max(w, v.x)), top = tag.free ? v.y : m.aside ? (floor = Math.min(v.y, floor - m.h)) : Math.min(m.low ? e.h - m.h - 30 : e.h - 24, Math.max(m.low ? 96 : slot.over + 18 + m.h, v.y));
        m.el.style.transform = `translate3d(${x.toFixed(1)}px, ${(top - (m.own ? off : 0)).toFixed(1)}px, 0)`;
        if (tag.free) { m.el.style.setProperty('--m', (k / d).toFixed(1)); m.el.style.zIndex = String(100 - Math.round(d * 4)); }
        if (v.z < 1 && Math.abs(v.x - x) < 90) on.add(tag.key);
      }
      if (tag.state) {
        const s = tag.state(u);
        if (m.el.dataset.st !== s.state) { m.el.dataset.st = s.state; m.w = 0; m.el.querySelectorAll<HTMLElement>('[data-s]').forEach((n) => { n.hidden = n.dataset.s !== s.state; }); }
        const n = m.el.querySelector('[data-ver]'); if (n && n.textContent !== s.version) n.textContent = s.version;
      }
    }
    this.tags.forEach((m, k) => { if (m.el.classList.contains('is-on') !== on.has(k)) m.el.classList.toggle('is-on', on.has(k)); });
    this.caption(slot, part, u);
  }
  private hideTags() { this.tags.forEach((m) => m.el.classList.remove('is-on')); }

  /** The captions of a section change with the picture; the story's day counter runs with it. */
  private caption(slot: Slot, part: Part, u: number) {
    if (part.caps) {
      const at = part.caps.findIndex(([a, b]) => u >= a && u < b), gone = part.caps.filter(([, b]) => u >= b).length, key = `${at}|${gone}`;
      if (slot.key !== key) { slot.key = key; slot.caps.forEach((n, i) => { n.classList.toggle('is-on', i === at); n.classList.toggle('is-past', i < gone); }); }
      const told = u >= part.caps[0]![0] - 0.02 && !(gone === part.caps.length); if (slot.told !== told) { slot.told = told; slot.el.classList.toggle('is-told', told); }
    }
    if (slot.name !== 'story') return;
    const now = String(dayNumber(u)); if (slot.now && slot.now.textContent !== now) slot.now.textContent = now;
    this.wipe(slot, (u - 0.004) * 24);
  }
  /** How much of the opening's text is wiped away. */
  private wipe({ el }: Slot, k: number) { const sp = Math.max(0, Math.min(1, k)).toFixed(3); if (el.dataset.sp !== sp) { el.dataset.sp = sp; el.style.setProperty('--sp', sp); } }

  private quality(tier: number) { this.e.tier = tier; this.host.dataset.quality = String(tier); this.e.resize(this.e.w, this.e.h, window.devicePixelRatio || 1); }
  /** Milliseconds this machine needs for one picture, reading a pixel back so that it is really done. */
  private cost(part: Part, u: number) {
    const g = this.e.r.getContext(), t = performance.now();
    this.draw(part, u); g.readPixels(0, 0, 1, 1, g.RGBA, g.UNSIGNED_BYTE, new Uint8Array(4));
    return performance.now() - t;
  }
  /** Before the lights come on: a quality to begin with. Returns the milliseconds the plainest picture takes if that is
   *  too long, 0 otherwise. A card that has only just been given its programs, or a computer busy with something else,
   *  is slow at first: it is asked again a few times before the page does without it. */
  private async settle() {
    if (import.meta.env.DEV && 'stageTier' in window) { this.quality(Number(window.stageTier)); return 0; }
    const part = this.parts.story!, first = Math.min(this.top, guess(this.e.r.getContext() as WebGL2RenderingContext)); this.at.name = 'story';
    this.quality(0); this.cost(part, 0);
    for (let i = 0; ; i++) {
      const ms = Math.min(this.cost(part, 0), this.cost(part, 0));
      if (ms <= 45) break;
      if (i > 4) return ms;
      await new Promise((go) => setTimeout(go, 400));
      if (this.closed) return 0;
    }
    if (first) this.quality(first);
    this.at.name = '';
    return 0;
  }
  /** Where the browser tells how long the graphics card works: as fine a picture as it draws in time. */
  private weigh(now: number) {
    const { e } = this, ms = e.meter.full, was = e.tier;
    if (now - this.judged < 700) return;
    this.judged = now; this.slow = ms > FULL ? this.slow + 1 : 0;
    if (was > 0 && (this.slow > 1 || ms > FULL * 2)) {
      // it was tried and it was too much: no second try
      if (this.raised === was) this.top = was - 1;
      this.slow = 0; this.quality(was - 1);
    } else if (this.hopeless(e.meter.ms > 60, 6)) { this.fail(`${Math.round(e.meter.ms)} ms for one picture`); return; }
    else if (!this.lost && was < this.top && ms * (TIERS[was + 1]!.px / TIERS[was]!.px) < ROOM) this.quality(this.raised = was + 1);
    this.host.dataset.ms = e.meter.ms.toFixed(1); this.host.dataset.k = e.k.toFixed(2);
  }
  /** Far too slow `times` in a row even at the plainest quality: a computer that is busy with something else for a moment is not. */
  private hopeless(bad: boolean, times: number) { this.lost = bad && this.e.tier === 0 ? this.lost + 1 : 0; return this.lost >= times; }
  /** While the page rests: a graphics card that has woken up may manage a step more. */
  private improve(part: Part, u: number) {
    const now = this.e.tier; this.quality(now + 1); this.cost(part, u);
    if (this.cost(part, u) > 9) { this.top = now; this.quality(now); this.draw(part, u); }
  }

  /** Half a second of frames slower than about 50 a second makes the picture a step cheaper. */
  private govern(ms: number) {
    this.times.push(ms);
    if (this.times.length < 36) return;
    const m = this.times.sort((a, b) => a - b)[18]!; this.times = [];
    if (this.hidden) { this.hidden = false; return; }
    this.slow = m > 21 ? this.slow + 1 : 0; const over = this.hopeless(m > 70, 4);
    if (this.slow < 2) return;
    this.slow = 0;
    if (this.e.tier > 0) { this.top = this.e.tier - 1; this.quality(this.top); }
    else if (over) this.fail(`${Math.round(m)} ms from one picture to the next`);
  }
}
