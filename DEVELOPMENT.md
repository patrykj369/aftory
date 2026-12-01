# Aftory — praca lokalna z platformą

Platforma działa w całości lokalnie (ADR-013, ADR-023). Nie ma CI/CD repozytorium: build, testy, SCA, skan sekretów, SBOM i raport licencji uruchamiasz skryptem i wklejasz podsumowanie do PR.

## Wymagania

| Narzędzie | Wersja | Uwagi |
|---|---|---|
| .NET SDK | 10.0 (`global.json`, roll-forward w obrębie 10.0) | `dotnet --version` |
| Node.js | 22 LTS lub nowszy, npm 10+ | frontend `src/Web` |
| Docker Desktop / Docker Engine | z Docker Compose v2 | stack lokalny i testy integracyjne (Testcontainers) |
| gitleaks | opcjonalnie | bez lokalnej binarki skrypt uruchamia obraz `zricethezav/gitleaks:v8.28.0` |

## Uruchomienie całego stacku (Compose)

```powershell
copy infra\compose\.env.example infra\compose\.env
# ustaw POSTGRES_PASSWORD w infra\compose\.env (plik jest w .gitignore)
docker compose -f infra/compose/compose.yaml up --build -d
```

Otwórz <http://localhost:8080>. Usługi:

| Usługa | Rola |
|---|---|
| `db` | PostgreSQL 17, wolumen `db-data`, port tylko na `127.0.0.1` (domyślnie 5432, `AFTORY_DB_PORT`) |
| `migrate` | jednorazowo stosuje migracje (`Aftory.Api migrate`) i kończy pracę; API startuje dopiero po sukcesie |
| `api` | ASP.NET Core, `/api/v1/...`, `/health/live`, `/health/ready`; kontener tylko do odczytu, bez roota |
| `worker` | proces tła tego samego monolitu; na razie heartbeat do bazy, kolejka i outbox w PSCP-006 |
| `web` | nginx z buildem React; jeden origin dla UI i API (`/api` jest proxowane do `api`) |

Zatrzymanie: `docker compose -f infra/compose/compose.yaml down` (dodaj `-v`, aby usunąć dane bazy).

## Praca nad kodem

```powershell
# baza z Compose, API i frontend z hot reload
docker compose -f infra/compose/compose.yaml up -d db
$env:ConnectionStrings__Aftory = "Host=localhost;Port=5432;Database=aftory;Username=aftory;Password=<z .env>"
dotnet run --project src/Api -- migrate
dotnet run --project src/Api --urls http://localhost:8081
cd src/Web; npm ci; $env:AFTORY_API_URL = "http://localhost:8081"; npm run dev   # http://localhost:5173
```

Connection string nie ma wartości domyślnej w `appsettings`, celowo: API i worker kończą start z czytelnym błędem, jeśli go brakuje. Hasła trzymaj w `.env` albo w `dotnet user-secrets`, nigdy w repozytorium.

Nowa migracja: `dotnet tool restore`, potem `dotnet ef migrations add <Nazwa> --project src/Infrastructure --startup-project src/Infrastructure --output-dir Persistence/Migrations`. Migracje nie są stosowane automatycznie przy starcie API.

## Kontrola jakości przed PR

```powershell
powershell -ExecutionPolicy Bypass -File scripts\check.ps1          # Windows
scripts/check.sh                                                     # Linux / macOS / WSL
```

Flagi: `-SkipIntegration` / `--skip-integration` (bez Dockera), `-SkipSecrets` / `--skip-secrets`. Pominięty krok jest wypisany jako `SKIP` i trzeba go odnotować w PR.

| Krok | Co sprawdza | Blokuje przy |
|---|---|---|
| restore (locked) | zgodność z `packages.lock.json` | zmianie zależności bez aktualizacji lock |
| format, build | styl, analizatory .NET, ostrzeżenia jako błędy | dowolnym ostrzeżeniu |
| NuGet SCA | `dotnet list package --vulnerable --include-transitive` + NuGetAudit przy restore | jakiejkolwiek znanej podatności |
| testy jednostkowe i integracyjne | xUnit; integracyjne na prawdziwym PostgreSQL w kontenerze | błędzie testu |
| web | ESLint, TypeScript, Vitest, build | błędzie |
| npm audit | podatności zależności npm | poziomie `low` i wyżej |
| SBOM | CycloneDX: `artifacts/sbom/dotnet.cdx.json`, `artifacts/sbom/web.cdx.json` (bez zależności testowych i dev) | błędzie generowania |
| licencje | `artifacts/licenses.md` z SBOM; licencje copyleft i niekomercyjne wymagają decyzji właściciela | licencji wymagającej decyzji |
| sekrety | gitleaks: cała historia git oraz `src/` i `tests/` | wykryciu sekretu |
| ADR-013 | brak `.github/workflows` | istnieniu katalogu |
| SPDX | nagłówek `PolyForm-Noncommercial-1.0.0` w plikach źródłowych | brakującym nagłówku |

Pliki ignorowane przez git (np. `infra/compose/.env`) nie są skanowane, bo z założenia zawierają lokalne hasła. Uruchom kontrolę po commicie, wtedy nowe pliki są objęte skanem historii.

## Struktura

```text
src/
  Api/             ASP.NET Core: HTTP, health, ProblemDetails, correlation ID, komenda migrate
  Worker/          proces tła (heartbeat; kolejka/outbox w PSCP-006)
  Domain/          reguły domenowe bez zależności od frameworków (np. IClock)
  Infrastructure/  EF Core + Npgsql, migracje, zegar systemowy
  Web/             React 19 + TypeScript + Vite, i18n EN/PL, paleta Cobalt
tests/
  UnitTests/       testy jednostkowe
  IntegrationTests/ API na prawdziwym PostgreSQL (Testcontainers)
infra/
  compose/         compose.yaml i .env.example
  docker/          Dockerfile API/worker, frontend, konfiguracja nginx
scripts/           check.ps1, check.sh, license-report.mjs
```

Moduły domenowe (`Modules/Identity`, `ProductRegistry` i kolejne z docs/06 §2) powstają razem z zadaniami, które je wprowadzają.
