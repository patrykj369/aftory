# QA „po”: commit 5f41c19 (v14, przed merge do main)

Ta sama metoda i ten sam skrypt co w `qa-baseline/` na gałęzi `render/baseline-qa` (baseline: commit 846ef52).
Build produkcyjny, `vite preview` na `localhost:4173`, Google Chrome przez Playwright, Windows 11.

**Stan: niekompletny.** Właściciel zamknął prace nad witryną marketingową 2026-12-01 w trakcie pomiarów. Zrobione: overflow, zrzuty sekcji i postępu, kolizje tekstów dla wszystkich 14 viewportów (PL/EN, DPR 1 i 2), wydajność tylko dla 1920×1080. Pomiar 3440×1440 i 5120×1440 nie został ukończony (patrz Ograniczenia). Drugi przebieg na main (58cfcca) nie był wykonany.

## Pomiary

### Overflow i konsola

| Wynik | Przed (846ef52) | Po (5f41c19) |
|---|---|---|
| Kombinacje z poziomym overflow | 0 / 34 | 0 / 34 |
| Wpisy w konsoli (błędy i ostrzeżenia) | 0 | 1 (patrz `console.json`) |

### Kolizje tekstów (ten sam detektor, te same filtry fałszywych alarmów)

| | Przed | Po |
|---|---|---|
| Surowe wpisy | 1459 | 1499 |
| Po odfiltrowaniu fałszywych alarmów | 645 | 884 |

Sekcje z największą liczbą wpisów po filtrze (po): story 357, nodes 181, evidence 134, campaign 95, builds 33, license 29.

### Wydajność, 1920×1080

Sprzęt: **NVIDIA GeForce RTX 4060 Laptop GPU, Windows 11, Chrome headed**, ekran 120 Hz. Protokół jak w baseline (kółko 120 px i 1200 px co 16 ms).

| Pomiar | Przed | Po |
|---|---|---|
| Normalnie w dół: mediana / p95, % klatek > 25 ms | 8,3 / 16,6 ms, 0 % | 8,4 / 50 ms, 10 % |
| Normalnie w górę | 8,3 / 9,2 ms, 0 % | 8,4 / 25 ms, 5 % |
| Szybko w dół / w górę, % klatek > 25 ms | 0 / 0 % | 1 / 4 % |
| CLS | 0 | 0,455 |
| LCP | 544 ms | 624 ms |

Pełne dane: `perf.json`.

## Interpretacja

- Wersja 5f41c19 jest na RTX 4060 wyraźnie mniej płynna przy przewijaniu niż 846ef52 (10 % przyciętych klatek przy normalnym przewijaniu w dół, p95 50 ms) i ma wysokie CLS (0,455, próg dobry ≤ 0,1). Do zbadania, czy to efekt nowych kadrów lub ładowania klatek.
- Liczba kolizji tekstów wzrosła o ok. 37 % po filtrze, głównie w story, nodes i evidence. Wymaga oceny wizualnej zrzutów w `progress/`.

## Ograniczenia

- 3440×1440: test zawiesza się w headed Chrome zaraz po załadowaniu strony, przed pierwszym przewinięciem (dwa przebiegi, w obu bez odpowiedzi strony). W baseline ten rozmiar przeszedł. Przyczyna nieustalona. 5120×1440 nie był uruchomiony.
- Tylko Chromium, jedna maszyna. Detektor kolizji widzi tylko tekst w DOM.
