# Aftory — public website (PSCP-072)

Marketing site for Aftory, PL/EN. React + TypeScript + Vite, no external fonts, CDNs, trackers or third-party services. All product views use clearly marked synthetic demo data (`src/demo/`).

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
| `src/components/` | Concept "Evidence in Motion" (v8). One object, the lime release token `4.2.1` with Afi on it, travels through the page. `Journey` (hero entry sequence, then a pinned, scroll-scrubbed timeline of days 0, 2, 5, 9 and 40 on large screens), `Days` (the same story as a plain vertical timeline on small screens and with reduced motion), `Statement` (published fix ≠ verified fix, the culmination), `Features` (four chapters, each its own composition), `Planner` (Evidence Gap Lab: the real solver drawn as a bipartite graph), `Roles` (one product view re-arranged per role with GSAP Flip), `LicenseDoc` (the license as a document with verbatim clauses), `Finale` (the token lands once more), `Iso` (isometric projection and glass slabs), `SplitTitle`. |
| `src/components/` (shared) | `AfiFigure` (canonical Peak with all mascot faces, also the logo mark), `Status`, `Footer` (social icons, copyright, Afi peeking over the wordmark), `LicensePage`. |
| `license.html`, `src/license-main.tsx` | Separate license page: short summary plus the unmodified `LICENSE.md` rendered as text (no HTML injected). |
| `src/socials.ts` | Footer social icons. Paths from Simple Icons (CC0; LinkedIn from v10.4.0). The marks are trademarks of their owners; links point to each service's home page until Aftory has real profiles. |
| `src/motion/` | `gsap.ts` registers GSAP and its plugins and holds the easing system; `useMotion.ts` loads that module as a separate chunk after first render and sets scenes up (below-the-fold ones when the main thread is idle); `mq.ts` holds the media conditions. |
| `src/hooks/motion.ts` | Small DOM helpers without GSAP: reveal on enter, pausing CSS loops off screen, in-view flag, media query hook. |
| `src/styles.css` | Canonical tokens from docs/11, dark-first. |

Brand assets are imported from the repository root `assets/` (Aftermark, Afi Peak), not copied.

## Motion and performance

One animation engine: GSAP 3.15.1 (exact version) with ScrollTrigger, DrawSVGPlugin, MotionPathPlugin, TextPlugin and, loaded on the first role switch, Flip. No smooth-scroll library and no scroll hijacking; native scrolling drives `ScrollTrigger` with a short scrub.

- First download is React and the page only (about 93 kB gzip of JS). GSAP (about 57 kB gzip) arrives as a second chunk; the hero scene stays hidden until its start states exist, at most 2.5 s.
- Scenes are built inside `gsap.matchMedia()` and reverted on unmount. Large pinned scenes only run at 900 × 560 and up with motion allowed; smaller screens and `prefers-reduced-motion` get still, complete compositions.
- Scroll-linked scenes are deterministic in both directions; Afi's face is derived from scroll progress, never from a node state.
- Animate `transform`, `opacity`, `clip-path` and SVG strokes only. No live `backdrop-filter` over moving content. Sections off screen pause their CSS loops (`usePauseOffscreen`); GSAP sleeps in hidden tabs with `requestAnimationFrame`.

**GSAP licence (needs owner approval).** GSAP is not open source. It is distributed under the "Standard 'no charge' license" (https://gsap.com/standard-license), free also for commercial use, with one restriction relevant to us: it may not be used in a product that competes with Webflow (a visual site builder). Aftory does not, but the owner should confirm this before publication.

## Before publication

Not published anywhere. Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information. Also: replace the social links with real Aftory profiles (or remove the ones without a profile), and confirm the footer claim "We support all platforms" against the actual supported platforms.
