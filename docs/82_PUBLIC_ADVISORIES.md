<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 82. Publiczne komunikaty bezpieczeństwa w CSAF 2.0 (PSCP-100)

[← Zgłoszenia podatności](81_VULNERABILITY_REPORTS.md) · [Komunikaty do klientów](70_CUSTOMER_NOTICES.md) · [CRA: zakres i luki](77_CRA_SCOPE.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje: ADR-030](09_DECISIONS_RISKS.md)

Status: PSCP-100, zaakceptowane i scalone 2026-12-23 (PR #86).

- **AC PSCP-100:** z zatwierdzonej wersji komunikatu (§1), bez danych klientów (§3), walidacja schematem (§4), podpis (§5), jawna publikacja przez osobę (§1, §2), HTML i JSON do pobrania (§6).

Podstawa: rozporządzenie (UE) 2024/2847, zał. I cz. II pkt 4 wymaga od producenta publicznej informacji o naprawionych podatnościach. Formatu nie narzuca. Wybraliśmy [CSAF 2.0](https://docs.oasis-open.org/csaf/csaf/v2.0/os/csaf-v2.0-os.html), profil „Security Advisory”, bo odczytują go narzędzia. Aftory przygotowuje i sprawdza pliki. Nie stwierdza zgodności z CRA i niczego nie umieszcza w internecie: podpisane pliki wstawia na swoją stronę organizacja.

## 1. Przebieg

| Krok | Kto | Co się dzieje |
|---|---|---|
| Szkic | Administrator, Security Manager, Operator | Powstaje z komunikatu do klientów, który ma zatwierdzoną wersję. Jeden komunikat publiczny na jeden komunikat do klientów. Język (PL albo EN) wybiera się raz |
| Treść | jak wyżej | Osoba poprawia tytuł, opis i zalecenie, wskazuje adres poprawki i pomija wydania, których nikt poza organizacją nie ma |
| Przygotowanie | jak wyżej | Aftory zapisuje dokładne bajty dokumentu po sprawdzeniu schematem. Ważne 7 dni; zmiana treści je unieważnia |
| Podpis | osoba z kluczem, poza Aftory | `gpg --armor --detach-sign plik.json` |
| Publikacja | Administrator, Security Manager | Osoba potwierdza, że przeczytała tę wersję, i przekazuje podpis. Wersja staje się niezmienna |
| Umieszczenie na stronie | organizacja | Wszystkie pliki najnowszej wersji pod adresem, który dokument podaje jako własny |

Przy publikacji serwer liczy dokument jeszcze raz. Jeżeli od przygotowania zmieniła się akceptacja komunikatu, ocena wydania, ustawienia wydawcy albo baza klientów tak, że treść wymienia klienta, publikacja jest odrzucana (409) i trzeba przygotować dokument od nowa.

Gdy organizacja włączyła zasadę drugiej osoby dla komunikatów ([docs/70](70_CUSTOMER_NOTICES.md)), publikuje inna osoba niż autor treści.

**Poprawka** to następna wersja pod tym samym identyfikatorem, z obowiązkowym opisem zmiany. Wersji opublikowanej nie da się zmienić ani usunąć. Odrzucić można tylko szkic, który nigdy nie był publikowany. Strona pokazuje, gdy obecna wiedza Aftory różni się od opublikowanej wersji; nowej wersji nie tworzy sama.

## 2. Role i ustawienia

Czyta każdy członek organizacji. Ustawienia (`/public-advisories/settings`) zmienia Administrator: nazwa i adres wydawcy, folder na pliki, początek identyfikatora, kontakt publiczny i klucz publiczny OpenPGP. Każda zmiana jest w audycie, bez treści komunikatu.

Identyfikator ma postać `<początek>-<rok>-<numer>`, na przykład `ACME-SA-2026-0003`. Numer dostaje już szkic, więc po odrzuceniu szkicu w numeracji może zostać luka.

## 3. Treść bez danych klientów

Tekst początkowy to zatwierdzony komunikat bez zdań skierowanych do klienta, listy instalacji i pól personalizacji. Resztę poprawia osoba.

Przygotowanie i publikacja są zablokowane, dopóki tytuł, opis, zalecenie, adres poprawki, opis zmiany, nazwa produktu lub nazwa wersji zawiera:

- niewypełnione pole szablonu (`{{…}}`);
- adres e-mail inny niż kontakt wydawcy z ustawień;
- nazwę lub identyfikator klienta, nazwę kontaktu albo instalacji, jako całe słowo.

Nazwa klienta bywa zwykłym słowem albo firmą, o której trzeba napisać. Osoba może wtedy wpisać ją na listę dozwolonych słów (do 20). Pól szablonu i adresów e-mail nie da się dopuścić. Porównanie jest dosłowne: skrótu, odmienionej nazwy ani opisu, po którym można rozpoznać klienta, Aftory nie znajdzie, dlatego treść czyta człowiek.

Uzasadnienia ocen są wewnętrzne i nigdy nie trafiają do dokumentu.

## 4. Dokument

| Co wiadomo o wydaniu | Stan w dokumencie |
|---|---|
| Zatwierdzona ocena „podatne” | `known_affected`, z zaleceniem i CVSS |
| Zatwierdzona ocena „naprawione” | `fixed` |
| Zatwierdzona ocena „niepodatne” | `known_not_affected`, bez uzasadnienia |
| Ocena do ponownego sprawdzenia, „nieznane” albo samo dopasowanie z monitoringu | `under_investigation` |

- Monitoring nigdy nie tworzy stanu „podatne”.
- Dwa buildy o tej samej nazwie wersji i różnych stanach blokują dokument. Tak samo nazwa wersji, która jest zakresem („przed 2.0”), oraz zalecenie „zainstaluj poprawkę” bez naprawionej wersji.
- Na ekranie przy wspólnej nazwie wersji stoi identyfikator wydania, żeby było wiadomo, który build się pomija. Do dokumentu nie trafia (PSCP-123).
- CVE jest podane tylko wtedy, gdy jest jedno. Inne identyfikatory trafiają do `ids`.
- CVSS tylko w wersji 3.0 i 3.1, bo innych schemat CSAF 2.0 nie przyjmuje dla tego pola.
- Oznaczenie TLP:WHITE, bo dokument jest publiczny. Dokument podaje kategorię wydawcy `vendor`.

Każdy dokument przechodzi przez oficjalny schemat CSAF 2.0 i schematy CVSS z [contracts/schemas/vendor/csaf](../contracts/schemas/vendor/csaf/README.md), lokalnie i bez sieci. Testy obowiązkowe standardu, których schemat nie obejmuje, zapewnia sposób budowania dokumentu. Oba przykłady z `contracts/fixtures/csaf` sprawdziliśmy walidatorem referencyjnym `csaf-validator-lib` poza repozytorium (2026-12-23): schemat i komplet testów obowiązkowych bez błędów. Walidator nie jest częścią projektu, bo jego zależność `openpgp` ma licencję LGPL.

## 5. Podpis

Podpis jest wymagany. Aftory przechowuje wyłącznie klucz publiczny; klucz prywatny wklejony przez pomyłkę odrzuca bez zapisu. Podpis to oddzielny plik `.asc` obok dokumentu, jak przewiduje CSAF 2.0 §7.1.19.

Serwer przyjmuje podpis, gdy zrobił go klucz organizacji (główny albo jego podklucz do podpisu), dotyczy dokładnie pobranych bajtów, a klucz nie wygasł i nie jest unieważniony. Weryfikację robi BouncyCastle 2.7.0 (licencja MIT), bo .NET nie ma obsługi OpenPGP. Ten sam klucz publiczny organizacja publikuje na swojej stronie, żeby podpis mógł sprawdzić czytelnik.

## 6. Pliki

| Plik | Zawartość |
|---|---|
| `<identyfikator>.json` | Dokument CSAF, dokładnie te bajty, które podpisano |
| `.json.asc` | Podpis |
| `.json.sha256`, `.json.sha512` | Sumy kontrolne |
| `.html` | Strona do czytania: jeden plik, bez skryptów i bez niczego z zewnątrz |

Adres dokumentu to `<folder>/<rok>/<plik>.json`. Pliki każdej opublikowanej wersji można pobrać w dowolnym momencie.

## 7. Testy

`UnitTests/PublicAdvisoryTests` (schemat, stany, nazwy plików, strona, dane klientów, podpisy, w tym zrobione przez GnuPG 2.4.4), `IntegrationTests/PublicAdvisoryTests` (cały przebieg, zmiana faktów po przygotowaniu, dane klienta, druga osoba, ustawienia, niezmienność w bazie), przeglądy ścieżek z docs/47 §4, test kontraktu i `PublicAdvisories.test.tsx`.

## 8. Czego nie ma

- Hostowania komunikatów ani wysyłania ich na stronę organizacji.
- `provider-metadata.json`, spisu dokumentów i kanału ROLIE. Organizacja jest więc według CSAF „publisher”, a nie „provider” ani „trusted provider”. Wiersza `CSAF:` w `security.txt` też nie dodajemy, bo miałby wskazywać na ten plik.
- Komunikatu bez komunikatu do klientów. Komunikat do klientów można zatwierdzić tylko z co najmniej jednym odbiorcą, którego da się powiadomić, więc producent bez zapisanych kontaktów klientów nie przygotuje jeszcze komunikatu publicznego.
- Jednego dokumentu w dwóch językach i zmiany języka po utworzeniu.
- Numeru CWE i CVSS 4.0.
- Nadawania numerów CVE.
