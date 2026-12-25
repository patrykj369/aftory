<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 103. Przepływy „gdy… to…” (PSCP-150)

[← Terminy reakcji](102_RESPONSE_TIMES.md) · [Zespoły i eskalacja](101_TEAMS_ESCALATION.md) · [Alerty bezpieczeństwa](69_SECURITY_ALERTS.md) · [Słownik](98_GLOSSARY.md)

Decyzja właściciela z 2026-12-25. Reguły alertów mówią, kto ma dostać wiadomość o nowym alercie. Przepływ łączy dowolne zdarzenie z życia alertu z działaniami, które Aftory wykonuje samo.

## 1. Z czego składa się przepływ

| Część | Możliwości |
|---|---|
| Gdy | powstaje nowy alert, zamknięty otwiera się ponownie, rośnie priorytet, podatność trafia do CISA KEV, pasuje więcej wydań, alert eskaluje, zbliża się lub mija termin, ktoś potwierdza odbiór, alert zostaje zamknięty |
| Jeśli | najniższy priorytet, tylko CISA KEV, wybrane produkty, wybrane zespoły; brak warunku znaczy „zawsze” |
| To | od 1 do 5 działań, po kolei |

| Działanie | Co robi |
|---|---|
| Powiadom (`notify`) | zespół, role lub osoby; w aplikacji, a innymi kanałami tak, jak ustalają reguły obejmujące alert |
| Przekaż alert (`hand_over`) | oddaje alert zespołowi, tak samo jak zrobiłaby to osoba (docs/101) |
| Wyślij do webhooka (`webhook`) | podpisana wiadomość bez nazw, tylko z linkiem (docs/55) |
| Przygotuj komunikat (`propose_notice`) | szkic komunikatu do klientów; zatwierdza go i wysyła człowiek |

Przepływ nigdy nie wysyła niczego do klientów ani do urzędów, nie zmienia oceny i nie zamyka alertu. To zostaje przy ludziach.

## 2. Kiedy rusza

Zadanie `flows.run` powstaje w tej samej transakcji co zdarzenie, więc zdarzenie bez zadania nie istnieje. Organizacja bez włączonego przepływu nie dostaje takich zadań. Klucz przepływu i zdarzenia jest unikalny: powtórzone zadanie niczego nie robi drugi raz. Przepływ reaguje na zdarzenia, które nastąpią po jego zapisaniu.

Przekazanie alertu nie jest zdarzeniem, na które przepływ może czekać. Dzięki temu dwa przepływy nie będą odsyłać sobie alertu bez końca.

## 3. Co zostaje w historii

Każde uruchomienie zapisuje wynik każdego działania: zrobione albo pominięte, z powodem (nie było kogo powiadomić, alert był zamknięty, zespół już go miał, zespół lub webhook nie istnieje). Tabela uruchomień jest tylko do dopisywania. Alert przekazany przez przepływ ma w historii jego nazwę zamiast osoby.

Zanim ktoś zapisze przepływ, formularz mówi, ile razy uruchomiłby się w ostatnich 30 dniach. Liczy zdarzenia, które naprawdę były.

## 4. Kto może

Przepływy zmienia Administrator, bo działają bez pytania. Menedżer bezpieczeństwa widzi je i ich historię. Zespołu, którego używa przepływ, nie da się usunąć. Audyt: `alert_flow.created`, `alert_flow.changed`, `alert_flow.removed`. Tabele `alert_flows` i `alert_flow_runs` mają RLS.

API: `GET/POST /alert-flows`, `POST /alert-flows/preview`, `PUT/DELETE /alert-flows/{id}`, `GET /alert-flows/{id}/runs`. Do 50 przepływów na organizację.

## 5. Testy

`FlowRulesTests` (dopasowanie), `AlertTests.A_flow_does_its_actions_once_per_event_in_order_and_keeps_what_came_of_them` (baza, role, kolejność, brak powtórek, pominięcia), `Flows.test.tsx`.

## 6. Ograniczenia

- Źródłem zdarzeń są alerty. Przepływ nie rusza po zdarzeniu z kampanii, instalacji ani zgłoszenia.
- Nie ma działania „otwórz kampanię”: zakres kampanii zatwierdza człowiek.
- Nie ma opóźnień ani gałęzi „w przeciwnym razie”. Czekanie na reakcję robi eskalacja i terminy.
