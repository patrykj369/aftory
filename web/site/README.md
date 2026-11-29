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
| `src/demo/planner.ts` | Small exact Evidence Gap Planner for the demo (docs/05 §5). |
| `src/demo/demo.test.tsx` | Tests that the demo never shows a forbidden state and that the planner is optimal on small inputs. |
| `src/components/` | Hero horizon (`HeroBackdrop`) with Afi peeking over the product window (`HeroAfi`: wakes up, follows the cursor, hops on click), live product window, release story (day odometer, per-node pipeline lanes, evidence stream, day ruler), bento, planner, stacking role cards, Afi field, `SplitTitle` heading reveal. |
| `src/components/` (v6) | `AfiFigure` (canonical Peak with all mascot faces), `Narrator` (Afi as the page guide: one line per section, "Next" button, section map on click; hides over the hero and the footer), `RotWord` (hero word tries "download / deploy" once and lands on "release"), `ZeroLicense` (big glass zero with cursor lens and three facts), `Footer` (social icons, copyright, Afi peeking over the wordmark), `LicensePage`. |
| `license.html`, `src/license-main.tsx` | Separate license page: short summary plus the unmodified `LICENSE.md` rendered as text (no HTML injected). |
| `src/socials.ts` | Footer social icons. Paths from Simple Icons (CC0; LinkedIn from v10.4.0). The marks are trademarks of their owners; links point to each service's home page until Aftory has real profiles. |
| `src/hooks/motion.ts` | Dependency-free motion helpers: reveal on scroll, scroll progress, spotlight/tilt, magnetic buttons. All honour `prefers-reduced-motion`. |
| `src/styles.css` | Canonical tokens from docs/11, dark-first. |

Brand assets are imported from the repository root `assets/` (Aftermark, Afi Peak), not copied.

## Motion and performance

Scrolling must stay smooth on an ordinary laptop. Rules the site follows:

- Infinite animations use only `transform` and `opacity`; no animated gradients, `@property` angles, blur filters or background positions.
- No `backdrop-filter` on anything that moves; the only ones are the top bar and the final card.
- Scroll-driven effects write CSS variables or styles directly (`useScrollDriver`); React state changes only on discrete steps.
- Sections off screen pause their CSS animations (`usePauseOffscreen`).
- No large `filter: blur()` layers near infinite animations (the compositor re-blurs them every frame); use soft gradients instead. Mascot blinks run on timers with the Web Animations API, not as infinite CSS keyframes on SVG children.
- `prefers-reduced-motion` turns all of it off.

## Before publication

Not published anywhere. Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information. Also: replace the social links with real Aftory profiles (or remove the ones without a profile), and confirm the footer claim "We support all platforms" against the actual supported platforms.
