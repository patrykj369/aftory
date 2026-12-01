# Rejestr ukończonych zadań MVP

Nie przenosić tutaj prac tylko dlatego, że istnieje PoC.

| ID | Zadanie | Data | PR / commit | Dowód testów i akceptacja |
|---|---|---|---|---|
| PSCP-003 | Scaffold .NET/React/DB, Compose, repo i lokalne skrypty kontroli | 2026-12-01 | PR #6, merge d70ed73 (commity 885fa1e, fe3ee1d) | `scripts/check.sh` 16/16 PASS na fe3ee1d (9 testów jednostkowych, 8 integracyjnych na PostgreSQL, 6 testów web, SCA NuGet/npm bez podatności, SBOM, 61 licencji permisywnych, gitleaks bez wycieków, brak workflow); smoke Compose (migrate 0, api healthy, worker połączony, UI przez nginx). Ograniczenie: uruchomione w kontenerze Linux, `check.ps1` nie był odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |

## Kontekst prac R&D poprzedzających MVP

- Etapy I–IV: eksploracja rynku, selekcja koncepcji, analiza konkurencji i hipotezy walidacyjne. Brak wywiadów i płatnych pilotaży.
- Etap V: PoC HTML na danych syntetycznych, z regułami dowodów i planerem. Kod zawiera 21 testów logiki. Nie jest implementacją zadań MVP.
- Dokumentacja v0.1: przygotowana do zatwierdzenia. Nie jest dowodem realizacji PSCP-001, dopóki właściciel nie zaakceptuje decyzji.

- Dokumentacja v0.2: uwzględniono decyzje właściciela o odroczeniu CI/CD projektu i modelu licencjonowania. To aktualizacja dokumentacji, nie wykonanie zadań implementacyjnych ani ostateczne zatwierdzenie tekstu prawnego.

- Dokumentacja v0.3: nazwa Aftory, projekt systemu wizualnego, maskotka i prototyp strony PL/EN. Nie oznacza wykonania żadnego zadania implementacyjnego.

- Dokumentacja v0.4: zaakceptowana sylwetka Afi Peak, zachowany znak i paleta, specyfikacja systemu maskotki, warianty SVG i zaktualizowany prototyp. PSCP-070 i PSCP-074 pozostają otwarte do implementacji i pełnej akceptacji.

- Dokumentacja v0.5: wybór PolyForm Noncommercial 1.0.0 (ADR-018), zastąpienie wcześniejszego projektu licencji, dostosowanie zasad dystrybucji i treści PL/EN. Bez ukończenia zadań implementacyjnych.

- Dokumentacja v0.6: całkowita korekta kierunku strony marketingowej; nowy prototyp HTML product-first (później odrzucony przez właściciela ze względu na nadmierne podobieństwo do OpenBot); doprecyzowany anti-slop policy w docs/10-13 i README. Bez ukończenia zadań implementacyjnych.

- Dokumentacja v0.7: audyt zasad designu, ADR-020, wycofanie prototypu strony jako wzorca, niezależna koncepcja oparta na potrzebach Aftory, przywrócenie kanonicznych tokenów i zasad UI v0.5, aktualizacja kryteriów PSCP-070–072. Nie tworzono nowego prototypu strony ani nie ukończono żadnego zadania implementacyjnego.
