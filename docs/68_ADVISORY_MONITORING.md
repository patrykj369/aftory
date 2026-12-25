<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 68. Monitoring podatności: pobieranie advisory i korelacja z SBOM (PSCP-090)

[← AI & LLM](67_AI_LLM_INTEGRATION.md) · [Specyfikacja docs/64](64_CONTINUOUS_VULNERABILITY_RESPONSE.md) · [Finding Registry](23_FINDINGS.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Threat model](47_THREAT_MODEL.md) · [Kontrakty](../contracts/README.md)

Status: OSV scalone 2026-12-19 (PR #72); NVD, MSRC i odświeżanie KEV scalone 2026-12-23 (PR #80). Realizuje docs/64 §2 (FR-080–082). Alerty 24/7 to PSCP-091 ([docs/69](69_SECURITY_ALERTS.md)), komunikaty do klientów PSCP-092 ([docs/70](70_CUSTOMER_NOTICES.md)).

Aftory pobiera publiczne advisory, zapisuje każdą ich rewizję i porównuje je u siebie z aktualnymi SBOM wszystkich wydań każdej organizacji. Działa bez nowego builda i bez nowego skanu. Dopasowanie, które reguły rozstrzygają, trafia do Finding Registry jako ustalenie skanera `aftory-advisories`. Stamtąd Assessments, NodeEngine i Impact View liczą ekspozycję jak dla każdego innego skanera. Dopasowanie, którego reguły nie rozstrzygają, czeka na człowieka. Nic z tego nie zmienia oceny ani dowodu.

## 1. Źródła

| Źródło | Konfiguracja | Co daje |
|---|---|---|
| Kanał OSV (`osv:<ekosystem>`) | `Advisories:OsvEcosystems` (np. `NuGet,npm,Maven,PyPI,Go`), `Advisories:AllowedHosts` | Publiczny eksport OSV (GCS bucket `osv-vulnerabilities`): GHSA, PYSEC, GO, RUSTSEC i inne bazy, które OSV agreguje. Dla .NET także pakiety runtime (`Microsoft.NETCore.App.Runtime.*`) i biblioteki Microsoft z GHSA. |
| NVD (`nvd`) | `Advisories:Nvd`, `Advisories:Products` | Pliki CVE w formacie JSON 2.0: wynik CVSS i produkty opisane nazwą CPE (system operacyjny, runtime, serwer). |
| MSRC (`msrc`) | `Advisories:Msrc`, `Advisories:Products` | Microsoft Security Updates API (CVRF 3.0, bez klucza): dla każdego produktu build z poprawką. |
| KEV (`kev`) | `Advisories:Kev` | Katalog CISA podatności wykorzystywanych w atakach, wczytywany każdej organizacji jak plik administratora (PSCP-083, [docs/51](51_EXPLOIT_DATA.md)). |
| Lokalna kopia (`mirror`) | `Advisories:MirrorPath` | Instalacje bez internetu: operator kopiuje pliki `all.zip` z OSV albo pojedyncze rekordy JSON (do 2 poziomów katalogów, bez dowiązań). Zmiana pliku (rozmiar, czas) = ponowny odczyt. |

Pierwsze uruchomienie kanału pobiera `all.zip` ekosystemu (NuGet ok. 3 MB, npm ok. 225 MB, w pliku tymczasowym). Kolejne czytają `modified_id.csv` od checkpointu z zakładką 60 min (`OverlapMinutes`) i pobierają tylko rekordy, których jeszcze nie ma w tej wersji. Domyślnie co 15 min (`IntervalMinutes`, minimum 5), najwyżej 1000 rekordów na przebieg (`MaxRecordsPerRun`). Reszta pobiera się pół minuty później, a checkpoint przesuwa się dopiero po komplecie.

NVD, MSRC i KEV są wyłączone, dopóki operator ich nie włączy, i odpytywane co godzinę (`VendorIntervalMinutes`, minimum 30).

- **NVD.** Najpierw pliki roczne od `NvdFromYear` (2002), jeden na przebieg, potem tylko plik „modified” i tylko wtedy, gdy zmieniła się jego suma SHA-256 z pliku `.meta`. Suma jest sprawdzana przed zapisem czegokolwiek. Plik jest czytany strumieniowo (rocznik to setki megabajtów po rozpakowaniu). Zapisywane są rekordy, które wymieniają śledzony produkt albo CVE znane już z OSV. Pliki roczne czytane są ponownie po zmianie listy produktów, po przerwie dłuższej niż 7 dni (plik „modified” obejmuje 8) i co `FullRefreshDays` (30).
- **MSRC.** Lista dokumentów miesięcznych, potem tylko te, których data wydania się zmieniła, z ostatnich `MsrcMonths` (24) miesięcy, po 4 na przebieg. Z dokumentu zapisywany jest wyciąg dla jednego CVE (produkty, buildy z poprawką, waga, CVSS, historia), więc zmiana innego CVE w tym samym miesiącu nie tworzy rewizji.
- **KEV.** Pobranie z `If-None-Match`. Zmieniony katalog przechodzi tę samą walidację co plik administratora i jest wczytywany organizacjom, które nie mają żadnego albo mają starszy. Nowszy plik wgrany przez administratora zostaje. Katalog pusty, bez daty, starszy od poprzedniego albo uszkodzony jest odrzucany w całości. Audyt: `exploit_data.imported`, aktor `scheduler:kev`.

`Advisories:Products` to lista `producent:produkt` z nazw CPE, np. `microsoft:windows_server_2022,openssl:openssl`. Bez niej NVD i MSRC uzupełniają tylko CVE znane z OSV, a składniki bez pakietu nie są porównywane. Identyfikatory rekordów to `NVD-CVE-…` i `MSRC-CVE-…`, a do rejestru ustaleń trafia samo CVE.

Bez implementacji (§9): EPSS, GHSA bezpośrednio, advisory innych producentów. Ekran pokazuje notę wymaganą przy korzystaniu z danych NVD: „This product uses data from the NVD API but is not endorsed or certified by the NVD.”

Dane GHSA w OSV są na licencji CC-BY 4.0. Aftory przechowuje oryginał każdej rewizji i link do źródła, a ekran pokazuje identyfikator i odnośnik.

## 2. Przebieg

1. **AdvisoryWorker** (osobna pętla w procesie workera, co minutę) uruchamia należne źródła pod blokadą `Periodic.AdvisorySync`. Przy kilku workerach źródło przetwarza dokładnie jeden. Rekord o tym samym `modified` i tej samej treści nie tworzy nowej rewizji. Zmieniony tworzy rewizję `n+1` (append-only, oryginał i SHA-256), a wycofany (`withdrawn`) ma datę wycofania.
2. Błędy: 429 z `Retry-After` (do 24 h) albo backoff 1–60 min. 503, timeout i zły rekord nie przesuwają checkpointu. Zły rekord jest liczony jako odrzucony, a reszta zapisana. Przekierowania, host spoza listy i odpowiedź ponad limit (`MaxListBytes` 64 MB, `MaxArchiveBytes` 512 MB, rekord 4 MB) są odrzucane.
3. **Korelacja** (`PlatformWorker`, `Periodic.AdvisoryCorrelation`, co `CorrelationSchedulerMinutes`): dla organizacji z nowymi rewizjami advisory albo nowymi SBOM kolejkowane jest zadanie `advisories.correlate`. Klucz idempotencji pochodzi ze stanu, więc replay i restart nie dublują. Raz na `FullCorrelationHours` (24 h) albo po „Sprawdź teraz” porównywane są wszystkie wydania.
4. Zadanie porównuje składniki aktualnej rewizji SBOM (z zagnieżdżonymi, czyli zależnościami przechodnimi) z indeksem pakietów advisory (ekosystem + znormalizowana nazwa). Wynik to dopasowania w `advisory_matches` (stan, powód, rewizja advisory i SBOM, czasy) i zdarzenia w `advisory_match_events` (append-only).
5. Dopasowane i potwierdzone trafiają do Finding Registry jednym importem na wydanie (`findings v1`, skaner `aftory-advisories`, identyfikator = jedyny alias CVE albo id OSV, pozostałe jako aliasy). Import idzie tylko wtedy, gdy zmienił się jego skrót. Dopasowanie, które przestało obowiązywać (advisory wycofane, składnik zniknął z SBOM), jest zamykane z powodem. Kolejny import nie zawiera już ustalenia, więc rejestr oznacza je jako `notReportedSince`, nie jako `fixed`.

## 3. Reguły dopasowania

Identyfikacja z purl składnika: `nuget`, `npm`, `pypi` (nazwa wg PEP 503), `maven` (`group:artifact`), `golang`, `cargo`, `gem`, `composer`, `hex`, `pub`. Składnik bez purl jest porównywany po CPE (§3a), jeśli je ma i operator śledzi ten produkt. Pozostałe nie są monitorowane i liczą się w pokryciu jako „nie monitorowane”.

| Kolejność | Warunek | Stan | Powód |
|---|---|---|---|
| 1 | SBOM nie podaje wersji | czeka na przegląd | `version_missing` |
| 2 | Wersja jest na liście `versions` advisory | dopasowane | `version_listed` |
| 3 | Wersja w zakresie `introduced`/`fixed`/`last_affected`/`limit`, który da się ocenić | dopasowane | `in_range` |
| 4 | Ekosystem ma porządek wersji, ale wersji składnika albo zdarzenia nie da się sparsować | czeka na przegląd | `version_unparsed` / `range_unsupported` |
| 5 | Ekosystem bez porządku: zakres otwarty albo pusta lista wersji | czeka na przegląd | `range_unsupported` |
| 6 | Advisory bez zakresów i bez wersji | czeka na przegląd | `no_range` |
| 7 | Inaczej | brak dopasowania | — |

Porządek wersji: SemVer dla npm, Go, crates.io, Hex, Pub i zakresów typu `SEMVER`, porządek NuGet dla NuGet, porządek Maven (`ComparableVersion`) dla Maven i PEP 440 dla PyPI (PSCP-152; oba sprawdzone z narzędziami tych ekosystemów, `lab/fixtures/versions`). Po aktualizacji Aftory stare dopasowania ocenia najbliższe pełne porównanie. RubyGems i Packagist porównywane są tylko z listą wersji advisory (OSV ją podaje), a zakres bez listy idzie do przeglądu. Wersje nigdy nie są porównywane jako tekst. Waga pochodzi z `database_specific.severity`, a bez niej z wyniku bazowego CVSS v3.x wyliczonego z wektora.

**Przegląd** (Administrator, Security Manager): potwierdzenie albo odrzucenie, zawsze z uzasadnieniem (1–500 znaków) i dla konkretnej rewizji advisory (409 przy innej). Decyzja trwa, dopóki advisory się nie zmieni. Nowa rewizja otwiera ją ponownie (zdarzenie `reopened`). Odrzucenie nie jest oceną `not_affected`: ocena dalej należy do Assessments.

### 3a. Produkty bez pakietu: dopasowanie po CPE

Dotyczy tylko składników SBOM bez purl albo z `pkg:generic`, które mają CPE. Pakiety z rejestrów porównuje OSV, a skanery dopisują im CPE zgadując. Pakiety dystrybucji Linuksa mają poprawki przenoszone wstecz, których zakresy CPE nie znają. CPE czytane są z zapisanych dokumentów SBOM (CycloneDX JSON i XML, SPDX) raz na rewizję, więc wcześniejszych SBOM nie trzeba wgrywać ponownie.

Porównywana jest wersja z CPE, a gdy jej brak, wersja ze SBOM, jeśli ma co najmniej dwie liczby („2022” to nazwa produktu, nie build). Pewny jest tylko porządek liczb rozdzielonych kropkami. Wersja z literami (`1.1.1k`) idzie do przeglądu.

| Warunek | Stan | Powód |
|---|---|---|
| Wersja w zakresie NVD albo wymieniona wprost | dopasowane | `in_range`, `version_listed` |
| Wersja niższa od buildu z poprawką dla swojej linii wydań (MSRC) | dopasowane | `in_range` |
| Pasuje, ale źródło wymaga czegoś, czego SBOM nie mówi: innego produktu obok, edycji, platformy | czeka na przegląd | `platform_condition` |
| Producent nie podaje poprawki dla tej linii wydań (często już bez wsparcia) | czeka na przegląd | `line_not_listed` |
| Producent uznaje linię za podatną bez buildu z poprawką | czeka na przegląd | `no_fixed_build` |
| Źródło wymienia produkt bez wersji | czeka na przegląd | `no_range` |

Linia wydań to wszystko poza ostatnią liczbą: 8.0.10 naprawia 8.0.x, a 10.0.20348.2762 naprawia 10.0.20348.x. Wersja wyższa od wszystkich buildów z poprawką nie jest dopasowana.

To samo CVE z NVD i MSRC dla tego samego składnika to jedno dopasowanie, jeden alert i jedno ustalenie. Pierwszeństwo ma źródło, które rozstrzyga, potem to z już otwartym dopasowaniem, potem MSRC. Drugie jest zamykane z powodem `other_source`. Ustalenie nie ma purl: rejestr identyfikuje składnik nazwą i wersją.

## 4. Prywatność i granice

- Worker wysyła wyłącznie GET publicznych plików (`all.zip`, `modified_id.csv`, `<id>.json`, pliki roczne i „modified” NVD, dokumenty miesięczne MSRC, katalog KEV), bez treści, parametrów i informacji o organizacji, produkcie czy składniku (T-VI-07). Lista śledzonych produktów zostaje w konfiguracji: pliki NVD i MSRC są pobierane w całości i filtrowane na miejscu. Dopasowanie odbywa się lokalnie.
- Hosty tylko z listy operatora (`Advisories:AllowedHosts`, ta sama składnia co webhooki), tylko https, bez przekierowań, z limitami rozmiaru. Pusta lista ekosystemów i katalogu = monitoring wyłączony, ekran mówi to wprost.
- KEV włącza operator dla całej instalacji, bo to jeden publiczny katalog, który wpływa tylko na kolejność i pilność. Stan źródła opisuje sam katalog, nigdy to, które organizacje go dostały.
- Tabele advisory są globalne i zawierają tylko dane publiczne. CPE odczytane ze SBOM (`sbom_platform_components`) są per tenant pod RLS, append-only. Dopasowania, zdarzenia i stan korelacji są per tenant pod RLS. Rewizje i zdarzenia są append-only (wyzwalacze, także dla TRUNCATE), dopasowań nie da się usunąć.
- Tekst advisory jest niezaufany: streszczenie przycięte do 300 znaków, link tylko https (inaczej `osv.dev/vulnerability/<id>`), oryginał pobierany jako załącznik, nigdy renderowany.
- LLM nie uczestniczy w dopasowaniu (ADR-028).

## 5. API i ekran

| Trasa | Role | Opis |
|---|---|---|
| `GET /api/v1/advisory-monitoring` | wszystkie | Źródła ze stanem (`off`, `pending`, `ok`, `degraded`, `stale`, `failing`) i ostatnim przebiegiem, stan korelacji, liczniki, pokrycie |
| `POST /api/v1/advisory-monitoring/check` | Admin, SM | Następna korelacja porównuje wszystkie wydania (202, audyt `advisory_correlation.requested`) |
| `GET /api/v1/advisory-matches?state=&releaseId=` | wszystkie | Lista dopasowań (domyślnie dopasowane, potwierdzone, czekające) |
| `GET /api/v1/advisory-matches/{id}` | wszystkie | Szczegóły z historią zdarzeń i rewizjami advisory |
| `GET /api/v1/advisory-matches/{id}/revisions/{n}` | wszystkie | Oryginał rewizji jako plik |
| `POST /api/v1/advisory-matches/{id}/review` | Admin, SM | `confirm` / `dismiss` z `note` i `advisoryRevision` (audyt `advisory_match.reviewed`) |

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.43, NVD/MSRC/KEV draft.51). Macierz ról i wyzwalaczy: docs/47 §7.

Ekran **Ustawienia → Źródła podatności** (`/settings/vulnerability-sources`): źródła ze stanem tekstowym, pokrycie z mianownikami („wydania z SBOM 4 z 5”, składniki porównywane po wersji i tylko z listą, liczba niemonitorowanych z dopiskiem, że to nie brak podatności). Ekran **Podatności → Dopasowania** (`/vulnerability-monitoring`): informacja, gdy monitoring jest wyłączony albo któreś źródło nie jest aktualne, kolejka do przeglądu z formularzem, lista dopasowań z filtrem stanu i pobraniem oryginału.

## 6. Konfiguracja (Compose)

| Zmienna `.env` | Ustawienie | Domyślnie |
|---|---|---|
| `AFTORY_ADVISORY_ECOSYSTEMS` | `Advisories:OsvEcosystems` | puste (wyłączone) |
| `AFTORY_ADVISORY_HOSTS` | `Advisories:AllowedHosts` | `osv-vulnerabilities.storage.googleapis.com`, `nvd.nist.gov`, `api.msrc.microsoft.com`, `www.cisa.gov` |
| `AFTORY_ADVISORY_PRODUCTS` | `Advisories:Products` (`producent:produkt` z CPE) | puste |
| `AFTORY_ADVISORY_NVD` | `Advisories:Nvd` | `false` |
| `AFTORY_ADVISORY_MSRC` | `Advisories:Msrc` | `false` |
| `AFTORY_ADVISORY_KEV` | `Advisories:Kev` | `false` |
| `AFTORY_ADVISORY_MIRROR_DIR` | katalog hosta montowany tylko do odczytu jako `/advisory-mirror` w workerze | `./advisory-mirror` |
| `AFTORY_ADVISORY_MIRROR_PATH` | `Advisories:MirrorPath` (ustawić `/advisory-mirror`, aby włączyć) | puste |

Instalacja, która ustawiła własne `AFTORY_ADVISORY_HOSTS`, musi dopisać nowe hosty. Bez internetu można wskazać lokalny serwer https z plikami w tym samym układzie: `Advisories:NvdBaseUrl`, `MsrcBaseUrl`, `KevUrl`.

Pozostałe ustawienia (`IntervalMinutes`, `MaxRecordsPerRun`, `OverlapMinutes`, limity, `StaleAfterMinutes` 180, `FullCorrelationHours` 24) przez `Advisories__<Nazwa>`. Alarmy operatora: `advisory_source_stale` i `advisory_source_failing` (docs/48 §2).

## 7. Testy

| Test | Co sprawdza |
|---|---|
| T-VI-01 (`AdvisoryMonitoringTests`) | Wczorajszy SBOM, dzisiejsze advisory (prawdziwe rekordy OSV z `lab/fixtures/osv`): pakiet bezpośredni i przechodni pasują, inna wersja nie; ustalenie w rejestrze pod CVE z aliasem; ocena i dowód bez zmian; ponowna korelacja bez drugiego importu |
| T-VI-02 | Rewizja rozszerzająca zakres, alias CVE i waga krytyczna; replay po restarcie bez nowej rewizji, zdarzenia i importu; oryginały rewizji; wersja nieporównywalna do przeglądu; decyzja trwa i jest otwierana przez nową rewizję; wycofanie zamyka dopasowanie i daje `notReportedSince`, nie `fixed` |
| T-VI-03 | 503 w połowie (checkpoint stoi, zapisane zostaje), 429 z `Retry-After`, zły rekord, limit rekordów i kontynuacja, naprawiony rekord, przebieg bez zmian, przekierowanie, host spoza listy, odpowiedź za duża, dwa workery |
| T-VI-03 obciążenie | 20 wydań × 300 pakietów (6000 składników), 3000 advisory przez kopię lokalną: dokładnie 400 dopasowań, czasy w §8 |
| T-VI-07 | Żądania bez danych organizacji; inna organizacja nie widzi, nie czyta i nie rozpatruje; viewer bez przeglądu i „Sprawdź teraz”; SQL nie przepisze historii; audyt |
| `VendorAdvisorySourceTests` (NVD) | Rok po roku, potem „modified”; niezmieniona suma = brak pobrania; zła suma i 503 niczego nie zapisują; ponowny odczyt po przerwie i zmianie listy produktów; dopasowanie po CPE, warunek platformy do przeglądu, zgadywane CPE pakietu pominięte; ustalenie bez purl; poprawiony zakres zamyka dopasowanie; tabele append-only |
| `VendorAdvisorySourceTests` (MSRC) | Tylko zmienione miesiące; niezmienione CVE bez rewizji; jedno CVE z dwóch źródeł to jedno dopasowanie i jedno ustalenie; 429 |
| `VendorAdvisorySourceTests` (KEV) | Wczytanie każdej organizacji, także utworzonej później; nowszy plik administratora zostaje; 304 bez importu; katalog uszkodzony, pusty, starszy i bez daty odrzucony; audyt |
| `VendorAdvisorySourceTests` (prywatność) | Tylko GET plików publicznych, bez nazw produktów i CVE w żądaniu; host spoza listy bez żadnego żądania |
| `VendorAdvisoryTests` (unit) | CPE 2.2/2.3, zakresy i linie wydań, rekordy NVD i MSRC, strumieniowy odczyt z sumą kontrolną, złe dane |
| `AdvisoryRulesTests` (unit) | purl → ekosystem, porządek SemVer/NuGet, zakresy, CVSS, prawdziwe rekordy (.NET runtime GHSA-2j93-m82w-73j2, System.Text.Json, Newtonsoft.Json, wycofany jQuery), złe rekordy, niezaufany tekst |
| Przekrojowe | `RouteSecurityTests`, `CrossTenantSweepTests`, `MaliciousInputTests`, `AppendOnlyInventoryTests`, `CrossTenantInventoryTests` obejmują nowe trasy i tabele |
| Web | `VulnerabilityMonitoring.test.tsx`: stany tekstowe, pokrycie, wyłączony monitoring, przegląd z uzasadnieniem i rewizją, konflikt, „Sprawdź teraz”, filtr |

Testy używają atrapy kanału OSV i kopii lokalnej, bez sieci. Dostępność prawdziwego kanału OSV sprawdzona ręcznie z kontenera deweloperskiego 2026-12-19 (`all.zip` i `modified_id.csv` dla NuGet).

## 8. Pomiar

2026-12-19, kontener deweloperski (4 vCPU), PostgreSQL 17 w Testcontainers (fsync off): synchronizacja 3000 advisory z kopii lokalnej 2,1 s, pełna korelacja 20 × 300 składników z importem do rejestru 2,5 s, przebieg bez zmian 0,0 s. Pomiar orientacyjny, nie SLA. Opóźnienie od publikacji u źródła zależy od OSV i interwału (domyślnie 15 min).

**Prawdziwe kanały, 2026-12-22**, ten sam kontener, jednorazowa próba poza bramką (kod próby nie jest w repozytorium). Śledzone: `microsoft:windows_server_2022`, `microsoft:.net`, `openssl:openssl`; NVD od 2025 r., MSRC z 15 miesięcy.

| Krok | Wynik |
|---|---|
| KEV | 1863 wpisy, 1 s |
| NVD 2025, 2026, „modified” | 45 776, 116 696 i 12 055 rekordów przeczytanych, 4582 zapisane, 10 s, 20 s i 2 s; ponowne sprawdzenie bez zmian 0,5 s |
| MSRC | 4191 CVE z dokumentów miesięcznych do 26 MB, cztery przebiegi po 4–17 s |
| Pamięć procesu testowego | do ok. 900 MB (cała aplikacja testowa z API); najwięcej zajmują dokumenty MSRC, czytane w całości |
| Korelacja 4 produktów z 8773 advisory i importem | 14–18 s |

Dopasowania były zgodne z oczekiwaniem: OpenSSL 3.0.13 38 w zakresie, 1.1.1k 65 do przeglądu (litera w wersji), .NET 8.0.8 37 w zakresie i 58 do przeglądu, Windows Server 2022 build 20348.2700 ponad 4,6 tys. w zakresie (stary build, dużo poprawek zbiorczych). Porównanie z oceną człowieka dla każdego rekordu nie było robione.

## 9. Ograniczenia i to, co zostaje

- **EPSS nie jest odświeżany automatycznie** (w docs/64 opcjonalne). Import z pliku działa jak dotąd.
- GHSA bezpośrednio i advisory innych producentów nie są zaimplementowane.
- Produkt bez pakietu jest monitorowany tylko wtedy, gdy SBOM podaje jego CPE, a operator ma go na liście. Aftory nie zgaduje CPE z nazwy.
- Wersje produktów z literami (np. OpenSSL 1.1.1k) nie są porządkowane i idą do przeglądu. Przy starych wersjach może to być długa lista.
- Informacja MSRC „Exploited: Yes” jest w zapisanym wyciągu, ale nie podnosi pilności alertu. Robi to KEV.
- `Advisories:MirrorPath` czyta tylko OSV. NVD, MSRC i KEV bez internetu wymagają lokalnego serwera https (§6).
- Ekosystemy bez porządku wersji (RubyGems, Packagist) są porównywane tylko z listą wersji advisory. Zakres bez listy trafia do przeglądu, nie jest pomijany.
- Aftory nie zna pojęcia „wycofane wydanie”, więc porównywane są wszystkie wydania z SBOM.
- Brak komponentu w niepełnym SBOM nie dowodzi jego nieobecności. Pokrycie pokazuje, ile składników nie jest monitorowanych.
- Alerty o nowych dopasowaniach (kanały, dyżury, eskalacja) to PSCP-091.
