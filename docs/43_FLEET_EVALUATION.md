# 43. Ciągła ocena floty: świeżość, spójność, rollout, rollback (PSCP-047)

[← Cykl życia wydań](42_RELEASE_LIFECYCLE.md) · [Dashboard floty →](44_FLEET_DASHBOARD.md) · [Silnik węzła](28_NODE_ENGINE.md) · [Model domeny §8](05_DOMAIN_MODEL.md) · [Testy](08_TEST_VALIDATION.md)

Status: zaimplementowane w PSCP-047, do akceptacji w PR. Spełnia:

- **FR-026:** cykliczna ocena ostatnich obserwacji instalacji i węzłów: aktualne, przeterminowane, brak, konflikt, niezależnie od CVE. Awaria źródła, wstrzymany worker ani upływ ważności nie dają poprawki ani aktualności.
- **FR-028:** wykrywanie nieoczekiwanych różnic buildów między węzłami, rolloutu i wycofania. Dozwolony rollout różni się od niezgodności, brak obserwacji jednego węzła nie oznacza zgodności, historia zostaje.
- **T-FLEET-02:** mieszane buildy, dozwolony rollout, wycofanie, brakujący węzeł. **T-FLEET-03:** upływ ważności i awaria workera dają stale/unknown, podsumowanie ma mianownik i czas, izolacja tenantów. Raport cykliczny to PSCP-049 ([docs/45](45_FLEET_REPORTS.md)); ta ocena jest jego wejściem.

Dashboard floty to PSCP-048 ([docs/44](44_FLEET_DASHBOARD.md)). Tu jest ocena, jej historia, API i panel na stronie instalacji.

## Ocena instalacji

Wejście: stan dowodu każdego węzła w zakresie z silnika węzła (docs/28), liczony na odczycie, oraz polityka cyklu życia obowiązująca teraz i kanał instalacji (docs/42). Węzły wycofane są poza zakresem.

**Świeżość** węzła wynika ze stanu dowodu. O świeżości instalacji decyduje najgorszy węzeł, w kolejności od najlepszego:

| Stan dowodu węzła | Świeżość | Przyczyna |
|---|---|---|
| `verified_observation` | `fresh` | `all_nodes_fresh`, gdy dotyczy wszystkich |
| `stale` | `stale` | `node_stale` |
| `conflict` | `conflict` | `node_conflict` |
| `unverified`, `review_required`, `invalidated` | `unverified` | `node_unverified` |
| `missing` albo brak węzłów w zakresie | `missing` | `node_missing` / `no_nodes_in_scope` |

**Spójność** liczy się tylko z węzłów `fresh`. Wydanie węzła w innym stanie nie jest brane pod uwagę.

| Sytuacja | Spójność | Przyczyna |
|---|---|---|
| Wszystkie węzły w zakresie potwierdzone na jednym wydaniu | `consistent` | `single_release` |
| Znane węzły na jednym wydaniu, ale któryś węzeł nieznany | `incomplete` | `nodes_unknown` |
| Różne wydania, wszystkie objęte rolloutem z polityki | `rollout` (albo `incomplete`, gdy któryś węzeł nieznany) | `rollout_within_policy` |
| Różne wydania bez polityki | `divergent` | `mixed_without_policy` |
| Różne wydania, termin aktualizacji minął | `divergent` | `rollout_deadline_passed` |
| Różne wydania, kanał bez terminu i wydanie niedozwolone | `divergent` | `rollout_without_deadline` |
| Wydanie spoza kanału albo nieznany kanał | `divergent` | `mixed_outside_policy` |
| Żaden węzeł nie jest jeszcze na wydaniu zalecanym | `divergent` | `no_node_on_recommended` |

Rollout to mieszanka, w której każdy znany węzeł jest na wydaniu zalecanym, dozwolonym, objętym aktywnym wyjątkiem albo do aktualizacji przed terminem, który nie minął, i co najmniej jeden węzeł jest już na zalecanym. Tak docs/05 §8 opisuje „oczekiwane mieszane wersje wymagają jawnej polityki z terminem”.

Nieoczekiwana różnica między znanymi węzłami jest pokazywana także wtedy, gdy inne węzły są nieznane. Nieznany węzeł nigdy nie zamienia rozbieżności w `incomplete`, a `incomplete` nigdy nie staje się `consistent`.

Ocena zawiera też najgorszy stan wsparcia i aktualizacji węzłów z docs/42, liczbę węzłów w zakresie i z aktualnym dowodem, rozkład potwierdzonych wydań oraz `validUntil`, czyli chwilę wygaśnięcia pierwszej zweryfikowanej obserwacji. Wynik nie ma pola o podatności.

## Rollout i wycofanie w czasie

Zmiany wydań odczytuje się z zapisanych ocen węzłów (`node_evaluations`). Zmiana to dwie kolejne zweryfikowane oceny węzła z różnymi wydaniami. Rodzaj zależy od kolejności rejestracji wydań w rejestrze (PSCP-010), nigdy od tekstu wersji:

- `update`: przejście na wydanie zarejestrowane później;
- `rollback`: powrót do wydania zarejestrowanego wcześniej.

## Cykliczność i historia

- **Odczyt zawsze liczy na nowo.** Po upływie ważności obserwacji `GET` pokazuje `stale` nawet wtedy, gdy żaden worker nie działał (T-FLEET-03).
- **Zapis przy zmianie.** Tabela `fleet_evaluations` jest tylko do dopisywania; wyzwalacze odrzucają UPDATE, DELETE i TRUNCATE. Nowy wiersz powstaje tylko wtedy, gdy wynik się zmienił. Zawiera algorytm `fleet-v1`, rewizje polityki dowodów i cyklu życia, stany, przyczyny, liczby węzłów, rozkład wydań, `validUntil` i wyzwalacz.
- **Zdarzenia.** Zapis wywołują `node.evaluated`, `lifecycle_policy.changed` i `installation.scope_changed`. Każdy nowy wpis ogłasza `fleet.evaluated`.
- **Przegląd cykliczny.** Worker co `Worker:FleetSweepMinutes` (domyślnie 15) ponownie ocenia węzły i instalacje każdego tenanta (wyzwalacz `sweep`). To jedyne miejsce, które zapisuje wygaśnięcie obserwacji albo minięcie terminu, bo nie ogłasza ich żadne zdarzenie. Gdy przegląd nie działa, czeka tylko historia; ekran i API pokazują stan bieżący.

## API

| Metoda | Ścieżka | Wynik |
|---|---|---|
| GET | `/api/v1/installations/{id}/fleet` | Ocena teraz: węzły, wydania, zmiany (`update`/`rollback`), zapisane oceny (najnowsze 50) |
| GET | `/api/v1/fleet?productId=&customerId=` | Sumy po całym zakresie z jednym mianownikiem `installations` i czasem `evaluatedAt`; filtry, zaległości i adopcja wydań w PSCP-048 (docs/44) |

Dostęp ma każdy członek. Cudzy tenant dostaje 404 albo pustą flotę. Kontrakt: draft.27.

## Decyzje

- **Najgorszy stan wygrywa.** Instalacja z jednym węzłem bez dowodu ma świeżość `missing`, nawet gdy pozostałe węzły są aktualne. Liczba „N z M węzłów” stoi obok, więc skala luki jest widoczna.
- **Rollout tylko z polityki.** Bez polityki cyklu życia każda mieszanka jest nieoczekiwaną różnicą. Tak producent dostaje sygnał, że rollout trzeba zapisać, a nie domyślać się go.
- **Wycofanie wg rejestru.** Kolejność rejestracji wydań jest jedynym porządkiem niezależnym od etykiet wersji. Wydanie zarejestrowane z opóźnieniem może przez to dać fałszywe „wycofanie”; zmiana zostaje w historii jako fakt, ocena nie zmienia przez nią stanu.
- **Sweep także dla węzłów.** Przegląd zapisuje również oceny węzłów (`node_evaluations`, wyzwalacz `sweep`), więc historia węzła pokazuje chwilę przeterminowania.

## Interfejs

Strona instalacji ma panel „Świeżość i spójność”. Pokazuje stan, „N z M węzłów z aktualnym dowodem”, termin ważności, przyczyny słowami, potwierdzone wydania z liczbą węzłów, tabelę węzłów, zmiany wydań (wycofanie najmocniej wyróżnione) i zapisane oceny. Na telefonie wiersze układają się w karty.

## Testy

- **Jednostkowe** (`UnitTests/FleetRulesTests`, 14): brak węzłów; spójne i `validUntil`; każdy rodzaj luki daje `incomplete` z nazwaną przyczyną i bez liczenia wydania; najgorsza luka; rollout w terminie, po terminie, bez terminu i bez polityki; dozwolone wydanie; brak węzła na zalecanym; wydanie spoza kanału i inny kanał; rozbieżność nieukryta przez nieznany węzeł; brak pola podatności.
- **Integracyjne** (`IntegrationTests/FleetTests`, 7, T-FLEET-02/03), na prawdziwych zdarzeniach runtime:
  - pusty, połowiczny, mieszany bez polityki, rollout z polityką, rozbieżność bez terminu, historia z wyzwalaczami zdarzeń;
  - aktualizacja i wycofanie po restarcie;
  - przeterminowanie na odczycie bez workera, zapis przez przegląd tylko raz;
  - sumy z jednym mianownikiem, filtr klienta, izolacja tenantów;
  - niezmienność historii przy bezpośrednim SQL.
- **Web** (`components/FleetPanel.test.tsx`, 2): brakujący węzeł i niepełny stan, nieoczekiwana różnica, wycofanie, historia.

## Ograniczenia

- Ocena instalacji sięga do 100 ostatnich obserwacji na węzeł, jak silnik węzła. Dashboard liczy do 5000 instalacji na odczyt (docs/44).
- Przegląd ocenia wszystkie instalacje tenanta naraz. Zmierzone w PSCP-051 (docs/48 §6): 1500 węzłów jednej organizacji w 0,8 s (10 heartbeatów na węzeł). Podział na partie nie jest potrzebny w skali z docs/07 (NFR-03).
