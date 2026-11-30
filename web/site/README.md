# Aftory — public website (PSCP-072)

Marketing site for Aftory, PL/EN. React + TypeScript + Vite, no external fonts loaded at runtime, CDNs, trackers or third-party services. Product views use synthetic data (`src/demo/`); by the owner's decision of 2026-11-29 they carry no "demo" labels, and one footer line says that product views on the page are illustrative (AGENTS.md, docs/12).

## Local commands

Requires Node.js 22+.

```bash
cd web/site
npm ci
npm run dev        # local dev server
npm run check      # typecheck + unit tests + production build
npm audit          # dependency vulnerability check (SCA)
npm run preview    # serve the production build from dist/
```

There is no CI/CD for this repository (ADR-013). Run the checks locally and paste the results into the PR.

## Structure

| Path | Purpose |
|---|---|
| `src/i18n.ts` | All copy, English and Polish. Language from `?lang=`, saved choice, then browser language. |
| `src/demo/ledger.ts` | Synthetic rollout timeline and simplified installation aggregation (docs/05 §4.4). |
| `src/demo/story.ts` | Node states and versions for the forty-day story, checked against the aggregation rules in tests. |
| `src/demo/planner.ts` | Small exact Evidence Gap Planner for the demo (docs/05 §5). |
| `src/demo/demo.test.tsx` | Tests that the demo never shows a forbidden state and that the planner is optimal on small inputs. |
| `src/components/` | Concept "Evidence in Motion" (v9). `Journey` (one scene driven by one camera: the hero assembles the infrastructure from an exploded drawing and Afi's landing ships release 4.2.1; on scroll the hero rewinds to day 0 and the camera follows days 0, 2, 5, 9 and 40 with their own mechanics (exploded view and a manifest card filed as a proof strip, rollback that appends a red proof, a freshness ring that runs out), ending with the published fix as a wireframe pulled out next to what the evidence confirms, 3/3 against 1/3; Afi narrates with a spring, hops and contextual faces, never deciding a state), `Install` (the three installation kinds as one family: a dark base with the kind's icon etched on its front and the version slab on top), `Days` (the same story as a plain vertical timeline on small screens and with reduced motion), `Statement` (published fix ≠ verified fix), `Fleet` (every installation in one place: installations, Aftory, what it produces), `Features` (four chapters, each its own composition; the topology sends evidence pulses down its edges, the campaign plays a refused "close as verified"; then the integrations as a band across the whole page and the three things Aftory never does), `Planner` (Evidence Gap Lab as an Aftory window in 16:9 on large screens, running the real solver), `Roles` (four role cards, each with a small piece of the interface that plays in order on entry, hover and click), `LicenseDoc` (a giant zero; on hover a dollar sign comes out and orbits it with the pointer; the free uses of PolyForm Noncommercial as a wallet of cards that slide out to be read), `Finale` (the wall of Afis, which drop in from above the first time it comes into view; their eyes follow the cursor), `Iso` (isometric projection and glass slabs), `SplitTitle`. |
| `src/links.ts` | Where "Download" points: the GitHub Releases page. The repository must be public and hold a release before the site goes live. |
| `src/components/` (shared) | `AfiFigure` (canonical Peak with all mascot faces), `Wordmark` ("aftory" with Afi peeking over the "o", used as the logo in the header, the app window and the footer), `Status`, `Footer` (social icons, copyright, a white‑and‑red heart, and the giant wordmark where Afi is the "o"), `LicensePage`. |
| `license.html`, `src/license-main.tsx` | Separate license page: short summary plus the unmodified `LICENSE.md` rendered as text (no HTML injected). |
| `src/socials.ts` | Footer social icons. Paths from Simple Icons (CC0; LinkedIn from v10.4.0). The marks are trademarks of their owners; links point to each service's home page until Aftory has real profiles. |
| `src/motion/` | `gsap.ts` registers GSAP and its plugins and holds the easing system; `useMotion.ts` loads that module as a separate chunk after first render and sets scenes up (below-the-fold ones when the main thread is idle); `mq.ts` holds the media conditions. |
| `src/hooks/motion.ts` | Small DOM helpers without GSAP: reveal on enter, pausing CSS loops off screen, in-view flag, media query hook. |
| `src/styles.css` | Canonical tokens from docs/11, dark-first. |

Brand assets are imported from the repository root `assets/` (Aftermark, Afi Peak), not copied.

## Motion and performance

One animation engine: GSAP 3.15.1 (exact version) with ScrollTrigger, DrawSVGPlugin, MotionPathPlugin and TextPlugin. Small decorative loops are CSS or SVG (`animateMotion` in `Fleet`, the integrations band) and pause off screen. No smooth-scroll library and no scroll hijacking; native scrolling drives `ScrollTrigger` with a short scrub.

- First download is React and the page only (about 99 kB gzip of JS). GSAP (about 57 kB gzip) arrives as a second chunk; the hero scene stays hidden until its start states exist, at most 2.5 s.
- Scenes are built inside `gsap.matchMedia()` and reverted on unmount. Large pinned scenes only run at 900 × 560 and up with motion allowed; smaller screens and `prefers-reduced-motion` get still, complete compositions.
- Scroll-linked scenes are deterministic in both directions; Afi's face is derived from scroll progress (it smiles on the rail), never from a node state. The finale's Afis react to the pointer only.
- The Journey layout is measured, not guessed: the copy column follows the header's content edge, the scene takes what is left (capped by window height), and on scroll the camera frames the drawing between the caption and the right edge from the real layout (zoomed shots are clamped so the drawing never slides under the caption), so copy, caption and drawing never overlap at 1280–3440 px wide and short windows.
- The finale field uses no mask or blur: the clearing for the text is a set of Afis left out, one timer blinks a random Afi, and eye updates are computed in field coordinates so scrolling rewrites nothing.
- Animate `transform`, `opacity`, `clip-path` and SVG strokes only. No live `backdrop-filter` over moving content. Sections off screen pause their CSS loops (`usePauseOffscreen`); GSAP sleeps in hidden tabs with `requestAnimationFrame`.

**GSAP licence (needs owner approval).** GSAP is not open source. It is distributed under the "Standard 'no charge' license" (https://gsap.com/standard-license), free also for commercial use, with one restriction relevant to us: it may not be used in a product that competes with Webflow (a visual site builder). Aftory does not, but the owner should confirm this before publication.

## Fonts and icons

- Inter (variable), self-hosted from the npm package `@fontsource-variable/inter` 5.3.0, SIL Open Font License 1.1. The files are bundled into `dist/`; nothing is fetched from Google Fonts or another CDN.
- Icons from `lucide-react` 1.72.0, ISC license (Feather-derived icons MIT). Tree-shaken: only the icons used are bundled.

## Before publication

Not published anywhere. Publish only when the repository is public and has a first release, because "Download" points to its GitHub Releases page (`src/links.ts`). Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information. Also: replace the social links with real Aftory profiles (or remove the ones without a profile), and confirm the footer claim "We support all platforms" against the actual supported platforms.
