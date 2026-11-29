// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Hero scenery. One idea only: the release is a horizon, and the product
// window rises above it. The planet and its glow are painted once; the only
// running motion is a small glint orbiting the rim (a transform on a zero-size
// arm, so the compositor handles it without repainting anything).
export function HeroHorizon() {
  return (
    <div className="horizon" aria-hidden="true">
      <div className="horizon__dawn" />
      <div className="horizon__planet">
        <div className="horizon__arm"><i className="horizon__glint" /></div>
      </div>
    </div>
  );
}
