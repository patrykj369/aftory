<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 71. AI Gateway (PSCP-093)

**Status:** zaimplementowane w PR PSCP-093, do akceptacji. Specyfikacja kierunkowa: [docs/67](67_AI_LLM_INTEGRATION.md) §3–5, FR-088–089, testy T-AI-01–04 ([docs/08](08_TEST_VALIDATION.md)).

Brama to jedyna droga, którą Aftory rozmawia z modelem językowym. W tym zadaniu nie ma żadnego adaptera prawdziwego modelu: jest kontrakt, kolejka, kontrola dostępu, walidacja odpowiedzi i adapter syntetyczny, który odpowiada według stałych reguł. Adaptery Ollama i OpenAI-compatible to PSCP-094, ustawienia prywatności i dostawcy zewnętrzni to PSCP-095, ekrany asystentów to PSCP-096–098.

## 1. Granice

- **Domyślnie wyłączone, na dwóch poziomach.** Operator instalacji włącza AI (`AFTORY_AI_ENABLED`, domyślnie `false`). Dopiero wtedy administrator organizacji może wybrać tryb „tylko lokalnie”, adapter i funkcje. Organizacja bez zapisanych ustawień ma AI wyłączone.
- **Bez AI nic się nie zmienia.** Monitoring, dowody, planer, alerty, raporty i wysyłka komunikatów nie wołają bramy. Zadania AI mają własną tabelę, własną kolejkę i własną pętlę w workerze (`AiWorker`); nie używają kolejki `jobs`, więc wolny lub zawieszony model nie opóźnia zadań bezpieczeństwa (test T-AI-03).
- **Model niczego nie zmienia.** Brama ma tylko ścieżkę odczytu danych domeny. Wynik zadania to tekst pomocniczy zapisany przy zadaniu; nie zmienia statusu, oceny, alertu, dowodu ani odbiorców. Nie ma narzędzi, SQL, HTTP ani kodu wykonywanego na polecenie modelu.
- **Dostawcy zewnętrzni tylko po zgodzie.** Od PSCP-095 tryb `external_allowed` jest przyjmowany; usługa zewnętrzna działa wyłącznie z limitem tokenów i, dla danych organizacji, po zgodzie Administratora na kategorie danych ([docs/73](73_AI_PRIVACY.md)). Tryb `local_only` przyjmuje wyłącznie adapter oznaczony jako lokalny.
- **Dane organizacji** szły w PSCP-093 tylko do adaptera syntetycznego (bramka `privacy_gate`). PSCP-095 zastąpił tę bramkę minimalizacją pól, redakcją i zgodą (docs/73 §3–4).

## 2. Ustawienia

| Poziom | Gdzie | Co |
|---|---|---|
| Instalacja (operator) | `Ai:*` w konfiguracji, w paczce `AFTORY_AI_*` | Główny wyłącznik, adapter syntetyczny (laby, testy), limity: czas wywołania (60 s), równoległość na proces (2) i na organizację (1), kolejka na organizację (20), próby (3), retencja (30 dni), rozmiar kontekstu i odpowiedzi, próg i czas obwodu (5 kolejnych awarii, 5 min) |
| Organizacja (Administrator) | Organizacja → AI, `PUT /api/v1/ai/settings` | Tryb `disabled` / `local_only` / `external_allowed`, adapter (także per funkcja), lista funkcji, zgody, limity (docs/73). Rewizja chroni przed nadpisaniem (409 `changed`). Każda zmiana w audycie (`ai_settings.changed`) |

Wyłączenie AI, odebranie funkcji albo zmiana adaptera natychmiast anuluje niezakończone zadania organizacji (powód `policy_changed`). Odpowiedź, która przyjdzie potem, jest odrzucana: worker zapisuje wynik tylko warunkowo, gdy zadanie nadal jest „running” i ma jego dzierżawę. Odpowiedź zapisana wcześniej nie jest pokazywana, jeśli polityka już nie dopuszcza funkcji (`withheld: policy_changed`).

## 3. Kontrakt zadania

Zadanie ma typ i wersję (`feature`, `featureVersion`), referencje w ustalonym kształcie, język odpowiedzi i stan: `queued`, `running`, `completed`, `unavailable`, `failed`, `cancelled`, z powodem. Każda funkcja określa:

- role, które mogą zlecić (Viewer nigdy; tokeny API nigdy, wszystkie trasy mają `SessionRequiredMetadata`),
- klasę danych (`synthetic` albo `organisation`),
- stałe instrukcje, oddzielone od danych,
- jak zbudować kontekst z rekordów organizacji, zawsze w zakresie jej tenanta i przy każdym uruchomieniu od nowa,
- jedyny dozwolony kształt odpowiedzi.

| Funkcja | Wersja | Role | Dane | Odpowiedź |
|---|---|---|---|---|
| `connection_test` | 1 | Administrator | syntetyczne | `{text ≤ 200}` |
| `alert_explain` | 1 | Administrator, Security Manager, Operator | organizacji: advisory (publiczne pola, skrócone streszczenie, adres https) i liczniki alertu | `{summary ≤ 1200, points[≤ 8]{text ≤ 500, sources[1..5]}, unknowns[≤ 8], limitations[≤ 8]}` |

Kontekst to lista elementów `{id, kind, content, url}`. Odpowiedź cytuje elementy po `id`. Skrócone pola są wymienione w `truncated`, a `dataAsOf` podaje czas danych. Skrót SHA-256 kontekstu zapisany przy wyniku pozwala oznaczyć odpowiedź jako nieaktualną (`stale`), gdy dane się zmienią.

## 4. Walidacja odpowiedzi

Odpowiedź modelu jest niezaufana. Odrzucana jest w całości, bez ponawiania, gdy:

| Kod | Kiedy |
|---|---|
| `not_json`, `too_long` | Nie jest jednym obiektem JSON albo przekracza `Ai:MaxOutputChars` |
| `unexpected_field` | Ma pole spoza kształtu funkcji, np. `action` albo `verdict` |
| `wrong_type`, `wrong_length`, `wrong_list` | Typy, długości i liczby elementów spoza kontraktu |
| `active_content` | Znaczniki HTML, schematy `javascript:` / `data:` / `vbscript:` / `file:`, obrazki Markdown |
| `unknown_link` | Adres, którego nie ma w kontekście (porównanie dokładne) |
| `missing_source`, `unknown_source` | Punkt bez źródła albo ze źródłem spoza kontekstu |

Stan zadania to wtedy `failed` z powodem `invalid_output:<kod>`. Ekrany i tak pokazują odpowiedź jako zwykły tekst. Walidacja źródeł nie gwarantuje prawdziwości całej narracji (docs/67 §3).

## 5. Kolejka, awarie i obwód

- **Przejęcie zadania:** `UPDATE … RETURNING` z `FOR UPDATE SKIP LOCKED`, z warunkiem, że organizacja ma mniej niż `MaxConcurrentPerTenant` zadań w toku. Dzierżawa trwa tyle, co czas wywołania plus 60 s. Zadanie porzucone po ostatniej próbie kończy się jako `failed timeout`.
- **Przed wywołaniem adaptera worker sprawdza wszystko od nowa:** wyłącznik instalacji, ustawienia organizacji, adapter i funkcję, aktywne członkostwo zlecającego z odpowiednią rolą, obwód oraz to, czy rekordy z referencji są nadal czytelne. Brak któregoś warunku kończy zadanie bez wywołania (`access_revoked`, `policy_changed`, `ai_disabled`, `circuit_open`).
- **Błędy przejściowe:** przekroczony czas, 429 (z `Retry-After`, jeśli adapter go podał) i błąd serwera albo sieci. Są ponawiane z wykładniczym odstępem do `MaxAttempts`, potem `failed` z powodem. Odmowa adaptera (`provider_refused`) i błędna odpowiedź nie są ponawiane.
- **Obwód:** organizacja, której ostatnie `CircuitFailures` zakończonych zadań padło na błędach adaptera, nie przyjmuje nowych zadań przez `CircuitMinutes` od ostatniej awarii (409 `circuit_open`). Stan wynika z tabeli zadań, więc każdy proces API i workera widzi to samo. Pierwsze udane zadanie zamyka obwód.
- **Limit kolejki:** ponad `MaxQueuedPerTenant` niezakończonych zadań organizacji daje 429 `queue_full`.
- **Retencja:** zadania i odpowiedzi są usuwane po `RetentionDays`. Audyt zostaje: kto, co, kiedy, jakim adapterem, z jakim wynikiem, ale bez treści.

## 6. Prywatność, logi i audyt

- Logi i metryki (`aftory.ai.tasks`, `aftory.ai.duration`) zawierają identyfikator zadania, funkcję, stan, powód, numer próby i czas. Nie zawierają instrukcji, kontekstu ani odpowiedzi.
- Audyt zapisuje: `ai_settings.changed`, `ai_task.requested`, `ai_task.refused` (Denied, z kodem), `ai_task.completed|failed|unavailable|cancelled` (dostawca, model, powód, próby, tokeny). Treść nie trafia do audytu.
- Zadanie i jego wynik widzi tylko osoba zlecająca, z aktualnymi rolami. Inna osoba, inna organizacja i zakończone członkostwo dostają 404.
- Tabele `ai_settings` i `ai_tasks` są objęte RLS (`tenant_isolation`). Przejęcie, porzucenie i retencja to jedyne sekcje ponad tenantami (docs/17 §2a).

## 7. API

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.46, tag AI). Macierz ról: docs/47 §7.

| Trasa | Role | Uwagi |
|---|---|---|
| `GET /api/v1/ai/status` | Administrator, Security Manager, Operator | Stan, adaptery, powód niedostępności każdej funkcji, obwód, kolejka, liczniki 7 dni |
| `PUT /api/v1/ai/settings` | Administrator | 400 `provider_missing` / `provider_not_local`, 409 `ai_disabled` / `changed` (PSCP-095: docs/73 §7) |
| `POST /api/v1/ai/tasks` | role funkcji | 202; 403 `role`, 404, 409 kod niedostępności, 429 `queue_full` |
| `GET /api/v1/ai/tasks`, `GET /api/v1/ai/tasks/{id}` | własne zadania | Wynik, źródła, `stale`, `withheld`, `generatedByAi` |
| `POST /api/v1/ai/tasks/{id}/cancel` | własne zadania | 409 `finished` |

Ekran: Organizacja → AI (Administrator). Pokazuje stan (domyślnie „Wyłączone”), tryb, adapter i funkcje z powodem niedostępności, test połączenia, liczniki oraz ostatnie zadania tej osoby. Przycisk „Objaśnij” przy alercie i szkic komunikatu: PSCP-096 ([docs/74](74_ADVISORY_ASSISTANT.md)).

## 8. Testy

| Test | Gdzie | Co sprawdza |
|---|---|---|
| T-AI-01 | `AiGatewayTests.T_AI_01_…` | Viewer i token API bez dostępu; rola funkcji; odmowa w audycie; zadanie widzi tylko zlecający; inna organizacja 404; członkostwo cofnięte przed uruchomieniem kończy zadanie bez wywołania adaptera; audyt bez treści |
| T-AI-02 | `AiGatewayTests.T_AI_02_…`, `AiDisabledTests` | Domyślnie wyłączone, zero wywołań; bez wyłącznika operatora brak adapterów i odmowa; `external_allowed` odrzucony, `local_only` bez zewnętrznego; bramka prywatności dla lokalnego modelu; wyłączenie i odebranie funkcji anuluje kolejkę; odpowiedź po anulowaniu odrzucona; wynik wstrzymany po zmianie polityki |
| T-AI-03 | `AiGatewayTests.T_AI_03_…` | Timeout ×3, 429 z `Retry-After`, 5xx do limitu, odmowa bez ponowienia, odpowiedź nie-JSON, obwód tylko dla organizacji z awariami, limit kolejki, jedno zadanie w toku na organizację, zadanie bezpieczeństwa wykonuje się w czasie zawieszenia modelu |
| T-AI-04 | `AiGatewayTests.T_AI_04_…`, `AiOutputTests` | Polecenia w treści advisory pozostają danymi, oddzielonymi od stałych instrukcji; odrzucone: dodatkowe pole, skrypt, `javascript:`, nieznany link, nieznane i brakujące źródło, za długi tekst; alert bez zmian (stan, rewizja, zdarzenia, wysyłki); zmiana advisory oznacza odpowiedź jako nieaktualną; brak treści w logach i audycie |

Testy używają adaptera syntetycznego i adapterów skryptowanych (`AiApiFactory`). Wyniki na atrapach nie dowodzą działania z żadnym prawdziwym modelem.

## 9. Czego nie ma (kolejne zadania)

- Adapterów prawdziwych modeli, pomiaru na CPU i allowlisty egress: zrobione w PSCP-094 ([docs/72](72_AI_ADAPTERS.md)).
- Dostawców zewnętrznych, profili z sekretami, klas danych i zgód per funkcja, budżetów tokenów na okres: zrobione w PSCP-095 ([docs/73](73_AI_PRIVACY.md)).
- Funkcji poza listą. „Objaśnij” przy alercie i szkic komunikatu: PSCP-096 ([docs/74](74_ADVISORY_ASSISTANT.md)); pytania o dane: PSCP-097 ([docs/75](75_DATA_ASSISTANT.md)); opis raportów, proponowanych kroków i szkic do zgłoszenia CRA: PSCP-098 ([docs/76](76_AI_REPORTING.md)).
- Kolejka nie ma priorytetów między funkcjami; jest jedna pula na proces workera.
