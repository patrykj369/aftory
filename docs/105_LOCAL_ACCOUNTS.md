<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 105. Konta w Aftory i domena Windows (PSCP-155, PSCP-156, PSCP-159)

[← Uprawnienia do produktów](104_PRODUCT_PERMISSIONS.md) · [Tożsamość i organizacje](17_IDENTITY_TENANCY.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje, ADR-039](09_DECISIONS_RISKS.md)

Decyzja właściciela z 2026-12-26: mniejsze firmy nie mają dostawcy tożsamości, więc potrzebują kont lokalnych. Konto w Aftory to login i hasło trzymane w bazie tej instalacji. Nie trzeba do niego drugiego serwera.

## 1. Kiedy działają

| Ustawienia operatora | Ekran logowania |
|---|---|
| Brak dostawcy OIDC, `AFTORY_LOCAL_ACCOUNTS` puste (domyślnie) | Tylko konta w Aftory |
| Dostawca OIDC, `AFTORY_LOCAL_ACCOUNTS` puste | Tylko dostawca |
| Dostawca OIDC i `AFTORY_LOCAL_ACCOUNTS=true` | Oba sposoby |
| `AFTORY_LOCAL_ACCOUNTS=false` | Bez haseł w Aftory |

Dodanie dostawcy wyłącza więc hasła samo, żeby nie zostało drugie, słabiej pilnowane wejście. Wyłączenie kończy też otwarte sesje założone hasłem.

## 2. Co robi człowiek

1. **Pierwszy administrator.** Operator serwera uruchamia `aftoryctl create-tenant <slug> <nazwa> <imię> <nazwisko> <e-mail> [login]` i przekazuje link. Osoba ustawia hasło i od razu jest w organizacji. Gdy operator nie poda osoby, przedstawia się ona sama.
2. **Kolejne osoby (PSCP-159).** Administrator podaje w **Ustawienia → Członkowie** imię, nazwisko, e-mail, login i role. Zaproszona osoba widzi swoje dane i **ustawia tylko hasło**, więc nazwiska i loginy są takie, jak ustaliła je firma. Konta nie da się założyć bez ważnego zaproszenia.
3. **Zmiana hasła.** Menu konta → **Zmień hasło**. Pozostałe sesje tej osoby się kończą.
4. **Zgubione hasło.** Administrator wydaje jednorazowy link, ważny 24 godziny. Do czasu użycia działa stare hasło. Gdy hasło zgubi jedyny administrator, link wypisuje operator: `aftoryctl password-link <e-mail>`.

Każdy z tych linków jest na ekranie, a gdy poczta jest ustawiona, idzie też e-mailem do osoby ([docs/106](106_MAIL.md)).

### Zaproszenie dla konkretnej osoby

| Kwestia | Zasada |
|---|---|
| Login | Adres e-mail, jeśli administrator nie poda innego. Inny ma od 2 do 64 znaków: `a-z`, `0-9`, kropka, łącznik, podkreślenie. Wielkość liter bez znaczenia. Jeden login na całą instalację |
| Logowanie | Loginem albo adresem e-mail. Gdy ten sam adres mają dwa konta, działa tylko login |
| Login ma już konto | Administrator widzi to przy linku, a osoba loguje się swoim hasłem i dołącza. Jej dane się nie zmieniają |
| Login zajęty w tej organizacji albo czeka na niego zaproszenie | Odmowa z wyjaśnieniem |
| Zaproszenie na liście | Zostaje także po wygaśnięciu. **Nowy link** unieważnia poprzedni, **Wycofaj** usuwa zaproszenie i dane osoby |
| Po przyjęciu | Dane osoby znikają z zaproszenia i zostają przy jej koncie |
| Ktoś zalogowany otwiera cudzy link | Aftory pyta, zamiast zużyć zaproszenie. Dotyczy to zwłaszcza administratora, który chce link sprawdzić |
| Logowanie przez OIDC albo domenę Windows | Osoba przyjmuje zaproszenie kontem firmowym. Aftory nie porównuje jego adresu z zaproszeniem, bo adresy w tych systemach bywają inne; link jest dowodem |

## 3. Zasady haseł

Według [NIST SP 800-63B-4](https://pages.nist.gov/800-63-4/sp800-63b.html), bo hasło jest tu jedynym składnikiem:

- co najmniej 15 znaków, najwyżej 256, spacje i polskie litery dozwolone,
- bez wymogu cyfr, wielkich liter i znaków specjalnych, bez okresowej zmiany,
- odmowa haseł oczywistych: popularne słowa, powtórzenia, ciągi z klawiatury, własny e-mail i nazwa. Lista jest krótka i własna; nie jest to baza haseł z wycieków.

## 4. Jak są chronione

| Kwestia | Rozwiązanie |
|---|---|
| Zapis hasła | PBKDF2-HMAC-SHA256, 600 000 rund ([OWASP](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html)), osobna sól; wynik zaszyfrowany kluczem data protection, którego sekret leży poza bazą |
| Błędne próby | Od 5. z rzędu przerwa 1, 2, 4, 8, a potem 15 minut. Po 100 konto wymaga nowego hasła. Do tego limit prób na adres (`AFTORY_PASSWORD_ATTEMPTS_PER_MINUTE`, domyślnie 30) |
| Zgadywanie kont | Jedna odpowiedź na zły login, złe hasło i blokadę. Blokadę widzi administrator na liście członków |
| Sesja | Ta sama co przy OIDC (docs/17). Nowe hasło kończy pozostałe sesje przy ich następnym żądaniu |
| Osoba w kilku organizacjach | Administrator jednej z nich nie wyda linku do hasła, bo przejąłby dostęp do drugiej. Robi to operator serwera |
| Audyt | Założenie konta, zmiana hasła, wydanie i użycie linku, zablokowanie konta. Nigdy hasło ani link |

## 5. Ograniczenia

- Nie ma drugiego składnika (kodu z aplikacji ani klucza). Firma, która go wymaga, loguje się przez swojego dostawcę.
- Utrata `AFTORY_DATA_PROTECTION_KEY` unieważnia hasła. Pierwszy administrator dostaje wtedy link od operatora.
- Ktoś, kto zna e-mail osoby, może ją celowo blokować na najwyżej 15 minut naraz. Po 100 błędach z rzędu potrzebny jest link do nowego hasła.
- Czas odpowiedzi przy włączonej domenie może zdradzić, czy e-mail ma hasło w Aftory: jedno sprawdza Aftory, drugie kontroler domeny.
- Imienia, nazwiska, e-maila i loginu istniejącego konta nie da się jeszcze zmienić na ekranie. Pomyłkę w zaproszeniu poprawia się, wycofując je i tworząc nowe.
- Konto z hasłem i konto tej samej osoby u dostawcy OIDC to dwie osobne osoby w Aftory.

## 6. Domena Windows (PSCP-156)

Decyzja właściciela z 2026-12-26: konto lokalne ma dać się połączyć z kontem domenowym. Operator wpisuje `AFTORY_DOMAIN` (na przykład `firma.local`), opcjonalnie `AFTORY_DOMAIN_CONTROLLERS`.

| Kto | Co się dzieje |
|---|---|
| Osoba z kontem w Aftory | W menu konta, **Hasło i logowanie**, podaje login i hasło do Windows oraz obecne hasło do Aftory. Hasło w Aftory znika, dotychczasowy login dalej działa, role i historia zostają |
| Osoba z zaproszeniem | Wybiera „Mam konto w Aftory albo login do Windows” i dołącza kontem domenowym, bez nowego hasła |
| Osoba z grupy domenowej | Dostaje role z reguły w **Ustawienia → Członkowie**, tak jak przy dostawcy OIDC (docs/17 §2b). Liczą się też grupy w grupach |
| Osoba bez zaproszenia i grupy | Loguje się, ale nie widzi żadnej organizacji |

**Jak Aftory sprawdza hasło.** Łączy się z kontrolerem przez LDAPS, loguje się jako ta osoba, pyta kontroler, kto jest zalogowany, czyta jej wpis i grupy, rozłącza się i zapomina hasło. Nie ma konta technicznego ani zapisanego hasła do domeny. Połączenia bez TLS nie da się ustawić.

| Kwestia | Rozwiązanie |
|---|---|
| Tożsamość | `objectGUID`, a nie nazwa. Nowa osoba z nazwą po kimś innym nie wejdzie na cudze konto; zmiana nazwiska niczego nie psuje |
| Który z dwóch systemów | Login z hasłem w Aftory jest sprawdzany tylko w Aftory i nigdy nie idzie do domeny. Każdy inny idzie do domeny |
| Blokady w Windows | Najwyżej 4 próby na login w 15 minut. Krótki login i ten z adresem to dwa loginy jednej osoby: po jej pierwszym udanym logowaniu liczą się razem, wcześniej dają najwyżej 8, mniej niż typowe 10 w zasadach domeny. Zgadywanie przez Aftory nie zablokuje więc komuś Windows |
| Zaufana domena | Konto z innej domeny o tej samej krótkiej nazwie jest odrzucane |
| Odejście z firmy | Wyłączone konto domenowe nie zaloguje się. Otwarta sesja trwa najwyżej 12 godzin; natychmiast kończy dostęp „Odbierz dostęp” |
| Kontroler nie odpowiada | Aftory próbuje następnego. Gdy nie odpowie żaden, mówi to wprost i nie liczy tego jako złego hasła |
| Powrót do hasła w Aftory | Osoba sama, hasłem do Windows, albo operator: `aftoryctl password-link <e-mail>`. Role z grup wtedy znikają |

## 7. Ograniczenia domeny

- Jedna domena na instalację. Zaufane domeny i cały las nie działają.
- Bez logowania jednym kliknięciem (Kerberos): login i hasło trzeba wpisać.
- Grupa podstawowa, zwykle „Domain Users”, się nie liczy. Nazwa grupy to `sAMAccountName`, z rozróżnieniem wielkości liter.
- Hasło wygasłe albo „do zmiany przy następnym logowaniu” trzeba najpierw zmienić w Windows.
- Samo wejście tylko Microsoft Entra ID (bez własnych kontrolerów) idzie przez OIDC, nie tędy.

## 8. Jak sprawdzone

Testy (`DomainAccountTests`, `DomainRulesTests`) używają zastępczego kontrolera, który mówi LDAP przez TLS. Osobno, 2026-12-26, całą drogę (sprawdzenie certyfikatu, logowanie trzema postaciami loginu, grupa w grupie, połączenie konta, reguła grup, rozłączenie) wykonano w przeglądarce na Sambie 4.19 jako kontrolerze domeny zgodnym z Active Directory. **Na Windows Server nie sprawdzono.**
