<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 112. Odpowiedź na skan klienta (PSCP-169)

[← Zakup online](110_ONLINE_PURCHASE.md) · [Komunikaty do klientów](70_CUSTOMER_NOTICES.md) · [Widok wpływu](30_IMPACT_VIEW.md) · [Raporty skanerów](57_SCANNER_REPORTS.md) · [Decyzje, ADR-046](09_DECISIONS_RISKS.md)

Klient skanuje serwery własnym narzędziem i przysyła listę podatności z pytaniem „co z tym robicie?”. Dziś ktoś w firmie idzie po niej wiersz po wierszu. Aftory zna już oceny, wersje u klienta i SBOM, więc na większość wierszy może odpowiedzieć od razu.

Osoba wybiera klienta i wgrywa plik. Dostaje odpowiedź na każdą pozycję, uzupełnia braki i pobiera dokument dla klienta. **Odpowiedzi pochodzą z reguł i danych, nie z AI. Aftory niczego nie wysyła do klienta.**

## 1. Odpowiedzi

| Kod | Na ekranie | Kiedy |
|---|---|---|
| `update_available` | Wymaga aktualizacji | Zatwierdzona ocena mówi „podatna” i istnieje nowsze wydanie ocenione jako naprawione albo niepodatne |
| `affected` | Podatna, bez poprawki | Ocena mówi „podatna”, a takiego wydania nie ma |
| `checking` | Sprawdzamy | Nie ma z czego odpowiedzieć. Powód widzi tylko firma |
| `fixed` | Naprawiona | Ocena wersji u klienta mówi „naprawiona” |
| `not_affected` | Niepodatna | Ocena mówi „niepodatna” |
| `not_included` | Nie ma jej w produkcie | Nikt nie ocenił podatności, a SBOM wersji u klienta nie ma biblioteki o podobnej nazwie |

W tej kolejności stoją pozycje na ekranie i w wydruku. Excel trzyma kolejność z listy klienta.

Powody „sprawdzamy”: brak instalacji klienta, nieznana wersja, sprzeczne pomiary, brak oceny, ocena do ponownego sprawdzenia, ocena „nieznany wpływ”, biblioteka w innej wersji niż w SBOM, numer znany tylko jako alias ze skanera ([ADR-038](09_DECISIONS_RISKS.md)), klient ma więcej instalacji, niż czyta jedna odpowiedź. Przy powodzie jest link do miejsca, w którym można to uzupełnić.

## 2. Co można wgrać

- **Excel i CSV z dowolnego skanera.** Nie ma szablonu. Aftory szuka kolumny z numerami CVE lub GHSA po treści, a biblioteki, wersji i ważności po znanych nagłówkach (PL i EN). Czyta wszystkie arkusze i pomija tytuł nad tabelą.
- **JSON** z Trivy, Grype, OSV-Scanner i SARIF 2.1.0, rozpoznawany po treści.
- **Tekst z e-maila.** Bierze z niego same numery.

Ten sam wynik na kilku maszynach to jedna pozycja z liczbą powtórzeń. Kilka CVE w jednej komórce to kilka pozycji. Wiersze bez numeru są policzone i pokazane jako pominięte. Limit to 5000 różnych pozycji.

**Co zostaje w bazie:** numery, biblioteka, wersja, ważność, liczba powtórzeń, nazwa listy i SHA-256 pliku. Plik i nazwy maszyn klienta nie są zapisywane.

## 3. Reguły

1. Zakres to instalacje klienta poza wycofanymi, na życzenie jednego produktu.
2. Najpierw liczy się pomiar, tym samym silnikiem co na innych ekranach. Gdy pomiar jest nieaktualny albo wersję wpisano ręcznie, odpowiedź opiera się na wersji zapisanej i mówi o tym: „którą mamy zapisaną dla Państwa instalacji”. Takie zdanie nie zmienia stanu instalacji.
3. Decyduje najgorsza instalacja. Jedna podatna daje „podatna” z listą tych instalacji. Jedna nierozstrzygnięta daje „sprawdzamy”, nigdy dobrą wiadomość.
4. „Nie ma jej w produkcie” wymaga SBOM dla każdej wersji u klienta. Skanery nazywają biblioteki różnie, więc jedno wspólne słowo w nazwie biblioteki albo w nazwie jej wydawcy (grupa z SBOM lub przestrzeń z purl) wystarcza, żeby odpowiedź została na „sprawdzamy”. Gdy tę samą podatność zgłosił w wydaniu własny skaner albo dopasowanie advisory, które nie zostało odrzucone, odpowiedzią jest „sprawdzamy, brak oceny”, niezależnie od nazwy biblioteki.
5. Do aktualizacji wskazywane jest jedno wydanie, które zamyka najwięcej pozycji. Wydanie starsze od używanego nie jest brane pod uwagę.
6. Uzasadnienie z oceny jest wewnętrzne. Trafia do klienta tylko wtedy, gdy osoba wstawi je do komentarza.

## 4. Wydana odpowiedź

Pobranie dokumentu zapisuje odpowiedź tak, jak wyglądała w tej chwili, w obu językach. Zapis jest tylko do dopisywania, a dokument powstaje z niego, nie z nowszych danych. Pobranie bez żadnej zmiany nie tworzy nowej odpowiedzi.

Od tej chwili ekran porównuje bieżące odpowiedzi z ostatnią wydaną. Zmienia się rodzaj odpowiedzi, wersja, wskazane wydanie albo komentarz: pozycja jest oznaczona, a lista mówi, ile ich jest. Sam upływ ważności pomiaru nie jest zmianą. Na liście sprawdzanych jest 25 najnowszych skanów z odpowiedzią.

Listę można usunąć do pierwszej odpowiedzi.

## 5. API i dostęp

`/api/v1/customer-scans` i `/api/v1/customer-scan-replies`, kontrakt `1.0.0-draft.83`. Czyta każda rola, zapisuje administrator, menedżer bezpieczeństwa i operator. Lista dotyczy wszystkiego, czego używa klient, dlatego osoba z dostępem tylko do wybranych produktów jej nie otworzy ([docs/104](104_PRODUCT_PERMISSIONS.md)); pilnuje tego też baza. Audyt: `customer_scan.received`, `.answered`, `.downloaded`, `.deleted`.

## 6. Ograniczenia

- Nie czyta PDF, `.xls` ani XML z Nessusa. Nessus zapisuje też CSV.
- Gdy w komórce jest kilka CVE, GHSA obok nich to osobna pozycja, bo nie wiadomo, do którego należy. Ta sama podatność może więc wystąpić dwa razy.
- Podobieństwo nazw jest celowo szerokie, więc część obcych bibliotek zostanie na „sprawdzamy”.
- SBOM mówi, co jest w produkcie. Nie mówi, co klient ma na serwerze poza nim. Dlatego zdanie mówi „prawdopodobnie z innego oprogramowania”.
- Jedna odpowiedź czyta najwyżej 2000 instalacji klienta. Gdy jest ich więcej, dobra wiadomość zamienia się w „sprawdzamy” z tym powodem, a „podatna” mówi, że reszta jest sprawdzana. Pomaga wybór jednego produktu.

## 7. Sprawdzenie

T-SCAN-01 do T-SCAN-03: `CustomerScanTests` (jednostkowe i integracyjne), `CrossTenantSweepTests`, `ProductPermissionLeakTests`, `CustomerScans.test.tsx`.

**Nie sprawdzono:** na pliku od prawdziwego klienta. Kolumny plików w testach odtworzono z opisów eksportów, w tym CSV z Nessusa.
