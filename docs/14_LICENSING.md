# 14. Licencjonowanie i komercjalizacja Aftory

[Indeks](../README.md) · [Tekst licencji](../LICENSE.md)

Status: wybór właściciela zaakceptowany (ADR-018); warunki komercyjne i informacje o prawach do uzupełnienia przed publikacją.

## Model

- Licencja publiczna: PolyForm Noncommercial License 1.0.0, SPDX `PolyForm-Noncommercial-1.0.0`. Tekst angielski w LICENSE.md ma pierwszeństwo przed skrótami marketingowymi. Nie zmieniać jego postanowień.
- Użytek dozwolony na podstawie PolyForm jest bezpłatny. Licencja przyznaje także uprawnienia do modyfikowania i rozpowszechniania oprogramowania na swoich warunkach. Nie jest to open source w rozumieniu OSI.
- Osobne uprawnienie komercyjne (płatna licencja lub udzielone Community) dla użycia nieobjętego PolyForm, np. typowego użytku wewnętrznego przedsiębiorstwa, JDG, kontraktora B2B i świadczenia usług klientom. Self-hosting nie zmienia zakresu praw. Dodatkowe uprawnienia, ceny, okres, limity, wsparcie i ewentualne wyjątki wymagają osobnej umowy. Brak cennika i automatycznej sprzedaży w MVP.

## Przykłady

| Zastosowanie | Zasada |
|---|---|
| Hobby, prywatna nauka bez przewidywanego zastosowania komercyjnego | PolyForm |
| Niekomercyjne badania i testy | PolyForm w granicach jej warunków |
| Użytek przez podmioty wymienione w Noncommercial Organizations | Dozwolony przez PolyForm niezależnie od źródła finansowania lub wynikających z niego zobowiązań |
| Wewnętrzne bezpieczeństwo produktów zwykłego komercyjnego ISV | Odrębne uprawnienie komercyjne (Community lub płatne) |
| JDG, freelancer, pracownik używający produktu w działalności komercyjnej nieobjętej PolyForm | Odrębne uprawnienie komercyjne (Community lub płatne) |
| Pilotaż biznesowy poza zakresem PolyForm | Odpłatna umowa lub odrębna zgoda właściciela |

Klauzula Noncommercial Organizations obejmuje organizacje charytatywne, instytucje edukacyjne, publiczne organizacje badawcze, organizacje bezpieczeństwa publicznego lub zdrowotne, organizacje ochrony środowiska i instytucje rządowe. Nie zawężać tej klauzuli w README, UI ani umowie handlowej. W razie wątpliwości co do konkretnego podmiotu lub zastosowania skonsultować zakres licencji prawnie.

## Dystrybucja i repozytorium

- Do kopii oprogramowania dołączać tekst licencji lub jej URL i wszystkie przekazane przez licencjodawcę linie `Required Notice:` zgodnie z klauzulą Notices.
- Przed publikacją uzupełnić NOTICE.md danymi rzeczywistego właściciela praw, ustalić zakres licencji własnego kodu, dokumentacji i identyfikacji wizualnej oraz zweryfikować prawa do wkładów i zależności. Nie przypisywać praw do cudzych komponentów Aftory.
- Własny kod objęty PolyForm oznaczać `SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0` tam, gdzie format na to pozwala; w metadanych pakietów podawać identyfikator SPDX. Zewnętrzne komponenty zachowują własne licencje i noty.
- Nie dodawać systemu aktywacji, kluczy, serwera licencyjnego, billing ani CI/CD bez odrębnej decyzji. W pilotażu weryfikować uprawnienia ręcznie.
- Przed przyjmowaniem zewnętrznych wkładów uzgodnić zasady praw do wkładów pozwalające na późniejsze licencjonowanie komercyjne; nie zakładać automatycznego nabycia praw.

## Źródła

- [Oficjalna licencja](https://polyformproject.org/licenses/noncommercial/1.0.0)
- [Oficjalny tekst do pobrania](https://polyformproject.org/licenses/noncommercial/1.0.0.txt)
- [SPDX](https://spdx.org/licenses/PolyForm-Noncommercial-1.0.0.html)

Dokument opisuje politykę projektu; nie modyfikuje ani nie ogranicza praw przyznanych przez LICENSE.md. Odrębne warunki komercyjne wymagają przygotowania i przeglądu prawnego przed sprzedażą.

## Aftory Community – projekt dodatkowej licencji komercyjnej (ADR-024)

Kierunek zaakceptowany 2026-12-01; poniższe warunki są projektem do zatwierdzenia prawnego i właścicielskiego, nie samodzielnym grantem licencji. LICENSE.md pozostaje oficjalnym, niezmienionym tekstem PolyForm. Prawa już udzielone przez PolyForm nie są ograniczane limitem Community.

| Wariant | Planowane uprawnienia |
|---|---|
| PolyForm | Bezpłatne zastosowania dozwolone przez PolyForm, bez dodatkowego limitu instalacji narzuconego przez Community. |
| Community self-hosted | Dodatkowe, bezpłatne wewnętrzne użycie komercyjne przez jedną organizację producenta do 10 aktywnych instalacji jego produktów łącznie, bez limitu czasowego w projekcie. |
| Commercial self-hosted | Odpłatna licencja dla większej skali lub dodatkowych uprawnień/wsparcia; ceny indywidualnie do walidacji. |
| SaaS | Odroczony, osobne warunki po decyzji właściciela. |

Instalacja to odrębne środowisko wdrożonego produktu, nie węzeł, użytkownik ani instancja Aftory. Limit sumowany po produktach i deploymentach jednej organizacji, bez sztucznego dzielenia; archiwizacja wyłącznie po rzeczywistym wycofaniu. Dokładne zasady środowisk testowych, podmiotów powiązanych, nadwyżki i okresu przejściowego do ustalenia. Community nie wymaga płatnego hostingu Aftory, nie zapewnia SLA ani komercyjnego wsparcia na żądanie. Nie blokować poprawek bezpieczeństwa, odczytu ani eksportu po przekroczeniu limitu; w MVP kontrola manualna i uzgodnienie migracji do płatnej licencji. Nie wyłączać podstawowych zabezpieczeń w żadnej edycji.

Przed publikacją: przygotować odrębny dokument licencyjny z definicjami, zakresem przyznanych praw, zasadami dystrybucji SDK w aplikacjach klientów, prawami do wkładów, odpowiedzialnością, wygaśnięciem i przejściem na plan płatny. Nie domniemywać prawa do osadzania/redistribucji SDK na podstawie licencji platformy. Zapewnić możliwość zawarcia/udzielenia Community; do tego momentu wymagane jest indywidualne uprawnienie. Ceny 499–1499 PLN netto/mies. i pilot 1500–3000 PLN netto pozostają hipotezami, nie cennikiem. Community nie zastępuje G5 (płatny pilot).
