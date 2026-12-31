<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Postęp wdrożenia: znane problemy, ścieżki aktualizacji, strategia poprawek

Plik roboczy sesji autonomicznej z 2026-12-30/31 (polecenie właściciela). Jeden wspólny Draft PR dla PSCP-176–192, za zgodą właściciela. Gałąź: `claude/project-thread-3yt33g`. Bez merge: ostateczny przegląd należy do właściciela.

## Stan

- **Etap:** gotowe do przeglądu właściciela. Wszystkie trzy obszary są zbudowane i sprawdzone.
- **Ukończone:** PSCP-176–192 (serwer, kontrakt, ekrany PL/EN, przewodniki, demo, dokumentacja, testy), trzy przeglądy i poprawki ich ustaleń, pełna bramka, instalacja z obrazów.
- **W trakcie i pozostałe:** nic w zakresie tego PR.
- **Ostatni poprawny commit:** ostatni na gałęzi. Pełna bramka przeszła na kodzie z drugiego audytu; po niej zmienił się tylko ten plik.
- **Następny krok:** przegląd i decyzja właściciela o PR #164. Po akceptacji, na następnej gałęzi: wiersze PSCP-176–192 do `DONE_TASKS.md` i usunięcie tego pliku.

## Plan i zależności

| Kolejność | Zadania | Co powstaje |
|---|---|---|
| 1 | 176, 177 | Rejestr, oceny wydań, cztery grupy wpływu, ekrany, CSV |
| 2 | 178, 179 | Temat kampanii (podatność albo znany problem), zamknięcie, powrót, webhook |
| 3 | 180, 181 | Komunikat, widok klienta, oświadczenia |
| 4 | 182, 183 | Dane o środowisku, warunki techniczne problemu |
| 5 | 184, 185, 186 | Polityka aktualizacji, ścieżka, gotowość bazy, symulacja |
| 6 | 187, 188 | Plan klienta, eksport, zadania; zależności między produktami |
| 7 | 189, 190, 191, 192 | Gałęzie, strategie, nakład, rekomendacja, historia, decyzja, cel na instalację |
| 8 | audyt | Architektura, kod, bezpieczeństwo, izolacja, migracje, regresja, UX, PL/EN, E2E, build, dokumentacja |

## Decyzje architektoniczne

1. Znany problem ma własne tabele i te same typy wyniku i statusu oceny co podatność. `Exposure` dostaje oceny z tematu kampanii; reguły dowodów, agregacji i zamknięcia pozostają jedne.
2. Treść problemu żyje w rewizjach tylko do dopisywania. Liczy się rewizja zatwierdzona, więc edycja Operatora nie zmienia zakresu przed akceptacją.
3. Klasy danych o środowisku, ścieżki i strategie to czyste funkcje domeny liczone na odczycie, ze skrótem wejścia.

4. Kampania ma dokładnie jeden temat (`VulnerabilityId` albo `KnownIssueId`, sprawdza to baza). Paczki dowodów, CSAF, CRA, VEX, stany instalacji i alerty zostają tylko dla podatności.
5. Zakres startowy kampanii o znanym problemie to wszystkie instalacje w użyciu bez tych, gdzie potwierdzone dane mówią, że warunek problemu nie jest spełniony. Wracają same, gdy dane przestaną to mówić. To odstępstwo od pierwszej wersji docs/114 §6.
6. Powiadomienie o znanym problemie zaczyna tylko człowiek, trafia do kontaktów technicznych i nie ma publicznego odpowiednika.
7. Środowisko: klasy potwierdzone, deklarowane, przeterminowane, sprzeczne, nieznane. Wpis człowieka jest zawsze deklaracją.
8. Ścieżka to przeszukiwanie wszerz po przejściach dozwolonych przez producenta. Brak opisu znaczy „nie potwierdzono”, nigdy „wolno”.
9. Plan aktualizacji i porównanie strategii to dokumenty tylko do zapisu ze skrótem SHA-256; zmianę danych pokazuje porównanie skrótu wejścia.
10. Gałąź poprawki to kanał polityki cyklu życia. Rekomendacja tylko wtedy, gdy strategia w niczym nie jest gorsza i nie brakuje żadnej liczby. Bez wag i bez PlanSolver.
11. Decyzja o strategii uruchamia kampanię albo dołącza do działającej i ustawia wydanie docelowe na instalację tylko dla zarejestrowanych wydań. Zadania z planu i decyzji: najpierw lista, potem potwierdzenie tej samej listy.
12. Zadania z obu miejsc tworzy jedna klasa `CampaignTaskDrafts`.

13. Punkt startu ścieżki wymaga potwierdzonej, aktualnej i pełnej listy serwerów, tak jak potwierdzenie poprawki.

## Audyt po trzech obszarach

Dwa przeglądy tylko do odczytu: bezpieczeństwo z izolacją i poprawność reguł. Nie znalazły dostępu między organizacjami, pól wewnętrznych u klienta ani znanych problemów w VEX, CSAF, CRA i alertach. Znalazły 18 rzeczy, wszystkie poprawione i pokryte testami:

| Ustalenie | Poprawka |
|---|---|
| Dane, które się przeterminowały, nie przywracały instalacji do kampanii | Przegląd okresowy i próba zamknięcia sprawdzają to zawsze |
| Ścieżka i strategia nie patrzyły na potwierdzenie listy serwerów | Bez potwierdzonej listy wynik jest nierozstrzygnięty, pole `serverList` |
| Potwierdzony fakt o całej instalacji przeczył serwerom i nikt tego nie widział | Warunek zostaje nierozstrzygnięty |
| Zadanie z decyzji nazywało wydanie docelowe kampanii zamiast planowanego | Nazwa planowanego wydania |
| Czas z przesunięciem strefy dawał błąd 500, puste elementy listy też | Zapis w UTC, odpowiedź 400 |
| Osoba z ograniczonym dostępem dostawała błąd 500 albo tytuł z nazwą ukrytego produktu | Podatność musi być znana w produkcie, tytuły są ukryte |
| Zatwierdzenie wydań zatwierdzało szkic, którego nikt nie czytał | Pole `issueRevision`, 412 przy innej wersji |
| Dało się wysłać tekst sprzed zmiany opisu problemu | 409, dopóki ktoś nie sprawdzi tekstu |
| Ponowne zatwierdzenie nadpisywało, kto zatwierdził pierwszy | Zostaje pierwszy zapis |
| Kampania pod drugim identyfikatorem podatności nie była znajdowana | Porównanie całej grupy identyfikatorów |
| Wycofanie problemu mogło zbiec się z ponownym otwarciem kampanii | Blokada wiersza |
| Limit 50 powiadomień był wspólny dla podatności i problemów | Limit na rodzaj |
| Ta sama paczka danych zapisywała się dwa razy (dokładność czasu) | Zaokrąglenie do mikrosekundy |
| Wielkość liter roli serwera | Bez znaczenia |
| „Porównaj ponownie” gubiło typowe strategie | Są budowane od nowa przed porównaniem |

Pomiar NFR-13 wykazał jeszcze jedno: porównanie strategii trwało 6,7 s (p95). Po poprawce 1,7 s, przy limicie 2 s (docs/115 §12).

## Drugi audyt (2026-12-31, na prośbę właściciela)

Pierwszy audyt pytał głównie o bezpieczeństwo i reguły. Drugi porównał wszystkie trzy obszary z ich opisem krok po kroku: serwer, ekrany, eksporty, dokumentację. Znalazł około 50 rzeczy. Dostępu między organizacjami ani znanych problemów w VEX, CSAF, CRA i alertach nie znalazł. Najważniejsze, poprawione i pokryte testami:

| Ustalenie | Poprawka |
|---|---|
| Komunikat podawał klientowi wydanie docelowe kampanii, choć jego instalacja miała własne | Każda instalacja ma w tekście swoje wydanie |
| Po backporcie Aftory brało starszy kanał za najnowszy i nie umiało nic zarekomendować | Najnowszy jest kanał domyślny, osoba może wskazać inny; to samo z LTS |
| Nietypowo zapisana wersja składnika mogła wyłączyć klienta z zakresu | Zapis, którego nie da się porównać, daje „nie wiadomo” |
| Gotowe polecenie do wysyłania danych o środowisku, pokazane na stronie źródła, było odrzucane, bo nie miało czasu obserwacji | Polecenie ma czas i wyjaśnienie, co wpisać |
| Podsumowania AI nie działały dla kampanii o znanym problemie | Działają, a numer problemu nie wychodzi poza Aftory |
| Decyzja o strategii zostawiała stary cel na instalacji wyłączonej z zakresu i nie mówiła, co zrobiła | Cele są czyszczone, odpowiedź i ekran podają liczby |
| Zespół bez pracy w danej strategii blokował policzenie czasu | Zero godzin nie wymaga mocy |
| Nie dało się porównać strategii bez terminu kampanii ani bez kanału LTS | Oba wybory są na ekranie i w API |
| Eksport porównania nie zawierał tego, co wpisali ludzie, ani powodów braku strategii | Pełna zawartość, nazwy jak na ekranie |
| Czekająca zmiana opisu ukrywała nowe powiązania, a zmiana opisu gubiła warunek na usuniętym składniku | Obie wersje są widoczne, warunek zostaje |
| Problemy i oceny czekające na zatwierdzenie nie trafiały do „Do zrobienia” | Trafiają, z podziałem na problem, zmianę i wydania |
| W kampanii o znanym problemie zostawały słowa „podatna” i „podatność” | Słowa zależą od tematu kampanii |
| Znany problem mógł stać w Przeglądzie nad podatnością | Podatności są zawsze wyżej |
| Lista aktualizacji nie mówiła, dlaczego nie ma drogi | Podaje powód: nieopisane albo zabronione |

Dokumentacja (docs/114–116, docs/22, kontrakt) mówi teraz to, co robi kod.

Świadomie zostaje: powody, dla których typowa strategia nie powstała, znikają po dopisaniu własnej strategii; oświadczenie klienta zapisane z datą wsteczną patrzy na wydanie działające w chwili zapisu; „Dopuść ze wszystkich wydań kanału” nie wymienia pominiętych, nowszych wydań.

## Wyniki testów

| Co | Wynik |
|---|---|
| Testy jednostkowe | 1484 z 1484 |
| Testy integracyjne na PostgreSQL, w tym izolacja organizacji, dostęp do produktów i aktualizacja bazy z danymi ze starszej wersji | 645 z 645 |
| Ekrany (Vitest), typy, lint, budowanie | 643 z 643 |
| Kontrakt API (OpenAPI, schematy, CSV) | 28 z 28 |
| `scripts/check.sh --skip-php`: format, budowanie bez ostrzeżeń, audyt zależności, SBOM, licencje, skan sekretów, SDK poza PHP | wszystkie wykonane kroki przeszły; dwa z 231 scenariuszy SDK nie zdążyły, gdy maszyna była przeciążona równoległymi testami, i przeszły w powtórce (66 z 66) |
| „Pierwszy dzień klienta”: paczka i obrazy zbudowane, zainstalowane lokalnie i przeklikane w przeglądarce, z nowymi obszarami | 27 z 27 kroków |
| Demo: przejście ekranów w PL/EN i dwóch motywach, instrukcje w pięciu rolach | 625 ekranów w 4 wariantach, bez błędów |
| Strona produktu | 87 z 87, budowanie przeszło |
| Wydajność: 500 instalacji, 1500 serwerów, 50 wydań, 8 strategii (p95, limit 2 s) | wpływ 0,14 s, gotowość 1,73 s, strategie 1,73 s |

## Problemy znalezione przy odbiorze

- Dwa wydania o tej samej etykiecie wersji wyglądały tak samo na listach, w planach i w porównaniu strategii. Teraz mają przy etykiecie identyfikator, tak jak w komunikatach.
- Wygenerowany plik migracji stracił nagłówek licencji; przywrócony.
- Skan sekretów wziął ucięty klucz zadania z nagrania demo za hasło. Wyjątek dla tego jednego pola obejmuje teraz także uciętą wartość.

## Ograniczenia

- Czas opisania produktu z 10 wydaniami przez człowieka (ryzyko R-24) nie był mierzony.
- SDK dla PHP nie było testowane, bo w kontenerze nie ma PHP. Ten PR go nie zmienia.
- Nowych ekranów nie sprawdzono na prawdziwym telefonie, z czytnikiem ekranu ani w Firefoksie i Safari.
