<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Aftory changelog

Release notes shown in the application (Administration → What's new) and shipped in every release bundle. Each version
has a heading `## <version> (<YYYY-MM-DD>)`, or `## Unreleased` for work not yet in a release, then the items in English
(`### en`) and in Polish (`### pl`), one `- ` line per change, written for the people who use and run Aftory.
`scripts/release.sh <version>` refuses to build a bundle without a dated section for that version. Plain text only:
the application shows it as text, never as HTML. Format and rules: docs/49 §6a.

## Unreleased

### en

- Organisations can give roles by groups from their identity provider (Members → Groups from your identity provider). Without a matching group there is no access; invited members are not affected.
- What's new: the installed version, its upgrade history and these notes are in the application. After an upgrade, administrators see a notice until they dismiss it.
- More than one worker can share the work: set AFTORY_WORKERS in .env (INSTALL.md, RUNBOOK.md §5). The database now starts with settings for Aftory's load from postgres/aftory.conf; put your own in postgres/local.conf, which upgrades keep.
- Exploit data: administrators load the CISA KEV catalogue and FIRST EPSS scores from files (Aftory never downloads them). Campaigns can be ordered known exploited first, release assessments show KEV and EPSS, and every ordered list names the file and its date. Security states and evidence do not change.
- VEX: each release imports and exports OpenVEX and CycloneDX VEX. An imported statement becomes a draft that a Security Manager approves; open drafts are never overwritten. Export contains approved decisions only.
- Evidence packs: on a customer's page, take a pack that shows what was vulnerable, what was verified, when and by what evidence, with all of the customer's installations as the denominator and every unknown result. Download it as PDF, HTML, CSV or JSON; viewers can download too.
- CRA reporting: for an actively exploited vulnerability, record when you became aware and what you reported and when. Aftory shows the 24-hour, 72-hour and 14-day deadlines and suggests KEV-listed vulnerabilities without a case. It sends nothing to ENISA or a CSIRT and does not state compliance.
- Notifications: administrators can send alerts (silent or failing sources, Dependency-Track syncs that need someone, jobs out of attempts, CRA deadlines), fixed results about to expire and new reports to Slack, Teams or their own receiver (Notifications in the menu). Messages are signed, retried, carry no names or vulnerability details and link back into Aftory. The operator lists the hosts Aftory may send to in AFTORY_WEBHOOK_HOSTS; empty by default.
- API tokens: every member can issue personal tokens for scripts that read what they may read in one organisation (API tokens in the menu). A token only reads, always expires within a year, and every use is in the audit; administrators see and revoke the organisation's tokens.
- Scanner reports: the findings import takes Trivy, Grype and OSV-Scanner JSON and SARIF as the scanners write them (pick the format next to the file, or ?format= in the API). The original is kept; SARIF results that are not about a vulnerable package are counted as skipped.
- SBOMs in SPDX 2.2/2.3 (JSON and tag-value) and CycloneDX XML, next to CycloneDX JSON. Pick the format when uploading (guessed from the file name); aftory-emit sbom has --format. Every format is checked against its official schema, and the original downloads in the same format.
- Java applications: the Collector SDK for the JVM (aftory-collector.jar, a Java agent for Java 11+) reports the JARs the JVM really loaded, at start-up and on every heartbeat, and aftory-emit writes release manifests for JVM builds (--kind jvm). Administrators allow the method collector-sdk-jvm-v1 in the evidence policy first. Tested on Linux with OpenJDK 21 so far.
- Signed offline reports: for servers that cannot reach Aftory, aftory-measure --sign-key writes a report signed with a key whose public half an administrator registers for the source. Members upload it under Offline reports. Keys rotate with a grace period and can be revoked, which takes back everything they signed. Whether signed reports count as runtime evidence is a switch in the evidence policy, off by default.
- Jira: an administrator connects one Jira Cloud or Data Center project (Integrations → Jira; the operator allows the address in Jira:AllowedBaseUrls). On a campaign task, create a Jira issue or link an existing one by key; Aftory reads its status back and shows it next to the task. A ticket closed in Jira closes nothing in Aftory.
- Installed base from a CRM or ITSM: give a source the kind installed-base and let your system send the same CSV files as the manual import. Each send becomes an import preview that someone commits, unless an administrator lets error-free previews apply on their own. Sending the same files again changes nothing.
- Products show builds seen on nodes that match no registered release, with the closest release and the files that differ. Aftory never registers a release by itself.
- Clearer states: every state carries its own icon and outline (verified, affected, needs review, unknown, information), and affected is the most visible one. The menu is grouped by the work, and on a phone it opens from a Menu button. Tables, forms and buttons share one size and spacing scale, and your name, language and sign-out are in the account menu at the top right.
- Forms for adding things (products, sources, members, tasks, exceptions, contacts, nodes) stay folded behind one button until you need them, so long pages are shorter. Overview counts show what they are out of, for example "2 of 4" installations affected.
- Counts share one look: each shows what it is out of and when it was computed, zero is quiet, and a count that needs someone is marked with its state. Campaign closure shows verified, excepted and blocking installations this way.
- Keyboard focus is visible everywhere, date and time fields included, and pages fit a 320 px wide screen: wide tables scroll inside their own box.
- aftory-emit deployment accepts GitHub Actions job.status (success, failure, cancelled). docs/61 describes how a GitHub Actions workflow sends releases, SBOMs and deployments to Aftory with the same contract as Azure DevOps.
- AI (optional, off by default): the operator switches it on (AFTORY_AI_ENABLED) and may add a local model server (Ollama or OpenAI-compatible) and the addresses of outside services organisations may use with their own key (AFTORY_AI_EXTERNAL_ENDPOINT_*). Administrators choose local only or local and outside services in Organisation → AI, agree per feature to the data an outside service gets, and set daily and monthly limits. Keys are never shown again; secrets, e-mail and private addresses are masked before sending. AI only explains; it never changes a state, decides or sends.

### pl

- Organizacje mogą nadawać role według grup z dostawcy tożsamości (Członkowie → Grupy z dostawcy tożsamości). Bez pasującej grupy nie ma dostępu; członków z zaproszenia to nie zmienia.
- Co nowego: zainstalowana wersja, historia aktualizacji i te notatki są w aplikacji. Po aktualizacji administratorzy widzą komunikat, dopóki go nie zamkną.
- Pracę może dzielić więcej niż jeden worker: AFTORY_WORKERS w .env (INSTALL.md, RUNBOOK.md §5). Baza startuje teraz z ustawieniami pod obciążenie Aftory z postgres/aftory.conf; własne zmiany w postgres/local.conf, który aktualizacja zostawia.
- Dane o exploitach: administrator wgrywa katalog CISA KEV i oceny FIRST EPSS z plików (Aftory ich nie pobiera). Kampanie można ustawić od wykorzystywanych w atakach, oceny wydania pokazują KEV i EPSS, a każda tak uporządkowana lista podaje plik i jego datę. Stany bezpieczeństwa i dowody się nie zmieniają.
- VEX: każde wydanie importuje i eksportuje OpenVEX i CycloneDX VEX. Zaimportowane stwierdzenie staje się szkicem, który zatwierdza Security Manager; otwarte szkice nie są nadpisywane. Eksport zawiera tylko zatwierdzone decyzje.
- Pakiety dowodów: na stronie klienta można utworzyć pakiet, który pokazuje, co było podatne, co zweryfikowano, kiedy i jakim dowodem, z wszystkimi instalacjami klienta jako mianownikiem i każdym nieznanym wynikiem. Do pobrania jako PDF, HTML, CSV lub JSON; pobrać może też viewer.
- Zgłoszenia CRA: dla aktywnie wykorzystywanej podatności zapisujesz, kiedy się o niej dowiedziałeś oraz co i kiedy zgłosiłeś. Aftory pokazuje terminy 24 godzin, 72 godzin i 14 dni oraz podpowiada podatności z listy KEV bez sprawy. Niczego nie wysyła do ENISA ani CSIRT i nie stwierdza zgodności.
- Powiadomienia: administrator może wysyłać alarmy (ciche lub zawodzące źródła, synchronizacje Dependency-Track do poprawy, zadania bez prób, terminy CRA), wyniki „naprawiona”, które zaraz wygasną, i informację o nowych raportach na Slacka, do Teams albo do własnego odbiorcy (Powiadomienia w menu). Wiadomości są podpisane, ponawiane, bez nazw i szczegółów podatności, z linkiem do Aftory. Hosty, do których Aftory może wysyłać, operator podaje w AFTORY_WEBHOOK_HOSTS; domyślnie żadne.
- Tokeny API: każdy członek może wydać osobiste tokeny dla skryptów, które czytają to, co on może czytać w jednej organizacji (Tokeny API w menu). Token tylko czyta, zawsze wygasa najpóźniej po roku, a każde użycie jest w audycie; administratorzy widzą i odwołują tokeny organizacji.
- Raporty skanerów: import ustaleń przyjmuje JSON z Trivy, Grype i OSV-Scanner oraz SARIF tak, jak zapisuje je skaner (format wybierasz obok pliku, w API ?format=). Oryginał zostaje; wyniki SARIF, które nie dotyczą podatnego pakietu, są liczone jako pominięte.
- SBOM w formatach SPDX 2.2/2.3 (JSON i tag-value) i CycloneDX XML, obok CycloneDX JSON. Format wybierasz przy wgraniu (wstępnie z nazwy pliku), aftory-emit sbom ma --format. Każdy format jest sprawdzany oficjalnym schematem, a oryginał pobiera się w tym samym formacie.
- Aplikacje Java: Collector SDK dla JVM (aftory-collector.jar, agent Java dla Javy 11+) raportuje JAR-y, które JVM naprawdę załadowała, przy starcie i przy każdym heartbeat, a aftory-emit liczy manifesty wydań buildów JVM (--kind jvm). Najpierw administrator dopuszcza metodę collector-sdk-jvm-v1 w polityce dowodów. Na razie sprawdzone na Linuksie z OpenJDK 21.
- Podpisane raporty offline: dla serwerów bez połączenia z Aftory aftory-measure --sign-key zapisuje raport podpisany kluczem, którego część publiczną administrator rejestruje dla źródła. Członkowie wgrywają go w Raportach offline. Klucze rotuje się z okresem przejściowym i można je unieważnić, co odbiera moc wszystkiemu, co podpisały. To, czy podpisane raporty liczą się jako dowód runtime, ustala przełącznik w polityce dowodów, domyślnie wyłączony.
- Jira: administrator łączy jeden projekt Jira Cloud lub Data Center (Integracje → Jira; adres dopuszcza operator w Jira:AllowedBaseUrls). Przy zadaniu kampanii można utworzyć zgłoszenie w Jira albo powiązać istniejące po kluczu; Aftory odczytuje jego status i pokazuje go przy zadaniu. Zamknięcie ticketu w Jira niczego w Aftory nie zamyka.
- Baza instalacji z CRM lub ITSM: nadaj źródłu rodzaj installed-base, a Twój system wyśle te same pliki CSV co import ręczny. Każde wysłanie to podgląd importu, który ktoś zatwierdza, chyba że administrator pozwoli zatwierdzać podglądy bez błędów automatycznie. Ponowne wysłanie tych samych plików niczego nie zmienia.
- Produkty pokazują buildy widziane na węzłach, które nie pasują do żadnego zarejestrowanego wydania, z najbliższym wydaniem i plikami, które się różnią. Aftory nigdy samo nie rejestruje wydania.
- Czytelniejsze stany: każdy stan ma własną ikonę i obramowanie (potwierdzony, dotknięty, do przeglądu, nieznany, informacja), a dotknięty jest najbardziej widoczny. Menu jest pogrupowane według pracy, a na telefonie otwiera się przyciskiem Menu. Tabele, formularze i przyciski mają jedną skalę rozmiarów i odstępów, a imię, język i wylogowanie są w menu konta w prawym górnym rogu.
- Formularze dodawania (produkty, źródła, członkowie, zadania, wyjątki, kontakty, węzły) są zwinięte pod jednym przyciskiem, dopóki ich nie potrzebujesz, więc długie strony są krótsze. Liczby w przeglądzie pokazują, z ilu są, na przykład „2 z 4” dotkniętych instalacji.
- Liczniki wyglądają jednakowo: każdy pokazuje, z ilu jest i kiedy go policzono, zero jest wyciszone, a liczba wymagająca człowieka ma znak swojego stanu. Zamknięcie kampanii pokazuje tak instalacje zweryfikowane, objęte wyjątkiem i blokujące.
- Fokus klawiatury jest widoczny wszędzie, także w polach daty i czasu, a strony mieszczą się na ekranie szerokim na 320 px: szerokie tabele przewijają się we własnym polu.
- aftory-emit deployment przyjmuje job.status z GitHub Actions (success, failure, cancelled). docs/61 opisuje, jak workflow GitHub Actions wysyła do Aftory wydania, SBOM i wdrożenia tym samym kontraktem co Azure DevOps.
- AI (opcjonalne, domyślnie wyłączone): operator włącza je (AFTORY_AI_ENABLED) i może dodać lokalny serwer modelu (Ollama albo zgodny z OpenAI) oraz adresy usług zewnętrznych, których organizacje mogą używać z własnym kluczem (AFTORY_AI_EXTERNAL_ENDPOINT_*). Administratorzy wybierają w Organizacja → AI tryb tylko lokalny albo lokalny i zewnętrzny, zgadzają się dla każdej funkcji na dane wysyłane do usługi zewnętrznej i ustawiają limity dzienne i miesięczne. Klucze nie są nigdy więcej pokazywane; sekrety, e-maile i adresy prywatne są maskowane przed wysłaniem. AI tylko objaśnia: nigdy nie zmienia stanu, nie decyduje i nie wysyła.

## 0.1.0 (2026-12-10)

### en

- First self-hosted release for pilots: products, releases and SBOM import, installed base and CSV import, findings and assessments, evidence from CI/CD and the Collector SDK, exposure per installation, Gap Planner, campaigns with closure reports, fleet view and fleet reports.
- Installation and upgrades with aftoryctl from an offline bundle: backup before every upgrade, automatic rollback, smoke test.
- Row-level security in PostgreSQL, encrypted data-protection keys, append-only evidence and audit trail.

### pl

- Pierwsze wydanie self-hosted dla pilotów: produkty, wydania i import SBOM, baza instalacji i import CSV, ustalenia i oceny, dowody z CI/CD i z Collector SDK, ekspozycja per instalacja, planer luk, kampanie z raportami zamknięcia, widok floty i raporty floty.
- Instalacja i aktualizacje przez aftoryctl z paczki offline: kopia przed każdą aktualizacją, automatyczne cofnięcie, test smoke.
- RLS w PostgreSQL, zaszyfrowane klucze data protection, dowody i audyt tylko do dopisywania.
