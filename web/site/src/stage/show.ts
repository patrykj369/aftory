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
import { Engine, TIERS } from './engine';
import { Hall, INTRO, dayNumber } from './hall';
import { guess } from './mode';
import type { Clock, Part } from './part';
import { isTall, room, track, type View, type Win } from './shots';
import { Studio } from './studio';

interface Slot { el: HTMLElement; name: string; top: number; height: number; caps: HTMLElement[]; now: HTMLElement | null; key: string; told: boolean; win: Win }
/** `own`: the element sits in its section (and moves with it), not in the layer over the picture */
interface Mark { el: HTMLElement; own: boolean; low: boolean; w: number; h: number }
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
  private times: number[] = []; private slow = 0; private rest = 0; private top = wish(); private judged = 0; private raised = -1;
  private closed = false; private ro: ResizeObserver; private v = new Vector3(); private hidden = false; private awaited = false;

  constructor(private host: HTMLElement, canvas: HTMLCanvasElement, gl: WebGL2RenderingContext, copy: Copy, private onFail: () => void) {
    this.e = new Engine(canvas, gl); this.e.tier = this.top;
    canvas.addEventListener('webglcontextlost', (ev) => { ev.preventDefault(); if (!this.closed) this.fail(); });
    this.size();
    this.hall = new Hall(this.e, copy); this.studio = new Studio(this.e, copy);
    this.parts.story = this.hall.story; this.parts.fleet = this.hall.fleet;
    document.querySelectorAll<HTMLElement>('[data-tag]').forEach((el) => this.tags.set(el.dataset.tag!, { el, own: !host.contains(el), low: el.classList.contains('tag--low'), w: 0, h: 0 }));
    this.ro = new ResizeObserver(() => { this.measure(); this.wake(); });
  }

  async open() {
    await this.e.prepare(this.hall);
    if (this.closed) return;
    this.hall.scene.children.forEach((o) => this.e.warm(o)); this.e.warmTrail();
    document.querySelectorAll<HTMLElement>('[data-part]').forEach((el) => this.slots.push({ el, name: el.dataset.part!, top: 0, height: 0, caps: [...el.querySelectorAll<HTMLElement>('[data-cap]')], now: el.querySelector('[data-now]'), key: '', told: false, win: { w: 0, h: 0 } }));
    this.measure();
    if (!this.settle()) { this.fail(); return; }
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
  private fail() { this.close(); this.onFail(); }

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
    this.tags.forEach((m) => { m.w = 0; });
    for (const s of this.slots) {
      const r = s.el.getBoundingClientRect(), pin = s.el.firstElementChild!, p = pin.getBoundingClientRect();
      s.top = r.top + y; s.height = r.height;
      const edge = (q: string, side: 'top' | 'bottom') => { const n = pin.querySelector(q); return n ? Math.round(n.getBoundingClientRect()[side] - p.top) : undefined; };
      const text = pin.querySelector('.part__copy, .caps')?.getBoundingClientRect(), right = s.el.classList.contains('part--right');
      const win: Win = { w: this.e.w, h: this.e.h, seen: p.height, high: edge('.hero__copy, .orbit__head', 'bottom'), low: edge('.part__copy, .caps, .orbit__desc', 'top'), beside: text && Math.round(right ? this.e.w - text.left : text.right) };
      if (JSON.stringify(win) !== JSON.stringify(s.win)) { s.win = win; this.path.delete(s.name); }
    }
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
    const y = window.scrollY, vh = window.innerHeight, gap = this.last ? Math.max(0, now - this.last) : 0, dt = this.last ? Math.min(0.05, gap / 1000) : 1 / 60;
    this.last = now;
    // the part that covers most of the window
    let best: Slot | null = null, most = 0;
    for (const s of this.slots) { const k = Math.min(s.top + s.height, y + vh) - Math.max(s.top, y); if (k > most) { most = k; best = s; } }
    if (!best || most < 2) { this.hideTags(); this.at.name = ''; return; }  // covered: the next scroll wakes it
    const goal = (y - best.top) / Math.max(1, best.height - vh), a = this.at;
    if (a.name !== best.name) { a.name = best.name; a.u = goal; a.v = 0; this.e.cut(); } else {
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
    const moving = Math.abs(goal - a.u) * best.height > 1.5 || moved > 0.004 || this.intro < INTRO + 1.5;
    this.rest = moving ? 0 : this.rest + dt;
    this.t += dt; if (a.name === 'story' && a.u < 0.03) this.intro += dt; else if (this.intro < INTRO) this.intro = INTRO;
    if (this.rest > NAP) { this.rest = 0; return; }  // nobody is there: the next scroll or pointer wakes it
    // nothing moves but the small life of the set: every other frame will do
    this.odd = !this.odd;
    if (this.rest > 0.4 && this.odd) { this.raf = requestAnimationFrame(this.frame); return; }
    if (this.rest > 1.5 && this.e.tier < this.top && !this.e.meter.ms) this.improve(part, a.u);

    this.draw(part, a.u);
    if (this.e.meter.ms) this.weigh(now); else if (moving && gap) this.govern(gap);
    if (!this.closed) this.raf = requestAnimationFrame(this.frame);
  };

  private draw(part: Part, u: number) {
    const { e, ptr, t } = this, tall = isTall(e.w, e.h);
    let path = this.path.get(this.at.name);
    const win = this.slots.find((s) => s.name === this.at.name)!.win;
    if (!path) { path = track(part.shots, win); this.path.set(this.at.name, path); }
    e.text = 1 - room(win, true)[3];
    const view = path(u), sway = part.sway ?? 1;
    // the set breathes a little, and leans towards the pointer
    view.az += (Math.sin(t * 0.21) * 0.5 - ptr.x * 2.4) * sway; view.el += (Math.sin(t * 0.17 + 1) * 0.25 + ptr.y * -1.1) * sway;
    view.el = Math.max(0.4, view.el);
    e.use(part.world); e.look(view);
    const spot = e.shared.uSpot!.value as Vector4;
    this.v.set(ptr.x, ptr.y, 0.5).unproject(e.cam).sub(e.cam.position).normalize().multiplyScalar(view.d * 0.86).add(e.cam.position);
    spot.set(this.v.x, Math.max(0.15, this.v.y), this.v.z, ptr.k * 1.5 * (view.d / 6) ** 2);
    const clock: Clock = { t, dt: 1 / 60, intro: this.intro, pointer: [ptr.x, ptr.y], tall };
    clock.dt = this.rest > 0.4 ? 1 / 30 : 1 / 60;
    const { fade, shade } = part.update(u, clock);
    e.draw(part.world, t, fade, shade);
    this.label(part, u, clock, fade);
  }

  /** Labels and buttons over points of the set. */
  private label(part: Part, u: number, c: Clock, fade: number) {
    const { e, v } = this, on = new Set<string>(), slot = this.slots.find((s) => s.name === this.at.name)!, y = window.scrollY;
    // what sits in the section has moved with it: by this much against the picture
    const off = Math.max(0, slot.top - y) + Math.min(0, slot.top + slot.height - window.innerHeight - y);
    for (const tag of part.tags) {
      const m = this.tags.get(tag.key);
      if (!m) continue;
      if (fade < 0.6 && tag.show(u, c)) {
        const p = tag.at(u, c), k = e.h / (2 * Math.tan((e.cam.fov * Math.PI) / 360)); v.set(...p); const d = v.distanceTo(e.cam.position); e.project(v, v);
        if (!tag.free && !m.w) { m.w = m.el.offsetWidth; m.h = m.el.offsetHeight; }
        // a label stays inside the window and below the header
        const w = tag.free ? 0 : m.w / 2 + 10, x = Math.min(e.w - w, Math.max(w, v.x)), top = tag.free ? v.y : Math.min(e.h - 24, Math.max(m.low ? 96 : 102 + m.h, v.y));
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
    const sp = Math.max(0, Math.min(1, (u - 0.004) * 24)).toFixed(3); if (slot.el.dataset.sp !== sp) { slot.el.dataset.sp = sp; slot.el.style.setProperty('--sp', sp); }
  }

  private quality(tier: number) { this.e.tier = tier; this.host.dataset.quality = String(tier); this.e.resize(this.e.w, this.e.h, window.devicePixelRatio || 1); }
  /** Milliseconds this machine needs for one picture, reading a pixel back so that it is really done. */
  private cost(part: Part, u: number) {
    const g = this.e.r.getContext(), t = performance.now();
    this.draw(part, u); g.readPixels(0, 0, 1, 1, g.RGBA, g.UNSIGNED_BYTE, new Uint8Array(4));
    return performance.now() - t;
  }
  /** Before the lights come on: a quality to begin with, or false if even the plainest picture takes too long. */
  private settle() {
    if (import.meta.env.DEV && 'stageTier' in window) { this.quality(Number(window.stageTier)); return true; }
    const part = this.parts.story!, first = Math.min(this.top, guess(this.e.r.getContext() as WebGL2RenderingContext)); this.at.name = 'story';
    this.quality(0); this.cost(part, 0);
    if (Math.min(this.cost(part, 0), this.cost(part, 0)) > 45) return false;
    if (first) this.quality(first);
    this.at.name = '';
    return true;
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
    } else if (ms > 60) { this.fail(); return; }
    else if (was < this.top && ms * (TIERS[was + 1]!.px / TIERS[was]!.px) < ROOM) this.quality(this.raised = was + 1);
    this.host.dataset.ms = e.meter.ms.toFixed(1); this.host.dataset.k = e.k.toFixed(2);
  }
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
    this.slow = m > 21 ? this.slow + 1 : 0;
    if (this.slow < 2) return;
    this.slow = 0;
    if (this.e.tier > 0) { this.top = this.e.tier - 1; this.quality(this.top); }
    else if (m > 70) this.fail();
  }
}
