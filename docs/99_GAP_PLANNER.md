<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 99. Planer luk całej firmy (PSCP-143)

[← Słownik](98_GLOSSARY.md) · [Solver planu](33_PLAN_SOLVER.md) · [Zatwierdzenie planu](34_PLAN_APPROVAL.md) · [Katalog działań](32_ACTION_CATALOG.md) · [Model domeny §5](05_DOMAIN_MODEL.md)

Decyzja właściciela z 2026-12-25: planer luk to rzecz, która wyróżnia Aftory, więc ma stać w menu pod swoją nazwą i odpowiadać za całą firmę, a nie być zakładką jednej kampanii. Spełnia FR-057.

Od PSCP-172 (polecenie właściciela z 2026-12-30 po audycie UX) jest jeden planer. Zakładka „Planer luk” w kampanii to ten sam ekran zawężony do niej przez `campaignId`. Wcześniej były dwa, z innymi liczbami dla tych samych luk. Dawne zapisane plany kampanii (docs/33, docs/34) zostają do odczytu pod „Wcześniejsze plany”, a ich trasy API działają bez zmian.

## Co liczy

`GET /api/v1/planner?allowCustomerContact=&allowOfflineReports=&campaignId=` bierze luki ze wszystkich trwających kampanii (`open`, `reopened`), najwyżej 50, zaczynając od najbliższego terminu. `moreCampaigns` mówi, ile pominięto. Z `campaignId` bierze tylko tę kampanię; gdy jest zamknięta, `campaigns` jest puste. Odpowiedź zawiera luki, sprawdzenia, które mogą je zamknąć, i najlepszy wybór dla całego zakresu budżetów czasu.

Reguły pokrycia, wykluczeń i celu są te same, co w planie kampanii (docs/32, docs/05 §5). Dochodzi jedna:

- **Jedno sprawdzenie liczy się raz, choć odpowiada kilku kampaniom.** Pomiar serwera mówi, co na nim działa, więc odpowiada na każdą podatność, która czeka na ten serwer. Ocena podatności odpowiada tylko na jedną podatność, dlatego przegląd ocen jest liczony osobno w każdej kampanii (`campaignId` przy sprawdzeniu).

Budżety idą co 5 minut albo rzadziej, tak żeby punktów było najwyżej 41 (`stepMinutes`). Ostatni punkt to najtańszy sposób na wszystko, co da się pokryć. Każdy punkt liczy solver z docs/33 z limitem 60 ms, ostatni z limitem 2 s. Gdy wyszukiwanie zostało przerwane i większy budżet dałby gorszy wynik, zostaje wybór z mniejszego, więc więcej czasu nigdy nie daje mniej. `mode` przy punkcie mówi, czy wybór jest optymalny.

Interfejs niczego nie liczy: suwak tylko wybiera jeden z gotowych punktów.

## Zatwierdzenie

`POST /api/v1/planner/approve` przyjmuje budżet, ustawienia i `inputDigest` planu, który osoba widziała. Serwer liczy plan od nowa. Jeśli skrót jest inny, bo przybyły dowody albo zmienił się koszt działania, odpowiada 409 i nic nie tworzy.

- Jedno sprawdzenie to jedno zadanie. Stoi w tej z odpowiadanych kampanii, która ma najbliższy termin.
- Otwarte zadanie z tego samego sprawdzenia, także utworzone z planu jednej kampanii, jest używane ponownie.
- Zapis zostaje w `company_plans`: ustawienia, wejście solvera, wybór i zadania. Tabela jest tylko do dopisywania, a audyt dostaje `company_plan.approved`.
- Zadanie nie zmienia stanu dowodów. Luka zamyka się dopiero wtedy, gdy przyjdzie dowód (T-PL-04).

Odczyt mają wszystkie role, zatwierdzenie administrator, menedżer bezpieczeństwa i operator (docs/47). Osoba ograniczona do produktów zatwierdza tylko plan jednej kampanii ze swojego produktu; bez `campaignId` dostaje 403.

## Ekran

`/planner`, w menu „Planer luk”. Od góry: czas zespołu z krzywą, która pokazuje, ile luk zamyka każda kolejna godzina, przełączniki kontaktu z klientem i raportów offline, tablica z działaniami i instalacjami połączonymi światłem, przycisk tworzący zadania, lista kroków, to, co plan daje każdej kampanii, i wszystko, czego plan nie zamyka, z powodem. Bez wyboru czas to dwie godziny albo mniej, jeśli mniej wystarczy. Ustawienia są w adresie (`minutes`, `contact=no`, `offline=no`). Stary adres `/planner?campaignId=` prowadzi do zakładki tej kampanii.

Kable są rysunkiem dla oka. To samo mówią słowa w obu listach, a przy ograniczonym ruchu kable stoją w miejscu.

## Granice

- Czas dojazdu, godziny pracy i kolejność w kalendarzu nie wchodzą do planu.
- Minuty pochodzą z katalogu działań, więc plan jest tak dobry, jak te szacunki.
- Zmierzone na danych testowych i demo; dla setek instalacji liczy się czas odczytu stanu każdej kampanii (docs/62).
