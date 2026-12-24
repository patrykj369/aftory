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
| `src/i18n.ts` | Copy of the front page, header and footer, English and Polish. |
| `src/routes.ts`, `src/allRoutes.ts`, `src/page.tsx` | One address per page and language: English at the root, Polish under `pl/`. The language switch is a plain link that keeps the section being read. The front page sends a visitor to Polish when they chose it before, or never chose and their browser prefers it; `?lang=` still works. |
| `src/components/pages.tsx`, `src/TextPage.tsx`, `src/pages.css` | Pages with text: blog, articles, all features, privacy, license, missing address. They are complete HTML from the build and React only attaches to it (`src/text-main.tsx`). |
| `src/blog/` | Articles, see "Adding an article" below. |
| `src/texts/` | The list of features (docs/80; only what is on main, with its limits) and the privacy page. |
| `src/markdown.tsx` | The small part of Markdown the texts use. It builds React elements, so HTML in a text stays text. |
| `src/head.ts` | Title, description, Open Graph, canonical address, `hreflang`, structured data, sitemap, RSS, `robots.txt` and `security.txt`. |
| `src/site.test.tsx` | Tests: links lead to built pages and existing repository files, both languages match, every Collector SDK is named, the privacy page names everything kept in the browser. |
| `src/demo/ledger.ts` | Synthetic rollout timeline and simplified installation aggregation (docs/05 §4.4). |
| `src/demo/story.ts` | Node states and versions for the forty-day story, checked against the aggregation rules in tests. |
| `src/demo/planner.ts` | Small exact Evidence Gap Planner for the demo (docs/05 §5). |
| `src/demo/demo.test.tsx` | Tests that the demo never shows a forbidden state and that the planner is optimal on small inputs. |
| `src/components/` | Art direction v13 (docs/15), "product in space": the scenes are prerendered in Blender (server racks, a workstation and lit physical panels) and the real Aftory views are live HTML laid onto those panels; no interface text is rendered into images. `Hero` (the hero intro as a 3 s video from the poster frame: a row of server racks with Afi on the first, the release path lights up and each rack confirms; then the pinned story: the camera moves between the installed base console, a data-centre rack row, a server and a workstation while days 0, 2, 5, 9 and 40 play out by scroll position; states from `src/demo/story.ts`, written into the console view per frame), `Days` (the same story as a plain timeline on small screens and with reduced motion), `Statement` (published fix ≠ verified fix, the story's conclusion; records beside the title only on screens wider than 2:1, above it otherwise), `Features` (four panoramic scrubbed scenes, each with a live product view on a panel: release 4.2.1 per build (`ReleaseView`), evidence from a server (`EvidenceView`), the topology with four node states (`TopologyView`), the campaign that cannot close (`CampaignView`); then the three things Aftory never does), `Fleet` (the installation kinds as racks and a workstation in one set with live installation cards), `Orbit` (the MVP integrations as metal plaques orbiting a server rack; hover or focus stops a plaque and explains it; planned ones listed apart), `Planner` (Evidence Gap Lab, the real solver, as a product window that turns frontal as it enters), `Roles` (one product window whose view switches with the role), `LicenseDoc` (the monumental zero and the permitted purposes of PolyForm Noncommercial), `Install` (the real install commands from docs/49 with one copy button, links to the guide and the code; says that the first package is being prepared until `HAS_RELEASE`), `Finale` (the release module with Afi, then the way to install), `ConsoleView`/`PanelViews`/`ReleaseView` (the views laid on panels, set larger than in the app so they read at the size they are seen), `SplitTitle`. |
| `src/cinema/` | `director` (the one scroll/resize/pointer listener and the one animation frame loop for every scene; which scenes are near and which is active; the smoothed pointer for parallax and Afi's gaze), `useScrub` (scroll position picks the frame; requested, loaded and displayed frames kept apart so overlays always follow the displayed one; a ±8 frame decode window within 96 MB per scene; picks the framing track nearest the window's aspect and the smallest quality profile that covers it, never upscaled; compact screens and reduced motion get a key frame), `tracks` + `tracks.json` (framing tracks and profiles per scene, written by `render/encode_tracks.py`; wide-track anchors are derived from the base ones), `hero-tracks.json` (the same for the hero, written by `render/hero_tracks.py`), `Scene` (a full-bleed scene with the copy in a safe column; the picture is framed so the set stays clear of it and uncut, labels flip away from the copy and step apart from each other and from live screens; live views on rendered panels via `screens`), `quad` (a CSS `matrix3d` homography from the 4 projected panel corners), `AfiFace` (Afi's official faces drawn on the rendered body from three projected points, with a spring gaze), `fit` (one crop for video, canvas and overlays, with an optional zoom-out), `*.json` (anchors exported by Blender). |
| `render/` | The Blender scenes, built only from code (no downloaded models, textures or HDRIs): `lib.py` (materials, shapes, lights, sequence runner), `infra.py` (server rack, workstation, floor light paths), `panels.py` (lit panels; exports the 4 projected screen corners per frame), `afi.py` (3D Afi from the canonical `assets/afi.svg` outline), `hero.py`, `story.py`, `feat_*.py`, `fleet.py`, `orbit.py`, `zero.py`, `finale.py`; `render_all.sh` renders every scene and the hero in all framing tracks (own framing, 21:9, 32:9; `AFTORY_GPU=OPTIX|CUDA` for a GPU, `SAMPLES`), `encode_tracks.py` and `encode_hero.sh` + `hero_tracks.py` write `public/cinema/` and the track manifests (docs/15 §10). Needs Blender 5.x as the `bpy` Python module (`pip install bpy==5.3.0`, Python 3.13) and ffmpeg. |
| `src/links.ts` | Public links (repository, install guide, changelog). `HAS_RELEASE = false` makes every install button lead to the install section; set it to `true` with the first release and the buttons become "Download" to GitHub Releases. |
| `src/prerender.tsx`, `scripts/prerender.mjs` | `npm run build` writes one HTML file per page and language. On the front page the text stays invisible in the browser until `main.tsx` draws the live page over it; the other pages show it at once. |
| `vite.config.ts` | Two templates (`index.html`, `text.html`) and a dev server that answers the same addresses as the build. |
| `src/components/` (shared) | `AfiFigure` (canonical Peak with all eight faces, read from `assets/mascot/afi.json`, the one source shared with the app and the exported SVG files; docs/65), `Wordmark` ("aftory" with Afi peeking over the "o", used as the logo in the header, the app window and the footer), `Status`, `Footer` (social icons, copyright, a white‑and‑red heart, and the giant wordmark where Afi is the "o"), `Topbar`. |
| `src/socials.ts` | Footer social icons. Paths from Simple Icons (CC0; LinkedIn from v10.4.0). The marks are trademarks of their owners; links point to each service's home page until Aftory has real profiles. |
| `src/motion/` | `gsap.ts` registers GSAP and its plugins and holds the easing system; `useMotion.ts` loads that module as a separate chunk after first render and sets scenes up (below-the-fold ones when the main thread is idle); `mq.ts` holds the media conditions. |
| `src/hooks/motion.ts` | Small DOM helpers without GSAP: reveal on enter, pausing CSS loops off screen, in-view flag, media query hook. |
| `src/styles.css` | Canonical tokens from docs/11, dark-first. |

Brand assets are imported from the repository root `assets/` (Aftermark, Afi Peak), not copied.

## Adding an article

1. Create `src/blog/<id>.en.md` and `src/blog/<id>.pl.md`. The header between two `---` lines needs `slug`, `title` and `description` in both files, and `date` (`YYYY-MM-DD`) and `figure` in the English one. `updated` is optional.
2. `figure` names a picture from `src/components/Figures.tsx`. Put `![name]` alone on a line where it should stand in the text.
3. Run `npm run check`. The tests compare the structure of both languages and all links.

Articles are signed "Aftory". Every fact from outside needs a link to its source, and every statement about Aftory must be true on `main`.

## Building for publication

```bash
SITE_URL=https://aftory.example npm run check
```

Without `SITE_URL` the build has no canonical addresses, `hreflang`, structured data, sitemap or feeds, because all of them need full addresses. `robots.txt` and `404.html` must be served from the root of the domain; set the server to answer missing addresses with `404.html` and status 404. `/.well-known/security.txt` expires 330 days after the build, so build and publish the site at least twice a year.

## Privacy

The site sets no cookies and loads nothing from other servers, so it needs no consent banner. Two keys can be kept in the browser, both only after a click: `aftory-lang` (localStorage) and `aftory-contact-hint` (sessionStorage). Anything new that is stored, counted or loaded from outside must be described in `src/texts/privacy.*.md` first, and analytics or embeds would need consent (art. 399 of the Polish Electronic Communications Law).

## Motion and performance

Prerendered first: light, materials and depth come from Cycles renders, so the browser only decodes images and draws them on a canvas (no WebGL needed; nothing changes without it). Scroll-scrubbed scenes are pure functions of scroll position. The intro is a short video (AV1 where supported, H.264 otherwise) that starts after `load`. GSAP 3.15.1 remains for the scrubbed `Statement` and the planner; small UI motion is CSS. No smooth-scroll library and no scroll hijacking.

- First download is React and the page only (about 99 kB gzip of JS). GSAP (about 57 kB gzip) arrives as a second chunk; the hero scene stays hidden until its start states exist, at most 2.5 s.
- Scenes are built inside `gsap.matchMedia()` and reverted on unmount. Large pinned scenes only run at 900 × 560 and up with motion allowed; smaller screens and `prefers-reduced-motion` get still, complete compositions.
- Scroll-linked scenes are deterministic in both directions; Afi's face is derived from scroll progress (it smiles on the rail), never from a node state. The finale's Afis react to the pointer only.
- Scenes keep one crop for video, canvas and overlays (`src/cinema/fit.ts`), so live labels and Afi's face land on the rendered pixels at any window size; labels are text, never part of the render.
- Frames are WebP, fetched only when a scene comes near the viewport, coarse to fine (every 8th frame first), with at most four requests at a time; the nearest loaded frame is drawn until the exact one arrives.
- Wide windows (21:9, 32:9 up to 5120 × 1440) get their own rendered framing instead of a 16:9 picture centred on black; the page content above 1920 px scales with the window (`--z`), and the scenes' type scale follows the stage (`--u`).
- One pointer listener for the whole page (`director`): the set moves a few pixels against the copy (parallax), Afi looks at the pointer where the story gives it nothing to look at. Mouse only, never with reduced motion.
- Animate `transform`, `opacity`, `clip-path` and SVG strokes only. No live `backdrop-filter` over moving content. Sections off screen pause their CSS loops (`usePauseOffscreen`); GSAP sleeps in hidden tabs with `requestAnimationFrame`.

**GSAP licence (needs owner approval).** GSAP is not open source. It is distributed under the "Standard 'no charge' license" (https://gsap.com/standard-license), free also for commercial use, with one restriction relevant to us: it may not be used in a product that competes with Webflow (a visual site builder). Aftory does not, but the owner should confirm this before publication.

## Fonts and icons

- Inter (variable), self-hosted from the npm package `@fontsource-variable/inter` 5.3.0, SIL Open Font License 1.1. The files are bundled into `dist/`; nothing is fetched from Google Fonts or another CDN.
- Icons from `lucide-react` 1.72.0, ISC license (Feather-derived icons MIT). Tree-shaken: only the icons used are bundled.

## Before publication

Not published anywhere. Publish only when the repository is public and has a first release, because "Download" points to its GitHub Releases page (`src/links.ts`). Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information. The footer keeps all seven social icons (owner decision, 2026-12-10): GitHub points to the repository, the others to the service's home page until the owner supplies Aftory's profile URLs, which then replace them in `src/socials.ts`. Set `SITE_URL` for the production build.
