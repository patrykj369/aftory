# 14. Licencjonowanie i komercjalizacja Aftory

[Indeks](../README.md) · [Tekst licencji](../LICENSE.md)

Status: wybór właściciela zaakceptowany (ADR-018); właściciel praw i kontakt w [NOTICE.md](../NOTICE.md) od 2026-12-23; warunki komercyjne do akceptacji przed publikacją.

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
| Użycie w firmie poza zakresem PolyForm | Odpłatna umowa lub odrębna zgoda właściciela |

Klauzula Noncommercial Organizations obejmuje organizacje charytatywne, instytucje edukacyjne, publiczne organizacje badawcze, organizacje bezpieczeństwa publicznego lub zdrowotne, organizacje ochrony środowiska i instytucje rządowe. Nie zawężać tej klauzuli w README, UI ani umowie handlowej. W razie wątpliwości co do konkretnego podmiotu lub zastosowania skonsultować zakres licencji prawnie.

## Dystrybucja i repozytorium

- Do kopii oprogramowania dołączać tekst licencji lub jej URL i wszystkie przekazane przez licencjodawcę linie `Required Notice:` zgodnie z klauzulą Notices.
- Przed publikacją ustalić zakres licencji własnego kodu, dokumentacji i identyfikacji wizualnej oraz zweryfikować prawa do wkładów i zależności. Nie przypisywać praw do cudzych komponentów Aftory.
- Własny kod objęty PolyForm oznaczać `SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0` tam, gdzie format na to pozwala; w metadanych pakietów podawać identyfikator SPDX. Zewnętrzne komponenty zachowują własne licencje i noty.
- Nie dodawać aktywacji przez internet, serwera licencyjnego, billing ani CI/CD bez odrębnej decyzji. Zaakceptowany, jeszcze niezaimplementowany jest podpisany klucz licencji z łagodną blokadą (ADR-034, PSCP-113), który może sam pobierać przedłużenie (ADR-035). Uprawnienia weryfikować ręcznie.
- Przed przyjmowaniem zewnętrznych wkładów uzgodnić zasady praw do wkładów pozwalające na późniejsze licencjonowanie komercyjne; nie zakładać automatycznego nabycia praw.

## Źródła

- [Oficjalna licencja](https://polyformproject.org/licenses/noncommercial/1.0.0)
- [Oficjalny tekst do pobrania](https://polyformproject.org/licenses/noncommercial/1.0.0.txt)
- [SPDX](https://spdx.org/licenses/PolyForm-Noncommercial-1.0.0.html)

Dokument opisuje politykę projektu; nie modyfikuje ani nie ogranicza praw przyznanych przez LICENSE.md. Odrębne warunki komercyjne wymagają akceptacji właściciela przed sprzedażą; przegląd prawnika nie jest planowany (docs/16 §6d).

## Aftory Community – projekt dodatkowej licencji komercyjnej (ADR-024)

Kierunek zaakceptowany 2026-12-01; poniższe warunki są projektem do zatwierdzenia przez właściciela, nie samodzielnym grantem licencji. Pełne projekty dokumentów i podstawy prawne: [docs/79](79_COMMERCIAL_TERMS.md). LICENSE.md pozostaje oficjalnym, niezmienionym tekstem PolyForm. Prawa już udzielone przez PolyForm nie są ograniczane limitem Community.

| Wariant | Planowane uprawnienia |
|---|---|
| PolyForm | Bezpłatne zastosowania dozwolone przez PolyForm, bez dodatkowego limitu instalacji narzuconego przez Community. |
| Community self-hosted | Dodatkowe, bezpłatne wewnętrzne użycie komercyjne przez jedną organizację producenta do 10 aktywnych instalacji jego produktów łącznie, bez limitu czasowego w projekcie. |
| Commercial self-hosted | Odpłatna licencja dla większej skali lub dodatkowych uprawnień/wsparcia; ceny indywidualnie do walidacji. |
| SaaS | Odroczony, osobne warunki po decyzji właściciela. |

Instalacja to odrębne środowisko wdrożonego produktu, nie węzeł, użytkownik ani instancja Aftory. Limit sumowany po produktach i deploymentach jednej organizacji, bez sztucznego dzielenia; archiwizacja wyłącznie po rzeczywistym wycofaniu. Propozycja zasad dla środowisk testowych, podmiotów powiązanych, nadwyżki i okresu przejściowego: docs/79 §3. Community nie wymaga płatnego hostingu Aftory, nie zapewnia SLA ani komercyjnego wsparcia na żądanie. Nie blokować poprawek bezpieczeństwa, odczytu ani eksportu po przekroczeniu limitu; w MVP kontrola manualna i uzgodnienie migracji do płatnej licencji. Nie wyłączać podstawowych zabezpieczeń w żadnej edycji.

Przed publikacją: przygotować odrębny dokument licencyjny z definicjami, zakresem przyznanych praw, zasadami dystrybucji SDK w aplikacjach klientów, prawami do wkładów, odpowiedzialnością, wygaśnięciem i przejściem na plan płatny. Nie domniemywać prawa do osadzania/redistribucji SDK na podstawie licencji platformy. Zapewnić możliwość zawarcia/udzielenia Community; do tego momentu wymagane jest indywidualne uprawnienie. Ceny ustalone przez właściciela 2026-12-23: docs/79 §3a; obowiązują dopiero od publikacji umów. Bezpłatne użycie Community nie dowodzi, że firmy zapłacą.
