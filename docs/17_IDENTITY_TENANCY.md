# 17. Tożsamość, członkostwo i izolacja tenantów (PSCP-005)

[← Rejestr decyzji](16_DECISION_RECORD.md)

Jak Aftory wie, kim jest użytkownik, do której organizacji należy i co wolno mu zrobić. Wymagania: FR-001–003, docs/07 §1–2 (T-SEC-01, T-SEC-02, T-SEC-07). Kontrakt HTTP: [contracts/openapi/aftory-api.v1.yaml](../contracts/openapi/aftory-api.v1.yaml), tagi `Auth` i `Identity`.

## 1. Decyzje

| Kwestia | Decyzja | Uzasadnienie |
|---|---|---|
| Dostawca OIDC dla dev | **Keycloak 26.8.2** (Apache-2.0), profil Compose `oidc`, realm z pliku `infra/compose/keycloak/aftory-realm.json` | Wybór właściciela 2026-12-01. Pełny OIDC (PKCE, end-session), działa offline, bez kont w chmurze |
| Dostawca u klienta | Dowolny zgodny z OIDC: Keycloak klienta, Entra ID, Google Workspace itd. Aftory nie zależy od produktu, tylko od `Authority`, `ClientId`, `ClientSecret` | Self-hosted u klienta (docs/16 §4); klient zwykle ma własnego IdP |
| Konta w Aftory | Osoba z hasłem w bazie Aftory, gdy firma nie ma dostawcy (PSCP-155). Issuer `aftory:local`, ta sama sesja, role i zaproszenia co przy OIDC | Decyzja właściciela 2026-12-26, ADR-039, [docs/105](105_LOCAL_ACCOUNTS.md) |
| Domena Windows | Hasło sprawdza kontroler domeny przez LDAPS (PSCP-156). Issuer `aftory:domain`, subject to `objectGUID`; grupy domenowe działają w mapowaniu z §2b | Decyzja właściciela 2026-12-26, ADR-040, [docs/105](105_LOCAL_ACCOUNTS.md) §6 |
| Model sesji | BFF: przeglądarka ma tylko cookie `__Host-aftory` (HttpOnly, Secure, SameSite=Lax, ścieżka `/`, bez domeny). Tokeny OIDC nie trafiają do JavaScriptu i nie są zapisywane | docs/06 §1, T-SEC-07 |
| Czas sesji | 8 h bezczynności (przesuwane), 12 h bezwzględnie | Dzień pracy; po 12 h ponowne logowanie |
| Tożsamość użytkownika | Para `issuer` + `subject` z tokenu ID. E-mail i nazwa tylko do wyświetlania, nigdy jako klucz | E-mail się zmienia i może się powtarzać między IdP |
| Role | Tylko w Aftory, per tenant: `administrator`, `security-manager`, `operator`, `viewer`, addytywne. Role z IdP są ignorowane; grupy z IdP liczą się tylko przez mapowanie skonfigurowane w organizacji (§2b, PSCP-080) | docs/07 §1. Administrator nie ma automatycznie roli security-manager |
| Wejście do organizacji | Jednorazowe zaproszenie (domyślnie 7 dni, maks. 30; w bazie tylko SHA-256 tokenu) albo, jeśli administrator je włączy, mapowanie grup z IdP (§2b). Zaproszenie nazywa osobę: imię, nazwisko, e-mail i login podaje administrator (PSCP-159, [docs/105](105_LOCAL_ACCOUNTS.md) §2). Bez zaproszenia i bez pasującej reguły nie ma dostępu | Brak samodzielnej rejestracji, FR-003 |
| Założenie organizacji | Komenda operatora platformy `Aftory.Api create-tenant <slug> <nazwa> [<imię> <nazwisko> <e-mail> [<login>]]`, która wypisuje zaproszenie dla pierwszego administratora. Operator nie staje się członkiem | docs/07 §1: operator platformy oddzielony od administratora tenanta |
| CSRF | Synchronizer token: losowy sekret w zaszyfrowanym bilecie sesji, odczytywany przez `GET /api/v1/auth/csrf`, wysyłany jako `X-CSRF-TOKEN` przy każdym zapisie z cookie. Nowy przy każdym logowaniu | Nie wymaga drugiego cookie ani HTTPS w dev; SameSite to druga warstwa |
| Klucze data protection | W PostgreSQL (`aftory.data_protection_keys`), więc sesje przeżywają restart API i działają przy kilku instancjach. **Zaszyfrowane** (PSCP-059) AES-256-GCM sekretem spoza bazy `DataProtection:KeyEncryptionKey` (32 bajty Base64, w `.env` instancji). Rotacja: nowy sekret w `KeyEncryptionKey`, stary w `PreviousKeyEncryptionKeys:0`, potem `Aftory.Api migrate` szyfruje wszystkie klucze nowym. Production nie startuje bez sekretu | Kopia bazy sama nie wystarcza do podrobienia sesji ani odczytu klucza API integracji. Kontener API jest tylko do odczytu |
| RLS w PostgreSQL | **Włączone** (PSCP-059, decyzja właściciela 2026-12-09) na każdej tabeli z `tenant_id`, jako druga bariera za filtrem aplikacji. Szczegóły w §2a | Działa, bo API i worker łączą się rolami `aftory_api` / `aftory_worker`, które nie są właścicielami tabel; migracje robi osobna rola właściciela |

## 2. Jak żądanie dostaje tenanta

1. Cookie sesji daje tylko identyfikator użytkownika Aftory.
2. Endpoint tenantowy (`RequireTenant(...)`) przy **każdym** żądaniu czyta aktywne członkostwa użytkownika z bazy.
3. Nagłówek `X-Aftory-Tenant` wybiera jedną z **własnych** organizacji (wymagany tylko przy kilku członkostwach). Organizacja spoza listy daje 404, tak samo jak nieistniejąca.
4. Brak wymaganej roli daje 403. Zero członkostw daje 403, kilka bez nagłówka daje 400.
5. Wybrany tenant trafia do zakresu żądania (`TenantScope`). Globalny filtr EF dodaje `tenant_id = <zakres>` do każdego zapytania o encję `ITenantOwned`. Bez zakresu filtr nie zwraca nic (fail closed), więc zapomniane sprawdzenie nie ujawnia cudzych danych. Świadome zapytania ponad tenantami (`IgnoreQueryFilters`) muszą też otworzyć sekcję ponad tenantami w bazie (§2a), inaczej RLS nie zwróci cudzych wierszy.
6. Członek może mieć ograniczenie do wybranych produktów (PSCP-149, [docs/104](104_PRODUCT_PERMISSIONS.md)). Zakres jest czytany razem z członkostwem i działa w tym samym filtrze i w RLS. Ścieżki o całej organizacji dają takiej osobie 403.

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
| `IdentityService.WasEverMemberAsync` | Czy osoba należała do jakiejkolwiek organizacji, przed połączeniem konta z domeną: odpowiedź tylko tak lub nie |
| `IdentityService.OpenInvitationAsync` | Co otwiera token zaproszenia, zanim osoba założy konto: nazwa organizacji i dane tej jednej osoby, tylko dla posiadacza tokenu |
| `OrganisationMail.ForPersonAsync` | Kod potwierdzający własny adres osoby (PSCP-158): skrzynka jednej z organizacji, do których ta osoba należy ([docs/106](106_MAIL.md)) |
| `IntakeDesk.EnterFormAsync` | Publiczny formularz zgłoszeń: tenant wynika z losowego adresu otwartego formularza (docs/81 §4) |
| `CustomerPortalSync.DueAsync` | Worker: które linki klientów wymagają portalu (PSCP-103). Tylko identyfikatory linku i organizacji; każdy link jest potem obsługiwany w zakresie swojej organizacji, a migawka powstaje dla klienta z jego wiersza ([docs/84](84_CUSTOMER_VIEW.md) §5) |
| `IdpRoleMappingService.SyncAtSignInAsync` | Logowanie (PSCP-080): mapowania grup wszystkich organizacji dla issuera użytkownika i jego własne członkostwa. Zapisuje tylko członkostwa tego użytkownika i ich audyt |
| `SourceAuthenticator.AuthenticateAsync` | Poświadczenie integracji po hashu tokenu, zanim tenant jest znany |
| `ApiTokenService.AuthenticateAsync` | Osobisty token API (PSCP-087) po hashu tokenu, zanim tenant jest znany. Tylko odczyt jednego wiersza; zakresem żądania zostaje organizacja tokenu |
| `JobRunner` (przejęcie zadania, martwe zadania) | Kolejka zadań wszystkich organizacji; samo zadanie biegnie w zakresie swojego tenanta |
| `OutboxDispatcher` (przejęcie zdarzenia) | Jak wyżej; handlery biegną w zakresie tenanta zdarzenia |
| `AiTaskRunner` (PSCP-093: przejęcie zadania AI, zakończenie porzuconych, usunięcie po retencji) | Osobna kolejka AI wszystkich organizacji z limitem równoległych zadań na organizację; samo zadanie (ponowne sprawdzenie uprawnień, kontekst, zapis wyniku) biegnie w zakresie swojego tenanta ([docs/71](71_AI_GATEWAY.md)) |
| `AdvisorySync` (PSCP-090: odświeżanie KEV) | Które organizacje nie mają katalogu KEV albo mają starszy: tylko identyfikatory i data publikacji. Sam import biegnie w zakresie każdej organizacji osobno ([docs/68](68_ADVISORY_MONITORING.md) §1) |
| Przeglądy w tle: kampanie, flota, retencja, harmonogram raportów, synchronizacja Dependency-Track i statusów Jira (PSCP-063), terminy reakcji na alerty (PSCP-148: które organizacje je ustawiły), powiadomienia webhook (PSCP-086; także usunięcie pamięci alarmów organizacji bez webhooka i starych wysyłek), kolejkowanie korelacji podatności (PSCP-090: które organizacje mają nowe rewizje SBOM albo czekają na porównanie z nowymi advisory) | Tylko lista organizacji albo terminów; praca dalej po jednej organizacji w jej zakresie |
| `DeniedAccess.FlushAsync` (PSCP-171) | Jeden wpis audytu o odmowach, które były tylko liczone; większość nie ma organizacji |
| `Licenses.ActiveAsync` (PSCP-113) | Licencja obejmuje serwer: jedna liczba aktywnych instalacji, bez wierszy i nazw ([docs/91](91_LICENSE_KEY.md) §3) |
| `OperationsMonitor`, `Aftory.Api verify` | Liczby dla całej instancji i sumy SHA-256 dokumentów; żadne wiersze nie wychodzą |
| `Aftory.Api purge-tenant` (`TenantPurge`, PSCP-052) | Usuwa jedną organizację. Działa połączeniem właściciela bazy z kontenera migrate (właściciel i tak omija RLS), nie przez `TenantScope`; API i worker nie mają tej ścieżki ([docs/50](50_RELEASE_GATE_DEMO.md) §5) |

- **Strażnicy w Production.** Readiness (`/health/ready`, sprawdzenie `database_role`) jest niezdrowe, gdy API łączy się rolą, która omija RLS (superuser, `BYPASSRLS`, właściciel tabel); poza Production to tylko ostrzeżenie. Worker w Production w takiej sytuacji nie wykonuje pracy i przestaje odświeżać sondę kontenera. API i worker nie startują w Production bez `DataProtection:KeyEncryptionKey`.

## 2b. Mapowanie grup z IdP na role (PSCP-080)

Dla firm, które zarządzają dostępem w swoim IdP (Keycloak, Entra ID, Okta). Wyłączone, dopóki administrator organizacji nie zapisze pierwszej reguły.

- **Konfiguracja per organizacja.** Lista reguł `grupa → role` (do 100, każda grupa raz, role addytywne). Zapis w UI (Członkowie → „Grupy z dostawcy tożsamości”) albo `PUT /api/v1/tenant/idp-role-mapping` z `If-Match` (428 bez, 412 przy nieaktualnej rewizji). Zmienia tylko administrator; odczyt także security manager (macierz docs/47). Każdy zapis to nowa rewizja w `idp_role_mappings`, tabeli append-only (baza odrzuca UPDATE, DELETE, TRUNCATE), pod RLS. Pusta lista wyłącza mapowanie.
- **Issuer.** Rewizja jest związana z issuerem administratora, który ją zapisał. Grupa o tej samej nazwie od innego dostawcy nie daje nic.
- **Grupy.** Z tokenu ID, z roszczenia `Authentication:Oidc:GroupsClaim` (domyślnie `groups`; w paczce `AFTORY_OIDC_GROUPS_CLAIM`). Porównanie dokładne, z rozróżnieniem wielkości liter. Keycloak: mapper „Group Membership” z włączonym „Add to ID token” (bez pełnej ścieżki daje samą nazwę, z nią `/nazwa`); realm deweloperski ma go już (grupy `aftory-operators`, `aftory-security`). Entra ID: „groups claim” w konfiguracji tokenu (wartości to identyfikatory obiektów grup). Grupy z ostatniego logowania zostają przy użytkowniku (`users.idp_groups`), żeby zmiana mapowania działała od razu. Ponad 500 grup w tokenie albo przekroczenie limitu Entra (roszczenie „overage” zamiast listy) daje zero grup, czyli brak dostępu z mapowania, a nie częściowy zestaw ról.
- **Brak mapowania nie daje dostępu.** Członkostwo z mapowania (`source = idp-mapping`) ma dokładnie sumę ról pasujących reguł. Gdy nic nie pasuje, członkostwo jest odwoływane; gdy znów pasuje, wraca. Brak roszczenia z grupami to zero grup.
- **Produkty w regule (PSCP-149).** Reguła może ograniczyć do wybranych produktów. Zakresy pasujących reguł się sumują, a reguła bez produktów nie znosi ograniczenia z innej ([docs/104](104_PRODUCT_PERMISSIONS.md) §2).
- **Kiedy działa.** (1) Przy każdym logowaniu, dla wszystkich organizacji z mapowaniem dla issuera użytkownika. (2) Od razu przy zapisie mapowania, dla członków z mapowania i dla znanych już użytkowników tego issuera, których ostatnie grupy pasują. Usunięcie osoby z grupy w IdP działa od jej następnego logowania (sesja trwa do 12 h); natychmiast odcina dostęp odwołanie w Aftory.
- **Członkowie z zaproszenia są nietykalni.** Mapowanie nigdy nie zmienia ich ról ani statusu, nawet jeśli są w zmapowanej grupie.
- **Ręczne zmiany.** Ról członka z mapowania nie da się edytować (409: zmienia się je grupami albo regułami). Odwołanie przez administratora jest trwałe: członkostwo przestaje być „z mapowania”, więc ani logowanie, ani zmiana reguł go nie przywróci. Powrót tylko przez nowe zaproszenie.
- **Ostatni administrator.** Zapis mapowania, po którym organizacja nie miałaby aktywnego administratora, daje 409 i nic nie zmienia. Logowanie, które odebrałoby ostatniemu administratorowi tę rolę, niczego nie zmienia i zapisuje w audycie `membership.idp_sync_blocked` (odmowa).
- **Audyt.** `idp_mapping.changed` (rewizja, issuer, reguły przed i po, liczby zmian), `membership.idp_granted`, `membership.idp_roles_changed`, `membership.idp_revoked`, `membership.idp_sync_blocked`. W audycie nie ma grup użytkownika, tylko role i numer rewizji mapowania.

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
| PSCP-155: konta z hasłem, blokada po błędnych próbach, link do nowego hasła, sesja po zmianie hasła | `tests/IntegrationTests/LocalAccountTests.cs`, `tests/UnitTests/LocalAccountRulesTests.cs` |
| PSCP-156: logowanie kontem domenowym, łączenie i rozłączanie, grupy, przekazana nazwa, zaufana domena, brak kontrolera, niezaufany certyfikat | `tests/IntegrationTests/DomainAccountTests.cs`, `tests/UnitTests/DomainRulesTests.cs` |
| PSCP-159 i 158: zaproszenie dla osoby, tylko hasło z linku, zajęty login, nowy link i wycofanie, wysyłka e-mailem i jej przyczyny niepowodzenia, skrzynka organizacji zapisana dopiero po wiadomości próbnej, hasło skrzynki tylko dla tego samego serwera | `tests/IntegrationTests/InvitedPeopleTests.cs`, `tests/UnitTests/MailRulesTests.cs` |
| `returnUrl` po logowaniu tylko lokalny (open redirect), parsowanie ról | `tests/UnitTests/IdentityRulesTests.cs` |
| PSCP-080: bez mapowania grupy nie dają dostępu; grupa innego issuera nic nie daje; suma ról; wyjście z grupy odbiera dostęp przy następnym logowaniu (także otwartej sesji); zmiana reguł działa od razu; członkowie z zaproszenia nietknięci; edycja ról z mapowania 409, ręczne odwołanie trwałe; ostatni administrator chroniony przy zapisie i logowaniu; odczyt admin/SM, zapis tylko admin; walidacja, 428/412; mapowanie jednej organizacji nic nie daje w drugiej; rewizje append-only; audyt | `tests/IntegrationTests/IdpRoleMappingTests.cs`, `tests/UnitTests/IdpRoleMappingRulesTests.cs` |
| T-SEC-02 (podszycie pod integrację) | Tu tylko część ludzka (OIDC). Poświadczenia źródeł: PSCP-020 |

Testy integracyjne nie uruchamiają IdP: punkt `/test/sign-in`, istniejący wyłącznie w fabryce testowej, wystawia to samo cookie co callback OIDC. Pełny przepływ z Keycloak (logowanie, przyjęcie zaproszenia, CSRF z przeglądarki, wylogowanie razem z sesją IdP) sprawdzono ręcznie w Compose; opis w PR.

## 4. Ograniczenia i dalsze kroki

- Sekret szyfrujący klucze data protection leży w `.env` obok kopii zapasowych bazy, ale nie w nich. Utrata sekretu kończy sesje i wymaga ponownego wpisania kluczy API integracji; trzeba go chronić i kopiować osobno (docs/49).
- RLS nie chroni przed kodem, który sam otworzy sekcję ponad tenantami albo ustawi `aftory.cross_tenant`; to bariera na zapomniany filtr, nie na wstrzyknięcie SQL. Przeciw wstrzyknięciu działają zapytania parametryzowane (docs/47).
- Zmiany członkostwa, zaproszenia i odmowy dostępu trafiają do append-only audytu ([docs/18 §1](18_PLATFORM_SERVICES.md)).
- Role członka zmienia administrator w UI (Organizacja → Członkowie → „Zmień dostęp”, PSCP-116) albo przez API. Bez tego pierwszy administrator jednoosobowej firmy nie mógł nadać sobie roli `security-manager`, więc nikt nie mógł zatwierdzić oceny.
- Mapowanie grup (§2b) czyta tylko token ID: nie pyta IdP o grupy (Microsoft Graph, SCIM) i nie widzi zmian w IdP między logowaniami. Pełny przepływ sprawdzono 2026-12-12 na Keycloaku 26.8.2 z realmem deweloperskim (logowanie w przeglądarce, grupy w tokenie ID): mapowanie `aftory-operators → operator` dało `olga` rolę operatora przy logowaniu, `sam` z niezmapowanej grupy nie dostał dostępu, po usunięciu `olga` z grupy w Keycloaku jej następne logowanie odwołało członkostwo, a otwarta sesja straciła dostęp; opis w PR.
- Lokalnie po HTTP cookie `Secure` działa dzięki wyjątkowi przeglądarek dla `localhost`. Safari może tego nie respektować: wtedy używaj Chrome/Firefox albo HTTPS.
