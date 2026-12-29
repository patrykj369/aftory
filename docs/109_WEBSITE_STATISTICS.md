<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 109. Statystyki odwiedzin strony i zgody (PSCP-167)

[← Czy podatna biblioteka działa](108_LIBRARY_USE.md) · [Strona publiczna](12_MARKETING_WEBSITE.md) · [Gotowość strony](66_WEBSITE_READINESS.md) · [Zakup online →](110_ONLINE_PURCHASE.md)

Prośba właściciela 2026-12-29: śledzenie ruchu na stronie marketingowej, żeby dało się wyciągać wnioski, oraz potrzebne zgody. Dotyczy tylko `web/site`. Aplikacja Aftory nadal niczego takiego nie zbiera.

## 1. Narzędzie

Umami 3.5.1 (MIT) na własnym serwerze, z własną bazą. Decyzja właściciela 2026-12-29 (do wyboru były też Google Analytics 4 i Matomo). Powody: dane nie wychodzą do obcej firmy, brak ciasteczek, brak opłat, a są źródła, kampanie, lejki, cele, ścieżki i powroty.

Strona nie ładuje skryptu Umami. Wysyła wizyty sama, przez opisany w dokumentacji Umami adres `POST /api/send` (`web/site/src/stats.ts`). Dlatego nagrania sesji, mapy cieplne, wydajność i błędy w panelu Umami zostają puste.

## 2. Zgoda

- Przed odpowiedzią i po odmowie nic nie jest wysyłane. Test sprawdza to w kodzie, a `scripts/check-stats.mjs` w przeglądarce.
- Obie odpowiedzi wyglądają tak samo i wymagają jednego kliknięcia. Strony można używać bez odpowiadania.
- „Zmień zgodę” jest w stopce każdej strony.
- Odpowiedź zostaje w przeglądarce (`aftory.consent`) i obowiązuje 180 dni.
- Global Privacy Control i Do Not Track są odmową bez pytania.
- Bez `STATS_URL` i `STATS_ID` strona nie ma statystyk, okienka ani tych fragmentów strony prywatności.

Pytamy, choć Umami nie używa ciasteczek: [art. 399 Prawa komunikacji elektronicznej](https://api.sejm.gov.pl/eli/acts/DU/2024/1221/text.html/dzial%3DVII/rozdzial%3D5/art%3D399) obejmuje także odczyt informacji z urządzenia, a skrót odróżniający odwiedzających może być daną osobową. Unijna propozycja zwolnienia własnych, zbiorczych statystyk ze zgody [nie obowiązuje](https://ppc.land/eu-council-agrees-4-month-cookie-re-ask-wait-for-digital-omnibus-talks/) (stan na grudzień 2026). To ocena Claude, nie prawnika.

## 3. Co jest liczone

| Zdarzenie | Kiedy | Dane |
|---|---|---|
| wyświetlenie | otwarcie strony | ścieżka, tytuł, `utm_*`, strona źródłowa |
| `section` | sekcja strony głównej jest w środku ekranu przez 1,5 s | `section` |
| `question` | otwarcie pytania w FAQ | `question` |
| `article-end` | dojście do końca artykułu | |
| `pricing` | zatrzymanie suwaka w cenniku | `installations`; 1 ponad ostatni próg oznacza „więcej” |
| `buy`, `buy-pay`, `buy-done` | „Kup” w cenniku, przejście do płatności, potwierdzona płatność (docs/110) | `installations`, `period`; bez danych firmy i zamówienia |
| `demo` | otwarcie dema | `screen` |
| `install-copy`, `install-guide`, `download` | skopiowanie poleceń, instrukcja, lista wydań | |
| `contact-open`, `contact-send`, `contact-email` | okno kontaktu, „Wyślij”, adres e-mail | bez treści |
| `repository`, `agreements`, `outbound` | link do repozytorium, umów, innej strony | `path`, `file`, `host` |

Umami dopisuje przeglądarkę, system, urządzenie, język, rozmiar ekranu, kraj, region i miasto. Adres IP nie trafia do bazy (sprawdzone na zrzucie bazy). Skrót odróżniający odwiedzających zmienia się co miesiąc.

`contact-send` znaczy, że otworzył się program pocztowy, nie że wiadomość została wysłana.

Przydatne w panelu: lejek `/pl/` → `demo` → `install-guide`, cel `contact-open`, zdarzenie `pricing` z wartością `installations`, UTM dla linków z mediów społecznościowych, np. `?utm_source=linkedin&utm_campaign=premiera`.

## 4. Uruchomienie

```bash
cd web/site/stats
cp .env.example .env        # trzy wartości: openssl rand -hex 32
docker compose up -d --wait # panel: http://127.0.0.1:8095
```

1. Zaloguj się jako `admin` z hasłem `umami` i od razu ustaw własne hasło (Umami o to prosi).
2. Dodaj stronę z jej domeną i skopiuj jej ID.
3. Na serwerze strony przepuść tylko adres zbierania. Panel zostaje niedostępny z internetu. Przykład dla Caddy:

   ```
   handle /stats/api/send {
       uri strip_prefix /stats
       reverse_proxy 127.0.0.1:8095
   }
   ```

   Serwer musi przekazać adres odwiedzającego w `X-Forwarded-For` (Caddy robi to sam), inaczej wszyscy wyglądają na jedną osobę.
4. Zbuduj stronę: `SITE_URL=https://<domena> STATS_URL=https://<domena>/stats STATS_ID=<ID> npm run check`.

Usługa `prune` raz dziennie usuwa dane starsze niż 12 miesięcy, bo tak mówi strona prywatności. Zmiana terminu wymaga zmiany w obu miejscach.

## 5. Ograniczenia

- Widać tylko osoby, które się zgodziły, więc liczby są niższe od prawdziwego ruchu.
- Kto zgodzi się dopiero na drugiej stronie, nie ma źródła wizyty.
- Dwie osoby z tym samym adresem IP i przeglądarką są liczone jako jedna.
- Adres zbierania jest publiczny, więc ktoś może wysłać fałszywe wizyty.
- Wnętrze dema nie jest mierzone.

## 6. Sprawdzenie

`src/stats.test.ts` i `src/site.test.tsx`; `scripts/check-stats.mjs` na prawdziwym Umami 3.5.1 w Chromium. **Nie sprawdzono:** Firefox, Safari, prawdziwego telefonu i konfiguracji Caddy.
