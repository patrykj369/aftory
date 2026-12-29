# 30. Widok wpływu, szczegóły dowodów i wyjaśnienia (PSCP-025)

[← Agregacja instalacji](29_INSTALLATION_EXPOSURE.md) · [Przepływy UX](04_WORKFLOWS_UX.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-025, do akceptacji w PR. Spełnia FR-034 (lista wpływu filtrowana po produkcie, podatności, kliencie, stanie i czasie; liczby sumują się do zakresu, braki danych pokazane osobno; eksport odpowiada filtrom) i FR-045 (stan z powodem, identyfikatorami wejść, wersją polityki i czasem przeliczenia).

## Znane podatności (PSCP-119)

`GET /api/v1/vulnerabilities` odpowiada na pytanie, od którego zaczyna się praca: co w ogóle zgłoszono dla naszych wydań i czego nikt jeszcze nie ocenił. Wcześniej trzeba było znać identyfikator albo otwierać wydania po kolei.

- **Co trafia na listę**: każdy identyfikator zgłoszony dla wydania przez skaner lub źródło biuletynów albo oceniony przez osobę. Identyfikatory nie są łączone (FR-030): CVE i GHSA tej samej podatności to dwa wiersze, a każdy wskazuje drugi (niżej).
- **Liczniki dotyczą wydań**, nie instalacji, i sumują się do `releases`. Wydanie rozstrzyga tylko zatwierdzona ocena z określonym wynikiem. Brak oceny, wynik „nieznany” i ocena do ponownego przeglądu to „do oceny”. Ustalenie, którego nowszy skan już nie wymienia, nadal się liczy, bo jego brak niczego nie dowodzi.
- **Czego lista nie mówi**: których klientów podatność dotyczy. To liczy tylko silnik dowodów po otwarciu wiersza.
- **Kolejność**: najpierw podatności z wydaniem do oceny, potem znane wykorzystywanie (KEV), wynik EPSS, najwyższa zgłoszona waga i data ostatniego zgłoszenia. KEV i EPSS tylko porządkują listę.
- Filtry: produkt, część identyfikatora, „do oceny”, „z podatnym wydaniem”. Dostęp jak do listy wpływu: wszystkie role, bez zmiany stanu, więc bez wpisu w audycie.
- **Szybkość**: 100 000 ustaleń (5000 podatności, 100 wydań) to około 0,4 s na stronę listy, zmierzone 2026-12-24 w kontenerze testowym z PostgreSQL 17.

## Ta sama podatność pod innym numerem (PSCP-120)

Skaner zgłasza GHSA, a monitoring biuletynów CVE (docs/68). Zespół ocenia jeden numer i widzi, że drugi nadal jest „bez oceny”. FR-030 zabrania łączyć takie rekordy bez potwierdzonej tożsamości, więc Aftory ich nie łączy, tylko pokazuje powiązanie.

- **Skąd powiązanie**: jeden identyfikator jest aliasem drugiego w ustaleniu albo w biuletynie, którego nie wycofano, i organizacja zna oba. Dwa aliasy jednego biuletynu nie są ze sobą powiązane, bo jeden biuletyn może obejmować kilka różnych CVE.
- **Gdzie widać** (pole `linked`): lista podatności, widok wpływu, alert bezpieczeństwa (docs/69) i oceny wydania (docs/24). Obok numeru jest liczba wydań z zatwierdzoną, określoną oceną pod tym numerem. W alercie liczą się tylko wydania z zakresu alertu.
- **Co się nie zmienia**: stany, liczniki, priorytety i oceny. Decyzja pod jednym numerem nie obowiązuje pod drugim, a ekran mówi to wprost.
- **Przeniesienie decyzji**: w ocenach wydania osoba może wypełnić formularz według decyzji pod drugim numerem. Powstaje zwykły szkic z informacją, skąd pochodzi (`assessment:<id>/r<n>` w dowodach). Obowiązuje dopiero po zatwierdzeniu przez Security Managera.

## Potwierdzona tożsamość (PSCP-121, ADR-038)

W widoku wpływu Security Manager albo Administrator może potwierdzić, że powiązany numer to ta sama podatność. Podaje uzasadnienie (10–2000 znaków). Aftory podpowiada tylko pary, które łączy źródło, i samo niczego nie potwierdza.

- **Numer główny**: ten, który ma już istniejąca grupa, w przeciwnym razie CVE, a bez CVE pierwszy alfabetycznie. Nowe oceny, kampanie, komunikaty i sprawy CRA zapisuje się pod nim. Próba oceny pod innym numerem grupy kończy się odmową ze wskazaniem głównego. Dwóch istniejących grup nie da się połączyć (409): trzeba najpierw rozdzielić jedną z nich.
- **Która ocena obowiązuje**: ocena pod numerem głównym rozstrzyga za każdy numer dołączony przed jej zatwierdzeniem. Pozostałe oceny muszą być zgodne. Różne dają „nieznane” z powodem `assessments_disagree`, aż ktoś zatwierdzi nową ocenę. Ocena do przeglądu nie pozwala uznać wydania za naprawione ani niepodatne, ale nie zasłania oceny „podatna”. Przed potwierdzeniem ekran podaje, ile wydań stanie się przez to nieznanych.
- **Co liczy się razem**: stan serwerów i instalacji, lista podatności, oceny wydania, liczniki alertów, kampanie, komunikaty, VEX (jeden wpis na grupę), widok dla klienta, dokumentacja techniczna. Alerty nadal powstają osobno dla każdego biuletynu i produktu.
- **Co się nie zmienia**: zapisane oceny, ustalenia, kampanie i dowody zostają pod swoimi numerami. Zamknięte kampanie są sprawdzane ponownie (docs/35).
- **Cofnięcie**: ta sama rola, też z uzasadnieniem. Każdy numer liczy się znów tylko według własnych ocen, a wpis zostaje w historii i w dzienniku audytu.

API: `GET` i `POST /api/v1/vulnerabilities/{vulnerabilityId}/identity`, `POST /api/v1/vulnerability-identities/{identityId}/revoke`.

## Lista wpływu

`GET /api/v1/exposures?vulnerabilityId=` liczy stan podatności dla każdej instalacji w zakresie (wycofane instalacje są poza zakresem) tym samym algorytmem co widok instalacji (docs/29). Zasady:

- **Zakres** wyznaczają filtry produktu i klienta. `totals` liczą każdy stan w całym zakresie, także zera, i sumują się do `scope`. Filtry stanu (`state`) i czasu (`expiresBefore`) zawężają tylko listę, nigdy liczniki, więc brak danych nie znika w filtrze.
- **Kolejność**: najpierw `affected`, potem stany bez rozstrzygnięcia (`conflict`, `partial`, `unknown`, `stale`, `pending`), na końcu `fixed` i `not_affected`. W obrębie stanu najpierw instalacje, w których podatna biblioteka jest załadowana ([docs/108](108_LIBRARY_USE.md)), potem po identyfikatorze instalacji.
- **Filtr czasu** `expiresBefore` pokazuje wyniki `fixed`/`not_affected`, których ważność kończy się przed podaną chwilą: to te, które wkrótce przestaną być potwierdzone. Stan historyczny („jak było tydzień temu”) zapiszą migawki kampanii i raportów (PSCP-034/035), bo wynik jest liczony przy odczycie.
- **Najpierw instalacje, których to dotyczy** (PSCP-140). Odpowiedź dzieli zakres na `concerned` (instalacje produktów z jakimkolwiek zapisem o tej podatności: ustalenie, ocena, dopasowanie biuletynu, którego nikt nie odrzucił, albo kampania) i `others`, każdą część z własnymi licznikami. Filtr `concerned=true|false` zawęża tylko listę. Ekran zaczyna od pierwszej części, a pod listą w jednej linii podaje liczbę pozostałych, mówi, że brak zapisu nie znaczy „bezpieczna”, i pokazuje je po kliknięciu. Gdy zapisu nie ma nigdzie, ekran pokazuje wszystkie. Stany z liczbą 0 są ukryte, poza „Podatna”.
- **Czy biblioteka działa** (PSCP-166). Każda nierozstrzygnięta instalacja mówi w `libraryUse`, czy podatna biblioteka była załadowana, z powodem i pomiarem; `libraryUse` na poziomie odpowiedzi podaje liczniki, a filtr `libraryUse=` zawęża tylko listę. Nie zmienia stanu ([docs/108](108_LIBRARY_USE.md)).
- **Stronicowanie** kursorem po pozycji na posortowanej liście; jedna odpowiedź ocenia najwyżej 2000 instalacji, flaga `truncated` mówi, gdy zakres jest większy.
- **Eksport** `GET /api/v1/exposures/export` zwraca CSV z wierszami całego zakresu przy tych samych filtrach stanu i czasu, bez stronicowania. Podział na `concerned` go nie zawęża, więc w pliku nie brakuje żadnej instalacji. Komórki zaczynające się od `=`, `+`, `-`, `@` dostają apostrof (ochrona przed wstrzyknięciem formuł), reszta według RFC 4180.

## Ślad dowodowy

`GET /api/v1/evidence/{id}` zwraca jedną obserwację z walidacją, rozpoznaniem wydania (z powodami i algorytmem), rewizją zaufania źródła i polityki oraz nazwą, typem i stanem źródła. Każdy identyfikator wejścia z wyniku węzła, instalacji lub listy wpływu prowadzi tutaj. Dostęp mają wszystkie role tenanta (wyjaśnialność dla każdego, kto widzi wynik); pełna lista zdarzeń źródła pozostaje dla administratora i Security Managera. Ładunek zdarzenia nie jest zwracany.

`GET /evaluations/{id}` zwraca od PSCP-035 ocenę instalacji zapisaną w raporcie kampanii ([docs/36](36_CAMPAIGN_REPORTS.md)). Wyniki bieżące nie są zapisywane: każdy sam niesie wejścia, rewizję polityki i czas.

## Interfejs

- **Podatności** (`/vulnerabilities`) zaczynają się od listy znanych podatności; wpisywany identyfikator od razu ją zawęża, a wiersz otwiera listę wpływu (adres z `?vulnerabilityId=`, działa też „wstecz”): identyfikator, produkt, klient; zdanie „N instalacji w zakresie: X rozstrzygniętych, Y z brakującymi informacjami”; liczniki w dwóch grupach (rozstrzygnięte i brakujące informacje), które filtrują listę; wiersz z klientem, produktem, środowiskiem, stanem z powodem słowami, liczbą luk i ważnością; eksport CSV.
- **Dowód** (`/evidence/{id}`): co zaobserwowano, jak oceniono, z jakiego źródła; ostrzeżenie, gdy źródło nie jest już aktywne.
- Panel „Narażenie na podatność” w instalacji prowadzi do listy wszystkich instalacji i do dowodów każdego węzła.

## Ograniczenia

- Liczone na żądanie: przy dużej flocie (powyżej 2000 instalacji w zakresie) trzeba zawęzić filtrem. Materializacja wyników przyjdzie z kampaniami.
- Kampanie z zakresem, nowymi instalacjami i zadaniami: zrobione w PSCP-030, [docs/31](31_CAMPAIGNS.md).
- Listy produktów i klientów w filtrach pokazują pierwszą stronę słowników.
