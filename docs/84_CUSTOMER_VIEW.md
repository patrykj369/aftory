<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 84. Widok dla klienta (PSCP-103)

[← Dokumentacja techniczna](83_TECHNICAL_FILE.md) · [Komunikaty do klientów](70_CUSTOMER_NOTICES.md) · [Komunikaty publiczne](82_PUBLIC_ADVISORIES.md) · [VEX](52_VEX.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje: ADR-032](09_DECISIONS_RISKS.md)

Status: PSCP-103, do akceptacji w PR.

- **AC PSCP-103:** tylko odczyt (§3, §5), zakres jednego klienta (§3), wygasający dostęp i odwołanie (§2), audyt (§5), testy izolacji (§7). Decyzja o sposobie wejścia: właściciel, 2026-12-23, link z tajnym kodem bez konta.

## 1. Po co

Klient organizacji pyta: co u nas działa, czy dotyczy nas ta podatność, gdzie jest SBOM. Widok odpowiada na te pytania bez wymiany e-maili. Klient pozostaje wpisem w bazie instalacji. Nie staje się organizacją ani użytkownikiem Aftory i niczego nie zapisuje.

## 2. Linki

Na stronie klienta jest sekcja **Dostęp dla klienta**. Linki widzi każda rola, tworzy i odwołuje je Administrator albo Security Manager.

| Zasada | Wartość |
|---|---|
| Zakres | Jeden klient |
| Ważność | 7, 30, 90, 180 albo 365 dni, domyślnie 90. Linku bez końca nie ma |
| Pliki | Osobna zgoda na VEX i na SBOM. Przez API oba są domyślnie wyłączone, formularz proponuje VEX |
| Liczba | Do 10 działających linków na klienta, żeby każdy odbiorca mógł mieć własny |
| Kod | `aft_cus_` i 256 losowych bitów. Aftory pokazuje go raz, w bazie zostaje SHA-256 i 4 znaki do rozpoznania |
| Odwołanie | Działa od następnego żądania i jest trwałe |
| Archiwizacja klienta | Kończy jego linki. Przywrócenie klienta ich nie wznawia |

Aftory nie wysyła linku. Osoba kopiuje go i przekazuje klientowi sama. **Kto ma działający link, ten czyta widok**, dlatego ekran mówi to przy tworzeniu.

Cała funkcja jest wyłączona, dopóki operator nie ustawi `AFTORY_CUSTOMER_VIEW=true` ([docs/49](49_SELF_HOSTED.md) §5). Wyłączenie zamyka wszystkie linki od razu, ale ich nie odwołuje.

**Zobacz, co widzi klient** otwiera ten sam widok dla członków organizacji, przed wydaniem linku. Podaje też, ile zatwierdzonych ocen klient nie zobaczy, bo nie dostał jeszcze informacji o tych podatnościach.

## 3. Co widzi klient

| Część | Zawartość | Ograniczenie |
|---|---|---|
| Instalacje | Identyfikator, produkt, środowisko, wersja, liczba maszyn bez potwierdzenia, wsparcie i jego koniec | Wersja tylko z aktualnego, zweryfikowanego dowodu; inaczej „niepotwierdzona”. Wycofane instalacje pominięte, do 500 na stronie z podaną liczbą wszystkich |
| Komunikaty | Treść wysłana do tego klienta i stan jego instalacji teraz | Tylko komunikat, który serwer poczty przyjął dla kontaktu tego klienta; najnowsza wysłana rewizja; do 50 |
| Komunikaty publiczne | Tytuł, wersja i odnośnik do opublikowanego advisory | Tylko dla produktów, które klient ma; do 50 |
| Pliki | SBOM i VEX wersji potwierdzonych u klienta | Tylko, gdy link na nie pozwala |

Stan instalacji jest jednym z czterech: podatna, naprawiona, niepodatna, niepotwierdzona. Trzy pierwsze wymagają aktualnego dowodu dla całej instalacji. Częściowe, sprzeczne, przeterminowane i brakujące dane są „niepotwierdzone”, a strona dodaje, że taka instalacja może być podatna.

**Podatność pojawia się dopiero wtedy, gdy klient został o niej poinformowany** wysłanym komunikatem albo opublikowanym advisory. Widok nie może więc wyprzedzić decyzji osoby o ujawnieniu.

Poza widokiem zostają: inni klienci, kontakty, szkice, nazwy maszyn, uzasadnienia ocen, dowody, kampanie, zadania i sprawy CRA.

## 4. VEX dla klienta

Dokument zawiera zatwierdzone oceny danej wersji, które mówią „nie dotyczy” albo dotyczą podatności, o której klient już wie. Eksport dla członków organizacji ([docs/52](52_VEX.md)) zawiera wszystkie zatwierdzone oceny, więc te pliki mogą się różnić.

Uzasadnienie wpisane przez zespół i odnośniki do dowodów są wewnętrzne, więc plik dostaje stałe, neutralne zdania. Strona mówi, że plik nie jest listą wszystkich znanych podatności.

SBOM to najnowsza zaimportowana rewizja, bajt w bajt. Zawiera pełną listę składników, dlatego zgoda na niego jest osobna.

## 5. Dostęp bez konta

- Adres ma postać `/customer-view#aft_cus_…`. Części za `#` przeglądarka nie wysyła do serwera, więc kodu nie ma w logach dostępu. Strona przenosi go do pamięci karty i usuwa z paska adresu.
- Strona wysyła kod w nagłówku `Authorization: Bearer`. Bez cookie, więc bez CSRF. Kod działa tylko pod `/api/v1/public/customer-view` i tylko dla GET.
- Organizacja i klient wynikają z wiersza linku znalezionego po SHA-256 ([docs/17](17_IDENTITY_TENANCY.md) §2a). Żądanie nie niesie identyfikatora klienta. Po znalezieniu linku działa filtr organizacji i RLS, a każde zapytanie zaczyna się od klienta, bo RLS nie oddziela klientów jednej organizacji.
- Nieznany kod i wyłączona funkcja dają 404. Link wygasły albo odwołany daje 410, żeby klient wiedział, że ma poprosić o nowy.
- Limit żądań na adres (domyślnie 60 na minutę) jest w pamięci jednej instancji API.
- Audyt: `customer_access.created`, `customer_access.revoked`, `customer_access.denied`, `customer_view.opened`, `customer_view.downloaded` z sumą SHA-256 pliku. Kodu w audycie nie ma. Lista linków pokazuje ostatnie użycie z dokładnością do minuty.

API dla członków: `GET` i `POST /customers/{id}/access-links`, `POST /customer-access-links/{id}/revoke`, `GET /customers/{id}/customer-view`. Dla klienta: `GET /public/customer-view`, `…/releases/{id}/sbom`, `…/releases/{id}/vex?format=openvex|cyclonedx`. Kontrakt draft.57.

## 6. Czego nie ma

- Kont klientów, logowania firmowego klienta i drugiego składnika. Link przekazany dalej działa u każdego, dopóki nie wygaśnie albo nie zostanie odwołany.
- Wiedzy, kto otworzył link. Audyt mówi, który link i kiedy; osobne linki dla osób to rozróżniają.
- Zapisu przez klienta, w tym potwierdzenia przeczytania i odpowiedzi.
- Wysyłki linku i powiadomień o nowościach w widoku.
- Pakietu dowodów ([docs/53](53_EVIDENCE_PACK.md)) i paczki dokumentacji ([docs/83](83_TECHNICAL_FILE.md)). Przekazuje je osoba.
- Stwierdzenia, że instalacja jest bezpieczna. Strona mówi wprost, że pokazuje dane zapisane przez organizację.

## 7. Testy

`IntegrationTests/CustomerViewTests` (czterech klientów jednej organizacji: cudze instalacje, nazwy i pliki nie wychodzą; podatność dopiero po wysłaniu; VEX bez treści wewnętrznych; wygaśnięcie, odwołanie, archiwizacja, limit linków; kod nieobecny w audycie i logach), `CustomerViewSwitchTests` (funkcja wyłączona, limit żądań), `UnitTests/CustomerAccessRulesTests`, `CrossTenantInventoryTests`, przeglądy ścieżek z docs/47 §4, test kontraktu i `CustomerView.test.tsx`.
