# 09. Decyzje architektoniczno-produktowe, ryzyka i źródła

[← Walidacja](08_TEST_VALIDATION.md) · [Indeks](../README.md)

## 1. Rejestr decyzji (ADR-lite)

Decyzje ADR-001–012 zostały zaakceptowane przez właściciela 2026-12-01 (PSCP-001, [rejestr decyzji](16_DECISION_RECORD.md)); ADR-006 już 2026-11-28; ADR-015 akceptuje nazwę, ADR-016 proponuje system wizualny, a ADR-017 zatwierdza znak, paletę i sylwetkę Peak. ADR-013 i ADR-014 odzwierciedlają wyraźne decyzje właściciela dotyczące odroczenia CI/CD i zasad odpłatności; ADR-018 zatwierdza wybór PolyForm i zastępuje wcześniejsze szczegółowe założenia ADR-014; ADR-019 historycznie opisywał kierunek strony v0.6, obecnie zastąpiony przez ADR-020; ADR-020 zatwierdza zasadę niezależnego projektu i wycofuje wcześniejsze makiety strony; warunki komercyjne wymagają uzgodnienia przed publikacją. Zmiana po rozpoczęciu implementacji wymaga nowej rewizji i aktualizacji wymagań/testów. Nie zmieniać historii po cichu.

| ADR | Decyzja | Uzasadnienie / alternatywy |
|---|---|---|
| ADR-001 | Pierwszy segment: niezależni ISV on-premise/hybrydowi, .NET/Windows jako referencyjne środowisko (ACCEPTED 2026-12-01) | Dopasowanie kompetencji i możliwość niskokosztowego labu; nie wyklucza Linux/containers w przyszłości. |
| ADR-002 | Brak własnego SCA i dystrybucji (ACCEPTED 2026-12-01) | Koncentracja na korelacji i dowodach; zależność od jakości danych zewnętrznych. |
| ADR-003 | Agent-optional, bez stałego agenta w MVP (ACCEPTED 2026-12-01) | Mniej barier u klientów; nie zapewnia pełnej widoczności, wymaga jawnego unknown. |
| ADR-004 | Niezmienna tożsamość wydania i manifest aktywnych artefaktów (ACCEPTED 2026-12-01) | Numer wersji nie wystarcza; koszt dodatkowego pomiaru i rejestracji. |
| ADR-005 | Dowody append-only, wynik pochodny, polityki wersjonowane (ACCEPTED 2026-12-01) | Audyt i ponowna ocena; brak pełnego event sourcing w MVP. |
| ADR-006 | Modularny monolit .NET/React/PostgreSQL, OIDC (ACCEPTED 2026-11-28) | Mały zespół, prostsze wdrożenie; alternatywy: mikroserwisy, inny stos, odroczone. |
| ADR-007 | Multi-tenant od początku (ACCEPTED 2026-12-01; część o zamkniętym pilocie wycofana 2026-12-23, docs/16 §6d) | Izolacja danych nawet przy małej liczbie klientów; nie otwierać publicznego self-service. |
| ADR-008 | Evidence Gap Planner jako MUST, deterministyczna optymalizacja (ACCEPTED 2026-12-01) | Rdzeń hipotezy wyróżnika; brak autonomicznych agentów i obietnic optimum po timeout. |
| ADR-009 | Kontrakt Azure DevOps testowany lokalnie + Dependency-Track + CSV/API jako pierwsze integracje (ACCEPTED 2026-12-01) | Konkretny pionowy scenariusz bez marketplace i bez obowiązkowego zewnętrznego pipeline'u; potwierdzić wersje i dostępność przed implementacją. |
| ADR-010 | Brak automatycznego wykonywania napraw i wysyłki do klienta (ACCEPTED 2026-12-01) | Ograniczenie ryzyka; operator kontroluje działania. |
| ADR-011 | Oddzielenie verified closure od exception i statusu ticketu (ACCEPTED 2026-12-01) | Zapobieganie fałszywej pewności. |
| ADR-012 | English-first UI z i18n, polska dokumentacja (ACCEPTED 2026-12-01) | Globalna ambicja, start w Polsce; decyzja robocza do uzgodnienia. |
| ADR-013 | Local-first: odroczenie CI/CD repozytorium (ACCEPTED) | Ograniczenie kosztów. Brak workflow GitHub Actions, runnerów i automatycznych buildów/deploy; lokalne skrypty i ręczny review. Integracje z CI/CD klientów pozostają. Wznowienie tylko po wyraźnej decyzji właściciela i ocenie kosztów. |
| ADR-014 | Darmowy użytek osobisty, odpłatny biznesowy (SUPERSEDED przez ADR-018) | Historyczna decyzja o modelu. Zakres praw i wyjątków określa PolyForm; brak automatycznej egzekucji/billing w MVP. |
| ADR-015 | Nazwa Aftory (ACCEPTED jako wybór właściciela) | Publiczna marka, identyfikatory PSCP pozostają; weryfikacja znaku i domeny przed publikacją. |
| ADR-016 | Wspólny dark-first design, Afi, PL/EN landing (PARTIALLY ACCEPTED; zob. ADR-017) | Historyczna propozycja wspólnego designu, tokenów i demo; część dotycząca struktury strony została zastąpiona przez ADR-020. Nie rozszerza MVP technicznego. |
| ADR-017 | Afi Peak, znak i paleta (ACCEPTED) | Zastępuje wcześniejszego motyla; jedna kanoniczna sylwetka i mimika jako warstwa. Szczegóły komponentu, animacji i social: docs/13. Nie zmienia reguł domenowych, licencji ani zasad local-first. |

| ADR-018 | PolyForm Noncommercial License 1.0.0 (ACCEPTED) | Zastępuje autorski projekt licencji i niezgodne założenia ADR-014. Pełny tekst w [LICENSE.md](../LICENSE.md); komercyjne uprawnienia poza PolyForm na podstawie odrębnej odpłatnej umowy; [zasady](14_LICENSING.md). |
| ADR-019 | Public website direction v0.6 (SUPERSEDED przez ADR-020) | Historyczna korekta kierunku. Wcześniejszy prototyp i narzucone motywy wizualne wycofano z roli referencji. |
| ADR-020 | Niezależny design Aftory; OpenBot jako referencja jakościowa (ACCEPTED co do kierunku) | Decyzja właściciela: nie kopiować układu, kolejności sekcji, efektów ani kompozycji. Projekt oparty na potrzebach Aftory, zachowane Aftermark, kanoniczna paleta i Afi Peak. Brak kolejnych samodzielnych prototypów strony HTML. Docelowy layout wymaga odrębnej akceptacji; kryteria w docs/10–13. |

| ADR-021 | Post-Release Intelligence Platform (ACCEPTED, 2026-12-01) | Product Security pozostaje kluczowym zastosowaniem; zachować pełny MVP i planer, rozszerzyć o Fleet/Release Intelligence. Role nie oznaczają wymaganych stanowisk. |
| ADR-022 | Opcjonalny Collector SDK .NET i ciągła kontrola floty (ACCEPTED co do kierunku) | Rozszerza ADR-003, nie znosi FR-073 ani rygoru dowodowego; FR-025–029,076–079. |
| ADR-023 | Self-hosted-first, SaaS-ready (ACCEPTED) | Najpierw lokalna dystrybucja Compose; SaaS dopiero po wyraźnej decyzji, bez nowej infrastruktury. |
| ADR-024 | Community commercial grant obok PolyForm (ACCEPTED co do kierunku) | Uzupełnia ADR-018; nie modyfikuje LICENSE.md. Limit 10 instalacji i warunki to propozycja do przeglądu prawnego; dopiero udzielone uprawnienie zezwala na użytek. |
| ADR-025 | CRA roadmap oraz community-led marketing (ACCEPTED co do kierunku) | Przygotowanie przed 11.12.2027, bez gwarancji zgodności; marketing inspirowany skuteczną komunikacją OpenBot, bez kopiowania layoutu, copy lub assetów. |

| ADR-026 | Technology-agnostic core; rozdzielenie zgodności kontraktowej, natywnej implementacji i zwalidowanego wsparcia (kierunek wskazany przez właściciela 2026-12-06; szczegóły do akceptacji w PR) | Doprecyzowuje ADR-001/004/009/022; .NET jest pierwszym ekosystemem integracyjnym, IIS nie jest wymagany. Bez zmiany P0, kontraktów, reguł dowodów i stosu Aftory. Dalsze technologie po MVP według popytu i testów; [docs/15 §2.1](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego). |

| ADR-027 | Continuous Vulnerability Intelligence i zatwierdzana komunikacja z klientami (ACCEPTED co do kierunku i priorytetu, 2026-12-18, PSCP-090–092) | Rozszerzenie P0 / NEXT ADR-002/010: kontrolowane, opcjonalne pobieranie advisory, lokalne dopasowanie do zarejestrowanych komponentów i routing alertów 24/7; automatyczny szkic, ale nigdy automatyczna wysyłka klientowi bez akceptacji konkretnej rewizji i oddzielnej jawnej akcji wysyłki. Bez skanowania infrastruktury, degradacji dowodów, uchylania dotychczasowych P0, nowych nieuzgodnionych kosztów i automatycznych napraw. [docs/64](64_CONTINUOUS_VULNERABILITY_RESPONSE.md), FR-080–087. Dotychczasowy ADR-010 pozostaje wiążący do czasu ukończenia i akceptacji PSCP-092 dla wysyłki, a zakaz automatycznych napraw i autonomicznej wysyłki nadal obowiązuje. |
| ADR-028 | AI & LLM Integration: local-first, provider-agnostic, opcjonalne wsparcie człowieka (ACCEPTED co do kierunku i priorytetu, 2026-12-18, PSCP-093–098 po 090–092) | Uniwersalna warstwa AI i adaptery lokalne oraz opcjonalne zewnętrzne BYOK; Disabled domyślnie, Local only bez cloud fallbacku. LLM nie stanowi silnika dowodów, korelacji, akceptacji ani wykonania działań. Wsparcie analizy, redakcji szkiców, odczytu kontekstowego i narracji raportów; zachować ADR-005/007/008/010/013/021/027, izolację tenanta, wszystkie P0 i bramkę wydania G3. Bez obowiązkowego cloud, GPU, dodatkowego kosztu, autonomicznych agentów i automatycznej wysyłki/napraw. [docs/67](67_AI_LLM_INTEGRATION.md), FR-088–100; szczegóły do review w PR. |
| ADR-029 | Zgłoszenia podatności z zewnątrz i jedyna anonimowa ścieżka zapisu (zaakceptowane 2026-12-23, PR #85) | Formularz publiczny bez konta, wyłączony na dwóch poziomach (operator i organizacja), organizacja z losowego klucza w adresie, limity i brak załączników. Zgłoszenie jest niezaufanym tekstem; ustalenie powstaje dopiero po decyzji osoby, a stan wydania zmienia tylko ocena. Aftory nie publikuje `security.txt` ani polityki i nie pisze do osoby zgłaszającej. Dane tej osoby można usunąć, zgłoszenia i śladu nie. Bez zmian w ADR-002/005/010. [docs/81](81_VULNERABILITY_REPORTS.md). |
| ADR-030 | Publiczne komunikaty w CSAF 2.0 podpisane poza Aftory (zaakceptowane 2026-12-23, PR #86) | Komunikat publiczny powstaje tylko z zatwierdzonego komunikatu do klientów, a stany wersji tylko z zatwierdzonych ocen; reszta jest „w trakcie oceny”. Aftory zapisuje dokładne bajty, osoba podpisuje je własnym kluczem OpenPGP poza Aftory, a publikację zatwierdza Administrator albo Security Manager. Aftory trzyma tylko klucz publiczny, nie hostuje plików i niczego nie wysyła. Wersje są niezmienne, poprawka to następna wersja. Nowa zależność: BouncyCastle.Cryptography 2.7.0 (MIT) do sprawdzania podpisu. Bez zmian w ADR-002/005/010. [docs/82](82_PUBLIC_ADVISORIES.md). |
| ADR-031 | Dokumentacja techniczna wydania: Aftory przechowuje i liczy, nie ocenia (zaakceptowane 2026-12-23, PR #87) | Dokumenty producenta trafiają do magazynu dokumentów organizacji jako wersje tylko do dopisywania, dla produktu albo jednego wydania. Lista gotowości powstaje z reguł przy każdym odczycie, wskazuje miejsce w rozporządzeniu i nie ma wyniku zbiorczego ani stwierdzenia zgodności; „nie dotyczy” wymaga powodu i roli Administratora lub Security Managera. Koniec wsparcia ma jedno źródło, politykę z docs/42. Paczka ZIP jest stanem z jednej chwili, z sumą SHA-256 każdego pliku i spisem tego, czego nie zawiera. Odnośników Aftory nie otwiera, dokumentów nie skanuje i nie przekazuje do AI. Bez nowych zależności i bez zmian w ADR-002/005/010. [docs/83](83_TECHNICAL_FILE.md). |
| ADR-032 | Widok dla klienta poza Aftory: osobny portal z zaszyfrowanymi migawkami albo zaszyfrowany plik, bez konta klienta (ACCEPTED 2026-12-23, PR #88) | Aftory stoi w sieci firmy i nie jest wystawiane na świat, więc klient nie dostaje do niego żadnej ścieżki. Worker szyfruje migawkę widoku jednego klienta kluczem linku i wysyła ją wychodząco przez https do portalu; klucz jest tylko w linku za znakiem `#` i w bazie Aftory, zaszyfrowany. Portal to osobny program bez kodu i bazy Aftory: przechowuje szyfrogramy, nie zna klientów, nikogo nie wywołuje. **To świadomy wyjątek od modularnego monolitu (ADR-006)**, bo celem jest właśnie rozdział; portal jest opcjonalny. Bez niego ten sam widok wychodzi jako plik HTML z kodem. Link zawsze wygasa i można go odwołać, pliku nie. Klient pozostaje danymi organizacji: model tenanta i role się nie zmieniają. Podatność widać dopiero po wysłanym komunikacie albo opublikowanym advisory; SBOM i VEX tylko dla wersji potwierdzonych u klienta i za zgodą w linku. Odrzucone: publiczna ścieżka w Aftory (pierwsza wersja PR), bo wymaga wystawienia aplikacji; hosting portalu przez Aftory jako dostawcę, bo dane klientów wychodziłyby do strony trzeciej. Konta klientów, SSO i zapis przez klienta zostają poza zakresem. Bez nowych zależności i bez zmian w ADR-002/005/010. [docs/84](84_CUSTOMER_VIEW.md). |
| ADR-033 | Katalog plików źródłowych jako jeden artefakt i jeden zestaw zgodności dla każdego SDK (zaakceptowane 2026-12-23, PR #89) | Wydanie w Pythonie, Node.js lub PHP to tysiące plików z powtarzającymi się nazwami, a manifest i zdarzenie mają limit 5000 artefaktów i dopasowanie po nazwie. Kod aplikacji i każda zależność to więc po jednym artefakcie `tree:…` ze skrótem SHA-256 listy plików, tak jak JAR na JVM. **Kontrakt, reguły rozpoznania i limity się nie zmieniają.** Koszt: widać, który pakiet się różni, ale nie który plik. Odrzucone: wyższy limit (nazwy nadal się powtarzają), ścieżki w nazwach (zmiana kontraktu i więcej danych o maszynie klienta), dzielenie zdarzenia na części (niepełny dowód do składania po stronie serwera), jeden skrót całej aplikacji (nie wiadomo, co się różni). Zachowanie wspólne dla wszystkich SDK jest w docs/85, a sprawdza je jeden zestaw scenariuszy na prawdziwym procesie; przejście go jest warunkiem wydania SDK, obok ADR-026. [docs/85](85_COLLECTOR_SPEC.md). |

## 2. Ryzyka

| ID | Ryzyko | Poziom | Odpowiedź / warunek redukcji |
|---|---|---|---|
| R-01 | ArtefactFlow lub Distr ma równoważny planner lub lepszy workflow (stan 2026-12-23: [docs/78](78_COMPETITORS.md)) | Wysoki | Porównanie demonstracyjne na tych samych danych; pivot jeśli brak istotnej przewagi. |
| R-02 | Firmy nie mają wiarygodnego rejestru i nie udostępnią danych | Wysoki | Import i retrospekcja przed rozbudową; jawny unknown, decyzja STOP przy braku dostępu. |
| R-03 | Wysoki koszt przygotowania konektorów / mapowania | Wysoki | Jedna integracja każdego typu, kanoniczny kontrakt, pomiar całkowitego kosztu onboardingu. |
| R-04 | Fałszywe fixed przez niepełny zakres, słabe źródło lub błędny manifest | Krytyczny | Reguły fail-closed, testy negatywne, review, ograniczenie twierdzeń. |
| R-05 | Naruszenie izolacji tenantów, ujawnienie podatności klienta | Krytyczny | RBAC, tenant scope, testy cross-tenant, prywatny storage, bramka bezpieczeństwa. |
| R-06 | Zaufane źródło przekazuje nieprawdziwy pomiar | Wysoki | Zakres i metoda, audyt, rotacja, odwołanie zaufania; w przyszłości attestation, nie obietnica pełnej weryfikacji. |
| R-07 | Planner optymalizuje złe szacunki, a nie rzeczywistą pracę | Wysoki | Kalibracja kosztów, benchmark, wynik jako plan potencjalny; brak gwarancji. |
| R-08 | Popyt wynika tylko z CRA lub nie dotyczy wybranego klienta | Wysoki | Walidacja niezależnie od regulacji i przydatności operacyjnej; analiza zakresu prawnego oddzielnie. |
| R-09 | Produkt sam staje się przedmiotem regulacji lub wymaga szczególnych umów | Wysoki | Analiza CRA (docs/77) i PSCP-104 przed pierwszym wydaniem; brak deklaracji certyfikacji. |
| R-10 | Jeden założyciel, za szeroki zakres | Wysoki | P0 przed P1, pionowy przepływ, brak marketplace i funkcji enterprise. |
| R-11 | Konflikt własności intelektualnej i zobowiązań wobec pracodawcy | Wysoki | Uzgodnienia przed użyciem infrastruktury lub danych; osobne repo i środowisko. |
| R-12 | Brak komercyjnej gotowości mimo dobrych testów | Wysoki | Odzew firm po publicznym wydaniu i marketingu (PSCP-112), dopiero potem dalsze inwestycje. |
| R-13 | Brak CI powoduje pomijanie kontroli jakości lub niepowtarzalne buildy | Wysoki | Lokalne skrypty z kodami wyjścia, udokumentowane wersje narzędzi, ręczny review dowodów przed merge. |
| R-14 | Nieuzgodnione koszty automatyzacji | Średni | Nie konfigurować runnerów ani zewnętrznego CI/CD bez zgody właściciela i oceny kosztów. |
| R-15 | Niejasna licencja, nieuprawniony użytek komercyjny lub konflikt licencji zależności | Wysoki | Standardowa PolyForm i odrębne warunki komercyjne, analiza przepisów bez prawnika (docs/16 §6d, docs/79), audyt zależności, ręczna weryfikacja licencji. |

| R-16 | Wtórny design, podobieństwo do konkretnej marki lub generyczny AI slop | Średni | Samodzielna koncepcja, jakościowy review oryginalności i użyteczności, zatwierdzenie właściciela; ADR-020. |

| R-17 | Pominięcie/nieaktualne advisory, błędna korelacja lub lawina alertów | Wysoki | Checkpointy, zdrowie źródła, lokalna korelacja, unknown, deduplikacja, testy opóźnień i regresji, rozdzielenie ustalenia od dowodu (docs/64). |
| R-18 | Wyciek inwentarza przez źródło publiczne albo błędna/nieautoryzowana wysyłka do klientów | Krytyczny | Lokalne dopasowanie, allow-list i minimalizacja danych, zweryfikowane kontakty, uprawnienie wysyłki, osobna akceptacja i jawne zlecenie wysyłki dokładnej rewizji, izolacja tenantów i audyt (docs/64). |
| R-19 | Halucynacja LLM, prompt injection w advisory, fikcyjne dane/źródła lub nieuprawnione działanie | Krytyczny | Odrębny read-only kontekst, niezaufane dane/wyjście, walidacja, źródła i unknown, brak narzędzi wykonawczych, bez zmian deterministycznego silnika; akceptacja i jawne zlecenie wysyłki (docs/67). |
| R-20 | Wyciek danych do dostawcy/modelu, cross-tenant lub SSRF | Krytyczny | Disabled domyślnie, Local only, jawne BYOK per funkcja, allowlist, egress, scoped read, redakcja, szyfrowane poświadczenia, retencja, audyt, testy negatywne (docs/67). |
| R-21 | Brak/wolne LLM, niekontrolowane zużycie, licencje i uzależnienie dostawcy | Wysoki | Gateway niezależny od dostawcy, osobna bounded queue, limity i fallback do funkcji bez AI, pomiar CPU, weryfikacja warunków i licencji, rozróżnienie implementacji/zwalidowanego wsparcia (docs/67). |

## 3. Otwarte decyzje przed implementacją

- Nazwa Aftory, znak, kanoniczna paleta i Afi Peak są ustalone; sprawdzenie znaków towarowych i domen pozostaje otwarte. Docelowy układ strony i szczegóły UI do zaprojektowania niezależnie od referencji oraz zatwierdzenia przez właściciela.
- Self-hosted jako ustalony model wdrożenia; szczegóły instalacji, budżet, lokalizacja danych, OIDC, retencja i backupy pozostają otwarte.
- Konkretny mechanizm identyfikacji procesu .NET/IIS i wymaganych artefaktów dla publicznej aplikacji laboratoryjnej; czy bez zmian w aplikacji da się uzyskać wystarczający dowód. *Stan 2026-12-01 (PSCP-002):* w labie (kontenery Linux) tożsamość zestawu = MVID z załadowanego modułu, dopasowanie wydania po MVID wszystkich zestawów, SHA-256 pomocniczo; podmiana pliku bez restartu wykrywana. Pomiar bez zmian w aplikacji i na Windows/IIS pozostaje otwarty (PSCP-042). Zob. [lab/README.md](../lab/README.md).
- Kontrakt mapowania ustaleń Dependency-Track do wydania i oceny SCA; reguła świeżości assessments.
- Progi zaufania, tolerancja czasu, polityka konfliktów, dozwolona metoda offline.
- Czy wystarczy jeden model instalacji/jeden produkt, czy rzeczywiste wdrożenie wymaga zestawu produktów.
- Polityka zatwierdzeń i wyjątków w małych zespołach; zakres dostępu operatorów i eksportu.
- Wersje i zgodność licencji bibliotek, identyfikacja właściciela praw oraz uzupełnienie informacji o prawach w NOTICE.md, cennik, sposób zawarcia umowy, warunki wsparcia i ewentualne dodatkowe uprawnienia poza PolyForm. Model odpłatności został już ustalony; szczegółowe warunki wymagają przeglądu prawnego przed udostępnieniem.

Dla ADR-028: wersje adapterów/SDK i licencje modeli, konkretne limity i retencja, zakres danych per funkcja i zewnętrzny profil, reguły sieci/Egress oraz progi pomiaru lokalnego do weryfikacji i review w PSCP-093–095. Żadna otwarta kwestia nie jest zgodą na nową usługę lub ujawnienie danych.

## 4. Źródła i status wiedzy

Podstawą specyfikacji są wcześniejsze etapy projektu i inspekcja faktycznego HTML PoC (`product_security_poc.html`), a także raporty `product_security_opportunity_atlas_stage2.html` i `product_security_validation_stage3.html`. Opis MVP nie jest nowym pełnym badaniem rynku. Poniższe odnośniki pochodzą z wcześniejszych etapów i dokumentacji; ich aktualność, funkcjonalność oraz wersje API należy sprawdzić w zadaniu R&D przed implementacją. Nie przyjęto cen konkurencji jako podstawy decyzji architektonicznej.

- [Distr – vulnerability management](https://distr.sh/docs/platform/vulnerability-management/): bezpośrednie nakładanie funkcjonalności.
- [ArtefactFlow – installed base](https://docs.artefactflow.com/concepts/installed-base/): bezpośredni konkurent.
- [Cybellum – integrations](https://cybellum.com/integrations/): zakres integracyjny Product Security.
- [Replicated – instance insights](https://docs.replicated.com/vendor/instance-insights-details): widoczność instalacji.
- [Dependency-Track discussion #5845](https://github.com/DependencyTrack/dependency-track/discussions/5845): sygnał potrzeby grupowania wydań według klientów/środowisk, nie reprezentatywne badanie.
- [Dependency-Track](https://dependencytrack.org/): źródło ustaleń, nie zamiennik całego workflow.
- [CycloneDX specification](https://cyclonedx.org/specification/overview/): format SBOM; dokładny schemat i wersje do przypięcia w repo.
- [NIST SP 800-40 Rev. 4](https://csrc.nist.gov/pubs/sp/800/40/r4/final): kontekst zarządzania poprawkami i weryfikacji.
- [Rozporządzenie UE 2024/2847 (CRA)](https://eur-lex.europa.eu/eli/reg/2024/2847/oj): kontekst prawny, nie dowód zgodności produktu ani obowiązek zakupu PSCP.

Wyróżnik Evidence Gap Planner pozostaje hipotezą. Syntetyczne 55 vs 165 minut z PoC to wynik obliczenia na zadeklarowanych kosztach, nie niezależny pomiar. Potwierdzona implementacja PoC nie potwierdza poprawności całego MVP, gotowości komercyjnej ani unikatowości na świecie.

### Ryzyka dodatkowe (ADR-021–025)

- SDK może zwiększyć koszt integracji, ryzyko supply chain i wymaga zgody klienta; testować narzut, opt-out, offline i metodę obserwacji. Brak SDK nie blokuje alternatywnych źródeł.
- Wariant Community może ograniczyć konwersję albo generować nieopłacalne wsparcie; limity, uprawnienia dystrybucji SDK i warunki przejścia na plan płatny wymagają przeglądu prawnego. Brak automatycznej blokady bezpieczeństwa.
- Self-hosted obniża koszt hostingu dostawcy, ale zwiększa koszt wsparcia i rozproszone aktualizacje. Mierzyć TCO.
- Harmonogram CRA nie oznacza, że wszystkie funkcje są wymagane prawnie ani że Aftory automatycznie zapewnia zgodność. Ocenić również obowiązki samego producenta Aftory.
