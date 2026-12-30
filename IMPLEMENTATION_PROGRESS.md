<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Postęp wdrożenia: znane problemy, ścieżki aktualizacji, strategia poprawek

Plik roboczy sesji autonomicznej z 2026-12-30/31 (polecenie właściciela). Jeden wspólny Draft PR dla PSCP-176–192, za zgodą właściciela. Gałąź: `claude/project-thread-3yt33g`. Bez merge: ostateczny przegląd należy do właściciela.

## Stan

- **Etap:** 1 z 3, Known Issue Intelligence.
- **Ukończone:** —
- **W trakcie:** PSCP-176.
- **Pozostałe:** PSCP-177–192.
- **Ostatni poprawny commit:** patrz `git log`; każdy commit PSCP poniżej ma podany wynik testów.
- **Następna czynność:** model i API rejestru znanych problemów (PSCP-176).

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

## Wyniki testów

(uzupełniane po każdym etapie)

## Problemy i ograniczenia

(uzupełniane na bieżąco)
