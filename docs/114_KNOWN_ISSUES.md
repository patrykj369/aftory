<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 114. Znane problemy: kogo dotyczy błąd produktu (Known Issue Intelligence)

[← Stan znanych podatności](113_KNOWN_VULNERABILITIES.md) · [Ścieżki aktualizacji →](115_UPGRADE_INTELLIGENCE.md) · [Strategia poprawek](116_PATCH_STRATEGY.md) · [Kampanie](31_CAMPAIGNS.md) · [Komunikaty do klientów](70_CUSTOMER_NOTICES.md) · [Decyzje, ADR-047](09_DECISIONS_RISKS.md)

**Status: zbudowane** w PSCP-176–181 i PSCP-183, czeka na odbiór PR przez właściciela. Kierunek: decyzja właściciela z 2026-12-30 ([docs/16](16_DECISION_RECORD.md) §6g). Wymagania FR-105–112, testy T-KI-01–08. Miejsca, w których wykonanie różni się od pierwszej wersji opisu, wymienia §14.

## 1. Po co

Producent znajduje błąd w wydaniu 4.2: po aktualizacji import faktur gubi pozycje. Musi wiedzieć, u których klientów działa to wydanie, kogo uprzedzić, komu dostarczyć poprawkę i kto już ją ma. To te same pytania, na które Aftory odpowiada dla podatności, więc odpowiedzi mają pochodzić z tego samego silnika.

**Aftory odpowiada za wpływ błędu na bazę klientów i za dostarczenie poprawki.** Nie jest helpdeskiem, systemem ITSM ani backlogiem programistów. Praca nad kodem zostaje w Jirze, Azure DevOps albo innym systemie, a Aftory trzyma do niej odnośnik.

## 2. Czego wynik nie znaczy

1. „Objęta problemem” znaczy: działa wydanie, w którym ten błąd jest, i spełnione są znane warunki. Nie znaczy, że klient błędu doświadczył.
2. „Działa wydanie z poprawką” znaczy tylko to. Nie znaczy, że problem u klienta ustąpił.
3. Brak danych nie znaczy, że problem klienta nie dotyczy.
4. Zamknięte zgłoszenie w Jirze, pobranie instalatora i potwierdzenie od klienta nie zmieniają stanu instalacji.

Te zdania obowiązują na ekranach, w raportach, w komunikatach i w widoku klienta.

## 3. Co wykorzystujemy

| Potrzeba | Istniejący mechanizm | Co trzeba zmienić |
|---|---|---|
| Kogo dotyczy | `Exposure` i `InstallationAggregator` ([docs/29](29_INSTALLATION_EXPOSURE.md), [docs/30](30_IMPACT_VIEW.md)). Próba alarmowa ([docs/100](100_DRILL.md)) już podaje im własny zestaw ocen przez `EvaluateSupposedAsync` | Podać oceny znanego problemu. Reguły bez zmian |
| Które wydania mają błąd | Wzór ocen wydania z podatności ([docs/24](24_ASSESSMENTS.md)): szkic, zatwierdzenie, rewizje | Osobna tabela, ten sam cykl |
| Naprawa i zamknięcie | Kampania ([docs/31](31_CAMPAIGNS.md)), zadania, wyjątki, `CampaignClosure` ([docs/35](35_CAMPAIGN_CLOSURE.md)) | Kampania musi przyjąć znany problem zamiast podatności (PSCP-178) |
| Brakujące pomiary | Planer luk ([docs/99](99_GAP_PLANNER.md)) | Bez zmian: kampania o znanym problemie wchodzi do niego sama |
| Komunikat do klienta | Komunikaty z akceptacją i osobną wysyłką ([docs/70](70_CUSTOMER_NOTICES.md)) | Drugi rodzaj tematu i własny szablon bez słów o bezpieczeństwie |
| Zgłoszenie u programistów | Jira przy zadaniu kampanii ([docs/61](61_JIRA_GITHUB_ACTIONS.md)) | Dodatkowo zwykły odnośnik przy problemie (§7) |
| Raport i historia | Migawki kampanii ([docs/36](36_CAMPAIGN_REPORTS.md)), audyt | Pole z tematem w raporcie |
| Widok klienta | Zaszyfrowana migawka ([docs/84](84_CUSTOMER_VIEW.md)) | Nowa część migawki |

Kampania, komunikat i raport miały wcześniej obowiązkowe `VulnerabilityId`. Od PSCP-178 mają dokładnie jeden temat: podatność albo znany problem. Pilnuje tego warunek w bazie. Pakiet dowodów, CSAF, sprawy CRA, VEX, stan znanych podatności i alerty zostają tylko dla podatności.

## 4. Model

**Znany problem nie jest wierszem w tabeli podatności** (ADR-047). Gdyby nim był, trafiłby do VEX, CSAF, spraw CRA, stanu „Znane podatności” i odpowiedzi na skany klientów.

```text
KnownIssue ─┬─ KnownIssueRevision      treść, tylko do dopisywania
            ├─ KnownIssueAssessment    ocena jednego wydania
            ├─ KnownIssueReference     odnośnik do obcego systemu
            ├─ KnownIssueStatement     co powiedział klient
            └─ warunki techniczne      część treści rewizji (PSCP-183)
```

### 4.1 Problem

| Pole | Zasada |
|---|---|
| `productId` | Jeden produkt. Ten sam błąd w dwóch produktach to dwa powiązane problemy (`relatedIssueIds`). Dzięki temu uprawnienia do produktów ([docs/104](104_PRODUCT_PERMISSIONS.md)) działają bez wyjątków |
| `externalId` | Numer producenta, niepowtarzalny w produkcie, np. `KI-2041` |
| `category` | `regression`, `performance`, `integration`, `functional`, `migration`, `data_integrity` |
| `severity` | `critical`, `high`, `medium`, `low`. Wybiera człowiek. Bez CVSS |
| `title`, `symptoms`, `businessImpact` | Zwykły tekst. Pole wpływu biznesowego jest wewnętrzne i nie trafia do klienta |
| `workaround` | Stan `none`, `available` albo `unknown` i opis. „Brak obejścia” to decyzja osoby, puste pole to „nie wiadomo” |
| `componentPurls` | Opcjonalne biblioteki z SBOM. Służą tylko do podpowiedzi wydań (§4.2) |
| `status` | `draft`, `approved`, `withdrawn` |

Treść żyje w rewizjach. Liczy się rewizja zatwierdzona, więc zmiana wpisana przez Operatora nie zmienia zakresu, komunikatów ani kampanii, dopóki nikt jej nie zatwierdzi. Ekran mówi wtedy, że zmiany czekają. Wycofanie wymaga powodu i nie jest możliwe, gdy trwa kampania o tym problemie. Ponowne zatwierdzenie przywraca problem.

Statusów programistycznych, takich jak „w toku” albo „w testach”, nie ma. To, czy istnieje poprawka i ile instalacji ją ma, Aftory liczy z ocen i dowodów.

### 4.2 Ocena wydania

Dla pary (problem, wydanie) ocena ma wartość `affected`, `fixed`, `not_affected` albo `unknown`, uzasadnienie, autora i rewizje. Cykl jest ten sam co przy podatnościach: szkic, zatwierdzenie, ponowny przegląd, zastąpienie. Zatwierdza Administrator albo Menedżer bezpieczeństwa, także własny szkic (decyzja z 2026-12-02).

- **Build.** Wydanie jest niezmienne i ma własny manifest, więc dwa buildy z tą samą etykietą to dwa wydania i dwie oceny. Osobne pole „build” nie jest potrzebne.
- **Zakres wydań.** Osoba zaznacza wydania na liście, do 200 naraz, i zapisuje jedną decyzję dla wszystkich. Aftory nie wylicza zakresu z tekstu wersji.
- **Składnik.** Gdy problem ma `componentPurls`, Aftory pokazuje wydania, których SBOM zawiera tę bibliotekę. To podpowiedź do szkicu, nie ocena.
- **Nowe wydanie.** Bez oceny jest `unknown`. Nie dziedziczy niczego po poprzednim.

### 4.3 Warunki

Wiele błędów występuje tylko przy konkretnej bazie danych albo wersji systemu. Warunek mówi na przykład: `postgresql` poniżej 15.4. Warunki łączy „i”. Najwięcej pięć na problem.

Wartość do porównania pochodzi z danych o środowisku instalacji ([docs/115](115_UPGRADE_INTELLIGENCE.md) §4), a nie z nowego pomiaru. Dlatego PSCP-183 przychodzi po PSCP-182. Wcześniej problem może mieć warunek opisany tylko tekstem, którego Aftory nie rozstrzyga.

Warunki na ustawienia aplikacji, włączone funkcje i zachowanie użytkowników są poza zakresem. To byłoby Contextual Exposure Intelligence.

## 5. Wynik dla instalacji

Najpierw istniejący silnik daje stan z dowodów. Potem warunki mogą go tylko osłabić.

| Stan z silnika | Warunki | Wynik | Na ekranie |
|---|---|---|---|
| `affected` | brak | `in_scope` | Objęta problemem |
| `affected` | wszystkie spełnione według danych potwierdzonych | `in_scope` | Objęta problemem |
| `affected` | co najmniej jeden niespełniony według danych potwierdzonych | `out_of_scope` | Poza zakresem |
| `affected` | pozostałe przypadki: tekst, dane podane ręcznie, nieaktualne, brak danych | `possibly_in_scope` | Może być objęta |
| `fixed`, `not_affected`, instalacja wycofana z zakresu | bez znaczenia | `out_of_scope` | Poza zakresem |
| `partial`, `conflict`, `unknown`, `stale`, `pending` | bez znaczenia | `insufficient_data` | Za mało danych |

Zasady:

- Każdy wynik niesie przyczynę, wydanie, dowód, jego czas i użyte rewizje oceny oraz warunków.
- Wersja podana ręcznie nie zmienia wyniku. Przy „Za mało danych” ekran może ją pokazać jako wskazówkę, z podpisem „podana ręcznie”.
- Dane podane ręcznie nigdy nie wyłączają instalacji. Mówią „może być objęta” i dodają, co podano.
- Poza zakresem przyczyny są rozdzielone: działa wydanie z poprawką, wydanie bez błędu, warunek niespełniony.
- Klient dostaje wynik najgorszej ze swoich instalacji, w kolejności: objęta, może być objęta, za mało danych, poza zakresem.
- Suma czterech grup zawsze równa się liczbie instalacji produktu.

Gdy wydanie ma serwery w różnym stanie, obowiązują obecne reguły agregacji z docs/29.

## 6. Kampania, zamknięcie i powrót błędu

Kampania ma dokładnie jeden temat: podatność albo znany problem. Zakres, zadania, wyjątki i planer działają bez zmian.

- Do zakresu trafiają wszystkie instalacje produktu w użyciu, tak samo jak w kampanii o podatności. Wyjątkiem są te, w których potwierdzone dane mówią, że warunek problemu nie jest spełniony: są od razu wyłączone z podanym powodem i wracają same, gdy dane przestaną to mówić. Osoba może wyłączyć instalację z powodem, jak dziś.
- Wydanie docelowe wymaga zatwierdzonej oceny `fixed` albo `not_affected` tego problemu.
- Zamknięcie potwierdzone wymaga, żeby każda instalacja z zakresu miała aktualny dowód wydania bez błędu. Warunek uznany za niespełniony nie wystarcza: środowisko klienta może się zmienić, a błędne wydanie nadal działa. Taką instalację zamyka się wyjątkiem albo wyłączeniem z zakresu.
- Ekran mówi wprost, kiedy wolno zamknąć: „gdy na każdej instalacji działa wydanie z poprawką lub bez tego błędu albo instalacja ma wyjątek”.
- Powrót do wadliwego wydania, wygaśnięcie dowodu, nowy serwer i zmiana oceny otwierają kampanię ponownie. Robi to istniejący `CampaignClosure`.
- Jedna trwająca kampania na produkt i problem.

## 7. Zgłoszenia zewnętrzne i głos klienta

**Odnośnik** ma system (`jira`, `azure_devops`, `other`), klucz i adres `https`. Aftory go nie otwiera i nie pobiera z niego statusu, więc nie potrzebuje poświadczeń ani listy hostów. Dla zadań kampanii zostaje istniejące połączenie z Jirą. Adapter Azure DevOps nie powstaje, dopóki klienci o niego nie poproszą.

**Oświadczenie** zapisuje, co powiedział klient o jednej instalacji: `occurrence_reported` (zgłosił błąd), `resolution_confirmed` (problem ustąpił), `still_occurs` (nadal występuje). Ma datę, źródło, notatkę i autora, i jest tylko do dopisywania.

- Oświadczenie nie zmienia wyniku instalacji, oceny ani kampanii.
- `still_occurs` na wydaniu ocenionym jako `fixed` trafia do „Do zrobienia” jako prośba o ponowny przegląd oceny. Pozostałe dwa rodzaje tego nie robią. Liczy się wydanie działające w chwili zapisu oświadczenia. Decyduje człowiek.
- Raport kampanii liczy je osobno: „Działa wydanie bez błędu: 18 z 20. Klient potwierdził rozwiązanie: 7 z 20”. „Bez błędu” obejmuje wydania z poprawką i te, które błędu nigdy nie miały.

## 8. Komunikaty, alerty i widok klienta

**Komunikat** korzysta z rewizji, akceptacji, odbiorców, dostaw i historii z docs/70. Szablon PL i EN zawiera: numer, objawy, wersje z błędem, obejście, wersję z poprawką, instalacje klienta. Nie używa słów „podatność” ani „bezpieczeństwo”. Domyślni odbiorcy to kontakty o roli `technical`; gdy ich nie ma, ekran to pokazuje i nie wybiera innych za osobę. Komunikat nie trafia do CSAF ani na listę publicznych biuletynów.

**Alerty.** `SecurityAlert` wymaga biuletynu i podatności, więc nie obsłuży znanego problemu bez udawania. Upraszczamy: problem wpisuje człowiek, zatem nikt nie musi budzić się w nocy, żeby się o nim dowiedzieć. Praca, która czeka, pojawia się w „Do zrobienia” w Przeglądzie: nowy problem, zmiana opisu i oceny wydań do zatwierdzenia oraz oceny do ponownego przeglądu. Dochodzi temat webhooka `known_issues` ze zdarzeniami `known_issue.approved` i `known_issue.returned` (kampania otwarta ponownie), bez nazw i treści, jak w [docs/55](55_WEBHOOKS.md). Dyżury i eskalacja zostają dla alertów bezpieczeństwa.

**Widok klienta** pokazuje problem dopiero po wysłanym komunikacie, w brzmieniu zatwierdzonej i wysłanej wersji, z wynikiem dla instalacji tego klienta. Nigdy nie pokazuje wpływu biznesowego, odnośników, notatek ani liczby innych klientów. Migawka ma na to osobną listę `knownIssues`; starszy portal ją pomija. Komunikat o znanym problemie zaczyna zawsze człowiek. Nie układa go AI i nie ma on publicznego odpowiednika.

## 9. Ekrany

Bez nowej pozycji w menu, bo grupa „Reaguj” ma ich już siedem. „Znane problemy” to zakładka obok „Podatności”.

1. **Lista:** numer, tytuł, kategoria, ważność, cztery liczby instalacji, kampania. Filtry po produkcie, kategorii i ważności.
2. **Szczegół:** opis i obejście, wydania z ocenami, wynik dla klientów i instalacji, kampania, komunikat, odnośniki, historia.
3. **Dodawanie krok po kroku** ([docs/63](63_DESIGN_SYSTEM_UI.md) §16): opis z produktem, wydania (z błędem, z poprawką, bez błędu), zatwierdzenie. Każdy krok jest zapisany, a adres pozwala wrócić.
4. Strona wydania i strona instalacji dostają listę znanych problemów.

Obowiązują wspólne zasady: PL i EN, jasny i ciemny motyw, klawiatura, WCAG 2.2 AA, wpis we wbudowanej instrukcji. Krytyczny czerwony zostaje dla podatności i dla `data_integrity` o ważności `critical`.

## 10. API

| Metoda i ścieżka | Kto |
|---|---|
| `GET /known-issues`, `GET /known-issues/{issueId}`, `/releases`, `/history`, `/statements` | Każdy członek z dostępem do produktu |
| `GET /known-issues/{issueId}/impact` i `/impact/export` (CSV) | Każdy członek z dostępem do produktu |
| `GET /installations/{installationId}/known-issues`, `GET /releases/{releaseId}/known-issues` | Każdy członek z dostępem do produktu |
| `POST /known-issues`, `PUT /known-issues/{issueId}` (`If-Match`) | Administrator, Menedżer bezpieczeństwa, Operator |
| `POST /known-issues/{issueId}/approve` (`If-Match`), `/withdraw` (z powodem) | Administrator, Menedżer bezpieczeństwa |
| `PUT /known-issues/{issueId}/assessments` | Szkice: Operator i wyżej. Z `approve: true`, które zatwierdza też sam problem: Administrator, Menedżer bezpieczeństwa |
| `POST /known-issues/{issueId}/assessments/approve`, `/assessments/review` | Administrator, Menedżer bezpieczeństwa |
| `POST /known-issues/{issueId}/statements`, `/references`, `DELETE …/references/{referenceId}` | Administrator, Menedżer bezpieczeństwa, Operator |
| `POST /campaigns` i `POST /customer-notices` z `knownIssueId` zamiast `vulnerabilityId` | Jak dla podatności |

Pytanie o wpływ szkicu albo problemu wycofanego kończy się odpowiedzią 409 `known_issue_not_approved`. Istniejące pola API się nie zmieniły. `vulnerabilityId` kampanii pozostaje wypełnione dla kampanii o podatności, a w kampanii o znanym problemie jest puste i obok stoi `subject`. Klient API, który zakłada, że pole jest zawsze pełne, zobaczy różnicę dopiero po utworzeniu takiej kampanii.

## 11. Bezpieczeństwo i izolacja

- Każda tabela ma `tenant_id`, politykę RLS i wpis w `ProductScopes.cs`. Tabele podrzędne mają klucz obcy do problemu i dziedziczą produkt.
- Nowe ścieżki przechodzą testy `RouteSecurityTests`, `CrossTenantSweepTests` i `ProductPermissionLeakTests`, a macierz w docs/47 §7 jest odświeżana.
- Osoba ograniczona do produktów widzi, że istnieje problem powiązany w produkcie spoza jej zakresu, tylko jako „1 powiązany problem poza Twoimi produktami”.
- Opisy to tekst bez HTML. Odnośniki tylko `https`, otwierane z `rel="noopener noreferrer"`.
- Rewizje, oceny i oświadczenia są tylko do dopisywania, z blokadą w bazie.
- AI nie ocenia wydań, nie wyznacza zakresu i nie układa komunikatu. Kampania o znanym problemie korzysta z tych samych opcjonalnych, domyślnie wyłączonych podsumowań co kampania o podatności ([docs/76](76_AI_REPORTING.md)). Numer problemu nie wychodzi wtedy poza Aftory: model widzi zastępczy identyfikator, a nazwę wstawia Aftory.
- Paczka dowodów i materiały CRA nie obejmują znanych problemów.

## 12. Miary odbioru obszaru

- Zestaw kontrolny z oczekiwanymi wynikami: zero instalacji uznanych za „Poza zakresem” bez potwierdzonego dowodu.
- Wyniki podatności przed PSCP-178 i po nim są identyczne na danych demo i labu.
- Wpływ dla 500 instalacji i 1500 serwerów mieści się w NFR-04 (p95 do 2 s).
- Od wpisania problemu do listy klientów prowadzi jeden ciąg ekranów bez eksportu do arkusza.

## 13. Świadomie poza zakresem

Przyjmowanie zgłoszeń od klientów, kolejki i SLA wsparcia, planowanie sprintów, dwustronna synchronizacja z Jirą i Azure DevOps, automatyczne wykrywanie błędów z logów, telemetria funkcji, publiczna strona ze znanymi problemami, automatyczna wysyłka.

## 14. Różnice wobec pierwszej wersji opisu

| Miejsce | Opis z 2026-12-30 | Wykonanie i powód |
|---|---|---|
| §6, zakres kampanii | Bez instalacji „Poza zakresem” | Wyłączone są tylko te z niespełnionym warunkiem. Instalacja z poprawką zostaje w zakresie, bo inaczej powrót do wadliwego wydania nie otworzyłby kampanii |
| §10, oceny | Jedna ścieżka na wydanie | Jedna ścieżka na wiele wydań. Błąd dotyczy zwykle całego zakresu, a pojedyncze żądania zostawiałyby połowę decyzji |
| §4.2, zakres „od–do” | Podpowiedź z kolejności rejestracji | Zaznaczanie znalezionych i zaznaczanie wydań z biblioteką z §4.1. Kolejność rejestracji nie mówi nic o gałęziach |
| Limit | Brak | Wpływ liczy najwyżej 2000 instalacji produktu i mówi, gdy jest ich więcej |
| §4.3, serwer i cała instalacja | Fakt serwera przed faktem instalacji | Tak samo, z jednym wyjątkiem. Gdy każdy serwer ma własny fakt, a potwierdzony fakt o całej instalacji wskazuje wersję z błędem, warunek zostaje nierozstrzygnięty. Sprzeczne dane nie wyłączają instalacji z zakresu |
| §10, lista na stronie instalacji | Także problemy, które jej nie dotyczą, z przyczyną. Inaczej nie widać różnicy między „sprawdzono” a „nikt nie patrzył”. Ekran pokazuje je zwinięte |
| §3, zmiana opisu | Powiązania z problemami są częścią wersji. Dopóki zmiana czeka, ekran pokazuje osobno te obowiązujące i te do zatwierdzenia |
| §6, powrót do zakresu | Po nowych danych | Także po samym upływie czasu. Okresowy przegląd i próba zamknięcia kampanii najpierw sprawdzają, czy dane, które wyłączyły instalację, są jeszcze ważne |
| §10, zatwierdzenie szkicu razem z wydaniami | `approve: true` | Szkic wymaga jeszcze `issueRevision`, czyli wersji opisu, którą osoba czytała. Inna wersja kończy się odpowiedzią 412 |
| §8, tekst komunikatu | Zatwierdzona wersja | Po zatwierdzeniu nowego opisu problemu starszy tekst nie przejdzie zatwierdzenia ani wysyłki, dopóki ktoś go nie sprawdzi i nie zapisze |

## 15. Cofnięcie migracji

Migracje tego obszaru dodają tabele i kolumny, a istniejących wierszy nie zmieniają. Cofnięcie do wydania sprzed zmiany działa, dopóki organizacja nie ma kampanii ani komunikatów o znanych problemach. Gdy je ma, cofnięcie zatrzymuje się z komunikatem i niczego nie usuwa. Wtedy zostaje przywrócenie kopii zapasowej (docs/48).
