<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 88. Collector SDK dla C i C++ (PSCP-108)

[← SDK dla Node.js](87_COLLECTOR_SDK_NODE.md) · [Specyfikacja kolektora](85_COLLECTOR_SPEC.md) · [SDK dla .NET](41_COLLECTOR_SDK.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Zakres technologii](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) · [Laboratorium](../lab/README.md) · [SDK dla PHP →](89_COLLECTOR_SDK_PHP.md)

Status: zaimplementowane w PSCP-108, PR #92 (merge 7063947, 2026-12-23). Według ADR-026 to **natywna implementacja sprawdzona w labie na Linuksie**, nie zwalidowane wsparcie konkretnych środowisk (§8, §9).

- **AC PSCP-108:** mała biblioteka z C ABI (§1), tożsamość pliku wykonywalnego i załadowanych bibliotek (§2, §3), Linux i Windows opisane osobno (§8), linkowanie statyczne (§2).
- **Bez zmian w regułach zaufania i kontrakcie.** Biblioteki współdzielone są plikami, więc to zwykłe artefakty z SHA-256.

## 1. Integracja

Biblioteka `aftory_collector` (`src/CollectorNative`): C11, jeden nagłówek, do użycia z C i C++. Jedyną zależnością jest `libcurl`, która służy do wysyłki.

```cmake
add_subdirectory(aftory-collector)
target_link_libraries(shopd PRIVATE Aftory::collector)
```

```c
#include <aftory_collector.h>

aftory_collector_options options = AFTORY_COLLECTOR_OPTIONS_INIT;
options.enabled = 1;
options.endpoint = "https://aftory.klient.example";
options.installation_external_id = "hospital-north-prod";
options.node_external_id = "web-01";
options.application_directory = "/opt/shop";
aftory_collector_start(&options);
```

- Token tylko ze zmiennej `AFTORY_COLLECTOR_TOKEN`. Pozostałe ustawienia jak w [docs/85](85_COLLECTOR_SPEC.md) §2; czasy to liczby w sekundach, zero oznacza wartość domyślną.
- **`application_directory`** to katalog, który trafia do klienta, z plikiem wykonywalnym i bibliotekami. Bez niego wydaniem jest sam program, bez bibliotek (PSCP-110).
- **Wywołanie po `fork()`.** Program, który przechodzi w tło, woła `start` po przejściu, a serwer z procesami roboczymi w każdym z nich. Wątki nie przechodzą przez `fork()`.
- Domyślnie powstaje biblioteka statyczna. `-DBUILD_SHARED_LIBS=ON` daje `libaftory_collector.so`.
- `aftory_collector_status` podaje pola z docs/85 i dodatkowo `standby`: inny proces tej aplikacji raportuje to samo. Ostrzeżenia idą na standardowe wyjście błędów albo do funkcji z pola `log`.
- Kolektor ma jeden wątek o niskim priorytecie, blokuje w nim sygnały i nie wydłuża zamykania programu.

**libcurl.** Licencja curl jest permisywna, w stylu MIT ([tekst](https://curl.se/docs/copyright.html)). Aftory jej nie rozprowadza: bierze się ją z systemu albo z własnego buildu producenta, więc należy do SBOM jego produktu. Certyfikat serwera sprawdza magazyn systemowy; certyfikat firmowego CA trzeba dodać do tego magazynu. Kolektor nie używa proxy.

**libcurl z systemu ładuje kolejne biblioteki systemowe**, na przykład `libz.so.1`. Gdy aplikacja dostarcza własną `libz.so.1` i ładuje ją dopiero przez `dlopen`, system użyje już załadowanej. Kolektor to zauważa: artefakt dostaje pusty skrót, a log ostrzeżenie. Wyszło to w labie. Wystarczy zlinkować taką bibliotekę bezpośrednio z programem: wtedy ładuje się ona, a systemowa `libcurl` też z niej korzysta (sprawdzone). Druga możliwość to własna `libcurl` zlinkowana statycznie.

## 2. Co jest wydaniem

Każdy plik ELF (program albo biblioteka współdzielona) w `application_directory` jest artefaktem o nazwie pliku, także niezaładowany (`loaded: false`). Dowiązania typu `libshop.so` do `libshop.so.3` to jeden plik pod prawdziwą nazwą. Skrypty, konfiguracja i dane do wydania nie należą.

Biblioteki systemu (`libc`, `libssl` z dystrybucji) nie są raportowane. Należą do klienta i mają inne pliki na każdym systemie.

**Linkowanie statyczne.** Biblioteka statyczna jest częścią pliku wykonywalnego. Aftory rozpozna wtedy wydanie po jednym pliku, ale **zdarzenie nie powie nic o wersji biblioteki w środku**. Wie to tylko SBOM wydania, który trzeba zbudować z danych buildu (CMake, Conan, vcpkg), bo skaner gotowego pliku może jej nie zobaczyć. To samo dotyczy bibliotek składających się z samych nagłówków. Powiązanie nadal działa: uruchomiony plik wskazuje wydanie, a wydanie swój SBOM.

## 3. Skąd wiadomo, co proces wykonuje

**Mówi to jądro.** Program jest czytany przez `/proc/self/exe`, czyli przez uchwyt uruchomionego pliku, a nie przez jego ścieżkę. Dla bibliotek `/proc/self/maps` podaje urządzenie i i-węzeł pliku, z którego pochodzi kod w pamięci. Podmieniony plik ma inny i-węzeł. Tam, gdzie system plików podaje inne numery (btrfs, starszy overlayfs), kolektor porównuje kod w pamięci z plikiem.

| Sytuacja | Wynik |
|---|---|
| Plik podmieniony po pierwszej obserwacji | Skrót tego, co działa, i `diskChangedSinceStartup`, czyli `review_required`. Ta sama treść z nową datą nie jest zmianą |
| Program podmieniony przed pierwszą obserwacją | Skrót działającego programu i zmiana na dysku |
| Załadowana biblioteka podmieniona przed pierwszą obserwacją | Pusty skrót |
| Niezaładowana biblioteka zapisana po starcie procesu | Pusty skrót. Liczy się też czas zmiany i-węzła |
| Wtyczka załadowana później | Artefakt od tej chwili; pusty skrót, jeśli wcześniej ją podmieniono |
| Dowiązanie `current` przełączone na inny katalog | Zmiana |
| Biblioteka wydania załadowana z innego katalogu (`LD_LIBRARY_PATH`, system) | Pusty skrót i ostrzeżenie w logu |
| Dwa pliki o tej samej nazwie i różnej treści | Pusty skrót |

**Podmieniaj pliki przez nowy plik i zmianę nazwy** (`rename`, `install`, menedżer pakietów). `cp` na załadowaną bibliotekę skraca plik, z którego działa proces, i może przerwać aplikację. To zachowanie Linuksa, niezależne od kolektora.

## 4. Kilka procesów

Zasady są te same co w Pythonie ([docs/86](86_COLLECTOR_SDK_PYTHON.md) §4):

- **Procesy, które widzą to samo, wysyłają jedno zdarzenie.** Raportuje ten, który trzyma blokadę pliku w prywatnym katalogu użytkownika w `$TMPDIR` albo `/tmp`. Gdy się skończy, system zwalnia blokadę i przejmuje następny.
- **Procesy, które widzą co innego, wysyłają osobno.**
- `processStartedAt` procesu roboczego to start serwera, który go utworzył. Gdy nie da się tego ustalić, bo serwer działa jako inny użytkownik, pole jest puste i Aftory nie zakłada restartu.

Proces roboczy utworzony po podmianie plików dziedziczy biblioteki załadowane przez serwer. Kolektor widzi, że nie są tym, co leży na dysku, i daje pusty skrót. Biblioteki, które ładuje sam, są nowe i rozpoznane. Żeby wymienić wszystko, trzeba zrestartować serwer.

## 5. Manifest wydania

Narzędzie `aftory-native-manifest` powstaje razem z biblioteką i wybiera pliki tym samym kodem. Uruchamia się je na katalogu, który się dostarcza, po `strip` i podpisaniu:

```bash
aftory-native-manifest --release shop-3.0.1 --version 3.0.1 \
  --application-directory dist/shop --out manifest.json
aftory-emit release --manifest manifest.json ...
```

`--exclude` pomija plik, który nie trafia do klienta. Dwa pliki o tej samej nazwie i różnej treści kończą polecenie błędem. Każdy build ma inne pliki dla każdej architektury i dystrybucji, więc każdy z nich to osobne wydanie albo osobny manifest.

## 6. Polityka dowodów

Metoda `collector-sdk-native-v1` **nie jest** w domyślnej polityce. Administrator dopisuje ją świadomie; do tego czasu zdarzenia czekają w kwarantannie, a kolektor pisze o tym w logu.

## 7. Sprawdzone

- **Lab z prawdziwym Aftory:** cztery buildy aplikacji w C++ z lz4 1.9.3 (CVE-2021-3520) i 1.10.0, w tym jeden linkowany statycznie, jako serwer z trzema procesami roboczymi. Oczekiwania zapisane przed przebiegiem. **20 z 20 zgodnych** w pierwszym przebiegu ([wynik](../lab/fixtures/native/collector/results.md)), w tym podmiana, restart na mieszance, wymiana procesów roboczych i powrót do starszej wersji.
- **Zestaw zgodności:** 33 z 33, bez uzgodnionych różnic. To samo w buildach z AddressSanitizer i UndefinedBehaviorSanitizer oraz z ThreadSanitizer.
- **Testy własne:** test jednostkowy i 18 testów na prawdziwych procesach (`ctest`), gcc 13 z ostrzeżeniami jako błędami, x86-64, glibc 2.39, libcurl 8.5.
- **Bramka** 2026-12-23: `scripts/check.sh` 25/25 (1058 jednostkowych, 452 integracyjne, 333 web, 25 kontraktu; zestaw zgodności: .NET, JVM, Python, Node.js oraz C i C++ po 33/33).
- **TLS, ręcznie:** nieznany certyfikat i zła nazwa odrzucone, certyfikat z magazynu systemowego przyjęty, zmienne proxy pominięte.

| Narzut (Linux, 2026-12-23, pojedyncze przebiegi) | Wynik |
|---|---|
| Pamięć programu testowego | 7,4 MiB bez kolektora, 10,1 MiB z nim |
| `aftory_collector_start` | ok. 1 ms |
| Pierwsza obserwacja: 1169 bibliotek, 1,4 GB | 5–8 s procesora na wątku o niskim priorytecie |
| Zakończenie programu przy wiszącym zapytaniu DNS | ok. 5 ms |
| Kod biblioteki | ok. 32 KB bez libcurl |

Pierwszą obserwację wykonuje każdy proces roboczy, bo każdy musi sprawdzić własną pamięć. Kolejne czytają tylko pliki, które się zmieniły.

## 8. Linux i Windows

**Linux** jest zaimplementowany i opisany wyżej.

**Windows nie jest zaimplementowany.** Na innym systemie CMake kończy się błędem. Projekt powstał z dokumentacji, bez próby na prawdziwej maszynie, więc jego założenia trzeba najpierw sprawdzić (PSCP-111):

| | Linux | Windows (projekt) |
|---|---|---|
| Lista załadowanych plików | `/proc/self/maps` | [`EnumProcessModulesEx`](https://learn.microsoft.com/en-us/windows/win32/api/psapi/nf-psapi-enumprocessmodulesex); lista może być niepełna, gdy w tej chwili ładuje się DLL |
| Podmiana działającego pliku | Dozwolona; stary i-węzeł żyje do końca procesu | System [nie pozwala usunąć ani otworzyć do zapisu](https://learn.microsoft.com/en-us/windows-hardware/drivers/ifs/executable-images) pliku zmapowanego jako program. Zmiana nazwy w obrębie dysku jest możliwa, więc aktualizator może odsunąć stary plik i położyć nowy pod jego nazwą |
| Dowód | Urządzenie i i-węzeł z jądra | Uchwyt otwarty przy pierwszej obserwacji i identyfikator pliku; do sprawdzenia, co system mówi o module po zmianie nazwy |
| Pliki wydania | ELF | PE: `.exe` i `.dll` |
| Wysyłka | libcurl | WinHTTP, bez dodatkowej zależności |
| Wiele procesów | `fork()` | Brak `fork()`; osobne procesy tej samej usługi |

## 9. Ograniczenia

- Sprawdzone tylko na Linuksie x86-64 z glibc. musl (Alpine), ARM i starsze dystrybucje nieuruchomione; macOS i BSD nieobsługiwane.
- Zwykły błąd pamięci w aplikacji może uszkodzić także kolektor, bo działa w tym samym procesie. Kto kontroluje proces, kontroluje jego raport.
- Kod zmieniony w pamięci (łatki na żywo, JIT) i kod spoza plików nie są widoczne.
- Zapis w miejscu na załadowaną bibliotekę, bez skracania pliku, zmienia działający kod. Kolektor zgłasza zmianę na dysku, ale do restartu podaje skrót sprzed zapisu.
- Bez `/proc` (niektóre piaskownice) obserwacji nie będzie; `last_failure` to `not_observed`.
- Biblioteka nie jest publikowana w Conan, vcpkg ani pakietach dystrybucji. Warunki osadzania u klientów: PSCP-058.
