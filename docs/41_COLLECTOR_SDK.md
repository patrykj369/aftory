# 41. Aftory Collector SDK dla .NET (PSCP-045)

[← Status integracji](40_INTEGRATION_STATUS.md) · [Cykl życia wydań →](42_RELEASE_LIFECYCLE.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md) · [Pomiar operatora](39_OPERATOR_MEASUREMENT.md) · [Źródła dowodów](25_EVIDENCE_SOURCES.md) · [Laboratorium](../lab/README.md) · [SDK dla JVM](58_COLLECTOR_SDK_JVM.md) · [Wspólna specyfikacja](85_COLLECTOR_SPEC.md)

Status: zaimplementowane w PSCP-045, do akceptacji w PR. Spełnia:

- **FR-076:** opcjonalna biblioteka .NET (`Aftory.Collector`) z jawnym opt-in, stabilną tożsamością instalacji i węzła oraz manifestem zestawów rzeczywiście załadowanych w procesie. Bez zdalnych poleceń, danych biznesowych, listy innych procesów i sekretów.
- **FR-077:** obserwacja przy starcie i konfigurowalny heartbeat, wysyłka HTTPS (push) poświadczeniem źródła ograniczonym zakresem do węzłów. Zły token, obcy węzeł i powtórka są odrzucane albo nie liczą się drugi raz. Deklarowane wydanie to tylko twierdzenie.
- **FR-078:** raportowanie nieblokujące, kolejka z limitem, ponowienia z ograniczonym backoffem, limity czasu, bezpieczne logi i opt-out. Utrata danych widać po świeżości dowodów.
- **FR-079:** wersjonowany kontrakt (ingest-event v1, metoda `collector-sdk-in-process-v1`) i pakiet z instrukcją. Zmiana buildu z restartem jest widoczna, podmiana pliku bez restartu nie daje fałszywego „zaktualizowane”, niepełna obserwacja zostaje unverified/unknown.
- **T-SDK-01/02/03:** testy na prawdziwym Aftory i krok `collector` w labie (szczegóły niżej).

## Integracja

W projekcie firmy robi to `aftory-connect` ([docs/107](107_CONNECT_PRODUCT.md)); poniżej to samo ręcznie.

```bash
dotnet add package Aftory.Collector
```

```csharp
// Program.cs, ASP.NET Core (także pod IIS) albo worker
builder.Services.AddAftoryCollector(builder.Configuration.GetSection("Aftory:Collector"));
```

```json
"Aftory": {
  "Collector": {
    "Enabled": true,
    "Endpoint": "https://aftory.klient.example",
    "InstallationExternalId": "hospital-north-prod",
    "NodeExternalId": "web-01",
    "HeartbeatInterval": "00:15:00"
  }
}
```

Poświadczenie źródła (rodzaj `runtime`, zakres na węzły instalacji) trafia do zmiennej `AFTORY_COLLECTOR_TOKEN`, nie do pliku konfiguracji. `AFTORY_COLLECTOR_DISABLED=true` wyłącza SDK na danej maszynie niezależnie od konfiguracji aplikacji. Usunięcie: usunąć linię z `Program.cs` i pakiet; po stronie Aftory odwołać poświadczenie albo źródło.

Ustawienia opcjonalne: `ClaimedReleaseExternalId`, `ApplicationDirectory` (domyślnie katalog aplikacji), `MaxQueuedEvents` (10), `RequestTimeout` (10 s), `MaxRetryDelay` (5 min). Heartbeat od 10 s do 24 h. Ekran źródła typu kolektor z rodzajem `runtime` pokazuje ten sam fragment.

## Jak działa

1. **Obserwacja.** SDK czyta zestawy załadowane w swoim procesie (wszystkie konteksty ładowania) z MVID modułu, który runtime faktycznie załadował, czyli z pamięci. Plik na dysku jest tylko porównywany, tak jak w pomiarze operatora: inny MVID na dysku daje `diskChangedSinceStartup: true` i brak skrótu. Zestawy aplikacji jeszcze niezaładowane idą z dysku z `loaded: false`. Współdzielony framework .NET jest pomijany. To ten sam kod co w `aftory-measure` (biblioteka `Aftory.Observation`).
2. **Zdarzenie.** Zwykłe zdarzenie runtime (docs/06 §4): `eventId` = `sdk-{węzeł}-{start procesu}-{czas obserwacji}`, `processStartedAt` z systemu, metoda `collector-sdk-in-process-v1`. Heartbeat to nowa obserwacja, nie powtórka.
3. **Wysyłka.** `POST /api/v1/ingest/events` z `Authorization: Bearer`. Dalej jak każde zdarzenie: zakres, polityka, kwarantanna, rozpoznanie wydania, silnik węzła. Backend nie ma osobnej ścieżki dla SDK.
4. **Gdy coś nie działa.**

| Sytuacja | Zachowanie |
|---|---|
| Brak sieci, przekroczony czas, 5xx | Zdarzenie zostaje w kolejce; ponowienie po 2 s, 4 s, 8 s ... do 5 min, z losowym rozrzutem ±20% |
| 429 | Czeka tyle, ile mówi `Retry-After` (najwyżej `MaxRetryDelay`) |
| 401 (token nieznany, wygasły, odwołany), 403 (źródło nieaktywne, rodzaj niedozwolony, węzeł poza zakresem) | Zdarzenie porzucone, bez ponowień; następny heartbeat próbuje raz. Błąd w logu jako ostrzeżenie |
| 400, 409, 413, 415 | Zdarzenie porzucone; Aftory nigdy go nie przyjmie |
| Kolejka pełna | Najstarsza obserwacja wypada (licznik `Dropped`); luka widać po świeżości dowodu |
| Obserwacja większa niż limit | Nie jest wysyłana (`too_large`) |
| Proces nieczytelny, brak zestawów aplikacji | Brak zdarzenia (`not_observed`); Aftory zostaje przy tym, co wiedziało |
| Odpowiedź z `validation: quarantined` | Ostrzeżenie w logu z powodami, np. `node_unknown`: trzeba zmapować nazwę węzła (docs/25) i sprawdzić zdarzenia ponownie (docs/40) |

Stan SDK (`AftoryCollector.Status`: ostatnia obserwacja, ostatnie dostarczenie, ostatni błąd, kolejka, porzucone) aplikacja może pokazać na własnej stronie zdrowia. Token nigdy nie trafia do logu, zdarzenia ani statusu.

## Decyzje

- **Opt-in w kodzie i w konfiguracji, opt-out u operatora.** Sam pakiet nic nie wysyła (`Enabled` domyślnie `false`). Zmienna `AFTORY_COLLECTOR_DISABLED` wygrywa z konfiguracją, bo zgodę daje klient producenta, a nie tylko producent.
- **Błędna konfiguracja wyłącza, nie przerywa.** Brak tokenu, adres nie-https (http tylko dla localhost), dane logowania w adresie, brak instalacji albo heartbeat poza zakresem: SDK zostaje wyłączone z powodem w statusie i w logu, aplikacja startuje normalnie.
- **Tylko wychodząco.** SDK nie otwiera portu i nie ma kodu serwera (test na referencjach zestawu). Odpowiedź Aftory jest tylko potwierdzeniem; jej treść służy wyłącznie do ostrzeżenia o kwarantannie. Własny `HttpClient` bez przekierowań (token nie może pójść za przekierowaniem) i bez ciasteczek.
- **Nieblokujące.** Wszystko działa w `BackgroundService` po `Task.Yield()`: start i zatrzymanie aplikacji nie czekają na Aftory (test z serwerem, który nigdy nie odpowiada). Każdy wyjątek jest łapany, bo w .NET wyjątek z usługi w tle domyślnie zatrzymuje hosta.
- **Tożsamość węzła.** Domyślnie nazwa maszyny małymi literami: stała przy restartach i aktualizacjach aplikacji. Gdy różni się od rejestru, zdarzenia trafiają do kwarantanny (`node_unknown`) zamiast zgadywania; administrator mapuje nazwę w tożsamościach węzłów źródła.
- **Ta sama ocena co dla innych źródeł.** Metoda `collector-sdk-in-process-v1` jest w domyślnej polityce dowodów (rewizja 0). Tenant z własną polityką musi ją dopisać, inaczej zdarzenia idą do kwarantanny (`method_not_in_policy`). Deklarowane wydanie nie decyduje (FR-042).
- **Dwa pakiety.** `Aftory.Collector` zależy od `Aftory.Observation` (wspólny odczyt, bez sieci) i `Microsoft.Extensions.Hosting.Abstractions` (MIT). Bez bindera konfiguracji, żeby pakiet był mały.

## Testy

- **T-SDK-01** (`IntegrationTests/CollectorTests`): aplikacja to zestaw załadowany do procesu testu z własnego katalogu, więc SDK czyta prawdziwy moduł z pamięci. Start → `verified_observation` b1; heartbeat → nowa obserwacja; b2 podstawiony bez restartu → `review_required` z `file_changed_under_process`; restart na b2 → `verified_observation` b2.
- **T-SDK-02** (ten sam plik): powtórka tego samego zdarzenia → 200 i jedna obserwacja; węzeł poza zakresem → 403, porzucone; zbyt duże → niewysłane; brak sieci → kolejka i zaplanowane ponowienie; odwołane poświadczenie → 401, porzucone, stan węzła bez zmian. Token nie występuje w treści zdarzenia.
- **Jednostkowe** (`UnitTests/CollectorTests`): opt-in i opt-out, walidacja ustawień, token ze zmiennej, poprawne zdarzenie ingest v1, nagłówki, ponowienia i ich czasy, `Retry-After`, odrzucenia bez ponowień, kolejka z limitem, start i stop hosta przy wiszącym serwerze, odczyt w tym samym procesie z podmianą pliku, brak kodu serwera.
- **Zestaw zgodności** (PSCP-105, [docs/85](85_COLLECTOR_SPEC.md) §4): 33 wspólne scenariusze na aplikacji `tests/CollectorConformance`.
- **T-SDK-03 (lab):** `lab/lab.sh collector` i `lab\lab.ps1 collector` uruchamiają prawdziwy LabApp b102 z SDK w procesie (hook startowy, tylko w labie), z heartbeat co 10 s. Przebieg 2026-12-04 (Linux, bash i pwsh): b102; po podmianie bez restartu b102 do przeglądu; po restarcie unknown. Zgodne z EXPECTED.md.

## Narzut (pomiary 2026-12-04, Linux, .NET 10.0.15, pojedyncze przebiegi)

| Co | Wynik |
|---|---|
| Rozmiar | `Aftory.Collector.dll` 47 KiB + `Aftory.Observation.dll` 30 KiB (Debug) |
| Obserwacja i wysyłka, aplikacja z 11 bibliotekami | pierwsza 58 ms (JIT), potem mediana 0,9 ms, p95 1,2 ms; zdarzenie 2,7 KB; pierwsza obserwacja alokuje ok. 0,7 MiB |
| LabApp b102, pamięć po 12 s | 76 MiB bez SDK, 84 MiB z SDK (ok. +7,5 MiB: klient HTTP, TLS, SDK) |
| LabApp b102, gotowość do żądań | 388 ms bez SDK, 274 ms z SDK: bez mierzalnego opóźnienia startu (rozrzut większy niż różnica) |
| Integracja | 1 pakiet, 1 linia w `Program.cs`, 1 sekcja konfiguracji, 1 zmienna środowiskowa |

## Ograniczenia

- **Nie uruchomiono na Windows ani na IIS.** ASP.NET Core pod IIS używa tej samej usługi w tle; `lab.ps1 collector` do przebiegu na Windows.
- Tylko .NET 10 (pakiet `net10.0`). .NET Framework na IIS i .NET 8 nie są obsługiwane w MVP.
- Odczyt czasu startu procesu używa `System.Diagnostics.Process` (tylko odczyt własnego procesu); SDK nie uruchamia procesów.
- Każdy heartbeat zapisuje nową obserwację (domyślnie 96 na węzeł na dobę). Po 90 dniach powtórzone heartbeaty są kompaktowane, zmiany zostają (docs/48 §4).
- Pakiet nie jest jeszcze publikowany na NuGet. Prawo do osadzania SDK w aplikacjach klientów: [Community](../legal/AFTORY_COMMUNITY.md) §4 albo umowa komercyjna.
- Rotacja poświadczenia wymaga zmiany zmiennej i restartu aplikacji; SDK nie pobiera tokenów samo.
