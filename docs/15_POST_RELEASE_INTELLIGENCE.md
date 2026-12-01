# 15. Post-Release Intelligence Platform — kierunek i wymagania

Status: kierunek uzgodniony z właścicielem 2026-12-01, szczegóły implementacji i licencji do akceptacji w PR. Nie jest deklaracją gotowości produktu. [Wizja](01_PRODUCT_VISION.md) · [MVP](02_MVP_SCOPE.md) · [ADR](09_DECISIONS_RISKS.md) · [Licencje](14_LICENSING.md).

## 1. Produkt

Cztery perspektywy wspólnego modelu: Fleet (co działa i gdzie), Release (adopcja, wsparcie/EOL, zaległe aktualizacje, drift), Security (CVE, zasięg, kampanie), Evidence (źródła, świeżość, konflikty, planer). Produkt nie zastępuje SCA, CI/CD, dystrybucji, CRM lub ITSM. Nie redukować wcześniejszego MVP: jego zakres ma też wartość edukacyjną DevOps dla właściciela. Zachować bramki G1–G5, rygor dowodowy, wszystkie istniejące P0 oraz kontrolę kosztów. Role są funkcjonalne i mogą być łączone w małych zespołach.

## 2. Collector SDK

Pierwszy pakiet .NET, z możliwością integracji z ASP.NET Core/IIS i workerem. Dobrowolny opt-in przez producenta i zgodnie z warunkami klienta. Zdarzenie po starcie/restart, okresowy heartbeat, stabilne identyfikatory instalacji/węzła/źródła, build ID, zakres aktywnych artefaktów i digest, czas obserwacji i event ID. Wysyłka HTTPS wyłącznie do skonfigurowanego endpointu self-hosted; żadnego obowiązkowego telefonu do dostawcy. Scoped credential, rotacja, revocation, bounded retry/backoff, limity, timeout, bezpieczne logi i opt-out. Nie zbierać danych biznesowych, użytkowników, haseł ani niepowiązanych procesów. Brak zdalnych poleceń. SDK nie zastępuje alternatywnego API/importu/pomiaru operatorskiego ani niezależnej atestacji. Obserwacja niepełna, nieaktualna lub sprzeczna nie jest potwierdzeniem poprawki. Dodatkowe platformy po MVP. Prawa dystrybucji biblioteki w aplikacjach klientów uzgodnić przed wydaniem.

## 3. Bieżące działanie

Operator ustala wspierane wydania, kanał, zalecany/minimalny build, EOL, termin i wyjątki. Worker lokalny oraz ocena na odczycie wykrywają nieaktualność danych, opóźnione aktualizacje, brak wsparcia, nieznane wersje, nieoczekiwaną rozbieżność węzłów, rollback. Planowany rollout może czasowo dopuszczać mieszane wersje. Dashboard pokazuje przyczyny, czas, zakres oraz drill-down do dowodu. Cykliczny raport z historią i eksportem podaje mianownik, stany unknown/stale, politykę i snapshot. Nie utożsamia EOL z CVE ani aktualnego wydania z bezpieczeństwem całego systemu. Bez konieczności aktywnej kampanii.

## 4. Dystrybucja i operacje

Self-hosted-first: Docker Compose, prosty onboarding, bez obowiązkowego hostingu dostawcy, healthcheck, TLS, sekrety, RBAC/OIDC, backup/restore, wersjonowane artefakty, migracje i upgrade/rollback. SaaS-ready: wspólny kod, izolacja, konfiguracja i kontrakty, nie równoległy deployment. SaaS tylko po odrębnej decyzji właściciela. Nadal obowiązuje ADR-013, lokalne testy bez CI/CD projektu. Community i komercyjne wydanie nie różnią się rygorem zabezpieczeń. Współczesny stack pozostaje okazją do rozwoju kompetencji DevOps, nie powodem do budowania zbędnych usług.

## 5. CRA — plan orientacyjny

Źródło: [rozporządzenie (UE) 2024/2847](https://eur-lex.europa.eu/eli/reg/2024/2847/oj). Obowiązki raportowania z art. 14 stosuje się od 11.09.2026; zasadnicze wymagania od 11.12.2027. Ocenić zakres zastosowania do klientów i do samego Aftory. 
- Q1 2027: mapa obowiązków i luk, lab oraz kontrakty, kontakt z potencjalnymi klientami.
- Q2 2027: działający pionowy przepływ z SDK i Fleet Intelligence, benchmark oraz prototyp raportów.
- Q3 2027: self-hosted, kontrolowane pilotaże, testy bezpieczeństwa i ciągłości.
- Q4 2027: zamknięcie zweryfikowanych luk priorytetowych przed 11.12.2027, przegląd prawny i komunikacja bez obietnic certyfikacji.

To orientacyjne cele, nie terminy gwarantowane ani nowe zobowiązania prawne. Funkcje wspierają identyfikację ekspozycji, obsługę podatności i ślad dowodowy; CRA nie wymaga zakupu Aftory ani konkretnej telemetrii. Pełne raportowanie organom wymaga osobnej specyfikacji.

## 6. Go-to-market i licencja

Cel: dostępna cenowo alternatywa dla niezależnych producentów .NET/Windows/on-prem i hybrydowych, z prostą instalacją i niezależnością od dystrybucji. Weryfikować przewagę kosztową na porównywalnych planach i TCO. Własny marketing inspirowany strategią komunikacji OpenBot: Afi, wyrazista marka, realne demo, publiczna dokumentacja, transparentny changelog, materiały edukacyjne i community. Nie kopiować designu, kodu, copy ani assetów. Strona PR #3 pozostaje odrębnym strumieniem. Nie zakładać płatnych kampanii lub automatycznej publikacji bez decyzji. Mierzyć ruch, zainteresowanie demo, instalacje Community, czas onboardingu, retencję i konwersję na płatny plan, bez nieuzgodnionego trackingu.

PolyForm Noncommercial pozostaje bez zmian. Planowana dodatkowa bezpłatna licencja komercyjna Community na 10 aktywnych instalacji jednej organizacji, docelowo bez limitu czasu; warunki do zatwierdzenia prawnego. Powyżej limitu licencja płatna. W pilotażu manualne udzielenie uprawnienia, bez paywalla. Szczegóły docs/14. Ceny hipotetyczne, nie publikować bez akceptacji.

## 7. Realizacja i bramki

PSCP-045–049: SDK i Fleet Intelligence. PSCP-056–058: dystrybucja self-hosted, CRA, uprawnienia. PSCP-076–078: marketing, benchmark, roadmapa. PSCP-079: rewizja dokumentacji. Zachować G1–G5, zerową tolerancję fałszywego verified closure w uzgodnionych testach, testy T-SDK/T-FLEET/T-HOST i kontrolę kosztu integracji. Nie interpretować tych zadań jako wykonanych.
