<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 54. Zegar zgłoszeń CRA dla aktywnie wykorzystywanych podatności (PSCP-085)

[← Pakiet dowodów](53_EVIDENCE_PACK.md) · [KEV i EPSS](51_EXPLOIT_DATA.md) · [Decyzje](16_DECISION_RECORD.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Powiadomienia webhook →](55_WEBHOOKS.md)

Status: zaimplementowane w PSCP-085 (PR #57).

- **AC PSCP-085:** ślad, kiedy producent się dowiedział (§2) i co i kiedy zrobił (§3), z terminami 24 h, 72 h i 14 dni (§1); bez wysyłki do ENISA i bez deklaracji zgodności (§5).

Zakres CRA i mapę luk opisuje [docs/77](77_CRA_SCOPE.md) (PSCP-057). Ta funkcja nie rozstrzyga, czy CRA dotyczy danego produktu ani czy podatność jest „aktywnie wykorzystywana” w rozumieniu rozporządzenia: tę ocenę robi człowiek, a Aftory liczy terminy od czasu, który ten człowiek podał.

## 1. Terminy

Rozporządzenie (UE) 2024/2847, art. 14 ust. 2; obowiązki zgłoszeń stosuje się od 11 września 2026 r., zgłoszenia składa się przez Single Reporting Platform prowadzoną przez ENISA. Źródła sprawdzone 2026-12-13: [Komisja Europejska, CRA reporting](https://digital-strategy.ec.europa.eu/en/policies/cra-reporting), [tekst rozporządzenia](https://eur-lex.europa.eu/eli/reg/2024/2847/oj).

| Etap | Termin w Aftory | Stan |
|---|---|---|
| Wczesne ostrzeżenie (art. 14 ust. 2 lit. a) | czas uzyskania wiedzy + 24 h | `due`, `overdue`, `done_on_time`, `done_late` |
| Zgłoszenie podatności (lit. b) | czas uzyskania wiedzy + 72 h | jak wyżej |
| Raport końcowy (lit. c) | pierwszy „środek naprawczy dostępny” + 14 dni | `waiting_for_corrective` do czasu poprawki, potem jak wyżej |
| Poinformowanie użytkowników (art. 14 ust. 8) | bez stałego terminu, zapisany czas | — |

Zegar (`CraDeadlines.Compute`, domena) jest deterministyczny: liczy się pierwszy krok danego typu, termin porównuje się z czasem zdarzenia (`occurredAt`), a nie z czasem zapisu. Sprawa zamknięta jako `not_actively_exploited` ma niewykonane etapy jako `not_required`; to, co zrobiono, zostaje jako zrobione.

## 2. Kiedy producent się dowiedział

Otwarcie sprawy (`POST /api/v1/cra-cases`) to oświadczenie osoby: podatność (identyfikator znany organizacji), opcjonalnie produkt, czas uzyskania wiedzy, skąd wiadomo (zgłoszenie klienta, KEV, threat intelligence, organ lub CSIRT, badacz, własny monitoring, inne) i notatka. Czas nie może być w przyszłości. Jedna otwarta sprawa na podatność i produkt.

Błędny czas poprawia krok `awareness_corrected` z uzasadnieniem; zegar liczy od najnowszej poprawki, a ślad zachowuje pierwotny czas i wszystkie poprawki.

Podpowiedzi (`GET /api/v1/cra-candidates`): podatności organizacji, które wymienia najnowszy wgrany plik KEV (po CVE albo aliasie CVE ze skanera, jak w PSCP-083) i które nie mają sprawy. Wpis KEV to publiczny sygnał wykorzystywania, nie wiedza producenta, więc Aftory nie otwiera sprawy sam i nie zakłada, że czas uzyskania wiedzy to data wpisu. Bez wgranego pliku KEV lista jest pusta i odpowiedź to mówi.

## 3. Co i kiedy zrobiono

`POST /api/v1/cra-cases/{caseId}/steps` dopisuje krok z czasem zdarzenia (nie w przyszłości): złożone wczesne ostrzeżenie (z listą państw członkowskich, kody UE), złożone zgłoszenie, dostępny środek naprawczy (opcjonalnie wydanie produktu), złożony raport końcowy, poinformowani użytkownicy, poprawka czasu wiedzy, notatka, zamknięcie. Numer referencyjny (np. numer sprawy na platformie zgłoszeń) zapisuje się bez treści zgłoszenia.

Reguły: raport końcowy dopiero po środku naprawczym; zamknięcie `completed` dopiero po raporcie końcowym; `not_actively_exploited`, `awareness_corrected` i `note` wymagają uzasadnienia; po zamknięciu nic nie można dopisać (409), a ponowne wykorzystanie to nowa sprawa.

`cra_cases` i `cra_steps` są tylko do dopisywania (wyzwalacze, docs/47 §5) i objęte RLS. Każde otwarcie i krok w audycie (`cra.case_opened`, `cra.step_recorded`).

## 4. Dostęp

Otwiera sprawy i zapisuje kroki Security Manager albo Administrator: to decyzja regulacyjna producenta. Każda rola, w tym viewer, czyta sprawy, ślad i podpowiedzi. Trasy w macierzy docs/47 §7; sprawa innej organizacji daje 404 (`CrossTenantSweepTests`). Kontrakt draft.35.

W aplikacji: Zgłoszenia CRA (lista otwartych spraw od najbliższego terminu, podpowiedzi z KEV, otwarcie sprawy, zamknięte sprawy) i strona sprawy (terminy, ślad, zapis kroku).

## 5. Czego nie ma

- Wysyłki do ENISA, CSIRT ani nikogo innego, także przypomnień poza aplikacją; webhook organizacji (PSCP-086, [docs/55](55_WEBHOOKS.md)) może przypomnieć o bliskim i minionym terminie, ale niczego nie zgłasza.
- Treści zgłoszeń i formularzy platformy; Aftory trzyma czasy i numery referencyjne.
- Poważnych incydentów (art. 14 ust. 3), które mają inny raport końcowy (miesiąc); propozycja PSCP-101.
- Oceny, czy produkt podlega CRA, i deklaracji zgodności; to decyzja producenta ([docs/77](77_CRA_SCOPE.md) §2).

Materiał do każdego zgłoszenia (co jest zapisane, czego brakuje) i opcjonalny lokalny szkic tekstu: PSCP-098, [docs/76](76_AI_REPORTING.md) §5. Nic się tam nie zapisuje w sprawie i nic nie jest wysyłane.
