// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { InstallationState, Reason } from './demo/ledger';

export type Lang = 'en' | 'pl';

const en = {
  meta: {
    title: 'Aftory — Security doesn’t end at release',
    description:
      'Aftory connects releases, vulnerabilities, customer installations and runtime evidence, so B2B software vendors know what runs and can prove what’s fixed.',
  },
  skip: 'Skip to content',
  nav: { proof: 'Evidence', flow: 'How it works', planner: 'Gap Planner', faq: 'FAQ', license: 'License', label: 'Main' },
  langSwitch: { label: 'Language', other: 'Polski', otherShort: 'PL' },
  stage: 'Early stage · closed pilot in preparation',
  hero: {
    kicker: 'Product Security Operations',
    title: ['Security doesn’t', 'end at release.'],
    lead:
      'Aftory shows which release really runs at each customer installation and whether a fix is proven, not just shipped. Built for vendors of business software running on‑premise and in hybrid setups.',
    primary: 'Walk through a fix',
    secondary: 'What counts as proof',
    points: ['No permanent agent', 'No customer server passwords', 'Unknown stays unknown'],
  },
  ledger: {
    title: 'Fix rollout after release',
    vuln: 'DEMO-2026-0001 in Demo.Api',
    fixedIn: 'fixed in build 4.2.1+431',
    demo: 'Demo data',
    dayLabel: 'Days after the fix was published',
    day: (d: number) => (d === 0 ? 'Release day' : `Day ${d}`),
    customer: (x: string) => `Customer ${x}`,
    installation: 'Installation',
    status: 'Status',
    nodes: 'Nodes',
    scopeOpen: 'topology not confirmed',
    summary: 'Installations in scope',
    note: (d: number) =>
      ({
        0: 'The fix is published. Only Customer A and D have runtime evidence. Customer B has no source at all.',
        2: 'Downloads and a pipeline deployment arrive. None of them proves what is running.',
        5: 'Runtime manifests confirm the fixed build on several nodes. Customer A still waits for one node.',
        9: 'A rollback on one of Customer C’s nodes brings the vulnerable build back. The installation reopens.',
        40: 'Customer D’s evidence expired. Aftory shows it as stale instead of keeping an old “fixed”.',
      })[d] ?? '',
  },
  states: {
    affected: 'Affected',
    fixed: 'Fixed, verified',
    pending: 'Pending',
    stale: 'Stale',
    conflict: 'Conflict',
    unknown: 'Unknown',
    partial: 'Partial scope',
  } satisfies Record<InstallationState, string>,
  reasons: {
    runtimeVulnerable: 'runtime shows vulnerable build',
    runtimeFixed: 'runtime manifest matches fixed build',
    noSource: 'no evidence source',
    downloadOnly: 'downloaded only',
    deployNoRuntime: 'deployed, no runtime check yet',
    rollback: 'rollback after verification',
    expired: 'evidence expired',
    scopeUnconfirmed: 'topology not confirmed',
    declarationOnly: 'customer declaration only',
  } satisfies Record<Reason, string>,
  proof: {
    eyebrow: 'Evidence, not status',
    title: 'Published fix ≠ verified fix.',
    lead:
      'Most signals after a release say that something happened, not what is running. Aftory keeps them apart and shows the reason behind every state.',
    colSignal: 'Signal',
    colMeans: 'What it tells you',
    colConfirms: 'Can it confirm the fix?',
    rows: [
      ['Artifact download', 'Someone fetched the installer.', 'No'],
      ['Pipeline deployment', 'A deployment job finished.', 'No, it triggers re‑verification'],
      ['Customer declaration', 'A person says it was updated.', 'No, it is a hint or an exception'],
      ['Ticket closed', 'Work was marked done somewhere else.', 'No'],
      ['Offline report', 'A measurement was made elsewhere.', 'Only after its origin and method are verified'],
      ['Runtime manifest', 'The running process uses these exact artifacts.', 'Yes, from an authorised source within policy'],
    ] as [string, string, string][],
    afiTitle: 'No data is not “no impact”.',
    afiBody:
      'When an installation has no evidence, Aftory says unknown and tells you what is missing. It never fills gaps with a green badge.',
  },
  flow: {
    eyebrow: 'How it works',
    title: 'From a release to a closure you can defend.',
    lead: 'One model for products, releases, installations and nodes, independent of how you distribute your software.',
    steps: [
      {
        title: 'Register the release',
        body: 'Immutable release ID, artifact digests and a CycloneDX SBOM. Two builds with the same version label stay separate.',
        code: 'release build-431 · Demo.Api.dll sha256:c3a9…',
      },
      {
        title: 'Assess the vulnerability',
        body: 'Findings come from your SCA (Dependency‑Track first). A security manager approves the impact per release.',
        code: 'DEMO-2026-0001 · 4.2.0 affected · 4.2.1 fixed',
      },
      {
        title: 'Map the installed base',
        body: 'Customers, installations and nodes, imported from CSV with preview. Topology has a source, a date and an expiry.',
        code: 'Customer C · 2 nodes · scope confirmed 2026‑11‑20',
      },
      {
        title: 'Evaluate every node',
        body: 'Deterministic rules per node, then per installation. Conflicts, rollbacks and expired evidence are explicit.',
        code: 'c-api → affected · reason: rollback',
      },
      {
        title: 'Plan what to check',
        body: 'The Evidence Gap Planner picks the cheapest set of checks that covers the most gaps within your limits.',
        code: 'plan 50 min · 7/7 gaps · optimal',
      },
      {
        title: 'Run the campaign',
        body: 'Tasks, customer communication, exceptions and a report with evidence IDs. Closure only when the rules allow it.',
        code: 'campaign → verified closure blocked: 1 unknown',
      },
    ],
  },
  planner: {
    eyebrow: 'Evidence Gap Planner',
    title: 'Check less. Prove the same.',
    lead:
      'Seven gaps are open in this demo campaign. Change the time budget or forbid customer contact and see which checks the planner picks.',
    budget: 'Time budget',
    minutes: (m: number) => `${m} min`,
    contact: 'Customer contact allowed',
    gaps: 'Gaps covered',
    cost: 'Planned effort',
    mode: 'Solver',
    optimal: 'optimal',
    chosen: 'Selected checks',
    notChosen: 'Not selected',
    excluded: 'excluded: needs contact',
    uncovered: 'Still open',
    none: 'none',
    covers: (n: number) => `covers ${n} ${n === 1 ? 'gap' : 'gaps'}`,
    disclaimer:
      'Demo data. Costs are operator estimates, not measured savings. Approving a plan creates tasks; it never changes a security state.',
    actions: {
      monitoring: 'Read existing monitoring for 4 nodes',
      apiRead: 'Bulk read from customer API',
      topology: 'Confirm topology with customer',
      customerReport: 'Request runtime report from customer',
      manualCheck: 'Manual check with administrator',
      perNode: 'Check every node one by one',
    } as Record<string, string>,
    gapNames: {
      g1: 'a-app runtime',
      g2: 'a-api runtime',
      g3: 'c-app runtime',
      g4: 'c-api runtime',
      g5: 'd-app freshness',
      g6: 'Customer C topology',
      g7: 'b-app release mapping',
    } as Record<string, string>,
  },
  roles: {
    eyebrow: 'For the whole team',
    title: 'One picture, four questions.',
    colRole: 'Role',
    colQuestion: 'The question',
    colAnswer: 'What Aftory gives',
    rows: [
      ['Product Security', 'Which releases and customers does this vulnerability affect?', 'Approved assessments per release and an impact list that counts unknowns.'],
      ['DevOps / Release', 'Which build contains the fix and where did it land?', 'Immutable release identity, manifests and deployment events kept separate from runtime.'],
      ['Support / Implementation', 'Whom do we contact first, and how?', 'Campaign tasks, communication log and a verification plan.'],
      ['Management', 'Where are we really, and can we show it?', 'A report with scope, evidence IDs, exceptions and the time of each snapshot.'],
    ] as [string, string, string][],
  },
  fit: {
    eyebrow: 'Fits your setup',
    title: 'Works with what you already run.',
    lead:
      'Aftory is not a scanner, a distribution system or an EDR. It sits between them and keeps the evidence straight.',
    mvp: 'Planned for the first pilot',
    later: 'Later',
    mvpItems: [
      'CycloneDX JSON SBOM import',
      'Dependency‑Track findings',
      'Azure DevOps event contract (SBOM, manifest, deployment)',
      'Runtime measurement for Windows / .NET without a permanent agent',
      'CSV import of customers, installations and nodes',
      'Authenticated ingest API',
    ],
    laterItems: ['SPDX and VEX', 'Jira synchronisation', 'Signed offline reports', 'CRM / ITSM sync'],
    never: 'Never in scope: remote command execution, storing customer passwords, automatic patching.',
  },
  faq: {
    eyebrow: 'Questions',
    title: 'Straight answers.',
    items: [
      ['Is Aftory a vulnerability scanner?', 'No. It imports findings from your SCA tool and connects them to releases, installations and evidence. Dependency‑Track is the first planned source.'],
      ['Do I need to install an agent at my customers?', 'No permanent agent. Evidence comes from existing monitoring, an on‑demand measurement started by an authorised operator, or your pipelines. Where there is no access, the state stays unknown.'],
      ['What counts as proof that a fix is in place?', 'An observation of the running process with a manifest of the relevant artifacts, from an authorised source, within its validity window. Downloads, deployments, declarations and closed tickets do not count.'],
      ['Does Aftory make us CRA compliant?', 'No. It can help you organise evidence about fixes in the field, but it is not a certification and gives no legal guarantee of compliance.'],
      ['Is it available today?', 'Not yet. Aftory is in an early stage and a closed pilot is being prepared. Everything shown on this page uses clearly marked demo data.'],
      ['Is it open source?', 'No. The source is available under the PolyForm Noncommercial License 1.0.0. Commercial use outside that license needs a separate paid license.'],
    ] as [string, string][],
  },
  license: {
    eyebrow: 'License',
    title: 'Source‑available. Free where PolyForm allows it.',
    body:
      'Aftory is licensed under PolyForm Noncommercial 1.0.0. Noncommercial use and use by the organisations named in its Noncommercial Organizations clause are free. Typical commercial use, including self‑hosting inside a company, needs a separate paid license. Prices are not set yet.',
    free: 'Free under PolyForm',
    freeItems: ['Personal study and hobby projects', 'Noncommercial research and testing', 'Charities, education, public research, public safety and health, environmental and government institutions'],
    paid: 'Separate commercial license',
    paidItems: ['Internal product security at a commercial vendor', 'Sole traders and contractors in commercial work', 'Services delivered to customers'],
    note: 'Hosting, infrastructure and contractual support are not included in the free license. This is a summary; the license text prevails.',
  },
  footer: {
    tagline: 'Know what runs. Prove what’s fixed.',
    status: 'Early stage. No downloads or public sign‑ups yet.',
    license: 'PolyForm Noncommercial 1.0.0',
    demo: 'All product views on this page use demo data.',
    top: 'Back to top',
  },
};

export type Copy = typeof en;

const pl: Copy = {
  meta: {
    title: 'Aftory — Bezpieczeństwo nie kończy się na wydaniu',
    description:
      'Aftory łączy wydania, podatności, instalacje klientów i dowody z runtime, aby producenci oprogramowania B2B wiedzieli, co działa, i mogli potwierdzić, co naprawiono.',
  },
  skip: 'Przejdź do treści',
  nav: { proof: 'Dowody', flow: 'Jak to działa', planner: 'Gap Planner', faq: 'FAQ', license: 'Licencja', label: 'Główna' },
  langSwitch: { label: 'Język', other: 'English', otherShort: 'EN' },
  stage: 'Wczesny etap · przygotowujemy zamknięty pilotaż',
  hero: {
    kicker: 'Product Security Operations',
    title: ['Bezpieczeństwo nie kończy', 'się na wydaniu.'],
    lead:
      'Aftory pokazuje, które wydanie naprawdę działa w każdej instalacji klienta i czy poprawka jest potwierdzona, a nie tylko opublikowana. Dla producentów oprogramowania biznesowego działającego on‑premise i hybrydowo.',
    primary: 'Prześledź poprawkę',
    secondary: 'Co jest dowodem',
    points: ['Bez stałego agenta', 'Bez haseł do serwerów klientów', 'Nieznane zostaje nieznane'],
  },
  ledger: {
    title: 'Wdrażanie poprawki po wydaniu',
    vuln: 'DEMO-2026-0001 w Demo.Api',
    fixedIn: 'poprawione w buildzie 4.2.1+431',
    demo: 'Dane demonstracyjne',
    dayLabel: 'Dni od publikacji poprawki',
    day: (d: number) => (d === 0 ? 'Dzień wydania' : `Dzień ${d}`),
    customer: (x: string) => `Klient ${x}`,
    installation: 'Instalacja',
    status: 'Stan',
    nodes: 'Węzły',
    scopeOpen: 'topologia niepotwierdzona',
    summary: 'Instalacje w zakresie',
    note: (d: number) =>
      ({
        0: 'Poprawka opublikowana. Dowody z runtime mają tylko klienci A i D. Klient B nie ma żadnego źródła.',
        2: 'Pojawiają się pobrania i wdrożenie z pipeline’u. Żadne z nich nie dowodzi, co faktycznie działa.',
        5: 'Manifesty runtime potwierdzają poprawiony build na kilku węzłach. Klient A czeka jeszcze na jeden węzeł.',
        9: 'Rollback na jednym z węzłów klienta C przywraca podatny build. Instalacja znów jest podatna.',
        40: 'Dowód klienta D wygasł. Aftory pokazuje go jako nieaktualny, zamiast trzymać stare „naprawione”.',
      })[d] ?? '',
  },
  states: {
    affected: 'Podatna',
    fixed: 'Naprawiona, potwierdzona',
    pending: 'Oczekuje',
    stale: 'Nieaktualna',
    conflict: 'Konflikt',
    unknown: 'Nieznana',
    partial: 'Niepełny zakres',
  },
  reasons: {
    runtimeVulnerable: 'runtime pokazuje podatny build',
    runtimeFixed: 'manifest runtime zgodny z poprawką',
    noSource: 'brak źródła dowodów',
    downloadOnly: 'tylko pobranie',
    deployNoRuntime: 'wdrożone, brak pomiaru runtime',
    rollback: 'rollback po weryfikacji',
    expired: 'dowód wygasł',
    scopeUnconfirmed: 'topologia niepotwierdzona',
    declarationOnly: 'tylko deklaracja klienta',
  },
  proof: {
    eyebrow: 'Dowody, nie statusy',
    title: 'Opublikowana poprawka ≠ potwierdzona poprawka.',
    lead:
      'Większość sygnałów po wydaniu mówi, że coś się wydarzyło, a nie co działa. Aftory trzyma je osobno i przy każdym stanie pokazuje przyczynę.',
    colSignal: 'Sygnał',
    colMeans: 'Co mówi',
    colConfirms: 'Czy potwierdza poprawkę?',
    rows: [
      ['Pobranie artefaktu', 'Ktoś pobrał instalator.', 'Nie'],
      ['Wdrożenie z pipeline’u', 'Zadanie wdrożenia się zakończyło.', 'Nie, uruchamia ponowną weryfikację'],
      ['Deklaracja klienta', 'Ktoś mówi, że zaktualizował.', 'Nie, to wskazówka lub wyjątek'],
      ['Zamknięty ticket', 'Praca oznaczona jako wykonana gdzie indziej.', 'Nie'],
      ['Raport offline', 'Pomiar wykonano poza systemem.', 'Dopiero po weryfikacji pochodzenia i metody'],
      ['Manifest runtime', 'Działający proces używa dokładnie tych artefaktów.', 'Tak, z autoryzowanego źródła i zgodnie z polityką'],
    ],
    afiTitle: 'Brak danych to nie „brak wpływu”.',
    afiBody:
      'Gdy instalacja nie ma dowodów, Aftory mówi „nieznana” i wskazuje, czego brakuje. Nigdy nie zasłania luki zielonym znaczkiem.',
  },
  flow: {
    eyebrow: 'Jak to działa',
    title: 'Od wydania do zamknięcia, którego da się bronić.',
    lead: 'Jeden model produktów, wydań, instalacji i węzłów, niezależny od tego, jak dystrybuujesz oprogramowanie.',
    steps: [
      {
        title: 'Zarejestruj wydanie',
        body: 'Niezmienne ID wydania, digesty artefaktów i SBOM CycloneDX. Dwa buildy z tą samą etykietą wersji pozostają osobne.',
        code: 'release build-431 · Demo.Api.dll sha256:c3a9…',
      },
      {
        title: 'Oceń podatność',
        body: 'Ustalenia pochodzą z Twojego SCA (najpierw Dependency‑Track). Security Manager zatwierdza wpływ dla każdego wydania.',
        code: 'DEMO-2026-0001 · 4.2.0 affected · 4.2.1 fixed',
      },
      {
        title: 'Zmapuj instalacje',
        body: 'Klienci, instalacje i węzły z importu CSV z podglądem. Topologia ma źródło, datę i termin ważności.',
        code: 'Klient C · 2 węzły · zakres potwierdzony 2026‑11‑20',
      },
      {
        title: 'Oceń każdy węzeł',
        body: 'Deterministyczne reguły dla węzła, potem dla instalacji. Konflikty, rollbacki i wygasłe dowody są jawne.',
        code: 'c-api → affected · powód: rollback',
      },
      {
        title: 'Zaplanuj kontrole',
        body: 'Evidence Gap Planner dobiera najtańszy zestaw kontroli, który pokrywa najwięcej luk w Twoich ograniczeniach.',
        code: 'plan 50 min · 7/7 luk · optimal',
      },
      {
        title: 'Poprowadź kampanię',
        body: 'Zadania, komunikacja z klientem, wyjątki i raport z identyfikatorami dowodów. Zamknięcie tylko, gdy pozwalają na to reguły.',
        code: 'kampania → verified closure zablokowane: 1 nieznana',
      },
    ],
  },
  planner: {
    eyebrow: 'Evidence Gap Planner',
    title: 'Sprawdzaj mniej. Dowodź tak samo.',
    lead:
      'W tej demonstracyjnej kampanii otwartych jest siedem luk. Zmień budżet czasu albo zablokuj kontakt z klientem i zobacz, jakie kontrole wybierze planer.',
    budget: 'Budżet czasu',
    minutes: (m: number) => `${m} min`,
    contact: 'Kontakt z klientem dozwolony',
    gaps: 'Pokryte luki',
    cost: 'Planowany nakład',
    mode: 'Solver',
    optimal: 'optimal',
    chosen: 'Wybrane kontrole',
    notChosen: 'Niewybrane',
    excluded: 'wykluczone: wymaga kontaktu',
    uncovered: 'Nadal otwarte',
    none: 'brak',
    covers: (n: number) => `pokrywa ${n} ${n === 1 ? 'lukę' : n < 5 ? 'luki' : 'luk'}`,
    disclaimer:
      'Dane demonstracyjne. Koszty to szacunki operatora, nie zmierzone oszczędności. Zatwierdzenie planu tworzy zadania i nigdy nie zmienia stanu bezpieczeństwa.',
    actions: {
      monitoring: 'Odczyt istniejącego monitoringu dla 4 węzłów',
      apiRead: 'Zbiorczy odczyt z API klienta',
      topology: 'Potwierdzenie topologii z klientem',
      customerReport: 'Raport runtime od klienta',
      manualCheck: 'Ręczna kontrola z administratorem',
      perNode: 'Kontrola każdego węzła osobno',
    },
    gapNames: {
      g1: 'runtime a-app',
      g2: 'runtime a-api',
      g3: 'runtime c-app',
      g4: 'runtime c-api',
      g5: 'aktualność d-app',
      g6: 'topologia klienta C',
      g7: 'mapowanie wydania b-app',
    },
  },
  roles: {
    eyebrow: 'Dla całego zespołu',
    title: 'Jeden obraz, cztery pytania.',
    colRole: 'Rola',
    colQuestion: 'Pytanie',
    colAnswer: 'Co daje Aftory',
    rows: [
      ['Product Security', 'Których wydań i klientów dotyczy ta podatność?', 'Zatwierdzone oceny dla wydań i lista wpływu, która liczy także nieznane.'],
      ['DevOps / Release', 'Który build zawiera poprawkę i gdzie trafił?', 'Niezmienna tożsamość wydania, manifesty i zdarzenia wdrożeń oddzielone od runtime.'],
      ['Support / Wdrożenia', 'Z kim kontaktujemy się najpierw i jak?', 'Zadania kampanii, rejestr komunikacji i plan weryfikacji.'],
      ['Kierownictwo', 'Gdzie naprawdę jesteśmy i czy możemy to pokazać?', 'Raport z zakresem, identyfikatorami dowodów, wyjątkami i czasem każdej migawki.'],
    ],
  },
  fit: {
    eyebrow: 'Pasuje do Twojego środowiska',
    title: 'Działa z tym, czego już używasz.',
    lead:
      'Aftory nie jest skanerem, systemem dystrybucji ani EDR. Działa pomiędzy nimi i pilnuje porządku w dowodach.',
    mvp: 'Planowane na pierwszy pilotaż',
    later: 'Później',
    mvpItems: [
      'Import SBOM CycloneDX JSON',
      'Ustalenia z Dependency‑Track',
      'Kontrakt zdarzeń Azure DevOps (SBOM, manifest, wdrożenie)',
      'Pomiar runtime Windows / .NET bez stałego agenta',
      'Import CSV klientów, instalacji i węzłów',
      'Uwierzytelnione API ingest',
    ],
    laterItems: ['SPDX i VEX', 'Synchronizacja z Jira', 'Podpisane raporty offline', 'Synchronizacja CRM / ITSM'],
    never: 'Nigdy w zakresie: zdalne wykonywanie poleceń, przechowywanie haseł klientów, automatyczne łatanie.',
  },
  faq: {
    eyebrow: 'Pytania',
    title: 'Konkretne odpowiedzi.',
    items: [
      ['Czy Aftory jest skanerem podatności?', 'Nie. Importuje ustalenia z Twojego narzędzia SCA i łączy je z wydaniami, instalacjami i dowodami. Pierwszym planowanym źródłem jest Dependency‑Track.'],
      ['Czy muszę instalować agenta u klientów?', 'Nie ma stałego agenta. Dowody pochodzą z istniejącego monitoringu, pomiaru na żądanie uruchamianego przez uprawnionego operatora albo z Twoich pipeline’ów. Gdy nie ma dostępu, stan pozostaje nieznany.'],
      ['Co jest dowodem, że poprawka działa?', 'Obserwacja uruchomionego procesu z manifestem istotnych artefaktów, z autoryzowanego źródła i w okresie ważności. Pobrania, wdrożenia, deklaracje i zamknięte tickety się nie liczą.'],
      ['Czy Aftory zapewnia zgodność z CRA?', 'Nie. Pomaga uporządkować dowody wdrożenia poprawek u klientów, ale nie jest certyfikacją i nie daje prawnej gwarancji zgodności.'],
      ['Czy produkt jest już dostępny?', 'Jeszcze nie. Aftory jest na wczesnym etapie, przygotowujemy zamknięty pilotaż. Wszystkie widoki na tej stronie używają wyraźnie oznaczonych danych demonstracyjnych.'],
      ['Czy to open source?', 'Nie. Kod jest dostępny na licencji PolyForm Noncommercial 1.0.0. Użytek komercyjny poza tą licencją wymaga odrębnej, odpłatnej licencji.'],
    ],
  },
  license: {
    eyebrow: 'Licencja',
    title: 'Kod dostępny. Bezpłatnie tam, gdzie pozwala PolyForm.',
    body:
      'Aftory jest objęte licencją PolyForm Noncommercial 1.0.0. Użytek niekomercyjny oraz użycie przez organizacje wymienione w klauzuli Noncommercial Organizations są bezpłatne. Typowy użytek komercyjny, także self‑hosting w firmie, wymaga odrębnej, odpłatnej licencji. Cennik nie jest jeszcze ustalony.',
    free: 'Bezpłatnie w ramach PolyForm',
    freeItems: ['Nauka własna i projekty hobbystyczne', 'Niekomercyjne badania i testy', 'Organizacje charytatywne, edukacyjne, publiczne badawcze, bezpieczeństwa publicznego i zdrowia, ochrony środowiska oraz instytucje rządowe'],
    paid: 'Odrębna licencja komercyjna',
    paidItems: ['Wewnętrzne bezpieczeństwo produktów w komercyjnej firmie', 'JDG i kontraktorzy w działalności komercyjnej', 'Usługi świadczone klientom'],
    note: 'Bezpłatna licencja nie obejmuje hostingu, infrastruktury ani umownego wsparcia. To skrót; rozstrzyga tekst licencji.',
  },
  footer: {
    tagline: 'Wiedz, co działa. Potwierdź, co naprawiono.',
    status: 'Wczesny etap. Brak pobrań i publicznych zapisów.',
    license: 'PolyForm Noncommercial 1.0.0',
    demo: 'Wszystkie widoki produktu na tej stronie używają danych demonstracyjnych.',
    top: 'Na górę',
  },
};

export const copy: Record<Lang, Copy> = { en, pl };

export function detectLang(): Lang {
  try {
    const fromUrl = new URLSearchParams(window.location.search).get('lang');
    if (fromUrl === 'pl' || fromUrl === 'en') return fromUrl;
    const saved = window.localStorage.getItem('aftory-lang');
    if (saved === 'pl' || saved === 'en') return saved;
  } catch {
    /* storage may be unavailable */
  }
  return navigator.language?.toLowerCase().startsWith('pl') ? 'pl' : 'en';
}

export function saveLang(lang: Lang): void {
  try {
    window.localStorage.setItem('aftory-lang', lang);
  } catch {
    /* ignore */
  }
}
