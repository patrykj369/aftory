<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 101. Zespoły, dyżury, eskalacja i przekazywanie alertów (PSCP-146, PSCP-147)

[← Alerty bezpieczeństwa](69_SECURITY_ALERTS.md) · [Terminy reakcji](102_RESPONSE_TIMES.md) · [Threat model](47_THREAT_MODEL.md) · [Słownik](98_GLOSSARY.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane. Decyzja właściciela 2026-12-25: alertowanie klasy enterprise z grupami, dyżurami i eskalacją między działami.

Alert ma trafić do człowieka, który teraz odpowiada za ten produkt, a nie do wszystkich naraz. Gdy ten człowiek nie odpowie, dowiaduje się następny. Gdy sprawa należy do innego działu, przekazuje się ją z powodem, a historia zostaje.

## 1. Zespół

Zespół to dział, który odpowiada za produkty: nazwa, opis, członkowie, prowadzący (opcjonalny, musi być członkiem), produkty i dyżur. Do 100 zespołów na organizację i do 200 osób w zespole.

- **Produkt ma najwyżej jeden zespół.** Próba przypisania drugiego kończy się błędem z nazwą pola. Ekran mówi, które produkty nie mają nikogo.
- Nowy alert dostaje zespół swojego produktu. Dodanie albo zmiana zespołu przypisuje mu też otwarte alerty jego produktów, za które nikt nie odpowiada. Alert przekazany innemu zespołowi zostaje tam, gdzie go przekazano.
- Zespołu nie da się usunąć, dopóki wskazuje go reguła alertu albo odpowiada za otwarty alert (409 z powodem).
- Zespół **nie daje uprawnień**. O tym, co osoba może zrobić, nadal decyduje jej rola (docs/47).

## 2. Dyżur

Osoby z listy dyżurów zmieniają się po kolei co `shiftDays` dni (1–28) o godzinie `handoverTime` w strefie zespołu, licząc od `rotationStart`. Zmiana czasu na letni i zimowy nie przesuwa godziny zmiany. Godzina, której wiosną nie ma, przechodzi na pierwszą istniejącą.

- Kto odszedł z organizacji, jest pomijany, a jego dyżur bierze następna osoba.
- **Zastępstwo** (najwyżej 90 dni) ma pierwszeństwo przed kolejnością. Ustawia je administrator albo członek zespołu, bo choroba nie czeka na administratora. Gdy zastępstwa się nakładają, liczy się ostatnio dodane.
- Ekran pokazuje obecny dyżur i pięć następnych. Liczy je ta sama funkcja (`OnCall.Shifts`), z której korzystają alerty.

Dokąd trafia wiadomość do zespołu:

| Wybór w regule | Dostaje | Gdy nikogo takiego nie ma |
|---|---|---|
| osoba na dyżurze | osoba, która ma teraz dyżur albo zastępstwo | prowadzący, a bez niego wszyscy członkowie |
| prowadzący | prowadzący | wszyscy członkowie |
| wszyscy | wszyscy aktywni członkowie | reguła nikogo nie powiadamia i widać to w przebiegu alertu |

Dyżur liczy się w chwili wysyłki, a nie w chwili zapisania reguły.

## 3. Reguła i stopnie eskalacji

Reguła alertu wskazuje odbiorców rolami, osobami, zespołami albo jako „zespół odpowiedzialny za alert”. Te same pola ma każdy stopień eskalacji:

- do 5 stopni, każdy po 5 min do 7 dni od alertu i później niż poprzedni;
- stopień działa tylko wtedy, gdy alert jest nadal nowy i ma tę samą wersję; potwierdzenie zatrzymuje wszystkie następne;
- stopień idzie kanałami reguły, a zapis w historii mówi, który to był stopień;
- ponowne uruchomienie zadania nie wysyła niczego drugi raz: klucz dostarczenia zawiera etap (`initial`, `escalation`, `escalation_2` i dalej).

Dopóki alert czeka, jego szczegół pokazuje **co się stanie, jeśli nikt nie potwierdzi**: czas każdego stopnia i osoby, do których trafi według dzisiejszego dyżuru. Stopień, który do nikogo nie trafia, jest nazwany wprost.

Dawna pojedyncza eskalacja reguły została przeniesiona przez migrację `Teams` jako pierwszy stopień, z tym samym czasem i tymi samymi osobami.

## 4. Przekazanie

Administrator, Security Manager i Operator mogą przekazać otwarty alert innemu zespołowi. Powód jest obowiązkowy (do 500 znaków). Alert dostaje nową wersję, znowu jest nowy i nie ma właściciela.

Od razu dowiaduje się tylko osoba, która ma dyżur w nowym zespole: zawsze w aplikacji, a poza nią kanałami reguł, które obejmują ten alert. Reszta odbiorców tych reguł nie dostaje drugiej wiadomości o tym samym. Eskalacja reguł liczy czas od nowa i „zespół odpowiedzialny” oznacza już nowy zespół. Historia alertu pokazuje zdarzenie `handed_over` z zespołem, osobą i powodem, a dziennik audytu wpis `security_alert.handed_over`.

409 dostaje próba przekazania alertu zamkniętego albo zespołowi, który już go ma.

## 5. API

| Trasa | Kto |
|---|---|
| `GET /teams` | każda rola |
| `POST /teams`, `PUT/DELETE /teams/{id}` (zmiana z `revision`, 409 przy zmianie w międzyczasie) | Administrator |
| `POST /teams/{id}/substitutes`, `DELETE /teams/{id}/substitutes/{substituteId}` | Administrator albo członek zespołu |
| `POST /security-alerts/{id}/hand-over` (`teamId`, `note`) | Administrator, Security Manager, Operator |
| `GET /security-alerts?teamId=…` | każda rola |

Tabele `teams` i `team_substitutes` mają RLS. Audyt: `team.created/changed/removed`, `team.substitute_added/removed`, `security_alert.handed_over`.

## 6. Testy

- `OnCallTests`: kolejność, granica zmiany, zmiana czasu, osoby, które odeszły, zastępstwa i droga zastępcza do prowadzącego i wszystkich.
- `AlertTests.An_alert_reaches_the_team_on_call_escalates_in_steps_and_can_be_handed_over_to_another_team`: baza PostgreSQL i prawdziwe zadania workera.
- `RouteSecurityTests`, `CrossTenantSweepTests`: role i izolacja organizacji na nowych trasach.
- Web: `Teams.test.tsx`, `AlertRules.test.tsx`, `SecurityAlerts.test.tsx`.

## 7. Ograniczenia

- Dyżur ma jedną kolejność na zespół. Nie ma osobnej na noc i weekend ani dyżuru zapasowego; zastępuje je pierwszy stopień eskalacji.
- Nie ma importu grafiku z PagerDuty, Opsgenie ani kalendarza.
- Zespół nie ogranicza widoczności danych: każdy członek organizacji widzi to, na co pozwala jego rola.
- Zespół jest przypisany do całego produktu, nie do składnika ani klienta.
- Zespół nie daje dostępu. Członek zespołu ograniczony do innych produktów jest pomijany przy powiadomieniach (PSCP-149, [docs/104](104_PRODUCT_PERMISSIONS.md)).
