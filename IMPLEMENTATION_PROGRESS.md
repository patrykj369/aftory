<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Postęp wdrożenia: znane problemy, ścieżki aktualizacji, strategia poprawek

Plik roboczy sesji autonomicznej z 2026-12-30/31 (polecenie właściciela). Jeden wspólny Draft PR dla PSCP-176–192, za zgodą właściciela. Gałąź: `claude/project-thread-3yt33g`. Bez merge: ostateczny przegląd należy do właściciela.

## Stan

- **Etap:** wszystkie trzy obszary gotowe na serwerze, w kontrakcie i na ekranach. Trwa odbiór: pełna regresja, demo, wdrożenie lokalne, raport.
- **Ukończone:** PSCP-176–192 (serwer, kontrakt, ekrany PL/EN, przewodniki, demo, dokumentacja, testy), dwa audyty i poprawki ich ustaleń.
- **Pozostałe:** pełna regresja po poprawkach, nowe nagranie demo i zdjęcia strony, bramka `scripts/check.sh`, pierwszy dzień na czystej kopii, obrazy, raport końcowy.
- **Ostatni poprawny commit:** patrz `git log`; każdy commit jest wypchnięty na gałąź.
- **Po akceptacji właściciela (następna gałąź):** wiersze PSCP-176–192 do `DONE_TASKS.md` i usunięcie tego pliku.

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

## Wyniki testów

| Co | Wynik |
|---|---|
| Rachunek strategii (`PatchStrategyTests`, jednostkowe) | 11 z 11 |
| Rachunek ścieżek (`UpgradePathTests`) | 21 z 21 |
| Strategie na bazie (`PatchStrategyTests`, integracyjne) | 5 z 5 |
| Ścieżki na bazie (`UpgradeTests`) | 6 z 6 |
| Środowisko na bazie (`EnvironmentTests`) | 6 z 6 |
| Znane problemy, kampania, powiadomienie | 15 z 15 |
| Izolacja organizacji (`CrossTenantSweepTests`), trasy, strażnicy tabel | 13 z 13 |
| Dostęp do wybranych produktów (`ProductPermissionLeakTests`) | 8 z 8 (dwa uruchomienia: 7, potem poprawiony jeden) |
| Kontrakt (`contracts`) | 28 z 28 |

## Problemy i ograniczenia

- Test jednostkowy `A_self_contained_application_is_measured` nie przechodzi w kontenerze chmurowym także na `main` (SDK 10.0.0-rtm).
