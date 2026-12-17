<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 63. Design system w aplikacji: stany, nawigacja, telefon (PSCP-070/071)

[← Synchronizacja CRM i odkrywanie wydań](62_INSTALLED_BASE_SYNC_RELEASE_DISCOVERY.md) · [Design system](11_DESIGN_SYSTEM.md) · [Marka](10_BRAND_IDENTITY.md) · [Afi](13_MASCOT_SYSTEM.md)

Status: pierwszy etap, koncepcja do akceptacji właściciela w PR (właściciel wybrał to zadanie 2026-12-17). Zmienia wspólną warstwę (tokeny, stany, powłoka aplikacji), nie układ poszczególnych ekranów. Sylwetka Afi, znak i paleta Cobalt Blue bez zmian (ADR-017).

## 1. Audyt (lokalna instancja z zestawem demo, 11 ekranów, 1440 px i 390 px)

| Problem | Gdzie | Dlaczego ważny |
|---|---|---|
| Stan bez ikony, odróżniany tylko kolorem i stylem ramki; tekst 11 px | wszystkie znaczniki stanów | docs/11 wymaga ikony i słowa; paleta stanów jest wąska (odcienie niebieskiego) |
| Ten sam wygląd „mocnego” znacznika dla różnych znaczeń: fixed, otwarta kampania, unieważniony token, KEV, termin CRA | `tag--strong` w 15 miejscach | Wygląd sugerował „dobrze”, gdzie znaczenie było odwrotne (KEV, unieważnienie) |
| `affected` przerywaną ramką, cichszy niż „nieoczekiwana różnica” na flocie | ekspozycja, kampanie, przegląd | Najważniejszy stan bezpieczeństwa był wizualnie słabszy niż stany floty |
| Płaska lista 17 pozycji i stale wyłączona pozycja „Dowody” | menu boczne | Wyłączona pozycja wygląda jak błąd; brak struktury przy rosnącej liczbie funkcji |
| Na telefonie poziomo przewijane menu i zawinięty pasek konta zajmują ok. 200 px nad treścią | wszystkie ekrany | Mniej niż 3/4 ekranu na treść, pozycje menu ukryte poza krawędzią |
| Liczby jako podkreślone linki, metryki w jednej kolumnie na telefonie | przegląd, flota | Podkreślenie czyta się jak błąd pisowni; długa kolumna pojedynczych liczb |

## 2. Decyzje (do akceptacji)

| Temat | Decyzja |
|---|---|
| Tony stanów | Pięć tonów, każdy z własną ikoną liniową 12 px i stylem ramki: **verified** (okrąg z haczykiem, jasny kobalt), **affected** (trójkąt ostrzegawczy, biała wypełniona pigułka, najmocniejszy), **review** (pół koła, ramka przerywana), **unknown** (znak zapytania, ramka kropkowana), **info** (kropka: otwarte, termin, nowe, z planu). Zwykły `.tag` to neutralna etykieta bez ikony. Tekst 12 px. Ton wynika z wartości z backendu, UI go nie wylicza |
| Mapowanie | affected, KEV, koniec wsparcia, zaległa aktualizacja, rozbieżność węzłów, konflikt dowodów floty, wycofanie, nieudane dostarczenie → affected. fixed, not affected, aktualne dowody, zgodne węzły, wspierane → verified. partial, konflikt ekspozycji, stale, pending, oczekujące oceny → review. unknown, brak dowodów, niekompletne, nieocenione → unknown. Otwarta kampania, termin CRA, „z planu”, „nowe” → info |
| Nawigacja | Grupy: Przegląd; Produkty i flota; Bezpieczeństwo (podatności, planer, kampanie, CRA, dane o exploitach); Źródła dowodów; Organizacja. Etykieta grupy zwykłym tekstem 12 px, bez ikon i liczników. Wyłączona pozycja „Dowody” usunięta: dowody są osiągalne z instalacji, podatności i źródeł |
| Telefon | Znak i przycisk „Menu”; po otwarciu dwie kolumny grup oraz organizacja, język i wylogowanie. Escape zamyka i wraca fokusem na przycisk, każde przejście zamyka menu |
| Liczby | Liczba-link bez podkreślenia tekstu, z akcentową linią pod spodem; na telefonie metryki w dwóch kolumnach |
| Tokeny | Bez zmian wartości. Nowy `--review-text` (#c5d0e0) dla czytelnego tekstu stanów review; tło kart aplikacji zostaje #111c30 (ciemniejsze niż #14243D strony, bo UI operacyjne jest gęstsze) |

## 3. Weryfikacja

- `designTokens.test.ts`: kontrast WCAG 2.2 AA liczony z tokenów w `styles.css` (tekst ≥ 4,5:1 na każdej powierzchni, ramki stanów i focus ≥ 3:1), każdy ton ma własną, inną ikonę, globalne wyłączenie animacji przy `prefers-reduced-motion`.
- `AppShell.test.tsx`: grupy i kolejność, `aria-current`, ukrywanie grup bez widocznych pozycji dla roli, menu telefonu z `aria-expanded`/`aria-controls`, Escape i powrót fokusu.
- Afi w 16/24/32/64 px na tle aplikacji i na jasnym: w 32 px sylwetka i oczy czytelne, w 16 px oczy na granicy (favicon zostaje sylwetką z oczami, bez detali). Zrzut: `/mnt/project-files/platform/pscp-071/afi-rozmiary.png`.
- Zrzuty przed i po (przegląd, flota, kampania, telefon, otwarte menu) w `/mnt/project-files/platform/pscp-071/`.

## 4. Następny etap (po akceptacji)

Ekrany po kolei: mniej zagnieżdżonych ramek (sekcja jako nagłówek i linia zamiast karty w karcie), formularze dodawania (zadania, wyjątki, komunikacja) zwinięte pod przyciskiem, jednolita karta metryki z mianownikiem i czasem (docs/11). Pliki kanoniczne w `assets/` nadal w starej palecie (decyzja właściciela z docs/10).
