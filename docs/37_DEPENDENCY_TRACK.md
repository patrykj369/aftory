# 37. Adapter Dependency-Track (PSCP-040)

[← Raport kampanii](36_CAMPAIGN_REPORTS.md) · [Import znalezisk](06_ARCHITECTURE_INTEGRATIONS.md#5-integracje-mvp) · [Bezpieczeństwo](07_SECURITY_NFR.md) · [Laboratorium](../lab/README.md)

Status: zaimplementowane w PSCP-040, do akceptacji w PR. Spełnia:

- **FR-071:** błąd integracji jest widoczny (wynik i przyczyna każdej synchronizacji, ostatni błąd przy przypisaniu, 502 z kodem przyczyny zamiast pustej listy). Wcześniejsze dane nie znikają: nieudana synchronizacja niczego nie importuje i niczego nie zmienia. Brak danych to niepewność: projekt jeszcze nie analizowany nie daje pustego raportu.
- **docs/06 §5:** mapowanie projektu do release jest zatwierdzane, a brak znaleziska nigdy nie oznacza „fixed”. Znalezisko, którego Dependency-Track już nie zgłasza, dostaje w imporcie znalezisk (PSCP-014) status „nie zgłaszane od”, a o naprawie decydują dowody i ocena.
- **T-INT-01:** rzeczywisty sync w labie. Prawdziwy Dependency-Track 4.14.1 z trzema buildami z labu dał wynik zgodny z [lab/EXPECTED.md](../lab/EXPECTED.md): GHSA-5crp-9r3c-p9vr w b101 i b103, nic w b102. Cały workflow z Dependency-Track w jednym przebiegu: PSCP-044, [docs/46](46_LAB_E2E.md).

## Jak działa

1. Administrator wybiera serwer z listy dozwolonych adresów i podaje klucz API zespołu. Aftory sprawdza `/api/version` i stronę projektów tym kluczem, dopiero potem zapisuje połączenie.
2. Lista projektów pokazuje aktywne projekty serwera. Każdy (operator, Security Manager, administrator) może zaproponować, który release opisuje dany projekt.
3. Security Manager albo administrator zatwierdza przypisanie. Zatwierdzenie od razu kolejkuje pierwszą synchronizację. Zgodnie z decyzją właściciela z 2026-12-02 może zatwierdzić także własną propozycję.
4. Synchronizacja to zadanie w tle (`dependency_track.sync`). Czyta wersję serwera, projekt i jego znaleziska (`/api/v1/finding/project/{uuid}?suppressed=true`), zamienia je na raport znalezisk v1 i przekazuje do zwykłego importu znalezisk (PSCP-014). Dalej działa tak samo jak raport skanera: aliasy, „nie zgłaszane od”, historia obserwacji, izolacja.
5. Worker co 5 minut kolejkuje przypisania, którym minął interwał połączenia (domyślnie 60 minut, od 15 minut do 7 dni). „Synchronizuj teraz” kolejkuje najwyżej jedno zadanie na przypisanie i minutę.

## Decyzje

- **Lista dozwolonych adresów (SSRF).** Adres serwera musi być dokładnie równy, po normalizacji do `scheme://host:port/ścieżka`, jednemu z `DependencyTrack:AllowedBaseUrls` w konfiguracji instalacji. Ustala ją operator instalacji, nie organizacja. Inny adres (metadane chmury, baza, inny port, https zamiast http, dane logowania w URL) dostaje 400 i żadne zapytanie nie wychodzi. Przekierowania nie są wykonywane, odpowiedź ma limit 50 MB i czas 30 s.
- **Klucz API.** Szyfrowany kluczami Data Protection platformy (`Aftory.DependencyTrack.ApiKey.v1`), które API i worker dzielą w bazie. Klucz nigdy nie wraca w API, logu ani audycie; widać tylko cztery ostatnie znaki. Zespół w Dependency-Track potrzebuje tylko VIEW_PORTFOLIO i VIEW_VULNERABILITY.
- **Projekt po UUID, jeden do jednego.** Jeden projekt zasila jeden release, a release ma najwyżej jedno aktywne przypisanie (unikalne indeksy z pominięciem wycofanych). Nazwa i wersja projektu są tylko informacją i nigdy nie są dopasowywane automatycznie. W labie wersją projektu jest identyfikator buildu, bo b102 i b103 mają tę samą etykietę 1.4.1.
- **Identyfikator importu z czasu analizy.** `dtrack:{uuid}:{lastVulnerabilityAnalysis}`, a treść jest deterministycznie posortowana. Ta sama analiza daje więc te same bajty i import rozpoznaje duplikat („bez zmian”) zamiast mnożyć obserwacje. Nowa analiza to nowy raport.
- **Brak analizy to brak raportu.** Projekt bez `lastVulnerabilityAnalysis` kończy synchronizację błędem `not_analysed`, bo pusta lista znaczyłaby „nic nie znaleziono”.
- **Wyciszone znaleziska są importowane.** Wyciszenie i stan analizy w Dependency-Track (np. NOT_AFFECTED) to decyzja tamtego narzędzia, nie ocena w Aftory (FR-031). Stan analizy nie jest przenoszony; liczba wyciszonych jest w historii synchronizacji.
- **Pominięte wpisy są policzone.** Znalezisko bez wersji komponentu albo z identyfikatorem, którego kontrakt nie przyjmuje, jest pomijane i liczone jako `skipped`.
- **Ważność:** CRITICAL, HIGH, MEDIUM, LOW bez zmian; INFO jako `none`; UNASSIGNED i inne jako `unknown`.
- **Historia tylko do dopisywania.** `dependency_track_syncs` ma wyzwalacze bazy jak inne rejestry. Każda próba zapisuje wynik (`imported`, `unchanged`, `failed`), kod przyczyny, liczby, wersję serwera i czas analizy, a audyt dostaje `dependency_track.synced` albo `dependency_track.sync_failed`.
- **Ponowienia (PSCP-043).** Błąd przejściowy (`timeout`, `unreachable`, `server_error`, `unexpected_response`, `not_analysed`) jest ponawiany po 5 min, potem z podwajaną przerwą, najwyżej co interwał. Pozostałe kody czekają na zwykły interwał, bo bez zmiany konfiguracji wynik byłby ten sam. Szczegóły i stany: [docs/40](40_INTEGRATION_STATUS.md).
- **Wycofanie przypisania** wymaga powodu, zatrzymuje synchronizację i zostawia zaimportowane znaleziska. Release można potem przypisać ponownie.
- **CycloneDX 1.6 dla Dependency-Track.** Dependency-Track 4.12 i 4.14 odrzucają CycloneDX 1.7 („Unrecognized specVersion 1.7”), więc lab generuje dodatkowo `*.cdx16.json`. SBOM 1.7 pozostaje wejściem Aftory (PSCP-011).

Kody przyczyn: `timeout`, `unreachable`, `redirected`, `unauthorized`, `forbidden`, `not_found`, `server_error`, `unexpected_response`, `too_large`, `not_analysed`, `disabled`, `key_unreadable`, `rejected`, `conflict`. Ekran tłumaczy każdy na zdanie po polsku i angielsku.

## Uprawnienia

| Działanie | Kto |
|---|---|
| Podgląd połączenia, projektów, przypisań i historii, propozycja przypisania, „synchronizuj teraz” | operator, Security Manager, administrator |
| Zatwierdzenie i wycofanie przypisania | Security Manager, administrator |
| Połączenie, zmiana klucza, wstrzymanie i interwał | administrator |

Ekran jest w Ustawienia → Integracje, które widzą administrator i Security Manager.

## Lab i testy

`lab/dtrack.sh up|setup|findings|down` uruchamia `dependencytrack/apiserver:4.14.1` na 127.0.0.1:8091, ustawia losowe hasło administratora, zespół tylko do odczytu z kluczem, mirror OSV dla NuGet i wgrywa trzy SBOM-y. Sekrety trafiają tylko do `lab/out/dtrack.env` (poza gitem). `findings` zapisuje odpowiedzi API w `lab/fixtures/dtrack/`.

- Testy integracyjne odtwarzają te nagrane odpowiedzi (`FakeDependencyTrack`): allow-list i klucz, role i izolacja, pełny przepływ do znalezisk, „bez zmian”, błędy 401/403/500/przekierowanie bez utraty danych, brak analizy, zniknięcie znaleziska jako „nie zgłaszane”, wyciszenia, wycofanie, harmonogram i niezmienność historii.
- Test `Live_lab_Dependency_Track_synchronises_the_three_builds_as_expected` robi to samo przeciw prawdziwemu serwerowi, gdy ustawione są `AFTORY_LAB_DTRACK_URL` i `AFTORY_LAB_DTRACK_KEY`. Przebieg 2026-12-03 na Dependency-Track 4.14.1: zielony.
- Za proxy z inspekcją TLS Dependency-Track potrzebuje jego CA do pobrania danych OSV: `DTRACK_EXTRA_CA=/ścieżka/ca.pem lab/dtrack.sh up`.

## Ograniczenia

- Jedno połączenie na organizację. Projekty z pierwszej strony listy (100); kolejne strony są w API (`?page=`), ekran pokazuje pierwszą.
- Aftory nie wysyła niczego do Dependency-Track (SBOM, decyzje). Kierunek jest tylko do Aftory.
- Dependency-Track 5.x i jego nowe API nie były sprawdzane.
