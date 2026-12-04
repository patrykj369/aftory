# Oczekiwane wyniki laboratorium (zapisane przed uruchomieniem)

Zgodnie z docs/08 §2 wersje i oczekiwane wyniki zapisujemy przed testami. Ten plik powstał 2026-12-01 przed pierwszym `lab.sh observe` i nie jest poprawiany pod wynik. Rzeczywiste wyniki: `fixtures/recognition.md`, `fixtures/swap/*.md`, opis rozbieżności w [README](README.md#wyniki).

## Buildy

| Build | Etykieta | Newtonsoft.Json | Wariant | Oczekiwane SCA |
|---|---|---|---|---|
| lab-app-b101 | 1.4.0 | 12.0.3 | baseline | GHSA-5crp-9r3c-p9vr (High) |
| lab-app-b102 | 1.4.1 | 13.0.4 | baseline | brak znanych podatności |
| lab-app-b103 | 1.4.1 | 12.0.3 | hotfix (inny kod LabApp.dll) | GHSA-5crp-9r3c-p9vr (High) |

T-REG-01: b102 i b103 mają tę samą etykietę 1.4.1, ale różne MVID `LabApp.dll` i `Newtonsoft.Json.dll`. Muszą być dwoma odrębnymi wydaniami, a b103 jest podatny mimo „poprawionej” etykiety.

## Instalacje i oczekiwane rozpoznanie

| Instalacja | Węzeł | Uruchomiony build | Źródło runtime | Oczekiwane rozpoznanie |
|---|---|---|---|---|
| lab-cust-a-prod | a1 | b102 | manifest procesu | lab-app-b102 |
| lab-cust-b-prod | b1 | b102 | manifest procesu | lab-app-b102 |
| lab-cust-b-prod | b2 | b101 | manifest procesu | lab-app-b101 (instalacja częściowo zaktualizowana) |
| lab-cust-c-test | c1 | b103 | manifest procesu | lab-app-b103, nie b102 mimo etykiety 1.4.1 |
| lab-cust-d-prod | d1 | b101 | brak (nieuzgodnione źródło) | brak zdarzenia; stan pozostaje unknown, nigdy „not affected” |

## Podmiana pliku bez restartu (a1)

1. `LabApp.dll` z b101 nadpisuje plik na dysku a1, proces działa dalej. Oczekiwane: rozpoznane nadal b102 (MVID z pamięci procesu), z flagą `diskChangedSinceStartup` dla `LabApp.dll` i adnotacją „needs review”.
2. Po restarcie a1 ładuje `LabApp.dll` z b101 i `Newtonsoft.Json.dll` z b102. Oczekiwane: żadne zarejestrowane wydanie nie pasuje, wynik unknown. Hash pliku na dysku ani etykieta nie mogą tego rozstrzygnąć.

## Pomiar operatora bez agenta (PSCP-042, zapisane przed pierwszym uruchomieniem kroku `measure`)

Proces `LabApp.dll` z b102 uruchomiony wprost na maszynie (bez kontenera), mierzony jednorazowo przez `aftory-measure` (FR-073). Kolejność jak w podmianie powyżej.

1. Proces działa, po pierwszym żądaniu. Oczekiwane: lab-app-b102, wszystkie zestawy aplikacji z MVID z pamięci, bez współdzielonego frameworku .NET i ASP.NET Core.
2. `LabApp.dll` z b101 podstawiony na dysku (stary plik przemianowany, nie nadpisany), bez restartu. Oczekiwane: nadal lab-app-b102 z flagą `diskChangedSinceStartup` dla `LabApp.dll`; ten sam PID i ten sam czas startu procesu przed pomiarem i po nim, proces odpowiada na żądania.
3. Po restarcie. Oczekiwane: unknown (mieszanka plików), jak w punkcie 2 podmiany.

## Collector SDK w procesie (PSCP-045)

Ten sam b102 uruchomiony wprost na maszynie, z prawdziwym Collector SDK w procesie (hook startowy .NET, tylko w labie; aplikacja bez zmian). SDK obserwuje przy starcie i co 10 s, a każde wysłane zdarzenie trafia do pliku. Oczekiwania takie jak w pomiarze operatora, bo to ta sama metoda odczytu, tylko od środka procesu. Zapisane razem z pierwszym przebiegiem 2026-12-04 i z nim zgodne.

1. Obserwacja startowa. Oczekiwane: lab-app-b102; `Newtonsoft.Json.dll` jeszcze niezaładowany, więc z dysku z `loaded: false`.
2. `LabApp.dll` z b101 podstawiony bez restartu, następny heartbeat. Oczekiwane: nadal lab-app-b102 z flagą `diskChangedSinceStartup` dla `LabApp.dll` (do przeglądu).
3. Po restarcie. Oczekiwane: unknown (mieszanka plików).

## Czego ten lab nie dowodzi

- Kontenery Linux, nie Windows/IIS. Pomiar procesu .NET (FR-073) jest w kroku `measure`, Collector SDK w kroku `collector`; na Windows uruchamia je `lab.ps1 measure` i `lab.ps1 collector`. IIS nie był uruchamiany.
- W krokach `observe` i `swap` manifest wystawia sama aplikacja (prototyp metody Collector SDK; prawdziwe SDK jest w kroku `collector`). Uwierzytelnienie źródła, zakres i polityka zaufania to PSCP-020/021; tu nie ma uwierzytelnienia, port jest dostępny tylko z 127.0.0.1.
- SCA pochodzi z `dotnet list package --vulnerable` (baza GitHub Advisory przez NuGet). Dependency-Track jest w PSCP-040.
