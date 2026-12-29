<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 91. Klucz licencji (PSCP-113)

[← SDK dla Go i Rust](90_COLLECTOR_SDK_GO_RUST.md) · [Licencjonowanie](14_LICENSING.md) · [Warunki komercyjne](79_COMMERCIAL_TERMS.md) · [Decyzje ADR-034 i ADR-035](09_DECISIONS_RISKS.md)

Status: PSCP-113, scalone 2026-12-23 (PR #98). Kontrakt draft.58. Limit zacznie działać dopiero w wydaniu z kluczem publicznym właściciela (§6); do tego czasu Aftory niczego nie ogranicza.

- **AC PSCP-113:** narzędzie do wydawania kluczy (§6), wklejenie i podgląd (§5), sprawdzenie podpisu bez internetu (§2), odnawianie raz dziennie (§4), limit bez klucza i oświadczenie o użyciu niekomercyjnym (§3), 90 dni ostrzeżeń i blokada tylko dodawania (§3), testy (§7).

## 1. Zasada

Klucz mówi, ile aktywnych instalacji obejmuje licencja i do kiedy. Aftory sprawdza go u siebie. Kod jest publiczny, więc sprawdzenie da się usunąć: ułatwia uczciwość, a nie zastępuje umowy.

## 2. Klucz

`aftory-license-v1.<dane>.<podpis>`, obie części w base64url.

| Pole | Znaczenie |
|---|---|
| `number` | Losowy numer `AFT-XXXX-XXXX-XXXX-XXXX` (80 bitów). Nikt nie odgadnie numeru innej firmy, dlatego wystarcza do pytania o przedłużenie |
| `company` | Nazwa firmy z umowy |
| `installations` | Liczba aktywnych instalacji |
| `validUntil` | Ostatni dzień licencji, według UTC |
| `issuedAt` | Data wydania. Późniejszy klucz tej samej licencji zastępuje wcześniejszy, nigdy odwrotnie |

- Podpis: ECDSA P-256 z SHA-256, obejmuje nazwę formatu i dane. Aftory czyta dane dopiero po sprawdzeniu podpisu.
- Aftory sprawdza podpis przy każdym użyciu klucza, więc wiersz zmieniony w bazie nic nie daje.
- Klucz nie jest sekretem jak hasło, ale jego tekst nie wraca z API i nie trafia do logów ani audytu.

## 3. Limit i 90 dni

**Aktywna instalacja** to instalacja produkcyjna, która nie jest wycofana. Liczą się wszystkie organizacje na serwerze razem. Środowiska `staging`, `test` i `other` się nie liczą.

| Sytuacja | Limit |
|---|---|
| Ważny klucz | Liczba z klucza, nie mniej niż 10 |
| Bez klucza albo po ostatnim dniu klucza | 10 (Community) |
| Oświadczenie o użyciu niekomercyjnym | Bez limitu. Klucz unieważnia oświadczenie; przy ważnym kluczu nie można go złożyć |
| Wydanie bez klucza publicznego właściciela | Bez limitu |

1. Po przekroczeniu limitu zaczyna się 90 dni. Worker sprawdza to co godzinę. Administrator widzi ostrzeżenie z datą na każdej stronie, a dodawanie działa bez zmian.
2. Po 90 dniach nie można dodać kolejnej instalacji produkcyjnej: ręcznie, importem CSV ani przez integrację. Odpowiedź to `409 license_limit`, a w imporcie błąd przy każdym takim wierszu. Bez tych wierszy import przechodzi.
3. Blokada znika od razu po dodaniu klucza, który obejmuje instalacje, albo po powrocie do limitu.

**Nigdy nie jest blokowane:** odczyt, dowody, oceny, alarmy, eksport, kopie, aktualizacje, inne środowiska, zmiany istniejących instalacji i ich węzłów, wycofanie i przywrócenie. Także zmiana środowiska istniejącej instalacji na produkcyjne: to obejście jest świadomie dopuszczone, bo odmowa zostawiłaby w rejestrze nieprawdę. Taka instalacja się liczy.

Limit pilnują dwa miejsca: `InstalledBaseRegistry.CreateInstallationAsync` i `ImportPlanner`. Nic innego nie pyta o licencję.

## 4. Odnawianie

- Raz na dobę worker wysyła `POST` z treścią `{"number":"AFT-…"}` na jeden adres HTTPS zapisany w wydaniu. Bez liczby instalacji, nazw, wersji, adresów i nagłówka z nazwą programu. Adres IP serwera widzi każdy, z kim serwer się łączy.
- Odpowiedzi: `200 {"key":"…"}` albo `204`, gdy nie ma nic nowszego. Przekierowania są odrzucane, odpowiedź ma najwyżej 16 KB, czas 30 s.
- Odpowiedź jest niezaufana. Działa tylko klucz podpisany przez właściciela, tej samej licencji, nowszy i jeszcze ważny. Wszystko inne zostawia obecny klucz.
- Próba jest zapisywana przed wysłaniem, więc awaria nie zamieni jednego pytania dziennie w wiele.
- Administrator może to wyłączyć. Bez klucza i przy użyciu niekomercyjnym nic nie jest wysyłane.
- Usługa to sklep z [docs/110](110_ONLINE_PURCHASE.md). Jej adres trafi do wydania przed uruchomieniem sprzedaży. Do tego czasu wydanie nic nie wysyła, a nowy klucz wkleja się ręcznie.

## 5. W aplikacji

**Ustawienia → Licencja**, tylko administrator organizacji. Strona pokazuje, co obejmuje licencja, dla kogo jest wystawiona i do kiedy, przyjmuje klucz, przełącza odnawianie i przyjmuje oświadczenie. Klucz innej licencji zastępuje obecny dopiero po potwierdzeniu.

Licencja dotyczy serwera, nie organizacji. Przy kilku organizacjach na jednym serwerze każdy ich administrator widzi łączną liczbę aktywnych instalacji i może dodać klucz. Nie widzi, ile ma która organizacja. Zmiany są w audycie organizacji, której administrator je zrobił.

Dane: `license_keys` (tylko dopisywanie) i jeden wiersz `license_state`. Są w kopii zapasowej razem z resztą bazy.

## 6. Dla właściciela: wydawanie kluczy

Narzędzie `aftory-license` (`src/LicenseTool`) działa na komputerze właściciela i nie wchodzi do paczki wydania.

```bash
# Raz: para kluczy. Hasło co najmniej 12 znaków, narzędzie o nie zapyta.
dotnet run --project src/LicenseTool -- keygen --out-private ~/aftory-owner.private.pem --out-public ~/aftory-owner.pem

# Nowa licencja. Wypisuje klucz do wysłania firmie.
dotnet run --project src/LicenseTool -- issue --key ~/aftory-owner.private.pem --company "Firma sp. z o.o." --installations 50 --valid-until 2027-12-31

# Przedłużenie tej samej licencji: ten sam numer, nowa data.
dotnet run --project src/LicenseTool -- issue --key ~/aftory-owner.private.pem --company "Firma sp. z o.o." --installations 50 --valid-until 2028-12-31 --number AFT-…

# Co jest w kluczu.
dotnet run --project src/LicenseTool -- show --public ~/aftory-owner.pem --license klucz.txt
```

- **Plik prywatny** nigdy nie trafia do repozytorium, czatu ani e-maila. Jest zaszyfrowany hasłem (AES-256, PBKDF2 600 000 powtórzeń). Potrzebna jest kopia w drugim bezpiecznym miejscu: bez niego nie da się wydać ani przedłużyć żadnej licencji. `.gitignore` pomija `*.private.pem`.
- **Plik publiczny** trafia do `LicenseTrust.ThisBuild` przed pierwszym wydaniem, w osobnym PR. Od tego wydania działa limit.
- **Sklep** ma własną parę kluczy ([docs/110](110_ONLINE_PURCHASE.md) §3). Wydanie ufa obu.
- **Wymiana pary:** nowe wydanie zawiera oba klucze publiczne, dopóki działa jakakolwiek licencja podpisana starym.
- **Kto ma jaki numer**, właściciel zapisuje u siebie, poza repozytorium.

## 7. Testy

- Format: podpis obcy, zmieniony dowolny znak, zmieniona liczba instalacji ze starym podpisem, nonsens podpisany prawidłowo, klucz połamany przez e-mail.
- Limit: 10 i 11 instalacji, 89. i 90. dzień, ostatni dzień klucza, powrót do limitu, oświadczenie, wydanie bez klucza właściciela.
- Na prawdziwej bazie: blokada dodawania ręcznie i importem (także gdy termin minął między podglądem a zatwierdzeniem), a obok działające zmiany, węzły, odczyt, wycofanie i przywrócenie; klucz wygasły, starszy, innej firmy i zmieniony w bazie; brak odpowiedzi, błąd, przekierowanie, strona HTML, za duża odpowiedź, podrobiony, cudzy, starszy i wygasły klucz z usługi; dokładna treść i nagłówki pytania; dwie organizacje; role; audyt i logi bez klucza.
- Narzędzie: para kluczy, wydanie, przedłużenie, złe hasło, odmowa nadpisania pliku.

## 8. Ograniczenia

- Sklep odnawia tylko licencje, które sam sprzedał.
- Klucz nie rozpoznaje, że ta sama firma używa go na kilku serwerach. Umowa liczy instalacje łącznie; pilnuje tego firma.
- Przestawienie zegara serwera przesuwa daty. Świadomie nie jest wykrywane.
