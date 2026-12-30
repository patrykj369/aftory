<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Instalacja Aftory

Dla osoby, która prowadzi serwer. [English version](INSTALL.md). Codzienna praca i alarmy: [RUNBOOK.pl.md](RUNBOOK.pl.md). Bezpieczne używanie, okres wsparcia i usuwanie danych: [SECURITY_INFORMATION.md](SECURITY_INFORMATION.md).

Aftory działa na Twoim serwerze. Instalacja nie wymaga internetu ani konta u nas.

## 1. Co jest w paczce

`aftory-<wersja>.tar.gz` po rozpakowaniu jest katalogiem instalacji.

| Plik | Co to jest |
|---|---|
| `images/aftory-images-<wersja>.tar` | Obrazy kontenerów: `api`, `worker`, `web` i `db` (PostgreSQL 17 z aktualnymi poprawkami pakietów). Ładowane z tego pliku, bez rejestru |
| `compose.yaml` | Usługi: `db`, `migrate`, `api`, `worker`, `web` |
| `.env.example` | Wszystkie ustawienia z opisem po angielsku. `aftoryctl install` robi z niego `.env` |
| `aftoryctl` | Narzędzie do wszystkiego, co jest w tej instrukcji |
| `backup.sh`, `restore.sh` | Używa ich `aftoryctl` |
| `nginx/`, `postgres/`, `tls/` | Serwer WWW, ustawienia bazy i miejsce na certyfikat |
| `demo/` | Mały zestaw danych syntetycznych do próby (§7) |
| `sbom/` | SBOM bibliotek .NET i strony oraz każdego obrazu, w formacie CycloneDX |
| `CHANGELOG.md`, `LICENSE.md`, `AFTORY_COMMUNITY.md`, `NOTICE.md`, `SECURITY.md`, `VERSION` | Zmiany, licencja, noty, zgłaszanie podatności, wersja |
| `SHA256SUMS` | Sumy kontrolne wszystkich plików. `aftoryctl` sprawdza je przed załadowaniem obrazów |

## 2. Zanim zaczniesz

- **Serwer:** Linux na x86-64 z Docker Engine, wtyczką Compose v2.24 lub nowszą, `bash`, `curl`, `openssl` i `tar`. Docker Desktop i Windows Server nie były sprawdzane.
- **Wielkość:** 4 rdzenie i 16 GB RAM zmierzono przy 1500 węzłach i domyślnym heartbeacie, z zapasem. Baza rośnie o około 1,3 GB na każde 500 tysięcy heartbeatów, zanim stare zostaną skrócone. Użyj dysku SSD.
- **Logowanie:** jeden z tych sposobów albo kilka naraz.
  - *Konta w Aftory*, gdy firma nie ma dostawcy tożsamości. Nic nie trzeba ustawiać: zaproszona osoba sama ustawia hasło, co najmniej 15 znaków.
  - *Dostawca tożsamości* z OpenID Connect, na przykład Entra ID, Keycloak albo Okta. Zarejestruj klienta poufnego z przepływem authorization code i adresem zwrotnym `<AFTORY_PUBLIC_URL>/api/v1/auth/callback`, a dane wpisz w `AFTORY_OIDC_*`. Kont z hasłem wtedy nie ma, chyba że ustawisz `AFTORY_LOCAL_ACCOUNTS=true`.
  - *Domena Windows* (Active Directory). Wpisz w `AFTORY_DOMAIN` jej nazwę DNS, na przykład `firma.local`. Ludzie logują się loginem do Windows, a osoba z kontem w Aftory może je połączyć ze swoim w menu konta, **Hasło i logowanie**. Aftory nie potrzebuje konta technicznego w domenie. Kontroler domeny musi przyjmować LDAPS (port 636) z certyfikatem na swoją nazwę; certyfikat własnego urzędu wgraj do `tls/ca/` (§3).
- **Adres:** nazwa DNS i certyfikat TLS dla niej albo własne proxy z TLS (§3).
- **Ruch wychodzący:** tylko do dostawcy tożsamości albo kontrolerów domeny, jeśli ich używasz. Funkcje opcjonalne potrzebują więcej, co podaje §5.
- **Licencja:** Aftory nie jest bezpłatne dla każdej firmy. `LICENSE.md` mówi, jakie użycie jest bezpłatne dla wszystkich. Pozostałe firmy potrzebują licencji Community (bezpłatna, do 10 aktywnych instalacji, potwierdzana e-mailem: `AFTORY_COMMUNITY.md`) albo płatnej. Kontakt jest w `NOTICE.md`.

## 3. TLS

| `AFTORY_WEB_MODE` | Kiedy | Co zrobić |
|---|---|---|
| `https` (domyślnie) | Aftory samo przyjmuje ruch | Włóż certyfikat do `tls/tls.crt` (pełny łańcuch, najpierw certyfikat serwera), a klucz do `tls/tls.key`. Klucz musi należeć do uid 101 i mieć tryb 600. `aftoryctl install` uruchomiony jako root ustawia to sam, inaczej podaje polecenie. Port 80 przekierowuje na 443 |
| `http` | Za własnym proxy z TLS | Kieruj ruch na `AFTORY_HTTP_PORT` i ustaw nagłówek `X-Forwarded-Proto: https`. Ten port nie może być dostępny z pominięciem proxy: gdy proxy jest na tej samej maszynie, ustaw `AFTORY_BIND_ADDRESS=127.0.0.1` |

**Własny urząd certyfikatów.** Jeśli dostawca tożsamości, Dependency-Track, Jira albo serwer poczty ma certyfikat z urzędu Twojej firmy, włóż certyfikat tego urzędu (PEM, `.crt`) do `tls/ca/` i uruchom `docker compose restart api worker`. Aftory ufa mu wtedy obok publicznych. Sprawdzania certyfikatów nie da się wyłączyć.

Odnowienie certyfikatu: podmień oba pliki w `tls/`, zachowaj właściciela i uruchom `docker compose restart web`. Przy innym `AFTORY_HTTPS_PORT` niż 443 przekierowanie nie działa: użytkownicy otwierają od razu `https://…:<port>`.

## 4. Instalacja

```bash
sha256sum -c aftory-0.1.0.tar.gz.sha256          # suma ze strony, z której pobrano paczkę
tar -xzf aftory-0.1.0.tar.gz && cd aftory-0.1.0  # to będzie katalog instalacji, np. /opt/aftory
./aftoryctl install      # tworzy .env z wygenerowanymi hasłami i podaje, czego jeszcze brakuje
vi .env                  # AFTORY_PUBLIC_URL, a z dostawcą tożsamości także AFTORY_OIDC_AUTHORITY, _CLIENT_ID i _CLIENT_SECRET
cp /ścieżka/cert.pem tls/tls.crt && cp /ścieżka/klucz.pem tls/tls.key
sudo ./aftoryctl install # ładuje obrazy, uruchamia i czeka, aż wszystko będzie zdrowe
./aftoryctl create-tenant acme "Acme Software" Anna Nowak anna.nowak@acme.example   # wypisuje jednorazowe zaproszenie dla tej osoby, pierwszego administratora
```

Administrator otwiera zaproszenie (`https://…/invite#token=…`), ustawia hasło albo loguje się przez dostawcę tożsamości i dołącza. Login inny niż adres e-mail podaje się na końcu polecenia. Resztę osób zaprasza się tak samo w aplikacji: administrator podaje imię, nazwisko, adres i login, a osoba ustawia tylko hasło. Tam też zmienia się role. Administrator nie zatwierdza ocen: do tego służy rola menedżera bezpieczeństwa, którą w małym zespole może mieć ta sama osoba. Założenie organizacji nie daje Ci do niej dostępu.

**Poczta.** Aftory pokazuje każde zaproszenie i każdy link na ekranie. Żeby szły też e-mailem, administrator ustawia skrzynkę w **Ustawienia → Poczta**; zapisze się ona, gdy serwer pocztowy przyjmie wiadomość próbną. Można też ustawić jeden serwer pocztowy dla całej instalacji, `AFTORY_ALERT_SMTP_*` w `.env`. Musi oferować STARTTLS na porcie 587, 25 albo 2525. Microsoft 365 wyłącza logowanie hasłem przez SMTP, więc użyj tam przekaźnika.

**Zgubione hasło.** Administrator wydaje osobie jednorazowy link w **Ustawienia → Członkowie** przyciskiem „Link do nowego hasła”. Gdy hasło zgubi jedyny administrator albo osoba należy do kilku organizacji, link wypisuje `./aftoryctl password-link <e-mail>`. Po pięciu błędnych próbach z rzędu konto czeka od 1 do 15 minut, a po stu trzeba nowego hasła.

**Domena Windows.** Po ustawieniu `AFTORY_DOMAIN` uruchom `./aftoryctl up` i `./aftoryctl domain-check`. Polecenie sprawdza każdy kontroler bez niczyjego hasła i mówi, co jest nie tak: nazwa, połączenie czy certyfikat. Gdy certyfikat jest tylko na nazwę serwera, wypisz serwery w `AFTORY_DOMAIN_CONTROLLERS`. Sam login do Windows nie daje dostępu: osoba dołącza zaproszeniem albo dostaje role z grupy domenowej w **Ustawienia → Członkowie**. Zostaw jednego administratora z hasłem w Aftory na dzień, w którym domena nie odpowie.

**Skąd pochodzi paczka.** Suma kontrolna mówi, że plik pobrał się w całości. Żeby sprawdzić też, że paczka powstała z repozytorium Aftory, przed rozpakowaniem uruchom na komputerze z internetem i [GitHub CLI](https://cli.github.com):

```bash
gh attestation verify aftory-0.1.0.tar.gz --repo patrykj369/aftory --signer-workflow patrykj369/aftory/.github/workflows/release.yml
```

**Kopię `.env` trzymaj w bezpiecznym miejscu, osobno od kopii bazy.** Zawiera hasła bazy, sekret klienta OIDC i `AFTORY_DATA_PROTECTION_KEY`. Bez tego klucza odtworzone Aftory kończy wszystkie sesje, hasła kont w Aftory przestają działać (nowe ustawia się linkiem jak wyżej), a klucze API integracji trzeba wpisać od nowa. Nigdy nie wkładaj `.env` do repozytorium ani do zgłoszenia.

API i worker łączą się z bazą na osobnych kontach, które nie czytają danych poza granicami organizacji. Żeby zmienić ich hasła, wpisz nowe w `.env` (`AFTORY_DB_API_PASSWORD`, `AFTORY_DB_WORKER_PASSWORD`) i uruchom `./aftoryctl up`.

Na koniec uruchom `./aftoryctl smoke` (§7) i ustaw codzienne kopie ([RUNBOOK.pl.md](RUNBOOK.pl.md) §3).

## 5. Funkcje opcjonalne

Wszystkie są wyłączone, dopóki nie ustawisz ich w `.env`. Każde ustawienie jest opisane w pliku. Zmiana działa po `./aftoryctl up`.

| Funkcja | Ustawienia | Ruch do przepuszczenia |
|---|---|---|
| Dependency-Track i Jira | Adresy w `AFTORY_DEPENDENCY_TRACK_URL_1` i `_2` oraz `AFTORY_JIRA_URL_1` i `_2`. Potem administrator organizacji łączy się w **Ustawienia → Integracje** | `api` i worker do tych serwerów |
| Śledzenie publicznych advisory (OSV, NVD, Microsoft, CISA KEV) | `AFTORY_ADVISORY_*` | Worker do hostów z `AFTORY_ADVISORY_HOSTS`. Nic o Twoich produktach nie wychodzi. Bez internetu użyj lokalnej kopii plików |
| Poczta całej instalacji i alerty SMS-em | `AFTORY_ALERT_SMTP_*`, `AFTORY_MAIL_ALLOWED_HOSTS`, `AFTORY_ALERT_SMS_*` | `api` i worker do serwera poczty i bramki SMS |
| Komunikaty do klientów | `AFTORY_COMMS_*`, ten sam serwer poczty | Jak wyżej. Nic nie wychodzi bez akceptacji osoby |
| Wiadomości na Slacka, Teams albo do własnego odbiorcy | `AFTORY_WEBHOOK_HOSTS` | Worker do tych hostów |
| Publiczny formularz zgłoszeń podatności | `AFTORY_PUBLIC_REPORT_FORM=true` | Osoby z zewnątrz muszą dojść do `/report/*`, `/assets/*` i `/api/v1/public/*`, i do niczego więcej |
| Strona, na której klient widzi swoje dane | `AFTORY_CUSTOMER_PORTAL_*` | Worker do portalu na osobnym małym serwerze. Klienci nigdy nie łączą się z Aftory. Instrukcja jest w paczce `aftory-portal-<wersja>` |
| AI | `AFTORY_AI_*` | Worker do Twojego serwera modelu albo do adresów z listy |

**Publiczny formularz za kolejnym proxy.** Limit 5 zgłoszeń na godzinę liczy się dla adresu, który widzi kontener `web`. Za Twoim proxy albo NAT jest to jeden adres dla wszystkich: ogranicz ruch tam i podnieś `AFTORY_PUBLIC_REPORTS_PER_HOUR` oraz `AFTORY_PUBLIC_REPORT_VIEWS_PER_MINUTE`.

**Logowanie za kolejnym proxy.** Limit prób hasła (`AFTORY_PASSWORD_ATTEMPTS_PER_MINUTE`, domyślnie 30) też liczy się dla adresu. Za Twoim proxy dzielą go wszyscy: w większej firmie go podnieś, żeby pomyłki jednej osoby nie zatrzymywały innych.

**AI.** Aftory działa w pełni bez niego. Ty decydujesz, co jest możliwe na tym serwerze, a każda organizacja wybiera potem sama. Dla modelu na własnej maszynie ustaw `AFTORY_AI_LOCAL_*` i jego sieć (`AFTORY_AI_LOCAL_NETWORKS`). Usługi zewnętrzne działają tylko pod adresami z `AFTORY_AI_EXTERNAL_ENDPOINT_1` do `_3`, z kluczem organizacji, miesięcznym limitem i jej zgodą na wysyłane kategorie danych.

**Ustawienia, których nie ma w `.env`,** wpisz do `advanced.env` ([RUNBOOK.pl.md](RUNBOOK.pl.md) §5).

## 6. Aktualizacja i powrót

```bash
tar -xzf aftory-0.2.0.tar.gz -C /tmp
cd /opt/aftory && ./aftoryctl upgrade /tmp/aftory-0.2.0
```

`aftoryctl` sprawdza nową paczkę, **robi kopię**, odkłada bieżące pliki do `.previous/`, uruchamia nową wersję i sprawdza dane. Twoje `.env`, `advanced.env`, certyfikaty i `postgres/local.conf` zostają bez zmian. Nowe hasła i klucze powstają same. Inne nowe ustawienia mają bezpieczne wartości domyślne: porównaj swój `.env` z nowym `.env.example`.

- **Gdy coś się nie uda po zrobieniu kopii, `aftoryctl` sam wraca** do poprzedniej wersji i jej danych.
- **Gdy problem wyjdzie później,** uruchom `./aftoryctl rollback --yes`. Wszystko, co zapisano od aktualizacji, przepada, bo starsza wersja nie działa z nowszą bazą.

Aftory nie szuka nowych wersji w internecie. Obserwuj miejsce, z którego je pobrano. Po aktualizacji administratorzy widzą zmiany w **Ustawienia → Wersja i zmiany**.

## 7. Sprawdzenie, próba, usunięcie

### Smoke test

`./aftoryctl smoke` po instalacji i po każdej aktualizacji. Kod wyjścia to liczba niezaliczonych punktów.

| Punkt | Co znaczy |
|---|---|
| `api`, `worker` i `web` zdrowe | Kontenery działają i odpowiadają |
| Gotowość przez kontener web | Droga od serwera WWW do bazy działa |
| API odmawia bez logowania | Logowanie jest wymagane |
| HSTS i certyfikat ważny jeszcze 14 dni | Tylko w trybie `https` |
| Verify | Schemat bazy, ochrona historii i zapisane dokumenty są spójne |
| Alarmy | Nic z [RUNBOOK.pl.md](RUNBOOK.pl.md) §2 nie wymaga uwagi |
| Kopia młodsza niż 26 godzin | Kopie naprawdę się wykonują |

Raz sprawdź ręcznie: logowanie, przyjęcie zaproszenia, wylogowanie oraz to, że konto bez zaproszenia nie widzi danych.

### Próba na danych syntetycznych

Demo ma trzy buildy małej aplikacji, w tym dwa z podatną biblioteką, i czterech klientów z pięcioma serwerami. Użyj do niego osobnej organizacji.

1. `./aftoryctl create-tenant demo "Demo" <imię> <nazwisko> <e-mail>` ze swoimi danymi, potem otwórz link i przyjmij zaproszenie. W **Ustawienia → Członkowie** nadaj sobie przez **Zmień dostęp** także rolę menedżera bezpieczeństwa: tylko ona zatwierdza oceny.
2. **Produkty:** dodaj produkt o identyfikatorze `lab-app`.
3. `./aftoryctl demo prepare ./demo-out`, potem zaimportuj trzy pliki CSV w **Instalacje**.
4. **Ustawienia → Integracje:** dodaj dwa źródła: „Demo pipeline” (typ Pipeline, dane Pipeline) i „Demo collector” (typ Kolektor, dane Pomiar działającej wersji). Na stronie każdego zaznacz w Zakresie instalacje klientów A, B i C (jedno źródło obejmuje najwyżej 1000 instalacji i serwerów, dla pozostałych dodaj kolejne), w Stanie naciśnij Aktywuj, a w Podłączeniu wydaj poświadczenie. D celowo zostaje bez źródła. Skopiuj oba tokeny.
5. `./aftoryctl demo send` pyta o oba tokeny i ich nie zapisuje. Jeśli certyfikat pochodzi z urzędu, którego ten komputer nie zna: `AFTORY_DEMO_CACERT=tls/ca/<plik>.crt ./aftoryctl demo send`.
6. W wydaniach b101 i b103 zaimportuj `demo/findings/lab-app-b101.json` i `lab-app-b103.json`.
7. Oceń GHSA-5crp-9r3c-p9vr i zatwierdź każdą ocenę: b101 i b103 podatne, b102 naprawione. Dla b102 żaden skaner nic nie zgłasza, więc wpisz identyfikator w **Oceń podatność spoza listy**. „Naprawione” wymaga odwołania do dowodu, np. „SBOM rewizja 1, Newtonsoft.Json 13.0.1”.
8. **Podatności:** sprawdź GHSA-5crp-9r3c-p9vr.

Wynik: A jest naprawiony. B jest podatny, bo na jednym z dwóch serwerów nadal działa stary build. C jest podatny, choć zgłosił numer naprawionej wersji, bo działa tam inny plik. D jest nieznany, nigdy „niepodatny”, bo nic stamtąd nie raportuje. Od tego miejsca można otworzyć kampanię i zobaczyć, których dowodów brakuje.

Obserwacje działającego kodu są ważne 24 godziny, więc następnego dnia demo pokaże nieaktualne dowody. Tak ma być.

### Usunięcie organizacji

1. Wyeksportuj, co trzeba zachować, i odwołaj linki dane klientom. Poczekaj, aż każdy będzie pokazany jako odwołany: później Aftory już tego nie zrobi.
2. `./aftoryctl purge-tenant <slug>` pyta o slug jeszcze raz, robi kopię i usuwa **wszystkie** dane organizacji, także historię i dokumenty.
3. Starsze kopie nadal zawierają tę organizację. Usuń je albo pozwól im wygasnąć według własnych zasad. Kopia z kroku 2 jest jedyną drogą powrotu.

Całe Aftory usuwa `docker compose down --volumes` w katalogu instalacji, a potem usunięcie katalogu i kopii. **To kasuje wszystkie dane.**

## 8. Ograniczenia

- Jeden serwer. Nie ma wysokiej dostępności ani replikacji bazy.
- Certyfikat odnawiasz samodzielnie.
- Paczka nie ma jeszcze podpisu kryptograficznego. Porównaj sumę SHA-256 z podaną na stronie pobierania.
