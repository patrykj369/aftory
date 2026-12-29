<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 108. Czy podatna biblioteka działa u klienta (PSCP-166)

[← Podłączenie produktu](107_CONNECT_PRODUCT.md) · [Widok wpływu](30_IMPACT_VIEW.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Specyfikacja kolektora](85_COLLECTOR_SPEC.md) · [Decyzje, ADR-043](09_DECISIONS_RISKS.md)

Prośba właściciela z 2026-12-29: „czy ta biblioteka w ogóle działa u klienta?”. Skaner mówi, że biblioteka jest w wydaniu. Nie mówi, czy u danego klienta ktokolwiek ją uruchomił. Kolektory od dawna wysyłają przy każdym pliku, czy jest załadowany; Aftory do tej pory tego nie używało.

**Odpowiedź ustala kolejność pracy i niczego więcej.** Stan instalacji, ocena, luki, kampania i jej zamknięcie liczą się dokładnie tak jak przedtem. Podatna biblioteka, której nikt nie widział w pamięci, może się załadować przy pierwszym rzadkim żądaniu.

## 1. Odpowiedzi

| Kod | Na ekranie | Kiedy |
|---|---|---|
| `loaded` | Załadowana | Co najmniej jeden pomiar pokazuje, że proces ją załadował. Ekran podaje ten pomiar |
| `unknown` | Nie wiadomo | Aftory nie umie odpowiedzieć i mówi dlaczego (§3) |
| `too_early` | Za krótko obserwowana | Żaden pomiar jej nie pokazuje, ale obserwacja trwa krócej niż 7 dni |
| `not_seen` | Niezaładowana w pomiarach | Żaden pomiar jej nie pokazuje, a obserwacja trwa co najmniej 7 dni |

W tej kolejności są też sortowane instalacje w tym samym stanie. `not_seen` nigdy nie jest zielone.

Dla instalacji rozstrzyga serwer, na którym biblioteka jest załadowana. Potem liczy się „nie wiadomo” na którymkolwiek serwerze. „Niezaładowana” wymaga, żeby każdy serwer był obserwowany dość długo i żeby lista serwerów była potwierdzona. Instalacje naprawione, niepodatne i wycofane nie mają odpowiedzi, bo są już rozstrzygnięte.

## 2. Skąd to wiadomo

1. Worker po przyjęciu pomiaru zapisuje, które pliki wydania proces załadował (`loaded_files`) i jak długo był obserwowany (`process_watches`). Liczy tylko pomiary, które rozpoznały wydanie. Zapis i oznaczenie wiadomości jako przetworzonej są w jednej transakcji, więc pomiar liczy się raz.
2. Zaufanie sprawdzane jest przy odczycie, tak jak przy stanie serwera: po zawieszeniu źródła, zawężeniu zakresu albo odwołaniu klucza raportów offline jego pomiary przestają się liczyć.
3. Migracja odczytała to samo z pomiarów zapisanych wcześniej, więc odpowiedzi są od razu po aktualizacji.

**Czas obserwacji.** Zestaw .NET zostaje w pamięci do końca procesu, dlatego jeden pomiar mówi o całym życiu tego procesu. W innych technologiach `processStartedAt` to start serwera, którego procesy robocze przychodzą i odchodzą, więc czas liczy się od pierwszego pomiaru do ostatniego. Nakładające się okresy liczą się raz, przerwy wcale. Bez znanego startu procesu czas wynosi zero.

## 3. Który plik jest biblioteką

Skaner podaje bibliotekę jako package URL. Aftory szuka jej wśród plików wydania:

| Technologia | Jak | Pewność |
|---|---|---|
| Node.js, Python, PHP | `tree:<pakiet>@<wersja>` | Cały pakiet |
| Java | `<artefakt>-<wersja>.jar`, a przy innej nazwie `pom.properties` w środku | Cały pakiet; JAR z kilkoma bibliotekami to „nie wiadomo” |
| .NET | Lista z `*.deps.json`: pakiet i wszystkie jego pliki | Cały pakiet |
| .NET bez tej listy | `<pakiet>.dll` | Tylko główny plik: „załadowana” jest pewne, brak to „nie wiadomo” |
| Go, Rust | Biblioteka jest wkompilowana w program | Zawsze „nie wiadomo” |
| C, C++ | Package URL zwykle nie wskazuje pliku | Zwykle „nie wiadomo” |

Dla .NET i Javy `aftory-emit` i `aftory-connect` dopisują do manifestu wydania pole `components`: package URL bibliotek w danym pliku. To podpowiedź. Nie wchodzi do skrótu manifestu, więc ten sam build wysłany nowszym narzędziem jest nadal tym samym wydaniem. Manifest jest niezmienny, dlatego **wydania zarejestrowane wcześniej nie dostaną tej listy**, także po ponownym wysłaniu.

Pozostałe powody „nie wiadomo”: nieznana działająca wersja, brak pomiarów tej wersji, lista serwerów niepotwierdzona, żaden wynik skanera nie nazywa biblioteki (na przykład ocena wpisana ręcznie).

## 4. Kilka procesów roboczych

W Node.js, Pythonie i PHP raportuje jeden z procesów z tym samym kodem. Biblioteka może być załadowana tylko w innym, więc sam raportujący zostawiłby ją na zawsze jako „niezaładowaną”. Dlatego proces, który czeka, wysyła własne zdarzenie, gdy załadował coś, o czym Aftory jeszcze nie słyszało. Nazwy, które już dotarły, są w pliku `<klucz>.loaded` obok pliku blokady. Dopisuje je ten, którego zdarzenie Aftory przyjęło; zdarzenie w kwarantannie się nie liczy. Procesy, które nie mają nic nowego, nadal milczą.

Starsze kolektory tego nie robią. Do ich aktualizacji „niezaładowana” znaczy: niezaładowana w procesie, który raportował.

## 5. Gdzie to widać

- **Podatności:** liczba instalacji dla każdej odpowiedzi, filtr po kliknięciu, kolumna z powodem i linkiem do pomiaru. CSV ma cztery nowe kolumny na końcu.
- **Alert:** u ilu klientów biblioteka jest załadowana.
- **Instalacja, „Czy jest podatna?”:** odpowiedź dla instalacji, a przy kilku serwerach dla każdego.
- **Kampania:** „Załadowana” przy instalacjach, od których warto zacząć.

API: `libraryUse` w `GET /exposures`, `/exposures/export`, `/installations/{id}/exposure` i kampanii; algorytm `library-use-v1`. Osoba z dostępem do wybranych produktów widzi tylko ich instalacje.

## 6. Ograniczenia

- **To nie jest analiza osiągalności.** „Załadowana” nie znaczy, że podatna funkcja jest wywoływana.
- **7 dni to wybór, nie pomiar.** Zadanie uruchamiane raz w miesiącu zostanie przeoczone.
- Pomiar co heartbeat może ominąć proces, który żyje krócej niż przerwa między pomiarami.
- Kod złączony w jeden plik (esbuild, webpack, ILMerge) nie ma osobnych bibliotek: „nie wiadomo”.
- .NET Framework nie ma `*.deps.json`, więc znany jest tylko główny plik pakietu.
- W C, C++, Go i Rust kilka procesów roboczych nadal wysyła jedno zdarzenie. Dla programów z wtyczkami ładowanymi tylko w części procesów odpowiedź „niezaładowana” może być nieprawdziwa.

## 7. Sprawdzenie

T-USE-01 do T-USE-04: `LibraryUseTests`, `EmitterTests`, `ReleaseManifestTests`, `NodeEvidenceTests`, `ProductPermissionLeakTests` (migracja w dół i w górę na używanej bazie odtwarza te same fakty), testy własne trzech SDK i testy ekranów. Osobno, 2026-12-29, w przeglądarce: prawdziwa aplikacja Node.js w dwóch procesach z `lodash` 4.17.20 załadowanym tylko w tym, który nie raportuje, i druga instalacja bez niego. Dwanaście dni obserwacji w tej próbie to zdarzenia wysłane ręcznie z datą wsteczną.

**Nie sprawdzono:** u prawdziwego klienta przez tydzień.
