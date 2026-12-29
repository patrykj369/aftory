# 12. Aftory — marketing website

[Indeks](../README.md) · [Brand identity](10_BRAND_IDENTITY.md) · [Design system](11_DESIGN_SYSTEM.md)

Status: v0.8. Wymagania jakościowe i cele strony obowiązują; układ, koncepcja wizualna i szczegółowe rozwiązania pozostają otwarte do zatwierdzenia. Poprzednie prototypy landing page zostały wycofane z roli referencji. Nie tworzyć kolejnych plików `aftory-home.html` ani zastępczych samodzielnych makiet HTML strony bez nowej decyzji właściciela.

## 1. Cel i odbiorcy

Strona ma budować rozpoznawalność Aftory, jasno wyjaśniać problem producentów oprogramowania po wydaniu oraz przedstawiać wartość produktu w wiarygodny sposób. Odbiorcy: DevOps, Product Security, Support, CTO i osoby odpowiedzialne za utrzymanie produktów u klientów. Użytkownik powinien rozumieć, czym Aftory różni się od skanera podatności i dlaczego wiedza o faktycznym wdrożeniu poprawki ma znaczenie.

Strona ma być nowoczesna, dopracowana i posiadać własny charakter. Nie ma wyglądać jak szablon SaaS, strona wygenerowana przez AI ani kopia innej marki.

## 2. Referencje i granice inspiracji

[OpenBot](https://openbot.run/) to referencja jakości wykonania, a nie brief wizualny, szablon czy wzór architektury informacji. Można analizować także inne dobre witryny produktowe. Celem jest poznanie ogólnych zasad projektowania: hierarchii, kompozycji, typografii, prezentacji produktu, spójności, detalu, mikrointerakcji i naturalnego języka. Żadna referencja nie wyznacza układu Aftory.

Zakazane jest odtwarzanie całościowej kompozycji, rozpoznawalnej kolejności sekcji, ich proporcji, hero, charakterystycznych świetlnych efektów, mozaik, animacji, ilustracji, sekcji cenowych i CTA, stopki czy nawigacji na podstawie OpenBot lub innej pojedynczej witryny. Nie kopiować copy, kodu ani assetów. Nie traktować podmiany barw, tekstów i logotypu jako wystarczającego odróżnienia. Powszechne komponenty (np. nawigacja, FAQ, podgląd produktu) są dozwolone, jeśli ich konkretna forma, funkcja i umiejscowienie mają niezależne uzasadnienie.

## 3. Wymagania informacyjne (nie kolejność sekcji)

Poniższa tabela określa pytania, na które witryna powinna odpowiadać. Nie narzuca liczby sekcji, ich kolejności, siatki, formy ani długości.

| Potrzeba odbiorcy | Oczekiwane informacje |
|---|---|
| Zrozumienie produktu | Co robi Aftory, dla kogo jest przeznaczony i jaki problem rozwiązuje. |
| Zrozumienie wartości | Związek między wydaniami, podatnościami, instalacjami klientów i dowodami; brak danych nie oznacza braku wpływu. |
| Zobaczenie działania | Wiarygodna demonstracja scenariusza produktowego, np. ekspozycja na podatność, weryfikacja runtime, rollback lub Evidence Gap Planner. Forma dowolna; prawdziwe zrzuty albo widoki produktu z danymi przykładowymi. Na stronie wystarcza jedno zdanie w stopce, że widoki produktu są poglądowe, bez etykiet „demo” przy sekcjach (decyzja właściciela z 2026-11-29). |
| Dopasowanie do środowiska | Integracje i agent-optional zgodnie z zakresem MVP; jasno odróżnić planowane funkcje od dostępnych. |
| Zastosowanie zespołowe | Wartość dla ról DevOps, Security, Support i Management, bez narzucania diagramu lub osobnych kart. |
| Koszty i warunki użycia | PolyForm Noncommercial 1.0.0, osobne uprawnienia Community/komercyjne poza zakresem PolyForm (Community po zatwierdzeniu warunków), brak niezatwierdzonych cen. Zob. [14_LICENSING.md](14_LICENSING.md). |
| Rozwianie wątpliwości | Czy to skaner, czy wymagany jest agent, co oznacza dowód, czy produkt gwarantuje CRA, aktualny etap rozwoju. Można użyć FAQ lub innej czytelnej formy. |
| Następny krok | Wyłącznie realne, dostępne i zatwierdzone działania. Przed publikacją potwierdzić kanał kontaktu, dokumentację, repozytorium i dostępność produktu. |

Zespół projektowy sam ustala architekturę informacji, kompozycję i sposób prezentacji na podstawie powyższych potrzeb. Nie wymaga się centralnego hero, dwóch CTA, ramy okna aplikacji na pierwszym ekranie, diagramu połączeń ról, kart mozaikowych, deklaracji „0 zgadywania”, pionowego stosu kolorowych kart, wielobarwnej ściany maskotek ani żadnego innego charakterystycznego rozwiązania ze strony referencyjnej.

## 4. Wymagania jakościowe i copywriting

- Wykorzystywać własną identyfikację: znak Aftermark, kanoniczną paletę, Afi Peak. Nie zmieniać zatwierdzonych elementów bez zgody właściciela.
- Pokazywać produkt i realne problemy zamiast pustych claimów. Dobrać format do treści, nie odwrotnie. Każda sekcja powinna uzasadniać swoją obecność informacją, działaniem lub wartością marki.
- Tekst krótki, naturalny, konkretny, zrozumiały dla odbiorcy technicznego. Unikać korpomowy, automatycznych sloganów i powtórzeń. Nie obiecywać pełnego bezpieczeństwa, „0 zgadywania”, certyfikacji CRA, unikatowości na świecie ani niezmierzonych oszczędności.
- Mikrointerakcje i motion tylko z uzasadnieniem; projektować statyczny fallback i respektować reduced motion. Brak obowiązku wykorzystywania konkretnych technik animacji, gradientów i efektów.
- PL/EN w pełni, bez pozostawiania fragmentów w drugim języku; czytelność dłuższych tłumaczeń. Responsywność, semantyka, dostępność klawiaturą, kontrast i wydajność zgodnie z [11_DESIGN_SYSTEM.md](11_DESIGN_SYSTEM.md).
- Bez fikcyjnych klientów, testimoniali, zmyślonych statystyk, niedziałających przycisków udających funkcje, fikcyjnych pobrań czy aktywnych formularzy bez backendu. Aftory jest self-hostowany, więc głównym działaniem jest „Pobierz”, prowadzące do GitHub Releases repozytorium; stronę publikuje się dopiero, gdy repozytorium jest publiczne i ma pierwsze wydanie. Status projektu przedstawiać zgodnie ze stanem faktycznym w chwili publikacji.

## 5. Proces projektowania i kryteria akceptacji

1. Ustalić cele użytkowników, treści i priorytety informacji niezależnie od referencji.
2. Zaproponować własną koncepcję wizualną oraz architekturę informacji. Wyjaśnić, jak rozwiązują problemy Aftory i jak wykorzystują zaakceptowane elementy marki. Nie odtwarzać layoutu z poprzednich makiet.
3. Przeprowadzić review oryginalności: porównać ogólną sylwetkę, kolejność i proporcje sekcji, hero, efekty, kompozycję, elementy ilustracyjne i copy z referencjami. Jeżeli rozpoznawalna kompozycja pozostaje podobna po usunięciu logotypów i zmianie barw, wrócić do projektu. Powszechny komponent sam w sobie nie stanowi naruszenia tej zasady.
4. Zweryfikować jakość: czytelna hierarchia, spójny system wizualny, każdy blok wnosi wartość, brak generycznego AI slopu, teksty PL/EN, realne CTA, dostępność i responsive. Testować lokalnie; zapisać wyniki, zrzuty i uzasadnienie w PR. Nie przedstawiać oceny subiektywnej jako obiektywnego testu unikatowości.
5. Akceptacja właściciela przed wdrożeniem docelowego layoutu i przed publikacją. Weryfikacja aktualności twierdzeń, licencji, praw do assetów, prywatności i rzeczywistej dostępności usług przed publikacją.

## 6. Zakres realizacji

Niniejszy dokument jest specyfikacją, nie makietą. Dalsze prace dopiero w uzgodnionym strumieniu implementacji strony (PSCP-072); nie wytwarzać kolejnych jednoplikowych prototypów landing page. Zachować brak CI/CD repozytorium, brak nieuzgodnionych kosztów, zewnętrznych usług i śledzenia. Nie symulować zaawansowanych efektów lub nieistniejącej funkcjonalności dla wrażenia kompletności. Ograniczenia techniczne ujawniać, a problematyczne elementy uprościć lub odroczyć. Nie rozszerza to zakresu technicznego MVP.

Profile społecznościowe w stopce (decyzja właściciela z 2026-12-10): ikony GitHub, Discord, LinkedIn, Reddit, Instagram, Facebook i X zostają na stronie. GitHub prowadzi do repozytorium, pozostałe do strony głównej danego serwisu, dopóki Aftory nie ma tam profilu. Właściciel poda adresy profili, a każdy z nich zastąpi stronę główną przy swojej ikonie w `web/site/src/socials.ts`. Nie usuwać tych ikon bez decyzji właściciela.

Podstrony (prośba właściciela z 2026-12-24): blog, lista wszystkich funkcji, licencja, prywatność i cookies oraz strona dla brakującego adresu. Każda ma osobny adres po angielsku i po polsku. Strona Produkt i demo w przeglądarce (decyzja właściciela z 2026-12-24): [docs/96](96_BROWSER_DEMO.md). Artykuły podpisuje „Aftory”; fakty spoza projektu mają link do źródła, a zdania o Aftory muszą być prawdziwe na `main`. Lista funkcji idzie za [docs/80](80_FEATURE_MAP.md) i podaje ograniczenia. Strona nie zapisuje ciasteczek. Statystyki odwiedzin działają tylko za zgodą i tylko w buildzie, który ma ich adres (prośba właściciela z 2026-12-29, [docs/109](109_WEBSITE_STATISTICS.md)).

## 7. Brief przyszłej aktualizacji treści (PSCP-076)

Po akceptacji PR #3 i warunków licencji zaktualizować copy PL/EN: Post-Release Intelligence, Fleet/Release/Security/Evidence, self-hosted-first, optional Collector SDK i Community. Funkcje planowane oznaczać jako planowane; bez obietnic CRA compliance. Marketing inspirowany podejściem OpenBot: product-led, transparentny rozwój, techniczne demo, Afi, dokumentacja, changelog i edukacja. Oryginalny design oraz ADR-020 pozostają. Ta rewizja dokumentacji nie zmienia kodu, layoutu ani aktywnego PR #3.
