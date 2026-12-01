// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Media conditions shared by GSAP scenes and plain React (kept out of the GSAP chunk).
export const MQ = {
  // full: pinned, scroll-scrubbed scenes (any width, phones included, when there is height and motion)
  full: '(min-height: 520px) and (prefers-reduced-motion: no-preference)',
  // phone: the full experience in a portrait composition
  phone: '(max-width: 899.98px) and (min-height: 520px) and (prefers-reduced-motion: no-preference)',
  compact: '(max-height: 519.98px)',
  motion: '(prefers-reduced-motion: no-preference)',
  reduced: '(prefers-reduced-motion: reduce)',
};
