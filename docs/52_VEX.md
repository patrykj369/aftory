<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 52. VEX: import i eksport per wydanie (PSCP-061)

[← KEV i EPSS](51_EXPLOIT_DATA.md) · [Wymagania](03_FUNCTIONAL_REQUIREMENTS.md) · [Decyzje](16_DECISION_RECORD.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Pakiet dowodów →](53_EVIDENCE_PACK.md)

Status: zaimplementowane w PSCP-061 (PR #55).

- **AC PSCP-061 (FR-035, T-SCA-01):** import i eksport VEX w uzgodnionym formacie (§1); jawny status approval: niezaakceptowana informacja VEX nie zamyka problemu (§2); eksport tylko zatwierdzonych ocen (§3).

## 1. Formaty

| Format | Import | Eksport |
|---|---|---|
| OpenVEX | `@context` `https://openvex.dev/ns/…` (0.2.0, także 0.0.x z nazwą podatności jako tekstem) | 0.2.0, `application/json` |
| CycloneDX VEX | `bomFormat` CycloneDX, `specVersion` 1.4–1.7, `vulnerabilities[].analysis` | 1.6, `application/vnd.cyclonedx+json` |

Mapowanie statusów na wynik oceny (FR-031):

| Ocena Aftory | OpenVEX | CycloneDX `analysis.state` |
|---|---|---|
| `not_affected` | `not_affected` | `not_affected`, `false_positive` (eksport: `not_affected`) |
| `affected` | `affected` | `exploitable` |
| `fixed` | `fixed` | `resolved`, `resolved_with_pedigree` (eksport: `resolved`) |
| `unknown` | `under_investigation` | `in_triage` |

Produkt w eksporcie to `pkg:generic/<identyfikator produktu>@<identyfikator wydania>`. Przykłady eksportu są w `contracts/fixtures/vex/` i test kontraktu sprawdza je oficjalnymi schematami OpenVEX 0.2.0 i CycloneDX 1.6 (`contracts/schemas/vendor/`).

## 2. Import

`POST /api/v1/releases/{releaseId}/vex` (Administrator, Security Manager, Operator; `?dryRun=true` tylko pokazuje, co by się stało). Wydanie wybiera użytkownik: produkty wymienione w dokumencie są czytane, ale nie dopasowywane, bo nie ma wiarygodnego klucza między identyfikatorami dostawcy a wydaniem w Aftory.

| Sytuacja dla podatności | Wynik |
|---|---|
| Brak oceny albo inna decyzja (także oczekująca na przegląd) | `draft_created`: nowa rewizja w stanie szkicu |
| Zatwierdzona ocena z tym samym wynikiem | `unchanged` |
| Otwarty szkic | `open_draft`: nic nie zapisano, praca człowieka nie jest nadpisywana |
| Dokument podaje dla niej różne statusy | `ambiguous`: nic nie zapisano |
| Nieczytelny identyfikator albo status | `invalid` |
| Ktoś zapisał rewizję w trakcie importu | `changed_meanwhile` |

- Szkic nie zmienia oceny wydania, ekspozycji, kampanii ani planu, dopóki Security Manager go nie zatwierdzi (FR-032). Test `VexTests` sprawdza, że po imporcie stan to `draft` i wynik `unknown`.
- Uzasadnienie szkicu mówi, skąd przyszło stwierdzenie (format, status, uzasadnienie, autor, data) i zawiera jego treść; odwołania do dowodu to `vex-import:<id>` i `vex:<id dokumentu>`.
- Dokument jest zapisywany bez zmian (`raw_documents`, SHA-256), import w `vex_imports` (tylko do dopisywania, RLS) z wynikiem każdego stwierdzenia. Audyt: `vex.imported`, `vex.refused`, oraz `assessment.revised` dla każdego szkicu.
- Limity: rozmiar dokumentu jak dla SBOM (`Storage:MaxDocumentBytes`), do 10 000 stwierdzeń.

## 3. Eksport

`GET /api/v1/releases/{releaseId}/vex?format=openvex|cyclonedx` (każda rola, docs/47 §7). Zawiera tylko zatwierdzone oceny; szkice i oceny odesłane do przeglądu są pomijane. Te same zatwierdzone oceny dają te same bajty (identyfikator dokumentu z treści, data z ostatniego zatwierdzenia). Uzasadnienie oceny idzie do `impact_statement` / `action_statement` / `status_notes` (OpenVEX) albo `analysis.detail` (CycloneDX), z odwołaniami do dowodów. Każdy eksport jest w audycie (`vex.exported`, z SHA-256 dokumentu). Ponowny import własnego eksportu daje same `unchanged`.

## 4. Czego nie ma

- Automatycznego zatwierdzania VEX od zaufanych dostawców: każda decyzja przechodzi przez Security Managera.
- Dopasowania produktów i wersji z dokumentu do wydań oraz VEX na poziomie komponentu (CycloneDX `affects` z wersjami).
- Podpisów dokumentów (np. in-toto, Sigstore).
