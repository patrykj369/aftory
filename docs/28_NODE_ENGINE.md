# 28. Silnik oceny węzła: konflikty, ważność i unieważnianie (PSCP-023)

[← Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Przyjmowanie zdarzeń](26_INGEST.md) · [Źródła i polityka](25_EVIDENCE_SOURCES.md) · [Model domeny](05_DOMAIN_MODEL.md)

Status: zaimplementowane w PSCP-023, do akceptacji w PR. Spełnia FR-044 (konflikty i kolejność), FR-045 (wynik pochodny, przeliczany po zmianie wejść) i FR-046 (ważność dowodu) oraz testy T-EV-04 (sprzeczne obserwacje → `conflict`), T-EV-07 (wygasła obserwacja → `stale`), T-EV-08 (wycofanie wdrożenia unieważnia dowód, nowy pomiar przywraca ocenę) i T-EV-09 (zmiana oceny lub zawieszenie źródła przelicza wynik). Domyka też część T-EV-02: `fixed` tylko przy zweryfikowanej obserwacji i zatwierdzonej ocenie `fixed`.

## Co się dzieje

Stan węzła nie jest polem, które ktoś ustawia. To wynik deterministycznej funkcji (`node-engine-v1`) z trzech wejść: zaufanych obserwacji węzła z rozpoznaniem (PSCP-022), bieżącej rewizji polityki (PSCP-020) i chwili odczytu. Dzięki temu:

- **Odczyt zawsze daje wynik na chwilę zapytania.** Obserwacja przeterminowana jest `stale` od razu, a nie dopiero po przebiegu workera. Od PSCP-065 odczyt zaczyna od ostatniej zapisanej oceny węzła i sprawdza jej ważność w chwili odczytu (`NodeEngine.Project`); silnik liczy od obserwacji tylko tam, gdzie zapis nie wystarcza (niżej, „Szybki odczyt”). Wynik jest ten sam co przy liczeniu od nowa.
- **Historia jest zapisywana append-only.** Po każdym zdarzeniu wejściowym (`evidence.received`, `source.trust_changed`, `installation.scope_changed`, `policy.changed`) handler outboxa przelicza dotknięte węzły i dopisuje wiersz do `node_evaluations`, ale tylko gdy wynik się zmienił. Wiersz zawiera stan, wydanie, ważność, powody, identyfikatory obserwacji wejściowych, algorytm, rewizję polityki i wyzwalacz. Zmiana wyniku ogłasza `node.evaluated` dla kampanii i raportów.

## Szybki odczyt (PSCP-065)

Widoki floty (ekspozycja, kampania, flota, przegląd) czytają stan tysięcy węzłów naraz. Liczenie każdego od do 100 obserwacji kosztowało przy 1500 węzłach z pełną historią p95 9–11 s (docs/48 §7). Teraz:

1. Ostatnia zapisana ocena każdego węzła (jedno zapytanie, `LATERAL ... LIMIT 1` po indeksie `(tenant_id, node_id, evaluated_at)`).
2. Projekcja na chwilę odczytu: `verified_observation` i `review_required` po terminie ważności stają się `stale` z powodem `observation_expired`, dokładnie jak w silniku; `missing`, `invalidated`, `stale` i `decommissioned` się nie zmieniają.
3. Silnik liczy od obserwacji, gdy zapis nie odpowiada: inna rewizja polityki lub algorytm, czekające w outboxie zdarzenie dla węzła (`evidence.received`) albo instalacji (`installation.scope_changed`), czekająca zmiana zaufania źródła lub polityki (wtedy wszystkie węzły), `conflict` (wynik zależy od okna czasu), `unverified` po terminie. Zdarzenia w kwarantannie liczą się jak czekające.
4. Węzeł bez żadnego zapisu i bez czekającego zdarzenia nie ma przyjętej obserwacji, więc `missing`; wycofany z użycia: `decommissioned`.

Poprawność pilnuje test własności (`NodeEngineProjectionTests`: 3000 losowych historii, każdy próg ważności, projekcja równa ocenie silnika) i test integracyjny porównujący odczyt z pełnym przeliczeniem przed przetworzeniem zdarzeń, po nim i po wygaśnięciu (`NodeEvidenceTests`). Zapis historii (`RecordAsync`) nadal zawsze liczy od obserwacji.

## Kolejność reguł

| Krok | Warunek | Stan | Powód |
|---|---|---|---|
| 1 | Węzeł wycofany | `decommissioned` | `node_decommissioned` |
| — | Obserwacje źródeł zawieszonych, odwołanych lub spoza zakresu | pomijane, odnotowane | `untrusted_observations_ignored` |
| 2 | Brak zaufanej obserwacji runtime | `missing` | `no_runtime_observation` |
| 3 | Najnowsza zmiana (`change` albo udane wdrożenie z pipeline) później niż obserwacja minus tolerancja zegara | `invalidated` | `change_after_observation`, a w granicach tolerancji `order_ambiguous` |
| 4 | `observedAt + ważność ≤ teraz` | `stale` | `observation_expired` |
| 5 | W oknie konfliktu inna zaufana, ważna obserwacja po ostatniej zmianie wskazuje inne wydanie i nie dzieli ich restart procesu | `conflict` | `contradicting_observations` |
| 6 | Jakość najnowszej obserwacji: `verified_observation`, `review_required`, pozostałe | ten sam stan / `unverified` | `current_verified_observation`, `file_changed_under_process`, `release_not_recognised` |

Kolejność decyduje `observedAt`, nie czas odbioru, więc zdarzenie spóźnione nie nadpisuje nowszej wiedzy (docs/26). Restart rozpoznaję po `processStartedAt` najnowszej obserwacji: jeśli proces wystartował po starszej obserwacji, różne wydania to wdrożenie, a nie sprzeczność. Czas startu na Linuksie może być do 1 s wcześniejszy niż rzeczywisty (czas rozruchu jądra ma pełne sekundy, docs/39). Dlatego obserwacja innego, wcześniej uruchomionego procesu, zrobiona najwyżej 1 s po zgłoszonym starcie nowego, też jest oddzielona restartem. Ten sam proces i proces działający obok nadal dają `conflict`. Przypadek znalazł E2E na labie (PSCP-044, [docs/46](46_LAB_E2E.md)): restart tuż po heartbeacie dawał `conflict` na całe okno konfliktu.

Progi pochodzą z bieżącej rewizji polityki: ważność runtime 24 h, tolerancja zegara 300 s, okno konfliktu 60 min (zaakceptowane przez właściciela 2026-12-02). Zmiana polityki przelicza wszystkie węzły tenanta.

## Stan podatności na węźle

| Stan węzła | Zatwierdzona ocena wydania | Wynik |
|---|---|---|
| `verified_observation` | `fixed` / `not_affected` / `affected` / `unknown` | ten sam |
| `verified_observation` | brak | `unknown` |
| `review_required` | `affected` | `affected` (podatne wydanie rozpoznane po artefaktach) |
| `review_required` | inna lub brak | `pending` |
| `invalidated` | dowolna | `pending` |
| `stale` / `conflict` | dowolna | `stale` / `conflict` |
| `decommissioned` | dowolna | `out_of_scope` |
| `missing` / `unverified` | dowolna | `unknown` |

`fixed` wymaga więc jednocześnie zweryfikowanej, ważnej obserwacji i zatwierdzonej oceny `fixed` (docs/24). Raport offline bez autoryzowanego pochodzenia ma jakość `unverified` (docs/27) i nigdy nie daje `fixed`. To rozstrzyga kwestię „metoda offline” z docs/16.

## API i interfejs

- `GET /api/v1/nodes/{nodeId}/evidence-state?vulnerabilityId=`: bieżący stan, opcjonalnie stan podatności z oceną, oraz historia zapisanych ocen.
- `GET /api/v1/installations/{installationId}/node-evidence`: bieżący stan każdego węzła instalacji.
- Widok instalacji ma kolumnę „Dowód działania”: stan, wydanie, termin ważności i powody słowami (EN i PL).

## Ograniczenia i dalsze kroki

- Do oceny bierzemy najwyżej 100 najnowszych obserwacji runtime, zmian i pipeline na węzeł; starsze nie mogą wpłynąć na wynik przy ważności 24 h i oknie 60 min.
- Brak ponownego rozpoznania wstecz, gdy wydanie zostanie zarejestrowane po obserwacji (docs/27). Następny pomiar kolektora je rozpozna.
- Agregacja węzłów do instalacji i atomowe luki: zrobione w PSCP-024, [docs/29](29_INSTALLATION_EXPOSURE.md). Zamknięcie i ponowne otwarcie w kampanii na podstawie `node.evaluated`: PSCP-034.
