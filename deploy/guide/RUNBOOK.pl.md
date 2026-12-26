<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Prowadzenie Aftory

Dla osoby, która prowadzi serwer. [English version](RUNBOOK.md). Instalacja, aktualizacje i usunięcie: [INSTALL.pl.md](INSTALL.pl.md). Wszystkie polecenia uruchamiaj w katalogu instalacji.

## 1. Na co dzień

| Polecenie | Co robi |
|---|---|
| `./aftoryctl status` | Kontenery, ich zdrowie i alarmy z §2. Kod wyjścia 0 to porządek, 1 ostrzeżenie, 2 stan krytyczny: użyj go w cronie albo w monitoringu |
| `./aftoryctl logs [usługa]` | Logi `api`, `worker`, `web` albo `db`. Wiersze JSON, najwyżej 5 plików po 20 MB na usługę. Bez tokenów i haseł |
| `./aftoryctl backup` | Kopia (§3) |
| `./aftoryctl verify` | Sprawdza schemat bazy, ochronę historii i każdy zapisany dokument według jego sumy |
| `./aftoryctl up`, `./aftoryctl down` | Start i zatrzymanie. Dane zostają |

Docker uruchamia ponownie usługę, która padła. Dla własnego monitoringu w sieci kontener `api` podaje pod `GET /health/operations` te same alarmy jako JSON (HTTP 200, gdy wszystko w porządku, inaczej 503). Z zewnątrz ten adres celowo zwraca 404.

## 2. Alarmy

| Alarm | Co się stało | Co zrobić |
|---|---|---|
| `worker_silent` (krytyczny) | Worker nie odzywa się od 2 minut. Nie powstają oceny, importy, alerty ani raporty cykliczne. Strony działają i nadal traktują stary dowód jako wygasły | `./aftoryctl logs worker`, potem `docker compose restart worker` |
| `job_queue_lag` | Zadanie czeka ponad 5 minut | Sprawdź, czy worker działa. Duży import trwa dłużej i alarm znika razem z nim |
| `jobs_dead_lettered` | Zadanie wyczerpało wszystkie próby. Nic nie jest ponawiane po cichu | Przyczyna jest w logu workera. Usuń ją, potem powtórz zadanie |
| `outbox_lag` | Zdarzenie czeka na ocenę ponad 2 minuty | Normalne po awarii, gdy wszystkie kolektory zgłaszają się naraz. Jeśli zostaje: wysyłaj heartbeat rzadziej albo dodaj workera (§5) |
| `outbox_quarantined` | Zdarzenie nie udało się w żadnej próbie | Zgłoś to jako błąd, z numerem wiadomości z logu workera. Może brakować oceny |
| `dependency_track_stale`, `dependency_track_failing` | Nie było udanej synchronizacji albo ostatnia się nie udała | Zobacz błąd w **Ustawienia → Integracje**. Zwykle serwer jest nieosiągalny albo klucz wygasł. Wcześniejsze znaleziska zostają |
| `ingest_rejections` | Odrzucono ponad 20% zdarzeń z ostatniej godziny | Zobacz źródło w **Ustawienia → Integracje**: za wąski zakres, odwołany token albo zły zegar na serwerze, który raportuje |
| `advisory_source_stale`, `advisory_source_failing` | Publiczne advisory nie dotarły od 3 godzin albo ostatnie pobranie się nie udało | Zobacz błąd w **Ustawienia → Źródła podatności**. Zwykle to zapora albo brak hosta w `AFTORY_ADVISORY_HOSTS`. Aftory próbuje ponownie samo i niczego nie gubi |

Te alarmy są dla Ciebie. Organizacje ustawiają własne alerty w aplikacji. Nie powiedzą one, że worker stanął, bo wysyła je właśnie worker.

## 3. Kopie

```bash
./aftoryctl backup                       # do AFTORY_BACKUP_DIR, domyślnie ./backups/aftory-<czas UTC>/
./aftoryctl restore <katalog> --yes      # zastępuje bieżące dane, bez drogi powrotnej
```

Kopia zawiera bazę i wszystkie oryginalne dokumenty oraz spis sum kontrolnych. Jedna część bez drugiej nie wystarcza. Kopia powstaje podczas pracy Aftory.

- **Codziennie**, na przykład z crona: `15 2 * * * cd /opt/aftory && ./aftoryctl backup`. Stare kopie nie są usuwane same.
- **Na innej maszynie.** Przenoś kopie poza serwer. Zawierają dane wszystkich organizacji, więc chroń je jak bazę. `AFTORY_BACKUP_GPG_RECIPIENT` włącza szyfrowanie.
- **`.env` osobno.** W kopii nie ma `AFTORY_DATA_PROTECTION_KEY`. Bez niego odtworzone Aftory kończy wszystkie sesje, a klucze API integracji trzeba wpisać od nowa.
- **Wypróbuj odtworzenie**, zanim będzie potrzebne, na innej maszynie: zainstaluj tę samą wersję, podłóż zapisany `.env` i odtwórz dane.

`restore` sprawdza spis, zatrzymuje aplikację, zastępuje bazę i dokumenty, uruchamia ją i porównuje liczby rekordów z zapisanymi przy kopii. Różnica jest błędem, a nie ostrzeżeniem. W naszym pomiarze 1,3 GB danych zapisywało się 17 sekund, a wczytywało 20.

## 4. Co Aftory usuwa samo

Aplikacja, która raportuje co 15 minut, zostawia 96 zapisów dziennie i większość mówi to samo. Raz na dobę worker usuwa środek takiej serii, gdy jest **starszy niż 90 dni**. Zostaje pierwszy i ostatni zapis serii, każda zmiana, wszystko, na co wskazuje raport albo ocena, wszystkie wdrożenia i dziennik audytu. Nadal widać, od kiedy do kiedy na serwerze działało dane wydanie.

Nic innego nie jest usuwane samo. Żeby zachować każdy zapis, na przykład na czas dochodzenia, albo zmienić okres, użyj `advanced.env` (§5):

```
Retention__Enabled=false
Retention__CompactAfterDays=180
```

## 5. Wielkość i szybkość

- **Jeden worker wystarcza** na 1500 węzłów przy domyślnym heartbeacie. Dodaj kolejnego przez `AFTORY_WORKERS=2` i `./aftoryctl up`, gdy `outbox_lag` wraca przy zwykłej pracy. W naszym pomiarze na 4 rdzeniach dwa workery były 1,6 raza, a trzy 2 razy szybsze niż jeden.
- **Najpierw heartbeat.** Heartbeat co minutę to 15 razy więcej pracy niż domyślny i rzadko mówi coś więcej.
- **Jedno źródło** może wysłać 600 zdarzeń na minutę. Gdy tysiące serwerów raportują jednym tokenem, podnieś `Ingest__EventsPerMinute` albo daj im kilka tokenów.

**Baza.** `postgres/aftory.conf` pasuje do serwera z 16 GB RAM i dyskiem SSD. Przy innej wielkości wpisz swoje wartości do `postgres/local.conf` i uruchom `docker compose restart db`: `shared_buffers` około ćwierć pamięci, `effective_cache_size` około połowy. Aktualizacje zostawiają `local.conf`. Nigdy nie wyłączaj `fsync`, `full_page_writes` ani `synchronous_commit`: zanik zasilania mógłby wtedy zniszczyć dane.

**Ustawienia, których nie ma w `.env`,** wpisz do `advanced.env`. To plik, który tworzysz obok (tryb 600), po jednym `Nazwa=wartość` w wierszu. Czytają go kontenery `api` i `worker`, a aktualizacje go zostawiają. Gdy to samo jest w obu plikach, wygrywa `.env`. Zmiana działa po `./aftoryctl up`. Oprócz podanych wyżej mogą się przydać progi alarmów, na przykład `Operations__OutboxLag=00:05:00`.

## 6. Gdy coś nie dochodzi

| Co | Gdzie patrzeć |
|---|---|
| Alerty e-mailem lub SMS-em | **Ustawienia → Alerty i powiadomienia** pokazują, które kanały są ustawione i ile wiadomości z 7 dni się nie udało. Każdy alert podaje przyczynę. Wiadomość próbna w **Ustawienia → Moje kanały alertów** sprawdza całą drogę |
| Zaproszenia i linki e-mailem | Ekran mówi, dlaczego wiadomość nie wyszła. Administrator sprawdza skrzynkę w **Ustawienia → Poczta** wiadomością próbną. Bez `AFTORY_PUBLIC_URL` linki zostają tylko na ekranie |
| Komunikaty do klientów | Wiadomości w komunikacie pokazują stan każdej. `unknown` znaczy, że połączenie zerwało się w trakcie wysyłania: zapytaj odbiorcę, zanim wyślesz ponownie |
| Wiadomości na Slacka, Teams albo do własnego odbiorcy | Webhooki w **Ustawienia → Alerty i powiadomienia** pokazują nieudane. Potem sprawdź zaporę kontenera `worker` i `AFTORY_WEBHOOK_HOSTS` |
| Strona klienta | Przyczyna jest przy każdym linku, na przykład `unreachable` albo `token`. Aftory wysyła dane ponownie samo |
| Integracje, logowanie albo poczta z błędem certyfikatu | Serwer ma certyfikat z Twojego własnego urzędu: zobacz [INSTALL.pl.md](INSTALL.pl.md) §3 |
| Logowanie loginem do Windows | `./aftoryctl domain-check` mówi, czy kontroler jest osiągalny i ma zaufany certyfikat. Gdy domena nie działa, administrator z hasłem w Aftory loguje się dalej, a osobie z połączonym kontem hasło wraca przez `./aftoryctl password-link <e-mail>` |
| AI | **Ustawienia → AI** podaje przyczynę dla każdej funkcji: brak adaptera, brak zgody, wyczerpany limit. `egress_refused` to adres poza dozwolonymi sieciami, a `model_missing` to model, którego nie ma na serwerze. Po 5 błędach z rzędu Aftory czeka 5 minut. Promptów i odpowiedzi nigdy nie ma w logach |

Gdy potrzebujesz pomocy, wyślij wersję, wynik `./aftoryctl status` i wiersze logu wokół problemu. Nigdy nie wysyłaj `.env`, kopii ani nazw swoich klientów.
