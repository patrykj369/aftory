<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 63. Design system w aplikacji: stany, nawigacja, standard enterprise (PSCP-070/071)

[← Synchronizacja CRM i odkrywanie wydań](62_INSTALLED_BASE_SYNC_RELEASE_DISCOVERY.md) · [Nazwa, znak i domena →](64_NAME_TRADEMARK_DOMAIN.md) · [Design system](11_DESIGN_SYSTEM.md) · [Marka](10_BRAND_IDENTITY.md) · [Afi](13_MASCOT_SYSTEM.md)

Status: etap 1 zaakceptowany i scalony (PR #66, 2026-12-17); etapy 2–4 (§5–§7) do akceptacji w PR #67; po nim zadanie zamknięte. (właściciel wybrał to zadanie 2026-12-17, a tego samego dnia poprosił o porównanie z systemami klasy enterprise i dopasowanie do nich, §4). Zmienia wspólną warstwę (tokeny, stany, powłoka aplikacji, tabele, kontrolki), nie treść ani kolejność sekcji ekranów. Sylwetka Afi, znak i paleta Cobalt Blue bez zmian (ADR-017).

## 1. Audyt (lokalna instancja z zestawem demo, 11 ekranów, 1440 px i 390 px)

| Problem | Gdzie | Dlaczego ważny |
|---|---|---|
| Stan bez ikony, odróżniany tylko kolorem i stylem ramki; tekst 11 px | wszystkie znaczniki stanów | docs/11 wymaga ikony i słowa; paleta stanów jest wąska (odcienie niebieskiego) |
| Ten sam wygląd „mocnego” znacznika dla różnych znaczeń: fixed, otwarta kampania, unieważniony token, KEV, termin CRA | `tag--strong` w 15 miejscach | Wygląd sugerował „dobrze”, gdzie znaczenie było odwrotne (KEV, unieważnienie) |
| `affected` przerywaną ramką, cichszy niż „nieoczekiwana różnica” na flocie | ekspozycja, kampanie, przegląd | Najważniejszy stan bezpieczeństwa był wizualnie słabszy niż stany floty |
| Płaska lista 17 pozycji i stale wyłączona pozycja „Dowody” | menu boczne | Wyłączona pozycja wygląda jak błąd; brak struktury przy rosnącej liczbie funkcji |
| Na telefonie poziomo przewijane menu i zawinięty pasek konta zajmują ok. 200 px nad treścią | wszystkie ekrany | Mniej niż 3/4 ekranu na treść, pozycje menu ukryte poza krawędzią |
| Liczby jako podkreślone linki, metryki w jednej kolumnie na telefonie | przegląd, flota | Podkreślenie czyta się jak błąd pisowni; długa kolumna pojedynczych liczb |

## 2. Decyzje (etap 1, zaakceptowane)

Kolory tonów i część mapowania zmienił §13.

| Temat | Decyzja |
|---|---|
| Tony stanów | Pięć tonów, każdy z własną ikoną liniową 12 px i stylem ramki: **verified** (okrąg z haczykiem, jasny kobalt), **affected** (trójkąt ostrzegawczy, biała wypełniona pigułka, najmocniejszy), **review** (pół koła, ramka przerywana), **unknown** (znak zapytania, ramka kropkowana), **info** (kropka: otwarte, termin, nowe, z planu). Zwykły `.tag` to neutralna etykieta bez ikony. Tekst 12 px. Ton wynika z wartości z backendu, UI go nie wylicza |
| Mapowanie | affected, KEV, koniec wsparcia, zaległa aktualizacja, rozbieżność węzłów, konflikt dowodów floty, wycofanie, nieudane dostarczenie → affected. fixed, not affected, aktualne dowody, zgodne węzły, wspierane → verified. partial, konflikt ekspozycji, stale, pending, oczekujące oceny → review. unknown, brak dowodów, niekompletne, nieocenione → unknown. Otwarta kampania, termin CRA, „z planu”, „nowe” → info |
| Nawigacja (zmieniona w §8) | Grupy: Przegląd; Produkty i flota; Bezpieczeństwo (podatności, planer, kampanie, CRA, dane o exploitach); Źródła dowodów; Organizacja. Etykieta grupy zwykłym tekstem 12 px, bez ikon i liczników. Wyłączona pozycja „Dowody” usunięta: dowody są osiągalne z instalacji, podatności i źródeł |
| Telefon | Znak i przycisk „Menu”; po otwarciu dwie kolumny grup oraz organizacja, język i wylogowanie. Escape zamyka i wraca fokusem na przycisk, każde przejście zamyka menu |
| Liczby | Liczba-link bez podkreślenia tekstu, z akcentową linią pod spodem; na telefonie metryki w dwóch kolumnach |
| Tokeny | Bez zmian wartości. Nowy `--review-text` (#c5d0e0) dla czytelnego tekstu stanów review; tło kart aplikacji zostaje #111c30 (ciemniejsze niż #14243D strony, bo UI operacyjne jest gęstsze) |

## 3. Weryfikacja

- `designTokens.test.ts`: kontrast WCAG 2.2 AA liczony z tokenów w `styles.css` (tekst ≥ 4,5:1 na każdej powierzchni, ramki stanów i focus ≥ 3:1), każdy ton ma własną, inną ikonę, globalne wyłączenie animacji przy `prefers-reduced-motion`.
- `AppShell.test.tsx`: grupy i kolejność, `aria-current`, ukrywanie grup bez widocznych pozycji dla roli, menu telefonu z `aria-expanded`/`aria-controls`, Escape i powrót fokusu, menu konta (język, wylogowanie, zamykanie), inicjały.
- Afi w 16/24/32/64 px na tle aplikacji i na jasnym: w 32 px sylwetka i oczy czytelne, w 16 px oczy na granicy (favicon zostaje sylwetką z oczami, bez detali). Zrzut: `/mnt/project-files/platform/pscp-071/afi-rozmiary.png`.
- Zrzuty przed i po (przegląd, flota, kampania, telefon, otwarte menu) w `/mnt/project-files/platform/pscp-071/`.

## 4. Standard enterprise (prośba właściciela 2026-12-17)

Przejrzane systemy: IBM Carbon (typografia produktowa, tabele danych), Atlassian Design System (siatka odstępów, nagłówki stron), Microsoft Fluent i GitHub Primer (menu konta, gęstość). Wzięliśmy zasady, nie wygląd żadnego produktu (ADR-020).

| Zasada z systemów enterprise | Co zmieniono w Aftory |
|---|---|
| Jedna skala typografii produktowej, stała (Carbon: 12/16, 14/20, 16/24, 20/28 …) | Tokeny `--text-xs…2xl`: etykiety 12/16, treść 14/20, nagłówek sekcji 16/24, tytuł strony 24/32 |
| Siatka 4/8 px i jedna wysokość kontrolek | Tokeny `--space-1…8`, `--control-h` 32 px dla pól, list wyboru i przycisków; promień przycisków 8 px jak pól (było 10) |
| Tabele: nagłówek na osobnym tle, 12 px półgruba, wiersze ok. 40 px, wyróżnienie wiersza pod kursorem, delikatne linie | Nagłówek `--surface-2`, wiersz 40 px, `--row-hover`, linie 70% krycia; nagłówki wierszy (`th` w treści) jak zwykłe komórki |
| Linki jednym kolorem, bez fioletu odwiedzonych, podkreślenie tylko w tekście | Akcent dla `a` i `a:visited`; w sekcjach, tabelach i faktach bez podkreślenia, podkreślenie pod kursorem |
| Konto i ustawienia osobiste za awatarem w prawym górnym rogu | Menu konta: inicjały, imię i nazwisko, e-mail, język, wylogowanie; Escape i kliknięcie obok zamykają |
| Środowisko jako etykieta przy organizacji, pasek górny stały | Etykieta „Środowisko lokalne” w obramowaniu; pasek przyklejony u góry (na telefonie nie) |
| Liczniki jako pasek statystyk z podziałami | Przegląd: komórki z linią podziału, etykieta nad wartością 24 px |
| Szerokość treści dopasowana do dużych ekranów | `main` do 1440 px (było 1120), od PSCP-174 do 1760 px na środku (§19); pojedyncze pole w sekcji do 420 px |
| Opis sekcji bezpośrednio pod tytułem | Odstęp tytuł–opis 6 px zamiast 16 px |
| Przyciski drugorzędne neutralne, akcent tylko dla akcji głównej | `button-secondary` na powierzchni z ramką zamiast konturu w kolorze akcentu |

Źródła: [Carbon: tabela danych](https://carbondesignsystem.com/components/data-table/style), [Carbon: zestawy typografii](https://carbondesignsystem.com/elements/typography/type-sets/), [Atlassian: odstępy](https://atlassian.design/foundations/spacing), [Atlassian: nagłówek strony](https://atlassian.design/components/page-header).

## 5. Etap 2: formularze, mianowniki, mniej ramek (do akceptacji)

Właściciel 2026-12-17 po scaleniu etapu 1: „przejdź do kolejnego kroku”.

- Formularze dodawania są zwinięte pod przyciskiem `AddForm` (natywne `details`/`summary`, więc klawiatura i czytnik ekranu działają bez skryptu; ikona plus zmienia się w minus po otwarciu). Dotyczy: produkt, rejestracja wydania, źródło, zaproszenie członka, zadanie kampanii, wyjątek, kontakt w komunikacji, węzeł instalacji. Lista i stan są widoczne od razu, formularz na żądanie. Strona kampanii na 1440 px jest wyraźnie krótsza.
- Zwinięty formularz nie ma już własnej ramki w ramce: treść stoi w jednym polu, powtórzony nagłówek formularza jest tylko dla czytnika ekranu (przycisk mówi to samo).
- Liczby w przeglądzie mają mianownik („2 z 4”): dotknięte i nierozstrzygnięte instalacje wobec wszystkich instalacji w kampaniach, liczby floty wobec wszystkich instalacji. Sam mianownik jest mniejszy i wygaszony, więc liczba nadal czyta się pierwsza.
- Filtry przy sumie wpływu w kampanii zostają przyciskami (działają, `aria-pressed`), nie są dekoracyjną ramką.

## 6. Etap 3: jedna karta metryki (do akceptacji, ten sam PR)

Właściciel 2026-12-17: „przejdź do kolejnego zadania w tym samym PR”. docs/11 opisuje kartę metryki jako liczbę z jednostką, mianownikiem i czasem danych, bez procentu „secure”.

- Komponent `MetricStrip` (`src/Web/src/components/Metric.tsx`) to jedyne miejsce, które rysuje liczniki. Każda komórka ma etykietę, liczbę (opcjonalnie link do listy), mianownik „z N” i pod paskiem czas wyliczenia (`<time>`).
- Zero jest wyciszone. Liczba różna od zera, która wymaga człowieka, ma u góry pasek w kolorze stanu: `affected` (dotknięte, zaległe aktualizacje, koniec wsparcia, padające zadania) albo `review` (do przeglądu, brak decyzji, wygasające wyniki, źródła, niespójności). Kolor nigdy nie jest jedynym nośnikiem: etykieta mówi to samo.
- Użycie: przegląd (Wymaga uwagi, Flota) i zamknięcie kampanii (Zweryfikowane, Objęte wyjątkiem, Blokujące, każde „z N” instalacji w zakresie). Zamiast zdania „Zweryfikowane: 1 · objęte wyjątkiem: 0 · blokujące: 3”.
- Siatka `auto-fit`, więc pasek wypełnia szerokość bez pustej komórki; na telefonie dwie kolumny.
- Drobne: angielskie „1 nodes” zastąpione formą „nodes: 1”, tak jak po polsku.

## 7. Etap 4: domknięcie PSCP-070/071 (ten sam PR)

Właściciel 2026-12-17: „lecisz z kolejnym zadaniem w tym samym PR”. Sprawdzone kryteria PSCP-070 (czytelność w 32 px, klawiatura, reduced motion) na lokalnej instancji demo, 18 ekranów (listy i strony szczegółów).

| Kryterium | Jak sprawdzone | Wynik |
|---|---|---|
| Fokus z klawiatury | Tab przez każdy ekran (do 120 kroków), dla każdego elementu obwódka i położenie w oknie | Każdy element ma obwódkę 2 px w `--accent` (kontrast 7,4–8,9:1 do tła). Pola daty i czasu gubiły ją na swoich częściach: dodane `:focus-within`. Test pilnuje, że obwódkę zdejmuje tylko `.main:focus` (cel linku „przejdź do treści”, fokus tylko ze skryptu) |
| Nazwy i etykiety | Każdy przycisk, link, pole i `summary` ma nazwę; pola mają etykietę; brak powtórzonych `id`; jeden `h1`, nagłówki bez przeskoków | Bez uwag |
| Reduced motion | Przeglądarka z `prefers-reduced-motion: reduce`, 8 s na przeglądzie | 0 aktywnych animacji (mrugnięcie Afi wyłączone w kodzie), 0 elementów z przejściem |
| Afi w małym rozmiarze | Favicon i znak w 16, 24, 32, 48 px na ciemnym i jasnym tle | Sylwetka i oczy czytelne od 24 px, w 16 px jako kształt; bez zmian geometrii |
| Zawijanie (WCAG 1.4.10) | Okno 320 px, każdy element treści w szerokości strony | Dwie strony były szersze (Członkowie, Integracje): siatka `main` dostała kolumnę `minmax(0, 1fr)`, a `.table-wrap` `position: relative`, więc szerokie tabele przewijają się w swoim polu, a ukryte etykiety nie poszerzają strony |
| Kontrast tokenów | `designTokens.test.ts` | Dodane tła nagłówka tabeli i wiersza pod kursorem: wszystkie kolory tekstu ≥ 4,5:1 |
| Reguły WCAG 2.2 A i AA (axe-core, 2026-12-24, PSCP-125) | 43 strony z danymi, także z otwartymi formularzami i szczegółami, narzędzie spoza repozytorium | Trzy uwagi, dwie poprawione: link w zdaniu odróżniał się tylko kolorem (teraz ma podkreślenie), a napis na głównym przycisku pod kursorem miał 3,8:1 (teraz ciemniejsze tło, pilnuje tego `designTokens.test.ts`). Trzecia to fałszywy alarm: inicjały awatara są ukryte przed czytnikiem, a nazwa przycisku zawiera widoczne imię i nazwisko. Automat nie zastępuje testu z osobą używającą czytnika ekranu, którego nie było |

Po tym PSCP-070 i PSCP-071 są w DONE_TASKS.md.

## 8. Zwijane menu boczne (zaakceptowane 2026-12-23, PR #86; zastąpione przez §9)

Właściciel 2026-12-23: w menu jest za dużo informacji i trudno znaleźć potrzebną rzecz; zaproponował zwijane grupy. Administrator widział 25 pozycji naraz, w tym 10 w grupie Bezpieczeństwo. Ten rozdział zastępuje wiersz „Nawigacja” z §2.

| Temat | Decyzja |
|---|---|
| Grupy | Produkty i flota; Podatności i alerty; Planowanie i kampanie; Komunikaty i zgłoszenia; Źródła dowodów; Organizacja. Dawne Bezpieczeństwo podzielone na trzy. Najwyżej sześć pozycji w grupie |
| Zawsze widoczne | Przegląd i Pytania o dane |
| Menu konta | Moje kanały alertów, Licencja (tylko administrator, PSCP-113) oraz Wersja i zmiany są pod awatarem, obok języka i wylogowania, bo dotyczą osoby i instalacji, a nie pracy |
| Co jest otwarte | Po wejściu na stronę tylko jej grupa. Można otworzyć więcej; otwarcie jednej nie zamyka innych, więc nic nie ucieka spod kursora. Przejście na inną stronę zwija resztę. Stan nie jest zapisywany |
| Zwinięta grupa z bieżącą stroną | Ma ten sam pasek z lewej co bieżąca pozycja i `aria-current` |
| Jedna pozycja dla roli | Pokazana bez grupy (np. Raporty offline dla Operatora, Tokeny API dla Viewera) |
| Długa strona | Menu zostaje w oknie i przewija się osobno, gdy okno jest niskie |
| Telefon | Jedna kolumna, te same grupy, wyższe pozycje pod palec |

Nagłówek grupy to przycisk w `h2` z `aria-expanded` i `aria-controls`; zwinięta lista ma `hidden`, więc Tab ją omija. Adresy stron, uprawnienia i nazwy pozycji bez zmian. Testy: `AppShell.test.tsx`, w tym że żadna z 26 pozycji nie zniknęła i żadna się nie powtarza. Zrzuty: `/mnt/project-files/platform/menu-boczne/`.

Nazwy pozycji zmienił PSCP-129: Plan weryfikacji, KEV i EPSS oraz Raportowanie CRA ([słownik](98_GLOSSARY.md)).

## 9. Krótkie menu i Ustawienia (PSCP-130)

Właściciel 2026-12-24 uznał aplikację za zagmatwaną i zatwierdził uproszczenie w pięciu krokach; menu to krok drugi. Zwijane grupy z §8 ukrywały 26 pozycji, ale nadal trzeba było wiedzieć, w której grupie szukać.

| Temat | Decyzja |
|---|---|
| Menu | Od PSCP-144 (uwaga właściciela 2026-12-25: „wygląda biednie”) cztery stale otwarte grupy: Przegląd bez nazwy grupy; Reagowanie (Alerty, Podatności, Kampanie, Planer luk); Produkty i klienci (Produkty, Klienci, Instalacje, Raporty o instalacjach); Informowanie i zgłoszenia (Skany od klientów od PSCP-169, Komunikaty do klientów, Komunikaty publiczne, Zgłoszenia podatności dla administratora i menedżera bezpieczeństwa, Raportowanie CRA). Osobno na dole Ustawienia. Grupy się nie zwijają, bo zwijane z §8 ukrywały drogę |
| Ikony | Jeden rysunek liniowy przy każdej pozycji (`NavIcon.tsx`), 18 px, w kolorze tekstu. Znaczenie niesie słowo |
| Ekrany jednego tematu | Rząd zakładek nad tytułem, tylko tam, gdzie ekran nie ma własnej pozycji w menu: Podatności (wszystkie, dopasowania), Instalacje (wszystkie, wersje w użyciu, raporty offline). To linki, nie `tablist`: każda zakładka ma swój adres. Na stronie szczegółów rzędu nie ma, bo strona ma własną drogę powrotną |
| Ustawienia | `/settings`: to, co ustawia się raz. Źródła danych, weryfikacja, alerty i powiadomienia, organizacja, ta instalacja Aftory. Każda pozycja ma jedno zdanie, a rola widzi tylko swoje. Strona z Ustawień ma nad tytułem link „Ustawienia” |
| Zapytaj | Pytania o dane to przycisk na górze każdego ekranu |
| Menu konta | Tylko osoba, język i wylogowanie |
| Adresy | Wszystkie dotychczasowe działają. Nowe: `/settings`, `/settings/vulnerability-sources`, `/settings/actions`, `/settings/evidence-policy` |
| Podzielone ekrany | Źródła biuletynów osobno od dopasowań, katalog działań osobno od planu weryfikacji, polityka dowodów osobno od integracji. Ekran dopasowań mówi, gdy monitoring jest wyłączony, jego stan jest nieznany albo źródło nie jest aktualne |
| Liczniki | Alerty (nowe), Kampanie (otwarte), Zgłoszenia i Raportowanie CRA (otwarte). Czerwony licznik znaczy, że wśród nich jest alert natychmiastowy albo sprawa po terminie, i mówi to też tekst dla czytnika ekranu. Jedno zapytanie `GET /waiting`, które tylko liczy wiersze i terminy, bez obliczania stanów; odświeżane przy przejściu na inny ekran, nie częściej niż co 20 s. Gdy odczyt się nie uda, licznika nie ma, zamiast starego |

Jedno miejsce z układem: `src/Web/src/navigation.ts`. `AppShell.test.tsx` sprawdza, że każdy ekran dawnego menu jest osiągalny i należy do dokładnie jednego miejsca.

## 10. Przegląd i kampania (PSCP-131)

| Temat | Decyzja |
|---|---|
| Przegląd | Jedno pytanie: co mam dziś zrobić. Lista „Do zrobienia” (co, dlaczego, jeden przycisk), pod nią kampanie w toku i wersje u klientów. Połączenie z API widać tylko wtedy, gdy nie działa |
| Kampania | Nagłówek ze statusem, terminem, prowadzącym i wydaniem z poprawką; po prawej „Zamknij kampanię” i to, czego brakuje. Zakładki z własnym adresem (`?tab=`): instalacje, plan weryfikacji, zadania, komunikacja, wyjątki, raporty |
| Lista instalacji | Każda instalacja raz: stan z przyczyną, „Co dalej”, „Potwierdzone do”. Cztery liczby nad listą są filtrami |
| Do sprawdzenia | Pięć stanów nierozstrzygniętych ma na liście kampanii jedną nazwę, zawsze z przyczyną tej instalacji. API, raporty i ekran Podatności podają stan dokładny |
| Co dalej | Słowny odpowiednik przyczyny z API, tak jak sama przyczyna. Nie jest wyliczony stan ani decyzja |
| Szczegóły techniczne | Wersje i czas obliczenia zwinięte pod jedną nazwą (`TechnicalDetails`) |
| Czas | Dzień, godzina i minuta. Sekundy tylko w dowodach i dzienniku audytu; dokładny czas jest w atrybucie `dateTime` |
| Wpisy z wysłanego komunikatu | Serwer zapisuje jeden wpis na instalację; ekran łączy je w jeden wiersz z listą instalacji i podaje treść w języku użytkownika |

## 11. Pozostałe ekrany (PSCP-132)

| Temat | Decyzja |
|---|---|
| Zakładki | Długi ekran szczegółów dzieli się na zakładki z własnym adresem (`?tab=`), jedna sprawa na zakładkę. Pierwsza odpowiada na pytanie, z którym się tu przychodzi, i ma adres bez parametru |
| Źródło | Stan, odebrane dane, zakres, podłączenie (poświadczenia, klucze, instrukcje), ustawienia (tylko administrator). Lista zdarzeń pokazuje 10 najnowszych, reszta po kliknięciu |
| Instalacja | Serwery (z listą serwerów i sprawdzeniem podatności), wersje i wsparcie, historia. „Wycofaj instalację” jest w nagłówku, wyjaśnienie dopiero po kliknięciu |
| Instalacje | Dawna Flota i Instalacje to od PSCP-139 jedna lista ([docs/44](44_FLEET_DASHBOARD.md)). Stanów z liczbą 0 nie ma na liście; stan nieznany jest zawsze, gdy cokolwiek go ma |
| Integracje | Lista źródeł, Dependency-Track i Jira. Formularz połączenia otwiera się po kliknięciu „Połącz” |
| Alerty i powiadomienia | Jeden ekran `/administration/alert-rules`: kto dostaje alert, kanały, webhooki (tylko administrator). `/administration/notifications` tu prowadzi. Eskalacja, ciche godziny i sprawdzanie podpisu są zwinięte |
| Wydanie | Podatności, SBOM, VEX, pliki |
| Klient | Instalacje, kontakty i dokumenty, ustawienia i historia |
| Komunikat do klientów | Stan i decyzja zawsze u góry, pod nimi treść, odbiorcy, historia. Pisana treść nie ginie przy przejściu na inną zakładkę |
| Raporty o instalacjach | Zamiast siedmiu kolumn z liczbami jedna „Do sprawdzenia”, bez zer |
| Rewizja | Po polsku „wersja”; numer, gdy nie jest potrzebny do decyzji, w „Szczegółach technicznych” |

## 12. Uproszczenie, krok 5: instrukcja, demo i zrzuty (PSCP-133)

- Wbudowana instrukcja ([docs/97](97_BUILT_IN_GUIDE.md)) prowadzi po nowych ekranach i zna zakładki: krok może wskazać `?tab=`, a kliknięcie rekordu otwiera od razu właściwą zakładkę.
- Przycisk „Instrukcja” stoi w górnym pasku obok „Zapytaj”. Na telefonie przyciski są w jednym rzędzie, a zawija się tylko długa nazwa organizacji.
- Nagranie demo i zrzuty na stronie Produkt pokazują nowy interfejs. Zrzut planu weryfikacji to zakładka kampanii.

## 13. Kolory stanów i jasny motyw (PSCP-138)

Decyzja właściciela z 2026-12-25: krytyczne ma być widać z daleka na czerwono, a obok ciemnego motywu jest jasny, z przełącznikiem, tak samo w aplikacji, demo i na stronie. Zastępuje to zasadę „stany tylko w odcieniach kobaltu” z 2026-11-30. Marka, przyciski, odnośniki i Afi zostają kobaltowe.

| Ton | Kolor | Kiedy |
|---|---|---|
| affected, waga krytyczna | czerwona wypełniona etykieta z poświatą | Podatna, KEV, krytyczna, po terminie aktualizacji, koniec wsparcia, nieudane dostarczenie |
| waga wysoka | czerwona ramka i napis | Wysoka waga CVE |
| review, waga średnia | bursztynowy, ramka przerywana | Do sprawdzenia, nieaktualne dowody, sprzeczność, różne wersje na serwerach, wycofanie wersji, brak kontaktu |
| verified | zielony | Naprawiona, niepodatna, aktualne dowody, wspierane |
| unknown | szary, ramka kropkowana | Brak danych |
| info | kobalt | Nowe, otwarte, termin, dopasowane, wyjątek |

- Czerwony znaczy: ktoś jest podatny albo termin minął. Niczego innego nie barwimy na czerwono, bo przestałby działać. Zero przy liczniku zostaje szare.
- Kolor nigdy nie jest jedyną informacją: ikona, słowo i styl ramki zostają.
- Kolory są w jednym miejscu, w `src/Web/src/styles.css`, zapisane jako `light-dark(jasny, ciemny)`. Nowy element bierze token, nie wartość.
- Motyw: Systemowy (domyślny), Jasny, Ciemny. Przełącznik (słońce albo księżyc) stoi w górnym pasku, trzy opcje są w menu konta; na telefonie tylko w menu konta. Wybór zostaje w przeglądarce (`aftory.theme`), nie na koncie. Demo niczego nie zapisuje i zaczyna od motywu strony, z której je otwarto (`?theme=`).
- Jasny motyw po uwadze właściciela z 2026-12-25 (PSCP-142): ciemniejszy tekst i obramowania, wyraźnie ciemniejsze tło pod białymi kartami, karty z lekkim cieniem, etykiety „Do sprawdzenia” i „Nieznana” z wypełnieniem. Najmniejszy tekst w obu motywach ma 13 px. Te same wartości ma strona.
- Strona dla klienta z linku (`viewer.html`) idzie za ustawieniem systemu.
- Kontrast tekstu co najmniej 4,5:1 w obu motywach: tokeny sprawdza `designTokens.test.ts`, a ekrany sprawdzono przeglądarką.

## 14. Wyszukiwarka, filtry i kolejność (PSCP-139)

Decyzja właściciela z 2026-12-25: najważniejsze rzeczy mają być do sprawdzenia bardzo szybko.

| Temat | Decyzja |
|---|---|
| Wyszukiwarka | Jedna, w górnym pasku każdego ekranu, także `Ctrl+K` i `/`. Szuka podatności (też po składniku), klientów, instalacji, serwerów, produktów, wydań i kampanii, a w interfejsie także ekranów. Pusta pokazuje „Sprawdź najpierw”: skróty do przefiltrowanych list. Pokazuje tylko to, do czego osoba ma dostęp |
| Pasek nad listą | Zawsze w tej samej kolejności: szukanie, filtry, kolejność. Części są w `components/ListTools.tsx` |
| Adres | Filtry i kolejność są w adresie (`useFilters` w `router.tsx`), więc widok można odświeżyć, wysłać i do niego wrócić |
| Domyślna kolejność | Od najpilniejszego. Nieznane stoi przed załatwionym |
| Ukryte | Domyślnie żaden filtr nie jest włączony. Gdy filtr coś ukrywa, lista mówi, ile z ilu pokazuje, i daje przycisk czyszczenia |
| Gdzie się filtruje | Długie listy na serwerze. Krótkie (komunikaty, zgłoszenia, biuletyny publiczne, sprawy CRA) w przeglądarce, i tylko wtedy, gdy wczytano je w całości |
| Telefon | Wiersz listy to karta: nazwa na całą szerokość, fakty po dwa w linii |

## 15. Zakładki długich stron i zwinięte formularze (PSCP-141)

| Temat | Decyzja |
|---|---|
| Sprawa CRA | Terminy i zapisanie kroku, materiał do zgłoszenia, historia |
| Zgłoszenie podatności | Zgłoszenie, odpowiedź i decyzja, osoba zgłaszająca, historia. Zamknięte zgłoszenie nie ma zakładki decyzji |
| Komunikat publiczny | Treść i wersje, publikacja, opublikowane. To, co blokuje publikację, stoi nad zakładkami, bo poprawia się to w treści. Po publikacji otwiera się lista plików do umieszczenia na stronie |
| Pisany tekst | Formularz zostaje na stronie pod innymi zakładkami, więc zaczęty tekst nie ginie |
| Nowa sprawa CRA | Formularz jest zwinięty nad kandydatami z KEV. „Otwórz sprawę” przy kandydacie otwiera go wypełnionego |
| Telefon | Stan z uzasadnieniem zajmuje całą linię karty; pole „Naprawione w” bez wartości nie jest pokazywane |

## 16. Dodawanie krok po kroku (PSCP-162)

Gdy coś składa się z kilku rekordów, które bez siebie nie mają sensu, dodaje się je na jednej stronie w krokach, jak `/installations/new` ([docs/21](21_INSTALLED_BASE.md)): wszystkie kroki widać od początku, otwarty jest jeden, każdy zapisuje się osobno, a adres pozwala wrócić. Wymagane jest tylko to, bez czego rekord nie powstanie. Reszta trafia na listę „Do uzupełnienia” zamiast blokować zapis. Pojedynczy rekord nadal dodaje zwinięty formularz (§5).

## 17. Po audycie wizualnym (PSCP-172)

Polecenie właściciela z 2026-12-30: „popraw wszystkie wykryte problemy”.

| Temat | Decyzja |
|---|---|
| Usuwanie | Nic nie znika po jednym kliknięciu. `ConfirmButton` w tym samym miejscu pyta, mówi, co się stanie, i daje „Anuluj”. Escape zostawia wszystko bez zmian. Bez okna przeglądarki |
| Dodawanie | Przycisk stoi w nagłówku strony (`.page-add`), nie pod listą. Otwarty formularz zajmuje całą szerokość pod tytułem |
| Alerty | Lista ma liczbę klientów i najwyżej sześć kolumn. Wysłane powiadomienia są zwinięte, a nieudane widać bez rozwijania |
| Czerwony | Wypełnione czerwone etykiety tylko dla podatnych i po terminie (§13). KEV i „załadowana” to opis, nie stan, więc nie są czerwone |
| Mały laptop (761 do 1180 px) | Tabele mają mniejsze odstępy i zawijają etykiety, więc ostatnia kolumna mieści się na ekranie |
| Telefon | Filtry są pod przyciskiem „Filtry”. Krótki ostatni fakt stoi w jednej linii z nazwą. Lista instalacji wczytuje po 10 |
| Lista zmian | Osiem najnowszych z tematem na początku, reszta i starsze wersje zwinięte |
| Ustawienia w menu | Zawsze widoczne na dole, także w niskim oknie |
| Teksty | Ekran nie odsyła do numerów plików w `docs/` |

## 18. Wybór z wielu i długie listy (PSCP-173)

Polecenie właściciela z 2026-12-30: „Popraw wszystko” po poszerzonym audycie na 2000 instalacji.

| Temat | Decyzja |
|---|---|
| Wybór jednego rekordu | `Pick` (`components/PickField.tsx`). Do 50 pozycji to zwykła lista przeglądarki, powyżej pole z szukaniem po nazwie i identyfikatorze, sterowane też klawiaturą |
| Wszystkie strony | Lista do wyboru wczytuje wszystkie strony (`everyPage`). Lista, która kończy się na pierwszej stronie i nic o tym nie mówi, jest błędem |
| Długa lista wczytana w całości | `useShown`: 20 wierszy (10 na telefonie), „Pokaż więcej” i „Widać X z Y”. Inny filtr zaczyna od góry. Szukanie i liczby obejmują całość, nie tylko widoczne wiersze |
| Wybór wielu naraz | Zakres źródła: szukanie, „Zaznacz wszystkie znalezione”, licznik i limit. To, co już jest w zakresie, stoi pierwsze |
| Powody z serwera | Serwer odpowiada po angielsku. Polski ekran pokazuje polskie zdanie z `i18n/serverMessages.ts`. Test czyta źródła serwera i nie przechodzi, gdy nowe zdanie nie ma tłumaczenia. Kod, który rozpoznaje powód po tekście, używa `ApiError.said` |
| Odrzucony wpis | Zostaje w polu, żeby go poprawić |
| Osoba bez organizacji | Nie widzi menu, bo każda pozycja prowadziłaby do tego samego komunikatu. Konto i wylogowanie zostają |

## 19. Szeroki ekran (PSCP-174)

Uwaga właściciela z 2026-12-30 ze zrzutem okna szerokości 3432 px: treść do 1440 px stała przy menu, a ponad połowa ekranu po prawej była pusta.

| Temat | Decyzja |
|---|---|
| Szerokość treści | Token `--content-max`: 1760 px razem z odstępami. Na ekranie 1920 px treść wypełnia całe miejsce obok menu |
| Szerszy ekran | Treść stoi na środku miejsca obok menu, także przy otwartej instrukcji. Nie rozciąga się dalej, bo w bardzo szerokim wierszu trudno połączyć nazwę z przyciskiem na jego końcu |
| Górny pasek | Tło przez całą szerokość, a nazwa organizacji i przyciski w tych samych krawędziach co treść |

## 20. Dalej

Pliki kanoniczne w `assets/` nadal w starej palecie (decyzja właściciela z docs/10). Kolejne w strumieniu design: PSCP-072/074/073 (strona i Afi), poza aplikacją.
