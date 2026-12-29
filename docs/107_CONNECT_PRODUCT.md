<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 107. Podłączenie produktu jednym poleceniem (PSCP-165)

[← Poczta](106_MAIL.md) · [Kontrakt CI/CD](38_CICD_CONTRACT.md) · [Pomiar operatora](39_OPERATOR_MEASUREMENT.md) · [SDK dla .NET](41_COLLECTOR_SDK.md) · [SDK dla Node.js](87_COLLECTOR_SDK_NODE.md) · [Decyzje, ADR-042](09_DECISIONS_RISKS.md)

Decyzja właściciela z 2026-12-28: zacząć od polecenia, które samo podłącza produkt firmy. Bez niego trzeba przeczytać trzy instrukcje, założyć dwa źródła i ręcznie zmienić projekt, zanim Aftory pokaże pierwszy wynik.

## 1. Przebieg

1. Na stronie produktu **Podłącz ten produkt** (tylko administrator, bo powstają źródła i tokeny).
2. Pobranie programu `aftory-connect` dla Windows albo Linuksa.
3. **Przygotuj kod.** Ekran zakłada na próbę własną instalację testową, jeden serwer `my-computer` i dwa źródła, a potem pokazuje jeden raz kod podłączenia.
4. Uruchomienie programu w katalogu projektu i wklejenie kodu.
5. Program rozpoznaje aplikację, pokazuje zmiany i pyta. Po zgodzie zmienia pliki, buduje, rejestruje wydanie i SBOM, pyta drugi raz, uruchamia aplikację na tym komputerze, czeka na pomiar i ją zatrzymuje.
6. Ekran pokazuje na bieżąco: wersja zarejestrowana, lista bibliotek odczytana, działająca aplikacja zmierzona.
7. **Zakończ próbę** wycofuje instalację testową i odwołuje oba źródła. Wydanie i pomiary zostają.

`--preview` pokazuje same zmiany, bez kodu i bez wysyłania. `--project <plik>` wybiera aplikację, gdy jest ich kilka. `--yes` pomija pytania. Kody wyjścia: 0 gotowe, 1 odmowa Aftory, 2 błąd użycia, 3 niepodłączone albo niezmierzone, 4 odpowiedź „nie”.

## 2. Co jest obsługiwane

| Projekt | Co robi program |
|---|---|
| .NET 10 lub nowszy, z `var builder = WebApplication.CreateBuilder(...)` albo `Host.CreateApplicationBuilder(...)` | Dodaje Collector SDK: pakiet w `.csproj` i jedną linię w kodzie |
| .NET starszy albo bez takiej zmiennej | Nie zmienia projektu. Mierzy raz z zewnątrz, metodą `aftory-measure` |
| Node.js z npm i skryptem `start` lub `start:prod` w postaci `node <plik>`, JavaScript i TypeScript | Dodaje Collector SDK: zależność i kilka linii na początku pliku startowego |
| .NET Framework | Pomija i wskazuje przycisk „Zmierz wersję” ([docs/39](39_OPERATOR_MEASUREMENT.md)) |
| `PublishSingleFile`, `PublishAot` | Odmawia, bo Aftory nie rozpozna wtedy zestawów z osobna |
| pnpm, yarn, bun | Odmawia i mówi dlaczego |
| Java, Python, PHP, Go, Rust, C i C++ | Nazywa język i odsyła do instrukcji jego SDK |

Program nie ma wersji dla macOS.

## 3. Zmiany w projekcie

- Każda zmiana jest pokazana przed zgodą. Zapis zachowuje znacznik kolejności bajtów i końce linii pliku.
- Pakiety SDK są w samym programie i trafiają do katalogu `aftory/` w projekcie, bo Aftory niczego nie publikuje w NuGet ani npm. Ten katalog trzeba zapisać w repozytorium razem ze zmianami.
- Kolektor jest wyłączony, dopóki zmienna środowiskowa go nie włączy, więc sama zmiana kodu niczego nie wysyła.
- Gdy budowanie się nie uda, wszystkie pliki wracają co do bajta.
- Buduje poza projektem, w katalogu tymczasowym, który potem usuwa. Dla .NET to `dotnet publish`, dla Node.js kopia projektu, `npm ci` i `npm run build`.
- Dockerfile, który kopiuje sam plik projektu i pobiera pakiety przed resztą kodu, potrzebuje też katalogu `aftory/`, inaczej obraz się nie zbuduje. Program go nie zmienia, tylko pokazuje brakującą linię i miejsce.
- Katalog, którego konto osoby nie może czytać (na przykład dane bazy zapisane obok kodu przez kontener), jest przy szukaniu aplikacji pomijany.
- Drugie uruchomienie niczego nie dopisuje.
- Program uruchamia tylko `dotnet`, `node` i `npm` z tego komputera oraz zbudowaną aplikację. Nic z odpowiedzi Aftory ani z kodu podłączenia nie wybiera, co zostanie uruchomione (T-SEC-08, ADR-042).

## 4. Co trafia do Aftory

Lista plików wydania ze skrótami, lista bibliotek (CycloneDX 1.6) i zdarzenie runtime. Kod źródłowy nie jest wysyłany.

- **Identyfikator wydania** to wersja projektu i osiem znaków skrótu z listy plików, na przykład `2.3.0-79338896`. Te same pliki dają ten sam identyfikator.
- **SBOM** dla .NET powstaje z pliku `*.deps.json`, który zapisał kompilator. Dla Node.js z `npm sbom`; npm podaje wersję 1.5, program zapisuje ją jako 1.6, a Aftory sprawdza wynik ze schematem. Brak SBOM nie przerywa podłączania, ale program mówi, że podatności bibliotek są nieznane.
- **Pomiar** ocenia wyłącznie serwer, tymi samymi regułami co każdy inny. Program tylko czyta wynik przez `GET /integration/observations/latest`, który pokazuje źródłu jego własne najnowsze zdarzenie.

Metody `collector-sdk-node-v1` nie ma w domyślnej polityce dowodów, więc pierwszy pomiar aplikacji Node.js czeka. Ekran ma przycisk **Zezwól i sprawdź ponownie**, który dopisuje metodę do polityki i mówi, że zgoda dotyczy całej organizacji. Nic nie dzieje się bez naciśnięcia.

## 5. Kod podłączenia

`aftory-setup-1.` i dane w base64url: adres, produkt, instalacja, serwer, dwa tokeny, język.

- **Dwa źródła, nie jedno.** Pierwsze ma tylko rodzaj `pipeline`, drugie tylko `runtime`, oba z zakresem tej jednej instalacji. Kto zdobędzie token budowania, nie potwierdzi nim, że coś działa.
- Działa 7 dni. Nowy kod odwołuje tokeny poprzedniego, więc ważny jest zawsze jeden.
- Wkleja się go w ukryte pole albo podaje w `AFTORY_SETUP_CODE`. Nie ma opcji wiersza poleceń, a program nie zapisuje kodu na dysku.
- Tylko https; http wyłącznie do własnego komputera. Ekran otwarty bez https nie przygotuje kodu i mówi dlaczego.
- Wszystko powstaje zwykłymi ścieżkami API z sesją administratora. Przerwane przygotowanie można powtórzyć: istniejące części są używane ponownie.

## 6. Pobieranie

Pliki są w obrazie API, obok `aftory-measure` (`infra/docker/dotnet.Dockerfile`, etap `tools`): `aftory-connect.exe` (win-x64) i `aftory-connect` (linux-x64), po około 40 MB, z własnym .NET. Do budowania projektu potrzebny jest jego zwykły SDK .NET albo Node.js z npm. `GET /api/v1/connect-tools` podaje listę z SHA-256. Z kodu: `dotnet publish src/Connect -c Release -r win-x64`.

Plik nie ma podpisu Authenticode, tak samo jak `aftory-measure`.

## 7. Sprawdzenie

T-CON-01: `tests/IntegrationTests/ConnectTests.cs` (prawdziwe Aftory, PostgreSQL, `dotnet` i `npm`; potrzebują sieci), `tests/UnitTests/ConnectTests.cs`, `ConnectProduct.test.tsx`. Osobno, 2026-12-28, w przeglądarce na Linuksie: pobranie zbudowanego pliku, kod, prawdziwy terminal, projekt ASP.NET Core i projekt TypeScript, zgoda na metodę, zakończenie próby i nowy kod. Oba projekty były małymi przykładami.

**Windows, 2026-12-29 (PSCP-170).** Plik `.exe` pobrany z lokalnego Aftory, Windows 11, katalog ze spacjami i polskimi znakami, dwa małe wymyślone projekty:

- ASP.NET Core obok drugiej aplikacji i biblioteki: podłączony i zmierzony; drugie uruchomienie niczego nie dopisało.
- TypeScript: plik z obrazu Docker zawsze kończył się błędem i przywracał projekt, bo `.dockerignore` pomijał `src/CollectorNode/bin`. Po poprawce projekt jest podłączony, a pomiar czeka na zgodę administratora (§4). Brak tego pliku przerywa teraz budowanie programu.
- Prawdziwa konsola Windows: kod wpisany klawisz po klawiszu jest przyjęty w całości i niewidoczny, polskie znaki są poprawne, „nie” kończy się kodem 4.

- Aplikacja z własnym .NET, zmierzona raz z zewnątrz: rozpoznana. Wersja .NET była na Windows podawana jako `10.0.926.27113` zamiast `10.0.9`; poprawione. W katalogu tymczasowym zostaje jeden plik `mscordaccore.dll`, bo program trzyma go otwartym do końca pracy.

**Prawdziwy projekt, 2026-12-29 (PSCP-170).** Kopia aplikacji właściciela: ASP.NET Core na .NET 10 z PostgreSQL, około 250 plików C#, pusta baza testowa. Podłączenie, wydanie, SBOM i pomiar przeszły w około pół minuty. Bez ustawionej bazy program pokazał błąd aplikacji. Obraz Docker przestał się budować z powodu opisanego w §3; z podpowiedzianą linią buduje się.

**Nie sprawdzono:** projektu z wieloma aplikacjami i rozwiązaniem wieloprojektowym w skali firmy ani ostrzeżenia, które Windows może pokazać przy pobranym z przeglądarki pliku bez podpisu.
