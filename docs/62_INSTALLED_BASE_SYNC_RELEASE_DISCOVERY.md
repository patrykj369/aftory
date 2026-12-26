<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 62. Synchronizacja bazy instalacji z CRM/ITSM i odkrywanie wydań (PSCP-064)

[← Jira i GitHub Actions](61_JIRA_GITHUB_ACTIONS.md) · [Design system w aplikacji →](63_DESIGN_SYSTEM_UI.md) · [Import bazy instalacji](22_CSV_IMPORT.md) · [Źródła](25_EVIDENCE_SOURCES.md) · [Rozpoznawanie wydań](27_RELEASE_RECOGNITION.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-064, PR #65 (merge 44f7a5e, 2026-12-16). Kryterium: idempotentne mapowanie, bez zgadywania tożsamości.

Właściciel wybrał wariant neutralny (2026-12-16): bez adaptera konkretnego CRM. System po stronie klienta (CRM, ITSM, CMDB, skrypt) wysyła ten sam kontrakt CSV co ręczny import, a Aftory pokazuje buildy widziane w dowodach, które nie pasują do żadnego zarejestrowanego wydania. Rejestruje je zawsze osoba.

## 1. Synchronizacja bazy instalacji

1. Administrator tworzy źródło (docs/25) z rodzajem `installed-base`. Źródło z samym tym rodzajem aktywuje się bez zakresu instalacji, bo niczego nie obserwuje; źródło łączące go z rodzajami dowodów nadal wymaga zakresu.
2. Integracja wysyła `POST /api/v1/integration/installed-base` z `Authorization: Bearer aft_src_…` i `multipart/form-data` z plikami `customers`, `installations`, `nodes` w kontrakcie CSV v1 (przecinek albo średnik; plik .xlsx z tymi samymi kolumnami też jest przyjmowany; docs/22, `contracts/csv/installed-base/columns.v1.json`). Limity jak w imporcie ręcznym.
3. Każde wysłanie tworzy podgląd importu z `sourceId`, widoczny w Baza instalacji → Import z oznaczeniem „ze źródła”. Dalej działa dokładnie jak import ręczny: dopasowanie wyłącznie po identyfikatorze zewnętrznym, wiersz `decommissioned` daje tylko `withdrawal_pending`, zatwierdzenie przez job `installation_import.commit`, podgląd ważny 24 h.
4. Domyślnie podgląd czeka na osobę (Administrator, Security Manager, Operator), która go przegląda i zatwierdza. Administrator może włączyć w źródle `applyInstalledBase`: wtedy podgląd bez błędów zostaje od razu zatwierdzony (status `committing`, audyt bez osoby). Podgląd z błędami zawsze czeka i niczego nie zapisuje.

Odpowiedzi: `201` nowy import; `200` ten sam import, gdy źródło wysłało identyczne pliki (SHA-256 wszystkich trzech) co w swoim ostatnim imporcie, który nie wygasł i nie zakończył się błędem; `403` źródło nieaktywne albo bez rodzaju `installed-base` (audyt `installed_base.denied`); `401` brak lub zły token; `400`, `413`, `415` jak w imporcie ręcznym. Rodzaj `installed-base` nie jest rodzajem zdarzenia: `POST /api/v1/ingest/events` z nim odpowiada 400.

## 2. Odkrywanie wydań

`GET /api/v1/products/{productId}/release-discovery?days=30` (wszystkie role, `days` 1–90) i panel „Buildy bez zarejestrowanego wydania” na stronie produktu, nad rejestracją wydania.

- Bierze przyjęte obserwacje `runtime` i `offline-runtime` instalacji produktu z okresu, z najnowszym rozpoznaniem każdej obserwacji, i zostawia te o statusie nieznanym.
- Grupuje je po odcisku zestawu artefaktów: SHA-256 posortowanych par `nazwa|MVID`, a bez MVID `nazwa|SHA-256` (ta sama tożsamość artefaktu co w docs/27). Nazwa wydania podana przez nadawcę jest pokazywana tylko jako wskazówka i nie wpływa na grupowanie.
- Dla każdego buildu: liczba obserwacji, węzłów, węzłów, na których ostatni pomiar nadal ma ten build, instalacje, pierwsze i ostatnie wystąpienie, odnośnik do najnowszej obserwacji.
- Rozpoznanie jest liczone ponownie wobec bieżących wydań. Gdy build pasuje już do zarejestrowanego wydania, panel mówi „teraz zarejestrowany jako …” (następny pomiar zostanie rozpoznany; stare obserwacje nie są przeliczane). Inaczej pokazuje najbliższe wydanie: ile artefaktów pasuje i które się różnią.

## 3. Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Adapter CRM | Brak adaptera konkretnego dostawcy; neutralny kontrakt CSV przez poświadczenie źródła | Każdy CRM/ITSM wyeksportuje CSV; jeden kontrakt do utrzymania, ta sama walidacja i ten sam podgląd co ręcznie |
| Tożsamość | Klient, instalacja i węzeł tylko po identyfikatorze zewnętrznym; brak dopasowania po nazwie, hoście czy podobieństwie | Kryterium zadania: bez zgadywania tożsamości |
| Idempotencja | Identyczne pliki z tego samego źródła zwracają istniejący import; zatwierdzenie tych samych danych daje „bez zmian” | Integracja wysyłająca co godzinę nie mnoży podglądów ani zmian |
| Zatwierdzanie | Domyślnie osoba; automatyczne tylko po włączeniu przez Administratora i tylko bez błędów | Zmiana bazy instalacji zmienia mianownik ekspozycji |
| Wydania | Aftory nigdy nie tworzy wydania z danych z terenu; tylko pokazuje build i najbliższe wydanie | Wydanie to deklaracja producenta (docs/27); build z terenu może być podróbką, poprawką lokalną albo błędem pomiaru |
| Koszt odkrywania | Liczone przy odczycie, bez nowych tabel: najwyżej 5000 obserwacji (flaga `truncated`), najwyżej 100 buildów | Funkcja pomocnicza; wynik zawsze świeży względem bieżących wydań |

## 4. Testy

- `InstalledBaseSyncTests` (integracyjne): podgląd z CRM, ten sam eksport → ten sam import, zatwierdzenie i zmiana; automatyczne zatwierdzanie i czekanie przy błędach; odmowy (kolektor bez rodzaju, brak tokenu, JSON zamiast multipart, źródło zawieszone, rodzaj w ingest) z audytem; odkrywanie na zdarzeniach z labu (build nieznany, najbliższe wydanie, po rejestracji „zarejestrowany jako”, `currentOnNodes`, walidacja `days`, nieznany produkt).
- `ReleaseDiscoveryTests` (jednostkowe): odcisk, najbliższe wydanie, `IsEvidence`.
- Web: `ReleaseDiscovery.test.tsx`, `Sources.test.tsx` (przełącznik i instrukcja dla źródła CRM).

## 5. Ograniczenia

- Nie testowano z prawdziwym CRM ani ITSM; kontrakt to CSV, a eksport po stronie klienta jest jego konfiguracją.
- Brak mapowania innych kolumn niż szablon v1 i brak archiwizacji z synchronizacji (jak w docs/22).
- Odkrywanie nie przelicza starych rozpoznań ani nie rejestruje wydań.
