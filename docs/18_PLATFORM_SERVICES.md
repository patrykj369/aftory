# 18. Audyt, zadania w tle, outbox, idempotencja i storage (PSCP-006)

[← Tożsamość i tenanci](17_IDENTITY_TENANCY.md)

Wspólne mechanizmy, na których stoją importy, ingest i przeliczenia z M1. Wymagania: FR-004, FR-070, FR-074, docs/06 §5, docs/07 (T-SEC-03). Kod: `src/Infrastructure/Platform`, worker: `src/Worker/PlatformWorker.cs`.

## 1. Audyt (FR-004)

- Tabela `aftory.audit_events`: aktor (typ i id), organizacja, czas, obiekt, akcja, wynik (`succeeded`, `denied`, `failed`), correlation ID, szczegóły jako mały JSON z samymi identyfikatorami. Nigdy tokeny, hasła, e-maile ani payloady.
- Zapis zmiany i jej audytu idzie w tej samej transakcji (`AuditLog.Add`). Odmowy dostępu i odrzucone CSRF zapisują się od razu (`AppendAsync`).
- Audytowane dziś: zalogowanie, założenie organizacji (aktor `operator`), zaproszenie, przyjęcie i odrzucenie zaproszenia, zmiana ról, odwołanie członkostwa, ręczne ponowienie zadania, odmowa dostępu (brak roli, cudza organizacja), odrzucony token CSRF.
- **Append-only w bazie (T-SEC-03):** triggery odrzucają `UPDATE`, `DELETE` i `TRUNCATE` na `audit_events`, także z bezpośredniego SQL. Retencja, gdy dojdzie, będzie przeglądaną migracją, nie kodem aplikacji.
- Próba wejścia do cudzej organizacji jest zapisywana bez `tenant_id` (ze wskazanym id w szczegółach): atakujący nic się nie dowiaduje, a zapis zostaje w dzienniku platformy.
- Odczyt: `GET /api/v1/tenant/audit` (administrator, menedżer bezpieczeństwa), od najnowszych, stronicowanie kursorem po `(occurred_at, id)`. W UI: Ustawienia → Dziennik audytu.
- **Słowa zamiast kodów (PSCP-124):** ekran opisuje akcję i obiekt po polsku albo po angielsku i linkuje do strony obiektu. Kod akcji, identyfikator, szczegóły i correlation ID są pod „Szczegóły”. Zapis w bazie się nie zmienia: nazwa obiektu (`objectName`) jest odczytywana dopiero przy czytaniu dziennika, w organizacji czytającego (`AuditObjects`). Obiekt, którego już nie ma, zachowuje w dzienniku rodzaj i identyfikator. Przy kontakcie klienta stoi nazwa klienta, nigdy osoby.
- Opisy są w `src/Web/src/i18n/auditWords.ts`. Test porównuje je z kodem serwera, więc nowa akcja bez opisu nie przechodzi testów.

## 2. Zadania w tle (FR-074)

| Cecha | Jak działa |
|---|---|
| Kolejka | Tabela `aftory.jobs` w PostgreSQL, bez brokera. Każde zadanie należy do jednej organizacji i wykonuje się w jej zakresie (filtr tenantów działa w handlerze) |
| Pobranie | `UPDATE … WHERE id = (SELECT … FOR UPDATE SKIP LOCKED)`: kilka workerów nigdy nie bierze tego samego zadania |
| Lease | 5 min. Worker, który padł w trakcie, zostawia wygasły lease; inny worker przejmuje zadanie i liczy utraconą próbę. Wynik spóźnionego workera jest odrzucany (zapis tylko dla właściciela lease) |
| Retry | Wykładniczy backoff 10 s, 20 s, 40 s… do 15 min, ±20 % jitter. Domyślnie 5 prób |
| Dead-letter | Po wyczerpaniu prób stan `dead_lettered` z ostatnim błędem (typ i komunikat, bez stack trace). Nie wraca sam |
| Ręczne ponowienie | `POST /api/v1/jobs/{id}/retry` (operator, menedżer bezpieczeństwa, administrator), tylko dla `failed` i `dead_lettered`, nowa pula prób, wpis w audycie |
| Idempotencja | Opcjonalny klucz per (organizacja, typ): drugie zgłoszenie z tym kluczem zwraca istniejące zadanie. Handlery muszą być idempotentne, bo przejęcie po lease może powtórzyć wykonanie |
| Status | `GET /api/v1/jobs/{id}`: stan, próby, następna próba, ostatni błąd. Zadanie innej organizacji odpowiada 404 |

Awaria źródła albo handlera kończy się stanem `failed` lub `dead_lettered` z opisem, nigdy cichym sukcesem; wynik dowodowy, który od zadania zależy, pozostaje nieznany, a nie „fixed”.

## 3. Outbox

- `Outbox.Add(type, tenant, payload)` dodaje zdarzenie do bieżącej transakcji. Zdarzenie istnieje wtedy i tylko wtedy, gdy zmiana się zatwierdziła.
- Worker dostarcza zdarzenia po jednym w transakcji (`SKIP LOCKED`). Handler (`IOutboxHandler`) zwykle zakłada zadanie z kluczem `outbox:<id zdarzenia>`, więc oznaczenie „przetworzone” i nowe zadanie zatwierdzają się razem.
- Błąd handlera cofa wszystko, co handler zapisał (savepoint), zwiększa licznik prób i planuje ponowienie. Po 10 próbach status `quarantined` z ostatnim błędem: zostaje do diagnozy.
- Typy zdarzeń z docs/06 §5 (ReleaseRegistered, FindingImported, EvidenceAccepted…) dochodzą z zadaniami, które je publikują (PSCP-010 i dalej).

## 4. Idempotencja żądań (FR-070)

`IdempotencyService.ExecuteAsync(tenant, scope, key, requestHash, work)`:

- pierwszy raz: wykonuje pracę i zapisuje wynik w tej samej transakcji (`idempotency_records`), wynik `Created`;
- ten sam klucz i ta sama treść: zwraca zapisany wynik bez ponownego wykonania, `Replayed` (dla HTTP 200 z poprzednią odpowiedzią);
- ten sam klucz i inna treść: `Conflict` (HTTP 409), nic się nie wykonuje;
- dwa równoczesne pierwsze żądania: jedno wygrywa, drugie dostaje jego wynik.

Hash treści liczy `CanonicalJson.Hash`: klucze obiektów posortowane, bez białych znaków, ten sam zapis znaków. Kolejność kluczy i formatowanie nie zmieniają hasha, każda zmiana wartości tak. Ingest (PSCP-021) użyje zakresu = źródło i klucza = `eventId`.

## 5. Storage surowych dokumentów

- `RawDocumentStore`: plik zapisany bajt w bajt, adres = SHA-256, katalog per organizacja (`<RawPath>/<tenant>/<ab>/<sha256>`), zapis atomowy (plik tymczasowy, potem rename), pliki tylko do odczytu, ta sama treść zapisana raz.
- Metadane w `aftory.raw_documents` (organizacja, hash, rozmiar, typ, czas). Dokument innej organizacji jest niewidoczny.
- Każdy odczyt ponownie liczy SHA-256; niezgodność to błąd integralności, a nie podanie zmienionego dowodu.
- Limit rozmiaru `Storage:MaxDocumentBytes` (domyślnie 20 MB, jak limit nginx).
- Lokalnie wolumen `raw-data` montowany w `api` i `worker` pod `/data`. Kopia zapasowa razem z bazą: `scripts/backup.sh` (docs/48 §3). W dystrybucji self-hosted ten sam wolumen, dostępny tylko dla `api` i `worker` (docs/49).

## 6. RLS w PostgreSQL

Ocenione w PSCP-005, **włączone w PSCP-059** (decyzja właściciela 2026-12-09) razem z rozdzieleniem ról: migracje jako właściciel schematu, API jako `aftory_api`, worker jako `aftory_worker`. Polityka `tenant_isolation` na każdej tabeli z `tenant_id`, tenant w sesji bazy ustawiany przy każdym poleceniu z `TenantScope` (`TenantSessionInterceptor`), jawne sekcje ponad tenantami dla workera i kilku wyszukań przed poznaniem tenanta. Opis, lista sekcji i strażnicy w Production: [docs/17 §2a](17_IDENTITY_TENANCY.md). Pierwszą barierą pozostaje filtr tenantów w aplikacji (fail closed, docs/17 §2) i klucze z `tenant_id`.

## 7. Testy

| Test | Plik |
|---|---|
| Audyt: aktor, organizacja, obiekt, correlation ID; odmowy; izolacja i stronicowanie; tylko admin i SM; UPDATE/DELETE/TRUNCATE odrzucone przez bazę; CSRF w audycie | `tests/IntegrationTests/AuditTests.cs` |
| Zadania: jedno wykonanie, zakres tenanta w handlerze, retry z backoff, dead-letter i ręczne ponowienie, przejęcie po awarii workera, brak przejęcia żywego lease, dead-letter po wygaśnięciu ostatniej próby, 4 równoległe workery i 30 zadań bez podwójnego wykonania, klucz idempotencji | `tests/IntegrationTests/JobAndOutboxTests.cs` |
| Outbox: brak zdarzenia po rollbacku, jedno dostarczenie zamieniane w zadanie, błąd handlera bez częściowych zapisów i kwarantanna | jw. |
| Idempotencja: replay, konflikt, zakres per tenant, wyścig 6 równoległych żądań; storage: SHA-256, deduplikacja, izolacja, wykrycie podmiany, limit rozmiaru | `tests/IntegrationTests/IdempotencyAndStorageTests.cs` |
| Hash kanoniczny i backoff | `tests/UnitTests/IdentityRulesTests.cs` (`PlatformRulesTests`) |
