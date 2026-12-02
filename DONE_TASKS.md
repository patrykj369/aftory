# Rejestr ukończonych zadań MVP

Nie przenosić tutaj prac tylko dlatego, że istnieje PoC.

| ID | Zadanie | Data | PR / commit | Dowód testów i akceptacja |
|---|---|---|---|---|
| PSCP-003 | Scaffold .NET/React/DB, Compose, repo i lokalne skrypty kontroli | 2026-12-01 | PR #6, merge d70ed73 (commity 885fa1e, fe3ee1d) | `scripts/check.sh` 16/16 PASS na fe3ee1d (9 testów jednostkowych, 8 integracyjnych na PostgreSQL, 6 testów web, SCA NuGet/npm bez podatności, SBOM, 61 licencji permisywnych, gitleaks bez wycieków, brak workflow); smoke Compose (migrate 0, api healthy, worker połączony, UI przez nginx). Ograniczenie: uruchomione w kontenerze Linux, `check.ps1` nie był odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-002 | Spike: aplikacja .NET, 3 buildy, realny SBOM/SCA, 3–5 instalacji | 2026-12-01 | PR #7, merge 9056dab | `lab/lab.sh all` i `lab.ps1 all` z identycznym wynikiem, zgodnym z `lab/EXPECTED.md` (5 węzłów, podmiana bez restartu → review, po restarcie → unknown); `scripts/check.sh` 16/16 PASS; gitleaks `lab/` bez wycieków. Wniosek: tożsamość zestawu .NET = MVID. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-004 | Kontrakty OpenAPI, JSON Schema, CSV i model migracji | 2026-12-01 | PR #8, merge 973cf14 | `contracts/npm test` 12/12 (Ajv strict, fixtures z labu, odrzucenie każdego niepoprawnego przykładu, CSV, OpenAPI 3.1, pokrycie tras docs/06 §3); `scripts/check.ps1` (PowerShell 7.7) 19/19 PASS. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-005 | Tożsamość, OIDC, członkostwo, RBAC, tenant isolation | 2026-12-01 | PR #9, merge 172b102 | `scripts/check.sh` 19/19 PASS (24 jednostkowe, 34 integracyjne na PostgreSQL, 17 web, 12 kontraktowych); T-SEC-01/02/07 w testach integracyjnych; ręczny E2E z Keycloak w Compose (Playwright). Decyzje: docs/17. Ograniczenie: `check.ps1` nie odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-006 | Audyt, storage, outbox, worker i idempotencja | 2026-12-01 | PR #10, merge 5d3d28c | `scripts/check.sh` 19/19 PASS (26 jednostkowych, 64 integracyjne, 18 web, 12 kontraktowych): przejęcie zadania po padniętym workerze, równoległe workery bez podwójnego wykonania, dead-letter i ręczny retry, kwarantanna outbox, audyt odporny na UPDATE/DELETE/TRUNCATE. Decyzje: docs/18. Ograniczenie: `check.ps1` nie odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-010 | Product Registry, wydania i manifesty | 2026-12-01 | PR #11, merge 5626f55 | `scripts/check.sh` 19/19 PASS (45 jednostkowych, 83 integracyjne, 27 web, 12 kontraktowych): T-REG-01 na manifestach z labu, idempotencja, 6 równoległych rejestracji → jedno wydanie, archiwizacja, RBAC, izolacja tenantów, niezmienność wydań w bazie. Decyzje: docs/19. Ograniczenie: `check.ps1` nie odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-011 | Import CycloneDX, rewizje i raw storage | 2026-12-01 | PR #12, merge c99c75f | `scripts/check.sh` 19/19 PASS (59 jednostkowych, 97 integracyjnych, 30 web, 13 kontraktowych): T-REG-02, walidacja offline oficjalnym schematem CycloneDX 1.6/1.7, idempotencja, rewizje, niezmienność. Decyzje: docs/20. Ograniczenie: `check.ps1` nie odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-012 | Klienci, instalacje, węzły i topologia | 2026-12-01 | PR #13, merge d64be65 | `scripts/check.sh` 19/19 PASS (67 jednostkowych, 125 integracyjnych, 35 web, 13 kontraktowych): FR-020–022/024, wycofanie bez dowodu zostaje w zakresie, stan topologii liczony przy odczycie, brak usuwania (triggery), izolacja tenantów. Decyzje: docs/21. Ograniczenie: `check.ps1` nie odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |
| PSCP-013 | Import CSV klientów, instalacji i węzłów | 2026-12-01 | PR #14, merge 361ccf5 | `scripts/check.sh` 19/19 PASS (85 jednostkowych, 133 integracyjne, 39 web, 13 kontraktowych): T-REG-03 (4 błędy → poprawka → 65 nowych, ponowny import 0 zmian), podgląd bez zapisu, commit wszystko-albo-nic w zadaniu z blokadą per tenant, wycofanie z CSV zostaje w zakresie, ochrona przed CSV injection. Decyzje: docs/22. Ograniczenie: `check.ps1` nie odpalony na Windows. Akceptacja i merge: właściciel, 2026-12-01 |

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
