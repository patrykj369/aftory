# Oczekiwane wyniki laboratorium (zapisane przed uruchomieniem)

Zgodnie z docs/08 §2 wersje i oczekiwane wyniki zapisujemy przed testami. Ten plik powstał 2026-12-01 przed pierwszym `lab.sh observe` i nie jest poprawiany pod wynik. Rzeczywiste wyniki: `fixtures/recognition.md`, `fixtures/swap/*.md`, opis rozbieżności w [README](README.md#wyniki).

## Buildy

| Build | Etykieta | Newtonsoft.Json | Wariant | Oczekiwane SCA |
|---|---|---|---|---|
| lab-app-b101 | 1.4.0 | 12.0.3 | baseline | GHSA-5crp-9r3c-p9vr (High) |
| lab-app-b102 | 1.4.1 | 13.0.4 | baseline | brak znanych podatności |
| lab-app-b103 | 1.4.1 | 12.0.3 | hotfix (inny kod LabApp.dll) | GHSA-5crp-9r3c-p9vr (High) |

T-REG-01: b102 i b103 mają tę samą etykietę 1.4.1, ale różne MVID `LabApp.dll` i `Newtonsoft.Json.dll`. Muszą być dwoma odrębnymi wydaniami, a b103 jest podatny mimo „poprawionej” etykiety.

## Instalacje i oczekiwane rozpoznanie

| Instalacja | Węzeł | Uruchomiony build | Źródło runtime | Oczekiwane rozpoznanie |
|---|---|---|---|---|
| lab-cust-a-prod | a1 | b102 | manifest procesu | lab-app-b102 |
| lab-cust-b-prod | b1 | b102 | manifest procesu | lab-app-b102 |
| lab-cust-b-prod | b2 | b101 | manifest procesu | lab-app-b101 (instalacja częściowo zaktualizowana) |
| lab-cust-c-test | c1 | b103 | manifest procesu | lab-app-b103, nie b102 mimo etykiety 1.4.1 |
| lab-cust-d-prod | d1 | b101 | brak (nieuzgodnione źródło) | brak zdarzenia; stan pozostaje unknown, nigdy „not affected” |

## Podmiana pliku bez restartu (a1)

1. `LabApp.dll` z b101 nadpisuje plik na dysku a1, proces działa dalej. Oczekiwane: rozpoznane nadal b102 (MVID z pamięci procesu), z flagą `diskChangedSinceStartup` dla `LabApp.dll` i adnotacją „needs review”.
2. Po restarcie a1 ładuje `LabApp.dll` z b101 i `Newtonsoft.Json.dll` z b102. Oczekiwane: żadne zarejestrowane wydanie nie pasuje, wynik unknown. Hash pliku na dysku ani etykieta nie mogą tego rozstrzygnąć.

## Pomiar operatora bez agenta (PSCP-042, zapisane przed pierwszym uruchomieniem kroku `measure`)

Proces `LabApp.dll` z b102 uruchomiony wprost na maszynie (bez kontenera), mierzony jednorazowo przez `aftory-measure` (FR-073). Kolejność jak w podmianie powyżej.

1. Proces działa, po pierwszym żądaniu. Oczekiwane: lab-app-b102, wszystkie zestawy aplikacji z MVID z pamięci, bez współdzielonego frameworku .NET i ASP.NET Core.
2. `LabApp.dll` z b101 podstawiony na dysku (stary plik przemianowany, nie nadpisany), bez restartu. Oczekiwane: nadal lab-app-b102 z flagą `diskChangedSinceStartup` dla `LabApp.dll`; ten sam PID i ten sam czas startu procesu przed pomiarem i po nim, proces odpowiada na żądania.
3. Po restarcie. Oczekiwane: unknown (mieszanka plików), jak w punkcie 2 podmiany.

## Collector SDK w procesie (PSCP-045)

Ten sam b102 uruchomiony wprost na maszynie, z prawdziwym Collector SDK w procesie (hook startowy .NET, tylko w labie; aplikacja bez zmian). SDK obserwuje przy starcie i co 10 s, a każde wysłane zdarzenie trafia do pliku. Oczekiwania takie jak w pomiarze operatora, bo to ta sama metoda odczytu, tylko od środka procesu. Zapisane razem z pierwszym przebiegiem 2026-12-04 i z nim zgodne.

1. Obserwacja startowa. Oczekiwane: lab-app-b102; `Newtonsoft.Json.dll` jeszcze niezaładowany, więc z dysku z `loaded: false`.
2. `LabApp.dll` z b101 podstawiony bez restartu, następny heartbeat. Oczekiwane: nadal lab-app-b102 z flagą `diskChangedSinceStartup` dla `LabApp.dll` (do przeglądu).
3. Po restarcie. Oczekiwane: unknown (mieszanka plików).

## Czego ten lab nie dowodzi

- Kontenery Linux, nie Windows/IIS. Pomiar procesu .NET (FR-073) jest w kroku `measure`, Collector SDK w kroku `collector`; na Windows uruchamia je `lab.ps1 measure` i `lab.ps1 collector`. IIS nie był uruchamiany.
- W krokach `observe` i `swap` manifest wystawia sama aplikacja (prototyp metody Collector SDK; prawdziwe SDK jest w kroku `collector`). Uwierzytelnienie źródła, zakres i polityka zaufania to PSCP-020/021; tu nie ma uwierzytelnienia, port jest dostępny tylko z 127.0.0.1.
- SCA pochodzi z `dotnet list package --vulnerable` (baza GitHub Advisory przez NuGet). Dependency-Track jest w PSCP-040.

## E2E całego workflow (PSCP-044, zapisane 2026-12-08 przed pierwszym uruchomieniem kroku `e2e`)

Prawdziwe Aftory (API, PostgreSQL, zadania i outbox) nasłuchuje na 127.0.0.1. Prawdziwe buildy z `lab/out` działają jako procesy na tej maszynie. Wejścia idą tymi samymi drogami co u producenta: `aftory-emit` (kontrakt CI/CD), Collector SDK w procesie, `aftory-measure` z `aftory-emit event`, Dependency-Track (żywy z `lab/dtrack.sh`, albo nagrane odpowiedzi tego samego serwera, gdy żywego nie ma). Ocena podatności i zamknięcie kampanii to decyzje człowieka przez API, tak jak w UI.

Organizacja: produkt `lab-app`; klienci i instalacje z importu CSV, topologia potwierdzona przez klienta dla wszystkich czterech instalacji. Źródła:

| Źródło | Typ | Zakres | Uwagi |
|---|---|---|---|
| Pipeline | `pipeline` | instalacje A, B, C | brak zakresu dla D |
| Collector SDK | `collector`, runtime | węzły a1, b1, b2 | |
| Pomiar operatora | `other`, runtime | węzeł c1 | `aftory-measure` + `aftory-emit event` |
| d1 | — | — | brak uzgodnionego źródła |

### Kroki i oczekiwane wyniki (podatność GHSA-5crp-9r3c-p9vr)

1. **Build.** Pipeline rejestruje b101, b102 i b103 z manifestami liczonymi z `out/*/publish` oraz SBOM. Dependency-Track zwraca znalezisko w b101 i b103, w b102 nic. Security Manager zatwierdza ocenę: b101 i b103 `affected`, b102 `fixed`.
2. **Wdrożenie bez runtime.** Pipeline zgłasza wdrożenia a1=b102, b1=b102, b2=b101, c1=b103. Oczekiwane: żadna instalacja nie jest `fixed` (T-EV-01). Wdrożenie jest zmianą, nie dowodem tego, co działa.
3. **Runtime.** Procesy a1 i b1 (b102) oraz b2 (b101) startują z Collector SDK. c1 (b103) jest mierzony przez operatora. Oczekiwane:
   - A: `fixed`;
   - B: `affected`, bo b2 działa na b101 (częściowe wdrożenie);
   - C: `affected`, bo rozpoznany jest b103, nie b102, mimo etykiety 1.4.1;
   - D: nie `fixed` i nie `not_affected`, z luką `runtime_observation_missing` na d1.
4. **Kampania.** Kampania dla `lab-app` z celem b102 obejmuje cztery instalacje. Zamknięcie zweryfikowane jest odrzucone (422), blokują B, C i D.
5. **Jawne błędy synchronizacji.**
   - Pipeline próbuje zgłosić wdrożenie na d1, poza swoim zakresem. Oczekiwane: odmowa 403, widoczna jako ostatnia odmowa w zdrowiu źródła; d1 bez zmian.
   - Dependency-Track jest niedostępny podczas synchronizacji (tylko z nagranymi odpowiedziami). Oczekiwane: synchronizacja `failed` z błędem widocznym przy mapowaniu i w statusie integracji, znaleziska bez zmian. Po powrocie serwera synchronizacja jest znowu `imported`.
6. **Aktualizacja.**
   - b2: pipeline zgłasza wdrożenie b102, pliki b102 lądują na dysku bez restartu. Oczekiwane: następny heartbeat daje na b2 przegląd (`evidence_needs_review`), B nadal nie jest `fixed`. Po restarcie B jest `fixed`.
   - c1: wdrożenie b102, restart, nowy pomiar operatora. Oczekiwane: C `fixed`.
7. **Wyjątek i zamknięcie.** D dostaje wyjątek Security Managera (brak uzgodnionego źródła, ryzyko zaakceptowane do określonej daty). Oczekiwane: kampania zamknięta jako `closed_with_exceptions`, A, B i C zweryfikowane, D jako wyjątek. Stan techniczny D się nie zmienia.
8. **Rollback.** Pipeline zgłasza na a1 wdrożenie b101, a1 restartuje na b101. Oczekiwane: A `affected`; zamknięta kampania wymaga przeglądu, przegląd otwiera ją ponownie (`reopened`), a historia statusu zachowuje zamknięcie.
9. **Raporty.** Raport kampanii po rollbacku: JSON z SHA-256 zgodnym z pobranymi bajtami, A `affected`, B i C `fixed`, D nierozstrzygnięty. Raport floty: cztery instalacje, d1 jako luka (brak aktualnego dowodu), bez instalacji liczonej jako aktualna bez dowodu.

## Collector SDK dla JVM (PSCP-089, zapisane 2026-12-15 przed pierwszym uruchomieniem kroku `java`)

Trzy buildy aplikacji Java z [java/builds.json](java/builds.json), uruchamiane wprost na maszynie z agentem `aftory-collector.jar` (`-javaagent`), z heartbeat co 10 s, przeciw prawdziwemu Aftory (test `JavaCollectorTests`).

| Build | Etykieta | Commons Text | Wariant | Oczekiwane SCA |
|---|---|---|---|---|
| lab-java-b101 | 2.0.0 | 1.9 | baseline | CVE-2022-42889 (Critical) |
| lab-java-b102 | 2.0.1 | 1.10.0 | baseline | brak znanych podatności w Commons Text |
| lab-java-b103 | 2.0.1 | 1.9 | hotfix (inny `lab-java-app.jar`) | CVE-2022-42889 (Critical) |

T-REG-01 jak dla .NET: b102 i b103 mają tę samą etykietę, różne SHA-256 `lab-java-app.jar` i `commons-text-*.jar`. Ten sam build zbudowany dwa razy daje te same skróty (jar odtwarzalny).

1. **Start b102.** Oczekiwane: `verified_observation` lab-java-b102. Przed pierwszym żądaniem Commons Text nie jest jeszcze załadowany (`loaded: false`), ale jego skrót jest skrótem pliku otwartego przy starcie, więc wydanie i tak pasuje.
2. **Heartbeat.** Nowa obserwacja tego samego procesu, ten sam `processStartedAt`, inny `eventId`.
3. **Podmiana bez restartu.** `commons-text-1.10.0.jar` przemianowany, w jego miejsce plik z 1.9 pod tą samą nazwą. Oczekiwane: nadal lab-java-b102 (skrót pliku otwartego przy starcie), z `diskChangedSinceStartup` dla `commons-text-1.10.0.jar` i wynikiem `review_required`. Aplikacja odpowiada dalej.
4. **Restart na mieszance plików.** JVM ładuje teraz Commons Text 1.9 pod nazwą pliku z 1.10.0. Oczekiwane: żadne wydanie nie pasuje, wynik `unverified` (unknown), nigdy b102 ani b101.
5. **Start b103.** Oczekiwane: `verified_observation` lab-java-b103, nie b102 mimo etykiety 2.0.1.
6. **Bez metody w polityce.** Tenant bez `collector-sdk-jvm-v1` w polityce dowodów: zdarzenie w kwarantannie (`method_not_in_policy`), SDK zapisuje ostrzeżenie w logu, aplikacja działa.
7. **Opt-out.** `AFTORY_COLLECTOR_DISABLED=true`: agent niczego nie wysyła, aplikacja startuje normalnie.

## Collector SDK dla Pythona (PSCP-106, zapisane 2026-12-23 przed pierwszym uruchomieniem kroku `python`)

Trzy buildy aplikacji z [python/builds.json](python/builds.json), każdy z własnym środowiskiem wirtualnym, uruchamiane Gunicornem z trzema procesami roboczymi, z heartbeat co 10 s, przeciw prawdziwemu Aftory (test `PythonCollectorTests`). Kolektor startuje w `wsgi.py`, więc w każdym procesie roboczym osobno.

| Build | Etykieta | Jinja2 | Wariant | Znana podatność |
|---|---|---|---|---|
| lab-python-b101 | 2.0.0 | 3.1.5 | baseline | CVE-2025-27516 |
| lab-python-b102 | 2.0.1 | 3.1.6 | baseline | brak w Jinja2 |
| lab-python-b103 | 2.0.1 | 3.1.5 | hotfix (inny kod aplikacji) | CVE-2025-27516 |

T-REG-01 jak dla .NET: b102 i b103 mają tę samą etykietę, różne skróty `tree:app` i Jinja2.

1. **Start b102.** Oczekiwane: `verified_observation` lab-python-b102; dowód węzła to samo.
2. **Heartbeat trzech procesów.** Przez 25 s przychodzą dwa albo trzy zdarzenia, nie sześć i więcej: raportuje jeden proces. Ten sam `processStartedAt`, inny `eventId`.
3. **Podmiana bez restartu.** Pliki Jinja2 3.1.6 zastąpione plikami 3.1.5 w tym samym katalogu. Oczekiwane: nadal lab-python-b102 (skrót z chwili startu), `review_required` i oznaczony `tree:jinja2@3.1.6`. Aplikacja odpowiada dalej.
4. **Restart na mieszance plików.** Python ładuje Jinja2 3.1.5, a metadane pakietu mówią 3.1.6. Oczekiwane: żadne wydanie nie pasuje, `unverified`, nigdy b102 ani b101.
5. **Start b103.** Oczekiwane: `verified_observation` lab-python-b103, nie b102 mimo etykiety 2.0.1.
6. **Bez metody w polityce.** Zdarzenie w kwarantannie (`method_not_in_policy`), ostrzeżenie w logu aplikacji, aplikacja działa.
7. **Przeładowanie bez zatrzymania serwera.** Działa b102, na jego miejsce trafiają pliki b103 (aplikacja i Jinja2 z metadanymi), potem `HUP` do Gunicorna: serwer zostaje, procesy robocze są nowe. Oczekiwane: aplikacja odpowiada jako hotfix z Jinja2 3.1.5, a obserwacja to `verified_observation` lab-python-b103.
8. **Stary bytecode.** Źródła Jinja2 z 3.1.6, a w `__pycache__` bytecode z 3.1.5 z tą samą datą i rozmiarem źródła; Python wykonuje 3.1.5. Oczekiwane: nie b102, wynik `unverified`.
9. **Opt-out.** `AFTORY_COLLECTOR_DISABLED=true`: nic nie wychodzi, aplikacja działa.

## Collector SDK dla Node.js (PSCP-107, zapisane 2026-12-23 przed pierwszym uruchomieniem kroku `node`)

Buildy aplikacji z [node/builds.json](node/builds.json), uruchamiane jako klaster (`node:cluster`) z trzema procesami roboczymi, z heartbeat co 10 s, przeciw prawdziwemu Aftory (test `NodeCollectorTests`). Kolektor startuje w `worker.cjs`, więc w każdym procesie roboczym osobno. Aplikacja łączy CommonJS (lodash) i moduły ES (własna strona, nanoid).

| Build | Etykieta | lodash | Wariant | Znana podatność |
|---|---|---|---|---|
| lab-node-b101 | 2.0.0 | 4.17.20 | baseline | CVE-2021-23337 |
| lab-node-b102 | 2.0.1 | 4.18.1 | baseline | brak w `npm audit` z 2026-12-23 |
| lab-node-b103 | 2.0.1 | 4.17.20 | hotfix (inny kod aplikacji) | CVE-2021-23337 |
| lab-node-b104 | 2.0.1 | 4.18.1 | b102 złożony esbuildem w jeden plik | jak b102 |

T-REG-01 jak dla .NET: b102 i b103 mają tę samą etykietę, różne skróty `tree:app` i lodash.

1. **Start b102.** Oczekiwane: `verified_observation` lab-node-b102; dowód węzła to samo.
2. **Heartbeat trzech procesów.** Przez 25 s przychodzą dwa albo trzy zdarzenia: raportuje jeden proces. Ten sam `processStartedAt`, inny `eventId`.
3. **Podmiana bez restartu.** Pliki lodash 4.18.1 zastąpione plikami 4.17.20, `package.json` pakietu zostaje. Oczekiwane: nadal lab-node-b102 (skrót działającego kodu), `review_required` i oznaczony `tree:lodash@4.18.1`. Aplikacja odpowiada dalej z lodash 4.18.1.
4. **Restart na mieszance plików.** Node.js ładuje lodash 4.17.20, a `package.json` mówi 4.18.1. Oczekiwane: `unverified`, nigdy b102 ani b101.
5. **Start b103.** Oczekiwane: `verified_observation` lab-node-b103, nie b102 mimo etykiety 2.0.1.
6. **Bez metody w polityce.** Zdarzenie w kwarantannie (`method_not_in_policy`), ostrzeżenie w logu aplikacji, aplikacja działa.
7. **Wymiana procesów bez zatrzymania klastra.** Działa b102, na jego miejsce trafiają pliki b103, potem `SIGHUP`: proces główny zostaje, robocze są nowe. Oczekiwane: aplikacja odpowiada jako hotfix z lodash 4.17.20, a obserwacja to `verified_observation` lab-node-b103.
8. **Powrót do starszej wersji.** Po b102 na tym samym węźle startuje b101. Oczekiwane: `verified_observation` lab-node-b101, czyli powrót do wersji podatnej jest widoczny.
9. **Bundle.** Start b104. Oczekiwane: `verified_observation` lab-node-b104 i jeden artefakt `tree:app`.
10. **Opt-out.** `AFTORY_COLLECTOR_DISABLED=true`: nic nie wychodzi, aplikacja działa.

## Collector SDK dla C i C++ (PSCP-108, zapisane 2026-12-23 przed pierwszym uruchomieniem kroku `native`)

Buildy aplikacji z [native/builds.json](native/builds.json): serwer w C++ (`bin/shopd`, kolektor wbudowany), który tworzy przez `fork` trzy procesy robocze. Każdy z nich ładuje `lib/libshop.so`, a ta `lib/liblz4.so.1`. Heartbeat co 10 s, prawdziwe Aftory (test `NativeCollectorTests`).

Biblioteką z podatnością jest lz4, a nie zlib, jak w pierwszej wersji tej sekcji. Próba przed pierwszym uruchomieniem testu pokazała, że systemowy `libcurl`, z którego korzysta kolektor, ładuje systemowy `libz.so.1`, więc biblioteka o tej samej nazwie leżąca przy aplikacji i ładowana później przez `dlopen` nie zostaje użyta. To ograniczenie opisuje `docs/88_COLLECTOR_SDK_NATIVE.md`.

| Build | Etykieta | lz4 | Wariant | Znana podatność |
|---|---|---|---|---|
| lab-native-b101 | 2.0.0 | 1.9.3 | baseline | CVE-2021-3520 |
| lab-native-b102 | 2.0.1 | 1.10.0 | baseline | poprawiona |
| lab-native-b103 | 2.0.1 | 1.9.3 | hotfix (inna biblioteka aplikacji) | jak b101 |
| lab-native-b104 | 2.0.1 | 1.10.0 | b102 w jednym pliku, wszystko linkowane statycznie | jak b102 |

T-REG-01 jak dla .NET: b102 i b103 mają tę samą etykietę, różne skróty `libshop.so` i `liblz4.so.1`. `shopd` jest w b101, b102 i b103 ten sam.

1. **Start b102.** Oczekiwane: `verified_observation` lab-native-b102; dowód węzła to samo.
2. **Heartbeat trzech procesów.** Przez 25 s przychodzą dwa albo trzy zdarzenia: raportuje jeden proces. Ten sam `processStartedAt`, inny `eventId`.
3. **Podmiana bez restartu.** `liblz4.so.1` zastąpiona wersją 1.9.3. Oczekiwane: nadal lab-native-b102, `review_required` i oznaczona `liblz4.so.1`. Aplikacja odpowiada dalej z lz4 1.10.0.
4. **Restart na mieszance plików.** Biblioteka aplikacji z b102, lz4 1.9.3. Oczekiwane: `unverified`, nigdy b102 ani b101.
5. **Start b103.** Oczekiwane: `verified_observation` lab-native-b103, nie b102 mimo etykiety 2.0.1.
6. **Bez metody w polityce.** Zdarzenie w kwarantannie (`method_not_in_policy`), ostrzeżenie w logu aplikacji, aplikacja działa.
7. **Wymiana procesów bez zatrzymania serwera.** Działa b102, jego biblioteki zostają zastąpione bibliotekami b103, potem `SIGHUP`: serwer zostaje, procesy robocze są nowe. Oczekiwane: aplikacja odpowiada jako hotfix z lz4 1.9.3, a obserwacja to `verified_observation` lab-native-b103.
8. **Powrót do starszej wersji.** Po b102 na tym samym węźle startuje b101. Oczekiwane: `verified_observation` lab-native-b101.
9. **Linkowanie statyczne.** Start b104. Oczekiwane: `verified_observation` lab-native-b104 i jeden artefakt `shopd`; o lz4 w środku zdarzenie nie mówi.
10. **Opt-out.** `AFTORY_COLLECTOR_DISABLED=true`: nic nie wychodzi, aplikacja działa.

## Collector SDK dla C i C++ na Windows (PSCP-111, zapisane 2026-12-23 przed pierwszym nagraniem)

Aplikacja zestawu zgodności (`shop.exe`, `conformance.dll`, niezaładowana `lib/plugin.dll`) działa na prawdziwym Windows 11, a [native-windows/record.mjs](native-windows/record.mjs) nagrywa manifesty i zdarzenia, które wysłał kolektor. Test `WindowsCollectorTests` podaje je prawdziwemu Aftory. Zmienia w nich tylko czas: wszystkie daty przesuwa o tyle samo, żeby nagranie nie było przeterminowane. Wydania `lab-windows-w101` i `lab-windows-w102` różnią się biblioteką `conformance.dll`.

1. **Start w101.** Oczekiwane: `verified_observation` lab-windows-w101.
2. **Heartbeat.** To samo, ten sam `processStartedAt`, inny `eventId`.
3. **Podmiana biblioteki bez restartu**, przez zmianę nazwy starego pliku. Oczekiwane: nadal lab-windows-w101, `review_required` i oznaczona `conformance.dll`.
4. **Restart.** Oczekiwane: `verified_observation` lab-windows-w102.
5. **Start w101 w nowym katalogu.** Oczekiwane: `verified_observation` lab-windows-w101.
6. **Podmiana całego katalogu bez restartu.** Pod starą ścieżką leży w102, działa w101. Oczekiwane: lab-windows-w101, `review_required`, nigdy w102.
7. **Restart.** Oczekiwane: `verified_observation` lab-windows-w102.

## Collector SDK dla PHP (PSCP-109, zapisane 2026-12-23 przed pierwszym uruchomieniem kroku `php`)

Buildy aplikacji z [php/builds.json](php/builds.json): strona z szablonu Twig pod PHP-FPM z trzema procesami i proces kolejki w CLI z tego samego kodu. OPcache nie sprawdza plików (`opcache.validate_timestamps=0`), poza krokiem 7. Heartbeat co 10 s, odwiedzający co sekundę, prawdziwe Aftory (test `PhpCollectorTests`).

| Build | Etykieta | Twig | Wariant | Znana podatność |
|---|---|---|---|---|
| lab-php-b101 | 2.0.0 | 3.13.0 | baseline | CVE-2024-45411 |
| lab-php-b102 | 2.0.1 | 3.32.1 | baseline | poprawiona |
| lab-php-b103 | 2.0.1 | 3.13.0 | hotfix (zmieniony kod aplikacji) | jak b101 |

T-REG-01 jak dla .NET: b102 i b103 mają tę samą etykietę, różne skróty `tree:app` i inną wersję drzewa Twig.

1. **Start b102.** Oczekiwane: `verified_observation` lab-php-b102; dowód węzła to samo.
2. **Heartbeat.** Przez 25 s, przy trzech procesach i ruchu co sekundę, przychodzą dwa albo trzy zdarzenia. Ten sam `processStartedAt`, inny `eventId`.
3. **Podmiana bez przeładowania.** Wersja 3.13.0 rozpakowana na katalog pakietu Twig. Oczekiwane: nadal lab-php-b102, `review_required` i oznaczone `tree:twig+twig@v3.32.1`. Aplikacja odpowiada dalej z Twig 3.32.1.
   *Sprostowanie po pierwszym przebiegu (20 z 21, 2026-12-23):* pierwotnie katalog Twig był zastępowany w całości, razem z usunięciem starych plików. Obserwacja była zgodna z oczekiwaniem, ale strona przestała odpowiadać: autoloader Composera pyta dysk o plik klasy, zanim sięgnie do OPcache, a klas nowych w 3.32.1 na dysku już nie było. Błędne było założenie o PHP, nie wynik kolektora, więc zmienił się sposób podmiany; oczekiwania zostały te same.
4. **Przeładowanie na mieszance plików.** Oczekiwane: `unverified`, nigdy b102 ani b101. Aplikacja odpowiada z Twig 3.13.0.
5. **Start b103.** Oczekiwane: `verified_observation` lab-php-b103, nie b102 mimo etykiety 2.0.1.
6. **Bez metody w polityce.** Zdarzenie w kwarantannie (`method_not_in_policy`), ostrzeżenie w logu PHP-FPM, aplikacja działa.
7. **Podmiana, gdy OPcache sprawdza pliki.** Działa b102, jego pliki zostają zastąpione plikami b103, bez przeładowania. PHP wykonuje nowy kod od następnych żądań. Oczekiwane: aplikacja odpowiada jako hotfix z Twig 3.13.0, a obserwacja to `verified_observation` lab-php-b103.
8. **Zapomniany proces kolejki.** Działa b102 z procesem kolejki. Pliki zostają zastąpione plikami b103, a PHP-FPM przeładowany; kolejka nie. Oczekiwane: PHP-FPM `verified_observation` lab-php-b103, a kolejka `review_required` lab-php-b102, bo nadal wykonuje stary kod.
   *Drugi przebieg (20 z 21, 2026-12-23):* strony zostały przy lab-php-b102. PHP-FPM wystartował i przeładował się w tej samej sekundzie, a kolektor rozpoznawał przeładowanie tylko po czasie startu podanym w sekundach. Poprawiony został kolektor, nie oczekiwanie.
9. **Powrót do starszej wersji.** Po b102 na tym samym węźle startuje b101. Oczekiwane: `verified_observation` lab-php-b101.
10. **Opt-out.** `AFTORY_COLLECTOR_DISABLED=true`: nic nie wychodzi, aplikacja działa.

## Collector SDK dla Go i Rust (PSCP-110, zapisane 2026-12-23 przed pierwszym uruchomieniem kroków `go` i `rust`)

Buildy z [go/builds.json](go/builds.json) i [rust/builds.json](rust/builds.json): serwer WWW w jednym statycznym pliku `shopd`, z biblioteką i kolektorem w środku. Oba języki przechodzą te same kroki (test `SingleFileCollectorTests`). Heartbeat co 10 s, prawdziwe Aftory. `applicationDirectory` nie jest ustawione, więc wydaniem jest sam uruchomiony plik.

| Build | Etykieta | Go: golang.org/x/text | Rust: regex | Wariant | Znana podatność |
|---|---|---|---|---|---|
| b101 | 2.0.0 | 0.3.7 | 1.5.4 | baseline | CVE-2022-32149 (Go), CVE-2022-24713 (Rust) |
| b102 | 2.0.1 | 0.3.8 | 1.5.5 | baseline | poprawiona |
| b103 | 2.0.1 | 0.3.7 | 1.5.4 | hotfix | jak b101 |

T-REG-01 jak dla .NET: b102 i b103 mają tę samą etykietę i różne skróty `shopd`. Mieszanka plików z dwóch wydań nie jest możliwa, bo plik jest jeden.

1. **Start b102.** Oczekiwane: `verified_observation` b102 i jeden artefakt `shopd`; dowód węzła to samo.
2. **Heartbeat.** To samo, ten sam `processStartedAt`.
3. **Podmiana bez restartu.** `shopd` zastąpiony plikiem z b103. Oczekiwane: nadal b102, `review_required` i oznaczony `shopd`. Aplikacja odpowiada dalej jako b102.
4. **Restart.** Oczekiwane: `verified_observation` b103, nie b102 mimo etykiety 2.0.1. Aplikacja odpowiada jako hotfix.
5. **Podmiana przed pierwszą obserwacją.** b102 startuje, a zanim kolektor spojrzy, plik zostaje zastąpiony plikiem z b101. Oczekiwane: b102 z `review_required`, bo jądro trzyma uruchomiony plik; nigdy b101.
6. **Bez metody w polityce.** Zdarzenie w kwarantannie (`method_not_in_policy`), ostrzeżenie w logu aplikacji, aplikacja działa.
7. **Powrót do starszej wersji.** Po b102 na tym samym węźle startuje b101. Oczekiwane: `verified_observation` b101.
8. **Opt-out.** `AFTORY_COLLECTOR_DISABLED=true`: nic nie wychodzi, aplikacja działa.
