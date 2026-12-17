# 13. Afi Peak — mascot system

[Indeks](../README.md) · [Brand identity](10_BRAND_IDENTITY.md) · [Design system](11_DESIGN_SYSTEM.md)

Status: Afi Peak jest oficjalną maskotką Aftory. Wersja: v0.7.

## 1. Założenie

Afi Peak ma być prostą, szybką do rozpoznania i łatwą do wykorzystania postacią. Jej siła nie wynika z liczby detali, ale z charakterystycznej sylwetki i powtarzalnej mimiki.

Inspiracją jest ogólna zasada projektowania prostych, rozpoznawalnych postaci. Afi nie odwzorowuje cudzych postaci, ich kompozycji marketingowych ani bibliotek animacji. Dobra postać startupowa:

- działa w bardzo małej skali,
- łatwo zmienia emocje,
- dobrze wygląda na socialach,
- może występować w memach, prostych animacjach i teaserach,
- pozostaje rozpoznawalna nawet w jednym kolorze.

## 2. Sylwetka oficjalna

Afi Peak to:

- miękka bryła z wyraźnym szczytem,
- subtelne skojarzenie z literą A,
- dwa ciemne oczy,
- brak kończyn, tekstur i zbędnych ozdobników,
- czytelność na jasnym i ciemnym tle.

Plik kanoniczny: `assets/afi.svg`. Źródłem geometrii i min jest `assets/mascot/afi.json`; pliki SVG, strona i aplikacja są z niego generowane lub je czytają (PSCP-074, [docs/65](65_AFI_SOCIAL.md)).

Kolor Afiego od 2026-11-30 (decyzja właściciela, PSCP-072): jasny kobalt `#80B5FF` na stronie i w renderach; oczy i miny w kolorze tła `#0B1220`. Sylwetka bez zmian.

## 3. Zasady wizualne

### Dozwolone

- zmiany mimiki,
- proste mruganie i mikroanimacje,
- lekkie pochylenie lub bounce,
- osadzanie w kartach socialowych,
- wykorzystanie w onboardingach i pustych stanach,
- wersje w wybranych kolorach wspierających przy zachowaniu sylwetki.

### Niedozwolone

- dokładanie rąk, nóg, skrzydeł, gadżetów i nadmiarowych atrybutów,
- zmiana geometrii sylwetki,
- realistyczne lub przesadnie szczegółowe rendery,
- traktowanie Afi jako „AI copilota” produktu,
- używanie Afi do oznaczania krytyczności lub stanu bezpieczeństwa.

## 4. Emocje podstawowe

Pakiet bazowy zawiera warianty:

- idle,
- happy,
- wink,
- focus,
- shock,
- sad,
- sleep,
- sus.

Wszystkie warianty muszą zachowywać tę samą bazową geometrię.

## 5. Zastosowania marketingowe

Afi powinien być wykorzystywany przede wszystkim w:

- TikTok / Reels,
- LinkedIn posts,
- Facebook / X / krótkie grafiki,
- GitHub / README visuals,
- prostych brandowych kartach ogłoszeniowych,
- mikroanimacjach onboardingowych.

Dobre formaty:

- reakcja Afi na „published fix ≠ verified fix”,
- Afi pokazujący stan „unknown”,
- Afi komentujący chaos po wydaniu,
- Afi w prostym dymku z jedną trafną obserwacją,
- Afi jako stały element miniaturek i carouseli.

## 6. Rola na stronie publicznej

Afi ma wzmacniać własny charakter Aftory i pomagać w komunikacji, nie przyćmiewać produktu. Użycie i umiejscowienie postaci wynikają z niezależnej koncepcji strony, a nie z układu witryn referencyjnych. Nie ma obowiązku umieszczania Afi w hero, CTA, tłach czy określonych sekcjach. Nie odtwarzać rozpoznawalnych układów postaci i animacji innych marek. Zachować oszczędność, własną geometrię i czytelność. Studio Afi służy wyłącznie do podglądu i eksportu maskotki, nie do projektowania landing page.

## 7. Rola w produkcie

W produkcie Afi może występować jedynie oszczędnie:

- empty states,
- onboarding,
- lekkie edukacyjne callouty.

Nie powinien być obecny przy tabelach operacyjnych, timeline’ach incydentów ani alertach krytycznych.

## 8. Kierunek rozwoju

Kolejne iteracje mogą obejmować:

- zestaw GIF / Lottie-like animations,
- prosty generator mimiki,
- serię gotowych teł socialowych,
- wersję 3D zachowującą tę samą sylwetkę,
- brand pack do repo i materiałów prasowych.
