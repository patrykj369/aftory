<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 78. Porównanie z konkurencją i najważniejsze rzeczy do dodania (PSCP-054)

[← CRA: zakres i luki](77_CRA_SCOPE.md) · [Wizja produktu](01_PRODUCT_VISION.md) · [Decyzje i ryzyka](09_DECISIONS_RISKS.md) · [Walidacja](08_TEST_VALIDATION.md)

Status: porównanie na podstawie publicznych stron z 2026-12-23 i **próba na żywo z 2026-12-23** na wspólnym scenariuszu z Distr i Dependency-Track (§4), PSCP-054, PR #100. ArtefactFlow znamy tylko z opisów, bo próba wymaga konta (decyzja właściciela).

Zasady: źródłem są strony samych dostawców. „Nie podano” znaczy, że sprawdzone strony o tym nie mówią, a nie że funkcji nie ma. Ceny są z chwili odczytu i mogły się zmienić. Tabela w §2 mówi, co podają strony; co wyszło w próbie, mówi §4.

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
| Zegar zgłoszeń CRA | Podatności i poważne incydenty (PSCP-101) | Podatności i incydenty, Enterprise | Nie podano | Nie podano | Nie podano |
| Publiczne advisory CSAF | Tak, podpisane (PSCP-100) | Tak, podpisane, Enterprise | Nie podano | Nie podano | Nie podano |
| Przyjmowanie zgłoszeń podatności | Tak (PSCP-099) | Tak, każdy plan | Nie podano | Nie podano | Nie podano |
| Dokumentacja techniczna wydania | Tak, lista braków i paczka (PSCP-102) | Tak, od Business | Nie podano | Nie podano | Nie podano |
| Portal klienta | Widok tylko do odczytu na osobnym portalu albo w zaszyfrowanym pliku, bez kont (PSCP-103) | Nie podano | Tak | Tak | Nie podano |
| Na własnym serwerze | Tak | Nie podano | Tak, open source | Nie sprawdzono | Tak, open source |
| Cena publiczna | Ustalona, jeszcze nie w ofercie: 0 zł do 10 instalacji, dalej 299, 799 i 1999 zł/mies. netto ([docs/79](79_COMMERCIAL_TERMS.md) §3a) | 125, 750 i 2000 EUR/mies. netto, wyżej wycena; baza instalacji i zasięg CVE dopiero w planie z wyceną | Community za darmo; Pro 24 USD za osobę i 56 USD za klienta, Business 32 i 128 USD miesięcznie; Enterprise od 59 000 USD/rok | Nie sprawdzono | Za darmo |

Ile to kosztuje firmę z 10, 50 i 200 klientami: [docs/95](95_COST_COMPARISON.md).

Osobna grupa to narzędzia tylko do CRA. [CVD Portal](https://cvdportal.com/pricing) ma darmowy formularz zgłoszeń, a zegar art. 14 i eksport CSAF od 99 EUR/mies. [Venvera](https://venvera.com/best/cra-compliance-software) podaje ceny od 399 EUR/mies. Cybellum, ONEKEY, Finite State, NetRise i Binarly koncentrują się na firmware i analizie binarnej, więc są dalej od Aftory.

## 3. Co nas odróżnia

1. Dowód z działającego systemu. W sprawdzonych źródłach nikt nie opisuje porównania załadowanego kodu z manifestem wydania.
2. Braki danych widać. Instalacja bez aktualnego dowodu jest nieznana, nigdy „w porządku”.
3. Planer mówi, jak najmniejszym kosztem uzupełnić dowody.
4. Działa na serwerze klienta i nie wymaga zmiany dystrybucji.

Pierwsze trzy sprawdziła próba na żywo (§4).

## 4. Próba na żywo (2026-12-23)

Ten sam scenariusz na trzech uruchomionych produktach: trzy buildy, czterech klientów, pięć węzłów, dwie różne kompilacje pod tą samą etykietą 1.4.1. Scenariusz i pytania zapisano przed uruchomieniem konkurentów. Skrypty i surowe odpowiedzi: [lab/competitors](../lab/competitors/README.md).

| Pytanie | Dependency-Track 5.2.1 | Distr 4.14.0 Community | Aftory |
|---|---|---|---|
| P1. Które wydania mają podatność? | **Dobrze:** b101 i b103 | Bez odpowiedzi. Advisory wpisuje się ręcznie, a funkcja jest w planie Business | **Dobrze:** b101 i b103, z raportu skanera albo monitoringu |
| P2. Dwa buildy z etykietą 1.4.1 | **Źle po cichu:** nowy SBOM zastąpił poprzedni i wersja „czysta” stała się podatna. Dobrze, gdy wersją jest numer buildu | **Dobrze:** odmowa utworzenia drugiej wersji 1.4.1 | **Dobrze:** dwa osobne wydania |
| P3. Którzy klienci są podatni? | Klientów nie zna. Obejście (projekt na każdy węzeł, SBOM według zgłoszonej wersji) wskazało B, a **C uznało za czystego** | Widać wersję na każdym węźle. **C wygląda jak A**, bo oba mają 1.4.1 | **Dobrze:** B i C podatni, A naprawiony |
| P4. Klient D bez danych | Projekt bez SBOM ma puste liczby, nie zera. Uczciwie, ale trzeba to zauważyć | Węzeł bez agenta i bez wdrożenia. Uczciwie | „Nieznany”, z nazwą brakującego dowodu |
| P5. Podmiana plików i restart programu na a1 | Nie zobaczy, nie łączy się z instalacją | **Nie zobaczył:** nadal 1.4.1, „running” | **Zobaczył:** a1 podatny, kampania otwarta ponownie |
| P6. Zamknięcie sprawy bez potwierdzeń | Nie ma sprawy obejmującej klientów | W planie Business status „Resolved” ustawia osoba | **Odmowa**, blokują B, C i D |
| P7. Co sprawdzić, żeby zamknąć? | Brak | Brak | Lista braków i plan |
| P8. Zmiana sposobu dostarczania | Nie | **Tak:** aplikacja jako Compose lub Helm, wdrażana przez Distr, z agentem mającym dostęp do Dockera klienta | Nie, ale potrzebny jest SDK w aplikacji albo pomiar operatora |
| Kontenery i pamięć w próbie | 2 (bez interfejsu), ok. 710 MB | 4 u producenta, ok. 155 MB, i 2 na każdym serwerze, ok. 15 MB | 4, ok. 370 MB |

Prawdę o węzłach w Distr odczytano wprost z kontenerów (skróty SHA-256 plików), nie z produktu. Kolumna Aftory pochodzi z przebiegu `lab/lab.sh e2e` na bieżącym kodzie, tego samego, który jest częścią bramki G3.

### Co z tego wynika

1. **Główna różnica się potwierdziła.** Dwa przypadki, w których etykieta kłamie (C) albo plik zmienił się poza procesem wdrożenia (a1), pokazało tylko Aftory.
2. **Różnica jest węższa, niż sugeruje tabela.** Producent, który nadaje każdemu buildowi inny numer i wdraża obrazy po sumie, a nie po etykiecie, nie wpadnie w przypadek C ani w Distr, ani w Dependency-Track. Zostaje mu a1: ręczna zmiana na serwerze.
3. **Distr jest lepszy w dostarczaniu.** Wdraża, aktualizuje i pokazuje stan bez pracy klienta. Kto dopiero wybiera sposób dostarczania aplikacji w kontenerach, może nie potrzebować Aftory. Aplikacji poza Dockerem i Kubernetesem Distr nie przyjmuje i tam Aftory ma najwięcej sensu.
4. **Dependency-Track jest lepszy w analizie SBOM** i za darmo. Nie zastępujemy go, tylko z niego czytamy ([docs/37](37_DEPENDENCY_TRACK.md)).
5. **Aftory wymaga najwięcej przygotowania:** baza instalacji, źródła z tokenami, manifest w buildzie i SDK albo pomiar. Ten koszt trzeba na stronie i w rozmowie mówić otwarcie, a skracanie go jest najcenniejszą dalszą pracą.

### Ograniczenia próby

- Jedna mała aplikacja .NET w kontenerach na jednej maszynie. Bez Windows, IIS i prawdziwych klientów.
- Funkcje podatności Distr są płatne (Business). Odpowiedzi w P1, P3 i P6 opisują to, co było dostępne, i [dokumentację](https://distr.sh/docs/platform/vulnerability-management/). Według niej advisory pokazuje klientów po wdrożonej wersji, więc C i a1 wyglądałyby tak samo.
- ArtefactFlow nie był uruchamiany, bo próba wymaga konta. O nim wiemy tylko z publicznych opisów.
- Próbę przygotował i ocenił ten, kto pisze Aftory. Dlatego wyniki są w plikach, a skrypty da się powtórzyć.

## 5. Najważniejsze rzeczy do dodania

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

## 6. Ryzyko

ArtefactFlow rozwija ten sam obszar i jest gotowym, sprzedawanym produktem. Jeśli doda pomiar działającego kodu, główna różnica zniknie. Dlatego ryzyko R-01 w docs/09 pozostaje wysokie.

## 7. Źródła

- ArtefactFlow: [CRA](https://www.artefactflow.com/features/cra/), [ceny](https://www.artefactflow.com/pricing/) (obie strony w kopii z 2026-11-26), [baza instalacji](https://docs.artefactflow.com/concepts/installed-base/), [opis produktu](https://www.artefactflow.com/blog/introducing-artefactflow/)
- Distr: [uruchomienie u siebie](https://distr.sh/docs/self-hosting/), [podatności](https://distr.sh/docs/platform/vulnerability-management/), [ceny](https://distr.sh/pricing/), [narzędzia CRA](https://distr.sh/cyber-resilience-act/tooling/)
- Replicated: [Security Center](https://docs.replicated.com/vendor/security-center-about) (beta)
- Dependency-Track: [wersja 5.0](https://dependencytrack.org/news/dependency-track-5-0/), [plik Compose producenta](https://dependencytrack.org/docker-compose.yml)
- Narzędzia firmware i CRA: [CRACI o Cybellum](https://craci.com/alternatives/cybellum), [przegląd platform](https://www.securecoding.com/supply-chain/product-security-platforms/) (źródła wtórne)
