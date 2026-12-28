# Aftory — praca lokalna z platformą

Platforma działa w całości lokalnie (ADR-013, ADR-023). PR nie ma CI: build, testy, SCA, skan sekretów, SBOM i raport licencji uruchamiasz skryptem i wklejasz podsumowanie do PR.

## Wymagania

| Narzędzie | Wersja | Uwagi |
|---|---|---|
| .NET SDK | 10.0 (`global.json`, roll-forward w obrębie 10.0) | `dotnet --version` |
| Node.js | 22 LTS lub nowszy, npm 10+ | frontend `src/Web`, Collector SDK dla Node.js `src/CollectorNode` i lab Node.js |
| Docker Desktop / Docker Engine | z Docker Compose v2 | stack lokalny i testy integracyjne (Testcontainers) |
| JDK i Maven | JDK 11+ (lab i testy: 21), Maven 3.9+ | Collector SDK dla JVM `src/CollectorJava` i lab Java; bez nich `--skip-java` / `-SkipJava` |
| Python | 3.11+ (`AFTORY_PYTHON` wskazuje inny niż `python3`) | Collector SDK dla Pythona `src/CollectorPython` i lab Python; bez niego `--skip-python` / `-SkipPython` |
| CMake, kompilator C i C++, nagłówki libcurl | CMake 3.20+, C11 i C++17; na Debianie i Ubuntu `cmake g++ libcurl4-openssl-dev` | Collector SDK dla C i C++ `src/CollectorNative` i lab C++, tylko Linux; bez nich `--skip-native` |
| PHP | 8.2+ z curl, pcntl i posix oraz PHP-FPM (`AFTORY_PHP` i `AFTORY_PHP_FPM` wskazują inne); na Debianie i Ubuntu `php-cli php-fpm php-curl`; Composer tylko do labu | Collector SDK dla PHP `src/CollectorPhp` i lab PHP, tylko Linux; bez nich `--skip-php` |
| Go | 1.24+ i kompilator C (testy) | Collector SDK dla Go `src/CollectorGo` i lab Go, tylko Linux; testy korzystają z buildu `src/CollectorNative`; bez nich `--skip-go` |
| Rust | 1.85+ z rustfmt i clippy oraz kompilator C; do labu cel `x86_64-unknown-linux-musl` i `musl-gcc` | Collector SDK dla Rust `src/CollectorRust` i lab Rust, tylko Linux; bez nich `--skip-rust` |
| gitleaks | opcjonalnie | bez lokalnej binarki skrypt uruchamia obraz `zricethezav/gitleaks:v8.28.0` |

## Uruchomienie całego stacku (Compose)

```powershell
copy infra\compose\.env.example infra\compose\.env
# ustaw POSTGRES_PASSWORD, AFTORY_DB_API_PASSWORD i AFTORY_DB_WORKER_PASSWORD w infra\compose\.env (plik jest w .gitignore)
docker compose -f infra/compose/compose.yaml up --build -d
```

Otwórz <http://localhost:8080>. Usługi:

| Usługa | Rola |
|---|---|
| `db` | PostgreSQL 17, wolumen `db-data`, port tylko na `127.0.0.1` (domyślnie 5432, `AFTORY_DB_PORT`) |
| `migrate` | jednorazowo stosuje migracje (`Aftory.Api migrate`) jako właściciel schematu, zakłada role `aftory_api` i `aftory_worker` i kończy pracę; API startuje dopiero po sukcesie |
| `api` | ASP.NET Core, `/api/v1/...`, `/health/live`, `/health/ready`; kontener tylko do odczytu, bez roota; surowe dokumenty na wolumenie `raw-data` (`/data`) |
| `worker` | proces tła tego samego monolitu: dostarcza outbox i wykonuje zadania z kolejki w PostgreSQL ([docs/18](docs/18_PLATFORM_SERVICES.md)); można uruchomić kilka instancji |
| `web` | nginx z buildem React; jeden origin dla UI i API (`/api` jest proxowane do `api`) |

Zajęte porty: ustaw inne w `infra/compose/.env` (`AFTORY_HTTP_PORT`, `AFTORY_OIDC_PORT`, `AFTORY_DB_PORT`). Adres logowania idzie za `AFTORY_OIDC_PORT`. Wybierz port, na którym nie działała wcześniej inna aplikacja PWA: jej service worker zostaje w przeglądarce i pokazuje tamtą aplikację, choć port należy już do Aftory.

Zatrzymanie: `docker compose -f infra/compose/compose.yaml down` (dodaj `-v`, aby usunąć dane bazy).

### Logowanie (Keycloak, PSCP-005)

W `infra\compose\.env` ustaw `AFTORY_OIDC_CLIENT_SECRET`, `KEYCLOAK_ADMIN_PASSWORD` i `AFTORY_DEV_USER_PASSWORD` (np. `openssl rand -base64 32`; pozostałe wartości OIDC są już w `.env.example`). Potem:

```powershell
docker compose -f infra/compose/compose.yaml --profile oidc up --build -d
docker compose -f infra/compose/compose.yaml exec api dotnet Aftory.Api.dll create-tenant demo "Demo Software"
```

Komenda wypisuje jednorazowy link `/invite#token=...`. Otwórz `http://localhost:8080` + ten link, zaloguj się jako `alice` (hasło z `AFTORY_DEV_USER_PASSWORD`) i przyjmij zaproszenie; alice zostaje administratorem organizacji. Konta mają stałe identyfikatory, więc odtworzenie kontenera Keycloak nie odbiera im dostępu. Kolejne osoby (`sam`, `olga`) zapraszasz w UI: Członkowie → Zaproś członka. Konsola Keycloak: <http://localhost:8081> (`admin` / `KEYCLOAK_ADMIN_PASSWORD`). Keycloak nie jest konieczny: bez profilu `oidc` i z pustym `AFTORY_OIDC_AUTHORITY` osoba z zaproszeniem ustawia hasło do konta w Aftory ([docs/105](docs/105_LOCAL_ACCOUNTS.md)). `AFTORY_LOCAL_ACCOUNTS=true` pokazuje oba sposoby naraz. Model tożsamości i tenantów: [docs/17](docs/17_IDENTITY_TENANCY.md).

## Praca nad kodem

```powershell
# baza z Compose, API i frontend z hot reload
docker compose -f infra/compose/compose.yaml up -d db
$env:ConnectionStrings__AftoryMigrations = "Host=localhost;Port=5432;Database=aftory;Username=aftory;Password=<POSTGRES_PASSWORD>"
$env:Database__ApiRolePassword = "<AFTORY_DB_API_PASSWORD>"; $env:Database__WorkerRolePassword = "<AFTORY_DB_WORKER_PASSWORD>"
$env:ConnectionStrings__Aftory = "Host=localhost;Port=5432;Database=aftory;Username=aftory_api;Password=<AFTORY_DB_API_PASSWORD>"
$env:Storage__RawPath = "$PWD\artifacts\raw-data"   # surowe dokumenty poza kontenerem (katalog w .gitignore)
dotnet run --project src/Api -- migrate
dotnet run --project src/Api --urls http://localhost:5080
dotnet run --project src/Worker                                                    # outbox i zadania, osobny terminal
cd src/Web; npm ci; $env:AFTORY_API_URL = "http://localhost:5080"; npm run dev   # http://localhost:5173
```

Logowanie przy pracy z hot reload: uruchom `keycloak` z profilem `oidc` i ustaw przed `dotnet run` zmienne `Authentication__Oidc__Authority=http://localhost:8081/realms/aftory`, `Authentication__Oidc__ClientId=aftory-web`, `Authentication__Oidc__ClientSecret=<z .env>`, `Authentication__Oidc__RequireHttpsMetadata=false`. Realm ma już adres zwrotny `http://localhost:5173/api/v1/auth/callback`.

API i worker łączą się rolą runtime, bo tylko ją wiąże RLS (PSCP-059, [docs/17 §2a](docs/17_IDENTITY_TENANCY.md)); worker może używać `aftory_api` lokalnie albo `aftory_worker`. Połączenie właścicielem poza Production działa, ale `/health/ready` zgłasza wtedy ostrzeżenie `database_role`. Nowe zapytanie ponad tenantami wymaga `TenantScope.CrossTenant()` i wpisu w docs/17 §2a (test `CrossTenantInventoryTests`).

Connection string nie ma wartości domyślnej w `appsettings`, celowo: API i worker kończą start z czytelnym błędem, jeśli go brakuje. Hasła trzymaj w `.env` albo w `dotnet user-secrets`, nigdy w repozytorium.

Nowa migracja: `dotnet tool restore`, potem `dotnet ef migrations add <Nazwa> --project src/Infrastructure --startup-project src/Infrastructure --output-dir Persistence/Migrations`. Migracje nie są stosowane automatycznie przy starcie API.

## Eksploatacja: stan, spójność, kopie, skala

```bash
dotnet run --project src/Api -- operations   # stan kolejek, ingestu, synchronizacji i workerów; kod 0/1/2 = ok/warning/critical
dotnet run --project src/Api -- verify       # migracje, wyzwalacze historii, liczby wierszy, SHA-256 dokumentów
scripts/backup.sh                            # kopia stosu Compose: baza + raw-data + manifest
scripts/restore.sh backups/aftory-<czas> --yes
scripts/scale.sh                             # test skali (ponad godzinę); mniejszy: AFTORY_SCALE_TENANTS=1 AFTORY_SCALE_EVENTS=15000
```

Alarmy, progi, retencja i wyniki pomiarów: [docs/48](docs/48_OPERATIONS_RUNBOOK.md). Ustawienia workera: `Worker:IdlePollSeconds` (2), `Worker:RetentionHours` (24), sekcje `Operations` i `Retention`.

## Wydanie i instalacja self-hosted

`infra/compose` to stos deweloperski (budowanie ze źródeł, Keycloak, port bazy na 127.0.0.1). Dystrybucja dla klientów to `deploy/` (obrazy z paczki, TLS, tryb Production, `aftoryctl`), opisana w [docs/49](docs/49_SELF_HOSTED.md).

```bash
scripts/release.sh 0.1.0     # dist/aftory-0.1.0.tar.gz: obrazy, compose, aftoryctl, dokumentacja, SBOM, sumy; skanuje obrazy, nic nie publikuje
scripts/image-scan.sh <katalog> aftory/api:0.1.0   # sam skan i SBOM wskazanych obrazów
scripts/host-test.sh         # T-HOST-01: instalacja, kopia/odtworzenie, aktualizacja z cofnięciem, awarie (około 10 min)
```

Za proxy z inspekcją TLS budowanie obrazów potrzebuje jego CA: `AFTORY_BUILD_CA_FILE=<plik PEM>` (sekret BuildKit, nie trafia do obrazu).

## Kontrola jakości przed PR

```powershell
powershell -ExecutionPolicy Bypass -File scripts\check.ps1          # Windows
scripts/check.sh                                                     # Linux / macOS / WSL
```

Flagi: `-SkipIntegration` / `--skip-integration` (bez Dockera), `-SkipSecrets` / `--skip-secrets`, `-SkipJava` / `--skip-java` (bez JDK i Maven). Pominięty krok jest wypisany jako `SKIP` i trzeba go odnotować w PR.

| Krok | Co sprawdza | Blokuje przy |
|---|---|---|
| restore (locked) | zgodność z `packages.lock.json` | zmianie zależności bez aktualizacji lock |
| format, build | styl, analizatory .NET, ostrzeżenia jako błędy | dowolnym ostrzeżeniu |
| NuGet SCA | `dotnet list package --vulnerable --include-transitive` + NuGetAudit przy restore | jakiejkolwiek znanej podatności |
| testy jednostkowe i integracyjne | xUnit; integracyjne na prawdziwym PostgreSQL w kontenerze | błędzie testu |
| web | ESLint, TypeScript, Vitest, build | błędzie |
| npm audit | podatności zależności npm | poziomie `low` i wyżej |
| Collector SDK dla JVM | `mvn verify` w `src/CollectorJava`: kompilacja dla Javy 11 z ostrzeżeniami jako błędami, JUnit, SBOM `artifacts/sbom/java.cdx.json`; bez zależności runtime | błędzie kompilacji lub testu, braku JDK/Maven bez `--skip-java` |
| Collector SDK dla Pythona | `unittest` w `src/CollectorPython`; pakiet i testy używają tylko biblioteki standardowej | błędzie testu, braku Pythona 3.11+ bez `--skip-python` |
| Collector SDK dla Node.js | `node --test` w `src/CollectorNode`; pakiet i testy nie mają zależności | błędzie testu |
| Collector SDK dla C i C++ | CMake i `ctest` w `src/CollectorNative`: ostrzeżenia jako błędy, testy na prawdziwych procesach; tylko Linux, `check.ps1` pomija ten krok; libcurl jest z systemu i nie jest rozprowadzana | błędzie kompilacji lub testu, braku narzędzi bez `--skip-native` |
| Collector SDK dla PHP | `node --test` w `src/CollectorPhp/tests` na prawdziwym PHP-FPM i CLI; pakiet i testy nie mają zależności; tylko Linux, `check.ps1` pomija ten krok | błędzie testu, braku PHP lub PHP-FPM bez `--skip-php` |
| Collector SDK dla Go | gofmt, `go vet`, testy z wykrywaniem wyścigów i testy na prawdziwych procesach wspólne z C; tylko biblioteka standardowa | błędzie testu, nowej zależności, braku Go bez `--skip-go` |
| Collector SDK dla Rust | rustfmt, clippy z ostrzeżeniami jako błędami, testy, SBOM z `Cargo.lock` i podatności z OSV (`scripts/cargo-sbom.mjs`; wysyła nazwy i wersje publicznych crate'ów) | błędzie testu, znanej podatności, braku Rust lub sieci bez `--skip-rust` |
| SBOM | CycloneDX: `artifacts/sbom/dotnet.cdx.json`, `artifacts/sbom/web.cdx.json` (bez zależności testowych i dev) | błędzie generowania |
| licencje | `artifacts/licenses.md` z SBOM; licencje copyleft i niekomercyjne wymagają decyzji właściciela | licencji wymagającej decyzji |
| sekrety | gitleaks: cała historia git oraz `src/` i `tests/` | wykryciu sekretu |
| ADR-037 | w `.github/workflows` tylko `release.yml`, akcje przypięte SHA, runner `ubuntu-24.04` | innym workflow, nieprzypiętej akcji, innym runnerze |
| gałęzie wydań | `scripts/release-source.test.sh`: co wolno wydać z `main`, a co z `release/x.y` (docs/49 §7a); `check.ps1` pomija ten krok | złej decyzji skryptu w którymkolwiek przypadku |
| SPDX | nagłówek `PolyForm-Noncommercial-1.0.0` w plikach źródłowych | brakującym nagłówku |

Pliki ignorowane przez git (np. `infra/compose/.env`) nie są skanowane, bo z założenia zawierają lokalne hasła. Uruchom kontrolę po commicie, wtedy nowe pliki są objęte skanem historii.

## Struktura

```text
src/
  Api/             ASP.NET Core: HTTP, health, ProblemDetails, correlation ID, OIDC/BFF, CSRF,
                   kontekst tenanta, komendy migrate i create-tenant
  Worker/          proces tła: outbox, kolejka zadań, heartbeat
  Emitter/         aftory-emit: narzędzie .NET dla pipeline'ów CI/CD (manifest, SBOM, wdrożenie; docs/38)
  Measure/         aftory-measure: jednorazowy pomiar działającego procesu .NET przez operatora, bez sieci (docs/39)
  Observation/     wspólny odczyt zestawów procesu do zdarzenia runtime (pomiar operatora i Collector SDK), bez sieci
  Collector/       Aftory.Collector: opcjonalny pakiet NuGet dla aplikacji producenta, start + heartbeat (docs/41)
  CollectorJava/   aftory-collector.jar: agent Java dla aplikacji JVM producenta, Maven, bez zależności (docs/58)
  CollectorPython/ aftory-collector: pakiet dla aplikacji producenta w Pythonie i manifest wydania, bez zależności (docs/86)
  CollectorNode/   aftory-collector: to samo dla aplikacji w Node.js, bez zależności (docs/87)
  CollectorNative/ aftory_collector: biblioteka dla programów w C i C++ na Linuksie i manifest wydania, z libcurl (docs/88)
  CollectorGo/     moduł Go: kolektor z samej biblioteki standardowej i manifest wydania (docs/90)
  CollectorRust/   crate aftory-collector: kod w C z CollectorNative, wysyłka przez ureq i rustls (docs/90)
  CollectorPhp/    aftory/collector: pakiet Composer dla PHP-FPM i procesów CLI oraz manifest wydania, bez zależności (docs/89)
  Domain/          reguły domenowe bez zależności od frameworków (IClock, role, tenanci)
  Infrastructure/  EF Core + Npgsql, migracje, filtr tenanta, usługa tożsamości, audyt, zadania,
                   outbox, idempotencja, storage dokumentów, zegar
  Web/             React 19 + TypeScript + Vite, i18n EN/PL, paleta Cobalt
tests/
  UnitTests/       testy jednostkowe
  IntegrationTests/ API na prawdziwym PostgreSQL (Testcontainers)
  MeasureTarget/   prawdziwy proces .NET mierzony w testach aftory-measure (nie jest dostarczany)
infra/
  compose/         compose.yaml, .env.example, realm Keycloak (profil oidc)
  docker/          Dockerfile API/worker i frontendu
deploy/            dystrybucja self-hosted: compose.yaml, .env.example, nginx (http/https), aftoryctl (docs/49)
scripts/           check, release, host-test, scale, backup/restore, license-report.mjs
```

Moduły domenowe (`Modules/Identity`, `ProductRegistry` i kolejne z docs/06 §2) powstają razem z zadaniami, które je wprowadzają.
