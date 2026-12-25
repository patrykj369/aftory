# 24. Oceny wydań, akceptacja i rewizje (PSCP-015)

[← Ustalenia SCA](23_FINDINGS.md) · [Model stanów](05_DOMAIN_MODEL.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-015, do akceptacji w PR. Spełnia FR-031/032, T-SCA-01 (szkic „not affected” nie zmienia wyniku) i T-SCA-02 (zmiana SBOM lub zniknięcie ustalenia wymaga przeglądu, nigdy nie daje „fixed”).

## Przepływ

1. Administrator, Security Manager lub Operator zapisuje ocenę wydania dla jednej podatności: wynik (`affected`, `not_affected`, `fixed`, `unknown`), uzasadnienie i odwołania do dowodów. `PUT /api/v1/releases/{releaseId}/assessments/{vulnerabilityId}` z `If-Match` zawsze tworzy nową rewizję w stanie `draft`.
2. Security Manager widzi, co zmieni zatwierdzenie (wynik obowiązujący → wynik szkicu, liczba ustaleń), i zatwierdza: `POST /api/v1/assessments/{id}/approve` z `If-Match`. Poprzednia obowiązująca rewizja staje się `superseded`.
3. Nowa rewizja SBOM wydania albo raport skanera, w którym ustalenia już nie ma, przenosi zatwierdzoną ocenę do `review_required`. Wynik wraca do `unknown`, dopóki ktoś nie zatwierdzi nowej rewizji.
4. Ekran wydania ma panel „Oceny wpływu”: lista podatności (najpierw te bez decyzji), szczegóły z historią, edytor rewizji i przycisk zatwierdzenia dla Security Managera.

## Model

| Pole | Znaczenie |
|---|---|
| `revision` | 1, 2, 3… w obrębie wydania i podatności; nigdy nie zmienia się po zapisie |
| `status` | `draft` → `approved` → (`review_required`) → `superseded`. Najwyżej jedna rewizja `approved` lub `review_required` naraz (częściowy indeks unikalny) |
| `sbomRevisionId` | rewizja SBOM, przy której napisano decyzję |
| `reviewReason` | `sbom_changed` lub `finding_not_reported` |
| `effectiveOutcome` (w liście) | wynik rewizji `approved`; w każdym innym przypadku `unknown` |

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Kto zatwierdza | Tylko rola Security Manager. Administrator bez tej roli dostaje 403 | FR-003, docs/07 |
| Zasada czterech oczu | Nie wymagana: Security Manager może zatwierdzić własny szkic. Audyt zapisuje autora i zatwierdzającego osobno | Decyzja właściciela (2026-12-02): bezpieczeństwem często zajmuje się jedna osoba, a system ma jej pomagać w pracy, nie blokować |
| Rewizje | Każdy zapis to nowy wiersz. Triggery blokują DELETE/TRUNCATE i zmianę treści decyzji (wynik, uzasadnienie, dowody, autor, SBOM); zmieniać się mogą tylko pola stanu | ADR-005, ślad decyzji |
| Równoległa edycja | `If-Match` z numerem ostatniej widzianej rewizji (`"0"` dla pierwszej). Brak nagłówka → 428, nieaktualny → 412 z bieżącym `ETag` | Dwie osoby nie nadpiszą się po cichu |
| Zatwierdzenie | Tylko najnowszy szkic; starszy szkic, już zatwierdzony lub zastąpiony → 409. Szkic napisany przy innym SBOM niż bieżący → 409 | Zatwierdza się dokładnie to, co widać, przy aktualnym SBOM |
| Dowody | `fixed` i `not_affected` wymagają co najmniej jednego odwołania (do 20, każde do 500 znaków). Uzasadnienie 10–4000 znaków | Zamknięcie bez dowodu to „unknown” |
| Szkic a wynik | Szkic nigdy nie zmienia wyniku; obowiązuje poprzednia zatwierdzona rewizja albo `unknown` | T-SCA-01 |
| Zmiana SBOM | Outbox `sbom.revision_created` przenosi zatwierdzone oceny napisane przy innym SBOM do `review_required` | FR-013, T-SCA-02 |
| Brak w nowym skanie | Outbox `findings.imported` niesie listę podatności, których ustalenia nowy skan już nie zgłasza; ich zatwierdzone oceny idą do przeglądu. Nic nie staje się `fixed` samo | T-SCA-02: brak zgłoszenia to nie dowód naprawy |
| Podatność bez ustalenia | Można ocenić podatność, której żaden skaner nie zgłosił (np. pytanie klienta). Identyfikator musi pasować do wzorca kontraktu | Oceny nie zależą od jednego skanera |
| Inny numer tej samej podatności | Lista zwraca `linked`: identyfikatory powiązane aliasem i ich zatwierdzoną ocenę tego wydania. Osoba może wypełnić nią formularz; powstaje szkic, który wymaga zatwierdzenia (docs/30, PSCP-120) | FR-030: numery nie są scalane, ale nikt nie musi oceniać dwa razy od zera |
| Potwierdzona tożsamość | Gdy osoba potwierdziła, że numery to jedna podatność, lista ma jeden wiersz pod numerem głównym, a nową ocenę zapisuje się pod nim. Pod innym numerem grupy API odmawia (400 lub 409) i wskazuje główny. Różne oceny → stan `disagree`, wynik „nieznane” | ADR-038, reguły w docs/30 (PSCP-121) |
| Ślad | Audyt `assessment.revised`, `assessment.approved`, `assessment.review_required`. Outbox `assessment.approved` (z poprzednim wynikiem) i `assessment.review_required` dla obliczeń ekspozycji (PSCP-025) | Ekspozycja liczy się z ocen |
| Kolory | Wynik obowiązujący wyróżnia waga i kolor z palety Cobalt, „nieznane” jest wyciszone. Stany wymagające decyzji mają przerywaną ramkę | Zasada palety projektu |

## Testy

- `tests/IntegrationTests/AssessmentTests.cs`: szkic „not affected” liczy się jako unknown, akceptacja tylko przez Security Managera; rewizje, 428/412/409 i historia; walidacja uzasadnienia, dowodów i wyniku; ocena podatności bez ustalenia; nowy SBOM → przegląd i blokada starego szkicu; ustalenie znika ze skanu → przegląd, nie „fixed”; izolacja tenantów; triggery przeciw zmianie i usunięciu.
- `src/Web/src/components/AssessmentsPanel.test.tsx`: szkic jako unknown z podsumowaniem wpływu i zatwierdzeniem, brak przycisku dla Operatora, nowa rewizja na ostatniej, wymagany dowód, 412 z przeładowaniem, przegląd z powodem.
