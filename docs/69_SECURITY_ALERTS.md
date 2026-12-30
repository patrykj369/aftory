<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 69. Alerty bezpieczeństwa 24/7: priorytety, routing, kanały i eskalacja (PSCP-091)

[← Monitoring podatności](68_ADVISORY_MONITORING.md) · [Specyfikacja docs/64 §3](64_CONTINUOUS_VULNERABILITY_RESPONSE.md) · [Webhooki](55_WEBHOOKS.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Threat model](47_THREAT_MODEL.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-091, do akceptacji w PR. Realizuje docs/64 §3 (FR-083–084). Kampanie z wysyłką do klientów (PSCP-092) to osobne zadanie.

Gdy monitoring (docs/68) dopasuje opublikowaną podatność do składników wydań, Aftory tworzy alert bezpieczeństwa i mówi o nim wybranym osobom: w aplikacji, przez webhook (Teams, Slack, własny odbiorca), e-mailem przez serwer pocztowy organizacji i SMS-em przez jej bramkę. Alert to wezwanie, żeby spojrzeć. Nie jest oceną, nie zmienia wyniku, dowodu ani stanu węzła, nie otwiera sprawy CRA i niczego nie wysyła klientom.

## 1. Alert

Jeden alert na parę (advisory, produkt) w organizacji. Liczy się z otwartych dopasowań: `matched`, `confirmed` i `candidate`. Kandydat (wersja, której reguły nie rozstrzygają) też podnosi alert, bo brak danych to nie brak wpływu. Alert ma liczbę wydań, dopasowań i kandydatów, KEV, rewizję, stan `new` / `acknowledged` / `resolved`, właściciela i link do Impact View.

Priorytet z polityki, która jest stała i jawna (bez wag do ustawiania):

| Priorytet | Wystarczy jedno | Powody na ekranie |
|---|---|---|
| natychmiastowy | CVSS ≥ 9.0, waga `critical` u źródła, CVE w zaimportowanym KEV | `cvss_critical`, `severity_critical`, `kev` |
| wysoki | CVSS ≥ 7.0, waga `high`, percentyl EPSS ≥ 0,95 | `cvss_high`, `severity_high`, `epss_high` |
| zwykły | reszta | `no_score`, gdy źródło nie podaje ani wagi, ani CVSS |

EPSS i KEV porządkują pilność, nie rozstrzygają, czy wydanie jest podatne. KEV i EPSS pochodzą z importu pliku (PSCP-083), więc nowy plik może podnieść priorytet.

## 2. Kiedy alert mówi coś ludziom

Zadanie `alerts.evaluate` liczy alerty od nowa z bieżących dopasowań. Kolejkuje je koniec korelacji (każdy pełny przebieg i każdy ze zmianą), decyzja o kandydacie i import KEV/EPSS. Działa pod blokadą organizacji, więc dwa naraz nie dublują.

Powiadamia tylko zmiana na gorsze, i każda taka zmiana to nowa rewizja alertu:

| Zmiana | Kiedy |
|---|---|
| `raised` | nowa para advisory i produkt |
| `reopened` | zamknięty alert ma znowu otwarte dopasowanie |
| `priority_raised` | wyższy priorytet niż dotąd |
| `kev_added` | CVE trafiło do KEV |
| `scope_widened` | więcej wydań niż dotąd |

Niższy priorytet albo mniej wydań zmienia alert po cichu (zdarzenie `updated`). Gdy nie zostaje żadne otwarte dopasowanie, alert zamyka się sam z powodem `no_open_match`. Ponowne przeliczenie bez zmiany nie wysyła nic, więc replay, restart i kilka workerów nie dublują wiadomości.

## 3. Routing

Reguły ustawia Administrator (do 50 na organizację), Security Manager je czyta. Reguła ma:

- produkty (brak wyboru = wszystkie, także dodane później) i najmniej pilny priorytet, który obejmuje;
- role, wskazanych członków i zespoły, także „zespół odpowiedzialny za alert” (docs/101);
- kanały: `in_app`, `webhook`, `email`, `sms`; w nowej regule e-mail jest zaznaczony tylko wtedy, gdy operator ustawił serwer pocztowy, a kanał nieustawiony ma to napisane obok (PSCP-123);
- fallback dla osoby, której e-mail albo SMS nie może wyjść: `in_app` albo `email`;
- do 5 stopni eskalacji: po N minutach bez potwierdzenia do innych ról, osób lub zespołów (docs/101 §3);
- ciche godziny (`HH:mm`–`HH:mm`, strefa IANA, także przez północ).

Każda pasująca reguła dodaje swoje osoby i kanały. Unikalny klucz dostarczenia (alert, rewizja, etap, kanał, osoba albo webhook) sprawia, że dwie reguły z tą samą osobą dają jedną wiadomość na kanał. Osoba może w „Moich kanałach alertów” wyłączyć e-mail, SMS albo webhook w danej organizacji. Kanał w aplikacji jest zawsze włączony. Reguła nigdy nie dociera do osoby kanałem, który ta wyłączyła.

**Ciche godziny** wstrzymują tylko e-mail i SMS alertów wysokich i zwykłych, do końca okna (`deferred`, z czasem). Alert natychmiastowy nigdy nie czeka. W aplikacji i przez webhook wszystko idzie od razu: to kanały zespołu, nie telefon jednej osoby.

**Eskalacja** to zadanie `alerts.escalate` dla każdego stopnia reguły, zaplanowane na jego czas. Gdy przyjdzie, a alert ma nadal stan `new` i tę samą rewizję, powiadamia osoby tego stopnia tymi samymi kanałami (etap `escalation`, `escalation_2` i dalej) i zapisuje zdarzenie `escalated`. Potwierdzenie albo nowsza rewizja (która ma własną eskalację) ją zatrzymuje. Drugi przebieg tego samego zadania nie eskaluje drugi raz.

**Potwierdzenie** (Administrator, Security Manager, Operator) to osobny krok od dostarczenia. Przyjęcie wiadomości przez serwer SMTP, bramkę SMS albo webhook nie znaczy, że ktoś ją przeczytał. Potwierdzenie zatrzymuje eskalację i anuluje e-maile i SMS-y, które czekały na koniec cichych godzin. „Potwierdź i przejmij” ustawia właściciela. Zamknąć alert może Administrator albo Security Manager, zawsze z notatką. Zamknięcie nie ukrywa żywego dopasowania: kolejne przeliczenie otwiera alert ponownie i znowu mówi ludziom.

## 4. Kanały

| Kanał | Jak | Gdy nie może |
|---|---|---|
| W aplikacji | Kolejka „Alerty bezpieczeństwa” z priorytetem, powodami, zakresem, stanem i właścicielem | — |
| Webhook | Temat `vulnerabilities`, zdarzenie `vulnerability.alert` przez mechanizm PSCP-086 (docs/55): podpis HMAC, Teams, Slack albo ogólny JSON, ponowienia, host z listy operatora | stan dostarczenia webhooka (`failed`, `skipped`) widać przy alercie |
| E-mail | Serwer SMTP organizacji (`Alerts:Smtp`), STARTTLS domyślnie, opcjonalne logowanie | brak serwera albo potwierdzonego adresu: `unavailable` i fallback |
| SMS | Bramka https organizacji (`Alerts:Sms:Url`), `POST {"to","text"}` z nagłówkiem `Authorization`, bez przekierowań | jak wyżej |

Aftory nie ma własnego dostawcy poczty ani SMS, niczego nie kupuje i nie zakłada kont. Kanał, którego operator nie ustawił, jest na ekranie oznaczony jako nieustawiony, a dostarczenie dostaje stan `unavailable` z przyczyną i przechodzi na fallback reguły. Niczego nie udaje.

E-mail i SMS wysyła zadanie `alert.deliver`: do `Alerts:MaxAttempts` prób (domyślnie 6) z backoffem kolejki. 4xx serwera SMTP, 5xx/429/timeout bramki oznaczają ponowienie, a trwała odmowa (np. 550, 4xx bramki) albo ostatnia próba kończy się stanem `failed` i fallbackiem. Wiadomość, która przestała być potrzebna (alert zamknięty, nowsza rewizja albo potwierdzony przed końcem cichych godzin), dostaje stan `cancelled`.

**Adresy.** Każda osoba sama dodaje e-mail i numer (forma międzynarodowa; spacje i myślniki są usuwane) i potwierdza je 6-cyfrowym kodem. Kod jest ważny 15 min, ma 5 prób i najwyżej jeden na minutę, żeby nikt nie zrobił z Aftory sposobu na zasypanie cudzego telefonu. Adres jest zapisany zaszyfrowany (Data Protection, cel `Aftory.Alerts.Contact.v1`), na ekranie widać tylko podpowiedź (`a…@firma.pl`, `…200`). Adresy należą do osoby, nie do organizacji: działają we wszystkich jej organizacjach, a przegląd izolacji tras pomija je świadomie. Przycisk „Wyślij test” sprawdza bramkę od końca do końca.

## 5. Co wychodzi na zewnątrz

Jak w docs/55 §2: priorytet, rodzaj zmiany, liczba wydań, informacja o eskalacji i link `/security-alerts/{id}` do Aftory. Bez nazw klientów, produktów, wydań, składników, wersji, identyfikatorów podatności, nazwy organizacji i treści advisory. Szczegóły widzi osoba po zalogowaniu, zgodnie ze swoją rolą. Test integracyjny sprawdza to na wszystkich e-mailach, SMS-ach i webhookach z przebiegu.

Do logów nie trafiają adresy, kody ani nagłówek bramki SMS. W historii dostarczeń jest nazwa osoby, nigdy adres. Z odpowiedzi bramki zapisywany jest tylko kod HTTP.

## 6. API i ekrany

| Trasa | Kto |
|---|---|
| `GET /security-alerts`, `GET /security-alerts/{id}` (kolejność i `customers`: [docs/113](113_KNOWN_VULNERABILITIES.md) §3) | każda rola |
| `POST /security-alerts/{id}/acknowledge` (`takeOwnership`) | Administrator, Security Manager, Operator |
| `/alert-flows` (przepływy „gdy… to…”; [docs/103](103_FLOWS.md) §4) | Administrator; odczyt także Security Manager |
| `POST /security-alerts/{id}/hand-over` (`teamId`, `note`; docs/101 §4) | Administrator, Security Manager, Operator |
| `POST /security-alerts/{id}/resolve` (`note`) | Administrator, Security Manager |
| `GET /alerting`, `GET/PUT /alerting/preferences` | każda rola (preferencje tylko własne) |
| `GET /alert-rules` | Administrator, Security Manager |
| `POST /alert-rules`, `PUT/DELETE /alert-rules/{id}` (z `revision`, 409 przy zmianie w międzyczasie) | Administrator |
| `/me/alert-contacts…` (lista, ustaw, potwierdź, test, usuń) | zalogowana osoba, bez organizacji |

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.44). Macierz ról i wyzwalaczy: docs/47 §7.

Ekrany: **Alerty bezpieczeństwa** (grupa Bezpieczeństwo: liczba otwartych na priorytet, lista, szczegół z faktami, zakresem, powiadomieniami i historią), **Alerty i powiadomienia** (Ustawienia: stan kanałów z liczbami z 7 dni, reguły, formularz) i **Moje kanały alertów** (adresy z kodem, kanały w organizacji). Wszystko EN/PL.

**Od alertu do oceny (PSCP-140):** szczegół alertu zaczyna się od decyzji, kto się nim zajmuje, a zaraz pod nią jest „Ocena wydań”: każde dopasowane wydanie z tym, co o nim zdecydowano (`scope[].assessment`, `scope[].outcome`), i przyciskiem „Oceń”. Otwiera on wydanie z gotowym formularzem tej podatności (`/releases/{id}?assess=…&alert=…`) i drogą powrotną do alertu. Gdy wszystkie wydania są ocenione, a któreś jest podatne, ekran prowadzi do instalacji. Alert niczego sam nie ocenia i nie zamyka się od oceny.

Gdy wydania z zakresu alertu mają ocenę pod innym numerem tej samej podatności, szczegół alertu wskazuje ten numer (`linked`, docs/30, PSCP-120). Priorytet i liczniki alertu się przez to nie zmieniają. Gdy osoba potwierdzi, że numery to jedna podatność, ocena pod dowolnym z nich liczy się w alercie. Alerty nadal powstają osobno dla każdego biuletynu i produktu (PSCP-121).

Historia jest append-only: `security_alert_events` odrzuca UPDATE, DELETE i TRUNCATE, `security_alerts` odrzuca DELETE i TRUNCATE (wyzwalacze `reject_registry_change`). Wszystkie tabele organizacji mają RLS. Audyt: `alert_rule.created/changed/removed`, `security_alert.acknowledged/owner_set/resolved`, `alert_contact.code_sent/confirmed/removed/tested`.

## 7. Konfiguracja (Compose)

W `deploy/.env.example`, dla kontenerów `api` (kody potwierdzające) i `worker` (alerty):

| Zmienna | Znaczenie |
|---|---|
| `AFTORY_ALERT_SMTP_HOST`, `_PORT` (587), `_STARTTLS` (true), `_USER`, `_PASSWORD`, `_FROM` | Serwer pocztowy instalacji. Skrzynka ustawiona w **Ustawienia → Poczta** ma pierwszeństwo ([docs/106](106_MAIL.md)). Bez obu e-mail jest wyłączony. |
| `AFTORY_ALERT_SMS_URL`, `AFTORY_ALERT_SMS_AUTHORIZATION` | Bramka SMS (tylko https). Pusty URL: SMS wyłączony. |
| `AFTORY_ALERT_LANGUAGE` | Język e-maili i SMS-ów: `en` albo `pl`. |
| `AFTORY_PUBLIC_URL` | Adres w linku wiadomości (wspólny z webhookami). Bez niego wiadomość prosi o zalogowanie bez linku. |

Webhooki alertów wymagają hostów w `AFTORY_WEBHOOK_HOSTS` jak dotąd.

## 8. Testy

- `AlertTests` (integracyjne, Testcontainers PostgreSQL, rekord OSV z lokalnej kopii, SBOM, korelacja i zadania jak w workerze, nagrywający serwer SMTP na 127.0.0.1, atrapa bramki SMS i odbiorca webhooków):
  - **T-VI-04, noc:** krytyczne advisory w cichych godzinach. Security Manager dostaje alert w aplikacji, jeden e-mail (dwie reguły) i SMS bez wstrzymania. Administrator bez adresu ma `unavailable` z przyczyną. SMS osoby bez numeru przechodzi na e-mail. Osoba z reguły innego produktu nie dostaje nic. Druga organizacja z tym samym pakietem dostaje tylko własny alert. Teams-webhook wysłany. Żadna wiadomość nie zawiera pakietu, identyfikatora advisory i CVE, nazwy produktu, wydania, organizacji ani streszczenia. Pełna ponowna korelacja nie wysyła nic drugi raz.
  - **T-VI-04, ponowienia i eskalacja:** dwie odmowy 503 bramki, potem wysłane (4 próby na dwa SMS-y). Trwała odmowa 550 kończy się `failed` bez drugiej wiadomości w aplikacji. Alert wysoki w cichych godzinach czeka (`deferred`). Po potwierdzeniu i przejęciu nie eskaluje i jest anulowany. Krytyczny bez potwierdzenia eskaluje do administratorów raz (ponowne uruchomienie zadania nic nie dodaje). Viewer nie potwierdza, Operator nie zamyka, pusta notatka to 400. Zamknięty alert z żywym dopasowaniem wraca jako rewizja 2 i znowu powiadamia.
  - **T-VI-07:** historia od `raised` do `acknowledged` z osobą, wpisy audytu, druga organizacja dostaje 404 na odczyt, potwierdzenie, zamknięcie, zmianę i usunięcie reguły oraz 400 przy regule z cudzą osobą albo cudzym produktem; 409 przy nieaktualnej rewizji; Security Manager nie tworzy reguł. Adres nie występuje w bazie jawnym tekstem ani w logach, nagłówek bramki też nie. Pięć złych kodów blokuje potwierdzenie, drugi kod w ciągu minuty to 409. SQL nie zmienia historii ani nie usuwa alertów.
- `AlertRulesTests` (jednostkowe): progi priorytetu i powody, zmiany, które powiadamiają, zakres reguły, ciche godziny przez północ, w strefie Europe/Warsaw i przy czasie letnim, nazwy kanałów, treść e-maila i SMS (EN/PL, bez identyfikatorów, SMS do 2 segmentów), podpowiedź adresu, dostępność kanałów (bramka http odrzucona).
- Przeglądy: `RouteSecurityTests` (nowe trasy w macierzy docs/47, `/me/alert-contacts` jako sesja bez organizacji), `CrossTenantSweepTests` (alert i reguła drugiej organizacji), `AppendOnlyInventoryTests`.
- Web: `SecurityAlerts.test.tsx`, `AlertRules.test.tsx`, `MyAlerts.test.tsx`, nawigacja w `AppShell.test.tsx`.

## 9. Ograniczenia i to, co zostaje

- Osoba ograniczona do innych produktów nie dostaje wiadomości o alercie, a historia pokazuje stan `outside_products` (PSCP-149, [docs/104](104_PRODUCT_PERMISSIONS.md) §1).
- Prawdziwe serwery SMTP, bramki SMS, Teams i Slack nie były użyte. Testy idą przez atrapy, więc to implementacja adapterów, a nie zwalidowane wsparcie konkretnej bramki. Potwierdzić na środowisku organizacji: „Wyślij test” w Moich kanałach i wiadomość testowa webhooka.
- Polityka priorytetu nie uwzględnia jeszcze dostępności poprawki ani krytyczności produktu lub instalacji (docs/64 §3 wymienia je jako możliwe kryteria).
- Przypomnień bez końca nie ma: eskalacja kończy się na ostatnim stopniu reguły, a o każdym terminie (docs/102) mowa jest najwyżej dwa razy.
- Kod potwierdzający idzie z procesu API, więc API musi mieć dostęp do serwera pocztowego i bramki, nie tylko worker.
- Stan workera monitoruje operator (docs/48): Aftory nie ogłosi przez ten sam proces, że jego worker stoi.
