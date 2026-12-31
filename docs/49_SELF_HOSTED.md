# 49. Instalacja self-hosted (PSCP-056)

[← Runbook i skala](48_OPERATIONS_RUNBOOK.md) · [Usługi platformy](18_PLATFORM_SERVICES.md) · [Tożsamość i tenant](17_IDENTITY_TENANCY.md) · [Threat model](47_THREAT_MODEL.md) · [DEVELOPMENT.md](../DEVELOPMENT.md)

Status: zaimplementowane w PSCP-056, uzupełnione w PSCP-115 i PSCP-116. Spełnia:

- **T-HOST-01:** czysta instalacja z paczki wydania, kopia i odtworzenie, aktualizacja z cofnięciem i zachowanie przy awarii, sprawdzone na żywo (§8).
- **AC PSCP-056:** bez obowiązkowej usługi w chmurze (paczka zawiera obrazy, instalacja działa offline), powtarzalny onboarding (`aftoryctl install`), runbook (tu i docs/48), rollback i migracje (§6).

Ten dokument i docs/48 są dla opiekuna projektu. Do paczki trafiają krótsze instrukcje dla operatora po angielsku i po polsku z `deploy/guide/` i `deploy/portal/` (PSCP-115). Zmiana ustawień, poleceń albo alarmów wymaga zmiany także tam.

## 1. Co jest w paczce

`aftory-<wersja>.tar.gz` rozpakowany to katalog instalacji. Wszystko, czego operator potrzebuje, leży obok siebie:

| Plik | Co to |
|---|---|
| `images/aftory-images-<wersja>.tar` | Obrazy `aftory/api`, `aftory/worker`, `aftory/web` i `aftory/db` tej wersji. `aftory/db` to oficjalny PostgreSQL 17 z aktualnymi poprawkami pakietów, uruchamiany bez roota (`infra/docker/db.Dockerfile`). Ładowane lokalnie, bez rejestru. |
| `compose.yaml` | Stos produkcyjny: `db`, `migrate`, `api`, `worker`, `web`. Bez budowania ze źródeł. |
| `.env.example` | Ustawienia z opisem. `aftoryctl install` robi z niego `.env`. |
| `nginx/` | Konfiguracja serwera WWW: `https.conf` (TLS w kontenerze), `http.conf` (za własnym proxy). |
| `postgres/` | `aftory.conf`: ustawienia PostgreSQL pod obciążenie Aftory (docs/48 §5a). Własne zmiany w `postgres/local.conf`, który ten plik dołącza na końcu. |
| `aftoryctl` | Narzędzie operatora (§4). |
| `backup.sh`, `restore.sh` | Kopia i odtworzenie (docs/48 §3), wywoływane przez `aftoryctl`. |
| `tls/` | Tu trafia certyfikat operatora, a do `tls/ca/` certyfikaty jego własnych urzędów. |
| `sbom/` | SBOM CycloneDX: biblioteki .NET i frontendu z bramki oraz zawartość każdego obrazu (`image-*.cdx.json`). |
| `INSTALL.md`, `RUNBOOK.md` (EN), `INSTALL.pl.md`, `RUNBOOK.pl.md`, `LICENSE.md`, `NOTICE.md`, `AFTORY_COMMUNITY.md` (PL), `AFTORY_COMMUNITY.en.md`, `VERSION` | Instrukcje dla operatora, licencja, wersja. |
| `SECURITY.md`, `SECURITY_INFORMATION.md` | Jak zgłosić podatność; bezpieczne używanie, okres wsparcia, usunięcie danych ([docs/94](94_SECURITY_INFORMATION.md)). |
| `SHA256SUMS` | Sumy wszystkich plików. `aftoryctl` sprawdza je przed załadowaniem obrazów. Obok archiwum leży `aftory-<wersja>.tar.gz.sha256`. |

## 2. Wymagania i przygotowanie

- Linux x86-64 z Docker Engine i wtyczką Compose v2.24 lub nowszą, `bash`, `openssl`, `tar`. Windows Server i Docker Desktop nie są testowane; na Windows uruchamiać w WSL 2.
- Zasoby: pomiary PSCP-051 (docs/48 §6) dotyczą 4 rdzeni i 16 GB RAM przy 7500 węzłach. Do 1500 węzłów to wystarczy; baza rośnie około 1,3 GB na 500 tys. heartbeatów przed kompaktowaniem.
- Logowanie: konta z hasłem w Aftory (nic do ustawienia, [docs/105](105_LOCAL_ACCOUNTS.md)), domena Windows (`AFTORY_DOMAIN`, `aftoryctl domain-check`) albo dostawca tożsamości OIDC klienta (Entra ID, Keycloak, Okta i inne zgodne): klient poufny z przepływem authorization code, adres zwrotny `<AFTORY_PUBLIC_URL>/api/v1/auth/callback`. Z dostawcą kont z hasłem nie ma, chyba że `AFTORY_LOCAL_ACCOUNTS=true`. Keycloak z `infra/compose` służy tylko do rozwoju.
- Nazwa DNS i certyfikat TLS dla niej albo istniejące proxy TLS (§3).
- Ruch wychodzący nie jest potrzebny do pracy Aftory. Potrzebny jest do dostawcy tożsamości i, jeśli używany, do serwera Dependency-Track klienta.

## 3. TLS

| Tryb (`AFTORY_WEB_MODE`) | Kiedy | Co zrobić |
|---|---|---|
| `https` (domyślny) | Aftory sam przyjmuje ruch | `tls/tls.crt` (pełny łańcuch, najpierw certyfikat serwera) i `tls/tls.key`. Klucz musi należeć do uid 101 (nginx w kontenerze) z trybem 600; `aftoryctl install` uruchomiony jako root ustawia to sam, inaczej podaje polecenie. Port 80 przekierowuje na 443 (308), HSTS rok, TLS 1.2 i 1.3. |
| `http` | Za własnym proxy TLS klienta | Proxy kieruje na port `AFTORY_HTTP_PORT` i ustawia `X-Forwarded-Proto: https`. Nie wystawiać tego portu poza proxy (`AFTORY_BIND_ADDRESS=127.0.0.1`, gdy proxy jest na tej samej maszynie). |

**Własny urząd certyfikatów (PSCP-115).** `api` i `worker` ufają publicznym urzędom z obrazu i plikom z `tls/ca/` (`SSL_CERT_DIR` w `deploy/compose.yaml`). Dotyczy to każdego połączenia wychodzącego: OIDC, Dependency-Track, Jira, poczta, webhooki. Zmiana działa po restarcie obu usług. Sprawdzania certyfikatu nie da się wyłączyć.

Odnowienie certyfikatu: podmienić pliki w `tls/` (z tym samym właścicielem) i `docker compose restart web` w katalogu instalacji. Przekierowanie z HTTP zakłada port 443; przy innym `AFTORY_HTTPS_PORT` użytkownicy wchodzą od razu na `https://…:<port>`.

## 4. Instalacja

```bash
sha256sum -c aftory-0.1.0.tar.gz.sha256          # suma z miejsca pobrania, obok archiwum
tar -xzf aftory-0.1.0.tar.gz && cd aftory-0.1.0  # katalog instalacji, np. /opt/aftory
./aftoryctl install          # pierwszy raz: tworzy .env (600) z hasłami bazy i kluczem data protection, kończy z listą brakujących ustawień
vi .env                      # AFTORY_PUBLIC_URL, a z dostawcą tożsamości także AFTORY_OIDC_AUTHORITY, _CLIENT_ID i _CLIENT_SECRET
cp /ścieżka/cert.pem tls/tls.crt && cp /ścieżka/klucz.pem tls/tls.key
sudo ./aftoryctl install     # ładuje obrazy, startuje, czeka na zdrowie wszystkich usług
./aftoryctl create-tenant acme "Acme Software" Anna Nowak anna.nowak@acme.example       # wypisuje jednorazowe zaproszenie pierwszego administratora
```

Zaproszenie otwiera się pod adresem Aftory (`https://…/invite#token=…`), administrator ustawia hasło albo loguje się przez OIDC i dołącza. Operator platformy nie staje się członkiem organizacji (docs/17). Dalsze osoby zaprasza administrator w UI.

`.env` zawiera hasła bazy, sekret szyfrujący klucze data protection i sekret klienta OIDC: tryb 600, nie do repozytorium ani zgłoszeń. **Skopiuj `.env` w bezpieczne miejsce osobno od kopii bazy.** Kopia bazy zawiera klucze data protection tylko zaszyfrowane (`AFTORY_DATA_PROTECTION_KEY`), więc sama nie wystarcza do podrobienia sesji; bez `.env` odtworzona instancja kończy sesje, hasła kont w Aftory przestają działać (nowe ustawia się linkiem z `aftoryctl password-link`), a klucze API integracji trzeba wpisać od nowa.

Role bazy (PSCP-059, docs/17 §2a): `POSTGRES_USER` jest właścicielem schematu i używa go tylko `migrate`. API łączy się jako `aftory_api`, worker jako `aftory_worker`. `migrate` przy każdym starcie zakłada te role albo ustawia im hasła z `.env` (`AFTORY_DB_API_PASSWORD`, `AFTORY_DB_WORKER_PASSWORD`), więc zmiana hasła to nowa wartość w `.env` i `aftoryctl up`. Na każdej tabeli danych organizacji działa RLS. Gdyby API łączyło się właścicielem albo superuserem, `/health/ready` jest niezdrowe, a worker nie pracuje: instalacja i aktualizacja zatrzymują się z przyczyną w logach.

## 5. Codzienna eksploatacja

| Polecenie | Co robi |
|---|---|
| `aftoryctl status` | Kontenery ze stanem zdrowia i alarmy `operations` (kod 0/1/2, docs/48 §2). Do crona albo monitoringu. |
| `aftoryctl backup` | Kopia do `AFTORY_BACKUP_DIR` (domyślnie `./backups`), szyfrowana gpg przy `AFTORY_BACKUP_GPG_RECIPIENT`. Harmonogram: cron albo timer systemd, np. `15 2 * * * cd /opt/aftory && ./aftoryctl backup`. Kopie przenosić poza maszynę. |
| `aftoryctl restore <kopia> --yes` | Zastępuje dane kopią i porównuje liczby z zapisanymi przy kopii. |
| `aftoryctl verify`, `aftoryctl operations` | Spójność i alarmy (docs/48). |
| `aftoryctl smoke` | Smoke test instalacji: zdrowie, gotowość przez nginx, 401 bez logowania, HSTS i ważność certyfikatu, verify, alarmy, wiek ostatniej kopii (docs/50 §3). |
| `aftoryctl demo prepare <katalog>`, `aftoryctl demo send` | Syntetyczny zestaw demo do próby onboardingu (docs/50 §4). |
| `aftoryctl purge-tenant <slug>` | Kopia, potem usunięcie organizacji z całą historią i dokumentami (docs/50 §5). |
| `aftoryctl logs [usługa]`, `up`, `down` | Logi (JSON, rotacja 5 × 20 MB na usługę), start i zatrzymanie. Dane zostają w wolumenach `db-data` i `raw-data`. |

**Więcej workerów.** `AFTORY_WORKERS=2` w `.env` i `aftoryctl up` uruchamia drugi kontener workera; kolejki i oceny są na to przygotowane (docs/48 §5). Pomaga tylko wtedy, gdy baza ma wolny procesor: kiedy dodać drugi, a kiedy najpierw rzadszy heartbeat albo mocniejsza maszyna, mówi pomiar w docs/48 §6. `aftoryctl status` i healthcheck obejmują każdy kontener workera.

**Dependency-Track i Jira (PSCP-115).** Organizacja może połączyć się tylko z adresem, który dopuści operator: `AFTORY_DEPENDENCY_TRACK_URL_1/_2` i `AFTORY_JIRA_URL_1/_2` w `.env`. Wcześniej `compose.yaml` nie przekazywał tych ustawień, więc w instalacji z paczki obu integracji nie dało się włączyć. Kolejne adresy: `DependencyTrack__AllowedBaseUrls__2` w `advanced.env`.

**`advanced.env` (PSCP-115).** Opcjonalny plik operatora obok `.env`, wczytywany przez `api` i `worker`: ustawienia aplikacji bez nazwy w `.env`, na przykład `Retention__CompactAfterDays` albo `Operations__OutboxLag`. Wartość z `.env` ma pierwszeństwo. Aktualizacja go nie rusza.

**Powiadomienia webhook.** Organizacje mogą wysyłać alarmy, wygasające wyniki i informację o nowych raportach na Slacka, Teams albo do własnego odbiorcy, ale tylko do hostów z `AFTORY_WEBHOOK_HOSTS` w `.env` (po przecinku: `host`, `host:port`, `*.domena`; domyślnie pusto, czyli wyłączone). Wiadomości linkują do `AFTORY_PUBLIC_URL`. Zwykły http tylko z `AFTORY_WEBHOOK_ALLOW_HTTP=true`. Zmiana działa po `aftoryctl up`. Ruch wychodzi z kontenera workera; zapora musi go przepuścić do tych samych hostów (docs/55 §4).

**Formularz zgłoszeń podatności.** `AFTORY_PUBLIC_REPORT_FORM=true` pozwala Administratorom organizacji włączyć formularz dla osób bez konta (docs/81 §4); domyślnie `false`. Ustaw poprawny `AFTORY_PUBLIC_URL`, bo z niego powstaje adres formularza. Jeśli aplikacja ma zostać w sieci wewnętrznej, wypuść na zewnątrz przez swoje proxy tylko `/report/*`, `/assets/*` i `/api/v1/public/*`. Limity na adres liczą się po adresie, który widzi kontener `web`. Za dodatkowym proxy albo NAT jest to jeden adres dla wszystkich, więc limit 5 zgłoszeń na godzinę staje się wspólny; wtedy ogranicz ruch na swoim proxy i podnieś `AFTORY_PUBLIC_REPORTS_PER_HOUR` i `AFTORY_PUBLIC_REPORT_VIEWS_PER_MINUTE`. Zmiana działa po `aftoryctl up`.

**Widok dla klienta.** Klient nie łączy się z Aftory, więc niczego nie trzeba wystawiać. Linki wymagają osobnego portalu na serwerze dostępnym z internetu ([docs/84](84_CUSTOMER_VIEW.md) §6); w `.env` Aftory ustaw wtedy `AFTORY_CUSTOMER_PORTAL_URL` (https) i `AFTORY_CUSTOMER_PORTAL_TOKEN`, a workerowi pozwól na ruch wychodzący do tego jednego adresu. Puste wartości wyłączają linki; zaszyfrowane pliki działają zawsze. Zmiana działa po `aftoryctl up`.

**AI (opcjonalne).** Domyślnie wyłączone (`AFTORY_AI_ENABLED=false`). Lokalny serwer modelu: `AFTORY_AI_LOCAL_*` (docs/72 §2). Usługi zewnętrzne z kontami organizacji: dokładne adresy HTTPS w `AFTORY_AI_EXTERNAL_ENDPOINT_1..3` (np. `https://api.openai.com/v1`, `https://api.anthropic.com`), domyślnie puste, czyli zablokowane; limity `AFTORY_AI_MAX_TASKS_PER_DAY` i `AFTORY_AI_MAX_TOKENS_PER_MONTH`. Organizacja i tak musi wybrać tryb z usługami zewnętrznymi, ustawić limit tokenów i zgodzić się na kategorie danych (docs/73). Aftory nie zakłada kont ani nie kupuje usług. Zmiana działa po `aftoryctl up`; ruch wychodzi z kontenera workera.

**Ustawienia bazy.** `db` startuje z `postgres/aftory.conf` (pamięć, SSD, WAL, autovacuum, bez JIT, log wolnych zapytań; docs/48 §5a), dobranym do maszyny z §2. Inna ilość RAM: `shared_buffers` około ćwierć RAM, `effective_cache_size` około połowy, wpisane do `postgres/local.conf`, potem `docker compose restart db` w katalogu instalacji. Trwałość zapisów (`fsync`, `synchronous_commit`) zostaje domyślna i nie należy jej wyłączać.

Zdrowie: `api` (gotowość bazy), `worker` (pętla główna dotknęła pliku w ostatnich 5 minutach, `Worker:AliveSeconds`), `web` (przez nginx do API), `db` (`pg_isready`). Docker restartuje usługę po awarii (`restart: unless-stopped`). Wszystkie kontenery, także baza, mają system plików tylko do odczytu, pracują bez roota i bez uprawnień (`cap_drop: ALL`, `no-new-privileges`). Port bazy nie jest publikowany.

## 6. Aktualizacja i cofnięcie

```bash
tar -xzf aftory-0.2.0.tar.gz -C /tmp
cd /opt/aftory && ./aftoryctl upgrade /tmp/aftory-0.2.0
```

Kolejność: sprawdzenie sum nowej paczki i załadowanie obrazów, **kopia** bieżących danych, odłożenie bieżących plików i `.env` do `.previous/`, nowe pliki, `AFTORY_VERSION` w `.env`, migracje (usługa `migrate`), start, czekanie na zdrowie, `verify`. Ustawienia w `.env` i `postgres/local.conf` zostają; `postgres/aftory.conf` przychodzi z nowej wersji. Brakujące sekrety (hasła ról bazy, klucz data protection przy przejściu na wersję z PSCP-059) `aftoryctl` generuje sam przed kopią; pozostałe nowe ustawienia z `.env.example` nowej wersji dopisuje się ręcznie według jej notatek.

Gdy cokolwiek po kopii się nie uda, `aftoryctl` cofa sam: zatrzymuje nową wersję, przywraca pliki i `.env`, **odtwarza dane z kopii zrobionej na początku** (migracje idą tylko do przodu, więc stara wersja nie może pracować na nowszym schemacie) i startuje poprzednią wersję. Później, np. gdy błąd wyjdzie po godzinie pracy, to samo robi `aftoryctl rollback --yes`; dane zapisane od początku aktualizacji są wtedy tracone i trzeba to wiedzieć przed decyzją.

## 6a. Wersja i notatki wydania (PSCP-081)

- **Wersja z paczki.** `scripts/release.sh <wersja>` buduje obrazy z tą wersją i commitem (`AFTORY_VERSION`, `AFTORY_REVISION` w `infra/docker/dotnet.Dockerfile`). Tę wersję podaje `/api/v1/system/info` i ekran „Wersja i zmiany”. Kompilacja deweloperska pokazuje wersję z `Directory.Build.props`. Aftory nie sprawdza w internecie, czy jest nowsza wersja.
- **Historia aktualizacji.** Pierwsze `migrate` danej wersji zapisuje ją w `instance_versions` (wersja, commit, czas). Tabela jest tylko do dopisywania; `aftoryctl rollback` odtwarza bazę sprzed aktualizacji, więc nowsza wersja znika z historii razem z danymi.
- **Notatki.** `CHANGELOG.md` w repozytorium: sekcja `## <wersja> (<RRRR-MM-DD>)` albo `## Unreleased`, w niej `### en` i `### pl` z punktami `- `. Plik jest wkompilowany w API (notatki zawsze pasują do działającej kompilacji) i dołączony do paczki. Format sprawdza test jednostkowy; `release.sh` odmawia zbudowania paczki bez datowanej sekcji tej wersji (paczki testowe T-HOST-01: `AFTORY_TEST_BUNDLE=1`). Tekst jest pokazywany jako tekst, nigdy jako HTML.
- **W aplikacji.** Każdy zalogowany widzi „Wersja i zmiany” (`GET /api/v1/system/release-notes`). Po aktualizacji (więcej niż jedna wersja w historii, najnowsza to działająca) administrator dowolnej organizacji widzi nad stroną komunikat z wersją i datą, dopóki go nie zamknie (`POST /api/v1/system/release-notes/seen`, zapamiętane per użytkownik do następnej wersji). Pierwsza instalacja nie pokazuje komunikatu. `aftoryctl upgrade` na końcu wskazuje `CHANGELOG.md`.

## 7. Wydanie (opiekun projektu)

Paczki dla klientów buduje GitHub Actions: `.github/workflows/release.yml` (PSCP-126, ADR-037). Klient pobiera je ze strony Releases repozytorium, bez konta.

1. W `CHANGELOG.md` zamień `## Unreleased` na `## 0.1.0 (RRRR-MM-DD)` (§6a) i scal to do `main`. Po wersjach próbnych (`0.1.0-rc.1`) wersja końcowa przejmuje ich punkty: jedna sekcja `## 0.1.0` zamiast sekcji `-rc`.
2. GitHub → Actions → Release → Run workflow, gałąź `main`, wersja `0.1.0` (próbna: `0.1.0-rc.1`).
3. Po udanym przebiegu przeczytaj podatności bez poprawki (artefakt `image-scan`) i uruchom `scripts/scale.sh` (docs/50 §1).
4. Releases → szkic „Aftory 0.1.0” → przejrzyj tekst i pliki → **Publish release**. Dopiero to pokazuje paczkę klientom i zakłada tag `v0.1.0`.

| Zadanie w workflow | Co robi |
|---|---|
| Version | gałąź i numer (`scripts/release-source.sh`, §7a), sekcja w `CHANGELOG.md`, braki wersji końcowej (niżej) |
| Quality gate | `scripts/check.sh` w całości i `lab/lab.sh e2e`; stąd SBOM w paczce |
| T-HOST-01 | `scripts/host-test.sh`: instalacja, kopia, aktualizacja, awarie (§8) |
| Packages | `scripts/release.sh`: paczka Aftory i paczka portalu klienta (docs/84 §6), sumy, skan obrazów |
| T-HOST-02 | `scripts/first-day/run.sh` na tej samej paczce, którą dostanie klient (§8a) |
| Draft release | podpis pochodzenia i szkic wydania z tekstem z `scripts/release-notes.sh`; wersja z dopiskiem `-rc.1` jest oznaczona jako próbna |

Niepowodzenie dowolnego zadania zatrzymuje wydanie, a szkic nie powstaje. Ponowny przebieg tej samej wersji zastępuje jej szkic razem z ręcznymi zmianami w tekście; opublikowanej wersji nie rusza. **Przebieg próbny:** uruchomienie bez wersji, z dowolnej gałęzi, albo PR zmieniający pakowanie. Robi wszystko oprócz szkicu, a paczki leżą 7 dni przy przebiegu.

**Podpis pochodzenia.** GitHub zapisuje w publicznym rejestrze, z którego commitu i którym workflow zbudowano paczkę. Klient sprawdza to poleceniem z INSTALL.md §4. Czego podpis nie daje: docs/92, ryzyko R2.

**Koszt.** 0 zł: zwykłe runnery są bezpłatne dla publicznych repozytoriów, a GitHub Releases nie ma limitu transferu (plik do 2 GiB). Sprawdzone 2026-12-24 w [cenniku Actions](https://docs.github.com/en/billing/concepts/product-billing/github-actions) i [opisie wydań](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases).

To samo bez GitHuba, na dowolnej maszynie z Linuksem:

```bash
scripts/check.sh                    # bramka; tworzy też SBOM w artifacts/sbom
scripts/release.sh 0.1.0            # dist/aftory-0.1.0.tar.gz i dist/aftory-portal-0.1.0.tar.gz z sumami
scripts/host-test.sh                # T-HOST-01 na dwóch paczkach z bieżącego drzewa (§8)
scripts/first-day/run.sh dist/aftory-0.1.0.tar.gz
```

**Skan obrazów.** `release.sh` za każdym razem pobiera świeże obrazy bazowe, dokłada poprawki pakietów i uruchamia `scripts/image-scan.sh` (Syft i Grype w kontenerach przypiętych sumą SHA-256). Podatność High lub Critical, dla której jest poprawka, zatrzymuje wydanie. Podatności bez poprawki są w `artifacts/image-scan/*.vulnerabilities.json`; trzeba je przeczytać przed publikacją. Pierwszy skan pobiera bazę około 4 GB.

**Czego skrypt pilnuje w wersji końcowej** (bez dopisku `-rc.1` i podobnych): okres wsparcia, adres i strona producenta w [docs/94](94_SECURITY_INFORMATION.md), wspierane wersje w [SECURITY.md](../SECURITY.md) i klucz publiczny właściciela w `LicenseTrust.ThisBuild` ([docs/91](91_LICENSE_KEY.md) §6). Bez nich odmawia. Dla wersji próbnej tylko wypisuje braki. Pozostałe kroki właściciela: [docs/93](93_REPORTING_PROCEDURE.md) §6.

Obrazy mają etykiety OCI z wersją i commitem. Za proxy z inspekcją TLS: `AFTORY_BUILD_CA_FILE=<CA w PEM>`; certyfikat jest używany tylko przy pobieraniu pakietów i nie trafia do obrazów. Obrazy nie są wypychane do żadnego rejestru; paczka zawiera je w całości. Obraz `aftory/*` z rejestru wymaga tylko zmiany `AFTORY_IMAGE_PREFIX`.

## 7a. Sama poprawka, bez nowych funkcji (PSCP-135)

Po wydaniu `main` idzie dalej, więc pilna poprawka do `0.1.0` powstaje na osobnej gałęzi `release/0.1`, założonej od tagu. Kontrole i szkic są te same co w §7. Zakres to poprawki błędów i bezpieczeństwa; nowe funkcje czekają na wersję z `main`.

1. Załóż gałąź, tylko przy pierwszej poprawce tej wersji:

   ```bash
   git fetch origin --tags
   git push origin v0.1.0^{commit}:refs/heads/release/0.1
   ```

2. Zrób gałąź zadania od `release/0.1`, nie od `main`. Dodaj poprawkę z testem i sekcję `## 0.1.1 (RRRR-MM-DD)` w `CHANGELOG.md`. PR kieruj do `release/0.1`.
3. GitHub → Actions → Release → Run workflow, gałąź `release/0.1`, wersja `0.1.1`. Zadanie Version wypisuje zmiany od poprzedniej wersji; przeczytaj tę listę.
4. Opublikuj szkic jak w §7. Gdy wyższa wersja jest już wydana, odznacz „Set as the latest release”; przypomina o tym podsumowanie przebiegu.
5. Tego samego dnia przenieś poprawkę do `main`: PR z `release/0.1` do `main`, scalony przez **merge commit**, nie squash. W `CHANGELOG.md` zostają obie części: `## Unreleased` na górze, pod nią `## 0.1.1`.

| Co sprawdza `scripts/release-source.sh` | Dlaczego |
|---|---|
| Z `release/0.1` wychodzą tylko wersje `0.1.x`, wyższe od wydanych | numer mówi klientowi, że to poprawka |
| Gałąź zawiera ostatnie wydane `0.1.x` | nowa poprawka nie gubi poprzedniej |
| Na gałęzi nie ma zmian, które weszły do `main` po tym wydaniu | także gdy przyszły z gałęzią poprawki założoną od `main` |
| Z `main` nie wyjdzie `0.1.x`, odkąd istnieje `release/0.1` | następna wersja z `main` to `0.2.0` |
| Wersja z `main` zawiera wszystkie wydane wersje końcowe | aktualizacja do `0.2.0` nie przywraca naprawionej podatności; stąd merge commit w kroku 5 |

Skrypt nie rozpozna funkcji dopisanej lub skopiowanej (`cherry-pick`) na gałąź ręcznie: to ocenia człowiek na liście z kroku 3. Przypadki sprawdza `scripts/release-source.test.sh`, część `scripts/check.sh`.

**Baza danych.** Poprawka nie powinna zmieniać schematu. Gdy musi, ta sama migracja, z tym samym identyfikatorem, trafia do `main`, inaczej aktualizacja do następnej wersji wykona zmianę drugi raz i się nie powiedzie.

**Zależności.** Bramka sprawdza podatności na dzień przebiegu, więc na starszej gałęzi może zatrzymać wydanie z powodu biblioteki, którą `main` już podniósł. Podnieś ją także na gałęzi.

Gałąź `release/x.y` zawiera `release.yml` ze swojego tagu, więc działa to dla wydań zrobionych po scaleniu PSCP-135. Z tagów wcześniejszych workflow odmówi.

## 8. T-HOST-01: przebieg 2026-12-10 (PSCP-059, PSCP-052)

`scripts/host-test.sh` buduje dwie paczki z bieżącego drzewa (`0.0.1-hosttest.1` i `.2`) i trzecią, której migracja kończy się błędem, usuwa obrazy z Dockera, żeby pochodziły z paczek, i przechodzi przez instalację jak operator, w osobnym projekcie Compose na portach 127.0.0.1:18080/18443. Wynik: `artifacts/host-test/results.md`.

Maszyna: 4 rdzenie, 16 GB, Ubuntu 24.04, Docker 29.9, Compose 5.7. Paczka 241 MB. Cały przebieg 441 s (bez budowania, równolegle z bramką `check.sh`; 2026-12-09 przed PSCP-059: 366 s). Wynik: **22/22 PASS**. Ponownie z PSCP-052 (commit 37b56c9, dwa nowe kroki: smoke test i usunięcie organizacji): **24/24 PASS**. Z PSCP-082 (dwa nowe kroki: ustawienia `postgres/aftory.conf` w użyciu i drugi worker z `AFTORY_WORKERS=2`): **26/26 PASS**, 547 s. Z PSCP-104 (2026-12-24, obraz `aftory/db` bez roota na systemie plików tylko do odczytu, nginx 1.30; jeden nowy krok): **27/27 PASS**. Z PSCP-115 (cztery nowe kroki: własny urząd certyfikatów, adresy integracji i `advanced.env`, API pod innym adresem, dokumenty przy aktualizacji): **31/31 PASS**. Pierwsze podejście do tej wersji wykryło błąd: po ponownym uruchomieniu API kontener dostał inny adres, a serwer WWW trzymał stary i odpowiadał 502 do własnego restartu. Poprawione w `nginx/nginx.conf` (`upstream` z `resolve`), krok pilnuje tego od teraz.

| Krok | Oczekiwane | Wynik |
|---|---|---|
| Instalacja przed wypełnieniem `.env` | odmowa z instrukcją | PASS |
| `.env` | tryb 600, wygenerowane hasła bazy (właściciel, `aftory_api`, `aftory_worker`) i klucz data protection | PASS |
| Instalacja `.1` | obrazy z paczki, wszystkie usługi zdrowe | PASS, 41 s |
| HTTPS | `/health/ready` 200, nagłówek HSTS | PASS |
| HTTP | 308 na https | PASS |
| `/health/operations` z zewnątrz | 404 | PASS |
| Port bazy | nieopublikowany | PASS |
| Tryb | `Production`, `/api/v1/me` bez sesji 401 | PASS |
| Kontener bazy (PSCP-104) | użytkownik `postgres`, system plików tylko do odczytu, bez `gosu` | PASS |
| Role bazy (PSCP-059) | API połączone jako `aftory_api`, worker jako `aftory_worker`, właściciel nie trzyma połączeń | PASS |
| RLS (PSCP-059) | polityka na każdej tabeli z `tenant_id` | PASS, 53 polityki, 0 tabel bez |
| Klucze data protection (PSCP-059) | w bazie tylko zaszyfrowane | PASS, 2 klucze, 0 jawnych |
| Własny urząd certyfikatów (PSCP-115) | dostawca tożsamości z certyfikatem prywatnego urzędu: bez pliku w `tls/ca` logowanie odrzucone, z plikiem przekierowuje | PASS |
| API pod innym adresem (PSCP-115) | po ponownym uruchomieniu API z nowym adresem serwer WWW sam je znajduje | PASS |
| Adresy integracji i `advanced.env` (PSCP-115) | Dependency-Track, Jira i ustawienie spoza `.env` docierają do API i workera | PASS |
| `create-tenant` | organizacja i jednorazowe zaproszenie | PASS |
| `status` | wszystko zdrowe, alarmy `ok` | PASS |
| Kopia | dump, dokumenty, manifest, katalog 700 | PASS, 5 s |
| Odtworzenie | organizacja dodana po kopii znika, liczby zgodne; `migrate` przywraca granty ról | PASS, 28 s |
| `aftoryctl smoke` (PSCP-052) | wszystkie punkty zaliczone poza certyfikatem testowym ważnym 2 dni (smoke wymaga 14) | PASS: kod 1, jedyny niezaliczony punkt to certyfikat |
| `aftoryctl purge-tenant` (PSCP-052) | bez ponownie wpisanego slugu odmowa; potem kopia, organizacja usunięta, jeden wiersz audytu platformy | PASS |
| Aktualizacja `.1` → `.2` | `.env` bez haseł ról (jak ze starszej wersji): `aftoryctl` je generuje, `migrate` ustawia rolom; kopia, nowe obrazy, zdrowie, `verify`, dane zostają | PASS, 45 s |
| Dokumenty i własne ustawienia (PSCP-115) | aktualizacja wymienia instrukcje, a `advanced.env` i `tls/ca` zostają | PASS |
| Aktualizacja na wersję z błędną migracją | odmowa i samoczynny powrót do `.2` z danymi sprzed próby | PASS, 54 s |
| Awaria workera (SIGKILL) | Docker restartuje, zdrowy | PASS |
| Worker zatrzymany 2 min | alarm `worker_silent`, `operations` kod 2 | PASS |
| Restart bazy | API znów gotowe bez restartu | PASS |
| Pełne zatrzymanie i start | dane w wolumenach zostają | PASS |

Logowanie przez prawdziwego dostawcę OIDC sprawdza T-HOST-02 (§8a). Poza testem: aktualizacja przez migrację schematu (obie wersje testowe mają ten sam schemat; migracje każdej wersji sprawdza bramka na czystej bazie, a niepowodzenie migracji i cofnięcie sprawdza krok z błędną migracją).

## 8a. T-HOST-02: pierwszy dzień klienta (PSCP-116, PSCP-117)

`scripts/first-day/run.sh` instaluje paczkę według [INSTALL.md](../deploy/guide/INSTALL.md) obok prawdziwego Keycloaka, którego certyfikat pochodzi z prywatnego urzędu, i przechodzi w przeglądarce przez §7 tej instrukcji, a potem przez całą kampanię aż do pakietu dowodowego dla klienta. Na końcu opisuje znany problem produktu, zapisuje kanały, wymagania i przejścia, sprawdza, kto może przejść na wydanie z poprawką, tworzy plan dla klienta, porównuje strategie i podejmuje decyzję, która rozpoczyna kampanię (docs/114–116). Wszystko, co robi administrator, dzieje się przez interfejs. Dane syntetyczne, osobny projekt Compose, porty 127.0.0.1:28080/28443/28444; na końcu wszystko jest usuwane. Wynik i zrzuty ekranu: `artifacts/first-day/`. Potrzebuje Playwrighta z Chromium, dlatego nie należy do `check.sh`; uruchamia się go przed wydaniem.

Nazwy przycisków, zakładek i ekranów, których używa test, oraz ścieżki w instrukcjach operatora porównuje z tekstami aplikacji `src/Web/src/i18n/screenNames.test.ts`, w zwykłej bramce. Po zmianie nazwy ekranu trzeba więc poprawić też te miejsca, a nie dopiero przed wydaniem.

Przebieg 2026-12-26, po wyszukiwarkach list, nowym planerze i raportach (PSCP-139–159): **20/20 PASS**.

| Krok | Oczekiwane |
|---|---|
| Zaproszenie | `create-tenant` wypisuje cały adres, bez linii logów |
| Logowanie | Keycloak za prywatnym urzędem certyfikatów (`tls/ca`), zaproszona osoba zostaje administratorem |
| Pierwsze kroki | przegląd wymienia sześć otwartych kroków |
| Role | administrator nadaje sobie rolę menedżera bezpieczeństwa, sesja od razu o niej wie |
| Produkt, baza instalacji | `lab-app`, 13 nowych pozycji z trzech plików CSV |
| Dwa źródła | zakres, aktywacja i token na stronie źródła |
| Dane demo | 14 przyjętych wysyłek (wydania, SBOM, wdrożenia, obserwacje) |
| Oceny | ustalenie pojawia się bez odświeżania strony; jedna osoba tworzy i zatwierdza ocenę; „naprawione” z odwołaniem do dowodu |
| Wynik | A naprawiony, B i C podatne, D nieznany |
| Przegląd po wszystkim | bez listy kroków i bez „Brak danych” |
| Kampania | założona z listy podatności; wydanie docelowe tylko spośród wydań z zatwierdzoną oceną |
| Planer luk w kampanii | czynność z katalogu, plan policzony i zatwierdzony, zadanie trafia do kampanii |
| Komunikat dla klienta | kontakt sprawdzony, wersja zatwierdzona; ta sama wersja nie jest naraz podatna i naprawiona |
| Zamknięcie | trzy wyjątki z powodem i terminem, status „zamknięta z wyjątkami” |
| Pakiet dowodowy | po polsku, HTML i PDF, słowami zamiast kodów |
| Wylogowanie | API odpowiada 401 |

Poza testem: Entra ID i Okta (przepływ OIDC jest ten sam, ale nie był na nich uruchomiony) oraz prawdziwe dane firmy.

## 9. Ograniczenia

- Jeden serwer. Wysoka dostępność, replikacja bazy i drugi worker (docs/48 §5) nie są częścią dystrybucji.
- Certyfikat dostarcza operator; Aftory nie odnawia go sam (ACME wymagałoby usługi zewnętrznej i ruchu przychodzącego z internetu).
- Podpis pochodzenia (§7) sprawdza się przez GitHub CLI z dostępem do internetu, przed przeniesieniem paczki na serwer. `aftoryctl` sprawdza tylko sumy SHA-256.
- Paczka ma około 270 MB, bo zawiera obrazy na instalację offline.
