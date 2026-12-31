<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 116. Strategia poprawek: gdzie wydać poprawkę i kogo obejmie (Patch Strategy Engine)

[← Ścieżki aktualizacji](115_UPGRADE_INTELLIGENCE.md) · [Znane problemy](114_KNOWN_ISSUES.md) · [Planer luk](99_GAP_PLANNER.md) · [Cykl życia wydań](42_RELEASE_LIFECYCLE.md) · [Decyzje, ADR-049](09_DECISIONS_RISKS.md)

**Status: zbudowane** w PSCP-189–192, czeka na odbiór PR przez właściciela. Kierunek: decyzja właściciela z 2026-12-30 ([docs/16](16_DECISION_RECORD.md) §6g). Wymagania FR-122–130, testy T-PS-01–08. Różnice wobec pierwszej wersji opisu wymienia §14.

## 1. Po co

Jest poważna podatność albo błąd. Klienci mają wydania z trzech gałęzi. Producent musi wybrać: poprawić tylko najnowszą i przenieść wszystkich, zrobić backport do LTS, a może poprawić każdą gałąź. Dziś decyduje przeczucie. Aftory ma policzyć, ilu klientów obejmie każda możliwość, kto zostanie i dlaczego, oraz ile to według szacunków producenta kosztuje.

**Wynik wspiera decyzję i jej nie podejmuje.** Strategię wybiera i zatwierdza człowiek.

## 2. Granica z Planerem luk i solverem

| | Planer luk | Strategia poprawek |
|---|---|---|
| Pytanie | Jakie pomiary zebrać w danym czasie | Gdzie wydać poprawkę i kto ją dostanie |
| Wybiera | Podzbiór wielu drobnych działań | Jedną z kilku nazwanych strategii |
| Koszt | Suma minut wybranych działań | Koszty stałe gałęzi, koszty na instalację, koszt utrzymania |
| Wynik | Zadania zbierania dowodów | Decyzja, wydania docelowe, zadania kampanii |

Istniejący `PlanSolver` ([docs/33](33_PLAN_SOLVER.md)) rozwiązuje pokrycie zbiorów w budżecie minut. Nie zna wariantów, które się wykluczają, kosztów stałych ani zależności, a jego cel jest zapisany w kodzie. Rozszerzenie go dla dwóch różnych pytań pogorszyłoby oba. **Solvera nie używamy i nowego nie dodajemy** (ADR-049): strategii jest najwyżej osiem, więc wystarczy policzyć każdą.

Przejmujemy z planera sprawdzone wzory: skrót danych wejściowych, zatwierdzenie z tym skrótem i 409 przy zmianie, zapis tylko do dopisywania, jawne „nie wiadomo”. Instalacje bez dowodu strategia oddaje planerowi: pokazuje ich liczbę i prowadzi do niego.

## 3. Dane wejściowe

| Dane | Skąd | Gdy brakuje |
|---|---|---|
| Temat | Podatność albo znany problem z zatwierdzonymi ocenami | Nie da się zacząć |
| Zakres | Instalacje objęte i nierozstrzygnięte tego tematu | „Nieznane wydanie” to osobna grupa |
| Gałęzie | Kanały polityki z docs/42, ich wsparcie i EOL | Wydanie poza polityką jest w grupie „bez gałęzi” |
| Ścieżki | docs/115 | „Za mało danych” albo „brak potwierdzonej ścieżki” |
| Możliwość poprawki w gałęzi | Podaje osoba: `possible`, `not_possible`, `unknown`, z uzasadnieniem | `unknown` blokuje rekomendację |
| Nakład | Szacunki osoby jako przedział godzin (§5) | Koszt nieznany, bez rekomendacji według kosztu |
| Moce zespołu | Godziny na tydzień: programowanie, testy, wdrożenia, serwis | Czas nieznany |
| Termin | Termin kampanii albo podany przez osobę. Można też porównać bez terminu. Terminy reakcji ([docs/102](102_RESPONSE_TIMES.md)) działają przez termin kampanii | Bez oceny terminu |

**Gałąź to kanał z polityki cyklu życia.** Nie dodajemy drugiego pojęcia. Producent, który potrzebuje gałęzi 4.x i 5.x osobno, zakłada osobne kanały. PSCP-189 sprawdził to na trzech układach: jeden kanał, najnowszy i LTS, kilka wspieranych linii. Trzy testy jednostkowe trzymają te układy. Bez polityki cyklu życia nie ma gałęzi, więc odpowiedź to 409 `no_branches`, a ekran prowadzi do kanałów produktu.

**Najnowsza gałąź** to wspierany kanał domyślny z polityki (nigdy LTS, dopóki jest inny), a gdy go nie ma, wspierany kanał z najpóźniej zarejestrowanym wydaniem. Sama data nie wystarcza: świeży backport w starej linii nie robi z niej najnowszej. **Gałąź LTS** to kanał, który ma „LTS” w nazwie. Obie osoba może zmienić na ekranie, a LTS także odznaczyć.

## 4. Strategia

Strategia mówi dla każdej gałęzi jedno z trzech: `fix_here` (poprawka w tej gałęzi), `move_to` (przenieś do wskazanej gałęzi z poprawką), `not_covered` (świadomie bez poprawki, z powodem).

Aftory proponuje cztery szablony, które osoba może zmienić:

1. poprawka tylko w najnowszej gałęzi, reszta przechodzi do niej;
2. najnowsza gałąź i backport do LTS;
3. osobna poprawka w każdej wspieranej gałęzi;
4. backporty w wybranych gałęziach i przeniesienie pozostałych klientów.

Szablon, którego nie da się zbudować, bo nie ma kanału LTS, nie powstaje i ekran mówi dlaczego. W jednym porównaniu jest od dwóch do ośmiu strategii.

**Planowane wydanie.** Poprawka może jeszcze nie istnieć. Strategia wskazuje wtedy planowane wydanie na podstawie istniejącego: przejmuje jego wymagania i przejścia, a osoba może je zmienić. To założenie jest zapisane i widoczne przy każdym wyniku. Planowane wydanie nie trafia do rejestru wydań i niczego nie poprawia.

## 5. Nakład

Każdy szacunek to przedział `od–do` godzin i źródło („zespół”, „poprzedni backport”). Data jest opcjonalna w API; ekran o nią nie pyta, a za datę wystarcza czas zapisu porównania. Jedna liczba to przedział o równych końcach. Puste pole to „nieznany”, a nie zero. Zero trzeba wpisać.

| Pozycja | Liczona |
|---|---|
| Programowanie, testy, wydanie poprawki | Na gałąź z `fix_here` |
| Utrzymanie dodatkowej gałęzi | Na gałąź i miesiąc, przez podany okres |
| Wdrożenie bezpośrednie, przez wydanie pośrednie, ze zmianą środowiska | Na instalację |
| Kontakt i obsługa klienta | Na klienta |

Aftory nie podpowiada liczb i nie ma wartości domyślnych. Pieniędzy nie liczy: stawki są poufne, a przeliczenie godzin niczego nie zmienia w porównaniu.

## 6. Wynik strategii

Każda instalacja z zakresu trafia do jednej grupy:

| Kod | Na ekranie | Kiedy |
|---|---|---|
| `covered_in_branch` | Poprawka w swojej gałęzi | `fix_here`, ścieżka `direct` albo `via_intermediate` |
| `covered_by_move` | Po przejściu do innej gałęzi | `move_to`, ścieżka `direct` albo `via_intermediate` |
| `needs_environment` | Po zmianie środowiska | Ścieżka `environment_first` |
| `undecided` | Nie wiadomo | Nieznane wydanie albo za mało danych o środowisku |
| `not_covered` | Nieobjęta | Brak ścieżki, gałąź bez poprawki, wydanie bez gałęzi |

Do pokrycia liczą się dwie pierwsze grupy. Trzecia jest pokazana osobno jako „możliwe po modernizacji”. `undecided` nigdy nie jest pokryciem. Każda instalacja z trzech ostatnich grup jest na liście z przyczyną.

Dla strategii pokazujemy: pokrycie (instalacje i klienci), część opartą na danych podanych ręcznie, nakład w czterech pozycjach, liczbę poprawianych gałęzi i utrzymanie, czas oraz stosunek do terminu.

**Czas** liczy się dla każdego zespołu: nakład podzielony przez moce, najpierw programowanie i testy, potem wdrożenia i serwis. Wynik to przedział w tygodniach. `meets_deadline`, gdy cały przedział mieści się przed terminem, `misses_deadline`, gdy cały jest po nim, w pozostałych przypadkach `uncertain`. To przybliżenie bez urlopów, kolejek i okien serwisowych; ekran mówi to wprost.

**Nieznany koszt.** Suma zawierająca nieznaną pozycję brzmi „co najmniej 120 h, brakuje: testy w gałęzi 4.x”. Takiej sumy nie porównuje się z innymi.

## 7. Rekomendacja

Nie ma punktacji ani wag, bo wagi dawałyby pozorną dokładność. Obowiązuje jedna reguła:

> Strategia A jest lepsza od B, gdy pod żadnym względem nie jest gorsza, a pod co najmniej jednym jest lepsza.

Względy: liczba pokrytych instalacji, liczba pokrytych instalacji produkcyjnych, nakład, czas, liczba poprawianych gałęzi. Nakład i czas porównuje się dla tych samych szacunków po obu stronach: A nie jest droższa, gdy jest tak przy każdej wartości z podanych przedziałów. Wspólne pozycje więc się znoszą, a szerokie przedziały nie udają różnicy.

| Wynik | Kiedy |
|---|---|
| `recommended` | Jedna strategia jest lepsza od każdej innej, a dane wystarczają |
| `trade_off` | Żadna nie wygrywa. Aftory pokazuje, co się zyskuje i traci, i wskazuje strategie, które w niczym nie są lepsze od innej, a w czymś są gorsze |
| `not_enough_data` | Brakuje kosztu, możliwości poprawki albo ponad 20% instalacji z zakresu jest `undecided` |

Próg 20% jest ustawieniem porównania i jest widoczny przy wyniku. Uzasadnienie składa się z gotowych zdań z liczbami i listy założeń. `trade_off` będzie częstym wynikiem i to jest uczciwa odpowiedź.

Krytyczność podatności lub błędu i terminy nie zmieniają kolejności. Krytyczność stoi na stronie tematu, a stosunek do terminu i liczba pominiętych instalacji produkcyjnych w tabeli wyniku.

## 8. Zatwierdzenie i dalsza praca

1. Zatwierdza Administrator albo Menedżer bezpieczeństwa, podając uzasadnienie. Wybór innej strategii niż rekomendowana jest dozwolony i też wymaga powodu.
2. Żądanie zawiera skrót danych wejściowych. Serwer liczy od nowa i przy różnicy odpowiada 409.
3. Aftory łączy decyzję z trwającą kampanią tego produktu i tematu albo proponuje jej utworzenie. Nigdy nie powstaje druga kampania dla tej samej pary.
4. Kampania ma dziś jedno wydanie docelowe. Strategia z kilkoma gałęziami potrzebuje celu na instalację, więc `campaign_installations` dostaje opcjonalny cel, który ma pierwszeństwo przed celem kampanii. Reguły zamknięcia się nie zmieniają: liczy się dowód wydania bez problemu.
5. Zadania `analysis` dla backportów i `update` dla instalacji powstają po podglądzie i wyborze osoby.
6. Instalacje `not_covered` zostają w kampanii jako otwarte. Strategia nie jest wyjątkiem ani zamknięciem.

Porównania i decyzje są tylko do dopisywania. Gdy dane się zmienią, porównanie jest oznaczone jako nieaktualne, a decyzja zostaje w historii. Nowa decyzja zastępuje poprzednią i obie są widoczne.

## 9. Ekran

Zakładka **Strategie** w kampanii oraz wejście z podatności i znanego problemu. Jedna tabela: strategie w kolumnach, pokrycie, nakład, czas i termin w wierszach. Pod nią instalacje nieobjęte z przyczynami, założenia i braki. Eksport JSON, CSV, HTML i PDF, po polsku i angielsku. Lista „Strategie” dla całej firmy nie powstaje, dopóki nie będzie takiej potrzeby.

Pusty stan prowadzi do konkretnego braku: „Uzupełnij wymagania wydania 5.1” zamiast „Brak danych”.

## 10. API

| Metoda i ścieżka | Kto |
|---|---|
| `POST /patch-strategies/preview` | Administrator, Menedżer bezpieczeństwa, Operator. Niczego nie zapisuje |
| `POST /patch-strategies` | Te same role. Zapis porównania, od dwóch strategii (inaczej 409 `one_strategy`) |
| `GET /patch-strategies?productId=&vulnerabilityId=` albo `&knownIssueId=`, `GET /patch-strategies/{comparisonId}` i `/export` | Każdy członek z dostępem do produktu |
| `POST /patch-strategies/{comparisonId}/approve` | Administrator, Menedżer bezpieczeństwa |
| `GET /campaigns/{campaignId}/patch-decisions` | Każdy członek z dostępem do produktu |
| `POST /patch-decisions/{decisionId}/tasks` | Operator i wyżej. Najpierw podgląd, potem potwierdzenie |
| `POST /campaigns/{campaignId}/scope/target` | Operator i wyżej. Cel wskazanych instalacji, który ma pierwszeństwo przed celem kampanii |

Odmowy przy zatwierdzaniu: `data_changed` (dane się zmieniły), `decision_changed` (ktoś zdecydował wcześniej), `campaign_needed` (nie ma kampanii i nie podano prowadzącego).

## 11. Bezpieczeństwo i AI

- Porównanie dotyczy jednego produktu, więc uprawnienia do produktów działają bez wyjątków.
- Szacunki i moce są wewnętrzne. Nie trafiają do klienta, webhooków ani pakietu dowodów.
- Tabele z `tenant_id`, RLS, wpisem w `ProductScopes.cs` i blokadą zmian historii.
- AI nie bierze udziału w liczeniu ani w rekomendacji. Objaśnienie wyniku przez istniejącą bramę jest możliwe później, jako osobna funkcja domyślnie wyłączona, tak jak podsumowania z [docs/76](76_AI_REPORTING.md). Nie ma na to zadania.

## 12. Miary odbioru obszaru

- Zestaw kontrolny policzony ręcznie, w tym cztery strategie z §4: pełna zgodność.
- Usunięcie dowolnego kosztu nigdy nie daje `recommended`.
- Zmiana kolejności rekordów nie zmienia wyniku ani skrótu.
- 500 instalacji, 8 strategii, 5 gałęzi: podgląd do 2 s (p95).
- Żadna instalacja nie znika: suma pięciu grup równa się zakresowi.

## 13. Świadomie poza zakresem

Automatyczny wybór strategii, tworzenie backportów i gałęzi w repozytorium, planowanie sprintów, stawki i budżety w walucie, prawdopodobieństwa, uczenie się z historii, solver ILP, optymalizacja wielu produktów naraz.

## 14. Różnice wobec pierwszej wersji opisu

| Miejsce | Wykonanie i powód |
|---|---|
| §4, szablony | Gdy osoba dopisze własną strategię, pytanie niesie wszystkie strategie wprost, także typowe. Dzięki temu zapis zawiera dokładnie to, co było porównane |
| §8, cel na instalację | Decyzja ustawia cel tylko na wydaniach już zarejestrowanych i czyści cele poprzedniej decyzji. Planowane wydanie dostaje zadanie, a cel ustawia się po jego rejestracji |
| §8, zadania | Tylko dla instalacji, które były w porównaniu i do których strategia dociera |
| §5, źródło | Ekran ma jedno pole „Skąd są te godziny” dla całego porównania. API przyjmuje osobne źródło każdego szacunku |
| §8, instalacje spoza kampanii | Odpowiedź na decyzję mówi, ile instalacji dostało cel, ile czeka na rejestrację planowanego wydania i ile strategia obejmuje, choć nie ma ich w kampanii. Tych ostatnich Aftory nie dopisuje samo. Wyłączona z zakresu instalacja nie zachowuje celu po starej decyzji |
| §8, nazwa zadania | Zadanie wymienia własny cel instalacji, jeśli go ma, a nie wydanie docelowe kampanii |
| §9, wejście przed kampanią | Osobna strona `/patch-strategies` otwierana z podatności i znanego problemu. Bez pozycji w menu |
| §8, cele ustawione ręcznie | Nowa decyzja ustawia cele całej kampanii od nowa, więc zastępuje też cele wpisane wcześniej ręcznie. Po decyzji można je znowu zmienić |
| §8, zadanie a planowane wydanie | Gdy droga prowadzi do planowanego wydania, zadanie wymienia jego nazwę. Nie używa wydania docelowego całej kampanii, bo strategia prowadzi gdzie indziej |
| §3, podatność | Porównanie wymaga, żeby podatność była znana w tym produkcie: ze znaleziska, oceny, biuletynu albo kampanii. Kampania pod drugim identyfikatorem tej samej podatności też się liczy |
| §11, nazwy ukrytych produktów | Osoba bez dostępu do powiązanego produktu nie widzi porównania na liście. Przy decyzji w kampanii widzi powód i strategię, a tytuł i własna nazwa strategii są puste |
