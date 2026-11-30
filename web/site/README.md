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
| `src/components/` | Art direction v13 (docs/15): the page is a product photograph of one object, the **Evidence Core**, prerendered in Blender and composed live. `Hero` (the hero intro as a 3 s video from the poster frame, then the pinned story: the core opens, the camera pulls back to three installations and days 0, 2, 5, 9 and 40 play out by scroll position, ending with 3/3 declared ≠ 1/3 confirmed; states from `src/demo/story.ts`, labels and Afi's face live on the frames), `Days` (the same story as a plain timeline on small screens and with reduced motion), `Statement` (published fix ≠ verified fix), `Features` (four panoramic scrubbed scenes: modules that cannot couple, the evidence capsule, the topology in space, the campaign ring that cannot close; then the three things Aftory never does), `Fleet` (the installation kinds in one architectural set with live installation cards), `Orbit` (the MVP integrations as metal plaques orbiting the core; hover or focus stops a plaque and explains it; planned ones listed apart), `Planner` (Evidence Gap Lab, the real solver, as a product window that turns frontal as it enters), `Roles` (one product window whose view switches with the role), `LicenseDoc` (the monumental zero and the permitted purposes of PolyForm Noncommercial), `Finale` (the closed core with Afi, then the download), `Install`/`Iso` (drawings used by `Days`), `SplitTitle`. |
| `src/cinema/` | `useScrub` (scroll position picks the frame; frames load coarse to fine near the viewport; compact screens and reduced motion get a key frame), `Scene` (a panoramic scene with live labels on per-frame anchors), `AfiFace` (Afi's official faces drawn on the rendered body from three projected points, with a spring gaze), `fit` (one crop for video, canvas and overlays), `*.json` (anchors exported by Blender). |
| `render/` | The Blender scenes, built only from code (no downloaded models, textures or HDRIs): `lib.py` (materials, shapes, lights, sequence runner), `core.py` (Evidence Core), `afi.py` (3D Afi from the canonical `assets/afi.svg` outline), `hero.py`, `story.py`, `feat_*.py`, `fleet.py`, `orbit.py`, `zero.py`, `finale.py`; `encode_hero.sh` and `encode_seq.sh` write `public/cinema/`. Needs Blender 5.x as the `bpy` Python module (`pip install bpy==5.3.0`, Python 3.13) and ffmpeg. |
| `src/links.ts` | Where "Download" points: the GitHub Releases page. The repository must be public and hold a release before the site goes live. |
| `src/components/` (shared) | `AfiFigure` (canonical Peak with all mascot faces), `Wordmark` ("aftory" with Afi peeking over the "o", used as the logo in the header, the app window and the footer), `Status`, `Footer` (social icons, copyright, a white‑and‑red heart, and the giant wordmark where Afi is the "o"), `LicensePage`. |
| `license.html`, `src/license-main.tsx` | Separate license page: short summary plus the unmodified `LICENSE.md` rendered as text (no HTML injected). |
| `src/socials.ts` | Footer social icons. Paths from Simple Icons (CC0; LinkedIn from v10.4.0). The marks are trademarks of their owners; links point to each service's home page until Aftory has real profiles. |
| `src/motion/` | `gsap.ts` registers GSAP and its plugins and holds the easing system; `useMotion.ts` loads that module as a separate chunk after first render and sets scenes up (below-the-fold ones when the main thread is idle); `mq.ts` holds the media conditions. |
| `src/hooks/motion.ts` | Small DOM helpers without GSAP: reveal on enter, pausing CSS loops off screen, in-view flag, media query hook. |
| `src/styles.css` | Canonical tokens from docs/11, dark-first. |

Brand assets are imported from the repository root `assets/` (Aftermark, Afi Peak), not copied.

## Motion and performance

Prerendered first: light, materials and depth come from Cycles renders, so the browser only decodes images and draws them on a canvas (no WebGL needed; nothing changes without it). Scroll-scrubbed scenes are pure functions of scroll position. The intro is a short video (AV1 where supported, H.264 otherwise) that starts after `load`. GSAP 3.15.1 remains for the scrubbed `Statement` and the planner; small UI motion is CSS. No smooth-scroll library and no scroll hijacking.

- First download is React and the page only (about 99 kB gzip of JS). GSAP (about 57 kB gzip) arrives as a second chunk; the hero scene stays hidden until its start states exist, at most 2.5 s.
- Scenes are built inside `gsap.matchMedia()` and reverted on unmount. Large pinned scenes only run at 900 × 560 and up with motion allowed; smaller screens and `prefers-reduced-motion` get still, complete compositions.
- Scroll-linked scenes are deterministic in both directions; Afi's face is derived from scroll progress (it smiles on the rail), never from a node state. The finale's Afis react to the pointer only.
- Scenes keep one crop for video, canvas and overlays (`src/cinema/fit.ts`), so live labels and Afi's face land on the rendered pixels at any window size; labels are text, never part of the render.
- Frames are WebP, fetched only when a scene comes near the viewport, coarse to fine (every 8th frame first), with at most four requests at a time; the nearest loaded frame is drawn until the exact one arrives.
- Animate `transform`, `opacity`, `clip-path` and SVG strokes only. No live `backdrop-filter` over moving content. Sections off screen pause their CSS loops (`usePauseOffscreen`); GSAP sleeps in hidden tabs with `requestAnimationFrame`.

**GSAP licence (needs owner approval).** GSAP is not open source. It is distributed under the "Standard 'no charge' license" (https://gsap.com/standard-license), free also for commercial use, with one restriction relevant to us: it may not be used in a product that competes with Webflow (a visual site builder). Aftory does not, but the owner should confirm this before publication.

## Fonts and icons

- Inter (variable), self-hosted from the npm package `@fontsource-variable/inter` 5.3.0, SIL Open Font License 1.1. The files are bundled into `dist/`; nothing is fetched from Google Fonts or another CDN.
- Icons from `lucide-react` 1.72.0, ISC license (Feather-derived icons MIT). Tree-shaken: only the icons used are bundled.

## Before publication

Not published anywhere. Publish only when the repository is public and has a first release, because "Download" points to its GitHub Releases page (`src/links.ts`). Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information. Also: replace the social links with real Aftory profiles (or remove the ones without a profile), and confirm the footer claim "We support all platforms" against the actual supported platforms.
