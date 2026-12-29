<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 87. Collector SDK dla Node.js (PSCP-107)

[← SDK dla Pythona](86_COLLECTOR_SDK_PYTHON.md) · [Specyfikacja kolektora](85_COLLECTOR_SPEC.md) · [SDK dla .NET](41_COLLECTOR_SDK.md) · [SDK dla JVM](58_COLLECTOR_SDK_JVM.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Zakres technologii](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) · [Laboratorium](../lab/README.md) · [SDK dla C i C++ →](88_COLLECTOR_SDK_NATIVE.md)

Status: zaimplementowane w PSCP-107, PR #91 (merge 4c7294f, 2026-12-23). Według ADR-026 to **natywna implementacja sprawdzona w labie na Linuksie**, nie zwalidowane wsparcie konkretnych środowisk (§8).

- **AC PSCP-107:** CommonJS i ESM (§3), aplikacja zwykła i w bundlu (§2, §7), tryb cluster (§4), TypeScript mierzony jako wynikowy JavaScript (§3).
- **Bez zmian w regułach zaufania i kontrakcie.** To zwykłe zdarzenie runtime z drzewami plików (ADR-033).

## 1. Integracja

Pakiet `aftory-collector` (`src/CollectorNode`), Node.js 22 lub nowszy, bez zależności, z typami dla TypeScriptu. Wywołanie na początku modułu, który ładuje każdy proces aplikacji:

```js
import { start } from 'aftory-collector'; // albo: const { start } = require('aftory-collector');

start({
  enabled: true,
  endpoint: 'https://aftory.klient.example',
  installationExternalId: 'hospital-north-prod',
  nodeExternalId: 'web-01',
  applicationDirectory: import.meta.dirname, // w CommonJS: __dirname
});
```

- Token tylko ze zmiennej `AFTORY_COLLECTOR_TOKEN`. Pozostałe ustawienia jak w [docs/85](85_COLLECTOR_SPEC.md) §2; czasy to liczby w sekundach.
- **`applicationDirectory` jest wymagane.** To katalog, który trafia do klienta. Bez niego kolektor się nie uruchamia (`setting_invalid`), bo Node.js nie mówi, gdzie zaczyna się aplikacja.
- `start()` nigdy nie zgłasza wyjątku, a drugie wywołanie zwraca ten sam kolektor. `status` ma pola z docs/85 i dodatkowo `standby`: inny proces tej aplikacji raportuje to samo.
- Problemy dla operatora idą na standardowe wyjście błędów, reszta po ustawieniu `NODE_DEBUG=aftory-collector`.

W Next.js wywołanie należy do `instrumentation.js`, a pakiet do `serverExternalPackages`.

## 2. Co jest wydaniem

| Artefakt | Pliki |
|---|---|
| `tree:app` | Kod w `applicationDirectory` poza `node_modules` |
| `tree:<pakiet>@<wersja>` | Po jednym na pakiet, który aplikacja może załadować: `node_modules` w jej katalogu, nad nim i w samych pakietach. Nazwa i wersja z `package.json` |

Kodem są `.js`, `.cjs`, `.mjs`, `.ts`, `.cts`, `.mts`, `.node`, `.wasm`, `.jsc`, pliki bez rozszerzenia w katalogu `bin` i `package.json`, bo on decyduje, który plik pakietu się uruchomi. Deklaracje `.d.ts`, inne pliki JSON, szablony i konfiguracja do wydania nie należą, więc ich zmiana jest niewidoczna. Sam Node.js też nie; jego wersja jest w polu `runtime`.

- Dowiązania w `node_modules` (pnpm, workspaces) prowadzą do prawdziwego katalogu pakietu. Pakiet z workspace leżący w katalogu aplikacji jest jej kodem.
- **Bundle** (esbuild, webpack) to po prostu aplikacja z jednym albo kilkoma plikami: jeden artefakt `tree:app`. Aftory widzi wtedy, że wydanie się zgadza, ale nie, który pakiet w środku się różni. O zawartości mówi SBOM wydania.
- Sam kolektor jest pomijany po obu stronach. Pakiet bez kodu nie jest artefaktem.

## 3. Skąd wiadomo, co proces wykonuje

**V8 trzyma źródło każdego załadowanego modułu i podaje jego SHA-256.** Kolektor pyta o to przez moduł `node:inspector` wewnątrz własnego procesu i porównuje z plikami. Port nie jest otwierany, a między włączeniem a wyłączeniem nie wykonuje się kod aplikacji. Sprawdzone na Node.js 22, 24 i 26: skrót jest równy skrótowi pliku, dla CommonJS i ESM, i zostaje stary po podmianie pliku.

To mocniejszy dowód niż w innych językach: nie opiera się na datach plików.

| Sytuacja | Wynik |
|---|---|
| Plik podmieniony po pierwszej obserwacji | Skrót tego, co działa, i `diskChangedSinceStartup`, czyli `review_required`. Ta sama treść z nową datą nie jest zmianą |
| Załadowany plik podmieniony przed pierwszą obserwacją | Pusty skrót, bo pamięć i plik się różnią |
| Niezaładowany plik zapisany po starcie procesu | Pusty skrót. Liczy się też czas zmiany i-węzła |
| Dowiązanie `current` przełączone na inny katalog, nowy plik w aplikacji | Zmiana |
| Pakiet załadowany z innego miejsca niż katalogi z §2 (`NODE_PATH`, łatka) | Pusty skrót pakietu o tej nazwie |
| Ten sam pakiet w tej samej wersji, ale z różną treścią | Pusty skrót |
| Kod zmieniany przy ładowaniu (ts-node, Babel w locie) | Pusty skrót; wpis w logu |

**TypeScript.** Kompilowany wcześniej jest zwykłym JavaScriptem i tak jest mierzony. Gdy Node.js sam uruchamia pliki `.ts`, usuwa z nich typy; kolektor robi to samo i porównuje wynik.

**OpenTelemetry.** Hook dla modułów ES stawia przed każdym modułem wygenerowany moduł pośredni z adresem kończącym się na `?iitm=true`. W pierwszej próbie kolektor uznał przez to 95 z 240 pakietów za zmienione. Teraz pomija taki moduł, ale tylko gdy prawdziwy plik też jest w pamięci i się zgadza.

## 4. Kilka procesów

Zasady są te same co w Pythonie ([docs/86](86_COLLECTOR_SDK_PYTHON.md) §4):

- **Procesy, które widzą to samo, wysyłają jedno zdarzenie.** Node.js nie ma blokad plików, więc raportujący co heartbeat odświeża swój plik w prywatnym katalogu użytkownika w katalogu tymczasowym. Gdy proces się skończy albo zamilknie na dwa heartbeaty i minutę, przejmuje następny. W rzadkim wyścigu wyślą dwa: to jedno zdarzenie więcej, nie fałszywy wynik.
- **Proces, który czeka, wysyła zdarzenie, gdy załadował coś nowego.** Biblioteka używana tylko w jednym procesie roboczym nie ginie ([docs/108](108_LIBRARY_USE.md) §4).
- **Procesy, które widzą co innego, wysyłają osobno.** Po częściowym wdrożeniu Aftory pokazuje sprzeczność.
- `processStartedAt` procesu roboczego to start procesu głównego klastra. Poza Linuksem nie da się go odczytać, więc pole jest puste i Aftory nie zakłada restartu.

| Wdrożenie | Wynik |
|---|---|
| Restart usługi | Nowe wydanie od razu |
| Podmiana plików i wymiana procesów roboczych (`pm2 reload`, własny `cluster`) | Nowe wydanie; na węźle przez okno konfliktu (domyślnie 60 min) może być `conflict` |

W trybie cluster pm2 aplikacja działa w procesie pm2, razem z jego pakietami. Kolektor je pomija, chyba że aplikacja mogłaby je sama znaleźć przez `NODE_PATH`.

## 5. Manifest wydania

Liczy go ten sam pakiet, w katalogu, który się dostarcza, po `npm ci --omit=dev` albo po zbudowaniu bundla:

```bash
npx aftory-collector manifest --release shop-3.0.1 --version 3.0.1 \
  --application-directory . --out ../manifest.json
aftory-emit release --manifest ../manifest.json ...
```

`--exclude` pomija pakiet, który nie trafia do klienta. Kopie jednego pakietu z różną treścią albo pakiet bez nazwy i wersji kończą polecenie błędem. Pakiety z natywnym kodem mają inne pliki dla każdego systemu, więc manifest dotyczy jednego środowiska.

**Katalog u klienta musi mieć te same pliki kodu.** Zależności deweloperskie zostawione na serwerze niczego nie psują w dopasowaniu pozostałych, ale są artefaktami spoza manifestu. Kod zapisywany przez aplikację w jej własnym katalogu będzie zgłaszany jako zmiana.

## 6. Polityka dowodów

Metoda `collector-sdk-node-v1` **nie jest** w domyślnej polityce, tak jak JVM i Python. Administrator dopisuje ją świadomie; do tego czasu zdarzenia czekają w kwarantannie, a kolektor pisze o tym w logu.

## 7. Sprawdzone

- **Lab z prawdziwym Aftory:** cztery buildy z lodash 4.17.20 (CVE-2021-23337) i 4.18.1, w tym jeden bundle, jako klaster trzech procesów na Node.js 22. Oczekiwania zapisane przed przebiegiem. **20 z 20 zgodnych** w pierwszym przebiegu ([wynik](../lab/fixtures/node/collector/results.md)), w tym podmiana, restart na mieszance, wymiana procesów roboczych i powrót do starszej wersji.
- **Zestaw zgodności:** 33 z 33, bez uzgodnionych różnic.
- **Polecenie `manifest` (2026-12-24, PSCP-126):** plik `bin/aftory-collector.js` nigdy nie trafił do repozytorium, bo pomijał go wpis `bin/` w `.gitignore`; wykryła to pierwsza bramka na czystej maszynie. Napisany ponownie według testów i tej sekcji 5. Testy własne 34/34, a manifesty czterech buildów z labu wychodzą identyczne z zapisanymi 2026-12-23; samego przebiegu labu z Aftory nie powtórzono.
- **Testy własne:** 34 na prawdziwych procesach, uruchomione na Node.js 22.23, 24.24 i 26.15.
- **Bramka** 2026-12-23: `scripts/check.sh` 24/24 (1058 jednostkowych, 451 integracyjnych, 333 web, 24 kontraktu, 34 Node.js; zestaw zgodności: .NET, JVM, Python i Node.js po 33/33).
- **Próby ręczne z podstawionym odbiorcą:** Next.js 16.5 (`next start` i `output: 'standalone'`) ze skrótem aplikacji równym manifestowi; pm2 7.1 w trybie cluster z trzema procesami i `reload`; OpenTelemetry z hookiem ESM; bundle esbuilda w CommonJS i ESM.

| Narzut (Linux, 2026-12-23, pojedyncze przebiegi) | Wynik |
|---|---|
| Pamięć procesu roboczego w labie | 56–61 MiB bez kolektora, 69–72 MiB z nim |
| Gotowość klastra do żądań | 152–200 ms bez kolektora, 197–218 ms z nim |
| Pierwsza obserwacja: 275 pakietów, 6470 plików | 3,2–3,4 s procesora rozłożone na 4,5–4,8 s |
| Kolejne obserwacje, ta sama aplikacja | 0,5 s procesora |
| Najdłuższa przerwa w pętli zdarzeń | jednorazowo 70–180 ms przy pierwszej obserwacji, potem do 30 ms |

Jednorazowa przerwa to pierwsze pytanie do V8 i rośnie z liczbą załadowanych modułów. Pierwszą obserwację wykonuje każdy proces roboczy, bo każdy musi sprawdzić własny kod.

## 8. Ograniczenia

- **Tylko Linux.** Windows i macOS nieuruchomione. Deno, Bun i Electron też nie.
- **`worker_threads`:** kolektor widzi moduły wątku, w którym działa. Pliki ładowane tylko w innych wątkach ocenia po datach, jak niezaładowane.
- **Yarn Plug'n'Play** (pakiety w ZIP-ach) i aplikacja w jednym pliku wykonywalnym (SEA) nie są obsługiwane.
- **Model uprawnień Node.js** (`--permission`): bez `--allow-inspector` i prawa odczytu plików obserwacji nie będzie; `status.lastFailure` to `not_observed`.
- **Natywne dodatki i WebAssembly** nie są skryptami, więc ich treść w pamięci nie jest porównywana; liczą się daty plików.
- **Kod bez pliku** (`eval`, `vm`, `data:`) nie jest raportowany, a kod podmieniony w pamięci (monkeypatching) nie jest widoczny.
- Pakiet nie jest publikowany w npm. Prawo do osadzania u klientów: [Community](../legal/AFTORY_COMMUNITY.md) §4 albo umowa komercyjna.
