<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 83. Dokumentacja techniczna i gotowość wydania (PSCP-102)

[← Komunikaty publiczne](82_PUBLIC_ADVISORIES.md) · [Cykl życia wydań](42_RELEASE_LIFECYCLE.md) · [CRA: zakres i luki](77_CRA_SCOPE.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje: ADR-031](09_DECISIONS_RISKS.md)

Status: PSCP-102, zaakceptowane w PR #87 (2026-12-23).

- **AC PSCP-102:** lista gotowości z brakami (§2), miejsce na ocenę ryzyka (§3) i datę końca wsparcia (§2), ZIP z manifestem SHA-256 (§4), który mówi, czego nie zawiera (§4).

Podstawa: rozporządzenie (UE) 2024/2847, art. 31 i [załącznik VII](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-7/). Dokumentacja techniczna ma powstać przed wprowadzeniem produktu na rynek i być aktualizowana co najmniej w okresie wsparcia. Producent przechowuje ją co najmniej 10 lat od wprowadzenia na rynek albo przez okres wsparcia, jeżeli jest dłuższy (art. 13 ust. 13).

Aftory przechowuje dokumenty, liczy braki i składa paczkę. Nie czyta dokumentów, nie ocenia ich i nie stwierdza zgodności z CRA. Lista nie ma wyniku zbiorczego ani zdania „wydanie gotowe”.

## 1. Gdzie to jest

Strona wydania pokazuje liczbę braków i prowadzi do `/releases/{id}/technical-file`. Są tam trzy części: lista gotowości, dokumenty i paczki.

| Czynność | Kto |
|---|---|
| Czytanie, pobranie dokumentu i paczki | każdy członek organizacji |
| Dodanie dokumentu lub jego wersji, utworzenie paczki | Administrator, Security Manager, Operator |
| „Nie dotyczy produktu” i wycofanie dokumentu | Administrator, Security Manager |

## 2. Lista gotowości

Siedemnaście punktów, liczonych od nowa przy każdym odczycie. Stan to jedno z czterech: jest, do sprawdzenia, brakuje, nie dotyczy. „Jest” znaczy tylko tyle, że Aftory ma to, czego wymaga punkt.

| Punkt | Skąd Aftory to wie | Kiedy „do sprawdzenia” |
|---|---|---|
| Wydanie i jego pliki | Rejestr wydań | Brak zarejestrowanych plików |
| SBOM | Najnowsza przyjęta rewizja | SBOM bez składników |
| Sprawdzenie podatności | Przyjęty raport skanera albo monitoring, który minął obecny SBOM | Sprawdzano względem starszego SBOM |
| Decyzje o podatnościach | Zatwierdzone oceny. Brak decyzji i ocena „nieznane” to brak | Niepewne dopasowania albo wydania nigdy nie sprawdzono |
| Podatności, które dotyczą wydania | Zatwierdzone oceny „podatne”, z liczbą obecnych w KEV | Jest choć jedna albo wydania nigdy nie sprawdzono |
| Koniec wsparcia | Polityka wsparcia produktu ([docs/42](42_RELEASE_LIFECYCLE.md)), najwcześniejsza data ze wszystkich kanałów | Data minęła, kanały podają różne daty albo wsparcie trwa krócej niż 5 lat |
| Kontakt do zgłoszeń | Ustawienia zgłoszeń ([docs/81](81_VULNERABILITY_REPORTS.md)) | `security.txt` stracił ważność albo nie ma polityki ujawniania |
| Dziesięć punktów załącznika VII | Dokumenty z §3 | — |

- **Pusta lista niczego nie dowodzi.** Gdy wydania nigdy nie sprawdzono, punkty o podatnościach mówią to wprost zamiast „brak podatności”.
- **Data końca wsparcia ma jedno miejsce.** Ustawia się ją w polityce wsparcia produktu. Lista i paczka tylko ją pokazują, więc nie powstaje druga, sprzeczna data. Pięć lat liczymy od daty publikacji, a gdy jej nie ma, od rejestracji wydania.
- Krótsze wsparcie jest dopuszczalne, gdy produkt ma być używany krócej (art. 13 ust. 8). Uzasadnienie to osobny dokument na liście.

## 3. Dokumenty

Rodzaje odpowiadają punktom załącznika VII: opis i przeznaczenie, instrukcje dla użytkowników, projekt i architektura, obsługa podatności, produkcja i monitorowanie, ocena ryzyka, uzasadnienie długości wsparcia, normy i rozwiązania, raporty z testów, deklaracja zgodności UE. Jest też rodzaj „inne”, którego lista nie liczy.

- Dokument obejmuje cały produkt albo jedno wydanie. Ocena ryzyka produktu liczy się więc dla każdego wydania, a raport z testów może należeć do jednego.
- Trzy sposoby: **plik**, **odnośnik** `https://` do dokumentu przechowywanego gdzie indziej i **nie dotyczy** z obowiązkowym powodem. Załącznik VII wymaga informacji „odpowiednio do produktu”, dlatego punkt można wyłączyć. Oceny ryzyka i deklaracji zgodności wyłączyć się nie da.
- Zmiana to następna wersja. Wycofanie też jest wersją, z powodem. Wcześniejszych wersji nie da się zmienić ani usunąć.
- Pliki do 19 MB, typy: PDF, dokumenty Office i OpenDocument bez makr, tekst, Markdown, CSV, JSON, XML, PNG, JPEG i podpisy (`asc`, `sig`, `p7s`). HTML, SVG i archiwów nie przyjmujemy, bo mogą coś uruchomić u osoby, która otworzy paczkę. Serwer sprawdza rozszerzenie i początek pliku.
- Najwyżej 100 dokumentów na wydanie i 200 wersji dokumentu.
- Audyt zapisuje rodzaj, wersję i SHA-256. Tytułu, uwagi i adresu nie zapisuje, bo mogą opisywać nienaprawioną słabość.

## 4. Paczka

Paczka zapisuje stan z jednej chwili pod kolejnym numerem. Braki jej nie blokują, bo dokumentacja powstaje stopniowo; paczka je wymienia. Raz utworzona nie zmienia się, a ponowne pobranie daje te same pliki.

| Plik | Zawartość |
|---|---|
| `index.html` | Strona do czytania po polsku albo angielsku: lista, pliki, czego nie ma. Bez skryptów i bez niczego z zewnątrz |
| `manifest.json` | Każdy plik ze ścieżką, rozmiarem i SHA-256, `notContained` (braki, odnośniki, punkty „nie dotyczy”) i `limits` |
| `SHA256SUMS` | Te same sumy do sprawdzenia poleceniem `sha256sum -c SHA256SUMS` |
| `aftory/release.json`, `readiness.json`, `support.json`, `vulnerabilities.json` | Dane z Aftory, także podatności bez decyzji |
| `aftory/security.txt` | Gdy ustawiono kontakt i datę ważności |
| `sbom/…` | Oryginał najnowszego SBOM |
| `vex/…` | OpenVEX i CycloneDX VEX z zatwierdzonych ocen, gdy jakieś są |
| `documents/<rodzaj>/…` | Dodane pliki bajt w bajt; nazwa uproszczona, oryginalna jest w manifeście |

Każda paczka mówi, że nie zawiera kodu źródłowego, plików wydania, danych klientów, podpisu elektronicznego ani wyniku skanowania na złośliwe oprogramowanie. Zawiera informacje o nienaprawionych podatnościach, więc nie jest materiałem do publikacji.

Przy pobraniu serwer sprawdza manifest i każdy plik. Gdy którykolwiek nie zgadza się z sumą, odpowiada błędem 500 i nie wydaje paczki. Suma plików w paczce może mieć do 200 MB.

## 5. Bezpieczeństwo

- Obie tabele mają RLS i wyzwalacze, które odrzucają UPDATE, DELETE i TRUNCATE. Pliki leżą w magazynie dokumentów osobno dla każdej organizacji.
- Odnośnika Aftory nigdy nie otwiera, więc nie ma tu żądań wychodzących.
- Pliki wychodzą zawsze jako załącznik typu `application/octet-stream` z `nosniff`. Nazwy w paczce mają tylko litery ASCII, cyfry i `-_.`, zaczynają się od numeru wersji i nie mogą wyjść poza folder.
- Dokumenty nie trafiają do żadnej funkcji AI.

## 6. API

`GET /releases/{id}/technical-file`, `POST /releases/{id}/technical-documents` (`multipart/form-data`), `GET /technical-documents/{id}/file`, `POST /releases/{id}/technical-files`, `GET /technical-files/{id}/download`. Kontrakt draft.56. Audyt: `technical_document.added`, `technical_document.downloaded`, `technical_file.created`, `technical_file.exported`.

## 7. Testy

`UnitTests/TechnicalFileTests` (reguły listy, nazwy i typy plików, teksty w obu językach, strona), `IntegrationTests/TechnicalFileTests` (braki i ich zamykanie, wersje, odmowy, zawartość paczki i sumy, uszkodzony plik, niezmienność w bazie), przeglądy ścieżek z docs/47 §4, test kontraktu i `TechnicalFile.test.tsx`.

## 8. Czego nie ma

- Oceny zgodności, wystawiania deklaracji UE i znaku CE. Deklarację dodaje się jako dokument.
- Wzorów dokumentów, w tym uproszczonego formularza dla mikro- i małych przedsiębiorstw. Rozporządzenie zapowiada go w akcie Komisji.
- Skanowania dokumentów na złośliwe oprogramowanie i podpisu paczki.
- Przypomnienia, gdy dokument się zestarzeje albo gdy wydanie ma już datę publikacji, a lista braki.
- Blokowania publikacji wydania. Lista informuje, decyduje osoba.
- Udostępniania paczki na zewnątrz z Aftory. Widok dla klienta ([docs/84](84_CUSTOMER_VIEW.md)) jej nie zawiera.
