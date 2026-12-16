<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 61. Adapter Jira i kontrakt GitHub Actions (PSCP-063)

[← Podpisane raporty offline](60_SIGNED_OFFLINE_REPORTS.md) · [Synchronizacja CRM i odkrywanie wydań →](62_INSTALLED_BASE_SYNC_RELEASE_DISCOVERY.md) · [Kampanie](31_CAMPAIGNS.md) · [Dependency-Track](37_DEPENDENCY_TRACK.md) · [Kontrakt CI/CD](38_CICD_CONTRACT.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-063, PR #64 (merge fca18e1, 2026-12-16). Spełnia:

- **FR-066 (SHOULD):** synchronizacja ticketów w Jira z idempotentnym powiązaniem i statusem. Zamknięty ticket w Jira nie zamyka ustalenia, zadania ani kampanii.
- **FR-075 (SHOULD), część GitHub Actions:** opis, jak istniejący workflow klienta wysyła do Aftory te same trzy wejścia co Azure DevOps (docs/38), tym samym narzędziem `aftory-emit` i tym samym kontraktem. Repozytorium nie zawiera żadnego pliku workflow (ADR-013). Wykonywalny przykład (plik `.yml` do skopiowania) powstanie dopiero po odrębnej zgodzie właściciela.

## 1. Jira: co robi adapter

Organizacja łączy jedną witrynę Jira i jeden projekt. Przy każdym zadaniu kampanii (docs/31) osoba pracująca nad kampanią może:

- **utworzyć zgłoszenie** w tym projekcie: tytuł `{id podatności}: {tytuł zadania}`, etykiety `aftory` i `aftory-task-{id zadania}`, opis z podatnością, produktem, identyfikatorem instalacji (nie nazwą klienta), terminem i odnośnikiem do kampanii, z dopiskiem, że zamknięcie zgłoszenia niczego w Aftory nie zamyka;
- **powiązać istniejące zgłoszenie** po kluczu (`SEC-42`), z dowolnego projektu, który konto widzi;
- **odłączyć zgłoszenie**, podając powód. Wiersz powiązania zostaje z datą, osobą i powodem.

Aftory odczytuje potem status każdego powiązanego zgłoszenia (nazwa, kategoria `to_do`/`in_progress`/`done`, rozwiązanie, czas zmiany w Jira) i pokazuje go przy zadaniu. Gdy Jira podaje `done`, a zadanie jest nadal otwarte, widać flagę `jiraDoneTaskOpen` z wyjaśnieniem, że zadanie zamyka człowiek z wynikiem w Aftory, a stan instalacji zmieniają tylko dowody. Odczyt nigdy nie zmienia zadania, kampanii, ustalenia ani stanu bezpieczeństwa (AGENTS.md: status ticketu nie jest dowodem).

## 2. Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Kierunek | Aftory → Jira tylko przy tworzeniu zgłoszenia na prośbę osoby. Jira → Aftory tylko odczyt statusu do wyświetlenia | FR-066: zamknięty ticket nie zamyka ustalenia. Brak automatycznego tworzenia zgłoszeń dla każdego zadania: zespół decyduje, co trafia do Jira |
| Idempotencja | Jedno aktywne powiązanie na zadanie i jedno na zgłoszenie (indeksy unikalne). Przed utworzeniem Aftory szuka w projekcie zgłoszenia z etykietą `aftory-task-{id}`; jeśli istnieje, wiąże je zamiast tworzyć drugie | Powtórzone kliknięcie, przerwane połączenie po utworzeniu albo odłączenie i ponowne utworzenie nie mnożą zgłoszeń |
| Identyfikacja zgłoszenia | Odczyt po `id` zgłoszenia, nie po kluczu; klucz jest aktualizowany, gdy zgłoszenie przeniesiono do innego projektu | Klucz zmienia się przy przeniesieniu, `id` nie |
| Wersje Jira | REST API v2: Jira Cloud (e-mail + token API, Basic) i Jira Data Center/Server 8.14+ (osobisty token dostępu, Bearer). Wyszukiwanie: Cloud `/rest/api/2/search/jql`, Data Center `/rest/api/2/search` | v2 działa w obu i przyjmuje opis jako zwykły tekst (v3 wymaga ADF). Stare `/search` w Cloud jest wycofywane |
| Kategoria statusu | Z `statusCategory.key` (`new`, `indeterminate`, `done`), nie z nazwy statusu | Nazwy statusów są konfigurowalne i lokalizowane, klucze kategorii są stałe |
| Lista dozwolonych adresów (SSRF) | Adres witryny musi być dokładnie równy (po normalizacji `scheme://host:port/ścieżka`) jednemu z `Jira:AllowedBaseUrls` w konfiguracji instalacji. Pusta lista = funkcja wyłączona. Bez przekierowań, limit odpowiedzi 5 MiB, czas 30 s | Ten sam model co Dependency-Track (docs/37): adres ustala operator instalacji, nie organizacja |
| Sprawdzenie przed zapisem | Połączenie zapisuje się dopiero, gdy Jira przyjmie token (`myself`), pokaże projekt i typ zgłoszenia (domyślnie `Task`, nie może być podzadaniem). Zły typ: 400 z listą typów projektu. Odmowa Jira: 502 z kodem (`unauthorized`, `forbidden`, `not_found`, `unreachable`…) | Administrator widzi błąd od razu, a nie przy pierwszym zadaniu |
| Token | Szyfrowany Data Protection (`Aftory.Jira.Token.v1`), nigdy nie wraca w API; widoczne 4 ostatnie znaki | Jak klucz Dependency-Track i sekrety webhooków |
| Odczyt statusów | Zadanie `jira.sync` dla połączenia co 15–1440 min (domyślnie 30) i przycisk „Odczytaj statusy teraz”. Najdawniej czytane najpierw, najwyżej 500 zgłoszeń na przebieg. Błąd jednego zgłoszenia (`not_found`, `forbidden`, `rejected`) zapisuje się przy powiązaniu; błąd połączenia (`unauthorized`, `timeout`, `server_error`, `rate_limited`…) przerywa przebieg bez zmiany powiązań i planuje ponowienie z narastającym odstępem | Usunięte zgłoszenie nie blokuje pozostałych; odwołany token nie „czyści” statusów |
| Historia | `jira_issue_observations`: wiersz przy pierwszym odczycie i przy każdej zmianie statusu, rozwiązania albo błędu. Tylko dopisywanie (wyzwalacz), bez kasowania powiązań | Widać, kiedy Jira zmieniła status, bez zapisu każdego odczytu |
| Role | Połączenie: zapis Administrator; odczyt i „odczytaj teraz” Administrator, Security Manager, Operator. Tworzenie, wiązanie, odłączanie: Administrator, Security Manager, Operator (ci sami, którzy prowadzą zadania). Lista powiązań kampanii i historia: wszystkie role, także Viewer | Viewer widzi wszystko, co dotyczy kampanii (decyzja z 2026-12-09), ale niczego nie wysyła do Jira |
| Pauza | Wstrzymane połączenie nie wysyła żadnego zapytania i nie pozwala tworzyć ani wiązać zgłoszeń (409). Powiązania i ostatnie statusy zostają | |
| Audyt | `jira.connected`, `jira.connect_failed`, `jira.updated`, `jira.issue_created`, `jira.issue_create_failed`, `jira.issue_linked`, `jira.issue_unlinked`, `jira.synced`, `jira.sync_failed` | |

## 3. API

| Trasa | Kto | Co robi |
|---|---|---|
| `GET /api/v1/integrations/jira` | Admin, SM, Operator | Połączenie (bez tokenu) i dozwolone adresy |
| `PUT /api/v1/integrations/jira` | Admin | Sprawdza i zapisuje połączenie (`baseUrl`, `deployment` `cloud`/`data_center`, `accountEmail` tylko dla Cloud, `token`, `projectKey`, `issueType`, `syncIntervalMinutes`) |
| `PATCH /api/v1/integrations/jira` | Admin | `enabled`, `syncIntervalMinutes` |
| `POST /api/v1/integrations/jira/sync` | Admin, SM, Operator | 202, odczyt w kolejce; kliknięcia przed startem przebiegu dają jeden przebieg |
| `GET /api/v1/campaigns/{campaignId}/jira-links` | wszystkie role | Powiązania kampanii ze statusem zadania i flagą `jiraDoneTaskOpen` |
| `POST /api/v1/campaign-tasks/{taskId}/jira-issue` | Admin, SM, Operator | Tworzy (albo odnajduje po etykiecie) i wiąże zgłoszenie; 409, gdy zadanie ma już powiązanie |
| `POST /api/v1/campaign-tasks/{taskId}/jira-link` | Admin, SM, Operator | Wiąże istniejące zgłoszenie `{issueKey}`; 409, gdy zgłoszenie śledzi już inne zadanie |
| `POST /api/v1/jira-links/{linkId}/unlink` | Admin, SM, Operator | Odłącza z powodem (1–500 znaków) |
| `GET /api/v1/jira-links/{linkId}/history` | wszystkie role | Powiązanie i do 200 ostatnich obserwacji |

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (`1.0.0-draft.41`).

## 4. Konfiguracja instalacji

```
# appsettings / zmienne środowiskowe API i workera
Jira__AllowedBaseUrls__0=https://vendor.atlassian.net
Jira__AllowedBaseUrls__1=https://jira.vendor.internal:8443/jira
# opcjonalnie: Jira__TimeoutSeconds (30), Jira__MaxResponseBytes (5 MiB), Jira__SchedulerMinutes (5), Jira__MaxIssuesPerSync (500)
```

Konto w Jira: najlepiej osobne konto techniczne z prawem tworzenia i przeglądania zgłoszeń tylko w projekcie bezpieczeństwa. Aftory nie potrzebuje praw administratora Jira, nie zmienia statusów i nie komentuje.

## 5. GitHub Actions: kontrakt dla workflow klienta

Workflow klienta wywołuje `aftory-emit` w tych samych miejscach, co pipeline Azure DevOps (docs/38). Kontrakt API, źródło dowodów, poświadczenie i semantyka są identyczne; różnią się tylko zmienne platformy.

| Wejście | Polecenie | Wartości z GitHub Actions |
|---|---|---|
| Manifest po publikacji | `aftory-emit manifest --release <id> --version <label> --publish-dir <katalog>` | `<id>` np. `${{ github.event.repository.name }}-${{ github.run_number }}` albo tag wydania; zawsze ten sam identyfikator, który trafi na węzły |
| Rejestracja buildu | `aftory-emit release --product <externalId> --manifest <plik>` | |
| SBOM | `aftory-emit sbom --product <externalId> --release <id> --file <sbom>` | |
| Zdarzenie wdrożenia, dla każdego węzła | `aftory-emit deployment --installation <id> --node <id> --release <id> --run <runId> --attempt <n> --result <status> --system github-actions` | `--run ${{ github.run_id }}`, `--attempt ${{ github.run_attempt }}`, `--result ${{ job.status }}` (emitter przyjmuje `success`, `failure`, `cancelled`); krok z `if: always()`, żeby nieudane wdrożenie też zostało zapisane |

Zasady:

- **Poświadczenie** źródła z rodzajem `pipeline` (PSCP-020) jako sekret repozytorium lub środowiska GitHub, przekazany krokowi tylko przez `env: AFTORY_TOKEN`. Nigdy w argumentach polecenia ani w `run:` z interpolacją sekretu. `AFTORY_URL` musi być https.
- **Identyfikator zdarzenia** `github-actions-{run_id}-{run_attempt}-deployment-{node}`: ponowienie kroku w tym samym podejściu to to samo zdarzenie, „Re-run jobs” to nowe podejście i nowe zdarzenie.
- **Instalacja narzędzia:** `dotnet pack src/Emitter -o out` i `dotnet tool install --tool-path .tools --add-source out Aftory.Emitter`, jak w docs/38. Pakiet nie jest publikowany w NuGet.
- **Kody wyjścia** jak w docs/38 (0, 1 odmowa, 2 użycie, 3 Aftory niedostępne), więc krok może odróżnić błąd danych od awarii.
- **Wdrożenie to nie runtime.** Zdarzenie z workflow unieważnia wcześniejszy pomiar runtime (`change_after_observation`), ale niczego nie potwierdza.

Czego tu nie ma i dlaczego: pliku `.github/workflows/*.yml` w repozytorium (ADR-013, AGENTS.md) ani gotowego pliku workflow do skopiowania. Wykonywalny przykład wymaga odrębnej zgody właściciela, bo trzeba go uruchomić w prawdziwym GitHub Actions, żeby nie był przykładem nieprzetestowanym.

## 6. Testy

- **Jednostkowe** `JiraClientTests` (27): czasy Jira z offsetem `+0100`/`+0000`/`Z`, kategorie statusu po kluczu, walidacja klucza zgłoszenia przed użyciem w URL, flaga `jiraDoneTaskOpen` tylko dla otwartego zadania, odnośnik bez domyślnego portu. `EmitterTests`: `job.status` GitHub (`success`, `failure`, `cancelled`) i `Agent.JobStatus` Azure DevOps mapują się na kontrakt, `skipped` jest odrzucane.
- **Integracyjne** `JiraTests` (4) przeciw `FakeJira` (nagrane kształty odpowiedzi REST v2, Cloud i Data Center): adres spoza listy bez żadnego zapytania, Cloud bez e-maila, podzadanie jako typ, zły token i token Data Center jako Cloud = 502 `unauthorized`, token nigdy nie wraca; utworzenie zgłoszenia (tytuł, etykiety, opis bez nazwy klienta), drugie kliknięcie 409, odłączenie wymaga powodu, ponowne utworzenie znajduje to samo zgłoszenie (`Created` = 1); Jira „Done” + odczyt = `done` i `jiraDoneTaskOpen`, zadanie i kampania dalej otwarte, historia bez duplikatów; powiązanie po kluczu, zgłoszenie dla dwóch zadań 409, usunięte zgłoszenie `not_found` przy jednym powiązaniu przy odczycie pozostałych, odwołany token przerywa przebieg bez zmiany statusów, pauza; harmonogram czyta tylko połączenia, na które przyszła pora; wyzwalacze odrzucają zmianę historii i kasowanie powiązań. `CrossTenantSweepTests` (trasy innej organizacji = 404, token Jira nie trafia do logów ani wierszy), macierz tras i inwentarz wyzwalaczy w docs/47.
- **UI:** `Jira.test.tsx` (9): połączenie Cloud i Data Center, błąd po polsku i angielsku, brak dozwolonych adresów, Security Manager tylko czyta i odczytuje statusy, zgłoszenie „Done” przy otwartym zadaniu z wyjaśnieniem, tworzenie i wiązanie, odłączenie z powodem, brak akcji bez połączenia.

## 7. Ograniczenia i poza zakresem

- **Nie testowano z prawdziwą Jira.** Nie ma dostępnej instancji ani licencji. Kształty żądań i odpowiedzi są zgodne ze specyfikacją OpenAPI Jira Cloud publikowaną przez Atlassian (ścieżki `/rest/api/2`), a `FakeJira` odtwarza te kształty. Pierwsze połączenie z prawdziwą witryną warto zrobić na projekcie testowym.
- Workflow GitHub Actions nie był uruchamiany (brak zgody i brak potrzeby: ten sam emitter i kontrakt są przetestowane w docs/38).
- Poza zakresem: inne systemy ITSM/CRM (ServiceNow i podobne; ten sam model powiązania można dodać jako osobny adapter), webhooki z Jira (odczyt jest okresowy, więc Aftory nie wystawia publicznego punktu dla Jira), komentarze i synchronizacja pól, wiele projektów lub witryn na organizację, OAuth 2.0 (3LO).
