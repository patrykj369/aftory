# 26. Przyjmowanie zdarzeń: walidacja, kwarantanna, idempotencja (PSCP-021)

[← Źródła dowodów](25_EVIDENCE_SOURCES.md) · [Integracje §4](06_ARCHITECTURE_INTEGRATIONS.md) · [Bezpieczeństwo](07_SECURITY_NFR.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-021, do akceptacji w PR. Spełnia FR-041 i FR-070 oraz testy T-EV-04 (duplikat, replay, przyszły czas, sprzeczne zdarzenie) i T-SEC-02 (węzeł spoza zakresu, nieaktywne źródło → odmowa i audyt).

`POST /api/v1/ingest/events` przyjmuje jedno zdarzenie w formacie [ingest-event v1](../contracts/schemas/ingest-event.v1.schema.json) od źródła uwierzytelnionego tokenem (docs/25). Przyjęcie zdarzenia nie czyni go dowodem poprawki. O tym zdecydują rozpoznanie wydania (PSCP-022) i silnik oceny (PSCP-023).

## Kolejność sprawdzeń

| Krok | Wynik, gdy się nie uda | Co zostaje zapisane |
|---|---|---|
| Token źródła (docs/25) | 401 | audyt `integration.denied` |
| Limit częstotliwości na źródło | 429 z `Retry-After` | nic |
| `Content-Type: application/json` | 415 | nic |
| Rozmiar do 1 MiB | 413 | nic |
| JSON i schemat kontraktu | 400 z listą problemów | nic: zdarzenie odrzucone w całości |
| Ten sam `eventId` tego źródła już był | ta sama treść → 200 i poprzednie potwierdzenie; inna treść → 409 | przy 409 audyt `ingest.conflict` (alert) |
| Źródło aktywne i rodzaj dozwolony | 403 | audyt `ingest.denied` (`source_not_active`, `kind_not_allowed`) |
| Węzeł w zakresie źródła | 403 | audyt `ingest.denied` (`out_of_scope`) |
| Czas i tożsamość | 202, `quarantined` z powodami | obserwacja, audyt `ingest.quarantined`, outbox `evidence.quarantined` |
| Wszystko w porządku | 202, `accepted` | obserwacja, outbox `evidence.received` |

Idempotencja sprawdzana jest przed uprawnieniami: ponowienie po zawieszeniu źródła dostaje to samo potwierdzenie co wcześniej i nie dowiaduje się niczego nowego.

## Decyzje

| Kwestia | Decyzja | Uzasadnienie |
|---|---|---|
| Klucz idempotencji | `(tenant, source, eventId)` plus SHA-256 kanonicznego JSON (klucze posortowane, bez białych znaków). Unikalny indeks w bazie; równoległe ponowienia zapisują zdarzenie raz | FR-070, docs/06 §4. Kolejność pól i formatowanie nie zmieniają zdarzenia |
| Pola serwera w treści | `tenantId`, `sourceId`, `receivedAt`, `verified`, `trusted`, `status`, `evaluation` → 400 | Zaufanie wynika z uwierzytelnienia i polityki, nigdy z treści |
| Walidacja schematem | Ten sam plik schematu co testy kontraktu. NJsonSchema nie obsługuje `const`, `if/then` ani `propertyNames`, więc te reguły (wersja schematu, `sha256`, pola wymagane per rodzaj, pola serwera) są powtórzone w kodzie. Testy jednostkowe przepuszczają przez walidator wszystkie fixture'y kontraktu, więc obie strony nie mogą się rozjechać | Jedno źródło prawdy dla formatu |
| Odmowa a kwarantanna | Odmowa (403, nic nie zapisane) dotyczy uprawnień źródła: nieaktywne, niedozwolony rodzaj, węzeł spoza zakresu. Kwarantanna (zapisane, nie liczy się) dotyczy jakości danych | Źródło nie może zapisać niczego o cudzych węzłach; błędne dane od uprawnionego źródła zostają do wglądu |
| Powody kwarantanny | `node_unknown`, `identity_mismatch` (mapowanie źródła wskazuje inną instalację), `node_decommissioned` (poza zdarzeniem `change`), `observed_in_future` (`observedAt` lub `processStartedAt` dalej niż tolerancja polityki), `process_start_after_observation`, `method_not_in_policy` (runtime metodą spoza polityki) | FR-041: błędy czasu i mapowania trafiają do kwarantanny |
| Węzeł przy niezgodności | Przy `identity_mismatch` i `node_unknown` obserwacja nie wskazuje żadnego węzła, tylko zapisuje identyfikatory nadawcy | Nie zgadujemy, którego węzła dotyczy zdarzenie |
| Niezmienność | Tabela `observations`: wyzwalacze blokują UPDATE, DELETE i TRUNCATE. Korekta to nowe zdarzenie z nowym `eventId` | FR-041, T-SEC-03 |
| Co zapisujemy | Kanoniczny JSON zdarzenia (jsonb), skrót, czasy (`receivedAt` z serwera, z dokładnością do mikrosekund), rozpoznany węzeł i sposób rozpoznania, rewizja zaufania źródła, rewizja polityki, poświadczenie | Każdą decyzję da się odtworzyć: wiadomo, według której polityki i przy jakim zakresie oceniono zdarzenie |
| Zdarzenia spóźnione | Przyjmowane normalnie. O tym, czy nie nadpisują nowszej wiedzy, decyduje silnik oceny według `observedAt` (PSCP-023) | docs/06 §4 |
| Limity | 1 MiB na zdarzenie, 600 zdarzeń na minutę na źródło (token bucket, w pamięci instancji API). Konfiguracja `Ingest:MaxEventBytes`, `Ingest:EventsPerMinute` | Chroni bazę przed jednym zepsutym kolektorem; to nie jest limit rozliczeniowy |

## Podgląd w aplikacji

Strona źródła (Integracje → źródło) ma sekcję „Odebrane zdarzenia”: ostatnie zdarzenia od najnowszych, z filtrem Wszystkie / Przyjęte / Kwarantanna i opisem każdego powodu kwarantanny. Widzą ją Administrator i Security Manager (`GET /sources/{id}/observations`). Zrzuty: `pscp-021-*.png` w plikach projektu.

## Testy

- Jednostkowe (`IngestEventTests`): każdy fixture kontraktu (4 poprawne, 13 błędnych), kanoniczny skrót, pola serwera, głębokość JSON, granica tolerancji czasu, kumulacja powodów, zdarzenie `change` dla wycofanego węzła.
- Integracyjne (`IngestTests`, 12): przyjęcie i fakty serwera, ponowienie i konflikt z alertem, równoległe ponowienia, każdy powód kwarantanny, mapowanie wskazujące inną instalację, odmowy z audytem (zakres, rodzaj, zawieszenie), odrzucenie błędnych treści, 413, brak tokenu i sesja przeglądarki, niezmienność w bazie, izolacja tenantów, 429 z `Retry-After`.

## Dalsze kroki

- Rozpoznanie wydania z manifestu runtime i jakość dowodu: zrobione w PSCP-022, [docs/27](27_RELEASE_RECOGNITION.md).
- Konflikty, TTL i unieważnianie: zrobione w PSCP-023, [docs/28](28_NODE_ENGINE.md). Progi domyślne polityki (24 h, 300 s, 60 min) zaakceptowane przez właściciela 2026-12-02.
- `GET /evidence/{id}` ze śladem dowodowym: PSCP-025.
- Ponowne sprawdzenie zdarzenia z kwarantanny po poprawie konfiguracji (przyjęta kopia z `recheck_of`, oryginał zostaje) i próbne wysłanie bez zapisu: zrobione w PSCP-043, [docs/40](40_INTEGRATION_STATUS.md).
- Ograniczanie prób z nieznanym tokenem (limit przed uwierzytelnieniem): przed pierwszym wydaniem.
