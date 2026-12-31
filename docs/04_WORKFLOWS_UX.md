# 04. Procesy biznesowe i UX

[← Wymagania](03_FUNCTIONAL_REQUIREMENTS.md) · [Model domenowy →](05_DOMAIN_MODEL.md)

## Zasady UX

Interfejs desktop-first, responsywny, przewidywalny, dostępny klawiaturą. Główna nawigacja odpowiada procesom, nie podziałowi technicznemu backendu. Statusy mają tekst i ikonę niezależnie od koloru. Język interfejsu: angielski jako domyślny, polski przez i18n. Daty lokalne z możliwością odczytu UTC. Użytkownik zawsze widzi organizację, produkt i kontekst podatności. Nigdy nie stosować jednego zielonego wskaźnika „secure” dla całego klienta.

Wspólny system wizualny Aftory: [Design system](11_DESIGN_SYSTEM.md). Strona marketingowa nie jest kolejnym ekranem operacyjnym. Layout platformy wynika z przepływów i potrzeb użytkowników Aftory, nie z cudzej witryny lub aplikacji. Zasady niezależnego projektowania: ADR-020 i docs/11. Maskotka nie zastępuje statusu ani komunikatu bezpieczeństwa.

## Mapa ekranów

| Ekran | Zadanie użytkownika | Zawartość i akcje |
|---|---|---|
| Overview | Znaleźć priorytetowe kampanie | Otwarte kampanie, ekspozycja, nieznane stany, wygasające dowody, błędy synchronizacji; drill-down |
| Products | Zarządzać produktami | Lista, szczegóły, wydania, manifesty, SBOM, historia ocen |
| Customers & Installations | Zarządzać installed base | Klienci, środowiska, węzły, zakres, ostatnie obserwacje, import CSV |
| Vulnerabilities | Ustalić wpływ | Ustalenia z SCA, oceny wydań, zatwierdzenie, lista potencjalnego wpływu |
| Campaigns | Koordynować działania | Zakres, oś czasu, zadania, komunikacja, wyjątki, potwierdzenia, eksport |
| Evidence | Wyjaśnić stan | Pochodzenie, czas, metoda, manifest, historia, powód odrzucenia, konflikt |
| Verification plan (Evidence Gap Planner) | Opracować plan | Luki, katalog akcji, ograniczenia, wariant planu, koszt, niepokryte luki, zatwierdzenie |
| Integrations | Kontrolować dane | Rejestr źródeł, zakres dostępu, synchronizacja, retry, kwarantanna |
| Administration | Zarządzać organizacją | Użytkownicy, role, polityki, audyt, retencja, eksport |

Evidence i Planner dostępne także kontekstowo z kampanii lub instalacji, bez ponownego wybierania tych samych danych. Nie dublować logiki między ekranami.

## WF-01. Onboarding producenta

Aktor: Administrator. Warunek: organizacja utworzona w kontrolowanym procesie.

1. Zaproszenie i logowanie OIDC; wybór organizacji.
2. Dodanie produktu, skonfigurowanie polityki dowodów i źródła integracyjnego.
3. Import rejestru klientów, instalacji i węzłów z podglądem błędów oraz mapowaniem identyfikatorów.
4. Potwierdzenie znanego zakresu topologii, wskazanie osób odpowiedzialnych i metod pomiaru.
5. Import pierwszych wydań i SBOM; kontrola kompletności. Dashboard pokazuje braki, a nie sztuczne 100% bezpieczeństwa.

Alternatywa: błędne rekordy trafiają do raportu/kwarantanny; brak mapowania blokuje ich użycie. Użytkownik może poprawić dane i powtórzyć operację bez duplikacji.

## WF-02. Od wydania do podatności

Aktor: DevOps, następnie Security Manager.

Istniejący pipeline klienta (lub lokalny emitter w laboratorium) rejestruje niezmienny release ID, wersję i manifest → SBOM trafia do PSCP i jest powiązany z odpowiednim projektem SCA → import ustaleń → Security Manager ocenia wpływ na wydanie, wskazuje źródło i zatwierdza → silnik przelicza węzły i instalacje → widok wpływu prezentuje potwierdzoną obecność podatnego wydania, poprawione, niedotknięte oraz nierozstrzygnięte.

Alternatywy: nieznana tożsamość artefaktu, nieaktualne ustalenie lub brak zaakceptowanej oceny skutkują unknown/review. Samo zniknięcie CVE z kolejnego skanu nie zamyka problemu.

## WF-03. Kampania poprawkowa

Aktor: Security Manager, Operator. Warunek: istnieje ustalenie lub jawnie zdefiniowany problem bezpieczeństwa.

1. Utworzenie kampanii z określonym zakresem instalacji, podatnością, celem, właścicielem i terminem.
2. Wskazanie zatwierdzonego poprawionego wydania (może być niedostępne na początku).
3. Rozdzielenie zadań naprawczych od weryfikacyjnych; lista instalacji potencjalnie dotkniętych, także nieznanych.
4. Zarejestrowanie kontaktu z klientem oraz wykonanie aktualizacji poza PSCP; zapis zdarzenia deploymentu/zmiany.
5. Pozyskanie nowego dowodu dla każdego wymaganego węzła. System nie uznaje statusu ticketu za dowód.
6. Zamknięcie jako verified wyłącznie przy spełnieniu reguł; inaczej open lub exception z terminem i uzasadnieniem.
7. Ponowne otwarcie do weryfikacji po wygaśnięciu, zmianie, nowym węźle lub zmianie oceny wydania.

## WF-04. Evidence Gap Planner

Aktor: Operator lub Security Manager. Warunek: kampania/wybrana podatność z aktualnie obliczonymi lukami.

1. System pokazuje atomowe luki i przyczyny; użytkownik może wybrać zakres (pełny domyślnie, filtr jawny).
2. Operator definiuje dostępne działania, np. odczyt monitoringu, zbiorczy odczyt API, weryfikację tożsamości, raport klienta, potwierdzenie topologii. Dla każdej akcji ustala zakres, koszt w minutach, wymagane uprawnienia i właściciela.
3. Użytkownik wybiera limit czasu oraz dopuszczalność kontaktu i raportów offline. Nieautoryzowane działania są wykluczone.
4. System pokazuje plan, pokrycie, koszt, niepokryte luki, tryb optymalności i wyjaśnienie. Użytkownik może zmienić parametry i obliczyć ponownie.
5. Zatwierdzenie tworzy zadania; wykonanie odbywa się przez istniejące narzędzia/osoby.
6. Operator importuje wyniki; dopiero Evidence Engine aktualizuje status. Jeśli kontrola się nie udała, luka pozostaje. Planner może zaproponować nowy plan.

## WF-05. Konflikt i rollback

W widoku dowodu użytkownik widzi sprzeczne obserwacje, ich źródła oraz znaczniki czasu. Nie usuwa niewygodnego dowodu. Rejestruje korektę, unieważnienie źródła lub nową obserwację zgodnie z uprawnieniami. Zdarzenie zmiany wydania blokuje wykorzystanie wcześniejszych pomiarów; wiarygodny nowy pomiar podatnego wydania przywraca affected. Kampania i raport pokazują zmianę oraz powód.

## WF-06. Raport dla kierownictwa

Wybrać kampanię, datę obliczenia i zakres. Widok przedstawia licznik wszystkich instalacji, stan poszczególnych jednostek, luki, wyjątki, pokrycie planu i stan komunikacji. Raport zawiera identyfikatory dowodów, politykę i timestamp; eksport nie obejmuje niepotrzebnych danych osobowych ani sekretów. Raport historyczny jest migawką, nie aktualnym stanem bezpieczeństwa.

## Wzorce interakcji

Tabela z filtrami, paginacją, zachowaniem kontekstu i pustym stanem; szczegóły w panelu lub stronie; operacje destrukcyjne jako archiwizacja z potwierdzeniem; import jako preview → commit → wynik; zadania asynchroniczne z retry; błędy bez ujawniania sekretów; stan źródła degraded/stale jawny. Akcja zatwierdzenia oceny, wyjątku i zmiany zaufania wymaga podsumowania wpływu i uzasadnienia. Brak źródła lub danych nie może znikać w filtrze domyślnym.

## WF-07. Codzienna kontrola floty

Overview pokazuje aktualne / zaległe / EOL / unknown oraz rozbieżności węzłów i świeżość danych, oddzielnie od ekspozycji CVE. Operator definiuje politykę wydania i termin aktualizacji per kanał; drill-down prowadzi do instalacji, manifestu, przyczyn i historii. Raporty okresowe są snapshotami, nie domniemaniem pełnego pokrycia. Użytkownik może rozpocząć istniejącą kampanię z listy luk. Implementacja: [docs/44](44_FLEET_DASHBOARD.md). Administrator/programista może pełnić role operacyjne i security, z audytem i polityką zatwierdzeń; stanowisko PSIRT nie jest wymagane.

## Błędy produktu, aktualizacje i strategia (M6)

### WF-08. Błąd produktu: od wpisu do poprawki u klientów

Aktor: Operator, Menedżer bezpieczeństwa. Specyfikacja: [docs/114](114_KNOWN_ISSUES.md).

1. Operator wpisuje znany problem i wskazuje wydania z błędem. Osoba uprawniona zatwierdza oceny.
2. Aftory dzieli instalacje na cztery grupy i podaje przyczynę każdej.
3. Osoba otwiera kampanię, wysyła zatwierdzony komunikat z obejściem i uzupełnia brakujące pomiary przez Planer luk.
4. Poprawka wychodzi dotychczasową drogą producenta. Dowód pokazuje, gdzie naprawdę działa.
5. Kampania zamyka się, gdy na wszystkich instalacjach z zakresu działa wydanie bez błędu. Potwierdzenie klienta, że problem ustąpił, jest zapisane osobno.
6. Powrót do błędnego wydania otwiera kampanię ponownie.

### WF-09. Aktualizacja, która wymaga nowszego środowiska

Aktor: Operator. Specyfikacja: [docs/115](115_UPGRADE_INTELLIGENCE.md).

1. Producent opisuje wymagania wydania i dozwolone przejścia.
2. Symulacja pokazuje, ilu klientów utknie, zanim wymaganie wejdzie w życie.
3. Dla wydania docelowego Aftory dzieli instalacje na sześć grup i wskazuje przeszkody oraz braki.
4. Operator uzupełnia braki, tworzy plan klienta i dołącza wybrane kroki do kampanii.
5. Aktualizację wykonuje klient albo wdrożeniowiec poza Aftory. Wynik potwierdza dowód.

### WF-10. Wybór strategii poprawki

Aktor: Menedżer bezpieczeństwa z kierownikiem technicznym. Specyfikacja: [docs/116](116_PATCH_STRATEGY.md).

1. Z kampanii osoba otwiera porównanie i wybiera szablony strategii.
2. Wpisuje możliwość backportu, nakład i moce, albo zostawia je jako nieznane.
3. Porównuje pokrycie, nakład, czas i listę nieobjętych. Aftory rekomenduje strategię tylko wtedy, gdy wynik jest jednoznaczny.
4. Osoba uprawniona zatwierdza strategię z powodem. Kampania dostaje cele dla instalacji, a zadania powstają po podglądzie.
