# 34. Ekran planu i zatwierdzanie zadań (PSCP-033)

[← Solver planu](33_PLAN_SOLVER.md) · [Kampanie](31_CAMPAIGNS.md) · [Przepływy UX, WF-04](04_WORKFLOWS_UX.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-033, do akceptacji w PR. Spełnia FR-054 (zatwierdzenie planu przez operatora tworzy zadania; wykonanie zadania nie zmienia stanu instalacji; ponowna akceptacja identycznego planu nie duplikuje zadań) i FR-055 (nieaktualny plan wymaga ponownego obliczenia i przeglądu, stare plany zostają). Test T-PL-04. Zamyka kroki 3–5 przepływu WF-04.

## Ekran

Strona „Plan weryfikacji” (do PSCP-129 „Planer luk”) po wyborze kampanii ma sekcję z planem:

- **Ustawienia** (operator, Security Manager, administrator): budżet minut (puste pole oznacza brak budżetu), zgoda na kontakt z klientem i zgoda na raporty offline. „Oblicz plan” zleca obliczenie w tle.
- **Obliczanie nie blokuje strony.** Plan w trakcie liczenia jest pokazany jako stan, a strona odczytuje go co sekundę, aż będzie gotowy (T-PL-03).
- **Podsumowanie**: pokryte luki z wszystkich, szacowana praca w minutach, liczba kroków i luk niepokrytych. Tryb „Optymalny” albo „Heurystyczny” jest podany słowem, a przy heurystycznym także powód. Pod spodem ustawienia, czas obliczenia i czas trwania.
- **Kroki**: działanie, instalacja albo „wszystkie pasujące”, koszt i ewentualne oczekiwanie. Kolumna „Dlaczego” podaje, ile nowych luk pokrywa krok i jakiego rodzaju, oraz czy inne działania też mogły je pokryć.
- **Luki niepokryte**: instalacja i węzeł, przyczyna luki i powód, dla którego plan jej nie pokrywa, razem z wykluczeniami, które jej dotyczyły.
- **Historia**: przy więcej niż jednym planie lista wcześniejszych z datą, pokryciem, kosztem i znacznikiem zatwierdzenia. Stare plany zostają bez zmian.
- **Nieaktualny plan** ma ostrzeżenie i przycisk „Oblicz ponownie z tymi ustawieniami”; nie da się go zatwierdzić.

Rola „Viewer” widzi plany i wyjaśnienia, ale nie liczy ani nie zatwierdza.

## Zatwierdzenie

`POST /api/v1/plans/{id}/approve` dla planu gotowego i aktualnego:

1. Blokuje kampanię na czas zatwierdzenia, więc dwa równoległe zatwierdzenia nie utworzą tego samego zadania.
2. Dla każdego kroku tworzy zadanie kampanii: typ „kontakt”, gdy działanie wymaga kontaktu z klientem, w przeciwnym razie „weryfikacja”. Tytuł to nazwa działania i instalacja, właściciel pochodzi z katalogu. Zadanie pamięta plan i krok (`planId`, `planCandidateId`).
3. Krok, który ma już otwarte zadanie w tej kampanii (otwarte albo w toku), dostaje to zadanie zamiast nowego. Dotyczy to ponownego zatwierdzenia tego samego planu i zatwierdzenia identycznego planu policzonego od nowa. Wymusza to też unikalny indeks bazy na otwartych zadaniach kroku.
4. Zapisuje czas i autora zatwierdzenia, a do audytu trafia `plan.approved` z liczbą utworzonych i ponownie użytych zadań.

Odpowiedź podaje zadania oraz liczby `created` i `reused`. Plan w trakcie liczenia, nieudany albo nieaktualny daje 409. Po zakończeniu zadania (`done` albo `failed`) nowy plan może dla tego kroku utworzyć nowe zadanie, bo luka nadal istnieje, dopóki nie przyjdzie dowód.

Wykonanie zadania niczego nie potwierdza. Stan instalacji zmienia się dopiero, gdy Evidence Engine dostanie nowy dowód (WF-04 krok 6). Test T-PL-04 sprawdza, że po zatwierdzeniu i oznaczeniu zadania jako wykonanego liczniki kampanii są takie same jak przed planem.

## Ograniczenia

- Zadania z planu nie mają terminu; ustawia się go w kampanii.
- Odczyt co sekundę dotyczy tylko planu w trakcie liczenia i kończy się, gdy plan jest gotowy albo użytkownik opuści stronę.
