# 11. Aftory — design system v0.7

[Indeks](../README.md) · [Marka](10_BRAND_IDENTITY.md) · [UX](04_WORKFLOWS_UX.md)

Status: znak, kanoniczna paleta i Afi Peak zaakceptowane; pozostałe szczegóły proponowanego systemu do akceptacji. Przywrócono wcześniejsze tokeny v0.5; dodatkowe kolory i efekty z odrzuconej strony v0.6 nie stanowią wymagań. Jeden język wizualny dla marketingu i produktu; marketing jest bardziej przestrzenny, UI operacyjne bardziej zwarte. Dark-first, bez obowiązkowego trybu jasnego w MVP; jasny motyw dopiero po zweryfikowaniu kontrastów i decyzji.

## Tokeny

Decyzja właściciela z 2026-11-30 (PSCP-072, PR #3): strona, Afi i kolory stanów przechodzą na paletę **Cobalt Blue** („wszystko tworzymy w tejże kolorystyce”). Tabela pokazuje tokeny obowiązujące na stronie (`web/site/src/styles.css`); poprzednie wartości v0.7 w ostatniej kolumnie. Pliki kanoniczne w `assets/` nie zostały jeszcze przekolorowane (decyzja właściciela).

| Token | Wartość | Rola | Było (v0.7) |
|---|---|---|---|
| bg | #0B1220 | główne tło | #111210 |
| surface | #14243D | karty i sidebar | #181A17 |
| elevated | #1B2E4D | menu i szczegóły | #20231E |
| border | #2A3E61 | delikatne obramowania | #33372E |
| text | #F2F6FC | tekst | #F2F4ED |
| muted | #A3B1C7 | tekst drugorzędny | #B0B8AA |
| accent | #80B5FF | tekst i linie akcentu, focus, Afi | #D1EE91 |
| accent-fill | #2968E8 | wypełnienie przycisku głównego | (accent) |
| on-accent | #F2F6FC | napis na wypełnieniu akcentu | #151910 |
| verified | #80B5FF | potwierdzone (z ikoną i słowem) | #9DDBB4 |
| affected | #F2F6FC | dotknięte (biel z ikoną ostrzeżenia) | #FFAAA3 |
| review | #94A3BB | niezweryfikowane / konflikt / nieaktualne | #E9C583 |
| unknown | #7D8CA6 | stan nieznany | #B0B8C4 |
| info | #5E92F5 | informacje | #A9C6EF |

Ponieważ paleta stanów jest wąska (odcienie niebieskiego i szarości), stan nigdy nie jest przekazywany samym kolorem: ikona i słowo są obowiązkowe wszędzie, gdzie pojawia się stan.

Nie używamy akcentu marki jako jedynego oznaczenia bezpieczeństwa. Statusy domenowe mapować do wartości backendu, nie wyliczać w UI. Tekst i ikona zawsze niezależne od koloru. Nie nazywać całego klienta „secure”.

Typografia: systemowy sans `Inter` jeśli legalnie i lokalnie dostępny w przyszłości; w prototypie `system-ui, -apple-system, Segoe UI, sans-serif` bez sieci. Mono `ui-monospace` dla hashy, wersji i identyfikatorów. Orientacyjna skala do weryfikacji w projekcie: nagłówki marketingowe responsywne, body 16/1.6; app 13–14/1.5, nagłówek 24–28. Rozmiary nagłówków dopasować do treści, języka i ekranu, nie do referencyjnej witryny. Nie używać bardzo drobnego szarego tekstu do krytycznych informacji.

Spacing 4, 8, 12, 16, 20, 24, 32, 48, 64, 96. Promienie 8/12/18/24; w aplikacji przyciski i pola 8 px, wysokość kontrolek 32 px, skala tekstu 12/13/14/16/20/24 (tokeny w `src/Web/src/styles.css`, docs/63 §4); szerokość marketingu dobrać do treści i czytelności. UI bez ciężkich cieni; rozdzielenie powierzchni tłem i bordą. Tła, efekty, format CTA i kompozycję dobierać indywidualnie, jeśli służą funkcji. Nie narzucać siatki dekoracyjnej ani liczby CTA. Ikony liniowe, 18–20 px. Bez kopiowania assetów lub wprowadzania zewnętrznych zależności bez audytu licencji.

## Komponenty i zachowanie

| Komponent | Reguła |
|---|---|
| Button | Primary kobaltowy (`#2968E8`, biały napis), secondary outline, tertiary tekst; destructive z tekstem i potwierdzeniem; focus, disabled, busy |
| App shell | sidebar 224–248 px z grupami (Produkty i flota, Bezpieczeństwo, Źródła dowodów, Organizacja), topbar z tenantem, breadcrumb, język; na telefonie menu pod przyciskiem, Escape zamyka (docs/63) |
| Data table | filtry i wyszukiwanie, sortowanie, paginacja; status tekstowy, timestamp i źródło, jawny licznik wszystkich wyników; poziomy scroll tylko dla tabeli |
| Detail drawer | jeden wybrany zasób, kontekst podatności, scope i czas; akcje zależne od roli; Escape i przywrócenie fokusu |
| Status | ikona + słowo, tooltip z przyczyną; odróżnij affected, fixed verified, not affected, unknown, review/conflict, exception. Od PSCP-071 pięć tonów `.tag--verified/affected/review/unknown/info`, każdy z własną ikoną 12 px i stylem ramki; mapowanie i uzasadnienie w [docs/63](63_DESIGN_SYSTEM_UI.md) |
| Metric card | jednostka, mianownik, czas snapshotu; brak mylącego procentu „secure” |
| Planner | zakres, luki, koszty, ograniczenia dostępu, warianty, niepokryte luki, status solvera, akceptacja; plan nie zamyka problemu |
| Evidence timeline | observed/received time, źródło, zakres, metoda, identyfikator, utrata ważności i sprzeczności |
| Empty / error / loading | osobne stany, retry, brak danych vs brak wpływu; szkielet z aria-busy; Afi opcjonalnie przy onboarding/empty |
| Import | preview, błędy per rekord, commit, wynik; nie ukrywać niekompletnych mapowań |
| Dialog | role, focus trap, Escape, opis skutku, uzasadnienie przy zatwierdzaniu i audycie |

## Ekrany i hierarchia

Overview: priorytetowe kampanie, rozkład ekspozycji, luki i synchronizacja. Products: wydania, manifest i SBOM. Installations: klient → środowisko → węzły, dowody i kompletność. Vulnerabilities: ocena wydania i dotknięte instalacje. Evidence: obserwacje i historia. Gap Planner: weryfikowalny koszt planu, ograniczenia i niepokryte luki. Campaigns: zadania naprawcze vs weryfikacyjne, komunikacja, status. Integrations: źródła, sync, błędy. Administration: tenant, RBAC, polityki, audyt. Szczegóły przepływów: [04_WORKFLOWS_UX](04_WORKFLOWS_UX.md).

Produkt zachowuje tę samą paletę, znak, typografię i promienie co strona, ale ogranicza ilustracje. Kontekst produktu, tenanta, podatności i czasu musi pozostać przy przejściu pomiędzy Evidence, Installations i Planner. Filtry nie mogą domyślnie usuwać unknown. Nie duplikować ekranów tylko dla marketingowych nazw modułów.

## Dostępność i lokalizacja

Cel WCAG 2.2 AA: tekst standardowy 4.5:1, duży 3:1; elementy interaktywne i focus czytelne. Ręczne testy keyboard, screen reader i zoom 200%; układ od 360 px do 1920 px, brak overflow całej strony, tabela może przewijać się wewnętrznie. Prefer reduced motion, żadnych automatycznych karuzel. Semantyczne nagłówki, landmarki, linki i przyciski; etykiety formularzy, live regions dla zmiany wyniku, unikanie hover-only. EN domyślny, PL przez i18n (zakres pełnej lokalizacji aplikacji zgodny z ADR-012), brak tekstu zaszytego w SVG poza dekoracją. Daty lokalne z możliwością UTC; liczby formatowane lokalnie; rezerwuj miejsce na dłuższe polskie napisy. Strona publiczna ma kompletne PL/EN.

## Afi — komponent marki

Obowiązuje [system maskotki](13_MASCOT_SYSTEM.md). Używaj jednej kanonicznej sylwetki Peak i odrębnych warstw mimiki. Bazowy SVG: [afi.svg](../assets/afi.svg). Nie mieszaj postaci z ikonami statusów. W aplikacji Afi jest opcjonalnym elementem edukacyjnym, nie dekoracją tabel czy incydentów. Brak animacji automatycznych przy `prefers-reduced-motion: reduce`. Wariant 3D to przyszły materiał marketingowy, nie wymóg frontendu MVP.

## Kontrola jakości lokalna

Sprawdź stany wszystkich komponentów, kontrast, nawigację klawiaturą, widoki 360/768/1440 px, brak sekretów i realnych CVE klientów w fixture, poprawność kontekstu w tabelach, stanów unknown i starych dowodów. Zapisz wyniki w PR. Bez GitHub Actions, runnerów, automatycznej publikacji i płatnych usług. Dawne prototypy strony nie są wzorcem estetyki ani implementacji. Wymagania domenowe mają pierwszeństwo przed makietami.


## Zasady samodzielnego projektowania

- Strona i platforma powinny mieć wspólną tożsamość Aftory, lecz odrębne hierarchie właściwe zadaniom użytkownika. UI operacyjne wynika z procesów w [04_WORKFLOWS_UX.md](04_WORKFLOWS_UX.md), nie z wyglądu aplikacji innych firm.
- Nowoczesność oznacza jakość kompozycji, czytelność, spójność mikrodetali i zachowania, a nie określoną listę efektów. Nie stosować automatycznie bento grids, kart w identycznym układzie, pigułek nad nagłówkami, wielkich liczb, neonowych smug, parallaxu, wielobarwnych mozaik ani animacji scroll tylko dlatego, że są modne lub występują w referencji. Żaden z tych motywów nie jest wymagany; uzasadnione powszechne wzorce mogą być użyte, o ile nie tworzą wtórnej kompozycji.
- Każda ilustracja, element interaktywny i efekt ma cel informacyjny, funkcjonalny lub wyraźny związek z własną marką. Dopuszczalne są autorskie eksperymenty. Nie poświęcać dostępności, wydajności ani czytelności dla dekoracji.
- Przed akceptacją nowego designu porównać go z referencjami pod kątem całościowego podobieństwa: sylwetki strony, kolejności sekcji, proporcji, kompozycji, efektów, ilustracji, nawigacji i tekstu. Jeśli po usunięciu logo i zmianie kolorów projekt nadal wygląda jak konkretna cudza witryna, przeprojektować go. Ocena jest jakościowa, nie testem prawnym ani automatycznym dowodem oryginalności.
- W review sprawdzić również brak generycznego copy, sztucznych dashboardów, dekoracyjnych ikon i zbędnych kart. Uzasadnić decyzje potrzebami Aftory; wykazać użyteczność przy kluczowych przepływach, na mobile i desktop. Zob. [12_MARKETING_WEBSITE.md](12_MARKETING_WEBSITE.md).
