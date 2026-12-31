# 16. Rejestr decyzji PSCP-001 — start implementacji platformy

[← Decyzje i ryzyka](09_DECISIONS_RISKS.md) · [Indeks](../README.md) · [Backlog](../TO_DO_TASKS.md)

Status: **ADR-001–012 zaakceptowane przez właściciela 2026-12-01** (karta decyzji w wątku projektu). Właściciel praw i kontakt licencyjny są w `NOTICE.md` od 2026-12-23, więc PSCP-001 jest zamknięte. Dokument zbiera decyzje potrzebne do rozpoczęcia implementacji (PSCP-001) i przypisuje każdą otwartą kwestię z [docs/09 §3](09_DECISIONS_RISKS.md) do konkretnego zadania i momentu, w którym musi zostać rozstrzygnięta.

## 1. Zakres

| Element | Decyzja | Źródło | Status |
|---|---|---|---|
| Zakres MVP | Pionowy przepływ z docs/02 §3 (wydanie → ustalenie → instalacja → dowód → ocena → kampania → raport) oraz rozszerzenie MUST z docs/02 §6 (Collector SDK .NET, Fleet/Release Intelligence, self-hosted) | docs/02, ADR-021–023 | Przyjęte 2026-12-01 |
| Priorytety | Najpierw P0 w kolejności zależności z backlogu; P1/P2 dopiero po decyzji właściciela | AGENTS.md, TO_DO_TASKS.md | Przyjęte 2026-12-01 |
| Strona marketingowa | Zakończona na obecnym etapie (decyzja właściciela 2026-12-01); PR #3 czeka na akceptację i nie blokuje platformy | wiadomość właściciela 2026-12-01 | Przyjęte |

## 2. Status ADR po tej rewizji

| ADR | Temat | Status przed | Status po decyzji właściciela |
|---|---|---|---|
| ADR-001 | Segment: ISV on-premise/hybrydowi, .NET/Windows jako referencja | PROPOSED | ACCEPTED |
| ADR-002 | Brak własnego SCA i dystrybucji | PROPOSED | ACCEPTED |
| ADR-003 | Agent-optional, bez stałego agenta | PROPOSED | ACCEPTED (z rozszerzeniem ADR-022) |
| ADR-004 | Niezmienna tożsamość wydania i manifest | PROPOSED | ACCEPTED |
| ADR-005 | Dowody append-only, wynik pochodny, polityki wersjonowane | PROPOSED | ACCEPTED |
| ADR-006 | Modularny monolit .NET 10 / React + TS / PostgreSQL, EF Core, OIDC, Docker Compose | PROPOSED | **ACCEPTED 2026-11-28** (decyzja właściciela przed pracami nad stroną) |
| ADR-007 | Multi-tenant od początku, zamknięty pilot (część o pilocie wycofana 2026-12-23, §6d) | PROPOSED | ACCEPTED |
| ADR-008 | Evidence Gap Planner jako MUST, deterministyczny | PROPOSED | ACCEPTED |
| ADR-009 | Pierwsze integracje: lokalny kontrakt Azure DevOps, Dependency-Track, CSV/API | PROPOSED | ACCEPTED (wersje API potwierdza PSCP-002/040) |
| ADR-010 | Brak automatycznych napraw i wysyłki do klienta | PROPOSED | ACCEPTED |
| ADR-011 | Verified closure ≠ wyjątek ≠ status ticketu | PROPOSED | ACCEPTED |
| ADR-012 | UI English-first z i18n, dokumentacja po polsku | PROPOSED | ACCEPTED (polska wersja UI jako drugi język przez i18n, bez blokowania P0) |
| ADR-013–025 | Bez zmian | — | Bez zmian |

Statusy w [docs/09](09_DECISIONS_RISKS.md) zaktualizowano w tym samym PR. Odrzucenie lub zmiana któregokolwiek ADR wymaga rewizji powiązanych FR, testów i backlogu przed rozpoczęciem zadań, których dotyczy.

### Doprecyzowanie stosu (ADR-006)

Wersje przypinane w PSCP-003 i sprawdzane pod kątem wsparcia, licencji i podatności:

- .NET 10 (LTS), ASP.NET Core, EF Core 10 z dostawcą Npgsql (PostgreSQL License).
- PostgreSQL 17 w kontenerze (obraz oficjalny).
- React 19 + TypeScript + Vite, ten sam zestaw narzędzi co strona `web/site`, ale osobna aplikacja `src/Web`.
- Dostawca OIDC dla dev: Keycloak 26.8.2 (Apache-2.0) w profilu Compose `oidc`, wybrany przez właściciela 2026-12-01. Szczegóły i pozostałe decyzje tożsamości: [docs/17](17_IDENTITY_TENANCY.md).
- Brak Redis, brokera, Kubernetes i usług cloud. Kolejka i outbox w PostgreSQL (PSCP-006).

## 3. Marka

Nazwa Aftory (ADR-015), znak Aftermark, kanoniczna paleta i Afi Peak (ADR-017) są zatwierdzone. Interfejs platformy korzysta z tokenów z docs/11 w palecie Cobalt Blue (decyzja właściciela 2026-11-30). Afi w produkcie wyłącznie jako dyskretny pusty stan lub element edukacyjny; produkt nie dekoruje incydentów. Weryfikacja znaku towarowego i domeny: PSCP-073, przed publicznym użyciem.

## 4. Model wdrożenia i wydania

| Element | Decyzja | Status |
|---|---|---|
| Model wdrożenia | Self-hosted, jeden Docker Compose (ADR-023); bez hostingu dostawcy i bez SaaS | Przyjęte |
| Dostęp | Organizacje z zaproszenia, bez publicznej samodzielnej rejestracji; izolacja tenantów od pierwszej wersji (ADR-007) | Przyjęte 2026-12-01 |
| Bramki | G3 z docs/08 (poprawność i bezpieczeństwo) przed każdym wydaniem; G1, G2 i G5 wycofane 2026-12-23 (§6d) | Przyjęte |
| Dane | Wyłącznie syntetyczne lub laboratoryjne do PSCP-052; żadnych danych pracodawcy ani klientów bez zgód (R-11) | Przyjęte |
| Uprawnienie firmy | Ręczna weryfikacja: płatna umowa albo pisemna zgoda, a po publikacji także Community (docs/14) | Przyjęte |
| Bramka wydania i zestaw demo (PSCP-052) | Bramka G3, smoke test, zestaw demo na danych syntetycznych, usunięcie organizacji: [docs/50](50_RELEASE_GATE_DEMO.md) | Przyjęte |
| Usunięcie danych organizacji (PSCP-052) | `aftoryctl purge-tenant` usuwa całą organizację z historią dowodów i audytem (wymóg docs/02 §5); jedyny poza kompakcją sposób kasowania historii, tylko rolą właściciela bazy, nigdy pojedyncze zapisy; zostaje wiersz audytu platformy z liczbami | Do akceptacji w PR |

## 5. Przypisanie otwartych kwestii (docs/09 §3)

| Otwarta kwestia | Zadanie | Rozstrzygnąć przed | Odpowiada |
|---|---|---|---|
| Znak towarowy i domena Aftory | PSCP-073 | publicznym użyciem nazwy / publikacją strony | Właściciel |
| Szczegóły self-hosted: budżet, lokalizacja danych, retencja, backupy | PSCP-051, PSCP-056 | PSCP-052 | Właściciel + implementacja |
| Dostawca OIDC | PSCP-005 | **Rozstrzygnięte 2026-12-01:** Keycloak dla dev; u klienta jego IdP przez standardowy OIDC ([docs/17](17_IDENTITY_TENANCY.md)) | Właściciel |
| Mechanizm identyfikacji procesu .NET/IIS i wymagane artefakty | PSCP-002 (spike), PSCP-042 | PSCP-022. 2026-12-02: dopasowanie wydania po MVID wszystkich zestawów (SHA-256 dla plików bez MVID), algorytm `release-recognition-v1`, [docs/27](27_RELEASE_RECOGNITION.md). Pomiar na Windows/IIS: PSCP-042 | Implementacja |
| Mapowanie Dependency-Track → wydanie, świeżość assessments | PSCP-002, PSCP-040 | PSCP-014/015 | Implementacja, akceptacja właściciela |
| Progi zaufania, tolerancja czasu, polityka konfliktów, metoda offline | PSCP-020, PSCP-023 | PSCP-023. 2026-12-02: PSCP-020 zapisuje politykę jako rewizje z wartościami domyślnymi (24 h, 300 s, 60 min, [docs/25](25_EVIDENCE_SOURCES.md)). 2026-12-02: właściciel zaakceptował progi domyślne 24 h / 300 s / 60 min. 2026-12-02: PSCP-023 stosuje progi w silniku `node-engine-v1`; raport offline bez autoryzowanego pochodzenia pozostaje `unverified` i nigdy nie daje `fixed` ([docs/28](28_NODE_ENGINE.md)) | Właściciel (polityka) + implementacja |
| Polityka zatwierdzeń i wyjątków w małych zespołach, dostęp operatorów i eksport | PSCP-005, PSCP-034 | PSCP-034. **Częściowo rozstrzygnięte 2026-12-02:** Security Manager może zatwierdzać własne oceny, bez zasady czterech oczu ([docs/24](24_ASSESSMENTS.md)). Wyjątki (PSCP-034, [docs/35](35_CAMPAIGN_CLOSURE.md)): przyznaje Security Manager albo administrator, z powodem i terminem do 365 dni, bez drugiej osoby; do potwierdzenia przez właściciela. **Eksport rozstrzygnięty 2026-12-09:** viewer eksportuje wszystko, do czego ma dostęp (CSV ekspozycji, oryginały SBOM i ustaleń, raporty kampanii i floty); tworzenie raportów zostaje przy operatorze wzwyż. Wiążąca jest macierz ról generowana z kodu ([docs/47](47_THREAT_MODEL.md) §7) | Właściciel |
| Wersje i licencje bibliotek | PSCP-003 (lokalny raport licencji i SCA), każdy PR dodający zależność | każdym merge z nową zależnością | Implementacja, review w PR |
| Właściciel praw i noty w NOTICE.md | PSCP-001 | zamknięciem PSCP-001. **Rozstrzygnięte 2026-12-23:** Patryk Jabłoński, osoba fizyczna; kontakt w [NOTICE.md](../NOTICE.md) | Właściciel |
| Cennik, umowa, wsparcie, Community | PSCP-058 | pierwszym publicznym wydaniem. **Rozstrzygnięte 2026-12-24:** wersja 1.0 i ceny w [docs/79](79_COMMERCIAL_TERMS.md) (§6e) | Właściciel |
| Zakres CRA dla klientów i dla Aftory | PSCP-057 | **Opisane 2026-12-23** w [docs/77](77_CRA_SCOPE.md), bez przeglądu prawnego (§6d) | Właściciel |

## 6. Licencje

- `LICENSE.md` pozostaje niezmienionym tekstem PolyForm Noncommercial 1.0.0. Ta rewizja go nie dotyka.
- Każdy nowy plik własnego kodu otrzymuje nagłówek `SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0`; metadane pakietów (.csproj, package.json) podają ten identyfikator.
- `NOTICE.md`: linia `Required Notice` z właścicielem praw i kontaktem licencyjnym podanymi przez właściciela 2026-12-23.
- Przegląd licencji zależności: lokalny skrypt kontroli z PSCP-003 generuje listę licencji pakietów NuGet i npm; zależność o licencji copyleft lub niestandardowej wymaga decyzji w PR przed merge. Warunki komercyjne i Community: PSCP-058.

## 6a. Rozwój po MVP (decyzje właściciela 2026-12-10)

| Element | Decyzja |
|---|---|
| Sposób rozwoju | Bez stałego rytmu wydań: kolejne funkcje powstają jedna po drugiej (zadanie, PR, merge na prośbę właściciela), dopóki właściciel nie zbuduje homelaba. Paczka do instalacji przechodzi bramkę G3 z docs/50 §1. Bez CI/CD (ADR-013); od 2026-12-24 paczki buduje workflow na żądanie (ADR-037) |
| Powiadomienia wychodzące | Dopuszczone: webhook z serwera klienta (Teams, Slack, własny adres), włączany przez administratora. Zgodne z FR-029 („bez obowiązkowej wysyłki”): nadal opcjonalne, bez usługi dostawcy (PSCP-086) |
| KEV i EPSS | Mogą ustalać kolejność podatności i kampanii; nigdy nie zmieniają stanu bezpieczeństwa ani dowodu (PSCP-083) |
| Pakiet dowodów dla klienta | HTML, CSV i PDF (PSCP-084) |
| Druga technologia SDK | Java (JVM), wybór właściciela; najpierw spike metody tożsamości w labie, „wspierane” dopiero po testach (PSCP-089, ADR-026) |
| Mapowanie grup z IdP (PSCP-080, propozycja w PR do akceptacji) | Drugie, opcjonalne wejście do organizacji obok zaproszeń (FR-002 bez zmian dla organizacji bez mapowania). Reguły per organizacja, związane z issuerem; grupy tylko z tokenu ID; członkowie z zaproszenia nietknięci; ręczne odwołanie wygrywa z grupami; ostatni administrator chroniony. Szczegóły docs/17 §2b |
| Kilka workerów i ustawienia bazy (PSCP-082, propozycja w PR do akceptacji) | Liczba workerów to ustawienie operatora (`AFTORY_WORKERS`, domyślnie 1), bez wybierania lidera: oceny blokują swoje węzły i instalacje, zadania okresowe robi jeden worker naraz (docs/48 §5). Baza w Compose startuje z `deploy/postgres/aftory.conf`, operator zmienia ją w `local.conf` (docs/48 §5a). Test skali mierzy z trwałymi zapisami jak produkcja |
| KEV i EPSS z pliku (PSCP-083) | Dane per organizacja, wgrywa Administrator, domyślnie Aftory nic nie pobiera. Nowy plik zastępuje bieżące wartości, historia i oryginały zostają. Wpływ tylko na kolejność kampanii (`sort=priority`) i ocen wydania; aliasy CVE z wyników skanera liczą się do dopasowania, odpowiedź to mówi. Źródło (plik, data publikacji, data wgrania) przy każdej uporządkowanej liście. Szczegóły docs/51 |
| NVD, MSRC i odświeżanie KEV (PSCP-090, 2026-12-22) | Na polecenie właściciela worker czyta też NVD, MSRC i katalog KEV, wyłącznie jako całe publiczne pliki i po włączeniu przez operatora. Śledzone produkty (CPE) podaje operator; Aftory nie zgaduje CPE i nie porównuje po CPE pakietów z rejestrów. KEV z CISA nie zastępuje nowszego pliku administratora. EPSS nadal tylko z pliku. Szczegóły docs/68 §1 i §3a |
| VEX (PSCP-061) | Import i eksport per wydanie, OpenVEX 0.2.0 i CycloneDX 1.4–1.7. Stwierdzenie z importu to najwyżej szkic oceny do zatwierdzenia przez Security Managera (FR-035: niezaakceptowany VEX nic nie zamyka); otwarty szkic nie jest nadpisywany, sprzeczne stwierdzenia o jednej podatności są pomijane, produkty z dokumentu nie są dopasowywane (wydanie wybiera użytkownik). Eksport tylko zatwierdzonych ocen, deterministyczny, audytowany. Szczegóły docs/52 |
| Pakiet dowodów dla klienta (PSCP-084) | Migawka per klient z SHA-256, tylko do dopisywania: najnowsze 50 kampanii z instalacjami klienta, mianownik to wszystkie jego instalacje, instalacje bez kampanii jako nieocenione, unknown nigdy jako zweryfikowane. JSON, CSV, HTML i PDF z tych samych bajtów; PDF z własnego generatora z czcionką Inter (OFL), bez PDFsharp 6.5+ (AGPL) i QuestPDF (płatna powyżej progu). Tworzy Operator i wyżej, pobiera każda rola. Szczegóły docs/53 |
| Zegar zgłoszeń CRA (PSCP-085) | Sprawa na aktywnie wykorzystywaną podatność: czas uzyskania wiedzy podaje człowiek (KEV tylko podpowiada), terminy 24 h i 72 h od wiedzy, 14 dni od pierwszego środka naprawczego, liczy się pierwszy krok danego typu. Ślad tylko do dopisywania, poprawka czasu wiedzy to nowy krok z uzasadnieniem. Zapisują Security Manager i Administrator, czyta każda rola. Bez wysyłki do ENISA/CSIRT i bez deklaracji zgodności; zakresu prawnego nie rozstrzyga (PSCP-057 otwarte). Szczegóły docs/54 |
| Powiadomienia webhook (PSCP-086) | Webhooki organizacji (Slack, Teams, własny odbiorca) włącza administrator; dokąd serwer może wysyłać, decyduje operator listą hostów w `.env` (`AFTORY_WEBHOOK_HOSTS`, domyślnie pusta), jak przy Dependency-Track. Tematy: alarmy organizacji (ciche i zawodzące źródła, Dependency-Track do poprawy, zadania bez prób, bliskie i minione terminy CRA), wyniki wygasające w 7 dni, nowe raporty. Raz na zmianę stanu; treść bez nazw, hostów i identyfikatorów podatności, tylko kody, liczby, UUID i link do Aftory. Podpis HMAC-SHA256 ze znacznikiem czasu, do 8 prób, 4xx bez ponowień, ręczne ponowienie. Alarmy instancji zostają przy monitoringu operatora. Bez e-maila. Szczegóły docs/55 |
| Tokeny API użytkowników (PSCP-087) | Osobisty token `aft_pat_…` dla skryptów, wydaje go każdy członek dla siebie w jednej organizacji. Tylko odczyt: ścieżki GET organizacji, z bieżącymi rolami właściciela (zmiana roli działa od razu), nigdy zarządzanie tokenami ani profil. Zawsze wygasa (7, 30, 90, 180 lub 365 dni, domyślnie 90), do 10 aktywnych na osobę, przechowywany jako SHA-256. Odwołuje właściciel albo administrator; koniec członkostwa odwołuje tokeny na stałe. Każde użycie (`api_token.used`) i każda odmowa w audycie. Zakres `read` jako jedyny; zapis przez token to osobna decyzja. Szczegóły docs/56 |
| Raporty skanerów (PSCP-088) | Import ustaleń przyjmuje raporty Trivy JSON, Grype JSON, OSV-Scanner JSON i SARIF 2.1.0 (`?format=`). Oryginał zapisany bajt w bajt, worker tylko tłumaczy na findings import v1 i dalej działa ten sam walidator. Bez oceny, stanu naprawy ani VEX z raportu; wyciszenia w skanerze nic nie znaczą. Klucz idempotencji: `?importId=` albo format + 16 znaków SHA-256. SARIF: tylko wyniki o podatnym pakiecie, reszta liczona jako pominięta; podatność bez pakietu to błąd; jeden skaner na plik. Bez czasu w raporcie czas skanu = przyjęcie pliku. Szczegóły docs/57 |
| Collector SDK dla JVM (PSCP-089) | Spike w labie: tylko `Instrumentation` (klasy załadowane → `CodeSource`) mówi, z których JAR-ów JVM wykonuje kod; `/proc/fd` pokazuje też nieużywane, `maps` nic. Tożsamość JAR-a = SHA-256 pliku otwartego w `premain`, liczony przez ten sam uchwyt, więc podmiana po starcie daje `diskChangedSinceStartup` i przegląd, nie nowy skrót. Agent Java bez zależności (Java 11+), metoda `collector-sdk-jvm-v1` poza domyślną polityką dowodów: administrator dopisuje ją świadomie (ADR-026). Manifest `aftory-emit manifest --kind jvm`. Spring Boot: raportowany zewnętrzny JAR. Bez zmian reguł rozpoznania i backendu. Szczegóły docs/58 |
| SPDX i CycloneDX XML (PSCP-060, zaakceptowane merge PR #62) | Format SBOM wyłącznie z media type (FR-014 „jawnie”): `application/vnd.cyclonedx+xml`, `application/spdx+json`, `text/spdx`; `application/json` zostaje CycloneDX JSON. Walidacja oficjalnymi schematami offline (XSD CycloneDX 1.6/1.7, SPDX 2.2/2.3 JSON Schema, CC-BY-3.0); tag-value tłumaczony na JSON i sprawdzany tym samym schematem, nieznany tag = odrzucenie z linią, snippety tylko w JSON. SPDX 3.0 odrzucony. Komponenty = pakiety bez opisywanego pakietu (podmiot), purl z `externalRefs`. XML bez DTD i resolvera. Szczegóły docs/59 |
| Podpisane raporty offline (PSCP-062, zaakceptowane merge PR #63) | ECDSA P-256/SHA-256 (P1363), klucz publiczny rejestruje Administrator dla źródła z `offline-runtime`, id klucza nadaje Aftory i jest częścią podpisu; klucz prywatny tylko u operatora (`aftory-measure keygen`). Wgrywa Administrator, Security Manager lub Operator. Rotacja: wycofanie z okresem 0–90 dni (domyślnie 30); unieważnienie nieodwracalne i odbiera dowód wszystkim podpisanym obserwacjom. Replay = idempotencja `eventId`. Czy raport się liczy, decyduje przełącznik polityki `signedOfflineReports` (domyślnie wyłączony) w chwili oceny. Szczegóły docs/60 |
| Adapter Jira i kontrakt GitHub Actions (PSCP-063, zaakceptowane merge PR #64) | Jedna witryna Jira i jeden projekt na organizację, adres tylko z listy operatora `Jira:AllowedBaseUrls` (pusta = wyłączone). Cloud (e-mail + token API) i Data Center 8.14+ (osobisty token), REST API v2. Zgłoszenie powstaje lub jest wiązane po kluczu tylko na prośbę osoby (Administrator, Security Manager, Operator), idempotentnie po etykiecie `aftory-task-{id}`; status jest tylko odczytywany (co 15–1440 min, domyślnie 30) i pokazywany przy zadaniu. Zamknięcie w Jira niczego nie zamyka; flaga `jiraDoneTaskOpen`. Odłączenie z powodem, historia tylko dopisywana. GitHub Actions: tylko opis kontraktu `aftory-emit` (emitter przyjmuje `job.status`), bez pliku workflow; wykonywalny przykład po odrębnej zgodzie. Nie testowano z prawdziwą Jira. Szczegóły docs/61 |
| Synchronizacja CRM/ITSM i odkrywanie wydań (PSCP-064, zaakceptowane merge PR #65) | Bez adaptera dostawcy (wybór właściciela 2026-12-16): CRM/ITSM wysyła kontrakt CSV v1 bazy instalacji przez poświadczenie źródła z rodzajem `installed-base` na `POST /api/v1/integration/installed-base`; każde wysłanie to podgląd importu, identyczne pliki zwracają ten sam import. Tożsamość tylko po identyfikatorze zewnętrznym. Zatwierdza osoba, chyba że Administrator włączy `applyInstalledBase` (tylko podgląd bez błędów). Odkrywanie wydań: buildy z nieznanym rozpoznaniem grupowane po odcisku artefaktów, z najbliższym wydaniem; wydanie rejestruje zawsze osoba. Szczegóły docs/62 |
| Design system w aplikacji, etap 1 (PSCP-070/071, zaakceptowane, PR #66 scalony 2026-12-17) | Pięć tonów stanów z własną ikoną i stylem ramki (verified, affected, review, unknown, info), `affected` najmocniejszy; znaczenie zamiast dawnego „mocnego” znacznika dla różnych rzeczy. Nawigacja w grupach (Produkty i flota, Bezpieczeństwo, Źródła dowodów, Organizacja), bez wyłączonej pozycji „Dowody”. Na telefonie menu pod przyciskiem. Kontrast tokenów testowany automatycznie. Na prośbę właściciela dopasowanie do systemów enterprise (Carbon, Atlassian, Fluent, Primer): jedna skala typografii i odstępów, kontrolki 32 px, tabele z nagłówkiem na tle i wyróżnieniem wiersza, menu konta za awatarem, pasek statystyk, treść do 1440 px. Treść i kolejność sekcji bez zmian. Szczegóły docs/63 |
| Design system w aplikacji, etap 2 (PSCP-071, propozycja w PR do akceptacji) | Formularze dodawania zwinięte pod jednym przyciskiem (natywne details/summary), bez ramki w ramce; liczby w przeglądzie z mianownikiem („2 z 4”). Treść, uprawnienia i kolejność sekcji bez zmian. Etap 3 w tym samym PR: jedna karta metryki (`MetricStrip`) z mianownikiem i czasem danych, zero wyciszone, liczba wymagająca człowieka z paskiem w kolorze stanu, bez procentów; przegląd i zamknięcie kampanii. Etap 4: audyt klawiatury, reduced motion, Afi w małych rozmiarach i zawijania przy 320 px, poprawki fokusu pól daty i szerokości strony; PSCP-070/071 przeniesione do DONE. Szczegóły docs/63 §5–§7 |
| Afi z jednego źródła i karty social (PSCP-074, PR #68) | `assets/mascot/afi.json` jest jedynym źródłem sylwetki i 8 min; SVG, strona i aplikacja z niego. Paleta kanoniczna plików w `assets/` bez zmian (decyzja z docs/10 nadal otwarta), obok eksport Cobalt Blue. Trzy karty PL/EN bez publikacji. docs/65 |
| Nazwa, znak i domena (PSCP-073, PR #68) | Brak znaku „Aftory” w EUIPO, UPRP i USPTO; najbliżej CRAFTORY (kl. 9, 18, 35, wyroby skórzane) i firma Aftora (bez znaku). aftory.com zajęta (parking), .pl/.dev/.io/.app i inne prawdopodobnie wolne. Otwarte dla właściciela: WIPO i TMview, zgłoszenie znaku, zakup domeny. docs/64 |
| Gotowość strony (PSCP-072, PR #68) | Dodana informacja o prywatności, poprawiona strona licencji na telefonie, integracje opisane zgodnie z obecną wersją. Publikacja po: pierwszym wydaniu (repo jest już publiczne), domenie, NOTICE, pomiarze GPU i zgodzie właściciela. docs/66 |

Kolejność funkcji: backlog, sekcja „M6 — rozwój po MVP”.

## 6b. Decyzja właściciela 2026-12-18 — priorytet P0 / NEXT

W odpowiedzi na potrzebę monitorowania podatności 24/7 dla znanych SBOM i zautomatyzowanego przygotowania komunikatów klientom: ADR-027 ([docs/09](09_DECISIONS_RISKS.md)), [specyfikacja docs/64](64_CONTINUOUS_VULNERABILITY_RESPONSE.md), FR-080–087 i PSCP-090–092. Po pierwotnej propozycji P1 w PR #69 właściciel polecił przenieść całość na początek kolejki implementacyjnej jako najważniejszy temat teraz: P0 / NEXT, PSCP-090 → 091 → 092. Nie uzależniać rozpoczęcia prac lokalnych od homelabu, zachować wszystkie dotychczasowe P0 i bramkę wydania G3. Istniejący Dependency-Track/SCA, ekspozycja, webhooki i kampanie pozostają podstawą. Do akceptacji szczegóły progu ryzyka, interwału, bramek e-mail/SMS, uprawnień i źródeł; bez automatycznych napraw i bez wysyłki klientowi przed zatwierdzeniem rewizji i jawnym zleceniem wysyłki przez człowieka. Bez zmian w statusie implementacji, kosztach i infrastrukturze; ADR-010/FR-062 nadal obowiązują w dotychczasowym zakresie; PSCP-092 rozszerza je tylko o wysyłkę po zatwierdzeniu i odrębnym jawnym zleceniu człowieka.

## 6c. Decyzja właściciela 2026-12-18 — AI & LLM Integration (P0 / NEXT)

Właściciel zatwierdził kierunek opcjonalnego, niezależnego od dostawcy wsparcia AI, szczególnie lokalnych LLM-ów, oraz polecił dopisać kolejne zadania do P0. ADR-028, [docs/67](67_AI_LLM_INTEGRATION.md), FR-088–100, PSCP-093–098 bezpośrednio po 090–092. Preferencja Local only, możliwość własnych zewnętrznych dostawców (BYOK) po świadomej decyzji organizacji, Disabled domyślnie. AI ma wspierać wiele modułów, nie zastępować reguł technicznych ani człowieka: analiza opisów, szkice komunikatów, kontekstowy odczyt, raporty i sugestie. Nie uchylać żadnego istniejącego P0, reguł dowodów, bramki wydania G3, ADR-013 ani zatwierdzania i osobnego zlecenia wysyłki według ADR-027. Bez samodzielnej realizacji działań, obowiązkowego cloud, płatnej usługi i nowych workflow. Polityka bezpieczeństwa, wersje dostawców, limity i retencja oraz pomiar sprzętu do akceptacji w PR implementacyjnych; priorytet nie oznacza wdrożenia ani obowiązku włączenia AI w organizacji.

## 6d. Decyzje właściciela 2026-12-23

| Temat | Decyzja | Skutek |
|---|---|---|
| Wywiady z firmami (PSCP-053) | Usunięte z backlogu | Bramki G1 i G2 nie są prowadzone. Nie są zaliczone: popyt i gotowość firm do udostępnienia danych pozostają niezbadane, a dokumenty nie mogą twierdzić inaczej. G3 bez zmian; G4 i G5 zmienia następny wiersz |
| Pilotaże u firm (PSCP-055) | Usunięte z backlogu i dokumentacji. Aftory wychodzi na rynek publicznym wydaniem, właściciel robi marketing i obserwuje, czy firmy się odzywają | Zadanie PSCP-112 zamiast PSCP-055. Bramka G5 (płatne pilotaże) i retrospekcje u firm z G4 nie są prowadzone i nie są zaliczone; z G4 zostaje porównanie z konkurencją (PSCP-054). Wariant pilotażowy znika z projektu umowy. Zostają bramka G3 przed wydaniem, zestaw demo i usuwanie organizacji ([docs/50](50_RELEASE_GATE_DEMO.md)) |
| Pilnowanie płatnych licencji | Plik licencji i łagodna blokada (karta decyzji) | ADR-034, zadanie PSCP-113. Zmienia wcześniejszą zasadę „bez żadnych blokad”; nadal bez billingu w produkcie i bez telemetrii |
| Odnawianie licencji | Klucz z automatycznym odnawianiem (karta decyzji) | ADR-035. Plik co okres uznany za trudny do automatyzacji. Aftory pyta usługę właściciela tylko numerem licencji; bez internetu klucz wkleja administrator |
| Okres bez opłat | Miesiąc albo kwartał | Plan: kwartał dla firm na start, potem 30 dni próby ([docs/79](79_COMMERCIAL_TERMS.md) §3b) |
| Opłaty | Abonament miesięczny albo roczny z rabatem 20% | Umowa komercyjna. Netto miesięcznie: do 50 instalacji 299 zł, do 200 799 zł, do 1000 1999 zł, do 10 bezpłatnie ([docs/79](79_COMMERCIAL_TERMS.md) §3a) |
| Przegląd prawny (PSCP-057, PSCP-058) | Bez prawnika; analizę i projekty umów przygotowuje Claude na podstawie tekstów aktów i wytycznych | Dokumenty mówią wprost, że nie były sprawdzone przez prawnika i nie są poradą prawną. Projekty zaczynają obowiązywać dopiero po akceptacji właściciela |
| Kolejność dalszych prac | Realizować listę z [docs/78](78_COMPETITORS.md) §5 | PSCP-101, 099, 100, 102, 103; PSCP-104 przed pierwszym publicznym wydaniem. Mapa: [docs/80](80_FEATURE_MAP.md) |
| Widok dla klienta (PSCP-103) | Klient wchodzi przez link z tajnym kodem, osobny dla każdego klienta, z datą wygaśnięcia i odwołaniem, bez konta. Klient nie ma dostępu do Aftory, które stoi lokalnie w firmie: dane idą do osobnego okienka (portalu), a dla firm bez niego jest zaszyfrowany plik | ADR-032, [docs/84](84_CUSTOMER_VIEW.md); konta klientów pozostają poza zakresem |
| Kolejne języki SDK | Rozszerzyć poza .NET i Javę o Pythona, C++, PHP i inne popularne języki | Zadania PSCP-105–110 w backlogu; dobór i kolejność: [docs/15](15_POST_RELEASE_INTELLIGENCE.md) §2.2 |
| Właściciel praw (PSCP-001) | Patryk Jabłoński, osoba fizyczna; publiczny kontakt licencyjny | [NOTICE.md](../NOTICE.md) |

## 6e. Decyzje właściciela 2026-12-24

| Temat | Decyzja | Skutek |
|---|---|---|
| Okres wsparcia Aftory | Rok, na razie | Liczony od pierwszego wydania; miesiąc i rok wpisuje się w dniu wydania ([docs/94](94_SECURITY_INFORMATION.md) §3). Dla wydań od 11.12.2027 CRA wymaga co do zasady co najmniej 5 lat, więc decyzja musi się zmienić przed tą datą ([docs/77](77_CRA_SCOPE.md) §4) |
| Community, umowa komercyjna, warunki wkładów | Zaakceptowane | Wersja 1.0 w `legal/`, cennik na stronie i w [docs/79](79_COMMERCIAL_TERMS.md) §3a. Umowy od pierwszego publicznego wydania |
| Adres zgłoszeń bezpieczeństwa | Skrzynka w domenie Aftory | Zmiana w SECURITY.md i docs/94 po zakupie domeny; do tego czasu obecny kontakt |
| Klucz licencji (para kluczy właściciela) | Później | Przed pierwszym wydaniem; `scripts/release.sh` tego pilnuje |

## 6f. Decyzje właściciela 2026-12-26

| Temat | Decyzja | Skutek |
|---|---|---|
| Logowanie bez dostawcy tożsamości | Mniejsze firmy mają mieć konta lokalne obok Keycloak, Entra i Okta | Zmienia „brak lokalnych haseł” z FR-002 i docs/17. Konta z hasłem w Aftory: PSCP-155, ADR-039, [docs/105](105_LOCAL_ACCOUNTS.md) |
| Domena Windows | Konto lokalne ma dać się połączyć z kontem domenowym i tak używać | PSCP-156, ADR-040, [docs/105](105_LOCAL_ACCOUNTS.md) |
| Dane osoby w zaproszeniu | Imię, nazwisko, login i e-mail podaje administrator, a z linku ustawia się tylko hasło, bo w dużych organizacjach powstawałyby rozbieżności | PSCP-159, ADR-041, [docs/105](105_LOCAL_ACCOUNTS.md) §2 |
| Skrzynka SMTP | Gdy jest ustawiona, zaproszenie idzie też e-mailem, a link dalej widać na ekranie | PSCP-158, ADR-041, [docs/106](106_MAIL.md) |
| Uprawnienia do produktów | Projekt z docs/104 przyjęty razem z propozycjami odpowiedzi | PSCP-149, [docs/104](104_PRODUCT_PERMISSIONS.md) |

## 6g. Decyzja właściciela 2026-12-30 — trzy obszary Post-Release Intelligence

| Temat | Decyzja | Skutek |
|---|---|---|
| Kierunek | Known Issue Intelligence, Upgrade Intelligence i Patch Strategy Engine, w tej kolejności, etap M6, P1 | [docs/114](114_KNOWN_ISSUES.md), [docs/115](115_UPGRADE_INTELLIGENCE.md), [docs/116](116_PATCH_STRATEGY.md); PSCP-176–192; FR-105–130; ADR-047–049 |
| Zakres teraz | Tylko specyfikacja i zadania, bez kodu aplikacji | PSCP-193, wszystkie obszary oznaczone jako planowane |
| Pierwsze wydanie | Nowe funkcje go nie blokują | PSCP-112 i bramka G3 bez zmian |
| Granice | Bez Contextual Exposure Intelligence, bez wykonywania aktualizacji, bez obowiązkowego LLM i usług zewnętrznych | Zapisane w specyfikacjach i AGENTS.md |

Sposób realizacji, uproszczenia i podział na zadania zaproponował Claude, a właściciel zaakceptował je 2026-12-30 razem ze scaleniem PR #163.

**Zmiana tego samego dnia:** właściciel polecił zbudować wszystkie trzy obszary w podanej kolejności, bez czekania na zgodę między etapami, w jednym wspólnym PR (wyjątek od zasady jednego zadania na PR). Scalenie należy do właściciela. Decyzje podjęte przy budowie opisują tabele „Różnice wobec pierwszej wersji opisu” w docs/114 §14, docs/115 §15 i docs/116 §14. Są otwarte na sprzeciw do czasu scalenia.

## 7. Co dalej

Po akceptacji: aktualizacja statusów w docs/09, wpis PSCP-001 w `DONE_TASKS.md` z odnośnikiem do PR, następnie PSCP-003 (scaffold, Compose, lokalne skrypty kontroli) i PSCP-002 (lab) równolegle, potem PSCP-004.
