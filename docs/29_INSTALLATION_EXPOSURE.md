# 29. Agregacja instalacji i atomowe luki (PSCP-024)

[← Silnik oceny węzła](28_NODE_ENGINE.md) · [Model domeny §4.4 i §5](05_DOMAIN_MODEL.md) · [Baza instalacji](21_INSTALLED_BASE.md)

Status: zaimplementowane w PSCP-024, do akceptacji w PR. Spełnia FR-033 (stan węzła i agregacja instalacji w kontekście jednej podatności) i FR-050 (atomowe luki z kodem przyczyny) oraz testy T-EV-05 (podatny węzeł, węzeł bez danych, niepełny lub nieaktualny zakres: affected/partial/unknown, wszystkie luki widoczne) i T-EV-06 (poprawione wydanie na wszystkich węzłach i pełny zakres: fixed z identyfikatorami dowodów i ważnością).

## Co się dzieje

Stan instalacji dla podatności liczy się przy każdym odczycie (`installation-aggregation-v1`) z trzech rzeczy: stanu każdego węzła z silnika PSCP-023, zatwierdzonej oceny wydania, które na węźle działa (PSCP-015), i potwierdzonego zakresu topologii (PSCP-012). Nic z tego nie jest zapisywane: to wynik pochodny (ADR-005), więc wygasła obserwacja, zakres albo zmiana oceny są widoczne od razu. Migawki stanu zapisze kampania i raport (PSCP-030/035).

## Reguła agregacji (docs/05 §4.4)

| Kolejność | Warunek | Stan instalacji | Powód |
|---|---|---|---|
| 1 | Instalacja wycofana | `out_of_scope` | `installation_decommissioned` |
| 2 | Co najmniej jeden węzeł `affected` | `affected` | `node_affected` |
| 3 | Zakres niepotwierdzony, wygasły albo niepełny | `partial` | `topology_unconfirmed` / `topology_expired` / `topology_incomplete` |
| 4 | Brak węzłów w zakresie | `unknown` | `no_nodes_in_scope` |
| 5 | Nierozstrzygnięty węzeł, w kolejności conflict > unknown > stale > pending | ten stan | `node_conflict` / `node_unknown` / `node_stale` / `node_pending` |
| 6 | Wszystkie węzły `fixed` lub `not_affected` | `fixed` (gdy choć jeden `fixed`), inaczej `not_affected` | `all_nodes_resolved` |

Węzły wycofane nie wchodzą do oceny. Brak węzłów nigdy nie spełnia warunku poprawki. `validUntil` instalacji ma tylko wynik `fixed` lub `not_affected` i jest najwcześniejszą ważnością dowodów węzłów i potwierdzenia zakresu.

## Luki

Luka to jedna brakująca informacja, nie zadanie naprawy. Podatna instalacja nadal pokazuje luki pozostałych węzłów.

| Przyczyna | Skąd | Co ją zamknie |
|---|---|---|
| `runtime_observation_missing` | węzeł bez zaufanej obserwacji runtime | `measure_runtime` |
| `release_not_recognised` | artefakty nie pasują do jednego wydania | `register_or_identify_release` |
| `observation_stale` | obserwacja wygasła | `measure_runtime` |
| `observation_invalidated` | zmiana lub wdrożenie po obserwacji | `measure_runtime` |
| `evidence_conflict` | sprzeczne obserwacje | `measure_runtime` |
| `evidence_needs_review` | plik zmieniony pod procesem | `restart_and_measure` |
| `assessment_missing` | wydanie rozpoznane, brak zatwierdzonej oceny (luka podaje wydanie) | `approve_assessment` |
| `assessment_unknown` | zatwierdzona ocena „unknown” | `revise_assessment` |
| `topology_unconfirmed`, `topology_expired` | zakres niepotwierdzony lub wygasły; jedna luka na instalację | `confirm_topology` |
| `topology_incomplete` | węzeł w zakresie, którego brak w potwierdzeniu; jedna luka na węzeł | `confirm_topology` |

Węzły `affected`, `fixed` i `not_affected` nie mają luk. Identyfikator luki to UUID wersji 8 z SHA-256 z (podatność, instalacja, węzeł, przyczyna): ta sama luka ma ten sam identyfikator przy każdym odczycie, więc plan (PSCP-031/032) może się do niej odwołać, a luka, która zniknęła, po prostu przestaje być zwracana.

## API i interfejs

- `GET /api/v1/installations/{installationId}/exposure?vulnerabilityId=`: stan instalacji, stan i ocena każdego węzła, luki, wejścia, algorytm, rewizja polityki i czas obliczenia. Podatność nieznana tenantowi: 400.
- `GET /api/v1/gaps?vulnerabilityId=&productId=`: luki we wszystkich instalacjach w zakresie, najwyżej 500 instalacji na wywołanie z flagą `truncated`. Wejście dla planera.
- Widok instalacji ma panel „Narażenie na podatność”: po wpisaniu identyfikatora pokazuje stan instalacji z powodem, węzły z ich stanem i lukami oraz krok, który lukę zamknie. Lista wpływu z filtrami i licznikami to PSCP-025.

## Ograniczenia i dalsze kroki

- Wynik nie jest zapisywany; historia stanu instalacji powstanie w kampanii (PSCP-030, zamknięcie i ponowne otwarcie PSCP-034).
- `GET /gaps` liczy na żądanie; przy większej flocie dojdzie stronicowanie po instalacjach.
- Widok wpływu, filtry i wyjaśnienia: zrobione w PSCP-025, [docs/30](30_IMPACT_VIEW.md). Katalog akcji i plan: PSCP-031–033.
