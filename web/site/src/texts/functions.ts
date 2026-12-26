// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What Aftory does today, area by area (docs/80). Only functions that are on main
// with tests belong here, with the limits a buyer should know.
import type { Lang } from '../i18n';

export type FunctionsText = { title: string; description: string; areas: { name: string; items: [string, string][] }[]; more: string; docs: string };

export const functions: Record<Lang, FunctionsText> = {
  en: {
    title: 'Features',
    description: 'Everything Aftory does: releases and SBOMs, installations at customers, evidence of what is running, vulnerability monitoring, fix campaigns, customer notices and CRA deadlines.',
    areas: [
      { name: 'Releases', items: [
        ['Release register', 'Every build with its checksum. Two builds with the same version number stay separate.'],
        ['SBOM', 'CycloneDX (JSON, XML) and SPDX 2.2 and 2.3. The original file can be downloaded again.'],
        ['VEX', 'Import and export of OpenVEX and CycloneDX VEX. An imported statement waits for approval.'],
        ['End of support', 'Support dates per release and channel, and a list of customers who are past them.'],
        ['Technical documentation', 'What a release has and what is missing, following annex VII of the CRA, and a ZIP to take away.'],
      ] },
      { name: 'Installations', items: [
        ['Installed base', 'Customers, installations and servers, each counted on its own. Import from CSV, a CRM or ITSM.'],
        ['Installation reports', 'State of all installations on one page, also on a schedule.'],
        ['Unknown builds', 'Builds seen at customers that match no release, with the files that differ.'],
      ] },
      { name: 'Evidence', items: [
        ['Libraries for your app', '.NET, Java, Python, Node.js, PHP, Go, Rust, C and C++. They report the code that was really loaded.'],
        ['Measurement by hand', 'For .NET processes, started once by an authorised person.'],
        ['Signed offline reports', 'For servers with no connection to Aftory.'],
        ['Expiry', 'Evidence loses its validity after a time you set. A rollback cancels it at once.'],
      ] },
      { name: 'Vulnerabilities', items: [
        ['Monitoring', 'OSV, NVD and Microsoft updates compared with every SBOM on your own server, with CISA KEV and EPSS for order.'],
        ['Import from scanners', 'Dependency‑Track, Trivy, Grype, OSV‑Scanner and SARIF.'],
        ['Reports from outside', 'An inbox for researchers and customers, with your own deadlines and a ready security.txt.'],
        ['Drill', 'Suppose a component has a vulnerability today: which customers it would touch and what nobody knows yet.'],
      ] },
      { name: 'Alerting', items: [
        ['Channels', 'In the app, by email, SMS, Slack, Teams or webhook, with quiet hours for each person.'],
        ['Teams and on call', 'A team answers for its products and its members take turns, with stand‑ins for holidays.'],
        ['Escalation', 'Up to five steps when nobody answers. An alert can be handed over to another department with a reason.'],
        ['Deadlines', 'Your own times to acknowledge, assess and close, with a warning before each runs out.'],
        ['Flows', 'When this happens to an alert, do that: tell people, hand over, call a webhook, prepare a notice.'],
      ] },
      { name: 'Fixing', items: [
        ['Campaigns', 'The list of installations to update, with tasks, exceptions and a report. Closed as verified only with evidence.'],
        ['Gap planner', 'Picks the cheapest set of checks for the time you have, for one campaign or for the whole company.'],
        ['Jira', 'Create an issue from a task and read its status. A closed ticket closes nothing in Aftory.'],
      ] },
      { name: 'Customers', items: [
        ['Notices', 'A draft with the affected recipients, approval, sending by email and history.'],
        ['Public advisories', 'CSAF 2.0 and a web page, signed with your own key.'],
        ['Customer view', 'A separate portal or an encrypted file. The customer never connects to your Aftory.'],
        ['Evidence pack', 'PDF, HTML, CSV or JSON for one customer, with every unknown result listed.'],
      ] },
      { name: 'CRA', items: [
        ['Reporting deadlines', '24 hours, 72 hours and the final report, for exploited vulnerabilities and severe incidents.'],
        ['Material for the report', 'What you have on record and what is still missing. A person files the report.'],
      ] },
      { name: 'Running it', items: [
        ['Your server', 'Linux with Docker. Installs without internet access; backups and upgrades with one tool.'],
        ['Sign‑in and roles', 'Accounts in Aftory, your Windows domain or OpenID Connect provider, roles from its groups, separate organisations, a log of every action.'],
        ['Pipelines', 'Azure DevOps and GitHub Actions through one API, and read‑only tokens for your scripts.'],
        ['AI', 'Off by default. Local or from your own provider: explains alerts and drafts notices, decides nothing.'],
      ] },
    ],
    more: 'Tested on Linux, the library for C and C++ also on Windows 11. Not tested yet on Windows Server or IIS, or with a live Jira, SMS gateway, Slack or Teams.',
    docs: 'Documentation in the repository (Polish)',
  },
  pl: {
    title: 'Funkcje',
    description: 'Wszystko, co robi Aftory: wydania i SBOM, instalacje u klientów, dowody tego, co działa, monitoring podatności, kampanie poprawek, komunikaty do klientów i terminy CRA.',
    areas: [
      { name: 'Wydania', items: [
        ['Rejestr wydań', 'Każdy build z sumą kontrolną. Dwa buildy z tym samym numerem wersji pozostają osobno.'],
        ['SBOM', 'CycloneDX (JSON, XML) oraz SPDX 2.2 i 2.3. Oryginalny plik można pobrać z powrotem.'],
        ['VEX', 'Import i eksport OpenVEX i CycloneDX VEX. Zaimportowane stwierdzenie czeka na zatwierdzenie.'],
        ['Koniec wsparcia', 'Daty wsparcia dla wydania i kanału oraz lista klientów, którym wsparcie minęło.'],
        ['Dokumentacja techniczna', 'Co wydanie już ma, a czego brakuje według załącznika VII CRA, i paczka ZIP do pobrania.'],
      ] },
      { name: 'Instalacje', items: [
        ['Baza instalacji', 'Klienci, instalacje i serwery, każdy liczony osobno. Import z CSV, CRM albo ITSM.'],
        ['Raporty o instalacjach', 'Stan wszystkich instalacji na jednej stronie, także według harmonogramu.'],
        ['Nieznane buildy', 'Buildy widziane u klientów, które nie pasują do żadnego wydania, z listą różnych plików.'],
      ] },
      { name: 'Dowody', items: [
        ['Biblioteki do aplikacji', '.NET, Java, Python, Node.js, PHP, Go, Rust, C i C++. Zgłaszają kod, który naprawdę został załadowany.'],
        ['Pomiar ręczny', 'Dla procesów .NET, uruchamiany jednorazowo przez uprawnioną osobę.'],
        ['Podpisane raporty offline', 'Dla serwerów bez połączenia z Aftory.'],
        ['Ważność', 'Dowód traci ważność po czasie, który ustalisz. Powrót do starej wersji unieważnia go od razu.'],
      ] },
      { name: 'Podatności', items: [
        ['Monitoring', 'OSV, NVD i aktualizacje Microsoft porównywane z każdym SBOM na Twoim serwerze, a kolejność według CISA KEV i EPSS.'],
        ['Import ze skanerów', 'Dependency‑Track, Trivy, Grype, OSV‑Scanner i SARIF.'],
        ['Zgłoszenia z zewnątrz', 'Skrzynka dla badaczy i klientów, z własnymi terminami i gotowym plikiem security.txt.'],
        ['Próba alarmowa', 'Gdyby dziś wyszła podatność w składniku: których klientów by dotknęła i czego jeszcze nikt nie wie.'],
      ] },
      { name: 'Alertowanie', items: [
        ['Kanały', 'W aplikacji, e-mailem, SMS-em, przez Slacka, Teams albo webhook, z cichymi godzinami dla każdej osoby.'],
        ['Zespoły i dyżury', 'Zespół odpowiada za swoje produkty, a jego członkowie dyżurują na zmianę, z zastępstwami na urlop.'],
        ['Eskalacja', 'Do pięciu stopni, gdy nikt nie odpowiada. Alert można przekazać innemu działowi z powodem.'],
        ['Terminy', 'Własny czas na przyjęcie, ocenę i zamknięcie, z ostrzeżeniem, zanim minie.'],
        ['Przepływy', 'Gdy z alertem dzieje się to, zrób tamto: powiadom, przekaż, wywołaj webhook, przygotuj komunikat.'],
      ] },
      { name: 'Naprawa', items: [
        ['Kampanie', 'Lista instalacji do aktualizacji, z zadaniami, wyjątkami i raportem. Zamknięcie jako potwierdzone wymaga dowodów.'],
        ['Planer luk', 'Wybiera najtańszy zestaw sprawdzeń na czas, który masz, dla jednej kampanii albo dla całej firmy.'],
        ['Jira', 'Zgłoszenie z zadania i odczyt jego statusu. Zamknięty ticket niczego w Aftory nie zamyka.'],
      ] },
      { name: 'Klienci', items: [
        ['Komunikaty', 'Szkic z listą odbiorców, zatwierdzenie, wysyłka e-mailem i historia.'],
        ['Komunikaty publiczne', 'CSAF 2.0 i strona internetowa, podpisane Twoim kluczem.'],
        ['Widok dla klienta', 'Osobny portal albo zaszyfrowany plik. Klient nigdy nie łączy się z Twoim Aftory.'],
        ['Pakiet dowodów', 'PDF, HTML, CSV lub JSON dla jednego klienta, z każdym nieznanym wynikiem.'],
      ] },
      { name: 'CRA', items: [
        ['Terminy zgłoszeń', '24 godziny, 72 godziny i raport końcowy, dla wykorzystywanych podatności i poważnych incydentów.'],
        ['Materiał do zgłoszenia', 'Co masz już zapisane, a czego brakuje. Zgłoszenie składa człowiek.'],
      ] },
      { name: 'Utrzymanie', items: [
        ['Twój serwer', 'Linux z Dockerem. Instalacja bez internetu, kopie i aktualizacje jednym narzędziem.'],
        ['Logowanie i role', 'Konta w Aftory, domena Windows albo Twój dostawca OpenID Connect, role z jego grup, osobne organizacje, dziennik każdej operacji.'],
        ['Pipeline’y', 'Azure DevOps i GitHub Actions przez jedno API oraz tokeny tylko do odczytu dla skryptów.'],
        ['AI', 'Domyślnie wyłączone. Lokalne albo od Twojego dostawcy: objaśnia alerty i pisze szkice, o niczym nie decyduje.'],
      ] },
    ],
    more: 'Sprawdzone na Linuksie, a biblioteka dla C i C++ także na Windows 11. Jeszcze niesprawdzone na Windows Server i IIS ani z prawdziwą Jirą, bramką SMS, Slackiem i Teams.',
    docs: 'Dokumentacja w repozytorium',
  },
};
