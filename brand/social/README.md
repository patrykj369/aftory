<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Zestaw grafik na media społecznościowe (PSCP-076)

Logo, banery, posty, relacje, karuzela i reklamy po polsku i angielsku dla siedmiu serwisów ze stopki strony: GitHub, Discord, LinkedIn, Reddit, Instagram, Facebook i X. Kolory (Cobalt Blue), font Inter, logo z Afim i sceny 3D są te same co na stronie. Sylwetka i miny Afiego pochodzą z `assets/mascot/afi.json` i nie są zmieniane.

## Jak zbudować

```bash
npm ci --prefix web/site              # Inter i ikony Lucide
node brand/social/kit.mjs             # 156 plików w brand/social/dist
node brand/social/kit.mjs --only x/   # tylko pliki, których ścieżka zawiera "x/"
node brand/social/guide.mjs           # opis zestawu i teksty do wklejenia: dist/CZYTAJ-TO.md
```

Potrzebny jest Node 22+ i Playwright z Chromium (jak w `scripts/social-cards.mjs`, nie jest zależnością projektu). Nic nie łączy się z siecią i nic nie jest publikowane. `dist/` nie trafia do repozytorium.

`kit.mjs` kończy się błędem, gdy tekst wychodzi poza grafikę albo poza ekran w scenie. `guide.mjs` kończy się błędem, gdy opis profilu lub post na X przekracza limit znaków.

## Co gdzie zmienić

| Plik | Zawartość |
|---|---|
| `copy.mjs` | wszystkie napisy na grafikach |
| `texts.mjs` | opisy profili, treści postów, teksty alternatywne i teksty reklam |
| `kit.mjs` | układy, wymiary i lista plików |
| `scenes/` | sceny 3D bez napisów (WebP) i położenie ekranów oraz twarzy Afiego (JSON) |
| `web/site/render/social.py` | rendery scen w Blenderze (`bpy`), z tych samych modeli co strona |
| `scripts/wordmark.py` | logo jako krzywe w `assets/wordmark/` (potrzebuje `fonttools` i `brotli`) |

Zmiana napisu nie wymaga ponownego renderowania: ekrany i napisy są nakładane na scenę.

## Zasady

- Stany i pojęcia nazywaj jak w aplikacji: [docs/98](../../docs/98_GLOSSARY.md). O koszcie: licencja Community do 10 aktywnych instalacji i link do cennika, bez kwot na grafikach.
- Bez cen, obietnic zgodności z CRA, fikcyjnych klientów i określenia „open source”.
- Liczby w widokach produktu są przykładowe i tak oznaczone na grafice („Dane przykładowe”).
- Reklamy kierują na GitHuba i mają sens dopiero po pierwszym wydaniu z paczką do pobrania.

## Wymiary

Sprawdzone 2026-12-23. Strony pomocy LinkedIn nie dało się odczytać, więc jego wymiary pochodzą z poradników innych firm.

| Serwis | Awatar | Baner |
|---|---|---|
| LinkedIn | 400 × 400 | strona 1512 × 256, profil osobisty 1584 × 396 |
| X | 400 × 400 | 1500 × 500 |
| Facebook | 720 × 720 | 851 × 315 |
| Instagram | 1080 × 1080 | brak; okładki wyróżnionych 1080 × 1920 |
| Reddit | 256 × 256 | komputer 1920 × 384, telefon 1600 × 480 |
| Discord | 512 × 512 | serwer 960 × 540, zaproszenie 1920 × 1080 |
| GitHub | 500 × 500 | podgląd linku 1280 × 640 |

Banery LinkedIn, X, Facebooka, README i serwera Discord są zapisane w podwójnej rozdzielczości.
