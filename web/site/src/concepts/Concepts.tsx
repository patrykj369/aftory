// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Three hero directions, sketched in the real stack so they can be judged in
// motion. Polish copy only; all product data here is labelled demo data.
import { useEffect, useRef, useState, type ReactNode } from 'react';
import AfiFigure, { type Face } from '../components/AfiFigure';
import mark from '../../../../assets/aftermark.svg';

const reduced = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;

/** Eyes follow the pointer (one layout read per frame). */
function useLook(max = 7) {
  const eyes = useRef<SVGGElement | null>(null);
  useEffect(() => {
    if (reduced()) return;
    let raf = 0, x = 0, y = 0;
    const look = () => {
      raf = 0;
      const e = eyes.current; if (!e) return;
      const r = e.getBoundingClientRect();
      const dx = x - (r.left + r.width / 2), dy = y - (r.top + r.height / 2);
      const d = Math.hypot(dx, dy) || 1, k = Math.min(1, d / 260);
      e.style.transform = `translate(${(dx / d) * max * k}px, ${(dy / d) * max * 0.8 * k}px)`;
    };
    const on = (ev: PointerEvent) => { x = ev.clientX; y = ev.clientY; if (!raf) raf = requestAnimationFrame(look); };
    window.addEventListener('pointermove', on, { passive: true });
    return () => { window.removeEventListener('pointermove', on); cancelAnimationFrame(raf); };
  }, [max]);
  return eyes;
}

function Top({ cta, children }: { cta: string; children?: ReactNode }) {
  return (
    <header className="ctop">
      <a className="ctop__brand" href="#"><img src={mark} alt="" width={24} height={24} /><span>aftory</span></a>
      <nav className="ctop__nav">{['Jak to działa', 'Produkt', 'Gap Planner', 'FAQ', 'Licencja'].map((n) => <a key={n} href="#">{n}</a>)}</nav>
      <div className="ctop__end">{children}<a className="ctop__cta" href="#">{cta}</a></div>
    </header>
  );
}

/* ------------------------------------------------------------------ A --- */
// Paper & ink. Light, editorial, one object travels: Afi carries release
// 4.2.1 along the track; at every stop the evidence gets stamped.
const STOPS: { name: string; title: string; note: string; tone: string; face: Face }[] = [
  { name: 'Wydanie', title: 'Wydano 4.2.1', note: 'ticket mówi: naprawione', tone: 'ink', face: 'happy' },
  { name: 'Pobranie', title: 'Klient C pobrał instalator', note: 'to jeszcze nie dowód', tone: 'review', face: 'sus' },
  { name: 'Wdrożenie', title: 'app-01 zgłasza 4.2.1', note: 'deklaracja klienta', tone: 'info', face: 'idle' },
  { name: 'Runtime', title: 'Manifest z runtime', note: 'potwierdzone: build-432', tone: 'verified', face: 'happy' },
  { name: 'Ważność', title: 'Dowód ważny 30 dni', note: 'potem sprawdzamy znowu', tone: 'unknown', face: 'wink' },
];
const AT = (i: number) => 0.08 + i * 0.21;

export function ConceptA() {
  const [step, setStep] = useState(-1);
  const rider = useRef<HTMLDivElement | null>(null);
  const body = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (reduced()) { setStep(4); return; }
    let i = -1, t = 0, alive = true;
    const r = rider.current!, b = body.current!;
    const go = async () => {
      if (!alive) return;
      const next = i + 1 > 4 ? 0 : i + 1;
      if (next === 0 && i === 4) { setStep(-1); await new Promise((res) => (t = window.setTimeout(res, 500))); }
      const from = AT(Math.max(0, i === 4 ? 0 : i)), to = AT(next);
      if (i !== -1 || next !== 0) {
        r.animate([{ transform: `translateX(${from * 100}%)` }, { transform: `translateX(${to * 100}%)` }], { duration: i === 4 ? 900 : 1100, easing: 'cubic-bezier(.65,0,.35,1)', fill: 'forwards' });
        b.animate([
          { transform: 'translateY(0) scale(1)' }, { transform: 'translateY(4%) scale(1.06,.92)', offset: 0.12 },
          { transform: 'translateY(-34%) scale(.96,1.05)', offset: 0.5 }, { transform: 'translateY(3%) scale(1.06,.93)', offset: 0.88 },
          { transform: 'translateY(0) scale(1)' }], { duration: i === 4 ? 900 : 1100, easing: 'ease-out' });
        await new Promise((res) => (t = window.setTimeout(res, i === 4 ? 900 : 1100)));
      }
      i = next; setStep(i);
      t = window.setTimeout(go, i === 4 ? 3200 : 1900);
    };
    t = window.setTimeout(go, 900);
    return () => { alive = false; clearTimeout(t); };
  }, []);
  const face = step >= 0 ? STOPS[step]!.face : 'idle';
  return (
    <div className="ca">
      <Top cta="Zobacz w ruchu" />
      <section className="ca__hero">
        <h1>Bezpieczeństwo nie kończy się na <mark>wydaniu.</mark></h1>
        <div className="ca__side">
          <p className="ca__status"><i /> Wczesny etap · przygotowujemy zamknięty pilotaż</p>
          <p className="ca__lead">„Wysłaliśmy poprawkę” to nie to samo co „działa u klienta”. Aftory zbiera dowody od wydania do runtime i mówi wprost, czego jeszcze nie wiadomo.</p>
          <div className="ca__cta"><a className="cbtn cbtn--ink" href="#">Zobacz, jak to działa →</a><a className="cbtn cbtn--line" href="#">Wypróbuj planer</a></div>
        </div>
      </section>
      <section className="ca__track" aria-label="Droga wydania 4.2.1 (dane demo)">
        <p className="ca__label">Droga poprawki 4.2.1 u klienta C</p>
        <div className="ca__rail">
          <div className="ca__line"><i style={{ transform: `scaleX(${step < 0 ? 0 : AT(step)})` }} /></div>
          {STOPS.map((s, i) => (
            <div key={s.name} className={`ca__stop${i <= step ? ' is-on' : ''}`} style={{ left: `${AT(i) * 100}%` }}>
              <span className="ca__dot" />
              <span className="ca__name">{s.name}</span>
              <div className={`ca__stamp ca__stamp--${s.tone}`}><b>{s.title}</b><span>{s.note}</span></div>
            </div>
          ))}
          <div className="ca__rider" ref={rider} style={{ transform: `translateX(${AT(0) * 100}%)` }}>
            <div className="ca__afi" ref={body} data-face={face}>
              <AfiFigure shadeId="caShade" blink />
            </div>
          </div>
        </div>
        <p className="ca__demo">dane demo</p>
      </section>
    </div>
  );
}

/* ------------------------------------------------------------------ B --- */
// Evidence ledger. Dark, flat, mono, no glow. The hero is a ledger that writes
// itself; Afi sits on its edge and reads every new line.
const ROWS = [
  ['D+00', '09:12', 'portal', 'Wydano 4.2.1', 'ticket: naprawione', 'ink'],
  ['D+00', '14:40', 'klient C', 'Pobrano instalator', 'to nie dowód', 'review'],
  ['D+02', '08:03', 'app-01', 'Zgłoszona wersja 4.2.1', 'deklaracja', 'info'],
  ['D+05', '11:27', 'app-01', 'Manifest runtime: build-432', 'potwierdzone', 'verified'],
  ['D+05', '11:28', 'worker-01', 'Brak sygnału od 5 dni', 'nieznane', 'unknown'],
  ['D+09', '16:02', 'api-01', 'Rollback do 4.1.9', 'dotknięte', 'affected'],
] as const;

export function ConceptB() {
  const [n, setN] = useState(0);
  const eyes = useLook(5);
  useEffect(() => {
    if (reduced()) { setN(ROWS.length); return; }
    let k = 0;
    const t = window.setInterval(() => { k = k >= ROWS.length + 2 ? 1 : k + 1; setN(Math.min(k, ROWS.length)); }, 1300);
    return () => clearInterval(t);
  }, []);
  return (
    <div className="cb">
      <Top cta="Zobacz w ruchu" />
      <section className="cb__hero">
        <div className="cb__copy">
          <h1>Bezpieczeństwo<br />nie kończy się<br /><span>na wydaniu.</span></h1>
          <p className="cb__lead">Aftory prowadzi księgę dowodów dla każdej instalacji klienta: co pobrano, co wdrożono, co naprawdę działa. I uczciwie mówi, czego nie wiadomo.</p>
          <div className="cb__cta"><a className="cbtn cbtn--lime" href="#">Zobacz, jak to działa →</a><a className="cbtn cbtn--ghost" href="#">Wypróbuj planer</a></div>
          <p className="cb__status">Wczesny etap · zamknięty pilotaż w przygotowaniu</p>
        </div>
        <div className="cb__ledger">
          <div className="cb__afi" data-face={n >= 4 ? 'happy' : n >= 2 ? 'focus' : 'idle'}><AfiFigure shadeId="cbShade" eyesRef={eyes} blink /></div>
          <div className="cb__head"><span>Księga dowodów · klient C · 4.2.1</span><span className="cb__demo">dane demo</span></div>
          <ol className="cb__rows">
            {ROWS.map((r, i) => (
              <li key={i} className={`${i < n ? 'is-in' : ''}${i === n - 1 ? ' is-new' : ''}`}>
                <span className="cb__day">{r[0]}</span><span className="cb__time">{r[1]}</span><span className="cb__src">{r[2]}</span>
                <span className="cb__what">{r[3]}</span><span className={`cb__v cb__v--${r[5]}`}>{r[4]}</span>
              </li>
            ))}
          </ol>
          <div className="cb__sum"><span>Stan instalacji</span><b>1 potwierdzona · 1 dotknięta · 1 nieznana</b></div>
        </div>
      </section>
      <div className="cb__ruler" aria-hidden="true">{Array.from({ length: 41 }, (_, i) => <i key={i} className={i % 5 === 0 ? 'is-major' : ''}>{i % 10 === 0 ? <em>{`D+${i}`}</em> : null}</i>)}</div>
    </div>
  );
}

/* ------------------------------------------------------------------ C --- */
// Poster. Full-bleed brand lime, ink type, Afi as the giant protagonist who
// talks to the visitor. Flat colour, no gradients or glass.
export function ConceptC() {
  const eyes = useLook(12);
  const [face, setFace] = useState<Face>('idle');
  const lines = ['Cześć, jestem Afi. Pilnuję, co działa po wydaniu.', 'Pobranie to jeszcze nie dowód.', 'Pokażę Ci 40 dni z życia poprawki.'];
  const [li, setLi] = useState(0);
  useEffect(() => {
    if (reduced()) return;
    const t = window.setInterval(() => setLi((x) => (x + 1) % lines.length), 3600);
    return () => clearInterval(t);
  }, [lines.length]);
  return (
    <div className="cc">
      <Top cta="Zobacz w ruchu" />
      <section className="cc__hero">
        <h1>Bezpieczeństwo<br />nie kończy się<br />na wydaniu.</h1>
        <div className="cc__row">
          <p className="cc__lead">Aftory pokazuje, który build naprawdę działa u każdego klienta i czy poprawka jest potwierdzona, czy tylko wysłana.</p>
          <div className="cc__cta"><a className="cbtn cbtn--ink" href="#">Zobacz, jak to działa →</a><a className="cbtn cbtn--inkline" href="#">Wypróbuj planer</a></div>
        </div>
        <div className="cc__afi" data-face={face} onPointerEnter={() => setFace('happy')} onPointerLeave={() => setFace('idle')} onClick={() => setFace('wink')}>
          <p className="cc__bubble" key={li}>{lines[li]}</p>
          <div className="cc__disc" />
          <div className="cc__body"><AfiFigure shadeId="ccShade" eyesRef={eyes} blink /></div>
        </div>
        <p className="cc__status">Wczesny etap · zamknięty pilotaż w przygotowaniu</p>
      </section>
      <section className="cc__next">
        <p className="cc__day">Dzień 0</p>
        <h2>Ktoś pobiera poprawkę.<br /><span>Nic jeszcze nie wiadomo.</span></h2>
      </section>
    </div>
  );
}
