<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 57. Raporty skanerów: Trivy, Grype, OSV-Scanner, SARIF (PSCP-088)

[← Tokeny API](56_API_TOKENS.md) · [Rejestr ustaleń SCA](23_FINDINGS.md) · [Decyzje](16_DECISION_RECORD.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-088, do akceptacji w PR.

- **AC PSCP-088:** adaptery Trivy JSON, Grype JSON, OSV-Scanner JSON i SARIF 2.1.0 na format ustaleń z docs/23 (§2), fixtures z prawdziwych uruchomień Trivy i OSV-Scanner (§5). Grype: adapter gotowy, fixtures z prawdziwego uruchomienia czekają na dostęp do bazy Grype (§5).
- **Tylko tłumaczenie.** Adapter nie dodaje oceny, stanu naprawy ani VEX. Ustalenie zostaje ustaleniem, pusty raport nie jest dowodem braku wpływu (docs/23).

## 1. Przepływ

1. Pipeline albo użytkownik wysyła raport skanera tak, jak go zapisał skaner: `POST /api/v1/releases/{releaseId}/finding-imports?format=trivy|grype|osv_scanner|sarif`. Bez `format` (albo `format=aftory`) nic się nie zmienia względem docs/23.
2. Serwer sprawdza tylko, czy to JSON i czy ma kształt nazwanego formatu (np. Trivy: `SchemaVersion` i `Results`; SARIF: `version: 2.1.0` i `runs`). Raport innego formatu dostaje 400 i nic nie jest zapisane. `Content-Type`: `application/json`, dla SARIF także `application/sarif+json`.
3. Oryginał trafia do raw storage bajt w bajt, a import dostaje `format`. Worker (zadanie `findings.import`) tłumaczy go na findings import v1 (`ScannerReports.Convert`) i dalej działa ten sam walidator schematu i ten sam zapis co w docs/23. Błąd tłumaczenia to odrzucenie importu z powodami, jak błąd schematu.
4. Lista raportów na ekranie wydania pokazuje format, a dla SARIF liczbę pominiętych wyników (§3).

**Idempotencja.** Raport skanera nie ma `importId`. Kluczem jest parametr `?importId=` albo, bez niego, `{format}-{pierwsze 16 znaków hex SHA-256 dokumentu}` (np. `trivy-3f2a…`, `osv-scanner-…`). Ten sam plik drugi raz zwraca to samo (200). Ten sam `importId` z innym plikiem to 409, tak jak w docs/23. `importId` w parametrze przy `format=aftory` to 400: tam klucz jest w dokumencie.

**Czas skanu.** Trivy (`CreatedAt`) i Grype (`descriptor.timestamp`) podają czas. OSV-Scanner JSON go nie ma; SARIF ma go tylko w `invocations[]` (`endTimeUtc`, inaczej `startTimeUtc`). Bez czasu w raporcie `scannedAt` to chwila przyjęcia pliku przez serwer, nie przetworzenia.

## 2. Mapowanie

| Pole findings import v1 | Trivy JSON | Grype JSON | OSV-Scanner JSON | SARIF 2.1.0 |
|---|---|---|---|---|
| `scanner.name` / `version` | `Trivy` / `Trivy.Version` | `Grype` / `descriptor.version` | `OSV-Scanner` / brak | `tool.driver.name` / `version` albo `semanticVersion` |
| `scanner.database` | brak | `v{schema} built {built}` z `descriptor.db` | brak | brak |
| `vulnerabilityId` | `VulnerabilityID` | `vulnerability.id` | identyfikator grupy (`groups[].ids[0]`) | `ruleId` |
| `aliases` | `VendorIDs` | `relatedVulnerabilities[].id` | pozostałe `groups[].ids`, `groups[].aliases` i `aliases` rekordów grupy | `deprecatedIds` reguły i `properties.aliases` wyniku |
| komponent | `PkgName`, `InstalledVersion`, `PkgIdentifier.PURL` | `artifact.name`, `version`, `purl` | `package.name`, `version`, purl z `package.ecosystem` gdy go brak | `properties` (purl, name, version) albo treść wiadomości Trivy, Grype, OSV-Scanner |
| `severity` | `Severity` | `vulnerability.severity` | `groups[].max_severity` (wynik CVSS), inaczej `database_specific.severity` rekordu | `security-severity` (wynik CVSS), inaczej tag ważności reguły albo linia `Severity:` wiadomości |
| `advisoryUrl` | `PrimaryURL` | `dataSource` | `https://osv.dev/vulnerability/{id}` | `helpUri` reguły |

- **Ważność.** Słowa skanerów na skalę Aftory: `CRITICAL/HIGH/MEDIUM/LOW` wprost, `MODERATE` = medium, `NEGLIGIBLE` = low, `UNKNOWN` i brak = unknown. Wynik CVSS: ≥ 9 critical, ≥ 7 high, ≥ 4 medium, > 0 low, 0 none. `level` SARIF (`error`, `warning`) mówi o regule, nie o podatności, więc go nie mapujemy.
- **OSV-Scanner.** Jedna grupa (`groups[]`) to jedno ustalenie, nawet gdy grupa łączy kilka identyfikatorów; reszta trafia do aliasów. Aliasy nie są scalane między skanerami (docs/23).
- **Identyfikator** musi pasować do wzorca z docs/23 (`CVE-…`, `GHSA-…`, `OSV-…` i pokrewne). Wpis z niepasującym identyfikatorem, bez nazwy albo wersji pakietu, z purl nie w formacie `pkg:` albo z adresem porady nie `https` jest odrzucany z ścieżką do miejsca w oryginale (np. `Results[0].Vulnerabilities[2].VulnerabilityID`), nie poprawiany.

## 3. SARIF

SARIF opisuje wyniki dowolnych analizatorów, nie tylko podatności pakietów. Wynik jest ustaleniem, gdy `ruleId` pasuje do wzorca identyfikatora podatności **i** reguła nie jest oznaczona jako `misconfiguration`, `secret` ani `license` **i** (identyfikator to `CVE-`/`GHSA-`, reguła ma tag `vulnerability` albo udało się odczytać pakiet). Pozostałe wyniki (np. `DS-0002` z Trivy dla Dockerfile, reguły CodeQL) są liczone w `counts.ignored`, nie odrzucane.

- **Pakiet** z `result.properties` albo `rule.properties` (`purl`, `name`, `version`), a gdy ich brak, z treści wiadomości trzech skanerów (Trivy: `Package: … Installed Version: …`, OSV-Scanner: `Package '…@…' is vulnerable to`, Grype: `… vulnerability in {typ} package: {nazwa}, version {wersja} was found`). Podatność bez pakietu to błąd, nigdy zgadywanie.
- **Bez purl.** SARIF z Trivy podaje nazwę i wersję bez purl. Komponent jest wtedy identyfikowany przez `nazwa@wersja`, więc ten sam CVE z JSON i z SARIF tego samego skanera to dwa ustalenia. Wysyłaj jeden format na skaner.
- **Jeden skaner na plik.** Raport z kilkoma `runs` jest przyjęty, jeśli każdy run ma tę samą nazwę narzędzia; dwa różne narzędzia w jednym pliku to błąd (`runs[1].tool.driver.name`), bo skaner jest częścią tożsamości ustalenia i podstawą „już niezgłaszane”.

## 4. Czego nie robimy

- Nie uruchamiamy skanerów i nie pobieramy ich baz. Aftory przyjmuje raport, który powstał u klienta.
- Nie czytamy stanów z raportów (`Status: fixed`, `fix.state`, VEX w Trivy, `suppressions` SARIF). Wyciszenie w skanerze nie jest oceną Aftory; ocenę robi Security Manager (PSCP-015, VEX PSCP-061).
- Nie łączymy ustaleń różnych skanerów ani formatów (§3).
- Formaty CycloneDX VDR i SPDX z podatnościami: poza zakresem, osobna decyzja.

## 5. Fixtures

`lab/fixtures/scanners/` (opis i polecenia w README tego katalogu): Trivy 0.77.0 i OSV-Scanner 2.7.1 uruchomione na SBOM-ach lab-app b101, b102, b103 (te same co w lab E2E, PSCP-044), w JSON i SARIF, oraz `trivy-fs-mixed.sarif` (Trivy `fs --scanners vuln,misconfig`: jedna podatność i dwie reguły Dockerfile). b101 i b103 mają CVE-2024-21907 (GHSA-5crp-9r3c-p9vr) w Newtonsoft.Json 12.0.3, b102 jest czyste.

Grype 0.122.1 jest zbudowany, ale jego baza (`grype.anchore.io`) jest poza listą hostów środowiska, w którym powstał PR. Test Grype korzysta z ręcznie napisanego raportu w kształcie opisanym w dokumentacji Grype i jest tak oznaczony. Prawdziwe pliki: `grype sbom:lab-app-b101.cdx.json -o json` i `-o sarif` do tego katalogu, wiersze `InlineData` w `ScannerReportsTests` i zastąpienie ręcznego raportu prawdziwym.

## 6. Testy

- `tests/UnitTests/ScannerReportsTests.cs`: każdy prawdziwy plik z §5 daje oczekiwane ustalenie albo pusty raport, czasy i wersje skanerów, `ignored` dla SARIF mieszanego, ręczny Grype, odmowa podatności bez pakietu, raportu innego formatu i SARIF z dwoma narzędziami, progi CVSS i budowa purl.
- `tests/IntegrationTests/ScannerImportTests.cs`: Trivy, OSV-Scanner i SARIF przez API do ustaleń wydania, oryginał bajt w bajt, ten sam plik = ten sam import, czysty skan oznacza „już niezgłaszane”, odmowy przed zapisem (nieznany format, zły format, `importId`, 415), konflikt nazwanego `importId`.
- `src/Web/src/components/FindingsPanel.test.tsx`: wybór formatu przy wysyłce, liczba pominiętych wyników SARIF.
