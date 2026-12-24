# 39. Pomiar runtime Windows/.NET bez stałego agenta (PSCP-042)

[← Kontrakt CI/CD](38_CICD_CONTRACT.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Laboratorium](../lab/README.md)

Status: zaimplementowane w PSCP-042, do akceptacji w PR. Spełnia:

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

## Dystrybucja

Jeden plik na serwer, bez instalowania .NET SDK:

```powershell
dotnet publish src/Measure -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out/aftory-measure
```

Pula aplikacji 32-bitowa wymaga wersji `-r win-x86`: narzędzie musi mieć tę samą architekturę co proces. Do procesu innego użytkownika (pula IIS) potrzebne jest konto z prawem do debugowania lub administratora, czyli zwykły dostęp operatora; narzędzie nie prosi o więcej i niczego nie zmienia w systemie. Na Ubuntu domyślne ustawienie jądra (`kernel.yama.ptrace_scope=1`) nie pozwala czytać innego procesu nawet temu samemu użytkownikowi, więc pomiar trzeba uruchomić przez `sudo`; bez tego kod wyjścia 3.

## Ekran

Szczegóły źródła z rodzajem `runtime` pokazują polecenia pomiaru i wysyłki, wskazówkę dla IIS i przypomnienie o polityce.

## Lab

`lab/lab.sh measure` (Windows: `lab\lab.ps1 measure`) uruchamia b102 bezpośrednio na maszynie, mierzy proces, podmienia `LabApp.dll` z b101 bez restartu, mierzy ponownie, restartuje i mierzy trzeci raz. Wynik w `lab/fixtures/measure/`. Przebieg 2026-12-04 na Linuksie (.NET 10.0.15): b102; b102 do przeglądu z `LabApp.dll`, ten sam proces i ten sam czas startu, proces odpowiada; po restarcie unknown. Zgodne z EXPECTED.md, a MVID są te same co w zdarzeniach z kontenerów (PSCP-002).

## Ograniczenia

- **Nie uruchomiono na Windows ani na IIS.** Środowisko chmurowe projektu to Linux. Ten sam kod czyta procesy przez ClrMD na obu systemach, a wersja `win-x64` buduje się jako jeden plik, ale realny przebieg na Windows wymaga uruchomienia `lab\lab.ps1 measure` na maszynie z Windows.
- .NET Framework na IIS (shadow copy, kilka domen aplikacji) obsłużony według dokumentacji ClrMD i ASP.NET, bez testu na prawdziwym IIS.
- Plik pomiaru wysyłany `aftory-emit` nie jest podpisany: pochodzenie potwierdza poświadczenie źródła przy wysyłce. Dla serwerów bez połączenia z Aftory `--sign-key` zapisuje podpisany raport offline (PSCP-062, [docs/60](60_SIGNED_OFFLINE_REPORTS.md)).
