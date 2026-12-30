# AGENTS.md — zasady pracy w repozytorium

## Źródła prawdy i zakres

Przeczytaj README, dokumenty `docs/02_MVP_SCOPE.md`, `03_FUNCTIONAL_REQUIREMENTS.md`, `05_DOMAIN_MODEL.md`, `07_SECURITY_NFR.md` i zadanie w `TO_DO_TASKS.md` przed implementacją. Pozostałe dokumenty według kontekstu. Wymagania i kryteria akceptacji są nadrzędne względem makiet/PoC. Nie interpretuj demonstratora HTML jako kodu produkcyjnego. Jeśli specyfikacja jest niespójna lub brakuje decyzji dotyczącej bezpieczeństwa, zgłoś problem i zaproponuj rewizję zamiast cichego odstępstwa.

## Workflow

- Każda zmiana ma ID zadania PSCP-xxx, odrębny branch i PR; nie commituj bezpośrednio do main. Nie wykonuj merge bez wymaganej akceptacji.
- Przed kodowaniem sprawdź zależności i kryteria akceptacji. Nie rozpoczynaj P1/P2 kosztem blokujących P0 bez decyzji właściciela.
- Utrzymuj jeden backlog; po pełnym spełnieniu kryteriów i akceptacji przenieś zadanie do `DONE_TASKS.md` z ID, datą, PR/commitem i dowodami testów. Częściowa implementacja pozostaje w TODO.
- Nie oznaczaj testu jako zaliczonego, jeżeli nie został uruchomiony. Podaj polecenia, wyniki i ograniczenia w PR. Zaktualizuj dokumentację, jeżeli zmieniasz kontrakt lub regułę.
- Nie zmieniaj zakresu, stosu, modelu tenanta, reguł dowodów ani API bez ADR i rewizji powiązanych wymagań.

## Local-first i kontrola kosztów (obowiązkowe)

- Jedyny workflow repozytorium to `.github/workflows/release.yml` (ADR-037, [docs/49 §7](docs/49_SELF_HOSTED.md)): na żądanie buduje, sprawdza i przygotowuje paczki jako szkic wydania na GitHub Releases. Wydanie publikuje właściciel, nigdy workflow. Zmieniaj go tylko w zadaniu, które tego dotyczy; każda akcja przypięta pełnym SHA, zwykły runner `ubuntu-24.04`, uprawnienia do zapisu tylko w zadaniu tworzącym szkic. Nie twórz innych workflow, nie konfiguruj własnych ani większych (płatnych) runnerów, GitHub Pages do automatycznego deploymentu, automatycznych publikacji ani płatnych usług związanych z budowaniem i wdrażaniem. Nie włączaj wymaganych status checks zależnych od CI. Branch, PR i ręczny review pozostają obowiązkowe.
- Build, lint, testy, SCA, skan sekretów, generowanie SBOM i smoke uruchamiaj lokalnie lub w lokalnych kontenerach. Przygotuj powtarzalne skrypty/instrukcje i dołącz polecenia, wyniki oraz ograniczenia do PR. PR nie ma CI (poza próbnym zbudowaniem paczek, gdy zmienia pakowanie); nie obniżaj z tego powodu jakości kontroli.
- Integracje PSCP z istniejącymi pipeline'ami klientów są częścią produktu, nie CI/CD jego repozytorium. Testuj je lokalnym emitowaniem zdarzeń, fixtures i API; rzeczywiste zewnętrzne pipeline'y wyłącznie w już dostępnych środowiskach po autoryzacji właściciela i bez nieuzgodnionych kosztów. Nie zakładaj ani nie aktywuj nowej usługi.
- Rozszerzenie CI/CD repozytorium poza ADR-037 wymaga wyraźnej zgody właściciela, oszacowania kosztów i aktualizacji ADR/backlogu. Nie traktuj darmowego limitu jako zgody na uruchomienie usługi.

## Licencjonowanie

- Respektuj [LICENSE.md](LICENSE.md): oficjalny tekst PolyForm Noncommercial 1.0.0, bez modyfikacji. Nie zawężaj uprawnień do osobistego użytku ani nie pomijaj Noncommercial Organizations. Komercyjne użycie nieobjęte licencją wymaga odrębnego uprawnienia: odpłatnej umowy albo wyraźnie udzielonej bezpłatnej licencji Community/zgody. Community w wersji 1.0 ([legal/](legal/AFTORY_COMMUNITY.md)) sama nie udziela licencji: potrzebne jest potwierdzenie właściciela e-mailem, od pierwszego publicznego wydania. Licencję komercyjną daje też opłacone zamówienie w sklepie ([docs/110](docs/110_ONLINE_PURCHASE.md)), po jego uruchomieniu przez właściciela. Stosuj `SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0` dla własnego kodu objętego licencją, zachowuj notices oraz licencje komponentów zewnętrznych. Nie zmieniaj licencji bez decyzji właściciela. Zob. [zasady](docs/14_LICENSING.md).
- Nie przedstawiaj produktu jako open source. Sprawdzaj zgodność licencji zależności i zachowuj wymagane informacje o prawach osób trzecich. Nie dodawaj billing ani paywalla. Jedyny dozwolony mechanizm blokowania to podpisany klucz licencji według ADR-034 i ADR-035 (PSCP-113): sprawdzany lokalnie, z odnawianiem, które wysyła tylko numer licencji i którego brak niczego nie blokuje przed datą w kluczu; blokuje tylko dodawanie kolejnych instalacji ponad limit, nigdy odczytu, oceny bezpieczeństwa, eksportu ani poprawek. Uprawnienie do użycia komercyjnego jest udzielane ręcznie.

## Zasady implementacji

- Technology-agnostic core (ADR-026, docs/15 §2.1): nie uzależniaj modelu domenowego od .NET, IIS, systemu operacyjnego ani konkretnego CI/CD. Specyficzne metody pomiaru i generowania manifestów pozostają w SDK/kolektorach/adapterach. Nie deklaruj natywnego wsparcia technologii bez testów; rozróżniaj możliwość integracji przez kontrakt, implementację i zwalidowane wsparcie. Dodatkowe technologie są poza MVP do osobnej decyzji; nie osłabiaj rygoru dowodowego.
- Deterministyczne reguły domenowe, kontrolowany zegar, testowalne moduły, jawne typy stanów. UI nie wylicza bezpieczeństwa.
- Tenant context z uwierzytelnienia, autoryzacja na każdym zasobie i w workerze. Nie ufaj tenant_id, source_id, verified ani timestamp z payloadu bez walidacji.
- Nigdy nie uznawaj pobrania, deklaracji, statusu ticketu ani samego deploymentu za dowód runtime. Brak danych ≠ brak wpływu. Plan nie zmienia statusu bezpieczeństwa.
- Append-only dla dowodów, rewizje dla ocen, idempotencja importów i zdarzeń. Nie usuwaj niekorzystnej historii. Nie obiecuj kryptograficznej niezmienności bez jej implementacji.
- Brak zdalnego wykonywania poleceń i obowiązkowego odrębnego agenta w MVP. Opcjonalny Collector SDK osadzony w aplikacji, z jawnie włączoną telemetrią wychodzącą, nie jest agentem zdalnego zarządzania. Żadne połączenie z infrastrukturą prawdziwego klienta bez wyraźnej autoryzacji.
- Nie zapisuj sekretów ani danych produkcyjnych w repo, fixture, screenshotach, logach lub promptach. Używaj bezpiecznych syntetycznych danych. Nie dodawaj podatnych zależności do produkcji na potrzeby demo.
- Pisz testy jednostkowe i negatywne razem z kodem. Testuj integrację z bazą, izolację i zachowanie przy błędach. Nie wyłączaj kontroli bezpieczeństwa w celu uzyskania pozytywnego wyniku lokalnych testów.
- UI: spójna nawigacja, dostępność, tekstowe statusy, kontekst podatności i czas obserwacji, brak zduplikowanych procesów.

## AI & LLM Integration (ADR-028, P0 / NEXT)

- Po PSCP-090–092 realizuj PSCP-093–098 zgodnie z docs/67 i FR-088–100. Każde zadanie ma własny branch i PR; przed funkcjami AI na danych organizacji zakończ i uzyskaj akceptację PSCP-095.
- AI opcjonalne, Disabled domyślnie, Local only preferowany, zewnętrzne BYOK wyłącznie po jawnym opt-in dla tenanta i funkcji; zakaz niejawnego cloud fallbacku, kupowania usług/nowych kont, wymuszania nowego sprzętu. Oddzielaj implementację adaptera od zwalidowanego wsparcia; wyniki testów na atrapach nie dowodzą live integracji.
- LLM nie jest źródłem stanu bezpieczeństwa ani dowodu, nie dopasowuje podatności zamiast silnika, nie wybiera odbiorców, nie wykonuje narzędzi, nie akceptuje ocen, nie wysyła ani nie naprawia. Kontekst i uprawnienia z Aftory, nie z modelu; dane i output niezaufane. Brak AI nie wpływa na monitoring, dowody, planner, alerty, raporty podstawowe i autoryzowaną wysyłkę. Nie omijaj FR-086–087.
- Izolacja tenantów i ponowna autoryzacja jobów/odczytu, allowlist egress, minimalizacja i redakcja, brak surowych promptów i odpowiedzi w logach, brak sekretów w modelu. Testy negatywne T-AI-01–10, fake provider i rzeczywisty test local CPU; dokumentuj ograniczenia, dane testowe syntetyczne. Bez zmian CI/CD i bramki wydania G3 (docs/50).

## Marka i UX Aftory (obowiązkowe przy zmianach UI)

- Nazwa publiczna: Aftory; nie zmieniaj istniejących ID PSCP-xxx, FR, WF i ADR. Czytaj [docs/10](docs/10_BRAND_IDENTITY.md), [docs/11](docs/11_DESIGN_SYSTEM.md) i, przy stronie publicznej, [docs/12](docs/12_MARKETING_WEBSITE.md).
- Wspólne tokeny, oryginalne znaki i ilustracje. Nie kopiuj kodu, logotypów, maskotek, assetów ani rozpoznawalnych rozwiązań wizualnych innych marek. Nie dodawaj zewnętrznych fontów, płatnych bibliotek, CDN, śledzenia ani usług bez uzgodnienia.
- Oficjalna sylwetka to Afi Peak zgodnie z [docs/13](docs/13_MASCOT_SYSTEM.md); używaj kanonicznego `assets/afi.svg` i wariantów z `assets/mascot/`. Nie przywracaj motyla, nie zmieniaj sylwetki, palety bazowej ani znaku bez zgody właściciela. Nie importuj biblioteki postaci OpenBot. Publiczna strona ma być product-first, dopracowana i anty-slopowa; nie buduj generycznych sekcji SaaS ani ozdobników bez funkcji. OpenBot jest wyłącznie referencją jakości wykonania, nie wzorem layoutu. Nie odtwarzaj jego kompozycji, kolejności sekcji, hero, proporcji, efektów, kart, nawigacji ani copy, również po zmianie logo i palety. Nie wykorzystuj wcześniejszych prototypów landing page jako wzorca. Nie twórz kolejnych `aftory-home.html` ani zastępczych jednoplikowych prototypów strony. Projektuj na podstawie potrzeb Aftory i kryteriów docs/10–12.
- Maskotka Afi wyłącznie jako element edukacyjny/marketingowy lub dyskretny pusty stan. Nie jest autonomicznym agentem ani źródłem oceny bezpieczeństwa. UI produktowe nie dekoruje incydentów.
- Teksty przez i18n; strona marketingowa PL/EN w pełni, interfejs aplikacji zgodnie z ADR-012. Status zawsze tekstowy, przyczyna i czas dowodu widoczne. Demo i dane syntetyczne oznaczaj wyraźnie w produkcie i dokumentacji. Wyjątek (decyzja właściciela z 2026-11-29): na stronie marketingowej widoki produktu z danymi przykładowymi nie mają etykiet „demo”; stopka zawiera jedno zdanie, że widoki produktu są poglądowe.
- Przed akceptacją zmian wizualnych wykonaj review oryginalności i jakości zgodnie z docs/11–12. Porównaj ogólną kompozycję z referencjami; jeśli przypomina konkretną cudzą stronę po usunięciu logo i zmianie kolorów, przeprojektuj. Zapisz uzasadnienie i wyniki lokalnej weryfikacji w PR; uzyskaj akceptację właściciela docelowej koncepcji i publikacji.
- Bez fikcyjnych referencji, obietnic certyfikacji i gwarantowanych oszczędności. Przycisk „Kup” pojawia się tylko w buildzie z `SHOP_URL`, który ustawia właściciel. Przycisk „Pobierz” na stronie prowadzi do GitHub Releases repozytorium (Aftory jest self-hostowany); stronę publikuje się dopiero, gdy repozytorium jest publiczne i ma pierwsze wydanie (decyzja właściciela z 2026-11-29). Pozostałe odnośniki publiczne dopiero po zatwierdzeniu i dostępności zasobów. Prototyp nie jest UI produkcyjnym.

## Definition of Done

Kryteria akceptacji spełnione, testy uruchomione, brak nowych blokujących błędów, przegląd kodu i bezpieczeństwa, aktualna dokumentacja i kontrakty, migracje sprawdzone (jeśli dotyczy), brak sekretów i danych klientów. Zmiana ma dowód w PR. Jeśli test nie mógł zostać wykonany, jawnie opisz ograniczenie i nie zamykaj zadania wymagającego tego testu.

## Post-Release Intelligence (ADR-021–025)

Zachowaj wszystkie dotychczasowe P0, w tym planer. Stosuj docs/15, FR-025–029, FR-076–079 i PSCP-045–049, 056–058, 076–079. Self-hosted jest pierwszym modelem produktu; SaaS odroczony, bez nowych płatnych usług. Role oznaczają odpowiedzialność i uprawnienia, nie wymagane stanowiska. Marketing może inspirować się strategią komunikacji i budowania społeczności OpenBot, nie kopiować jego layoutu, materiałów, kodu ani copy. Nie publikuj niezatwierdzonych cen, warunków Community, twierdzeń o zgodności CRA ani fikcyjnych funkcji. Zachowaj izolację, jawne unknown i rygor dowodowy.

## Planowane obszary M6: znane problemy, ścieżki aktualizacji, strategia poprawek (ADR-047–049)

Specyfikacje: [docs/114](docs/114_KNOWN_ISSUES.md), [docs/115](docs/115_UPGRADE_INTELLIGENCE.md), [docs/116](docs/116_PATCH_STRATEGY.md). Kolejność i zależności: PSCP-176–192 w `TO_DO_TASKS.md`. Nie blokują PSCP-112. Do ukończenia opisuj je wyłącznie jako planowane, także na stronie publicznej.

- Znany problem nie jest podatnością: nie zapisuj go w `vulnerabilities` i nie pokazuj w VEX, CSAF, CRA ani alertach bezpieczeństwa. Nie twórz drugiego silnika wpływu ani drugiego modułu kampanii.
- Działające wydanie z poprawką nie znaczy, że problem klienta jest rozwiązany. Spełnione wymagania nie gwarantują udanej aktualizacji.
- Dane o środowisku, oświadczenia klienta, plany i strategie nie są dowodem i nie zmieniają stanu instalacji.
- Aftory nie wykonuje aktualizacji, poleceń ani migracji. Nie dodawaj telemetrii konfiguracji ani aktywności funkcji.
- Strategia poprawek nie rozszerza Planera luk. Brak kosztu to „nieznany”, nigdy zero ani wartość domyślna.
