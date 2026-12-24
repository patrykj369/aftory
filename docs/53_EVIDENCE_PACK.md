<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 53. Pakiet dowodów dla klienta (PSCP-084)

[← VEX](52_VEX.md) · [Raporty kampanii](36_CAMPAIGN_REPORTS.md) · [Decyzje](16_DECISION_RECORD.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Zegar CRA →](54_CRA_REPORTING_CLOCK.md)

Status: zaimplementowane w PSCP-084 (PR #56).

- **AC PSCP-084:** raport per klient: co było podatne, co zweryfikowano, kiedy i jakim dowodem, z mianownikiem i unknown (§1–§2); HTML, CSV i PDF (§3); PDF bez płatnych bibliotek, licencja zależności sprawdzona (§4); viewer może eksportować (§5).

## 1. Co jest w pakiecie

Pakiet to migawka dla jednego klienta, zrobiona w chwili utworzenia i zapisana jako dokument JSON z SHA-256 (tabela `customer_evidence_packs`, tylko do dopisywania, RLS). Każdy eksport powstaje z tych samych zapisanych bajtów, po sprawdzeniu skrótu.

| Pytanie klienta | Gdzie w pakiecie |
|---|---|
| Co było podatne | Kampanie (podatność, produkt, status kampanii), które objęły instalacje klienta; przy każdej instalacji `inScopeSince`, czyli od kiedy była w zakresie kampanii |
| Co zweryfikowano | `state` i `reason` z oceny dowodów (ta sama ocena co w raporcie kampanii, docs/36) oraz werdykt zamknięcia; `verified` liczy tylko `fixed` i `not_affected` |
| Kiedy | `evaluatedAt` kampanii, `validUntil` wyniku, `latestEvidenceAt` (najnowsza obserwacja użyta w ocenie) |
| Jakim dowodem | `evidenceIds` przy wyniku i lista `evidence` (źródło, czas obserwacji, treść bez danych osobowych, jak w raporcie kampanii) oraz `nodes` i `gaps` |
| Mianownik | `denominator`: wszystkie instalacje klienta, ile objęła choć jedna kampania, ile żadna, ile kampanii jest w pakiecie i ile pominięto |
| Unknown | Wyniki `unknown`, `partial`, `stale` i oczekujące są pokazane jako takie i liczone jako `unresolved`, nigdy jako zweryfikowane. Instalacje bez kampanii są w CSV i PDF jako `not_evaluated` |

Pakiet zaczyna się od tego samego zastrzeżenia co raport kampanii: mówi tylko o wymienionych podatnościach i instalacjach tego klienta w chwili oceny i nie jest stwierdzeniem, że instalacja jest bezpieczna w ogóle.

Zakres: najnowsze 50 kampanii, które objęły instalacje klienta (każda jest oceniana w całości, więc limit chroni czas odpowiedzi); liczba pominiętych jest w `denominator.campaignsLeftOut` i w nagłówku pakietu. Wyjątki i komunikacja są tylko te, które dotyczą instalacji klienta; odbiorca komunikacji zostaje w platformie (T-SEC-04). Instalacje innych klientów nie trafiają do pakietu w żadnej postaci.

## 2. API

| Metoda | Ścieżka | Role |
|---|---|---|
| POST | `/api/v1/customers/{customerId}/evidence-packs` | Administrator, Security Manager, Operator (audyt `customer.evidence_pack_created`) |
| GET | `/api/v1/customers/{customerId}/evidence-packs` | każda rola (najnowsze 100, bez treści) |
| GET | `/api/v1/evidence-packs/{packId}` | każda rola |
| GET | `/api/v1/evidence-packs/{packId}/export?format=json\|csv\|html\|pdf` | każda rola (audyt `customer.evidence_pack_exported` z formatem i skrótem) |

Nagłówek `X-Aftory-Report-Sha256` podaje skrót zapisanego dokumentu. Bajty niezgodne ze skrótem nie są wydawane (500, audyt z wynikiem `failed`). Kontrakt: `contracts/openapi/aftory-api.v1.yaml`, draft.34.

## 3. Formaty

- **JSON:** zapisany dokument bajt w bajt; jego SHA-256 to skrót pakietu.
- **CSV:** wiersz na instalację i kampanię oraz wiersz `not_evaluated` na każdą instalację bez kampanii. Kolumny: `pack_id`, `pack_sha256`, `customer`, `vulnerability_id`, `product`, `campaign_status`, `installation_id`, `environment`, `in_scope_since`, `state`, `reason`, `valid_until`, `latest_evidence_at`, `closure_verdict`, `exception_id`, `nodes`, `gaps`, `evidence_ids`, `policy_revision`, `evaluated_at`. Każda komórka przez ochronę przed formułami (T-SEC-05).
- **Język** HTML i PDF: `lang=pl|en`, domyślnie `en` (ADR-036, PSCP-118). W aplikacji wybiera się go nad listą pakietów, bo klient może czytać w innym języku niż osoba, która wysyła pakiet. Stany, powody i luki są słowami, tymi samymi co na ekranach (`ReportWords`); kod bez tłumaczenia jest drukowany bez zmian. JSON i CSV zostają przy kodach. HTML i PDF powstają z jednej treści.
- **HTML:** strona do druku jak raport kampanii, wszystkie wartości escapowane, bez skryptów, z CSP `sandbox` (T-SEC-05).
- **PDF:** A4 poziomo, PDF 1.7, nagłówek z zastrzeżeniem i mianownikiem, podsumowanie kampanii, tabela wyników per kampania (nagłówek tabeli powtarzany na każdej stronie), instalacje bez kampanii, lista dowodów; stopka z numerem strony. Ten sam pakiet w tym samym języku daje te same bajty (bez daty w metadanych).

## 4. Generator PDF i licencje

PDF powstaje we własnym kodzie (`src/Infrastructure/Reports/PdfReport.cs`, `TrueTypeFont.cs`), bez nowej zależności NuGet. Powód: sprawdzone 2026-12-13 biblioteki .NET bez opłat albo zmieniły licencję, albo wymagają natywnych bibliotek:

| Biblioteka | Licencja | Ocena |
|---|---|---|
| PDFsharp / MigraDoc 6.5.0 i 7.0 preview (2026-10) | AGPL-3.0-only | Odrzucone: nie do pogodzenia z PolyForm Noncommercial bez udostępnienia na AGPL |
| PDFsharp 6.2.4 | MIT (ostatnia wersja MIT) | Możliwe, ale bez dalszych poprawek bezpieczeństwa na MIT |
| QuestPDF | Community MIT tylko dla firm z przychodem poniżej progu, dalej płatna | Odrzucone: płatna licencja u części klientów |
| iText 7+ | AGPL albo komercyjna | Odrzucone |
| Chromium / wkhtmltopdf w kontenerze | różne, natywne binaria | Odrzucone: duży obraz, nowa powierzchnia ataku w API |

Decyzja właściciela 2026-12-13: własny generator PDF (odrzucone warianty: PDFsharp 6.2.4 na MIT, brak PDF po stronie serwera z drukiem HTML w przeglądarce).

Generator obsługuje tylko to, czego potrzebuje pakiet: tekst, tabele z zawijaniem i podziałem na strony, ramki i linie. Czcionka to Inter 4.1 (SIL OFL 1.1, `src/Infrastructure/Reports/Fonts/`, skróty SHA-256 w README tam): do każdego PDF trafia podzbiór użytych glifów jako CIDFontType2 z mapą ToUnicode, więc polskie znaki są wyświetlane i kopiowalne. OFL pozwala osadzać czcionkę w dokumentach; tekst licencji jest w repozytorium i w NOTICE.md.

Testy: `EvidencePackRenderingTests` (struktura PDF, tablica xref, osadzone czcionki, deterministyczność, wiele stron, poprawny podzbiór TTF, CSV, HTML) i `EvidencePackTests` (API). Ręcznie sprawdzone narzędziami Poppler (`pdfinfo`, `pdffonts`, `pdftotext`, `pdftoppm`).

## 5. Dostęp

Viewer pobiera każdy format (decyzja właściciela 2026-12-09, docs/47 §6); tworzenie pakietu, jak raportu kampanii, mają Operator, Security Manager i Administrator. Pakiet innej organizacji i jej klient dają 404 (RLS, `CrossTenantSweepTests`). Trasy są w wygenerowanej macierzy docs/47 §7, tabela w inwentarzu tylko do dopisywania docs/47 §5.

## 6. Czego nie ma

- Wysyłki pakietu do klienta: użytkownik pobiera plik i przekazuje go sam (FR-029).
- Podpisu cyfrowego PDF; integralność daje SHA-256 dokumentu JSON, podany w każdym formacie.
- Wyboru kampanii do pakietu; zawsze najnowsze 50 z liczbą pominiętych.
- Historii podatności sprzed kampanii: „co było podatne” to zakres kampanii, nie pełna historia ekspozycji.
