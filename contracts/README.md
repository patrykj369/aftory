# Kontrakty Aftory v1 (PSCP-004)

Jedno źródło prawdy dla wszystkiego, co przekracza granicę systemu: API HTTP, zdarzenia ingest, manifest wydania, import ustaleń i szablony CSV. Implementacja (PSCP-010 i dalej) ma się dopasować do kontraktu, nie odwrotnie. Zmiana kontraktu wymaga PR z aktualizacją testów kontraktowych i, jeśli zmienia regułę, dokumentów docs/03–06.

| Plik | Co opisuje | Wymagania |
|---|---|---|
| [openapi/aftory-api.v1.yaml](openapi/aftory-api.v1.yaml) | Wszystkie trasy z docs/06 §3 pod `/api/v1`, ze statusem (`x-aftory-status`) i zadaniem, które je zbuduje (`x-aftory-task`) | FR-070, docs/06 §3 |
| [schemas/ingest-event.v1.schema.json](schemas/ingest-event.v1.schema.json) | Zdarzenie `POST /ingest/events`: runtime, offline-runtime, pipeline, download, manual, change | FR-041–043, FR-070, docs/06 §4 |
| [schemas/release-manifest.v1.schema.json](schemas/release-manifest.v1.schema.json) | Tożsamość wydania: artefakty z SHA-256 i, dla .NET, MVID | FR-011, ADR-004 |
| [schemas/findings-import.v1.schema.json](schemas/findings-import.v1.schema.json) | Plikowy import ustaleń SCA dla jednego wydania | FR-030 |
| [schemas/signed-report.v1.schema.json](schemas/signed-report.v1.schema.json) | Koperta podpisanego raportu offline `POST /offline-reports`: id klucza, payload, podpis ECDSA P-256 | FR-047, docs/60 |
| [schemas/common.v1.schema.json](schemas/common.v1.schema.json) | Wspólne typy: identyfikator zewnętrzny, czas, digest, MVID, artefakt | — |
| [collector/](collector/) | Zestaw zgodności Collector SDK (`run.mjs`, scenariusze, wpis na SDK) i skrót drzewa plików źródłowych z wartościami wzorcowymi (PSCP-105–110) | FR-076–079, ADR-033, docs/85–90 |
| [csv/](csv/) | Szablony (te same kolumny w CSV i w pliku Excel) `customers`, `installations`, `nodes` i reguły kolumn (`columns.v1.json`) | FR-020–023, T-SEC-05 |
| [fixtures/](fixtures/) | Przykłady poprawne i niepoprawne; `invalid/index.json` mówi, dlaczego każdy ma zostać odrzucony | — |

SBOM nie ma tu własnego schematu: obowiązują oficjalne schematy CycloneDX 1.6 i 1.7 (JSON i XSD), przypięte w [schemas/vendor/cyclonedx](schemas/vendor/cyclonedx/README.md) (PSCP-011, PSCP-060), oraz SPDX 2.2 i 2.3 JSON w [schemas/vendor/spdx](schemas/vendor/spdx/README.md) (PSCP-060; tag-value jest tłumaczony na JSON).

## Reguły zapisane w kontrakcie

- **Tenant, źródło, `receivedAt` i wynik weryfikacji ustala serwer.** Pola `tenantId`, `sourceId`, `receivedAt`, `verified`, `trusted`, `status`, `evaluation` w zdarzeniu są odrzucane, a nie ignorowane (AGENTS.md: nie ufaj tenant_id, source_id, verified ani timestamp z payloadu).
- **Czas zawsze z przesunięciem strefy** (`Z` lub `+01:00`). Czas bez strefy jest odrzucany, a nie zgadywany.
- **Wydanie rozpoznaje się po artefaktach, nie po etykiecie.** `claimedReleaseExternalId` to tylko wskazówka nadawcy; `versionLabel` jest informacyjne. Dla .NET dopasowanie po MVID (wniosek z PSCP-002, [lab/README.md](../lab/README.md)).
- **Zdarzenie runtime musi zawierać `processStartedAt`, `method` i co najmniej jeden artefakt.** `diskChangedSinceStartup: true` wymusza review, nigdy fixed.
- **`eventId` identyfikuje jedną obserwację.** Klucz idempotencji to (tenant, źródło, `eventId`) plus hash kanonicznej treści: ta sama treść zwraca poprzedni wynik (200), inna treść to 409.
- **Ustalenie to nie ocena.** Import ustaleń nie przyjmuje pól typu `status` czy `not_affected`; brak ustalenia nie oznacza braku wpływu.
- **CSV**: dokładny nagłówek, dopasowanie wyłącznie po identyfikatorach zewnętrznych w obrębie tenanta (nigdy po nazwie), komórki zaczynające się od `= + - @`, tabulatora lub CR są odrzucane w podglądzie (formula injection).
- **Błędy**: RFC 9457 problem details z `correlationId`. Zasób innego tenanta odpowiada 404, tak jak brakujący.

## Wersjonowanie

- Każdy dokument JSON ma `schemaVersion` (liczba całkowita). Serwer odrzuca nieznaną wersję zamiast ją interpretować.
- W obrębie v1 dozwolone są tylko zmiany zgodne wstecz po stronie nadawcy: nowe pole **opcjonalne** albo poluzowanie limitu. Ponieważ schematy mają `additionalProperties: false`, nowe pole oznacza nową wersję minor kontraktu i aktualizację serwera przed klientami (SDK, emitter, importy).
- Zmiana niezgodna (usunięcie lub zmiana znaczenia pola, nowe pole wymagane, zawężenie typu) to `schemaVersion: 2` i, dla HTTP, prefiks `/api/v2`. Serwer obsługuje v1 i v2 równolegle co najmniej przez jedno wydanie Aftory, z odnotowaniem w release notes.
- Wersja dokumentu OpenAPI (`info.version`) jest semver: `1.0.0-draft.N` do pierwszego publicznego wydania, potem `1.x.y`.
- `$id` schematów (`https://contracts.aftory.local/schemas/...`) jest stałym identyfikatorem, nie adresem w sieci. Narzędzia rozwiązują go na pliki w `schemas/` (przykład w `test/contracts.test.mjs`).

## Model migracji bazy danych

Kontrakty są stabilniejsze niż schemat bazy: baza może się zmieniać bez zmiany API, ale nie odwrotnie.

- Migracje EF Core w `src/Infrastructure/Persistence/Migrations`, jedna migracja na zmianę, nazwa opisuje zmianę. Tworzenie: zob. [DEVELOPMENT.md](../DEVELOPMENT.md).
- Stosowane jawnie poleceniem `Aftory.Api migrate` (w Compose usługa `migrate`), nigdy przy starcie API. Aktualizacja self-hosted: kopia zapasowa → `migrate` → nowe API i worker.
- **Forward-only w produkcji.** `Down` istnieje do pracy lokalnej, ale rollback wersji po migracji odbywa się przez odtworzenie kopii zapasowej albo przez kolejną migrację naprawczą, nie przez `Down` na danych firmy.
- **Zmiany w dwóch krokach (expand/contract).** Najpierw dodanie nowej kolumny lub tabeli i zapis do obu miejsc, w kolejnym wydaniu usunięcie starej struktury. Dzięki temu poprzednia wersja API działa na nowym schemacie, co umożliwia rollback aplikacji bez rollbacku bazy.
- **Bez kasowania danych dowodowych.** Migracja nie usuwa i nie przepisuje dowodów, ocen ani audytu (append-only, ADR-005). Usunięcie tabeli wymaga przeglądu w PR i zapisu w release notes.
- **Testy:** każda migracja przechodzi test integracyjny na prawdziwym PostgreSQL (zastosowanie od zera, idempotencja ponownego `migrate`, brak oczekujących zmian modelu). Test „brak zmian modelu bez migracji” dochodzi razem z pierwszymi tabelami (PSCP-005).
- Każda tabela tenantowa ma `tenant_id` w kluczu i indeksach od pierwszej migracji (ADR-007); RLS jako dodatkowa bariera oceniany w PSCP-005.

## Testy kontraktowe

```powershell
cd contracts; npm ci; npm test
```

Uruchamiane także przez `scripts/check.ps1` / `check.sh`. Sprawdzają: kompilację schematów (Ajv, tryb strict, JSON Schema 2020-12), zgodność prawdziwych zdarzeń i manifestów z labu (PSCP-002) ze schematami, odrzucenie każdego niepoprawnego przykładu, szablony i błędne pliki CSV (referencyjny walidator `test/csv.mjs`), poprawność OpenAPI 3.1 z rozwiązaniem wszystkich odwołań, pokrycie tras z docs/06 §3 oraz to, że trasy oznaczone jako `implemented` faktycznie istnieją w API.
