# 32. Katalog działań, ograniczenia i pokrycie luk (PSCP-031)

[← Kampanie](31_CAMPAIGNS.md) · [Model domeny §5](05_DOMAIN_MODEL.md) · [Przepływy UX, WF-04](04_WORKFLOWS_UX.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-031, do akceptacji w PR. Spełnia FR-051 (katalog działań z pokryciem luk, szacowanymi minutami, typem, właścicielem, ograniczeniami i źródłem; koszt nieujemny, działanie niedostępne wykluczone, pokrycie wyjaśnialne) i część T-PL-02 dotyczącą katalogu: zakaz kontaktu, brak działania i nakładające się zakresy bez podwójnego liczenia luk. Wybór działań w limicie czasu (solver) opisuje [docs/33](33_PLAN_SOLVER.md).

## Działanie

Działanie to sposób pozyskania brakującej informacji, nie naprawa. Ma następujące pola:

- **Rodzaj**: odczyt monitoringu, zbiorczy odczyt API, pomiar runtime, weryfikacja tożsamości, raport klienta, potwierdzenie zakresu albo przegląd oceny.
- **Rozwiązania**: jakie luki może pokryć. Są to te same wartości `resolution`, które luka podaje w docs/29, np. `measure_runtime` czy `confirm_topology`. Bez podanej listy przyjmowane są typowe dla rodzaju, a operator może je zmienić.
- **Koszt**: szacowane minuty pracy, od 0 do 100 000 (wymusza to też ograniczenie w bazie). Koszt liczony jest raz dla wszystkich pasujących luk (`once`, np. zbiorczy eksport z monitoringu) albo osobno dla każdej instalacji (`per_installation`). Czas oczekiwania na klienta (`waitHours`) jest osobną metadaną i nie wchodzi do kosztu (docs/05 §5).
- **Kontakt i tryb**: czy wymaga kontaktu z klientem i czy wynik przychodzi jako raport offline. Raport klienta ma oba domyślnie włączone.
- **Zakres** (opcjonalnie): produkt, klient, środowisko. Puste pole oznacza „dowolne”.
- **Źródło dowodów** (opcjonalnie), na którym działanie się opiera. Działanie jest niedostępne, gdy to źródło nie jest aktywne.
- **Właściciel**, stan aktywności i rewizja.

Nazwy są unikalne w organizacji. Każda zmiana podnosi rewizję i dopisuje wpis do `catalog_action_revisions`: zmienione pola jako [stara, nowa] wartość oraz koszt po zmianie. Ta historia jest tylko do dopisywania, co wymuszają wyzwalacze bazy, więc plan (PSCP-032/033) może wskazać, z jakiego kosztu skorzystał (FR-055). Zmiana wymaga rewizji, którą widział użytkownik; nieaktualna daje 409. Zapis tych samych wartości nie tworzy rewizji. Utworzenie i zmiana trafiają do audytu i outboxa (`action.changed`), żeby plany mogły później oznaczyć się jako nieaktualne.

## Ograniczenia

- `no_customer_contact` dla klienta albo instalacji wyklucza działania wymagające kontaktu. Działania bez kontaktu, np. odczyt monitoringu, pozostają dostępne.
- `action_unavailable` dla klienta albo instalacji wyklucza jedno działanie, np. gdy klient nie ma monitoringu.

Ograniczenie ma powód i opcjonalny termin ważności. Zniesienie wymaga powodu, a zniesione ograniczenie zostaje w historii (`includeRemoved=true`). Zgody na kontakt i raporty offline na poziomie całego planu (WF-04 krok 3) są parametrami obliczenia w PSCP-032.

## Pokrycie luk kampanii

`GET /api/v1/campaigns/{id}/coverage` bierze luki instalacji w zakresie kampanii, liczone przy odczycie (docs/29), i dopasowuje je do katalogu. Działanie pokrywa lukę, gdy zakres działania pasuje do instalacji i działanie oferuje rozwiązanie wymagane przez lukę.

- **Kandydaci**: jedno działanie z jednym kosztem dla wszystkich swoich luk albo jedno działanie dla jednej instalacji. Każdy kandydat ma stabilny identyfikator (działanie i instalacja), koszt i listę luk.
- **Wykluczenia** zawsze podają powód i luki, których dotyczą: działanie nieaktywne, źródło nieaktywne, zakaz kontaktu, działanie niedostępne w danym miejscu. Nic nie znika po cichu.
- **Luki bez dostępnego działania** są wymienione jawnie (FR-052).
- Nakładające się działania mogą wskazywać tę samą lukę, ale luka istnieje raz: `totals` liczą luki, a nie pary działanie–luka.
- Wynik jest deterministyczny: ta sama lista luk, katalog i ograniczenia dają tych samych kandydatów w tej samej kolejności.

Pokrycie to oczekiwanie, że informację da się pozyskać, a nie wynik. Stan instalacji zmienia dopiero dowód przetworzony przez Evidence Engine.

## Interfejs

Pokrycie jest w kampanii, w zakładce **Plan weryfikacji** (`/campaigns/{id}?tab=plan`, od PSCP-131; dawny adres `/planner` prowadzi do niej): zdanie z liczbą brakujących danych, tymi z dostępnym działaniem i bez niego, dane bez działania z powodem i potrzebnym rozwiązaniem, a po rozwinięciu wszystkie działania z kosztem i wykluczenia z powodem.

Katalog i ograniczenia są w **Ustawienia → Katalog działań** (`/settings/actions`, od PSCP-130):

- **Katalog działań** z rodzajem, rozwiązaniami, właścicielem, rewizją i flagami kontaktu i raportu offline. Role z prawem zapisu zmieniają koszt w miejscu (bez wartości ujemnych) i włączają albo wyłączają działanie. Formularz nowego działania podpowiada rozwiązania i kontakt na podstawie rodzaju.
- **Ograniczenia** z powodem, dodawanie dla klienta i znoszenie z powodem.

## Ograniczenia implementacji

- Pokrycie liczone jest dla najwyżej 2000 instalacji kampanii, tak jak widok kampanii.
- Ograniczenia na poziomie instalacji i termin ważności są dostępne przez API; interfejs dodaje ograniczenia dla klienta.
- Uprawnienia wymagane przez działanie (docs/05 `permissions`) nie są jeszcze modelowane osobno. Właściciel jest opisem, nie kontem użytkownika.
