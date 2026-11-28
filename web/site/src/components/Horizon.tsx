// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero background: the "release horizon". Events fall towards a bright
// release line; after crossing it they take the colour of what Aftory can
// actually say about them (verified, affected, unknown). Canvas 2D, no deps.
import { useEffect, useRef } from 'react';
import { useReducedMotion } from '../hooks/motion';

const COLORS = {
  verified: [157, 219, 180],
  affected: [255, 170, 163],
  unknown: [176, 184, 196],
  accent: [209, 238, 145],
  info: [169, 198, 239],
} as const;
type RGB = readonly [number, number, number];

interface P { x: number; y: number; v: number; c: RGB; after: RGB; r: number; drift: number }

export default function Horizon() {
  const ref = useRef<HTMLCanvasElement | null>(null);
  const reduced = useReducedMotion();

  useEffect(() => {
    const canvas = ref.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    let w = 0, h = 0, dpr = 1, raf = 0, visible = true;
    const mouse = { x: 0.5, y: 0.4, tx: 0.5, ty: 0.4 };
    const ps: P[] = [];
    const afterPool: RGB[] = [COLORS.verified, COLORS.verified, COLORS.verified, COLORS.affected, COLORS.unknown, COLORS.unknown];

    const spawn = (initial = false): P => ({
      x: Math.random() * w,
      y: initial ? Math.random() * h : -10 - Math.random() * h * 0.3,
      v: 0.35 + Math.random() * 0.9,
      c: Math.random() < 0.7 ? COLORS.accent : COLORS.info,
      after: afterPool[Math.floor(Math.random() * afterPool.length)]!,
      r: 0.6 + Math.random() * 1.6,
      drift: (Math.random() - 0.5) * 0.25,
    });

    const resize = () => {
      const r = canvas.getBoundingClientRect();
      dpr = Math.min(2, window.devicePixelRatio || 1);
      w = r.width; h = r.height;
      canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      ps.length = 0;
      const n = Math.round(Math.min(140, (w * h) / 9000));
      for (let i = 0; i < n; i++) ps.push(spawn(true));
    };

    const glow = (x: number, y: number, rad: number, c: RGB, a: number) => {
      const g = ctx.createRadialGradient(x, y, 0, x, y, rad);
      g.addColorStop(0, `rgba(${c[0]},${c[1]},${c[2]},${a})`);
      g.addColorStop(1, `rgba(${c[0]},${c[1]},${c[2]},0)`);
      ctx.fillStyle = g;
      ctx.fillRect(x - rad, y - rad, rad * 2, rad * 2);
    };

    let t = 0;
    const frame = () => {
      raf = 0;
      if (!visible) return;
      t += 1;
      mouse.x += (mouse.tx - mouse.x) * 0.04;
      mouse.y += (mouse.ty - mouse.y) * 0.04;
      const lineY = h * 0.8;
      ctx.clearRect(0, 0, w, h);
      ctx.globalCompositeOperation = 'lighter';

      // Aurora curtain above the line.
      const cx = w * (0.35 + mouse.x * 0.3);
      for (let i = 0; i < 5; i++) {
        const k = t * 0.004 + i * 1.7;
        const x = cx + Math.sin(k) * w * 0.28 + (i - 2) * w * 0.09;
        const y = lineY - h * (0.18 + 0.12 * Math.sin(k * 1.3 + i));
        const c = i % 3 === 0 ? COLORS.accent : i % 3 === 1 ? COLORS.verified : COLORS.info;
        glow(x, y, Math.max(w, h) * (0.24 + 0.05 * Math.sin(k * 0.7)), c, 0.16);
      }

      // Release line with travelling hot spot.
      const hot = w * (0.5 + 0.1 * Math.sin(t * 0.005)) + (mouse.x - 0.5) * w * 0.15;
      const lg = ctx.createLinearGradient(0, 0, w, 0);
      lg.addColorStop(0, 'rgba(209,238,145,0)');
      lg.addColorStop(Math.max(0.01, Math.min(0.99, hot / w)), 'rgba(242,250,220,0.95)');
      lg.addColorStop(1, 'rgba(209,238,145,0)');
      ctx.fillStyle = lg;
      ctx.fillRect(0, lineY - 1, w, 2);
      glow(hot, lineY, Math.min(w, 900) * 0.55, COLORS.accent, 0.3);
      // Light pillar rising from the hot spot: the moment of release.
      const pw = 70 + 30 * Math.sin(t * 0.02);
      const pg = ctx.createLinearGradient(0, 0, 0, lineY);
      pg.addColorStop(0, 'rgba(209,238,145,0)');
      pg.addColorStop(0.55, 'rgba(209,238,145,0.10)');
      pg.addColorStop(1, 'rgba(236,250,200,0.55)');
      ctx.save();
      ctx.fillStyle = pg;
      ctx.beginPath(); ctx.moveTo(hot - 3, lineY); ctx.lineTo(hot - pw, 0); ctx.lineTo(hot + pw, 0); ctx.lineTo(hot + 3, lineY); ctx.closePath();
      ctx.globalAlpha = 0.9; ctx.fill();
      const cg = ctx.createLinearGradient(0, lineY * 0.25, 0, lineY);
      cg.addColorStop(0, 'rgba(245,255,220,0)'); cg.addColorStop(1, 'rgba(245,255,220,0.6)');
      ctx.fillStyle = cg; ctx.fillRect(hot - 1, lineY * 0.25, 2, lineY * 0.75);
      ctx.restore();
      glow(hot, lineY, 120, [255, 255, 240], 0.35);

      // Events.
      for (const p of ps) {
        const crossed = p.y > lineY;
        p.y += crossed ? p.v * 0.45 : p.v;
        p.x += p.drift + (crossed ? Math.sin((p.y + p.x) * 0.02) * 0.15 : 0);
        const c = crossed ? p.after : p.c;
        const fade = crossed ? Math.max(0, 1 - (p.y - lineY) / (h - lineY)) : Math.min(1, (p.y + 10) / (h * 0.3));
        ctx.fillStyle = `rgba(${c[0]},${c[1]},${c[2]},${0.75 * fade})`;
        ctx.beginPath();
        ctx.arc(p.x, p.y, p.r, 0, Math.PI * 2);
        ctx.fill();
        if (!crossed) {
          ctx.strokeStyle = `rgba(${c[0]},${c[1]},${c[2]},${0.18 * fade})`;
          ctx.lineWidth = p.r;
          ctx.beginPath(); ctx.moveTo(p.x, p.y); ctx.lineTo(p.x - p.drift * 30, p.y - p.v * 26); ctx.stroke();
        }
        if (Math.abs(p.y - lineY) < p.v) glow(p.x, lineY, 26, p.after, 0.5);
        if (p.y > h + 10) Object.assign(p, spawn());
      }
      ctx.globalCompositeOperation = 'source-over';
      if (!reduced) raf = requestAnimationFrame(frame);
    };

    const onMove = (e: PointerEvent) => {
      const r = canvas.getBoundingClientRect();
      mouse.tx = (e.clientX - r.left) / r.width;
      mouse.ty = (e.clientY - r.top) / r.height;
    };
    const io = new IntersectionObserver(([e]) => {
      visible = !!e?.isIntersecting;
      if (visible && !raf) raf = requestAnimationFrame(frame);
    });

    resize();
    frame();
    io.observe(canvas);
    window.addEventListener('resize', resize);
    window.addEventListener('pointermove', onMove, { passive: true });
    return () => {
      io.disconnect();
      window.removeEventListener('resize', resize);
      window.removeEventListener('pointermove', onMove);
      if (raf) cancelAnimationFrame(raf);
    };
  }, [reduced]);

  return <canvas ref={ref} className="horizon" aria-hidden="true" />;
}
