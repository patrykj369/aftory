<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 89. Collector SDK dla PHP (PSCP-109)

[← SDK dla C i C++](88_COLLECTOR_SDK_NATIVE.md) · [Specyfikacja kolektora](85_COLLECTOR_SPEC.md) · [SDK dla .NET](41_COLLECTOR_SDK.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Zakres technologii](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) · [Laboratorium](../lab/README.md) · [SDK dla Go i Rust →](90_COLLECTOR_SDK_GO_RUST.md)

Status: zaimplementowane w PSCP-109, PR #93 (merge b5f1c7a, 2026-12-23). Według ADR-026 to **natywna implementacja sprawdzona w labie na Linuksie**, nie zwalidowane wsparcie konkretnych środowisk (§8).

- **AC PSCP-109:** PHP-FPM i CLI (§1, §4), kto wysyła heartbeat (§4), co z OPcache jest dowodem (§3), pakiet Composer (§1).
- **Bez zmian w regułach zaufania i kontrakcie.** To zwykłe zdarzenie runtime z drzewami plików (ADR-033).

## 1. Integracja

Pakiet Composer `aftory/collector` (`src/CollectorPhp`), PHP 8.2 lub nowszy z rozszerzeniem curl, bez innych pakietów. Wywołanie w pliku startowym (`public/index.php`), zaraz po autoloaderze:

```php
use Aftory\Collector\Collector;

Collector::start([
    'enabled' => true,
    'endpoint' => 'https://aftory.klient.example',
    'installationExternalId' => 'hospital-north-prod',
    'nodeExternalId' => 'web-01',
    'applicationDirectory' => dirname(__DIR__),
    'exclude' => ['var'], // Symfony; w Laravelu: ['storage', 'bootstrap/cache']
]);
```

**Proces żyjący długo** (kolejka, demon w CLI) woła dodatkowo `Collector::tick()` w swojej pętli. Każde wywołanie pracuje najwyżej kilkanaście milisekund i nigdy nie czeka na sieć. Bez `tick()` proces CLI niczego nie wysyła, więc krótkie polecenia i cron nie zgłaszają się przypadkiem.

- Token tylko ze zmiennej `AFTORY_COLLECTOR_TOKEN`. PHP-FPM domyślnie czyści środowisko, więc w konfiguracji puli potrzebna jest linia `env[AFTORY_COLLECTOR_TOKEN] = $AFTORY_COLLECTOR_TOKEN`. Tak samo z `AFTORY_COLLECTOR_DISABLED`. Zadziała też zmienna z pliku `.env`, jeśli framework wczytał ją do `$_ENV` przed `start()`.
- Pozostałe ustawienia jak w [docs/85](85_COLLECTOR_SPEC.md) §2; czasy to liczby w sekundach. **`applicationDirectory` jest wymagane.**
- **`exclude`** wymienia katalogi z kodem, który aplikacja sama sobie generuje (kontener Symfony, szablony Blade). Bez tego kod wydania zmieniałby się przy każdym uruchomieniu. `extensions` dodaje nietypowe rozszerzenia plików z kodem, na przykład `html`.
- `start()` nigdy nie zgłasza wyjątku. `status()` ma pola z docs/85 i dodatkowo `standby`. Ostrzeżenia idą do `error_log` albo do funkcji z ustawienia `log`.

## 2. Co jest wydaniem

| Artefakt | Pliki |
|---|---|
| `tree:app` | Kod w `applicationDirectory` poza pakietami i katalogami z `exclude`, razem z autoloaderem Composera |
| `tree:<pakiet>@<wersja>` | Po jednym na pakiet z `vendor/composer/installed.json`, na przykład `tree:symfony+console@v7.4.0` |

- Kodem aplikacji są `.php`, `.phtml`, `.inc`, `.phar`, rozszerzenia Drupala (`.module`, `.theme`, `.install`, `.profile`, `.engine`) i pliki bez rozszerzenia w `bin`, a także `artisan`.
- **W pakiecie liczy się każdy plik**, bo pakiety wykonują też inne rzeczy. Strona błędów Symfony wczytuje przez `include` własne arkusze CSS. Wyszło to w próbie z prawdziwą aplikacją.
- Gdy aplikacja wykonuje swój plik o nieznanym rozszerzeniu, `tree:app` dostaje pusty skrót, a log mówi, co dodać do `extensions`.
- Pakiet dołączony dowiązaniem liczy się z prawdziwego katalogu. Ten sam pakiet w dwóch miejscach z różną treścią ma pusty skrót.
- Sam PHP i jego rozszerzenia do wydania nie należą; wersja PHP jest w polu `runtime`.

## 3. Skąd wiadomo, co PHP wykonuje

**W PHP-FPM** skompilowany kod trzyma OPcache, wspólny dla wszystkich procesów serwera. Nie ma w nim ani źródła, ani skrótu. Jest **data pliku, z którego kod powstał**, i na niej opiera się dowód:

| Sytuacja | Co PHP wykonuje | Wynik |
|---|---|---|
| OPcache sprawdza pliki (domyślnie), plik ma nową datę | Nowy kod od następnych żądań, bez przeładowania | Skrót nowego kodu |
| OPcache sprawdza pliki, ale **nowy plik ma tę samą datę** co stary | **Stary kod**, aż do przeładowania | Skrót starego kodu i `diskChangedSinceStartup`, czyli `review_required` |
| `opcache.validate_timestamps=0` albo preloading | Stary kod, aż do przeładowania | To samo |
| Jak wyżej, ale podmiana nastąpiła przed pierwszą obserwacją | Nie wiadomo | Pusty skrót; log radzi przeładować PHP-FPM |
| Pliku nie ma w OPcache albo OPcache jest wyłączony | To, co leży na dysku | Skrót z dysku |

Gdy podmiana bez przeładowania usuwa też stare pliki, strona może przestać działać: autoloader Composera pyta dysk o plik klasy, zanim sięgnie do OPcache. Kolektor zgłasza wtedy to samo co w trzecim wierszu, bo wysyła także po błędzie strony.

Drugi wiersz nie jest teorią. Obrazy i archiwa budowane powtarzalnie dają wszystkim plikom jedną datę, więc aktualizacja bez przeładowania nie zmienia działającego kodu, chociaż na dysku leży już nowy. Kolektor poznaje to po czasie zmiany i-węzła, którego nie da się cofnąć przy kopiowaniu.

**W procesie CLI** plik jest kompilowany przy `include` i nigdy więcej nie jest czytany. Kolektor porównuje daty plików z chwilą dołączenia. Plik zmieniony później daje skrót starego kodu i `diskChangedSinceStartup`. Plik dołączony po podmianie daje pusty skrót.

**Bez obserwacji** (`not_observed` i powód w logu):

- `opcache.restrict_api` zabrania aplikacji czytać OPcache;
- `opcache.file_cache` przechowuje skompilowany kod między restartami i nie wiadomo, z którego pliku powstał.

## 4. Kto wysyła heartbeat

**W PHP-FPM wysyłają żądania.** Żaden proces aplikacji nie żyje dłużej niż żądanie, a osobny proces nie widzi OPcache serwera.

- Pierwsze żądanie po terminie heartbeatu robi obserwację i wysyła ją **po oddaniu odpowiedzi** odwiedzającemu (`fastcgi_finish_request`), po wszystkich funkcjach końcowych aplikacji i po zapisaniu sesji. Odwiedzający nie czeka, ale ten jeden proces FPM jest zajęty do końca wysyłki.
- Stan (kolejka, skróty, termin) jest w pliku w prywatnym katalogu użytkownika (0700) w katalogu tymczasowym. Pozostałe żądania sprawdzają tylko datę tego pliku. Tokenu w nim nie ma.
- Po restarcie albo przeładowaniu PHP-FPM obserwację robi pierwsze żądanie. PHP podaje start w pełnych sekundach, więc przeładowanie w tej samej sekundzie co poprzedni start kolektor poznaje dopiero przy następnym heartbeacie, po numerze pamięci współdzielonej OPcache.
- **Bez ruchu nie ma heartbeatu.** Gdy strona bywa pusta dłużej, niż polityka uznaje dowód za aktualny, wystarczy sonda monitoringu, która co kilka minut pyta o dowolną stronę z aplikacji.
- `processStartedAt` to start albo ostatnie przeładowanie serwera.

**Procesy CLI** działają jak w Pythonie ([docs/86](86_COLLECTOR_SDK_PYTHON.md) §4): z kilku, które widzą to samo i mają wspólny proces główny, wysyła jeden, a pozostałe są w `standby`. Proces w `standby` wysyła jednak własne zdarzenie, gdy załadował coś, o czym Aftory jeszcze nie słyszało ([docs/108](108_LIBRARY_USE.md) §4).

Strony i kolejka raportują osobno. Dzięki temu widać **kolejkę zapomnianą przy wdrożeniu**: strony mają nową wersję, a kolejka nadal wykonuje starą i dostaje `review_required`.

| Wdrożenie | Wynik |
|---|---|
| Podmiana plików i przeładowanie PHP-FPM (`systemctl reload`), restart kolejki | Nowe wydanie od razu |
| Podmiana plików bez przeładowania, OPcache sprawdza pliki | Nowe wydanie; na węźle przez okno konfliktu (domyślnie 60 min) może być `conflict` |
| Podmiana plików bez przeładowania, `validate_timestamps=0` | `review_required`: działa stary kod |

## 5. Manifest wydania

Liczy go ten sam pakiet, w katalogu, który się dostarcza, po `composer install --no-dev`:

```bash
vendor/bin/aftory-collector manifest --release shop-3.0.1 --version 3.0.1 \
  --application-directory . --exclude var --out ../manifest.json
aftory-emit release --manifest ../manifest.json ...
```

`--exclude` i `--extension` muszą być takie same jak w `start()`. Brakujący pakiet albo kopie pakietu z różną treścią kończą polecenie błędem.

**Dostarczaj katalog razem z `vendor`.** Composer zapisuje w `vendor/composer/installed.php` wersję i commit projektu, więc `composer install` u klienta może dać inny plik niż w manifeście.

## 6. Polityka dowodów

Metoda `collector-sdk-php-v1` **nie jest** w domyślnej polityce. Administrator dopisuje ją świadomie; do tego czasu zdarzenia czekają w kwarantannie, a kolektor pisze o tym w logu.

## 7. Sprawdzone

- **Lab z prawdziwym Aftory:** trzy buildy, start, heartbeat z trzema procesami, podmiana bez przeładowania, przeładowanie na mieszance plików, ta sama etykieta, aktualizacja widziana przez OPcache, zapomniana kolejka, powrót do starszej wersji i opt-out: 21 z 21 ([wynik](../lab/fixtures/php/collector/results.md)). Dwa pierwsze przebiegi dały po 20 z 21. Pierwszy obalił założenie o zachowaniu PHP po usunięciu plików ([EXPECTED.md](../lab/EXPECTED.md)), drugi znalazł błąd kolektora: przeładowanie w tej samej sekundzie co start uchodziło uwadze. Błąd jest poprawiony i ma własny test.
- **Zestaw zgodności:** 33 z 33 dla CLI i 33 z 33 dla PHP-FPM, bez uzgodnionych różnic.
- **Testy własne:** 25 na prawdziwych procesach PHP-FPM i CLI, uruchomione na PHP 8.2, 8.3, 8.5 i 8.6.
- **Bramka** 2026-12-23: `scripts/check.sh` 26/26 (1058 jednostkowych, 453 integracyjne, 333 web, 26 kontraktu; zestaw zgodności wszystkich SDK po 33/33).
- **Próby z prawdziwymi aplikacjami** i podstawionym odbiorcą, PHP 8.3 z `validate_timestamps=0`: szkielet Symfony 7.4 (33 artefakty) i świeży Laravel (111 artefaktów), wszystkie skróty równe manifestowi.

| Narzut (Linux, PHP 8.3, 2026-12-23, pojedyncze przebiegi) | Wynik |
|---|---|
| Zwykłe żądanie, mediana z 300 | Symfony 3,4–4,0 ms bez kolektora i 3,5–3,6 ms z nim; Laravel 12,0–12,4 ms i 10,4–13,3 ms. Różnica ginie w szumie |
| Pierwsza obserwacja Laravela: 8957 plików, 49 MB | 1,2 s procesora, po oddaniu odpowiedzi |
| Kolejne obserwacje Laravela | ok. 0,1 s procesora |
| Pamięć w czasie obserwacji Laravela | do ok. 9 MB, tylko w żądaniu, które raportuje |

## 8. Ograniczenia

- **Tylko Linux, PHP-FPM i CLI.** Apache z mod_php, LiteSpeed i FrankenPHP: kolektor się nie włącza (`server_unsupported`). RoadRunner i Swoole działają w CLI, ale nie były uruchamiane. Windows/IIS nieobsługiwany.
- PHP podaje czasy plików w pełnych sekundach. Podmiana w tej samej sekundzie, w której serwer wystartował, i przed pierwszą obserwacją może ujść uwadze.
- Kod w katalogach z `exclude`, kod z `eval` i szablony, które nie są plikami PHP (Twig, Blade), nie są mierzone.
- Kto może zapisywać pliki jako użytkownik PHP-FPM, może też zmienić stan kolektora. Raport pochodzi z aplikacji i jest tak wiarygodny jak ona.
- Gdy katalog tymczasowy jest niedostępny (`open_basedir`) albo należy do kogoś innego, kolektor nie raportuje (`state_unavailable` w statusie).
- Zdarzenie niewysłane przed przeładowaniem serwera przepada; po nim powstaje nowa obserwacja.
- Pakiet nie jest publikowany na Packagist. Prawo do osadzania u klientów: [Community](../legal/AFTORY_COMMUNITY.md) §4 albo umowa komercyjna.
