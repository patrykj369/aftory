# 50. Zamknięty pilot: bramka, środowisko, onboarding i koniec pilota (PSCP-052)

[← Instalacja self-hosted](49_SELF_HOSTED.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Plan walidacji](08_TEST_VALIDATION.md) · [Licencjonowanie](14_LICENSING.md) · [Decyzje](16_DECISION_RECORD.md)

Status: zaimplementowane w PSCP-052, do akceptacji w PR. Dokument jest procedurą dla właściciela i dla administratora pilota. Nie jest poradą prawną, a wzorów zgód i ewidencji nie sprawdzał prawnik (docs/16 §6d).

- **AC PSCP-052:** bramka techniczna G3 z dowodami (§1), smoke test (§3), demo i onboarding na danych syntetycznych (§4), zgody i procedury danych (§5), usunięcie danych po pilocie (§6), ręczna weryfikacja uprawnienia licencyjnego (§7).

## 0. Model pilota (docs/16 §4, bez zmian)

| Element | Zasada |
|---|---|
| Gdzie działa | Self-hosted (ADR-023). **Wariant A, domyślny:** instalacja u firmy pilotażowej, na jej serwerze, z jej IdP (docs/49). Właściciel Aftory nie ma dostępu do danych: operator platformy nie jest członkiem organizacji (docs/17). **Wariant B:** zamknięte środowisko demonstracyjne właściciela, wiele organizacji (po jednej na testującego), **wyłącznie dane syntetyczne**. |
| Kto | Zaproszone organizacje, bez rejestracji (`aftoryctl create-tenant`). Każda organizacja izolowana (RLS, PSCP-059). |
| Dane | Do spełnienia §5: tylko syntetyczne (zestaw demo, §4) albo laboratoryjne. Żadnych danych pracodawcy ani klientów bez zgód (R-11). |
| Bramki | G3 przed jakimkolwiek pilotem z danymi firmy (§1). G1 i G2 (wywiady, PSCP-053) właściciel wycofał 2026-12-23; nie są zaliczone (docs/16 §6d). |
| Uprawnienie | Pilot biznesowy poza PolyForm: płatna umowa albo pisemna zgoda właściciela, sprawdzane ręcznie (§7). Bez billingu i blokad w aplikacji. |

## 1. Bramka G3: poprawność i bezpieczeństwo

Warunek z docs/08 §5: zero fałszywych `fixed`/`verified` w uzgodnionym zestawie, wszystkie krytyczne testy i bramka bezpieczeństwa zaliczone. Uzgodniony zestaw to laboratorium (lab/EXPECTED.md: trzy buildy, cztery instalacje, pięć węzłów, podmiana pliku bez restartu, restart, rollback, wyjątek, zamknięcie) plus zestaw demo z §4. G3 sprawdza się przed każdym wydaniem dla pilota, na tym samym commicie, z którego powstaje paczka.

| Dowód | Polecenie | Warunek | Dokument |
|---|---|---|---|
| Bramka jakości (19 kroków: build, format, testy jednostkowe, integracyjne, web, kontrakty, SCA, sekrety, licencje, SBOM) | `scripts/check.sh` | 19/19 | DEVELOPMENT.md |
| Pełny workflow na labie, bez fałszywych fixed | `lab/lab.sh build && lab/lab.sh e2e` | wszystkie kroki zgodne z EXPECTED.md | docs/46 |
| Bezpieczeństwo: macierz tras, izolacja tenantów na wszystkich trasach, złośliwe wejścia, sekrety w logach, RLS i role bazy | w `scripts/check.sh` (RouteSecurity, CrossTenantSweep, MaliciousInput, RowLevelSecurity) | zaliczone | docs/47, docs/17 |
| Instalacja, kopia, aktualizacja, awaria | `scripts/host-test.sh` | T-HOST-01 wszystkie | docs/49 §8 |
| Skala pilota i czasy odczytu | `AFTORY_SCALE=... scripts/scale.sh` | NFR-03, p95 widoków ≤ 2 s | docs/48 §6 |
| Zestaw demo i usunięcie danych pilota | w `scripts/check.sh` (PilotTests) | zaliczone | §4, §6 |

Wynik zapisuje się w tabeli poniżej (data, commit, wynik). Niezaliczony punkt zatrzymuje pilota z danymi firmy; pilot na danych syntetycznych (wariant B) może trwać.

### Przebiegi

| Data | Commit | Bramka | Lab E2E | T-HOST-01 | Skala | Wynik |
|---|---|---|---|---|---|---|
| 2026-12-10 | 37b56c9 (PSCP-052 na PSCP-065 i 059) | 19/19: 338 jednostkowych, 295 integracyjnych, 118 web | 29/29 zgodnych (nagrane odpowiedzi Dependency-Track) | 24/24 | p95 widoków floty 0,3–0,9 s (PSCP-065, docs/48 §6) | G3 technicznie spełnione; pilot z danymi firmy dopiero po §5 i §7 |

## 2. Środowisko pilota

Instalacja jak w docs/49 (paczka, `aftoryctl install`, TLS, IdP). Dla pilota dodatkowo:

1. Osobna instalacja na pilota (wariant A) albo osobna organizacja na testującego (wariant B). Nigdy wspólna organizacja dla dwóch firm.
2. IdP firmy pilotażowej przez standardowy OIDC; konta tylko dla osób z listy uzgodnionej w §5. Zaproszenia są jednorazowe i wygasają.
3. Kopie codziennie (`aftoryctl backup` w cron, docs/48 §3), szyfrowane kluczem GPG, jeśli kopie opuszczają serwer. Klucz ochrony danych z `.env` przechowywać osobno od kopii (docs/49).
4. `aftoryctl smoke` (§3) po instalacji, po każdej aktualizacji i na początku każdej sesji pilota.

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

Ręcznie, przy pierwszej instalacji: logowanie przez IdP firmy, przyjęcie zaproszenia, wylogowanie; konto bez członkostwa widzi tylko ekran braku dostępu. Tego automat nie sprawdza (wymaga prawdziwego IdP).

## 4. Demo i onboarding (WF-01) na danych syntetycznych

Zestaw demo (`demo/` w paczce, `deploy/demo/` w repo) to aplikacja z laboratorium: trzy buildy „Lab App” (b101 i b103 z podatnym Newtonsoft.Json 12.0.3, b102 poprawiony), czterech klientów i pięć węzłów. Wszystkie dane są syntetyczne i tak oznaczone („Demo customer”, „Lab App (demo)”). Ten sam przebieg służy jako demo dla zainteresowanych i jako próba onboardingu dla administratora pilota, zanim wprowadzi własne dane.

| Krok | Kto | Gdzie |
|---|---|---|
| 1. `aftoryctl create-tenant demo-<imię> "Demo <imię>"`, zaproszenie wysłane administratorowi | właściciel / operator | serwer |
| 2. Przyjęcie zaproszenia, zaproszenie Security Managera | administrator | Organizacja → Członkowie |
| 3. Produkt o identyfikatorze `lab-app` | administrator | Produkty |
| 4. `aftoryctl demo prepare ./demo-out`, import trzech plików CSV z podglądem błędów | administrator | serwer, potem Instalacje → Import |
| 5. Dwa źródła: „Demo pipeline” (rodzaj pipeline) i „Demo collector” (collector, runtime), zakres: instalacje A, B, C; D celowo bez źródła. Tokeny skopiować | administrator | Integracje |
| 6. `aftoryctl demo send` (pyta o oba tokeny, nie zapisuje ich): wydania z manifestami i SBOM, wdrożenia, obserwacje runtime a1, b1, b2, c1 | administrator | serwer |
| 7. Import ustaleń `demo/findings/lab-app-b101.json` i `lab-app-b103.json` | administrator | Produkty → produkt → wydanie, panel ustaleń |
| 8. Ocena GHSA-5crp-9r3c-p9vr: b101 i b103 affected, b102 fixed, zatwierdzenie | Security Manager | to samo wydanie, panel ocen |
| 9. Wynik: A fixed, B affected (b2 na b101, instalacja częściowo zaktualizowana), C affected (b103 mimo etykiety 1.4.1), D unknown (brak źródła, nigdy „not affected”) | wszyscy | Instalacje → instalacja (ekspozycja), Flota |
| 10. Kampania dla GHSA-5crp-9r3c-p9vr, plan luk, raport | Security Manager, operator | Kampanie |

Wynik kroku 9 sprawdza test `PilotTests` na każdym przebiegu bramki, uruchamiając `demo.sh` jako osobny proces. Ponowne `demo send` jest bezpieczne (wydania i SBOM rozpoznane jako znane, nowe obserwacje tych samych procesów). Obserwacje runtime są ważne 24 h (polityka dowodów): później stan wraca do `stale`, co też warto pokazać.

Po próbie administrator wprowadza własne dane w nowej organizacji, nie w demo. Organizację demo usuwa `aftoryctl purge-tenant` (§6).

## 5. Zgody i procedury danych

Przed pierwszym pilotem z danymi firmy (nie syntetycznymi) właściciel zbiera i przechowuje **poza repozytorium** (dokumenty z podpisami i danymi osobowymi nie trafiają do gita, plików projektu ani zrzutów ekranu):

1. **Zgoda na udział i zakres:** firma, osoba kontaktowa, okres, wariant (A/B), produkty objęte pilotem (jeden produkt czy zestaw: ustalić z firmą, docs/16 §5).
2. **Jakie dane wchodzą:** metadane wydań i manifesty (nazwy i skróty zestawów), SBOM, wyniki skanerów, identyfikatory klientów, instalacji i węzłów (zalecane pseudonimy zamiast nazw klientów i hostów), zdarzenia pipeline i runtime, konta użytkowników z IdP (nazwa, e-mail). Aftory nie zbiera kodu źródłowego, danych aplikacji klienta ani poświadczeń; Collector SDK wysyła wyłącznie listę zestawów procesu (docs/41).
3. **Gdzie i jak długo:** wariant A: na serwerze firmy, retencja wg docs/48 §4, kopie wg polityki firmy. Wariant B: dane syntetyczne, usuwane po demo.
4. **Kto ma dostęp:** tylko członkowie organizacji z listy. W wariancie A właściciel Aftory nie ma kont; wsparcie przez opis i logi bez danych (docs/48 §1: logi nie zawierają danych tenantów ani sekretów).
5. **Pomiar pilota (G4):** jakie metryki firma udostępnia (czas weryfikacji, liczba kontaktów, pokrycie), w jakiej formie (zagregowane liczby), bez danych klientów firmy.
6. **Zobowiązania wobec pracodawcy (R-11):** potwierdzenie, że pilot nie używa infrastruktury, danych ani czasu pracodawcy właściciela.
7. **Koniec pilota:** eksport dla firmy (eksporty CSV i raporty, docs/47 §7), usunięcie (§6), los kopii.

## 6. Koniec pilota: eksport i usunięcie danych

1. Administrator pobiera, co chce zachować: eksport ekspozycji CSV, oryginały SBOM i ustaleń, raporty kampanii i floty.
2. Odwołaj linki klientów (docs/84) i poczekaj, aż portal potwierdzi: po usunięciu organizacji Aftory nie ma już czym ich odwołać. Zaszyfrowane migawki, które zostałyby na portalu, znikną dopiero z datą wygaśnięcia linku. Potem `aftoryctl purge-tenant <slug>`: pyta o ponowne wpisanie slugu, robi kopię, potem w kontenerze migrate (rola właściciela bazy) usuwa organizację i **wszystkie** jej wiersze w jednej transakcji, także historię dowodów i audyt, a w kontenerze API jej dokumenty z dysku. Użytkownicy bez innego członkostwa są usuwani. Zostaje jeden wiersz audytu platformy (`tenant.purged`, bez tenanta) z liczbami, bez danych.
3. Kopie sprzed usunięcia nadal zawierają dane organizacji. Usunąć je albo pozwolić im wygasnąć zgodnie z uzgodnieniem z §5.7; kopia zrobiona przez `purge-tenant` jest jedyną drogą odwrotu i podlega tej samej zasadzie.

Usunięcie to jedyna, obok kompakcji retencji (docs/48 §4), ścieżka kasowania historii. Działa tylko z rolą właściciela bazy (role runtime nie mogą go wykonać, strażnicy historii po transakcji działają dalej) i wymaga roli, która może ustawić `session_replication_role` (właściciel z deploy/compose.yaml może). Nie służy do usuwania pojedynczych niewygodnych zapisów: usuwa całą organizację albo nic.

## 7. Ręczna weryfikacja uprawnienia licencyjnego

Przed pilotem biznesowym (docs/14, docs/08 §5) właściciel zapisuje w ewidencji poza repozytorium:

| Pole | Treść |
|---|---|
| Firma i osoba | kto używa |
| Podstawa | (a) PolyForm wystarcza: użytek niekomercyjny lub Noncommercial Organization, z uzasadnieniem; (b) płatna umowa pilotażowa (numer, data); (c) pisemna zgoda właściciela praw na bezpłatny pilot (data, zakres, okres). Projekt Community nie jest jeszcze podstawą (docs/14) |
| Zakres i okres | instalacje, produkty, do kiedy |
| Kto i kiedy sprawdził | właściciel, data |

Bez wpisu (b) albo (c) pilot biznesowy nie startuje. Bezpłatna zgoda (c) nie jest dowodem G5. Aplikacja tego nie egzekwuje (bez billingu i blokad, AGENTS.md).

## 8. Ograniczenia

- Logowanie przez prawdziwy IdP i pomiar na Windows/IIS sprawdza się ręcznie u firmy pilotażowej (docs/49 §9, docs/39).
- Wzory z §5 i §7 to lista kontrolna, nie umowa; projekt umowy pilotażowej jest w [docs/79](79_COMMERCIAL_TERMS.md) i wymaga akceptacji właściciela.
- G1 i G2 są wycofane (docs/16 §6d), G4 i G5 nie są częścią tego zadania.
