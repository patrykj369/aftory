<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 115. Ścieżki aktualizacji: czy klient może przejść na nowe wydanie (Upgrade Intelligence)

[← Znane problemy](114_KNOWN_ISSUES.md) · [Strategia poprawek →](116_PATCH_STRATEGY.md) · [Cykl życia wydań](42_RELEASE_LIFECYCLE.md) · [Klienci i instalacje](21_INSTALLED_BASE.md) · [Import](22_CSV_IMPORT.md) · [Decyzje, ADR-048](09_DECISIONS_RISKS.md)

**Status: zbudowane** w PSCP-182 i PSCP-184–188, czeka na odbiór PR przez właściciela. Kierunek: decyzja właściciela z 2026-12-30 ([docs/16](16_DECISION_RECORD.md) §6g). Wymagania FR-113–121, testy T-UP-01–09. Różnice wobec pierwszej wersji opisu wymienia §15.

## 1. Po co

Dziś Aftory mówi: „ta instalacja działa na podatnym wydaniu, poprawka jest w 5.1”. Nie mówi, że klient ma bazę danych, której 5.1 nie obsługuje, i że z 4.0 trzeba najpierw przejść na 4.6.

Przykład, który obszar ma rozwiązać. Poprawka bezpieczeństwa jest w 5.1 i wymaga nowszego środowiska uruchomieniowego. Aftory wskazuje:

1. kto może przejść od razu,
2. kto musi przejść przez wydanie pośrednie,
3. kto musi najpierw zmodernizować środowisko,
4. dla kogo brakuje danych i jakich,
5. dla kogo nie ma potwierdzonej ścieżki,
6. co po kolei trzeba zrobić w każdym przypadku.

Obowiązkowe przystanki i kontrola wymagań przed aktualizacją są znane z innych produktów, na przykład z [GitLab](https://docs.gitlab.com/update/upgrade_paths/) i [Replicated](https://docs.replicated.com/vendor/releases-about). Nie nazywamy ich wyróżnikiem. Wartość Aftory leży w połączeniu ich z dowodem, co naprawdę działa u klientów, dla produktu dostarczanego w dowolny sposób.

## 2. Granice

- **Aftory analizuje i planuje. Nie wykonuje aktualizacji**, nie uruchamia poleceń, nie migruje baz i nie dystrybuuje plików. ADR-002 i ADR-010 zostają bez zmian.
- **Zgodność z wymaganiami nie jest gwarancją.** Stałe zdanie na ekranie i w każdym eksporcie: „Instalacja spełnia wymagania zapisane przez producenta. To nie gwarantuje powodzenia aktualizacji”.
- **Ścieżka jest potwierdzona, gdy ktoś ją dopuścił.** Aftory nie wnioskuje z numerów wersji, że przejście jest możliwe.
- Rdzeń nie zna nazw technologii. `postgresql` czy `dotnet` to wpisy organizacji, nie kod.

## 3. Co wykorzystujemy

| Potrzeba | Istniejący mechanizm | Zmiana |
|---|---|---|
| Co działa | `NodeEvaluator`, stan `verified_observation` ([docs/28](28_NODE_ENGINE.md)) | Bez zmian |
| Kanały, LTS, EOL, wydanie zalecane | Polityka cyklu życia ([docs/42](42_RELEASE_LIFECYCLE.md)) | Tylko odczyt. LTS to kanał, niestandardowy wariant produktu też |
| Wydanie docelowe z poprawką | Zatwierdzone oceny i cel kampanii | Tylko odczyt |
| Rewizje i `If-Match` | Wzór z docs/42 | Ten sam wzór dla nowej polityki |
| Porównanie wersji składników | `PackageVersions` (SemVer, liczby z kropkami) | Użyć ponownie; nierozstrzygalne daje „nie wiadomo” |
| Symulacja bez zapisu | Próba alarmowa ([docs/100](100_DRILL.md)) | Ten sam wzór |
| Dane z arkusza i CMDB | Import i `installed-base` ([docs/22](22_CSV_IMPORT.md), [docs/62](62_INSTALLED_BASE_SYNC_RELEASE_DISCOVERY.md)) | Czwarty rodzaj pliku |
| Zadania i eksport | Zadania kampanii, generatory CSV, HTML i PDF | Bez nowego systemu zadań |

Model wymagań, przejść i danych o środowisku powstał od nowa. Reszta korzysta z tego, co było.

## 4. Dane o środowisku instalacji (PSCP-182)

**Słownik składników** jest wspólny dla organizacji: klucz (`postgresql`), nazwa, rodzaj (`os`, `database`, `runtime`, `service`, `other`) i sposób porównania wersji (`semver`, `dotted`, `listed`). `listed` znaczy: porównujemy tylko z listą, bez kolejności. Ze słownika korzystają też warunki znanych problemów.

**Fakt** mówi: ta instalacja albo ten serwer ma ten składnik w tej wersji.

| Pole | Zasada |
|---|---|
| `installationId`, opcjonalnie `nodeId` | Baza danych zwykle należy do instalacji, system operacyjny do serwera |
| `componentKey`, `value` | Wersja do 100 znaków. Osobna wartość „nie ma tego składnika” |
| `origin` | `source` (autoryzowane źródło), `import`, `manual` |
| `observedAt`, `recordedAt`, `recordedBy` | Czas obserwacji nigdy nie jest wymyślany; gdy nieznany, liczy się czas zapisu i ekran to mówi |

Fakty są tylko do dopisywania. Nowy zastępuje poprzedni, historia zostaje.

**Klasa faktu** liczy się na odczycie:

| Klasa | Kiedy |
|---|---|
| `confirmed` | Z aktywnego źródła w jego zakresie i w okresie ważności |
| `declared` | Wpisany ręcznie albo z importu, w okresie ważności |
| `stale` | Po okresie ważności. Domyślnie 30 dni dla źródła i 365 dla danych ręcznych, do zmiany w ustawieniach |
| `conflicting` | Dwa ważne fakty tej samej klasy z różnych źródeł podają różne wersje. Wpis ręczny i import to jeden głos: liczy się późniejszy |
| `unknown` | Brak faktu |

Potwierdzony fakt ma pierwszeństwo przed podanym ręcznie, a rozbieżność widać na ekranie.

**Źródła bez nowej telemetrii.** Istniejące SDK i kolektory się nie zmieniają. Autoryzowane źródło, na przykład CMDB albo skrypt producenta, wysyła fakty przez API swoim poświadczeniem. Aftory nie skanuje sieci klienta. Jest tylko klucz ze słownika i wersja. Wersja przyjmuje litery, cyfry, spacje i znaki `. _ + ~ ( ) -`, więc adresy, ścieżki i parametry połączeń są odrzucane. Filtr patrzy na znaki, nie na sens: samej nazwy komputera nie rozpozna.

Fakt o środowisku nie jest dowodem działającego wydania. Nigdy nie zmienia stanu podatności, oceny floty ani zamknięcia kampanii.

## 5. Polityka aktualizacji produktu (PSCP-184)

Jedna rewizja na produkt, zapis z `If-Match`. Zapisują Administrator i Menedżer bezpieczeństwa i jest to zatwierdzenie, jak w docs/42. Wydania są wskazywane identyfikatorem, nigdy tekstem wersji.

**Wymagania wydania:**

| Element | Znaczenie |
|---|---|
| `componentKey` i zakres | Od podanej wersji włącznie, poniżej podanej wersji bez niej, albo lista wersji |
| `anyOf` | Grupa zamienników, np. PostgreSQL od 15 albo SQL Server od 2019. Bez dowolnych wyrażeń logicznych |
| `appliesTo` | Cała instalacja albo serwery o podanej roli |
| Stan opisu | `complete` albo `incomplete`. Tylko osoba może uznać listę za kompletną. Pusta lista bez tej decyzji to „nie wiadomo”, nie „bez wymagań” |

**Przejścia** (`from`, `to`):

| Element | Znaczenie |
|---|---|
| `allowed` albo `forbidden` | Brak wpisu znaczy „nieopisane”, czyli niepotwierdzone |
| `schemaMigration` | `none`, `automatic` (robi ją produkt), `manual`, `unknown` |
| `reversible` | `yes`, `no`, `unknown` |
| `note` | Co trzeba zrobić, do 2000 znaków |

**Obowiązkowy przystanek** nie jest osobnym pojęciem. Ekran ma działanie „Wymagaj przejścia przez to wydanie”, które zapisuje zakazane przejścia omijające przystanek. Podobnie „Dopuść ze wszystkich wydań kanału” zapisuje jawne pary ze starszych wydań kanału do wskazanego, a osoba widzi je przed zapisem. Przy 50 wydaniach par jest najwyżej 2450.

**Kanały, LTS i EOL** pochodzą z docs/42 i nie są tu powtarzane. Wydanie po końcu wsparcia może być przystankiem, ale ekran to oznacza. Nie może być celem bez świadomego wyboru osoby.

## 6. Wyznaczanie ścieżki (PSCP-185)

Wejście: instalacja, wydanie docelowe, rewizja polityki, fakty, wydania działające na serwerach, czas. Wynik jest zawsze taki sam dla tego samego wejścia i niesie jego skrót SHA-256.

### 6.1 Punkt startu

Liczy się wydanie potwierdzone na wszystkich serwerach z potwierdzonej listy. Gdy serwery mają różne wydania, ścieżka powstaje dla każdego, a wynikiem instalacji jest najgorszy. Gdy wydanie nie jest potwierdzone, wynikiem jest `insufficient_data`. Ekran może wtedy pokazać ścieżkę orientacyjną z wersji podanej ręcznie. Jest podpisana i nie wchodzi do sum.

### 6.2 Sprawdzenie kroku

Każdy krok prowadzi do wydania, którego wymagania porównujemy z faktami. Wynik wymagania: `met`, `unmet` albo `undecided`, z klasą użytego faktu. Fakt nieaktualny, sprzeczny, nieporównywalny albo brak faktu dają `undecided`.

### 6.3 Wyszukiwanie

Przeszukujemy tylko przejścia `allowed`, w trzech przebiegach, i bierzemy pierwszy, który znajdzie drogę:

1. tylko kroki ze wszystkimi wymaganiami `met`,
2. także kroki z `unmet`,
3. także kroki z `undecided`.

W przebiegu wygrywa ścieżka z najmniejszą liczbą kroków, a remis rozstrzyga kolejność identyfikatorów. To zwykłe przeszukiwanie grafu wszerz. Solver nie jest potrzebny.

### 6.4 Wynik

| Kod | Na ekranie | Kiedy |
|---|---|---|
| `at_target` | Już działa | Wydanie docelowe jest potwierdzone na wszystkich serwerach |
| `direct` | Można od razu | Przebieg 1, jeden krok |
| `via_intermediate` | Przez wydanie pośrednie | Przebieg 1, więcej kroków |
| `environment_first` | Najpierw środowisko | Przebieg 2. Osobno podana jest liczba kroków |
| `insufficient_data` | Za mało danych | Przebieg 3 albo nieznany punkt startu, z listą braków |
| `no_confirmed_path` | Brak potwierdzonej ścieżki | Żaden przebieg nie doszedł do celu |

`no_confirmed_path` rozróżnia powody: `forbidden` (producent zakazał) i `not_described` (nikt nie opisał przejścia). Drugi powód to praca dla producenta, nie dla klienta.

Każdy wynik ma podstawę: `confirmed`, gdy rozstrzygnęły tylko dane potwierdzone, albo `declared`, gdy użyto choć jednego faktu podanego ręcznie. Sumy pokazują obie liczby. Inaczej niż w docs/114 dane ręczne wystarczają tu do planu, bo plan niczego nie potwierdza i nie zdejmuje instalacji z listy.

### 6.5 Kolejność prac przy środowisku

Zmiana środowiska bywa niezgodna z wydaniem, które działa teraz. Dla każdego `unmet` Aftory porównuje wymaganie obecnego i następnego wydania:

- jest wspólna wersja: „zmień przed aktualizacją”, z zakresem, który pasuje do obu;
- nie ma wspólnej wersji: „zmień razem z aktualizacją”, z ostrzeżeniem;
- obecne wydanie nie ma kompletnego opisu: „sprawdź, czy obecne wydanie działa z nową wersją”.

Bez tej reguły plan mógłby kazać klientowi zrobić krok, który zatrzyma działający system.

## 7. Zależności między produktami i usługami (PSCP-188)

Instalacja w Aftory ma jeden produkt. Jeśli moduł ma własne wydania, jest osobnym produktem i osobną instalacją. Usługa bez własnych wydań w Aftory jest składnikiem ze słownika.

Potrzebne są dwie rzeczy: powiązanie „ta instalacja korzysta z tamtej” (w obrębie jednego klienta) i wymaganie „produkt B w jednym z tych wydań”. Wymaganie sprawdza potwierdzone wydanie powiązanej instalacji. Brak powiązania daje `undecided`. Cykl zależności jest wykrywany i zgłaszany, a Aftory nie układa wspólnego planu dla kilku produktów naraz.

Osoba bez dostępu do produktu B widzi „zależność od produktu spoza Twojego zakresu” bez nazwy, wydania i wyniku. To zadanie jest ostatnie w obszarze, bo wielu producentów go nie potrzebuje.

## 8. Cała baza klientów i symulacja (PSCP-186)

**Widok bazy** dla wydania docelowego: sześć grup z §6.4, lista instalacji, najczęstsze przeszkody („12 instalacji: PostgreSQL poniżej 15”) i brakujące dane. Suma grup równa się liczbie instalacji produktu.

**Symulacja** odpowiada na pytanie „co się stanie, jeśli 5.2 będzie wymagać PostgreSQL 16?”. Osoba podaje roboczą wersję polityki, a serwer zwraca grupy przed i po oraz instalacje, które zmieniły grupę. Niczego nie zapisuje, także w zadaniach w tle. Audyt dostaje informację, że symulację wykonano, bez jej treści. Symulacja działa dla wydania już zarejestrowanego.

## 9. Plan dla klienta (PSCP-187)

Plan to migawka jednego klienta i wydania docelowego: instalacje, ścieżki, kroki po kolei, prace przy środowisku, migracje schematu i ich odwracalność, braki, koniec wsparcia wydań, zdanie z §2, czas, rewizje i skrót SHA-256. Jest tylko do dopisywania. Gdy dane się zmienią, plan pokazuje „dane zmieniły się od utworzenia” i zostaje bez zmian; nowy plan to nowy wpis.

- **Eksport:** JSON, CSV, HTML i PDF, po polsku i angielsku. Zestawienie działań wszystkich klientów w CSV.
- **Kampania:** plan można dołączyć do trwającej kampanii o podatności albo znanym problemie z tym samym produktem. Osoba wybiera kroki, z których powstają zwykłe zadania `update` i `contact`. Zrobione zadanie nie zmienia wyniku; zmienia go dowód.
- **Bez kampanii** plan jest plikiem i historią. Aftory nie tworzy osobnego systemu zadań ani kampanii z samej listy instalacji (decyzja z 2026-12-08).
- **Klient** dostaje plan od osoby. Aftory go nie wysyła i nie pokazuje w widoku klienta w tym etapie.

## 10. Ekrany

Bez nowych pozycji w menu.

1. Strona produktu, zakładka **Wymagania i przejścia**: wymagania wydań, tabela przejść, historia rewizji.
2. **Instalacje**, zakładka **Aktualizacje**: wybór produktu i wydania docelowego, sześć grup, przeszkody. Symulacja stoi przy polityce (punkt 1), bo sprawdza zmianę przed jej zapisem.
3. Strona instalacji: **Środowisko** (fakty z klasą i źródłem) oraz ścieżka krok po kroku.
4. Strona klienta: plany aktualizacji.

Ścieżkę pokazuje lista kroków, a rysunek jest dodatkiem. Klasa danych ma słowo i ikonę, nie sam kolor.

## 11. API

| Metoda i ścieżka | Kto |
|---|---|
| `GET`/`PUT /environment-components` (`If-Match`) | Odczyt: każdy członek. Zapis: Administrator, Menedżer bezpieczeństwa |
| `GET`/`POST /installations/{installationId}/environment` | Odczyt: dostęp do produktu. Zapis: Operator i wyżej |
| `POST /ingest/environment` | Poświadczenie źródła z rodzajem danych `environment` |
| `GET`/`PUT /products/{productId}/upgrade-policy` (`If-Match`) | Odczyt: dostęp do produktu. Zapis: Administrator, Menedżer bezpieczeństwa |
| `GET /installations/{installationId}/upgrade-path?targetReleaseId=` | Dostęp do produktu |
| `GET /products/{productId}/upgrade-readiness?targetReleaseId=` i `/export` (CSV: instalacje albo działania) | Dostęp do produktu |
| `POST /products/{productId}/upgrade-simulations` | Administrator, Menedżer bezpieczeństwa, Operator |
| `GET`/`POST /installations/{installationId}/links`, `DELETE …/links/{linkId}` | Odczyt: dostęp do produktu. Zapis: Operator i wyżej |
| `GET`/`POST /customers/{customerId}/upgrade-plans`, `GET /upgrade-plans/{upgradePlanId}` i `/export` | Tworzenie: Operator i wyżej. Odczyt i eksport: dostęp do produktu |
| `POST /upgrade-plans/{upgradePlanId}/tasks` | Operator i wyżej. Pierwsze żądanie pokazuje zadania, drugie z `previewSha256` je tworzy |

Wydanie po końcu wsparcia jest celem tylko z `allowUnsupported=true`, inaczej odpowiedź to 409 `target_support_ended`. Zadania po zmianie danych między podglądem a potwierdzeniem kończą się odpowiedzią 409 `preview_changed`.

## 12. Bezpieczeństwo, izolacja i wydajność

- Tabele z `tenant_id`, RLS i wpisem w `ProductScopes.cs`. Fakty dziedziczą produkt po instalacji przez klucz obcy.
- Źródło zapisuje fakty tylko w swoim zakresie instalacji. Po zawieszeniu źródła jego fakty przestają być `confirmed`.
- Informacja, że klient ma starą bazę danych, jest wrażliwa. Eksport jest w audycie, a webhooki jej nie zawierają.
- Pliki importu mają limity i ochronę przed formułami, jak w docs/22.
- Fakty liczone na odczycie dla 500 instalacji, 1500 serwerów, 50 wydań i 20 składników mają mieścić się w NFR-13 (p95 do 2 s).

Pomiar z 2026-12-31 (4 rdzenie, 16 GB, `ScaleTests`, 20 odczytów każdego rodzaju, ta sama baza):

| Odczyt | p50 | p95 |
|---|---|---|
| Kogo dotyczy znany problem | 73 ms | 141 ms |
| Ścieżka jednej instalacji | 42 ms | 47 ms |
| Gotowość całej bazy | 1507 ms | 1727 ms |
| Porównanie 8 strategii w 5 kanałach | 1491 ms | 1731 ms |

Pierwszy przebieg nie spełniał wymagania: gotowość miała p95 2,4 s, a strategie 6,7 s, bo cała polityka aktualizacji była czytana i skracana osobno dla każdej instalacji i każdego celu. Teraz jest czytana raz (`UpgradeRules`).

## 13. Miary odbioru obszaru

- Na zestawie kontrolnym żadna instalacja z brakującym, nieaktualnym albo sprzecznym faktem nie trafia do „Można od razu”.
- Żadna ścieżka nie zawiera przejścia, którego nikt nie dopuścił.
- Ten sam wejściowy zestaw daje bajt w bajt ten sam wynik, niezależnie od kolejności rekordów.
- Scenariusz z §1 da się przejść od polityki do planu klienta bez arkusza.

## 14. Świadomie poza zakresem

Wykonywanie aktualizacji, zdalne polecenia, migracja baz, dystrybucja plików, własne skrypty kontroli środowiska, wykrywanie konfiguracji, przewidywanie powodzenia, okna serwisowe i kalendarz, wspólny plan dla kilku produktów naraz, dowolne wyrażenia logiczne w wymaganiach.

## 15. Różnice wobec pierwszej wersji opisu

| Miejsce | Wykonanie i powód |
|---|---|
| §8, limit | Gotowość liczy najwyżej 2000 instalacji produktu i mówi, gdy jest ich więcej |
| §7, uprawnienia | Osoba ograniczona do produktów, która zmienia politykę, nie widzi wymagań dotyczących innych produktów. Serwer je zachowuje i podaje tylko ich liczbę. Plan, który nazywa produkt poza jej dostępem, jest dla niej niedostępny w całości |
| §9, zadania | Najpierw lista, potem potwierdzenie dokładnie tej samej listy. Ten sam mechanizm mają zadania z decyzji o strategii |
| §4, ważność | Dni ważności są w ustawieniach „Środowisko klientów”, od 1 do 1825 |
| §10, rysunek | Ścieżkę pokazuje lista kroków. Rysunku nie ma, bo nie mówił nic ponad listę |
| §6.1, lista serwerów | Punkt startu wymaga też potwierdzonej, aktualnej i pełnej listy serwerów. Bez niej wynikiem jest `insufficient_data`, bo na nieznanym serwerze może działać coś innego. To samo dotyczy powiązanej instalacji innego produktu. Pole `serverList` mówi, czego brakuje |
| §4, serwer i cała instalacja | Fakt serwera zastępuje fakt o całej instalacji także wtedy, gdy oba są potwierdzone i różne. Plan niczego nie zamyka, a szczegół z serwera jest zwykle celowym wyjątkiem. Warunki znanych problemów są ostrożniejsze (docs/114 §14) |
