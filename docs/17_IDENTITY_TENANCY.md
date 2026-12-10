# 17. Tożsamość, członkostwo i izolacja tenantów (PSCP-005)

[← Rejestr decyzji](16_DECISION_RECORD.md)

Jak Aftory wie, kim jest użytkownik, do której organizacji należy i co wolno mu zrobić. Wymagania: FR-001–003, docs/07 §1–2 (T-SEC-01, T-SEC-02, T-SEC-07). Kontrakt HTTP: [contracts/openapi/aftory-api.v1.yaml](../contracts/openapi/aftory-api.v1.yaml), tagi `Auth` i `Identity`.

## 1. Decyzje

| Kwestia | Decyzja | Uzasadnienie |
|---|---|---|
| Dostawca OIDC dla dev | **Keycloak 26.8.2** (Apache-2.0), profil Compose `oidc`, realm z pliku `infra/compose/keycloak/aftory-realm.json` | Wybór właściciela 2026-12-01. Pełny OIDC (PKCE, end-session), działa offline, bez kont w chmurze |
| Dostawca dla pilota | Dowolny zgodny z OIDC: Keycloak klienta, Entra ID, Google Workspace itd. Aftory nie zależy od produktu, tylko od `Authority`, `ClientId`, `ClientSecret` | Self-hosted u klienta (docs/16 §4); klient zwykle ma własnego IdP |
| Model sesji | BFF: przeglądarka ma tylko cookie `__Host-aftory` (HttpOnly, Secure, SameSite=Lax, ścieżka `/`, bez domeny). Tokeny OIDC nie trafiają do JavaScriptu i nie są zapisywane | docs/06 §1, T-SEC-07 |
| Czas sesji | 8 h bezczynności (przesuwane), 12 h bezwzględnie | Dzień pracy; po 12 h ponowne logowanie |
| Tożsamość użytkownika | Para `issuer` + `subject` z tokenu ID. E-mail i nazwa tylko do wyświetlania, nigdy jako klucz | E-mail się zmienia i może się powtarzać między IdP |
| Role | Tylko w Aftory, per tenant: `administrator`, `security-manager`, `operator`, `viewer`, addytywne. Role i grupy z IdP są ignorowane | docs/07 §1. Administrator nie ma automatycznie roli security-manager |
| Wejście do organizacji | Wyłącznie przez jednorazowe zaproszenie (domyślnie 7 dni, maks. 30). W bazie tylko SHA-256 tokenu | Brak samodzielnej rejestracji, FR-003 |
| Założenie organizacji | Komenda operatora platformy `Aftory.Api create-tenant <slug> <nazwa>`, która wypisuje zaproszenie dla pierwszego administratora. Operator nie staje się członkiem | docs/07 §1: operator platformy oddzielony od administratora tenanta |
| CSRF | Synchronizer token: losowy sekret w zaszyfrowanym bilecie sesji, odczytywany przez `GET /api/v1/auth/csrf`, wysyłany jako `X-CSRF-TOKEN` przy każdym zapisie z cookie. Nowy przy każdym logowaniu | Nie wymaga drugiego cookie ani HTTPS w dev; SameSite to druga warstwa |
| Klucze data protection | W PostgreSQL (`aftory.data_protection_keys`), więc sesje przeżywają restart API i działają przy kilku instancjach. **Zaszyfrowane** (PSCP-059) AES-256-GCM sekretem spoza bazy `DataProtection:KeyEncryptionKey` (32 bajty Base64, w `.env` instancji). Rotacja: nowy sekret w `KeyEncryptionKey`, stary w `PreviousKeyEncryptionKeys:0`, potem `Aftory.Api migrate` szyfruje wszystkie klucze nowym. Production nie startuje bez sekretu | Kopia bazy sama nie wystarcza do podrobienia sesji ani odczytu klucza API integracji. Kontener API jest tylko do odczytu |
| RLS w PostgreSQL | **Włączone** (PSCP-059, decyzja właściciela 2026-12-09) na każdej tabeli z `tenant_id`, jako druga bariera za filtrem aplikacji. Szczegóły w §2a | Działa, bo API i worker łączą się rolami `aftory_api` / `aftory_worker`, które nie są właścicielami tabel; migracje robi osobna rola właściciela |

## 2. Jak żądanie dostaje tenanta

1. Cookie sesji daje tylko identyfikator użytkownika Aftory.
2. Endpoint tenantowy (`RequireTenant(...)`) przy **każdym** żądaniu czyta aktywne członkostwa użytkownika z bazy.
3. Nagłówek `X-Aftory-Tenant` wybiera jedną z **własnych** organizacji (wymagany tylko przy kilku członkostwach). Organizacja spoza listy daje 404, tak samo jak nieistniejąca.
4. Brak wymaganej roli daje 403. Zero członkostw daje 403, kilka bez nagłówka daje 400.
5. Wybrany tenant trafia do zakresu żądania (`TenantScope`). Globalny filtr EF dodaje `tenant_id = <zakres>` do każdego zapytania o encję `ITenantOwned`. Bez zakresu filtr nie zwraca nic (fail closed), więc zapomniane sprawdzenie nie ujawnia cudzych danych. Świadome zapytania ponad tenantami (`IgnoreQueryFilters`) muszą też otworzyć sekcję ponad tenantami w bazie (§2a), inaczej RLS nie zwróci cudzych wierszy.

## 2a. Druga bariera w bazie (PSCP-059)

- **Role.** Migracje (`Aftory.Api migrate`) działają jako właściciel schematu (`ConnectionStrings:AftoryMigrations`, w Compose `POSTGRES_USER`). Po migracjach ten sam krok, idempotentnie przy każdym uruchomieniu, zakłada rolę bez logowania `aftory_app` z prawami `SELECT, INSERT, UPDATE, DELETE` na tabelach (bez `TRUNCATE`, bez DDL, bez zapisu historii migracji) oraz role logowania `aftory_api` i `aftory_worker` jako jej członków, z hasłami z `Database:ApiRolePassword` / `Database:WorkerRolePassword`. Żadna z nich nie jest superuserem, nie ma `BYPASSRLS` i nie posiada tabel. Granty wracają po każdym `migrate`, więc odtworzenie kopii na czystym serwerze (dump nie zawiera ról) naprawia `restore.sh`, uruchamiając `migrate`.
- **Polityka.** Na każdej tabeli z kolumną `tenant_id` polityka `tenant_isolation`: wiersz jest widoczny i zapisywalny tylko, gdy `tenant_id` równa się ustawieniu sesji `aftory.tenant_id`, albo w jawnej sekcji ponad tenantami (`aftory.cross_tenant = 'on'`). Bez ustawienia nie ma wierszy (fail closed); zapis wiersza innej organizacji odrzuca `WITH CHECK` (42501). Tam, gdzie `tenant_id` może być puste (zdarzenia instancji w audycie, np. logowanie), wiersze bez organizacji nie należą do nikogo i pozostają zapisywalne. Ustawienia są czytane raz na zapytanie (podzapytanie skalarne, init plan), nie raz na wiersz.
- **Przekazanie zakresu.** `TenantSessionInterceptor` przed każdym poleceniem EF ustawia `aftory.tenant_id` i `aftory.cross_tenant` zgodnie z `TenantScope`, jednym dodatkowym zapytaniem i tylko wtedy, gdy połączenie ma inne wartości. Połączenie z puli i połączenie po wycofaniu transakcji albo punktu zapisu traktowane jest jako nieznane (rollback cofa też `set_config`).
- **Sekcje ponad tenantami.** `TenantScope.CrossTenant()` albo `CreateCrossTenantScope()`, tylko w miejscach poniżej. Filtr EF zostaje włączony (dalej trzeba jawnie `IgnoreQueryFilters`). Nowe miejsce zatrzymuje test `CrossTenantInventoryTests`, dopóki nie trafi do tej listy:

| Miejsce | Po co widzi wszystkie organizacje |
|---|---|
| `IdentityService.ActiveMembershipsAsync` | Własne członkostwa zalogowanego użytkownika, zanim jest wybrany tenant |
| `IdentityService.CreateTenantAsync` | Nowa organizacja nie ma jeszcze zakresu: jej pierwsze wiersze (zaproszenie, audyt) |
| `IdentityService.AcceptInvitationAsync` | Tenant wynika z wiersza zaproszenia znalezionego po hashu tokenu |
| `SourceAuthenticator.AuthenticateAsync` | Poświadczenie integracji po hashu tokenu, zanim tenant jest znany |
| `JobRunner` (przejęcie zadania, martwe zadania) | Kolejka zadań wszystkich organizacji; samo zadanie biegnie w zakresie swojego tenanta |
| `OutboxDispatcher` (przejęcie zdarzenia) | Jak wyżej; handlery biegną w zakresie tenanta zdarzenia |
| Przeglądy w tle: kampanie, flota, retencja, harmonogram raportów, synchronizacja Dependency-Track | Tylko lista organizacji albo terminów; praca dalej po jednej organizacji w jej zakresie |
| `OperationsMonitor`, `Aftory.Api verify` | Liczby dla całej instancji i sumy SHA-256 dokumentów; żadne wiersze nie wychodzą |
| `Aftory.Api purge-tenant` (`TenantPurge`, PSCP-052) | Koniec pilota: usuwa jedną organizację. Działa połączeniem właściciela bazy z kontenera migrate (właściciel i tak omija RLS), nie przez `TenantScope`; API i worker nie mają tej ścieżki ([docs/50](50_PILOT.md) §6) |

- **Strażnicy w Production.** Readiness (`/health/ready`, sprawdzenie `database_role`) jest niezdrowe, gdy API łączy się rolą, która omija RLS (superuser, `BYPASSRLS`, właściciel tabel); poza Production to tylko ostrzeżenie. Worker w Production w takiej sytuacji nie wykonuje pracy i przestaje odświeżać sondę kontenera. API i worker nie startują w Production bez `DataProtection:KeyEncryptionKey`.

Skutek: odwołanie członkostwa albo odebranie roli działa od następnego żądania, bez czekania na wygaśnięcie sesji. Ostatniego aktywnego administratora nie da się odwołać ani zdegradować (409).

## 3. Testy

| Test | Plik |
|---|---|
| PSCP-059: RLS na każdej tabeli z `tenant_id`, role runtime bez obejścia polityk, bez zakresu zero wierszy, zapis do cudzego tenanta 42501, zakres żądania w sesji także po rollbacku, readiness odrzuca właściciela, klucze data protection zaszyfrowane (także stare, jawne, przez `migrate`) | `tests/IntegrationTests/RowLevelSecurityTests.cs`, `tests/UnitTests/CrossTenantInventoryTests.cs`; cały zestaw integracyjny działa jako `aftory_api` |
| T-SEC-01: cudzy tenant w nagłówku = 404 jak nieistniejący; cudzych członków nie da się wylistować, zmienić ani odwołać; zapytanie bez zakresu zwraca nic | `tests/IntegrationTests/TenantIsolationTests.cs` |
| RBAC wg docs/07 §1 dla każdej roli; rola z jednej organizacji nie działa w drugiej | jw. |
| Odwołanie członkostwa i odebranie roli w trakcie aktywnej sesji | jw. |
| T-SEC-07: atrybuty cookie, zapis bez tokenu CSRF i z tokenem innej sesji = 403, nowy token przy każdym logowaniu, limit 12 h, wylogowanie | `tests/IntegrationTests/SessionSecurityTests.cs` |
| Zaproszenia: jednorazowe, hash w bazie, wygasłe i nieznane nieodróżnialne, ponowne dołączenie po odwołaniu | jw. |
| `returnUrl` po logowaniu tylko lokalny (open redirect), parsowanie ról | `tests/UnitTests/IdentityRulesTests.cs` |
| T-SEC-02 (podszycie pod integrację) | Tu tylko część ludzka (OIDC). Poświadczenia źródeł: PSCP-020 |

Testy integracyjne nie uruchamiają IdP: punkt `/test/sign-in`, istniejący wyłącznie w fabryce testowej, wystawia to samo cookie co callback OIDC. Pełny przepływ z Keycloak (logowanie, przyjęcie zaproszenia, CSRF z przeglądarki, wylogowanie razem z sesją IdP) sprawdzono ręcznie w Compose; opis w PR.

## 4. Ograniczenia i dalsze kroki

- Sekret szyfrujący klucze data protection leży w `.env` obok kopii zapasowych bazy, ale nie w nich. Utrata sekretu kończy sesje i wymaga ponownego wpisania kluczy API integracji; trzeba go chronić i kopiować osobno (docs/49).
- RLS nie chroni przed kodem, który sam otworzy sekcję ponad tenantami albo ustawi `aftory.cross_tenant`; to bariera na zapomniany filtr, nie na wstrzyknięcie SQL. Przeciw wstrzyknięciu działają zapytania parametryzowane (docs/47).
- Zmiany członkostwa, zaproszenia i odmowy dostępu trafiają do append-only audytu ([docs/18 §1](18_PLATFORM_SERVICES.md)).
- Zmiana ról ma API, w UI jest lista, zaproszenia i odwołanie. Edycja ról w UI dojdzie z ekranem administracji.
- Lokalnie po HTTP cookie `Secure` działa dzięki wyjątkowi przeglądarek dla `localhost`. Safari może tego nie respektować: wtedy używaj Chrome/Firefox albo HTTPS.
