// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What Aftory does today, area by area (docs/80). Only functions that are on main
// with tests belong here, with the limits a buyer should know.
import type { Lang } from '../i18n';

/** `id`: its picture is `close-<id>`, a panel of the real screen (scripts/screens.mjs) */
export type Area = 'releases' | 'installations' | 'evidence' | 'vulnerabilities' | 'alerting' | 'fixing' | 'customers' | 'cra' | 'running';
export type FunctionsText = { title: string; description: string; areas: { id: Area; name: string; items: [string, string][] }[]; docs: string };

export const functions: Record<Lang, FunctionsText> = {
  en: {
    title: 'Features',
    description: 'Everything Aftory does: releases and SBOMs, installations at customers, evidence of what is running, vulnerability monitoring, fix campaigns, customer notices and CRA deadlines.',
    areas: [
      { id: 'releases', name: 'Releases', items: [
        ['Release register', 'Every build with its checksum. Two builds with the same version number stay separate.'],
        ['SBOM', 'CycloneDX (JSON, XML) and SPDX 2.2 and 2.3. The original file can be downloaded again.'],
        ['VEX', 'Import and export of OpenVEX and CycloneDX VEX. An imported statement waits for approval.'],
        ['End of support', 'Support dates per release and channel, and a list of customers who are past them.'],
        ['Technical documentation', 'What a release has and what is missing, following annex VII of the CRA, and a ZIP to take away.'],
      ] },
      { id: 'installations', name: 'Installations', items: [
        ['Installed base', 'Customers, installations and servers, each counted on its own. Add them by hand step by step, or import Excel, CSV, a CRM or ITSM.'],
        ['Version entered by hand', 'For a server nobody has measured yet. It is marked as not confirmed and never proves a fix.'],
        ['Installation reports', 'State of all installations on one page, also on a schedule.'],
        ['Unknown builds', 'Builds seen at customers that match no release, with the files that differ.'],
        ['Customer environment', 'Versions of the database, runtime or system at each customer: from a source, a file or entered by hand, and always marked which.'],
        ['Ready for a release', 'Who can go to a new release right away, who has to stop at another one and who has to change the environment first. With a plan to hand to the customer; Aftory updates nothing itself.'],
      ] },
      { id: 'evidence', name: 'Evidence', items: [
        ['Libraries for your app', '.NET, Java, Python, Node.js, PHP, Go, Rust, C and C++. They report the code that was really loaded.'],
        ['Systems', 'Linux, and Windows 11 for .NET, C and C++. Windows Server and IIS are not tested yet.'],
        ['Connecting a project', 'One program adds the library to a .NET or Node.js (npm) project, registers the build and takes the first measurement. It shows every change before you agree.'],
        ['Measurement by hand', 'For .NET processes, started once by an authorised person. The tool and the ready command are on the page of the installation.'],
        ['Signed offline reports', 'For servers with no connection to Aftory.'],
        ['Expiry', 'Evidence loses its validity after a time you set. A rollback cancels it at once.'],
      ] },
      { id: 'vulnerabilities', name: 'Vulnerabilities', items: [
        ['Monitoring', 'OSV, NVD and Microsoft updates compared with every SBOM on your own server, with CISA KEV and EPSS for order.'],
        ['Import from scanners', 'Dependency‑Track, Trivy, Grype, OSV‑Scanner and SARIF.'],
        ['Reports from outside', 'An inbox for researchers and customers, with your own deadlines and a ready security.txt.'],
        ['Is the library in use', 'Where measurements show the vulnerable library loaded, so you know whom to call first. It never changes the state of an installation.'],
        ['Drill', 'Suppose a component has a vulnerability today: which customers it would touch and what nobody knows yet.'],
        ['Known issues', 'Ordinary faults of your product, kept apart from vulnerabilities: which releases have them, which customers run those releases, and who already has the fix.'],
      ] },
      { id: 'alerting', name: 'Alerting', items: [
        ['Channels', 'In the app, by email, SMS, Slack, Teams or webhook, with quiet hours for each person.'],
        ['Teams and on call', 'A team answers for its products and its members take turns, with stand‑ins for holidays.'],
        ['Escalation', 'Up to five steps when nobody answers. An alert can be handed over to another department with a reason.'],
        ['Deadlines', 'Your own times to acknowledge, assess and close, with a warning before each runs out.'],
        ['Flows', 'When this happens to an alert, do that: tell people, hand over, call a webhook, prepare a notice.'],
      ] },
      { id: 'fixing', name: 'Fixing', items: [
        ['Campaigns', 'The list of installations to update, with tasks, exceptions and a report. Closed as verified only with evidence.'],
        ['Gap planner', 'Picks the cheapest set of checks for the time you have, for one campaign or for the whole company.'],
        ['Patch strategies', 'Release the fix only in the newest channel, or in older ones too? Compare whom each way reaches, the hours and the time. A person decides.'],
        ['Jira', 'Create an issue from a task and read its status. A closed ticket closes nothing in Aftory.'],
      ] },
      { id: 'customers', name: 'Customers', items: [
        ['Answers to customer scans', 'Upload the list from a customer’s scanner: Excel, CSV, JSON or the text of an email. Every row gets an answer from your assessments, their versions and your SBOMs, to download as Excel or print.'],
        ['Notices', 'A draft with the affected recipients, approval, sending by email and history.'],
        ['Public advisories', 'CSAF 2.0 and a web page, signed with your own key.'],
        ['Customer view', 'A separate portal or an encrypted file. The customer never connects to your Aftory.'],
        ['Evidence pack', 'PDF, HTML, CSV or JSON for one customer, with every unknown result listed.'],
      ] },
      { id: 'cra', name: 'CRA', items: [
        ['Reporting deadlines', '24 hours, 72 hours and the final report, for exploited vulnerabilities and severe incidents.'],
        ['Material for the report', 'What you have on record and what is still missing. A person files the report.'],
      ] },
      { id: 'running', name: 'Running it', items: [
        ['Your server', 'Linux with Docker. Installs without internet access; backups and upgrades with one tool.'],
        ['Sign‑in and roles', 'Accounts in Aftory, your Windows domain or OpenID Connect provider, roles from its groups, separate organisations, a log of every action.'],
        ['Access to chosen products', 'A person can be limited to some products. Lists, search, reports, exports and alerts then leave out the rest.'],
        ['Invitations and mail', 'An invited person only sets a password. Invitations, alerts and notices can go out from your own mailbox.'],
        ['Pipelines', 'Azure DevOps and GitHub Actions through one API, and read‑only tokens for your scripts.'],
        ['AI', 'Off by default. Local or from your own provider: explains alerts and drafts notices, decides nothing.'],
        ['Your AI assistant', 'Ask about customers and vulnerabilities in the assistant you already use, such as Claude (MCP). Read‑only and off by default; you decide whether it sees names.'],
      ] },
    ],
    docs: 'Documentation on GitHub (Polish)',
  },
  pl: {
    title: 'Funkcje',
    description: 'Wszystko, co robi Aftory: wydania i SBOM, instalacje u klientów, dowody tego, co działa, monitoring podatności, kampanie poprawek, komunikaty do klientów i terminy CRA.',
    areas: [
      { id: 'releases', name: 'Wydania', items: [
        ['Rejestr wydań', 'Każdy build z sumą kontrolną. Dwa buildy z tym samym numerem wersji pozostają osobno.'],
        ['SBOM', 'CycloneDX (JSON, XML) oraz SPDX 2.2 i 2.3. Oryginalny plik można pobrać z powrotem.'],
        ['VEX', 'Import i eksport OpenVEX i CycloneDX VEX. Zaimportowane stwierdzenie czeka na zatwierdzenie.'],
        ['Koniec wsparcia', 'Daty wsparcia dla wydania i kanału oraz lista klientów, którym wsparcie minęło.'],
        ['Dokumentacja techniczna', 'Co wydanie już ma, a czego brakuje według załącznika VII CRA, i paczka ZIP do pobrania.'],
      ] },
      { id: 'installations', name: 'Instalacje', items: [
        ['Baza instalacji', 'Klienci, instalacje i serwery, każdy liczony osobno. Dodasz je ręcznie krok po kroku albo zaimportujesz z Excela, CSV, CRM lub ITSM.'],
        ['Wersja wpisana ręcznie', 'Dla serwera, którego nikt jeszcze nie zmierzył. Jest oznaczona jako niepotwierdzona i nigdy nie dowodzi poprawki.'],
        ['Raporty o instalacjach', 'Stan wszystkich instalacji na jednej stronie, także według harmonogramu.'],
        ['Nieznane buildy', 'Buildy widziane u klientów, które nie pasują do żadnego wydania, z listą różnych plików.'],
        ['Środowisko klientów', 'Wersje bazy, środowiska uruchomieniowego lub systemu u klienta: ze źródła, z pliku albo wpisane ręcznie, zawsze z oznaczeniem, skąd są.'],
        ['Gotowość na wydanie', 'Kto może przejść na nowe wydanie od razu, kto przez wydanie pośrednie, a kto musi najpierw zmienić środowisko. Do tego plan do przekazania klientowi; Aftory niczego samo nie aktualizuje.'],
      ] },
      { id: 'evidence', name: 'Dowody', items: [
        ['Biblioteki do aplikacji', '.NET, Java, Python, Node.js, PHP, Go, Rust, C i C++. Zgłaszają kod, który naprawdę został załadowany.'],
        ['Systemy', 'Linux, a dla .NET, C i C++ także Windows 11. Windows Server i IIS jeszcze niesprawdzone.'],
        ['Podłączenie projektu', 'Jeden program dodaje bibliotekę do projektu .NET lub Node.js (npm), rejestruje build i robi pierwszy pomiar. Każdą zmianę pokazuje, zanim się zgodzisz.'],
        ['Pomiar ręczny', 'Dla procesów .NET, uruchamiany jednorazowo przez uprawnioną osobę. Narzędzie i gotowe polecenie są na stronie instalacji.'],
        ['Podpisane raporty offline', 'Dla serwerów bez połączenia z Aftory.'],
        ['Ważność', 'Dowód traci ważność po czasie, który ustalisz. Powrót do starej wersji unieważnia go od razu.'],
      ] },
      { id: 'vulnerabilities', name: 'Podatności', items: [
        ['Monitoring', 'OSV, NVD i aktualizacje Microsoft porównywane z każdym SBOM na Twoim serwerze, a kolejność według CISA KEV i EPSS.'],
        ['Import ze skanerów', 'Dependency‑Track, Trivy, Grype, OSV‑Scanner i SARIF.'],
        ['Zgłoszenia z zewnątrz', 'Skrzynka dla badaczy i klientów, z własnymi terminami i gotowym plikiem security.txt.'],
        ['Czy biblioteka działa', 'U kogo pomiary pokazują załadowaną podatną bibliotekę, więc wiesz, do kogo dzwonić najpierw. Nigdy nie zmienia to stanu instalacji.'],
        ['Próba alarmowa', 'Gdyby dziś wyszła podatność w składniku: których klientów by dotknęła i czego jeszcze nikt nie wie.'],
        ['Znane problemy', 'Zwykłe błędy Twojego produktu, osobno od podatności: które wydania je mają, u których klientów działają i kto ma już poprawkę.'],
      ] },
      { id: 'alerting', name: 'Alertowanie', items: [
        ['Kanały', 'W aplikacji, e-mailem, SMS-em, przez Slacka, Teams albo webhook, z cichymi godzinami dla każdej osoby.'],
        ['Zespoły i dyżury', 'Zespół odpowiada za swoje produkty, a jego członkowie dyżurują na zmianę, z zastępstwami na urlop.'],
        ['Eskalacja', 'Do pięciu stopni, gdy nikt nie odpowiada. Alert można przekazać innemu działowi z powodem.'],
        ['Terminy', 'Własny czas na przyjęcie, ocenę i zamknięcie, z ostrzeżeniem, zanim minie.'],
        ['Przepływy', 'Gdy z alertem dzieje się to, zrób tamto: powiadom, przekaż, wywołaj webhook, przygotuj komunikat.'],
      ] },
      { id: 'fixing', name: 'Naprawa', items: [
        ['Kampanie', 'Lista instalacji do aktualizacji, z zadaniami, wyjątkami i raportem. Zamknięcie jako potwierdzone wymaga dowodów.'],
        ['Planer luk', 'Wybiera najtańszy zestaw sprawdzeń na czas, który masz, dla jednej kampanii albo dla całej firmy.'],
        ['Strategie poprawki', 'Wydać poprawkę tylko w najnowszym kanale czy także w starszych? Porównasz, do kogo dotrze każde rozwiązanie, ile to godzin i na kiedy. Decyduje człowiek.'],
        ['Jira', 'Zgłoszenie z zadania i odczyt jego statusu. Zamknięty ticket niczego w Aftory nie zamyka.'],
      ] },
      { id: 'customers', name: 'Klienci', items: [
        ['Odpowiedzi na skany klientów', 'Wgrywasz listę ze skanera klienta: Excel, CSV, JSON albo treść e‑maila. Każda pozycja dostaje odpowiedź z Twoich ocen, wersji u klienta i SBOM, do pobrania w Excelu albo do druku.'],
        ['Komunikaty', 'Szkic z listą odbiorców, zatwierdzenie, wysyłka e-mailem i historia.'],
        ['Komunikaty publiczne', 'CSAF 2.0 i strona internetowa, podpisane Twoim kluczem.'],
        ['Widok dla klienta', 'Osobny portal albo zaszyfrowany plik. Klient nigdy nie łączy się z Twoim Aftory.'],
        ['Pakiet dowodów', 'PDF, HTML, CSV lub JSON dla jednego klienta, z każdym nieznanym wynikiem.'],
      ] },
      { id: 'cra', name: 'CRA', items: [
        ['Terminy zgłoszeń', '24 godziny, 72 godziny i raport końcowy, dla wykorzystywanych podatności i poważnych incydentów.'],
        ['Materiał do zgłoszenia', 'Co masz już zapisane, a czego brakuje. Zgłoszenie składa człowiek.'],
      ] },
      { id: 'running', name: 'Utrzymanie', items: [
        ['Twój serwer', 'Linux z Dockerem. Instalacja bez internetu, kopie i aktualizacje jednym narzędziem.'],
        ['Logowanie i role', 'Konta w Aftory, domena Windows albo Twój dostawca OpenID Connect, role z jego grup, osobne organizacje, dziennik każdej operacji.'],
        ['Dostęp do wybranych produktów', 'Osobie można pokazać tylko część produktów. Listy, wyszukiwarka, raporty, eksporty i alerty pomijają wtedy resztę.'],
        ['Zaproszenia i poczta', 'Zaproszona osoba tylko ustawia hasło. Zaproszenia, alerty i komunikaty mogą wychodzić z Twojej skrzynki.'],
        ['Pipeline’y', 'Azure DevOps i GitHub Actions przez jedno API oraz tokeny tylko do odczytu dla skryptów.'],
        ['AI', 'Domyślnie wyłączone. Lokalne albo od Twojego dostawcy: objaśnia alerty i pisze szkice, o niczym nie decyduje.'],
        ['Twój asystent AI', 'Pytaj o klientów i podatności w asystencie, którego już używasz, na przykład w Claude (MCP). Tylko odczyt, domyślnie wyłączone; Ty decydujesz, czy widzi nazwy.'],
      ] },
    ],
    docs: 'Dokumentacja na GitHubie',
  },
};
