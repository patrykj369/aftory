<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 65. Afi: jedno źródło, eksport SVG i materiały social (PSCP-074)

[← Nazwa, znak i domena](64_NAME_TRADEMARK_DOMAIN.md) · [Strona: gotowość do publikacji →](66_WEBSITE_READINESS.md) · [Afi Peak](13_MASCOT_SYSTEM.md) · [Brand identity](10_BRAND_IDENTITY.md)

Status: zaimplementowane 2026-12-17. Sylwetka i miny bez zmian: pliki kanoniczne generowane z nowego źródła są bajt w bajt takie jak wcześniej.

## 1. Jedno źródło geometrii

`assets/mascot/afi.json` to jedyne miejsce, gdzie jest Afi: kontur, osiem min (idle, happy, wink, focus, shock, sad, sleep, sus) i dwie palety (`canonical` #D1EE91 i `cobalt` #80B5FF, w której jest strona i aplikacja). W minie `ink` oznacza kolor oczu z palety.

Z niego korzystają:

| Gdzie | Jak |
|---|---|
| `assets/afi.svg`, `assets/mascot/afi-<mina>.svg` | generowane: `node scripts/afi.mjs` (paleta kanoniczna, niezmieniona decyzją właściciela z docs/10) |
| `assets/mascot/cobalt/afi-<mina>.svg` | generowane w palecie Cobalt Blue, do materiałów i README |
| strona (`web/site/src/components/AfiFigure.tsx`) | `FaceShapes` i `AfiFaces` czytają JSON; tak samo scena 3D (`cinema/AfiFace.tsx`) i wielki znak w stopce, które wcześniej miały własne kopie min |
| aplikacja (`src/Web/src/components/Brand.tsx`) | kontur i mina idle z JSON (produkt używa tylko idle, docs/13 §7) |

Pilnują tego:

- `node scripts/afi.mjs --check` w `scripts/check.sh` i `check.ps1`: gate pada, gdy plik SVG różni się od źródła.
- Test strony `AfiFigure.test.tsx`: każda z ośmiu min rysowana przez React jest identyczna z eksportowanym plikiem.

## 2. Animacja i statyczny fallback

- Animacja jest opcjonalna: mrugnięcie (Web Animations API, bez pętli między mrugnięciami) i zmiana miny przez `data-face`. Przy `prefers-reduced-motion: reduce` nic się nie rusza.
- Statyczny fallback: pliki SVG z `assets/` działają bez skryptów, a strona prerenderuje Afi do HTML.

## 3. Eksport SVG

- `node scripts/afi.mjs` zapisuje 17 plików (afi.svg, 8 min w palecie kanonicznej, 8 w Cobalt Blue). Bez zależności i bez sieci.
- Studio w `prototypes/afi-studio.html` nadal pozwala podejrzeć i pobrać pojedynczą minę (paleta kanoniczna).

## 4. Materiały social

`node scripts/social-cards.mjs` tworzy karty 1080 × 1080 w `assets/social/`, każdą po polsku i angielsku, jako SVG oraz PNG. PNG powstaje, gdy jest Playwright z Chromium (opcjonalnie, nie jest zależnością projektu) i ma osadzony Inter z kopii strony (OFL). SVG zakłada zainstalowany Inter.

| Karta | Mina | PL | EN |
|---|---|---|---|
| `closed-ticket` | sus | Zamknięty ticket nie mówi, jaka wersja działa u klienta. | A closed ticket doesn’t tell you which version runs at the customer. |
| `unknown` | focus | Gdy nie ma dowodu, Aftory pisze „nieznany”, a nie „bezpieczny”. | With no evidence, Aftory says unknown, not safe. |
| `verified` | happy | Poprawka 1.4.2 działa na 4 z 4 instalacji. (z dopiskiem „Dane przykładowe”) | Fix 1.4.2 runs on 4 of 4 installations. (with “Example data”) |

Zasady (docs/12, docs/13): jedna rzecz na kartę, prosty język, bez sloganów, etykiet nad tytułem i ozdobników; liczby przykładowe są tak oznaczone. Afi wygląda zza dolnej krawędzi i nigdy nie oznacza stanu bezpieczeństwa, tylko reaguje na temat. Znak „aftory” ma Afiego nad „o”, jak na stronie.

Nic nie jest publikowane automatycznie i nie ma płatnych usług: pliki wrzuca ręcznie właściciel.

Pełny zestaw na profile (logo, banery, posty, relacje, karuzela i reklamy dla siedmiu serwisów ze stopki strony) buduje `brand/social/kit.mjs`; opis w [brand/social/README.md](../brand/social/README.md) (PSCP-076).
