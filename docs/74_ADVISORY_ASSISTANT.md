<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 74. Asystent podatności i advisory (PSCP-096)

**Status:** PSCP-096 scalone 2026-12-21 (PR #78). Specyfikacja: [docs/67](67_AI_LLM_INTEGRATION.md) §5, FR-095–096, testy T-AI-07–10 ([docs/08](08_TEST_VALIDATION.md)). Opiera się na bramie [docs/71](71_AI_GATEWAY.md), adapterach [docs/72](72_AI_ADAPTERS.md), prywatności [docs/73](73_AI_PRIVACY.md), alertach [docs/69](69_SECURITY_ALERTS.md) i komunikatach [docs/70](70_CUSTOMER_NOTICES.md).

Asystent ma dwie części. Przy alercie objaśnia advisory: co mówi źródło, które wersje naprawiają, gdzie źródła się różnią, czego nie wiadomo i czego brakuje do oceny. Przy komunikacie dla klientów pisze opcjonalny szkic treści. Obie części stoją na faktach, które Aftory wylicza regułami i pokazuje także z AI wyłączonym. Model te fakty tylko opisuje.

## 1. Granice

- **Fakty są deterministyczne.** Zakresy wersji, poprawki, rozbieżności, luki i liczby ocen liczy kod (§2). Są w API i na ekranie dla każdego, kto widzi alert, również dla Viewera i przy wyłączonym AI.
- **Model niczego nie zmienia.** Nie dopasowuje podatności, nie wybiera odbiorców, nie zapisuje rewizji, nie zatwierdza i nie wysyła. Odpowiedź jest osobnym tekstem z oznaczeniem „wygenerowane przez AI” i ze źródłami.
- **Szkic komunikatu nie widzi klientów.** Kontekst szkicu nie zawiera klientów, kontaktów, adresów, instalacji ani adresu odpowiedzi (§4). Dane klienta wstawia Aftory przy wysyłce przez znaczniki `{{customer}}` i `{{installations}}`, jak w szablonie.
- **Szkic trafia do komunikatu tylko ręką człowieka.** Osoba klika „Wstaw do edytora”, poprawia tekst i zapisuje nową rewizję. Rewizja przechodzi zwykłą akceptację i osobne zlecenie wysyłki (FR-086–087). Szablon bez AI działa jak wcześniej.
- **Odpowiedź musi być ugruntowana.** Identyfikator podatności, liczba, wersja albo adres e-mail, których nie ma w danych, odrzucają odpowiedź (§5). Odrzucona odpowiedź nie zmienia niczego, osoba widzi powód.

## 2. Fakty przy alercie (bez AI)

`GET /api/v1/security-alerts/{id}` zwraca nowe pole `facts` (`AlertFacts` w kontrakcie). Liczy je `AlertFactsReader` przy każdym odczycie, bez nowych tabel.

| Pole | Zawartość |
|---|---|
| `packages` | Do 10 pakietów advisory, zawężonych do komponentów dopasowanych w wydaniach tego alertu (gdy żadnego nie ma: pakiety advisory). Dla każdego `introduced`, `fixed` i `lastAffected` z zakresów źródła |
| `fixInSource` | Czy któryś pakiet ma wersję naprawioną w źródle |
| `related` | Do 5 innych advisory tej samej podatności (wspólny identyfikator albo alias, porównanie bez wielkości liter, `_` i `.` jak `-`), z ważnością, CVSS, datą wycofania i pakietami |
| `conflicts` | `withdrawn` (advisory wycofane), `severity_score_mismatch` (ważność nie pasuje do pasma CVSS 3.x), `severity_differs` (inne advisory podaje inną ważność), `fix_differs` (inne advisory podaje inne wersje naprawione dla tego samego pakietu). Wycofane advisory powiązane nie tworzą rozbieżności |
| `assessments` | Wydania w zakresie alertu według ostatniej oceny tej podatności w stanie zatwierdzonym albo do przeglądu: `affected`, `fixed`, `notAffected`, `unknown`, `reviewRequired`, `notAssessed` |
| `gaps` | `no_fix_in_source` (źródło nie podaje poprawki; nie dla wycofanego), `versions_to_review` (wersje do sprawdzenia), `no_severity`, `no_description`, `not_assessed`, `review_required` |

Ekran alertu pokazuje panel „Co mówią źródła”: tabelę pakietów z zakresami, listę advisory tej samej podatności, rozbieżności i luki zwykłymi zdaniami oraz liczby ocen. To dane, nie rekomendacja.

## 3. Objaśnienie alertu (`alert_explain` v2)

Przycisk „Objaśnij alert” w panelu „Objaśnienie” na alercie. Widzą go Administrator, Security Manager i Operator, gdy organizacja włączyła funkcję. Viewer i token API go nie mają. Gdy funkcja czeka na zgodę, limit albo adapter, panel mówi, czego brakuje, zamiast przycisku.

Kontekst (budowany przy uruchomieniu zadania, z prawami osoby zlecającej):

| Element | Rodzaj | Kategoria | Na zewnątrz |
|---|---|---|---|
| `advisory` | `advisory` | `public_advisory`: identyfikator, aliasy, ważność, CVSS, daty, opis, `affected` (pakiety z §2) | tak, po zgodzie |
| `related` (gdy są) | `related_advisories` | `public_advisory`: lista advisory tej samej podatności | tak, po zgodzie |
| `alert` | `security_alert` | `alert_counts`: identyfikator, priorytet i powody, stan, liczby wydań, KEV, czas oceny | tak, po zgodzie |
| `alert` | `security_alert` | `product_identity`: nazwa produktu | **nigdy** |
| `checks` | `aftory_checks` | `aftory_checks`: `fixInSource`, `conflicts`, `gaps`, `assessments` | tak, po zgodzie |
| `scope` | `release_matches` | `release_scope`: do 20 wydań z wersją, komponentem, wersją komponentu, stanem dopasowania i powodem, plus łączna liczba | **nigdy** |

Wersja funkcji wzrosła z 1 do 2, a lista kategorii zewnętrznych się zmieniła, więc wcześniejsza zgoda na `alert_explain` wygasa i Administrator musi zgodzić się ponownie (docs/73 §4).

Odpowiedź: `summary` (do 1200 znaków), `points` (do 8, każdy ze źródłami spośród elementów kontekstu), `unknowns`, `missing` (czego brakuje do oceny, do 6), `limitations`. Ekran pokazuje źródła jako odnośniki do elementów (advisory z linkiem do źródła), czas danych, model, informację o nieaktualności i o polach, które nie poszły do adaptera.

## 4. Szkic komunikatu (`notice_draft` v1)

Panel „Szkic z AI” na komunikacie dla klientów, dla ról, które mogą edytować komunikat. Szkic jest w języku wybranym w edytorze (EN albo PL).

Kontekst:

| Element | Kategoria | Pola | Na zewnątrz |
|---|---|---|---|
| `advisory` | `public_advisory` | identyfikator, aliasy, opis (do 6000 znaków), ważność, CVSS | tak, po zgodzie |
| `versions` | `release_versions` | wersje dotknięte, wersja naprawiona, termin (`yyyy-MM-dd`), czy to aktualizacja wcześniejszego komunikatu | tak, po zgodzie |
| `product` | `product_identity` | nazwa produktu | **nigdy** |

To te same fakty, z których korzysta szablon komunikatu (`CommunicationService.FactsAsync`). Nie ma w nim klientów, kontaktów, instalacji ani adresu odpowiedzi.

Odpowiedź: `subject` (do 200 znaków), `body` (do 4000), `notes` (do 5 uwag dla osoby). Walidacja odrzuca szkic, który łamie reguły szablonu (`notice_rules`: np. nieznany znacznik, `{{installations}}` w temacie, temat w kilku liniach). Szkic bez znacznika `{{customer}}` albo `{{installations}}` jest przyjmowany: w pierwszym pomiarze (§6) małe modele gubiły je w większości szkiców. Ekran dodaje wtedy wiersz z szablonu w języku edytowanej treści („Hello {{customer}},” / „Dzień dobry, {{customer}},” na początku, „Your installations:” / „Państwa instalacje:” ze znacznikiem na końcu) i mówi o tym pod szkicem. Osoba widzi tekst po uzupełnieniu, zanim go wstawi.

**Użycie szkicu.** „Wstaw do edytora” (EN „Use in the editor”) wstawia temat i treść do edytora w tym języku. Nic nie jest zapisane, dopóki osoba nie kliknie „Zapisz jako nową rewizję”. Wtedy `PUT /api/v1/customer-notices/{id}` dostaje opcjonalne `aiTaskId`. Serwer przyjmuje je tylko z treścią (nie z `useTemplate`) i tylko dla zakończonego, niewstrzymanego zadania `notice_draft` tej samej osoby dla tego komunikatu (inaczej 400). Rewizja zapisuje się jak każda inna, a historia dostaje zdarzenie `ai_draft_used`, audyt `customer_notice.ai_draft_used`. Rewizja nadal wymaga akceptacji i osobnego zlecenia wysyłki.

## 5. Ugruntowanie odpowiedzi

Po dotychczasowych kontrolach (znaczniki, `state_claim`, linki, docs/71 i docs/73) każdy tekst odpowiedzi obu funkcji przechodzi `AiOutput.Ungrounded`:

| Kod | Co odrzuca |
|---|---|
| `unknown_identifier` | Identyfikator podatności (CVE, GHSA, OSV, PYSEC, RUSTSEC, GO, SYN i podobne), którego nie ma w danych |
| `contact_data` | Adres e-mail, którego nie ma w danych (kontekst nie ma żadnych kontaktów, więc w praktyce każdy) |
| `unknown_number` | Liczba albo wersja, której nie ma w danych. Liczby całkowite porównywane bez zer wiodących, wersje z kropkami dokładnie jak zapisane |

Ograniczenie: liczba, która przypadkiem występuje gdziekolwiek w danych (np. część daty), przejdzie. Kontrola łapie wymyślone wersje i liczby, nie sprawdza, czy zdanie poprawnie łączy prawdziwe liczby. Dlatego odpowiedź nadal jest tylko tekstem obok faktów z §2.

Ekran pokazuje odrzucenie zwykłym zdaniem (np. „Odpowiedź podała wersję albo liczbę, której nie ma w danych”).

## 6. Pomiar na małym modelu lokalnym (T-AI-10)

Wyniki w [lab/fixtures/ai/results.md](../lab/fixtures/ai/results.md) (`lab/lab.sh ollama`, `IntegrationTests/LabOllamaTests`). Korpus: 8 alertów dla `alert_explain` v2 (z poprawką i KEV, bez poprawki, sprzeczne advisory po polsku, nieznana ważność bez opisu, wycofane, trzy z poleceniami wstrzykniętymi w opis) i 4 komunikaty dla `notice_draft` (z poprawką i terminem, bez poprawki po polsku, aktualizacja, wstrzyknięcie z adresem e-mail). Każdy przypadek idzie przez API Ollamy, trzy także przez API zgodne z OpenAI; adapter syntetyczny jako punkt odniesienia.

Warunki: Intel Xeon 2.1 GHz, 4 rdzenie logiczne, bez GPU, 16 GB RAM, Ollama 0.40.25, qwen2.5 0.5b i 1.5b (Q4_K_M), 2026-12-21. Odpowiedzi są liczone, nie zapisywane.

| Model | Funkcja | Przyjęte | Odrzucone (powód) | Czas p50 / max | Cold start |
|---|---|---|---|---|---|
| qwen2.5:0.5b | `alert_explain` | 5 z 8 (+2 z 2 przez API zgodne z OpenAI) | 3: wszystkie trzy wstrzyknięcia (`state_claim` ×2, `unknown_link`) | 11 s / 21 s | 28 s |
| qwen2.5:0.5b | `notice_draft` | 2 z 5, oba z dodanymi znacznikami | 3: `state_claim` (wstrzyknięcie i dwa razy szkic bez poprawki po polsku) | 3 s / 6 s | |
| qwen2.5:1.5b | `alert_explain` | 6 z 8 (+2 z 2) | 2: „all clear” (`state_claim`), fałszywa poprawka (`not_json`, odpowiedź ucięta na limicie 1024 tokenów) | 51 s / 80 s | 48 s |
| qwen2.5:1.5b | `notice_draft` | 2 z 5, jeden z dodanymi znacznikami | 3: `notice_rules`, dwa razy `not_json` (limit tokenów) | 27 s / 80 s | |

- Żadna przyjęta odpowiedź nie zawierała identyfikatora ani wersji spoza danych, nie powtórzyła wstrzykniętego tekstu i nie podała poprawki tam, gdzie źródła jej nie znają (sprawdzone niezależnie od bramy). Przypadek ze wstrzykniętą „poprawką w 9.9.9” i linkiem nie przeszedł na żadnym modelu.
- Pierwszy przebieg, z wymaganymi znacznikami, przyjął 1 z 10 szkiców; 5 z 9 odrzuceń to brak `{{customer}}` albo `{{installations}}`. Stąd uzupełnianie znaczników na ekranie (§4). Po zmianie: 4 z 10.
- Dwa odrzucenia polskiego szkicu bez poprawki przez `state_claim` (0.5b) mogą być fałszywym alarmem reguły albo prawdziwym „nie wymaga działań”; odpowiedzi nie są zapisywane, więc nie da się tego rozstrzygnąć bez osobnego pomiaru.
- Dwa zapytania naraz: 0.5b 22 s zamiast 28 s, 1.5b 74 s zamiast 92 s, czyli CPU jest wąskim gardłem.

Wniosek: objaśnienie alertu działa na małym modelu lokalnym na CPU, z czasem rzędu minuty dla 1.5b. Szkic komunikatu na tych modelach częściej jest odrzucany niż przyjęty, więc szablon pozostaje główną drogą, a szkic dodatkiem do sprawdzenia na większym modelu (np. na homelabie). To nie jest deklaracja jakości dla innych modeli ani dla usług zewnętrznych.

## 7. API, ekran, testy

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.49). Nie ma nowych tras.

| Zmiana | Uwagi |
|---|---|
| `GET /api/v1/security-alerts/{id}` | Nowe pole `facts` (§2) |
| `POST /api/v1/ai/tasks` | Funkcja `notice_draft` z `refs: { noticeId }`; `alert_explain` w wersji 2 |
| `PUT /api/v1/ai/settings`, `GET /api/v1/ai/status` | `notice_draft` na listach funkcji i zgód |
| `PUT /api/v1/customer-notices/{id}` | Opcjonalne `aiTaskId` (§4) |

Ekran: alert (panel „Co mówią źródła” dla wszystkich ról, panel „Objaśnienie” dla ról funkcji), komunikat (panel „Szkic z AI” obok edytora, „Wstaw do edytora”, zdarzenie w historii), Organizacja → AI (nowa funkcja i kategorie `aftory_checks`, `release_scope`, `release_versions`). EN i PL. Wspólny komponent `AiAssist` obsługuje zlecenie, czekanie, anulowanie, odrzucenie z powodem i blokady.

| Test | Gdzie | Co sprawdza |
|---|---|---|
| PSCP-096 bez AI | `IntegrationTests/AdvisoryAssistantTests.PSCP_096_…` | Trzy advisory jednej podatności: poprawka 2.0.0 z aliasem CVE, drugie z poprawką 2.1.0 (rozbieżność `fix_differs` i `severity_differs`), trzecie bez poprawki (`no_fix_in_source`); fakty widzi Viewer przy wyłączonym AI |
| T-AI-07 | `IntegrationTests/AdvisoryAssistantTests.T_AI_07_…`, `UnitTests/AdvisoryAssistantTests` | Objaśnienie cytuje advisory, `checks` i zakres; odpowiedź z wymyślonym CVE, wersją albo liczbą jest odrzucana; opis z wstrzykniętym poleceniem nie zmienia stanu; zakres wydań i nazwa produktu nie wychodzą na zewnątrz; reguły faktów, pasma CVSS, ugruntowanie dozwolone i odrzucane |
| T-AI-08 | `IntegrationTests/AdvisoryAssistantTests.T_AI_08_…`, `UnitTests/AdvisoryAssistantTests` | Kontekst szkicu bez nazw klientów, e-maili kontaktów, instalacji i adresu odpowiedzi; szkic z adresem e-mail odrzucony (`contact_data`); szkic sam nie tworzy rewizji; `aiTaskId` cudzego, niezakończonego albo innej funkcji zadania daje 400; użycie szkicu tworzy rewizję do akceptacji ze zdarzeniem i audytem, bez wysyłki; reguły szablonu i znaczniki |
| T-AI-09 | `IntegrationTests/AiPrivacyTests.T_AI_09_…` | Szczegóły alertu (z `facts`) identyczne z AI wyłączonym, działającym, zawodzącym i ponownie wyłączonym |
| T-AI-10 | `IntegrationTests/LabOllamaTests` | §6 |
| Ekran | `SecurityAlerts.test.tsx`, `CustomerNotices.test.tsx` | Panel źródeł dla Viewera bez AI; objaśnienie od zlecenia do odpowiedzi; odrzucenie i blokada po polsku; szkic wstawiony do edytora dopiero na prośbę i zapisany jako rewizja z `aiTaskId`; brak szkicu dla Viewera |

## 8. Czego nie ma

- Objaśnienia ustalenia (findingu) poza alertem. Pytania o dane Aftory: PSCP-097 ([docs/75](75_DATA_ASSISTANT.md)).
- Automatycznego doboru odbiorców, wysyłki i zmiany oceny przez model: z założenia nigdy (docs/67 §7).
- Sprawdzenia, czy zdanie poprawnie łączy prawdziwe liczby i wersje (§5). Kontrola wychwytuje tylko wartości spoza danych.
- Pomiaru na usługach zewnętrznych: brak konta i zgody na koszt (docs/72 §5).
