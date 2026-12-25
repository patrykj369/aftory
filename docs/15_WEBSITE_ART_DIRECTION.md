# 15. Aftory — art direction witryny (v15, scena na żywo)

[Indeks](../README.md) · [Marketing website](12_MARKETING_WEBSITE.md) · [Brand identity](10_BRAND_IDENTITY.md) · [Mascot system](13_MASCOT_SYSTEM.md)

Status: v15 z 2026-12-24, propozycja do przeglądu właściciela (PSCP-072). Narracja i paleta zostają z v14, która jest na `main`. Kolejność sekcji zmienia się w jednym miejscu: licencja stoi zaraz po cenniku, a pytania po niej. Zmienia się sposób powstawania obrazu: gotowe klatki z Blendera (93 MB) zastępuje jedna scena 3D rysowana na żywo w przeglądarce (§10). Prośba właściciela: mocniejsze animacje, grafika i przejścia. Dokument opisuje kierunek wizualny; nie zmienia wymagań informacyjnych z [12_MARKETING_WEBSITE.md](12_MARKETING_WEBSITE.md).

## 1. Idea

Strona pokazuje **sam produkt w przestrzeni**: prawdziwe widoki Aftory (wydanie, rekord dowodu, instalacja, kampania, baza instalacji) świecą na ekranach stojących w tej samej przestrzeni. Obok nich stoją miejsca, do których trafia wydanie: szafy serwerowe klienta, rząd szaf w centrum danych (instalacja w chmurze) i stacja robocza. Kamera prowadzona przewijaniem przelatuje między nimi bez cięć. Niebieskie światło dowodu (Cobalt) zapala się wyłącznie tam, gdzie produkt ma potwierdzone dane.

Zmiana kierunku z 2026-11-30 (decyzja właściciela „Produkt w przestrzeni”): abstrakcyjne metafory (moduły z pinami, szklane kapsuły, pierścienie, „Evidence Core” przypominający procesor) nie mówiły, czym jest Aftory. Każda scena ma być czytelna jako „to Aftory robi X” bez podpisu. Hero pokazuje rząd szaf serwerowych (prośba właściciela): forma chmury okazała się nieczytelna, więc chmury nie przedstawiamy żadnym symbolem, tylko jako szafy w centrum danych z etykietą.

Modele infrastruktury przedstawiają rodzaje środowisk klienta, nie sprzęt na sprzedaż; Aftory jest oprogramowaniem uruchamianym na infrastrukturze klienta.

Referencje (nagrania dostarczone przez właściciela) wyznaczają poziom realizacji: obiekt w ciemnym planie, światło odsłaniające formę, kamera prowadzona przewijaniem, materiały o realnej grubości. Nie przejmujemy z nich kolorów, symboliki, modeli, tekstów ani układów.

## 2. Paleta

**Od 2026-12-25 (PSCP-138, decyzja właściciela):** strona ma dwa motywy, ciemny i jasny, z przełącznikiem w górnym pasku. Bez wyboru idzie za systemem. Stany mają własne kolory, te same co w aplikacji ([docs/63 §13](63_DESIGN_SYSTEM_UI.md)): podatna jest czerwona, naprawiona zielona, nieaktualna bursztynowa. Marka i Afi zostają kobaltowe, a potwierdzone lampki na szafach też, żeby z daleka odróżniały się tylko te czerwone.

Jasna scena 3D to ta sama hala w dzień: `src/stage/paint.ts` podaje kolory stanów i ekranów dla obu motywów, a zmiana motywu nie wczytuje strony od nowa. Obrazy zapasowe i zrzuty aplikacji są w dwóch kompletach.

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

Inter (lokalnie, `@fontsource-variable/inter`). Rozmiary tekstu obok obrazu wynikają z okna (`--u`, setna część sceny do 2.39:1), więc okno 3440 px wygląda jak 1440 px w większej skali. Interlinia nagłówków 1.0–1.1. Tekst zajmuje 36% szerokości, obraz resztę; w oknie wyższym niż szersze (20:21) obraz jest nad tekstem.

Widoki na ekranach w scenie rysuje `src/stage/screens.ts` tym samym krojem, z tych samych tekstów PL/EN i danych co reszta strony. Nie ma tekstu zapisanego w obrazach poza obrazami zapasowymi, które powstają z tej samej strony. Etykiety stanów są zwykłym HTML nad obrazem. Każda scena ma opis dla czytników ekranu, a podpisy, które akurat nie są widoczne, zostają dla nich dostępne.

## 4. Materiały

Jeden shader rysuje wszystkie bryły. Kolor, chropowatość, metaliczność i wzór powierzchni są zapisane w wierzchołkach (`src/stage/geo.ts`, `models.ts`), bez tekstur z plików:

- **lakierowana i szczotkowana stal**: obudowy, ramy, zero licencji; odbicia lamp przesuwają się po niej, gdy kamera się rusza;
- **perforacja, szczeliny i porty**: fronty serwerów, liczone w shaderze z wygładzaniem zależnym od odległości, więc nie migoczą;
- **ciemne szkło**: ekrany;
- **satyna z lekkim podświetleniem**: Afi;
- **światło stanu**: listwa na szafie, pierścień gniazda, pasek na stacji.

Bryły mają grubość i fazowane krawędzie. Formy są ogólne: bez logo i bez wzoru konkretnego producenta.

## 5. Światło

- **pomieszczenie**: światło i odbicia pochodzą z mapy otoczenia zbudowanej z prostokątów, które świecą (lampy pod sufitem, poświata na końcu hali, pionowe softboxy w studiu), rzutowanej na ściany, więc odbicia zgadzają się z miejscem;
- **podłoga**: prawdziwe odbicie lustrzane, rozmyte tym mocniej, im dalej od obiektu;
- **mgła**: rzadka, chłodna, jaśniejsza w stronę głębi hali;
- **światła stanu**: biały pulsuje wolno (oczekuje), niebieski świeci stale (potwierdzone), biały z ikoną miga krótko w chwili zmiany (podatne), szary jest przygaszony (nieaktualne), brak światła oznacza nieznane;
- **obiektyw**: głębia ostrości, delikatna poświata wokół źródeł światła, wygaszenie do koloru strony pod tekstem, krzywa AgX.

Bez neonowych obrysów, losowych cząsteczek i kolorów spoza palety.

## 6. Obiekty

Wszystkie powstają z kodu w `src/stage/models.ts`; nic nie jest pobierane.

- **Szafa serwerowa** 19″ z ramą, przełącznikami, serwerami z kieszeniami dysków i listwą światła stanu: 14 szaf klienta z przodu i kilkaset w głębi hali (instancje, pięć poziomów szczegółu).
- **Mała szafa z serwerem** w sekcji instalacji: pięć urządzeń, po jednym na usługę z `deploy/compose.yaml`.
- **Duży ekran** z bazą instalacji i **stacja robocza** z monitorem i komputerem.
- **Ścieżka w podłodze**: droga wydania wzdłuż szaf klienta, obok stacji, do alejki w chmurze; dowody wracają nią w drugą stronę.
- **Moduł wydania** z tabliczką (wersja, build, skrót SHA-256) i czterema gniazdami, w które wchodzą pieczęcie dowodów.
- **Tabliczki źródeł danych** na orbicie modułu i **metalowe zero** licencji.

## 7. Afi

Bryła powstaje z kanonicznej ścieżki w `assets/mascot/afi.json` (`src/stage/afi.ts`), więc sylwetka z przodu jest dokładnie kanoniczna. Twarz to te same miny z tego samego pliku. Bez kończyn i anten.

Afi patrzy na to, o czym mowa: na jadące wydanie, na szafę, która wróciła do starej wersji, na wybraną integrację, a w chwilach spokoju na kursor. Mruga, podskakuje i uśmiecha się w odpowiedzi na zdarzenie i czas. Nigdy nie jest źródłem stanu bezpieczeństwa: stan każdej instalacji wynika z dowodu widocznego na ekranie i na etykiecie.

## 8. Storyboard

| Sekcja | Obraz | Ruch |
|---|---|---|
| Hero | hala z rzędem szaf, Afi na pierwszej, tekst z lewej (na telefonie nad szafami) | lampy zapalają się od głębi hali, wydanie przejeżdża wzdłuż rzędu, szafy zapalają się po kolei (jedna zostaje ciemna), Afi budzi się; razem 4,2 s |
| Historia „40 dni” | ta sama hala, bez cięcia: z podłogi wysuwa się duży ekran, wchodzi stacja robocza | dzień 0: wydanie mija trzy instalacje; dzień 2: ekran z bliska, potem lot przy podłodze za wydaniem; dzień 5: przelot alejką w chmurze, szafy zapalają się tuż przed kamerą; dzień 9: szafa z Afim wraca do 4.2.0; dzień 40: światło stacji gaśnie; na koniec wjazd w ekran do liczb 3/3 i 1/3 |
| Opublikowana ≠ potwierdzona | ta sama hala tuż po historii, bez cięcia; nad trzema instalacjami trzy duże światła | trzy światła zapalają się, dwa gasną, licznik schodzi z 3 na 1; dzieje się samo, gdy sekcja wejdzie na ekran |
| Funkcje | cztery rozdziały w jednym przejeździe przez studio | dwa buildy 4.2.1 obok siebie i światło, które je porównuje; dowód wlatuje do gniazda i zapisuje rekord; trzy kolejne stany; kampania, w której czwarta instalacja nie odpowiedziała i zamknięcie jest zablokowane |
| Planer, cennik | otwarte plansze w HTML, w planerze sprawdzenia połączone kablami ze światłem | wstają w perspektywie, gdy wchodzą w ekran |
| Role | dziewięć świateł instalacji i cztery pytania | te same światła zjeżdżają do grup, a liczby odpowiadają na wybrane pytanie; na wejściu pytania zmieniają się raz same, każde stoi 8 s, a wskazanie myszą zatrzymuje czas |
| Instalacja | mała szafa, obok polecenia z docs/49 i nazwy usług | polecenia wpisują się same, urządzenia wsuwają się na szyny i zapalają w kolejności startu usług |
| Flota | hala z góry | kamera wznosi się i obraca, światła instalacji zapalają się od przodu; część zostaje podatna, nieaktualna albo nieznana |
| Integracje | moduł wydania z Afim i sześć tabliczek na orbicie | wybrana (mysz, klawiatura, dotyk) wychodzi do przodu, a jej światło wpada do modułu |
| Licencja | metalowe zero wysokości 3,2 m | światło obiega metal, kamera przelatuje przez środek zera |
| Finał i stopka | moduł z trzema pieczęciami i czwartym pustym gniazdem, Afi na module | pieczęcie wlatują, kamera powoli krąży; w stopce znak słowny z Afim jako „o” |
| Podstrony | tekst | miękkie przejście między stronami, nagłówek i Afi zostają na miejscu (View Transitions, gdzie przeglądarka je zna) |

## 9. System ruchu

| Klasa | Czas | Przykład |
|---|---|---|
| mikro | 120–200 ms | hover, focus, przełącznik języka |
| UI | 250–450 ms | nagłówek po przewinięciu, panele, etykiety |
| mechaniczny | 500–900 ms | podpis wchodzi, wiersz cennika się przesuwa |
| kamera | przewijanie | przejazdy między ujęciami |

**Kamera (`src/stage/shots.ts`).** Ujęcie mówi, co ma być widać, z której strony i ile metrów ma się zmieścić. Odległość i kadr wynikają z okna i ze zmierzonych bloków tekstu, więc to samo miejsce strony pokazuje to samo na telefonie i na monitorze 21:9, a obiekt nie wchodzi pod tekst. Między ujęciami wartości biegną jedną gładką krzywą, która nigdy nie wychodzi poza sąsiednie ujęcia. Test sprawdza to dla każdej sceny w 13 rozmiarach okna.

**Przewijanie jest natywne.** Kamera podąża za stroną na krótkiej sprężynie bez odbicia, więc skok kółka myszy staje się płynnym ruchem, a pozycja przewinięcia zawsze odpowiada temu samemu obrazowi. Ruch jest odwracalny i odporny na zmianę rozmiaru okna.

**Styki.** Warstwa 3D jest jedna i stoi za całą stroną. Sekcje bez obrazu leżą nad nią, a ich krawędź rozpływa się na 46% wysokości okna. Tekst obok obrazu pojawia się i znika razem z nim.

**Kursor.** Scena lekko się pochyla, a na podłodze idzie za kursorem słabe światło. Tylko mysz.

**Podpisy.** Jeden naraz. Licznik dni biegnie tylko wtedy, gdy żaden podpis nie jest widoczny.

Zakazane: powtarzane fade-in + translateY jako jedyny pomysł, siatki bez znaczenia, unoszące się kostki, przejmowanie przewijania.

## 10. Technologia

**Decyzja (v15, propozycja Claude do akceptacji właściciela): scena rysowana na żywo zamiast gotowych klatek.** Klatki z Blendera miały sztywną kamerę i 93 MB plików, każda zmiana ujęcia wymagała godzin renderu, a etykiety trzeba było dopasowywać do obrazu. Scena na żywo ma dowolną liczbę klatek, kadr dopasowany do okna, odbicia i światło, które reagują na ruch, a waży około 170 kB (gzip).

- **three.js 0.187.0 (MIT)** jako warstwa nad WebGL 2; materiały, światło, lustro podłogi i obiektyw to własne shadery (`src/stage/glsl.ts`). Bez modeli, tekstur i HDRI z zewnątrz.
- **Pobieranie:** tekst strony jest od razu, kod sceny dochodzi po pierwszym rysowaniu, studio (sceny od „Funkcji” w dół) dopiero w pobliżu tych sekcji.
- **Jakość:** cztery stopnie (rozdzielczość, wygładzanie krawędzi, odbicia, głębia ostrości). Przed zapaleniem świateł strona mierzy, ile trwa jedna klatka, i wybiera stopień. Gdy przewijanie zwalnia poniżej ok. 50 klatek na sekundę, schodzi o stopień; gdy strona stoi, próbuje wejść wyżej. Po 25 s bez ruchu obraz zastyga, a w ukrytej karcie nic się nie liczy.
- **Gładkie krawędzie** powstają z kilku kolejnych klatek: każda pobiera próbki w innym miejscu piksela, a poprzednie przesuwają się razem z obrazem. Rozmycie w ruchu wynika z ruchu kamery i brył.
- **Zintegrowana karta graficzna jest celem, nie wyjątkiem.** Gdy kamera się rusza i karta nie nadąża, strona liczy mniej punktów, a gdy kamera staje, wraca pełna rozdzielczość. Na ekranach szybszych niż 60 Hz obrazy pojawiają się wtedy w równym tempie, zwykle co drugie odświeżenie.
- **Obrazy zapasowe** (`public/stage/`, jasne w `public/stage/light/`, AVIF i WebP): przy ograniczonym ruchu, oknie niższym niż 520 px, oszczędzaniu danych, braku WebGL albo zbyt wolnej karcie każda sekcja pokazuje obraz tej samej sceny, a historia i rozdziały są listą. Robi je `scripts/stills.mjs` z prawdziwej strony. Po zmianie sceny, ujęcia albo tekstu na ekranie trzeba je zrobić od nowa; test pilnuje tylko, czy są wszystkie pliki.
- **Elementy strony** ruszają się przez CSS i Web Animations API. Biblioteka GSAP wypadła 2026-12-24, bo została jej jedna sekwencja, a miała licencję własnościową.

**Jak dodać scenę:** dopisać część (`Part`: ujęcia, `update(p, zegar)`, etykiety) w `hall.ts` albo `studio.ts`, wstawić na stronie `<Part name="…">` z tekstem, dodać pozycję w `scripts/stills.mjs` i w teście `stage.test.ts`.

Skrypty Blendera w `web/site/render/` zostały tylko te, z których powstają materiały do mediów społecznościowych i ikona kontaktu.

## 11. Budżet wydajności

| Pozycja | Budżet |
|---|---|
| LCP | ≤ 2.5 s: tytuł hero jest tekstem i nie czeka na scenę |
| CLS | 0: sekcje mają stałą wysokość, warstwa 3D jest poza układem strony |
| INP | ≤ 200 ms |
| JS początkowy | ≤ 115 kB gzip |
| Scena 3D | ≤ 180 kB gzip razem ze studiem, po pierwszym rysowaniu |
| Klatka | ≤ 13 ms pracy karty graficznej na wybranym stopniu jakości, także na zintegrowanej |
| Obrazy zapasowe | ≤ 100 kB każdy, wczytywane przy zbliżaniu się do sekcji |
| Lighthouse | Performance ≥ 90 (cel 95+), A11y/BP/SEO 100 |

Przy ograniczonym ruchu, niskim oknie, oszczędzaniu danych i na komputerze bez karty graficznej (także przez zdalny pulpit) strona w ogóle nie pobiera kodu sceny.
