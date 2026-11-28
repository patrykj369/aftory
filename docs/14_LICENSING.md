# 14. Licencjonowanie i komercjalizacja Aftory

[Indeks](../README.md) · [Tekst licencji](../LICENSE.md)

Status: wybór właściciela zaakceptowany (ADR-018); warunki komercyjne i informacje o prawach do uzupełnienia przed publikacją.

## Model

- Licencja publiczna: PolyForm Noncommercial License 1.0.0, SPDX `PolyForm-Noncommercial-1.0.0`. Tekst angielski w LICENSE.md ma pierwszeństwo przed skrótami marketingowymi. Nie zmieniać jego postanowień.
- Użytek dozwolony na podstawie PolyForm jest bezpłatny. Licencja przyznaje także uprawnienia do modyfikowania i rozpowszechniania oprogramowania na swoich warunkach. Nie jest to open source w rozumieniu OSI.
- Osobna odpłatna licencja komercyjna dla użycia nieobjętego PolyForm, np. typowego użytku wewnętrznego przedsiębiorstwa, JDG, kontraktora B2B i świadczenia usług klientom. Self-hosting nie zmienia zakresu praw. Dodatkowe uprawnienia, ceny, okres, limity, wsparcie i ewentualne wyjątki wymagają osobnej umowy. Brak cennika i automatycznej sprzedaży w MVP.

## Przykłady

| Zastosowanie | Zasada |
|---|---|
| Hobby, prywatna nauka bez przewidywanego zastosowania komercyjnego | PolyForm |
| Niekomercyjne badania i testy | PolyForm w granicach jej warunków |
| Użytek przez podmioty wymienione w Noncommercial Organizations | Dozwolony przez PolyForm niezależnie od źródła finansowania lub wynikających z niego zobowiązań |
| Wewnętrzne bezpieczeństwo produktów zwykłego komercyjnego ISV | Odrębna licencja komercyjna |
| JDG, freelancer, pracownik używający produktu w działalności komercyjnej nieobjętej PolyForm | Odrębna licencja komercyjna |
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
