<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 66. Strona publiczna: gotowość do publikacji (PSCP-072)

[← Afi: komponent i social](65_AFI_SOCIAL.md) · [Strona marketingowa](12_MARKETING_WEBSITE.md) · [Kierunek wizualny](15_WEBSITE_ART_DIRECTION.md) · [Nazwa, znak i domena](64_NAME_TRADEMARK_DOMAIN.md)

Status: przegląd 2026-12-17, audyt i rozbudowa 2026-12-24 (§4), scena 3D na żywo 2026-12-24 (§5, czeka na ocenę właściciela). Strona jest gotowa technicznie i treściowo. Publikacja nadal czeka na warunki z §3, które może spełnić tylko właściciel. Nic nie zostało opublikowane.

## 1. Kryteria PSCP-072

| Kryterium | Stan | Dowód |
|---|---|---|
| Uzasadniona architektura informacji | spełnione | docs/12 i docs/15 (historia „poprawka wydana ≠ poprawka działa”, potem produkt, flota, integracje, planer, role, licencja, instalacja, FAQ) |
| Review oryginalności (kompozycja, sekcje, efekty, copy) | spełnione | review w PR #3, #49 i #50; sceny z własnego kodu, bez cudzych układów (ADR-020); copy przepisane w PR #49 na prośbę właściciela |
| Brak generycznego AI slopu | spełnione | zasady w pamięci projektu i docs/12: bez etykiet nad tytułami, chipów, list 01/02, sloganów w parach |
| Akceptacja koncepcji przez właściciela | spełnione | właściciel scalił PR #3 (2026-12-01), #49 i #50 (2026-12-10, 2026-12-12) |
| Test tłumaczeń | spełnione | `Copy` w `web/site/src/i18n.ts`: polska wersja ma typ angielskiej, więc brak klucza nie przejdzie `tsc`; przegląd PL/EN na 5 szerokościach (§2) |
| Dostępność | spełnione, z uwagą | §2: nazwy kontrolek, jeden `h1`, `lang`, obwódka fokusu na każdym elemencie z klawiatury, reduced motion |
| Responsywność | spełnione | §2: 320, 390, 768, 1440, 1920 px w PL i EN; wcześniej 27 rozmiarów od 360 × 740 do 5120 × 1440 (audyt 2026-12-10) |
| Prawdziwe CTA | spełnione do pierwszego wydania | `HAS_RELEASE = false`: przyciski prowadzą do sekcji instalacji z prawdziwymi poleceniami z docs/49; po wydaniu „Pobierz” → GitHub Releases |
| Zatwierdzona licencja | spełnione | PolyForm Noncommercial 1.0.0, strony `license.html` i `pl/licencja.html` z niezmienionym tekstem |
| Informacje o prywatności | spełnione, z uwagą | osobna strona „Prywatność i cookies” w obu językach, link w stopce każdej strony (2026-12-24). Do uzupełnienia przed publikacją: §3 pkt 7 |
| Bez kolejnych prototypów HTML | spełnione | |
| Publikacja tylko po zgodzie | czeka | §3 |

## 2. Przegląd 2026-12-17

Lokalny build (`npm run check`: typy, 23 testy, build z prerenderem), podgląd `vite preview`, Playwright: strona główna i licencja, PL i EN, 320 (z reduced motion), 390, 768, 1440 i 1920 px; przewinięcie całej strony, potem 60 kroków Tab.

- Fokus z klawiatury: każdy element ma obwódkę. Nazwy: suwak budżetu i przełącznik w planerze mają etykiety (`label`), reszta ma tekst lub `aria-label`.
- Poprawione: link do oficjalnego tekstu licencji poszerzał stronę licencji na telefonie (320 i 390 px); długi adres łamie się teraz w swoim polu.
- Zaktualizowane fakty: integracje SPDX, VEX, Jira, podpisane raporty offline i CRM/ITSM były opisane jako „planowane”, a działają od PSCP-060–064; dopisane raporty skanerów (Trivy, Grype, OSV-Scanner, SARIF), pomiar Java i webhooki. FAQ o skanerze i stopka (pomiar .NET, Java) też.
- Uwaga, bez zmiany: tabliczki integracji krążą w 3D i na telefonie skrajne tabliczki stoją bokiem przy krawędzi ekranu. To część ruchu orbity, nie ucięta treść; ta sama lista jest tekstem pod sceną.

## 3. Co blokuje publikację

1. Pierwsze wydanie na GitHub Releases (decyzja właściciela z 2026-11-29, AGENTS.md). Repozytorium jest już publiczne, a wydań na dziś jest 0. Po wydaniu ustawić `HAS_RELEASE = true`.
2. Domena (docs/64 §3) i build z `SITE_URL` (adresy OG, `og:url`, canonical).
3. NOTICE.md: nota praw autorskich i kontakt licencyjny. Zrobione 2026-12-23.
4. Znak: WIPO i TMview sprawdzone 2026-12-23, bez wyników; zostaje decyzja o zgłoszeniu (docs/64 §1).
5. Pomiar płynności sceny na żywo na prawdziwej karcie graficznej (`web/site/scripts/frames.mjs`) i na telefonie (§5).
6. Zgoda właściciela na publikację.
7. Strona prywatności: adres pocztowy administratora (jak w docs/94), sprawdzenie, że wybrany hosting trzyma logi nie dłużej niż 30 dni i ma umowę powierzenia, oraz akceptacja terminu 12 miesięcy dla korespondencji. Te dwa terminy zaproponował Claude.
8. Akceptacja sześciu artykułów bloga (§4).
9. Konfiguracja serwera: `404.html` jako odpowiedź na brakujący adres, HTTPS, mapa strony zgłoszona w Google Search Console i Bing Webmaster Tools (konta zakłada właściciel).
10. Statystyki odwiedzin: uruchomione Umami, build ze `STATS_URL` i `STATS_ID` oraz akceptacja terminu 12 miesięcy na stronie prywatności ([docs/109](109_WEBSITE_STATISTICS.md) §4).
11. Zakup online nie blokuje publikacji: bez `SHOP_URL` strona go nie pokazuje. Włączenie: [docs/110](110_ONLINE_PURCHASE.md) §7.

Dlatego PSCP-072 zostaje w TO_DO do publikacji.

## 4. Audyt i rozbudowa 2026-12-24

Na prośbę właściciela: zgodność z repozytorium, stopka, cookies, blog, pozycjonowanie.

**Znalezione i poprawione**

| Co było | Co jest |
|---|---|
| Stopka i sekcja integracji wymieniały tylko .NET i Java | Wszystkie języki SDK (.NET, Java, Python, Node.js, PHP, Go, Rust, C, C++); test porównuje listę z katalogami `src/Collector*` |
| FAQ mówiło, że Aftory tylko importuje ustalenia | Dopisane porównywanie SBOM z OSV, NVD i Microsoft; terminy CRA w odpowiedzi o zgodności |
| Strona nie wspominała o większości funkcji z docs/80 | Osobna lista wszystkich funkcji z ograniczeniami |
| Link do oficjalnego tekstu licencji zwracał 404 | Poprawny adres |
| Link prosto do sekcji (`#pricing`) otwierał stronę na górze | Strona otwiera się na sekcji |
| Ukryty tekst strony głównej pobierał obraz spod złego adresu (404) | Usunięte |
| Obie wersje językowe pod jednym adresem, więc wyszukiwarka widziała tylko angielską | Osobne adresy, `pl/` dla polskiej, z `hreflang` i mapą strony |
| Instrukcja i historia zmian prowadziły do długiego dokumentu po polsku i do listy commitów | Instrukcja w języku strony i `CHANGELOG.md` |
| Język był zapisywany w przeglądarce bez działania osoby | Zapis tylko po użyciu przełącznika |

**Dodane:** blog (trzy artykuły w obu językach, RSS), lista funkcji, prywatność i cookies, strona 404, `security.txt`, mapa strony, dane strukturalne, ikony.

**Artykuły dodane 2026-12-29** na prośbę właściciela, pod pytania z wyszukiwarki: czy CRA dotyczy SaaS, on-premise i programów na zamówienie; jak sprawdzić, jaką wersję ma każdy klient; jak napisać komunikat bezpieczeństwa (z wzorem). Tytuły do około 60 znaków, opisy do około 170, odnośniki między artykułami w obie strony. Wytyczne Komisji znamy z omówień prawników, nie z pełnego tekstu końcowego (docs/77 §7).

**Bez okienka cookies.** Strona nie zapisuje ciasteczek i nie ma analityki. [Art. 399 Prawa komunikacji elektronicznej](https://api.sejm.gov.pl/eli/acts/DU/2024/1221/text.html/dzial%3DVII/rozdzial%3D5/art%3D399) wymaga zgody na przechowywanie informacji w urządzeniu, poza tym, co jest konieczne do usługi, o którą prosi użytkownik. Dwa zapisy w przeglądarce powstają dopiero po kliknięciu i służą temu, co osoba właśnie wybrała. To ocena Claude, nie prawnika. Analityka albo osadzone treści z innych serwerów wymagałyby okienka ze zgodą. **Zmiana 2026-12-29:** na prośbę właściciela doszły statystyki odwiedzin i okienko zgody ([docs/109](109_WEBSITE_STATISTICS.md)).

**Sprawdzone 2026-12-24** lokalnie, w Chromium: wyniki są w PR. Firefox i silnik Safari sprawdzone 2026-12-25 (niżej).

## 5. Scena 3D na żywo 2026-12-24

Na prośbę właściciela o mocniejsze animacje, grafikę i przejścia. Gotowe klatki zastąpiła jedna scena rysowana w przeglądarce; opis w [docs/15](15_WEBSITE_ART_DIRECTION.md) §8–§11.

| | Klatki z Blendera | Scena na żywo |
|---|---|---|
| Obrazy i kod scen | 93 MB klatek | 178 kB kodu (gzip) i 3,4 MB obrazów zapasowych |
| Cała zbudowana strona | około 97 MB | 5,8 MB |
| Kamera | jeden tor na scenę, trzy kadry | dowolny ruch, kadr liczony z okna i z tekstu |
| Bez karty graficznej, przy ograniczonym ruchu, w bardzo niskim oknie | te same klatki | jeden obraz na scenę, historia i funkcje jako lista |

**Sekcje przebudowane po uwagach właściciela z 2026-12-24:** planer luk, cztery pytania (role), opublikowana ≠ potwierdzona, instalacja i licencja, która stoi teraz zaraz po cenniku. Opis w docs/15 §8.

**Płynność** zmierzona na komputerze właściciela skryptem `scripts/frames.mjs` (okno 1707×1270, ekran 120 Hz, przejazd przez całą stronę; RTX w wersji 155466a, Intel w 155466a i fbe5ca4):

| Karta | Odstęp między obrazami, połowa i 95 na 100 | Praca karty na obraz |
|---|---|---|
| NVIDIA RTX 4060 Laptop | 8,3 i 8,5 ms (120 obrazów na sekundę) | 1,4–2,0 ms |
| Intel UHD (zintegrowana), cztery przejazdy | 16,7 i około 17 ms (60 obrazów na sekundę) | 10–15 ms |

Pojedyncze dłuższe odstępy, do 175 ms, zdarzają się na obu kartach, głównie przy otwarciu i na wejściu do planera. W piątym przejeździe na Intelu (155466a) strona przeszła w połowie na obrazy zapasowe, bo jeden pomiar przekroczył 60 ms. Od fbe5ca4 potrzeba sześciu takich pomiarów z rzędu, czyli około czterech sekund. W dwóch przejazdach po tej zmianie karta ani razu tak nie zwolniła, więc sama reguła nie sprawdziła się jeszcze w praktyce.

**Dostępność.** Podpisy wszystkich dni i rozdziałów są stale dostępne dla czytników ekranu, każda scena ma opis słowny. Klawisz Tab dochodzi do każdej integracji na orbicie i przywraca początek strony, gdy fokus wraca do jego przycisków. Stany zawsze mają ikonę i słowo.

**Inne przeglądarki, 2026-12-25:** Firefox 162 i WebKitGTK 2.52 (silnik Safari na Linuksie) przeszły automatem przez 19 stron i 129 ekranów demo, po polsku i angielsku, w oknie 1440 i 500 px. Bez błędów JavaScript, bez pustych ekranów i bez poziomego przewijania; wybrane ekrany obejrzano.

**Nie sprawdzono:** Safari na Macu i iPhonie, prawdziwego telefonu ani płynności scen 3D na karcie graficznej w tych przeglądarkach.
