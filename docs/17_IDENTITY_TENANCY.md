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
| Klucze data protection | W PostgreSQL (`aftory.data_protection_keys`), więc sesje przeżywają restart API i działają przy kilku instancjach | Kontener API jest tylko do odczytu |
| RLS w PostgreSQL | **Odłożone** do utwardzenia bazy przed pilotem (PSCP-059, decyzja właściciela 2026-12-09), ocena w [docs/18 §6](18_PLATFORM_SERVICES.md). Bariera w aplikacji (niżej) plus klucze z `tenant_id` | RLS bez osobnej roli bazy dla aplikacji nie chroni przed niczym, bo właściciel tabel go omija |

## 2. Jak żądanie dostaje tenanta

1. Cookie sesji daje tylko identyfikator użytkownika Aftory.
2. Endpoint tenantowy (`RequireTenant(...)`) przy **każdym** żądaniu czyta aktywne członkostwa użytkownika z bazy.
3. Nagłówek `X-Aftory-Tenant` wybiera jedną z **własnych** organizacji (wymagany tylko przy kilku członkostwach). Organizacja spoza listy daje 404, tak samo jak nieistniejąca.
4. Brak wymaganej roli daje 403. Zero członkostw daje 403, kilka bez nagłówka daje 400.
5. Wybrany tenant trafia do zakresu żądania (`TenantScope`). Globalny filtr EF dodaje `tenant_id = <zakres>` do każdego zapytania o encję `ITenantOwned`. Bez zakresu filtr nie zwraca nic (fail closed), więc zapomniane sprawdzenie nie ujawnia cudzych danych. Świadome zapytania ponad tenantami (`IgnoreQueryFilters`) są tylko dwa: własne członkostwa użytkownika i wyszukanie zaproszenia po hashu tokenu.

Skutek: odwołanie członkostwa albo odebranie roli działa od następnego żądania, bez czekania na wygaśnięcie sesji. Ostatniego aktywnego administratora nie da się odwołać ani zdegradować (409).

## 3. Testy

| Test | Plik |
|---|---|
| T-SEC-01: cudzy tenant w nagłówku = 404 jak nieistniejący; cudzych członków nie da się wylistować, zmienić ani odwołać; zapytanie bez zakresu zwraca nic | `tests/IntegrationTests/TenantIsolationTests.cs` |
| RBAC wg docs/07 §1 dla każdej roli; rola z jednej organizacji nie działa w drugiej | jw. |
| Odwołanie członkostwa i odebranie roli w trakcie aktywnej sesji | jw. |
| T-SEC-07: atrybuty cookie, zapis bez tokenu CSRF i z tokenem innej sesji = 403, nowy token przy każdym logowaniu, limit 12 h, wylogowanie | `tests/IntegrationTests/SessionSecurityTests.cs` |
| Zaproszenia: jednorazowe, hash w bazie, wygasłe i nieznane nieodróżnialne, ponowne dołączenie po odwołaniu | jw. |
| `returnUrl` po logowaniu tylko lokalny (open redirect), parsowanie ról | `tests/UnitTests/IdentityRulesTests.cs` |
| T-SEC-02 (podszycie pod integrację) | Tu tylko część ludzka (OIDC). Poświadczenia źródeł: PSCP-020 |

Testy integracyjne nie uruchamiają IdP: punkt `/test/sign-in`, istniejący wyłącznie w fabryce testowej, wystawia to samo cookie co callback OIDC. Pełny przepływ z Keycloak (logowanie, przyjęcie zaproszenia, CSRF z przeglądarki, wylogowanie razem z sesją IdP) sprawdzono ręcznie w Compose; opis w PR.

## 4. Ograniczenia i dalsze kroki

- Klucze data protection są w bazie nieszyfrowane. Przed pilotem: szyfrowanie kluczy certyfikatem lub sekretem z magazynu (PSCP-059).
- Zmiany członkostwa, zaproszenia i odmowy dostępu trafiają do append-only audytu ([docs/18 §1](18_PLATFORM_SERVICES.md)).
- Zmiana ról ma API, w UI jest lista, zaproszenia i odwołanie. Edycja ról w UI dojdzie z ekranem administracji.
- Lokalnie po HTTP cookie `Secure` działa dzięki wyjątkowi przeglądarek dla `localhost`. Safari może tego nie respektować: wtedy używaj Chrome/Firefox albo HTTPS.
