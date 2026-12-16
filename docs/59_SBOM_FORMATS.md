<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 59. SPDX i dodatkowe formaty SBOM (PSCP-060)

[← Collector SDK dla JVM](58_COLLECTOR_SDK_JVM.md) · [Podpisane raporty offline →](60_SIGNED_OFFLINE_REPORTS.md) · [Import SBOM](20_SBOM_IMPORT.md) · [Kontrakty](../contracts/README.md) · [Laboratorium](../lab/README.md)

Status: zaimplementowane w PSCP-060, PR #62 (merge 6491657, 2026-12-15). Spełnia FR-014 (SHOULD): SPDX oraz dodatkowe formaty, rozpoznane jawnie, bez zmiany podstawowego kontraktu wydań.

## 1. Co przyjmuje import

| Format | Media type żądania | Wersje | Walidacja |
|---|---|---|---|
| CycloneDX JSON | `application/vnd.cyclonedx+json` lub `application/json` | 1.6, 1.7 | oficjalny JSON Schema (bez zmian, docs/20) |
| CycloneDX XML | `application/vnd.cyclonedx+xml` | 1.6, 1.7 | oficjalne XSD (`bom-1.x.xsd` + `spdx.xsd`) |
| SPDX JSON | `application/spdx+json` | 2.2, 2.3 | oficjalny `spdx-schema.json` z tagów `v2.2.2` i `v2.3` |
| SPDX tag-value | `text/spdx` | 2.2, 2.3 | tłumaczenie na SPDX JSON, potem ten sam schemat |

Ten sam endpoint co dotąd (`POST /releases/{id}/sbom-imports` i ścieżka pipeline `.../integration/.../sbom-imports`), ten sam przepływ: oryginał bajt w bajt w magazynie, zadanie `sbom.import`, rewizje, idempotencja po SHA-256, odrzucenie z powodami. Schematy leżą w `contracts/schemas/vendor` (README ze skrótami i licencjami: CycloneDX Apache-2.0, SPDX CC-BY-3.0) i są ładowane z dysku, bez sieci.

## 2. Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Rozpoznanie formatu | Wyłącznie z media type. Treść nie jest zgadywana: SPDX wysłany jako `application/json` jest odrzucony z podpowiedzią właściwego typu | FR-014 „format rozpoznany jawnie”. Te same bajty zawsze idą tym samym walidatorem. `application/json` zostaje CycloneDX JSON dla zgodności wstecz |
| Zapis formatu | Kolumna `format` w `sbom_imports` (migracja `SbomImportFormats`, dotychczasowe importy = `cyclonedx-json`) i jak dotąd w `sbom_revisions` | Worker wie, czym walidować; lista importów pokazuje format |
| Tag-value | Tłumaczony na SPDX JSON według aneksu specyfikacji, potem oficjalny schemat. Nieznany lub źle umieszczony tag, powtórzony tag elementu albo zły zapis (`ExternalRef`, `Relationship`, sumy) → odrzucenie z numerem linii | Jedna reguła ważności dla obu zapisów SPDX. Cicho pominięty tag mógłby ukryć intencję producenta |
| Snippety w tag-value | Odrzucone z radą wysłania SPDX JSON | Zakresy bajtów i linii snippetów nie są potrzebne do komponentów; w JSON przechodzą przez schemat |
| SPDX 3.0 | Odrzucony z komunikatem „not supported yet” | JSON-LD 3.0 to inny model; narzędzia z labu (Syft, Trivy) domyślnie piszą 2.3 |
| Komponenty SPDX | Pakiety dokumentu w kolejności, bez pakietu opisywanego (`documentDescribes`, `DESCRIBES`/`DESCRIBED_BY` dokumentu). Jeden opisywany pakiet = podmiot (nazwa, wersja) jak `metadata.component` w CycloneDX; kilka = podmiot nieznany. `bomRef` = `SPDXID`, `version` = `versionInfo`, `purl` = pierwsza referencja `PACKAGE-MANAGER purl`, `type` z `primaryPackagePurpose` w słowniku CycloneDX (domyślnie `library`). Pliki SPDX nie są komponentami | Dopasowanie ustaleń, oceny i VEX działają na `purl` komponentów (docs/23), więc nie zależą od formatu SBOM |
| `serialNumber` / czas | SPDX: `documentNamespace` i `creationInfo.created`; `bomVersion` puste | Pola rewizji bez nowych kolumn |
| CycloneDX XML a bezpieczeństwo | Bez DTD (`DtdProcessing.Prohibit`), bez resolvera, bez pobierania schematów; `schemaLocation` importu SPDX w XSD nie jest odwiedzany | XXE i SSRF przez SBOM (docs/07); test `Cyclonedx_xml_with_an_external_entity_is_refused_without_reading_it` |
| Pobranie oryginału | Media type i rozszerzenie z formatu rewizji (`.cdx.json`, `.cdx.xml`, `.spdx.json`, `.spdx`) | Plik otwiera się w narzędziu, które go wytworzyło |
| `aftory-emit sbom` | `--format`, domyślnie z nazwy pliku (`*.spdx.json`, `*.spdx`, `*.xml`, inaczej CycloneDX JSON) | Pipeline wysyła to, co wygenerował jego skaner |
| UI | Pole „Format” obok pliku, wstępnie ustawione z nazwy pliku, do zmiany przed wysłaniem; rewizja i import pokazują np. „SPDX 2.3 tag-value” | Osoba widzi i potwierdza, jako co dokument zostanie sprawdzony |

## 3. Testy

- **Fixtures z prawdziwych narzędzi** (`lab/lab.sh sbom-formats`, build Java b101 z PSCP-089): Syft 1.57.2 (SPDX 2.3 JSON, SPDX 2.2 JSON, SPDX tag-value, CycloneDX 1.7 XML) i Trivy 0.77.0 (SPDX 2.3 JSON i tag-value), skanowane z wnętrza katalogu builda, więc bez lokalnych ścieżek. Do tego skan Trivy samego SPDX (`trivy sbom`), na którym sprawdzane jest dopasowanie ustaleń.
- **Jednostkowe** `SbomFormatsTests`: każdy fixture jest ważny i daje te same trzy purle (aplikacja, commons-lang3, commons-text); JSON i tag-value tego samego dokumentu dają te same komponenty; podmiot i komponenty; błędy tag-value z linią; brak wymaganego pola łapie oficjalny schemat; precheck każdego formatu; XXE; błąd XSD z linią; spłaszczanie zagnieżdżonych komponentów XML; mapowanie media type. `EmitterTests`: media type z nazwy pliku.
- **Integracyjne** `SbomImportTests`: SPDX JSON 2.3 i 2.2, tag-value Trivy i CycloneDX XML przez API → rewizja, format, wersja, komponent z purl, pobranie bajt w bajt z właściwym typem i rozszerzeniem; raport Trivy dopasowany do komponentu z SPDX (`inCurrentSbom = true` dla CVE-2022-42889 w commons-text 1.9); tag-value z nieznanym tagiem odrzucony z linią; odmowy przed kolejką dla złych typów i wersji.
- **Kontrakt:** OpenAPI `1.0.0-draft.39` (typy treści, `SbomFormat`, `specVersion` 2.2/2.3, `format` importu); test SPDX JSON z labu przeciw dostarczonym schematom niezależnym walidatorem (Ajv).
- **UI:** `SbomPanel.test.tsx` (zgadywanie formatu z nazwy, zmiana przed wysłaniem, etykieta rewizji SPDX).

## 4. Poza zakresem

- SPDX 3.0 (JSON-LD) i SPDX RDF/XML, YAML; CycloneDX Protocol Buffers.
- Eksport SBOM w innym formacie niż oryginał: Aftory oddaje dokument tak, jak go dostał.
- Licencje z SBOM (FR-014 dotyczy wczytywania; licencje komponentów nie są dziś częścią modelu).
