// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The one animation engine of the site. GSAP drives scenes and scroll-linked
// timelines; CSS keeps hover states and the Web Animations API keeps Afi's
// blinks. Everything here respects prefers-reduced-motion through the
// media conditions below, and every scene is created inside gsap.matchMedia
// or gsap.context so React unmounts revert it completely.
import gsap from 'gsap';
import { ScrollTrigger } from 'gsap/ScrollTrigger';
import { DrawSVGPlugin } from 'gsap/DrawSVGPlugin';
import { MotionPathPlugin } from 'gsap/MotionPathPlugin';
import { TextPlugin } from 'gsap/TextPlugin';

gsap.registerPlugin(ScrollTrigger, DrawSVGPlugin, MotionPathPlugin, TextPlugin);
// Hidden tabs: GSAP's ticker already sleeps with requestAnimationFrame.
gsap.config({ nullTargetWarn: false });
// Avoid jumps when the mobile address bar shows or hides.
ScrollTrigger.config({ ignoreMobileResize: true });

/** Easing system: one family, three speeds. */
export const EASE = {
  out: 'power3.out', // things arriving
  inOut: 'power2.inOut', // things travelling or transforming
  pop: 'back.out(1.7)', // small accents only (Afi, a stamp landing)
  scrub: 'none', // scroll-linked segments are eased by the scrub itself
};
/** Durations (s) for triggered sequences. Scroll-linked ones use timeline units. */
export const DUR = { micro: 0.25, short: 0.45, base: 0.7, long: 1.1 };

export const MQ = {
  full: '(min-width: 900px) and (min-height: 560px) and (prefers-reduced-motion: no-preference)',
  compact: '(max-width: 899.98px), (max-height: 559.98px)',
  motion: '(prefers-reduced-motion: no-preference)',
  reduced: '(prefers-reduced-motion: reduce)',
};

export { gsap, ScrollTrigger };
