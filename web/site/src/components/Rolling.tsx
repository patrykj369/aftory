// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A number whose digits roll to their new value, like the counter of a meter.
// Only transforms move. Screen readers get the plain text once, not the strips.
const DIGITS = Array.from('0123456789');

export default function Rolling({ text }: { text: string }) {
  const chars = Array.from(text);
  return (
    <span className="roll">
      <span className="sr-only">{text}</span>
      <span className="roll__in" aria-hidden="true">
        {chars.map((c, i) => {
          // keyed from the right, so the ones stay the ones when the number gets longer
          const key = chars.length - i;
          return /\d/.test(c)
            ? <span className="roll__d" key={`d${key}`}><span style={{ transform: `translateY(${-10 * Number(c)}%)`, transitionDelay: `${Math.min(i, 6) * 28}ms` }}>{DIGITS.map((d) => <i key={d}>{d}</i>)}</span></span>
            : <span className="roll__c" key={`c${key}${c}`}>{c}</span>;
        })}
      </span>
    </span>
  );
}
