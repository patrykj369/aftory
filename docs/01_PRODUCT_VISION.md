# 01. Wizja produktu i uzasadnienie biznesowe

[← Indeks](../README.md) · [Zakres MVP →](02_MVP_SCOPE.md)

## 1. Problem

Producent aplikacji B2B może znać podatności swoich komponentów i wiedzieć, że wydał poprawkę, ale nie mieć aktualnej, wiarygodnej informacji o tym, które wersje faktycznie działają u klientów. Dane są rozproszone między systemami budowania, skanerami, rejestrem licencji, CRM, ITSM, monitoringiem i ręcznymi deklaracjami. W środowiskach on-premise producent nie zawsze posiada dostęp do infrastruktury klienta. Każda instalacja może składać się z kilku węzłów, a aktualizacje i rollbacki odbywają się niezależnie.

Konsekwencją są ręczna identyfikacja zakresu wpływu, powielanie pracy, opóźniona komunikacja i możliwość przedwczesnego zamknięcia problemu bezpieczeństwa. Brak informacji nie oznacza braku podatności. Pobranie instalatora nie oznacza uruchomienia poprawionej wersji.

## 2. Pierwszy segment klientów (hipoteza ICP)

Niezależni producenci własnego oprogramowania biznesowego (ISV), początkowo Polska i UE, docelowo także inne rynki. Preferowany segment to 10–200 pracowników, 20–500 niezależnych instalacji, kilka utrzymywanych wydań oraz własne działy wsparcia i wdrożeń. Szczególnie interesujące: ERP, WMS, ITSM, PPM, systemy ewidencyjne i aplikacje specjalistyczne oparte o .NET, IIS i Windows Server, także hybrydowe. To opis grupy docelowej, nie dowód wielkości rynku.

| Osoba | Potrzeba | Obecne substytuty |
|---|---|---|
| Product Security / PSIRT | Ustalenie wpływu podatności na produkt i klientów | SCA, SBOM, arkusze, e-mail |
| DevOps / Release Manager | Powiązanie poprawki z wydaniami i artefaktami | CI/CD, dokumentacja wydań |
| Support / Implementation | Lista klientów, kolejność i sposób kontaktu | CRM, ITSM, ręczne listy |
| Kierownik techniczny | Rzeczywisty stan kampanii i audytowalność decyzji | Raporty, spotkania, dashboardy |
| Administrator klienta | Możliwość przekazania minimalnego dowodu bez oddawania kontroli nad infrastrukturą | Skrypty, raporty, ticket |

Kupujący ekonomiczny (do weryfikacji): CTO, kierownik IT/security lub właściciel producenta. Użytkownik końcowy produktu producenta nie jest podstawowym nabywcą PSCP.

Pierwszy segment .NET/Windows/IIS jest wyborem na start (ADR-001), nie ograniczeniem docelowego rynku ani wymaganiem, aby aplikacja korzystała z IIS. Aftory jest platformą niezależną technologicznie, przeznaczoną do zarządzania cyklem życia wydań, bezpieczeństwem oraz weryfikacją stanu oprogramowania wdrożonego w rozproszonych środowiskach klientów. Obsługa poszczególnych technologii realizowana jest poprzez rozszerzalny system kolektorów, SDK, adapterów i otwartych kontraktów integracyjnych. Szczegółowa [macierz wsparcia](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) rozróżnia możliwości rdzenia od natywnych narzędzi.

## 3. Propozycja wartości

- Jeden model produktu, wydania, instalacji i węzła, niezależny od narzędzia dystrybucji.
- Oddzielenie podatności komponentu od zaakceptowanej oceny wpływu na wydanie i obserwowanego stanu konkretnej instalacji.
- Jawne rozróżnienie stanów potwierdzonych, nieznanych, nieaktualnych i sprzecznych.
- Minimalny plan pozyskania brakujących dowodów (Evidence Gap Planner), zamiast ręcznego wykonywania każdej kontroli.
- Zamknięcie kampanii wyłącznie na podstawie jawnych dowodów lub udokumentowanych wyjątków; wyjątek nie oznacza poprawki.

### Jobs to be done

Gdy pojawi się podatność dotycząca produktu, chcę szybko określić, które wydania i instalacje wymagają działania, a w przypadku braków danych chcę otrzymać wykonalny plan weryfikacji. Gdy poprawka zostanie opublikowana, chcę śledzić jej faktyczne wdrożenie, bez mylenia deklaracji z dowodem technicznym.

## 4. Pozycjonowanie i konkurencja

PSCP jest warstwą koordynacji Product SecOps, a nie skanerem, systemem dystrybucji, EDR, SIEM, GRC czy certyfikatorem CRA. Wcześniejsze badanie wskazało znaczące nakładanie zakresu z Distr i ArtefactFlow oraz częściowe z Cybellum, Replicated i Dependency-Track. Niezależność od agenta czy import SBOM nie są unikatowe. Aktualne porównanie: [docs/78](78_COMPETITORS.md).

**Kandydat na wyróżnik:** Evidence Gap Planner optymalizujący dobór dostępnych działań weryfikacyjnych na podstawie kosztu, pokrycia luk i ograniczeń dostępu. Różnica ma dotyczyć rzeczywistej redukcji pracy przy tym samym rygorze dowodowym. Nie ustalono wyłączności rynkowej ani ochrony patentowej. Uczciwe pozycjonowanie: „optymalizacja pozyskiwania dowodów”, bez twierdzeń „jedyny na świecie”.

## 5. Hipotezy i miary

| ID | Hipoteza | Sposób sprawdzenia |
|---|---|---|
| H-01 | Problem występuje regularnie u niezależnych ISV | Wywiady o ostatnich rzeczywistych akcjach |
| H-02 | Dane można uzyskać bez wymiany dystrybucji i stałego agenta | Retrospekcja na danych trzech firm, laboratorium |
| H-03 | Planner ogranicza koszt ręcznych kontroli | Benchmark przy równym pokryciu i rygorze |
| H-04 | Decyzje są bardziej wiarygodne niż samo śledzenie statusów ticketów | Testy negatywne, niezależny przegląd dowodów |
| H-05 | Klient zapłaci za platformę | Kupione licencje po publicznym wydaniu; nie deklaracje zainteresowania |

Cele i metody są w [08_TEST_VALIDATION.md](08_TEST_VALIDATION.md). CRA jest katalizatorem, nie jedyną wartością produktu. Żadna funkcja MVP nie jest gwarancją zgodności prawnej.

## 6. Model licencjonowania i komercjalizacji

Aftory jest produktem source-available na licencji [PolyForm Noncommercial License 1.0.0](../LICENSE.md) (`PolyForm-Noncommercial-1.0.0`). Bezpłatne są zastosowania dozwolone przez PolyForm, w tym niekomercyjne i użycie przez organizacje wskazane w klauzuli Noncommercial Organizations. Użytek komercyjny nieobjęty tą licencją (np. typowy użytek wewnętrzny przedsiębiorstwa, JDG, B2B i usługi na rzecz klientów) wymaga odrębnego uprawnienia komercyjnego: odpłatnej umowy lub wyraźnie udzielonej bezpłatnej licencji Community. Zasada dotyczy także self-hostingu. Community w wersji 1.0 obejmuje do 10 aktywnych instalacji, po potwierdzeniu e-mailem ([docs/79](79_COMMERCIAL_TERMS.md)). Bezpłatna licencja nie obejmuje kosztów hostingu, infrastruktury ani umownego wsparcia. Nie jest to licencja open source. Szczegóły modelu i obowiązki dystrybucyjne: [zasady licencjonowania](14_LICENSING.md).

Do publikacji wersji 1.0 umów licencja komercyjna i jej ewentualne wyjątki są uzgadniane indywidualnie i dokumentowane ręcznie. Ceny, okresy rozliczeniowe, limity i warianty komercyjne pozostają do walidacji; brak automatycznych płatności. Kontrola limitu przez podpisany klucz licencji: ADR-034, [docs/91](91_LICENSE_KEY.md).

## 7. Kierunek po MVP

Rozszerzenie zakresu na więcej technologii i integracji, historyczną rekonstrukcję stanu wiedzy (Security Time Machine), prywatnościową wymianę dowodów i automatyzację kampanii. Warunkiem jest potwierdzenie wartości pierwszego przepływu, a nie liczba funkcji.

## Marka

Aftory (after + story) jest zaakceptowaną nazwą produktu. Kategoria: Post-Release Intelligence Platform; Product Security Operations jest kluczowym obszarem zastosowania. Hasło: Security doesn’t end at release. Zasady komunikacji i odróżnienia od innych marek: [10_BRAND_IDENTITY.md](10_BRAND_IDENTITY.md).

## 8. Kierunek produktu (2026-12-01)

Aftory = **Post-Release Intelligence Platform**: Fleet Intelligence (instalacje, węzły, wersje, świeżość), Release Intelligence (adopcja, EOL, zaległości, rollback), Security Intelligence (ekspozycja i kampanie) oraz Evidence Intelligence (pochodzenie, jakość, audyt, planer). Jedna baza dowodowa, nie cztery oddzielne produkty. Hasło „Security doesn’t end at release” pozostaje.

Wartość codzienna: monitorowanie i raportowanie stanu floty również bez aktywnej kampanii CVE. Collector SDK .NET jest opcjonalnym sposobem pozyskiwania obserwacji, obok API, importów i pomiarów operatorskich. Role Product Security/PSIRT opisują odpowiedzialność, nie wymagane stanowisko; administrator, DevOps lub programista mogą łączyć role zgodnie z RBAC.

Strategia: najpierw self-hosted; SaaS dopiero po odrębnej decyzji. Konkurujemy dostępnością cenową, source-available, kontrolą danych, prostym onboardingiem, niezależnością od dystrybucji i charakterystyczną komunikacją produktową. Przewaga cenowa jest hipotezą do pomiaru TCO, nie stwierdzeniem, że każdy konkurent jest droższy. CRA jest katalizatorem oraz kierunkiem roadmapy przed 11.12.2027, nie obietnicą automatycznej zgodności. Zachować pełny MVP i walidację, również dla planera. Szczegóły docs/15.

## 9. Błędy produktu, aktualizacje i strategia poprawek (decyzja właściciela 2026-12-30)

Zbudowane 2026-12-31 (PSCP-176–192, PR #164), czekają na przyjęcie przez właściciela. Pierwsza część Aftory odpowiada, kogo dotyczy podatność i czy poprawka naprawdę działa. Te trzy obszary odpowiadają na pytania, na które producent odpowiadał dotąd arkuszem albo przeczuciem:

| Pytanie | Obszar | Specyfikacja |
|---|---|---|
| Kogo dotyczy ten błąd produktu i kto ma już poprawkę? | Known Issue Intelligence | [docs/114](114_KNOWN_ISSUES.md) |
| Czy ten klient może przejść na nowe wydanie i co musi wcześniej zrobić? | Upgrade Intelligence | [docs/115](115_UPGRADE_INTELLIGENCE.md) |
| W których gałęziach wydać poprawkę i kto zostanie bez niej? | Patch Strategy Engine | [docs/116](116_PATCH_STRATEGY.md) |

Korzyść biznesowa: Aftory staje się potrzebne przy każdym wydaniu, a nie tylko przy podatności, i dla wsparcia oraz wdrożeń, nie tylko dla bezpieczeństwa. To hipoteza (H-06), nie wynik badań. Obszary korzystają z tej samej bazy instalacji i tych samych dowodów, więc nie są osobnymi produktami.

| ID | Hipoteza | Sposób sprawdzenia |
|---|---|---|
| H-06 | Producenci użyją analizy wpływu także dla zwykłych błędów i aktualizacji | Pytania i zgłoszenia firm po pierwszym wydaniu (PSCP-112); użycie po PSCP-179, za zgodą firmy |

Granice pozycjonowania z §4 zostają: Aftory nie jest helpdeskiem, ITSM, backlogiem programistów ani systemem dystrybucji i nie wykonuje aktualizacji.
