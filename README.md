# Aftory

**Dokumentacja MVP v0.7 | status: projekt do zatwierdzenia | 2026-11-28**

**Aftory** to zatwierdzona nazwa produktu. Jest to platforma Post-Release Intelligence dla producentów oprogramowania biznesowego, z Product Security Operations jako kluczowym zastosowaniem. Łączy informacje o wydaniach, podatnościach, instalacjach klientów i dowodach ich aktualnego stanu. Nie zastępuje skanerów, CI/CD, CRM, ITSM ani mechanizmów dystrybucji.

Aftory jest platformą niezależną technologicznie, przeznaczoną do zarządzania cyklem życia wydań, bezpieczeństwem oraz weryfikacją stanu oprogramowania wdrożonego w rozproszonych środowiskach klientów. Obsługa poszczególnych technologii realizowana jest poprzez rozszerzalny system kolektorów, SDK, adapterów i otwartych kontraktów integracyjnych.

**Zakres wsparcia:** rdzeń i kontrakty są wielotechnologiczne; natywne narzędzia pomiarowe MVP są referencyjnie .NET. IIS nie jest wymagany. Aktualny stan implementacji, zakres MVP oraz kierunki po MVP: [macierz wsparcia technologicznego](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego).

> Security doesn’t end at release.

> Bezpieczeństwo nie kończy się na wydaniu.

PSCP pozostaje prefiksem technicznych identyfikatorów backlogu, aby nie zrywać powiązań.

W tym repozytorium słowo „chroniony” zawsze dotyczy wskazanej podatności, zdefiniowanego zakresu i czasu obserwacji, a nie ogólnej gwarancji bezpieczeństwa.

## Dokumenty

| Dokument | Przeznaczenie |
|---|---|
| [Wizja produktu](docs/01_PRODUCT_VISION.md) | Problem, klient, wartość, pozycjonowanie, hipotezy |
| [Zakres MVP](docs/02_MVP_SCOPE.md) | Granice pierwszego wydania i kryteria sukcesu |
| [Wymagania funkcjonalne](docs/03_FUNCTIONAL_REQUIREMENTS.md) | Numerowane wymagania, kryteria akceptacji |
| [Procesy biznesowe i UX](docs/04_WORKFLOWS_UX.md) | Przepływy end-to-end, ekrany, role, stany |
| [Model domenowy i reguły](docs/05_DOMAIN_MODEL.md) | Encje, tożsamość, silnik dowodów i planner |
| [Architektura i integracje](docs/06_ARCHITECTURE_INTEGRATIONS.md) | Proponowany stos, moduły, API, kontrakty |
| [Bezpieczeństwo i NFR](docs/07_SECURITY_NFR.md) | Threat model, izolacja, integralność, operacje |
| [Testy i walidacja](docs/08_TEST_VALIDATION.md) | Testy, laboratorium, benchmark, bramki GO/NO-GO |
| [Decyzje i ryzyka](docs/09_DECISIONS_RISKS.md) | ADR-lite, otwarte pytania, ryzyka i źródła |
| [Marka i maskotka](docs/10_BRAND_IDENTITY.md) | Pozycjonowanie, Afi, język marki i marketing |
| [Design system](docs/11_DESIGN_SYSTEM.md) | Tokeny, komponenty, UI platformy, dostępność |
| [Strona marketingowa](docs/12_MARKETING_WEBSITE.md) | Struktura, copy PL/EN, interakcje i wymagania publikacji |
| [System maskotki Afi Peak](docs/13_MASCOT_SYSTEM.md) | Oficjalna sylwetka, mimika, animacje, zasady marketingu |
| [Afi Character Studio](prototypes/afi-studio.html) | Lokalny podgląd i eksport wariantów SVG |
| [Strona publiczna](web/site/README.md) | Implementacja strony PL/EN (PSCP-072), uruchamiana lokalnie |
| [Kontrakty v1](contracts/README.md) | OpenAPI, JSON Schema zdarzeń i manifestów, szablony CSV, wersjonowanie i model migracji (PSCP-004) |
| [Laboratorium](lab/README.md) | Powtarzalny lab PSCP-002: 3 buildy, SBOM/SCA, 4 instalacje, manifest runtime |
| [Praca lokalna z platformą](DEVELOPMENT.md) | Uruchomienie stacku Compose, praca nad kodem, lokalne skrypty kontroli |
| [Monitoring podatności i komunikacja](docs/64_CONTINUOUS_VULNERABILITY_RESPONSE.md) | Najwyższy priorytet implementacji P0 / NEXT: korelacja advisory/SBOM 24/7, alerty i komunikacja zatwierdzana przez człowieka (ADR-027, planowana funkcjonalność) |
| [TO_DO_TASKS.md](TO_DO_TASKS.md) | Backlog implementacyjny i kolejność realizacji |
| [DONE_TASKS.md](DONE_TASKS.md) | Rejestr zakończonych prac |
| [AGENTS.md](AGENTS.md) | Reguły pracy w repozytorium, także dla agentów AI |
| [Post-Release Intelligence](docs/15_POST_RELEASE_INTELLIGENCE.md) | Collector SDK, ciągła kontrola instalacji, self-hosted, CRA i go-to-market |
| [AI & LLM Integration (plan P0)](docs/67_AI_LLM_INTEGRATION.md) | Opcjonalna warstwa local-first i BYOK, analiza podatności, szkice, read-only asystent i raporty; plan, nie gotowa funkcja |
| [Rejestr decyzji PSCP-001](docs/16_DECISION_RECORD.md) | Decyzje startowe implementacji, statusy ADR, przypisanie otwartych kwestii |
| [CRA: zakres i luki](docs/77_CRA_SCOPE.md) | Kogo dotyczy rozporządzenie, co Aftory daje, czego brakuje, plan do 11.12.2027 |
| [Porównanie z konkurencją](docs/78_COMPETITORS.md) | Najbliżsi konkurenci, różnice i najważniejsze rzeczy do dodania |
| [Koszty dla firmy](docs/95_COST_COMPARISON.md) | Cenniki dla trzech wielkości firm, serwer, praca i codzienne użycie |
| [Demo w przeglądarce](docs/96_BROWSER_DEMO.md) | Zmyślona firma na prawdziwym interfejsie, nagranie danych, odświeżanie |
| [Wbudowana instrukcja](docs/97_BUILT_IN_GUIDE.md) | Instrukcje krok po kroku w aplikacji, role, jak dopisać kolejną |
| [Słownik i teksty aplikacji](docs/98_GLOSSARY.md) | Jedna nazwa na jedno pojęcie, PL i EN, oraz zasady pisania tekstów |
| [Planer luk całej firmy](docs/99_GAP_PLANNER.md) | Jeden plan dla wszystkich kampanii: co liczy, jak zatwierdzić, granice |
| [Zespoły, dyżury i eskalacja](docs/101_TEAMS_ESCALATION.md) | Kto dowiaduje się o alercie, co się dzieje, gdy nikt nie odpowie, i jak przekazać go innemu działowi |
| [Terminy reakcji](docs/102_RESPONSE_TIMES.md) | Ile czasu firma daje sobie na przyjęcie, ocenę i zamknięcie alertu i kto słyszy o spóźnieniu |
| [Przepływy „gdy… to…”](docs/103_FLOWS.md) | Co Aftory robi samo, gdy z alertem coś się dzieje, i czego nigdy nie zrobi bez człowieka |
| [Konta w Aftory i domena Windows](docs/105_LOCAL_ACCOUNTS.md) | Logowanie bez dostawcy tożsamości: hasła, blokady, link do nowego hasła, Active Directory |
| [Poczta](docs/106_MAIL.md) | Skrzynka SMTP organizacji: zaproszenia, linki, alerty i komunikaty e-mailem |
| [Podłączenie produktu jednym poleceniem](docs/107_CONNECT_PRODUCT.md) | aftory-connect: co zmienia w projekcie, co wysyła, kod podłączenia i czego nie obsługuje |
| [Czy podatna biblioteka działa u klienta](docs/108_LIBRARY_USE.md) | Skąd Aftory to wie, kiedy mówi „nie wiadomo” i dlaczego „niezaładowana” nie znaczy „bezpieczna” |
| [Statystyki odwiedzin strony](docs/109_WEBSITE_STATISTICS.md) | Co liczy strona marketingowa za zgodą, jak uruchomić Umami i jak czytać wyniki |
| [Odpowiedź na skan klienta](docs/112_CUSTOMER_SCANS.md) | Co można wgrać, skąd biorą się odpowiedzi i kiedy Aftory mówi „sprawdzamy” |
| [Stan znanych podatności u klientów](docs/113_KNOWN_VULNERABILITIES.md) | Kto jest podatny, co znaczy „Brak znanych” i dlaczego alert bez klientów stoi na końcu |
| [Znane problemy (planowane)](docs/114_KNOWN_ISSUES.md) | Specyfikacja: których klientów dotyczy błąd produktu i kto ma już poprawkę |
| [Ścieżki aktualizacji (planowane)](docs/115_UPGRADE_INTELLIGENCE.md) | Specyfikacja: wymagania wydań, dozwolone przejścia i plan dla klienta, bez wykonywania aktualizacji |
| [Strategia poprawek (planowane)](docs/116_PATCH_STRATEGY.md) | Specyfikacja: porównanie, w których gałęziach wydać poprawkę i kogo obejmie |
| [Zakup subskrypcji online](docs/110_ONLINE_PURCHASE.md) | Strona zakupu, sklep wydający klucze, tryb próbny, uruchomienie ze Stripe i kroki przed sprzedażą |
| [Asystent AI firmy czyta dane z Aftory](docs/111_AI_ASSISTANT_MCP.md) | Jak podłączyć Claude lub innego asystenta, co wychodzi z Aftory, kto to włącza i o co można pytać |
| [Uprawnienia do produktów](docs/104_PRODUCT_PERMISSIONS.md) | Jak ograniczyć osobę do wybranych produktów, co wtedy widzi i czym to jest sprawdzane |
| [Próba alarmowa](docs/100_DRILL.md) | Co by było, gdyby dziś wyszła podatność w składniku: reguły i granice |
| [Zasady licencjonowania](docs/14_LICENSING.md) | Model komercyjny, dystrybucja, obowiązki i wyjątki PolyForm |
| [Art direction witryny](docs/15_WEBSITE_ART_DIRECTION.md) | Paleta, materiały, światło, obiekty 3D, Afi, storyboard, system ruchu i budżet wydajności (v13) |
| [Przyjmowanie zgłoszeń podatności](docs/81_VULNERABILITY_REPORTS.md) | Skrzynka zgłoszeń, terminy, `security.txt`, wzór polityki, formularz publiczny |
| [Publiczne komunikaty w CSAF 2.0](docs/82_PUBLIC_ADVISORIES.md) | Z zatwierdzonego komunikatu, bez danych klientów, z podpisem OpenPGP; JSON i HTML do wstawienia na stronę |
| [Dokumentacja techniczna wydania](docs/83_TECHNICAL_FILE.md) | Lista braków według załącznika VII CRA, dokumenty z wersjami i paczka ZIP z manifestem SHA-256; bez stwierdzania zgodności |
| [Widok dla klienta](docs/84_CUSTOMER_VIEW.md) | Klient czyta swoje instalacje, komunikaty, SBOM i VEX na osobnym portalu albo z zaszyfrowanego pliku, bez konta i bez dostępu do Aftory |
| [Specyfikacja kolektora](docs/85_COLLECTOR_SPEC.md) | Co robi każdy Collector SDK, wspólny zestaw testów zgodności i zapis wydania złożonego z tysięcy plików źródłowych |
| [SDK dla Pythona](docs/86_COLLECTOR_SDK_PYTHON.md) | Co kolektor uznaje za wydanie aplikacji w Pythonie, kilka procesów (Gunicorn, Celery), manifest i ograniczenia |
| [SDK dla Node.js](docs/87_COLLECTOR_SDK_NODE.md) | To samo dla JavaScriptu i TypeScriptu: dowód z pamięci V8, bundle, klaster, manifest i ograniczenia |
| [SDK dla C i C++](docs/88_COLLECTOR_SDK_NATIVE.md) | Biblioteka dla programów na Linuksie i Windows: dowód z jądra, biblioteki współdzielone i linkowanie statyczne, podmiana plików, procesy robocze, manifest |
| [SDK dla PHP](docs/89_COLLECTOR_SDK_PHP.md) | Pakiet Composer dla PHP-FPM i procesów CLI: co z OPcache jest dowodem, kto wysyła heartbeat, manifest i ograniczenia |
| [SDK dla Go i Rust](docs/90_COLLECTOR_SDK_GO_RUST.md) | Programy w jednym statycznym pliku na Linuksie: skrót tego, co uruchomiono, oba pakiety, manifest i ograniczenia |
| [Klucz licencji](docs/91_LICENSE_KEY.md) | Format klucza, limit i 90 dni, co nigdy nie jest blokowane, odnawianie i wydawanie kluczy przez właściciela |
| [Polityka bezpieczeństwa](SECURITY.md) | Jak zgłosić podatność w Aftory i czego się spodziewać (EN i PL) |
| [Ocena ryzyka Aftory](docs/92_RISK_ASSESSMENT.md) | Przeznaczenie, przewidywane błędne użycie, wymagania załącznika I CRA i ryzyka, które zostają |
| [Podatność lub incydent w samym Aftory](docs/93_REPORTING_PROCEDURE.md) | Procedura opiekuna: kiedy i gdzie zgłosić, terminy, naprawa, powiadomienie użytkowników |
| [Informacje o bezpieczeństwie dla użytkownika](docs/94_SECURITY_INFORMATION.md) | Bezpieczne używanie, aktualizacje, okres wsparcia i usunięcie danych (PL i EN), trafia do paczki |
| [Mapa funkcji](docs/80_FEATURE_MAP.md) | Co Aftory już ma, a co trzeba dodać, z numerami zadań |
| [Community, umowa komercyjna i cennik](docs/79_COMMERCIAL_TERMS.md) | Wersja 1.0 dokumentów, podstawy prawne i ceny; umowy od pierwszego publicznego wydania |
| [LICENSE.md](LICENSE.md) | Oficjalny tekst PolyForm Noncommercial 1.0.0 |
| [NOTICE.md](NOTICE.md) | Właściciel praw, kontakt licencyjny i noty komponentów |

## Zasady rozwoju i licencjonowania

**Local-first.** GitHub służy do wersjonowania, branchy, PR, przeglądu kodu i pobierania wydań. Build, testy, lint, SCA, skan sekretów i SBOM uruchamiamy lokalnie według powtarzalnych skryptów. Jedyny workflow GitHub Actions, `.github/workflows/release.yml`, na żądanie właściciela buduje i sprawdza paczki dla klientów i zostawia je jako szkic wydania ([docs/49 §7](docs/49_SELF_HOSTED.md), ADR-037). Dalsza automatyzacja repozytorium wymaga wyraźnej decyzji właściciela i uzgodnienia kosztów. Nie dotyczy to funkcji produktu służących do integracji z istniejącym CI/CD klientów (w tym Azure DevOps).

**Licencjonowanie:** Aftory jest produktem source-available na licencji [PolyForm Noncommercial License 1.0.0](LICENSE.md) (`PolyForm-Noncommercial-1.0.0`). Bezpłatne są zastosowania dozwolone przez PolyForm, w tym niekomercyjne i użycie przez organizacje wskazane w klauzuli Noncommercial Organizations. Użytek komercyjny nieobjęty tą licencją (np. typowy użytek wewnętrzny przedsiębiorstwa, JDG, B2B i usługi na rzecz klientów) wymaga odrębnego uprawnienia komercyjnego: odpłatnej umowy lub wyraźnie udzielonej bezpłatnej licencji Community. Zasada dotyczy także self-hostingu. [Aftory Community](legal/AFTORY_COMMUNITY.md) jest bezpłatna dla firm do 10 aktywnych instalacji, po potwierdzeniu zgłoszenia e-mailem, od pierwszego publicznego wydania. Bezpłatna licencja nie obejmuje kosztów hostingu, infrastruktury ani umownego wsparcia. Nie jest to licencja open source. Szczegóły modelu i obowiązki dystrybucyjne: [zasady licencjonowania](docs/14_LICENSING.md). [Cennik i umowa](docs/79_COMMERCIAL_TERMS.md) są publiczne; nie ma automatycznej sprzedaży ani billingu.

## Punkt wyjścia

Dotychczasowy PoC to lokalny HTML z syntetycznym rejestrem 20 instalacji, 23 węzłami, trzema wydaniami, dwiema fikcyjnymi podatnościami i 14 akcjami weryfikacyjnymi. Kod PoC zawiera 21 testów logiki. Nie jest działającym backendem ani produkcyjnym systemem bezpieczeństwa. Nie ma konektorów, uwierzytelniania źródeł, izolacji tenantów ani niezależnego potwierdzenia runtime. Nie włączamy fikcyjnych danych do środowisk klientów.

## Jak zacząć

1. Zatwierdzić zakres i decyzje architektoniczne oraz szczegóły identyfikacji wizualnej.
2. Zrealizować lokalnie zadania P0 w kolejności zależności z backlogu, zaczynając od laboratorium i kontraktów danych.
3. Zweryfikować pionowy przepływ: wydanie → ustalenie bezpieczeństwa → instalacja → dowód → ocena → kampania → ponowna weryfikacja.
4. Nie wdrażać u rzeczywistych klientów przed spełnieniem bramki bezpieczeństwa i uzyskaniem odpowiednich zgód.
5. Równolegle walidować wartość komercyjną; nie interpretować ukończonej implementacji jako potwierdzenia popytu.

## Status repozytorium

Repozytorium zawiera dokumentację, stronę publiczną (`web/site`) i rozwijaną implementację platformy (`src/`, `tests/`, `infra/`, `scripts/`); zob. [DEVELOPMENT.md](DEVELOPMENT.md). Aktualny stan zakończonych prac określa [DONE_TASKS.md](DONE_TASKS.md), a wymagania MUST definiują zakres MVP, nie gotowość całego produktu. Wsparcie technologiczne opisuje [docs/15 §2.1](docs/15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego). Nazwa Aftory jest zaakceptowana; dostępność prawna nazwy wymaga weryfikacji. Znak Aftermark, paleta oraz sylwetka Afi Peak są zaakceptowane. OpenBot jest wyłącznie referencją jakości wykonania, nie wzorcem layoutu. Aftory wymaga niezależnego projektu strony i platformy zgodnie z docs/10–13 i ADR-020. Poprzednie prototypy strony wycofano z roli referencji; nie tworzymy kolejnych samodzielnych prototypów `aftory-home.html`. Stos technologiczny, pozostałe szczegóły UI i cele ilościowe pozostają propozycjami do zatwierdzenia. Projekt docelowej strony nie jest jeszcze zatwierdzony. Pakiet zachowuje studio maskotki i assety; nie zawiera odrzuconego prototypu strony.

## Kierunek 2026-12-01 (PSCP-079)

Self-hosted-first, SaaS-ready: najpierw powtarzalny produkt do samodzielnego wdrożenia, następnie ewentualny SaaS na podstawie odrębnej decyzji. Zachowujemy wszystkie P0, w tym Evidence Gap Planner, i rozszerzamy je o opcjonalny Aftory Collector SDK dla .NET oraz bieżące monitorowanie floty: wersje, wsparcie/EOL, zaległe aktualizacje, niespójności węzłów i raporty. CRA jest kierunkiem rozwoju, nie deklaracją zgodności. Planowany Aftory Community: ograniczony bezpłatny użytek komercyjny na odrębnych warunkach, bez zmian PolyForm. Zob. ADR-021–025 i docs/15. To kierunek i zakres zadań; stan realizacji poszczególnych funkcji sprawdzaj w DONE_TASKS.md oraz w macierzy wsparcia.
