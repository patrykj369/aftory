<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 78. Porównanie z konkurencją i najważniejsze rzeczy do dodania (PSCP-054)

[← CRA: zakres i luki](77_CRA_SCOPE.md) · [Wizja produktu](01_PRODUCT_VISION.md) · [Decyzje i ryzyka](09_DECISIONS_RISKS.md) · [Walidacja](08_TEST_VALIDATION.md)

Status: porównanie na podstawie publicznych stron z 2026-12-23. **Benchmark na wspólnym scenariuszu (docs/08 §4) nie był wykonany**, więc bramka G4 nie jest zaliczona, a PSCP-054 zostaje otwarte w tej części.

Zasady: źródłem są strony samych dostawców. „Nie podano” znaczy, że sprawdzone strony o tym nie mówią, a nie że funkcji nie ma. Ceny są z chwili odczytu i mogły się zmienić. Żadnego produktu nie uruchamiano.

## 1. Kto jest najbliżej

**ArtefactFlow jest najbliższym konkurentem.** Pokrywa SBOM, VEX, bazę instalacji, wpływ CVE na klientów, zgłoszenia CRA i komunikaty do klientów z podglądem i potwierdzeniem wysyłki. Ma też rzeczy, których w dniu porównania Aftory nie miało: przyjmowanie zgłoszeń podatności (dodane w PSCP-099), podpisane advisory w CSAF (dodane w PSCP-100), dokumentację techniczną wydania i poważne incydenty.

Różnica jest w dowodzie. ArtefactFlow pisze o swojej bazie instalacji: „It records what was reported as installed, not what a scan of the device found”. Aftory sprawdza, jaki kod naprawdę działa, i nie zamyka kampanii bez tego dowodu.

## 2. Tabela

| | Aftory | ArtefactFlow | Distr | Replicated | Dependency-Track |
|---|---|---|---|---|---|
| Do czego służy | Wiedza, co działa u klientów, i dowód poprawki | Rejestr wydań, SBOM i zgodność z CRA | Dystrybucja oprogramowania do klientów | Dystrybucja aplikacji na Kubernetes | Analiza SBOM |
| Wersja u klienta | Pomiar działającego kodu, zdarzenia, import | Zapis zgłoszonej instalacji | Stan własnych wdrożeń i pobrania | Raport własnego SDK lub instalatora | Nie podano |
| Wymaga zmiany sposobu dystrybucji | Nie | Nie | Tak | Tak | Nie |
| SBOM i VEX | Tak, CycloneDX, SPDX, OpenVEX | Tak, VEX od Enterprise | Nie podano | SBOM tak, VEX nie podano | SBOM tak, VEX nie sprawdzono |
| Których klientów dotyczy CVE | Tak, z dowodem i brakami danych | Tak | Tak | Tak, zależnie od instalatora | Nie podano |
| Plan zbierania brakujących dowodów | Tak | Nie podano | Nie podano | Nie podano | Nie podano |
| Komunikat do klientów | Tak, po akceptacji osoby | Tak, Enterprise | Advisory w portalu klienta | Wyniki skanów w portalu klienta | Nie dotyczy |
| Zegar zgłoszeń CRA | Podatności | Podatności i incydenty, Enterprise | Nie podano | Nie podano | Nie podano |
| Publiczne advisory CSAF | Tak, podpisane (PSCP-100) | Tak, podpisane, Enterprise | Nie podano | Nie podano | Nie podano |
| Przyjmowanie zgłoszeń podatności | Tak (PSCP-099) | Tak, każdy plan | Nie podano | Nie podano | Nie podano |
| Dokumentacja techniczna wydania | Tak, lista braków i paczka (PSCP-102) | Tak, od Business | Nie podano | Nie podano | Nie podano |
| Portal klienta | Widok tylko do odczytu na osobnym portalu albo w zaszyfrowanym pliku, bez kont (PSCP-103) | Nie podano | Tak | Tak | Nie podano |
| Na własnym serwerze | Tak | Nie podano | Tak, open source | Nie sprawdzono | Tak, open source |
| Cena publiczna | Nieustalona | 125, 750 i 2000 EUR/mies. netto, wyżej wycena | Community za darmo; Pro od 80, Business od 160 USD/mies.; Enterprise od 59 000 USD/rok | Nie sprawdzono | Za darmo |

Osobna grupa to narzędzia tylko do CRA. [CVD Portal](https://cvdportal.com/pricing) ma darmowy formularz zgłoszeń, a zegar art. 14 i eksport CSAF od 99 EUR/mies. [Venvera](https://venvera.com/best/cra-compliance-software) podaje ceny od 399 EUR/mies. Cybellum, ONEKEY, Finite State, NetRise i Binarly koncentrują się na firmware i analizie binarnej, więc są dalej od Aftory.

## 3. Co nas odróżnia

1. Dowód z działającego systemu. W sprawdzonych źródłach nikt nie opisuje porównania załadowanego kodu z manifestem wydania.
2. Braki danych widać. Instalacja bez aktualnego dowodu jest nieznana, nigdy „w porządku”.
3. Planer mówi, jak najmniejszym kosztem uzupełnić dowody.
4. Działa na serwerze klienta i nie wymaga zmiany dystrybucji.

To przewagi według opisów. Potwierdzi je albo obali dopiero benchmark.

## 4. Najważniejsze rzeczy do dodania

Kolejność według: czy wymaga tego CRA, czy ma to najbliższy konkurent i ile to pracy. Pozycje są w backlogu jako propozycje i czekają na wybór właściciela.

| Kolejność | Zadanie | Dlaczego | Wielkość |
|---|---|---|---|
| 1 | **PSCP-101** Poważne incydenty w zegarze CRA | Zrobione 2026-12-23 ([docs/54](54_CRA_REPORTING_CLOCK.md) §1a). Obowiązek działa od 11.09.2026 | mała |
| 2 | **PSCP-099** Przyjmowanie zgłoszeń podatności | CRA wymaga polityki i kontaktu. ArtefactFlow ma to w każdym planie, CVD Portal za darmo | średnia |
| 3 | **PSCP-100** Publiczne advisory w CSAF 2.0 | CRA wymaga publicznej informacji o naprawionej podatności. Treść już mamy w zatwierdzanych komunikatach | średnia |
| 4 | **PSCP-102** Dokumentacja techniczna i gotowość wydania | Zbiera to, co Aftory już wie, i pokazuje braki. Potrzebne przed 11.12.2027 | średnia |
| 5 | **PSCP-103** Widok dla klienta | Mają go Distr i Replicated. Klient sam sprawdza swoje instalacje, advisory i SBOM | duża |

Osobno **PSCP-104**: polityka zgłoszeń, ocena ryzyka i procedura dla samego Aftory są przygotowane ([docs/92](92_RISK_ASSESSMENT.md), [docs/93](93_REPORTING_PROCEDURE.md)). Okres wsparcia ustala właściciel i bez niego wydania nie będzie.

**Czego nie dodawać:** własnego skanera, analizy binarnej i firmware oraz rejestru paczek. To inne produkty (ADR-002), z silną konkurencją i bez związku z dowodem wdrożenia.

## 5. Ryzyko

ArtefactFlow rozwija ten sam obszar i jest gotowym, sprzedawanym produktem. Jeśli doda pomiar działającego kodu, główna różnica zniknie. Dlatego ryzyko R-01 w docs/09 pozostaje wysokie.

## 6. Źródła

- ArtefactFlow: [CRA](https://www.artefactflow.com/features/cra/), [ceny](https://www.artefactflow.com/pricing/) (obie strony w kopii z 2026-11-26), [baza instalacji](https://docs.artefactflow.com/concepts/installed-base/), [opis produktu](https://www.artefactflow.com/blog/introducing-artefactflow/)
- Distr: [podatności](https://distr.sh/docs/platform/vulnerability-management/), [ceny](https://distr.sh/pricing/), [narzędzia CRA](https://distr.sh/cyber-resilience-act/tooling/)
- Replicated: [Security Center](https://docs.replicated.com/vendor/security-center-about) (beta)
- Dependency-Track: [wersja 5.0](https://dependencytrack.org/news/dependency-track-5-0/)
- Narzędzia firmware i CRA: [CRACI o Cybellum](https://craci.com/alternatives/cybellum), [przegląd platform](https://www.securecoding.com/supply-chain/product-security-platforms/) (źródła wtórne)
