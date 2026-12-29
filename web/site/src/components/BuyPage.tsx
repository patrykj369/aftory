// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The purchase page (docs/110). It has three faces: the order form, waiting for the
// payment to be confirmed, and the order itself with the key, which the links in the
// e-mails open too. Prices come from prices.ts; the shop checks that they are its own.
import { useEffect, useId, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { Check, Copy as CopyIcon } from 'lucide-react';
import type { Lang } from '../i18n';
import { copy } from '../i18n';
import { LEGAL_URL } from '../links';
import { count, money, PLANS, yearly } from '../prices';
import { usePage } from '../page';
import { amounts, getOffer, getOrder, isRefused, manageUrl, orderIn, placeOrder, type Buyer, type Offer, type Order, type Refused } from '../shop';
import { track } from '../stats';
import { buy } from '../texts/buy';
import { CONTACT_EVENT } from './ContactAfi';
import { Shell } from './pages';

const EMPTY: Buyer = { company: '', taxId: '', street: '', postalCode: '', city: '', country: 'PL', email: '' };
const FIELDS = ['company', 'taxId', 'street', 'postalCode', 'city', 'email'] as const;
const AUTOFILL: Record<(typeof FIELDS)[number], string> = { company: 'organization', taxId: 'off', street: 'street-address', postalCode: 'postal-code', city: 'address-level2', email: 'email' };
const ASK_EVERY = 3000, ASK_TIMES = 40;

const Write = ({ lang }: { lang: Lang }) => <button type="button" className="linklike" onClick={() => window.dispatchEvent(new Event(CONTACT_EVENT))}>{buy[lang].write}</button>;
const zl = (grosze: number, lang: Lang) => money(grosze / 100, lang);

function Trouble({ refused, lang }: { refused: Refused; lang: Lang }) {
  const e = refused.error;
  return <p className="buy__error" role="alert">{buy[lang].errors[e]} {(e === 'closed' || e === 'unavailable' || e === 'too_many' || e === 'missing') && <Write lang={lang} />}</p>;
}

function Form({ offer, lang, renews }: { offer: Offer; lang: Lang; renews: { token: string; order: Order } | null }) {
  const b = buy[lang], { to } = usePage(), id = useId();
  const canBuy = (n: number, y: boolean) => { const p = offer.plans.find((x) => x.installations === n); return !!p && (y ? p.year : p.month); };
  const [plan, setPlan] = useState<number>(() => {
    const asked = renews?.order.installations ?? Number(new URLSearchParams(window.location.search).get('plan'));
    return PLANS.find((p) => p.limit === asked)?.limit ?? PLANS[0].limit;
  });
  const [byYear, setByYear] = useState(() => renews?.order.yearly ?? new URLSearchParams(window.location.search).get('period') === 'year');
  const [buyer, setBuyer] = useState<Buyer>(() => renews?.order.buyer ?? { ...EMPTY, country: offer.countries[0]! });
  const [agreed, setAgreed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [refused, setRefused] = useState<Refused | null>(null);
  const form = useRef<HTMLFormElement | null>(null);
  const month = PLANS.find((p) => p.limit === plan)!.month;
  const sum = amounts(byYear ? yearly(month) : month, offer.vatPercent, buyer.country);
  const wrong = new Set(refused?.fields ?? []);
  const open = canBuy(plan, byYear);
  const names = new Intl.DisplayNames([lang], { type: 'region' });
  const set = (k: keyof Buyer, v: string) => { setBuyer((x) => ({ ...x, [k]: v })); setRefused((r) => (r?.fields ? { ...r, fields: r.fields.filter((f) => f !== k) } : r)); };

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (busy) return;
    // the browser's own bubbles speak its language and not the page's, so the fields are checked here
    const missing = FIELDS.filter((f) => !buyer[f].trim());
    if (missing.length || !agreed) {
      setRefused({ error: 'fields', fields: [...missing, ...(agreed ? [] : ['terms'])] });
      return;
    }
    setBusy(true);
    setRefused(null);
    const answer = await placeOrder({ ...buyer, installations: plan, yearly: byYear, total: sum.total, lang, terms: offer.terms, renews: renews?.token ?? null });
    if (isRefused(answer)) { setRefused(answer); setBusy(false); return; }
    track('buy-pay', { installations: plan, period: byYear ? 'year' : 'month' });
    window.location.assign(answer.url);
  };
  // coming back with the browser's "back" shows the page as it was left, with the button still busy
  useEffect(() => { const back = () => setBusy(false); window.addEventListener('pageshow', back); return () => window.removeEventListener('pageshow', back); }, []);
  useEffect(() => { if (refused?.fields?.length) form.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(); }, [refused?.error, busy]); // eslint-disable-line react-hooks/exhaustive-deps

  const field = (f: (typeof FIELDS)[number]) => (
    <div className={`buy__field buy__field--${f}`} key={f}>
      <label htmlFor={`${id}${f}`}>{f === 'taxId' && buyer.country === 'PL' ? b.fields.taxIdPl : b.fields[f]}</label>
      <input id={`${id}${f}`} type={f === 'email' ? 'email' : 'text'} autoComplete={AUTOFILL[f]} maxLength={200} value={buyer[f]} onChange={(e) => set(f, e.target.value)}
        aria-invalid={wrong.has(f) || undefined} aria-describedby={wrong.has(f) ? `${id}${f}-e` : undefined} />
      {wrong.has(f) && <small id={`${id}${f}-e`}>{b.wrong[f]}</small>}
    </div>
  );

  return (
    <form className="buy" ref={form} onSubmit={(e) => void submit(e)} noValidate>
      <div className="buy__form">
        <fieldset>
          <legend>{b.period}</legend>
          <div className="pcalc__bill">
            <i aria-hidden="true" style={{ transform: byYear ? 'translateX(100%)' : 'none' }} />
            <button type="button" aria-pressed={!byYear} onClick={() => setByYear(false)}>{copy[lang].pricing.monthly}</button>
            <button type="button" aria-pressed={byYear} onClick={() => setByYear(true)}>{copy[lang].pricing.yearly} <span>{copy[lang].pricing.less}</span></button>
          </div>
        </fieldset>
        <fieldset>
          <legend>{b.plan}</legend>
          <div className="buy__plans">
            {PLANS.map((p) => (
              <label key={p.limit} className={p.limit === plan ? 'is-on' : undefined}>
                <input type="radio" name="plan" checked={p.limit === plan} onChange={() => setPlan(p.limit)} />
                <span>{b.upTo.replace('{n}', count(p.limit, lang))}</span>
                <b>{canBuy(p.limit, byYear) ? money(byYear ? yearly(p.month) : p.month, lang) : b.gone}</b>
              </label>
            ))}
          </div>
        </fieldset>
        <fieldset>
          <legend>{b.company}</legend>
          <div className="buy__fields">
            {field('company')}
            {offer.countries.length > 1 && (
              <div className="buy__field buy__field--country">
                <label htmlFor={`${id}country`}>{b.fields.country}</label>
                <select id={`${id}country`} autoComplete="country" value={buyer.country} onChange={(e) => set('country', e.target.value)}>
                  {offer.countries.map((c) => <option key={c} value={c}>{names.of(c)}</option>)}
                </select>
              </div>
            )}
            {FIELDS.slice(1).map(field)}
          </div>
          <p className="buy__note">{b.elsewhere} <Write lang={lang} /></p>
        </fieldset>
      </div>
      <aside className="buy__sum" aria-label={b.summary}>
        <h2>{b.summary}</h2>
        <p>{b.license.replace('{n}', count(plan, lang))}, {byYear ? b.year : b.month}</p>
        <dl>
          <div><dt>{b.net}</dt><dd>{zl(sum.net, lang)}</dd></div>
          {sum.vat > 0 && <div><dt>{b.vat.replace('{x}', String(offer.vatPercent))}</dt><dd>{zl(sum.vat, lang)}</dd></div>}
          <div className="buy__total" aria-live="polite"><dt>{b.total}</dt><dd>{zl(sum.total, lang)}</dd></div>
        </dl>
        <p className="buy__note">{byYear ? b.yearly : b.monthly} {sum.vat === 0 && b.noVat}</p>
        {renews && <p className="buy__note">{(byYear && renews.order.yearly ? b.extends : b.extendsNow).replace('{x}', renews.order.number)}</p>}
        <label className="buy__agree">
          <input type="checkbox" checked={agreed} onChange={(e) => { setAgreed(e.target.checked); setRefused(null); }} aria-invalid={wrong.has('terms') || undefined} />
          <span>{b.agree[0]}<a href={to('terms')} target="_blank">{b.agree[1]}</a>{b.agree[2]}<a href={LEGAL_URL[lang].agreement} target="_blank" rel="noopener noreferrer">{b.agree[3]}</a>{b.agree[4]}</span>
        </label>
        {wrong.has('terms') && <p className="buy__error" role="alert">{b.agreeFirst}</p>}
        <button className="btn btn--primary btn--lg" disabled={busy || !open}>{busy ? b.paying : b.pay}</button>
        {!open ? <Trouble refused={{ error: 'closed' }} lang={lang} /> : refused && !(refused.fields?.length === 1 && wrong.has('terms')) && <Trouble refused={refused} lang={lang} />}
        <p className="buy__note">{b.after}</p>
        <p className="buy__seller"><b>{b.seller}</b> {offer.seller.name}, {offer.seller.address}{offer.seller.taxId && `, ${b.tax} ${offer.seller.taxId}`}, <a href={`mailto:${offer.seller.email}`}>{offer.seller.email}</a></p>
      </aside>
    </form>
  );
}

function Bought({ token, order, lang, onExtend }: { token: string; order: Order; lang: Lang; onExtend: () => void }) {
  const b = buy[lang], { to } = usePage();
  const [copied, setCopied] = useState(false);
  const save = async () => {
    try { await navigator.clipboard.writeText(order.key!); setCopied(true); window.setTimeout(() => setCopied(false), 2000); } catch { /* no clipboard: the key can be selected by hand */ }
  };
  return (
    <div className="buy">
      <div className="buy__form">
        {order.key ? (
          <section aria-labelledby="key">
            <h2 id="key">{b.key}</h2>
            <code className="buy__key" tabIndex={0}>{order.key}</code>
            <button type="button" className="btn btn--primary" onClick={() => void save()}>{copied ? <Check size={17} aria-hidden="true" /> : <CopyIcon size={17} aria-hidden="true" />} <span aria-live="polite">{copied ? b.copied : b.copy}</span></button>
            <p>{b.paste}</p>
            <p className="buy__note">{b.sent.replace('{x}', order.buyer.email)}</p>
          </section>
        ) : <p>{b.ended}</p>}
      </div>
      <aside className="buy__sum">
        <dl className="buy__facts">
          <div><dt>{b.facts.company}</dt><dd>{order.buyer.company}</dd></div>
          <div><dt>{b.facts.plan}</dt><dd>{b.upTo.replace('{n}', count(order.installations, lang))}</dd></div>
          <div><dt>{b.facts.until}</dt><dd>{order.paidUntil && new Intl.DateTimeFormat(lang === 'pl' ? 'pl-PL' : 'en-GB', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(`${order.paidUntil}T00:00:00Z`))}</dd></div>
          <div><dt>{b.facts.number}</dt><dd>{order.number}</dd></div>
        </dl>
        {order.canRenew && <button type="button" className="btn btn--primary" onClick={onExtend}>{b.extend}</button>}
        {order.canManage && <a className="btn btn--line" href={manageUrl(token)}>{b.manage}</a>}
        <a className="btn btn--line" href={to('home', '#install')}>{b.install}</a>
      </aside>
    </div>
  );
}

export default function BuyPage() {
  const { lang } = usePage();
  const b = buy[lang];
  const [offer, setOffer] = useState<Offer | Refused | null>(null);
  const [token, setToken] = useState<string | null>(null);
  const [order, setOrder] = useState<Order | Refused | null>(null);
  const [asked, setAsked] = useState(0);
  const [extending, setExtending] = useState(false);

  useEffect(() => {
    void getOffer().then(setOffer);
    const read = () => { setToken(orderIn(window.location.hash)); setOrder(null); setAsked(0); setExtending(false); };
    read();
    window.addEventListener('hashchange', read);
    return () => window.removeEventListener('hashchange', read);
  }, []);

  // asks until the payment is confirmed, for two minutes; the e-mail comes anyway
  const settled = order !== null && (isRefused(order) ? order.error !== 'unavailable' : order.paid);
  useEffect(() => {
    if (!token || settled || asked >= ASK_TIMES) return;
    let gone = false;
    const timer = window.setTimeout(() => void getOrder(token).then((o) => {
      if (gone) return;
      setOrder(o);
      setAsked((n) => n + 1);
      if (!isRefused(o) && o.paid && asked > 0) track('buy-done', { installations: o.installations });
    }), asked === 0 ? 0 : ASK_EVERY);
    return () => { gone = true; window.clearTimeout(timer); };
  }, [token, asked, settled]);

  let title = b.title, body: ReactNode;
  if (token && !extending) {
    if (order && !isRefused(order) && order.paid) { title = b.done; body = <Bought token={token} order={order} lang={lang} onExtend={() => { setExtending(true); window.scrollTo(0, 0); }} />; }
    else if (order && isRefused(order) && settled) body = <Trouble refused={order} lang={lang} />;
    else body = <p className="buy__wait" role="status">{asked >= ASK_TIMES ? b.slow : <><i aria-hidden="true" />{b.waiting}</>}</p>;
  } else if (!offer) body = <p className="buy__wait" role="status"><i aria-hidden="true" />{b.loading}</p>;
  else if (isRefused(offer)) body = <Trouble refused={offer} lang={lang} />;
  else body = <Form offer={offer} lang={lang} renews={extending && order && !isRefused(order) ? { token: token!, order } : null} />;

  return (
    <Shell>
      <div className="wrap">
        <h1 className="page__title">{title}</h1>
        {offer && !isRefused(offer) && offer.test && <p className="buy__test">{b.test}</p>}
        {body}
        <noscript><p>{b.errors.unavailable}</p></noscript>
      </div>
    </Shell>
  );
}
