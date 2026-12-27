# 21. Klienci, instalacje, węzły i topologia (PSCP-012)

[← Import SBOM](20_SBOM_IMPORT.md) · [Rejestr produktów](19_PRODUCT_REGISTRY.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-012, do akceptacji w PR. Spełnia FR-020, FR-021, FR-022 i FR-024. Import CSV (FR-023): [docs/22](22_CSV_IMPORT.md).

## Model

| Jednostka | Tożsamość (niezmienna) | Zmienne pola | Cykl życia |
|---|---|---|---|
| Klient | `externalId` unikalny w tenancie | nazwa (może być pseudonimem), odnośnik CRM | `active` → `archived` (z powodem) |
| Instalacja | `externalId` unikalny w tenancie, klient, produkt | środowisko, opiekun instalacji (`processOwnerRef`: zespół lub rola) | `active` → `withdrawal_pending` → `decommissioned`, powrót przez `reinstate` |
| Węzeł | `externalId` unikalny w instalacji, instalacja | typ, rola w topologii | jak instalacja |
| Potwierdzenie topologii | rewizja w instalacji | brak, rekord niezmienny | nowe potwierdzenie = nowa rewizja |

Każda zmiana trafia do historii `installed_base_events` (co, kto, kiedy, powód, dowód, zmienione pola) oraz do audytu. Zmiany zakresu publikują w outbox `installation.scope_changed`, z którego skorzystają ekspozycja i kampanie (PSCP-024/030).

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Wycofanie bez dowodu | Status `withdrawal_pending`, jednostka **zostaje w zakresie** kampanii. Dopiero wycofanie z dowodem (`evidence`: protokół, zgłoszenie, pismo) daje `decommissioned` i wyjście z zakresu | FR-024: niepotwierdzone wycofanie nie usuwa jednostki z zakresu |
| Powód | Wymagany przy archiwizacji, reaktywacji, wycofaniu i przywróceniu (1–500 znaków) | FR-024, ślad decyzji |
| Usuwanie | Brak. Triggery odrzucają DELETE i TRUNCATE na klientach, instalacjach, węzłach, potwierdzeniach i historii, a UPDATE kolumn tożsamości (`external_id`, rodzic, `created_*`) | ADR-005, historia nie może zniknąć nawet przy błędzie aplikacji |
| Stan topologii | `unconfirmed` (brak potwierdzenia), `expired` (`validUntil` minął), `incomplete` (węzeł w zakresie nie jest w ostatnim potwierdzeniu albo nie został żaden węzeł), `confirmed`. `blocksFixConfirmation` jest prawdą dla wszystkiego poza `confirmed` | FR-022. Liczone przy odczycie z bieżącego czasu, więc wygaśnięcie nie wymaga zadania w tle |
| Węzeł wycofany po potwierdzeniu | Nie psuje potwierdzonego zakresu (wycofanie ma dowód). Węzeł dodany po potwierdzeniu daje `incomplete` | Nowy węzeł to nieznana wersja, wycofany nie biegnie |
| Walidacja potwierdzenia | Nieznany lub wycofany węzeł, powtórzony identyfikator, `confirmedAt` w przyszłości (ponad 5 min) lub bez strefy, `validUntil` ≤ `confirmedAt` albo już minione → 400 z polami. To samo potwierdzenie co ostatnie → 200, bez nowej rewizji | Jawne błędy zamiast cichego pominięcia; idempotencja pod import CSV |
| Archiwizacja klienta | Odrzucona (409), dopóki ma instalacje w zakresie | Klient bez instalacji w zakresie nie zniknie z kampanii przez przypadek |
| Rodzic zarchiwizowany | Nowa instalacja wymaga aktywnego klienta i produktu; nowy węzeł i potwierdzenie wymagają instalacji nie wycofanej (409) | Spójność zakresu |
| Współbieżność | Blokady wierszy: tworzenie instalacji trzyma klienta i produkt `FOR SHARE`, archiwizacja klienta `FOR UPDATE`; węzły i potwierdzenia trzymają instalację, wycofanie instalacji `FOR UPDATE`. Kolejność zawsze instalacja → węzeł | Brak wyścigu „archiwizacja vs nowa instalacja” i zakleszczeń |
| Izolacja | Klucze obce przez `(tenant_id, id)`, filtr tenanta, obcy zasób → 404, obcy produkt przy tworzeniu instalacji → 400 „No such product” | ADR-007, T-SEC-01 |
| Dane osobowe | Nazwa klienta może być pseudonimem, opiekun instalacji to odnośnik do zespołu lub roli, nie profil osoby | docs/07, minimalizacja |
| Źródło potwierdzenia | `customer-confirmation`, `operator-inventory`, `integration` (pisownia z łącznikiem jak w szablonie CSV) | Zgodność z `contracts/csv/columns.v1.json` |

## API

Kontrakt `1.0.0-draft.6`, tag „Installed base”: `/customers` (lista, tworzenie, odczyt, zmiana, archive/reactivate, history), `/installations` (lista z filtrami `customerId`, `productId`, `includeDecommissioned`, tworzenie, odczyt, zmiana, decommission/reinstate, history, nodes, topology-observations), `/nodes/{id}` (odczyt, zmiana, decommission/reinstate). Odczyt: wszystkie role. Zapis: Administrator, Security Manager, Operator.

## UI

Pozycja nawigacji „Instalacje”: lista instalacji ze stanem topologii, lista klientów, dodawanie klienta. Klient: instalacje (z wycofanymi), dodanie instalacji, ustawienia, archiwizacja z powodem, historia. Instalacja: topologia ze słownym wyjaśnieniem blokady, brakujące węzły, formularz potwierdzenia (węzły w zakresie zaznaczone), węzły z wycofaniem i przywróceniem, wycofanie instalacji, historia. Na telefonie tabele układają się w karty.

## Dodawanie ręczne krok po kroku (PSCP-162)

Uwaga właściciela z 2026-12-26: podstawą ma być formularz, a import z pliku opcją, bo wiele firm robi instalacje rzadko i uzupełnia dane stopniowo.

| Temat | Decyzja |
|---|---|
| Wejście | `/installations/new`: „Pierwsze kroki”, główny przycisk na liście instalacji, strona klienta. Import z pliku stoi obok jako druga droga |
| Kroki | Klient (z listy albo nowy), instalacja (produkt, środowisko), serwery. Każdy krok zapisuje się od razu istniejącym API, a adres (`?customerId=`, `?installationId=`) mówi, gdzie osoba skończyła, więc można wyjść i wrócić |
| Co jest wymagane | Nazwa klienta i produkt. Serwery i opiekun mogą poczekać |
| Identyfikatory | Podpowiadane z nazwy, zawsze widoczne i do zmiany przed zapisem, bo potem są niezmienne |
| Pełna lista serwerów | Osobne, domyślnie puste pole. Dopiero jego zaznaczenie zapisuje potwierdzenie listy wraz ze źródłem. Samo wpisanie serwerów niczego nie potwierdza (FR-022) |
| Odmowa w połowie | Zapisane serwery znikają z formularza, zostaje ten z błędem, więc ponowienie nie wysyła ich drugi raz |
| Braki | „Do uzupełnienia” na stronie instalacji: brak serwerów, lista niepotwierdzona, brak opiekuna, każde z drogą do uzupełnienia |
| Zmiana później | „Edytuj dane” (środowisko, opiekun) i „Edytuj” przy serwerze (typ, rola). Klient, produkt i identyfikatory zostają niezmienne |

## Wersja podana ręcznie (PSCP-163)

Uwaga właściciela z 2026-12-26: dokładną wersję działającą na serwerze klienta musi dać się też wpisać, bo pomiar nie wszędzie jest od razu możliwy.

| Temat | Decyzja |
|---|---|
| Co się zapisuje | Przy węźle: zarejestrowane wydanie produktu tej instalacji albo wersja własnymi słowami (do 100 znaków), opcjonalnie data instalacji, do tego kto i kiedy wpisał. Każda zmiana i wyczyszczenie trafia do historii (`version_declared`) i do audytu |
| Czym nie jest | Dowodem (FR-043). Silnik węzła, ekspozycja, luki, kampanie i raporty jej nie czytają, a zapis nie publikuje zdarzenia. Pilnuje tego test: stan, ekspozycja i luki są takie same przed wpisaniem i po nim |
| Podpowiedź | `affectedBy`: podatności, których zatwierdzona ocena mówi, że podane wydanie jest podatne. Ekran pokazuje „Może być podatna” tylko tam, gdzie nie ma potwierdzonego pomiaru. Brak podpowiedzi nie znaczy „bezpieczna”, więc ekran nic wtedy nie obiecuje |
| Porównanie | `comparison` liczy serwer względem bieżącej potwierdzonej obserwacji: `not_measured`, `same`, `different`, `not_comparable` (wersja własnymi słowami) |
| Wersja spoza rejestru | Nie jest dopasowywana do wydania po nazwie, bo dwa buildy mogą mieć tę samą etykietę (T-REG-01) |
| Gdzie | Krok „Serwery” w `/installations/new` i „Podaj wersję” przy serwerze na stronie instalacji |

API (`1.0.0-draft.77`): `PUT /nodes/{id}/declared-version` (pusty obiekt czyści), `GET /installations/{id}/declared-versions`. Import z pliku nie ma jeszcze kolumny na wersję.

## Poza zakresem

- Import CSV z podglądem i mapowaniem: PSCP-013.
- Użycie `blocksFixConfirmation` przy potwierdzaniu poprawki: PSCP-023/024 i kampanie (PSCP-034).
- Obserwacje topologii z integracji (źródło `integration` przez tożsamość integracji): PSCP-020.
