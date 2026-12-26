<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 105. Konta w Aftory (PSCP-155)

[← Uprawnienia do produktów](104_PRODUCT_PERMISSIONS.md) · [Tożsamość i organizacje](17_IDENTITY_TENANCY.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje, ADR-039](09_DECISIONS_RISKS.md)

Decyzja właściciela z 2026-12-26: mniejsze firmy nie mają dostawcy tożsamości, więc potrzebują kont lokalnych. Konto w Aftory to e-mail i hasło trzymane w bazie tej instalacji. Nie trzeba do niego drugiego serwera.

## 1. Kiedy działają

| Ustawienia operatora | Ekran logowania |
|---|---|
| Brak dostawcy OIDC, `AFTORY_LOCAL_ACCOUNTS` puste (domyślnie) | Tylko konta w Aftory |
| Dostawca OIDC, `AFTORY_LOCAL_ACCOUNTS` puste | Tylko dostawca |
| Dostawca OIDC i `AFTORY_LOCAL_ACCOUNTS=true` | Oba sposoby |
| `AFTORY_LOCAL_ACCOUNTS=false` | Bez haseł w Aftory |

Dodanie dostawcy wyłącza więc hasła samo, żeby nie zostało drugie, słabiej pilnowane wejście. Wyłączenie kończy też otwarte sesje założone hasłem.

## 2. Co robi człowiek

1. **Pierwszy administrator.** Operator serwera uruchamia `aftoryctl create-tenant` i przekazuje link. Osoba podaje nazwę, e-mail i hasło, i od razu jest w organizacji.
2. **Kolejne osoby.** Administrator zaprasza je w **Ustawienia → Członkowie**. Konta nie da się założyć bez ważnego zaproszenia. Zaproszenie nie jest związane z adresem e-mail, tak jak przy OIDC.
3. **Zmiana hasła.** Menu konta → **Zmień hasło**. Pozostałe sesje tej osoby się kończą.
4. **Zgubione hasło.** Administrator wydaje jednorazowy link, ważny 24 godziny, i sam go przekazuje. Do czasu użycia działa stare hasło. Gdy hasło zgubi jedyny administrator, link wypisuje operator: `aftoryctl password-link <e-mail>`.

Aftory nie wysyła tych linków e-mailem, bo poczta jest w nim opcjonalna.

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
- Konto z hasłem i konto tej samej osoby u dostawcy OIDC to dwie osobne osoby w Aftory.
