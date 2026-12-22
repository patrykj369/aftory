<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 76. Podsumowania raportów, proponowane kroki i materiał do zgłoszeń CRA (PSCP-098)

**Status:** PSCP-098 do akceptacji. Specyfikacja: [docs/67](67_AI_LLM_INTEGRATION.md) §5, FR-099–100, testy T-AI-01/06/07/08/09/10 ([docs/08](08_TEST_VALIDATION.md)). Opiera się na bramie [docs/71](71_AI_GATEWAY.md), prywatności [docs/73](73_AI_PRIVACY.md), kontroli z [docs/74](74_ADVISORY_ASSISTANT.md) §5 i odpowiedziach reguł z [docs/75](75_DATA_ASSISTANT.md).

Trzy pomoce przy raportowaniu, każda w dwóch warstwach. Pierwszą liczą reguły i widzi ją każdy członek organizacji, także z AI wyłączonym. Druga jest opcjonalna: model ubiera wynik reguł w zdania, a człowiek je przegląda i sam kopiuje.

| Pomoc | Z reguł | Opcjonalnie od AI |
|---|---|---|
| Podsumowanie raportu | Fakty dla zarządu, operatora albo osoby technicznej | `report_narrative` |
| Proponowane kroki | Lista kroków z powodami i rekordami | `remediation_advice` |
| Materiał do zgłoszenia CRA | Pola zgłoszenia: co wiadomo, czego brakuje | `cra_draft`, tylko lokalnie |

## 1. Granice

- **Raport się nie zmienia.** Dokument raportu, jego SHA-256, kampania, plan, oceny i dowody są takie same z AI wyłączonym, działającym i zawodzącym (T-AI-09).
- **Liczby i daty są z reguł.** Model dostaje gotowe zdania z liczbami i może je tylko powtórzyć. Niczego nie dodaje ani nie przelicza.
- **Propozycja to nie działanie.** Żaden odczyt ani tekst niczego nie zapisuje w kampanii, nie otwiera, nie przydziela, nie wysyła i nie zamyka. Planer, decyzje i zadania są niezależne.
- **Bez oceny prawnej.** Aftory nie mówi, czy zgłoszenie jest wymagane, na czas albo zgodne z CRA. Zakres prawny pozostaje otwarty (PSCP-057, [docs/54](54_CRA_REPORTING_CLOCK.md)).
- **Tekst AI jest szkicem.** Jest opisany jako tekst AI, ma źródła i nie trafia do raportu. Osoba może go skopiować.

## 2. Podsumowanie raportu z reguł

`GET /api/v1/report-briefs/{temat}?audience=management|operator|technical`

| Temat | Wymaga | Skąd |
|---|---|---|
| `campaign_report` | `reportId` | zapisany raport kampanii ([docs/36](36_CAMPAIGN_REPORTS.md)) |
| `fleet_report` | `reportId` | zapisany raport floty ([docs/45](45_FLEET_REPORTS.md)) |
| `vulnerability` | `vulnerabilityId`; może zawęzić produkt i klient | bieżąca ekspozycja |
| `evidence_gaps` | może zawęzić produkt i klient | nieaktualne dowody |

- Podsumowanie samo nic nie liczy. Liczby są te same co w odpowiedziach z docs/75, a fakty raportu czyta z zapisanych bajtów po sprawdzeniu SHA-256. Niezgodny skrót daje `no_data` bez faktów.
- `inScope` to mianownik. `found` + `undecided` + `settled` zawsze się do niego sumują.
- Czytelnik wybiera tylko to, które fakty widzi i w jakiej kolejności; wartości są identyczne. Zarząd nie dostaje wierszy, operator i osoba techniczna do 10 pierwszych, z `totalRows`.
- Raport floty mówi o zaległościach wobec polityki wydań. Zaległość to nie podatność i tekst AI, który ją tak nazwie, jest odrzucany.

## 3. Opis podsumowania (`report_narrative` v1)

Dla Administratora, Security Managera i Operatora, gdy organizacja włączyła funkcję.

| Element | Kategoria | Zawartość | Na zewnątrz |
|---|---|---|---|
| `reader` | `report_counts` | rodzaj raportu i czytelnika | po zgodzie |
| `counts`, fakty bez nazw | `report_counts` | zdania z liczbami i datami | po zgodzie |
| `names`, fakty z nazwą | `report_names` | kampania, produkt, klient, wydanie docelowe | **nigdy** |
| wiersze | `report_names` | do 6 wierszy | **nigdy** |

Model podaje podsumowanie i do 6 punktów, każdy ze źródłem. Krótka odpowiedź jest celowa: przy dłuższej małe modele powtarzały się i nie kończyły (§8).

## 4. Proponowane kroki

`GET /api/v1/remediation-advice?vulnerabilityId=` (opcjonalnie `productId`) i `GET /api/v1/campaigns/{id}/remediation-advice`. Reguły `remediation-rules-v1` patrzą na ekspozycję, oceny, advisory, a przy kampanii także na jej zakres, plan, zadania, kontakty i wyjątki. Ta sama sytuacja daje te same kroki w tej samej kolejności:

| Krok | Kiedy |
|---|---|
| `check_advisory` | Trzeba coś ocenić albo nie ma wydania naprawionego, a advisory brakuje, jest wycofane lub nie podaje poprawki |
| `assess_releases` | Wydania w użyciu lub zgłoszone przez skaner bez oceny, albo ocena do ponownego przeglądu |
| `find_fixed_release` | Są podatne instalacje i żadna ocena nie mówi `fixed` |
| `open_campaign` | Produkt z podatnymi instalacjami bez otwartej kampanii |
| `update_installations` | Podatne instalacje, a wydanie naprawione jest znane |
| `decide_new_installations` | Nowe instalacje czekają na decyzję o zakresie |
| `collect_runtime_evidence` | Dowodu brakuje, jest stary lub sprzeczny, albo potrzebny jest restart |
| `identify_release` | Działa coś, czego Aftory nie rozpoznaje |
| `confirm_topology` | Lista węzłów nie jest potwierdzona |
| `compute_plan` | Coś jest nierozstrzygnięte, a planu nie ma albo jest nieaktualny |
| `finish_overdue_tasks` | Zadania po terminie |
| `contact_customers` | Podatna instalacja w kampanii bez zapisanego kontaktu |
| `review_exceptions` | Wyjątek kończy się w ciągu 14 dni |
| `check_reporting` | Podatność jest w KEV, coś jest otwarte i nie ma sprawy CRA. Krok mówi „sprawdź”, nie „zgłoś” |
| `review_closure` | Bramka zamknięcia nic nie zgłasza; zamyka człowiek |

Każdy krok ma powody, liczbę i do 5 rekordów (`total` mówi, ilu dotyczy). Pusta lista znaczy, że z danych nic nie wynika, a nie że jest bezpiecznie. Odczyt obejmuje do 2000 instalacji i mówi, gdy zakres był większy.

`remediation_advice` v1 opisuje te kroki słowami. Zacytować można tylko zaproponowany krok, więc rada, której nie ma w regułach, jest odrzucana. Liczby i powody mogą po zgodzie wyjść na zewnątrz, nazwy nigdy. Lista z reguł stoi na ekranie zawsze i w całości, cokolwiek model pominie.

## 5. Materiał do zgłoszenia CRA

`GET /api/v1/cra-cases/{id}/report-material/{early_warning|notification|final_report}`. Pola idą za przewodnikiem ENISA po Single Reporting Platform 1.1 (2026-09-05); osoba sprawdza je na samej platformie. Każde pole ma stan:

- `recorded`: Aftory to ma, z wartością i rekordem, jeśli jest;
- `missing`: jest na to miejsce w Aftory, ale jest puste;
- `by_person`: Aftory tego nie przechowuje (środki dla użytkowników, wrażliwość, skutki, sprawca) i nie zgaduje.

Wpis w KEV pojawia się tylko, gdy istnieje, bo jego brak nie jest luką w danych.

`cra_draft` v1 układa z zapisanych pól tekst. Tylko dla Administratora i Security Managera, tylko na adapterze lokalnym; adapter zewnętrzny daje `local_only_feature` i nie ma na to zgody. Listę braków pod tekstem i w skopiowanej wersji dodaje ekran z reguł, więc szkic, w którym model pominął brak, też go pokazuje. Szkic nie zapisuje się w sprawie i nigdzie nie jest wysyłany.

## 6. Kontrola tekstu

Wszystkie wcześniejsze kontrole (znaczniki, linki, `state_claim`, identyfikatory i liczby spoza danych, punkt ze źródłem; docs/71, 73, 74, 75) oraz:

| Kod | Co odrzuca |
|---|---|
| `compliance_claim` | „Spełnia wymagania CRA”, „nie trzeba zgłaszać”, „zgłoszenie jest kompletne” |
| `safety_claim` | „Systemy są bezpieczne” |
| `action_claim` | „Powiadomiliśmy klientów”, „raport wysłano”; to, że użytkowników poinformowano, wolno powtórzyć tylko, gdy jest to zapisane |
| `command` | Polecenia do uruchomienia i prośby o zmianę stanu |
| `wrong_count` | Więcej podatnych, nierozstrzygniętych albo naprawionych, niż podają reguły |
| `coverage_claim`, `undecided_claim`, `no_content` | Jak w docs/75, dodatkowo tekst o czytelniku lub zadaniu zamiast o raporcie |

Liczba prawdziwa, ale spoza zacytowanego źródła, nie odrzuca tekstu. Punkt dostaje `review: number_source`, a ekran pokazuje przy nim „sprawdź liczbę”.

## 7. Ekran

- „Podsumowanie raportu” (`/report-summary`) z wyborem czytelnika. Wejścia: raport kampanii, raport floty, podatność i flota.
- „Proponowane kroki” na stronie kampanii i podatności, z linkiem do miejsca, w którym krok się wykonuje.
- „Materiał do zgłoszenia” na stronie sprawy CRA.

EN i PL. Panel AI jest widoczny tylko, gdy funkcja jest włączona i rola na to pozwala.

## 8. Pomiar na małym modelu lokalnym (T-AI-10)

@@MEASURE@@

## 9. API i testy

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.52).

| Zmiana | Uwagi |
|---|---|
| `GET /api/v1/report-briefs/{subject}` | Nowe, każdy członek, bez AI |
| `GET /api/v1/remediation-advice`, `GET /api/v1/campaigns/{id}/remediation-advice` | Nowe, każdy członek, bez AI |
| `GET /api/v1/cra-cases/{id}/report-material/{stage}` | Nowe, każdy członek, bez AI |
| `POST /api/v1/ai/tasks`, `PUT /api/v1/ai/settings` | Funkcje `report_narrative`, `remediation_advice`, `cra_draft`; zgody tylko dla dwóch pierwszych |

| Test | Gdzie | Co sprawdza |
|---|---|---|
| FR-099, FR-100 | `IntegrationTests/ReportingAiTests.FR_099_…`, `FR_100_…`, `UnitTests/ReportingTests` | Liczby zgodne z raportem, trzech czytelników, stała kolejność kroków, brak kroku bez powodu |
| T-AI-01 | `ReportingAiTests.T_AI_01_…`, `CrossTenantSweepTests`, `RouteSecurityTests` | Cudzy raport, kampania i sprawa to 404; role |
| T-AI-06 | `ReportingAiTests.T_AI_06_…`, `ReportingTests` | Nazwy nie wychodzą na zewnątrz; `cra_draft` tylko lokalnie |
| T-AI-07, T-AI-08 | `ReportingAiTests.T_AI_07_…`, `ReportingTests` | Zmyślona liczba, źródło, krok, deklaracja zgodności i wykonanego działania odrzucone; liczba z innego źródła oznaczona |
| T-AI-09 | `ReportingAiTests.T_AI_09_…` | Te same wyniki reguł, raport i stany z AI wyłączonym, działającym i zawodzącym |
| T-AI-10 | `IntegrationTests/LabOllamaTests` | §8 |
| Ekran | `Reporting.test.tsx` | Fakty bez AI, oznaczony punkt, kroki, braki pokazane mimo pominięcia przez model |

## 10. Czego nie ma

- Tekstu AI w raportach PDF, HTML, CSV i pakietach dowodów. Raport zostaje deterministyczny.
- Zapisywania szkiców CRA w sprawie i wysyłki do ENISA lub CSIRT.
- Sprawdzenia, czy zdanie poprawnie łączy prawdziwe liczby i nazwy. Kontrole łapią znane wzorce, nie każdy błąd; dlatego tekst stoi obok faktów z reguł.
- Kroków spoza listy w §4 i priorytetów wyliczanych przez model.
