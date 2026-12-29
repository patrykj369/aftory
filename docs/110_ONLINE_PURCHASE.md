<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 110. Zakup subskrypcji online (PSCP-114)

[← Statystyki odwiedzin strony](109_WEBSITE_STATISTICS.md) · [Klucz licencji](91_LICENSE_KEY.md) · [Warunki komercyjne](79_COMMERCIAL_TERMS.md) · [Decyzja ADR-044](09_DECISIONS_RISKS.md)

Status: PSCP-114, 2026-12-29. Zlecenie właściciela z tego dnia: zbudować wszystko, na razie bez klucza Stripe. Działa w trybie próbnym. **Sprzedaż jest wyłączona**, dopóki właściciel nie przejdzie listy z §7.

- **AC PSCP-114:** zakup na stronie oddaje klucz licencji na ekranie i e-mailem (§2), Aftory samo pobiera następny po kolejnej opłacie, a po końcu abonamentu już nie (§2), karta nie przechodzi przez nasz serwer (§3), przepisy z docs/79 §3c są spełnione na ekranie zamówienia (§3), bez adresu sklepu strona niczego nie sprzedaje (§4).

## 1. Części

| Część | Gdzie | Co robi |
|---|---|---|
| Strona zakupu | `web/site`: `buy.html`, `pl/kup.html`, `terms.html`, `pl/regulamin.html` | Formularz, podsumowanie, klucz po zapłacie. Powstaje tylko w buildzie z `SHOP_URL` |
| Sklep | `src/Shop`, `deploy/shop` | Przyjmuje zamówienie, pyta operatora o płatność, podpisuje klucz, wysyła e-maile, oddaje nowsze klucze |
| Operator płatności | Stripe | Strona płatności, karta, BLIK, odnawianie abonamentu miesięcznego |
| Aftory u klienta | bez zmian (docs/91 §4) | Raz dziennie pyta o nowszy klucz, wysyłając tylko numer licencji |

Sklep stoi na serwerze właściciela, osobno od Aftory, i nie wchodzi do paczki wydania. W produkcie nadal nie ma billingu.

## 2. Przebieg

1. W cenniku „Kup” przenosi plan i okres do formularza. Progi 50, 200 i 1000 instalacji, miesięcznie albo rocznie. Powyżej 1000 zostaje „Napisz do nas”.
2. Sklep sprawdza dane i kwotę, którą widział kupujący. Inna niż w cenniku oznacza odmowę, a nie cichą zmianę.
3. Kupujący płaci na stronie operatora i wraca na stronę zakupu. Adres zamówienia jest po znaku `#`, więc nie trafia do logów serwera strony ani do statystyk.
4. Sklep pyta operatora, czy płatność dotarła, i dopiero wtedy wydaje klucz. Powiadomienie operatora (webhook) tylko podpowiada, że warto zapytać: podrobione niczego nie wyda.
5. Klucz jest na ekranie od razu i idzie e-mailem z umową i regulaminem w załącznikach. Właściciel dostaje e-mail z danymi do rachunku albo faktury.
6. **Miesięcznie:** operator pobiera kolejną opłatę, sklep podpisuje nowy klucz z tym samym numerem licencji, Aftory go pobiera. **Rocznie:** bez automatycznej opłaty; 30 dni przed końcem idzie e-mail z linkiem, a nowy rok zaczyna się po obecnym.
7. Klucz jest ważny 7 dni dłużej niż opłacony okres. Po zakończeniu abonamentu sklep nie wydaje nowszego i dalej działa docs/91 §3.

Zgubione powiadomienie albo niewysłany e-mail nadrabia przebieg co 15 minut. Strona płatności jest otwarta 2 godziny, a nieopłacone zamówienie znika po około 3 dniach.

## 3. Operator i bezpieczeństwo

**Dlaczego Stripe** (porównanie 2026-12-29): karta i BLIK, abonament z odnawianiem i stroną do zmiany karty, API i tryb testowy, bez opłaty stałej. [Cennik](https://stripe.com/en-pl/pricing): karta z EOG 1,5% + 1 zł, BLIK 1,6% + 1 zł, abonamenty dodatkowo 0,7%. Przelewy24, PayU i Tpay mają zbliżoną ofertę przy jednorazowych płatnościach, ale odnawianie i samoobsługę trzeba by dopisać. Paddle jest sprzedawcą wobec klienta i rozlicza VAT, za wyższą prowizję i [bez cyklicznego BLIK](https://developer.paddle.com/concepts/payment-methods/blik/). Operator jest za interfejsem `IPaymentOperator`, więc zmiana dotyczy jednej klasy.

- Numer karty widzi tylko operator. Strona nie ładuje jego skryptów i nadal nie ma ciasteczek.
- Sklep ma **osobną parę kluczy** do podpisywania. Klucz, którym właściciel podpisuje ręcznie, nie trafia na serwer. Po włamaniu wystarczy usunąć z następnego wydania publiczną część sklepu.
- Sekrety są plikami w `/run/secrets`, nie w zmiennych środowiska ani w repozytorium. Logi nie zawierają kluczy, adresów zamówień i danych kupującego.
- Zamówienie otwiera losowy adres (128 bitów). Kto go ma, widzi zamówienie i klucz, dlatego e-mail prosi, żeby go nie przekazywać.
- Limity: 20 zamówień na godzinę i 120 zapytań na minutę z adresu, treść do 512 KB, CORS tylko dla strony Aftory.
- Ekran zamówienia spełnia docs/79 §3c: dane sprzedawcy, możliwość poprawek, pełna kwota, regulamin i umowa przed zakupem, przycisk „Zamawiam i płacę”.

## 4. Tryb próbny

Bez Stripe, bez skrzynki i bez kluczy. Zamiast strony operatora jest ekran „Płatność próbna”, e-maile są plikami w `/data/mail`, a klucz podpisuje para wylosowana przy starcie, więc żadne prawdziwe Aftory go nie przyjmie. Strona mówi o tym na górze.

```bash
cd deploy/shop
cp .env.example .env && mkdir -p secrets
docker compose up -d --build                # sklep: http://localhost:8097

cd ../../web/site
SHOP_URL=http://localhost:8097 npm run build
npx vite preview --port 4173                # strona: http://localhost:4173/pl/kup.html
```

Kolejny miesiąc opłaca się próbnie przyciskiem „Zmień kartę albo zakończ abonament”.

Bez `SHOP_URL` strona nie ma przycisku „Kup”, stron zakupu ani części o zakupach w tekście o prywatności.

## 5. Konfiguracja

`deploy/shop/.env` (opis przy każdej wartości w `.env.example`) i pliki w `deploy/shop/secrets/`:

| Plik | Co zawiera |
|---|---|
| `Shop__StripeApiKey` | Klucz z ograniczonymi uprawnieniami (`rk_live_…`): Checkout Sessions zapis, Invoices odczyt, Customer portal zapis |
| `Shop__StripeWebhookSecret` | `whsec_…` z ustawień powiadomień |
| `signing.private.pem` | Prywatna część pary kluczy sklepu |
| `Shop__SigningPassphrase` | Hasło do niej |
| `Shop__SmtpPassword` | Hasło skrzynki, z której idą klucze |

Pliki czyta użytkownik kontenera: `chown -R 1654 secrets && chmod 700 secrets && chmod 600 secrets/*`. Pliki bez pustej linii na końcu.

Para kluczy sklepu, na komputerze właściciela:

```bash
dotnet run --project src/LicenseTool -- keygen --out-private ~/aftory-shop.private.pem --out-public ~/aftory-shop.pem
```

Z niepełną konfiguracją sklep nie startuje i mówi, czego brakuje.

`SHOP_QUARTER_ALERT` to kwota netto, po której przekroczeniu w kwartale e-mail o wpłacie zaczyna się od „Próg kwartału przekroczony” i podaje dzień przekroczenia. **Niczego nie blokuje** (decyzja właściciela 2026-12-29). Liczą się wpłaty ze sklepu, bez umów zawartych e-mailem i bez odejmowania zwrotów.

Przed sklepem stoi serwer z HTTPS. Przykład dla Caddy pod tą samą domeną co strona:

```
handle_path /sklep/* {
    reverse_proxy 127.0.0.1:8097
}
```

Wtedy `SHOP_PUBLIC_URL=https://<domena>/sklep`, a strona ma `SHOP_URL` z tą samą wartością.

## 6. Obsługa

- **Kopia zapasowa:** wolumen `shop-data` (jeden plik na zamówienie, z danymi kupujących) i osobno pliki z `secrets`. Bez wolumenu sklep nie odda nowszych kluczy.
- **Zwrot:** pieniądze oddaje się w panelu Stripe i tam kończy abonament. Wydanego klucza nie da się cofnąć: działa do swojej daty, ale nowszego nie będzie.
- **Większy plan w trakcie okresu:** e-mailem; klucz wydaje się ręcznie (docs/91 §6) albo kończy abonament i kupuje nowy.
- **Usunięcie danych kupującego:** plik zamówienia w `/data/orders`, po upływie terminów z tekstu o prywatności.
- **Zmiana ceny:** `src/Shop/Plans.cs`, `web/site/src/prices.ts` i docs/79 §3a; test porównuje wszystkie trzy. Trwający abonament zachowuje starą cenę, dopóki nie zmieni się jej w Stripe, z uprzedzeniem 30 dni.

## 7. Co musi zrobić właściciel przed sprzedażą

1. Zaakceptować [regulamin zakupu](../legal/REGULAMIN_ZAKUPU.md) i wybrać adres, który będzie publiczny (docs/79 §3c).
2. Ustalić z księgowym VAT, faktury i kraje kupujących. Do tego czasu `SHOP_COUNTRIES=PL`.
3. Założyć konto Stripe i przejść weryfikację. Dopiero to potwierdzi, że operator przyjmie sprzedawcę.
4. W panelu Stripe: włączyć karty i BLIK, włączyć Customer portal z zakończeniem abonamentu na koniec okresu, utworzyć klucz z §5 i powiadomienia na `https://<sklep>/stripe` dla `checkout.session.completed`, `checkout.session.async_payment_succeeded` i `invoice.paid`. [Cykliczny BLIK](https://docs.stripe.com/payments/blik) włącza na prośbę wsparcie Stripe; bez niego abonament miesięczny opłaca się kartą.
5. Utworzyć parę kluczy sklepu. W osobnym PR jej publiczna część i adres `https://<sklep>/renew` trafiają do `LicenseTrust.ThisBuild`. **Dopiero wydanie z tą zmianą przyjmuje klucze ze sklepu.**
6. Przygotować skrzynkę SMTP, serwer i domenę. Kupić raz w trybie testowym Stripe, raz za prawdziwe pieniądze i zwrócić.
7. Zbudować stronę z `SHOP_URL`.

## 8. Sprawdzenie i ograniczenia

- `tests/IntegrationTests/ShopTests.cs`: zakup, odnowienie, przedłużenie, koniec abonamentu, podrobione powiadomienie, awaria operatora i poczty, limity, e-maile na prawdziwym SMTP oraz cała droga z prawdziwym Aftory, które samo pobiera drugi klucz.
- `web/site/src/shop.test.tsx` i `web/site/scripts/check-shop.mjs`: cały zakup w Chromium na zbudowanym obrazie w trybie próbnym, w obu językach i motywach, na telefonie, z niedziałającym sklepem.
- Zapytania do Stripe przyjął [stripe-mock](https://github.com/stripe/stripe-mock), który sprawdza ich zgodność ze specyfikacją API. **Nie sprawdzono na prawdziwym koncie Stripe**, także zestawu uprawnień klucza, konfiguracji Caddy, Firefoksa i Safari.
- Regulamin i tekst o prywatności przygotował Claude na podstawie przepisów, bez prawnika.
- Sklep nie zna licencji wydanych ręcznie: nie przedłuży ich i nie odda do nich klucza.
- Nie ma okresu próbnego online; plan z docs/79 §3b realizuje się ręcznie.
- Dane kupujących leżą na dysku niezaszyfrowane. Serwer ma tylko właściciel.
