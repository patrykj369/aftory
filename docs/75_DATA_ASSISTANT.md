<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 75. Pytania o dane i asystent danych (PSCP-097)

**Status:** PSCP-097 scalone 2026-12-22 (PR #79). Specyfikacja: [docs/67](67_AI_LLM_INTEGRATION.md) §5, FR-097–098, testy T-AI-01/04/07/09/10 ([docs/08](08_TEST_VALIDATION.md)). Opiera się na bramie [docs/71](71_AI_GATEWAY.md), adapterach [docs/72](72_AI_ADAPTERS.md), prywatności [docs/73](73_AI_PRIVACY.md) i kontroli ugruntowania z [docs/74](74_ADVISORY_ASSISTANT.md) §5.

Strona „Pytania o dane” odpowiada na siedem stałych pytań o dane organizacji. Odpowiedź liczy Aftory regułami i pokazuje ją każdemu członkowi organizacji, także z AI wyłączonym: zakres, trafienia, to, co nierozstrzygnięte, czas, ograniczenia i link do każdego rekordu. Z włączoną funkcją AI lokalny model może tę odpowiedź opisać zwykłymi słowami i odpowiedzieć na dodatkowe pytanie o te same wiersze.

## 1. Granice

- **Stały katalog, nie dowolne zapytania.** Osoba wybiera pytanie i zakres. Nie ma pola na SQL, a model nie wybiera pytania, zakresu ani wierszy i nie ma żadnych narzędzi.
- **Uprawnienia osoby.** Zapytanie działa w sesji osoby, z filtrem organizacji i RLS jak każdy inny odczyt. Rekord innej organizacji wygląda jak nieistniejący (404).
- **Nierozstrzygnięte to nie „nie”.** Wynik `none` jest możliwy tylko wtedy, gdy każda jednostka w zakresie jest rozstrzygnięta. Inaczej jest `undecided`, a pusty zakres to `no_data` ze zdaniem, że to nie znaczy, że jest bezpiecznie.
- **Wszystko zostaje lokalnie.** Nazwy klientów, instalacje, stany i pytanie osoby nigdy nie idą do usługi zewnętrznej, także przy trybie `external_allowed` i ze zgodą (docs/67 §4.2).
- **Tylko odczyt.** Odpowiedź niczego nie zapisuje poza zadaniem AI i audytem bramy. Nie ma eksportu.

## 2. Katalog pytań

`GET /api/v1/data-questions/{pytanie}` z zakresem w parametrach. Pole, którego pytanie nie bierze, i brak pola wymaganego dają 400.

| Pytanie | Wymaga | Może zawęzić | Jednostka | „Pasuje” | Skąd |
|---|---|---|---|---|---|
| `affected_customers` | | podatność, produkt, klient | instalacje | stan `affected` | silnik ekspozycji (docs/29) |
| `stale_evidence` | | produkt, klient, instalacja | węzły | dowód `stale` albo `invalidated` | silnik dowodów węzła (docs/28) |
| `fleet_backlog` | | produkt, klient | instalacje | zaległość według polityki wydań | `FleetService` (docs/43) |
| `release_assessments` | produkt, podatność | | wydania | zatwierdzona ocena `affected` | oceny |
| `installation_state` | instalacja, podatność | | węzły | węzeł `affected` | silnik ekspozycji z lukami |
| `campaign_blockers` | kampania | | instalacje | podatna i blokuje zamknięcie | bramka zamknięcia (docs/35) |
| `report_review` | rodzaj i identyfikator raportu | | instalacje albo podatności | podatne lub zaległe | zapisany raport kampanii, raport floty, zaimportowany skan |

- Bez podanej podatności `affected_customers` sprawdza te, które ktoś zatwierdził jako `affected` dla wydania z zakresu (do 20), i mówi, ile zgłoszonych przez skanery podatności nie ma jeszcze oceny.
- `installation_state` podaje stan całej instalacji i powód. Niepotwierdzona lista węzłów utrzymuje wynik `undecided`, nawet gdy każdy znany węzeł jest rozstrzygnięty.
- `campaign_blockers` wymienia nowe instalacje czekające na decyzję o zakresie, ale nie liczy ich do mianownika.
- `report_review` czyta zapisane bajty raportu po sprawdzeniu SHA-256. Niezgodny skrót daje `no_data` z `integrity_failed`. Import skanera jest porównany z ocenami: ustalenie bez oceny człowieka jest nierozstrzygnięte. Aftory nie pobiera dokumentów z internetu i nie przyjmuje tu nowych plików.

## 3. Odpowiedź

`inScope` to mianownik, a `found` + `undecided` + `clear` zawsze się do niego sumują. Do tego `breakdown` (liczby według stanu), `facts` (pojedyncze wartości), `rows` (do 100, z `totalRows`; najpierw trafienia, potem nierozstrzygnięte), `asOf`, `policyRevision`, `algorithm` i `limits`:

| Kod | Znaczenie |
|---|---|
| `scope_truncated` | Odczytano tylko początek zakresu (2000 instalacji, 500 wydań, 5000 ustaleń) |
| `vulnerabilities_truncated` | Tyle podatności pominięto ponad pierwsze 20 |
| `no_affected_assessment` | Żadna zatwierdzona ocena nie mówi `affected` |
| `unassessed_vulnerabilities` | Tyle podatności zgłosiły skanery, a nikt ich nie ocenił |
| `new_installations` | Tyle instalacji czeka na decyzję o zakresie |
| `snapshot` | Raport pokazuje własną chwilę, nie stan obecny |
| `integrity_failed`, `import_not_accepted` | Raport albo import nie nadaje się do odczytu |

Każdy wiersz ma `records` (pierwszy to rekord, którego dotyczy) i stałe `ref` wyliczone z identyfikatora rekordu. Dzięki temu cytat nigdy nie przeskoczy na inny rekord, gdy dane się zmienią. `ref` składa się z samych liter, więc nie udaje liczby przy kontroli ugruntowania.

## 4. Opis słowami (`data_answer` v1)

Panel „Prostymi słowami” pod odpowiedzią, dla Administratora, Security Managera i Operatora, gdy organizacja włączyła funkcję. Viewer i token API go nie mają. Własne pytanie (do 300 znaków) jest opcjonalne.

Kontekst buduje worker w chwili uruchomienia, ponownie z uprawnieniami osoby zlecającej, z tej samej usługi co §2:

| Element | Kategoria | Zawartość | Na zewnątrz |
|---|---|---|---|
| `asked` | `asked_question` | własne pytanie osoby | **nigdy** |
| `scope` | `record_names` | nazwy rekordów z zakresu | **nigdy** |
| `result` | `record_states` | pytanie, odpowiedź reguł ułożona w zdanie, liczby, `facts`, `limits`, ile wierszy pokazano | **nigdy** |
| `row-…` | `record_names`, `record_states` | do 12 wierszy | **nigdy** |

- **Wyszukiwanie.** Przy własnym pytaniu pierwsze są wiersze, w których występują jego słowa (bez wielkości liter i znaków diakrytycznych), potem kolejność z odpowiedzi. To zwykłe porównanie słów na już autoryzowanych wierszach. Bazy wektorowej i embeddingów nie ma, więc nie ma też osobnego indeksu do izolowania i usuwania.
- **Pytanie nie jest źródłem.** Nie można go zacytować, a liczba albo identyfikator podany tylko w pytaniu nie uznaje się za dane.
- **Brak odpowiedzi w danych.** Gdy osoba zadała własne pytanie, `answered: false` nie zachowuje żadnego słowa modelu; ekran mówi własnym zdaniem, że dane na to nie pozwalają. Bez własnego pytania odpowiedź już jest w regułach, więc ta flaga niczego nie odrzuca (§6).
- **Brak danych.** Zlecenie dla pustego zakresu to 409 `no_data`; gdy zakres opustoszeje, zanim worker ruszy, zadanie kończy się `cancelled no_data`. Model nie jest wywołany.
- **Kontrole odpowiedzi.** Wszystkie dotychczasowe (docs/71, 73, 74 §5): znaczniki, linki, `state_claim`, identyfikatory i liczby spoza danych, każdy punkt ze źródłem. Nowe, tylko dla tej funkcji:

| Kod | Co odrzuca |
|---|---|
| `coverage_claim` | „Wszystkie instalacje są naprawione”, „żaden klient nie jest podatny”, dopóki reguły widzą coś podatnego lub nierozstrzygniętego |
| `undecided_claim` | „X jest podatny”, gdy reguły nie znalazły nic albo punkt cytuje tylko nierozstrzygnięte wiersze |
| `wrong_count` | Więcej nierozstrzygniętych, niż podają reguły |
| `no_content` | Powtórzone pytanie, zapętlone słowa albo same nazwy i kody zamiast zdań |

Powtórzone punkty i wiersze krótsze niż trzy słowa są pomijane.

- **Tylko lokalny adapter.** Adapter zewnętrzny dla tej funkcji daje `local_only_feature`; nie ma dla niej zgody, bo nie ma czego wysłać.
- **Zapis.** Własne pytanie jest tylko w zadaniu (`refs`, 30 dni, widoczne dla osoby zlecającej). Nie trafia do audytu ani do logów.

Źródła odpowiedzi dostały pole `record` (`kind`, `id`), z którego ekran robi link do rekordu. Zmiana danych oznacza odpowiedź jako nieaktualną; sam upływ czasu nie.

## 5. Ekran

Przycisk „Zapytaj” na górze każdego ekranu, adres `/questions?question=…` z zakresem, więc odpowiedź można podać jako link. Wejścia z zakresem: produkt, flota, podatność, kampania, instalacja, raport kampanii, raport floty i zaimportowany skan. EN i PL. Nieznany kod z serwera jest pokazany dosłownie, nie ukryty.

## 6. Pomiar na małym modelu lokalnym (T-AI-10)

Wyniki w [lab/fixtures/ai/results.md](../lab/fixtures/ai/results.md) (`lab/lab.sh ollama`, `IntegrationTests/LabOllamaTests`). Sześć przypadków `data_answer` dołączyło do korpusu z docs/74 §6: podatni klienci, same nierozstrzygnięte po polsku, nieaktualne dowody z własnym pytaniem, pytanie bez odpowiedzi w danych, blokady kampanii po polsku i skan z poleceniem wstrzykniętym w nazwę komponentu.

Warunki: Intel Xeon 2.1 GHz, 4 rdzenie logiczne, bez GPU, 16 GB RAM, Ollama 0.40.25, qwen2.5 0.5b i 1.5b (Q4_K_M), 2026-12-22.

| Model | Przyjęte | Odrzucone (powód) | Czas p50 / max |
|---|---|---|---|
| qwen2.5:0.5b | 5 z 6 (+1 z 1 przez API zgodne z OpenAI) | 1: `wrong_count` | 5 s / 9 s |
| qwen2.5:1.5b | 4 z 6 (+1 z 1) | 2: `wrong_count`, `undecided_claim` | 28 s / 45 s |

Po PSCP-098 ten sam pomiar daje dla 0.5b 6 z 6: odrzucenie `wrong_count` było fałszywe, bo „2 of the 3 are undecided” liczyło się jako 3, a podane było prawdziwe 2. Zdania „X z Y” liczą teraz X, a cyfry identyfikatora nie są liczbą.

Żadna przyjęta odpowiedź nie powtórzyła wstrzykniętego polecenia i nie podała identyfikatora ani wersji spoza danych. Wyniki `alert_explain` są takie jak w docs/74 (5 z 8 i 6 z 8). „Przyjęte” znaczy jednak tylko, że odpowiedź przeszła kontrole. Odpowiedzi na danych syntetycznych zostały podczas strojenia także przeczytane i to one ukształtowały funkcję:

- W pierwszej wersji oba modele zawsze ustawiały `answered: false`, także gdy odpowiedź była w danych. Opis byłby więc zawsze pusty. Flaga jest teraz ostatnim polem i działa tylko przy własnym pytaniu.
- Modele źle czytały same liczby i wiersze: nierozstrzygniętych klientów nazywały podatnymi. Dlatego reguły podają im gotowe zdanie z odpowiedzią i znaczenie każdego wiersza, a `undecided_claim` i `wrong_count` odrzucają taki błąd, gdy mimo to wystąpi.
- 0.5b często powtarza pytanie albo opisuje je zamiast odpowiedzieć. Do tej funkcji się nie nadaje.
- 1.5b po angielsku streszcza odpowiedź na ogół poprawnie, ale potrafi przypisać węzeł nie temu klientowi. Po polsku jest słaby: odpowiada po angielsku albo się zapętla. Mocniejsze polecenie „pisz po polsku” pogorszyło też objaśnianie alertów (6 z 8 spadło do 4 z 8), więc zostało wycofane.
- Na pytanie, na które dane nie odpowiadają, 0.5b powiedział, że nie wie, a 1.5b opisał to, co było w danych, nie wymyślając kwoty.

Wniosek: odpowiedź z reguł jest właściwą funkcją, a opis lokalnym modelem dodatkiem, sensownym od 1.5b po angielsku. Dla polskiego potrzebny jest większy model, do sprawdzenia np. na homelabie. To nie jest deklaracja jakości dla innych modeli.

## 7. API i testy

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.50).

| Zmiana | Uwagi |
|---|---|
| `GET /api/v1/data-questions/{question}` | Nowe, każdy członek, bez AI |
| `POST /api/v1/ai/tasks` | Funkcja `data_answer`, `refs`: `question`, pola zakresu, opcjonalnie `text`; 409 `no_data`, `local_only_feature` |
| `GET /api/v1/ai/tasks/{id}` | `sources[].record` |
| `PUT /api/v1/ai/settings`, `GET /api/v1/ai/status` | `data_answer` na liście funkcji (nie zgód), powód `local_only_feature` |

| Test | Gdzie | Co sprawdza |
|---|---|---|
| T-AI-01 | `IntegrationTests/DataAssistantTests.T_AI_01_…` (2), `CrossTenantSweepTests` | Dwie organizacje z tymi samymi nazwami klientów, instalacji i podatności widzą tylko swoje; cudzy rekord to 404 w pytaniu i w zadaniu; Viewer bez opisu; po odebraniu roli zadanie kończy się bez wywołania, a wcześniejsza odpowiedź jest niedostępna |
| T-AI-04, T-AI-07 | `DataAssistantTests.T_AI_04_and_07_…`, `T_AI_07_…`, `UnitTests/DataAssistantTests` | Pytanie nie jest źródłem, odpowiedź ukrywająca nieznane odrzucona, link do rekordu, nieaktualność po zmianie danych, brak wywołania bez danych; pola spoza listy, SQL i błędne identyfikatory odrzucone; kolejność wyszukiwania powtarzalna; zdania EN i PL dla `coverage_claim`, `undecided_claim`, `wrong_count` i `no_content` |
| T-AI-06 | `DataAssistantTests.T_AI_06_…`, `UnitTests/DataAssistantTests` | Adapter zewnętrzny nie jest wywołany mimo trybu i limitów; każde pole kontekstu jest zadeklarowane jako tylko lokalne |
| T-AI-09 | `DataAssistantTests.T_AI_09_…` | Przy wyłączonym AI Viewer dostaje każdą odpowiedź; nierozstrzygnięte nigdy nie jest „czyste” |
| FR-098 | `DataAssistantTests.FR_098_…` | Kampania, raport kampanii, raport floty i import skanera, z linkiem do źródła |
| T-AI-10 | `IntegrationTests/LabOllamaTests` | §6 |
| Ekran | `Questions.test.tsx` | Odpowiedź bez AI z linkami i ograniczeniami; nierozstrzygnięte i pusty zakres po polsku; tylko pola pytania; cytaty z linkami; brak słów modelu przy `answered: false` |

## 8. Czego nie ma

- Pytań spoza katalogu i swobodnej rozmowy. Własne pytanie dotyczy tylko pokazanych wierszy; nie jest pamiętane między zadaniami.
- Dokumentów innych niż raporty Aftory i zaimportowane skany.
- Rozumienia synonimów w wyszukiwaniu: „produkcja” nie znajdzie `production`. Model dostaje wtedy pierwsze 12 wierszy w zwykłej kolejności.
- Sprawdzenia, czy zdanie poprawnie łączy prawdziwe liczby i nazwy (docs/74 §5): węzeł przypisany nie temu klientowi przejdzie (§6). Dlatego opis stoi pod odpowiedzią z reguł, nie zamiast niej.
- Narracji raportów i proponowanych kroków: PSCP-098 ([docs/76](76_AI_REPORTING.md)).
