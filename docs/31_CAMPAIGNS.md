# 31. Kampanie: zakres, docelowe wydanie i zadania (PSCP-030)

[← Widok wpływu](30_IMPACT_VIEW.md) · [Model domeny](05_DOMAIN_MODEL.md) · [Przepływy UX](04_WORKFLOWS_UX.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-030, do akceptacji w PR. Spełnia FR-060 (kampania dla podatności i produktu, zakres z rewizjami, wykluczenia z powodem, nowe instalacje sygnalizowane) i FR-061 (zadania analizy, kontaktu, aktualizacji i weryfikacji z właścicielem, terminem i statusem). Część „nowa instalacja sygnalizowana” z T-CAM-02 jest pokryta; raport ze snapshotem opisuje [docs/36](36_CAMPAIGN_REPORTS.md).

## Zasada

Kampania koordynuje pracę, ale nigdy nie ustala stanu bezpieczeństwa. Stan każdej instalacji w kampanii jest liczony przy odczycie tym samym algorytmem co widok instalacji i lista wpływu (docs/29, docs/30). Status kampanii (`open`, `verified_closed`, `closed_with_exceptions`, `closed_without_scope`, `reopened`) jest statusem przepływu pracy. Zamknięcie i ponowne otwarcie opisuje [docs/35](35_CAMPAIGN_CLOSURE.md). Zakończenie zadania nie jest dowodem.

## Tworzenie

`POST /api/v1/campaigns` z produktem, identyfikatorem podatności i prowadzącym (`ownerRef`), opcjonalnie z tytułem, terminem, docelowym wydaniem i listą instalacji.

- **Zakres domyślny**: wszystkie instalacje produktu, które nie są wycofane, niezależnie od stanu (WF-03 krok 3). Lista `installationIds` może go zawęzić, ale tylko do instalacji tego produktu. Instalacje pominięte przy tworzeniu są od razu widoczne jako nowe.
- **Podatność** musi być znana organizacji (z importu wyników skanera albo z oceny). Nieznany identyfikator daje 400.
- **Jedna trwająca kampania** (`open` lub `reopened`) na produkt i podatność. Wymusza to unikalny indeks częściowy w bazie; druga próba daje 409.
- **Docelowe wydanie** musi być wydaniem tego produktu z zatwierdzoną oceną `fixed` albo `not_affected` dla tej podatności. Można je ustawić później przez `PATCH`, a `""` je czyści.

Kampania ma dokładnie jeden temat: podatność albo zatwierdzony znany problem (`knownIssueId`, PSCP-178 i 179). Baza pilnuje tego warunkiem. Dla znanego problemu zakres domyślny pomija instalacje, które mają potwierdzone niespełnienie warunku technicznego ([docs/114](114_KNOWN_ISSUES.md) §14). `POST /campaigns/{id}/scope/target` ustawia docelowe wydanie wskazanych instalacji, które ma pierwszeństwo przed celem kampanii ([docs/116](116_PATCH_STRATEGY.md) §8).

## Zakres w rewizjach

Każda zmiana zakresu to nowa rewizja (`scopeRevision`) i jeden wpis w historii `campaign_scope_events`. Historia jest tylko do dopisywania, co wymuszają wyzwalacze bazy na `UPDATE`, `DELETE` i `TRUNCATE`.

- `POST /campaigns/{id}/scope/include` dołącza instalacje produktu: nowe albo wcześniej wykluczone. Wycofanej instalacji nie można dołączyć.
- `POST /campaigns/{id}/scope/exclude` wyklucza instalacje z wymaganym powodem. Wykluczone zostają na liście z powodem i czasem; można je dołączyć ponownie.
- Obie operacje wymagają `scopeRevision`, którą widział użytkownik. Nieaktualna rewizja daje 409 i nic nie zmienia. Operacja, która nic nie zmienia, nie tworzy rewizji.
- `GET /campaigns/{id}/scope-history` zwraca ostatnie 100 rewizji: akcję, instalacje, powód, autora i czas.

## Nowe instalacje

Instalacja produktu, która nie jest wycofana i nie ma decyzji w kampanii (ani dołączona, ani wykluczona), jest pokazana w `newInstallations` razem z jej bieżącym stanem. Zostaje tam, dopóki ktoś jej nie dołączy albo nie wykluczy. Sygnał nie znika sam z czasem, więc żadna nowa instalacja nie wypada z pola widzenia.

## Szczegóły kampanii

`GET /campaigns/{id}` zwraca kampanię, docelowe wydanie, wydania, które mogą być docelowe (`targetCandidates`, PSCP-117), liczniki stanów instalacji w zakresie (z zerami), wiersze zakresu z powodem dołączenia i rewizją, wykluczone, nowe instalacje, zadania oraz algorytm, rewizję polityki i czas obliczenia. Wszystkie role tenanta mogą czytać; zmiany wymagają roli administratora, Security Managera albo operatora. Każda zmiana trafia do audytu, a utworzenie i zmiana zakresu dodatkowo do outboxa (`campaign.created`, `campaign.scope_changed`).

## Zadania

`POST /campaigns/{id}/tasks` tworzy zadanie typu `analysis`, `contact`, `update` albo `verification`, z tytułem, opcjonalną instalacją (musi być w zakresie), właścicielem i terminem. `PATCH /campaign-tasks/{id}` zmienia status (`open`, `in_progress`, `done`, `failed`, `cancelled`), wynik, właściciela i termin.

- `done` i `failed` wymagają opisu wyniku.
- Zadania `done`, `failed` i `cancelled` są ostateczne: kolejna zmiana daje 409. Ponowną próbę zapisuje się jako nowe zadanie.
- Zadania z planu weryfikacji (PSCP-031–033) dołączą do tej samej listy.

## Interfejs

- **Kampanie** (`/campaigns`): lista z tytułem, podatnością, produktem, prowadzącym, statusem, zakresem („N w zakresie, M wykluczonych”), otwartymi zadaniami i terminem. Formularz „Rozpocznij kampanię” dla ról z prawem zapisu objaśnia zakres domyślny. Lista wpływu podatności (docs/30) ma link, który otwiera formularz z wypełnioną podatnością i produktem.
- **Kampania** (`/campaigns/{id}`):
  - Fakty: status, prowadzący, termin, docelowe wydanie (z wyborem wydania i zasadą jego ważności) i rewizja zakresu.
  - Panel nowych instalacji z przyciskami „Dołącz” i „Wyklucz”.
  - Instalacje w zakresie z licznikami rozstrzygniętych stanów i brakujących informacji, stanem z powodem słowami, lukami i ważnością. Każda instalacja ma „Wyklucz” z polem powodu.
  - Wykluczone z powodem i „Dołącz ponownie”.
  - Zadania z „Rozpocznij”, „Zakończ” (wynik wymagany) i „Anuluj zadanie”.
- Konflikt rewizji odświeża widok i mówi, co się stało.

## Ograniczenia

- Stany są liczone przy odczycie dla najwyżej 2000 instalacji w zakresie. Migawki do raportu i zamknięcia przychodzą w PSCP-034/035.
- Zamknięcie, wyjątki, komunikacja i ponowne otwarcie: zrobione w PSCP-034, [docs/35](35_CAMPAIGN_CLOSURE.md). Plan weryfikacji i zadania z planu: PSCP-031–033. Raport: PSCP-035.
- Lista kampanii pokazuje 500 najnowszych.
- Katalog działań i pokrycie luk kampanii: zrobione w PSCP-031, [docs/32](32_ACTION_CATALOG.md).
- Obliczenie planu z wyjaśnieniem: zrobione w PSCP-032, [docs/33](33_PLAN_SOLVER.md).
- Ekran planu i zatwierdzanie zadań z planu: zrobione w PSCP-033, [docs/34](34_PLAN_APPROVAL.md). Zadania z planu mają znacznik „z planu”.
