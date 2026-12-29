<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 90. Collector SDK dla Go i Rust (PSCP-110)

[← SDK dla PHP](89_COLLECTOR_SDK_PHP.md) · [Specyfikacja kolektora](85_COLLECTOR_SPEC.md) · [SDK dla C i C++](88_COLLECTOR_SDK_NATIVE.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Zakres technologii](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) · [Laboratorium](../lab/README.md)

Status: PSCP-110, scalone 2026-12-23 (PR #94, merge 8f33d38), bramka 28/28. Według ADR-026 to **natywna implementacja sprawdzona w labie na Linuksie**, nie zwalidowane wsparcie konkretnych środowisk (§8).

- **AC PSCP-110:** jeden statyczny plik wykonywalny (§2), metoda z PSCP-108 (§3), pakiety dla obu języków (§1), skrót uruchomionego pliku, a nie tego, który leży teraz pod ścieżką (§3).
- **Bez zmian w regułach zaufania i kontrakcie.** Zwykłe artefakty z SHA-256, ta sama metoda dowodu co w C.

## 1. Integracja

**Go** (`src/CollectorGo`), Go 1.24 lub nowszy, wyłącznie biblioteka standardowa, bez cgo:

```go
import collector "github.com/patrykj369/aftory/src/CollectorGo"

collector.Start(collector.Options{
	Enabled:                true,
	Endpoint:               "https://aftory.klient.example",
	InstallationExternalID: "hospital-north-prod",
	NodeExternalID:         "web-01",
})
```

**Rust** (`src/CollectorRust`, crate `aftory-collector`), Rust 1.85 lub nowszy i kompilator C:

```rust
aftory_collector::start(aftory_collector::Options {
    enabled: true,
    endpoint: "https://aftory.klient.example".into(),
    installation_external_id: "hospital-north-prod".into(),
    node_external_id: "web-01".into(),
    ..Default::default()
});
```

- Wywołanie na początku `main`. Token tylko ze zmiennej `AFTORY_COLLECTOR_TOKEN`. Pozostałe ustawienia jak w [docs/85](85_COLLECTOR_SPEC.md) §2.
- `start` nigdy nie kończy się błędem. Powód wyłączenia jest w statusie i w logu. Na innym systemie niż Linux oba pakiety się kompilują i podają `platform_unsupported`.
- Panika w funkcji `log` podanej przez aplikację nie kończy aplikacji. W Go wyłącza kolektor z powodem `internal_error`. W Rust kolektor działa dalej; przy `panic = "abort"` program się jednak skończy, bo takiej paniki nie da się złapać.
- **Pusty kontener (`scratch`, distroless) nie ma certyfikatów CA.** Trzeba je dodać, na przykład kopiując `/etc/ssl/certs/ca-certificates.crt` z obrazu budującego. Bez nich `last failure` to `unreachable`. Certyfikat firmowego CA dodaje się do magazynu systemu albo wskazuje przez `SSL_CERT_FILE`.

**Dlaczego dwa różne rozwiązania.** Biblioteka z PSCP-108 wysyła przez systemowy `libcurl`, a wtedy program przestaje być jednym statycznym plikiem.

- **Go** ma w bibliotece standardowej wszystko, czego trzeba, a cgo odebrałoby to, za co wybiera się Go: budowanie na inne maszyny i statyczny plik. Dlatego część zbierająca dowód jest napisana w Go od nowa i przechodzi **te same testy na prawdziwych procesach** co biblioteka w C.
- **Rust** używa kodu w C z PSCP-108, wkompilowanego w crate, i tylko wysyłkę ma własną: `ureq` z `rustls`. Zależności to 27 crate'ów w aplikacji i 7 przy budowaniu, wszystkie na licencjach permisywnych. `webpki-roots` (lista urzędów CA, licencja CDLA-Permissive-2.0) jest wśród nich, ale kolektor korzysta z magazynu systemu.

## 2. Co jest wydaniem

**Domyślnie sam uruchomiony plik.** Zdarzenie ma jeden artefakt o jego nazwie. Dzięki temu program w `/usr/local/bin` nie zgłasza sąsiednich programów.

Gdy produkt ma też własne biblioteki, wtyczki albo inne programy, trzeba podać `ApplicationDirectory` (`application_directory`). Wtedy artefaktem jest każdy plik ELF w tym katalogu, jak w [docs/88](88_COLLECTOR_SDK_NATIVE.md) §2. Tę samą możliwość ma od teraz biblioteka w C: `NULL` oznacza sam program.

**Zdarzenie nie mówi, jakie biblioteki są w środku.** Mówi to SBOM wydania:

- **Go** zapisuje listę modułów w pliku wykonywalnym (`go version -m`), więc SBOM można zrobić z gotowego pliku.
- **Rust** jej domyślnie nie zapisuje. SBOM trzeba zrobić z `Cargo.lock`.
- W obu wypadkach w pliku jest też biblioteka standardowa. Błąd w `crypto/tls` z Go naprawia przebudowanie programu nowszym Go, a nie aktualizacja modułu.

## 3. Skąd wiadomo, co działa

Program jest czytany przez `/proc/self/exe`, czyli uchwyt uruchomionego pliku. Nie ma znaczenia, co leży teraz pod jego ścieżką.

| Sytuacja | Wynik |
|---|---|
| Plik podmieniony w czasie działania | Skrót tego, co działa, i `diskChangedSinceStartup`, czyli `review_required` |
| Plik podmieniony, zanim kolektor spojrzał | To samo: jądro nadal trzyma uruchomiony plik |
| Plik podmieniony i program uruchomiony od nowa | Nowe wydanie |
| Plik zastąpiony takim samym | Brak zmiany |

Mieszanka dwóch wydań nie jest możliwa, bo plik jest jeden. Wtyczki i biblioteki współdzielone (cgo, `plugin`, `dlopen`) działają jak w [docs/88](88_COLLECTOR_SDK_NATIVE.md) §3.

## 4. Kilka procesów

- **Go:** serwer, który uruchamia sam siebie jako procesy robocze (na przykład tryb prefork), wysyła jedno zdarzenie, a `processStartedAt` to start pierwszego z tych procesów. Proces uruchomiony już z nowego pliku raportuje osobno.
- **Rust:** jak w C. Program, który używa `fork()`, woła `start` w każdym procesie.
- Raportuje jeden proces, więc biblioteka albo wtyczka załadowana tylko w innym procesie roboczym z tym samym kodem nie dociera do Aftory jako załadowana ([docs/108](108_LIBRARY_USE.md) §6).

## 5. Manifest wydania

```bash
go run github.com/patrykj369/aftory/src/CollectorGo/cmd/aftory-go-manifest \
  --release shop-3.0.1 --version 3.0.1 --application-directory dist --out manifest.json
cargo run --bin aftory-rust-manifest --manifest-path <crate>/Cargo.toml -- \
  --release shop-3.0.1 --version 3.0.1 --application-directory dist --out manifest.json
aftory-emit release --manifest manifest.json ...
```

W katalogu ma być to, co trafia do klienta, po `strip` i podpisaniu. **Gdy `ApplicationDirectory` nie jest ustawione, w katalogu ma być tylko ten jeden program** albo pozostałe trzeba pominąć przez `--exclude`; inaczej manifest wymieni pliki, których zdarzenie nie ma. Każda architektura to inny plik, więc osobne wydanie albo osobny manifest.

## 6. Polityka dowodów

Metoda to `collector-sdk-native-v1`, wspólna z C i C++, bo dowód jest ten sam. **Nie jest** w domyślnej polityce. Kto dopuścił ją dla programów w C, przyjmie też zdarzenia z Go i Rust.

## 7. Sprawdzone

- **Lab z prawdziwym Aftory:** po trzy buildy w każdym języku, jeden statyczny plik; start, heartbeat, podmiana, restart, podmiana przed pierwszą obserwacją, powrót do starszej wersji i opt-out. Go **16 z 16** ([wynik](../lab/fixtures/go/collector/results.md)), Rust **16 z 16** ([wynik](../lab/fixtures/rust/collector/results.md)). Pierwszy przebieg Rust stanął po czterech krokach: serwer w aplikacji labu obsługiwał jedno połączenie naraz. Poprawiona została aplikacja, nie kolektor.
- **Zestaw zgodności:** Go 33 z 33 (statyczny plik), Rust 33 z 33 z glibc i 33 z 33 z musl (statyczny plik), bez uzgodnionych różnic.
- **Testy na prawdziwych procesach** wspólne z C: Go przechodzi 16; trzy dotyczą `fork()` i interfejsu C.
- **Testy własne:** Go z wykrywaniem wyścigów, na Go 1.24, a bez wykrywania także na 1.26 i 1.27; Rust 1.97 z clippy bez ostrzeżeń.
- **Token nie wychodzi do logów.** Test w Rust włącza najdokładniejsze logowanie wszystkich crate'ów, test w Go wypisuje całą strukturę kolektora.
- **TLS i pusty kontener:** nieznany certyfikat i zła nazwa odrzucone, zaufany przyjęty; oba programy działają w obrazie `scratch` jako zwykły użytkownik. Dla Go odrzucenie nieznanego certyfikatu sprawdza też test, resztę sprawdzono ręcznie.
- **Poprawki w bibliotece C przy okazji:** nazwy jej funkcji wewnętrznych (`sha256_init`, `text_add`) mogły zderzyć się z nazwami w programie linkowanym statycznie i mają teraz przedrostek `aftory_`. Lab C++ po tej zmianie: 20 z 20.

| Narzut (Linux, 2026-12-23, trzy przebiegi) | Go | Rust (musl) |
|---|---|---|
| Pamięć programu testowego | 6,2 MB bez kolektora, 7,1–7,4 MB z nim | 1,3 MB i 1,8 MB |
| Start i pierwsza wysyłka, czas procesora | ok. 15 ms (plik 10 MB) | 110–130 ms (plik 6 MB) |

Kolejne obserwacje czytają plik tylko wtedy, gdy się zmienił.

## 8. Ograniczenia

- Tylko Linux. Sprawdzone na x86-64; ARM nieuruchomiony. Biblioteka w C działa od PSCP-111 także na Windows, ale moduł Go i crate jeszcze z tego nie korzystają.
- Program spakowany (UPX) albo rozpakowujący się do pamięci uruchamia coś innego niż plik, który ma nazwę. Nie był sprawdzany.
- Bez `/proc` obserwacji nie ma; `last failure` to `not_observed`.
- Aplikacja w Rust potrzebuje kompilatora C także dla `aws-lc-sys`, który buduje `rustls`. Pierwszy build trwał w tym środowisku około minuty.
- Crate zawiera dowiązanie `native` do `src/CollectorNative`. `cargo package` pakuje jego pliki (sprawdzona lista), ale git na Windows może nie utworzyć dowiązania.
- Pakiety nie są publikowane na crates.io ani oznaczone wersją dla Go. Prawo do osadzania u klientów: [Community](../legal/AFTORY_COMMUNITY.md) §4 albo umowa komercyjna.
