# 02. Zakres MVP i granice produktu

[← Wizja](01_PRODUCT_VISION.md) · [Wymagania →](03_FUNCTIONAL_REQUIREMENTS.md)

## 1. Cel wydania

Pierwsza wersja produktu ma umożliwić producentowi przeprowadzenie jednej rzeczywistej kampanii bezpieczeństwa od importu ustalenia SCA do udokumentowanej oceny zasięgu, planu weryfikacji i kontroli wdrożenia poprawki. Ma działać bez stałego agenta PSCP i bez przekazywania haseł do serwerów klientów.

MVP jest mniejszy niż docelową platformę Aftory. Może obsługiwać kilka organizacji producentów, ale od pierwszej wersji wymaga izolacji danych. Nie jest otwartą usługą self-service dla dowolnego użytkownika Internetu.

### Granica technologiczna MVP

Rdzeń, rejestry, import CycloneDX JSON, API i reguły dowodowe nie wymagają .NET ani IIS w monitorowanej aplikacji. Referencyjny pionowy przepływ MVP wykorzystuje .NET, opcjonalny SDK .NET 10, pomiar operatorski .NET/Windows oraz generator manifestów zestawów .NET, zgodnie z FR-072–079. IIS/ASP.NET Core i worker pozostają scenariuszami referencyjnymi, a Linux jest środowiskiem już użytym w labie. Przed deklaracją wsparcia Windows/IIS konieczna jest walidacja tych scenariuszy; nie rozszerza to zakresu o inne runtime. Zewnętrzny producent może integrować inne technologie przez kontrakty API, o ile zapewni własne wiarygodne źródło i manifest; nie jest to gotowy, zwalidowany kolektor. Dodatkowe SDK, generatory i metody runtime pozostają poza MVP. [Macierz aktualnego i docelowego wsparcia](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego).

## 2. Priorytety

- **MUST / P0:** warunek pierwszego wydania; nie wolno usuwać krytycznych kontroli bezpieczeństwa dla przyspieszenia realizacji.
- **SHOULD / P1:** funkcja zwiększająca wartość, do realizacji po działającym pionowym przepływie; nie blokuje wydania, o ile uzgodniono obejście.
- **LATER / P2:** poza MVP, bez rozpoczęcia implementacji przed ponowną oceną.

| Moduł | MUST | SHOULD / później |
|---|---|---|
| Organizacja i dostęp | Zaproszenia, OIDC, RBAC, tenant isolation, audyt | SSO klienta w odrębnym portalu (P2) |
| Product Registry | Produkty, wydania, manifest artefaktów, CycloneDX JSON | SPDX, release discovery (P1) |
| Installed Base | Klienci, instalacje, węzły, kompletność zakresu, import CSV | Synchronizacja CRM (P1) |
| Exposure Engine | Import ustaleń, zaakceptowane oceny wydań, zakres wpływu | Zaawansowana automatyzacja VEX (P1) |
| Evidence Engine | Obserwacje, pochodzenie, czas, weryfikacja tożsamości, konflikty, zmiany | Podpisane raporty offline (P1) |
| Gap Planner | Katalog ręcznych i zbiorczych akcji, koszty, ograniczenia, plan, luki | Model prawdopodobieństwa sukcesu (P2) |
| Kampania | Zadania, osoby, terminy, zapis komunikacji, raport, ponowne otwarcie; rozszerzenie P0 wg §7 (szkice i wysyłka tylko po zatwierdzeniu i jawnej akcji człowieka) | Jira sync (P1); automatyczna wysyłka bez jawnego zlecenia poza zakresem |
| Integracje | Importy plikowe, API push, jeden adapter SCA (Dependency-Track), referencyjny kontrakt zdarzeń Azure DevOps testowany lokalnie | Dodatkowe integracje CI/CD klientów, pozostałe SCA, ITSM (P1); CI/CD projektu odroczone (P2/decyzja) |
| Operacje | Dashboard, eksport, kopie, logi, monitorowanie, kontrolowany onboarding | Automatyczne rozliczanie abonamentów i egzekwowanie licencji w aplikacji (P2); uprawnienia licencyjne weryfikowane ręcznie |

## 3. Minimalny scenariusz

1. Użytkownik tworzy produkt i importuje trzy wydania z SBOM i manifestem.
2. Importuje 20 instalacji, w tym wielowęzłowe, oraz ewidencję tożsamości węzłów.
3. Pobiera/importuje ustalenia SCA i zatwierdza ocenę dla każdego wydania.
4. System oblicza stan podatności osobno dla każdego węzła i agreguje instalacje.
5. System wskazuje luki, a operator dobiera plan weryfikacji z dostępnych akcji.
6. Operator prowadzi kampanię, rejestruje komunikację i nowe obserwacje; poprawkę dostarcza istniejący proces dystrybucji.
7. System aktualizuje status na podstawie dowodów, reaguje na rollback, konflikt i upływ ważności.
8. Użytkownik eksportuje raport z wynikami, ograniczeniami i identyfikatorami dowodów.

## 4. Poza zakresem

Skanowanie infrastruktury klientów i własny silnik CVE/SCA/SAST/DAST; automatyczne wdrażanie poprawek; zdalne wykonywanie poleceń; obowiązkowy odrębny stały agent (opcjonalny osadzony Collector SDK pozostaje w zakresie), EDR i inwentaryzacja całej infrastruktury; pełna obsługa CRA i raportowanie do organów; certyfikacja, doradztwo prawne; autonomiczni agenci AI; rozbudowane GRC, portal klienta z kontami (widok tylko do odczytu na osobnym portalu albo w pliku: PSCP-103, [docs/84](84_CUSTOMER_VIEW.md)), billing, marketplace konektorów; wsparcie dowolnych formatów SBOM; automatyczne ustalanie exploitability bez danych; produkcyjne high availability na wielu regionach. Podpis cyfrowy dowodów offline to rozszerzenie, nie wolno traktować niepodpisanego importu jako niezależnie zweryfikowanego dowodu.

**Wyłączenie kosztowe:** CI/CD własnego repozytorium (GitHub Actions, workflow, runnery, automatyczne release/deploy, wymagane status checks zależne od CI) nie należy do początkowego MVP; od 2026-12-24 wyjątkiem jest workflow paczek wydania (ADR-037). Build i wszystkie kontrole jakości uruchamiane lokalnie. Integracja z istniejącym CI/CD klientów pozostaje w zakresie, lecz nie wymaga uruchomienia płatnej infrastruktury CI/CD na potrzeby projektu.

**Licencja:** PolyForm Noncommercial 1.0.0, odrębne uprawnienie komercyjne (Community lub płatne) dla użytku nieobjętego PolyForm. Bez billing i paywalla; klucz licencji: ADR-034 i ADR-035, [docs/91](91_LICENSE_KEY.md). Zob. [LICENSE.md](../LICENSE.md) i [zasady](14_LICENSING.md).

## 5. Warunki ukończenia

- Wszystkie wymagania MUST i scenariusze krytyczne zaliczone (lokalnie, bez obowiązkowego CI/CD), brak otwartych błędów blokujących lub krytycznych luk bezpieczeństwa.
- Działający end-to-end na rzeczywistym SBOM i kontrolowanych instalacjach laboratoryjnych; dane demo odseparowane.
- Udokumentowane ograniczenia każdego źródła oraz brak automatycznego zamknięcia na podstawie pobrania, samego deploymentu lub deklaracji.
- Dostępna procedura konfiguracji, onboarding, odtworzenie kopii i usunięcie danych organizacji.
- Bramka wydania G3 zgodna z [planem walidacji](08_TEST_VALIDATION.md); płatność nie zastępuje bramki bezpieczeństwa.

## 6. Rozszerzenie MUST (ADR-021–025)

Nie usuwamy ani nie degradujemy żadnego istniejącego P0, także Evidence Gap Planner. P0 obejmuje dodatkowo opcjonalny Collector SDK .NET (FR-076–079), politykę wspieranych wydań, aktualizacji i stanu floty (FR-025–029), raporty cykliczne bez obowiązkowego e-maila oraz powtarzalny self-hosted deployment z aktualizacją, backup/restore i dokumentacją. SaaS, dodatkowe języki SDK oraz automatyczne naprawy są poza MVP. Nabywca może przypisać kilka ról jednej osobie; nie wymaga się odrębnego PSIRT. Użytek komercyjny może być objęty płatną umową albo wyraźnie udzielonym uprawnieniem Community; do zatwierdzenia warunków Community nie przyznaje praw. Zob. docs/15.

## 7. Najwyższy priorytet bieżącej implementacji — monitoring podatności i komunikacja (ADR-027)

PSCP-090–092 to P0/MUST dla bieżącego rozszerzenia, decyzja właściciela 2026-12-18. Sekcja NEXT w backlogu wyznacza natychmiastową kolejność 090 → 091 → 092, bez czekania na homelab. Dotychczasowy zakres MUST i bramka wydania G3 pozostają nienaruszone. Natywne kontrolowane pobieranie advisory i lokalna korelacja z istniejącym SBOM, alerty 24/7, automatyczny szkic komunikatu i kontrolowana wysyłka wyłącznie po akceptacji treści i odbiorców oraz jawnej akcji człowieka. To nie własny skaner SCA/SAST/DAST, skan infrastruktury, zdalna naprawa ani gwarancja monitoringu online bez działających źródeł/workera. [docs/64](64_CONTINUOUS_VULNERABILITY_RESPONSE.md) — kierunek zatwierdzony, nie zaimplementowane.

## 8. AI & LLM Integration — P0 / NEXT po PSCP-090–092 (ADR-028)

Decyzja właściciela 2026-12-18: po monitoringu podatności, alertach i kampaniach wykonać PSCP-093–098 jako kolejne P0/MUST bieżącego rozszerzenia, zgodnie z kolejnością w NEXT. P0 dotyczy dostarczenia opcjonalnych funkcji integracji, nie obowiązku podłączenia lub używania LLM przez organizację. Domyślnie AI Disabled, preferowane Local only, opcjonalne zewnętrzne BYOK wyłącznie po świadomym włączeniu i kontroli danych. Uniwersalny gateway, adaptery, polityki i audyt, wyjaśnianie wyników monitoringu, redakcja szkiców komunikatów, autoryzowany asystent odczytu i raporty/rekomendacje; [docs/67](67_AI_LLM_INTEGRATION.md), FR-088–100. Dotychczasowe MUST, reguły deterministyczne oraz bramka wydania G3 pozostają nienaruszone; autonomiczni agenci, zdalne wykonywanie poleceń, automatyczna akceptacja oceny i wysyłka bez jawnego zlecenia pozostają poza zakresem. AI nie staje się źródłem dowodów. Specyfikacja i backlog to plan, nie stan implementacji.

## 9. Po MVP: znane problemy, ścieżki aktualizacji, strategia poprawek (ADR-047–049)

**Poza MVP.** Zbudowane 2026-12-31 (PSCP-176–192, PR #164), czekają na przyjęcie przez właściciela. Decyzja właściciela z 2026-12-30: trzy obszary w etapie M6 z priorytetem P1, w kolejności [docs/114](114_KNOWN_ISSUES.md), [docs/115](115_UPGRADE_INTELLIGENCE.md), [docs/116](116_PATCH_STRATEGY.md).

- **Nie blokują pierwszego publicznego wydania.** Zależności PSCP-112 i bramka G3 się nie zmieniają.
- Wyłączenia z §4 obowiązują: bez wdrażania poprawek, zdalnych poleceń, migracji baz, własnej dystrybucji i inwentaryzacji infrastruktury. Dane o środowisku to kilka wersji podanych przez producenta, import albo autoryzowane źródło.
- Contextual Exposure Intelligence oraz śledzenie konfiguracji i aktywności funkcji nie wchodzą w zakres.
