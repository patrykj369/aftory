<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 80. Mapa funkcji: co Aftory już ma, a co trzeba dodać

[← Community i umowy](79_COMMERCIAL_TERMS.md) · [Porównanie z konkurencją](78_COMPETITORS.md) · [CRA](77_CRA_SCOPE.md) · [Backlog](../TO_DO_TASKS.md) · [Ukończone](../DONE_TASKS.md)

Stan na 2026-12-23, z wierszami dopisywanymi przez późniejsze zadania; §3a z 2026-12-30. „Jest” znaczy: na main, z testami w repozytorium (DONE_TASKS). Nie znaczy: sprawdzone u prawdziwego klienta, bo Aftory nie ma jeszcze publicznego wydania.

## 1. Funkcje

| Obszar | Jest | Do dodania | Zadanie |
|---|---|---|---|
| Produkty i wydania | Rejestr, manifesty, rozpoznawanie wydań, koniec wsparcia, kanały i terminy; lista gotowości, dokumenty z wersjami i paczka ZIP (PSCP-102) | — | — |
| SBOM i VEX | CycloneDX JSON i XML, SPDX, OpenVEX, import i eksport | — | — |
| Klienci i instalacje | Rejestr, dodawanie krok po kroku, import z pliku, synchronizacja z CRM, flota, raporty cykliczne; widok dla klienta na osobnym portalu albo w zaszyfrowanym pliku (PSCP-103) | — | — |
| Dowód, co działa | SDK .NET, Java, Python (PSCP-106), Node.js (PSCP-107), C i C++ na Linuksie (PSCP-108) i Windows (PSCP-111), PHP (PSCP-109) oraz Go i Rust (PSCP-110), pomiar przez operatora z plikiem i poleceniem do pobrania na stronie instalacji (PSCP-164), podłączenie projektu .NET albo Node.js jednym poleceniem (PSCP-165), informacja, u których klientów podatna biblioteka jest załadowana (PSCP-166), podpisane raporty offline, planer luk; wspólna specyfikacja i zestaw zgodności SDK (PSCP-105) | Pomiar potwierdzony na Windows Server i IIS | Po wydaniu, PSCP-112 |
| Wykrywanie podatności | Monitoring OSV, NVD, MSRC, KEV; Dependency-Track; Trivy, Grype, OSV-Scanner, SARIF; EPSS z pliku; zgłoszenia od badaczy i klientów z terminami, `security.txt` i opcjonalnym formularzem (PSCP-099) | — | — |
| Alerty | Reguły, kanały, eskalacja, webhooki, Slack, Teams | — | — |
| Naprawa | Kampanie, plan, zadania, wyjątki, zamknięcie z dowodem, Jira | Test z prawdziwą Jirą | po wydaniu, PSCP-112 |
| Komunikacja z klientami | Szkic z odbiorcami, akceptacja, wysyłka, historia, pakiet dowodów w PDF; podpisany komunikat publiczny w CSAF 2.0 i HTML (PSCP-100); odpowiedź na skan przysłany przez klienta (PSCP-169) | — | — |
| Zgłoszenia CRA | Terminy dla podatności (24 h, 72 h, 14 dni) i poważnych incydentów (24 h, 72 h, miesiąc), ślad, materiał do zgłoszenia | — | — |
| Pomoc AI | Opcjonalna, lokalna lub własny dostawca: objaśnienia, szkice, pytania o dane, także z asystenta, którego firma już używa (MCP, PSCP-168) | — | — |
| Dostęp i bezpieczeństwo | Role, logowanie firmowe, tokeny API, izolacja organizacji, audyt | — | — |
| Instalacja | Docker Compose, kopie, aktualizacja, monitoring, własny urząd certyfikatów, instrukcje po polsku i angielsku (PSCP-115) | — | — |

## 2. Poza funkcjami

| Obszar | Jest | Do zrobienia | Zadanie |
|---|---|---|---|
| Pierwsze wydanie | Skrypt budujący paczkę, skan i SBOM obrazów, sumy kontrolne, polityka zgłoszeń, ocena ryzyka, procedura 24 h ([docs/92](92_RISK_ASSESSMENT.md)) | Adres i strona producenta, konto EU Login (właściciel), podpis paczki | PSCP-104 |
| Licencja dla firm | Community, umowa komercyjna, warunki wkładów i cennik w wersji 1.0, PL i EN (PSCP-058); klucz licencji ([docs/91](91_LICENSE_KEY.md)) | Para kluczy właściciela przed wydaniem | PSCP-112 |
| Strona | Gotowa technicznie | Domena, pierwsze wydanie, pomiar GPU, zgoda | PSCP-072, PSCP-073 |
| Sprawdzenie wartości | Laboratorium, zestaw demo, próba na żywo z Distr i Dependency-Track ([docs/78](78_COMPETITORS.md) §4) | Pierwsze wydanie i odzew rynku | PSCP-112 |

## 3. Kolejność

Właściciel polecił 2026-12-23 działać dalej według listy z [docs/78](78_COMPETITORS.md) §5: PSCP-101, 099, 100, 102 i 103 (zrobione). Potem kolejne języki SDK (PSCP-105–110). PSCP-104 musi być gotowe przed pierwszym publicznym wydaniem.

## 3a. Błędy produktu, aktualizacje i strategia (decyzja właściciela 2026-12-30)

Zbudowane 2026-12-31 (PSCP-176–192, PR #164), czekają na przyjęcie przez właściciela. Etap M6. Nie blokują pierwszego wydania.

| Obszar | Z czego korzysta | Co robi | Zadanie |
|---|---|---|---|
| Znane problemy produktu ([docs/114](114_KNOWN_ISSUES.md)) | Silnik wpływu, kampanie, komunikaty, planer, widok klienta | Rejestr z ocenami wydań, cztery grupy klientów, warunki techniczne, kampania, komunikat, głos klientów | PSCP-176–181, 183 |
| Ścieżki aktualizacji ([docs/115](115_UPGRADE_INTELLIGENCE.md)) | Potwierdzone wydania, kanały, LTS i EOL, import | Dane o środowisku, wymagania i przejścia wydań, droga jednej instalacji, gotowość całej bazy, symulacja, plany klientów, powiązania instalacji | PSCP-182, 184–188 |
| Strategia poprawek ([docs/116](116_PATCH_STRATEGY.md)) | Kampanie, zatwierdzanie ze skrótem danych, raporty | Porównanie do ośmiu strategii, nakład i czas, rekomendacja tylko przy jednoznacznym wyniku, decyzja, cel na instalację | PSCP-189–192 |

## 4. Świadomie poza zakresem

Własny skaner kodu, analiza binarna i firmware, rejestr paczek, dystrybucja aktualizacji (ADR-002), automatyczne naprawy, wysyłka do organów i deklarowanie zgodności z CRA.
