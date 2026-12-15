# 20. Import SBOM, rewizje i przechowywanie oryginałów (PSCP-011)

[← Rejestr produktów](19_PRODUCT_REGISTRY.md) · [Usługi platformy](18_PLATFORM_SERVICES.md) · [Kontrakty](../contracts/README.md) · [SPDX i CycloneDX XML (PSCP-060)](59_SBOM_FORMATS.md)

Status: zaimplementowane w PSCP-011, do akceptacji w PR. Spełnia FR-012 i FR-013, test T-REG-02.

## Przepływ

1. `POST /api/v1/releases/{id}/sbom-imports` przyjmuje CycloneDX JSON (`application/vnd.cyclonedx+json` lub `application/json`). Rola: Administrator, Security Manager lub Operator.
2. Szybka kontrola w żądaniu: rozmiar (domyślnie 20 MiB, `Storage:MaxDocumentBytes`), poprawny JSON (głębokość do 64), `bomFormat = CycloneDX`, obsługiwana `specVersion`. Błąd → 400 z polami, nic nie jest zapisywane poza wpisem audytu `sbom.rejected`.
3. Oryginał trafia bajt w bajt do magazynu surowych dokumentów (adresowany SHA-256, sprawdzany przy odczycie, PSCP-006). Powstaje wpis importu i zadanie `sbom.import` → 202 z zadaniem.
4. Worker waliduje dokument oficjalnym schematem CycloneDX, lokalnie i bez sieci. Wynik:
   - **przyjęty**: nowa rewizja wydania z listą komponentów (zagnieżdżone spłaszczone w kolejności dokumentu), audyt `sbom.revision_created`, zdarzenie outbox `sbom.revision_created`,
   - **bez zmian**: dokument identyczny z bieżącą rewizją,
   - **odrzucony**: powody (ścieżka i opis, najwyżej 50) zostają przy imporcie, rewizja nie powstaje, audyt `sbom.rejected`.

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Wersje CycloneDX | 1.6 i 1.7, jawnie. Inne wersje i formaty (XML, SPDX) są odrzucane z przyczyną | FR-012 wymaga co najmniej 1.6. Narzędzie `dotnet CycloneDX` z labu generuje już 1.7, więc sama 1.6 odrzucałaby prawdziwe SBOM. SPDX to FR-014 (SHOULD) |
| Schemat | Oficjalne pliki z CycloneDX/specification w `contracts/schemas/vendor/cyclonedx` (Apache-2.0, skróty w README), walidacja biblioteką NJsonSchema (MIT) | Brak pobierania schematów z sieci w czasie pracy. JsonSchema.Net odpadł: od wersji 8 ma licencję OSMF EULA, niezgodną z polityką licencji permisywnych |
| Idempotencja | Ten sam dokument co bieżąca rewizja → 200 i bieżąca rewizja, bez zadania. Dwa wysłania przed przetworzeniem → jedno zadanie i jeden import (klucz: wydanie, SHA-256, numer bieżącej rewizji) | FR-011/012, T-REG-02 |
| Korekta | Inny dokument → nowa rewizja o kolejnym numerze. Powrót do wcześniejszego dokumentu (A, B, A) to też nowa rewizja, bo zmienia stan bieżący | FR-013: historia zamiast nadpisywania |
| Niezmienność | Rewizje i komponenty: trigger odrzuca UPDATE, DELETE i TRUNCATE. Importów nie da się usunąć | ADR-005, dowód |
| Ponowna weryfikacja ocen | Każda nowa rewizja publikuje `sbom.revision_created` (wydanie, rewizja, poprzednia rewizja) w outbox. Konsumentem będą oceny wydań (PSCP-015), które oznaczą zależne oceny do review | FR-013. Ocen jeszcze nie ma, zdarzenie jest gotowe |
| Wyszukiwanie komponentów | Po nazwie lub purl (`q`), stronicowane. Indeks haszowy po `purl` pod dopasowanie ustaleń (PSCP-014) | purl nie ma limitu długości, indeks B-tree mógłby odrzucić długi wpis |
| Pobranie oryginału | Wszystkie role z dostępem do wydania. Każde pobranie trafia do audytu `sbom.downloaded` | SBOM ujawnia zależności klienta (docs/07, T-SEC-04) |
| Nieudane zadanie | Import zostaje „w walidacji”, a UI pokazuje stan zadania. Ponowienie działa przez `POST /jobs/{id}/retry` (PSCP-006) | Błąd techniczny nie jest wynikiem walidacji |

## Poza zakresem

- SPDX i inne formaty: FR-014, zrealizowane w PSCP-060 (CycloneDX XML, SPDX 2.2/2.3 JSON i tag-value), [docs/59](59_SBOM_FORMATS.md).
- Import SBOM przez tożsamość integracji (pipeline): PSCP-020/041.
- Oznaczanie zależnych ocen do review: PSCP-015 (konsument zdarzenia).
