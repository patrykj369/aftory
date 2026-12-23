#!/usr/bin/env node
// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Builds the social media kit: logos, profile banners, posts, stories, a
// carousel and ads for the seven profiles in the site's footer, PL and EN.
//   node brand/social/kit.mjs [--out DIR] [--only TEXT]
// Needs Node 22+, Playwright with Chromium, and `npm ci` in web/site (Inter and
// the icons come from there). No network. Copy: copy.mjs. Pictures: scenes/,
// rendered by web/site/render/social.py. Nothing is published by this script.
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { ads, carousel, cover, highlights, posts, ui } from './copy.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, '../..');
const opt = (n) => { const i = process.argv.indexOf(n); return i > 0 ? process.argv[i + 1] : ''; };
const OUT = opt('--out') || join(here, 'dist');
const ONLY = opt('--only');
const site = join(root, 'web/site/node_modules');
const url = (p) => pathToFileURL(p).href;
const afi = JSON.parse(readFileSync(join(root, 'assets/mascot/afi.json'), 'utf8'));
const INK = '#0B1220';

const esc = (s) => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;');
const rich = (s) => esc(s).replace(/\|/g, '<br>').replace(/\[(.+?)\]/g, '<mark>$1</mark>').replace(/ (\S{1,2}) /g, ' $1\u00a0');
const attrs = (a, ink) => Object.entries(a).map(([k, v]) => ` ${k}="${v === 'ink' ? ink : v}"`).join('');
const face = (f, ink = INK) => `<g fill="${ink}">${afi.faces[f].map(([t, a]) => `<${t}${attrs(a, ink)}/>`).join('')}</g>`;
const afiSvg = (f, body = '#80B5FF', ink = INK) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="12 17 136 116"><path d="${afi.body}" fill="${body}"/>${face(f, ink)}</svg>`;

const ICON = {
  fixed: '<circle cx="8" cy="8" r="6.4"/><path d="m5 8.2 2 2 4-4.3"/>',
  affected: '<path d="M8 1.5 15 14H1L8 1.5Z"/><path d="M8 6v4M8 11.6v.4"/>',
  pending: '<circle cx="8" cy="8" r="6.4"/><path d="M8 4.6V8l2.2 1.6"/>',
  stale: '<path d="M4 2h8M4 14h8M5 2c0 3 6 3 6 6s-6 3-6 6M11 2c0 3-6 3-6 6s6 3 6 6"/>',
  unknown: '<circle cx="8" cy="8" r="6.4"/><path d="M6.3 6.2a1.8 1.8 0 1 1 2.5 1.7c-.5.2-.8.6-.8 1.1v.3M8 11.4v.4"/>',
};
const st = (s, label) => `<span class="st st-${s}"><svg viewBox="0 0 16 16">${ICON[s]}</svg>${esc(label)}</span>`;
const lucide = {};
async function icon(name) {
  const m = await import(url(join(site, `lucide-react/dist/esm/icons/${name}.mjs`)));
  const node = m.__iconData?.node;
  if (!node) throw new Error(`lucide: no node data for ${name}`);
  return `<svg class="ic" viewBox="0 0 24 24">${node.map(([t, { key, ...a }]) => `<${t}${attrs(a)}/>`).join('')}</svg>`;
}

// ---------------------------------------------------------------- views laid on the rendered panels
const views = {
  day: (t, p) => [700, 700, `<div class="v"><div class="v-bar"><i></i>${t.base}<b>${t.day} ${p.day}</b></div>
    <p class="v-k">${t.release}</p><p class="v-ver">4.2.1</p>
    <ul>${t.nodes.map((n, i) => `<li><b>${n}</b><span class="v-sub">${p.rows[i][0]}</span>${st(p.rows[i][1], t.st[p.rows[i][1]])}</li>`).join('')}</ul>
    <div class="v-foot"><span>${t.published}<b>3/3</b></span><span>${t.verified}<b>${p.rows.filter((r) => r[1] === 'fixed').length}/3</b></span></div></div>`],
  record: (t) => [700, 700, `<div class="v"><div class="v-bar"><i></i>${t.evidence}<em>${t.record.valid}</em></div>
    <p class="v-title">${t.record.title}</p>
    <dl>${t.record.rows.map(([k, v], i, a) => `<div><dt>${k}</dt><dd>${i === a.length - 1 ? st('fixed', v) : v}</dd></div>`).join('')}</dl></div>`],
  campaign: (t) => [560, 643, `<div class="v v-camp"><div class="v-bar"><i></i>${t.camp.id}</div>
    <p class="v-title">${t.camp.title}</p><p class="v-prog"><span></span>${t.camp.done}</p>
    <ul>${['a-app', 'a-api', 'c-app', 'd-app'].map((n, i) => `<li>${st(i < 3 ? 'fixed' : 'unknown', '')}<div><b>${n}</b><span class="v-sub">${t.camp.why[i]}</span></div></li>`).join('')}</ul>
    <p class="v-btn">${t.camp.close}</p><p class="v-lock">${t.camp.lock}</p></div>`],
  build: (t, _p, i) => [760, 640, `<div class="v${i ? ' v-back' : ''}"><div class="v-bar"><i></i>${t.release} 4.2.1</div>
    <p class="v-k">${t.release}</p><p class="v-ver">4.2.1</p><p class="v-build">build-${431 + i}</p>
    <dl class="v-dl"><div><dt>${t.build.digest}</dt><dd>${i ? 'sha256:7f10be93…' : 'sha256:c3a9f04e…'}</dd></div><div><dt>${t.build.sbom}</dt><dd>CycloneDX</dd></div></dl>
    <p class="v-neq"><b>≠</b>${t.build.differs}</p></div>`],
  label: (t) => [694, 200, `<div class="ml"><p><span>${t.release}</span><b>4.2.1</b></p><p><span>build-431</span><span>sha256:c3a9f04e…</span></p></div>`],
};
const VIEW = {
  day: { A: views.day }, record: { A: views.record }, campaign: { A: views.campaign },
  builds: { A: (t, p) => views.build(t, p, 0), B: (t, p) => views.build(t, p, 1) }, nodes: { M: views.label }, module: { M: views.label },
};

// w x h element onto four points: the same homography as web/site/src/cinema/quad.ts
function matrix(w, h, [[x0, y0], [x1, y1], [x2, y2], [x3, y3]]) {
  const dx1 = x1 - x2, dx2 = x3 - x2, dy1 = y1 - y2, dy2 = y3 - y2, sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
  const den = dx1 * dy2 - dx2 * dy1, g = (sx * dy2 - dx2 * sy) / den, k = (dx1 * sy - sx * dy1) / den;
  const m = [(x1 - x0 + g * x1) / w, (y1 - y0 + g * y1) / w, 0, g / w, (x3 - x0 + k * x3) / h, (y3 - y0 + k * y3) / h, 0, k / h, 0, 0, 1, 0, x0, y0, 0, 1];
  return `matrix3d(${m.map((v) => +v.toFixed(8)).join(',')})`;
}

/** A rendered scene with Afi's face and the live views, sized `w` px wide and moved by (dx, dy). */
function sceneLayer(name, w, dx, dy, item, t) {
  const a = JSON.parse(readFileSync(join(here, `scenes/${name}.json`), 'utf8'));
  const h = (w * a.h) / a.w;
  const P = ([x, y]) => [x * w, y * h];
  let html = `<img src="${url(join(here, `scenes/${name}.webp`))}" style="width:${w}px;height:${h}px">`, defs = '';
  if (a.face) {
    const [c, x, y] = a.face.map(P);
    const ax = (x[0] - c[0]) / 20, bx = (x[1] - c[1]) / 20, cy = -(y[0] - c[0]) / 20, dY = -(y[1] - c[1]) / 20;
    const m = [ax, bx, cy, dY, c[0] - 80 * ax - 82.5 * cy, c[1] - 80 * bx - 82.5 * dY];
    html += `<svg class="ov" width="${w}" height="${h}"><g transform="matrix(${m.join(' ')})"><g transform="translate(0 ${item.view === 'module' ? -6 : 0})">${face(item.face ?? 'idle')}</g></g></svg>`;  // the module hides Afi's lower half: the eyes look up
  }
  for (const [k, view] of Object.entries(VIEW[item.view] ?? {})) {
    const [vw, vh, body] = view(t, item);
    const occ = a[`${k}_occ`] ?? [];
    const id = `m${k}`;
    if (occ.length) defs += `<mask id="${id}" maskUnits="userSpaceOnUse" x="0" y="0" width="${w}" height="${h}"><rect width="${w}" height="${h}" fill="#fff"/>${occ.map((o) => `<polygon fill="#000" points="${o.map((p) => P(p).join(',')).join(' ')}"/>`).join('')}</mask>`;
    html += `<div class="ov" style="width:${w}px;height:${h}px;${occ.length ? `mask:url(#${id})` : ''}"><div class="screen" style="width:${vw}px;height:${vh}px;transform:${matrix(vw, vh, a[k].map(P))}">${body}</div></div>`;
  }
  if (item.view === 'nodes') {
    html += ['fixed', 'affected', 'stale', 'unknown'].map((s, i) => { const [x, y] = P(a.M_s[i]); const d = w * item.k * (i % 2 ? 0.125 : 0.068), y0 = y + w * item.k * 0.038; return `<i class="lead" style="left:${x}px;top:${y0}px;height:${y + d - y0}px"></i><div class="tag" style="left:${x}px;top:${y + d}px">${st(s, t.node[s])}</div>`; }).join('');
  }
  if (item.view === 'fleet') {
    html += t.fleet.map(([n, v, s], i) => { const [x, y] = P(a.tags[i]); return `<div class="tag card" style="left:${x}px;top:${y}px"><b>${n}</b><span>${v}</span>${st(s, t.st[s])}</div>`; }).join('');
  }
  return `<svg width="0" height="0" style="position:absolute"><defs>${defs}</defs></svg><div class="layer" style="left:${dx}px;top:${dy}px;width:${w}px;height:${h}px">${html}</div>`;
}

// ---------------------------------------------------------------- page
const font = (f, r) => `@font-face{font-family:Inter;font-weight:100 900;src:url(${url(join(site, `@fontsource-variable/inter/files/inter-${f}-wght-normal.woff2`))}) format('woff2');unicode-range:${r}}`;
const css = `${font('latin', 'U+0000-00FF,U+2018-201F,U+2026,U+2260')}${font('latin-ext', 'U+0100-024F,U+20A0-20CF')}
*{box-sizing:border-box;margin:0;padding:0}ul{list-style:none}
body{font-family:Inter,sans-serif;color:#F2F6FC;-webkit-font-smoothing:antialiased}
.c{position:relative;overflow:hidden;background:#000}
.c.flat{background:radial-gradient(70% 55% at 50% 38%,#0f2a63 0%,#0a1730 45%,#070C17 100%)}
.layer{position:absolute}.layer img{display:block;position:absolute;left:0;top:0}.ov{position:absolute;left:0;top:0}
.screen{position:absolute;left:0;top:0;transform-origin:0 0;overflow:hidden}
.veil{position:absolute;inset:0}
.logo{position:absolute;display:block}
h1{font-weight:820;letter-spacing:-.05em;line-height:1.03;text-wrap:balance}
h1 mark{position:relative;display:inline-block;color:inherit;background:none;padding:0 .12em;margin:0 -.02em;white-space:nowrap;z-index:0}h1 mark::before{content:'';position:absolute;z-index:-1;inset:.06em 0 -.07em;background:#2968E8;border-radius:.1em}
.txt{position:absolute}.txt p{color:#B6C3D8;line-height:1.42;text-wrap:balance}
.cta{display:inline-block;background:#2968E8;color:#F2F6FC;font-weight:650;letter-spacing:-.01em}
.ex{position:absolute;color:#8494AE}
.st{display:inline-flex;align-items:center;gap:.45em;white-space:nowrap}.st svg{width:1.05em;height:1.05em;fill:none;stroke:currentColor;stroke-width:1.6;stroke-linecap:round;stroke-linejoin:round;flex:none}
.st-fixed{color:#80B5FF}.st-affected{color:#F2F6FC}.st-pending{color:#5E92F5}.st-stale{color:#A3B1C7}.st-unknown{color:#8F9DB6}
.tag{position:absolute;translate:-50% 0;background:rgba(9,15,28,.92);border:1px solid rgba(128,181,255,.28);border-radius:.55em;padding:.42em .7em;font-weight:650;white-space:nowrap}
.lead{position:absolute;width:2px;margin-left:-1px;background:rgba(128,181,255,.55)}.tag.card{display:grid;grid-template-columns:auto auto;gap:.15em .8em;padding:.6em .8em}.tag.card>span:nth-child(2){color:#A3B1C7;text-align:right}.tag.card .st{grid-column:1/-1}
.v{position:absolute;inset:0;background:#08101D;font-size:30px;display:flex;flex-direction:column}
.v-bar{display:flex;align-items:center;gap:16px;height:78px;padding:0 36px;border-bottom:1.5px solid rgba(242,246,252,.1);color:#B9C6DA;font-size:26px;flex:none}
.v-bar i{width:14px;height:14px;border-radius:50%;background:#80B5FF}.v-bar b{margin-left:auto;color:#F2F6FC;font-size:32px}.v-bar em{margin-left:auto;font-style:normal;font-size:23px;border:1.5px solid rgba(242,246,252,.2);border-radius:99px;padding:5px 16px}
.v-k{color:#B9C6DA;font-size:25px;margin:26px 36px 0}.v-ver{font-size:104px;font-weight:780;letter-spacing:-.05em;line-height:1;margin:2px 36px 0}
.v-title{font-size:44px;font-weight:720;letter-spacing:-.03em;margin:30px 36px 8px;line-height:1.1}
.v ul{margin:18px 36px 0}.v li{display:grid;grid-template-columns:1.45fr .6fr 1.35fr;align-items:center;height:87px;border-top:1.5px solid rgba(242,246,252,.1)}
.v li b{font-weight:660}.v-sub{color:#A3B1C7}.v li .st{font-weight:600}
.v-foot{margin-top:auto;height:96px;display:flex;align-items:center;justify-content:space-between;padding:0 36px;background:#0B1220;border-top:1.5px solid rgba(242,246,252,.1);color:#B9C6DA;font-size:22px}.v-foot b{color:#F2F6FC;font-size:34px;margin-left:12px}
.v dl{margin:14px 36px 0}.v dl>div{display:grid;grid-template-columns:.85fr 1.35fr;align-items:center;height:82px;border-top:1.5px solid rgba(242,246,252,.1)}.v dt{color:#A3B1C7;font-size:27px}.v dd{font-weight:600}
.v-camp{font-size:28px}.v-camp .v-title{font-size:36px;margin-top:22px}.v-camp ul{margin-top:12px}.v-camp li{display:flex;gap:18px;height:78px}.v-camp li>div{display:grid}.v-camp li .v-sub{font-size:22px}.v-camp li .st{font-size:32px;gap:0}
.v-prog{margin:0 36px;font-size:22px;color:#B9C6DA}.v-prog span{display:block;height:9px;border-radius:9px;margin-bottom:9px;background:linear-gradient(90deg,#80B5FF 75%,rgba(242,246,252,.12) 75%)}
.v-btn{margin:auto 36px 8px;text-align:center;border:1.5px solid rgba(242,246,252,.16);border-radius:12px;padding:12px;color:rgba(242,246,252,.45);font-weight:650;font-size:24px}.v-lock{margin:0 36px 18px;font-size:21px;font-weight:600;text-align:center}
.v-build{font-size:36px;margin:10px 36px 0}.v-dl{margin-top:22px!important}.v-dl>div{height:70px!important}
.v-neq{display:flex;align-items:center;gap:18px;margin:auto 36px 28px;font-size:27px;font-weight:600;border:1.5px solid rgba(128,181,255,.35);border-radius:14px;padding:8px 22px}.v-neq b{font-size:46px;font-weight:400;color:#80B5FF;line-height:1.1}
.v-back>:not(.v-bar){margin-left:330px!important}.v-back .v-bar{padding-left:330px}.v-back dl>div{grid-template-columns:1fr}.v-back dt{display:none}.v-back .v-neq{display:none}.ml{position:absolute;inset:0;display:flex;align-items:center;justify-content:space-between;padding:0 34px;color:#DDE2EC}.ml p{display:grid;gap:4px}.ml p:last-child{justify-items:end;font-size:27px;color:#A3B1C7;gap:12px}.ml p:first-child span{font-size:23px;color:#A3B1C7}.ml b{font-size:104px;font-weight:800;letter-spacing:-.05em;line-height:.9}
.cmp .row{display:flex;align-items:center}.cmp .row .n{margin:0!important}.cmp b{display:block;font-weight:820;letter-spacing:-.05em;line-height:1}.cmp .n{display:flex;align-items:center;font-weight:760;letter-spacing:-.03em}.cmp .n i{display:inline-block;border-radius:50%;border:.09em solid currentColor}.cmp .n i.on{background:currentColor}
.rules{display:grid}.rules li{display:grid;grid-template-columns:auto 1fr}.rules b{font-weight:720;letter-spacing:-.025em}.rules p{grid-column:2}.ic{fill:none;stroke:#80B5FF;stroke-width:1.8;stroke-linecap:round;stroke-linejoin:round}`;

const wordmark = url(join(root, 'assets/wordmark/aftory-light.svg'));
const logo = (x, y, h) => `<img class="logo" src="${wordmark}" style="left:${x}px;top:${y}px;height:${h}px">`;
const style = (o) => Object.entries(o).map(([k, v]) => `${k}:${typeof v === 'number' ? `${v}px` : v}`).join(';');
const afi3d = (f, size, x, y) => {
  const { face: [c, px, py] } = JSON.parse(readFileSync(join(here, 'scenes/afi-solo.json'), 'utf8'));
  const k = size / 20;
  const m = [(px[0] - c[0]) * k, (px[1] - c[1]) * k, -(py[0] - c[0]) * k, -(py[1] - c[1]) * k];
  m.push(c[0] * size - 80 * m[0] - 82.5 * m[2], c[1] * size - 80 * m[1] - 82.5 * m[3]);
  return `<div class="layer" style="left:${x}px;top:${y}px;width:${size}px;height:${size}px"><img src="${url(join(here, 'scenes/afi-solo.webp'))}" style="width:100%;height:100%"><svg class="ov" width="${size}" height="${size}"><g transform="matrix(${m.join(' ')})">${face(f)}</g></svg></div>`;
};

// tall formats share a 1080 px wide sheet, wide ones differ
// where a crop of the tall master starts (master px of 2560); the racks bleed off the sheet, so they sit lower
const TOP = { '9x16': { racks: -170 }, '4x5': { racks: 330, module: 440, nodes: 440 }, '1x1': { racks: 495, console: 478 } };
const FORMAT = {
  '4x5': { w: 1080, h: 1350, top: 415, x: 72, y: 72, title: 92, body: 34, logo: 74 },
  '1x1': { w: 1080, h: 1080, top: 655, x: 64, y: 56, title: 76, body: 30, logo: 64 },
  '9x16': { w: 1080, h: 1920, top: 0, x: 80, y: 270, title: 104, body: 40, logo: 84 },
  '16x9': { w: 1600, h: 900, x: 88, y: 72, title: 84, body: 33, logo: 72, col: 575 },
  '1.91x1': { w: 1200, h: 628, x: 60, y: 48, title: 60, body: 25, logo: 54, col: 430 },
};

/** One post or ad in one format. */
async function card(item, lang, fk) {
  const f = FORMAT[fk], t = ui[lang], c = item[lang], wide = f.w > f.h;
  const len = (c.title ?? '').length, lines = wide && !c.title?.includes('|') ? 3 : 2;
  const size = f.title * (wide ? (len > 52 ? 0.72 : len > 44 ? 0.8 : len > 36 ? 0.88 : 1) : 1);
  const example = item.example ? `<p class="ex" style="${style({ ...(wide ? { left: f.x, bottom: f.y * 0.75 } : { right: f.x, top: f.y + f.logo * 0.52 }), 'font-size': f.body * 0.72 })}">${t.example}</p>` : '';
  let html = '';
  if (item.layout) html = await plain(item, lang, f, fk);
  else {
    const it = { ...item, k: wide ? 0.62 : 1 };
    if (wide) html += sceneLayer(`${item.scene}-wide`, f.w, 0, (f.h - (f.w * 1350) / 2400) / 2, it, t);
    else html += sceneLayer(`${item.scene}-tall`, f.w, 0, (-(TOP[fk]?.[item.scene] ?? f.top) * 1080) / 1440, it, t);
    const tail = `${c.body ? `<p style="${style({ 'font-size': f.body, 'margin-top': f.body * 0.8, 'max-width': wide ? f.col : f.w * 0.85 })}">${rich(c.body)}</p>` : ''}${item.cta ? `<span class="cta" style="${style({ 'font-size': f.body * 0.98, 'margin-top': f.body * 1.15, padding: `${f.body * 0.55}px ${f.body * 0.95}px`, 'border-radius': f.body * 0.45 })}">${t.cta}</span>` : ''}`;
    const h1 = `<h1 data-lines="${lines}" style="font-size:${size}px">${rich(c.title)}</h1>`;
    if (wide) html += `<div class="veil" style="background:linear-gradient(90deg,rgba(4,8,17,.94) 0%,rgba(4,8,17,.84) 34%,rgba(4,8,17,0) 56%)"></div><div class="txt" style="${style({ left: f.x, top: f.y + f.logo, bottom: f.y * 0.6, width: f.col, display: 'flex', 'flex-direction': 'column', 'justify-content': 'center', 'align-items': 'flex-start' })}">${h1}${tail}</div>`;
    else html += `<div class="txt" style="${style({ left: f.x, top: f.y + f.logo + f.body * 1.25, right: f.x })}">${h1}${tail}</div>`;
  }
  return { w: f.w, h: f.h, flat: !!item.layout, html: `${html}${logo(f.x, f.y, f.logo)}${example}`, tag: f.body * (wide ? 0.72 : 0.78) };
}

/** Cards without a scene: the two numbers, and the list of things Aftory does not do. */
async function plain(item, lang, f, fk) {
  const t = ui[lang], c = item[lang], wide = f.w > f.h, b = f.body;
  if (item.layout === 'compare') {
    const s = f.title * (wide ? 1.12 : 0.93);
    const n = (v, on, color) => `<span class="n" style="${style({ color, 'font-size': s * 0.8, gap: s * 0.18, 'margin-top': s * 0.16 })}">${v}${[0, 1, 2].map((i) => `<i class="${i < on ? 'on' : ''}" style="width:${s * 0.36}px;height:${s * 0.36}px"></i>`).join('')}</span>`;
    const top = fk === '9x16' ? 480 : fk === '4x5' ? 230 : wide ? f.y + f.logo + 50 : 170;
    if (wide) return `${afi3d(item.face, 470, f.w - 500, f.h - 330)}<div class="txt cmp" style="${style({ left: f.x, top: 215 })}">
      <div class="row" style="gap:${s * 0.6}px"><b style="font-size:${s}px">${t.published}</b>${n('3/3', 3, '#A3B1C7')}</div>
      <div style="font-size:${s * 1.3}px;color:#80B5FF;line-height:1.05;margin:${s * 0.12}px 0">≠</div>
      <div class="row" style="gap:${s * 0.6}px"><b style="font-size:${s}px">${t.verified}</b>${n('1/3', 1, '#80B5FF')}</div>
      <p style="font-size:${b}px;margin-top:${b * 1.7}px;max-width:760px">${rich(c.body)}</p></div>`;
    return `${afi3d(item.face, f.w * 0.5, f.w * 0.53, f.h - f.w * (fk === '9x16' ? 0.5 : 0.335))}
      <div class="txt cmp" style="${style({ left: f.x, right: f.x, top })}"><b style="font-size:${s}px">${t.published}</b>${n('3/3', 3, '#A3B1C7')}
      <div style="font-size:${s * 1.25}px;color:#80B5FF;line-height:1.05;margin:${s * 0.1}px 0">≠</div>
      <b style="font-size:${s}px">${t.verified}</b>${n('1/3', 1, '#80B5FF')}
      <p style="${style({ 'font-size': b, 'margin-top': b * 1.3, 'max-width': wide ? 760 : f.w * (fk === '9x16' ? 0.8 : 0.8) })}">${rich(c.body)}</p></div>`;
  }
  const icons = ['eye', 'key-round', 'user-check'];
  const li = c.rules.map(([k, v], i) => `<li style="column-gap:${b * 0.9}px"><span style="width:${b * 1.5}px;height:${b * 1.5}px;margin-top:${b * 0.05}px">${lucide[icons[i]]}</span><b style="font-size:${b * 1.32}px">${esc(k)}</b><p style="font-size:${b}px;margin-top:${b * 0.25}px">${rich(v)}</p></li>`).join('');
  if (wide) return `${afi3d(item.face, 430, 60, f.h - 330)}<div class="txt" style="${style({ left: f.x, top: f.y + f.logo + 60, width: 600 })}"><h1 style="font-size:${f.title}px">${rich(c.title)}</h1></div>
    <ul class="txt rules" style="${style({ left: 830, right: f.x, top: 0, bottom: 0, 'align-content': 'center', 'row-gap': b * 1.7 })}">${li}</ul>`;
  const top = f.y + f.logo + b * 1.25;
  return `${afi3d(item.face, f.w * 0.5, f.w * 0.52, f.h - f.w * (fk === '9x16' ? 0.6 : 0.36))}<div class="txt" style="${style({ left: f.x, right: f.x, top })}"><h1 style="font-size:${f.title}px">${rich(c.title)}</h1>
    <ul class="rules" style="${style({ 'margin-top': b * 1.9, 'row-gap': b * 1.35 })}">${li}</ul></div>`;
}

// ---------------------------------------------------------------- the list of files
const jobs = [];
const add = (path, page, scale = 1, extra = {}) => jobs.push({ path, page, scale, ...extra });
const L = ['pl', 'en'];

// logos
const avatar = (f = 'idle') => async (px) => ({ w: px, h: px, bg: 'radial-gradient(75% 75% at 50% 36%,#173B82 0%,#0E2350 45%,#0B1220 100%)', html: afi3d(f, px * 1.04, -px * 0.02, -px * 0.025) });
const flatAvatar = (bg, body, ink) => async (px) => ({ w: px, h: px, bg, html: `<div style="position:absolute;left:${px * 0.17}px;top:${px * 0.215}px;width:${px * 0.66}px">${afiSvg('idle', body, ink)}</div>` });
add('1-logo/avatar/afi-3d-1024.png', () => avatar()(1024));
add('1-logo/avatar/afi-plaski-granat-1024.png', () => flatAvatar('#0B1220', '#80B5FF', INK)(1024));
add('1-logo/avatar/afi-plaski-niebieski-1024.png', () => flatAvatar('#2968E8', '#F2F6FC', INK)(1024));
add('1-logo/afi-3d-przezroczysty-1600.png', async () => ({ w: 1600, h: 1600, bg: 'transparent', html: afi3d('idle', 1600, 0, 0) }), 1, { alpha: true });
for (const n of ['light', 'dark', 'mono-white', 'mono-black']) {
  add(`1-logo/aftory-${n}.svg`, null, 1, { copy: join(root, `assets/wordmark/aftory-${n}.svg`) });
  add(`1-logo/aftory-${n}-2000.png`, async () => ({ w: 2000, h: 913, bg: 'transparent', html: `<img class="logo" src="${url(join(root, `assets/wordmark/aftory-${n}.svg`))}" style="left:0;top:0;width:2000px">` }), 1, { alpha: true });
}
add('1-logo/afi.svg', null, 1, { copy: join(root, 'assets/mascot/cobalt/afi-idle.svg') });

/** Profile banner: a crop of a scene; x, y, h1 in px of the banner. `text: null` gives a picture without words. */
const banner = (w, h, scene, sw, dx, dy, text, item = {}) => async () => {
  const lang = text?.lang ?? 'en', c = cover[lang];
  let html = sceneLayer(scene, sw, dx, dy, { face: 'idle', ...item }, ui[lang]);
  if (text) {
    html += `<div class="txt" style="${style({ left: text.x, top: text.y })}">${text.logo ? `<img src="${wordmark}" style="display:block;height:${text.logo}px;margin-bottom:${text.gap ?? text.logo * 0.4}px">` : ''}<h1 style="font-size:${text.size}px;white-space:nowrap;line-height:1.04">${c.title.map((l) => rich(l)).join('<br>')}</h1>${text.line ? `<p style="font-size:${text.line}px;margin-top:${text.line * 0.8}px;white-space:nowrap">${c.line}</p>` : ''}</div>`;
  }
  return { w, h, html };
};
const P = '2-profile';
for (const [dir, px] of [['github', 500], ['discord', 512], ['linkedin', 400], ['reddit', 256], ['instagram', 1080], ['facebook', 720], ['x', 400]]) add(`${P}/${dir}/avatar-${px}.png`, () => avatar()(px));
for (const lang of L) {
  add(`${P}/linkedin/strona-firmowa-tlo-1512x256-${lang}.png`, banner(1512, 256, 'racks-pano', 1512, 0, -22, { lang, x: 330, y: 64, size: 42, line: 16 }), 2);
  add(`${P}/linkedin/profil-osobisty-tlo-1584x396-${lang}.png`, banner(1584, 396, 'racks-pano', 1584, 0, -24, { lang, x: 90, y: 40, size: 66, logo: 52, line: 22 }), 2);
  add(`${P}/x/naglowek-1500x500-${lang}.png`, banner(1500, 500, 'racks-pano', 1500, 0, 0, { lang, x: 84, y: 84, size: 66, logo: 56, line: 22 }), 2);
  add(`${P}/facebook/okladka-851x315-${lang}.png`, banner(851, 315, 'racks-pano', 945, 0, 0, { lang, x: 158, y: 74, size: 32, logo: 32, line: 11.5 }), 2);
  add(`${P}/github/social-preview-1280x640-${lang}.png`, banner(1280, 640, 'racks-wide', 1280, 0, -40, { lang, x: 72, y: 160, size: 50, logo: 60, gap: 44, line: 21 }), 1);
  add(`${P}/github/readme-baner-1280x426-${lang}.png`, banner(1280, 426, 'racks-pano', 1280, 0, 0, { lang, x: 64, y: 72, size: 56, logo: 52, line: 20 }), 2);
  add(`${P}/reddit/baner-komputer-1920x384-${lang}.jpg`, banner(1920, 384, 'racks-pano', 1920, 0, -52, { lang, x: 150, y: 74, size: 72, logo: 0, line: 25 }), 1);
}
add(`${P}/reddit/baner-telefon-1600x480.jpg`, banner(1600, 480, 'racks-pano', 1600, 0, -10, null), 1);
add(`${P}/discord/baner-serwera-960x540.png`, banner(960, 540, 'module-wide', 1750, -789, -262, null, { face: 'wink', view: 'module' }), 2);
add(`${P}/discord/tlo-zaproszenia-1920x1080.png`, banner(1920, 1080, 'racks-wide', 1920, 0, 0, null), 1);
for (const f of Object.keys(afi.faces)) {
  add(`${P}/discord/emoji/afi_${f}.png`, async () => ({ w: 128, h: 128, bg: 'transparent', html: `<div style="position:absolute;left:2px;top:11px;width:124px">${afiSvg(f)}</div>` }), 1, { alpha: true });
  add(`${P}/discord/naklejki/afi-${f}.png`, async () => ({ w: 320, h: 320, bg: 'transparent', html: afi3d(f, 362, -21, -24) }), 1, { alpha: true });
}
for (const h of highlights) add(`${P}/instagram/wyroznione/${h.id}.png`, async () => ({ w: 1080, h: 1920, bg: 'radial-gradient(520px 520px at 50% 50%,#173B82 0%,#0E2350 50%,#0B1220 100%)', html: `<div style="position:absolute;left:400px;top:820px;width:280px;height:280px">${lucide[h.icon]}</div>` }));

// posts, stories, carousel, ads
for (const lang of L) {
  for (const p of posts) for (const [fk, dir] of [['4x5', 'pion-1080x1350'], ['16x9', 'poziom-1600x900'], ['9x16', 'relacje-1080x1920']]) add(`3-posty/${dir}/${p.id}-${lang}.jpg`, () => card(p, lang, fk));
  carousel.slides.forEach((s, i) => add(`3-posty/karuzela-${carousel.id}/${lang}/${i + 1}.jpg`, () => card(s.rows ? { ...s, scene: 'console', view: 'day', example: true } : s, lang, '4x5'), 1, { pdf: lang }));
  for (const a of ads) for (const [fk, name, k] of [['1.91x1', '1200x628', 1], ['1x1', '1200x1200', 1200 / 1080], ['4x5', '1440x1800', 4 / 3], ['9x16', '1440x2560', 4 / 3], ['16x9', '1920x1080', 1.2]]) add(`4-reklamy/${a.id}/${name}-${lang}.jpg`, () => card({ ...a, cta: true }, lang, fk), k);
}

// ---------------------------------------------------------------- run
for (const n of ['eye', 'key-round', 'user-check', ...highlights.map((h) => h.icon)]) lucide[n] = await icon(n);
const { chromium } = createRequire(import.meta.url)('playwright');
const browser = await chromium.launch();
const list = jobs.filter((j) => !ONLY || j.path.includes(ONLY));
const tmp = join(here, '.page');
const doc = (p) => `<!doctype html><meta charset="utf-8"><style>${css}.tag{font-size:${p.tag ?? 20}px}</style><body><div class="c${p.flat ? ' flat' : ''}" style="width:${p.w}px;height:${p.h}px${p.bg ? `;background:${p.bg}` : ''}">${p.html}</div>`;
const problems = [];
let next = 0;
async function worker(id) {
  const ctx = {};
  for (let j; (j = list[next++]); ) {
    const file = join(OUT, j.path);
    mkdirSync(dirname(file), { recursive: true });
    if (j.copy) { writeFileSync(file, readFileSync(j.copy)); continue; }
    const p = await j.page();
    const page = (ctx[j.scale] ??= await browser.newPage({ deviceScaleFactor: j.scale }));
    await page.setViewportSize({ width: p.w, height: p.h });
    writeFileSync(`${tmp}${id}.html`, doc(p));
    await page.goto(url(`${tmp}${id}.html`));
    await page.evaluate(() => document.fonts.ready);
    // a long title shrinks until it takes the lines its format has room for
    await page.evaluate(() => document.querySelectorAll('h1[data-lines]').forEach((h) => {
      const max = +h.dataset.lines, full = parseFloat(h.style.fontSize);
      const lines = () => Math.round(h.getBoundingClientRect().height / (parseFloat(h.style.fontSize) * 1.03));
      for (let s = full; s > full * 0.6 && (lines() > max || h.scrollWidth > h.parentElement.clientWidth + (h.querySelector('mark') ? s * 0.12 : 0)); s -= 1) h.style.fontSize = `${s}px`;
    }));
    await page.evaluate(() => document.querySelectorAll('.tag').forEach((e) => {  // labels near the edge move in
      const r = e.getBoundingClientRect(), W = document.querySelector('.c').clientWidth, m = W * 0.03;
      e.style.marginLeft = `${Math.max(0, m - r.left) - Math.max(0, r.right - (W - m))}px`;
    }));
    // text must stay on the sheet and inside the panels it is laid on
    const bad = await page.evaluate(() => [...document.querySelectorAll('.txt, .txt h1, .txt p, .txt .n, .tag, .cta, .v *, .ml *')].filter((e) => {
      const r = e.getBoundingClientRect(), box = e.closest('.screen') ?? e.closest('.c'), s = box.getBoundingClientRect();
      return r.width && (r.left < s.left - 2 || r.right > s.right + 2 || r.top < s.top - 2 || r.bottom > s.bottom + 2 || (!e.closest('.layer') && e.scrollWidth > e.clientWidth + 2 && getComputedStyle(e).display !== 'inline'));
    }).map((e) => `${e.className || e.tagName}: ${e.textContent.slice(0, 40)}`));
    if (bad.length) problems.push(`${j.path}: ${bad.join(' | ')}`);
    await page.screenshot({ path: file, ...(file.endsWith('.jpg') ? { type: 'jpeg', quality: 93 } : { omitBackground: !!j.alpha }) });
  }
}
await Promise.all([0, 1, 2].map(worker));
// LinkedIn shows a multi-page PDF as a swipeable document
for (const lang of L) {
  const s = list.filter((j) => j.pdf === lang);
  if (!s.length) continue;
  const page = await browser.newPage();
  writeFileSync(`${tmp}p.html`, `<style>@page{size:1080px 1350px;margin:0}*{margin:0}img{display:block;width:1080px;height:1350px;break-after:page}img:last-child{break-after:auto}</style>${s.map((j) => `<img src="${url(join(OUT, j.path))}">`).join('')}`);
  await page.goto(url(`${tmp}p.html`));
  await page.pdf({ path: join(OUT, `3-posty/karuzela-${carousel.id}/linkedin-${lang}.pdf`), width: '1080px', height: '1350px', printBackground: true });
}
await browser.close();
for (const id of [0, 1, 2, 'p']) if (existsSync(`${tmp}${id}.html`)) rmSync(`${tmp}${id}.html`);
console.log(`${list.length} files in ${OUT}`);
if (problems.length) { console.log(`TEXT OUTSIDE ITS AREA (${problems.length}):\n${problems.join('\n')}`); process.exitCode = 1; }
