<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 104. Uprawnienia do wybranych produktów (PSCP-149)

[← Tożsamość i tenant](17_IDENTITY_TENANCY.md) · [Threat model](47_THREAT_MODEL.md) · [Zespoły](101_TEAMS_ESCALATION.md)

Rola mówi, co wolno zrobić. Ograniczenie do produktów mówi, przy czym. Członek z ograniczeniem widzi i zmienia tylko wybrane produkty. Potrzebują tego firmy z podwykonawcami, z działami o osobnej tajemnicy i z klientami, którzy nie mogą wiedzieć o sobie nawzajem.

Obietnica musi być szczelna. Ograniczenie, które ukrywa listę, a przepuszcza ten sam rekord w wyszukiwarce, raporcie albo eksporcie, jest gorsze niż jego brak, bo ktoś mu zaufa. Zespół (docs/101) to co innego: mówi, kto odpowiada za produkt, i niczego nie ukrywa.

## 1. Zasady

Właściciel przyjął propozycje z projektu 2026-12-26.

1. **Zakres członka.** Tabela `member_products` (organizacja, osoba, produkt). Brak wierszy znaczy „wszystkie produkty”, więc konta sprzed tej zmiany działają jak dotąd. Administrator nigdy nie ma ograniczenia, bo zarządza zakresem. Nadanie komuś roli administratora zdejmuje ograniczenie na stałe. Pusta lista jest odrzucana, bo mogłaby znaczyć „nic” albo „wszystko”.
2. **Zakres działa od następnego żądania**, także w otwartej sesji i w osobistych tokenach API. Token ma zakres właściciela z chwili użycia, nie z chwili utworzenia.
3. **Cudzy produkt wygląda jak nieistniejący.** Rekord spoza zakresu daje 404, tak samo jak losowy identyfikator. Na listach, w licznikach, wyszukiwarce, raportach i eksportach go nie ma.
4. **To, co dotyczy całej organizacji, jest zamknięte.** Takie operacje dają 403 i wpis w audycie. Które to są, mówi kolumna „Ograniczony do produktów” w macierzy docs/47 §7. Nowa ścieżka jest zamknięta, dopóki ktoś jej świadomie nie otworzy (`WithinProducts()`).
5. **Praca w tle** (korelacja, alerty, przepływy) działa bez ograniczenia. Odbiorca, który nie może zobaczyć produktu, nie dostaje o nim wiadomości, a historia alertu mówi, że go pominięto (stan `outside_products`). Jeżeli po takim pominięciu nie zostaje nikt, alert dostają administratorzy i Security Managerowie, którzy widzą ten produkt.

| Pytanie | Decyzja |
|---|---|
| Klient ma dwa produkty, a osoba widzi jeden | Widzi klienta i jego instalacje tego produktu, bez wzmianki o reszcie |
| Podatność dotyczy produktów w zakresie i poza nim | Widzi tylko części w zakresie, a ekran mówi, że to nie jest cała organizacja |
| Dziennik audytu | Tylko dla osób bez ograniczenia |
| Grupy z IdP | Reguła może dawać zakres, tak jak rolę |

## 2. Skąd bierze się zakres

- **Członkowie.** Administrator wybiera „Zmień dostęp” przy osobie i zaznacza produkty (`PUT /tenant/members/{userId}/products`). Audyt: `membership.products_changed`.
- **Zaproszenie** może nieść zakres od razu, więc osoba ani przez chwilę nie widzi więcej.
- **Grupy z IdP.** Reguła może mieć listę produktów. Zakresy pasujących reguł się sumują. Reguła bez listy nie poszerza zakresu z innej reguły: przypadkowe członkostwo w szerokiej grupie nie otwiera wszystkiego. Osobie z mapowania nie zmienia się zakresu ręcznie (409).

Nowy produkt nie dołącza się do niczyjego zakresu. Dodaje go administrator.

## 3. Jak to jest sprawdzane

`MemberContext` czyta zakres razem z członkostwem i zapisuje go w `TenantScope`. Stamtąd trafia w dwa miejsca:

- **Filtr EF** dokłada warunek na produkt do każdego zapytania o tabelę z produktem.
- **Baza** (RLS) sprawdza to samo niezależnie. Ustawienie sesji `aftory.products` ma wartość `all` albo listę identyfikatorów. Polityka `product_scope` jest typu RESTRICTIVE, więc zawęża izolację organizacji, a nigdy jej nie poszerza. Sesja bez ustawienia nie widzi żadnego produktu. Zapis poza zakres odrzuca `WITH CHECK`.

Każda tabela organizacji ma opis w `ProductScopes`. Test porównuje opis ze schematem i z politykami w bazie, więc nowa tabela bez opisu nie przechodzi.

| Rodzaj | Ile tabel | Co widzi osoba z ograniczeniem |
|---|---|---|
| Ma produkt wprost | 12 | Wiersze swoich produktów |
| Dziedziczy produkt | 45 | Jak wyżej. Kolumnę `product_id` wypełnia wyzwalacz `<tabela>_product` z rekordu nadrzędnego, więc nie da się jej podać z zewnątrz, a polityka nie łączy tabel |
| Powiązana | 7 | Wiersz, do którego prowadzi widoczny rekord: klient z instalacją swojego produktu, podatność znaleziona w swoim produkcie, działanie z katalogu |
| Tylko bez ograniczenia | 10 | Nic: audyt, zaproszenia, mapowanie grup, plany całej firmy, zgłoszenia podatności, linki i pakiety dla klientów, importy instalacji |
| Wspólna | 34 | To samo co inni. Każda ma w kodzie powód, na przykład zasady dowodów, które są jedne dla wszystkich |

## 4. Wyjątek w kodzie

`TenantScope.WholeOrganisation()` zdejmuje zakres na jeden krok. Miejsca użycia przypina `CrossTenantInventoryTests`. Są dwa:

| Miejsce | Po co | Dlaczego nic nie zdradza |
|---|---|---|
| `ReleaseAssessments.ReviseOnceAsync` | Podatność ma jeden rekord na organizację. Osoba może oceniać identyfikator, który dotąd znają tylko cudze produkty | Odpowiedź jest taka sama, czy rekord już był, czy powstał teraz |
| `CompanyPlanner.ApproveAsync` (PSCP-172) | Zapis zatwierdzonego planu jednej kampanii w `company_plans`, które należą do całej organizacji | Osoba tylko dopisuje to, co sama widziała i zatwierdziła. Zadania powstają wcześniej, w jej zakresie |

## 5. Co widzi osoba z ograniczeniem

- Pod nagłówkiem ekranu stoi „W Twoich produktach: …” z informacją, że liczby, listy i raporty nie obejmują reszty organizacji.
- Menu nie prowadzi do ekranów całej organizacji. Wejście z adresu pokazuje wyjaśnienie, kto może to zmienić.
- Przegląd nie ma źródeł i zadań w tle, a licznik zgłoszeń jest pusty: należą do całej organizacji.
- Zapisany raport o instalacjach dotyczy zawsze wskazanego produktu z zakresu. Raport całej organizacji jest niedostępny.
- Odpowiedź asystenta AI przygotowana przy szerszym zakresie jest wstrzymana, gdy zakres się zwęził.
- Wspólne rejestry (zasady dowodów, zespoły) można czytać, ale nie zmieniać. Osoba na dyżurze może wskazać zastępstwo.
- Opis zespołu i notatka przy zasadach dowodów są puste. To wolny tekst, w którym mogą paść nazwy innych produktów.
- Nie dodaje produktów ani klientów, nie importuje instalacji i nie zatwierdza planu całej firmy.
- Może zmierzyć wersję na serwerze swojej instalacji. Plik narzędzia nie należy do żadnej organizacji i jest dla wszystkich ten sam (PSCP-164, [docs/39](39_OPERATOR_MEASUREMENT.md)), a wynik wysyła token źródła, nie ta osoba.

## 6. Ograniczenia

- **409 przy zajętym identyfikatorze.** Kto spróbuje dodać instalację pod identyfikatorem zajętym przez ukryty rekord, dowie się, że jest zajęty. Identyfikatory są jedne na organizację.
- **Nazwy zespołów, osób i reguł alertów** są widoczne. Nie należy wpisywać w nie nazw produktów, które mają pozostać tajne.
- **„Nieznane” zamiast pewnej odpowiedzi.** Gdy na serwerze stoi wydanie innego produktu, osoba z ograniczeniem może zobaczyć stan „nieznane” tam, gdzie ktoś bez ograniczenia widzi rozpoznane wydanie. Aftory nie mówi jej wtedy, że coś ukrywa.
- **To, co już wyszło**, zostaje na zewnątrz: pobrany raport albo wysłany e-mail nie znika po zwężeniu zakresu.
- **RLS chroni przed zapomnianym filtrem**, nie przed kodem, który sam ustawi `aftory.products` na `all` (jak w docs/17 §4).

## 7. Testy

| Co | Plik |
|---|---|
| Osoba z jednym produktem pyta każdą ścieżkę API o każdy rekord pozostałych produktów. Odpowiedź musi być taka jak dla losowego identyfikatora, a w żadnej treści nie może paść ukryta nazwa ani identyfikator. Ścieżki pochodzą z działającej aplikacji, więc nowa jest sprawdzana od razu, a nieopisany parametr przerywa test | `tests/IntegrationTests/ProductPermissionLeakTests.cs` |
| Aktualizacja działającej bazy: po cofnięciu i ponownym wykonaniu migracji każdy wiersz ma ten sam produkt, a reszta wiersza się nie zmienia | `tests/IntegrationTests/ProductPermissionLeakTests.cs` |
| Opis tabel kontra schemat, polityki i wyzwalacze; sama baza bez filtra EF; token API; reguły administratora; zaproszenia; grupy z IdP; odpowiedzi AI | `tests/IntegrationTests/ProductPermissionTests.cs` |
| Alert pomija osobę spoza produktu i mówi o tym w historii | `tests/IntegrationTests/AlertTests.cs` |
| Kolumna „Ograniczony do produktów” w macierzy zgodna z aplikacją | `tests/IntegrationTests/RouteSecurityTests.cs` |
| Zakres z kilku reguł IdP | `tests/UnitTests/IdpRoleMappingRulesTests.cs` |
| Ekrany: wybór produktów, komunikat o zakresie, zamknięte ekrany, przewodniki | `Members`, `IdpMapping`, `App` i `guide` w `src/Web/src` |
