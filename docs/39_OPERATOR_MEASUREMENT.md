# 39. Pomiar runtime Windows/.NET bez stałego agenta (PSCP-042, PSCP-164)

[← Kontrakt CI/CD](38_CICD_CONTRACT.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Laboratorium](../lab/README.md)

Status: pomiar zaimplementowany w PSCP-042; pobieranie narzędzia, ekran i sprawdzenie na Windowsie w PSCP-164, do akceptacji w PR. Spełnia:

- **FR-073:** referencyjna metoda pomiaru Windows/.NET bez stałego agenta. Uruchamia ją uprawniony operator, raz, na serwerze aplikacji. Brak dostępu do procesu nie daje zdarzenia, więc stan nie jest zgadywany.
- **Realny pomiar procesu:** MVID każdego zestawu jest czytany z pamięci działającego procesu, nie z pliku. Test na prawdziwym procesie .NET i krok `measure` w labie.
- **Hash:** SHA-256 pliku z dysku, ale tylko gdy plik jest tym, który proces załadował.
- **Brak restartu:** pomiar nie wstrzymuje, nie restartuje i nie zmienia procesu. Narzędzie sprawdza czas startu procesu przed odczytem i po nim, a testy sprawdzają ten sam PID, ten sam czas startu i odpowiedź procesu po pomiarze.
- **T-SEC-08:** narzędzie nie ma kodu sieciowego, niczego nie nasłuchuje i nie przyjmuje poleceń (test na referencjach zestawu).

## Przepływ

| Krok | Gdzie | Polecenie | Wynik |
|---|---|---|---|
| Pomiar | Serwer aplikacji, konto operatora z prawem do podglądu procesu | `aftory-measure --installation <id> --node <id> --pid <pid> --out measurement.json` | Plik ze zdarzeniem runtime (docs/06 §4), metoda `operator-process-memory-v1`. Nic nie jest wysyłane. |
| Wysyłka | Dowolna maszyna z dostępem do Aftory | `AFTORY_TOKEN=… aftory-emit event --file measurement.json` | `POST /ingest/events` poświadczeniem źródła z rodzajem `runtime`. Dalej jak każde zdarzenie: zakres, polityka, rozpoznanie wydania (PSCP-021–023). |

Przed pierwszą prawdziwą wysyłką `aftory-emit event --file measurement.json --dry-run` pokazuje, czy zdarzenie zostałoby przyjęte, i niczego nie zapisuje (PSCP-043, [docs/40](40_INTEGRATION_STATUS.md)).

Na IIS `appcmd list wp` podaje PID procesu każdej puli aplikacji. `--process <nazwa>` działa tylko wtedy, gdy proces o tej nazwie jest dokładnie jeden; przy kilku `w3wp` narzędzie odmawia zamiast zgadywać.

## Decyzje

- **Odczyt jak debugger, przez ClrMD** (Microsoft.Diagnostics.Runtime 3.1, MIT). Biblioteka czyta listę modułów przez bibliotekę debugowania (DAC) środowiska uruchomieniowego, którego używa proces. Dołączenie jest pasywne (`suspend: false`). Ładowany jest wyłącznie DAC z katalogu runtime procesu: bez serwera symboli i bez pobierania. Wersja 3.x, bo 4.x ciągnie Azure.Identity, czyli kod sieciowy na serwerze klienta.
- **MVID z pamięci, plik tylko do porównania.** Dla każdego załadowanego zestawu narzędzie czyta metadane z pamięci procesu. Inny MVID pliku na dysku oznacza podmianę po starcie: `diskChangedSinceStartup: true`, a `digest: null`, bo skrót pliku, z którym proces wystartował, nie jest już znany. Rozpoznanie daje wtedy „do przeglądu”, nigdy „zaktualizowane” (wniosek 4 z labu).
- **Skrót tylko pliku, który proces załadował.** Gdy MVID się zgadza, ale plik zapisano po starcie procesu (z zapasem 2 s), skrót też jest pomijany: bajty mogą się różnić od załadowanych. Plik nieczytelny daje `digest: null` bez twierdzenia o dysku; decyduje MVID.
- **Zakres: tylko zestawy aplikacji.** Pomijane są współdzielony framework .NET (cały katalog `shared`, także ASP.NET Core) oraz framework i GAC .NET Framework (wniosek 7). Katalog aplikacji to `ApplicationBase` domeny aplikacji (.NET Framework), a dla .NET katalog pierwszego modułu spoza frameworku, czyli samej aplikacji. `--app-dir` go zastępuje. Kopie w `Temporary ASP.NET Files` (shadow copy na IIS) należą do aplikacji.
- **Zestawy jeszcze niezaładowane** z katalogu aplikacji (i z `bin`) są raportowane z dysku z `loaded: false`, bo to te pliki proces załaduje. Bez tego aplikacja, która część zależności ładuje leniwie, nigdy nie pasowałaby do manifestu wydania. Nowe opcjonalne pole kontraktu zdarzeń, OpenAPI draft.24.
- **Moduły bez pliku** (emitowane albo ładowane z bajtów) są liczone i wypisywane w podsumowaniu, ale nie trafiają do zdarzenia, bo nie ma czego dopasować.
- **Identyfikator zdarzenia:** `measure-{node}-{start procesu}-{czas obserwacji}` (wniosek 5). Ponowny pomiar to nowe zdarzenie; ponowna wysyłka tego samego pliku to to samo zdarzenie (200).
- **Czas startu procesu** na Windows z systemu (dokładny). Na Linuksie z czasu startu jądra (`btime`) i tyknięć procesu, bo `Process.StartTime` liczy czas startu systemu na nowo przy każdym wywołaniu i dwa odczyty tego samego procesu różnią się o milisekundy. Wartość jest stała między pomiarami, ale może być do 1 s za wczesna, tak samo jak w `ps`.
- **Bez dostępu nie ma zdarzenia.** Brak procesu, brak uprawnień, brak runtime .NET, restart w trakcie odczytu albo brak zestawów aplikacji: kod wyjścia 3, plik nie powstaje. Kody: 0 zmierzone, 2 błąd użycia, 3 niezmierzone.
- **Wspólny odczyt (PSCP-045).** Zamiana pamięci procesu na zdarzenie jest w bibliotece `Aftory.Observation`, której używa też Collector SDK ([docs/41](41_COLLECTOR_SDK.md)); zmienia się tylko metoda i prefiks identyfikatora. Biblioteka nie ma kodu sieciowego.
- **Pomiar i wysyłka to dwa narzędzia.** `aftory-measure` nie ma kodu sieciowego, więc łatwiej je dopuścić na serwer klienta i da się go użyć na maszynie bez dostępu do sieci. Wysyłka to nowe polecenie `aftory-emit event` (te same zasady: token tylko z `AFTORY_TOKEN`, https, ponowienia).
- **Polityka dowodów:** domyślna rewizja 0 dopuszcza teraz obie metody runtime. Tenant, który zapisał własną politykę, musi dopisać `operator-process-memory-v1`; inaczej zdarzenie trafia do kwarantanny z powodem `method_not_in_policy`.

## Dystrybucja (PSCP-164)

Obraz API niesie gotowe pliki, zbudowane razem z wydaniem (`infra/docker/dotnet.Dockerfile`, etap `tools`):

| Plik | Kiedy |
|---|---|
| `aftory-measure.exe` (win-x64) | Zwykła aplikacja na Windowsie |
| `aftory-measure-x86.exe` (win-x86) | Aplikacja 32-bitowa, na przykład pula IIS z włączonymi aplikacjami 32-bitowymi |
| `aftory-measure` (linux-x64) | Linux |

- **Pobieranie:** `GET /api/v1/measurement-tools` podaje listę z rozmiarem i SHA-256, `GET /api/v1/measurement-tools/{platform}` plik. Wystarczy sesja: pliki są takie same dla wszystkich i nie zawierają adresu, tokenu ani identyfikatorów.
- **Jeden plik, około 38 MB,** z własnym .NET, więc na serwerze niczego się nie instaluje. Narzędzie musi mieć tę samą architekturę co proces. Gdy jest inna, odmawia i mówi, którego pliku użyć.
- **Z kodu:** `dotnet publish src/Measure -c Release -r win-x64` (albo `win-x86`, `linux-x64`). Aplikacja uruchomiona z kodu nie ma plików; ustawienie `MeasurementTools:Directory` wskazuje katalog z nimi.
- **Bez podpisu Authenticode.** Plik otwarty dwukrotnym kliknięciem po pobraniu z sieci może wywołać ostrzeżenie Windows. Uruchamia się go z PowerShella, a SHA-256 do porównania jest na ekranie. Certyfikat do podpisywania kosztuje i wymaga decyzji właściciela.

Do procesu innego użytkownika (pula IIS) potrzebne jest konto administratora albo z prawem do debugowania, czyli zwykły dostęp operatora; narzędzie niczego nie zmienia w systemie. Na Ubuntu domyślne ustawienie jądra (`kernel.yama.ptrace_scope=1`) nie pozwala czytać innego procesu nawet temu samemu użytkownikowi, więc pomiar trzeba uruchomić przez `sudo`; bez tego kod wyjścia 3.

## Ekran

**Zmierz wersję** przy serwerze na stronie instalacji prowadzi przez trzy kroki:

1. Wybór miejsca (Windows, Windows 32-bitowy, Linux) i pobranie pliku.
2. Polecenie z wpisaną instalacją i serwerem. Zostaje numer procesu, a obok stoi polecenie, które go pokaże.
3. Wysłanie `measurement.json` z przeglądarki, z tokenem źródła. Plik innego serwera ekran zatrzymuje przed wysłaniem.

Wysyłka to zwykłe `POST /ingest/events` z tokenem źródła, bez ciasteczka sesji, tak samo jak z `aftory-emit`. Reguły dowodów się nie zmieniają: o zaufaniu decydują źródło, jego zakres i polityka, a nie osoba przy ekranie. Token nie jest nigdzie zapisywany i znika z pola po wysłaniu.

Szczegóły źródła z rodzajem `runtime` nadal pokazują oba polecenia dla tych, którzy wolą wiersz poleceń.

## Lab

`lab/lab.sh measure` (Windows: `lab\lab.ps1 measure`) uruchamia b102 bezpośrednio na maszynie, mierzy proces, podmienia `LabApp.dll` z b101 bez restartu, mierzy ponownie, restartuje i mierzy trzeci raz. Wynik w `lab/fixtures/measure/`. Przebieg 2026-12-04 na Linuksie (.NET 10.0.15): b102; b102 do przeglądu z `LabApp.dll`, ten sam proces i ten sam czas startu, proces odpowiada; po restarcie unknown. Zgodne z EXPECTED.md, a MVID są te same co w zdarzeniach z kontenerów (PSCP-002).

## Windows

`lab/measure-windows.ps1` uruchamia na zwykłym Windowsie te same pliki, które pobiera klient, na prawdziwych procesach: .NET 10 z własnym i ze wspólnym runtime, 32- i 64-bitowe, .NET Framework oraz stronę ASP.NET. Nie wymaga administratora i niczego nie instaluje. Przebieg 2026-12-26 na Windows 11 Pro (10.0.26300, PowerShell 5.1, konto bez uprawnień administratora, bez IIS): 27 z 27 sprawdzeń, strona ASP.NET zmierzona z kopii w `Temporary ASP.NET Files`. Prawdziwego `w3wp` na IIS nikt jeszcze nie mierzył.

Pierwszy przebieg wykazał błędy, których nie było widać na Linuksie:

- .NET Framework podaje katalog aplikacji jako adres `file:///C:/…`. Narzędzie nie rozpoznawało go i odmawiało pomiaru bez `--app-dir`.
- Na IIS kopie plików strony leżą w katalogu samego frameworku (`Temporary ASP.NET Files`), więc były pomijane razem z nim (znalezione w kodzie, pilnuje tego test jednostkowy i część ASP.NET skryptu).
- Aplikacja opublikowana z własnym .NET ma runtime w swoim katalogu, więc pomijane było wszystko. Teraz jej pliki liczą się jak w manifeście, tak samo jak w Collector SDK.

## Ograniczenia

- **Nie sprawdzono na prawdziwym IIS.** Stronę ASP.NET mierzono w procesie, który uruchamia ją tak jak IIS (osobna domena aplikacji, kopie plików), ale nie w `w3wp`.
- Kilka aplikacji w jednej puli IIS trafia do jednego pomiaru; `--app-dir` ogranicza go do jednej, ale nie dotyczy to kopii w `Temporary ASP.NET Files`.
- Aplikacji .NET opublikowanej jako jeden plik nie da się zmierzyć z zewnątrz, bo nie ma plików zestawów do porównania. Narzędzie mówi to wprost.
- Plik pomiaru wysyłany `aftory-emit` nie jest podpisany: pochodzenie potwierdza poświadczenie źródła przy wysyłce. Dla serwerów bez połączenia z Aftory `--sign-key` zapisuje podpisany raport offline (PSCP-062, [docs/60](60_SIGNED_OFFLINE_REPORTS.md)).
