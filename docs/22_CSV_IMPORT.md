# 22. Import klientów, instalacji i węzłów z plików Excel i CSV (PSCP-013, PSCP-161)

[← Klienci, instalacje, węzły](21_INSTALLED_BASE.md) · [Kontrakty CSV](../contracts/csv) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-013, do akceptacji w PR. Spełnia FR-023 i scenariusz T-REG-03.

## Przepływ

1. Użytkownik z rolą Administrator, Security Manager lub Operator wgrywa od jednego do czterech plików (`customers`, `installations`, `nodes`, `environment`) jako `multipart/form-data` na `POST /api/v1/installation-imports`.
2. Serwer zapisuje surowe pliki w raw storage (adres SHA-256), waliduje je i planuje zmiany względem bieżącego rejestru. Zapisuje tylko rekord importu: liczniki, błędy wierszy i listę planowanych zmian. **Rejestr instalacji nie jest zmieniany.**
3. Użytkownik przegląda podgląd: kafelki nowe / zmienione / bez zmian / odrzucone, tabelę problemów (plik, wiersz, kolumna, opis) i listę zmian z polami „było → będzie”.
4. `POST /api/v1/installation-imports/{id}/commit` zakłada zadanie `installation_import.commit` (klucz idempotencji to identyfikator importu, 3 próby) i odpowiada 202. Ekran odpytuje import, aż ma status `committed` albo `failed`, i pokazuje raport.

Szablony: `GET /api/v1/installation-imports/templates/{customers|installations|nodes|environment}.xlsx?lang={en|pl}` dla ludzi i `….csv` (sam nagłówek) dla systemów.

- **Excel (.xlsx)**, przycisk „Pobierz szablon Excel”: każda informacja ma własną kolumnę, kolumny wymagane mają ciemny nagłówek, po kliknięciu komórki widać podpowiedź, a dozwolone wartości wybiera się z listy. Drugi arkusz „Opis kolumn” podaje znaczenie, dozwolone wartości i przykład. Komórki są sformatowane jako tekst, więc Excel nie zmienia identyfikatorów ani dat.
- **CSV**: Excel dzieli taki plik według ustawień regionalnych komputera. W Polsce rozdziela średnikiem, więc plik z przecinkami otwiera się w jednej kolumnie. Dlatego szablonem dla ludzi jest Excel. Import przyjmuje CSV z przecinkami i ze średnikami (tak zapisuje go polski Excel); o separatorze decyduje nagłówek.

Wypełniony plik Excel wgrywa się bez zmiany formatu. Import czyta pierwszy arkusz, a reguły, limity i kody błędów są te same co dla CSV. Opisy i przykłady kolumn są w tym samym pliku co reguły.

Reguły kolumn są w `contracts/csv/columns.v1.json`; backend wczytuje ten sam plik (zasób osadzony), a testy jednostkowe sprawdzają zgodność z fixturami kontraktu i walidatorem referencyjnym `contracts/test/csv.mjs`.

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Wszystko albo nic | Zatwierdzenie jest możliwe tylko przy 0 błędach. Jeden błędny wiersz blokuje cały import (409) | Częściowy import zostawia rejestr w stanie, którego nikt nie przejrzał |
| Dopasowanie | Wyłącznie po identyfikatorze zewnętrznym: klient `customer_id`, instalacja `installation_id`, węzeł para (`installation_id`, `node_id`). Brak dopasowania po nazwie | Powtórny import tych samych plików daje 0 zmian i 0 duplikatów (T-REG-03) |
| Plik `environment` | Wersje składników środowiska dla instalacji albo serwera (PSCP-182). Składnik musi być w słowniku organizacji. Wpis z pliku jest „podany ręcznie”, nigdy potwierdzony, a ponowny import daje 0 zmian | Arkusz nie jest pomiarem ([docs/115](115_UPGRADE_INTELLIGENCE.md) §4) |
| Pola niezmienne | Zmiana klienta lub produktu istniejącej instalacji to błąd `immutable_changed` | Tożsamość instalacji z PSCP-012 |
| Wycofanie z CSV | `status=decommissioned` w pliku daje tylko `withdrawal_pending`: węzeł **zostaje w zakresie**. Wycofanie z dowodem robi się w Aftory | FR-024: arkusz nie jest dowodem wycofania |
| Przywrócenie z CSV | `active` przy `withdrawal_pending` przywraca węzeł. Przy węźle wycofanym z dowodem to błąd `decommissioned_in_aftory` | Dowód z Aftory ma pierwszeństwo przed arkuszem |
| Topologia | Kolumna `topology_confirmed_at` (z `topology_source`) tworzy potwierdzenie z aktywnymi węzłami instalacji z pliku, a gdy plik nie ma jej węzłów, z węzłami w zakresie z bazy. To samo źródło, czas i zestaw węzłów nie tworzy nowej rewizji. Czas w przyszłości (ponad 5 min) to błąd | Idempotencja i reguły potwierdzeń z docs/21 |
| Rodzic zarchiwizowany | Instalacja do zarchiwizowanego klienta lub produktu i zmiany w wycofanej instalacji to błędy | Spójność zakresu z PSCP-012 |
| Ważność podglądu | 24 godziny. Później commit daje 409, a ekran prosi o ponowne sprawdzenie plików | Podgląd pokazuje stan bazy z chwili wgrania |
| Wyścig podgląd vs commit | Zadanie bierze blokadę doradczą na tenant (`pg_advisory_xact_lock`), planuje od nowa na świeżych danych i zapisuje w jednej transakcji. Nowe błędy dają status `failed` bez żadnego zapisu | Np. produkt zarchiwizowany między podglądem a zatwierdzeniem |
| Podwójny commit | Drugi commit tego samego importu daje 409, a klucz idempotencji gwarantuje jedno zadanie | Podwójne kliknięcie, retry klienta |
| Ślad | Każda zmiana trafia do historii jednostki z powodem „CSV import {id}”, do audytu, a zmiany zakresu do outbox `installation.scope_changed` | FR-024 i spójność z ręczną edycją |
| Bezpieczeństwo pliku | Ścisły UTF-8 (BOM dozwolony), RFC 4180, najwyżej 5 MiB i 10 000 wierszy na plik, komórki zaczynające się od `= + - @`, tabulatora lub CR są odrzucane (`formula_prefix`), treść nigdy nie jest wykonywana. Nieznane pole formularza → 400, brak multipart → 415, plik za duży → 413 | Ochrona przed CSV injection i nadużyciem |
| Plik Excel | Czytane są tylko wartości komórek pierwszego arkusza. Formuła to błąd `formula_prefix`, także gdy jej wynik wygląda poprawnie. Bez makr, odnośników i DTD; część po rozpakowaniu najwyżej 32 mln znaków, komórka najwyżej 32 767. Plik `.xls`, z hasłem albo uszkodzony to `invalid_workbook`. Bez nowej zależności: ZIP i XML z .NET | Mały plik nie może rozpakować się do gigabajtów, a treść nie jest wykonywana |
| Numeracja wierszy | Wiersz 1 to nagłówek, jak w edytorze arkusza. Wiersz 0 oznacza cały plik | Użytkownik znajdzie wiersz w Excelu bez przeliczania |
| Limity raportu | Rekord importu przechowuje do 1000 błędów i 500 zmian; liczniki są zawsze pełne | Rozmiar odpowiedzi; reszta pojawi się po poprawkach |
| Usuwanie | Rekordów importu nie można usunąć (trigger) | Ślad tego, co i kiedy wgrano |

## Kody błędów

Format: `encoding`, `invalid_workbook`, `too_large`, `header_mismatch`, `too_many_rows`, `column_count`, `formula_prefix`, `required`, `required_with`, `too_long`, `invalid_id`, `invalid_value`, `invalid_timestamp`, `duplicate`.

Odniesienia i stan rejestru: `unknown_reference`, `customer_archived`, `product_archived`, `immutable_changed`, `installation_decommissioned`, `decommissioned_in_aftory`, `future_timestamp`, `no_nodes_to_confirm`.

Plik ze środowiskiem (docs/115 §4): `unknown_component` (klucza nie ma w słowniku), `version_or_absent` (podano obie wartości albo żadnej), `invalid_version` (niedozwolone znaki).

Ekran tłumaczy każdy kod (EN i PL); nieznany kod pokazuje komunikat z serwera.

## Testy

- `tests/UnitTests/CsvImportTests.cs`: parser, każdy kod błędu, zgodność z fixturami `contracts/csv` i `contracts/fixtures/invalid/csv`, planowanie zmian.
- `tests/UnitTests/WorkbookImportTests.cs`: szablony Excel i ich odczyt, teksty wspólne i formatowane, liczby, puste wiersze, formuły, wartości poza kolumnami, pliki uszkodzone i rozpakowujące się do ogromnych rozmiarów.
- `tests/IntegrationTests/InstallationImportTests.cs`: wypełniony szablon Excel od pobrania do zapisu, T-REG-03 (20 instalacji, 4 błędy → poprawka → 65 nowych; ponowny import → 65 bez zmian, brak duplikatów), wycofanie zostaje w zakresie z powodem, commit `failed` po archiwizacji produktu w międzyczasie, podwójny commit = jedno zadanie, odmowy 415/400/formuła/nagłówek, RBAC, szablony, izolacja tenantów.
- `src/Web/src/pages/InstallationImport.test.tsx`: tabela błędów i blokada, zatwierdzenie i raport, widok bez roli zapisu, pobranie szablonu.

## Poza zakresem

Mapowanie kolumn innych niż szablon to późniejsze zadanie. Integracja (CRM, ITSM, CMDB) wysyła te same pliki przez poświadczenie źródła od PSCP-064 (docs/62). Import nie archiwizuje klientów ani instalacji; robi się to w Aftory z powodem.
