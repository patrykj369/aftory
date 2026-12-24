// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// GSAP drives the scroll-linked sequence made of page elements: the statement.
// The 3D pictures follow the scroll on their own (src/stage), CSS keeps the
// hover states and the entrances, and the Web Animations API keeps Afi's
// blinks. The sequence is created inside gsap.matchMedia, so reduced motion is
// respected and React unmounts revert it.
import gsap from 'gsap';
import { ScrollTrigger } from 'gsap/ScrollTrigger';

gsap.registerPlugin(ScrollTrigger);
// Hidden tabs: GSAP's ticker already sleeps with requestAnimationFrame.
gsap.config({ nullTargetWarn: false });
// Avoid jumps when the mobile address bar shows or hides.
ScrollTrigger.config({ ignoreMobileResize: true });

export { gsap, ScrollTrigger };
export { MQ } from './mq';
