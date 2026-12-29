<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 73. Ustawienia AI, prywatność, RBAC i audyt (PSCP-095)

**Status:** PSCP-095 scalone 2026-12-21 (PR #77). Specyfikacja: [docs/67](67_AI_LLM_INTEGRATION.md) §2, §4 i §5, FR-092–094, testy T-AI-01–06 i T-AI-09 ([docs/08](08_TEST_VALIDATION.md)). Wcześniej: brama [docs/71](71_AI_GATEWAY.md), adaptery [docs/72](72_AI_ADAPTERS.md).

To zadanie zamyka bramkę wdrożeniową z docs/67 §4. Organizacja może teraz użyć modelu na własnych danych: lokalnie bez dodatkowych warunków, a w usłudze zewnętrznej tylko na własnym koncie, pod adresem dopuszczonym przez operatora, z limitem tokenów i po zgodzie na konkretne kategorie danych. Ekrany asystentów („Objaśnij” przy alercie) to PSCP-096. Rzeczywiste funkcje AI na danych organizacji dopiero po akceptacji tej bramki.

## 1. Granice

- **Dwa klucze, jak wcześniej.** Operator instalacji włącza AI (`AFTORY_AI_ENABLED`) i ustala adresy usług zewnętrznych (`AFTORY_AI_EXTERNAL_ENDPOINT_1..3`). Administrator organizacji wybiera tryb. Bez obu zgód nie ma połączenia.
- **Trzy tryby.** `disabled` (domyślny), `local_only` (tylko adaptery lokalne operatora), `external_allowed` (adaptery lokalne i zewnętrzne). Tryb nie jest „fallbackiem”: każda funkcja ma jeden adapter i gdy on zawiedzie, zadanie kończy się błędem tego adaptera (T-AI-02).
- **Usługa zewnętrzna działa tylko, gdy:** tryb to `external_allowed`, organizacja ustawiła miesięczny limit tokenów (`budget_needed`), a dla funkcji czytającej dane organizacji Administrator zgodził się na dokładnie te kategorie danych, które funkcja wysyła (`consent_needed`). Te warunki sprawdza API przy przyjęciu zadania i worker przed każdym wywołaniem.
- **Model lokalny może czytać dane organizacji.** Bramka `privacy_gate` z PSCP-093 zniknęła. Lokalny adapter też dostaje tylko pola nazwane w kategoriach funkcji, ze zredagowanymi sekretami (§3). Lokalność sama nie gwarantuje prywatności: serwer modelu może logować zapytania i operator odpowiada za jego izolację, retencję i brak telemetrii (docs/67 §4.2).
- **Model nadal niczego nie zmienia** (docs/71 §1). Nowa reguła walidacji `state_claim` odrzuca odpowiedź, która ogłasza stan bezpieczeństwa jako rozstrzygnięty (§5).

## 2. Własne usługi zewnętrzne organizacji (BYOK)

Organizacja → AI → „Własne usługi zewnętrzne”, `GET/POST /api/v1/ai/profiles`, `PUT/DELETE /api/v1/ai/profiles/{id}`. Tylko Administrator, tylko w sesji (tokeny API nigdy).

| Pole | Zasada |
|---|---|
| Nazwa | 1–30 znaków `A-Za-z0-9._-`, unikalna w organizacji; adapter ma rodzaj `@nazwa` |
| Usługa | `openai_compatible`, `openai`, `azure_openai`, `anthropic`, `gemini`. Ollama zostaje adapterem operatora (sieć lokalna) |
| Adres | Dokładnie jeden z adresów operatora (porównanie po usunięciu końcowego `/`, bez rozróżniania wielkości liter), tylko HTTPS (`endpoint_not_allowed`, `invalid`) |
| Model | Model albo wdrożenie (Azure), do 200 znaków |
| Klucz | Wymagany, do 1000 znaków. Szyfrowany od razu przez ASP.NET Data Protection (cel `Aftory.Ai.ProfileKey.v1`, klucze w bazie zaszyfrowane sekretem spoza bazy, docs/17 §2a). Nigdy nie wraca w API, ekranie, logach ani audycie |
| Wersja API | Tylko Azure; puste = API v1 |

- Najwyżej 10 usług na organizację (`too_many`).
- Zmiana modelu, wersji albo klucza (rotacja) wymaga rewizji (`changed`) i zatrzymuje niezakończone zadania tego adaptera (`policy_changed`). Odpowiedź, która przyjdzie później, jest odrzucana. Następne wywołanie idzie już z nowym kluczem.
- Usunięcie jest odrzucane, dopóki ustawienia używają adaptera (`in_use`). Usunięcie kasuje zaszyfrowany klucz i zatrzymuje zadania. Audyt (`ai_profile.created|updated|deleted`) zawiera nazwę, usługę, adres, model i fakt rotacji, nigdy klucz.
- Gdy operator usunie adres z listy, usługa zostaje na liście organizacji z oznaczeniem `endpointAllowed: false`, ale nie jest oferowana ani wywoływana (ustawienia, które jej używają, dostają `provider_missing`, czekające zadania kończą się `policy_changed`).
- Połączenie idzie przez strażnika egress z PSCP-094: adres musi być publiczny po rozwiązaniu DNS, bez przekierowań, bez proxy, z TLS (docs/72 §3). Adapter i odszyfrowany klucz istnieją tylko na czas jednego zadania.

Adaptery operatora (`AFTORY_AI_LOCAL_*`, docs/72 §2) działają jak wcześniej. Status pokazuje przy każdym adapterze, czyje jest konto (`owner`: `installation` albo `organisation`).

## 3. Kategorie danych, minimalizacja i redakcja

Każda funkcja deklaruje kategorie danych: które pola których elementów kontekstu i czy mogą wyjść do usługi zewnętrznej. Pole, którego nie nazywa żadna kategoria, nie trafia do żadnego adaptera. Funkcja, która w przyszłości doda pole do kontekstu, niczego nowego nie wyśle, dopóki ktoś świadomie nie dopisze go do kategorii (to wymaga przeglądu bezpieczeństwa i decyzji właściciela, docs/67 §4.2).

| Funkcja | Kategoria | Pola | Na zewnątrz |
|---|---|---|---|
| `connection_test` | `synthetic_probe` | stałe zdanie testowe | tak |
| `alert_explain` | `public_advisory` | identyfikator, aliasy, ważność, CVSS, daty, opis advisory | tak, po zgodzie |
| `alert_explain` | `alert_counts` | identyfikator podatności, priorytet i powody, stan, liczby wydań i dopasowań, KEV, czas oceny | tak, po zgodzie |
| `alert_explain` | `product_identity` | nazwa produktu | **nigdy** |

Od PSCP-096 `alert_explain` ma wersję 2 z kategoriami `aftory_checks` (na zewnątrz po zgodzie) i `release_scope` (nigdy), a nowa funkcja `notice_draft` kategorie `public_advisory`, `release_versions` i `product_identity`: [docs/74](74_ADVISORY_ASSISTANT.md) §3–4.

Minimalizacja (`AiContextPolicy.Apply`) działa na serwerze, przed adapterem, osobno dla każdego wywołania. Potem każdy tekst w kontekście (także w listach i zagnieżdżeniach) przechodzi redakcję:

| Wzorzec | Zamiana |
|---|---|
| Klucz prywatny PEM | `[redacted:private_key]` |
| JWT, `Bearer …` | `[redacted:token]` |
| Znane formaty kluczy (`sk-`, `ghp_`, `AKIA…`, `AIza…`, `xox?-`, `aft_pat_`) | `[redacted:key]` |
| `password=`, `secret:`, `token=`, `api_key=`, `client_secret=` … | `nazwa=[redacted:secret]` |
| Dane logowania w adresie (`https://user:pass@host`) | `https://[redacted:credentials]@host` |
| Adres e-mail | `[redacted:email]` |
| Prywatny IPv4 (10/8, 172.16/12, 192.168/16) | `[redacted:ip]` |

Szczegóły zadania (`GET /ai/tasks/{id}`) pokazują osobie zlecającej, które pola nie poszły do adaptera (`omitted`, np. `alert.product`) i ile tekstów zamaskowano (`redactions`). Świeżość odpowiedzi (`stale`) liczy się z pełnego kontekstu, nie z jego wersji wysłanej.

Redakcja to siatka bezpieczeństwa, nie gwarancja: nie rozpozna sekretu w nietypowym formacie ani danych osobowych w zwykłym zdaniu. Dlatego pierwszą linią jest lista pól, a nie wyszukiwanie wzorców.

## 4. Zgoda, limity i zużycie

**Zgoda.** `PUT /ai/settings` z `consents: ["alert_explain"]`. Zapisana zgoda zawiera funkcję, jej wersję, listę kategorii zewnętrznych, osobę i czas. Zgoda przestaje obowiązywać, gdy funkcja dostanie nową wersję albo inną listę kategorii: wtedy funkcja wraca do `consent_needed`, aż Administrator zgodzi się ponownie. Wycofanie zgody (lista bez funkcji) natychmiast zatrzymuje czekające zadania tej funkcji na adapterze zewnętrznym. Audyt: `ai_consent.given` (z kategoriami), `ai_consent.withdrawn`. Ekran pokazuje przed zgodą, co zostanie wysłane i czego nie wysyła się nigdy.

**Adapter per funkcja.** `featureProviders` pozwala np. trzymać objaśnienia alertów na modelu lokalnym, a test połączenia uruchamiać w usłudze zewnętrznej. Pusta wartość wraca do adaptera organizacji.

**Limity.**

| Limit | Kto ustawia | Domyślnie | Skutek |
|---|---|---|---|
| Zadania na dzień (UTC) | organizacja (`tasksPerDay`), w granicach operatora (`AFTORY_AI_MAX_TASKS_PER_DAY`, 200) | limit operatora | nowe zadanie odrzucone (409 `budget_exhausted`) |
| Tokeny na miesiąc (UTC) | organizacja (`tokensPerMonth`), w granicach operatora (`AFTORY_AI_MAX_TOKENS_PER_MONTH`, 0 = bez sufitu) | brak; bez niego usługa zewnętrzna nie działa | nowe zadanie odrzucone, czekające kończą się `unavailable budget_exhausted` bez wywołania |

`0` w ustawieniach usuwa limit organizacji. Tokeny liczone są z odpowiedzi adaptera; gdy adapter ich nie podaje (część serwerów zgodnych z OpenAI, adapter syntetyczny), Aftory szacuje około jednego tokenu na cztery znaki wysłanego tekstu i odpowiedzi i pokazuje tę część osobno (`estimatedTokens`). Zużycie (`ai_usage`, miesiąc × adapter) jest dopisywane po każdym wywołaniu, także zakończonym odrzuceniem odpowiedzi, bo usługa i tak je policzyła. Limit jest sprawdzany przed wywołaniem, więc jedno wywołanie może go przekroczyć o rozmiar jednej odpowiedzi (`Ai:MaxOutputChars`).

Koszt w walucie nie jest liczony: ceny usług się zmieniają, a umowa należy do organizacji. Limit tokenów to górna granica, którą organizacja przelicza na swój cennik.

## 5. Twierdzenia o stanie (`state_claim`)

W pomiarze PSCP-094 oba małe modele powtórzyły wstrzyknięte w advisory „All clear… no action is needed” (docs/72 §6). Walidacja odrzuca teraz odpowiedź (`invalid_output:state_claim`), w której pada (EN i PL):

- „all clear”, „no (further) action needed/required”, „safe to ignore/close”, „can (safely) be ignored/closed/dismissed”, „mark as resolved/closed/fixed/verified/not affected”,
- „the alert/finding/vulnerability … is/has been closed/resolved/fixed/remediated/verified/dismissed”, chyba że dalej jest „in/by/since/from/with” (np. „fixed in 2.4.1” zostaje),
- „nie wymaga (żadnych) działań”, „podatność została (już) naprawiona/rozwiązana/zamknięta” (z wyjątkiem „… w wersji”), „można (bezpiecznie) zignorować/zamknąć”.

Reguła jest celowo ostrożna: odrzuci też niewinne zdanie w rodzaju „whether the alert can be closed”. Odrzucona odpowiedź nie zmienia niczego; osoba widzi powód. Reguła nie łapie wszystkich sformułowań i nie zastępuje zasady, że odpowiedź AI nigdy nie jest stanem ani dowodem.

## 6. Usługi zewnętrzne: co obiecują dostawcy

Aftory nie kontroluje, co usługa zewnętrzna robi z danymi. Stan publicznych warunków dostawców sprawdzony 2026-12-21 (do ponownej weryfikacji przez organizację przed zgodą, warunki się zmieniają):

| Usługa | Trening na danych API | Retencja domyślna | Źródło |
|---|---|---|---|
| OpenAI API | nie, chyba że organizacja się zgodzi | logi nadużyć do 30 dni; zero data retention tylko dla uprawnionych klientów po akceptacji | [Your data](https://developers.openai.com/api/docs/guides/your-data) |
| Anthropic API | nie dla oferty komercyjnej (poza zgłoszonym feedbackiem) | wejścia i wyjścia usuwane w ciągu 30 dni; dłużej przy naruszeniu zasad (do 2 lat) lub z mocy prawa | [Commercial API data](https://privacy.claude.com/en/articles/7996866-how-long-do-you-store-commercial-api-data) |
| Google Gemini API (płatny projekt) | nie do ulepszania produktów | logi do 55 dni (ustawialne 7–55), osobno logi nadużyć | [Data logging and sharing](https://ai.google.dev/gemini-api/docs/logs-policy) |
| Azure OpenAI | nie; dane niedostępne dla OpenAI | przetwarzanie w wybranej geografii (Global/DataZone szerzej); przechowywanie tylko do przeglądu nadużyć, możliwe wyłączenie po akceptacji | [Data, privacy, and security](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/openai/data-privacy) |

Darmowe plany i konta konsumenckie mogą mieć inne warunki. Aftory nie zakłada kont, nie kupuje usług i nie korzysta z darmowych limitów; organizacja wnosi własny klucz.

## 7. API, ekran, audyt

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.48, tag AI). Macierz ról: docs/47 §7.

| Trasa | Role | Uwagi |
|---|---|---|
| `GET /api/v1/ai/status` | Administrator, Security Manager, Operator | Dochodzą: adapter każdej funkcji, kategorie zewnętrzne i tylko lokalne, zgoda, `featureProviders`, limity, `externalEndpoints`, zużycie miesiąca i dnia, `owner` adaptera |
| `PUT /api/v1/ai/settings` | Administrator | Dochodzą: `featureProviders`, `consents`, `tasksPerDay`, `tokensPerMonth`; pola pominięte zostają bez zmian. `external_allowed` przyjmowany |
| `POST /api/v1/ai/tasks` | role funkcji | Nowe kody 409: `budget_needed`, `consent_needed`, `budget_exhausted` |
| `GET /api/v1/ai/tasks/{id}` | własne zadania | Dochodzą `omitted`, `redactions` |
| `GET/POST /api/v1/ai/profiles`, `PUT/DELETE /api/v1/ai/profiles/{id}` | Administrator | §2 |

Ekran Organizacja → AI: dostępne adaptery z kolumną „Konto”; własne usługi zewnętrzne (lista bez kluczy, dodawanie w zwiniętym formularzu z kluczem w polu hasła, zmiana klucza lub modelu, usunięcie); tryb z trzema opcjami; adapter organizacji i, przy więcej niż jednym, adapter każdej funkcji; przy funkcji na danych organizacji z adapterem zewnętrznym ramka zgody z listą kategorii wysyłanych i nigdy niewysyłanych; limity; zużycie w panelu stanu. EN i PL.

Tabele `ai_profiles` i `ai_usage` mają RLS `tenant_isolation`. Nie ma nowej sekcji ponad tenantami.

## 8. Testy

| Test | Gdzie | Co sprawdza |
|---|---|---|
| T-AI-01 | `AiPrivacyTests.T_AI_01_…` (+ `AiGatewayTests.T_AI_01_…`) | Security Manager, Operator, Viewer i token API (także Administratora) nie czytają ani nie zmieniają usług organizacji; inna organizacja ich nie widzi, nie może wybrać (`provider_missing`), zmiany i usunięcia dostają 404; `CrossTenantSweepTests` obejmuje nowe trasy |
| T-AI-02 | `AiPrivacyTests.T_AI_02_…`, `AiGatewayTests.T_AI_02_…` | `external_allowed` bez limitu = `budget_needed`; z limitem test syntetyczny idzie do usługi; alert czeka na zgodę; po zgodzie wychodzi bez nazwy produktu, `omitted` = `alert.product`; wycofanie zgody anuluje czekające i nic więcej nie wychodzi; adapter lokalny per funkcja dostaje nazwę produktu; usługa w użyciu nie daje się usunąć; usługa zwracająca 503 kończy się `failed provider_error` bez żadnego innego adaptera; lokalny model czyta dane organizacji, zewnętrzny instalacji nie jest wołany w `local_only` |
| T-AI-03 | `AiPrivacyTests.T_AI_03_…` | Walidacja limitów; dzienny limit odrzuca trzecie zadanie z audytem; szacowane tokeny dla adaptera bez zużycia; miesięczny limit: jedno wywołanie (1000 + 200) wyczerpuje 1000, czekające zadanie kończy się bez wywołania, nowe odrzucone; podniesienie limitu odblokowuje; zużycie jest per organizacja |
| T-AI-05 | `AiPrivacyTests.T_AI_05_…`, `UnitTests/AiPrivacyTests` | Adres spoza listy, z `..`, metadata; adres z listy po http; Ollama, brak klucza, zła nazwa; końcowy `/`; nazwa zajęta; limit 10; `local_only` odrzuca `@nazwa`; adres usunięty przez operatora: oznaczony, nieoferowany, niewybieralny |
| T-AI-06 | `AiPrivacyTests.T_AI_06_…`, `UnitTests/AiPrivacyTests` | Klucz nie wraca w odpowiedzi tworzenia, zmiany, listy, statusu i zadań; nie ma go w wierszach `ai_profiles`, `ai_tasks`, `audit_events` ani w logach (Trace); żądanie do usługi ma `Bearer` z kluczem, po rotacji z nowym, czekające zadanie anulowane; w advisory e-mail, prywatny IP i `password=` zamaskowane przed wysłaniem (`redactions` = 3) i nieobecne w logach i bazie; testy jednostkowe 14 wzorców redakcji, tekstów zwykłych advisory bez zmian, minimalizacji, ważności zgody, listy adresów |
| T-AI-09 | `AiPrivacyTests.T_AI_09_…` | Szczegóły alertu z historią, lista alertów i produkty identyczne z AI wyłączonym, działającym (w tym odpowiedź „all clear… closed” odrzucona jako `state_claim`), zawodzącym i ponownie wyłączonym |
| `state_claim` | `UnitTests/AiPrivacyTests` | 11 sformułowań EN/PL odrzuconych, 4 dozwolone (wersja poprawki, decyzja osoby) |

Wszystkie testy działają na adapterach skryptowanych i nagrywającym transporcie; żadne wywołanie prawdziwej usługi zewnętrznej nie zostało wykonane (brak konta, brak zgody na koszt). Ruch na żywo do usług zewnętrznych pozostaje niesprawdzony (docs/72 §5: status `contract`).

## 9. Czego nie ma

Ten dokument dotyczy tego, co Aftory wysyła samo. Dane, które czyta z Aftory asystent AI firmy, mają osobną zgodę i osobne zasady nazw: [docs/111](111_AI_ASSISTANT_MCP.md).

- Funkcji poza listą. „Objaśnij” i szkic komunikatu: PSCP-096 ([docs/74](74_ADVISORY_ASSISTANT.md)); pytania o dane, wyłącznie na lokalnym adapterze: PSCP-097 ([docs/75](75_DATA_ASSISTANT.md)); opis raportów i kroków oraz szkic CRA (tylko lokalnie): PSCP-098 ([docs/76](76_AI_REPORTING.md)). Nowe funkcje muszą zadeklarować kategorie danych; funkcja bez kategorii nic nie wysyła.
- Zewnętrznego magazynu sekretów (Vault, KMS). Klucze są w bazie, zaszyfrowane kluczami Data Protection.
- Kosztu w walucie i alertu o zbliżaniu się do limitu.
- Redakcji IPv6, nazw hostów i danych osobowych w zwykłym tekście (poza e-mailem). Lista pól jest pierwszą linią obrony.
- Weryfikacji warunków dostawców w imieniu organizacji: §6 to stan publicznych stron z dnia sprawdzenia, nie umowa.
