<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 58. Collector SDK dla JVM (PSCP-089)

[← Raporty skanerów](57_SCANNER_REPORTS.md) · [Collector SDK dla .NET](41_COLLECTOR_SDK.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Zakres technologii](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) · [Laboratorium](../lab/README.md) · [Wspólna specyfikacja](85_COLLECTOR_SPEC.md) · [SDK dla Pythona](86_COLLECTOR_SDK_PYTHON.md) · [Formaty SBOM →](59_SBOM_FORMATS.md)

Status: zaimplementowane w PSCP-089, PR #61 (merge f751c30, 2026-12-15). Według ADR-026 to **natywna implementacja z testami w labie na Linuksie i JDK 21**, nie jeszcze zwalidowane wsparcie konkretnych środowisk (Tomcat, Spring Boot, Windows): te wymagają osobnych przebiegów (§7).

- **Wybór właściciela 2026-12-10:** druga technologia SDK to Java (JVM). Najpierw spike metody tożsamości w labie (§2), potem SDK.
- **AC PSCP-089:** tożsamość z SHA-256 JAR-ów faktycznie załadowanych (§2), lab jak PSCP-002 (§6, trzy buildy, SBOM, SCA, podmiana, restart), „wspierane” dopiero po testach (status wyżej, §7).
- **Bez zmian w regułach zaufania.** Backend nie ma osobnej ścieżki dla Javy: to zwykłe zdarzenie runtime (docs/26), rozpoznanie wydania jak dla plików bez MVID (docs/27), ten sam silnik węzła.

## 1. Integracja

Agent Java bez zależności poza JDK (Java 11+, jeden plik `aftory-collector.jar`, 33 KiB). Producent lub operator dodaje go do polecenia startu, aplikacja się nie zmienia:

```bash
export AFTORY_COLLECTOR_TOKEN=...            # poświadczenie źródła (rodzaj runtime); nigdy w pliku ani we właściwości
java -javaagent:aftory-collector.jar=aftory-collector.properties -jar app.jar
```

```properties
# aftory-collector.properties
enabled=true
endpoint=https://aftory.klient.example
installationExternalId=hospital-north-prod
nodeExternalId=web-01
heartbeatInterval=PT15M
```

Każde ustawienie można też podać jako `-Daftory.collector.<klucz>=...` (wygrywa z plikiem). Opcjonalne: `claimedReleaseExternalId`, `maxQueuedEvents` (10), `requestTimeout` (PT10S), `maxRetryDelay` (PT5M). Czasy jako ISO-8601 albo liczba sekund; heartbeat od 10 s do 24 h. Producent, który chce wbudować agenta w aplikację, może zamiast `-javaagent` dodać `Launcher-Agent-Class: aftory.collector.Agent` do manifestu swojego wykonywalnego JAR-a (JDK 9+). `AFTORY_COLLECTOR_DISABLED=true` wyłącza agenta na maszynie niezależnie od konfiguracji. Usunięcie: zdjąć `-javaagent` i odwołać poświadczenie albo źródło.

Stan agenta (`aftory.collector.AftoryCollector.current().status()`: ostatnia obserwacja, ostatnie dostarczenie, ostatni błąd, kolejka, porzucone) aplikacja może pokazać na własnej stronie zdrowia. Token nigdy nie trafia do logu, zdarzenia ani statusu. Logi idą do `java.util.logging`, logger `aftory.collector`.

## 2. Tożsamość: spike i wybrana metoda

Pytanie spike'u: co w działającej JVM odpowiada MVID z pamięci w .NET, czyli jak powiedzieć, które pliki JVM naprawdę wykonuje, a nie które leżą na dysku. Lab, Linux, OpenJDK 21, aplikacja `java -jar` z `Class-Path` w manifeście, 2026-12-15:

| Źródło | Co pokazuje | Wniosek |
|---|---|---|
| `java.class.path` i `Class-Path` manifestu | Listę zadeklarowaną przy starcie | Deklaracja, nie wykonanie |
| `/proc/<pid>/fd` | Wszystkie JAR-y z `Class-Path` otwarte od startu, także te, z których nic nie załadowano | „Otwarty” to nie „używany”; tylko Linux |
| `/proc/<pid>/maps` | Żadnego JAR-a (JDK nie mapuje ich do pamięci) | Bezużyteczne |
| `Instrumentation.getAllLoadedClasses()` → `CodeSource` | Dokładnie te JAR-y, z których załadowano choć jedną klasę; Commons Text pojawia się dopiero po pierwszym żądaniu | **To jest „faktycznie załadowane”** |

Wybrana metoda `collector-sdk-jvm-v1`:

1. **Które JAR-y.** Agent (więc jest `Instrumentation`) przy każdej obserwacji zbiera `CodeSource` wszystkich załadowanych klas. JAR z choć jedną klasą to `loaded: true`. JAR-y ścieżki klas bez załadowanych klas idą z `loaded: false`, tak jak niezaładowane zestawy w .NET: JVM ma je otwarte i załaduje z nich przy pierwszej potrzebie. Moduły JDK (`jrt:`) i katalogi klas są pomijane, sam agent też.
2. **Jaka zawartość.** W `premain`, zanim ruszy `main` aplikacji, agent otwiera każdy JAR ścieżki klas i modułów (także z `Class-Path` manifestu) i notuje, jak wyglądała ścieżka (inode, rozmiar, czas). Skrót SHA-256 liczy później, w swoim wątku, **przez ten sam uchwyt**, po czym go zamyka. Plik podmieniony na dysku po starcie nie zmienia więc raportowanego skrótu: to nadal plik, który JVM otworzyła. Analogia do MVID z pamięci.
3. **Podmiana bez restartu.** Ścieżka wskazuje teraz inny plik (inny inode, rozmiar albo czas) albo nic: `diskChangedSinceStartup: true` przy skrócie z chwili startu. Rozpoznanie daje `review_required` (docs/27), nigdy „zaktualizowane”.
4. **JAR spoza startowej ścieżki klas** (np. `WEB-INF/lib` aplikacji w kontenerze serwletów, wtyczka): skrót liczony przy pierwszej obserwacji, w której JVM ma już z niego klasę.
5. **Spring Boot** (`jar:nested:` i `jar:file:…!/BOOT-INF/lib/…`): raportowany jest zewnętrzny plik, ten na dysku, bo tylko on ma skrót, który manifest wydania może podać. Rozpoznane tylko w testach jednostkowych adresów, nie w labie (§7).

Czego metoda nie widzi: klasy generowane w locie i ładowane z bajtów (bez pliku), klasy z katalogów (`target/classes`, rozpakowany WAR bez JAR-ów). Aplikacja dostarczana tylko jako katalogi klas nie da obserwacji (`not_observed`), a Aftory zostaje przy tym, co wiedziało.

## 3. Manifest wydania

`aftory-emit manifest --kind jvm --release <id> --version <etykieta> --publish-dir <katalog>` liczy manifest z katalogu, z którego aplikacja startuje: każdy `*.jar` i `*.war` w dowolnej głębokości, nazwa pliku i SHA-256, bez MVID. Własny JAR agenta jest pomijany (rozpoznawany po `Premain-Class` w manifeście), tak jak pomija go agent. Dwa różne pliki o tej samej nazwie to błąd: Aftory dopasowuje artefakty po nazwie (docs/27), więc takie wydanie nigdy by się nie rozpoznało. Bez `--kind` nic się nie zmienia dla .NET.

Liczony z plików, które się dostarcza, nigdy z ponownego buildu. W labie jar jest odtwarzalny (`project.build.outputTimestamp`), więc ten sam build daje ten sam skrót, ale to cecha builda producenta, nie wymóg Aftory.

## 4. Polityka dowodów

Metoda `collector-sdk-jvm-v1` **nie jest** w domyślnej polityce (rewizja 0). Administrator dopisuje ją świadomie w polityce dowodów; do tego czasu zdarzenia agenta są zapisane, ale w kwarantannie (`method_not_in_policy`), a agent pisze ostrzeżenie w logu. Powód: ADR-026, wsparcie technologii jest „zwalidowane” dopiero po testach w środowisku klienta. Ekran źródła typu kolektor pokazuje fragment integracji dla .NET i dla JVM z tą informacją.

## 5. Zachowanie (jak w docs/41)

Opt-in (`enabled=true`) i opt-out operatora, błędna konfiguracja wyłącza zamiast przerywać (`not_enabled`, `opted_out`, `endpoint_invalid`, `token_missing`, `identity_invalid`, `heartbeat_invalid`, `setting_invalid`), http tylko do tej maszyny, bez danych logowania w adresie. Tylko wychodząco: `HttpURLConnection` bez przekierowań, ustawienia proxy z JVM. Jeden wątek demona o najniższym priorytecie; `premain` tylko otwiera pliki i startuje wątek. Kolejka z limitem (najstarsza wypada), ponowienia 2 s, 4 s, 8 s ... do 5 min z rozrzutem ±20%, `Retry-After` przy 429, odrzucenia 400/401/403/409/413/415 bez ponowień, zdarzenie ponad 1 MiB niewysyłane, kwarantanna w logu z powodami. `eventId` = `jvm-{węzeł}-{start procesu ms}-{czas obserwacji ms}` (skrót SHA-256, gdy dłuższy niż 128 znaków); `processStartedAt` z `ProcessHandle`, odczytany raz przy starcie.

## 6. Testy

- **Lab (T-SDK-01 dla JVM):** `lab/lab.sh java-build` buduje agenta i trzy buildy z [lab/java/builds.json](../lab/java/builds.json) (Commons Text 1.9 z CVE-2022-42889 i 1.10.0; b102 i b103 z tą samą etykietą), manifesty przez `aftory-emit`, SBOM CycloneDX 1.6 i SCA Trivy. `lab/lab.sh java` uruchamia je jako prawdziwe procesy JVM z agentem przeciw prawdziwemu Aftory (`JavaCollectorTests`, Kestrel na 127.0.0.1, PostgreSQL). Oczekiwania zapisane przed przebiegiem w [EXPECTED.md](../lab/EXPECTED.md). Przebieg 2026-12-15, Linux, OpenJDK 21.0.13: **12 z 12 zgodnych** ([wynik](../lab/fixtures/java/collector/results.md)): polityka bez metody → kwarantanna; start b102 przed pierwszym żądaniem → `verified_observation` b102 z Commons Text `loaded: false`; heartbeat → ten sam proces, nowe zdarzenie; podmiana Commons Text bez restartu → `review_required` b102 z `commons-text-1.10.0.jar`, aplikacja odpowiada; restart na mieszance → `unverified`, bez wydania; b103 → b103, nie b102 mimo etykiety 2.0.1; opt-out → nic nie wysłane, aplikacja działa.
- SCA labu poza oczekiwaniami: Trivy zgłasza też CVE-2025-48924 (Medium) w commons-lang3 we wszystkich trzech buildach (3.11 i 3.12.0, zależność Commons Text). Nie zmienia to żadnego wyniku rozpoznania.
- **Jednostkowe (JUnit 5, 46):** `src/CollectorJava/src/test`: ustawienia (opt-in, opt-out, token tylko ze zmiennej, adresy, zakresy), JAR-y (ścieżka klas, `Class-Path` manifestu, ścieżka modułów, podmiana przed i po pierwszym skrócie, JAR spoza startowej ścieżki, własny JAR pominięty, adresy `CodeSource` w tym Spring Boot), wysyłka na prawdziwym serwerze HTTP (dokładna treść zdarzenia, nagłówki, odrzucenia, brak przekierowań, 5xx, `Retry-After`, brak sieci, serwer, który nie odpowiada, kolejka, zbyt duże zdarzenie, kwarantanna w logu bez tokenu), agent bez opt-in nic nie startuje.
- **Zestaw zgodności** (PSCP-105, [docs/85](85_COLLECTOR_SPEC.md) §4): 33 wspólne scenariusze na aplikacji z `src/test/java/aftory/conformance`.
- **Kontrakt:** test kontraktowy sprawdza schematem każde zdarzenie, które agent wysłał w labie, i manifesty JVM; `contracts/fixtures/valid/ingest-collector-sdk-jvm.json` to prawdziwe zdarzenie startowe. **Emitter:** `EmitterTests` (manifest JVM bez agenta, odmowa przy dwóch plikach o jednej nazwie). **UI:** `Sources.test.tsx` (fragment JVM i metoda w polityce).
- **Bramka:** `scripts/check.sh` ma krok „Collector SDK for the JVM” (`mvn verify`, kompilacja dla Javy 11 z ostrzeżeniami jako błędami, testy, SBOM do `artifacts/sbom/java.cdx.json`). Bez JDK i Maven krok nie przechodzi; `--skip-java` (`-SkipJava`) pomija go jawnie. Przebieg 2026-12-15: 20 z 20 kroków (478 jednostkowych, 346 integracyjnych, 155 web, 46 JUnit).

## Narzut (pomiary 2026-12-15, Linux, OpenJDK 21.0.13, pojedyncze przebiegi)

| Co | Wynik |
|---|---|
| Rozmiar | `aftory-collector.jar` 33 KiB, bez zależności |
| Lab app b102, pamięć (RSS) po 12 s, 3 przebiegi | 53–54 MiB bez agenta, 62–63 MiB z agentem (ok. +9 MiB) |
| Lab app b102, gotowość do żądań | 168–191 ms bez agenta, 184–212 ms z agentem |
| Wątki, deskryptory plików | +1 wątek (`aftory-collector`), +3 deskryptory |
| Start (`premain`, tylko otwarcie plików) | 4 ms dla 3 JAR-ów, 38 ms dla 134 JAR-ów (45 MiB) |
| Pierwsza obserwacja (skróty) | 40 ms dla 3 JAR-ów (zimny JIT), 238 ms dla 134 JAR-ów; poza wątkiem aplikacji |
| Kolejne obserwacje (bez skrótów) | 0,05 ms dla 3 JAR-ów, 0,9 ms dla 134 JAR-ów, plus przegląd załadowanych klas |
| Zdarzenie | ok. 0,8 KB dla 3 JAR-ów |

## 7. Ograniczenia i co dalej

- **Uruchomione tylko na Linuksie z OpenJDK 21.** Kompilacja dla Javy 11 jest sprawdzana, ale nie uruchomiono agenta na JDK 11 ani 17, na Windows (`lab.ps1 java-build|java` jest, nieuruchomiony; Windows blokuje podmianę otwartego JAR-a, więc krok podmiany tam nie zajdzie) ani w Tomcat, Jetty, WildFly i Spring Boot. Zanim nazwiemy którekolwiek z nich wspieranym (ADR-026), potrzebny jest przebieg w labie z danym kontenerem.
- Manifest musi wymieniać wszystkie JAR-y wydania, a agent raportuje też JAR-y serwera aplikacji (np. `lib/` Tomcata). Dodatkowe pliki nie przeszkadzają w rozpoznaniu (docs/27), ale manifest wydania nie powinien ich zawierać.
- Dwa JAR-y o tej samej nazwie w jednym procesie (np. w dwóch aplikacjach w jednym Tomcacie): Aftory dopasowuje po nazwie i bierze pierwszy, więc wynik może być `unverified`. Jeden węzeł Aftory na aplikację.
- Każdy heartbeat to nowa obserwacja (domyślnie 96 na węzeł na dobę), kompaktowane po 90 dniach jak dla .NET (docs/48 §4).
- Agent nie jest publikowany w Maven Central. Prawo do osadzania SDK w aplikacjach klientów: [Community](../legal/AFTORY_COMMUNITY.md) §4 albo umowa komercyjna.
- Rotacja poświadczenia: zmiana zmiennej i restart aplikacji.
