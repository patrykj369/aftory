<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 96. Demo w przeglądarce i strona Produkt (PSCP-127)

Prośba właściciela z 2026-12-24: odwiedzający stronę ma zobaczyć prawdziwy system, a nie same animacje. Na karcie decyzji właściciel wybrał demo w samej przeglądarce: interfejs działa na zapisanych danych, bez serwera i kosztów, a zmiany gościa znikają po odświeżeniu.

## 1. Co widzi odwiedzający

- Pozycja „Produkt” w menu strony prowadzi do osobnej strony (`product.html`, `pl/produkt.html`): dwanaście prawdziwych zrzutów ekranu, po jednym zdaniu i przycisk „Otwórz demo”. Każdy zrzut otwiera ten sam ekran w demo.
- „Funkcje” w menu (`features.html`, `pl/funkcje.html`): dziewięć obszarów, przy każdym jeden panel prawdziwego ekranu. Panel otwiera ten ekran w demo. Obrazy `close-*` robi `node scripts/screens.mjs close`.
- Pierwsza sekcja strony głównej ma przycisk „Otwórz demo” w miejscu „Zobacz, jak to działa” (ten sam cel ma „Jak to działa” w menu). Na telefonie to jedyny przycisk. Na dole sekcji animowana strzałka zachęca do przewijania i znika po jego rozpoczęciu.
- Demo (`demo/`) to ten sam kod interfejsu co w zainstalowanej Aftory. Nad każdym ekranem jest pasek z informacją, że firma i dane są zmyślone. Nie ma logowania, a `noindex` trzyma demo poza wyszukiwarkami.
- Wylogowanie i „Wróć na stronę” prowadzą na stronę Produkt.

## 2. Skąd są dane

Firma Halvorn Software, jej 3 produkty, 12 klientów, 25 instalacji i ludzie są zmyśleni; adresy mają zarezerwowaną domenę `.example`. Podatności i biblioteki są prawdziwe i publiczne (CVE-2024-21907, CVE-2024-30105, CVE-2021-44228, CVE-2022-42889).

Danych nikt nie wpisał ręcznie do pliku. `tests/IntegrationTests/DemoRecording.cs` przeprowadza firmę przez 92 dni na prawdziwym API, silniku i PostgreSQL z przesuwanym zegarem, a potem zapisuje odpowiedzi API do `src/Web/src/demo/recording.json` (około 3 MB, około 190 kB po kompresji). Każdy stan bezpieczeństwa w demo policzył więc silnik.

## 3. Jak działa demo

| Część | Rola |
|---|---|
| `src/Web/src/demo/server.ts` | Odpowiada interfejsowi z nagrania. Przesuwa trzy miesiące nagrania tak, żeby kończyły się teraz; daty sprzed nagrania (np. publikacja podatności) zostają. |
| `src/Web/src/demo/Demo.tsx`, `main.tsx` | Pasek, komunikaty i start. Zapytania do API nie wychodzą z karty przeglądarki. |
| `src/Web/src/router.tsx` | Na życzenie trzyma adres ekranu po znaku `#`, bo plik statyczny nie ma serwera, który odpowie na inny adres. Zainstalowana Aftory działa jak dotąd. |
| `src/Web/vite.demo.config.ts` | Osobny build do `dist-demo/`. Paczka dla klientów nie zawiera demo ani nagrania. |

**Co gość może zmienić:** potwierdzić, przejąć i zamknąć alert, dodać i zmienić zadanie kampanii, zapisać kontakt z klientem, wybrać kanały swoich alertów, policzyć plan i go zatwierdzić. Plany policzył wcześniej prawdziwy planer dla każdego ustawienia i budżetu co 15 minut. Żadna z tych czynności nie zmienia stanu bezpieczeństwa, a demo nigdy go nie wylicza. Pozostałe czynności i pobieranie plików pokazują krótką informację, że działają w zainstalowanej Aftory.

**Instrukcja:** przycisk „Instrukcja” działa jak w zainstalowanej Aftory ([docs/97](97_BUILT_IN_GUIDE.md)). Na Przeglądzie gość widzi zaproszenie do oprowadzenia po głównych ekranach. Postęp i odpowiedź na zaproszenie są pamiętane tylko do odświeżenia strony.

**Prywatność:** demo nie zapisuje niczego w przeglądarce i po wczytaniu nie wysyła żadnych zapytań. Strona prywatności to mówi.

**Motyw:** strona otwiera demo z `?theme=`, więc demo ma ten sam motyw. Zrzuty na stronie Produkt są w obu motywach (`public/product/` i `public/product/light/`).

## 4. Odświeżenie po zmianach

Po zmianie API, silnika albo wyglądu ekranów:

```bash
scripts/demo-recording.sh                  # nowe nagranie, około 2 minut, wymaga Dockera i .NET SDK
cd web/site
node scripts/demo.mjs                      # build demo
node scripts/crawl-demo.mjs                # przejście przez wszystkie ekrany, PL i EN, komputer i telefon
node scripts/walk-guides.mjs                # każda instrukcja krok po kroku, wszystkie role (docs/97)
node scripts/screens.mjs                   # nowe zrzuty i adresy ekranów
npm run check
```

Nagranie ma za każdym razem nowe identyfikatory, dlatego po nim trzeba odświeżyć zrzuty; pilnuje tego test w `web/site/src/site.test.tsx`.

## 5. Ograniczenia

- Wyszukiwarka, filtry i kolejność działają w demo na nagranych rekordach, według tych samych parametrów co API (`demo/server.ts`).
- Demo pokazuje administratora. Widoków innych ról nie ma.
- AI jest w demo wyłączone, jak w świeżej instalacji.
- Daty i ważność dowodów liczą się od chwili otwarcia; po kilku godzinach w otwartej karcie nic się nie przeterminuje.
- Zmiana API bez nowego nagrania może zostawić w demo ekran bez danych. Wykrywa to `crawl-demo.mjs`, uruchamiany ręcznie.
- Budowa strony wymaga teraz także `npm ci` w `src/Web`.
- Skan sekretów (`.gitleaks.toml`) przepuszcza odcisk publicznego klucza PGP, bo nagranie zawiera klucz zmyślonej firmy. Pozostałe reguły obowiązują bez zmian.
