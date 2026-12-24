<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 95. Ile to kosztuje firmę i co daje na co dzień (PSCP-077)

[← Porównanie z konkurencją](78_COMPETITORS.md) · [Umowy i ceny](79_COMMERCIAL_TERMS.md) · [Mapa funkcji](80_FEATURE_MAP.md) · [Plan walidacji](08_TEST_VALIDATION.md)

Status: PSCP-077, scalone 2026-12-24 (PR #101). Cenniki odczytane 2026-12-23. Ceny Aftory ustalił właściciel, ale nie są jeszcze ofertą ([docs/79](79_COMMERCIAL_TERMS.md) §3a). Ten dokument nie jest materiałem reklamowym: przed użyciem liczb na stronie trzeba je odczytać jeszcze raz.

## 1. Trzy wielkości firm

Kwoty netto za miesiąc przy płatności rocznej. Kursy średnie NBP z 2026-12-23: 1 EUR = 4,4388 zł, 1 USD = 4,1542 zł. Przyjęto jedną instalację na klienta.

| | 10 klientów, 2 osoby | 50 klientów, 3 osoby | 200 klientów, 5 osób |
|---|---|---|---|
| **Aftory** (cena właściciela) | 0 zł | 239 zł | 639 zł |
| ArtefactFlow, najtańszy plan, który mieści tyle urządzeń | 462 zł (Starter) | 2774 zł (Business) | 2774 zł (Business) |
| ArtefactFlow z podatnościami na wdrożeniach, VEX i CSAF (Enterprise) | 7398 zł | 7398 zł | 7398 zł |
| Distr Pro | 2526 zł | 11 931 zł | nie obejmuje, limit 100 klientów |
| Distr z analizą podatności u klientów (Business, a gdy taniej, Enterprise) | 5583 zł | 20 425 zł (Enterprise) | 20 425 zł (Enterprise) |
| Dependency-Track, Distr Community | 0 zł | 0 zł | 0 zł |

Skąd liczby:

- [Distr](https://distr.sh/pricing/) liczy osobno swoich użytkowników i klientów. Pro: 24 USD za osobę i 56 USD za klienta. Business: 32 USD i 128 USD. Enterprise: od 59 000 USD rocznie bez limitów, więc od około 40 klientów jest tańszy niż Business.
- [ArtefactFlow](https://www.artefactflow.com/pricing/): 1250, 7500 i 20 000 EUR rocznie, limity 25, 500 i 5000 urządzeń. Bazę instalacji dla SBOM i zasięg CVE ma dopiero plan Enterprise+, z wyceną.

### Czego ta tabela nie mówi

To nie są te same produkty. Distr dostarcza aplikację do klienta, a w ArtefactFlow jest między innymi klasyfikacja CRA i deklaracja zgodności. Aftory nie robi ani jednego, ani drugiego. Uczciwe zdanie brzmi: „tyle kosztuje odpowiedź na pytanie, których klientów dotyczy podatność”, a nie „jesteśmy dziesięć razy tańsi”.

## 2. Serwer

Aftory działa u klienta, więc dochodzi koszt maszyny. W próbie z [docs/78](78_COMPETITORS.md) §4 cztery kontenery zajęły około 370 MB pamięci. Pomiary skali ([docs/48](48_OPERATIONS_RUNBOOK.md) §6) robiono na 4 rdzeniach i 16 GB RAM: tyle wystarcza do 1500 węzłów z zapasem.

| Maszyna | Cena netto | W złotych |
|---|---|---|
| 4 rdzenie, 8 GB, Polska | [18,19 do 19,99 EUR](https://www.whtop.com/plans/mevspace.com/154764) (MEVSPACE, stan z lipca 2026) | 81 do 89 zł |
| 4 rdzenie, 8 GB, Niemcy lub Finlandia | [35,99 EUR](https://www.bitdoze.com/hetzner-cloud-cost-optimized-plans/) (Hetzner CPX32 z IPv4, stan z października 2026) | 160 zł |
| 8 rdzeni, 16 GB, Niemcy lub Finlandia | [69,99 EUR](https://www.bitdoze.com/hetzner-cloud-cost-optimized-plans/) (Hetzner CPX42 z IPv4) | 311 zł |

Oba źródła cen serwerów są wtórne. Aftory nie było mierzone na 8 GB pod pełnym obciążeniem. Firma, która ma już własny serwer z Dockerem, nie płaci nic więcej. W planie do 50 instalacji serwer może kosztować tyle co połowa licencji albo więcej i warto o tym mówić od razu.

## 3. Praca

Pracy ludzi nie zmierzono u żadnej firmy, więc nie ma tu godzin ani oszczędności w złotych. Wiadomo tyle:

| Czynność | Ile razy | Co zmierzono |
|---|---|---|
| Instalacja Aftory z paczki | raz | 57 s działania skryptu (T-HOST-01, 2026-12-24). Bez certyfikatu, domeny i logowania firmowego |
| Aktualizacja z kopią przed nią | przy każdej wersji | 47 s; nieudana wraca do poprzedniej wersji w 72 s |
| Rejestr klientów i instalacji | raz, potem przy zmianach | import CSV, czasu nie mierzono |
| Manifest i SBOM w buildzie | raz na produkt | działa w laboratorium, czasu nie mierzono |
| SDK w aplikacji albo pomiar przez operatora | raz na produkt albo przy każdym pomiarze | cel z docs/08 to najwyżej jeden dzień roboczy; **niesprawdzony na cudzej aplikacji** |

Najdroższą częścią wdrożenia jest prawdopodobnie praca, a nie licencja. To przypuszczenie, nie pomiar.

## 4. Co jest potrzebne na co dzień

Podatność nie pojawia się codziennie. Jeżeli Aftory przydaje się tylko wtedy, firma zapomni o nim między jedną a drugą.

| Jak często | Pytanie | Gdzie odpowiedź |
|---|---|---|
| Codziennie albo co tydzień | Kto ma jeszcze starą wersję? Która instalacja przestała się zgłaszać? Co się zmieniło bez wdrożenia? | Pulpit floty, raporty floty |
| Przy każdym wydaniu | Komu już wdrożono, a kto działa na nowym kodzie? | Wydanie, instalacje |
| Kilka razy w miesiącu | Czy nowa podatność dotyczy naszych wydań i kogo zawiadomić? | Alerty, kampanie |
| Rzadko, ale z terminem | Zgłoszenie do organu, komunikat do klientów, dokumentacja wydania | Zgłoszenia, advisory, dokumentacja |

Wniosek dla strony i demo: pierwszy przykład powinien pokazywać pytanie z pierwszego wiersza, a podatność drugi.

## 5. Przejście z wersji darmowej na płatną

Nie ma danych, bo nie ma jeszcze wydania. Aftory nie śledzi użytkowników i tak zostaje. Po wydaniu można liczyć bez śledzenia:

- pobrania paczki i pytania na GitHubie,
- klucze wydane na okres próbny i te, które przeszły w płatne,
- powody rezygnacji, gdy ktoś sam je poda.

Próg płatności wypada przy jedenastej instalacji. To moment, w którym firma ma już dane w Aftory, i dlatego limit nigdy nie zabiera odczytu, dowodów ani eksportu (ADR-034).

## 6. Do decyzji właściciela, nic pilnego

1. **Ceny są wyraźnie poniżej najbliższych konkurentów.** To może być zaletą na start, ale późniejsza podwyżka jest trudniejsza niż obniżka. Możliwe wyjście bez zmiany cennika: nazwać go cenami na start i zagwarantować je pierwszym firmom przez rok.
2. **Przy 50 instalacjach serwer i licencja razem to około 320 do 400 zł miesięcznie.** Na stronie lepiej podać obie liczby.

## 7. Czego nie zbadano

Ile firmy naprawdę zapłacą, ile godzin zajmuje wdrożenie u kogoś obcego, jaki jest koszt wsparcia po stronie właściciela i ceny Replicated (niepubliczne na sprawdzonych stronach).
