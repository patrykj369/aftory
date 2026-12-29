<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 86. Collector SDK dla Pythona (PSCP-106)

[← Specyfikacja kolektora](85_COLLECTOR_SPEC.md) · [SDK dla .NET](41_COLLECTOR_SDK.md) · [SDK dla JVM](58_COLLECTOR_SDK_JVM.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Zakres technologii](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego) · [Laboratorium](../lab/README.md) · [SDK dla Node.js →](87_COLLECTOR_SDK_NODE.md)

Status: zaimplementowane w PSCP-106, PR #90 (merge 792948d, 2026-12-23). Według ADR-026 to **natywna implementacja sprawdzona w labie na Linuksie**, nie zwalidowane wsparcie konkretnych środowisk (§8).

- **AC PSCP-106:** aplikacja webowa i worker (§7), kilka procesów na węźle (§4), kod aplikacji i zależności z `site-packages` (§2), sprawdzone, jak odróżnić plik zmieniony po imporcie (§3).
- **Bez zmian w regułach zaufania i kontrakcie.** To zwykłe zdarzenie runtime z drzewami plików (ADR-033).

## 1. Integracja

Pakiet `aftory-collector` (`src/CollectorPython`), Python 3.11 lub nowszy, bez zależności. Wywołanie na początku modułu, który ładuje każdy proces aplikacji (`wsgi.py`, `asgi.py`, moduł z zadaniami):

```python
import aftory_collector

aftory_collector.start(
    enabled=True,
    endpoint="https://aftory.klient.example",
    installation_external_id="hospital-north-prod",
    node_external_id="web-01",
    application_directory="/srv/app",
)
```

Token tylko ze zmiennej `AFTORY_COLLECTOR_TOKEN`. Pozostałe ustawienia mają nazwy z [docs/85](85_COLLECTOR_SPEC.md) §2 zapisane po pythonowemu (`heartbeat_interval` w sekundach albo jako `timedelta`). `start()` nigdy nie zgłasza wyjątku, a drugie wywołanie zwraca ten sam kolektor. `collector.status` ma pola z docs/85 i dodatkowo `standby`: inny proces tej aplikacji raportuje to samo.

`application_directory` to katalog z kodem aplikacji. Można go pominąć, gdy aplikacja jest zainstalowana jako pakiet. **Jeśli kod aplikacji leży w katalogu, a ustawienia brak, Aftory widzi tylko pakiety;** kolektor zapisuje wtedy w logu, że moduł pochodzi spoza znanych miejsc.

## 2. Co jest wydaniem

| Artefakt | Pliki |
|---|---|
| `tree:app` | Kod w `application_directory`. Bez katalogów zaczynających się od kropki i środowisk wirtualnych |
| `tree:<pakiet>@<wersja>` | Po jednym na zainstalowany pakiet, z listy `RECORD`, którą zostawia pip lub uv. Pierwszy na `sys.path`, tak jak wybiera import |

Kodem są `.py`, `.pyw`, `.pyc` poza `__pycache__`, `.so` (także `.so.1.2`), `.pyd`, `.dll` i `.dylib`. Szablony, konfiguracja i dane do wydania nie należą, więc ich zmiana jest niewidoczna. Biblioteka standardowa i sam interpreter też nie; wersja Pythona jest w polu `runtime`.

Sam kolektor i `pip` są pomijane po obu stronach. Pakiet bez kodu (np. same typy) nie jest artefaktem.

## 3. Skąd wiadomo, co proces wykonuje

Python nie trzyma skrótu załadowanego kodu. Kolektor liczy skróty plików zaraz po starcie i sprawdza, czy są tym, co proces załadował. **Gdy nie umie tego wykazać, skrót jest pusty i wydanie nie zostanie rozpoznane.**

| Sytuacja | Wynik |
|---|---|
| Plik podmieniony po pierwszej obserwacji | Skrót z chwili startu i `diskChangedSinceStartup`, czyli `review_required`. Ta sama treść z nową datą nie jest zmianą |
| Plik zapisany po starcie procesu, a przed pierwszym odczytem | Pusty skrót. Liczy się też czas zmiany i-węzła, więc stara data pliku tego nie ukryje |
| Dowiązanie `current` przełączone na inny katalog | Zmiana |
| Moduł z innego katalogu niż pakiet o tej nazwie (`PYTHONPATH`, łatka) | Pusty skrót pakietu |
| Załadowany plik, którego pakiet nie ma na liście | Pusty skrót pakietu |
| Pakiet bez `RECORD` | Nie jest raportowany; wpis w logu |

**Bytecode (`__pycache__`).** Python wykonuje zapisany bytecode, gdy data i rozmiar źródła się zgadzają. To nie dowodzi, że bytecode powstał z tego źródła. W labie `jinja2/__init__.py` 3.1.5 i 3.1.6 mają po 1928 bajtów: przy wyrównanych datach plików Python wykonywał 3.1.5, choć na dysku leżało 3.1.6. Dlatego kolektor raz kompiluje źródło każdego załadowanego modułu i porównuje z tym, co jest w pamięci podręcznej. Na 2080 modułach w Pythonie 3.11, 3.12 i 3.13 nie było ani jednego fałszywego alarmu.

## 4. Kilka procesów

Gunicorn i Celery uruchamiają kilka procesów z tym samym kodem. Zasady:

- **Procesy, które widzą to samo, wysyłają jedno zdarzenie.** Pierwszy zajmuje blokadę pliku w prywatnym katalogu użytkownika w katalogu tymczasowym. Gdy się zakończy, system ją zwalnia, a następny proces przejmuje raportowanie przy swoim heartbeacie.
- **Proces, który czeka, wysyła zdarzenie, gdy załadował coś nowego.** Biblioteka używana tylko w jednym procesie roboczym nie ginie ([docs/108](108_LIBRARY_USE.md) §4).
- **Procesy, które widzą co innego, wysyłają osobno.** Po częściowym wdrożeniu Aftory dostaje oba obrazy i pokazuje sprzeczność zamiast wybrać wygodniejszy.
- Gdy blokady nie da się założyć (inny właściciel katalogu, Windows), wysyła każdy proces. To więcej zdarzeń, ale nie fałszywy wynik.
- `processStartedAt` to start serwera, nie procesu roboczego. Gdyby nowy proces roboczy podawał własny start, Aftory uznałoby to za restart całej aplikacji, choć stare procesy mogą jeszcze działać.

**Kod odziedziczony po serwerze.** Proces utworzony przez `fork` może wykonywać kod załadowany dużo wcześniej. Kolektor rozróżnia moduły sprzed swojego importu od załadowanych później. Dla odziedziczonych liczy się start serwera, a funkcje w pamięci muszą istnieć w pliku na dysku.

| Wdrożenie pod Gunicornem | Wynik |
|---|---|
| Restart usługi | Nowe wydanie od razu |
| Podmiana plików w miejscu i `HUP`, bez `--preload` | Nowe wydanie; na węźle przez okno konfliktu (domyślnie 60 min) może być `conflict` |
| `HUP` z `--preload` | Stary kod dalej działa i Aftory to pokazuje |
| Przełączenie dowiązania i `HUP` | Brak rozpoznania do pełnego restartu, bo serwer trzyma pakiety ze starego katalogu |

## 5. Manifest wydania

Liczy go ten sam pakiet, w środowisku, które się dostarcza:

```bash
python -m aftory_collector manifest --release shop-3.0.1 --version 3.0.1 \
  --application-directory /srv/app --out manifest.json
aftory-emit release --manifest manifest.json ...
```

To zmiana wobec zapowiedzi z docs/85, że drzewa policzy `aftory-emit`. Które pakiety należą do środowiska, wie tylko jego Python, a jeden kod wyboru plików po obu stronach nie może się rozjechać. `--exclude` pomija pakiet, który nie trafia do klienta. Brakujący plik albo pakiet bez `RECORD` kończy polecenie błędem.

Pakiety ze skompilowanym kodem (np. MarkupSafe) mają inne pliki dla każdej wersji Pythona i systemu. Manifest dotyczy więc jednego środowiska; inne to osobny build w Aftory.

## 6. Polityka dowodów

Metoda `collector-sdk-python-v1` **nie jest** w domyślnej polityce, tak jak JVM (docs/58 §4). Administrator dopisuje ją świadomie; do tego czasu zdarzenia czekają w kwarantannie, a kolektor pisze o tym w logu.

## 7. Sprawdzone

- **Lab z prawdziwym Aftory:** trzy buildy z Jinja2 3.1.5 (CVE-2025-27516) i 3.1.6 pod Gunicornem 23 z trzema procesami. Oczekiwania zapisane przed przebiegiem. **16 z 16 zgodnych** ([wynik](../lab/fixtures/python/collector/results.md)), w tym podmiana, restart na mieszance, `HUP` i stary bytecode. Pierwszy przebieg dał 14 z 16; obie różnice były błędami labu (skasowany katalog roboczy serwera i zapytanie do kończącego się procesu), nie kolektora.
- **Zestaw zgodności:** 33 z 33, bez uzgodnionych różnic.
- **Lab JVM po wydzieleniu wspólnej części testu** (`CollectorLab`): 12 z 12, jak wcześniej.
- **Testy własne:** 36 na prawdziwych procesach, uruchomione na Pythonie 3.11, 3.12, 3.13 i 3.14.
- **Bramka** 2026-12-23: `scripts/check.sh` 23/23 (1058 jednostkowych, 450 integracyjnych, 333 web, 23 kontraktu; zestaw zgodności: .NET, JVM i Python po 33/33).
- **Próby ręczne:** Gunicorn 27 z `--preload` i bez, z podmianą i `HUP`; worker Celery (`prefork`, trzy procesy): raportuje proces główny, trzy pozostałe czekają, podmiana widoczna przy następnym heartbeacie.

| Narzut (Linux, 2026-12-23, pojedyncze przebiegi) | Wynik |
|---|---|
| Pamięć procesu roboczego w labie | 25–29 MiB bez kolektora, 31–34 MiB z nim |
| Gotowość do żądań | bez mierzalnej różnicy (124–149 ms po rozgrzaniu) |
| Pierwsza obserwacja: 38 pakietów, 2716 plików, 95 MB | 1,9 s procesora rozłożone na 3,9 s; połowę czasu kolektor odpoczywa |
| Kolejne obserwacje, ta sama aplikacja | 0,02 s |

Pierwszą obserwację wykonuje każdy proces roboczy, bo każdy musi sprawdzić własny kod.

## 8. Ograniczenia

- **Tylko Linux i CPython.** Windows, macOS i PyPy nieuruchomione. Poza Linuksem start procesu to chwila importu kolektora, więc `start()` musi być wywołane najwcześniej, jak się da.
- **uWSGI** wymaga `enable-threads`; nieuruchomione. gevent, eventlet i ASGI (Uvicorn) też nie.
- **`--preload`:** Python ostrzega przed `fork` w procesie z wątkami. Bezpieczniej wywołać `start()` w `post_fork` Gunicorna.
- **Kod bez pliku** (`exec`, import z ZIP-a) nie jest raportowany.
- **Kod podmieniony w pamięci** (monkeypatching) nie jest widoczny.
- **Bardzo wąski przypadek:** serwer załadował pakiet, cały katalog zastąpiono przez zmianę nazwy, pliki mają stare daty, a wersje różnią się wyłącznie stałymi, nie funkcjami. Po `HUP` kolektor uzna nową wersję za działającą. Pełny restart tego nie ma.
- **Instalacja edytowalna** (`pip install -e`) nie opisuje kodu, na który wskazuje. Tylko do pracy lokalnej.
- Pakiet nie jest publikowany w PyPI. Prawo do osadzania u klientów: [Community](../legal/AFTORY_COMMUNITY.md) §4 albo umowa komercyjna.
