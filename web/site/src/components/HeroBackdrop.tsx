// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero scenery. Deliberately static: a soft aurora tint and a horizon the
// product window rests on. Both are plain gradients, so they are painted once
// and cost nothing while scrolling (no filters, blend modes or loops).

export function HeroSky() {
  return <div className="hero__sky" aria-hidden="true" />;
}

export function HeroHorizon() {
  return <div className="horizon2" aria-hidden="true"><div className="horizon2__planet" /></div>;
}
