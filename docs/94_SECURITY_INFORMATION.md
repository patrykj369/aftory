<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 94. Informacje o bezpieczeństwie dla użytkownika / Security information for users (PSCP-104)

[← Procedura zgłoszeń](93_REPORTING_PROCEDURE.md) · [Instalacja](49_SELF_HOSTED.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Polityka bezpieczeństwa](../SECURITY.md) · [Ocena ryzyka](92_RISK_ASSESSMENT.md)

Status: PSCP-104, scalone 2026-12-24. W układzie załącznika II rozporządzenia (UE) 2024/2847. Ten dokument trafia do paczki jako `SECURITY_INFORMATION.md`. Nie jest deklaracją zgodności. / Follows Annex II of Regulation (EU) 2024/2847 and ships in the bundle. It is not a declaration of conformity.

[English below](#english)

## Polski

### 1. Producent i kontakt

Patryk Jabłoński, contact@patrykjablonski.cloud. Tam też należy zgłaszać podatności; zasady są w `SECURITY.md`. Adres pocztowy i strona: **DO UZUPEŁNIENIA przed pierwszym wydaniem**.

### 2. Produkt

Aftory, wersja z pliku `VERSION` w paczce i z ekranu „Wersja i zmiany”. Paczkę rozpoznasz po sumie SHA-256 podanej przy wydaniu.

Aftory jest rejestrem wydań i instalacji Twojego oprogramowania u klientów. Sprawdza, która wersja naprawdę działa, łączy to ze znanymi podatnościami i prowadzi poprawki do końca. Jest przeznaczone do pracy na Twoim serwerze, w sieci wewnętrznej, za Twoim dostawcą tożsamości. Nie wykrywa ataków i nie wykonuje niczego na serwerach klientów.

### 3. Okres wsparcia

Wsparcie trwa co najmniej rok od pierwszego publicznego wydania Aftory. Koniec wsparcia: **DO UZUPEŁNIENIA w dniu wydania** (miesiąc i rok). Tę datę możemy przesunąć na później, nigdy na wcześniej.

W okresie wsparcia dostajesz bezpłatne poprawki bezpieczeństwa, także bez płatnej licencji. Wygasły klucz licencji ich nie blokuje. Poprawki wychodzą do najnowszej wersji, a przejście na nią jest bezpłatne.

### 4. Skąd dowiesz się o poprawce

Aftory samo nie sprawdza, czy jest nowsza wersja, i nie aktualizuje się automatycznie. Dlatego:

- na GitHubie, na stronie repozytorium `patrykj369/aftory`, wybierz Watch, Custom, a potem Releases i Security alerts,
- firmy z licencją dostają też e-mail na adres podany w umowie. Podaj skrzynkę, którą ktoś czyta.

### 5. Bezpieczna instalacja

| Zrób | Dlaczego |
|---|---|
| Sprawdź sumę paczki przed rozpakowaniem | Wykrywa uszkodzoną lub podmienioną kopię |
| Zostaw Aftory w sieci wewnętrznej lub za VPN | Aftory zna listę niezałatanych instalacji. Klienci nie potrzebują do niego dostępu, mają osobny portal albo plik |
| Zostań przy trybie `https`; trybu `http` używaj tylko za własnym proxy TLS | Inaczej sesje i dane są jawne w sieci |
| Włącz MFA u swojego dostawcy tożsamości | Aftory nie ma haseł, więc logowanie jest tak mocne jak u dostawcy |
| Nadawaj najniższą wystarczającą rolę, osobny token dla każdego źródła | Przejęte konto lub token sięga wtedy mniej |
| Szyfruj dysk serwera | Baza i dokumenty leżą na dysku bez szyfrowania po stronie Aftory |
| Ustaw `AFTORY_BACKUP_GPG_RECIPIENT`, trzymaj kopie poza serwerem, a `.env` osobno od nich | Kopia zawiera wszystkie dane, a `.env` klucze do nich |
| Aktualizuj też system, Dockera i proxy | Aftory ich nie aktualizuje |

Domyślnie wyłączone są: AI, webhooki, formularz publiczny, portal klienta, pobieranie danych o podatnościach oraz alarmy e-mail i SMS. Jedyny ruch wychodzący, którego Aftory potrzebuje, prowadzi do Twojego dostawcy tożsamości.

### 6. Kiedy ryzyko rośnie

- Aftory jest dostępne z internetu albo działa w trybie `http` bez proxy.
- Włączasz zewnętrzne AI: wybrane kategorie danych wychodzą do dostawcy, którego wskażesz.
- Wynik „naprawione” traktujesz jako gwarancję. Mówi on tylko o wskazanej podatności, zakresie i czasie obserwacji. Brak danych to „nieznane”, nigdy „bezpieczne”.
- Przekazujesz dalej link lub kod klienta. Kto ma działający link, ten czyta.
- Pomijasz aktualizacje lub używasz wersji po końcu wsparcia.

### 7. Aktualizacja

`aftoryctl upgrade <katalog nowej paczki>` robi kopię, aktualizuje i cofa zmiany, gdy coś się nie uda. Zmiany ustawień, które wpływają na bezpieczeństwo danych, opisują `INSTALL.md` §5 i komentarze w `.env.example`. Po każdej zmianie uruchom `aftoryctl smoke`.

### 8. Wycofanie z użycia i usunięcie danych

Jedna organizacja: `aftoryctl purge-tenant <slug>` (`INSTALL.md` §7). Cała instalacja:

1. Pobierz to, co chcesz zachować, i odwołaj linki klientów. Poczekaj, aż portal potwierdzi.
2. Wyłącz SDK w swoich aplikacjach (`AFTORY_COLLECTOR_DISABLED=true` albo usunięcie pakietu). Bez Aftory działają dalej, ale próbowałyby wysyłać.
3. W katalogu instalacji: `docker compose down --volumes`. **Usuwa to trwale bazę i dokumenty.**
4. Usuń katalog instalacji razem z `.env`, `tls/`, `.previous/` i `backups/`, kopie w innych miejscach oraz obrazy `aftory/*`.
5. Usuń klienta OIDC u dostawcy tożsamości i unieważnij hasła SMTP, tokeny Jira, Dependency-Track i webhooków, których używało Aftory.
6. Na dysku bez szyfrowania skasowane pliki da się czasem odzyskać. Zniszcz klucz szyfrowania dysku albo wymaż dysk według zasad swojej firmy.

Te same kroki, a potem nowa instalacja, przywracają stan początkowy.

### 9. Gdy dołączasz SDK do swojego produktu

SDK kolektora staje się składnikiem Twojego produktu, więc ujmij go w swoim SBOM i ocenie ryzyka. SDK jest domyślnie wyłączone, nie otwiera portu, wysyła tylko pod adres z konfiguracji i nie zatrzymuje aplikacji, gdy Aftory nie odpowiada. Co wysyła i jak je wyłączyć, opisuje [docs/85](https://github.com/patrykj369/aftory/blob/main/docs/85_COLLECTOR_SPEC.md). Token przechowuj w zmiennej środowiskowej, nie w pliku aplikacji.

### 10. SBOM

Katalog `sbom/` w paczce, format CycloneDX: biblioteki Aftory i osobno zawartość każdego obrazu.

## English

### 1. Manufacturer and contact

Patryk Jabłoński, contact@patrykjablonski.cloud. Report vulnerabilities to the same address; `SECURITY.md` has the rules. Postal address and website: **TO BE ADDED before the first release**.

### 2. The product

Aftory, in the version given by the `VERSION` file of the bundle and the "Version and changes" screen. The SHA-256 sum published with the release identifies the bundle.

Aftory is a register of your releases and of the installations your customers run. It checks which version really runs, connects that with known vulnerabilities, and follows fixes to the end. It is meant to run on your server, in your internal network, behind your identity provider. It does not detect attacks and runs nothing on your customers' servers.

### 3. Support period

Support lasts at least one year from the first public release of Aftory. End of support: **TO BE ADDED on the release day** (month and year). We may move this date later, never earlier.

During the support period security fixes are free of charge, also without a paid licence. An expired licence key does not block them. Fixes are made for the newest version, and moving to it is free.

### 4. How you learn about a fix

Aftory does not check for newer versions and does not update itself. Therefore:

- on GitHub, on the page of `patrykj369/aftory`, choose Watch, Custom, then Releases and Security alerts,
- companies with a licence also get an email at the address given in the agreement. Give a mailbox that somebody reads.

### 5. Secure installation

| Do | Why |
|---|---|
| Check the sum of the bundle before you unpack it | It shows a damaged or replaced copy |
| Keep Aftory in the internal network or behind a VPN | Aftory knows which installations are not patched. Customers need no access to it, they have a separate portal or a file |
| Stay with `https` mode; use `http` only behind your own TLS proxy | Otherwise sessions and data travel in clear text |
| Turn on MFA at your identity provider | Aftory has no passwords, so signing in is as strong as your provider |
| Give the lowest role that is enough, and every source its own token | A stolen account or token then reaches less |
| Encrypt the server's disk | Aftory does not encrypt the database and documents on disk |
| Set `AFTORY_BACKUP_GPG_RECIPIENT`, keep backups off the server and `.env` apart from them | A backup holds all data, and `.env` the keys to it |
| Update the system, Docker and your proxy too | Aftory does not update them |

Off by default: AI, webhooks, the public form, the customer portal, downloading vulnerability data, and alerts by email and SMS. The only outgoing traffic Aftory needs goes to your identity provider.

### 6. When the risk grows

- Aftory can be reached from the internet, or runs in `http` mode without a proxy.
- You turn on external AI: the data categories you choose go to the provider you name.
- You take "fixed" as a guarantee. It speaks only about one vulnerability, a scope and a time of observation. Missing data means "unknown", never "safe".
- You pass on a customer link or code. Whoever has a working link can read.
- You skip updates or use a version after its end of support.

### 7. Updating

`aftoryctl upgrade <directory of the new bundle>` makes a backup, updates, and rolls back when something fails. `INSTALL.md` §5 and the comments in `.env.example` describe the settings that affect the security of your data. Run `aftoryctl smoke` after every change.

### 8. Taking Aftory out of use and deleting data

One organisation: `aftoryctl purge-tenant <slug>` (`INSTALL.md` §7). The whole installation:

1. Download what you want to keep and revoke the customer links. Wait until the portal confirms.
2. Turn off the SDK in your applications (`AFTORY_COLLECTOR_DISABLED=true`, or remove the package). They work without Aftory but would keep trying to send.
3. In the installation directory: `docker compose down --volumes`. **This deletes the database and the documents for good.**
4. Delete the installation directory with `.env`, `tls/`, `.previous/` and `backups/`, the copies kept elsewhere, and the `aftory/*` images.
5. Remove the OIDC client at your identity provider and revoke the SMTP passwords and the Jira, Dependency-Track and webhook tokens Aftory used.
6. Deleted files can sometimes be recovered from an unencrypted disk. Destroy the disk encryption key or wipe the disk by your company's rules.

The same steps followed by a new installation bring back the original state.

### 9. When you build the SDK into your product

The collector SDK becomes a component of your product, so include it in your SBOM and risk assessment. It is off by default, opens no port, sends only to the configured address, and does not stop the application when Aftory does not answer. [docs/85](https://github.com/patrykj369/aftory/blob/main/docs/85_COLLECTOR_SPEC.md) says what it sends and how to turn it off. Keep the token in an environment variable, not in an application file.

### 10. SBOM

The `sbom/` directory of the bundle, in CycloneDX: Aftory's libraries and, separately, the contents of every image.
