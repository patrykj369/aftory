<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 84. Widok dla klienta (PSCP-103)

[← Dokumentacja techniczna](83_TECHNICAL_FILE.md) · [Komunikaty do klientów](70_CUSTOMER_NOTICES.md) · [Komunikaty publiczne](82_PUBLIC_ADVISORIES.md) · [VEX](52_VEX.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje: ADR-032](09_DECISIONS_RISKS.md) · [Specyfikacja kolektora →](85_COLLECTOR_SPEC.md)

Status: PSCP-103, zaakceptowane w PR #88 (2026-12-23).

- **AC PSCP-103:** tylko odczyt (§3, §6), zakres jednego klienta (§3), wygasający dostęp i odwołanie (§2, §5), audyt (§5), testy izolacji (§9). Decyzje właściciela, 2026-12-23: link z tajnym kodem bez konta; klient nie ma dostępu do Aftory, bo Aftory stoi w sieci firmy, więc dane trafiają do osobnego portalu albo do pliku.

## 1. Po co i jak

Klient organizacji pyta: co u nas działa, czy dotyczy nas ta podatność, gdzie jest SBOM. Widok odpowiada na te pytania bez wymiany e-maili. Klient pozostaje wpisem w bazie instalacji. Nie staje się organizacją ani użytkownikiem Aftory i niczego nie zapisuje.

```text
sieć firmy                                   internet
Aftory (worker) ── https, tylko wychodząco ──▶ portal klienta ◀── przeglądarka klienta
  szyfruje migawkę                              przechowuje szyfrogram     odszyfrowuje kluczem z linku
```

**Klient nigdy nie łączy się z Aftory.** Aftory nie ma dla niego żadnej ścieżki, a portal nie zna adresu Aftory i nie ma jak do niego zadzwonić. Aftory można więc trzymać w sieci wewnętrznej, bez otwierania portów.

Są dwie drogi:

| Droga | Kiedy | Aktualność | Odwołanie |
|---|---|---|---|
| Link do portalu (§2, §5, §6) | Firma może postawić mały serwer dostępny z internetu | Odświeżany co godzinę | Tak |
| Zaszyfrowany plik HTML (§7) | Firma nie chce niczego wystawiać albo klient nie ma internetu | Stan z chwili utworzenia | Nie |

## 2. Linki

Na stronie klienta jest sekcja **Dostęp dla klienta**. Linki widzi każda rola, tworzy i odwołuje je Administrator albo Security Manager.

| Zasada | Wartość |
|---|---|
| Zakres | Jeden klient |
| Ważność | 7, 30, 90, 180 albo 365 dni, domyślnie 90. Linku bez końca nie ma |
| Pliki | Osobna zgoda na VEX i na SBOM. Przez API oba są domyślnie wyłączone, formularz proponuje VEX |
| Liczba | Do 10 działających linków na klienta, żeby każdy odbiorca mógł mieć własny |
| Adres | `https://<portal>/#<miejsce>.<klucz>`. Pokazany raz |
| Odwołanie | Trwałe. Działa, gdy portal potwierdzi usunięcie, zwykle po kilkunastu sekundach (§5) |
| Archiwizacja klienta | Kończy jego linki. Przywrócenie klienta ich nie wznawia |

Aftory nie wysyła linku. Osoba kopiuje go i przekazuje klientowi sama. **Kto ma działający link, ten czyta widok**, dlatego ekran mówi to przy tworzeniu.

Linki można tworzyć, gdy operator ustawi portal w `.env` Aftory:

| Zmienna | Znaczenie |
|---|---|
| `AFTORY_CUSTOMER_PORTAL_URL` | Publiczny adres portalu, tylko https. Pusty: bez linków, pliki działają |
| `AFTORY_CUSTOMER_PORTAL_TOKEN` | Ten sam sekret co na portalu, co najmniej 32 znaki |
| `AFTORY_CUSTOMER_PORTAL_REFRESH_MINUTES` | Co ile minut wysyłać nową migawkę, domyślnie 60 |

Błędna albo niepełna konfiguracja zatrzymuje start z opisem, zamiast ujawnić się przy pierwszym linku. Istniejące linki prowadzą do adresu z chwili utworzenia, więc przed zmianą adresu portalu trzeba je odwołać i wydać nowe.

**Zobacz, co widzi klient** otwiera ten sam widok dla członków organizacji, przed wydaniem linku. Podaje też, ile zatwierdzonych ocen klient nie zobaczy, bo nie dostał jeszcze informacji o tych podatnościach.

## 3. Co widzi klient

| Część | Zawartość | Ograniczenie |
|---|---|---|
| Instalacje | Identyfikator, produkt, środowisko, wersja, liczba maszyn bez potwierdzenia, wsparcie i jego koniec | Wersja tylko z aktualnego, zweryfikowanego dowodu; inaczej „niepotwierdzona”. Wycofane instalacje pominięte, do 500 na stronie z podaną liczbą wszystkich |
| Komunikaty | Treść wysłana do tego klienta i stan jego instalacji teraz | Tylko komunikat, który serwer poczty przyjął dla kontaktu tego klienta; najnowsza wysłana rewizja; do 50 |
| Znane problemy | Numer, tytuł, objawy i obejście z wysłanego komunikatu oraz stan instalacji tego klienta | Dopiero po wysłaniu komunikatu do tego klienta. Wpływ biznesowy, odnośniki i notatki nigdy nie wychodzą ([docs/114](114_KNOWN_ISSUES.md) §8) |
| Komunikaty publiczne | Tytuł, wersja i odnośnik do opublikowanego advisory | Tylko dla produktów, które klient ma; do 50 |
| Pliki | SBOM i VEX wersji potwierdzonych u klienta | Tylko, gdy link na nie pozwala; razem do 32 MiB, plik ponad to jest wymieniony jako pominięty |

Stan instalacji jest jednym z czterech: podatna, naprawiona, niepodatna, niepotwierdzona. Trzy pierwsze wymagają aktualnego dowodu dla całej instalacji. Częściowe, sprzeczne, przeterminowane i brakujące dane są „niepotwierdzone”, a strona dodaje, że taka instalacja może być podatna.

**Podatność pojawia się dopiero wtedy, gdy klient został o niej poinformowany** wysłanym komunikatem albo opublikowanym advisory. Widok nie może więc wyprzedzić decyzji osoby o ujawnieniu.

Poza widokiem zostają: inni klienci, kontakty, szkice, nazwy maszyn, uzasadnienia ocen, dowody, kampanie, zadania i sprawy CRA.

**VEX dla klienta** zawiera zatwierdzone oceny danej wersji, które mówią „nie dotyczy” albo dotyczą podatności, o której klient już wie. Eksport dla członków organizacji ([docs/52](52_VEX.md)) zawiera wszystkie zatwierdzone oceny, więc te pliki mogą się różnić. Uzasadnienie wpisane przez zespół i odnośniki do dowodów są wewnętrzne, więc plik dostaje stałe, neutralne zdania. Strona mówi, że plik nie jest listą wszystkich znanych podatności. **SBOM** to najnowsza zaimportowana rewizja, bajt w bajt. Zawiera pełną listę składników, dlatego zgoda na niego jest osobna.

## 4. Migawka i szyfrowanie

- Migawka to jeden dokument JSON: widok, pliki i lista plików pominiętych. Powstaje w pamięci i nie jest zapisywana.
- Format to JWE w postaci zwartej (RFC 7516): `alg: dir`, `enc: A256GCM`, `zip: DEF`, losowy 96-bitowy nonce. Klucz to HKDF-SHA256 z sekretu linku (256 losowych bitów) z etykietą `aftory customer view v1`. Zmiana jednego znaku albo inny klucz dają odmowę, nie częściową treść.
- Klucz jest w linku za znakiem `#`. Przeglądarka nie wysyła tej części do żadnego serwera. Strona przenosi ją do pamięci karty i usuwa z paska adresu, a portal pyta tylko o miejsce (128 losowych bitów, bez związku z klientem).
- Aftory przechowuje klucz zaszyfrowany kluczami Data Protection, bo musi nim szyfrować kolejne migawki. Usuwa go, gdy link się kończy.
- Strona otwiera migawkę przez WebCrypto. Przeglądarki udostępniają je tylko pod https, na localhost i w plikach z dysku.
- `version` w dokumencie rośnie, gdy starsza strona mogłaby źle odczytać nowszą migawkę. Taka strona mówi wtedy, że portal trzeba zaktualizować.
- Zapis w C# (`SnapshotSeal`) i odczyt w TypeScript (`viewer/seal.ts`) są sprawdzane na tym samym pliku `contracts/fixtures/customer-view/snapshot.v1.json`.

## 5. Wysyłanie i odwołanie

Worker co 10 sekund sprawdza, które linki wymagają portalu. Kolejką są same linki, więc po dniu bez portalu nie ma czego odtwarzać.

- **Wysłanie:** nowy link od razu, działający po upływie czasu odświeżania. Po błędzie ponownie po 5 minutach.
- **Odwołanie:** link odwołany albo wygasły jest usuwany z portalu, po błędzie ponownie co minutę, aż portal potwierdzi. Do tego czasu ekran pokazuje „odwoływany” i mówi, że link może się jeszcze otwierać. Usunięte miejsce nie przyjmie już migawki, także spóźnionej.
- **Wygaśnięcie:** portal zna datę końca i sam przestaje wydawać migawkę, nawet gdy Aftory nie działa.
- Gdy portal jest nieosiągalny, runda kończy się po jednej próbie, a przyczyna jest widoczna przy każdym linku: `unreachable`, `timeout`, `token`, `not_a_portal`, `too_large`, `closed`, `key_lost`, `http_<kod>`.
- Aftory nie idzie za przekierowaniami. Odpowiedź, która nie pochodzi z portalu, nie liczy się jako wysłanie ani usunięcie.
- Klient widzi datę danych, a po dwóch dobach bez nowej migawki także ostrzeżenie, że są stare.

Audyt: `customer_access.created`, `.published` (pierwsza migawka, z sumą SHA-256), `.revoked`, `.removed` (potwierdzone przez portal), `customer_view.opened` (liczba otwarć podana przez portal, z opóźnieniem do czasu odświeżania), `customer_view.exported` (plik, z sumą SHA-256). Kluczy i kodów w audycie nie ma. **Liczba otwarć pochodzi spoza Aftory**, więc jest wskazówką, nie dowodem.

API, wyłącznie dla członków: `GET` i `POST /customers/{id}/access-links`, `POST /customer-access-links/{id}/revoke`, `GET /customers/{id}/customer-view`, `POST /customers/{id}/customer-view/export`. Kontrakt draft.57.

## 6. Portal klienta: instalacja

Portal to osobny mały kontener (`src/Portal`), bez bazy, bez kodu Aftory i bez zewnętrznych pakietów. Przechowuje zaszyfrowane migawki jako pliki i podaje jedną stronę. Nie zna nazw klientów, nie widzi kluczy i do nikogo nie dzwoni.

Potrzebny jest serwer dostępny z internetu z Dockerem, domena i proxy z certyfikatem TLS.

1. `scripts/release.sh <wersja>` buduje osobną paczkę `aftory-portal-<wersja>.tar.gz`. Rozpakuj ją na serwerze portalu.
2. `docker load -i images/aftory-portal-image-<wersja>.tar`
3. Skopiuj `.env.example` do `.env`, ustaw tryb 600 i wpisz `AFTORY_CUSTOMER_PORTAL_TOKEN` (na przykład z `openssl rand -hex 32`).
4. `docker compose up -d`. Portal słucha na `127.0.0.1:8088`.
5. W swoim proxy skieruj domenę na ten adres, z TLS i nagłówkiem `X-Forwarded-For`. Limit wielkości żądania ustaw na co najmniej 64 MiB.
6. W `.env` Aftory wpisz adres i ten sam token (§2), potem `aftoryctl up`. Worker musi mieć wyjście https do tego jednego adresu.

Ścieżki: `/` (strona), `/snapshots/<miejsce>` (szyfrogram, limit 60 żądań na minutę z jednego adresu), `/publish/<miejsce>` (zapis i usunięcie, tylko z tokenem), `/health/live`. Ścieżkę `/publish/` można w proxy ograniczyć do adresu wyjściowego firmy.

Aktualizacja portalu to nowa paczka i nowa wartość `AFTORY_VERSION`; portal aktualizuj przed Aftory. Kopii zapasowej nie trzeba: pustemu portalowi Aftory wyśle każdy działający link w ciągu godziny. Zmiana tokena: nowa wartość na portalu i w Aftory, linki działają dalej.

## 7. Zaszyfrowany plik

**Zaszyfrowany plik** w tej samej sekcji pobiera jeden plik HTML. Jest to ta sama strona z migawką w środku, więc otwiera się w przeglądarce bez internetu i niczego nie wysyła. Tworzy go Administrator albo Security Manager, także gdy portalu nie ma.

Plik pyta o kod: 24 znaki w grupach po cztery (120 losowych bitów), bez liter łatwych do pomylenia. Aftory pokazuje kod raz i go nie przechowuje. Kod trzeba przekazać inną drogą niż plik, na przykład przez telefon.

Pliku **nie można odwołać ani odświeżyć**. Strona mówi klientowi, z kiedy są dane i że się nie zmienią.

## 8. Czego nie ma i co zostaje ryzykiem

- Kont klientów, logowania firmowego klienta i drugiego składnika. Link przekazany dalej działa u każdego, dopóki nie wygaśnie albo nie zostanie odwołany.
- Odebrania tego, co klient już otworzył albo zapisał. Odwołanie zatrzymuje kolejne otwarcia.
- **Przejęty serwer portalu** nie odczyta migawek, które przechowuje, i nie dostanie się do Aftory. Może jednak podać gościom zmienioną stronę i w ten sposób poznać klucze linków otwieranych później. Może też usunąć migawki albo podać starą. Po włamaniu: odwołać wszystkie linki, postawić portal od nowa z nowym tokenem i wydać nowe linki. Dlatego portal powinien stać osobno i być aktualizowany jak każdy serwer publiczny.
- Kto ma token portalu, może podstawić albo usunąć szyfrogram, ale bez klucza linku nie przygotuje treści, która się otworzy.
- Portal widzi adresy IP gości w chwili żądania. Nie zapisuje ich; logi proxy zależą od jego konfiguracji.
- Wiedzy, kto otworzył link. Osobne linki dla osób to rozróżniają.
- Zapisu przez klienta, powiadomień o nowościach i wysyłki linku przez Aftory.
- Pakietu dowodów ([docs/53](53_EVIDENCE_PACK.md)) i paczki dokumentacji ([docs/83](83_TECHNICAL_FILE.md)). Przekazuje je osoba.
- Stwierdzenia, że instalacja jest bezpieczna. Strona mówi wprost, że pokazuje dane zapisane przez organizację.
- Sprawdzenia w Firefoksie i Safari: strona i plik były otwierane w Chromium. Używają tylko standardowych funkcji przeglądarek (WebCrypto, `DecompressionStream`).

## 9. Testy

- `IntegrationTests/CustomerViewTests`: cała droga z prawdziwym portalem w pamięci. Czterech klientów jednej organizacji; cudze dane nie wychodzą; podatność dopiero po wysłaniu komunikatu; VEX bez treści wewnętrznych; do portalu nie trafia żadna nazwa, podatność ani klucz; wygaśnięcie, odwołanie, archiwizacja i limit linków; awarie portalu i odwołanie, które na niego czeka; plik z kodem.
- `NoCustomerPortalTests`: bez portalu nic nie wychodzi, a dla klienta nie ma żadnej ścieżki w Aftory.
- `CustomerPortalTests`: token, nieznane i błędne miejsca, restart, spóźniona migawka, wygaśnięcie i sprzątanie, limity, nagłówki, brak kodu Aftory w portalu.
- `UnitTests/SnapshotSealTests` i `CustomerAccessRulesTests`, `CrossTenantInventoryTests`, `CrossTenantSweepTests`, przegląd ścieżek z docs/47 §4, test kontraktu.
- `src/Web`: `viewer/seal.test.ts`, `viewer/viewer.test.tsx`, `pages/CustomerView.test.tsx`.
- Ręcznie 2026-12-23: Aftory i portal jako osobne kontenery, prawdziwa przeglądarka (Chromium): link od utworzenia do odwołania, pobranie plików, przeładowanie strony, telefon, plik otwarty bez sieci, odwołanie podczas awarii portalu.
