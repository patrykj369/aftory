# Laboratorium Aftory (PSCP-002)

Powtarzalne, lokalne laboratorium do sprawdzania reguł dowodowych na prawdziwych buildach .NET, prawdziwym SBOM i prawdziwym SCA. Dane są syntetyczne, nie dotykamy żadnego systemu klienta, nie uruchamiamy exploitów. Lab nie jest kodem produktu i nie wchodzi do `Aftory.slnx`.

Oczekiwane wyniki zapisano przed pierwszym uruchomieniem: [EXPECTED.md](EXPECTED.md).

## Uruchomienie

```powershell
powershell -ExecutionPolicy Bypass -File lab\lab.ps1 all    # Windows
lab/lab.sh all                                              # Linux / macOS / WSL
```

Kroki osobno: `build`, `up`, `observe`, `swap`, `measure`, `collector`, `e2e`, `down`. Wymagania jak dla platformy (DEVELOPMENT.md): .NET 10 SDK, Node.js, Docker. Porty 9101–9105 tylko na 127.0.0.1.

| Krok | Co robi | Wynik w `fixtures/` |
|---|---|---|
| build | publikuje 3 buildy z [builds.json](builds.json), liczy tożsamość każdego wydania, SBOM CycloneDX i SCA | `releases/`, `sbom/`, `sca/` |
| up | 4 instalacje, 5 węzłów w Docker Compose ([compose.yaml](compose.yaml)) | — |
| observe | czyta manifest runtime każdego węzła, zapisuje zdarzenie w kształcie z docs/06 §4, rozpoznaje wydanie | `events/`, `recognition.md` |
| swap | podmienia `LabApp.dll` na a1 bez restartu, obserwuje, restartuje, obserwuje | `swap/` |

## Dependency-Track (PSCP-040)

```bash
lab/lab.sh build          # także SBOM CycloneDX 1.6 (fixtures/sbom/*.cdx16.json): Dependency-Track 4.x nie przyjmuje 1.7
lab/dtrack.sh up          # dependencytrack/apiserver:4.14.1 na 127.0.0.1:8091, około 3 GB RAM
lab/dtrack.sh setup       # hasło administratora, zespół tylko do odczytu z kluczem, mirror OSV NuGet, trzy projekty
lab/dtrack.sh findings    # nagrywa odpowiedzi API do fixtures/dtrack/
source lab/out/dtrack.env && AFTORY_LAB_DTRACK_URL=$DTRACK_URL AFTORY_LAB_DTRACK_KEY=$DTRACK_API_KEY \
  dotnet test tests/IntegrationTests --filter DependencyTrackTests
lab/dtrack.sh down
```

Sekrety są generowane i trafiają tylko do `lab/out/dtrack.env` (poza gitem). Za proxy z inspekcją TLS: `DTRACK_EXTRA_CA=/ścieżka/ca.pem lab/dtrack.sh up`. Przebieg 2026-12-03: b101 i b103 po jednym znalezisku GHSA-5crp-9r3c-p9vr (High, Newtonsoft.Json 12.0.3), b102 bez znalezisk, zgodnie z EXPECTED.md. Decyzje: [docs/37](../docs/37_DEPENDENCY_TRACK.md).

## Pipeline CI/CD (PSCP-041)

```bash
AFTORY_URL=http://localhost:8080 AFTORY_TOKEN=... lab/pipeline.sh
```

Wysyła do działającego Aftory to, co wysłałby pipeline Azure DevOps z szablonów `contracts/azure-devops/`: manifest (liczony z `out/*/publish`), rejestrację i SBOM każdego buildu, a potem zdarzenia wdrożenia dla węzłów a1, b1, b2 i c1. Wymaga produktu `lab-app` i źródła z rodzajem `pipeline`, którego zakres obejmuje instalacje labu. Wdrożenia są zapisywane jako zmiany, nigdy jako runtime. Decyzje: [docs/38](../docs/38_CICD_CONTRACT.md).

## Pomiar operatora bez agenta (PSCP-042)

```bash
lab/lab.sh measure                                          # Linux / macOS / WSL
powershell -ExecutionPolicy Bypass -File lab\lab.ps1 measure # Windows
```

Uruchamia b102 bezpośrednio na maszynie (port 9110, tylko 127.0.0.1), mierzy proces narzędziem `aftory-measure`, podmienia `LabApp.dll` z b101 bez restartu (stary plik przemianowany), mierzy ponownie, restartuje i mierzy trzeci raz. Wynik: `fixtures/measure/` (zdarzenia, `process.txt` z PID i czasem startu, `recognition.md`). Wymaga wcześniejszego `build`. Przebieg 2026-12-04 na Linuksie: b102; b102 do przeglądu z `LabApp.dll` w tym samym procesie; po restarcie unknown, zgodnie z EXPECTED.md. Decyzje: [docs/39](../docs/39_OPERATOR_MEASUREMENT.md).

## Collector SDK w procesie (PSCP-045)

```bash
lab/lab.sh collector                                          # Linux / macOS / WSL
powershell -ExecutionPolicy Bypass -File lab\lab.ps1 collector # Windows
```

Uruchamia b102 bezpośrednio na maszynie (port 9111, tylko 127.0.0.1) z prawdziwym Collector SDK w procesie. SDK wchodzi przez hook startowy .NET (`CollectorHook`, tylko w labie), więc aplikacja i tożsamości wydań z PSCP-002 zostają bez zmian; producent dodaje SDK jedną linią w `Program.cs` ([docs/41](../docs/41_COLLECTOR_SDK.md)). Lab nie ma uruchomionego Aftory, więc każde zdarzenie, które SDK wysłałoby, trafia do pliku. Kroki: obserwacja startowa, podmiana `LabApp.dll` z b101 bez restartu i następny heartbeat (co 10 s), restart. Wynik: `fixtures/collector/`. Przebieg 2026-12-04 na Linuksie (bash i pwsh): b102; b102 do przeglądu z `LabApp.dll`; po restarcie unknown, zgodnie z EXPECTED.md.

## Collector SDK dla JVM (PSCP-089)

```bash
lab/lab.sh java-build      # agent, trzy buildy z java/builds.json, manifesty, SBOM, SCA (JDK 11+, Maven; trivy opcjonalnie)
lab/lab.sh java            # buildy jako procesy JVM z agentem przeciw prawdziwemu Aftory (Docker dla PostgreSQL)
```

Aplikacja Java (`java/app`, serwer HTTP z JDK i Commons Text) w trzech buildach: b101 z Commons Text 1.9 (CVE-2022-42889), b102 z 1.10.0, b103 z 1.9 i tą samą etykietą 2.0.1 co b102. Krok `java` uruchamia `JavaCollectorTests`: polityka bez metody, start b102, heartbeat, podmiana `commons-text-1.10.0.jar` bez restartu, restart na mieszance, b103, opt-out. Wynik i zdarzenia wysłane przez agenta: `fixtures/java/collector/`. Przebieg 2026-12-15 na Linuksie z OpenJDK 21: 12 z 12 zgodnie z EXPECTED.md. Decyzje: [docs/58](../docs/58_COLLECTOR_SDK_JVM.md).

## Collector SDK dla Pythona (PSCP-106)

```bash
lab/lab.sh python-build    # trzy buildy z python/builds.json, każdy z własnym środowiskiem wirtualnym, i manifesty (Python 3.11+, PyPI)
lab/lab.sh python          # buildy pod Gunicornem z trzema procesami przeciw prawdziwemu Aftory (Docker dla PostgreSQL)
```

Aplikacja (`python/app`, strona z szablonu Jinja2) w trzech buildach: b101 z Jinja2 3.1.5 (CVE-2025-27516), b102 z 3.1.6, b103 z 3.1.5 i tą samą etykietą 2.0.1 co b102. Poza krokami znanymi z Javy: jedno zdarzenie na trzy procesy, przeładowanie serwera przez `HUP` i bytecode z innej wersji. Przebieg 2026-12-23 na Linuksie z Pythonem 3.13: 16 z 16 zgodnie z EXPECTED.md. Tylko bash, bo Gunicorn nie działa na Windows. MarkupSafe ma skompilowany plik, więc manifesty w `fixtures/python/releases` są dla Pythona 3.13 na Linuksie x86-64; na innym zbuduj je od nowa. Decyzje: [docs/86](../docs/86_COLLECTOR_SDK_PYTHON.md).

## Collector SDK dla Node.js (PSCP-107)

```bash
lab/lab.sh node-build      # cztery buildy z node/builds.json, w tym jeden bundle, i manifesty (Node.js 22+, rejestr npm)
lab/lab.sh node            # buildy jako klaster trzech procesów przeciw prawdziwemu Aftory (Docker dla PostgreSQL)
```

Aplikacja (`node/app`, klaster z `node:cluster`, CommonJS i moduły ES) w buildach: b101 z lodash 4.17.20 (CVE-2021-23337), b102 z 4.18.1, b103 z 4.17.20 i tą samą etykietą 2.0.1 co b102, b104 to b102 złożony esbuildem w jeden plik. Poza krokami znanymi z innych języków: wymiana procesów roboczych bez zatrzymania klastra, powrót do starszej wersji i bundle. Przebieg 2026-12-23 na Linuksie z Node.js 22: 20 z 20 zgodnie z EXPECTED.md. Tylko bash. b104 zawiera kod kolektora, więc jego manifest zmienia się razem z `src/CollectorNode`; wtedy uruchom `node-build` i `node` od nowa. Decyzje: [docs/87](../docs/87_COLLECTOR_SDK_NODE.md).

## Collector SDK dla C i C++ (PSCP-108)

```bash
lab/lab.sh native-build    # cztery buildy z native/builds.json, w tym jeden linkowany statycznie, i manifesty (CMake, C++17, nagłówki libcurl; pobiera lz4)
lab/lab.sh native          # buildy jako serwer z trzema procesami roboczymi przeciw prawdziwemu Aftory (Docker dla PostgreSQL)
```

Aplikacja (`native/app`, serwer w C++ z procesami z `fork`, własna biblioteka ładowana przez `dlopen`) w buildach: b101 z lz4 1.9.3 (CVE-2021-3520), b102 z 1.10.0, b103 z 1.9.3 i tą samą etykietą 2.0.1 co b102, b104 to b102 w jednym pliku. Poza krokami znanymi z innych języków: wymiana procesów roboczych przez `HUP`, powrót do starszej wersji i linkowanie statyczne. Przebieg 2026-12-23 na Ubuntu 24.04 z gcc 13: 20 z 20 zgodnie z EXPECTED.md. Tylko Linux. Skróty zależą od kompilatora, a `shopd` zawiera kod kolektora, więc na innej maszynie i po zmianie w `src/CollectorNative` uruchom oba kroki od nowa. Decyzje: [docs/88](../docs/88_COLLECTOR_SDK_NATIVE.md).

## Collector SDK dla PHP (PSCP-109)

```bash
lab/lab.sh php-build       # trzy buildy z php/builds.json i manifesty (PHP 8.2+, Composer, Packagist)
lab/lab.sh php             # buildy pod PHP-FPM z trzema procesami przeciw prawdziwemu Aftory (Docker dla PostgreSQL, Node.js jako serwer WWW)
```

Aplikacja (`php/app`, strona z szablonu Twig i proces kolejki) w buildach: b101 z Twig 3.13.0 (CVE-2024-45411), b102 z 3.32.1, b103 z 3.13.0 i tą samą etykietą 2.0.1 co b102. Poza krokami znanymi z innych języków: aktualizacja, którą OPcache widzi bez przeładowania, i proces kolejki zapomniany przy wdrożeniu. Wynik: [fixtures/php/collector/results.md](fixtures/php/collector/results.md). Tylko Linux. `tree:app` zawiera listę pakietów Composera z odciskiem `composer.json` kolektora; po jego zmianie uruchom oba kroki od nowa. Decyzje: [docs/89](../docs/89_COLLECTOR_SDK_PHP.md).

## Collector SDK dla Go i Rust (PSCP-110)

```bash
lab/lab.sh go-build && lab/lab.sh go         # Go 1.24+, moduły z proxy.golang.org
lab/lab.sh rust-build && lab/lab.sh rust     # Rust 1.85+, cel x86_64-unknown-linux-musl, musl-gcc, crates.io
```

Serwer WWW w jednym statycznym pliku `shopd` (`go/app`, `rust/app`) w buildach: b101 z podatną biblioteką (golang.org/x/text 0.3.7, CVE-2022-32149; regex 1.5.4, CVE-2022-24713), b102 z poprawioną, b103 z podatną i tą samą etykietą 2.0.1 co b102. Oba języki przechodzą te same kroki. Wyniki: [Go](fixtures/go/collector/results.md), [Rust](fixtures/rust/collector/results.md). Tylko Linux. Skróty zależą od kompilatora i zawierają kod kolektora, więc na innej maszynie i po jego zmianie uruchom build i przebieg od nowa. Decyzje: [docs/90](../docs/90_COLLECTOR_SDK_GO_RUST.md).

## Formaty SBOM: SPDX i CycloneDX XML (PSCP-060)

```bash
lab/lab.sh sbom-formats    # Syft i Trivy na buildzie Java b101 (po java-build): SPDX 2.3/2.2 JSON, tag-value, CycloneDX XML
```

Wynik w `fixtures/sbom-formats/` (wersje narzędzi w `TOOLS.txt`, przebieg 2026-12-15: Syft 1.57.2, Trivy 0.77.0) oraz skan Trivy samego SPDX, na którym testy sprawdzają dopasowanie ustaleń do komponentów. Narzędzia skanują z wnętrza katalogu builda, więc dokumenty nie zawierają lokalnych ścieżek. Decyzje: [docs/59](../docs/59_SBOM_FORMATS.md).

## Mały model lokalny na CPU (PSCP-094)

```bash
lab/lab.sh ollama          # Ollama w Dockerze na 127.0.0.1:11434, modele z AFTORY_LAB_OLLAMA_MODELS (domyślnie qwen2.5:0.5b,qwen2.5:1.5b)
```

Uruchamia kontener `aftory-lab-ollama` (`ollama/ollama:0.40.25`, modele w wolumenie `aftory-ollama`, nie w repozytorium), pobiera modele i uruchamia `LabOllamaTests`: test połączenia przez bramę AI dla adaptera Ollama i zgodnego z OpenAI oraz syntetyczny korpus `alert_explain`, `notice_draft` i `data_answer`. Wynik w `fixtures/ai/results.md` (warunki, czasy, przyjęte/odrzucone odpowiedzi; treści odpowiedzi nie są zapisywane). Około 25 minut na 4 rdzeniach dla obu modeli; nie uruchamiaj w tym czasie innych ciężkich zadań, bo zaburzą czasy. Wagi Qwen2.5 0.5B/1.5B: Apache-2.0. Decyzje i interpretacja: [docs/72](../docs/72_AI_ADAPTERS.md).

## E2E całego workflow (PSCP-044)

```bash
lab/lab.sh e2e                                          # Linux / macOS / WSL
powershell -ExecutionPolicy Bypass -File lab\lab.ps1 e2e # Windows
```

Prawdziwe Aftory na 127.0.0.1 (PostgreSQL w Dockerze), trzy buildy jako procesy na tej maszynie i każde wejście drogą producenta: `aftory-emit` (pipeline), Collector SDK w procesie (a1, b1, b2), `aftory-measure` z `aftory-emit event` (c1), d1 bez źródła, Dependency-Track żywy albo nagrany. Scenariusz: build, wdrożenie bez runtime, runtime, kampania, odmowy i awaria Dependency-Track, aktualizacja z podmianą plików bez restartu, wyjątek i zamknięcie, rollback, raporty. Wymaga wcześniejszego `build`; żywy Dependency-Track jak wyżej, z `AFTORY_LAB_DTRACK_URL` i `AFTORY_LAB_DTRACK_KEY`. Oczekiwania: [EXPECTED.md](EXPECTED.md#e2e-całego-workflow-pscp-044-zapisane-2026-12-08-przed-pierwszym-uruchomieniem-kroku-e2e), wynik: `fixtures/e2e/`, decyzje: [docs/46](../docs/46_LAB_E2E.md).

## Elementy

- **LabApp**: syntetyczna aplikacja ASP.NET Core, zależna od Newtonsoft.Json. Trzy warianty: b101 (1.4.0, Newtonsoft 12.0.3), b102 (1.4.1, 13.0.4), b103 (1.4.1 z innym kodem i z powrotem 12.0.3). Endpoint `/.well-known/aftory/runtime-manifest` (tylko gdy `LAB_RUNTIME_MANIFEST=true`) zwraca listę zestawów załadowanych w procesie.
- **LabTool**: `release-manifest` (tożsamość buildu z opublikowanych plików), `observe` (manifest węzła → zdarzenie), `match` (prototyp rozpoznania wydania, FR-042).
- **fixtures/**: wynik ostatniego przebiegu, wersjonowany w repo jako dane wejściowe dla PSCP-004 (kontrakty) i testów domenowych. Bez sekretów i bez ścieżek lokalnych.

## Wyniki

Przebieg 2026-12-01, .NET SDK 10.0.115, runtime .NET 10.0.15, Docker na Linuksie, oba skrypty (`lab.sh` i `lab.ps1` w PowerShell 7.7) z identycznym wynikiem. Wszystkie wyniki zgodne z EXPECTED.md.

| Węzeł | Build | Rozpoznanie | Zgodne z oczekiwaniem |
|---|---|---|---|
| a1 (A, prod) | b102 | lab-app-b102 | tak |
| b1 (B, prod) | b102 | lab-app-b102 | tak |
| b2 (B, prod) | b101 | lab-app-b101, instalacja B jest więc częściowo zaktualizowana | tak |
| c1 (C, test) | b103 | lab-app-b103, nie b102, mimo etykiety 1.4.1 | tak |
| d1 (D, prod) | b101 | brak obserwacji, unknown | tak |
| a1 po podmianie pliku bez restartu | b102 w pamięci, b101 na dysku | lab-app-b102 z flagą „needs review” dla `LabApp.dll` | tak |
| a1 po restarcie | mieszanka plików | unknown: żadne wydanie nie pasuje | tak |

SCA: GHSA-5crp-9r3c-p9vr (High) w b101 i b103, brak w b102. SBOM wskazuje Newtonsoft.Json 12.0.3 / 13.0.4 zgodnie z buildem.

## Wnioski ze spike'u (decyzje do potwierdzenia w PR)

1. **Tożsamość zestawu .NET = MVID, nie hash pliku.** MVID (Module Version ID) pochodzi z metadanych modułu już załadowanego do pamięci, więc podmiana pliku bez restartu go nie zmienia, a hash pliku tak. Odpowiada to wprost na otwartą kwestię z docs/09 („mechanizm identyfikacji procesu .NET i wymagane artefakty”). Proponowane: manifest wydania = lista zestawów z MVID i SHA-256; dopasowanie wydania wyłącznie po MVID wszystkich zestawów wydania; SHA-256 jako dowód pomocniczy i do wykrywania zmian na dysku.
2. **Buildy deterministyczne dają stabilne MVID.** Kolejne przebiegi `build` (bash i PowerShell) dały identyczne MVID dla tych samych wejść. Do potwierdzenia na Windows i przy innej wersji SDK w PSCP-042: inne SDK może dać inne MVID, więc manifest wydania trzeba liczyć z artefaktów faktycznie wydanych, nigdy przez ponowny build.
3. **Etykieta wersji nic nie rozstrzyga** (T-REG-01 w części lab): b102 i b103 to „1.4.1”, ale tylko b103 jest podatny.
4. **Podmiana bez restartu musi dawać review, nie fixed.** Proces nadal wykonuje stary kod; plik na dysku jest nowy. Proponowany kontrakt: `diskChangedSinceStartup` per artefakt i `processStartedAt` w zdarzeniu runtime.
5. **Identyfikator zdarzenia musi być per obserwacja.** Pierwsza wersja liczyła `eventId` z węzła i startu procesu; druga obserwacja tego samego procesu po podmianie pliku miałaby ten sam identyfikator z inną treścią, a docs/06 §4 traktuje to jako konflikt 409. Poprawione na węzeł + start procesu + czas obserwacji. Do uwzględnienia w kontrakcie zdarzeń (PSCP-004).
6. **Brak źródła to luka, nie wynik.** d1 nie wystawia manifestu: lab zapisuje to jako lukę („no runtime observation”), nigdy jako „not affected”.
7. **Zakres manifestu:** tylko zestawy z katalogu aplikacji, bez współdzielonego runtime .NET. Wersja runtime jest w zdarzeniu (`runtime`), ale nie wchodzi do dopasowania; podatności w samym runtime .NET wymagają osobnej decyzji (poza MVP lub osobny artefakt).

## Ograniczenia

- Kontenery Linux zamiast Windows/IIS. Pomiar procesu bez agenta (FR-073) jest w kroku `measure`, Collector SDK w kroku `collector`; na Windows uruchamia je `lab.ps1`. IIS nie był uruchamiany.
- Manifest wystawia sama aplikacja, bez uwierzytelnienia; to prototyp metody, którą w produkcie realizuje opcjonalny Collector SDK albo autoryzowany pomiar operatora. Zaufanie do źródła: PSCP-020/021.
- SCA z `dotnet list package --vulnerable` (GitHub Advisory Database przez NuGet). Rzeczywisty sync z Dependency-Track: niżej. Lokalny emitter zdarzeń CI/CD: `lab/pipeline.sh`, niżej.
- Pomiar obejmuje 5 węzłów; rozszerzenie do 20 syntetycznych instalacji dla reprodukcji PoC (docs/08 §2) zostanie zrobione przy fixtures rejestru instalacji (PSCP-012/013).
