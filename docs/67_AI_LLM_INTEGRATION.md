# 67. AI & LLM Integration — opcjonalna warstwa wsparcia

[← Architektura](06_ARCHITECTURE_INTEGRATIONS.md) · [Backlog](../TO_DO_TASKS.md) · [ADR-028](09_DECISIONS_RISKS.md) · [Continuous Vulnerability Response](64_CONTINUOUS_VULNERABILITY_RESPONSE.md)

**Status:** kierunek i priorytet P0 / NEXT zatwierdzone przez właściciela 2026-12-18; specyfikacja do review. Stan 2026-12-20: PSCP-093 (AI Gateway) scalone (PR #75): opis działania, testy T-AI-01–04 i ograniczenia w [docs/71](71_AI_GATEWAY.md). PSCP-094 (adaptery) scalone (PR #76): profile operatora, allowlista egress, pomiar małego modelu na CPU i statusy wsparcia w [docs/72](72_AI_ADAPTERS.md). Stan 2026-12-21: PSCP-095 (ustawienia, prywatność, RBAC, audyt) zaimplementowane w PR, do akceptacji: własne usługi organizacji (BYOK) pod adresami operatora, kategorie danych z minimalizacją i redakcją, zgoda per funkcja, limity zadań i tokenów, reguła `state_claim`, opis i testy w [docs/73](73_AI_PRIVACY.md). Pozostałe funkcje nie są jeszcze zaimplementowane. PSCP-093–098 realizować kolejno po PSCP-090–092, każdą jako odrębne zadanie/branch/PR. Nie czekać na homelab lub pilot z lokalną implementacją, nie uchylać formalnych bramek pilota ani istniejących MUST. Wybór wersji bibliotek, modeli, API, limitów i finalnych kontraktów nastąpi w PR implementacyjnych po pomiarach i weryfikacji licencji.

## 1. Cel i granice

LLM nie jest silnikiem bezpieczeństwa ani wymogiem działania Aftory. Wspólna, niezależna od dostawcy warstwa AI pozwala istniejącym modułom wykorzystywać modele jako wsparcie człowieka: tłumaczenie i streszczanie zweryfikowanych informacji, kontekstowe pytania, sugestie działań, redakcja projektów komunikatów i raportów. To nie budowa własnego skanera ani autonomicznego agenta, nie zdalne wykonywanie poleceń, nie publikacja, nie automatyczna akceptacja oceny czy wysyłka, nie porada prawna.

| Operacja | Źródło prawdy / decyzja | Rola LLM |
|---|---|---|
| Korelacja CVE/GHSA/OSV z pakietem, wersją, SBOM, instalacją | PSCP-090, deterministyczne reguły | Wyjaśnienie istniejącego wyniku i jego ograniczeń |
| Status affected/fixed/not_affected/unknown, stan dowodów, zamknięcie | Assessments, Evidence Engine, uprawniony człowiek | Brak decyzji; może wyjaśnić przyczynę stanu i wskazać luki |
| Priorytet, alert, zakres kampanii / odbiorcy | Polityki, zarejestrowane dane, PSCP-091/092 | Redakcja wyjaśnienia, nie wyznaczanie odbiorców ani progu |
| Plan naprawy, działania weryfikacyjne | Evidence Gap Planner i katalog akcji, decyzja operatora | Sugerowanie czynności do przeglądu, nie wykonanie |
| Komunikacja i raporty | Zatwierdzony snapshot / rewizja, człowiek | Opcjonalny szkic narracji na podstawie faktów |
| Pytania o dane | Autoryzowane usługi odczytu Aftory, źródła z czasem | Interpretacja i odpowiedź z odnośnikami; brak nieuzasadnionej pewności |

Funkcje deterministyczne zachowują pełną funkcjonalność z AI wyłączonym, niedostępnym, zbyt wolnym, z wyczerpanym limitem, błędną odpowiedzią i bez GPU. Szablony komunikatów/raportów, wyszukiwanie i planner są niezależnymi alternatywami. Żadna awaria AI nie opóźnia korelacji, przeliczeń i wysyłania już autoryzowanych alertów.

## 2. Tryby, ustawienia i dostawcy

Domyślnie **Disabled** (brak połączeń AI). Administrator organizacji świadomie wybiera:
- **Local only** — inferencja na własnej infrastrukturze organizacji (np. Ollama, lokalny serwer vLLM lub LM Studio z kompatybilnym API). Może działać bez Internetu po udostępnieniu modeli; żadnego połączenia z zewnętrznym dostawcą, nawet jako fallback. Modele do pobrania/provisioningu poza Aftory.
- **External allowed / BYOK** — możliwość skonfigurowania własnego kontraktu/konta/endpointu (OpenAI, Azure OpenAI, Anthropic, Google Gemini i zatwierdzone inne usługi kompatybilne z kontraktem). Jawna zgoda dla organizacji i celu; brak wspólnego klucza Aftory. Przypisanie usług per funkcja pozwala nadal używać modeli lokalnych. Nie wolno automatycznie przejść na cloud przy błędzie lokalnym.
- **Disabled** — użytkownik otrzymuje czytelny status, może pracować w standardowych widokach bez AI. Wyłączenie/odwołanie unieważnia kolejkujące się wywołania i blokuje kolejne, również z workera.

Dane konfiguracyjne per organizacja: nazwa profilu, typ dostawcy/adaptera, zatwierdzony endpoint, model/deployment ID, capabilities (np. tekst, structured output), referencja do sekretu, uprawnione funkcje i role, polityka danych, limity (czas, długość kontekstu, maks. odpowiedź, równoległość, zapytania i tokeny/budżet na okres), status i ostatni test. Administrator może testować połączenie wyłącznie syntetycznym wejściem, przeglądać stan i zużycie, edytować/odłączyć/rotować konfigurację. Maskować klucze i pola wrażliwe; nie odczytywać ich w UI/API; zapisać tylko zaszyfrowany sekret albo referencję do zewnętrznego secret store. Operator instancji kontroluje listę dozwolonych endpointów, egress, zasoby i globalne wyłączenie. Nie ma połączeń bez pozytywnego uprawnienia zarówno operatora instancji, jak i administratora tenanta.

Priorytet adapterów: Ollama (rzeczywisty test lokalny, CPU), uniwersalny OpenAI-compatible (lokalny, udokumentowany kontrakt i test); potem adaptery dla zewnętrznych usług OpenAI, Azure OpenAI, Anthropic i Gemini. Potwierdzić kompatybilność vLLM/LM Studio i każdej wersji/modelu przed deklaracją natywnego wsparcia. Dla cloud: testy protokołu na lokalnych atrapach odpowiedzi, błędów, auth i limitów; rzeczywiste wywołania wyłącznie na już dostępnej usłudze po zgodzie, z syntetycznymi danymi i ustalonym kosztem. Oddzielać status adaptera zaimplementowanego, zweryfikowanego kontraktowo i sprawdzonego z żywą usługą. Nie deklarować zgodności wszystkich dostawców na podstawie jednego API. Nie tworzyć kont ani kupować sprzętu/modeli/usług bez zgody. Licencje SDK, runtime i wag modeli weryfikować osobno, zwłaszcza dla użytku komercyjnego; nie dołączać wag do dystrybucji Aftory bez osobnej decyzji.

## 3. Proponowana architektura

```mermaid
flowchart TD
    F[Moduł Aftory / żądanie osoby] --> C[Autoryzowane usługi odczytu i kontekst]
    C --> G[AI Gateway: scope, polityka, redakcja, routing, limity]
    G --> Q[Ograniczona kolejka AI / anulowanie]
    Q --> L[Adapter lokalny]
    Q --> E[Adapter zewnętrzny: wyłącznie opt-in]
    L --> V[Walidacja schematu i źródeł]
    E --> V
    V --> D[Wynik pomocniczy / szkic do przeglądu]
    D --> H[Istniejące UI i uprawniony człowiek]
    H --> S[Istniejący zatwierdzony proces Aftory]
```

- Modularny monolit .NET: odrębna warstwa np. AI/Application + Infrastructure/Ai/Providers, z kontraktem typu `IAiProvider` i centralnym gatewayem. Nazwy i wybór biblioteki to propozycja, nie kontrakt gotowego API. Preferować mały, wymienny adapter i kontrolowany transport zamiast zależności domeny od SDK, orkiestracji agentowej, nowych obowiązkowych usług lub zmiany stosu.
- Wewnętrzny, wersjonowany kontrakt zadania: tenant ustalany z uwierzytelnienia, aktor i uprawnienia, cel/funkcja, provider profile/revision, szablon i wersja, autoryzowane referencje do danych/snapshotu, ograniczenia i correlation ID. Nie umieszczać sekretów ani pełnych dokumentów w payloadzie kolejki. Na wykonaniu oraz odczycie wyników ponownie weryfikować scope, RBAC, aktywność profilu i politykę. Zmiana uprawnień, kontekstu lub istotnych danych oznacza odmowę lub jawnie nieaktualny wynik, bez automatycznego użycia.
- Lokalna kolejka PostgreSQL i istniejący worker/job scheduler; oddzielna pula/limity i priorytet niższy niż zadania bezpieczeństwa. Timeout, cancellation, max concurrent per tenant i instancja, limit pamięci/kontekstu, bounded retry (tylko błędy przejściowe, bez niejawnej zmiany modelu), backoff, respektowanie limitów, circuit breaker/stan degraded. Unikać niekontrolowanych pętli i podwójnego kosztu przy niepewnym wyniku; brak ponowienia na błędach autoryzacji lub polityki.
- Funkcje inicjuje uprawniona osoba z kontekstu istniejącego widoku; automatyczne pomocnicze zadanie (np. opcjonalne przygotowanie szkicu po PSCP-092) tylko po włączeniu konkretnej funkcji w tenantowej polityce i ze ściśle ograniczonym service scope; nigdy nie wysyła. Ręczne odłączenie profilu/AI i brak dostępności nie naruszają procesów bezpieczeństwa. Opcjonalne rekomendacje nie mogą zmienić stanu encji domenowych; użycie szkicu przechodzi istniejącą autoryzowaną ścieżkę edycji/akceptacji.
- Wynik strukturalny: status zadania (queued/running/completed/unavailable/failed/cancelled), pomocnicze twierdzenia, źródła, ograniczenia, czas danych, model/profil/revision i czas generowania. Nie używać metryki pewności LLM jako dowodu; pole z nieznanym faktem = brak podstaw w dostarczonym kontekście. Wynik nie może sam rejestrować ustaleń, akceptować oceny, wysyłać komunikatu ani wykonać narzędzia. Walidacja kształtu JSON, cytowań i dozwolonych identyfikatorów; błąd walidacji oznacza bezpieczny stan lub niewykorzystanie błędnego fragmentu. Walidacja źródeł nie gwarantuje prawdziwości całej narracji.
- API i UI: ustawienia AI w organizacji, test/health i użycie, akcje „Wyjaśnij”, „Przygotuj szkic”/„Zaproponuj”, widok odpowiedzi z datą/kontekstem/linkami i wyraźnym oznaczeniem AI, opcja ponowienia/anulowania; nie wprowadzać maskotki jako copilota. PL/EN przez i18n, komponenty docs/63, dostępność; brak nowych UI dla niegotowych modułów i brak obietnic marketingowych.
- W logach i metrykach: correlation ID, tenant w zabezpieczonym zakresie, funkcja, model, rewizja polityki, czas/stan, walidacja, zużycie (jeżeli raportowane, przy braku jawne unknown), bez promptów, treści odpowiedzi, sekretów i danych klientów. Audyt konfiguracji, zgody, próby, odmowy, wygenerowania i użycia szkicu. Zachować identyfikatory i rewizje powiązanych danych, nie surowe payloady. Wynik tymczasowy/prywatny, retencja kontrolowana; jawnie zapisany szkic podlega zasadom danej encji, a odłączenie nie usuwa wymaganej historii audytowej. Brak trwałego trenowania, fine-tuningu i niejawnego dzielenia historii zapytań.

## 4. Bezpieczeństwo i prywatność — bramka wdrożeniowa (PSCP-093–095)

1. Kontrola dostępu jest w Aftory, nigdy w promptach lub samym modelu. Żądania i odpowiedzi nie przekraczają granic tenanta; autoryzacja każdego obiektu, rekordów historii, cache, indeksów, jobów i odnośników. Uprawnienie AI nie zastępuje RBAC ani prawa eksportu. Domyślna odmowa; Viewer i tokeny integracji bez dostępu do nowych operacji AI do czasu jawnej decyzji. Config: Administrator; użycie przez uprawnionego Security Managera/Operatora wyłącznie w ich istniejącym zakresie; przy rolach addytywnych zachować rozdzielenie akceptacji.
2. Ustalić klasy danych per funkcja: domyślnie ograniczone, w chmurze tylko minimalne, dopuszczone, zredagowane informacje (np. publiczne advisory i niesensytywne agregaty po zgodzie); SBOM, pełny inwentarz/wersje klienta, dane kontaktowe, hosty, logi, surowe dowody, dane uwierzytelniające nie wychodzą domyślnie do chmury. Sekrety, tokeny, dane uwierzytelniające i surowe szczególnie wrażliwe dokumenty są bezwarunkowo wyłączone z kontekstu AI; w trybie lokalnym dozwolone są wyłącznie minimalne metadane biznesowe i techniczne potrzebne do danej funkcji, po autoryzacji i sprawdzeniu polityki. Dalsze rozszerzenie kategorii przekazywanych do dostawcy zewnętrznego wymaga osobnego przeglądu bezpieczeństwa i decyzji właściciela. Żadnych rzeczywistych danych klientów w promptach developerskich, fixtures i testach. Redakcja i allowlist pól po stronie serwera, niezależna od modelu, z testami. Sam model lokalny też może logować payloady; administrator musi egzekwować izolację runtime, retencję, brak telemetrii zewnętrznej i ograniczenia licencji. Nie twierdzić, że lokalność sama gwarantuje prywatność.
3. Dla zewnętrznego dostawcy zweryfikować warunki przetwarzania danych, lokalizację, retencję i ewentualne używanie do treningu; udokumentować zakres i brak możliwości gwarantowania zachowania dostawcy przez Aftory. Cloud opt-in per funkcja/tenant, podgląd kategorii danych i zgodę można odwołać. Nie korzystać z bezpłatnego limitu bez zgody.
4. SSRF: wyłącznie zatwierdzone przez operatora hosty/adresy, porty, schematy i ścieżki; nie akceptować dowolnego URL od użytkownika lub modelu. Rozdzielić profile local/external (lokalna prywatna sieć tylko jawnie dopuszczona, nie każdy adres prywatny). Blokować nieoczekiwane adresy IPv4/IPv6, link-local/metadata, DNS rebinding, redirect, zmiany originu; weryfikować rzeczywisty cel połączenia, TLS dla połączeń poza izolowanym lokalnym labem, brak przekazywania sekretów przy zmianie originu. Testy połączeń także objęte polityką. Brak pośrednika zewnętrznego i niejawnego fallbacku dla Local only.
5. Prompt injection jest oczekiwanym wektorem: wszystkie advisory, pliki, teksty użytkownika i wyjścia modelu są niezaufane; odseparować instrukcje od danych, ograniczyć rozmiary, walidować, bez wykonywania kodu/SQL, shell, dowolnego HTTP czy narzędzi kontrolowanych przez model. Rendering jako bezpieczny tekst/oczyszczony Markdown, brak HTML aktywnego i linków poza sprawdzonymi źródłami; odpowiedź nie stanowi workflow lub uprawnienia. Testy na złośliwe polecenia w danych zewnętrznych, podszywanie się pod system, cross-tenant, wycieki, fikcyjne źródła, próby zmiany stanu i wysyłki.
6. Regresja bezpieczeństwa: deterministyczne wyniki identyczne przy AI wyłączonym, włączonym i niesprawnym; nie ma nowych fałszywych verified/fixed/closed, brak zmiany dowodów i kolejki alertów. Kryterium dotyczy zestawu testów, nie obietnicy zerowego ryzyka w praktyce.

## 5. P0 funkcje i scenariusze

### PSCP-093 — uniwersalny AI Gateway (FR-088–089)

Interfejs i jednolity kontrakt wywołania, typowane zadania/odpowiedzi, niezależność od dostawcy, syntetyczny fake adapter, stan unavailable/disabled, autoryzacja kontekstu, bezpieczna domyślna odmowa, integracja z jobami i limitami. Brak ruchu do rzeczywistych modeli i nowych ścieżek zapisu domeny w tym zadaniu. AC: testy T-AI-01/02/03/04, dokumentacja granic i należnych zmian bazy; ilustrowany główny tryb z AI Disabled.

### PSCP-094 — lokalne i zewnętrzne adaptery (FR-090–091)

Pierwszy zwalidowany profil Ollama, OpenAI-compatible i testy kontraktowe adapterów zewnętrznych zgodnie z §2; test możliwości/modelu, auth, błędów, limity odpowiedzi, timeouty, bezpieczne połączenie. Nie aktywować zewnętrznego ruchu na danych organizacji ani publicznych funkcji bez PSCP-095. AC: T-AI-02/03/05/06/10, rzeczywisty mały model lokalny na CPU i raport warunków (sprzęt, model/kwantyzacja, wersja, RAM, czas/cold start, concurrency, jakość na zadaniach syntetycznych). Jeśli sprzęt lokalny nie pozwala, zadanie pozostaje otwarte z jasno opisaną blokadą i testem kontraktowym; nie wymaga GPU ani konkretnego homelaba i nie wymusza zakupu. Statusy dostawców jawne.

### PSCP-095 — konfiguracja, prywatność, RBAC i audyt (FR-092–094)

Panel administratora, tryby, polityki per tenant/funkcja, allowlist instancji, bezpieczne sekrety, ograniczenia danych i kosztów oraz izolacja jobów i odpowiedzi, odwołanie i retencja, observability/runbook. AC: T-AI-01–06 oraz T-AI-09, negatywne testy API i workera; aktualizacja modelu zagrożeń docs/47, macierzy RBAC, runbooka i self-hosting docs/48/49 w PR; dopiero po akceptacji tej bramki rzeczywiste funkcje AI na danych organizacji.

### PSCP-096 — Vulnerability & Advisory Assistant (FR-095–096)

Na szczególe ustalenia/CVE wyjaśnia opis, znaczenie dla produktu według istniejącej korelacji, zakres wersji i zalecenia producenta dostępne w źródłach, pokazuje rozbieżności i unknown, sugeruje czego brakuje do oceny. Na podstawie zatwierdzonych danych i kontrolowanej listy odbiorców z PSCP-092 przygotowuje opcjonalny szkic komunikatu PL/EN (bez danych innych klientów, z wersją, źródłami, zakresem i ograniczeniami). Użytkownik przegląda i edytuje; modyfikacja istniejącej rewizji przechodzi standardową bramkę akceptacji i oddzielne jawne zlecenie wysyłki. Bez AI standardowy opis i szablon. AC: T-AI-07/08/09/10, w tym brak oficjalnej poprawki, konflikt advisory, unknown, złośliwy tekst producenta i nieprawdziwe twierdzenia.

### PSCP-097 — kontekstowy asystent danych Aftory (FR-097–098)

Read-only pytania z poziomu produktu, floty, podatności, kampanii i dowodów. Kontekst buduje dedykowana, ograniczona usługa danych wykorzystująca istniejące autoryzowane query services; filtrowanie i agregacje deterministycznie, z zakresem, mianownikiem, czasem i źródłami. RAG = retrieval autoryzowanych fragmentów, najpierw zwykłe wyszukiwanie/SQL po stronie Aftory, nie dowolny SQL z LLM. Embeddingi/wektorowy indeks wyłącznie gdy potrzebne, lokalnie lub po jawnej decyzji bezpieczeństwa; izolacja i usuwanie/odświeżanie indeksu per tenant/źródło. Nie wprowadzać obowiązkowej bazy wektorowej. Brak odpowiedzi przy braku danych, niepewność i ograniczenia jawne. Wstępna analiza dopuszczonych już zaimportowanych raportów lub dokumentów z powiązaniem do źródła (nie crawler Internetu). Przykładowe pytania: „Którzy klienci mają podatne wydania bez potwierdzonej poprawki?”, „Dlaczego dana instalacja jest unknown?”, „Które dowody są nieaktualne?”. AC: T-AI-01/04/07/09/10; testy z podobnymi nazwami dwóch tenantów, odwołaniem uprawnień, stanem mixed/unknown i niepełnym zakresem. Linki do konkretnych dozwolonych rekordów, bez nieautoryzowanych eksportów.

### PSCP-098 — narracja raportów i rekomendacje naprawcze (FR-099–100)

Opcjonalne podsumowanie techniczne, operatorskie i zarządcze dla istniejących raportów floty, kampanii, podatności i luk; narracja podlega przeglądowi, liczby i daty pobierane z tego samego deterministycznego snapshotu, nigdy liczone przez model. Dokumenty CRA: tylko pomoc redakcyjna i wskazanie braków na podstawie autoryzowanych źródeł, bez interpretacji obowiązków czy automatycznych zgłoszeń. Remediation Advisor wskazuje proponowane działania (np. sprawdzić advisory, zweryfikować wersję, pozyskać dowód runtime) i ograniczenia, nie wykonuje ich; planer, decyzja i zadania pozostają niezależne. Generacja wymaga uprawnienia do raportu, dane i rekomendacje jawnie rozdzielone od dowodów. AC: T-AI-07–10, przy wyłączonym AI identyczny deterministyczny raport, fikcyjna liczba/źródło lub sugestia zmiany stanu zostaje odrzucona lub oznaczona do ręcznego przeglądu, brak publikacji i automatycznych działań.

## 6. Walidacja i mierniki (plan, nie wyniki)

Pełna macierz w [docs/08 §7](08_TEST_VALIDATION.md): T-AI-01–10. Każdy PR: lokalny build/test/lint, SCA i przegląd licencji zależności oraz bezpieczeństwa, testy negatywne z syntetycznymi danymi, dowody w PR. Brak CI/CD projektu. Nie testować z danymi klientów, nie zakładać płatnych kont. Test deterministyczny porównuje baseline i trzy tryby pracy; test LLM porównuje fakty i źródła z oczekiwaną odpowiedzią eksperta, a nie literalne zdania.

Mierzyć: poprawność ugruntowania faktów i wskazanych źródeł, odsetek odpowiedzi odrzuconych/unknown, czas wykonania i warunki sprzętowe dla różnych krótkich zadań, obciążenie i izolację workerów, oszczędność czasu redakcji względem szablonu (na tych samych scenariuszach), koszt/zużycie przy istniejącym zewnętrznym profilu (jeśli dozwolony). Krytyczna bramka: brak cross-tenant leakage, nieautoryzowanych połączeń/zmian, fałszywego fixed/verified i automatycznej wysyłki w testach. Nie obiecywać SLA lub jakości dla wszystkich modeli; progi wydajności i wyboru modelu ustalić na bazie pomiaru lokalnego, np. późniejsze porównanie na homelabie. Słaby model może być przydatny do streszczania, ale nie musi nadawać się do każdego zadania; użytkownik może wybrać model per funkcja i zawsze przejść do ścieżki ręcznej.

## 7. Odroczone

Autonomiczni agenci, MCP/narzędzia z możliwością wykonywania operacji, autonomiczne wysyłki i naprawy, trenowanie własnego modelu, publiczny chatbot, masowe automatyczne oceny CVE przez LLM, zaawansowany RAG wymagający obowiązkowej nowej infrastruktury. Dalsza rozbudowa po odrębnej decyzji i modelu zagrożeń. Afi pozostaje maskotką, nie asystentem (docs/13).
