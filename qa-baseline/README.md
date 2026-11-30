# QA baseline: stan „przed” dla briefu Cinematic Experience

Commit pod testem: `846ef52` (feature/PSCP-072-evidence-in-motion), build produkcyjny (`npm run build`), serwowany przez `vite preview` na `localhost:4173`.
Data: 2026-11-30. Narzędzie: Playwright (playwright-core 1.49.1) i Google Chrome na Windows 11. Firefox i WebKit nie były testowane (brak zgody na pobranie przeglądarek).

## Co jest w tym folderze

| Plik / folder | Zawartość |
|---|---|
| `overflow.json` | (a) poziomy overflow dokumentu i elementy wystające poza viewport, per viewport, DPR i język |
| `sections/` | (b) jeden zrzut na sekcję, 14 viewportów × PL/EN, DPR 1 oraz DPR 2 dla 390×844, 1440×900 i 2560×1440 (544 pliki) |
| `progress/` | (c) postęp 0/10/25/50/75/90/100 % sekcji animowanych, DPR 1, PL, viewporty 1440×900, 2560×1080, 3440×1440, 5120×1440 i 390×844 (280 plików) |
| `conflicts.json` | (d) kolizje tekstów dla wszystkich zrzutów z (b) i (c), w (c) także dla EN (bez zrzutów EN) |
| `perf.json` | wydajność na prawdziwym GPU, 1920×1080 i 3440×1440 |
| `console.json` | błędy i ostrzeżenia konsoli z całej macierzy |

Zrzuty: WebP jakość 80, przeskalowane do maksymalnie 1600 px szerokości. Nazwy: `<lang>-<viewport>[@2x]-<sekcja>.webp` oraz `<lang>-<viewport>-<sekcja>-<postęp>.webp`.

## Metoda

- Sekcje: hero i historia (`#top`), statement (`section.verdict`), wstęp funkcji (`#features`), builds, evidence, nodes, campaign (`.scene--*`), fleet (`.scene--fleet`), integracje (`#integrations`), lab (`#planner`), role (`#roles`), FAQ (`#faq`), licencja (`.scene--zero`), finał (`.scene--finale`), stopka.
- Postęp sekcji przypiętej (wysokość > viewport): `scrollY = top + p × (wysokość − vh)`. Historia: od drugiego ekranu `#top`. Sekcje niższe od ekranu: `top − vh + p × (wysokość + vh)`.
- Przewijanie do celu odbywa się krokami po maks. 1500 px co 25 ms, potem 900 ms czekania, żeby scenom i ładowaniu klatek dać zareagować.
- Kolizje: prostokąty treści (Range) dla `h1,h2,h3,p,label,.st-day,.st-cap,.st-end__row,.st-rel,.st-node,.st-ver,.st-state,.scene__lbl,.lbl-node__n,.lbl-inst__st,.orb__lbl`, widoczne, gdy łączna opacity przodków > 0,15. Nakładanie: część wspólna > 2 px w obu osiach i > 3 % mniejszego prostokąta, bez relacji przodek/potomek. Przycięcie: wystaje poza najbliższego przodka z `overflow: hidden/clip` albo poza viewport w poziomie.

## Pomiary

### (a) Overflow

| Wynik | Wartość |
|---|---|
| Kombinacje sprawdzone | 34 (14 viewportów × 2 języki + 3 × 2 przy DPR 2) |
| Poziomy overflow dokumentu (`scrollWidth > clientWidth`) | 0 we wszystkich kombinacjach |
| Elementy wystające poza viewport poza kontenerem z `overflow: hidden/clip` | 0 |

### (d) Kolizje tekstów (surowe)

| Typ | Liczba wpisów |
|---|---|
| overlap | 1151 |
| clipped | 232 |
| off-viewport-x | 76 |
| razem | 1459 |

Wpisy z prawdopodobnie fałszywym alarmem (patrz interpretacja): 814. Po ich odfiltrowaniu zostaje 645 wpisów: 375 overlap, 194 clipped, 76 off-viewport-x.

| Sekcja | Wpisy po filtrze |
|---|---|
| campaign | 168 |
| story | 124 |
| fleet | 108 |
| license | 105 |
| builds | 38 |
| features-intro | 24 |
| faq | 22 |
| evidence | 22 |
| statement | 22 |
| finale | 12 |

Najczęstsze pary (po filtrze):

| Liczba | Sekcja | Para | Viewporty |
|---|---|---|---|
| 76 | license | `p.scene__tag` „PolyForm Noncommercial 1.0.0” × `h2.scene__h2` (PL i EN) | 1440×900 i wszystkie szersze |
| 34 | builds | `p.rv__k` „Wydanie/Release” × `p.rv__ver` „4.2.1” | wszystkie 14 |
| 22 | features-intro | jw. | 360–768 oraz 2560+ |
| 25 | story | `p.st-day__n` „Dzień 5” × `h3` „Przychodzi manifest z runtime.” | 1440×900 i szersze |
| 32 | story | `p.st-end__neq` „≠” × `p.st-end__row` „3/3 …” i „1/3 …” | 1440×900, 2560×1080, 3440×1440, 5120×1440 |
| 14 | license | odpowiedzi FAQ × akapity licencji | 360×800, 390×844 |
| 6 | story | `div.st-node` „Stacja robocza…” × `p.hero__status` „Self-hosted…” | 1024×768, 1366×768, 1440×900, 2560×1080 |

Przycięcia (po filtrze): etykiety `c-app` i `d-app` w campaign przycięte przez `scene__frame` (140 wpisów, szerokie viewporty), etykieta stacji roboczej w fleet przycięta i wystająca poza viewport (24), `p.ml__id` „build-431 sha256…” wystający poza viewport w finale i evidence (18).

### Konsola

0 błędów i 0 ostrzeżeń w całej macierzy oraz w pomiarach wydajności.

### Wydajność (prawdziwe GPU)

Sprzęt: **NVIDIA GeForce RTX 4060 Laptop GPU, Windows 11, Chrome w trybie headed**, ekran laptopa 120 Hz, bez throttlingu CPU. Okno przeglądarki jest ograniczone do 2560×1400, a viewport emulowany w podanym rozmiarze, więc renderowanie strony odbywa się w pełnym viewporcie.
Przewijanie: kółko myszy 120 px co 16 ms (normalne) i 1200 px co 16 ms (szybkie), cała strona w dół i w górę. FPS z rAF.

| Pomiar | 1920×1080 | 3440×1440 |
|---|---|---|
| Wysokość strony | 32 618 px | 41 402 px |
| Spoczynek: mediana / p95 / max klatki | 8,3 / 9,0 / 12 ms | 8,3 / 8,7 / 12 ms |
| Normalnie w dół: mediana / p95 / max, % > 25 ms | 8,3 / 16,6 / 42 ms, 0 % | 8,3 / 16,7 / 100 ms, 3 % |
| Normalnie w górę | 8,3 / 9,2 / 33 ms, 0 % | 8,4 / 16,4 / 125 ms, 3 % |
| Szybko w dół | 8,3 / 9,2 / 17 ms, 0 % | 8,3 / 9,2 / 75 ms, 1 % |
| Szybko w górę | 8,3 / 8,8 / 17 ms, 0 % | 8,4 / 16,7 / 83 ms, 3 % |
| CLS | 0 | 0 |
| LCP | 544 ms | 524 ms |
| Long tasks: liczba / suma / najdłuższy | 2 / 278 ms / 189 ms | 2 / 282 ms / 186 ms |
| JS heap: start / po 1 / po 5 przewinięciach | 6 / 6 / 6 MB | 6 / 6 / 6 MB |

Lighthouse: nie uruchomiony (nie jest zainstalowany, a zadanie zabraniało instalacji).

## Interpretacja

- **Fałszywe alarmy detektora (814 wpisów):** nakładanie tytułu i leadu hero na podpisy historii (tekst hero wychodzi przez maskę lub `clip-path`, którego detektor nie uwzględnia; na zrzutach z postępu 50 % tytułu hero nie widać), para `h2.v-title` × `p.v-title` w statement (dwie warstwy tego samego zdania) oraz duży wordmark stopki (przycięty celowo). Wpisy zostają w `conflicts.json`, a w tabelach powyżej są odfiltrowane.
- **Statement:** na zrzutach z postępem 50 % (1440×900, 2560×1080, 3440×1440) koło w kolorze lime nachodzi na zdanie i rozcina słowa („Opubli|kowana po|prawka”). Od 75 % plansza ma pełne tło lime. Znak „≠” w podsumowaniu historii nachodzi na wiersze 3/3 i 1/3.
- **Ultrawide:** przy 5120×1440 i 3440×1440 sceny 3D zajmują wąski pas w środku, a reszta szerokości jest czarna. Przy 3440×1440 szafy hero są ucięte u góry kadru.
- **Licencja:** etykieta „PolyForm Noncommercial 1.0.0” nachodzi na nagłówek na wszystkich viewportach od 1440 px. Na telefonie odpowiedzi FAQ nachodzą na tekst licencji (prawdopodobnie przypięta scena licencji wjeżdża na otwarte FAQ).
- **Campaign i fleet:** etykiety węzłów i instalacji są przycinane przez ramkę sceny na szerokich ekranach.
- **Wydajność:** na RTX 4060 przy 1920×1080 strona trzyma 120 fps bez przycięć. Przy 3440×1440 pojawiają się pojedyncze klatki 75–125 ms (1–3 %), czyli lekkie przycięcia przy przewijaniu. Heap JS nie rośnie, ale pomiar nie obejmuje pamięci zdekodowanych obrazów (poza heapem JS).

## Ograniczenia

- Tylko Chromium (Google Chrome). Bez Firefoxa i WebKit.
- Zrzuty w trybie headless. FPS tylko z trybu headed na jednej maszynie (RTX 4060 Laptop), więc nie jest reprezentatywny dla słabszego sprzętu.
- Detektor kolizji widzi tylko tekst w DOM. Nie widzi kolizji tekstu z obiektami na renderach (canvas) ani `clip-path`, więc wymaga oceny wizualnej zrzutów.
- Pamięć zdekodowanych klatek (GPU, image cache) nie jest mierzona.
