# 33. Plan weryfikacji: solver i wyjaśnienie (PSCP-032)

[← Katalog działań](32_ACTION_CATALOG.md) · [Model domeny §5](05_DOMAIN_MODEL.md) · [Przepływy UX, WF-04](04_WORKFLOWS_UX.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-032, do akceptacji w PR. Spełnia FR-052 (plan w budżecie minut, ze zgodą na kontakt i raporty offline; najpierw maksimum pokrycia, potem minimum kosztu; luki bez działania zostają jawne) i FR-053 (uzasadnienie, szacunki, niepokryte luki, status optymalny albo heurystyczny, ograniczony czas obliczeń). Testy T-PL-01, T-PL-02 i T-PL-03 oraz porównanie z pełnym przeglądem. Zatwierdzenie planu, tworzenie zadań i ekran planu opisuje [docs/34](34_PLAN_APPROVAL.md), a plan dla wszystkich kampanii naraz [docs/99](99_GAP_PLANNER.md).

## Obliczenie

`POST /api/v1/campaigns/{id}/plans` przyjmuje:

- `minutesBudget`: budżet minut pracy, od 0 do 1 000 000. Brak oznacza „bez budżetu”, czyli pełne możliwe pokrycie najniższym kosztem.
- `allowCustomerContact` i `allowOfflineReports`: domyślnie `false`. Działania, które wymagają kontaktu z klientem albo dają raport offline, są bez tej zgody wykluczane z powodem `customer_contact_not_allowed` albo `offline_report_not_allowed`.

Odpowiedź to 202 z planem w stanie `computing` i zadaniem `plan.compute`. Zadanie bierze aktualne pokrycie luk kampanii (docs/32), stosuje ustawienia planu, uruchamia solver i zapisuje wszystko naraz: wejście, skrót wejścia, wynik i wyjaśnienie. Interfejs nie czeka na obliczenie (T-PL-03), tylko odczytuje plan albo zadanie.

## Cel i solver

Kryterium jest leksykograficzne (docs/05 §5):

1. jak najwięcej różnych pokrytych luk (luka liczy się raz, choćby pokrywało ją kilka działań),
2. potem jak najmniej minut,
3. potem jak najmniej działań,
4. potem najmniejsze identyfikatory kandydatów, żeby ten sam wejściowy problem zawsze dawał ten sam plan.

Czas oczekiwania na klienta nie wchodzi do kosztu; jest pokazany przy kroku.

`plan-solver-v1` działa tak:

- Najpierw zachłannie: wybiera kandydata z największą liczbą nowych luk na minutę (darmowy przed płatnym), a potem usuwa kandydatów, których luki pokrywają już pozostali.
- Przy co najwyżej 40 kandydatach dalej szuka dokładnie: podział i ograniczenia, z górnym ograniczeniem z sumy luk pozostałych kandydatów. Wynik zachłanny jest punktem startu, więc przerwanie zawsze zostawia wykonalny plan.
- Limit czasu to 2 sekundy. Po jego przekroczeniu albo przy ponad 40 kandydatach plan ma `mode: heuristic` i powód `time_limit` albo `too_many_candidates`. Plan heurystyczny nigdy nie jest nazwany optymalnym.

Testy jednostkowe porównują wynik dokładny z pełnym przeglądem wszystkich podzbiorów na 300 losowych problemach.

## Wyjaśnienie

`GET /api/v1/plans/{id}` zwraca:

- **Kroki** w kolejności, która najlepiej tłumaczy plan: najpierw te, które pokrywają najwięcej nowych luk. Każdy krok ma działanie, instalację (przy koszcie na instalację), minuty, czas oczekiwania, nowo pokryte luki i kandydatów alternatywnych, którzy też mogli je pokryć.
- **Niepokryte luki** z powodem:
  - `no_candidate`: żadne działanie w katalogu jej nie pokrywa albo wszystkie wykluczył katalog lub ograniczenie,
  - `excluded_by_plan_settings`: pokryłyby ją tylko działania wykluczone ustawieniami planu,
  - `over_budget`: dało się ją pokryć, ale nie w budżecie razem z lepszymi wyborami.

  Przy każdej podane są powody wykluczeń, które jej dotyczyły.
- **Migawkę wejścia**: luki, kandydaci z rewizją działania i zamrożonym kosztem oraz wykluczenia.
- Algorytm, tryb, czas obliczeń, liczbę węzłów przeszukiwania i skrót wejścia (SHA-256).

## Nieaktualność

Skrót obejmuje to, co decyduje o wyniku: luki z rozwiązaniem, kandydatów z rewizją działania, kosztem i lukami, wykluczenia oraz ustawienia planu. Nie obejmuje nazw ani znaczników czasu. Odczyt pojedynczego planu liczy skrót dla bieżącego pokrycia i zwraca `stale: true`, gdy się różni, np. po zmianie kosztu działania, nowym dowodzie albo zmianie zakresu (FR-055). Plan nie jest przeliczany w miejscu: nowe obliczenie tworzy nowy plan, a stary zachowuje koszty, z których skorzystał. Lista planów (`GET /campaigns/{id}/plans`) nie zawiera migawki, wyniku ani flagi.

Obliczenie planu nie zmienia stanu dowodów, luk ani kampanii. Żądanie i wynik trafiają do audytu (`plan.requested`, `plan.computed`).
