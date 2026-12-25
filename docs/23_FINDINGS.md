# 23. Rejestr ustaleń SCA i import plikowy (PSCP-014)

[← Import CSV](22_CSV_IMPORT.md) · [Import SBOM](20_SBOM_IMPORT.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-014, do akceptacji w PR. Spełnia FR-030 i część T-SCA-01 (ustalenie widoczne, bez oceny). Oceny wydań i ich zatwierdzanie (FR-031/032) to PSCP-015.

## Przepływ

1. Pipeline lub użytkownik (Administrator, Security Manager, Operator) wysyła raport skanera w formacie `contracts/schemas/findings-import.v1.schema.json` na `POST /api/v1/releases/{releaseId}/finding-imports`.
2. Serwer sprawdza tylko to, czego potrzebuje do przyjęcia: JSON, `schemaVersion: 1`, `importId`, oraz czy `releaseExternalId` to identyfikator tego wydania. Zapisuje oryginał w raw storage i kolejkuje zadanie `findings.import` (202).
3. Worker waliduje raport schematem kontraktu (ten sam plik co testy kontraktowe, offline). Następnie w jednej transakcji zapisuje podatności, ustalenia i obserwacje, albo zapisuje powody odrzucenia.
4. Ekran wydania pokazuje ustalenia (kafelki ważności jako filtry, wyszukiwanie, „w bieżącym SBOM”) oraz listę raportów z wynikiem, licznikami i błędami.

**Raporty skanerów (PSCP-088).** Ten sam endpoint przyjmuje też raport Trivy, Grype, OSV-Scanner albo SARIF tak, jak go zapisał skaner (`?format=`). Worker tłumaczy go na ten format i dalej wszystko działa jak wyżej; mapowanie, klucz idempotencji i ograniczenia w [docs/57](57_SCANNER_REPORTS.md).

## Model

| Jednostka | Tożsamość | Co się zmienia |
|---|---|---|
| Podatność | identyfikator w tenancie (`CVE-…`, `GHSA-…`, inny prefiks = przestrzeń nazw) | nic, rekord niezmienny |
| Raport (import) | `importId` producenta w obrębie wydania | status, wynik, liczniki |
| Ustalenie | wydanie + podatność + skaner + komponent (purl, a bez purl `nazwa@wersja`) | ostatnie wartości: ważność, aliasy, odnośnik, kiedy ostatnio zgłoszone, „już niezgłaszane” |
| Obserwacja | ustalenie + raport | nic; pozycja w tablicy `findings` raportu to surowy odnośnik |

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Ustalenie a ocena | Ustalenie nie ma pola affected / not_affected. Schemat odrzuca raport z takim polem (`additionalProperties: false`). Pusta lista mówi wprost, że to nie dowód braku wpływu | FR-030/031, T-SCA-01 |
| Trasa | `POST /releases/{releaseId}/finding-imports` zamiast planowanego `/findings/imports`. `releaseExternalId` w raporcie musi zgadzać się z tym wydaniem (inaczej 400) | `externalId` wydania jest unikalny tylko w produkcie, więc sam identyfikator z raportu byłby niejednoznaczny. Zgodność chroni przed wgraniem raportu do złego wydania |
| Idempotencja | `importId` to klucz w obrębie wydania. Ten sam identyfikator i te same bajty → 200 z wcześniejszym importem, jedno zadanie. Ten sam identyfikator i inne bajty → 409. Nowy skan z tymi samymi ustaleniami → obserwacje rosną, ustalenia nie | FR-030: powtórne pobranie nie mnoży ustaleń |
| Aliasy | Zapisywane przy ustaleniu tak, jak podał skaner, i przeszukiwalne. Same nigdy nie scalają podatności: `CVE-x` i `GHSA-y` to dwa rekordy. Ekrany pokazują powiązanie (docs/30, PSCP-120), a osoba może potwierdzić, że to jedna podatność; rekordy zostają dwa, ale liczą się razem (docs/30, PSCP-121) | FR-030: bez rozpoznanej tożsamości aliasy nie są scalane |
| Źródło | Skaner jest częścią tożsamości ustalenia. Dwa skanery zgłaszające to samo dają dwa widoczne ustalenia | Zachowanie źródła; „już niezgłaszane” liczone per skaner |
| Zniknięcie z nowszego skanu | Ustalenie, którego nie ma w nowszym skanie tego samego skanera, dostaje `notReportedSince` (czas tego skanu). Zostaje na liście, w osobnym liczniku. To sygnał do przeglądu, nigdy „fixed”. Ponowne zgłoszenie czyści znacznik | T-SCA-02 |
| Kolejność skanów | O „ostatnich wartościach” decyduje `scannedAt`, nie kolejność wgrania. Spóźniony starszy skan tylko przesuwa „pierwsze zgłoszenie” wstecz | Retry i ręczne dogrywanie zaległych raportów |
| SBOM | `sbomDocumentDigest`, gdy podany, musi wskazywać rewizję SBOM tego wydania (inaczej odrzucenie). Lista pokazuje, czy komponent jest w bieżącym SBOM (po purl, potem `nazwa@wersja`); bez SBOM wartość to „brak SBOM”, nie „nie” | Spójność z PSCP-011; zmiana SBOM to powód przeglądu (PSCP-015) |
| Czas | `scannedAt` z jawną strefą; w przyszłości (ponad 5 min) → odrzucenie | Jak w PSCP-012/013 |
| Duplikaty w raporcie | Ta sama podatność w tym samym komponencie dwa razy to jedno ustalenie (liczy się pierwszy wpis) | Brak mnożenia |
| Współbieżność | Zadanie trzyma blokadę doradczą per tenant na czas zapisu | Podatności są wspólne dla wydań, a „już niezgłaszane” zależy od stanu po poprzednim imporcie |
| Ślad | Audyt `findings.submitted`, `findings.imported`, `findings.rejected`, `findings.downloaded`. Outbox `findings.imported` (wydanie, import, liczba nowych i już niezgłaszanych) dla PSCP-015 | Oceny muszą wiedzieć, co przejrzeć |
| Niezmienność | Triggery: podatności i obserwacje bez UPDATE/DELETE/TRUNCATE; ustalenia i raporty bez DELETE; kolumny tożsamości ustalenia bez zmian | ADR-005 |
| Ważność | `critical, high, medium, low, unknown, none`, zapisana jako ranga do sortowania. `unknown` sortuje się przed `none` | Nieznana ważność nie jest „bezpieczna” |
| Kolory | Ważność rozróżnia wypełnienie i obramowanie w palecie Cobalt, bez czerwieni i żółci | Zasada palety projektu |

## Testy

- `tests/UnitTests/FindingReportTests.cs`: fixture kontraktu, odrzucenie raportu z oceną, błędne wpisy, pola serwera, czas bez strefy, klucz komponentu bez purl, precheck, przestrzeń nazw.
- `tests/IntegrationTests/FindingImportTests.cs`: raport → ustalenie bez oceny, „w SBOM” po imporcie SBOM, idempotencja (200 i 409), aliasy bez scalania, „już niezgłaszane” i spóźniony starszy skan, odrzucenia (inne wydanie, 415, 404, przyszły czas, nieznany SBOM, pole statusu), oryginał bajt w bajt, RBAC, izolacja tenantów, triggery, stronicowanie.
- `src/Web/src/components/FindingsPanel.test.tsx`: lista bez ocen i ze znacznikiem przeglądu, filtr z kafelków, pusta lista nie jest dowodem, konflikt identyfikatora.
