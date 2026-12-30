# 15. Post-Release Intelligence Platform — kierunek i wymagania

Status: kierunek uzgodniony z właścicielem 2026-12-01, szczegóły implementacji i licencji do akceptacji w PR. Nie jest deklaracją gotowości produktu. [Wizja](01_PRODUCT_VISION.md) · [MVP](02_MVP_SCOPE.md) · [ADR](09_DECISIONS_RISKS.md) · [Licencje](14_LICENSING.md).

## 1. Produkt

Cztery perspektywy wspólnego modelu: Fleet (co działa i gdzie), Release (adopcja, wsparcie/EOL, zaległe aktualizacje, drift), Security (CVE, zasięg, kampanie), Evidence (źródła, świeżość, konflikty, planer). Produkt nie zastępuje SCA, CI/CD, dystrybucji, CRM lub ITSM. Nie redukować wcześniejszego MVP: jego zakres ma też wartość edukacyjną DevOps dla właściciela. Zachować bramkę G3, rygor dowodowy, wszystkie istniejące P0 oraz kontrolę kosztów. Role są funkcjonalne i mogą być łączone w małych zespołach.

## 2. Collector SDK

Pierwszy pakiet .NET, z możliwością integracji z ASP.NET Core/IIS i workerem. Dobrowolny opt-in przez producenta i zgodnie z warunkami klienta. Zdarzenie po starcie/restart, okresowy heartbeat, stabilne identyfikatory instalacji/węzła/źródła, build ID, zakres aktywnych artefaktów i digest, czas obserwacji i event ID. Wysyłka HTTPS wyłącznie do skonfigurowanego endpointu self-hosted; żadnego obowiązkowego telefonu do dostawcy. Scoped credential, rotacja, revocation, bounded retry/backoff, limity, timeout, bezpieczne logi i opt-out. Nie zbierać danych biznesowych, użytkowników, haseł ani niepowiązanych procesów. Brak zdalnych poleceń. SDK nie zastępuje alternatywnego API/importu/pomiaru operatorskiego ani niezależnej atestacji. Obserwacja niepełna, nieaktualna lub sprzeczna nie jest potwierdzeniem poprawki. Dodatkowe platformy po MVP. Prawa dystrybucji biblioteki w aplikacjach klientów uzgodnić przed wydaniem.

### 2.1. Zakres wsparcia technologicznego

Aftory jest platformą niezależną technologicznie, przeznaczoną do zarządzania cyklem życia wydań, bezpieczeństwem oraz weryfikacją stanu oprogramowania wdrożonego w rozproszonych środowiskach klientów. Obsługa poszczególnych technologii realizowana jest poprzez rozszerzalny system kolektorów, SDK, adapterów i otwartych kontraktów integracyjnych.

**Technology-agnostic core** (ADR-026): technologia, w której napisano Aftory, nie jest wymogiem wobec oprogramowania producenta. Rozróżniamy trzy poziomy: zgodność kontraktową (możliwość integracji), natywną implementację (narzędzie dostępne w kodzie) oraz zwalidowane wsparcie (testy na konkretnym środowisku i wersji). To nie są pojęcia zamienne.

#### Stan obecny — 2026-12-06

Stan na main `258c56c`, przed tą rewizją dokumentacji. Podstawa: DONE_TASKS (PSCP-010–025, 040–045), docs/27, 38, 39, 41 oraz kod emitera, pomiaru i SDK. Nie jest to deklaracja gotowości produkcyjnej.

| Obszar | Stan obecny | Ograniczenie |
|---|---|---|
| Product/Release Registry, Installed Base, Evidence, Exposure, Planner, kampanie | Zaimplementowane, model wspólny dla różnych technologii | Wiarygodność wyniku zależy od danych i dowodów; niesprawdzone jeszcze u prawdziwego klienta |
| Import SBOM | CycloneDX JSON 1.6/1.7; integracja Dependency-Track | Nie wymaga .NET w produkcie; nie oznacza obsługi wszystkich formatów |
| API/CSV i manifesty | Kontrakty niezależne od języka; artefakty z SHA-256, opcjonalnym MVID | Integracja własna innego runtime wymaga generatora i wiarygodnego pomiaru |
| Release recognition | MVID dla zestawów .NET; SHA-256 dla artefaktów bez MVID | Nie wystarcza sam hash pliku na dysku ani deklaracja wersji; brak potwierdzonego E2E dla innych runtime |
| Aftory Collector SDK | Biblioteka net10.0; start i heartbeat; testy na Linux/.NET 10 | Brak przebiegu Windows/IIS; .NET 8 i .NET Framework poza zakresem SDK MVP; brak publikacji NuGet |
| Aftory Measure | Pomiar działających procesów CLR przez ClrMD; lab Linux/.NET 10 | Windows/IIS i ścieżka .NET Framework przewidziane w kodzie, lecz niezwalidowane; nie mierzy Java/Node/Python itp. |
| Aftory Emitter | Generator manifestu zestawów .NET po publikacji; wysyłka manifestu, SBOM, wdrożeń i zdarzeń | Generator pomija natywne DLL i nie obsługuje innych runtime; szablony Azure DevOps przetestowane lokalnie, nie na rzeczywistym zewnętrznym pipeline |
| Java/JVM (PSCP-089, 2026-12-15) | Agent `aftory-collector.jar` (Java 11+): SHA-256 JAR-ów, z których JVM załadowała klasy, liczony przez uchwyt otwarty przy starcie; manifest `aftory-emit manifest --kind jvm`; lab z trzema buildami na prawdziwym Aftory 12/12 ([docs/58](58_COLLECTOR_SDK_JVM.md)) | Natywna implementacja, nie zwalidowane wsparcie: uruchomione tylko na Linuksie z OpenJDK 21, bez Tomcat/Spring Boot/Windows; metoda poza domyślną polityką dowodów |
| Python (PSCP-106, 2026-12-23) | Pakiet `aftory-collector` (Python 3.11+, bez zależności): skrót drzewa kodu aplikacji i każdego zainstalowanego pakietu, porównany z załadowanymi modułami i bytecode; manifest liczy ten sam pakiet; lab z Gunicornem na prawdziwym Aftory 16/16 ([docs/86](86_COLLECTOR_SDK_PYTHON.md)) | Natywna implementacja, nie zwalidowane wsparcie: tylko Linux i CPython, bez uWSGI, ASGI i Windows; metoda poza domyślną polityką dowodów |
| Node.js (PSCP-107, 2026-12-23) | Pakiet `aftory-collector` (Node.js 22+, bez zależności): skrót drzewa kodu aplikacji i każdego pakietu, porównany ze skrótem źródła, które trzyma V8; CommonJS, ESM, bundle i klaster; manifest liczy ten sam pakiet; lab na prawdziwym Aftory 20/20 ([docs/87](87_COLLECTOR_SDK_NODE.md)) | Natywna implementacja, nie zwalidowane wsparcie: tylko Linux, bez Windows, Deno, Bun i Yarn PnP; metoda poza domyślną polityką dowodów |
| C i C++ (PSCP-108 i PSCP-111, 2026-12-23) | Biblioteka `aftory_collector` (C11, C ABI; Linux z libcurl, Windows bez zależności): SHA-256 programu i bibliotek współdzielonych, porównane z tym, co jądro ma w pamięci procesu; manifest liczy `aftory-native-manifest`; lab z trzema procesami roboczymi na prawdziwym Aftory 20/20 ([docs/88](88_COLLECTOR_SDK_NATIVE.md)) | Natywna implementacja, nie zwalidowane wsparcie: Linux x86-64 z glibc i jeden komputer z Windows 11, bez Windows Server i usługi Windows; wersję biblioteki linkowanej statycznie zna tylko SBOM; metoda poza domyślną polityką dowodów |
| PHP (PSCP-109, 2026-12-23) | Pakiet Composer `aftory/collector` (PHP 8.2+, tylko rozszerzenie curl): skrót drzewa kodu aplikacji i każdego pakietu, porównany z tym, co OPcache skompilował; PHP-FPM i procesy CLI; manifest liczy ten sam pakiet; lab na prawdziwym Aftory ([docs/89](89_COLLECTOR_SDK_PHP.md)) | Natywna implementacja, nie zwalidowane wsparcie: tylko Linux, PHP-FPM i CLI, bez Apache mod_php, LiteSpeed, FrankenPHP i Windows; bez ruchu na stronie nie ma heartbeatu; metoda poza domyślną polityką dowodów |
| Go i Rust (PSCP-110, 2026-12-23) | Moduł Go z samej biblioteki standardowej i crate `aftory-collector`: SHA-256 uruchomionego pliku wykonywalnego, czytany przez uchwyt jądra; jeden statyczny plik, także w pustym kontenerze; manifest liczą `aftory-go-manifest` i `aftory-rust-manifest`; lab na prawdziwym Aftory ([docs/90](90_COLLECTOR_SDK_GO_RUST.md)) | Natywna implementacja, nie zwalidowane wsparcie: tylko Linux x86-64; o bibliotekach w środku pliku mówi tylko SBOM; metoda poza domyślną polityką dowodów |
| Inne technologie | Możliwość rejestracji produktu/importu i własnej integracji przez API | Brak dedykowanych kolektorów, generatorów manifestów i zwalidowanego przepływu runtime |

#### Zakres MVP (referencyjne wsparcie)

- .NET 10: opcjonalny Collector SDK, ASP.NET Core (w tym scenariusz Windows Server/IIS) i worker; pomiar operatorski .NET oraz manifest wydanych zestawów. IIS nie jest obowiązkowy: proces .NET może działać także bez IIS. Zweryfikowany lab Linux pozostaje punktem odniesienia; przeprowadzić rzeczywisty przebieg Windows/IIS przed deklaracją jego zwalidowanego wsparcia (FR-073/076–079, T-SDK-01–03 i PSCP-044).
- Import CSV, CycloneDX, Dependency-Track, API push, referencyjna integracja Azure DevOps; nie wymagamy wymiany istniejącego CI/CD producenta.
- Własne integracje innych technologii możliwe przez udokumentowane kontrakty i konfigurację źródła/metody. Nie obiecujemy natywnego ani zwalidowanego wsparcia tych technologii w MVP. Żadna deklaracja, deployment lub hash pliku na dysku nie jest samodzielnym dowodem runtime; brak danych pozostaje unknown/unverified.

#### Rozwój po MVP — P2, kierunki do walidacji

| Kierunek | Potencjalny zakres |
|---|---|
| Rozszerzenie .NET | Dodatkowe wspierane wersje .NET, środowiska Linux/Kestrel, kontenery, legacy .NET Framework — zależnie od potrzeb i wyników testów |
| Java/JVM | Manifest JAR/WAR, SDK lub pomiar aktywnych artefaktów (np. Spring Boot/Tomcat) |
| Node.js/TypeScript | Manifest paczek i buildu oraz SDK/adapter aktywnego runtime |
| Python i PHP | Odpowiednie manifesty, identyfikacja aktywnego kodu i zależności |
| Go, Rust, C/C++ i inne aplikacje natywne | Tożsamość uruchomionego artefaktu binarnego, metody pomiaru dopasowane do runtime |
| Kontenery i Kubernetes | Adaptery tożsamości obrazu, węzła/workloadu i faktycznie uruchomionej wersji; sam deployment nie potwierdza runtime |
| Dalsze CI/CD i monitoring | Kolejne adaptery do istniejących systemów producentów; odrębne zadania i decyzje |

Kolejność jest propozycją do walidacji popytu, kosztu i wiarygodności pomiaru, nie zatwierdzonym harmonogramem. Każde rozszerzenie wymaga osobnego ID, specyfikacji manifestu i metody, testów pozytywnych/negatywnych (aktualizacja, rollback, podmiana bez restartu tam, gdzie dotyczy, niepełny zakres i nieaktualny dowód), autoryzacji źródła i przeglądu bezpieczeństwa. Nie zmieniamy reguł zaufania w celu łatwiejszego wsparcia kolejnego stosu. Nie rozpoczynamy implementacji przed zamknięciem bramek MVP i decyzją właściciela.

Źródła: [DONE_TASKS](../DONE_TASKS.md), [rozpoznawanie](27_RELEASE_RECOGNITION.md), [emitter](38_CICD_CONTRACT.md), [Measure](39_OPERATOR_MEASUREMENT.md), [Collector](41_COLLECTOR_SDK.md), [kontrakty](../contracts/README.md).

### 2.2. Kolejne języki SDK (2026-12-23)

Właściciel zdecydował o rozszerzeniu SDK poza .NET i Javę. Dobór według trzech źródeł sprawdzonych 2026-12-23. Popularność języka nie jest dowodem popytu na SDK Aftory; tego nikt jeszcze nie zbadał.

| Kolejność | Język | TIOBE, grudzień 2026 | Inne źródła | Zadanie |
|---|---|---|---|---|
| 1 | Python | 1. miejsce, 22,49% | 2. na GitHubie; 58% w Stack Overflow 2026 | PSCP-106 |
| 2 | JavaScript i TypeScript (Node.js) | JavaScript 6., 2,72% | TypeScript 1. i JavaScript 3. na GitHubie; JavaScript 62%, TypeScript 43,8% w Stack Overflow | PSCP-107 |
| 3 | C i C++ | C 2., 12,13%; C++ 4., 8,04% | — | PSCP-108 |
| 4 | PHP | 10., 1,65% | 17,7% w Stack Overflow | PSCP-109 |
| 5 | Rust i Go | Rust 9., 1,69%; Go 13., 1,40% | Rust 18%, Go 16,5% w Stack Overflow | PSCP-110 |

Java (3.) i C# (5.) już mają SDK. Kotlin i Scala działają na JVM, a F# i nowy Visual Basic na .NET, więc mogą użyć istniejących SDK, ale nie było to sprawdzone. Pominięte: R, MATLAB, SQL, Scratch, Fortran i asembler, bo rzadko są językiem produktu instalowanego u klienta; Swift i Dart, bo dotyczą głównie aplikacji mobilnych, a Aftory mierzy węzły po stronie serwera. Perl i Delphi nie mają zadania; powrót, gdy zapyta o nie firma.

Najpierw PSCP-105 ([docs/85](85_COLLECTOR_SPEC.md)), bo bez wspólnego zestawu testów każdy SDK zachowywałby się trochę inaczej. Każdy język jest osobnym kodem do utrzymania, także w okresie wsparcia z PSCP-104.

Źródła: [TIOBE](https://www.tiobe.com/tiobe-index/), [Stack Overflow 2026 (TechRepublic)](https://www.techrepublic.com/article/news-stack-overflow-2026-javascript-rust-python/), [GitHub Octoverse 2026 (TechRepublic)](https://www.techrepublic.com/article/news-github-octoverse-2026-typescript-rust/).

## 3. Bieżące działanie

Operator ustala wspierane wydania, kanał, zalecany/minimalny build, EOL, termin i wyjątki. Worker lokalny oraz ocena na odczycie wykrywają nieaktualność danych, opóźnione aktualizacje, brak wsparcia, nieznane wersje, nieoczekiwaną rozbieżność węzłów, rollback. Planowany rollout może czasowo dopuszczać mieszane wersje. Dashboard pokazuje przyczyny, czas, zakres oraz drill-down do dowodu. Cykliczny raport z historią i eksportem podaje mianownik, stany unknown/stale, politykę i snapshot. Nie utożsamia EOL z CVE ani aktualnego wydania z bezpieczeństwem całego systemu. Bez konieczności aktywnej kampanii.

## 4. Dystrybucja i operacje

Self-hosted-first: Docker Compose, prosty onboarding, bez obowiązkowego hostingu dostawcy, healthcheck, TLS, sekrety, RBAC/OIDC, backup/restore, wersjonowane artefakty, migracje i upgrade/rollback. SaaS-ready: wspólny kod, izolacja, konfiguracja i kontrakty, nie równoległy deployment. SaaS tylko po odrębnej decyzji właściciela. Nadal obowiązuje ADR-013, lokalne testy bez CI/CD projektu. Community i komercyjne wydanie nie różnią się rygorem zabezpieczeń. Współczesny stack pozostaje okazją do rozwoju kompetencji DevOps, nie powodem do budowania zbędnych usług.

## 5. CRA — plan orientacyjny

Aktualny zakres, mapa luk i plan: [docs/77](77_CRA_SCOPE.md) (PSCP-057, 2026-12-23). Poniżej pierwotne założenia.

Źródło: [rozporządzenie (UE) 2024/2847](https://eur-lex.europa.eu/eli/reg/2024/2847/oj). Obowiązki raportowania z art. 14 stosuje się od 11.09.2026; zasadnicze wymagania od 11.12.2027. Ocenić zakres zastosowania do klientów i do samego Aftory. 
- Q1 2027: mapa obowiązków i luk, lab oraz kontrakty, kontakt z potencjalnymi klientami.
- Q2 2027: działający pionowy przepływ z SDK i Fleet Intelligence, benchmark oraz prototyp raportów.
- Q3 2027: self-hosted, publiczne wydanie, testy bezpieczeństwa i ciągłości.
- Q4 2027: zamknięcie zweryfikowanych luk priorytetowych przed 11.12.2027, przegląd prawny i komunikacja bez obietnic certyfikacji.

To orientacyjne cele, nie terminy gwarantowane ani nowe zobowiązania prawne. Funkcje wspierają identyfikację ekspozycji, obsługę podatności i ślad dowodowy; CRA nie wymaga zakupu Aftory ani konkretnej telemetrii. Pełne raportowanie organom wymaga osobnej specyfikacji.

## 6. Go-to-market i licencja

Cel: dostępna cenowo alternatywa dla niezależnych producentów .NET/Windows/on-prem i hybrydowych, z prostą instalacją i niezależnością od dystrybucji. Weryfikować przewagę kosztową na porównywalnych planach i TCO. Własny marketing inspirowany strategią komunikacji OpenBot: Afi, wyrazista marka, realne demo, publiczna dokumentacja, transparentny changelog, materiały edukacyjne i community. Nie kopiować designu, kodu, copy ani assetów. Strona PR #3 pozostaje odrębnym strumieniem. Nie zakładać płatnych kampanii lub automatycznej publikacji bez decyzji. Mierzyć ruch, zainteresowanie demo, instalacje Community, czas onboardingu, retencję i konwersję na płatny plan, bez nieuzgodnionego trackingu.

PolyForm Noncommercial pozostaje bez zmian. Planowana dodatkowa bezpłatna licencja komercyjna Community na 10 aktywnych instalacji jednej organizacji, docelowo bez limitu czasu; warunki do zatwierdzenia prawnego. Powyżej limitu licencja płatna. Uprawnienie udzielane ręcznie, bez paywalla. Szczegóły docs/14. Ceny hipotetyczne, nie publikować bez akceptacji.

## 7. Realizacja i bramki

PSCP-045–049: SDK i Fleet Intelligence. PSCP-056–058: dystrybucja self-hosted, CRA, uprawnienia. PSCP-076–078: marketing, benchmark, roadmapa. PSCP-079: rewizja dokumentacji. Zachować bramkę G3, zerową tolerancję fałszywego verified closure w uzgodnionych testach, testy T-SDK/T-FLEET/T-HOST i kontrolę kosztu integracji. Nie interpretować tych zadań jako wykonanych.

## Rozszerzenie P0 / NEXT 2026-12-18 — Continuous Vulnerability Intelligence & Customer Response

[docs/64](64_CONTINUOUS_VULNERABILITY_RESPONSE.md) / ADR-027 / PSCP-090–092 (FR-080–087, P0/MUST, decyzja właściciela: rozpocząć teraz 090 → 091 → 092, bez czekania na homelab). Cel: użyć aktualnych i historycznych SBOM oraz zarejestrowanej bazy instalacji również wtedy, gdy nie ma kolejnego builda/skanu. Monitorować nowe i zmienione advisory, generować wewnętrzne alerty 24/7 i automatycznie proponować komunikację do właściwych klientów. Zatwierdzenie treści, odbiorców i jawne zlecenie wysyłki przez człowieka to obowiązkowe bramki. Ustalenie nie jest dowodem runtime, a komunikacja nie jest potwierdzeniem poprawki. Nie wprowadzać do deklarowanego wsparcia/marketingu przed implementacją i weryfikacją.

## Rozszerzenie po MVP 2026-12-30: znane problemy, ścieżki aktualizacji, strategia poprawek

**Planowane, niezaimplementowane.** Etap M6, priorytet P1. Nie blokuje pierwszego publicznego wydania (PSCP-112). Nie wprowadzać do marketingu przed implementacją i weryfikacją.

| Kolejność | Obszar | Zadania | Pierwszy moment, gdy daje wartość |
|---|---|---|---|
| 1 | [Known Issue Intelligence](114_KNOWN_ISSUES.md) | PSCP-176–181, 183 | PSCP-177: lista klientów, których dotyczy błąd |
| 2 | [Upgrade Intelligence](115_UPGRADE_INTELLIGENCE.md) | PSCP-182, 184–188 | PSCP-185: ścieżka dla jednej instalacji |
| 3 | [Patch Strategy Engine](116_PATCH_STRATEGY.md) | PSCP-189–192 | PSCP-191: porównanie strategii na ekranie |

PSCP-182 (dane o środowisku) należy do drugiego obszaru, ale wyprzedza PSCP-183, bo warunki znanych problemów korzystają z tych samych danych.

**Wspólne zasady.** Jeden rejestr produktów, wydań, klientów, instalacji i dowodów. Cztery rodzaje danych rozróżnione wszędzie: potwierdzone, podane ręcznie, nieaktualne, nieznane. Wynik deterministyczny, z przyczyną i skrótem danych. Izolacja organizacji i uprawnienia do produktów od pierwszej migracji. Działanie bez internetu i bez LLM. PL i EN, istniejący design system, bez nowych pozycji w menu.

**Przyjęte uproszczenia.** Bez drugiego silnika wpływu, modułu kampanii i systemu zadań. Bez nowego rodzaju alertu. Bez adaptera Azure DevOps na start. Bez solvera w strategii. Bez nowej telemetrii. Gałąź to kanał, a obowiązkowy przystanek to zestaw zakazanych przejść.

**Punkty zatrzymania.** Po PSCP-179 i po PSCP-186 właściciel decyduje, czy iść dalej, na podstawie odzewu z PSCP-112. PSCP-188 można pominąć, jeśli nikt nie ma produktów zależnych.
