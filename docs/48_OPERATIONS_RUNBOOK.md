# 48. Skala, monitoring, retencja i odtwarzanie: runbook (PSCP-051)

[← Threat model](47_THREAT_MODEL.md) · [Wymagania NFR](07_SECURITY_NFR.md) · [Usługi platformy](18_PLATFORM_SERVICES.md) · [Testy](08_TEST_VALIDATION.md) · [DEVELOPMENT.md](../DEVELOPMENT.md)

Status: zaimplementowane w PSCP-051, do akceptacji w PR. Spełnia:

- **T-NFR-01 / NFR-03–06:** test skali z rzeczywistymi pomiarami na opisanym sprzęcie (§6). Cele z docs/07 §3 są celami roboczymi do porównania, nie progami zaliczenia.
- **T-NFR-02 / NFR-07:** kopia i odtworzenie z kontrolą spójności, zmierzone RPO/RTO (§3).
- **T-NFR-03 / NFR-08:** metryki, stan kolejek, heartbeat workera, alarmy z kodami i ten runbook (§1–2).
- **Retencja:** decyzja właściciela 2026-12-09, kompaktowanie powtórzonych heartbeatów po 90 dniach (§4).
- **PSCP-082:** kilka workerów obok siebie i ustawienia PostgreSQL dla Compose, zmierzone przy przeciążeniu (§5, §5a, §6).
- RLS, osobne role bazy i szyfrowanie kluczy data protection: zrobione w **PSCP-059** (docs/17 §2a). Odtworzenie uruchamia `migrate`, który przywraca granty ról runtime (dump ich nie zawiera).

## 1. Monitoring

Bez dodatkowych usług. Stan liczy się z bazy przy każdym zapytaniu, więc działa też wtedy, gdy worker stoi.

| Gdzie | Co |
|---|---|
| `GET /health/operations` | JSON ze stanem kolejek, ingestu, synchronizacji i workerów oraz listą alarmów. HTTP 200 przy `ok`, 503 przy `warning` albo `critical`. Bez danych tenantów (same liczby). W Compose nginx zwraca na tej ścieżce 404: endpoint jest dla monitoringu w sieci wewnętrznej, nie dla internetu. |
| `dotnet Aftory.Api.dll operations` | To samo w konsoli kontenera `api`. Kod wyjścia 0 `ok`, 1 `warning`, 2 `critical`; nadaje się do crona albo sprawdzenia w skrypcie. |
| Log workera | Co 5 minut (`Operations:AlertLogInterval`) każdy aktywny alarm jako `Error` (critical) albo `Warning`, z kodem. |
| Tabela `worker_heartbeats` | Worker zapisuje się co 30 s (`Operations:HeartbeatInterval`): identyfikator, host, start, ostatni sygnał. Wpisy starsze niż doba są usuwane. |
| Metryki .NET (`System.Diagnostics.Metrics`, meter `Aftory`) | `aftory.jobs.completed`, `aftory.jobs.duration`, `aftory.outbox.handled`, `aftory.outbox.delay` (czas od zdarzenia do oceny), `aftory.ingest.events` (wynik), `aftory.plans.duration` (tryb, powód heurystyki), `aftory.dependency_track.syncs` (wynik). Podgląd bez instalacji czegokolwiek w obrazie: `dotnet-counters monitor --counters Aftory -p <pid>` z hosta deweloperskiego; eksport do Prometheus/OTel nie jest częścią dystrybucji (docs/49). |

Logi są strukturalne (JSON) z identyfikatorem korelacji (PSCP-004). Sekrety i tokeny nie trafiają do logów (T-SEC-04, docs/47).

## 2. Alarmy i co robić

Progi w sekcji `Operations` konfiguracji (`Operations__OutboxLag=00:05:00` itd.).

| Kod | Waga | Kiedy | Co zrobić |
|---|---|---|---|
| `worker_silent` | critical | Brak heartbeatu workera od 2 min (`WorkerSilentAfter`) albo nigdy. Nic w tle nie działa: oceny, importy, synchronizacje, raporty cykliczne. | `docker compose ps worker`, `docker compose logs --tail 200 worker`. Restart `docker compose restart worker`. Odczyty w UI liczą stan w chwili odczytu, więc wygasanie dowodów działa dalej (FR-046), ale nowe zdarzenia czekają. |
| `job_queue_lag` | warning | Najstarsze należne zadanie czeka ponad 5 min. | Sprawdzić, czy worker żyje i nie wisi na jednym długim zadaniu (`aftory.jobs.duration`, log). Duży import to zadanie asynchroniczne z założenia; alarm znika, gdy kolejka zejdzie. |
| `jobs_dead_lettered` | warning | Zadanie wyczerpało próby. | Przyczyna w `GET /api/v1/jobs/{id}` (pole błędu) i w logu. Po usunięciu przyczyny `POST /api/v1/jobs/{id}/retry`. Nic nie jest ponawiane po cichu. |
| `outbox_lag` | warning | Najstarsze zdarzenie czeka na ocenę ponad 2 min (NFR-06 zakłada 60 s). | Przy chwilowym zalewie (np. kolektory po awarii sieci) kolejka schodzi sama, tempo w §6. Trwały lag: najpierw sprawdzić heartbeat kolektorów, potem `AFTORY_WORKERS=2` (§5; dwa workery to około 1,6 raza szybciej, trzy około 2 razy) albo mocniejsza maszyna. |
| `outbox_quarantined` | warning | Wiadomość padała przy każdej próbie i nie jest już ponawiana. | Log workera z identyfikatorem wiadomości. To błąd do zgłoszenia, nie stan do zignorowania: ocena węzła mogła nie powstać. |
| `dependency_track_stale` | warning | Połączenie z aktywnymi mapowaniami bez udanej synchronizacji przez 3 interwały. | Ekran Integracje, `GET /api/v1/integrations/status`. Zwykle serwer DT nieosiągalny albo klucz wygasł. |
| `dependency_track_failing` | warning | Kontrola połączenia albo ostatnia synchronizacja kończy się błędem. | Jak wyżej; błąd jest w statusie mapowania. Znaleziska z ostatniej udanej synchronizacji zostają. |
| `ingest_rejections` | warning | Ponad 20% zdarzeń z ostatniej godziny odrzucone albo w kwarantannie (od 20 zdarzeń). | Ekran źródła: ostatnia odmowa i powód. Zwykle źle ustawiony zakres źródła, odwołany token albo kolektor z niezgodnym zegarem. |
| `advisory_source_stale` | warning | Włączone źródło advisory (docs/68) bez udanego przebiegu od 3 h (`Advisories:StaleAfterMinutes`). Nowe advisory nie docierają; dopasowania z zapisanych zostają. | Ekran Monitoring podatności albo `GET /api/v1/advisory-monitoring` (ostatni błąd źródła). Zwykle zapora wyjściowa workera, host spoza `AFTORY_ADVISORY_HOSTS` albo pełny `/tmp` przy pierwszym `all.zip` (npm ok. 225 MB). Kopia lokalna: sprawdzić katalog `AFTORY_ADVISORY_MIRROR_DIR`. Po aktualizacji z własnym `AFTORY_ADVISORY_HOSTS` dopisać `nvd.nist.gov`, `api.msrc.microsoft.com`, `www.cisa.gov`, jeśli te źródła są włączone. |
| `advisory_source_failing` | warning | Ostatni przebieg źródła advisory zakończył się błędem; worker ponawia z backoffem (1–60 min, przy 429 według `Retry-After`). | Jak wyżej. Pojedynczy błąd sieci znika sam przy następnym przebiegu; checkpoint nie przesuwa się, więc nic nie ginie. |

**Alerty bezpieczeństwa (PSCP-091, [docs/69](69_SECURITY_ALERTS.md)).** E-mail i SMS idą przez skrzynkę organizacji z **Ustawienia → Poczta** albo serwer pocztowy instalacji ([docs/106](106_MAIL.md)) i bramkę SMS (`AFTORY_ALERT_SMTP_*`, `AFTORY_ALERT_SMS_*`), osiągalne z kontenerów `api` i `worker`. Gdy nie dochodzą: ekran Alerty i powiadomienia pokazuje, które kanały są ustawione i ile wiadomości z 7 dni się nie udało, a szczegół alertu podaje przyczynę każdej (kod SMTP albo HTTP bramki). „Wyślij test” w Moich kanałach alertów sprawdza drogę od końca do końca. Wiadomość, która wyczerpała próby, ma stan `failed` i przechodzi na fallback reguły; nie podnosi `jobs_dead_lettered`. Alarm o zatrzymanym workerze (`worker_silent`) zostaje przy monitoringu operatora: alerty wysyła ten sam worker.

**Komunikaty do klientów (PSCP-092, [docs/70](70_CUSTOMER_NOTICES.md)).** Idą przez tę samą skrzynkę ([docs/106](106_MAIL.md)); dla serwera instalacji nadawca i adres odpowiedzi są w `AFTORY_COMMS_FROM` i `AFTORY_COMMS_REPLY_TO`. Nic nie wychodzi bez akceptacji wersji i osobnego polecenia nadawcy z listy organizacji. Gdy wiadomości nie dochodzą: zakładka Wiadomości w szczególe komunikatu podaje stan każdej i kod SMTP. `unknown` znaczy, że połączenie zerwało się w trakcie transferu: przed ponowieniem trzeba sprawdzić u odbiorcy, czy wiadomość dotarła. Zatrzymanie wysyłki anuluje tylko czekające wiadomości.

**AI (PSCP-093, [docs/71](71_AI_GATEWAY.md)).** Domyślnie wyłączone (`AFTORY_AI_ENABLED=false`); Aftory działa w pełni bez AI. Po włączeniu administrator organizacji wybiera „tylko lokalnie”, adapter i funkcje (Ustawienia → AI). Adapter syntetyczny (`AFTORY_AI_FAKE_PROVIDER=true`) służy do labów i sprawdzeń, to nie model. Lokalny model (PSCP-094, [docs/72](72_AI_ADAPTERS.md)): serwer Ollama lub zgodny z OpenAI uruchomiony poza Aftory, wpisany przez `AFTORY_AI_LOCAL_NAME/_TYPE/_URL/_MODEL/_API_KEY`; Aftory łączy się tylko z adresami z `AFTORY_AI_LOCAL_NETWORKS` (w Compose ustaw sieć serwera modelu, np. `172.16.0.0/12`). Błędny profil nie zatrzymuje startu: ekran AI wymienia go w sekcji adapterów z opisem błędu (bez adresu i klucza), a organizacje go nie widzą. Powody nieudanego testu: `egress_refused` (adres poza dozwolonymi sieciami), `model_missing` (brak modelu: `ollama pull`), `auth_failed` (klucz), `redirect_refused`, `bad_response`, `timeout` (mały model na CPU potrzebuje kilku–kilkudziesięciu sekund, patrz docs/72 §6). Zadania AI mają własną kolejkę w workerze (`AFTORY_AI_MAX_CONCURRENT` na proces, jedno w toku na organizację), więc nie opóźniają zadań bezpieczeństwa. Gdy AI „nie odpowiada”: ekran AI pokazuje powód niedostępności każdej funkcji i stan obwodu (5 kolejnych awarii adaptera wstrzymuje organizację na 5 minut); metryki `aftory.ai.tasks` i `aftory.ai.duration`. Logi nie zawierają promptów ani odpowiedzi. Zadania są usuwane po `AFTORY_AI_RETENTION_DAYS`.

**AI w usługach zewnętrznych (PSCP-095, [docs/73](73_AI_PRIVACY.md)).** Organizacja może dodać własną usługę (OpenAI, Azure OpenAI, Anthropic, Gemini, serwer zgodny z OpenAI) z własnym kluczem, ale tylko pod adresem z `AFTORY_AI_EXTERNAL_ENDPOINT_1..3` (puste = żadna organizacja nie doda usługi). Usunięcie adresu z listy wyłącza usługi organizacji pod nim bez kasowania ich (ekran oznacza je jako niedopuszczone). Zapora workera musi przepuszczać ruch HTTPS do tych samych hostów. Limity dla wszystkich organizacji: `AFTORY_AI_MAX_TASKS_PER_DAY` (200) i `AFTORY_AI_MAX_TOKENS_PER_MONTH` (0 = bez sufitu instalacji; organizacja i tak musi ustawić własny limit, żeby usługa zewnętrzna działała). Powody niedostępności funkcji: `budget_needed` (brak miesięcznego limitu), `consent_needed` (Administrator nie zgodził się na wysyłane kategorie danych albo funkcja zmieniła wersję), `budget_exhausted` (limit dnia lub miesiąca, odblokowuje się o północy UTC lub pierwszego dnia miesiąca albo po podniesieniu limitu). Odpowiedź z twierdzeniem „all clear”, „alert zamknięty” itp. kończy się `invalid_output:state_claim`, to zamierzone. Klucze organizacji są szyfrowane kluczami Data Protection: utrata `AFTORY_DATA_PROTECTION_KEY` albo kluczy w bazie oznacza, że organizacje muszą wpisać klucze ponownie. Zużycie (`ai_usage`) i audyt (`ai_profile.*`, `ai_consent.*`, `ai_settings.changed`) są per organizacja.

**Alarmy organizacji przez webhook (PSCP-086).** Te alarmy instancji zostają przy monitoringu operatora. Organizacje mogą dostawać własne alarmy (ciche źródła, Dependency-Track do poprawy, zadania bez prób, terminy CRA) na Slacka, Teams albo do własnego odbiorcy, jeśli operator dopuści hosty w `AFTORY_WEBHOOK_HOSTS` ([docs/55](55_WEBHOOKS.md)). Webhooki wysyła worker; wysyłka, która wyczerpała próby, jest widoczna jako `failed` na ekranie Powiadomienia i nie podnosi `jobs_dead_lettered`. Gdy wysyłki stoją, najpierw sprawdzić zaporę wyjściową kontenera workera i czy host jest nadal na liście.

## 3. Kopia i odtworzenie (NFR-07, T-NFR-02)

Kopia obejmuje **bazę** (wszystko, w tym klucze data protection, od PSCP-059 zaszyfrowane sekretem z `.env`, którego kopia nie zawiera) i **wolumen `raw-data`** (oryginalne SBOM-y, raporty skanerów, pliki importów). Jedno bez drugiego nie wystarcza: baza wskazuje pliki po SHA-256, a pliki bez bazy nie mają właściciela.

```bash
scripts/backup.sh [katalog]                 # domyślnie ./backups/aftory-<czas UTC>/
AFTORY_BACKUP_GPG_RECIPIENT=<klucz> scripts/backup.sh   # oba pliki szyfrowane gpg
scripts/restore.sh backups/aftory-<czas> --yes          # zastępuje bieżące dane, bez cofnięcia
```

| Krok kopii | Co robi |
|---|---|
| `verify` przed kopią | `dotnet Aftory.Api.dll verify` w kontenerze `api`: brak oczekujących migracji, obecne wyzwalacze historii (co najmniej 70), liczby wierszy kluczowych tabel, SHA-256 każdego zapisanego dokumentu zgodne z bazą. |
| Baza | `pg_dump -Fc --no-owner` (spójna migawka bez zatrzymywania aplikacji). |
| Dokumenty | `tar` wolumenu `raw-data` obrazem usługi `db`, który już jest na maszynie. Dokumenty są tylko dopisywane, więc plik dodany w trakcie kopii najwyżej nie ma jeszcze wiersza w bazie. |
| Manifest | `manifest.txt`: czas, migracja, SHA-256 obu plików, czasy kroków. Katalog `700`, pliki `600`. |

Odtworzenie sprawdza manifest, zatrzymuje `api`, `worker` i `web`, tworzy bazę od nowa, `pg_restore` (bez grantów), rozpakowuje dokumenty, uruchamia `migrate` (role i granty), uruchamia usługi, czeka na healthcheck i porównuje wynik `verify` z zapisanym przy kopii. Różnica to błąd odtworzenia, nie ostrzeżenie.

Kopia zawiera (zaszyfrowane) klucze data protection i dane wszystkich organizacji: trzymać ją tak jak bazę. `.env` z `AFTORY_DATA_PROTECTION_KEY` kopiować osobno: bez niego odtworzona instancja kończy sesje i traci zapisane klucze API integracji; najlepiej szyfrowaną (`AFTORY_BACKUP_GPG_RECIPIENT`) i poza maszyną z bazą. Harmonogram (cron/systemd timer) i miejsce przechowywania: docs/49 §5. Skrypty są w bashu; na Windows uruchamiać z WSL albo Git Bash.

**Pomiar (§6):** zrzut bazy w skali 5 × 100 tys. zdarzeń (1,3 GB) trwa 17 s, odtworzenie 20 s, więc o RTO decyduje człowiek (decyzja, przygotowanie maszyny, `docker compose up`), nie dane. Robocze cele RPO ≤ 24 h i RTO ≤ 8 h są osiągalne przy kopii raz na dobę; RPO wyznacza częstotliwość kopii. Test `BackupRestoreTests` sprawdza przy każdej bramce: zrzut, odtworzenie do pustej bazy, te same liczby `verify`, identyczne bajty dokumentu, obecne wyzwalacze, wykrycie uszkodzonego pliku. Na stosie produkcyjnym z paczki wydania kopię, odtworzenie i cofnięcie aktualizacji sprawdza T-HOST-01 (docs/49 §8, `aftoryctl backup|restore|rollback`).

## 4. Retencja (decyzja właściciela 2026-12-09)

Kolektor z domyślnym heartbeatem (15 min) dodaje 96 obserwacji na węzeł na dobę. Heartbeat, który mówi to samo co poprzedni i następny, po czasie nie wnosi informacji.

- **Co jest usuwane:** starsze niż 90 dni (`Retention:CompactAfterDays`) środki serii identycznych ocen węzła (ten sam stan, wydanie, powody, polityka, algorytm), a potem środki serii identycznych zaakceptowanych obserwacji runtime (ten sam start procesu, metoda, deklarowane i rozpoznane wydanie, artefakty), na które nic już nie wskazuje.
- **Co zostaje zawsze:** każda zmiana, pierwszy i ostatni element każdej serii, wszystko, na co wskazuje pozostała ocena albo raport kampanii, pierwszy pomiar, który pokazuje dany plik załadowany (docs/108), ponowne sprawdzenia, obserwacje odrzucone i w kwarantannie, wszystkie zmiany, deploymenty, audyt, migawki raportów. Historia nadal pokazuje, od kiedy do kiedy węzeł był w danym stanie.
- **Jak:** worker raz na dobę (`Worker:RetentionHours`, pierwszy przebieg 10 min po starcie), jedna transakcja na organizację, najwyżej 50 000 ocen na przebieg (`Retention:MaxEvaluationsPerRun`), wpis audytu `retention.compacted` z liczbami. `Retention:Enabled=false` wyłącza (np. na czas dochodzenia).
- **Baza pilnuje reguły:** wyzwalacze `observations`, `observation_recognitions` i `node_evaluations` odrzucają DELETE, chyba że transakcja ustawiła `aftory.retention = 'compaction'` (robi to tylko kompaktowanie). UPDATE i TRUNCATE są odrzucane zawsze. To wyjątek od append-only dopuszczony decyzją właściciela, opisany w docs/47 §5.

## 5. Pojemność i skalowanie

- Worker przetwarza zdarzenia po kolei, jedno na transakcję. Kilka workerów może pracować obok siebie (PSCP-082): `AFTORY_WORKERS=2` w `.env` i `aftoryctl up` (docs/49 §5). Co to zabezpiecza:
  - kolejki (outbox i zadania) biorą wiadomości `FOR UPDATE SKIP LOCKED`, zadania mają dzierżawę, więc żadna wiadomość ani zadanie nie trafi do dwóch workerów naraz;
  - ocena węzła i ocena floty instalacji najpierw blokują swoje węzły albo instalacje do końca transakcji (blokady doradcze PostgreSQL, 1024 sloty na rodzaj, zawsze w rosnącej kolejności). Drugi worker z tym samym węzłem czeka, potem widzi zapisaną ocenę pierwszego jako poprzednią: jedna zmiana trafia do historii raz, a najnowsza ocena jest policzona jako ostatnia;
  - zadania okresowe (przegląd floty, przegląd zamkniętych kampanii, harmonogram raportów, retencja, harmonogram Dependency-Track) robi w danej chwili jeden worker; drugi pomija swoją turę, gdy blokada jest zajęta;
  - kolejność ocen opiera się na zegarze maszyny. Workery w jednym Compose mają wspólny zegar; workery na kilku maszynach wymagają synchronizacji czasu (NTP).
- **Kiedy drugi worker:** gdy alarm `outbox_lag` wraca przy zwykłej pracy, a nie tylko po awarii kolektorów. Pomiar w §6 (przebieg 2026-12-12): worker czeka głównie na bazę (około 16 poleceń SQL na wiadomość), więc drugi i trzeci przyspieszają przetwarzanie prawie proporcjonalnie także na tych samych 4 rdzeniach. Przy domyślnym heartbeacie (15 min) instalacja do 1500 węzłów to około 2 zdarzeń/s i jeden worker wystarcza z dużym zapasem. Najpierw sprawdzić, czy kolektory nie wysyłają częściej niż trzeba.
- Odczyty liczą stan w chwili odczytu (FR-046), więc ich koszt rośnie z liczbą węzłów w zakresie, nie z historią: ocena bierze najwyżej 100 ostatnich obserwacji węzła (§6). Węzeł z czekającym zdarzeniem jest liczony od obserwacji (PSCP-065), więc szybsze workery przyspieszają też widoki floty pod obciążeniem.
- Limit przyjęć na źródło `Ingest:EventsPerMinute` (600) chroni przed zalewem jednego źródła; tysiące węzłów jednego kolektora przy krótkim heartbeacie mogą wymagać podniesienia.

## 5a. Ustawienia PostgreSQL (PSCP-082)

Compose startuje bazę z `postgres/aftory.conf` jako plikiem konfiguracji: najpierw `postgresql.conf` z katalogu danych (initdb), potem ustawienia Aftory, na końcu `postgres/local.conf`, jeśli operator go utworzy. Aktualizacja podmienia `aftory.conf`, `local.conf` zostaje.

| Ustawienie | Wartość | Dlaczego |
|---|---|---|
| `shared_buffers` | 1GB (obraz: 128MB) | Cały zbiór roboczy w skali NFR-03 mieści się w pamięci bazy. Około ćwierć RAM maszyny bazy. |
| `effective_cache_size` | 6GB | Tylko podpowiedź dla planera (pamięć podręczna systemu), nic nie rezerwuje. Około połowa RAM. |
| `work_mem`, `maintenance_work_mem` | 16MB, 256MB | Sortowania widoków floty; vacuum, indeksy i kompaktowanie (§4). |
| `random_page_cost`, `effective_io_concurrency` | 1.1, 200 | Dysk SSD (docs/49 §2). |
| `max_wal_size`, `min_wal_size`, `wal_compression` | 4GB, 512MB, lz4 | Mniej wymuszonych checkpointów przy stałym strumieniu heartbeatów. |
| `jit` | off | Krótkie zapytania w pętli; kompilacja kosztuje więcej, niż daje. |
| `autovacuum_*_scale_factor`, `autovacuum_vacuum_cost_limit` | 0.05 / 0.02, 1000 | Outbox i obserwacje dostają wiele małych zapisów; vacuum wcześniej i szybciej. |
| `log_min_duration_statement`, `log_lock_waits`, `log_autovacuum_min_duration` | 2s, on, 10s | Wolne zapytania i oczekiwanie na blokady w logu kontenera `db` (`aftoryctl logs db`). |

Trwałość zapisów (`fsync`, `full_page_writes`, `synchronous_commit`) zostaje domyślna i włączona; nie wyłączać jej dla szybkości. Inna maszyna: w `postgres/local.conf` zmienić `shared_buffers` (około ćwierć RAM) i `effective_cache_size` (około połowa), potem `docker compose restart db`. Wartości w użyciu: `docker compose exec db psql -U aftory -c "SHOW shared_buffers"`. T-HOST-01 sprawdza, że ustawienia są w użyciu (docs/49 §8).

**Co dał pomiar (§6, przebieg 2026-12-12):** na danych testu (baza 115 MB) brak mierzalnej różnicy w przetwarzaniu i odczytach wobec ustawień obrazu; dane i tak mieszczą się w pamięci podręcznej systemu, a ograniczeniem jest procesor wspólny dla API, workerów i bazy. Ustawienia zostają jako zapas na większą historię (checkpointy, vacuum, pamięć) i dla diagnostyki, nie jako przyspieszenie.

## 6. Test skali (T-NFR-01)

```bash
scripts/scale.sh            # pełna skala, ponad godzinę na 4 rdzeniach
AFTORY_SCALE_TENANTS=1 AFTORY_SCALE_EVENTS=15000 scripts/scale.sh   # szybki przebieg, kilka minut
```

Test `ScaleTests` działa tylko z `AFTORY_SCALE` (katalog wyników, skrypt ustawia `artifacts/scale/`); bramka go nie uruchamia. Aftory na Kestrelu pod 127.0.0.1 (prawdziwe HTTP), PostgreSQL 17 w kontenerze, jedna pętla workera jak w `PlatformWorker`. Dane są syntetyczne i generowane w teście; wyniki w `results.md`.

### Przebieg 2026-12-09 (pełna skala NFR-03)

**Sprzęt i środowisko.** Jedna maszyna wirtualna w chmurze: 4 rdzenie logiczne Intel Xeon 2,3 GHz, 16 GB RAM, Ubuntu 24.04. Na tych samych 4 rdzeniach: API (Kestrel, Debug build testów), pętla workera, PostgreSQL 17 w Dockerze (domyślna konfiguracja obrazu), 32 nadawców zdarzeń i 10 użytkowników testu. Port bazy przechodzi przez `docker-proxy` Testcontainers, który przy ingestu zużywał około pół rdzenia; w Compose baza jest w sieci wewnętrznej bez tego narzutu. Osobna maszyna dla bazy i aplikacji będzie szybsza; to są wartości ostrożne, nie obietnica.

**Dane.** 5 organizacji, każda: 500 instalacji, 1500 węzłów (import CSV), 50 wydań z manifestami, ustalenia GHSA na co drugim wydaniu, 99 000 heartbeatów runtime (66 na węzeł, co minutę, jedna trzecia węzłów przechodzi w połowie na nowsze wydanie z restartem). Razem 495 000 zdarzeń, 30 450 ocen węzłów, baza 1,3 GB. Czas całego przebiegu: 1 h 59 min.

| Obszar | Cel roboczy (docs/07) | Wynik | Ocena |
|---|---|---|---|
| Ingest (NFR-03) | 100 tys. zdarzeń/tenant | 495 000 przyjętych, 0 odrzuconych, 366 zdarzeń/s, odpowiedź p50 85 ms, p95 120 ms | spełnione |
| Ocena po zalewie | — | worker 92 oceny/s, ~12 poleceń SQL na ocenę; zaległość 513 tys. zeszła w 93 min | zachowanie przy awarii, nie typowe obciążenie |
| Aktualność (NFR-06) | ≤ 60 s typowo | przy stałych 25 zdarzeniach/s (heartbeat co 5 min we wszystkich 7500 węzłach) i 10 czytających: p50 23 s, p95 50 s, max 55 s | na granicy; przy domyślnym heartbeacie (8/s) z zapasem |
| Lista instalacji, szczegół, obserwacje źródła (NFR-04) | p95 ≤ 2 s | same: 6–10 ms; pod obciążeniem p95 0,5–1,1 s | spełnione |
| Ekspozycja, kampania, flota, przegląd (NFR-04) | p95 ≤ 2 s | same: 1,1–2,0 s (prawie cały czas w SQL); pod obciążeniem 10 użytkowników p95 9–11 s | **niespełnione**, §7 |
| Planner (NFR-05) | heurystyka ≤ 5 s | 500 akcji, 2000 luk: solver 34 ms, od żądania do wyniku 3,7 s, otwarcie gotowego planu 1,5 s | spełnione |
| Eksport CSV ekspozycji, migawki raportów | — | eksport 1,1 s (500 instalacji); raport floty 1,5 s; raport kampanii 1,2 s | — |
| Kopia (NFR-07) | RPO ≤ 24 h | `pg_dump -Fc` 16,8 s, 214 MB; dokumenty 0,4 MB | spełnione przy kopii dobowej |
| Odtworzenie (NFR-07) | RTO ≤ 8 h | `pg_restore` do pustej bazy 19,5 s; liczby wierszy w 17 tabelach zgodne | spełnione; RTO wyznacza człowiek i maszyna, nie dane |
| Przegląd floty workera | — | 1500 węzłów jednej organizacji: 0,8 s (osobny krótszy przebieg, 10 heartbeatów na węzeł) | — |
| Kompaktowanie | — | jedna organizacja, cała historia kwalifikowana: 94 718 obserwacji i 1085 ocen usuniętych w 7,0 s, jedna transakcja | — |

Pełny raport generowany przez test: `artifacts/scale/results.md` (poza repozytorium).

**Znalezione i poprawione w tym zadaniu** (zmierzone na 1 organizacji, 15 tys. zdarzeń, przed i po):

- Ocena węzła czytała **całą historię obserwacji** węzła z treścią JSON i dopiero w pamięci brała 100 najnowszych. Koszt rósł bez granic z każdym heartbeatem. Teraz baza zwraca najwyżej 100 najnowszych na węzeł (`LATERAL ... LIMIT 100` po indeksie `(tenant_id, node_id, observed_at)`), treść tylko dla zmian i pipeline'ów, ostatnią ocenę węzła wybiera baza, a zakres źródeł sprawdza zbiór zamiast przeszukiwania listy. Ten sam wynik silnika (testy dowodów bez zmian); odczyty ekspozycji, kampanii, floty i przeglądu 2,5 razy szybsze.
- Heurystyka plannera przeszukiwała wszystkich kandydatów w każdej rundzie. Przy 500 akcjach na 500 instalacjach (250 tys. kandydatów) 13–28 s samego solvera. Teraz greedy leniwy (kolejka priorytetowa, zysk tylko maleje) i rzadkie maski bitowe: 0,9–1,2 s, a dla katalogu z akcjami klientów 31–34 ms. Wybór i wyjaśnienie identyczne co do kroku; pilnuje tego test porównujący z dawną implementacją na losowych problemach (`PlanSolverTests`).

### Przebieg 2026-12-10 (PSCP-065, szybki odczyt floty)

Ta sama maszyna, ten sam test, jedna organizacja w pełnej historii: 500 instalacji, 1500 węzłów, 99 000 heartbeatów (66 na węzeł). Kod z PSCP-059 (RLS, osobne role) i PSCP-065 (odczyt z ostatniej zapisanej oceny węzła, docs/28 „Szybki odczyt”). Dwa przebiegi różnią się tylko tempem zdarzeń w fazie odczytu.

| Odczyt | Sam, mediana (było 2026-12-09) | 10 użytkowników, ingest 5 zdarzeń/s: p50 / p95 | 10 użytkowników, ingest 25 zdarzeń/s: p95 |
|---|---|---|---|
| Ekspozycja podatności | 49 ms (1,1–2,0 s dla czterech widoków) | 157 / 296 ms | 8,9 s |
| Szczegół kampanii | 59 ms | 200 / 341 ms | 8,0 s |
| Pulpit floty | 77 ms | 368 / 477 ms | 9,0 s |
| Przegląd | 214 ms | 609 / 856 ms | 11,4 s |
| Lista instalacji, szczegół, obserwacje źródła | 9–13 ms | p95 131–157 ms | 0,3–0,4 s |

- **5 zdarzeń/s na organizację** to obciążenie z pełnej skali 2026-12-09 (25 zdarzeń/s na pięć organizacji) i nadal kilkanaście razy więcej niż domyślny heartbeat (1500 węzłów co 15 min to 1,7 zdarzenia/s). Worker nadąża: od zdarzenia do oceny p50 98 ms, p95 275 ms. **NFR-04 spełnione:** p95 wszystkich widoków floty 0,3–0,9 s (cel ≤ 2 s, było 9–11 s).
- **25 zdarzeń/s na jedną organizację** (heartbeat co minutę na każdym z 1500 węzłów) to przeciążenie. Worker nie nadąża (od zdarzenia do oceny p50 35 s), więc prawie każdy węzeł ma czekające zdarzenie i odczyt liczy go od obserwacji jak przed PSCP-065. Pojedyncze odczyty nadal trwają 78–311 ms, ale pod obciążeniem p95 wraca do 8–11 s. Odczyt świadomie nie pokazuje starego wyniku węzła, który ma nowe, jeszcze nieocenione zdarzenie (nie wolno pokazać fałszywego `fixed`). Sygnałem jest alarm `outbox_lag` (§2); lekarstwem rzadszy heartbeat albo drugi worker (§5).
- **Zaległość po zalewie 99 000 zdarzeń:** 77 wiadomości/s, 1351 s (przy wolniejszym pierwszym przebiegu tego dnia 45/s). Pierwsza wersja odczytu parsowała przy każdym odczycie wszystkie czekające zdarzenia outboxa i spowalniała worker czterokrotnie. Teraz baza filtruje je po węzłach z odczytu, a indeksy częściowe z migracji `PendingEventIndexes` obejmują tylko czekające zdarzenia trzech rodzajów (0,6 ms przy 100 tys. czekających).
- Kopia 3,9 s, odtworzenie 6,2 s, eksport CSV 50 ms, raport floty 192 ms, planner bez zmian.

### Przebieg 2026-12-12 (PSCP-082, kilka workerów i ustawienia bazy)

Ta sama maszyna (4 rdzenie Xeon 2,3 GHz, 16 GB). Jedna organizacja: 500 instalacji, 1500 węzłów, 30 000 heartbeatów (20 na węzeł), potem 120 s, w których 10 użytkowników czyta, a kolektory wysyłają stałe 25 zdarzeń/s (heartbeat co minutę na każdym węźle, przeciążenie z przebiegu 2026-12-10). Workery to pętle w procesie testu, każda z własną tożsamością zadań, jak osobne kontenery. Wyniki pełne: `scripts/scale.sh` z `AFTORY_SCALE_WORKERS` i `AFTORY_SCALE_PG`.

**Poprawka do wcześniejszych przebiegów.** Testcontainers uruchamia PostgreSQL z `fsync=off`, `full_page_writes=off` i `synchronous_commit=off`; przebiegi 2026-12-09 i 2026-12-10 miały więc tańsze zapisy niż produkcja. Od tego przebiegu baza testu skali pracuje z trwałymi zapisami jak w Compose: zmienna `AFTORY_SCALE_PG` z wartością `durable` (ustawienia obrazu) albo `tuned` (`deploy/postgres/aftory.conf`).

| Przebieg | Zaległość po zalewie: tempo (30 tys. zdarzeń, ok. 34,5 tys. wiadomości) | Od zdarzenia do oceny przy 25 zdarzeniach/s i 10 czytających: p50 / p95 | Widoki floty pod tym obciążeniem, p95 (ekspozycja, kampania, pulpit floty, przegląd) |
|---|---|---|---|
| 1 worker, ustawienia obrazu | 104 wiad./s (337 s) | 26 s / 89 s | 2,0 / 2,0 / 3,0 / 2,4 s |
| 1 worker, `aftory.conf` | 97 wiad./s (360 s) | 28 s / 90 s | 2,2 / 2,2 / 3,2 / 2,6 s |
| 2 workery, ustawienia obrazu | 170 wiad./s (202 s) | 15 s / 71 s | 2,0 / 2,1 / 2,9 / 2,4 s |
| 2 workery, `aftory.conf` | 152 wiad./s (228 s) | 15 s / 71 s | 2,0 / 2,1 / 2,9 / 2,5 s |
| 3 workery, `aftory.conf` | 205 wiad./s (167 s) | 10 s / 51 s | 1,5 / 1,7 / 2,4 / 1,9 s |

- **Workery skalują się prawie liniowo** do trzech na tych samych 4 rdzeniach: 1 → 2 → 3 to 100 → 160 → 205 wiadomości/s. Worker większość czasu czeka na odpowiedzi bazy (16 poleceń SQL na wiadomość), więc równoległe pętle wykorzystują procesor, który jeden zostawia wolny. Opóźnienie od zdarzenia do oceny pod przeciążeniem spada o połowę przy dwóch i o dwie trzecie przy trzech; widoki floty też przyspieszają, bo mniej węzłów ma czekające zdarzenie (§5).
- **Przy 25 zdarzeniach/s na jedną organizację i 10 czytających żaden wariant nie nadąża** (NFR-06 zakłada 60 s typowo): to heartbeat co minutę na każdym z 1500 węzłów, 15 razy częściej niż domyślnie. Przy domyślnym heartbeacie jeden worker ma zapas (przebieg 2026-12-10: przy 5 zdarzeniach/s p95 275 ms).
- **Ustawienia bazy bez mierzalnego wpływu** przy tej wielkości danych (różnice w granicach powtarzalności przebiegów). §5a.
- Szybsze przetwarzanie zapisuje więcej ocen pośrednich (jeden worker 5900–6000 ocen węzłów, dwa 6350–6450): przy zaległości ocena jednego zdarzenia widzi już kolejne obserwacje węzła i następne zdarzenia nie mają nic nowego. To zachowanie zamierzone, nie dublowanie; dublowania pilnują testy (`NodeEvidenceTests`, dwa workery na jednej kolejce).
- Wyniki pięciu przebiegów (`results.md`) są dołączone do PR PSCP-082.

### Przebieg 2026-12-23 (przegląd przed wydaniem)

Maszyna: 4 rdzenie Xeon 2,6 GHz, 16 GB, inna niż w grudniowych przebiegach wyżej. `aftory.conf`, trwałe zapisy, jeden worker. 500 instalacji, 1500 węzłów, 15 000 zdarzeń, potem 60 s: 10 użytkowników i 5 zdarzeń/s.

- **NFR-04 spełnione:** p95 widoków floty pod obciążeniem: ekspozycja 0,7 s, kampania 0,8 s, pulpit floty 1,1 s, przegląd 1,1 s. Żadne żądanie nie padło.
- **Od zdarzenia do oceny** przy 5 zdarzeniach/s: p50 6,6 s na bazie po zalewie 15 000 zdarzeń, w granicy 60 s (NFR-06).
- **Przetwarzanie jest tu trzy razy wolniejsze niż 2026-12-12** (34 wobec 97 wiadomości/s). Powodem nie jest kod: wersja z 2026-12-12 (commit f99e822) na tej samej maszynie i mniejszych danych (4500 zdarzeń) dała 30 wiadomości/s, a bieżąca 31. Domyślny heartbeat 1500 węzłów to około 2 zdarzeń/s, więc zapas pozostaje kilkunastokrotny.
- Kopia 1,6 s, odtworzenie 2,9 s, eksport CSV 94 ms, raport floty 386 ms, plan 500 działań 2,4 s.

## 7. Otwarte po pomiarze

- Widoki liczone dla całej floty były za wolne przy pełnej historii: rozwiązane w PSCP-065 (przebieg 2026-12-10 wyżej). Zostaje: przy przeciążeniu workera (zaległość dziesiątek sekund) odczyt wraca do liczenia od obserwacji i do czasów sprzed PSCP-065.
- Kilka workerów zmierzono w PSCP-082 (przebieg 2026-12-12). Nie mierzono workerów na osobnych maszynach ani bazy na osobnej maszynie; instalacja na jednej maszynie (docs/49) tego nie potrzebuje.
- Skrypty `backup.sh` i `restore.sh` przeszły na stosie produkcyjnym w T-HOST-01 (PSCP-056, docs/49 §8).
