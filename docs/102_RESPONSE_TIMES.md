<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 102. Terminy reakcji na alerty (PSCP-148)

[← Zespoły i eskalacja](101_TEAMS_ESCALATION.md) · [Przepływy](103_FLOWS.md) · [Alerty bezpieczeństwa](69_SECURITY_ALERTS.md) · [Słownik](98_GLOSSARY.md)

Decyzja właściciela z 2026-12-25. Eskalacja pilnuje, żeby ktoś zobaczył alert. Terminy pilnują, żeby sprawa została też oceniona i zamknięta.

## 1. Co się mierzy

Administrator ustawia godziny osobno dla każdego priorytetu. Każde pole może zostać puste, czyli bez terminu.

| Krok | Zrobiony, gdy |
|---|---|
| Potwierdzić odbiór (`acknowledge`) | ktoś potwierdził alert |
| Ocenić wydania (`assess`) | każde dopasowane wydanie ma zatwierdzoną ocenę inną niż „nieznana”, według tej samej reguły, co wszędzie (docs/30) |
| Zamknąć alert (`close`) | alert jest zamknięty |

Od 1 do 8760 godzin, a późniejszy krok nie może mieć krótszego czasu niż wcześniejszy. Dopóki organizacja nic nie ustawi, Aftory niczego nie mierzy i ekran to mówi. Formularz podpowiada wartości na start (4 h, 24 h i 7 dni dla natychmiastowych), ale same się nie włączają.

To terminy, które firma daje sama sobie. Nie zastępują terminów ustawowych: te dla CRA liczy osobna sprawa (docs/84).

## 2. Od kiedy liczy się czas

Od utworzenia alertu, a po ponownym otwarciu albo podniesieniu priorytetu od tej chwili. Przekazanie innemu zespołowi zaczyna od nowa tylko czas na potwierdzenie. Terminy oceny i zamknięcia się nie przesuwają, więc podawanie alertu dalej nie kupuje czasu.

Stan kroku liczy jedna funkcja (`Deadlines.Of`), z której korzystają ekran i worker: w terminie, termin blisko (została jedna czwarta czasu lub mniej), po terminie, zrobione.

## 3. Kto się dowiaduje

Worker sprawdza terminy co 5 minut (`Worker:AlertDeadlineMinutes`). O każdym terminie mówi najwyżej dwa razy: gdy jest blisko i gdy minął. Historia alertu zapamiętuje, co powiedziano (`deadline_near`, `deadline_missed`), więc drugi worker ani restart niczego nie powtarza.

| Kiedy | Kto |
|---|---|
| termin blisko | właściciel alertu, a bez niego osoba na dyżurze zespołu |
| po terminie | właściciel i prowadzący zespół |
| nie ma ani właściciela, ani zespołu | administratorzy i menedżerowie bezpieczeństwa |

Wiadomość jest zawsze w aplikacji. E-mailem, SMS-em i webhookiem idzie wtedy, gdy obejmuje alert reguła z takim kanałem, razem z jej cichymi godzinami. Terminy, które minęły, zanim organizacja je ustawiła albo zmieniła, są oznaczane bez wysyłania wiadomości, bo nikt nie mógł ich dotrzymać.

## 4. Gdzie to widać

Lista alertów ma kolumnę „Termin”, filtr, sortowanie i licznik po terminie. Szczegół alertu pokazuje trzy kroki obok siebie. Przegląd mówi, ile nowych alertów jest po terminie. Ustawienie jest w „Alerty i powiadomienia”.

API: `GET /response-targets` (każda rola), `PUT /response-targets` (Administrator, z `revision`), pole `deadlines` w alertach. Audyt: `response_targets.changed`. Tabela `response_targets` ma RLS.

## 5. Testy

`DeadlinesTests` (stany, przekazanie, brak terminów), `AlertTests.Response_times_warn_whoever_answers_before_and_after_a_deadline_once_and_stop_when_the_step_is_done` (baza, role, konflikt, brak powtórek), `ResponseTargets.test.tsx`, `SecurityAlerts.test.tsx`.

## 6. Ograniczenia

- Czas biegnie całą dobę. Nie ma godzin pracy ani świąt.
- Jeden zestaw terminów na organizację, bez osobnych dla klienta albo produktu.
- „Zamknąć alert” nie znaczy, że klienci mają poprawkę. Wdrożenia u klientów pilnuje termin kampanii.
