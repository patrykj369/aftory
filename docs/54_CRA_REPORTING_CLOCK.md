<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 54. Zegar zgłoszeń CRA: aktywnie wykorzystywane podatności i poważne incydenty (PSCP-085, PSCP-101)

[← Pakiet dowodów](53_EVIDENCE_PACK.md) · [KEV i EPSS](51_EXPLOIT_DATA.md) · [Decyzje](16_DECISION_RECORD.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Powiadomienia webhook →](55_WEBHOOKS.md)

Status: podatności w PSCP-085 (PR #57), poważne incydenty w PSCP-101 (PR #83).

- **AC PSCP-085:** ślad, kiedy producent się dowiedział (§2) i co i kiedy zrobił (§3), z terminami 24 h, 72 h i 14 dni (§1); bez wysyłki do ENISA i bez deklaracji zgodności (§5).
- **AC PSCP-101:** drugi rodzaj sprawy, 24 h, 72 h i raport do miesiąca od zgłoszenia (§1a), ten sam ślad tylko do dopisywania, materiał do zgłoszenia ([docs/76](76_AI_REPORTING.md) §5), bez wysyłki do SRP.

Zakres CRA i mapę luk opisuje [docs/77](77_CRA_SCOPE.md) (PSCP-057). Ta funkcja nie rozstrzyga, czy CRA dotyczy danego produktu ani czy podatność jest „aktywnie wykorzystywana” albo incydent „poważny” w rozumieniu rozporządzenia: tę ocenę robi człowiek, a Aftory liczy terminy od czasu, który ten człowiek podał.

## 1. Terminy

Rozporządzenie (UE) 2024/2847, art. 14 ust. 2; obowiązki zgłoszeń stosuje się od 11 września 2026 r., zgłoszenia składa się przez Single Reporting Platform prowadzoną przez ENISA. Źródła sprawdzone 2026-12-13: [Komisja Europejska, CRA reporting](https://digital-strategy.ec.europa.eu/en/policies/cra-reporting), [tekst rozporządzenia](https://eur-lex.europa.eu/eli/reg/2024/2847/oj).

| Etap | Termin w Aftory | Stan |
|---|---|---|
| Wczesne ostrzeżenie (art. 14 ust. 2 lit. a) | czas uzyskania wiedzy + 24 h | `due`, `overdue`, `done_on_time`, `done_late` |
| Zgłoszenie podatności (lit. b) | czas uzyskania wiedzy + 72 h | jak wyżej |
| Raport końcowy (lit. c) | pierwszy „środek naprawczy dostępny” + 14 dni | `waiting_for_corrective` do czasu poprawki, potem jak wyżej |
| Poinformowanie użytkowników (art. 14 ust. 8) | bez stałego terminu, zapisany czas | — |

Zegar (`CraDeadlines.Compute`, domena) jest deterministyczny: liczy się pierwszy krok danego typu, termin porównuje się z czasem zdarzenia (`occurredAt`), a nie z czasem zapisu. Sprawa zamknięta jako `not_actively_exploited` ma niewykonane etapy jako `not_required`; to, co zrobiono, zostaje jako zrobione.

### 1a. Poważny incydent (art. 14 ust. 3–5)

Sprawa ma rodzaj (`kind`): `vulnerability` albo `severe_incident`. Dwa pierwsze terminy są takie same, raport końcowy liczy się inaczej:

| Etap | Termin w Aftory | Stan |
|---|---|---|
| Wczesne ostrzeżenie (art. 14 ust. 4 lit. a) | czas uzyskania wiedzy + 24 h | jak dla podatności |
| Zgłoszenie incydentu (lit. b) | czas uzyskania wiedzy + 72 h | jak dla podatności |
| Raport końcowy (lit. c) | pierwsze złożone zgłoszenie + miesiąc kalendarzowy | `waiting_for_notification` do czasu zgłoszenia |

Miesiąc od 31 stycznia kończy się ostatniego dnia lutego, o tej samej godzinie UTC. Środek naprawczy zapisuje się tak samo, ale nie uruchamia żadnego terminu incydentu.

Zamiast podatności osoba podaje: nazwę incydentu (do 200 znaków, bez danych klienta), powód uznania go za poważny według art. 14 ust. 5 (`data_or_functions`: ochrona ważnych danych lub funkcji, `malicious_code`: złośliwy kod w produkcie albo u użytkownika) i, jeśli wiadomo, czy podejrzewa działanie bezprawne lub złośliwe. Aftory nie ocenia, czy incydent jest poważny.

Incydent, który okazał się niegroźny, zamyka się jako `not_severe` z uzasadnieniem. Jeżeli to samo zdarzenie jest też wykorzystaniem podatności w produkcie, są to dwie sprawy, bo mają różne terminy. Bazy pilnuje warunek `CK_cra_cases_subject`: incydent nie ma podatności, a podatność nie ma nazwy.

## 2. Kiedy producent się dowiedział

Otwarcie sprawy (`POST /api/v1/cra-cases`) to oświadczenie osoby: podatność (identyfikator znany organizacji), opcjonalnie produkt, czas uzyskania wiedzy, skąd wiadomo (zgłoszenie klienta, KEV, threat intelligence, organ lub CSIRT, badacz, własny monitoring, inne) i notatka. Czas nie może być w przyszłości. Jedna otwarta sprawa na podatność i produkt, a dla incydentu na nazwę i produkt. KEV nie jest źródłem wiedzy o incydencie.

Błędny czas poprawia krok `awareness_corrected` z uzasadnieniem; zegar liczy od najnowszej poprawki, a ślad zachowuje pierwotny czas i wszystkie poprawki.

Podpowiedzi (`GET /api/v1/cra-candidates`): podatności organizacji, które wymienia najnowszy wgrany plik KEV (po CVE albo aliasie CVE ze skanera, jak w PSCP-083) i które nie mają sprawy. Wpis KEV to publiczny sygnał wykorzystywania, nie wiedza producenta, więc Aftory nie otwiera sprawy sam i nie zakłada, że czas uzyskania wiedzy to data wpisu. Bez wgranego pliku KEV lista jest pusta i odpowiedź to mówi.

## 3. Co i kiedy zrobiono

`POST /api/v1/cra-cases/{caseId}/steps` dopisuje krok z czasem zdarzenia (nie w przyszłości): złożone wczesne ostrzeżenie (z listą państw członkowskich, kody UE), złożone zgłoszenie, dostępny środek naprawczy (opcjonalnie wydanie produktu), złożony raport końcowy, poinformowani użytkownicy, poprawka czasu wiedzy, notatka, zamknięcie. Numer referencyjny (np. numer sprawy na platformie zgłoszeń) zapisuje się bez treści zgłoszenia.

Reguły: raport końcowy podatności dopiero po środku naprawczym, incydentu dopiero po zgłoszeniu; zamknięcie `completed` dopiero po raporcie końcowym; `not_actively_exploited` (tylko podatność), `not_severe` (tylko incydent), `awareness_corrected` i `note` wymagają uzasadnienia; po zamknięciu nic nie można dopisać (409), a ponowne wykorzystanie to nowa sprawa.

`cra_cases` i `cra_steps` są tylko do dopisywania (wyzwalacze, docs/47 §5) i objęte RLS. Każde otwarcie i krok w audycie (`cra.case_opened`, `cra.step_recorded`); nazwa incydentu do audytu nie trafia.

Na ekranie sprawy przy środku naprawczym wybiera się wydanie z poprawką z listy wydań produktu (etykieta i identyfikator builda). Po zapisaniu kroku formularz proponuje następny z bieżącym czasem; każdy inny krok nadal można wybrać (PSCP-122).

## 4. Dostęp

Otwiera sprawy i zapisuje kroki Security Manager albo Administrator: to decyzja regulacyjna producenta. Każda rola, w tym viewer, czyta sprawy, ślad i podpowiedzi. Trasy w macierzy docs/47 §7; sprawa innej organizacji daje 404 (`CrossTenantSweepTests`). Kontrakt draft.35, incydenty draft.53.

W aplikacji: Zgłoszenia CRA (lista otwartych spraw od najbliższego terminu, podpowiedzi z KEV, otwarcie sprawy, zamknięte sprawy) i strona sprawy (terminy, ślad, zapis kroku).

## 5. Czego nie ma

- Wysyłki do ENISA, CSIRT ani nikogo innego, także przypomnień poza aplikacją; webhook organizacji (PSCP-086, [docs/55](55_WEBHOOKS.md)) może przypomnieć o bliskim i minionym terminie, ale niczego nie zgłasza.
- Treści zgłoszeń i formularzy platformy; Aftory trzyma czasy i numery referencyjne.
- Raportu pośredniego na żądanie CSIRT (art. 14 ust. 6) jako osobnego terminu; zapisuje się go notatką.
- Oceny, czy produkt podlega CRA, i deklaracji zgodności; to decyzja producenta ([docs/77](77_CRA_SCOPE.md) §2).

Materiał do każdego zgłoszenia (co jest zapisane, czego brakuje) i opcjonalny lokalny szkic tekstu: PSCP-098, [docs/76](76_AI_REPORTING.md) §5. Nic się tam nie zapisuje w sprawie i nic nie jest wysyłane.
