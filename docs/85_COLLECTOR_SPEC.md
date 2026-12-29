<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 85. Specyfikacja kolektora i zestaw zgodności (PSCP-105)

[← Widok dla klienta](84_CUSTOMER_VIEW.md) · [SDK dla .NET](41_COLLECTOR_SDK.md) · [SDK dla JVM](58_COLLECTOR_SDK_JVM.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Kolejne języki](15_POST_RELEASE_INTELLIGENCE.md#22-kolejne-języki-sdk-2026-12-23) · [Kontrakty](../contracts/README.md) · [SDK dla Pythona →](86_COLLECTOR_SDK_PYTHON.md) · [SDK dla Node.js →](87_COLLECTOR_SDK_NODE.md) · [SDK dla C i C++ →](88_COLLECTOR_SDK_NATIVE.md) · [SDK dla PHP →](89_COLLECTOR_SDK_PHP.md) · [SDK dla Go i Rust →](90_COLLECTOR_SDK_GO_RUST.md)

Status: zaimplementowane w PSCP-105, PR #89 (merge 138f01c, 2026-12-23), ADR-033. Python dodany w PSCP-106, Node.js w PSCP-107, C i C++ w PSCP-108 (Windows: PSCP-111), PHP w PSCP-109, Go i Rust w PSCP-110.

- **AC PSCP-105:** jeden opis zachowania (§2, §3), jeden zestaw scenariuszy dla każdego SDK (§4), .NET i JVM przechodzą go bez zmiany zachowania (§5), rozstrzygnięty zapis wydania z tysięcy plików źródłowych (§3.4).

## 1. Po co

Każdy SDK to osobny kod w innym języku. Bez wspólnego opisu każdy zachowywałby się trochę inaczej, a operator musiałby znać te różnice. Ten dokument mówi, co robi **każdy** kolektor Aftory, a zestaw zgodności sprawdza to na prawdziwym procesie. SDK, który go nie przechodzi, nie jest gotowy do wydania.

Zestaw nie wystarcza, żeby nazwać technologię wspieraną. ADR-026 nadal wymaga labu z trzema buildami i przebiegu w danym środowisku.

## 2. Zgoda i ustawienia

Nazwy ustawień są takie same w każdym języku; zapis (plik, sekcja, konstruktor) jest naturalny dla technologii.

| Ustawienie | Domyślnie | Reguła |
|---|---|---|
| `enabled` | wyłączone | Sam pakiet nic nie wysyła. Bez zgody powód `not_enabled` |
| `AFTORY_COLLECTOR_DISABLED` | brak | `1`, `true` albo `yes` (wielkość liter i spacje bez znaczenia) wyłącza na tej maszynie i wygrywa z każdym innym ustawieniem: `opted_out` |
| `endpoint` | brak | https; http tylko do tej samej maszyny. Bez loginu i hasła w adresie. Może mieć ścieżkę. Inaczej `endpoint_invalid` |
| `AFTORY_COLLECTOR_TOKEN` | brak | Poświadczenie źródła ze zmiennej środowiskowej. Brak: `token_missing` |
| `installationExternalId` | brak | Wymagane, format identyfikatora z kontraktu: `identity_invalid` |
| `nodeExternalId` | nazwa maszyny małymi literami | Jak wyżej |
| `claimedReleaseExternalId` | brak | Tylko twierdzenie; nigdy nie decyduje |
| `heartbeatInterval` | 15 min | Od 10 s do 24 h: `heartbeat_invalid` |
| `maxQueuedEvents` | 10 | Co najmniej 1 |
| `requestTimeout` | 10 s | Jedno żądanie |
| `maxRetryDelay` | 5 min | Najdłuższa przerwa między próbami |

Błędne ustawienie wyłącza kolektor z powodem w statusie i w logu. Nigdy nie przerywa startu aplikacji.

**Status dla aplikacji:** `enabled`, `disabledReason`, `lastObservedAt`, `lastDeliveredAt`, `lastFailure`, `lastFailureAt`, `consecutiveFailures`, `queued`, `dropped`. Kody błędów: `unauthorized`, `forbidden`, `rejected`, `rate_limited`, `server_error`, `timeout`, `unreachable`, `not_observed`, `too_large`.

## 3. Zachowanie

### 3.1. Obserwacja

- Jedna przy starcie, potem co `heartbeatInterval`. Każda jest nowym zdarzeniem z własnym `eventId`; `processStartedAt` jest stałe przez całe życie procesu.
- Zdarzenie jest zgodne z [ingest-event v1](../contracts/schemas/ingest-event.v1.schema.json), rodzaj `runtime`, z własną nazwą metody (`collector-sdk-<technologia>-v1`). Nowa metoda nie trafia do domyślnej polityki dowodów, zanim technologia nie zostanie zwalidowana (jak w docs/58 §4).
- **Tylko własny proces.** Bez innych procesów, zmiennych środowiskowych, ustawień aplikacji, danych biznesowych i ścieżek katalogów.
- **Raportuje to, co proces wykonuje, a nie to, co teraz leży na dysku.** Po podmianie pliku bez restartu skrót nowego pliku nie może się pojawić: zostaje skrót sprzed podmiany albo pusty, a `diskChangedSinceStartup` jest `true`.
- Gdy nie wiadomo, czy plik zmienił się przed pierwszym odczytem, a po starcie procesu, skrót jest pusty.
- Kod aplikacji jeszcze niezaładowany idzie z `loaded: false`. Kod, którego proces używa, a którego SDK nie umie przypisać do żadnego artefaktu, musi być opisany w ograniczeniach SDK.
- Gdy z kilku procesów z tym samym kodem raportuje jeden, inny wysyła własne zdarzenie, jeśli załadował coś, o czym Aftory jeszcze nie słyszało. Bez tego Aftory uznałoby tę bibliotekę za niezaładowaną ([docs/108](108_LIBRARY_USE.md) §4). SDK, który tego nie robi, ma to w ograniczeniach.
- Gdy żadna część aplikacji nie jest rozpoznana jako załadowana, zdarzenia nie ma (`not_observed`).
- Nazwy artefaktów w zdarzeniu są różne, bez rozróżniania wielkości liter, bo Aftory dopasowuje po nazwie.

### 3.2. Wysyłka

| Sytuacja | Zachowanie |
|---|---|
| 200, 201, 202 | Dostarczone, także gdy treści odpowiedzi nie da się odczytać. `validation: quarantined` daje ostrzeżenie w logu z powodami |
| Brak sieci, przekroczony czas, 5xx | To samo zdarzenie, bajt w bajt, po 2 s, 4 s, 8 s i tak dalej do `maxRetryDelay`, z rozrzutem ±20% |
| 429 | Przerwa z `Retry-After`, najwyżej `maxRetryDelay` |
| 401, 403, 400, 409, 413, 415, przekierowanie | Zdarzenie porzucone bez ponowień; następny heartbeat próbuje raz |
| Kolejka pełna | Wypada najstarsze zdarzenie, `dropped` rośnie |
| Zdarzenie większe niż 1 MiB | Nie jest wysyłane: `too_large` |

`POST {endpoint}/api/v1/ingest/events`, token tylko w nagłówku `Authorization`, `User-Agent: aftory-collector[-<technologia>]/<wersja>`. Bez przekierowań, bo token nie może za nimi pójść, i bez ciasteczek.

### 3.3. Aplikacja jest najważniejsza

- Start i zatrzymanie aplikacji nie czekają na Aftory, także gdy serwer nie odpowiada.
- Żaden błąd kolektora nie dociera do aplikacji.
- SDK nie otwiera portu i niczego nie wykonuje na podstawie odpowiedzi.
- Token nie pojawia się w logu, statusie, zdarzeniu ani adresie.

### 3.4. Wydanie z tysięcy plików źródłowych (ADR-033)

W .NET i na JVM wydanie to kilkadziesiąt zestawów albo JAR-ów. W Pythonie, Node.js i PHP to pliki źródłowe. Osobny artefakt na plik się nie sprawdza:

- Manifest i zdarzenie mają limit 5000 artefaktów, zdarzenie dodatkowo 1 MiB.
- Aftory dopasowuje po nazwie pliku, a nazwy się powtarzają (`__init__.py`, `index.js`). Ścieżek kontrakt celowo nie przyjmuje.

Przykład zmierzony 2026-12-23 na zależnościach interfejsu Aftory (`src/Web/node_modules`):

| Zapis | Artefakty | Różne nazwy | Rozmiar listy w zdarzeniu |
|---|---|---|---|
| Plik po pliku | 5000 | 3716, więc nie do dopasowania | 837 KB |
| Drzewo na pakiet | 223 | 223 | 40 KB |

**Rozwiązanie: katalog jest jednym artefaktem, tak jak JAR.** Jeden dla kodu aplikacji i jeden dla każdej zależności. Kontrakt i reguły rozpoznania się nie zmieniają.

**Skrót drzewa, wersja 1.** SHA-256 z tekstu UTF-8:

```text
aftory-tree-v1
<sha256 treści pliku>  <ścieżka względem katalogu>
...
```

- Każda linia kończy się znakiem LF; między skrótem a ścieżką są dwie spacje.
- Kolejność według bajtów UTF-8 ścieżki, nie według reguł języka programowania.
- Ukośnik `/` na każdym systemie. Bez normalizacji Unicode.
- Ścieżka z `\`, znakiem sterującym, pustym członem, `.` albo `..`, powtórzona ścieżka i pusty zbiór oznaczają brak skrótu, a nie pominięcie pliku.
- Na Linuksie to samo da się policzyć narzędziami systemu: `{ printf 'aftory-tree-v1\n'; find . -type f -printf '%P\n' | LC_ALL=C sort | xargs -d '\n' sha256sum; } | sha256sum`.

**Nazwa artefaktu:** `tree:app` dla kodu aplikacji i `tree:<pakiet>@<wersja>` dla zależności, z `+` zamiast `/` (`tree:@scope+name@1.2.0`). Nazwa musi być jedna na treść. Ta sama zależność w kilku miejscach z tą samą treścią to jeden artefakt. Gdy treść się różni, skrót jest pusty, a wydanie nie zostanie rozpoznane.

**Które pliki** wybiera metoda danego języka i zapisuje w swoim dokumencie. Obowiązują cztery reguły:

1. Wybór zależy tylko od ścieżki, żeby manifest i SDK wybrały to samo.
2. Każdy plik, który środowisko może wykonać, należy do drzewa. Pominąć wolno tylko pamięć podręczną, którą środowisko samo zapisuje. Jeśli środowisko **wykonuje** tę pamięć (na przykład `.pyc`), dokument SDK musi pokazać, dlaczego podmiana tam nie ujdzie uwadze, albo wymienić to w ograniczeniach.
3. Dowiązanie do pliku liczy się jako treść pliku. Dowiązania do katalogu nie są śledzone; kod pod nim należy do drzewa swojej prawdziwej ścieżki.
4. Drzewo jest `loaded: true`, gdy proces załadował z niego choć jeden plik. `diskChangedSinceStartup` jest `true`, gdy zmienił się, zniknął albo doszedł dowolny wybrany plik.

Koszt tej decyzji: Aftory wie, **który pakiet** się różni, ale nie który plik. Załadowanie jednego pliku oznacza całe drzewo, dokładnie tak jak przy JAR-ze.

Manifest z drzewami liczy SDK danego języka w środowisku, które się dostarcza, a `aftory-emit` go wysyła. Tylko to środowisko wie, które pakiety do niego należą ([docs/86](86_COLLECTOR_SDK_PYTHON.md) §5, [docs/87](87_COLLECTOR_SDK_NODE.md) §5, [docs/89](89_COLLECTOR_SDK_PHP.md) §5). Wartości, które każda implementacja musi dać, są w [tree-digest.v1.json](../contracts/collector/tree-digest.v1.json), a wzorzec w [tree-digest.mjs](../contracts/collector/tree-digest.mjs).

## 4. Zestaw zgodności

```bash
node contracts/collector/run.mjs                  # wszystkie SDK
node contracts/collector/run.mjs jvm --only heartbeat
```

Zestaw uruchamia aplikację z prawdziwym SDK jako osobny proces i podstawia za Aftory serwer, który odpowiada według scenariusza. Patrzy tylko z zewnątrz: na żądania, log i status. Dlatego jest jeden dla wszystkich języków. Trwa ok. 25 s na SDK i jest krokiem `scripts/check.sh`.

33 scenariusze ([scenarios.mjs](../contracts/collector/scenarios.mjs)): 11 o zgodzie i ustawieniach, 6 o obserwacji, 15 o wysyłce i jeden o aplikacji przy wiszącym serwerze. W każdym dodatkowo: zdarzenie zgodne ze schematem, różne nazwy artefaktów, token tylko w nagłówku, brak zmiennej kontrolnej ze środowiska i poprawne zakończenie procesu.

**Nowy SDK** dodaje dwie rzeczy, a scenariuszy nie zmienia:

1. Małą aplikację z SDK dodanym tak, jak zrobi to producent. Pisze na standardowe wyjście po jednym obiekcie JSON w linii: `{"ready":true}` po starcie, `{"status":{…}}` na polecenie `status`. Na `stop` kończy się z kodem 0. Log idzie na standardowe wyjście błędów.
2. Wpis w [sdks.mjs](../contracts/collector/sdks.mjs): jak zbudować, zapisać ustawienia i uruchomić, jak podmienić załadowany plik i jak zrobić zbyt dużą aplikację.

Zestaw sam też jest sprawdzany: `contracts/test/collector.test.mjs` podaje mu poprawny kolektor próbny i 16 wersji z jednym błędem (na przykład token w logu albo ponawianie po 401). Każdy błąd musi zostać wykryty.

## 5. Obecne SDK

Przebieg 2026-12-23, Linux: **.NET 33 z 33, JVM 33 z 33, Python 33 z 33, Node.js 33 z 33, C i C++ 33 z 33, PHP 33 z 33 w CLI i 33 z 33 w PHP-FPM, Go 33 z 33, Rust 33 z 33.** Kod .NET i JVM się nie zmienił. Python, Node.js, C i C++, PHP, Go oraz Rust nie mają uzgodnionych różnic i zachowują się jak kolumna „Nowe SDK”. Uzgodnione różnice są zapisane w `sdks.mjs`; gdyby zniknęły, test też nie przejdzie.

| Różnica | .NET | JVM | Nowe SDK |
|---|---|---|---|
| Brak instalacji w ustawieniach | `identity_missing` | `identity_invalid` | `identity_invalid` |
| Powód wyłączenia w statusie bez zgody lub po opt-out | Tak | Nie: agent niczego wtedy nie uruchamia | Tak, jeśli jest obiekt statusu |

Różnice widoczne w kodzie, których zestaw nie sprawdza:

| Różnica | .NET | JVM | Nowe SDK |
|---|---|---|---|
| Znaki w identyfikatorach | Sprawdza tylko długość; zły identyfikator odrzuci Aftory (400) | Sprawdza format | Sprawdza format |
| Nieczytelna wartość, np. `heartbeatInterval` | Wartość domyślna | `setting_invalid` | `setting_invalid` |
| Dwa pliki o tej samej nazwie w jednym procesie | Oba w zdarzeniu | Oba w zdarzeniu | Jeden artefakt; przy różnej treści pusty skrót |
| Token w konfiguracji | Dozwolony, zalecana zmienna | Tylko zmienna | Tylko zmienna |

## 6. Pytania dla kolejnych SDK

- **Rozstrzygnięte w PSCP-106:** z kilku procesów z tym samym kodem wysyła jeden, a procesy z innym kodem wysyłają osobno ([docs/86](86_COLLECTOR_SDK_PYTHON.md) §4). `.pyc` jest porównywany ze źródłem (§3 tamże).
- **Rozstrzygnięte w PSCP-107:** tryb cluster działa według tej samej zasady. Bundle nie potrzebuje osobnego zapisu: to `tree:app` z jednym plikiem ([docs/87](87_COLLECTOR_SDK_NODE.md) §2).
- **Rozstrzygnięte w PSCP-108:** biblioteki współdzielone są plikami, więc zwykłymi artefaktami. O tym, co działa, mówi jądro (`/proc/self/maps`), a nie data pliku. Bibliotekę linkowaną statycznie widać tylko w SBOM ([docs/88](88_COLLECTOR_SDK_NATIVE.md) §2, §3).
- **Rozstrzygnięte w PSCP-109:** w PHP-FPM heartbeat wysyłają żądania, po oddaniu odpowiedzi; bez ruchu go nie ma. Dowodem jest data, z którą OPcache skompilował plik ([docs/89](89_COLLECTOR_SDK_PHP.md) §3, §4).
- **Rozstrzygnięte w PSCP-110:** program w Go i Rust to jeden plik i domyślnie jeden artefakt, czytany jak w PSCP-108 przez `/proc/self/exe`. Biblioteki w środku zna tylko SBOM ([docs/90](90_COLLECTOR_SDK_GO_RUST.md) §2).

## 7. Ograniczenia

- Na Windows uruchomiono zestaw tylko dla C i C++ (PSCP-111). Podmiana działającego pliku zaczyna się tam od zmiany jego nazwy, bo system nie pozwala go nadpisać. Pozostałe SDK sprawdzono na Linuksie; Go, Rust i PHP działają tylko tam i na innym systemie są pomijane.
- Drzewa sprawdzono na wartościach wzorcowych i przez prawdziwe API na wydaniu z 9000 plików, a wysyłają je SDK dla Pythona, Node.js i PHP.
- Zestaw nie sprawdza zużycia pamięci ani czasu. Każdy SDK mierzy je w swoim dokumencie.

## 8. Testy

- `contracts/collector/run.mjs` dla .NET (`tests/CollectorConformance`), JVM (`src/CollectorJava/src/test/java/aftory/conformance`), Pythona (`src/CollectorPython/conformance`), Node.js (`src/CollectorNode/conformance`), C i C++ (`src/CollectorNative/conformance`), PHP (`src/CollectorPhp/conformance`), Go (`src/CollectorGo/conformance`) oraz Rust (`src/CollectorRust/examples`).
- `contracts/test/collector.test.mjs`: kolektor próbny, 16 błędów, wartości skrótu drzewa i odrzucone listy.
- `IntegrationTests/RecognitionTests`: wydanie z 9000 plików. Lista plików jest odrzucona, drzewa są rozpoznane (`verified_observation`), inna treść jednej zależności daje `unverified`, a podmiana bez restartu `review_required` z nazwą drzewa.
