# Backlog MVP — Aftory

Status: proponowany backlog v0.7. Zadania niżej są otwarte; ukończone przeniesiono do DONE_TASKS.md. P0 = MUST, P1 = SHOULD, P2 = poza MVP. Sekcja NEXT określa bieżącą kolejność implementacji; poza nią kolejność wynika z zależności, nie z kalendarza. ID pozostają niezmienne. Obowiązuje local-first: kontrole lokalnie, a jedyny workflow przygotowuje paczki wydania (ADR-037); dalsza automatyzacja dopiero po odrębnej zgodzie właściciela. Zob. ADR-013/018/037. `AC` = kryteria akceptacji zadania; pełne szczegóły w dokumentach.

## NEXT — najwyższy priorytet implementacyjny (decyzja właściciela 2026-12-18)

**Stan 2026-12-23: PSCP-090–098 ukończone, wiersze w DONE_TASKS.md.** Poniższe zasady zostają jako zapis decyzji. **Rozpocząć teraz od PSCP-090, następnie PSCP-091 i PSCP-092; bezpośrednio po nich PSCP-093–098 (AI & LLM Integration).** P0/MUST dla bieżącego rozszerzenia produktu — najwyższa kolejność prac programistycznych, przed pozostałymi zadaniami rozwojowymi (w tym M6, design/marketing i P1). Nie czekać na homelab ani zakończenie równoległych prac nietechnicznych; testy lokalne i osobny PR dla każdego zadania. Nie uchylać dotychczasowych warunków bezpieczeństwa, licencji, bramki wydania G3 ani istniejących P0. Jeżeli istnieje rzeczywista zależność blokująca, udokumentować ją i rozwiązać, nie omijać kontroli. ADR-027 i ADR-028 zatwierdzone co do kierunku i priorytetu; szczegóły w specyfikacjach i implementacyjnych PR. AI jest opcjonalnym wsparciem, z preferencją lokalnych LLM-ów, nigdy wymaganym silnikiem bezpieczeństwa. P0 oznacza dostarczenie opcjonalnych funkcji, nie obowiązek włączenia AI w pilocie.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

**Kolejność:** PSCP-090 → PSCP-091 → PSCP-092 → PSCP-093 → PSCP-094 → PSCP-095 → PSCP-096 → PSCP-097 → PSCP-098. Po pełnym spełnieniu kryteriów i akceptacji każdego PR przenieść wyłącznie ukończone zadanie do DONE_TASKS.md. Żadna płatna usługa nie jest automatycznie aktywowana. Automatyczny szkic kampanii nie jest zgodą na wysyłkę. Przed funkcjami AI na danych organizacji wymagane jest zamknięcie i akceptacja PSCP-095; cloud/BYOK tylko jawny opt-in. Nie uzależniać monitoringu, alertów, reguł dowodów ani zamknięcia kampanii od dostępności lub treści odpowiedzi LLM.

## M0 — fundament i laboratorium

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M1 — rejestry i pionowy przepływ danych

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M2 — Evidence i Exposure (rdzeń)

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M3 — Planner i kampanie

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M4 — rzeczywiste integracje

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M4b — Collector i Continuous Fleet Intelligence

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## M5 — pierwsze wydanie i wejście na rynek

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-112 | P0 | Pierwsze publiczne wydanie i odzew rynku | 104, 058, 113, 072, 073 | Decyzja właściciela 2026-12-23 (docs/16 §6d), zastępuje pilotaże (PSCP-055, usunięte): paczka po bramce G3 (docs/50 §1) na GitHub Releases, strona i marketing (PSCP-076), potem obserwacja odzewu firm: zgłoszenia, pytania, prośby o licencję, bez śledzenia użytkowników. Wydanie i publikacja tylko po zgodzie właściciela |

## M6 — rozwój po MVP (decyzje właściciela 2026-12-10, docs/16 §6a)

Bez stałych cykli wydań: funkcje powstają po kolei, każda jako osobne zadanie z PR, dopóki właściciel nie ma własnego środowiska (homelab). Kolejność poniżej jest priorytetem dla M6, po bieżącej sekcji NEXT; uwagi z rynku (PSCP-112) są rozpatrywane bez uchylania bramek bezpieczeństwa. Na pozycji VEX (po PSCP-083) wchodzi PSCP-061 (niżej w P1, eksport tylko zatwierdzonych ocen).

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-175 | P1 | Strona publiczna zna nowości z końca grudnia: podstrona „Funkcje”, integracje i „Skany od klientów” na podstronie „Produkt” | 127, 164, 165, 166, 168, 169 | Prośba właściciela, 2026-12-30: „to uzupełnij to czego brakuje”. Opisy zgodne z docs/104, 106–108, 111 i 112, PL i EN; zrzuty i obrazy zapasowe z nowymi podpisami. Tego samego dnia właściciel poprosił o „Funkcje” w menu i lepszy wygląd tej podstrony. Otwarte: akceptacja PR |


Wszystkie pozycje M6 z 2026-12-10 są w DONE_TASKS.md (ostatnia PSCP-089, 2026-12-15). Sekcja P1 funkcji jest zamknięta (PSCP-064 w DONE, 2026-12-16). 2026-12-17 właściciel wybrał PSCP-070/071 (design system w aplikacji, docs/63); etap 1 scalony (PR #66), etapy 2–4 w PR #67; oba wiersze są w DONE_TASKS.md.

### Post-Release Intelligence: znane problemy, ścieżki aktualizacji, strategia poprawek (decyzja właściciela 2026-12-30)

**Planowane, żadne z zadań PSCP-176–192 nie jest rozpoczęte.** Decyzja: [docs/16](docs/16_DECISION_RECORD.md) §6g, ADR-047–049. **Nie blokują PSCP-112:** pierwsze publiczne wydanie i zadania P0 idą pierwsze.

Kolejność: PSCP-176 → 177 → 178 → 179 → 180 → 181 → 182 → 183 → 184 → 185 → 186 → 187 → 188 → 189 → 190 → 191 → 192. Zadania 176 i 182 nie zależą od żadnego innego. PSCP-176 i 177 dają listę klientów bez zmian w kampaniach; uogólnienie kampanii (178) przychodzi dopiero wtedy, gdy jest potrzebne. Po PSCP-179 i PSCP-186 właściciel decyduje, czy iść dalej, na podstawie odzewu rynku.

Wspólne AC każdego zadania: osobny branch i PR; RLS, wpis w `ProductScopes.cs` i testy uprawnień dla każdej nowej tabeli i ścieżki (docs/104); audyt i historia tylko do dopisywania; dane potwierdzone, podane ręcznie, nieaktualne i nieznane rozróżnione; działanie bez internetu i bez AI; PL i EN, oba motywy, słownik (docs/98), instrukcja (docs/97); OpenAPI, macierz w docs/47 §7 i mapa funkcji zaktualizowane; `scripts/check.sh` z wynikiem w PR.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-193 | P1 | Specyfikacja trzech obszarów i podział na zadania | — | Prośba właściciela z 2026-12-30. docs/114–116, ADR-047–049, FR-105–130, zadania PSCP-176–192, bez kodu aplikacji. Otwarte: akceptacja PR |
| PSCP-176 | P1 | Rejestr znanych problemów i oceny wydań | — | FR-105, 106, 111; [docs/114](docs/114_KNOWN_ISSUES.md) §4, §7. Szczegóły niżej |
| PSCP-177 | P1 | Których klientów dotyczy znany problem | 176 | FR-107; [docs/114](docs/114_KNOWN_ISSUES.md) §5. Szczegóły niżej |
| PSCP-178 | P1 | Kampania przyjmuje temat: podatność albo znany problem | 176 | FR-109; [docs/114](docs/114_KNOWN_ISSUES.md) §3, §6. Szczegóły niżej |
| PSCP-179 | P1 | Kampania, zamknięcie i powrót znanego problemu | 177, 178 | FR-109; [docs/114](docs/114_KNOWN_ISSUES.md) §6, §8. Szczegóły niżej |
| PSCP-180 | P1 | Komunikat o znanym problemie i widok klienta | 179 | FR-110; [docs/114](docs/114_KNOWN_ISSUES.md) §8. Szczegóły niżej |
| PSCP-181 | P1 | Co powiedział klient: zgłoszenie błędu i potwierdzenie rozwiązania | 179 | FR-112; [docs/114](docs/114_KNOWN_ISSUES.md) §7. Szczegóły niżej |
| PSCP-182 | P1 | Dane o środowisku instalacji i serwerów | — | FR-113; [docs/115](docs/115_UPGRADE_INTELLIGENCE.md) §4. Szczegóły niżej |
| PSCP-183 | P1 | Warunki techniczne znanego problemu | 177, 182 | FR-108; [docs/114](docs/114_KNOWN_ISSUES.md) §4.3, §5. Szczegóły niżej |
| PSCP-184 | P1 | Wymagania wydań i dozwolone przejścia | 182 | FR-114, 115; [docs/115](docs/115_UPGRADE_INTELLIGENCE.md) §5. Szczegóły niżej |
| PSCP-185 | P1 | Ścieżka aktualizacji jednej instalacji | 184 | FR-116, 117; [docs/115](docs/115_UPGRADE_INTELLIGENCE.md) §6. Szczegóły niżej |
| PSCP-186 | P1 | Gotowość całej bazy i symulacja nowych wymagań | 185 | FR-118, 119; [docs/115](docs/115_UPGRADE_INTELLIGENCE.md) §8. Szczegóły niżej |
| PSCP-187 | P1 | Plan aktualizacji klienta, eksport i kampania | 185 | FR-120; [docs/115](docs/115_UPGRADE_INTELLIGENCE.md) §9. Szczegóły niżej |
| PSCP-188 | P1 | Zależności między produktami i usługami | 185 | FR-121; [docs/115](docs/115_UPGRADE_INTELLIGENCE.md) §7. Szczegóły niżej |
| PSCP-189 | P1 | Gałęzie, strategie i pokrycie | 177, 186 | FR-122, 123, 125; [docs/116](docs/116_PATCH_STRATEGY.md) §3, §4, §6. Szczegóły niżej |
| PSCP-190 | P1 | Nakład, czas i rekomendacja | 189 | FR-124, 126, 127; [docs/116](docs/116_PATCH_STRATEGY.md) §5–7. Szczegóły niżej |
| PSCP-191 | P1 | Porównanie strategii na ekranie, historia i eksport | 190 | FR-126, 130; [docs/116](docs/116_PATCH_STRATEGY.md) §9. Szczegóły niżej |
| PSCP-192 | P1 | Zatwierdzenie strategii i połączenie z kampanią | 179, 191 | FR-128, 129, 130; [docs/116](docs/116_PATCH_STRATEGY.md) §8. Szczegóły niżej |

#### Known Issue Intelligence

**PSCP-176. Rejestr znanych problemów i oceny wydań** (zależności: —)

- **Zakres:** Problem z kategorią, ważnością, objawami, wpływem, obejściem, odnośnikami i problemami powiązanymi. Oceny wydań: szkic, zatwierdzenie, rewizje. Podpowiedź wydań ze składnika SBOM. Lista, szczegół i dodawanie krok po kroku, wpis w wyszukiwarce i instrukcji.
- **AC:** Sześć kategorii; niezatwierdzona ocena nie wpływa na nic; dwa buildy z tą samą etykietą mają osobne oceny; edycja nieaktualnej rewizji daje 412; wycofanie wymaga powodu; historia jest tylko do dopisywania; problem nie pojawia się w VEX, CSAF, CRA, stanie znanych podatności i skanach klientów.
- **Testy:** T-KI-02, T-KI-07, T-KI-08. Negatywne: odnośnik `http` i `javascript:`, HTML w opisie, zatwierdzenie przez Operatora, produkt spoza zakresu osoby.
- **Ograniczenia:** Bez warunków, wpływu i kampanii. Aftory nie otwiera odnośników i nie pobiera statusów. Bez statusów programistycznych.

**PSCP-177. Których klientów dotyczy znany problem** (zależności: 176)

- **Zakres:** Cztery grupy instalacji, serwerów i klientów z istniejącego `Exposure`, z przyczyną i dowodem. Widok na stronie problemu, listy na stronie wydania i instalacji, eksport CSV.
- **AC:** Suma grup równa się liczbie instalacji produktu; brak danych i wersja podana ręcznie nigdy nie dają „poza zakresem”; warunek opisany tylko tekstem daje „może być objęta”; tekst ekranu nie twierdzi, że klient doświadczył błędu; p95 do 2 s na danych NFR-03.
- **Testy:** T-KI-03, T-KI-08, pomiar NFR-13. Negatywne: konflikt, dowód po terminie, niepotwierdzona lista serwerów, zawieszone źródło.
- **Ograniczenia:** Żadnych nowych reguł dowodowych i drugiego agregatora.

**PSCP-178. Kampania przyjmuje temat: podatność albo znany problem** (zależności: 176)

- **Zakres:** Uogólnienie tematu w kampanii, zamknięciu, raporcie kampanii i planerze. Dokładnie jeden temat, pilnowany w bazie. Migracja istniejących kampanii bez zmiany danych. Tylko wewnętrzny model i kontrakt; ekrany bez zmian.
- **AC:** Wszystkie istniejące testy kampanii przechodzą bez zmiany oczekiwań; wyniki, liczby i zapisane skróty na danych demo i labu są identyczne przed i po; druga trwająca kampania na ten sam temat jest odrzucana; migracja działa na kopii bazy z danymi, a cofnięcie jest opisane.
- **Testy:** T-KI-01, T-CAM-01/02, T-PL-01–04, T-SEC, test aktualizacji ze starszej wersji. Negatywne: kampania bez tematu, z dwoma tematami, z tematem innej organizacji.
- **Ograniczenia:** Bez zakładania kampanii o znanym problemie na ekranie, to jest PSCP-179. Komunikaty, pakiety dowodów, CSAF i CRA zostają przy podatnościach.

**PSCP-179. Kampania, zamknięcie i powrót znanego problemu** (zależności: 177, 178)

- **Zakres:** Kampania z tematem „znany problem”, wydanie docelowe, zadania, planer, wyjątki, zamknięcie z dowodem, ponowne otwarcie, raport, „Do zrobienia” i temat webhooka `known_issues`.
- **AC:** Zamknięcie tylko przy aktualnym dowodzie wydania bez błędu na każdej instalacji z zakresu; powrót do błędnego wydania otwiera kampanię bez udziału osoby; zamknięty ticket niczego nie zmienia; raport nazywa temat i mówi „działa wydanie z poprawką”; jeden pomiar odpowiada w planerze także kampaniom o podatnościach.
- **Testy:** T-KI-05, T-KI-01 ponownie, T-CAM, T-PL. Negatywne: cel bez zatwierdzonej oceny, niespełniony warunek jako podstawa zamknięcia, nazwa klienta w webhooku.
- **Ograniczenia:** Bez dyżurów, eskalacji i alertów bezpieczeństwa. Punkt zatrzymania: po tym zadaniu właściciel decyduje o dalszych na podstawie odzewu rynku.

**PSCP-180. Komunikat o znanym problemie i widok klienta** (zależności: 179)

- **Zakres:** Drugi temat komunikatu, szablon PL i EN z objawami i obejściem, odbiorcy z czterech grup, nowa część migawki widoku klienta i pliku.
- **AC:** Bez akceptacji i osobnego polecenia nic nie wychodzi; zmiana odbiorców unieważnia akceptację; klient widzi problem dopiero po wysłaniu i tylko dla swoich instalacji; wpływ biznesowy, odnośniki i notatki nigdy nie wychodzą; portal w starszej wersji pokazuje resztę widoku.
- **Testy:** T-KI-06, T-VI-05–07 bez zmian wyników, testy izolacji z docs/84 §9. Negatywne: brak kontaktu technicznego, wycofany problem, klient innej organizacji.
- **Ograniczenia:** Bez publicznej strony ze znanymi problemami, CSAF i automatycznej wysyłki.

**PSCP-181. Co powiedział klient: zgłoszenie błędu i potwierdzenie rozwiązania** (zależności: 179)

- **Zakres:** Oświadczenia dla instalacji, osobne liczby w raporcie i na ekranie, prośba o ponowny przegląd oceny, gdy klient zgłasza błąd na wydaniu z poprawką.
- **AC:** Oświadczenie nie zmienia wyniku, oceny ani kampanii; raport pokazuje osobno działające wydanie z poprawką i potwierdzone rozwiązanie; wpis jest tylko do dopisywania i ma autora oraz datę.
- **Testy:** T-KI-05, T-KI-08. Negatywne: potwierdzenie klienta przy błędnym wydaniu nie zamyka niczego; oświadczenie dla instalacji innego produktu.
- **Ograniczenia:** Bez przyjmowania zgłoszeń od klientów, kolejki i SLA wsparcia.

#### Upgrade Intelligence (PSCP-183 należy do Known Issue Intelligence)

**PSCP-182. Dane o środowisku instalacji i serwerów** (zależności: —)

- **Zakres:** Słownik składników organizacji, fakty wpisywane ręcznie, z importu (czwarty plik) i z autoryzowanego źródła przez API, klasy liczone na odczycie, historia, sekcja „Środowisko” na stronie instalacji.
- **AC:** Klasy potwierdzone, podane ręcznie, nieaktualne, sprzeczne i nieznane są rozróżnione w API i na ekranie; zawieszenie źródła działa od razu; fakt nie zmienia stanu podatności, floty ani kampanii; w kodzie rdzenia nie ma nazwy żadnej technologii; ponowny import daje zero zmian.
- **Testy:** T-UP-01, kontrakt CSV i Excel z docs/22, T-SEC, T-REG-03. Negatywne: wersja dłuższa niż limit, nieznany składnik, źródło spoza zakresu, czas z przyszłości, formuła w komórce.
- **Ograniczenia:** Bez zmian w SDK i kolektorach, bez skanowania, nazw hostów i konfiguracji.

**PSCP-183. Warunki techniczne znanego problemu** (zależności: 177, 182)

- **Zakres:** Do pięciu warunków łączonych przez „i” na składnikach ze słownika. Wynik warunku z klasą danych przy każdej instalacji.
- **AC:** Tylko potwierdzone niespełnienie daje „poza zakresem”; dane ręczne, nieaktualne, sprzeczne i brak danych dają „może być objęta” z przyczyną; zmiana warunku to nowa rewizja i przelicza wynik.
- **Testy:** T-KI-04, T-KI-03 ponownie. Negatywne: wersja nieporównywalna, sześć warunków, składnik usunięty ze słownika.
- **Ograniczenia:** Bez warunków na ustawienia i użycie aplikacji. Należy do Known Issue Intelligence, ale czeka na PSCP-182.

**PSCP-184. Wymagania wydań i dozwolone przejścia** (zależności: 182)

- **Zakres:** Polityka aktualizacji produktu z rewizjami: wymagania z zakresem, listą i zamiennikami, przejścia dozwolone i zakazane, migracja schematu i odwracalność. Zakładka na stronie produktu z działaniami zbiorczymi.
- **AC:** Brak przejścia jest pokazany jako nieopisane; pusta lista wymagań bez decyzji osoby to „nie wiadomo”; działanie zbiorcze pokazuje pary przed zapisem; wsparcie, LTS i EOL są tylko czytane z polityki cyklu życia; nieaktualna rewizja daje 412.
- **Testy:** T-UP-02, T-SEC. Negatywne: wydanie innego produktu, zakres od–do odwrócony, przejście do siebie samego, zapis przez Operatora.
- **Ograniczenia:** Bez dowolnych wyrażeń logicznych i bez wnioskowania z numerów wersji. Zmierzyć czas opisania przykładowego produktu z 10 wydaniami (R-24).

**PSCP-185. Ścieżka aktualizacji jednej instalacji** (zależności: 184)

- **Zakres:** Deterministyczne wyszukiwanie ścieżki jako czysta funkcja domeny, wynik z krokami, pracami przy środowisku, brakami i podstawą danych. Widok na stronie instalacji.
- **AC:** Sześć wyników z docs/115 §6.4 na zestawie kontrolnym; żadna ścieżka bez zgody producenta; brakujące, nieaktualne i sprzeczne dane nigdy nie dają „można od razu”; ten sam skrót przy zmienionej kolejności rekordów; zdanie o braku gwarancji zawsze widoczne.
- **Testy:** T-UP-03, 05, 06. Negatywne: cykl przejść, serwery z różnymi wydaniami, brak potwierdzonego wydania, cel po końcu wsparcia.
- **Ograniczenia:** Bez wykonywania aktualizacji, poleceń i migracji. Bez solvera.

**PSCP-186. Gotowość całej bazy i symulacja nowych wymagań** (zależności: 185)

- **Zakres:** Zakładka „Aktualizacje” przy instalacjach: sześć grup dla wydania docelowego, najczęstsze przeszkody i braki, eksport CSV, symulacja roboczej polityki.
- **AC:** Suma grup równa się liczbie instalacji; scenariusz właściciela daje właściwą grupę dla każdego klienta; symulacja zgadza się z wynikiem po zapisie tej samej polityki; w bazie po symulacji jest tylko wpis audytu; p95 do 2 s na danych NFR-13.
- **Testy:** T-UP-04, 07, pomiar NFR-13. Negatywne: przekroczony limit instalacji jest jawny, osoba ograniczona do produktu.
- **Ograniczenia:** Symulacja tylko dla zarejestrowanych wydań. Punkt zatrzymania jak w PSCP-179.

**PSCP-187. Plan aktualizacji klienta, eksport i kampania** (zależności: 185)

- **Zakres:** Niezmienna migawka planu klienta, oznaczenie zmienionych danych, eksport JSON, CSV, HTML i PDF, zbiorcza lista działań, zadania w trwającej kampanii z kroków wybranych przez osobę.
- **AC:** Plan zawiera kroki, środowisko, migracje, odwracalność, braki, rewizje, skrót i zdanie o braku gwarancji w obu językach; zadania powstają tylko po podglądzie; wykonane zadanie nie zmienia wyniku; drugi raz ten sam krok nie tworzy drugiego zadania.
- **Testy:** T-UP-08, T-SEC-04/05 dla eksportu. Negatywne: zamknięta kampania, inny produkt, formuła w nazwie klienta. Z kampaniami o znanych problemach sprawdzić po PSCP-179.
- **Ograniczenia:** Bez wysyłki do klienta, kalendarza i osobnego systemu zadań. Bez tworzenia kampanii z listy instalacji.

**PSCP-188. Zależności między produktami i usługami** (zależności: 185)

- **Zakres:** Powiązania instalacji jednego klienta i wymaganie wydania innego produktu.
- **AC:** Brak powiązania to „nie wiadomo”; cykl jest zgłoszony; osoba bez dostępu widzi tylko, że zależność jest poza jej zakresem; powiązanie między klientami jest odrzucane.
- **Testy:** T-UP-09, `ProductPermissionLeakTests`. Negatywne: niepotwierdzone wydanie zależności, archiwizacja powiązanej instalacji.
- **Ograniczenia:** Bez wspólnego planu dla wielu produktów. Można pominąć, jeśli odzew rynku nie pokaże potrzeby; nic od niego nie zależy.

#### Patch Strategy Engine

**PSCP-189. Gałęzie, strategie i pokrycie** (zależności: 177, 186)

- **Zakres:** Rozkład wydań i gałęzi dla tematu, cztery szablony strategii i zmiany osoby, planowane wydanie jako założenie, pięć grup pokrycia z przyczynami. Czysta funkcja domeny i podgląd w API. Na początku sprawdzenie na trzech układach kanałów, czy kanał wystarcza jako gałąź.
- **AC:** Wynik czterech strategii zgodny z ręcznym obliczeniem; suma grup równa się zakresowi; nierozstrzygnięte instalacje nie są pokryciem; każda nieobjęta ma przyczynę; planowane wydanie nie trafia do rejestru; podgląd niczego nie zapisuje.
- **Testy:** T-PS-01, 05, 08. Negatywne: brak kanału LTS, wydanie poza polityką, `fix_here` przy `not_possible`, dziewiąta strategia.
- **Ograniczenia:** Bez kosztów i rekomendacji. Bez `PlanSolver`. Jeśli kanał nie wystarczy jako gałąź, najpierw rewizja ADR-049.

**PSCP-190. Nakład, czas i rekomendacja** (zależności: 189)

- **Zakres:** Przedziały godzin ze źródłem, moce zespołów, przedział czasu wobec terminu, reguła rekomendacji bez wag, uzasadnienie i założenia.
- **AC:** Brak kosztu nigdy nie daje rekomendacji i jest nazwany; zero trzeba wpisać; rekomendacja tylko wtedy, gdy strategia nie jest gorsza pod żadnym względem; termin wewnątrz przedziału to „niepewne”; wynik i skrót niezależne od kolejności danych.
- **Testy:** T-PS-02–05. Negatywne: przedział odwrócony, wartość ujemna, zerowe moce, kompromis dwóch strategii.
- **Ograniczenia:** Bez wartości domyślnych, pieniędzy, prawdopodobieństw i AI.

**PSCP-191. Porównanie strategii na ekranie, historia i eksport** (zależności: 190)

- **Zakres:** Zakładka „Strategie” w kampanii: tabela porównania, instalacje nieobjęte, założenia i braki, zapis porównania, historia, eksport JSON, CSV, HTML i PDF.
- **AC:** Interfejs niczego nie liczy; zapisane porównanie jest niezmienne, a po zmianie danych oznaczone jako nieaktualne; pusty stan prowadzi do konkretnego braku; PL i EN, oba motywy, klawiatura, telefon; szacunki nie wychodzą do widoku klienta, webhooka ani pakietu dowodów.
- **Testy:** T-PS-08, T-SEC-04/05, testy UI i dostępności. Negatywne: osoba ograniczona do innego produktu, próba zmiany zapisu.
- **Ograniczenia:** Bez listy strategii całej firmy i bez pozycji w menu.

**PSCP-192. Zatwierdzenie strategii i połączenie z kampanią** (zależności: 179, 191)

- **Zakres:** Decyzja z powodem i skrótem danych, wydanie docelowe na instalację w kampanii, zadania po podglądzie, historia decyzji.
- **AC:** Zmiana danych daje 409 i niczego nie tworzy; zatwierdza Administrator albo Menedżer bezpieczeństwa; nie powstaje druga kampania dla tematu; instalacja nieobjęta zostaje otwarta; zamknięcie nadal wymaga dowodu; kampanie bez strategii działają jak wcześniej.
- **Testy:** T-PS-06, 07, T-CAM, T-KI-01 ponownie. Negatywne: zatwierdzenie przez Operatora, dwa równoczesne, cel spoza produktu, cel bez zatwierdzonej oceny.
- **Ograniczenia:** Strategia nie jest wyjątkiem ani zamknięciem. Bez tworzenia gałęzi w repozytorium.

## Planer luk dla całej firmy i próba alarmowa (decyzje właściciela 2026-12-25)

Właściciel uznał, że planer luk zniknął z widoku, menu wygląda biednie, a funkcjom brakuje czegoś, co robi wrażenie. Na karcie wybrał planer dla całej firmy i próbę alarmową.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## Propozycje po porównaniu z konkurencją i mapie CRA (2026-12-23)

Uzasadnienie i kolejność: [docs/78](docs/78_COMPETITORS.md) §5, [docs/77](docs/77_CRA_SCOPE.md) §3–5. Właściciel polecił 2026-12-23 realizować je po kolei: PSCP-101, 099, 100, 102 i 103 (w DONE, PR #83, #85, #86, #87 i #88); PSCP-104 przed pierwszym publicznym wydaniem. Żadna funkcja nie wysyła niczego do organów ani klientów bez jawnej akcji osoby i nie deklaruje zgodności z CRA.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|
| PSCP-104 | P0 | Aftory jako produkt w rozumieniu CRA | — | Przygotowane i scalone 2026-12-24 (PR #99): [SECURITY.md](SECURITY.md), [docs/92](docs/92_RISK_ASSESSMENT.md), [docs/93](docs/93_REPORTING_PROCEDURE.md), [docs/94](docs/94_SECURITY_INFORMATION.md), skan i SBOM obrazów. Okres wsparcia: rok (właściciel, 2026-12-24). Zostają kroki właściciela: konto EU Login, adres i strona producenta (docs/93 §6). Przed pierwszym publicznym wydaniem: `SECURITY.md` z kontaktem i polityką, ocena ryzyka, okres wsparcia (decyzja właściciela), procedura zgłoszeń art. 14, informacje z zał. II |

## Kolejne języki dla SDK (decyzja właściciela 2026-12-23)

Dziś dowód „co naprawdę działa” zbiera SDK dla .NET (docs/41), JVM (docs/58), Pythona (docs/86), Node.js (docs/87), C i C++ na Linuksie (docs/88) oraz PHP (docs/89); PSCP-105–109 są w DONE. Produkty w innych językach można zarejestrować, ale trzeba samemu zbudować pomiar przez API. Uzasadnienie wyboru: [docs/15](docs/15_POST_RELEASE_INTELLIGENCE.md) §2.2. Realizacja po zadaniach CRA powyżej, chyba że właściciel zmieni kolejność.

Wspólne AC (ADR-026), dla każdego zadania 106–110: najpierw spike w labie, co w danym runtime jest dowodem załadowanego kodu, a nie pliku na dysku; trzy buildy, w tym dwa z tą samą etykietą; start, heartbeat, podmiana bez restartu, restart, rollback, opt-out; manifest liczy SDK danego języka, a wysyła `aftory-emit` (docs/85 §3.4); metoda poza domyślną polityką dowodów; bez zmian w regułach zaufania; pomiar narzutu; SBOM, licencje i skan nowego pakietu w bramce. Bez publikacji w rejestrach pakietów przed PSCP-058. „Wspierane” dopiero po testach w danym środowisku.

| ID | P | Zadanie | Zależności | AC / wymagania |
|---|---|---|---|---|

## P1 — po pełnym pionowym przepływie i decyzji

| ID | Zadanie | Zależności | AC |
|---|---|---|---|

## Design i marketing — osobny strumień (bez blokowania P0)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-072 | P1 | Zaprojektować niezależną stronę PL/EN i doprowadzić ją do gotowości publikacji | 070 | ADR-020, docs/10–12; uzasadniona architektura informacji, review oryginalności (kompozycja, sekcje, efekty, copy), brak generycznego AI slopu, akceptacja właściciela koncepcji przed implementacją, test tłumaczeń, dostępności i responsywności, prawdziwe CTA, zatwierdzona licencja, informacje o prywatności; bez kolejnych samodzielnych prototypów HTML; publikacja wyłącznie po zgodzie. Stan 2026-12-17: gotowa technicznie i treściowo (docs/66); czeka na pierwsze wydanie (repo już publiczne), domenę, pomiar GPU i zgodę właściciela (NOTICE uzupełnione 2026-12-23). 2026-12-24: audyt treści, stopka, blog, lista funkcji, prywatność, osobne adresy PL i EN (docs/66 §4) |
| PSCP-073 | P1 | Weryfikacja nazwy, znaku, domeny i praw do assetów | 001 | sprawdzenie odpowiednich rejestrów znaków i domen, zapis wyników; przed publicznym użyciem. Stan 2026-12-17: EUIPO, UPRP, USPTO, domeny i prawa do assetów sprawdzone (docs/64); WIPO i TMview sprawdził właściciel 2026-12-23, bez wyników. Zostaje decyzja o zgłoszeniu znaku i wybór domeny |

Dawne prototypy landing page zostały wycofane jako wzorce; nie tworzyć kolejnych. Studio maskotki jest jedynie demonstratorem assetów. Żadne z powyższych zadań nie jest ukończone. Nie tworzyć workflow poza ADR-037, GitHub Pages ani płatnych usług.

## Strategia i dokumentacja (odrębny strumień)

| ID | P | Zadanie | Zależności | AC |
|---|---|---|---|---|
| PSCP-076 | P1 | Community-led/product-led marketing i aktualizacja copy PL/EN | 072,074,058 | docs/10/12/15; własne demo, changelog, treści techniczne, social Afi, transparentne statusy, bez kopiowania OpenBot ani obietnic niegotowych funkcji. Stan 2026-12-25: grafiki i teksty na siedem serwisów (brand/social), posty i strona podają licencję Community i słowa ze słownika (docs/98); publikacja po pierwszym wydaniu, artykuły czekają na akceptację właściciela |
| PSCP-077 | P1 | Benchmark TCO, konwersji Community i codziennej wartości | 054,058 | Rzeczywiste koszty, porównywalne zakresy ofert, częstotliwość użytkowania, brak niepotwierdzonych twierdzeń cenowych. Stan 2026-12-24: porównanie cenników i serwerów w [docs/95](docs/95_COST_COMPARISON.md) (PR #101); czas wdrożenia i przejścia na wersję płatną można zmierzyć dopiero po wydaniu (PSCP-112) |

## P2 — kierunki dalsze (nie są zadaniami implementacyjnymi MVP)

**Odroczone CI/CD repozytorium poza paczkami wydania (PSCP-126, ADR-037):** CI dla każdego PR, automatyczna publikacja i deployment, własne lub płatne runnery, wymagane status checks. Brak aktywnego zadania; powrót wyłącznie po decyzji właściciela i zatwierdzeniu budżetu (ADR-013).

Security Time Machine z pełną rekonstrukcją historycznej wiedzy; privacy-preserving evidence exchange; rozszerzony coverage intelligence; solver z ryzykiem i prawdopodobieństwem sukcesu; portal klienta z kontami i federacja; automatyzacja bez jawnej akcji wysyłki (poza propozycją PSCP-092; nie planować takiej funkcji bez osobnej decyzji); billing; szerszy ekosystem integracji; dodatkowe technologie runtime. Każdy kierunek wymaga odrębnej decyzji produktowej, specyfikacji, testów i ID przed realizacją. Roadmapa technologiczna i granice deklarowanego wsparcia: [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego), ADR-026; doprecyzowanie dokumentacji w PSCP-079, bez uruchamiania implementacji P2.

SaaS jest odroczony do odrębnej decyzji właściciela po stabilizacji self-hosted, walidacji kosztów, bezpieczeństwa i popytu. Nie uruchamiać hostingu ani CI/CD w ramach tej rewizji.
