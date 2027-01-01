# 06. Architektura techniczna i integracje

[← Model domenowy](05_DOMAIN_MODEL.md) · [Bezpieczeństwo →](07_SECURITY_NFR.md)

## 1. Proponowane decyzje architektoniczne

Dla małego zespołu: modularny monolit, a nie mikroserwisy. Stos roboczy, do zatwierdzenia przed implementacją: ASP.NET Core / .NET 10, React + TypeScript, PostgreSQL, EF Core, OpenAPI, Docker i Docker Compose; OIDC przez istniejącego dostawcę tożsamości. Nie zakładamy zależności od Azure w domenie. Azure jako opcjonalne środowisko, nie wymóg. Wybór konkretnych wersji pakietów i dostawcy OIDC dopiero po sprawdzeniu wsparcia, licencji i aktualnych podatności.

```mermaid
flowchart LR
    A[Azure DevOps / CI] --> G[Authenticated Ingest API]
    S[Dependency-Track] --> W[Integration Worker]
    C[CSV / authorized operator] --> UI[React UI]
    R[Existing monitoring / runtime collector] --> G
    UI --> API[ASP.NET Core API]
    G --> M[Domain modules]
    API --> M
    W --> M
    M --> DB[(PostgreSQL)]
    M --> B[(Private blob storage)]
    DB --> W
    O[OIDC provider] --> API
```

Frontend i API pod jednym originem (reverse proxy/BFF), ograniczenie CORS i bez przechowywania tokenów długoterminowych w localStorage. Worker może działać jako osobny proces tego samego monolitu, korzysta z trwałej kolejki w PostgreSQL i outbox. Brak potrzeby Redis, Kubernetes, message brokera czy data lake w MVP. Surowe dokumenty w prywatnym storage z kontrolą dostępu i checksumami; lokalnie wolumen, w pilocie zgodny adapter obiektowy. Nie zapisywać sekretów w payloadach lub DB w postaci jawnej.

### Technology-agnostic core (ADR-026)

Stos samego Aftory (.NET/React/PostgreSQL) nie narzuca stosu monitorowanym produktom. Rozdzielamy rdzeń domenowy i kanoniczne kontrakty od narzędzi specyficznych dla języka/runtime: generatorów manifestów, SDK, pomiarów operatorskich i adapterów integracji. Obecny algorytm rozpoznawania używa MVID zestawów .NET albo SHA-256 artefaktów bez MVID; nie oznacza to, że sam hash pliku na dysku jest dowodem aktywnego runtime. Nowe metody muszą być jawnie dopuszczone w polityce, autoryzowane i walidowane według tych samych reguł. Nie wprowadzamy nowego API, frameworku wtyczek ani kolektorów innych języków w ramach MVP. Zob. [macierz wsparcia](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego).

## 2. Struktura kodu (szkielet z PSCP-003; moduły powstają z zadaniami)

```text
src/
  Api/                 # HTTP, BFF, auth, OpenAPI
  Worker/              # retry, ingest, sync, reevaluation
  Modules/
    Identity/
    ProductRegistry/
    InstalledBase/
    Exposure/
    Evidence/
    Planner/
    Campaigns/
    Integrations/
    Audit/
  Infrastructure/      # DB, outbox, storage, telemetry
  Web/                 # React, TypeScript, i18n
  Collectors/          # referencyjny pomiar .NET/Windows
contracts/             # schemas, OpenAPI, CSV templates
lab/                   # bezpieczne środowisko testowe
tests/                 # unit, integration, E2E, security
infra/                 # lokalny compose, IaC po zatwierdzeniu hostingu
```

Moduły posiadają własne usługi i kontrakty; bez cyklicznych zależności. Reguły domenowe poza kontrolerami i UI; UI nie oblicza stanu bezpieczeństwa. Operacje zapisu atomowe, z outbox w tej samej transakcji. Migracje bazy wersjonowane i testowane. Projekcja stanu pochodnego odtwarzalna; nie zastępuje źródłowych dowodów.

## 3. Kontrakty HTTP (projekt)

Prefix `/api/v1`. Sesja użytkownika ustala organizację przez zweryfikowane członkostwo; ingest używa tożsamości integracji związanej z tenantem i zakresem. Każdy identyfikator sprawdzany serwerowo. Listy paginowane, filtrowane, przewidywalnie sortowane. `ProblemDetails` dla błędów, correlation ID, bez ujawniania danych innych organizacji. Operacje importu: upload/preview → commit → job status.

| Metoda / ścieżka | Przeznaczenie |
|---|---|
| GET /products; POST /products | Rejestr produktów |
| POST /products/{id}/releases | Utworzenie wydania i manifestu |
| POST /releases/{id}/sbom-imports | Import SBOM do rewizji |
| POST /installation-imports; POST /installation-imports/{id}/commit | Import CSV z podglądem |
| GET /installations/{id}; GET /installations/{id}/nodes | Stan i topologia |
| POST /installations/{id}/topology-observations | Obserwacja zakresu |
| POST /releases/{id}/finding-imports | Import ustaleń, w tym plikowe obejście (identyfikator importu = klucz idempotencji) |
| PUT /releases/{id}/assessments/{vulnerabilityId} | Nowa rewizja oceny, z concurrency token |
| POST /assessments/{id}/approve | Zatwierdzenie |
| GET /vulnerabilities?productId=...&filter=...&q=... | Lista podatności znanych organizacji z liczbą wydań do oceny; bez stanu instalacji (PSCP-119) |
| GET /exposures?vulnerabilityId=...&productId=...&customerId=...&state=...&expiresBefore=...; GET /exposures/export | Lista wpływu z licznikami sumującymi się do zakresu i eksport CSV z tymi samymi filtrami (PSCP-025) |
| GET /sources; POST /sources | Rejestr źródeł dowodów: zakres, rodzaje, poświadczenia, mapowania węzłów (PSCP-020) |
| GET /evidence-policy; PUT /evidence-policy | Polityka dowodów jako rewizje |
| POST /ingest/events | Ingest zdarzeń runtime/deployment/change: walidacja schematem, idempotencja, kwarantanna, limity (PSCP-021) |
| GET /sources/{id}/observations | Ostatnie zdarzenia źródła z wynikiem walidacji |
| GET /nodes/{id}/evidence-state; GET /installations/{id}/node-evidence | Stan dowodu węzła liczony przy odczycie, historia ocen, stan podatności na węźle (PSCP-023) |
| GET /installations/{id}/exposure?vulnerabilityId=; GET /gaps?vulnerabilityId= | Stan podatności instalacji i węzłów z atomowymi lukami, liczony przy odczycie (PSCP-024) |
| GET /evidence/{id}; GET /evaluations/{id} | Ślad dowodowy: obserwacja z walidacją, rozpoznaniem i źródłem (PSCP-025); zapisana ocena instalacji z raportu kampanii (PSCP-035) |
| GET, POST /campaigns; GET, PATCH /campaigns/{id}; POST /campaigns/{id}/scope/include, /scope/exclude; GET /campaigns/{id}/scope-history; POST /campaigns/{id}/tasks; PATCH /campaign-tasks/{id} | Kampania z zakresem w rewizjach, nowymi instalacjami, docelowym wydaniem i zadaniami (PSCP-030) |
| GET, POST /actions; GET, PATCH /actions/{id}; GET /actions/{id}/revisions; GET, POST /planning-constraints; POST /planning-constraints/{id}/remove; GET /campaigns/{id}/coverage | Katalog akcji z historią kosztów, ograniczenia planowania i pokrycie luk kampanii z powodami wykluczeń (PSCP-031) |
| GET, POST /campaigns/{id}/plans; GET /plans/{id} | Plan weryfikacji liczony w tle: optymalny lub heurystyczny, z wyjaśnieniem, budżetem minut i flagą nieaktualności (PSCP-032) |
| POST /plans/{id}/approve | Zatwierdzenie aktualnego planu i utworzenie zadań kampanii bez duplikatów; nieaktualny plan → 409 (PSCP-033) |
| GET, POST /campaigns/{id}/communications | Rejestr komunikacji, bez wysyłki i bez potwierdzania aktualizacji (PSCP-034) |
| POST /campaigns/{id}/exceptions; POST /campaign-exceptions/{id}/revoke | Wyjątek z powodem i terminem, cofanie (PSCP-034) |
| POST /campaigns/{id}/close; POST /campaigns/{id}/reopen; GET /campaigns/{id}/status-history | Zamknięcie po sprawdzeniu dowodów (422 z blokującymi), ręczne i automatyczne ponowne otwarcie, historia z migawką (PSCP-034) |
| GET, POST /campaigns/{id}/reports; GET /campaign-reports/{id}; GET /campaign-reports/{id}/export?format=csv | Raport kampanii jako migawka z SHA-256, eksport CSV/JSON/HTML z audytem (PSCP-035) |
| GET /overview | Przegląd: kampanie według pilności, wygasające wyniki, źródła i zadania wymagające uwagi (PSCP-035) |
| GET, PUT, PATCH /integrations/dependency-track; GET /integrations/dependency-track/projects | Połączenie z serwerem z listy dozwolonych, klucz tylko zaszyfrowany, projekty serwera (PSCP-040) |
| GET, POST /integrations/dependency-track/mappings; POST /dependency-track-mappings/{id}/approve, /retire, /sync; GET /dependency-track-mappings/{id}/syncs | Przypisanie projektu do release z zatwierdzeniem, synchronizacja i jej historia (PSCP-040) |
| POST /integration/products/{product}/releases; POST /integration/products/{product}/releases/{release}/sbom-imports | Manifest i SBOM z pipeline'u, poświadczeniem źródła z rodzajem `pipeline`; wdrożenie przez /ingest/events (PSCP-041) |
| GET /jobs/{id}; POST /jobs/{id}/retry | Stan i ponowienie zadania |

Kontrakt obowiązujący: [contracts/openapi/aftory-api.v1.yaml](../contracts/openapi/aftory-api.v1.yaml) (PSCP-004), wraz z JSON Schema zdarzeń i manifestów oraz zasadami wersjonowania w [contracts/README.md](../contracts/README.md). Ta tabela jest skrótem; w razie rozbieżności rozstrzyga kontrakt, a jego zmiana wymaga PR z testami kontraktowymi.

Zasady wspólne dla całego API (PSCP-194):

- To, czego nie da się przyjąć, jest błędem wysyłającego (4xx), nigdy serwera: znak zerowy, którego PostgreSQL nie przechowuje, połowa znaku (`\ud800`), pusty element listy, pusta treść, urwany formularz. Dokument z zewnątrz czyta `StrictJson`. Import w tle, który trafi na taki tekst, kończy się odrzuceniem z powodem.
- Zapis z dwóch miejsc naraz: rekord z polem `revision` ma je też jako znacznik współbieżności w bazie. Drugi zapis z tej samej wersji dostaje 409 i niczego nie nadpisuje. Nowy rekord z `revision` potrzebuje w konfiguracji EF `IsConcurrencyToken()`.

## 4. Minimalny kontrakt zdarzenia integracyjnego

Przykład syntetyczny, nie dane klienta. ID źródła wynika z uwierzytelnienia; pole payloadu nie nadaje zaufania. W produkcji walidacja JSON Schema, osobne schematy kind, limity i kontrola uprawnień do węzła.

```json
{
  "schemaVersion": 1,
  "eventId": "demo-runtime-001",
  "kind": "runtime",
  "installationExternalId": "lab-install-01",
  "nodeExternalId": "lab-node-A",
  "observedAt": "2026-11-28T12:00:00Z",
  "processStartedAt": "2026-11-28T11:58:00Z",
  "claimedReleaseExternalId": "build-43-001",
  "method": "application-runtime-manifest-v1",
  "artifacts": [
    {"name": "Demo.Api.dll", "algorithm": "sha256", "digest": "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc"}
  ]
}
```

`receivedAt` ustala serwer. Klucz idempotencji `(tenant_id, source_id, event_id)` z hashem kanonicznej treści; duplikat identyczny zwraca dotychczasowy wynik, inny → 409 i alert. Zdarzenia późne mogą wymusić reevaluation, lecz nie nadpisują nowszej wiedzy bez udokumentowanej kolejności. Dopuszczalne `kind`: runtime, offline-runtime, pipeline, download, manual, change; nie wszystkie dostępne przez każdy typ źródła.

## 5. Integracje MVP

| Integracja | Kierunek i dane | Ograniczenie |
|---|---|---|
| Azure DevOps | Istniejący pipeline klienta lub lokalny emitter → API: release/build ID, manifest, SBOM, deployment event; runtime osobno | Nie traktować statusu deploymentu jako pomiaru runtime; preferowane krótkotrwałe poświadczenia lub ograniczony sekret. Kontrakt i emitter: [docs/38](38_CICD_CONTRACT.md) |
| Dependency-Track | Worker → API dostawcy: kontrolowany import ustaleń i identyfikatorów projektów/SBOM | Mapowanie projektu do release ID zatwierdzane; nie wnioskować fixed z braku ustalenia; adres tylko z listy dozwolonych (SSRF). Sprawdzone na 4.14.1, [docs/37](37_DEPENDENCY_TRACK.md) |
| Alerty: SMTP i bramka SMS organizacji | API (kod potwierdzający) i worker → serwer pocztowy organizacji (STARTTLS) i jej bramka SMS (https, `POST {to,text}`); webhooki alertów przez PSCP-086 ([docs/69](69_SECURITY_ALERTS.md)) | Opcjonalne, puste = kanał wyłączony i widoczny jako nieustawiony; adres potwierdzony kodem i zaszyfrowany; treść bez nazw i identyfikatorów podatności |
| Portal klienta (PSCP-103) | Worker → osobny portal organizacji (https, `PUT` i `DELETE /publish/{miejsce}` z tokenem); klient łączy się tylko z portalem ([docs/84](84_CUSTOMER_VIEW.md), ADR-032) | Opcjonalny, pusty = bez linków; wychodzą tylko zaszyfrowane migawki; portal nie wywołuje Aftory i nie ma jego kodu; bez przekierowań |
| Komunikaty do klientów: SMTP organizacji | Worker → serwer pocztowy alertów, jedna wiadomość na potwierdzony kontakt klienta, tylko po akceptacji wersji i osobnym poleceniu wysyłki ([docs/70](70_CUSTOMER_NOTICES.md)) | Opcjonalne; bez serwera komunikat można przygotować i zaakceptować, nie wysłać; adresy kontaktów zaszyfrowane; zwykły tekst, każdy klient tylko własne instalacje |
| AI Gateway (PSCP-093) | Własna kolejka zadań AI w workerze → adapter wybrany przez administratora organizacji: syntetyczny albo profil operatora (PSCP-094: Ollama, serwer zgodny z OpenAI; OpenAI, Azure OpenAI, Anthropic, Gemini tylko kontraktowo) ([docs/71](71_AI_GATEWAY.md), [docs/72](72_AI_ADAPTERS.md)) | Opcjonalne, domyślnie wyłączone (operator i organizacja); lokalnie albo (PSCP-095, [docs/73](73_AI_PRIVACY.md)) w usłudze zewnętrznej na koncie organizacji, tylko pod adresem z listy operatora, z limitem tokenów i zgodą na kategorie danych; pola spoza kategorii funkcji nie wychodzą, sekrety, e-maile i prywatne IP redagowane; połączenia tylko do sieci dopuszczonych przez operatora (sprawdzane po DNS), bez przekierowań i bez fallbacku; odpowiedź walidowana (także ugruntowanie: identyfikatory, liczby i wersje tylko z danych, PSCP-096 [docs/74](74_ADVISORY_ASSISTANT.md); pytania o dane na wierszach wybranych przez Aftory z prawami osoby, wyłącznie na lokalnym adapterze, bez bazy wektorowej, PSCP-097 [docs/75](75_DATA_ASSISTANT.md)), nie zmienia stanu; bez treści i kluczy w logach i audycie |
| Advisory OSV | Worker → publiczny eksport OSV (GET plików, bez danych organizacji) albo lokalna kopia; korelacja z SBOM lokalnie, wynik do Finding Registry jako skaner `aftory-advisories` ([docs/68](68_ADVISORY_MONITORING.md)) | Host z listy operatora, https bez przekierowań, limity; nierozstrzygnięte dopasowanie czeka na osobę; brak źródła ≠ brak podatności |
| NVD, MSRC, CISA KEV (PSCP-090) | Worker → pliki roczne i „modified” NVD, dokumenty miesięczne MSRC, katalog KEV: całe pliki publiczne, filtrowane lokalnie do produktów z listy operatora i CVE znanych z OSV; składniki bez pakietu porównywane po CPE ([docs/68](68_ADVISORY_MONITORING.md) §3a) | Wyłączone domyślnie; host z listy operatora; nowszy plik KEV administratora zostaje; wersja, linia lub platforma nie do rozstrzygnięcia czeka na osobę |
| CSV | Import ręczny klientów, instalacji, węzłów i referencji | Jawne mapowanie, preview, limit, bez automatycznego łączenia po nazwie |
| Runtime .NET/Windows | Istniejący monitoring lub autoryzowany pomiar uruchamiany na żądanie → API | Nie instalować stałej usługi; pomiar musi powiązać uruchomiony proces i manifest; brak połączenia → nieznany stan. Pomiar referencyjny `aftory-measure` (MVID z pamięci procesu, bez sieci) i wysyłka `aftory-emit event`: [docs/39](39_OPERATOR_MEASUREMENT.md) |
| Offline | Import raportu do kolejki review | Niezweryfikowany plik nie jest silnym dowodem; podpisane raporty i rejestracja kluczy: [docs/60](60_SIGNED_OFFLINE_REPORTS.md) |
| CRM/ITSM | CSV ręcznie albo z integracji przez poświadczenie źródła `installed-base` (podgląd, zatwierdza osoba lub automatycznie po włączeniu, [docs/62](62_INSTALLED_BASE_SYNC_RELEASE_DISCOVERY.md)); odnośniki zewnętrzne; Jira: zgłoszenie tworzone lub wiązane z zadaniem kampanii na prośbę osoby, status tylko odczytywany | Status ticketu nigdy nie zamyka zadania, kampanii ani ustalenia; adres Jira tylko z listy dozwolonych (SSRF). [docs/61](61_JIRA_GITHUB_ACTIONS.md). Adapterów konkretnych CRM/ITSM brak |

Nie pobierać dowolnych URL podanych przez użytkownika bez kontroli SSRF; konektory używają zatwierdzonej konfiguracji, wąskich uprawnień i limitów. Każda integracja posiada dokumentację zakresu, błędów, mapowania, retry i procedury odłączenia. Adaptery konwertują dane zewnętrzne do modelu kanonicznego, a nie rozszerzają reguł domeny na podstawie dostawcy.

## 6. Przetwarzanie asynchroniczne

Import i synchronizacja zapisują raw_ref, hash i status. Transakcyjny outbox z eventami ReleaseRegistered, FindingImported, AssessmentApproved, EvidenceAccepted, ScopeChanged, PolicyChanged i EvidenceExpired; worker przelicza tylko zależny zakres. Ponowienia z backoff i limitem, dead-letter/kwarantanna, lease z timeoutem; zadania idempotentne. UI wyświetla postęp i ostatni udany sync. Status każdego źródła i synchronizacji, ponowienia Dependency-Track, ponowne sprawdzenie zdarzeń z kwarantanny i próbne wysłanie (`/ingest/events/dry-run`): [docs/40](40_INTEGRATION_STATUS.md). Spóźniony worker nie powoduje pokazania wygasłego fixed: sprawdzenie ważności na odczycie.

## 7. Środowiska i lokalne kontrole jakości

Lokalnie Docker Compose (API/worker/DB, testowy dostawca OIDC i Dependency-Track jako opcjonalny profil), testowe dane seedowane wyłącznie w dev. Lokalne, powtarzalne skrypty/instrukcje: lint, build, testy, SCA, skan sekretów i SBOM własnego produktu; blokada akceptacji przy krytycznych błędach wg polityki, wyjątki audytowane. Testy integracyjne na prawdziwej instancji PostgreSQL, E2E przeglądarkowe, smoke po deploy. Środowisko produkcyjne oddzielone od dev; infrastruktura deklaratywna, HTTPS, prywatna DB i storage, kontrolowany dostęp operatorski. Sekrety w zewnętrznym secret store. Migracje z planem rollback/forward; nie kasować tabel w automacie bez przeglądu. Azure App Service/Container Apps i zarządzany PostgreSQL są opcjami, wybór po ocenie kosztów.

### Polityka CI/CD i kosztów

Repozytorium GitHub służy do kontroli wersji, PR i pobierania wydań. Jedyny workflow przygotowuje paczki jako szkic wydania (ADR-037, [docs/49 §7](49_SELF_HOSTED.md)). Nie tworzyć innych workflow, własnych runnerów, automatycznych publikacji, deploymentów ani wymaganych checks zależnych od CI/CD. Nie przenosić tego obowiązku do płatnego Azure DevOps lub innej usługi. Lokalny skrypt kontrolny ma być powtarzalny, zwracać kod błędu i dostarczać wyniki do ręcznego review PR. Wymagania bezpieczeństwa oraz DoD pozostają bez zmian.

Kontrakty dla zewnętrznych pipeline'ów są częścią produktu. W laboratorium emitować prawdziwe dane build/SBOM/manifest i zdarzenia deploymentu z lokalnych poleceń i kontrolowanych fixtures. Rzeczywista integracja z już dostępnym pipeline'em klienta/labu tylko po autoryzacji i bez nieuzgodnionych kosztów. Nie tworzyć workflow projektu pod pretekstem testu konektora. Zmiana polityki wymaga decyzji właściciela (ADR-013, ADR-037), oceny kosztów i odrębnych zadań.

## 8. Self-hosted-first i opcjonalny Collector SDK

Referencyjna dystrybucja: jeden wersjonowany Docker Compose (API, frontend, worker, PostgreSQL, OIDC zgodnie z wybraną konfiguracją), trwałe wolumeny, sekrety poza repo, TLS, healthchecks, backup/restore, migracje i aktualizacja z udokumentowanym rollbackiem zgodnym ze schematem. Brak obowiązkowej usługi cloud i telemetrii do Aftory jako dostawcy. Zachować ten sam kod i tenant isolation; SaaS-ready oznacza kontrakty i konfigurację, nie uruchomienie SaaS.

Collector SDK .NET: biblioteka/NuGet osadzona w produkcie producenta, explicit opt-in, outbound push do skonfigurowanej instancji, brak połączenia przychodzącego i zdalnych poleceń. Startup + konfigurowalny heartbeat, scoped credential per źródło, TLS, bounded retry/backoff, bezpieczne logi i limity. Identyfikator instalacji/węzła, build/manifest rzeczywiście aktywnych artefaktów w możliwym zakresie, observed_at, event ID; nie zbierać danych biznesowych, użytkowników ani sekretów. Backend waliduje zakres, czas, pochodzenie i politykę. Niepełna obserwacja pozostaje unknown/unverified. SDK nie zastępuje FR-073 ani niezależnej atestacji. Pakiet `Aftory.Collector` i decyzje: [docs/41](41_COLLECTOR_SDK.md).

Polityka cyklu życia wydań (wsparcie, EOL, kanały, terminy, rewizje) i jej ocena na odczycie: [docs/42](42_RELEASE_LIFECYCLE.md). Worker okresowo przelicza FleetEvaluation i tworzy snapshoty raportów. Ocena floty, przegląd cykliczny i historia: [docs/43](43_FLEET_EVALUATION.md). Dashboard floty, adopcja wydań i zaległości: [docs/44](44_FLEET_DASHBOARD.md). Harmonogramy i migawki raportów floty: [docs/45](45_FLEET_REPORTS.md). Na odczycie ponownie sprawdza ważność, również przy opóźnieniu workera. Harmonogram, integracje i raporty działają lokalnie. FR-025–029/076–079, docs/15.

## 9. Opcjonalna warstwa AI / LLM (ADR-028, plan P0)

[docs/67](67_AI_LLM_INTEGRATION.md) opisuje PSCP-093–098 po PSCP-090–092. Odrębny gateway aplikacyjny i adaptery infrastruktury provider-agnostic, kontekst wyłącznie z autoryzowanych usług odczytu, typowany kontrakt, walidacja wyników, lokalna ograniczona kolejka/job scheduler z niższym priorytetem niż bezpieczeństwo. Nie uzależniać domeny od LLM/SDK ani dodawać obowiązkowej usługi cloud, bazy wektorowej, GPU lub orkiestracji agentowej. Domyślnie Disabled, Local only preferowany (Ollama i lokalne kompatybilne API), External allowed wyłącznie po jawnej zgodzie i z poświadczeniem organizacji (BYOK). Operator allowlist i polityka egress, egzekwowanie autoryzacji per obiekt/tenant/job/wynik, sekrety poza promptem, redakcja i audyt zgodnie z docs/07/67. Nie przesyłać bez zgody danych do zewnętrznych usług, także przy awarii lokalnego modelu. Wyniki AI tylko pomocnicze, powiązane ze źródłami i czasem; niezależny deterministyczny silnik oraz istniejące bramki akceptacji (FR-086–087). Brak nowego obowiązkowego runtime w Compose: lokalny serwer inferencji opcjonalnie w środowisku użytkownika z instrukcją, nie automatycznie instalowany. Kontrakty i zależności techniczne do weryfikacji w oddzielnych PR; to plan, nie deklaracja gotowej integracji.

## 10. Planowane obszary M6 w modularnym monolicie (ADR-047–049, niezaimplementowane)

Trzy moduły w `Domain` i `Infrastructure`, bez nowej usługi, kolejki, bazy, runtime ani obowiązkowego połączenia z internetem. Zależą od siebie w jedną stronę:

```text
rejestry i dowody ──▶ KnownIssues ───────────────┐
        │                  ▲ (warunki)            ▼
        └──▶ Upgrades (środowisko, ścieżki) ──▶ PatchStrategies ──▶ Campaigns
```

- `KnownIssues` podaje oceny do istniejącego `Exposure`. Nie ma drugiego silnika wpływu.
- `Upgrades` czyta politykę z docs/42 i potwierdzone wydania. Przeszukiwanie grafu jest czystą funkcją w `Domain`.
- `PatchStrategies` jest czystą funkcją nad wynikami dwóch poprzednich i szacunkami osoby. Nie używa `PlanSolver`.
- `Campaigns` przyjmuje jeden z dwóch tematów i nie wie, skąd wziął się cel instalacji.

Integracje: rodzaj źródła `environment` i czwarty plik importu (PSCP-182), temat webhooka `known_issues` (PSCP-179), zwykłe odnośniki do Jiry i Azure DevOps bez pobierania. Ścieżki są w OpenAPI. SaaS, on-premise i hybryda różnią się tylko źródłem danych. Specyfikacje: [docs/114](114_KNOWN_ISSUES.md), [docs/115](115_UPGRADE_INTELLIGENCE.md), [docs/116](116_PATCH_STRATEGY.md).
