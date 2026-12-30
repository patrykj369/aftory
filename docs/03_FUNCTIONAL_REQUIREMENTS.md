# 03. Wymagania funkcjonalne

[← Zakres](02_MVP_SCOPE.md) · [Procesy →](04_WORKFLOWS_UX.md)

Każde wymaganie ma stabilne ID, priorytet i kryterium akceptacji. Szczegółowe reguły normatywne: [model domenowy](05_DOMAIN_MODEL.md). W razie sprzeczności nie implementować na podstawie domysłu: zapisać decyzję i uzgodnić zmianę. „Operator” oznacza uprawnionego użytkownika producenta.

## FR-01. Organizacja, tożsamość i dostęp

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-001 | MUST | Organizacja producenta z izolowanymi danymi i członkostwem | Żądanie użytkownika A do zasobu organizacji B nie ujawnia ani treści, ani istnienia zasobu. |
| FR-002 | MUST | Zaproszenia do organizacji i logowanie: przez dostawcę OIDC albo na konto w Aftory z hasłem (od 2026-12-26, ADR-039, [docs/105](105_LOCAL_ACCOUNTS.md); wcześniej tylko OIDC). Zaproszenie nazywa osobę, która ustawia tylko hasło, a gdy poczta jest ustawiona, idzie też e-mailem (ADR-041, [docs/106](106_MAIL.md)) | Użytkownik bez aktywnego członkostwa nie uzyskuje dostępu; unieważnienie członkostwa działa również dla aktywnej sesji zgodnie z polityką. |
| FR-003 | MUST | Role Administrator, Security Manager, Operator, Viewer i tożsamość integracji | Viewer nie modyfikuje; Operator nie zmienia polityk zaufania ani nie zatwierdza ocen SCA; token integracji nie ma dostępu do UI. |
| FR-004 | MUST | Audyt zmian, importów, zatwierdzeń, eksportów i prób naruszenia uprawnień | Dla zmiany można wskazać aktora, organizację, czas, obiekt, typ akcji, correlation ID i wynik. |

## FR-02. Product Registry i SBOM

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-010 | MUST | CRUD produktów i archiwizacja bez usuwania historii | Produkt archiwalny nie przyjmuje nowych wydań bez reaktywacji; historia pozostaje dostępna. |
| FR-011 | MUST | Rejestr wydania z niezmiennym release ID, etykietą wersji, artefaktem i digestem | Dwa buildy o tej samej wersji mają odrębne ID; ponowne przesłanie identycznego manifestu jest idempotentne. |
| FR-012 | MUST | Import CycloneDX JSON (zakres 1.6 w pierwszej wersji) z walidacją schematu, limitami, identyfikatorem i hashem dokumentu | Błędny format odrzucony z przyczyną; prawidłowy dokument przypięty do konkretnego wydania, nigdy wyłącznie do nazwy produktu. |
| FR-013 | MUST | Historia wersji SBOM i manifestów | Korekta tworzy nową rewizję; zależne oceny są oznaczone do ponownej weryfikacji, bez nadpisywania wcześniejszego dowodu. |
| FR-014 | SHOULD | Wczytywanie SPDX oraz dodatkowych formatów | Nie rozbija podstawowego kontraktu wydań; format rozpoznany jawnie. |

## FR-03. Installed Base

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-020 | MUST | Rejestr klientów i instalacji produktu, środowisko, opiekun instalacji, opcjonalne identyfikatory zewnętrzne | Jeden klient ma wiele instalacji; instalacja należy do jednego produktu w MVP. |
| FR-021 | MUST | Węzły z niezmiennym ID, typem i rolą w topologii | Dwa węzły mogą mieć różne wydania; brak dowodu jednego nie może zostać przykryty dowodem drugiego. |
| FR-022 | MUST | Jawne potwierdzenie zakresu topologii, jego źródło, czas i ważność | Niekompletna/przeterminowana topologia blokuje potwierdzenie poprawki dla całej instalacji. |
| FR-023 | MUST | Import CSV klientów, instalacji i węzłów z podglądem, walidacją i mapowaniem ID | Błędy wierszy widoczne przed zatwierdzeniem; powtórzenie importu nie duplikuje rekordów; użytkownik otrzymuje raport. |
| FR-024 | MUST | Archiwizacja i dekomisja węzłów/instalacji z uzasadnieniem i dowodem | Dezaktywacja nie usuwa historii; niepotwierdzone wycofanie nie usuwa jednostki z zakresu kampanii. |

## FR-04. Exposure Engine

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-030 | MUST | Import ustaleń SCA z zachowaniem źródła, identyfikatorów, komponentu, severity, czasu i surowego odnośnika | Powtórne pobranie nie mnoży ustaleń; aliasy CVE/GHSA nie są automatycznie scalane bez rozpoznanej tożsamości. Tożsamość potwierdza tylko osoba, z uzasadnieniem i możliwością cofnięcia (ADR-038). |
| FR-031 | MUST | Ocena wpływu podatności na wydanie: affected/fixed/not_affected/unknown oraz uzasadnienie i dowód | Sama obecność komponentu nie potwierdza exploitable; brak ustalenia nie oznacza not_affected. |
| FR-032 | MUST | Zatwierdzanie i rewizje ocen przez Security Manager | Zmiana oceny uruchamia przeliczenie zależnych instalacji i kampanii, a decyzje pozostają audytowalne. |
| FR-033 | MUST | Obliczanie stanu węzła i agregacja instalacji w kontekście jednej podatności | Przypadki wielowęzłowe, brak oceny, konflikt, niepełna topologia i przeterminowanie zachowują reguły FR-040–046. |
| FR-034 | MUST | Lista wpływu filtrowana po produkcie, podatności, kliencie, statusie i czasie | Liczby w dashboardzie sumują się do zakresu, osobno pokazują braki danych; eksport odpowiada filtrom. |
| FR-035 | SHOULD | Import/eksport VEX w uzgodnionym formacie | Niezaakceptowana informacja VEX nie zamyka problemu. |

## FR-05. Evidence Engine

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-040 | MUST | Rejestr źródeł, tożsamości węzłów, zakresu, polityk ważności i dopuszczalnych typów obserwacji | Nowe źródło jest niezaufane domyślnie; nie może samodzielnie nadać sobie uprawnień do dowolnego węzła. |
| FR-041 | MUST | Obserwacje runtime, offline, pipeline, download, manual, change z observedAt i receivedAt | Dane importowane nie są nadpisywane; korekty są osobnymi zdarzeniami; błędy czasu i mapowania trafiają do kwarantanny. |
| FR-042 | MUST | Weryfikacja manifestu runtime i zgodności identyfikatorów, zakresu i autoryzacji źródła | Nieznany digest, nierozpoznany węzeł, brak wymaganych artefaktów lub nieautoryzowane źródło nie dają potwierdzenia poprawki. |
| FR-043 | MUST | Rozróżnienie jakości dowodu i faktu deploymentu od runtime | Pobranie, deklaracja klienta, samo zakończenie pipeline'u i niezweryfikowany plik offline nie potwierdzają poprawki. |
| FR-044 | MUST | Przeterminowanie, konflikt, invalidacja po zmianie lub rollbacku | Nowe wdrożenie po ostatniej obserwacji powoduje ponowną weryfikację; niejednoznaczna kolejność nie skutkuje stanem fixed. |
| FR-045 | MUST | Wyjaśnienie stanu z powodem, identyfikatorami wejść, wersją polityki i czasem przeliczenia | Użytkownik widzi, dlaczego stan jest nieznany i jakie informacje są potrzebne. |
| FR-046 | MUST | Ponowna ocena na zdarzenie, zmianę polityki i upływ ważności | Stan nieaktualny nie jest wyświetlany jako potwierdzony nawet przy opóźnionym zadaniu w tle. |
| FR-047 | SHOULD | Podpisane raporty offline z ochroną przed replay i rejestracją kluczy | Podpis sam nie dowodzi prawdziwości pomiaru; tylko dopuszczone źródło i metoda mogą nadać status silnego dowodu. |

## FR-06. Evidence Gap Planner

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-050 | MUST | Generowanie atomowych luk dla węzłów/topologii z kodem przyczyny | Znana podatna instalacja może mieć równolegle luki innych węzłów; luka nie jest zadaniem naprawy. |
| FR-051 | MUST | Katalog akcji z pokryciem luk, szacowanymi minutami, typem, właścicielem, ograniczeniami i źródłem | Koszt nieujemny, działanie niedostępne wykluczone, pokrycie wyjaśnialne. |
| FR-052 | MUST | Obliczenie planu przy limicie minut, zgodach na kontakt i raport offline | Maksymalizacja pokrycia w zadanym zakresie, następnie minimalizacja kosztu; luki bez akcji pozostają jawne. |
| FR-053 | MUST | Plan z uzasadnieniem, szacunkami, niepokrytymi lukami i statusem optimal/heuristic | Czas obliczeń ograniczony; wynik heurystyczny nie jest opisywany jako optimum. |
| FR-054 | MUST | Zatwierdzenie planu przez operatora i utworzenie zadań | Wygenerowanie/wykonanie zadania samo nie zmienia stanu instalacji; ponowna akceptacja identycznego planu nie duplikuje zadań. |
| FR-055 | MUST | Plan przelicza się przy zmianie luk, akcji lub ograniczeń; stare plany zachowane | Nieaktualny plan wymaga ponownego przeglądu; nie wykonuje zewnętrznych czynności samodzielnie. |
| FR-057 | SHOULD | Jeden plan dla wszystkich trwających kampanii, z wynikiem dla całego zakresu budżetów czasu | Sprawdzenie odpowiadające kilku kampaniom liczone raz; większy budżet nigdy nie daje mniej; zatwierdzenie tylko tego, co osoba widziała (docs/99). |
| FR-058 | SHOULD | Próba alarmowa: skutki założonej podatności w składniku bez zapisywania czegokolwiek | Ten sam wynik, co silnik dla prawdziwej podatności z oceną „podatne”; wydanie bez SBOM nigdy nie jest uznane za bezpieczne (docs/100). |

## FR-07. Kampanie, komunikacja i raportowanie

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-060 | MUST | Kampania dla produktu i podatności z zakresem, wydaniem poprawki, właścicielem, datami | Zakres zapamiętany i monitorowany; nowe dotknięte instalacje sygnalizowane, nie znikają w raportach. |
| FR-061 | MUST | Zadania: analiza, kontakt, aktualizacja poza PSCP, weryfikacja; statusy i terminy | Zadanie może zakończyć się niepowodzeniem; zakończenie zadania nie stanowi dowodu runtime. |
| FR-062 | MUST | Rejestr komunikacji z klientem, data, odbiorca referencyjny, kanał i wynik | Brak automatycznej wysyłki w MVP; zapis komunikacji nie oznacza potwierdzenia aktualizacji. |
| FR-063 | MUST | Rozróżnienie verified closure, exception/accepted risk i open | Brak kompletnego dowodu blokuje verified closure; wyjątek wymaga uprawnienia, powodu, terminu i osobnego raportowania. |
| FR-064 | MUST | Automatyczne ponowne otwarcie/review po zmianie stanu, wygaśnięciu dowodu lub zmianie zakresu | Kampania zamknięta nie może pozostać oznaczona jako potwierdzona po wykryciu rollbacku. |
| FR-065 | MUST | Raport CSV/JSON oraz czytelny wydruk HTML, zawierający stan, zakres, dowody i niepewność | Eksport podlega RBAC i audytowi; czas danych i wersja polityki jawne; brak deklaracji „bezpieczny ogólnie”. |
| FR-066 | SHOULD | Synchronizacja ticketów w Jira, idempotentne powiązania i statusy | Zamknięty ticket w Jira nie zamyka ustalenia w PSCP. |

## FR-08. Integracje i obsługa operacyjna

| ID | Priorytet | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-070 | MUST | Wersjonowane API ingest z uwierzytelnianiem, idempotencją i limitami | Ponowienie żądania z tym samym ID i treścią zwraca poprzedni wynik; inna treść z tym ID wywołuje konflikt. |
| FR-071 | MUST | Adapter Dependency-Track do kontrolowanego importu ustaleń dla przypisanego wydania | Niepowodzenie integracji widoczne, poprzednie dane nie znikają; brak danych oznacza niepewność. |
| FR-072 | MUST | Referencyjny kontrakt Azure DevOps: SBOM, manifest, zdarzenie wdrożenia i odrębna obserwacja runtime; lokalny emitter/API | Test lokalny w laboratorium potwierdza przepływ; deployment nie awansuje sam do runtime. Nie wymaga tworzenia pipeline'u projektu ani płatnego CI/CD. |
| FR-073 | MUST | Referencyjna metoda pomiaru Windows/.NET bez stałego agenta PSCP | Uruchamiana przez uprawnionego operatora lub istniejące narzędzie; brak dostępu nie prowadzi do zgadywania stanu. |
| FR-074 | MUST | Status synchronizacji, retry, kwarantanna, diagnostyka i ręczne ponowienie | Awaria źródła nie tworzy fałszywego statusu fixed; operator widzi last success i błąd. |
| FR-075 | SHOULD | Dokumentacja integracji z istniejącym GitHub Actions klienta, dodatkowy adapter CRM/ITSM | Ten sam kontrakt źródłowy bez odmiennej logiki bezpieczeństwa; brak tworzenia workflow projektu, wykonywalny przykład odroczony do odrębnej zgody. |

## FR-09. Continuous Fleet & Release Intelligence

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-025 | MUST | Polityka cyklu życia wydania: status wsparcia, EOL, zalecane/minimalne wydanie per produkt/kanał, daty i rewizje | Stan nie wynika z porównania tekstu wersji; brak polityki = unknown; zmiana polityki audytowana. |
| FR-026 | MUST | Cykliczna ocena ostatnich obserwacji instalacji i węzłów | Fresh/stale/missing/conflict niezależnie od CVE; awaria źródła lub upływ TTL nie oznacza poprawki ani aktualności. |
| FR-027 | MUST | Wykrywanie EOL i zaległych aktualizacji wg zatwierdzonej polityki i terminów | Uwzględnia kanał, wyjątki, zakres i czas; nieznana wersja pozostaje unknown; nigdy nie wywnioskuje podatności wyłącznie z EOL. |
| FR-028 | MUST | Wykrywanie nieoczekiwanych różnic buildów/węzłów, rollout i rollback | Rozróżnia dozwolony rollout od niezgodności; brak obserwacji jednego węzła nie oznacza zgodności; historia pozostaje. |
| FR-029 | MUST | Harmonogram raportów floty, adopcji, wsparcia, zaległości i luk | Raport snapshot per tenant/product z czasem, polityką, mianownikiem, unknown/stale; lokalny worker, historia i eksport, bez obowiązkowej wysyłki lub usług zewnętrznych. |

## FR-10. Aftory Collector SDK (.NET)

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-076 | MUST | Opcjonalna biblioteka .NET, jawny opt-in, stabilna tożsamość instalacji/węzła i build/runtime manifest | Referencyjne IIS/ASP.NET Core i worker; bez zdalnych poleceń, danych biznesowych, listy niezwiązanych procesów i sekretów. |
| FR-077 | MUST | Obserwacja przy starcie i konfigurowalny heartbeat HTTPS push; autoryzacja scoped per node/source | TLS, rotacja/revocation, deduplikacja, czas i identyfikatory; błędny token/obcy scope/replay odrzucony; nie ufać claimed release bez oceny. |
| FR-078 | MUST | Nieblokujące raportowanie, bounded retry/backoff i kolejka | Awaria sieci/backendu nie blokuje aplikacji; limity, timeouty, bezpieczna diagnostyka, opt-out; utrata danych ujawniona przez freshness. |
| FR-079 | MUST | Wersjonowany kontrakt i pakiet SDK, instrukcja integracji i testy aktualizacji/rollback | Zmiana build ID i restart widoczne; podmiana pliku bez restartu nie daje false fixed; niepełny manifest = unverified/unknown; zgodność kontraktu z FR-040–046. |

Zakres technologiczny FR-072–079: referencyjne narzędzia MVP są .NET (SDK: net10.0); IIS jest scenariuszem testowym, nie wymogiem platformy ani kontraktu. Integracje własne korzystają z tych samych FR-040–046 i polityk dowodowych. Dodatkowe natywne SDK/metody/generatory wymagają oddzielnej specyfikacji i walidacji po MVP (ADR-026, [docs/15 §2.1](15_POST_RELEASE_INTELLIGENCE.md#21-zakres-wsparcia-technologicznego)).

SDK to źródło obserwacji, nie niezależna attestation. Nadal obsługiwać pomiar operatorski FR-073 i import/API bez SDK.

## FR-11. Continuous Vulnerability Intelligence & Customer Response (P0 / NEXT)

Wymagania P0/MUST dla bieżącego rozszerzenia (decyzja właściciela 2026-12-18, ADR-027), nie stan implementacji. Zachować wszystkie dotychczasowe MUST i bramkę wydania G3. Szczegóły, ograniczenia i testy: [docs/64](64_CONTINUOUS_VULNERABILITY_RESPONSE.md).

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-080 | MUST | Ciągłe, opcjonalne pozyskiwanie nowych i zmienionych advisory / wyników skanera 24/7 przez worker | Checkpoint, rewizje, retry i data ostatniego sukcesu; błędy i opóźnienia jawne; offline import pozostaje; nie wycieka SBOM. |
| FR-081 | MUST | Korelacja advisory z wersjami komponentów SBOM i zarejestrowanym runtime/platformą oraz instalacjami | Dopasowanie z wyjaśnieniem i źródłem, aliasy, zakresy wersji, reanaliza na zmianę danych, brak fałszywie pewnych wniosków dla niepełnych danych. |
| FR-082 | MUST | Nowe/zmienione ustalenia i priorytety CVSS, KEV, EPSS, dostępność poprawki i zasięg | Historia i idempotencja; niezmienione rekordy nie generują zdarzeń, istotne zmiany ponawiają analizę; dopasowanie/priorytet nie zmienia oceny ani dowodu. |
| FR-083 | MUST | Reguły powiadomień wewnętrznych per produkt/ryzyko/osoba/rola/zespół dyżurny | Krytyczne dopasowanie w nocy generuje alert zgodnie z polityką; ack, eskalacja, deduplikacja i wgląd w historię. |
| FR-084 | MUST | Kanały in-app, Teams/Slack/webhook, e-mail i SMS przez opcjonalne bramki organizacji | Wybór kanału, test, retry, fallback, widoczny stan dostawy, bez wycieków prywatnych danych i obligatoryjnej usługi zewnętrznej. |
| FR-101 | SHOULD | Zespoły z produktami i dyżurem; alert trafia do osoby na dyżurze zespołu, który odpowiada za produkt | Dyżur liczony w chwili wysyłki, zastępstwa, droga zastępcza do prowadzącego i zespołu; brak zespołu produktu jawny (docs/101) |
| FR-102 | SHOULD | Wielostopniowa eskalacja i przekazanie alertu między zespołami z powodem | Do 5 stopni, potwierdzenie zatrzymuje następne, brak dubli; przekazanie widoczne w historii i audycie (docs/101) |
| FR-103 | SHOULD | Terminy reakcji na alert dla każdego priorytetu: potwierdzenie, ocena, zamknięcie | Ostrzeżenie przed terminem i po nim, każde raz, do osoby odpowiedzialnej; brak ustawień jawny (docs/102) |
| FR-104 | SHOULD | Przepływy: zdarzenie alertu uruchamia działania (powiadomienie, przekazanie, webhook, szkic komunikatu) | Raz na zdarzenie, wynik i powód pominięcia w historii; bez wysyłki do klientów i bez zmiany oceny (docs/103) |
| FR-085 | MUST | Automatyczny szkic propozycji kampanii komunikacyjnej na podstawie wpływu i kontaktów | Właściwi klienci/instalacje, unknown i brak kontaktu jawne, zweryfikowany szablon i źródła, brak powielonych propozycji; bez wysyłki. |
| FR-086 | MUST | Human approval treści, zakresu i odbiorców oraz osobne jawne zlecenie wysyłki zatwierdzonej wersji | Podgląd, edycja, weryfikacja kontaktów, rewizja i audit; zmiana istotnych danych unieważnia approval; API/worker nie mogą ominąć bramki, tenant isolation. |
| FR-087 | MUST | Kontrolowana dostawa komunikatów i rejestrowanie wyników | Idempotentna kolejka, status per odbiorca, ponowienie tylko autoryzowane, brak ujawnienia innych klientów; wpis komunikacji nie jest dowodem poprawki. |

FR-062 obowiązuje w dotychczasowej funkcjonalności (rejestr bez wysyłki). Rozszerzenie FR-085–087 pozwoli po ukończeniu i akceptacji PSCP-092 na zleconą przez uprawnionego człowieka wysyłkę do klienta. Bez autonomicznych napraw, publikacji czy zgłoszeń do organów.

## FR-12. AI & LLM Integration (P0 / NEXT po PSCP-090–092)

Decyzja właściciela 2026-12-18, ADR-028, PSCP-093–098. MUST oznacza implementację opcjonalnej funkcji, nie wymóg aktywacji modelu. Szczegóły i granice: [docs/67](67_AI_LLM_INTEGRATION.md).

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-088 | MUST | Wymienny gateway / wersjonowany kontrakt zadań AI niezależny od dostawcy | Scope i autoryzacja w Aftory, osobna pula zadań, typowany wynik, kontrolowany czas i błędy, żadnych operacji domenowych z modelu. |
| FR-089 | MUST | Pełne działanie podstawowe bez AI, tryb Disabled domyślnie | Identyczna korelacja, oceny, alerty, dowody, planer, raporty i wysyłka autoryzowana także przy awarii/limicie; bez żadnego ruchu AI po wyłączeniu. |
| FR-090 | MUST | Lokalna inferencja przez Ollama i kompatybilny adapter HTTP | Zwalidowany profil lokalny na CPU, limity, brak chmurowego fallbacku; udokumentowany status wsparcia wersji/modelu i wyniki testów. |
| FR-091 | MUST | Opcjonalne adaptery do istniejących dostawców OpenAI, Azure OpenAI, Anthropic, Gemini (BYOK) | Kontrakty, auth, protokoły i błędy zweryfikowane na atrapach; rzeczywisty cloud tylko po osobnej zgodzie/koszcie; status zwalidowanego wsparcia jawny. |
| FR-092 | MUST | Konfiguracja profili, trybów, funkcji i limitów per tenant przez administratora | Disabled, Local only, External allowed opt-in; operator allowlist, sekret zaszyfrowany/ref, test syntetyczny, odłączenie unieważnia wywołania, aktualne RBAC i scope. |
| FR-093 | MUST | Bezpieczny dobór i minimalizacja danych do inferencji | Redakcja serwerowa, bez sekretów i nieautoryzowanych danych, polityka cloud per funkcja; prompt injection/SSRF i tenant isolation testowane; żadnego niejawnego fallbacku. |
| FR-094 | MUST | Audyt, metryki, retencja, limity i obsługa degradacji | Bez pełnych promptów/odpowiedzi/danych klientów w logach, widoczny stan i zużycie lub unknown, kontrola jobów również przy zmianie uprawnień, audyt użycia szkicu. |
| FR-095 | MUST | Wyjaśnienie podatności i istniejącej oceny na podstawie źródeł | Źródło i czas, jawne unknown/konflikt; brak zmiany statusu, priorytetu, dopasowania, decyzji czy dowodu. |
| FR-096 | MUST | Opcjonalny szkic komunikatu bezpieczeństwa z AI | Treść z autoryzowanych faktów, PL/EN, brak samodzielnego doboru odbiorców, edycja i odrębna akceptacja konkretnej rewizji, jawne zlecenie wysyłki FR-086–087, szablon bez AI. |
| FR-097 | MUST | Asystent read-only na danych Aftory z ograniczonym retrieval/RAG | Autoryzowany odczyt rekordów, deterministyczne agregacje z czasem i źródłami, brak dowolnego SQL/tool calls; nieautoryzowany zakres lub brak danych = odmowa/unknown. |
| FR-098 | MUST | Analiza dopuszczonych raportów i dokumentów z powiązaniem do źródeł | Minimalny autoryzowany kontekst, jawne ograniczenia; niezaufana treść nie może zlecać narzędzi, wysyłki ani zmiany stanu. |
| FR-099 | MUST | Opcjonalna narracja techniczna/zarządcza dla istniejących raportów | Liczby/mianowniki, daty i zakres z deterministycznego snapshotu, odnośniki; raport podstawowy identyczny bez AI, brak automatycznych deklaracji zgodności i zgłoszeń. |
| FR-100 | MUST | Sugestie działań naprawczych i weryfikacyjnych z kontrolą człowieka | Wyjaśnienie źródeł i ograniczeń, brak automatycznego wykonania; istniejący planner, akceptacja i dowody pozostają niezależne. |

## FR-13. Known Issue Intelligence (P1, M6, planowane)

Decyzja właściciela z 2026-12-30, ADR-047. **Niezaimplementowane.** Szczegóły: [docs/114](114_KNOWN_ISSUES.md).

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-105 | SHOULD | Rejestr znanych problemów produktu z kategorią, ważnością, objawami, wpływem biznesowym i obejściem | Sześć kategorii; rewizje; brak obejścia odróżniony od braku informacji; wycofanie z powodem; żaden wpis w VEX, CSAF, CRA i stanie znanych podatności. |
| FR-106 | SHOULD | Oceny wydań: z błędem, z poprawką, bez błędu, nieznane | Dotyczą identyfikatora wydania, nie etykiety; liczy się tylko zatwierdzona; podpowiedź z SBOM jest szkicem; nowe wydanie jest nieznane. |
| FR-107 | SHOULD | Wpływ na klientów, instalacje i serwery w czterech grupach | Objęta, może być objęta, poza zakresem, za mało danych; wynik z istniejącego silnika z przyczyną i dowodem; suma równa liczbie instalacji. |
| FR-108 | SHOULD | Proste warunki techniczne występowania błędu | Tylko potwierdzone dane wyłączają instalację; dane ręczne, nieaktualne i brak danych dają „może być objęta”; bez warunków na konfigurację aplikacji. |
| FR-109 | SHOULD | Kampania o znanym problemie: zadania, planer, zamknięcie z dowodem, ponowne otwarcie | Dokładnie jeden temat kampanii; wyniki kampanii o podatnościach bez zmian; powrót błędnego wydania otwiera kampanię. |
| FR-110 | SHOULD | Komunikat do właściwych klientów i zatwierdzona informacja w widoku klienta | Własny szablon PL i EN; akceptacja i osobna wysyłka jak w FR-086; klient widzi tylko wysłaną treść i swoje instalacje. |
| FR-111 | SHOULD | Odnośniki do Jiry, Azure DevOps i innych systemów | Klucz i adres https; Aftory go nie otwiera; status obcego systemu nie zmienia żadnego stanu. |
| FR-112 | SHOULD | Oświadczenia klienta, raport i historia | Zgłoszenie błędu i potwierdzenie rozwiązania są osobno od dowodu wydania i nie zmieniają wyniku; historia tylko do dopisywania; eksport PL i EN. |

## FR-14. Upgrade Intelligence (P1, M6, planowane)

Decyzja właściciela z 2026-12-30, ADR-048. **Niezaimplementowane.** Szczegóły: [docs/115](115_UPGRADE_INTELLIGENCE.md).

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-113 | SHOULD | Dane o środowisku instalacji i serwera: ręcznie, z importu, z autoryzowanego źródła | Słownik organizacji bez nazw technologii w kodzie; klasy: potwierdzone, podane ręcznie, nieaktualne, sprzeczne, nieznane; historia; nigdy nie są dowodem wydania. |
| FR-114 | SHOULD | Wymagania techniczne wydania | Zakresy, listy i zamienniki; lista jest kompletna tylko decyzją osoby; nieporównywalna wersja daje „nie wiadomo”. |
| FR-115 | SHOULD | Dozwolone i zakazane przejścia, przystanki obowiązkowe, migracje schematu | Brak wpisu znaczy niepotwierdzone; rewizje z `If-Match`; kanały, LTS i EOL wyłącznie z polityki FR-025. |
| FR-116 | SHOULD | Deterministyczne wyznaczanie ścieżki aktualizacji instalacji | Ten sam wynik i skrót dla tych samych danych; żadnego przejścia bez zgody producenta; wynik z krokami, przeszkodami i podstawą danych. |
| FR-117 | SHOULD | Jawny brak danych i brak potwierdzonej ścieżki | Lista braków; rozróżnienie przejścia zakazanego i nieopisanego; braki nigdy nie dają „można od razu”. |
| FR-118 | SHOULD | Zgodność planowanej aktualizacji dla całej bazy klientów | Sześć grup o sumie równej liczbie instalacji, najczęstsze przeszkody, eksport. |
| FR-119 | SHOULD | Symulacja nowych wymagań technicznych | Grupy przed i po oraz lista zmian; żadnego zapisu poza audytem. |
| FR-120 | SHOULD | Plan aktualizacji klienta, eksport i powiązanie z kampanią | Niezmienna migawka ze skrótem; zadania po wyborze osoby; stałe zdanie, że zgodność nie gwarantuje powodzenia; brak wykonywania aktualizacji. |
| FR-121 | SHOULD | Zależności między produktami i usługami | Jawne powiązania w obrębie klienta; brak powiązania to „nie wiadomo”; osoba bez dostępu nie poznaje drugiego produktu; cykl zgłoszony. |

## FR-15. Patch Strategy Engine (P1, M6, planowane)

Decyzja właściciela z 2026-12-30, ADR-049. **Niezaimplementowane.** Szczegóły: [docs/116](116_PATCH_STRATEGY.md).

| ID | P | Wymaganie | Kryterium akceptacji |
|---|---|---|---|
| FR-122 | SHOULD | Rozkład wydań i gałęzi u klientów dla jednego tematu | Gałąź to kanał z FR-025; wsparcie, LTS i EOL; nieznane wydania osobno. |
| FR-123 | SHOULD | Od dwóch do ośmiu strategii: szablony i zmiany osoby, backporty, przenoszenie klientów | Cztery szablony; planowane wydanie jest jawnym założeniem i nie trafia do rejestru. |
| FR-124 | SHOULD | Szacunki nakładu i moce zespołów | Przedziały godzin ze źródłem; puste pole to nieznane, nie zero; brak wartości domyślnych; bez pieniędzy. |
| FR-125 | SHOULD | Pokrycie każdej strategii i instalacje nieobjęte z przyczyną | Pięć grup o sumie równej zakresowi; nierozstrzygnięte nigdy nie są pokryciem. |
| FR-126 | SHOULD | Porównanie nakładu, czasu, terminu, pokrycia i liczby utrzymywanych gałęzi | Przedziały, termin z wynikiem niepewnym, nieznana pozycja opisana jako „co najmniej”. |
| FR-127 | SHOULD | Rekomendacja z uzasadnieniem i założeniami | Tylko gdy strategia nie jest gorsza pod żadnym względem od każdej innej; w przeciwnym razie kompromis albo za mało danych; bez punktów i wag. |
| FR-128 | SHOULD | Zatwierdzenie strategii przez uprawnioną osobę | Powód, skrót danych, 409 przy zmianie; wybór innej niż rekomendowana dozwolony. |
| FR-129 | SHOULD | Powiązanie z kampanią i zadaniami | Jedna kampania na temat; cel na instalację; zadania po podglądzie; zamknięcie nadal wymaga dowodu. |
| FR-130 | SHOULD | Historia porównań i decyzji, eksport | Tylko do dopisywania; oznaczenie nieaktualnych danych; PL i EN; identyczny wynik bez AI. |
