# 50. Bramka wydania, zestaw demo i usunięcie organizacji (PSCP-052)

[← Instalacja self-hosted](49_SELF_HOSTED.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Plan walidacji](08_TEST_VALIDATION.md) · [Licencjonowanie](14_LICENSING.md) · [Decyzje](16_DECISION_RECORD.md)

Status: PSCP-052, scalone 2026-12-10 (PR #47). 2026-12-23 właściciel zrezygnował z pilotaży u firm (docs/16 §6d): dokument nie jest już procedurą pilota. Zostało to, czego potrzebuje każde wydanie i każda instalacja.

- **Bramka G3** z dowodami przed wydaniem (§1), smoke test po instalacji (§3), demo i pierwsze kroki na danych syntetycznych (§4), usunięcie organizacji (§5).

## 1. Bramka G3: poprawność i bezpieczeństwo

Warunek z docs/08 §5: zero fałszywych `fixed`/`verified` w uzgodnionym zestawie, wszystkie krytyczne testy i bramka bezpieczeństwa zaliczone. Uzgodniony zestaw to laboratorium (lab/EXPECTED.md: trzy buildy, cztery instalacje, pięć węzłów, podmiana pliku bez restartu, restart, rollback, wyjątek, zamknięcie) plus zestaw demo z §4. G3 sprawdza się przed każdym publicznym wydaniem, na tym samym commicie, z którego powstaje paczka.

| Dowód | Polecenie | Warunek | Dokument |
|---|---|---|---|
| Bramka jakości (build, format, testy jednostkowe, integracyjne, web, kontrakty, SCA, sekrety, licencje, SBOM) | `scripts/check.sh` | wszystkie kroki | DEVELOPMENT.md |
| Pełny workflow na labie, bez fałszywych fixed | `lab/lab.sh build && lab/lab.sh e2e` | wszystkie kroki zgodne z EXPECTED.md | docs/46 |
| Bezpieczeństwo: macierz tras, izolacja tenantów na wszystkich trasach, złośliwe wejścia, sekrety w logach, RLS i role bazy | w `scripts/check.sh` (RouteSecurity, CrossTenantSweep, MaliciousInput, RowLevelSecurity) | zaliczone | docs/47, docs/17 |
| Podatności w obrazach paczki i ich SBOM | `scripts/image-scan.sh`, uruchamia go `scripts/release.sh` | brak High i Critical, dla których jest poprawka; reszta przeczytana | docs/92 §5 |
| Instalacja, kopia, aktualizacja, awaria | `scripts/host-test.sh` | T-HOST-01 wszystkie | docs/49 §8 |
| Pierwszy dzień klienta z prawdziwym logowaniem | `scripts/first-day/run.sh` | T-HOST-02 wszystkie | docs/49 §8a |
| Skala i czasy odczytu | `AFTORY_SCALE=... scripts/scale.sh` | NFR-03, p95 widoków ≤ 2 s | docs/48 §6 |
| Zestaw demo i usunięcie organizacji | w `scripts/check.sh` (PilotTests) | zaliczone | §4, §5 |

Workflow `release.yml` ([docs/49 §7](49_SELF_HOSTED.md)) wykonuje na commicie wydania wszystko z tabeli poza skalą (`scripts/scale.sh`), którą trzeba uruchomić osobno, i przeczytaniem podatności bez poprawki.

Wynik zapisuje się w tabeli poniżej (data, commit, wynik). Niezaliczony punkt zatrzymuje wydanie. Dla pierwszego publicznego wydania całość trzeba przejść od nowa: przebiegi poniżej dotyczą commitów sprzed wydania.

### Przebiegi

| Data | Commit | Bramka | Lab E2E | T-HOST-01 | Skala | Wynik |
|---|---|---|---|---|---|---|
| 2026-12-10 | 37b56c9 (PSCP-052 na PSCP-065 i 059) | 19/19: 338 jednostkowych, 295 integracyjnych, 118 web | 29/29 zgodnych (nagrane odpowiedzi Dependency-Track) | 24/24 | p95 widoków floty 0,3–0,9 s (PSCP-065, docs/48 §6) | G3 technicznie spełnione |
| 2026-12-24 | 2de2175 (PSCP-104) | 28/28: 1083 jednostkowych, 466 integracyjnych, 343 web, 27 kontraktowych, zestaw zgodności SDK | 29/29 zgodnych (nagrane odpowiedzi Dependency-Track) | 27/27 | 500 instalacji i 1500 węzłów: p95 widoków floty 0,7–1,1 s pod obciążeniem (docs/48 §6) | G3 technicznie spełnione |

## 2. Po instalacji

Instalacja jak w docs/49 (paczka, `aftoryctl install`, TLS, IdP). Potem:

1. Osobna organizacja dla każdej firmy, nigdy wspólna dla dwóch.
2. Logowanie przez IdP firmy (standardowy OIDC). Zaproszenia są jednorazowe i wygasają.
3. Kopie codziennie (`aftoryctl backup` w cron, docs/48 §3), szyfrowane kluczem GPG, jeśli kopie opuszczają serwer. Klucz ochrony danych z `.env` przechowywać osobno od kopii (docs/49).
4. `aftoryctl smoke` (§3) po instalacji i po każdej aktualizacji.

## 3. Smoke test

`aftoryctl smoke` sprawdza z serwera (kod wyjścia = liczba niezaliczonych punktów):

| Punkt | Co znaczy |
|---|---|
| api, worker, web zdrowe | kontenery działają i przechodzą własne health checki |
| gotowość przez kontener web | nginx → API → baza; obejmuje kontrolę roli bazy (nie superuser, bez BYPASSRLS, PSCP-059) |
| API odmawia bez logowania (401) | uwierzytelnianie włączone |
| HSTS i certyfikat ważny jeszcze 14 dni | tylko w trybie https |
| verify spójny | schemat na ostatniej migracji, strażnicy historii na miejscu, dokumenty zgodne z SHA-256 |
| alarmy operacyjne ok | kolejki, worker, raporty (docs/48 §2) |
| kopia młodsza niż 26 h | kopie naprawdę się wykonują |

Ręcznie, przy pierwszej instalacji: logowanie przez IdP firmy, przyjęcie zaproszenia, wylogowanie; konto bez członkostwa widzi tylko ekran braku dostępu. `scripts/first-day/run.sh` sprawdza to na Keycloaku (docs/49 §8a), a na IdP firmy trzeba przejść ręcznie.

## 4. Demo i onboarding (WF-01) na danych syntetycznych

Zestaw demo (`demo/` w paczce, `deploy/demo/` w repo) to aplikacja z laboratorium: trzy buildy „Lab App” (b101 i b103 z podatnym Newtonsoft.Json 12.0.3, b102 poprawiony), czterech klientów i pięć węzłów. Wszystkie dane są syntetyczne i tak oznaczone („Demo customer”, „Lab App (demo)”). Ten sam przebieg służy jako demo dla zainteresowanych i jako próba dla administratora, zanim wprowadzi własne dane.

| Krok | Kto | Gdzie |
|---|---|---|
| 1. `aftoryctl create-tenant demo-<imię> "Demo <imię>" <imię> <nazwisko> <e-mail>`, zaproszenie wysłane administratorowi | właściciel / operator | serwer |
| 2. Przyjęcie zaproszenia, rola Security Manager dla siebie („Zmień dostęp”) albo zaproszenie innej osoby | administrator | Ustawienia → Członkowie |
| 3. Produkt o identyfikatorze `lab-app` | administrator | Produkty |
| 4. `aftoryctl demo prepare ./demo-out`, import trzech plików CSV z podglądem błędów | administrator | serwer, potem Instalacje → Import |
| 5. Dwa źródła: „Demo pipeline” (rodzaj pipeline) i „Demo collector” (collector, runtime), zakres: instalacje A, B, C; D celowo bez źródła. Tokeny skopiować | administrator | Integracje |
| 6. `aftoryctl demo send` (pyta o oba tokeny, nie zapisuje ich): wydania z manifestami i SBOM, wdrożenia, obserwacje runtime a1, b1, b2, c1 | administrator | serwer |
| 7. Import ustaleń `demo/findings/lab-app-b101.json` i `lab-app-b103.json` | administrator | Produkty → produkt → wydanie, panel ustaleń |
| 8. Ocena GHSA-5crp-9r3c-p9vr: b101 i b103 affected, b102 fixed, zatwierdzenie | Security Manager | to samo wydanie, panel ocen |
| 9. Wynik: A fixed, B affected (b2 na b101, instalacja częściowo zaktualizowana), C affected (b103 mimo etykiety 1.4.1), D unknown (brak źródła, nigdy „not affected”) | wszyscy | Instalacje → instalacja (ekspozycja), Flota |
| 10. Kampania dla GHSA-5crp-9r3c-p9vr, plan luk, raport | Security Manager, operator | Kampanie |

Wynik kroku 9 sprawdza test `PilotTests` na każdym przebiegu bramki, uruchamiając `demo.sh` jako osobny proces. Ponowne `demo send` jest bezpieczne (wydania i SBOM rozpoznane jako znane, nowe obserwacje tych samych procesów). Obserwacje runtime są ważne 24 h (polityka dowodów): później stan wraca do `stale`, co też warto pokazać.

Po próbie administrator wprowadza własne dane w nowej organizacji, nie w demo. Organizację demo usuwa `aftoryctl purge-tenant` (§5).

## 5. Eksport i usunięcie organizacji

1. Administrator pobiera, co chce zachować: eksport ekspozycji CSV, oryginały SBOM i ustaleń, raporty kampanii i floty.
2. Odwołaj linki klientów (docs/84) i poczekaj, aż portal potwierdzi: po usunięciu organizacji Aftory nie ma już czym ich odwołać. Zaszyfrowane migawki, które zostałyby na portalu, znikną dopiero z datą wygaśnięcia linku. Potem `aftoryctl purge-tenant <slug>`: pyta o ponowne wpisanie slugu, robi kopię, potem w kontenerze migrate (rola właściciela bazy) usuwa organizację i **wszystkie** jej wiersze w jednej transakcji, także historię dowodów i audyt, a w kontenerze API jej dokumenty z dysku. Użytkownicy bez innego członkostwa są usuwani. Zostaje jeden wiersz audytu platformy (`tenant.purged`, bez tenanta) z liczbami, bez danych.
3. Kopie sprzed usunięcia nadal zawierają dane organizacji. Usunąć je albo pozwolić im wygasnąć zgodnie z polityką firmy; kopia zrobiona przez `purge-tenant` jest jedyną drogą odwrotu i podlega tej samej zasadzie.

Usunięcie to jedyna, obok kompakcji retencji (docs/48 §4), ścieżka kasowania historii. Działa tylko z rolą właściciela bazy (role runtime nie mogą go wykonać, strażnicy historii po transakcji działają dalej) i wymaga roli, która może ustawić `session_replication_role` (właściciel z deploy/compose.yaml może). Nie służy do usuwania pojedynczych niewygodnych zapisów: usuwa całą organizację albo nic.

## 6. Uprawnienie licencyjne

Zanim firma użyje Aftory poza zakresem PolyForm, potrzebuje potwierdzonej licencji Community (do 10 aktywnych instalacji) albo płatnej umowy (docs/14, [docs/79](79_COMMERCIAL_TERMS.md)). Właściciel sprawdza to ręcznie i zapisuje poza repozytorium. Aplikacja zna tylko klucz licencji z łagodną blokadą dodawania instalacji ([docs/91](91_LICENSE_KEY.md)).

## 7. Ograniczenia

- Logowanie sprawdzono na Keycloaku, nie na Entra ID ani Okcie. Pomiaru na Windows/IIS automat nie sprawdza (docs/49 §9, docs/39).
- Aftory nie działało jeszcze na danych prawdziwej firmy.
