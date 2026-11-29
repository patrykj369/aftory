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
  nav: { story: 'How it works', features: 'Product', planner: 'Gap Planner', faq: 'FAQ', license: 'License', label: 'Main', cta: 'See it move' },
  langSwitch: { label: 'Language', other: 'Polski', otherShort: 'PL' },
  hero: {
    badge: 'Early stage',
    badgeText: 'closed pilot in preparation',
    title: ['Security doesn’t', 'end at release.'],
    lead: 'Aftory shows which build really runs at every customer installation, and whether a fix is proven or just shipped.',
    primary: 'See how it works',
    secondary: 'Try the planner',
    points: ['No permanent agent', 'No customer passwords', 'Unknown stays unknown'],
    chips: [
      ['fixed', 'a-app', 'runtime manifest · 4.2.1'],
      ['unknown', 'b-app', 'downloaded only'],
      ['affected', 'c-api', 'rollback to 4.2.0'],
      ['pending', 'a-api', 'deployed, not measured'],
    ] as [string, string, string][],
  },
  app: {
    demo: 'Demo data',
    nav: ['Overview', 'Products', 'Installations', 'Vulnerabilities', 'Campaigns', 'Evidence', 'Gap Planner'],
    org: 'Demo Vendor',
    campaign: 'Campaign',
    vuln: 'DEMO-2026-0001 · Demo.Api',
    target: 'target 4.2.1+431',
    kpis: ['Installations', 'Verified fixed', 'Still affected', 'Unknown'],
    table: ['Installation', 'Status', 'Why'],
    feed: 'Evidence stream',
    customer: (x: string) => `Customer ${x}`,
    day: (d: number) => (d === 0 ? 'release day' : `day ${d}`),
    events: [
      ['download', 'b-app', 'Installer downloaded', 'not proof'],
      ['pipeline', 'a-app', 'Deployment finished', 're‑verify'],
      ['runtime', 'a-app', 'Runtime manifest 4.2.1', 'accepted'],
      ['runtime', 'c-app', 'Runtime manifest 4.2.1', 'accepted'],
      ['change', 'c-api', 'Rollback to 4.2.0', 'invalidates'],
      ['manual', 'd-app', '“We updated”', 'hint only'],
      ['expiry', 'd-app', 'Evidence TTL passed', 'stale'],
    ] as [string, string, string, string][],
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
    runtimeFixed: 'runtime manifest matches fix',
    noSource: 'no evidence source',
    downloadOnly: 'downloaded only',
    deployNoRuntime: 'deployed, not measured',
    rollback: 'rollback after verification',
    expired: 'evidence expired',
    scopeUnconfirmed: 'topology not confirmed',
    declarationOnly: 'declaration only',
  } satisfies Record<Reason, string>,
  marquee: 'Built around what vendors already run',
  story: {
    eyebrow: 'After the release',
    title: 'Watch one installation after a fix ships.',
    steps: [
      { tag: 'Download', title: 'Someone downloads the fix.', body: 'Nice. It proves nothing about what is running. Every node stays unknown.' },
      { tag: 'Deploy', title: 'The pipeline says “deployed”.', body: 'Aftory records the change and asks for a fresh runtime check. Nodes move to pending, not fixed.' },
      { tag: 'Runtime', title: 'A runtime manifest arrives.', body: 'The running process matches the fixed build’s artifacts, from an authorised source. Those nodes are verified.' },
      { tag: 'Rollback', title: 'One node rolls back.', body: 'Earlier evidence is invalidated. The installation is affected again and the campaign reopens.' },
      { tag: 'Expiry', title: 'Evidence gets old.', body: 'When its validity ends, “fixed” turns into stale. No green badge outlives its proof.' },
    ],
    installation: 'Customer C',
    dayLabel: 'Day after release',
    flow: {
      title: 'Customer C · release 4.2.1',
      claimed: 'Ticket says',
      evidence: 'Evidence says',
      claim: 'Fix shipped',
      checking: 'checking evidence…',
      stages: ['Release', 'Download', 'Deploy', 'Runtime', 'Validity'],
      notes: ['installer downloaded', 'pipeline: deployed', 'manifest matches 4.2.1', 'rolled back to 4.2.0', 'evidence TTL passed'],
    },
    nodes: ['app-01', 'api-01', 'worker-01'],
    source: 'Evidence',
    result: 'Installation',
  },
  statement: ['Published', 'fix', '≠', 'verified', 'fix.'],
  statementSub: 'Most signals after a release tell you that something happened. Aftory keeps them apart from proof and shows the reason behind every state.',
  features: {
    eyebrow: 'The product',
    title: 'Everything between “we shipped a fix” and “it runs everywhere”.',
    cards: [
      { tag: 'Release Registry', title: 'Same version. Different build.', body: 'Immutable release IDs, artifact digests and CycloneDX SBOMs. Two builds labelled 4.2.1 never merge.' },
      { tag: 'Evidence Engine', title: 'Every state has a reason.', body: 'Source, method, observed and received time, validity and conflicts. Append‑only, explainable.' },
      { tag: 'Installed Base', title: 'Nodes, not just customers.', body: 'Customers, installations and nodes with confirmed topology. A missing node is never covered by its neighbour.' },
      { tag: 'Gap Planner', title: 'Fewer checks, same rigour.', body: 'Picks the cheapest set of checks that covers the most gaps within your time and contact limits.' },
      { tag: 'Campaigns', title: 'Close only what is proven.', body: 'Tasks, customer communication, exceptions and reports with evidence IDs. Verified closure is blocked by any unknown.' },
      { tag: 'Agent‑optional', title: 'Nothing to install at customers.', body: 'Existing monitoring, on‑demand measurement or your pipelines. No remote execution, no stored passwords.' },
    ],
  },
  planner: {
    eyebrow: 'Evidence Gap Planner',
    title: 'Check less. Prove the same.',
    lead: 'Seven gaps are open in this demo campaign. Change the budget or forbid customer contact and watch the plan change.',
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
    none: 'none, every gap has a check',
    covers: (n: number) => `covers ${n} ${n === 1 ? 'gap' : 'gaps'}`,
    disclaimer: 'Demo data. Costs are operator estimates, not measured savings. Approving a plan creates tasks; it never changes a security state.',
    actions: {
      monitoring: 'Read existing monitoring for 4 nodes',
      apiRead: 'Bulk read from customer API',
      topology: 'Confirm topology with customer',
      customerReport: 'Request runtime report from customer',
      manualCheck: 'Manual check with administrator',
      perNode: 'Check every node one by one',
    } as Record<string, string>,
    gapNames: {
      g1: 'a-app runtime', g2: 'a-api runtime', g3: 'c-app runtime', g4: 'c-api runtime',
      g5: 'd-app freshness', g6: 'Customer C topology', g7: 'b-app release mapping',
    } as Record<string, string>,
  },
  roles: {
    eyebrow: 'For the whole team',
    title: 'One picture. Four people stop guessing.',
    cards: [
      { role: 'Product Security', q: 'Which releases and customers does this hit?', a: 'Approved assessments per release and an impact list that counts unknowns instead of hiding them.' },
      { role: 'DevOps / Release', q: 'Which build has the fix, and where did it land?', a: 'Immutable release identity, manifests and deployment events, kept separate from runtime proof.' },
      { role: 'Support', q: 'Whom do we call first?', a: 'Campaign tasks, a communication log and a verification plan that respects who may be contacted.' },
      { role: 'Management', q: 'Where are we, really?', a: 'A report with scope, evidence IDs, exceptions and the exact time of each snapshot.' },
    ],
  },
  scope: {
    mvp: 'Planned for the first pilot',
    mvpItems: ['CycloneDX JSON', 'Dependency‑Track', 'Azure DevOps events', 'Windows / .NET runtime check', 'CSV import', 'Ingest API'],
    later: 'Later',
    laterItems: ['SPDX, VEX', 'Jira', 'Signed offline reports', 'CRM / ITSM'],
    never: 'Never: remote command execution, stored customer passwords, automatic patching.',
  },
  faq: {
    eyebrow: 'Questions',
    title: 'Straight answers.',
    items: [
      ['Is Aftory a vulnerability scanner?', 'No. It imports findings from your SCA tool and connects them to releases, installations and evidence. Dependency‑Track is the first planned source.'],
      ['Do I need to install an agent at my customers?', 'No permanent agent. Evidence comes from existing monitoring, an on‑demand measurement started by an authorised operator, or your pipelines. Where there is no access, the state stays unknown.'],
      ['What counts as proof that a fix is in place?', 'An observation of the running process with a manifest of the relevant artifacts, from an authorised source, within its validity window. Downloads, deployments, declarations and closed tickets do not count.'],
      ['Does Aftory make us CRA compliant?', 'No. It helps you organise evidence about fixes in the field, but it is not a certification and gives no legal guarantee of compliance.'],
      ['Is it available today?', 'Not yet. Aftory is at an early stage and a closed pilot is being prepared. Every product view on this page uses clearly marked demo data.'],
      ['Is it open source?', 'No. The source is available under the PolyForm Noncommercial License 1.0.0. Commercial use outside that license needs a separate paid license.'],
    ] as [string, string][],
  },
  license: {
    eyebrow: 'License',
    title: 'Source‑available. Free where PolyForm allows it.',
    body: 'Aftory is licensed under PolyForm Noncommercial 1.0.0. Noncommercial use and use by the organisations named in its Noncommercial Organizations clause are free. Typical commercial use, including self‑hosting inside a company, needs a separate paid license. Prices are not set yet.',
    free: 'Free under PolyForm',
    freeItems: ['Personal study and hobby projects', 'Noncommercial research and testing', 'Charities, education, public research, public safety and health, environmental and government institutions'],
    paid: 'Separate commercial license',
    paidItems: ['Internal product security at a commercial vendor', 'Sole traders and contractors in commercial work', 'Services delivered to customers'],
    note: 'Hosting, infrastructure and contractual support are not included in the free license. This is a summary; the license text prevails.',
  },
  final: {
    title: ['Know what runs.', 'Prove what’s fixed.'],
    body: 'Aftory is preparing a closed pilot. Everything on this page is demo data, and we would rather show an unknown than a fake green.',
    primary: 'Back to the story',
    secondary: 'Read the FAQ',
    hint: 'Move your cursor. They are watching your release.',
  },
  footer: {
    tagline: 'Security doesn’t end at release.',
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
  nav: { story: 'Jak to działa', features: 'Produkt', planner: 'Gap Planner', faq: 'FAQ', license: 'Licencja', label: 'Główna', cta: 'Zobacz w ruchu' },
  langSwitch: { label: 'Język', other: 'English', otherShort: 'EN' },
  hero: {
    badge: 'Wczesny etap',
    badgeText: 'przygotowujemy zamknięty pilotaż',
    title: ['Bezpieczeństwo', 'nie kończy się', 'na wydaniu.'],
    lead: 'Aftory pokazuje, który build naprawdę działa w każdej instalacji klienta i czy poprawka jest potwierdzona, czy tylko wysłana.',
    primary: 'Zobacz, jak to działa',
    secondary: 'Wypróbuj planer',
    points: ['Bez stałego agenta', 'Bez haseł klientów', 'Nieznane zostaje nieznane'],
    chips: [
      ['fixed', 'a-app', 'manifest runtime · 4.2.1'],
      ['unknown', 'b-app', 'tylko pobranie'],
      ['affected', 'c-api', 'rollback do 4.2.0'],
      ['pending', 'a-api', 'wdrożone, bez pomiaru'],
    ],
  },
  app: {
    demo: 'Dane demo',
    nav: ['Przegląd', 'Produkty', 'Instalacje', 'Podatności', 'Kampanie', 'Dowody', 'Gap Planner'],
    org: 'Demo Vendor',
    campaign: 'Kampania',
    vuln: 'DEMO-2026-0001 · Demo.Api',
    target: 'cel 4.2.1+431',
    kpis: ['Instalacje', 'Naprawione, potw.', 'Nadal podatne', 'Nieznane'],
    table: ['Instalacja', 'Stan', 'Dlaczego'],
    feed: 'Strumień dowodów',
    customer: (x: string) => `Klient ${x}`,
    day: (d: number) => (d === 0 ? 'dzień wydania' : `dzień ${d}`),
    events: [
      ['download', 'b-app', 'Pobrano instalator', 'to nie dowód'],
      ['pipeline', 'a-app', 'Wdrożenie zakończone', 'ponów pomiar'],
      ['runtime', 'a-app', 'Manifest runtime 4.2.1', 'przyjęty'],
      ['runtime', 'c-app', 'Manifest runtime 4.2.1', 'przyjęty'],
      ['change', 'c-api', 'Rollback do 4.2.0', 'unieważnia'],
      ['manual', 'd-app', '„Zaktualizowaliśmy”', 'tylko wskazówka'],
      ['expiry', 'd-app', 'Minął TTL dowodu', 'nieaktualny'],
    ],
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
    deployNoRuntime: 'wdrożone, bez pomiaru',
    rollback: 'rollback po weryfikacji',
    expired: 'dowód wygasł',
    scopeUnconfirmed: 'topologia niepotwierdzona',
    declarationOnly: 'tylko deklaracja',
  },
  marquee: 'Zbudowane wokół narzędzi, których już używasz',
  story: {
    eyebrow: 'Po wydaniu',
    title: 'Zobacz jedną instalację po wysłaniu poprawki.',
    steps: [
      { tag: 'Pobranie', title: 'Ktoś pobiera poprawkę.', body: 'Fajnie. Tylko że to nic nie mówi o tym, co działa. Każdy węzeł zostaje nieznany.' },
      { tag: 'Deploy', title: 'Pipeline mówi „wdrożone”.', body: 'Aftory zapisuje zmianę i prosi o świeży pomiar runtime. Węzły przechodzą w „oczekuje”, nie w „naprawione”.' },
      { tag: 'Runtime', title: 'Przychodzi manifest runtime.', body: 'Działający proces zgadza się z artefaktami poprawionego buildu i pochodzi z autoryzowanego źródła. Te węzły są potwierdzone.' },
      { tag: 'Rollback', title: 'Jeden węzeł wraca do starej wersji.', body: 'Wcześniejszy dowód zostaje unieważniony. Instalacja znów jest podatna, a kampania wraca do pracy.' },
      { tag: 'Wygaśnięcie', title: 'Dowód się starzeje.', body: 'Gdy kończy się jego ważność, „naprawione” zmienia się w „nieaktualne”. Żaden zielony znaczek nie przeżyje swojego dowodu.' },
    ],
    installation: 'Klient C',
    dayLabel: 'Dzień po wydaniu',
    flow: {
      title: 'Klient C · wydanie 4.2.1',
      claimed: 'Według ticketu',
      evidence: 'Według dowodów',
      claim: 'Poprawka wydana',
      checking: 'sprawdzanie dowodów…',
      stages: ['Wydanie', 'Pobranie', 'Wdrożenie', 'Runtime', 'Ważność'],
      notes: ['pobrano instalator', 'pipeline: wdrożone', 'manifest zgodny z 4.2.1', 'rollback do 4.2.0', 'minął TTL dowodu'],
    },
    nodes: ['app-01', 'api-01', 'worker-01'],
    source: 'Dowody',
    result: 'Instalacja',
  },
  statement: ['Opublikowana', 'poprawka', '≠', 'potwierdzona', 'poprawka.'],
  statementSub: 'Większość sygnałów po wydaniu mówi, że coś się wydarzyło. Aftory oddziela je od dowodów i przy każdym stanie pokazuje przyczynę.',
  features: {
    eyebrow: 'Produkt',
    title: 'Wszystko pomiędzy „wysłaliśmy poprawkę” a „działa wszędzie”.',
    cards: [
      { tag: 'Rejestr wydań', title: 'Ta sama wersja. Inny build.', body: 'Niezmienne ID wydań, digesty artefaktów i SBOM CycloneDX. Dwa buildy z etykietą 4.2.1 nigdy się nie zleją.' },
      { tag: 'Evidence Engine', title: 'Każdy stan ma przyczynę.', body: 'Źródło, metoda, czas obserwacji i odbioru, ważność i konflikty. Tylko dopisywanie, pełna wyjaśnialność.' },
      { tag: 'Installed Base', title: 'Węzły, nie tylko klienci.', body: 'Klienci, instalacje i węzły z potwierdzoną topologią. Brakującego węzła nie przykryje jego sąsiad.' },
      { tag: 'Gap Planner', title: 'Mniej kontroli, ten sam rygor.', body: 'Dobiera najtańszy zestaw kontroli, który pokrywa najwięcej luk w Twoim limicie czasu i kontaktu.' },
      { tag: 'Kampanie', title: 'Zamykaj tylko to, co udowodnione.', body: 'Zadania, komunikacja z klientem, wyjątki i raporty z ID dowodów. Każde „nieznane” blokuje verified closure.' },
      { tag: 'Bez agenta', title: 'Nic do instalowania u klientów.', body: 'Istniejący monitoring, pomiar na żądanie albo Twoje pipeline’y. Bez zdalnego wykonywania poleceń i bez haseł.' },
    ],
  },
  planner: {
    eyebrow: 'Evidence Gap Planner',
    title: 'Sprawdzaj mniej. Dowodź tak samo.',
    lead: 'W tej demonstracyjnej kampanii otwartych jest siedem luk. Zmień budżet albo zablokuj kontakt z klientem i zobacz, jak zmienia się plan.',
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
    none: 'brak, każda luka ma kontrolę',
    covers: (n: number) => `pokrywa ${n} ${n === 1 ? 'lukę' : n < 5 ? 'luki' : 'luk'}`,
    disclaimer: 'Dane demonstracyjne. Koszty to szacunki operatora, nie zmierzone oszczędności. Zatwierdzenie planu tworzy zadania i nigdy nie zmienia stanu bezpieczeństwa.',
    actions: {
      monitoring: 'Odczyt istniejącego monitoringu dla 4 węzłów',
      apiRead: 'Zbiorczy odczyt z API klienta',
      topology: 'Potwierdzenie topologii z klientem',
      customerReport: 'Raport runtime od klienta',
      manualCheck: 'Ręczna kontrola z administratorem',
      perNode: 'Kontrola każdego węzła osobno',
    },
    gapNames: {
      g1: 'runtime a-app', g2: 'runtime a-api', g3: 'runtime c-app', g4: 'runtime c-api',
      g5: 'aktualność d-app', g6: 'topologia klienta C', g7: 'mapowanie wydania b-app',
    },
  },
  roles: {
    eyebrow: 'Dla całego zespołu',
    title: 'Jeden obraz. Cztery osoby przestają zgadywać.',
    cards: [
      { role: 'Product Security', q: 'Których wydań i klientów to dotyczy?', a: 'Zatwierdzone oceny dla wydań i lista wpływu, która liczy nieznane zamiast je ukrywać.' },
      { role: 'DevOps / Release', q: 'Który build ma poprawkę i gdzie trafił?', a: 'Niezmienna tożsamość wydania, manifesty i zdarzenia wdrożeń oddzielone od dowodu z runtime.' },
      { role: 'Support', q: 'Do kogo dzwonimy najpierw?', a: 'Zadania kampanii, rejestr komunikacji i plan weryfikacji, który respektuje zgody na kontakt.' },
      { role: 'Kierownictwo', q: 'Gdzie naprawdę jesteśmy?', a: 'Raport z zakresem, ID dowodów, wyjątkami i dokładnym czasem każdej migawki.' },
    ],
  },
  scope: {
    mvp: 'Planowane na pierwszy pilotaż',
    mvpItems: ['CycloneDX JSON', 'Dependency‑Track', 'Zdarzenia Azure DevOps', 'Pomiar runtime Windows / .NET', 'Import CSV', 'API ingest'],
    later: 'Później',
    laterItems: ['SPDX, VEX', 'Jira', 'Podpisane raporty offline', 'CRM / ITSM'],
    never: 'Nigdy: zdalne wykonywanie poleceń, przechowywanie haseł klientów, automatyczne łatanie.',
  },
  faq: {
    eyebrow: 'Pytania',
    title: 'Konkretne odpowiedzi.',
    items: [
      ['Czy Aftory jest skanerem podatności?', 'Nie. Importuje ustalenia z Twojego narzędzia SCA i łączy je z wydaniami, instalacjami i dowodami. Pierwszym planowanym źródłem jest Dependency‑Track.'],
      ['Czy muszę instalować agenta u klientów?', 'Nie ma stałego agenta. Dowody pochodzą z istniejącego monitoringu, pomiaru na żądanie uruchamianego przez uprawnionego operatora albo z Twoich pipeline’ów. Gdy nie ma dostępu, stan pozostaje nieznany.'],
      ['Co jest dowodem, że poprawka działa?', 'Obserwacja uruchomionego procesu z manifestem istotnych artefaktów, z autoryzowanego źródła i w okresie ważności. Pobrania, wdrożenia, deklaracje i zamknięte tickety się nie liczą.'],
      ['Czy Aftory zapewnia zgodność z CRA?', 'Nie. Pomaga uporządkować dowody wdrożenia poprawek u klientów, ale nie jest certyfikacją i nie daje prawnej gwarancji zgodności.'],
      ['Czy produkt jest już dostępny?', 'Jeszcze nie. Aftory jest na wczesnym etapie, przygotowujemy zamknięty pilotaż. Każdy widok produktu na tej stronie używa wyraźnie oznaczonych danych demonstracyjnych.'],
      ['Czy to open source?', 'Nie. Kod jest dostępny na licencji PolyForm Noncommercial 1.0.0. Użytek komercyjny poza tą licencją wymaga odrębnej, odpłatnej licencji.'],
    ],
  },
  license: {
    eyebrow: 'Licencja',
    title: 'Kod dostępny. Bezpłatnie tam, gdzie pozwala PolyForm.',
    body: 'Aftory jest objęte licencją PolyForm Noncommercial 1.0.0. Użytek niekomercyjny oraz użycie przez organizacje wymienione w klauzuli Noncommercial Organizations są bezpłatne. Typowy użytek komercyjny, także self‑hosting w firmie, wymaga odrębnej, odpłatnej licencji. Cennik nie jest jeszcze ustalony.',
    free: 'Bezpłatnie w ramach PolyForm',
    freeItems: ['Nauka własna i projekty hobbystyczne', 'Niekomercyjne badania i testy', 'Organizacje charytatywne, edukacyjne, publiczne badawcze, bezpieczeństwa publicznego i zdrowia, ochrony środowiska oraz instytucje rządowe'],
    paid: 'Odrębna licencja komercyjna',
    paidItems: ['Wewnętrzne bezpieczeństwo produktów w komercyjnej firmie', 'JDG i kontraktorzy w działalności komercyjnej', 'Usługi świadczone klientom'],
    note: 'Bezpłatna licencja nie obejmuje hostingu, infrastruktury ani umownego wsparcia. To skrót; rozstrzyga tekst licencji.',
  },
  final: {
    title: ['Wiedz, co działa.', 'Potwierdź, co naprawiono.'],
    body: 'Aftory przygotowuje zamknięty pilotaż. Wszystko na tej stronie to dane demo, a my wolimy pokazać „nieznane” niż fałszywą zieleń.',
    primary: 'Wróć do historii',
    secondary: 'Przeczytaj FAQ',
    hint: 'Rusz kursorem. Oni pilnują Twojego wydania.',
  },
  footer: {
    tagline: 'Bezpieczeństwo nie kończy się na wydaniu.',
    status: 'Wczesny etap. Brak pobrań i publicznych zapisów.',
    license: 'PolyForm Noncommercial 1.0.0',
    demo: 'Wszystkie widoki produktu na tej stronie używają danych demo.',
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
