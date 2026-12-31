<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Postęp wdrożenia: znane problemy, ścieżki aktualizacji, strategia poprawek

Plik roboczy sesji autonomicznej z 2026-12-30/31 (polecenie właściciela). Jeden wspólny Draft PR dla PSCP-176–192, za zgodą właściciela. Gałąź: `claude/project-thread-3yt33g`. Bez merge: ostateczny przegląd należy do właściciela.

## Stan

- **Etap:** serwer trzech obszarów gotowy (domena, baza z migracjami, API, audyt, eksporty, testy); kontrakt OpenAPI gotowy; trwają ekrany.
- **Ukończone po stronie serwera:** PSCP-176–192.
- **W trakcie:** ekrany (`src/Web`), słowa PL/EN, przewodnik.
- **Pozostałe:** ekrany, demo w przeglądarce (nagranie), pomiar NFR-13, dokumentacja, audyt 12 punktów, raport.
- **Ostatni poprawny commit:** patrz `git log`; każdy commit PSCP jest wypchnięty na gałąź.
- **Następna czynność:** `src/Web/src/api/knownIssues.ts`, `environment.ts`, `upgrades.ts`, `patchStrategies.ts`, potem ekrany w kolejności: znane problemy, środowisko i ścieżki, strategie.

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
