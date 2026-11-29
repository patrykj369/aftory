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
| `src/components/` | Static hero scenery (`HeroBackdrop`: aurora tint, horizon), live product window, "after the release" pipeline story (ticket claim vs. evidence per node), bento, planner, stacking role cards, Afi field, `SplitTitle` heading reveal. |
| `src/hooks/motion.ts` | Dependency-free motion helpers: reveal on scroll, scroll progress, spotlight/tilt, magnetic buttons. All honour `prefers-reduced-motion`. |
| `src/styles.css` | Canonical tokens from docs/11, dark-first. |

Brand assets are imported from the repository root `assets/` (Aftermark, Afi Peak), not copied.

## Before publication

Not published anywhere. Before any public release: owner approval of the concept, trademark/domain check (PSCP-073), real contact channel and links, NOTICE.md completed, privacy information.
