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

## Czego ten lab nie dowodzi

- Kontenery Linux, nie Windows/IIS. Pomiar procesu .NET na Windows i IIS (FR-073) sprawdza PSCP-042.
- Manifest wystawia sama aplikacja (prototyp metody Collector SDK). Uwierzytelnienie źródła, zakres i polityka zaufania to PSCP-020/021; tu nie ma uwierzytelnienia, port jest dostępny tylko z 127.0.0.1.
- SCA pochodzi z `dotnet list package --vulnerable` (baza GitHub Advisory przez NuGet). Dependency-Track jest w PSCP-040.
