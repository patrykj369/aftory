# 15. Aftory — art direction witryny (v14, Cobalt Blue)

[Indeks](../README.md) · [Marketing website](12_MARKETING_WEBSITE.md) · [Brand identity](10_BRAND_IDENTITY.md) · [Mascot system](13_MASCOT_SYSTEM.md)

Status: v14, propozycja do przeglądu właściciela w PR #3 (PSCP-072). v14 to brief „Cinematic Experience & Visual Refinement” z 2026-11-30: ta sama narracja i te same sceny co v13, nowa paleta Cobalt Blue, wspólny system ruchu, kadry ultrawide i poprawki czytelności. Dokument opisuje kierunek wizualny, z którego wynikają sceny strony; nie zmienia wymagań informacyjnych z [12_MARKETING_WEBSITE.md](12_MARKETING_WEBSITE.md).

## 1. Idea

Strona pokazuje **sam produkt w przestrzeni**: prawdziwe widoki Aftory (rejestr wydań, rekord dowodu, topologia instalacji, kampania, baza instalacji) leżą jako żywy HTML na fizycznych taflach z ciemnego szkła w metalowej ramie, stojących w oświetlonym, ciemnym studiu. Obok nich stoją miejsca, do których trafia wydanie: szafy serwerowe klienta, rząd szaf w centrum danych (instalacja w chmurze) i stacja robocza. Kamera prowadzona przewijaniem przechodzi między nimi. Niebieskie światło dowodu (Cobalt) zapala się wyłącznie tam, gdzie produkt ma potwierdzone dane.

Zmiana kierunku z 2026-11-30 (decyzja właściciela „Produkt w przestrzeni”): abstrakcyjne metafory (moduły z pinami, szklane kapsuły, pierścienie, „Evidence Core” przypominający procesor) nie mówiły, czym jest Aftory. Każda scena ma być czytelna jako „to Aftory robi X” bez podpisu. Hero pokazuje rząd szaf serwerowych (prośba właściciela): forma chmury okazała się nieczytelna, więc chmury nie przedstawiamy żadnym symbolem, tylko jako szafy w centrum danych z etykietą.

Modele infrastruktury przedstawiają rodzaje środowisk klienta, nie sprzęt na sprzedaż; Aftory jest oprogramowaniem uruchamianym na infrastrukturze klienta.

Referencje (nagrania dostarczone przez właściciela) wyznaczają poziom realizacji: obiekt w ciemnym planie, światło odsłaniające formę, kamera prowadzona przewijaniem, materiały o realnej grubości. Nie przejmujemy z nich kolorów, symboliki, modeli, tekstów ani układów.

## 2. Paleta

| Rola | Wartość | Użycie |
|---|---|---|
Decyzja właściciela z 2026-11-30: „Tylko Cobalt Blue”, potem „Afiego i kolory stanów też zmień w kolorystyce Cobalt Blue” i „wszystko tworzymy w tejże kolorystyce”. Limonka z v13 nie występuje już na stronie, w renderach ani na Afim.

| Rola | Token | Wartość | Użycie |
|---|---|---|---|
| Tło | `--bg` | `#0B1220` | strona |
| Tło głębokie | `--bg-deep` | `#070C17` | pasy sekcji, wygaszenia krawędzi scen |
| Powierzchnia | `--surface` | `#14243D` | karty, okna produktu |
| Uniesiona | `--elevated` | `#1B2E4D` | menu, szczegóły |
| Krawędź | `--border` | `#2A3E61` | obramowania |
| Tekst | `--text` | `#F2F6FC` | nagłówki, treść |
| Tekst wtórny | `--muted` | `#A3B1C7` | leady, opisy |
| Akcent jasny | `--accent` | `#80B5FF` | tekst i linie akcentu, focus, Afi, światło dowodu |
| Akcent wypełnienie | `--accent-fill` | `#2968E8` | CTA (biały napis), wypełnienia |
| Stan: potwierdzony | `--verified` | `#80B5FF` | tylko z ikoną i słowem |
| Stan: dotknięty | `--affected` | `#F2F6FC` | biały z ikoną ostrzeżenia, nie czerwony |
| Stan: do przeglądu / nieaktualny | `--review` | `#94A3BB` | szary niebieski |
| Stan: nieznany | `--unknown` | `#7D8CA6` | ciemniejszy szary, w scenie puste gniazdo bez światła |
| Informacja | `--info` | `#5E92F5` | podpowiedzi |

Kontrast na `#0B1220`: `#80B5FF` 8.9:1, `#5E92F5` 6.2:1, `#2968E8` 3.8:1 (tylko duże elementy i wypełnienia), biały na `#2968E8` 4.6:1. Stany nigdy nie są rozróżniane samym kolorem: zawsze ikona i słowo (paleta stanów jest celowo wąska). Akcent zajmuje mniej niż 3% kadru poza CTA i Afim. Pliki kanoniczne w `assets/` (znak, Afi) pozostają bez zmian, dopóki właściciel nie zdecyduje o zmianie poza stroną.

## 3. Typografia

Inter (lokalnie, `@fontsource-variable/inter`). H1 64–88 px, nagłówki sekcji 44–64 px, nagłówki scen 30–42 px, treść 16–18 px, interlinia nagłówków 1.0–1.1, szerokość treści do 1440 px. Układy asymetryczne: tekst zajmuje 35–40% szerokości, obiekt sięga krawędzi viewportu. Tekst nigdy nie jest renderowany w teksturach 3D; etykiety w scenach są żywym HTML pozycjonowanym kotwicami eksportowanymi z Blendera.

## 4. Materiały

Wszystkie materiały są proceduralne (Principled BSDF w Blenderze, `web/site/render/lib.py`):

- **anodowane aluminium grafitowe**: metal 0.85, warstwa coat 0.15, mikronierówność z szumu, chropowatość 0.36–0.58;
- **szczotkowany ciemny metal**: anizotropia 0.8, kierunkowy szum wydłużony wzdłuż krawędzi (ramy tafli, fronty serwerów, zero licencji);
- **satynowy plastik**: coat 0.35, lekka podpowierzchniowość i sheen (Afi);
- **ciemne szkło techniczne**: ekrany tafli (powłoka coat 1.0, prawie czarne, pod żywym HTML);
- **emisja kobaltowa** (`#4F8CFF`/`#80B5FF`): sterowana z kodu stanem sceny, domyślnie 0;
- **fazy, mikrostruktura**: bevel z utwardzonymi normalnymi, szczeliny wentylacyjne i kieszenie dysków jako osobne bryły.

Każda bryła ma realną grubość i fazowane krawędzie. Nie używamy płaskich gradientów udających bryłę.

## 5. Światło

- **key**: duży prostokąt z lewej i z góry (ok. 50° nad podłogą), poza kątem lustrzanym kamery, więc nie tworzy białej plamy na szkle;
- **rim**: długi pasek za obiektem, rysuje krawędzie i fazy;
- **fill**: słaby, od strony kamery;
- **kick**: niski pasek wydobywający linię przedniej fazy;
- **praktyczne światła stanu**: diody serwerów i stacji oraz ścieżki w podłodze, sterowane stanem sceny (biały: wysłane, niebieski: potwierdzone dowodem, chłodna biel z ikoną na stronie: dotknięte, szary: nieaktualne, brak światła: nieznane).

v14: key i światło górne ×0.62, fill ×1.6 (cienie czytelne, nie czarne), wysoki chłodny rim `#80B5FF` 520 W nad planem rysuje krawędzie bez blików na podłodze; podłoga `#07090D`, chropowatość ≥ 0.56. Kontaktowe cienie i odbicia na ciemnej, półpołyskliwej podłodze. Widok AgX (Medium High Contrast). Bez bloomu, bez neonowych obrysów, bez losowych cząsteczek.

## 6. Obiekty

**Tafla produktu** (`render/panels.py`): płyta z ciemnego szkła w szczotkowanej ramie, z grubością i fazą, na stopce. Ekran w renderze jest prawie czarny; Blender eksportuje dla każdej klatki cztery rzutowane narożniki ekranu (kotwica `{q, z}`), a strona kładzie na nich żywy widok Aftory macierzą `matrix3d` (homografia, `src/cinema/quad.ts`). Tekst interfejsu nigdy nie trafia do tekstur.

**Szafa serwerowa** (`render/infra.py`): rama, boki, jednostki z frontami, szczeliny, kieszenie dysków, białe diody pracy i niebieskie diody dowodu na każdej jednostce.

**Stacja robocza**: biurko z monitorem i obudowa z paskiem stanu.

**Ścieżki**: kanały w podłodze ze światłem; impulsy biegną nimi od wydania do instalacji i od instalacji z powrotem do konsoli Aftory.

## 7. Afi

Model 3D budowany z kanonicznej ścieżki `assets/afi.svg` (`render/afi.py`): sylwetka z przodu jest dokładnie kanoniczna, bryła ma zaokrąglony profil (przód 0.30, tył 0.24 wysokości), satynowy plastik w kolorze Afi. Bez kończyn i anten.

Twarz nie jest modelowana. Strona rysuje oczy i miny na żywo (SVG) na płaszczyźnie wyznaczonej trzema punktami eksportowanymi z Blendera dla każdej klatki, więc wzrok może śledzić obiekty sceny z inercją sprężyny. Stany: idle, obserwacja, skupienie, analiza, potwierdzenie, zaskoczenie, oczekiwanie, uśmiech. Afi siedzi na szafie serwerowej klienta (hero, historia, integracje, finał). Reaguje na zdarzenia i czas, nigdy nie jest źródłem stanu bezpieczeństwa: stan każdej instalacji wynika z dowodu widocznego w scenie i w widoku Aftory.

## 8. Storyboard

| Sekcja | Kompozycja | Ruch |
|---|---|---|
| Nawigacja | 72–80 px, logo / linki / język + CTA, przezroczysta, ciemne tło po przewinięciu | 250 ms |
| Hero „szafy serwerowe” | 100svh, tekst 35–40% z lewej, rząd czterech szaf z Afim na pierwszej po prawej, kamera ok. 13° nad podłogą, 35° obrotu, 50 mm | intro 0–3 s: kompozycja od razu, sweep światła 0.3–0.9 s, najazd 0.6–1.4 s, ścieżka wydania wzdłuż rzędu 1.1–1.8 s, Afi budzi się 1.5–2.2 s, diody dowodu zapalają się szafa po szafie 2.0–3.0 s (jeden serwer zostaje ciemny); potem spokój |
| Hero → historia | ten sam plan i ta sama kamera | przewijanie: maska tekstu, odjazd, odsłonięcie rzędu szaf w centrum danych, stacji roboczej i konsoli Aftory (0–20%), potem dni |
| Historia „40 dni” | dni 0/2/5/9/40 i kulminacja, ok. 640vh | konsola Aftory w planie pokazuje widok bazy instalacji na żywo (stany z `src/demo/story.ts`); dzień 2 białe impulsy do trzech instalacji; dzień 5 niebieskie impulsy dowodów wracają do konsoli; dzień 9 serwer w ciepłym świetle wraca do 4.2.0; dzień 40 światło stacji gaśnie do szarego; kulminacja: opublikowane 3/3 ≠ potwierdzone 1/3 |
| Features | centralny nagłówek, potem cztery sceny 85–90% szerokości z taflami Aftory | Buildy: dwie tafle z widokiem wydania 4.2.1 (build-431 i build-432), porównanie skrótów; Dowody: impuls od serwera do tafli z rekordem dowodu; Węzły: cztery serwery z własnymi diodami stanu i topologia na tafli; Kampanie: wysoka tafla z kampanią, trzy instalacje zapalają się, czwarta zostaje ciemna, zamknięcie zablokowane |
| Fleet | rząd szaf w centrum danych (chmura), szafa klienta i stacja robocza w jednym planie, z żywymi kartami instalacji | kamera przesuwa się wzdłuż nich przewijaniem |
| Integracje „Orbital Ecosystem” | szafa serwerowa z Afim w centrum (Aftory działa u klienta), metalowe tabliczki na orbicie | tabliczki przechodzą przed i za obiektem; hover/focus zatrzymuje tabliczkę i pokazuje opis; planowane integracje oznaczone jako planowane |
| Evidence Gap Lab | okno produktu w przestrzennym planie, perspektywa przy wejściu, frontalne przed interakcją | wyniki z realnego solvera, logika bez zmian |
| Role | jedna duża prezentacja tego samego interfejsu, przełączany kontekst roli | 400–700 ms |
| Licencja „Monumental Zero” | szczotkowane metalowe zero, 50–60% szerokości, architektoniczne płaszczyzny, Afi u podstawy | ograniczony obrót i przesuwające się światło przy przewijaniu |
| Finał i stopka | moduł wydania 4.2.1: trzy gniazda z niebieskimi pieczęciami dowodu i czwarte puste ze słabym światłem oczekiwania (luka zostaje widoczna, nic nie jest „całe zielone”), etykiety stanów na gniazdach, Afi obok, CTA | powolny, ograniczony obrót kamery; znak słowny stopki z Afi jako „o” |

## 9. System ruchu

| Klasa | Czas | Przykład |
|---|---|---|
| mikro | 120–200 ms | hover, focus, przełącznik języka |
| UI | 250–450 ms | nagłówek po przewinięciu, panele |
| mechaniczny | 500–900 ms | moduł wsuwa się, karta jest składana |
| kamera | 800–1600 ms lub przewijanie | najazdy, zmiany planu |

Jeden ruch główny na scenę i kilka drugorzędnych. Sceny przewijane są funkcją postępu (ta sama pozycja przewinięcia daje zawsze tę samą klatkę), więc są odwracalne, odporne na szybkie przewijanie, zmianę rozmiaru i odświeżenie w połowie sekcji. Przewijanie jest natywne. Afi używa sprężyn; ruch bezczynny jest wolny. Zakazane: powtarzane fade-in + translateY, siatki bez znaczenia, unoszące się kostki.

**Wspólny reżyser ruchu (v14, `src/cinema/director.ts`).** Jeden nasłuch `scroll`, `resize` i `pointermove` oraz jedna pętla `requestAnimationFrame` dla wszystkich scen. Sceny się rejestrują; `IntersectionObserver` mówi, które są blisko (150% wysokości ekranu, wtedy ładują klatki) i która jest aktywna (`data-scene` na `<html>`). Nic nie liczy się dla scen poza ekranem.

**Kursor.** Jedna sprężyna (k = 70) wygładza pozycję wskaźnika do zakresu −1…1, tylko dla myszy (`hover: hover` i `pointer: fine`) i bez `prefers-reduced-motion`; po opuszczeniu okna wraca do środka. Paralaksa przesuwa cały plan (obraz i wszystko, co jest na nim zakotwiczone) o ±14/9 px, a kolumnę tekstu o ±4/3 px w przeciwną stronę. Płaskie obrazy nigdy nie są obracane (brak fałszywego 3D).

**Afi.** Patrzy na obiekt, który scena mu wskazuje (kotwica), a gdy scena nic nie wskazuje, na kursor; mruga co 2.6–6.4 s, tylko gdy scena jest widoczna. Narracja ma pierwszeństwo przed kursorem. Miny wynikają z czasu i postępu sceny, nigdy ze stanu bezpieczeństwa.

**Klatki (`src/cinema/useScrub.ts`).** Rozdziela klatkę żądaną (z przewinięcia), wczytaną (blob) i wyświetlaną (zdekodowany `ImageBitmap`); etykiety i ekrany zawsze liczą się z klatki wyświetlanej, więc nie rozjeżdżają się przy szybkim przewijaniu. Okno dekodowania ±8 klatek w budżecie 96 MB na scenę, do 4 równoległych pobrań, najbliższe pierwsze. Scena jest widoczna dopiero po narysowaniu pierwszej klatki; utrata kontekstu canvas przerysowuje klatkę.

**Kadrowanie.** Kolumna tekstu jest bezpieczną strefą. Obraz jest kadrowany tak, by obiekty sceny (zakotwiczone, z części ruchu, w której scena się zatrzymuje) nie wchodziły pod tekst, a druga strona planu nie była ucięta; gdy plan nie mieści się obok tekstu, obraz oddala się do 1.3× względem wypełnienia, a krawędzie obrazu wygaszają się w tło. Etykieta, która trafiłaby na tekst, przechodzi na drugą stronę; etykiety, które wpadłyby na siebie albo na żywy ekran, rozsuwają się w pionie (z pamięcią poprzedniego położenia, bez skakania).

## 10. Technologia

Hybryda wybrana pod kątem jakości i kosztu na urządzeniu użytkownika:

1. **Blender 5 (bpy) + Cycles**, sceny budowane wyłącznie kodem w `web/site/render/` (bez pobieranych modeli, tekstur, HDRI). Każda scena jest czystą funkcją czasu albo postępu, co daje deterministyczne klatki.
2. **Prerender** zamiast WebGL: fotorealistyczne światło i materiały kosztują przeglądarkę tyle co dekodowanie obrazu. Intro hero jest wideo (H.264 i AV1/VP9), sceny przewijane są sekwencjami WebP rysowanymi na `<canvas>`.
3. **Kotwice**: dla każdej klatki Blender eksportuje JSON z rzutami punktów (twarz Afi, instalacje, narożniki ekranów tafli). Strona pozycjonuje na nich żywe SVG/HTML: twarz Afi, etykiety stanów i całe widoki Aftory na ekranach (homografia `matrix3d`).
4. **GSAP** (już w projekcie, ładowany leniwie) tylko do mapowania przewijania na postęp i do ruchu UI.

Ograniczenia: render na CPU w kontenerze (ok. 50 s na klatkę 1600×900). Rendery v14 powstają na karcie właściciela (RTX 4060 Laptop, OptiX, 24 próbki): ok. 9.5 s na klatkę 2560×1440, 13 s na 3440×1440, 19 s na 5120×1440. Czas renderu nie jest miarą wydajności strony; wydajność w przeglądarce mierzymy osobno.

### Kadry i profile jakości (v14)

Każda scena przewijana i hero mają do trzech **kadrów** o tym samym pionowym polu widzenia (`AFTORY_ASPECT`, czujnik dopasowany w pionie, przesunięcie obiektywu przeliczone `fix_shift()`): kadr własny sceny (16:9 albo 2:1), 21:9 (2.39) i 32:9 (3.56). Kadr szerszy pokazuje ten sam plan pośrodku i więcej przestrzeni po bokach, więc monitor 3440 albo 5120 px nie dostaje obrazu 1240 px na czarnym tle. Kotwice kadrów szerokich nie są eksportowane osobno: strona liczy je `x' = 0.5 + (x − 0.5) · bazowe / szerokie` (sprawdzone na eksportach Blendera: błąd maks. 7·10⁻⁵).

| Kadr | Wysokości profili | Dla okien |
|---|---|---|
| własny (16:9 / 2:1) | 540, 900, 1440 | do ok. 2.06:1 |
| 21:9 | 1080, 1440 | ok. 2.06–2.92:1 |
| 32:9 | 1440 | szersze |

Strona wybiera kadr najbliższy proporcjom okna, a w nim najmniejszy profil, który pokrywa scenę przy gęstości ekranu (maks. 2×); profile są wyłącznie zmniejszeniami renderu (Lanczos), nigdy powiększeniami. `render/render_all.sh` renderuje wszystko, `encode_tracks.py` koduje kadr sceny i dopisuje go do `src/cinema/tracks.json`, `encode_hero.sh` i `hero_tracks.py` robią to samo dla hero (`public/cinema/hero/<kadr>/`, `src/cinema/hero-tracks.json`).

## 11. Budżet wydajności

| Pozycja | Budżet |
|---|---|
| LCP | ≤ 2.5 s (poster hero jako `<img fetchpriority="high">`, AVIF/WebP) |
| CLS | 0 (wszystkie media mają stałe proporcje) |
| INP | ≤ 200 ms |
| JS początkowy | bez wzrostu względem v12 poza loaderem sekwencji (< 4 kB gz) |
| Poster hero | ≤ 120 kB |
| Intro hero | ≤ 1.2 MB, start po LCP |
| Sekwencje przewijane | ładowane, gdy sekcja zbliża się do widoku; na telefonie co druga klatka w mniejszej rozdzielczości |
| Pamięć | pula zdekodowanych klatek z limitem, zwalniana poza widokiem |
| Lighthouse | Performance ≥ 90 (cel 95+), A11y/BP/SEO 100 |

Bez WebGL nic się nie zmienia (scena nie wymaga WebGL). `prefers-reduced-motion`: intro nie jest odtwarzane, sceny pokazują kluczowe klatki statycznie, historia jest listą dni.
