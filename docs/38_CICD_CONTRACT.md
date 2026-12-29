# 38. Kontrakt CI/CD (Azure DevOps) i lokalny emitter (PSCP-041)

[← Dependency-Track](37_DEPENDENCY_TRACK.md) · [Pomiar operatora →](39_OPERATOR_MEASUREMENT.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md) · [Źródła dowodów](25_EVIDENCE_SOURCES.md) · [Laboratorium](../lab/README.md)

Status: zaimplementowane w PSCP-041, do akceptacji w PR. Spełnia:

- **FR-072:** referencyjny kontrakt Azure DevOps. Manifest wydania, SBOM i zdarzenie wdrożenia to trzy odrębne wejścia, a obserwacja runtime jest czwartym, od innego źródła. Wdrożenie nie awansuje samo do runtime.
- **To nie jest CI/CD tego repozytorium (ADR-013, ADR-037):** repozytorium zawiera tylko szablony kroków do użycia w pipeline klienta (`contracts/azure-devops/`). Nic w tym repozytorium ich nie uruchamia, a nic nie wymaga płatnego Azure DevOps.
- **Test lokalny:** emitter liczy z wyników `dotnet publish` labu manifesty identyczne z `lab/fixtures/releases`. Testy integracyjne przeprowadzają przez prawdziwe API i PostgreSQL cały przepływ z artefaktami labu.

Pierwszy build może zarejestrować `aftory-connect`, zanim powstanie krok w pipeline ([docs/107](107_CONNECT_PRODUCT.md)).

## Przepływ

| Krok pipeline'u | Polecenie | API | Co zapisuje Aftory |
|---|---|---|---|
| Po `dotnet publish` | `aftory-emit manifest` | (lokalnie) | Nic. Manifest powstaje z opublikowanych plików: MVID i SHA-256 każdego zestawu .NET. |
| Rejestracja buildu | `aftory-emit release` | `POST /integration/products/{product}/releases` | Release z manifestem (PSCP-010). Ten sam manifest ponownie: 200. Inna treść pod tym samym id: 409. |
| SBOM | `aftory-emit sbom` | `POST /integration/products/{product}/releases/{release}/sbom-imports` | Rewizja SBOM przez zwykły import (PSCP-011). |
| Każdy węzeł po wdrożeniu | `aftory-emit deployment` | `POST /ingest/events` (kind `pipeline`, stage `deployment`) | Zdarzenie zmiany na węźle (PSCP-021). Udane wdrożenie unieważnia wcześniejszy pomiar runtime (`change_after_observation`), ale niczego nie potwierdza. |

O tym, co działa na węźle, decyduje wyłącznie obserwacja runtime (PSCP-022/023), na przykład z monitoringu albo z Collectora (PSCP-045).

## Decyzje

- **Pipeline jest źródłem dowodów.** Uwierzytelnia się poświadczeniem źródła (PSCP-020), nie sesją. Manifest i SBOM przyjmowane są tylko od aktywnego źródła z dozwolonym rodzajem `pipeline`; inaczej 403 i wpis audytu `pipeline.denied`. Zdarzenia wdrożenia podlegają zakresowi źródła jak każde zdarzenie. Zdarzenie dla nieznanego węzła jest przechowywane w kwarantannie, a emitter wypisuje to w logu kroku. Aktorem w audycie rejestracji jest źródło.
- **Pipeline nie tworzy produktów.** Produkt zakłada człowiek; pipeline rejestruje jego buildy po `externalId` (404 dla nieznanego).
- **Manifest z wydanych plików, nie z ponownego buildu**, bo inne SDK może dać inne MVID (wniosek 2 z labu). Pliki `.dll` bez metadanych .NET (biblioteki natywne) nie wchodzą do tożsamości. Przy plikach .NET i JAR manifest podaje też, z jakich pakietów pochodzą (`components`); to podpowiedź poza tożsamością ([docs/108](108_LIBRARY_USE.md)).
- **Identyfikator zdarzenia wdrożenia:** `{system}-{runId}-{attempt}-deployment-{node}`. Ponowione wywołanie tego samego kroku jest rozpoznawane jako to samo zdarzenie (200). Ponowne uruchomienie etapu (`System.JobAttempt`) jest nowym zdarzeniem. Wynik przyjmuje wartości kontraktu albo `Agent.JobStatus` z Azure DevOps.
- **Poświadczenie tylko ze zmiennej środowiskowej** `AFTORY_TOKEN` (zmienna sekretna pipeline'u). Opcja `--token` jest odrzucana, żeby token nie trafił do logu. `AFTORY_URL` musi być https; http tylko dla localhost.
- **Ponowienia:** brak połączenia, 429 i 5xx są ponawiane do 4 razy z narastającym odstępem (z uwzględnieniem `Retry-After`). Odmowa 4xx nie jest ponawiana.
- **Kody wyjścia:** 0 zapisane albo już znane, 1 odmowa Aftory, 2 błąd użycia, 3 Aftory niedostępne. Krok pipeline'u może więc odróżnić błąd danych od awarii.
- **Emitter jako narzędzie .NET** (`src/Emitter`, `aftory-emit`), bez zależności poza .NET. Działa na agentach Windows i Linux, czyli tam, gdzie i tak jest SDK do `dotnet publish`.

## GitHub Actions

Ten sam emitter i kontrakt w workflow GitHub Actions klienta: [docs/61 §5](61_JIRA_GITHUB_ACTIONS.md) (PSCP-063). `--result` przyjmuje także `job.status` (`success`, `failure`, `cancelled`). Bez pliku workflow w repozytorium.

## Szablony Azure DevOps

- `contracts/azure-devops/aftory-build.steps.yml`: manifest, rejestracja i SBOM po publikacji.
- `contracts/azure-devops/aftory-deployment.steps.yml`: zdarzenie dla każdego węzła po wdrożeniu (`condition: always()`, więc także nieudane wdrożenie).

Narzędzie instaluje się z tego repozytorium: `dotnet pack src/Emitter -o out`, potem `dotnet tool install --tool-path .tools --add-source out Aftory.Emitter`.

## Ekran

Szczegóły źródła z rodzajem `pipeline` pokazują polecenia emitera, gdzie umieścić poświadczenie i przypomnienie, że wdrożenie to nie runtime.

## Lab

`lab/pipeline.sh` wysyła do działającego Aftory to, co wysłałby pipeline dla trzech buildów labu i czterech węzłów z EXPECTED.md. Sprawdza też, że manifesty policzone z `lab/out/*/publish` są identyczne z `lab/fixtures/releases`. 2026-12-03 `aftory-emit manifest` dał dla b101, b102 i b103 manifesty identyczne z fixture'ami.

## Ograniczenia

- Rzeczywisty zewnętrzny pipeline Azure DevOps nie był uruchamiany. Wymaga autoryzacji i nie może generować nieuzgodnionych kosztów; szablony są referencją do użycia u klienta.
- `lab/pipeline.sh` nie był uruchamiany przeciw osobnemu procesowi API. Ten sam przepływ, z tymi samymi plikami i tym samym kodem emitera, przechodzi testy integracyjne przez prawdziwe API i PostgreSQL.
- Pakiet narzędzia nie jest publikowany w NuGet.
