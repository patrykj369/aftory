<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 98. Słownik i zasady tekstów w aplikacji (PSCP-129)

[← Demo w przeglądarce](96_BROWSER_DEMO.md) · [Design system UI](63_DESIGN_SYSTEM_UI.md) · [Przepływy UX](04_WORKFLOWS_UX.md) · [Model domenowy](05_DOMAIN_MODEL.md)

Decyzja właściciela z 2026-12-24: teksty aplikacji są niejasne, za długie i nie używają słów z branży. Ten dokument ustala jedną nazwę na jedno pojęcie, po polsku i angielsku. Obowiązuje w aplikacji (`src/Web/src/i18n`), w raportach HTML i PDF (`ReportWords.cs`) i na stronie publicznej.

Zmieniają się tylko słowa na ekranie. Kody w API, JSON i CSV, nazwy w modelu domenowym i reguły liczenia stanów zostają bez zmian. Dokumenty techniczne mogą dalej używać pojęć domenowych, takich jak węzeł, topologia i luka dowodowa.

## 1. Słownik

| Kod lub pojęcie domenowe | Po polsku | Po angielsku | Dawniej |
|---|---|---|---|
| Evidence Gap Planner | Planer luk | Gap planner | Plan weryfikacji (2026-12-24, cofnięte przez właściciela 2026-12-25) |
| Drill | Próba alarmowa | Drill | symulacja, test |
| `team` | Zespół | Team | grupa alertowa, dział |
| `rotation`, `shift` | Dyżur | On call | grafik, rotacja |
| `member_products` | Tylko wybrane produkty | Only chosen products | zakres, scope |
| `substitute` | Zastępstwo | Stand-in | |
| `escalation` (element listy) | Stopień eskalacji | Step | poziom |
| `response target`, `deadline` | Termin | Deadline | SLA |
| `flow` | Przepływ | Flow | automatyzacja, workflow |
| `hand-over` | Przekazanie | Hand over | delegowanie |
| wynik planera, `plan` | Plan weryfikacji | Verification plan | |
| gap | Luka (w planerze luk), brakujące dane (wszędzie indziej) | Gap, missing data | |
| node | Serwer | Server | Węzeł, Node |
| topology | Lista serwerów | Server list | Topologia, zakres węzłów |
| runtime observation | Pomiar | Measurement | Obserwacja runtime |
| `declared version` | Wersja podana ręcznie | Version entered by hand | (nowe) |
| `aftory-connect`, pierwsze podłączenie projektu | Podłącz ten produkt | Connect this product | (nowe) |
| `setup code` | Kod podłączenia | Setup code | (nowe) |
| `library use` | Czy biblioteka działa | Does the library run | (nowe) |
| `loaded` | Załadowana | Loaded | w użyciu, aktywna |
| `not_seen` | Niezaładowana w pomiarach | Not loaded in measurements | nieużywana |
| `assistant access`, program przez MCP | Asystent AI | AI assistant | (nowe; pomoc AI w samym Aftory to „AI”) |
| token o zakresie `assistant` | Klucz (asystenta) | Key | (nowe) |
| `customer_scan` | Skan klienta, lista od klienta | Customer’s scan, list | raport klienta |
| `customer_scan_reply` | Odpowiedź | Reply | |
| `checking` (odpowiedź na skan) | Sprawdzamy | Being checked | |
| `not_included` | Nie ma jej w produkcie | Not part of the product | |
| `verified_observation` | Potwierdzona wersja | Confirmed version | Zweryfikowany runtime |
| grupa stanów nierozstrzygniętych | Do sprawdzenia | Needs verification | Brakuje informacji |
| `not_affected` | Niepodatna | Not affected | Nie dotyczy |
| `partial` | Lista serwerów niepotwierdzona | Server list not confirmed | Częściowo |
| `unknown` | Nieznana | Unknown | Nieznany |
| `stale` | Dane nieaktualne | Out of date | Przeterminowane |
| `pending` | Czeka na pomiar | Awaiting measurement | Oczekuje |
| `conflict` | Sprzeczne dane | Conflicting data | Konflikt |
| fleet, lista wszystkich instalacji | Instalacje | Installations | Flota, Fleet |
| `fleet_report` | Raport o instalacjach | Installation report | Raport floty, Fleet report |
| adopcja wydań | Wersje w użyciu | Versions in use | Adopcja, Adoption |
| `divergent` | Różne wersje na serwerach | Version mismatch | Nieoczekiwana różnica |
| `rollout` | Wdrażanie w toku | Rollout in progress | Rollout w toku |
| źródło bez kontaktu | Brak danych | No data | Milczy, Silent |
| finding | Wynik skanera | Finding | Ustalenie, znalezisko |
| advisory | Biuletyn | Advisory | Advisory, ostrzeżenie |
| KEV, EPSS | KEV i EPSS | KEV and EPSS | Dane o exploitach |
| dopasowanie biuletynu do składnika | Dopasowanie | Match | Monitoring podatności (nazwa ekranu) |
| organizacja, integracje, reguły | Ustawienia | Settings | Organizacja, Źródła dowodów |
| sprawy CRA | Raportowanie CRA | CRA reporting | Zegar zgłoszeń CRA |
| `final_report` | Sprawozdanie końcowe | Final report | Raport końcowy |
| przyjęcie alertu | Przypisz do mnie | Assign to me | Potwierdź i przejmij |
| potwierdzona tożsamość podatności | Ta sama podatność, liczone razem | Same vulnerability, counted together | (nowe) |
| `security-manager` | Menedżer bezpieczeństwa | Security manager | Security Manager, kierownik bezpieczeństwa |
| `viewer` | Tylko odczyt | Viewer | Odczyt |
| revision | Wersja (polityki, listy, komunikatu) | Revision | Rewizja |
| `processOwnerRef` | Opiekun instalacji | Run by | Właściciel procesu, Process owner |
| stan znanych podatności, `standing` | Znane podatności | Known vulnerabilities | (nowe) |
| `to_assess` | Do oceny | To assess | (nowe) |
| `none` (stan znanych podatności) | Brak znanych | No known | (nowe; nigdy „bezpieczna”) |
| klient z najgorszą instalacją `affected`, `undecided` | Podatni klienci, klienci do sprawdzenia | Affected customers, customers to verify | (nowe) |
| alert rules i webhooki | Alerty i powiadomienia | Alerts and notifications | Reguły alertów; Powiadomienia |

### 1a. Błędy produktu, aktualizacje i strategia (docs/114–116)

| Kod lub pojęcie domenowe | Po polsku | Po angielsku | Nie używać |
|---|---|---|---|
| `known_issue` | Znany problem | Known issue | incydent, ticket, usterka |
| `workaround` | Obejście | Workaround | rozwiązanie tymczasowe |
| `in_scope` | Objęta problemem | Has the fault | dotknięta, doświadczyła |
| `possibly_in_scope` | Może być objęta | May have it | |
| `out_of_scope` | Poza zakresem | Out of scope | bezpieczna |
| `insufficient_data` | Za mało danych | Not enough data | |
| `statement` | Głos klientów, co powiedział klient | What customers say | dowód |
| `environment_fact` | Środowisko (sekcja), dane o środowisku | Environment | telemetria |
| `declared` (klasa danych) | Podane ręcznie | Entered by hand | potwierdzone |
| `transition` | Przejście | Transition | |
| `upgrade_path` | Droga do wydania | Way to a release | gwarantowana ścieżka |
| `direct` | Można od razu | Can go right away | zgodna, bezpieczna |
| `via_intermediate` | Przez wydanie pośrednie | Through another release | |
| `environment_first` | Najpierw środowisko | Environment first | |
| `no_confirmed_path` | Brak potwierdzonej drogi | No confirmed way | niemożliwa |
| `upgrade_plan` | Plan aktualizacji | Upgrade plan | |
| `patch_strategy` | Strategia poprawki | Patch strategy | plan (to słowo ma Planer luk) |
| `branch` | Kanał | Channel | gałąź |

Stan `partial` powstaje tylko wtedy, gdy lista serwerów jest niepotwierdzona, wygasła albo niepełna ([docs/29](29_INSTALLATION_EXPOSURE.md)), dlatego jego nazwa mówi o liście. Serwer jest nazwą ogólną; typ (maszyna wirtualna, kontener, stacja robocza) jest podany obok.

Kampania bez żadnej instalacji w zakresie jest „Zamknięta, nic w zakresie” („Closed, nothing in scope”), nigdy „zweryfikowana”.

Zostają: kampania, wyjątek, wydanie, SBOM, VEX, CVE oraz dowód, gdy mowa o samym dowodzie. „Nie dotyczy” zostaje w dokumentacji technicznej wydania, bo tam znaczy „punkt nie ma zastosowania”.

## 2. Zasady tekstów

1. Pod tytułem najwyżej jedno krótkie zdanie. Gdy tytuł wystarcza, bez zdania.
2. Zastrzeżenie raz, w miejscu decyzji, a nie na każdym ekranie.
3. Tekst mówi, co jest i co zrobić. Bez opisu działania silnika.
4. Skrócenie nie może usunąć informacji, że czegoś nie wiadomo. Brak danych nigdy nie brzmi jak dobry wynik.
5. Ta sama rzecz ma tę samą nazwę w menu, na ekranie, w raporcie i na stronie publicznej.
6. Nowe pojęcie najpierw trafia do tabeli w §1.
