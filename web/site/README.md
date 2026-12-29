# Aftory — public website (PSCP-072)

Marketing site for Aftory, PL/EN. React + TypeScript + Vite, no external fonts loaded at runtime, CDNs or third-party services. Product views use synthetic data (`src/demo/`); by the owner's decision of 2026-11-29 they carry no "demo" labels, and one footer line says that product views on the page are illustrative (AGENTS.md, docs/12).

## Local commands

Requires Node.js 22+.

```bash
(cd src/Web && npm ci)    # the browser demo is built from the product's interface
cd web/site
npm ci
npm run dev        # local dev server, builds the demo first
npm run check      # typecheck + unit tests + production build
npm audit          # dependency vulnerability check (SCA)
npm run preview    # serve the production build from dist/
node scripts/stills.mjs   # redraw the still pictures (dev server running)
node scripts/screens.mjs      # retake the screenshots of the Product page in both themes (docs/96)
node scripts/check-stats.mjs  # consent and visit statistics in a browser (docs/109)
node scripts/crawl-demo.mjs   # walk through every screen of the demo
```

The site has no CI/CD (ADR-013, ADR-037). Run the checks locally and paste the results into the PR.

## Structure

| Path | Purpose |
|---|---|
| `src/i18n.ts` | Copy of the front page, header and footer, English and Polish. |
| `src/routes.ts`, `src/allRoutes.ts`, `src/page.tsx` | One address per page and language: English at the root, Polish under `pl/`. The language switch is a plain link that keeps the section being read. The front page sends a visitor to Polish when they chose it before, or never chose and their browser prefers it; `?lang=` still works. |
| `src/components/pages.tsx`, `src/TextPage.tsx`, `src/pages.css` | Pages with text: blog, articles, all features, privacy, license, missing address. They are complete HTML from the build and React only attaches to it (`src/text-main.tsx`). |
| `src/components/ProductPage.tsx`, `src/texts/product.ts`, `src/screens.json`, `public/product/` | The Product page: screenshots of the real interface taken from the demo by `scripts/screens.mjs`, each linked to the same screen in the demo. |
| `scripts/demo.mjs` | Builds the browser demo from `src/Web` into `dist/demo/` (docs/96). |
| `src/blog/` | Articles, see "Adding an article" below. |
| `src/texts/` | The list of features (docs/80; only what is on main, with its limits) and the privacy page. |
| `src/markdown.tsx` | The small part of Markdown the texts use. It builds React elements, so HTML in a text stays text. |
| `src/head.ts` | Title, description, Open Graph, canonical address, `hreflang`, structured data, sitemap, RSS, `robots.txt` and `security.txt`. |
| `src/site.test.tsx` | Tests: links lead to built pages and existing repository files, both languages match, every Collector SDK is named, the privacy page names everything kept in the browser. |
| `src/demo/ledger.ts` | Synthetic rollout timeline and simplified installation aggregation (docs/05 §4.4). |
| `src/demo/story.ts` | Node states and versions for the forty-day story, checked against the aggregation rules in tests. |
| `src/demo/planner.ts` | Small exact Evidence Gap Planner for the demo (docs/05 §5). |
| `src/demo/demo.test.tsx` | Tests that the demo never shows a forbidden state and that the planner is optimal on small inputs. |
| `src/components/` | Sections of the front page. `Stage` (the layer the live 3D is drawn on, with the labels over things in it), `Part` (a section pinned in front of a picture; `Still` is the picture used where the live one is not shown), `Hero` (opening and the forty-day story), `Days` (the same story as a list, only without the live picture), `Statement` (published ≠ verified: three lights in the hall, two of them go out), `Features` (four chapters, then what Aftory never does), `Planner` (the real solver in a product window), `Fleet`, `Orbit` (integrations as real buttons laid over the plaques), `Roles` (the same eight installations sorted by four questions), `Install` (the real commands from docs/49 typed next to a small server whose five units are the services of `deploy/compose.yaml`; a test compares both), `Pricing`, `LicenseDoc`, `Finale`, `SplitTitle`. |
| `src/stage/` | The live 3D (docs/15 §4–§10), three.js with its own shaders, everything built from code. `show` (which part is on, the camera's spring, labels, quality by measured frame time), `engine` (floor mirror, HDR picture gathered from several frames, motion trail, depth of field, glow, film grade; four quality steps and fewer points while a slow card is moving the camera), `shots` (camera: a shot says what must be seen, the window and the measured text decide the rest), `hall` (opening, story, published ≠ verified, all installations; states come from `src/demo/story.ts`), `studio` (features, integrations, installation, license, finale), `models` + `geo` (racks, workstation, screens, release module, Afi's body), `kit` (rows of racks, light paths, screens), `screens` (Aftory's views drawn from `i18n.ts`), `afi` (Afi's face from `assets/mascot/afi.json`), `glsl` (shaders), `mode` (live, or still pictures), `stage.test.ts`. |
| `public/theme.js`, `src/theme.ts` | Light and dark theme. The script runs before the first paint: a stored choice, else the system. `theme.ts` is the switch in the top bar; only a choice that differs from the system is stored. |
| `public/stage/` | Still pictures of every scene, wide and tall, in the dark theme and in the light one (`light/`), per language where something is written on them. Made by `scripts/stills.mjs` from the real page; run it again after changing a scene, a shot or a text on a screen (`npm run dev`, then `node scripts/stills.mjs [names]`, with `THEMES=light` for one theme). It also makes `public/og-image.png` (`share`). Needs Playwright and ffmpeg on the computer. |
| `render/` | Blender scenes for the social media kit and the contact Afi, built only from code: `lib`, `base`, `infra`, `module`, `panels`, `afi`, `hero`, `social`, `contact_afi`. Not used by the page's own pictures any more. Needs Blender 5.x as the `bpy` Python module (`pip install bpy==5.3.0`, Python 3.13). |
| `src/links.ts` | Public links (repository, install guide, changelog). `HAS_RELEASE = false` makes every install button lead to the install section; set it to `true` with the first release and the buttons become "Download" to GitHub Releases. |
| `src/prerender.tsx`, `scripts/prerender.mjs` | `npm run build` writes one HTML file per page and language. On the front page the text stays invisible in the browser until `main.tsx` draws the live page over it; the other pages show it at once. |
| `vite.config.ts` | Two templates (`index.html`, `text.html`) and a dev server that answers the same addresses as the build. |
| `src/components/` (shared) | `AfiFigure` (canonical Peak with all eight faces, read from `assets/mascot/afi.json`, the one source shared with the app and the exported SVG files; docs/65), `Wordmark` ("aftory" with Afi peeking over the "o", used as the logo in the header, the app window and the footer), `Status`, `Footer` (social icons, copyright, a white‑and‑red heart, and the giant wordmark where Afi is the "o"), `Topbar`. |
| `src/socials.ts` | Footer social icons. Paths from Simple Icons (CC0; LinkedIn from v10.4.0). The marks are trademarks of their owners; links point to each service's home page until Aftory has real profiles. |
| `src/motion/` | `mq.ts` (media conditions), `pointer.ts` (the pointer for the contact Afi). |
| `src/hooks/motion.ts` | Small DOM helpers: reveal on enter, opening at the section named in the address, pausing CSS loops off screen, in-view flag. |
| `src/styles.css`, `src/stage.css` | Canonical tokens from docs/11, both themes; the sections in front of the pictures. |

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

## Selling

A build made with `SHOP_URL` has a "Buy" button, the purchase page and the purchase terms (`src/shop.ts`, `src/components/BuyPage.tsx`, `src/texts/buy.ts`, docs/110). Without it nothing about buying is on the site. The privacy text has a part between `<!--shop-->` marks for it. `scripts/check-shop.mjs` buys in a browser from a shop in test mode.

## Privacy

The site sets no cookies and loads nothing from other servers. Kept in the browser, each only after a click: `aftory-lang`, `aftory.theme` and, with statistics, `aftory.consent` (localStorage), and `aftory-contact-hint` (sessionStorage).

Visits are counted only after the visitor agrees, and only in a build made with `STATS_URL` and `STATS_ID` (`src/stats.ts`, `src/components/Consent.tsx`, docs/109). They go to our own Umami (`stats/compose.yaml`). Without these two variables there are no statistics and no consent window. The privacy text has parts for both cases between `<!--stats-->` and `<!--no-stats-->` marks. `scripts/check-stats.mjs` checks consent and counting in a browser.

Anything new that is stored, counted or loaded from outside must be described in `src/texts/privacy.*.md` first, and anything beyond the statistics and purchases above needs its own consent (art. 399 of the Polish Electronic Communications Law).

## Motion and performance

One 3D set behind the page, drawn live while a section with a picture is on screen (docs/15 §9–§11). Scrolling is the browser's own; the camera follows it on a short spring, so the same place on the page always shows the same picture, in both directions.

- First download: React and the page, about 109 kB gzip of JS. The 3D code (about 178 kB gzip) starts after the first paint; the second half of the set is built in the pauses between pictures.
- The page measures one frame before the lights come on and picks one of four quality steps; it steps down when scrolling falls below about 50 frames a second and tries a step up when the page rests. The picture stops 25 s after the last input and in hidden tabs. Where the browser tells how long the graphics card works (Chrome, Edge), the page also draws fewer points while the camera moves, and on screens faster than 60 Hz a card that cannot keep up gets an even pace (`pace` in `src/stage/part.ts`).
- Still pictures instead of the live ones: reduced motion, windows lower than 520 px, data saving, no WebGL 2 or no graphics card (a virtual machine, a remote desktop); the 3D code is then not even fetched. Also when a frame takes more than 45 ms at the lowest step, asked six times. The reason is written in `html[data-why]`.
- `node scripts/frames.mjs` measures how smoothly the built page scrolls on a real computer, section by section, in its installed Chrome or Edge.
- Portrait windows (from 20:21) have the picture above and the text below; `src/stage/shots.ts` and the media queries in `src/stage.css` share that line and a test compares them.
- Page elements animate `transform`, `opacity` and `clip-path` only. No live `backdrop-filter`. Sections off screen pause their CSS loops.
- In development `window.stage` is the running show, and `window.stageTier = 0..3` set before the page loads skips the measurement.

## Libraries

`three` 0.187.0 (MIT) draws the 3D set. The build writes the licences of all bundled libraries to `dist/third-party.txt`, linked on the license page, because minifying removes the notices from the scripts.

## Fonts and icons

- Inter (variable), self-hosted from the npm package `@fontsource-variable/inter` 5.3.0, SIL Open Font License 1.1. The files are bundled into `dist/`; nothing is fetched from Google Fonts or another CDN.
- Icons from `lucide-react` 1.72.0, ISC license (Feather-derived icons MIT). Tree-shaken: only the icons used are bundled.

## Before publication

Not published anywhere. Publish only when the repository is public and has a first release, because "Download" points to its GitHub Releases page (`src/links.ts`). Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information. The footer keeps all seven social icons (owner decision, 2026-12-10): GitHub points to the repository, the others to the service's home page until the owner supplies Aftory's profile URLs, which then replace them in `src/socials.ts`. Set `SITE_URL` for the production build.
