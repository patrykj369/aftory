<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 100. Próba alarmowa (PSCP-145)

[← Planer luk](99_GAP_PLANNER.md) · [Źródła podatności](68_ADVISORY_MONITORING.md) · [Reguły stanu instalacji](05_DOMAIN_MODEL.md)

Decyzja właściciela z 2026-12-25. Osoba zakłada, że dziś wyszła podatność w składniku, którego używa firma, i widzi, których klientów by dotknęła, czego nikt nie wie i ile zajęłoby ustalenie tego. Spełnia FR-058.

## Co jest prawdziwe, a co zmyślone

Zmyślona jest tylko podatność. SBOM wydań, dowody z instalacji, silnik stanu i planer są te same, co na co dzień.

- `GET /api/v1/drill/components?search=` podaje składniki z najnowszych SBOM, najczęściej używane na początku, najwyżej 50.
- `GET /api/v1/drill?ecosystem=&name=&introduced=&fixedIn=` liczy próbę. `introduced` należy do zakresu, `fixedIn` już nie. Bez zakresu liczą się wszystkie wersje. Ekosystem, dla którego nie umiemy porównać wersji, nie przyjmuje zakresu (400).

## Ocena wydania

| Wynik | Kiedy |
|---|---|
| `hit` | Najnowszy SBOM wydania ma składnik w tym zakresie |
| `clear` | SBOM jest, a składnika w tym zakresie nie ma |
| `undecided` | Składnik jest, ale wersji nie da się porównać albo jej nie podano |
| `no_sbom` | Wydanie nie ma SBOM, więc nie wiadomo |

`undecided` i `no_sbom` nigdy nie są liczone jako bezpieczne. Wydanie `hit` dostaje w silniku założoną ocenę „podatne”. W prawdziwym przypadku człowiek może ocenić, że produkt nie używa podatnej części, i ekran to mówi.

Potem silnik liczy każdą instalację produktów, których wydania nie da się wykluczyć, tak samo jak dla prawdziwej podatności. Luki idą do planera z docs/99.

## Granice

- Niczego nie zapisuje: nie powstaje podatność, ocena, alert, kampania ani zadanie. Mogą z niej korzystać wszystkie role.
- Najwyżej 2000 instalacji w jednej próbie; `truncated` mówi, że było ich więcej.
- Składnik bez adresu pakietu (purl) w SBOM nie jest znajdowany.
- `elapsedMs` to czas liczenia na serwerze, bez sieci i przeglądarki.
