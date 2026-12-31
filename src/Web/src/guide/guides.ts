// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What the built-in guide says (PSCP-128, docs/97). A step names a screen and one section of it, by the id of the
// section's heading, so the guide points at the real thing in any language. [key] stands for a label of the interface and
// is replaced with the words on the button itself: the guide cannot call a button something it is not called.
import { isWholeOrganisation } from '../navigation';
import type { Role } from '../api/identity';
import type { Locale } from '../i18n/core';

export type Text = Record<Locale, string>;

export interface Step {
  /** Address of the screen, with "?tab=" for a part of it; ":id" stands for a record the person chooses in the step before. */
  at: string;
  /** Id of the section's heading, or a CSS selector; the first one that is visible. None: the whole screen. */
  mark?: string;
  title: Text;
  body: Text;
  /** Opens the folded form of the section, so the fields it talks about are in sight. */
  unfold?: true;
  /** Who gets this step; everyone the guide is for when left out. */
  roles?: readonly Role[];
}

export interface Guide {
  id: string;
  topic: Topic;
  title: Text;
  lead: Text;
  /** Who can do this; everyone when left out. The API enforces the same (docs/47 §7). */
  roles?: readonly Role[];
  steps: readonly Step[];
  /** The guide to offer at the end. */
  then?: string;
}

export const topics = ['start', 'estate', 'evidence', 'vulnerabilities', 'planning', 'communication', 'organisation'] as const;
export type Topic = (typeof topics)[number];

const admin: readonly Role[] = ['administrator'];
const managers: readonly Role[] = ['administrator', 'security-manager'];
const editors: readonly Role[] = ['administrator', 'security-manager', 'operator'];

type Words = [title: string, body: string];
const step = (at: string, mark: string | undefined, en: Words, pl: Words, more: Pick<Step, 'unfold' | 'roles'> = {}): Step => ({
  at,
  mark,
  title: { en: en[0], pl: pl[0] },
  body: { en: en[1], pl: pl[1] },
  ...more,
});

export const guides: readonly Guide[] = [
  {
    id: 'tour',
    topic: 'start',
    title: { en: 'Get to know Aftory', pl: 'Poznaj Aftory' },
    lead: {
      en: 'A short walk through the main screens and the order in which they work together.',
      pl: 'Krótki spacer po głównych ekranach i kolejności, w jakiej ze sobą współpracują.',
    },
    then: 'questions',
    steps: [
      step(
        '/',
        '.sidebar__nav, .menu-toggle',
        [
          'The menu holds daily work',
          'From the top: vulnerabilities, repairs, customers and products, notices and reports. What is set up once is under [nav.settings]. You see only what your role may open.',
        ],
        [
          'W menu jest codzienna praca',
          'Od góry: podatności, naprawy, klienci i produkty, komunikaty i zgłoszenia. To, co ustawia się raz, jest w [nav.settings]. Widzisz tylko to, co może otworzyć Twoja rola.',
        ],
      ),
      step(
        '/',
        '.search-open',
        [
          'Find anything at once',
          'Press Ctrl+K on any screen, or this button, and type a CVE number, a component, a customer, an installation or the name of a screen. Before you type, the most important lists are one click away.',
        ],
        [
          'Znajdź wszystko od razu',
          'Naciśnij Ctrl+K na dowolnym ekranie albo ten przycisk i wpisz numer CVE, składnik, klienta, instalację albo nazwę ekranu. Zanim zaczniesz pisać, najważniejsze listy są o jedno kliknięcie.',
        ],
      ),
      step(
        '/',
        'overview-todo, first-steps-title, empty-title',
        ['Start the day here', 'The list says what to do now and why, the most urgent first. Each row has one button that leads to the right place.'],
        [
          'Tu zaczynaj dzień',
          'Lista mówi, co zrobić teraz i dlaczego, od najpilniejszego. Każdy wiersz ma jeden przycisk, który prowadzi we właściwe miejsce.',
        ],
      ),
      step(
        '/installations',
        'dash-state',
        [
          'What really runs at customers',
          'Aftory compares measured versions with your release policy. An installation without current evidence is shown as unknown, never as up to date.',
        ],
        [
          'Co naprawdę działa u klientów',
          'Aftory porównuje zmierzone wersje z Twoją polityką wydań. Instalacja bez aktualnego dowodu jest nieznana, a nigdy „aktualna”.',
        ],
      ),
      step(
        '/vulnerabilities',
        'impact-filter-title',
        [
          'One vulnerability, all customers',
          'Type a CVE number here and Aftory says which installations are affected, which are fixed and where information is missing.',
        ],
        ['Jedna podatność, wszyscy klienci', 'Wpisz tu numer CVE, a Aftory powie, które instalacje są podatne, które naprawione i gdzie brakuje informacji.'],
      ),
      step(
        '/campaigns',
        'campaigns-list',
        [
          'A repair is a campaign',
          'A campaign leads one vulnerability from the first decision to a closure with evidence: scope, tasks, exceptions, contact with customers and reports.',
        ],
        [
          'Naprawa to kampania',
          'Kampania prowadzi jedną podatność od pierwszej decyzji do zamknięcia z dowodem: zakres, zadania, wyjątki, kontakt z klientami i raporty.',
        ],
      ),
      step(
        '/campaigns',
        '.guide-toggle, .menu-toggle',
        [
          'The guide is always at hand',
          'Open [guide.button] on any screen to get the instructions for that screen. You can stop at any time and come back later.',
        ],
        [
          'Instrukcja jest zawsze pod ręką',
          'Otwórz [guide.button] na dowolnym ekranie, a zobaczysz instrukcje dla tego ekranu. Możesz przerwać w każdej chwili i wrócić później.',
        ],
      ),
    ],
  },
  {
    id: 'questions',
    topic: 'start',
    title: { en: 'Ask about your data', pl: 'Zapytaj o swoje dane' },
    lead: {
      en: 'Get an answer such as “which customers are affected” without searching through screens.',
      pl: 'Uzyskaj odpowiedź w rodzaju „których klientów to dotyczy” bez szukania po ekranach.',
    },
    steps: [
      step(
        '/questions',
        'questions-ask',
        [
          'Choose a question',
          'This page opens with [nav.ask] at the top of any screen. Pick a question from the list, narrow it to a product or a customer if you need to, and press [questions.answer].',
        ],
        [
          'Wybierz pytanie',
          'Tę stronę otwiera [nav.ask] u góry każdego ekranu. Wybierz pytanie z listy, w razie potrzeby zawęź je do produktu albo klienta i naciśnij [questions.answer].',
        ],
      ),
      step(
        '/questions',
        'questions-answer, questions-ask',
        [
          'Read the whole answer',
          'The answer appears below the question. Look at the undecided part too: those installations may still turn out to be affected. Each row leads to the record it comes from.',
        ],
        [
          'Przeczytaj całą odpowiedź',
          'Odpowiedź pojawia się pod pytaniem. Spójrz też na część nierozstrzygniętą: te instalacje nadal mogą okazać się podatne. Każdy wiersz prowadzi do rekordu, z którego pochodzi.',
        ],
      ),
    ],
  },
  {
    id: 'team',
    topic: 'start',
    roles: admin,
    title: { en: 'Invite your team and give out roles', pl: 'Zaproś zespół i rozdaj role' },
    lead: {
      en: 'Decide who sees the data, who works on it and who approves assessments.',
      pl: 'Ustal, kto widzi dane, kto na nich pracuje i kto zatwierdza oceny.',
    },
    then: 'product',
    steps: [
      step(
        '/administration/members',
        'members-title',
        [
          'Choose who approves',
          'Press [members.changeRoles] next to a person. Only a [role.security-manager] can approve assessments, so somebody has to hold this role. In a small team it can be you, next to [role.administrator].',
        ],
        [
          'Wybierz, kto zatwierdza',
          'Naciśnij [members.changeRoles] przy osobie. Oceny może zatwierdzać tylko [role.security-manager], więc ktoś musi mieć tę rolę. W małym zespole możesz to być Ty, obok roli [role.administrator].',
        ],
      ),
      step(
        '/administration/members',
        'invite-title',
        [
          'Invite one person',
          'Give the first name, last name, e-mail address and login, tick the roles and press [invite.create]. [role.operator] works on data, [role.viewer] only reads. Under [access.title] you can limit them to chosen products; everything else then does not exist for them. The person opens the link and only sets a password. With a mailbox set up the link goes to their address by itself; otherwise copy it at once, because it is shown one time only. If they lose the password, [members.passwordLink] next to them gives a new link. Where the server is connected to a Windows domain, people can use their Windows login instead.',
        ],
        [
          'Zaproś jedną osobę',
          'Podaj imię, nazwisko, e-mail i login, zaznacz role i naciśnij [invite.create]. Rola [role.operator] pozwala pracować na danych, a [role.viewer] tylko je czytać. W polu [access.title] możesz ograniczyć ją do wybranych produktów: reszty wtedy dla niej nie ma. Zaproszona osoba otwiera link i tylko ustawia hasło. Gdy skrzynka jest ustawiona, link sam idzie na jej adres; bez niej skopiuj go od razu, bo widać go tylko raz. Jeśli ta osoba zgubi hasło, wydasz jej przy nazwisku [members.passwordLink]. Gdy serwer jest połączony z domeną Windows, można zamiast tego użyć loginu do Windows.',
        ],
        { unfold: true },
      ),
      step(
        '/administration/members',
        'idp-title',
        [
          'Or use the groups you already have',
          'If your company signs in through its own identity provider, map its groups to roles here. People then get access by belonging to a group, without invitations. A rule can also limit the group to chosen products.',
        ],
        [
          'Albo użyj istniejących grup',
          'Jeśli firma loguje się przez własnego dostawcę tożsamości, przypisz tu jego grupy do ról. Dostęp wynika wtedy z przynależności do grupy, bez zaproszeń. Reguła może też ograniczyć grupę do wybranych produktów.',
        ],
      ),
    ],
  },

  {
    id: 'product',
    topic: 'estate',
    roles: editors,
    title: { en: 'Add a product and its release', pl: 'Dodaj produkt i jego wydanie' },
    lead: { en: 'Tell Aftory what you ship, so it can recognise it at customers.', pl: 'Powiedz Aftory, co wydajesz, żeby umiała rozpoznać to u klientów.' },
    then: 'add-installation',
    steps: [
      step(
        '/products',
        'products-new',
        [
          'Name the product',
          'Enter the name and the identifier, then press [products.createSubmit]. Pipelines and imports use the identifier and it cannot be changed later, so choose a short and lasting one.',
        ],
        [
          'Nazwij produkt',
          'Podaj nazwę i identyfikator, a potem naciśnij [products.createSubmit]. Identyfikatora używają pipeline’y i importy i nie da się go później zmienić, więc wybierz krótki i trwały.',
        ],
        { unfold: true },
      ),
      step(
        '/products',
        'products-title',
        ['Open the product', 'A product you add opens by itself. To work on an existing one, click its name in the list.'],
        ['Otwórz produkt', 'Nowo dodany produkt otwiera się sam. Aby pracować na istniejącym, kliknij jego nazwę na liście.'],
      ),
      step(
        '/products/:id',
        'register-title',
        [
          'Register a build',
          'Upload the release manifest your build produced and press [register.submit]. Aftory recognises a release by its files, not by its version number. Later your pipeline can do this step for you.',
        ],
        [
          'Zarejestruj build',
          'Wgraj manifest wydania, który powstał przy budowaniu, i naciśnij [register.submit]. Aftory rozpoznaje wydanie po plikach, a nie po numerze wersji. Później ten krok może wykonywać Twój pipeline.',
        ],
        { unfold: true },
      ),
      step(
        '/products/:id',
        'releases-title',
        ['Open the release', 'Click a release to see its files, components and assessments.'],
        ['Otwórz wydanie', 'Kliknij wydanie, aby zobaczyć jego pliki, składniki i oceny.'],
      ),
      step(
        '/releases/:id?tab=sbom',
        'sbom-imports-title',
        [
          'Add the list of components',
          'Choose the SBOM file (CycloneDX or SPDX) and press [sbom.upload]. From now on Aftory compares these components with published vulnerabilities.',
        ],
        [
          'Dodaj listę składników',
          'Wybierz plik SBOM (CycloneDX lub SPDX) i naciśnij [sbom.upload]. Od tej pory Aftory porównuje te składniki z publikowanymi podatnościami.',
        ],
      ),
    ],
  },
  {
    id: 'connect',
    topic: 'estate',
    roles: admin,
    title: { en: 'Connect your product with one program', pl: 'Podłącz swój produkt jednym programem' },
    lead: {
      en: 'The program registers the first build of a .NET or Node.js project and measures it on your computer.',
      pl: 'Program rejestruje pierwszą zbudowaną wersję projektu .NET albo Node.js i mierzy ją na Twoim komputerze.',
    },
    then: 'source',
    steps: [
      step(
        '/products',
        'products-title',
        ['Open the product', 'Click the name of the product you want to connect. If it is not here yet, add it first.'],
        ['Otwórz produkt', 'Kliknij nazwę produktu, który chcesz podłączyć. Jeśli go tu nie ma, najpierw go dodaj.'],
      ),
      step('/products/:id', '.page-header', ['Start connecting', 'Press [connect.start].'], ['Zacznij podłączanie', 'Naciśnij [connect.start].']),
      step(
        '/products/:id/connect',
        '.connect-steps',
        [
          'Download, prepare the code, run',
          'Download the program, press [connect.prepareButton] and copy the code. Then run the program in the directory of your project and paste the code. It asks before it changes any file and before it starts the application.',
        ],
        [
          'Pobierz, przygotuj kod, uruchom',
          'Pobierz program, naciśnij [connect.prepareButton] i skopiuj kod. Potem uruchom program w katalogu swojego projektu i wklej kod. Zanim zmieni jakikolwiek plik i zanim uruchomi aplikację, zapyta o zgodę.',
        ],
      ),
    ],
  },
  {
    id: 'import',
    topic: 'estate',
    roles: editors,
    title: { en: 'Load customers and installations from a spreadsheet', pl: 'Wczytaj klientów i instalacje z arkusza' },
    lead: {
      en: 'The fastest way to tell Aftory who uses what and on which servers.',
      pl: 'Najszybszy sposób, by powiedzieć Aftory, kto czego używa i na których serwerach.',
    },
    then: 'source',
    steps: [
      step(
        '/installations/import',
        'import-upload-title',
        [
          'Fill in the templates',
          'Download a template with [import.template], fill it in and choose the file here. Start with customers, then installations, then servers, or send all three at once. Products have to be registered first.',
        ],
        [
          'Wypełnij szablony',
          'Pobierz szablon przyciskiem [import.template], wypełnij go i wybierz tu plik. Zacznij od klientów, potem instalacje, potem serwery, albo wgraj wszystkie trzy naraz. Produkty muszą być zarejestrowane wcześniej.',
        ],
      ),
      step(
        '/installations/import',
        'import-result-title, import-upload-title',
        [
          'Check before you save',
          'Press [import.preview]. You see every change and every mistake, and nothing is saved yet. When the preview is right, press [import.commit]. Sending the same file again changes nothing.',
        ],
        [
          'Sprawdź, zanim zapiszesz',
          'Naciśnij [import.preview]. Zobaczysz każdą zmianę i każdy błąd, a nic nie jest jeszcze zapisane. Gdy podgląd się zgadza, naciśnij [import.commit]. Ponowne wgranie tego samego pliku niczego nie zmienia.',
        ],
      ),
      step(
        '/installations',
        'dash-list',
        [
          'See the result',
          'Your installations are listed here. Until something measures them, their version is not known. On the page of an installation confirm its list of servers: without that Aftory never calls it fixed.',
        ],
        [
          'Zobacz wynik',
          'Tu są Twoje instalacje. Dopóki nic ich nie zmierzy, ich wersja jest nieznana. Na stronie instalacji potwierdź listę serwerów: bez tego Aftory nigdy nie uzna jej za naprawioną.',
        ],
      ),
    ],
  },
  {
    id: 'add-installation',
    topic: 'estate',
    roles: editors,
    title: { en: 'Add a customer and an installation step by step', pl: 'Dodaj klienta i instalację krok po kroku' },
    lead: {
      en: 'Enter by hand who uses your product and on which servers. You can start with a name and complete the rest later.',
      pl: 'Wpisz ręcznie, kto używa Twojego produktu i na jakich serwerach. Możesz zacząć od samej nazwy, a resztę uzupełnić później.',
    },
    then: 'source',
    steps: [
      step(
        '/installations/new',
        'add-customer-title',
        [
          'Choose or add the customer',
          'Pick a customer from the list, or open [add.customer.new] and enter a name or a pseudonym. Aftory works out the identifier. Then press [add.saveAndGoOn].',
        ],
        [
          'Wybierz albo dodaj klienta',
          'Wybierz klienta z listy albo otwórz [add.customer.new] i wpisz nazwę lub pseudonim. Identyfikator Aftory podpowie. Potem naciśnij [add.saveAndGoOn].',
        ],
      ),
      step(
        '/installations/new',
        'add-installation-title',
        [
          'Say what runs there',
          'Choose the product and the environment, then press [add.saveAndGoOn]. Who runs the installation can stay empty. The product and the customer cannot be changed after saving.',
        ],
        [
          'Podaj, co tam działa',
          'Wybierz produkt i środowisko, potem naciśnij [add.saveAndGoOn]. Opiekuna instalacji możesz zostawić pustego. Produktu i klienta nie da się zmienić po zapisaniu.',
        ],
      ),
      step(
        '/installations/new',
        'add-servers-title',
        [
          'Add the servers you know',
          'Enter the name of each server and, when you know it, the version you installed. Then press [add.finish]. If you do not know them, press [add.later]. Tick [add.whole] only when you are sure: without a confirmed list Aftory never calls the installation fixed.',
        ],
        [
          'Dodaj serwery, które znasz',
          'Wpisz nazwę każdego serwera i, jeśli ją znasz, zainstalowaną wersję. Potem naciśnij [add.finish]. Jeśli ich nie znasz, naciśnij [add.later]. Opcję [add.whole] zaznacz tylko, gdy masz pewność: bez potwierdzonej listy Aftory nigdy nie uzna instalacji za naprawioną.',
        ],
      ),
      step(
        '/installations',
        'dash-list',
        ['Come back to it later', 'Click an installation in the list.'],
        ['Wróć do niej później', 'Kliknij instalację na liście.'],
      ),
      step(
        '/installations/:id',
        '.page-header',
        [
          'Complete what is missing',
          'Under [gaps.title] Aftory says what nobody has entered yet, when something is missing. [edit.installation] changes the environment and who runs the installation.',
        ],
        [
          'Uzupełnij, czego brakuje',
          'Gdy czegoś brakuje, pod napisem [gaps.title] widać, czego jeszcze nikt nie wpisał. [edit.installation] zmienia środowisko i opiekuna instalacji.',
        ],
      ),
    ],
  },
  {
    id: 'installation',
    topic: 'estate',
    roles: editors,
    title: { en: 'Keep one installation in order', pl: 'Prowadź jedną instalację' },
    lead: {
      en: 'Complete an installation, confirm its servers and withdraw it when it is gone.',
      pl: 'Uzupełnij instalację, potwierdź jej serwery i wycofaj ją, gdy zniknie.',
    },
    then: 'source',
    steps: [
      step(
        '/installations',
        'dash-list',
        ['Open the installation', 'Click the installation you want to work on.'],
        ['Otwórz instalację', 'Kliknij instalację, na której chcesz pracować.'],
      ),
      step(
        '/installations/:id',
        'nodes-title',
        [
          'List every server',
          'Add each server, virtual machine or container that runs the product. [edit.node] changes the type and the role of a server, and [declared.add] records which version you installed there. A server you leave out here is a server nobody checks.',
        ],
        [
          'Wypisz wszystkie serwery',
          'Dodaj każdy serwer, maszynę wirtualną lub kontener, na którym działa produkt. [edit.node] zmienia typ i rolę serwera, a [declared.add] zapisuje, którą wersję tam zainstalowano. Serwer pominięty tutaj to serwer, którego nikt nie sprawdzi.',
        ],
      ),
      step(
        '/installations/:id',
        'topology-title',
        [
          'Confirm the list',
          'Press [topology.confirm] and write down who confirmed it, for example the customer’s IT team by phone. When you add a server later, confirm the list again.',
        ],
        [
          'Potwierdź listę',
          'Naciśnij [topology.confirm] i zapisz, kto ją potwierdził, na przykład dział IT klienta przez telefon. Gdy później dodasz serwer, potwierdź listę ponownie.',
        ],
      ),
      step(
        '/installations/:id',
        '.withdraw-actions',
        [
          'Withdraw what no longer exists',
          'Nothing is deleted in Aftory. Press [lifecycle.withdrawInstallation]. With proof, the installation leaves the campaigns. Without proof it stays in their scope and waits for confirmation.',
        ],
        [
          'Wycofaj to, czego już nie ma',
          'W Aftory nic się nie usuwa. Naciśnij [lifecycle.withdrawInstallation]. Z dowodem instalacja wypada z kampanii. Bez dowodu zostaje w ich zakresie i czeka na potwierdzenie.',
        ],
      ),
    ],
  },
  {
    id: 'support',
    topic: 'estate',
    roles: managers,
    title: { en: 'Set support periods and update deadlines', pl: 'Ustaw okresy wsparcia i terminy aktualizacji' },
    lead: {
      en: 'Say which releases you support, so the list of installations can show who has to update.',
      pl: 'Określ, które wydania wspierasz, a lista instalacji pokaże, kto musi się zaktualizować.',
    },
    then: 'fleet',
    steps: [
      step(
        '/products',
        'products-title',
        ['Open the product', 'Each product has its own policy. Click a product in the list.'],
        ['Otwórz produkt', 'Każdy produkt ma własną politykę. Kliknij produkt na liście.'],
      ),
      step(
        '/products/:id',
        'support-title',
        [
          'Write the policy',
          'Press [support.create] or [support.edit]. For each channel tick the supported releases, give the end of support, choose the recommended release and a deadline. [support.save] puts it in force as a new revision.',
        ],
        [
          'Zapisz politykę',
          'Naciśnij [support.create] lub [support.edit]. Dla każdego kanału zaznacz wspierane wydania, podaj koniec wsparcia, wybierz zalecane wydanie i termin. [support.save] wprowadza politykę jako nową wersję.',
        ],
      ),
      step(
        '/products/:id',
        'discovery-title',
        [
          'Look for unknown builds',
          'These builds run at customers but nobody registered them. If a build is yours, register it from its manifest and the next measurement will recognise it.',
        ],
        [
          'Sprawdź nieznane buildy',
          'Te buildy działają u klientów, ale nikt ich nie zarejestrował. Jeśli build jest Twój, zarejestruj go z manifestu, a rozpozna go następny pomiar.',
        ],
      ),
    ],
  },
  {
    id: 'environment',
    topic: 'estate',
    roles: managers,
    title: { en: "Describe the customers' environment", pl: 'Opisz środowisko klientów' },
    lead: {
      en: 'Name the databases, systems and services that matter for your products.',
      pl: 'Nazwij bazy danych, systemy i usługi, które mają znaczenie dla Twoich produktów.',
    },
    then: 'upgrades',
    steps: [
      step(
        '/settings/environment',
        'env-components',
        ['Add what matters', 'Press [env.add] for each thing a release may need, for example a database. Choose how its versions are compared.'],
        [
          'Dodaj to, co ma znaczenie',
          'Naciśnij [env.add] dla każdej rzeczy, której może wymagać wydanie, na przykład bazy danych. Wybierz, jak porównywać jej wersje.',
        ],
      ),
      step(
        '/settings/environment',
        'env-validity',
        ['Say how long data are valid', 'Older data are shown as out of date and settle nothing.'],
        ['Ustal, jak długo dane są ważne', 'Starsze dane są pokazane jako nieaktualne i niczego nie rozstrzygają.'],
      ),
      step('/installations', 'dash-list', ['Open an installation', 'Click its name.'], ['Otwórz instalację', 'Kliknij jej nazwę.']),
      step(
        '/installations/:id?tab=environment',
        'installation-environment',
        ['Enter what the customer runs', '[env.enter] records a declaration. A source or a file can send the same, and data from a source count as confirmed.'],
        [
          'Wpisz, co działa u klienta',
          '[env.enter] zapisuje deklarację. To samo może przysłać źródło albo plik, a dane ze źródła liczą się jako potwierdzone.',
        ],
      ),
    ],
  },
  {
    id: 'fleet',
    topic: 'estate',
    title: { en: 'Read the state of your installations', pl: 'Odczytaj stan instalacji' },
    lead: {
      en: 'See who runs what, who is late with an update and where evidence is missing.',
      pl: 'Zobacz, u kogo co działa, kto spóźnia się z aktualizacją i gdzie brakuje dowodów.',
    },
    then: 'impact',
    steps: [
      step(
        '/installations',
        'dash-state',
        [
          'See the whole at once',
          'Every number covers all installations of the chosen product and customer. Each state is a button: click one and the list below shows only those installations.',
        ],
        [
          'Zobacz całość naraz',
          'Każda liczba obejmuje wszystkie instalacje wybranego produktu i klienta. Każdy stan jest przyciskiem: kliknij go, a lista poniżej pokaże tylko te instalacje.',
        ],
      ),
      step(
        '/installations',
        'dash-list',
        [
          'Search, filter and sort',
          'The most urgent come first: past their deadline, then on a release you no longer support, then due. [dash.toMove] leaves only those. Type a name in the search field, or click a heading to sort by it.',
        ],
        [
          'Szukaj, filtruj i sortuj',
          'Najpierw są najpilniejsze: po terminie, potem na wydaniu bez wsparcia, potem do aktualizacji. [dash.toMove] zostawia tylko te. Wpisz nazwę w polu wyszukiwania albo kliknij nagłówek, aby według niego posortować.',
        ],
      ),
      step(
        '/installations/versions',
        'dash-adoption',
        [
          'See which versions are in use',
          'Each bar is the share of servers that really run a release. Servers without a current measurement stay in the picture as not known.',
        ],
        [
          'Zobacz, które wersje są w użyciu',
          'Każdy pasek to udział serwerów, na których naprawdę działa dane wydanie. Serwery bez aktualnego pomiaru zostają na obrazie jako nieznane.',
        ],
      ),
      step(
        '/fleet/reports',
        'freports-now',
        ['Save a report', 'Press [reports.create] to keep the state of this moment. The snapshot never changes, so you can compare it later or hand it over.'],
        [
          'Zapisz raport',
          'Naciśnij [reports.create], aby zachować stan z tej chwili. Migawka się nie zmienia, więc możesz ją później porównać albo przekazać.',
        ],
        { roles: editors },
      ),
      step(
        '/fleet/reports',
        'freports-schedules',
        ['Let it repeat', 'A schedule makes the same report every day, week or month. Aftory sends it nowhere; it waits in the history below.'],
        [
          'Niech powstaje sam',
          'Harmonogram tworzy ten sam raport co dzień, co tydzień albo co miesiąc. Aftory nigdzie go nie wysyła, raport czeka w historii poniżej.',
        ],
        { roles: editors },
      ),
      step(
        '/fleet/reports',
        'freports-history',
        ['Download a report', 'Every saved report can be downloaded for printing, as CSV or as JSON, in either language.'],
        ['Pobierz raport', 'Każdy zapisany raport pobierzesz do druku, jako CSV albo JSON, w obu językach.'],
      ),
    ],
  },

  {
    id: 'source',
    topic: 'evidence',
    roles: admin,
    title: { en: 'Connect a source of evidence', pl: 'Podłącz źródło dowodów' },
    lead: { en: 'Let a collector or a pipeline report what really runs.', pl: 'Pozwól kolektorowi albo pipeline’owi zgłaszać, co naprawdę działa.' },
    then: 'source-check',
    steps: [
      step(
        '/integrations',
        'sources-new',
        [
          'Register the source',
          'Give it a name and a type, tick what it may report and press [sources.create]. A collector reports running code. A pipeline reports builds and deployments, which alone never prove a fix.',
        ],
        [
          'Zarejestruj źródło',
          'Podaj nazwę i typ, zaznacz, co może zgłaszać, i naciśnij [sources.create]. Kolektor zgłasza działający kod. Pipeline zgłasza buildy i wdrożenia, które same nigdy nie dowodzą naprawy.',
        ],
        { unfold: true },
      ),
      step(
        '/integrations',
        'sources-title',
        ['Open the source', 'A new source opens by itself. To change an existing one, click its name.'],
        ['Otwórz źródło', 'Nowe źródło otwiera się samo. Aby zmienić istniejące, kliknij jego nazwę.'],
      ),
      step(
        '/integrations/sources/:id?tab=scope',
        'source-scope',
        [
          'Say which installations it covers',
          'Tick the installations this source may speak about and press [sources.saveScope]. Reports about anything else are refused.',
        ],
        [
          'Wskaż, których instalacji dotyczy',
          'Zaznacz instalacje, o których to źródło może mówić, i naciśnij [sources.saveScope]. Zgłoszenia o wszystkim innym są odrzucane.',
        ],
      ),
      step(
        '/integrations/sources/:id',
        'source-health',
        [
          'Switch it on',
          'Press [sources.activate]. Until then Aftory accepts nothing from it. The same place lets you suspend a source or revoke it for good.',
        ],
        [
          'Włącz je',
          'Naciśnij [sources.activate]. Do tego czasu Aftory niczego od niego nie przyjmuje. W tym samym miejscu wstrzymasz źródło albo odwołasz je na stałe.',
        ],
      ),
      step(
        '/integrations/sources/:id?tab=setup',
        'source-credentials',
        [
          'Issue the credential',
          'Press [sources.issue] and copy the token into the collector or the pipeline. It is shown once. If you lose it, issue another one and revoke the old one.',
        ],
        [
          'Wydaj poświadczenie',
          'Naciśnij [sources.issue] i skopiuj token do kolektora albo pipeline’u. Widać go tylko raz. Jeśli zginie, wydaj nowy i odwołaj stary.',
        ],
      ),
      step(
        '/integrations/sources/:id?tab=data',
        'source-observations',
        [
          'Wait for the first event',
          'What the source sends appears here. An accepted event counts. A quarantined one does not, and the reason stands next to it.',
        ],
        [
          'Poczekaj na pierwsze zdarzenie',
          'Tu pojawia się to, co wysyła źródło. Przyjęte zdarzenie się liczy. Zdarzenie w kwarantannie się nie liczy, a obok stoi przyczyna.',
        ],
      ),
    ],
  },
  {
    id: 'measure',
    topic: 'evidence',
    roles: editors,
    title: { en: 'Measure the version on a server', pl: 'Zmierz wersję na serwerze' },
    lead: {
      en: 'Find out once what a .NET application really runs, without a collector.',
      pl: 'Sprawdź jednorazowo, co naprawdę działa w aplikacji .NET, bez kolektora.',
    },
    then: 'source-check',
    steps: [
      step(
        '/installations',
        'dash-list',
        ['Open the installation', 'Click the installation the server belongs to.'],
        ['Otwórz instalację', 'Kliknij instalację, do której należy serwer.'],
      ),
      step(
        '/installations/:id',
        'nodes-title',
        [
          'Take the file and the command',
          'Press [measureServer.open] next to the server. Download the file, copy it to that server and run the command from the screen while the application is running. Only the process number is missing in it.',
        ],
        [
          'Weź plik i polecenie',
          'Naciśnij [measureServer.open] przy serwerze. Pobierz plik, skopiuj go na ten serwer i uruchom polecenie z ekranu, gdy aplikacja działa. Brakuje w nim tylko numeru procesu.',
        ],
      ),
      step(
        '/installations/:id',
        'nodes-title',
        [
          'Send the result',
          'Bring measurement.json back, choose it in the same place, paste the token of the source and press [measureServer.submit]. The version appears next to the server. After an update of the application, measure again.',
        ],
        [
          'Wyślij wynik',
          'Przynieś plik measurement.json, wybierz go w tym samym miejscu, wklej token źródła i naciśnij [measureServer.submit]. Wersja pojawi się przy serwerze. Po aktualizacji aplikacji zmierz ponownie.',
        ],
      ),
    ],
  },
  {
    id: 'source-check',
    topic: 'evidence',
    roles: managers,
    title: { en: 'Find out why evidence is missing', pl: 'Sprawdź, dlaczego brakuje dowodów' },
    lead: {
      en: 'What to look at when a source sends no data or its events do not count.',
      pl: 'Na co spojrzeć, gdy źródło nie przysyła danych albo jego zdarzenia się nie liczą.',
    },
    then: 'offline',
    steps: [
      step(
        '/integrations',
        'sources-title',
        ['Find the source without data', 'Compare the state and the last contact in the list, then open the source that worries you.'],
        ['Znajdź źródło bez danych', 'Porównaj na liście stan i ostatni kontakt, a potem otwórz źródło, które Cię niepokoi.'],
      ),
      step(
        '/integrations/sources/:id',
        'source-health',
        [
          'Read the diagnosis',
          'Aftory says what is wrong: no contact, no scope, or events in quarantine. A source without data never turns anything into fixed. The evidence only gets old.',
        ],
        [
          'Przeczytaj diagnozę',
          'Aftory mówi, co jest nie tak: brak kontaktu, brak zakresu albo zdarzenia w kwarantannie. Źródło bez danych nigdy niczego nie „naprawia”. Dowody po prostu się starzeją.',
        ],
      ),
      step(
        '/integrations/sources/:id?tab=data',
        'source-observations',
        [
          'Look into the quarantine',
          'Press [observations.state.quarantined] and read the reasons. After an administrator corrects the configuration, the event can be checked again with [recheck.action].',
        ],
        [
          'Zajrzyj do kwarantanny',
          'Naciśnij [observations.state.quarantined] i przeczytaj przyczyny. Gdy administrator poprawi konfigurację, zdarzenie można sprawdzić jeszcze raz przyciskiem [recheck.action].',
        ],
      ),
      step(
        '/integrations/sources/:id?tab=scope',
        'source-identities',
        [
          'Unknown server name',
          'The usual cause is a source that calls a server something else than your registry does. Map its name to the right server here.',
        ],
        ['Nieznana nazwa serwera', 'Najczęstsza przyczyna: źródło nazywa serwer inaczej niż Twój rejestr. Tu przypiszesz jego nazwę do właściwego serwera.'],
        { roles: admin },
      ),
    ],
  },
  {
    id: 'policy',
    topic: 'evidence',
    roles: admin,
    title: { en: 'Decide how long evidence stays valid', pl: 'Ustal, jak długo dowód jest ważny' },
    lead: { en: 'The rules by which Aftory accepts a measurement as proof.', pl: 'Reguły, według których Aftory uznaje pomiar za dowód.' },
    steps: [
      step(
        '/settings/evidence-policy',
        'policy-title',
        [
          'Set the validity',
          'A measurement of running code is valid for the number of hours given here. A shorter time means fresher answers and more measurements. The other fields can stay as they are.',
        ],
        [
          'Ustaw ważność',
          'Pomiar działającego kodu jest ważny przez podaną tu liczbę godzin. Krótszy czas to świeższe odpowiedzi i częstsze pomiary. Pozostałe pola mogą zostać bez zmian.',
        ],
      ),
      step(
        '/settings/evidence-policy',
        'policy-title',
        [
          'Save a new revision',
          '[policy.save] keeps the earlier rules in the history and evaluates every installation again. Results may change, so tell the team first.',
        ],
        [
          'Zapisz nową wersję',
          '[policy.save] zachowuje wcześniejsze reguły w historii i ocenia wszystkie instalacje od nowa. Wyniki mogą się zmienić, więc uprzedź zespół.',
        ],
      ),
    ],
  },
  {
    id: 'offline',
    topic: 'evidence',
    roles: editors,
    title: { en: 'Bring evidence from a server without internet', pl: 'Dostarcz dowód z serwera bez internetu' },
    lead: { en: 'Measure on the spot, sign the report and upload the file.', pl: 'Zmierz na miejscu, podpisz raport i wgraj plik.' },
    steps: [
      step(
        '/integrations',
        'sources-title',
        ['Prepare the key first', 'Open the source and register the public key under [sources.tab.setup]. The private key stays with the person who measures.'],
        [
          'Najpierw przygotuj klucz',
          'Otwórz źródło i w zakładce [sources.tab.setup] zarejestruj klucz publiczny. Klucz prywatny zostaje u osoby, która mierzy.',
        ],
        { roles: admin },
      ),
      step(
        '/offline-reports',
        'offline-upload',
        [
          'Upload the signed report',
          'The operator measures with aftory-measure and brings a signed file. Choose it here. Aftory checks the signature at once and says whether it accepted the report.',
        ],
        [
          'Wgraj podpisany raport',
          'Operator mierzy programem aftory-measure i przynosi podpisany plik. Wybierz go tutaj. Aftory od razu sprawdza podpis i mówi, czy przyjęła raport.',
        ],
      ),
      step(
        '/settings/evidence-policy',
        'policy-title',
        ['Decide whether it counts', 'Signed offline reports are stored but do not decide anything until you tick [policy.signedOffline].'],
        ['Zdecyduj, czy się liczy', 'Podpisane raporty offline są zapisywane, ale o niczym nie rozstrzygają, dopóki nie zaznaczysz [policy.signedOffline].'],
        { roles: admin },
      ),
    ],
  },
  {
    id: 'connect-tools',
    topic: 'evidence',
    roles: admin,
    title: { en: 'Connect Dependency-Track and Jira', pl: 'Podłącz Dependency-Track i Jirę' },
    lead: {
      en: 'Read findings from a scanner you already have and link tasks with tickets.',
      pl: 'Czytaj wyniki ze skanera, który już masz, i łącz zadania ze zgłoszeniami.',
    },
    steps: [
      step(
        '/integrations',
        'dtrack-title',
        [
          'Dependency-Track',
          'Paste the API key of a team and press [dtrack.connect]. Then point each project at one release. The server’s address has to be allowed first by whoever runs this installation.',
        ],
        [
          'Dependency-Track',
          'Wklej klucz API zespołu i naciśnij [dtrack.connect]. Potem przypisz każdy projekt do jednego wydania. Adres serwera musi wcześniej dopuścić osoba, która utrzymuje tę instalację.',
        ],
        { unfold: true },
      ),
      step(
        '/integrations',
        'jira-title',
        [
          'Jira',
          'Give the account, the token and the project, then press [jira.connect]. A campaign task can then have a ticket. Closing the ticket closes nothing in Aftory, because only evidence proves a fix.',
        ],
        [
          'Jira',
          'Podaj konto, token i projekt, a potem naciśnij [jira.connect]. Zadanie kampanii może wtedy mieć zgłoszenie. Zamknięcie zgłoszenia niczego nie zamyka w Aftory, bo naprawę potwierdza tylko dowód.',
        ],
        { unfold: true },
      ),
    ],
  },

  {
    id: 'alert',
    topic: 'vulnerabilities',
    title: { en: 'Handle a security alert', pl: 'Obsłuż alert bezpieczeństwa' },
    lead: {
      en: 'What to do when a published vulnerability matches a component you ship.',
      pl: 'Co zrobić, gdy opublikowana podatność pasuje do składnika Twojego produktu.',
    },
    then: 'assessment',
    steps: [
      step(
        '/security-alerts',
        'alerts-list',
        ['Open the most urgent alert', 'Alerts are ordered by priority. Click the vulnerability to open one.'],
        ['Otwórz najpilniejszy alert', 'Alerty są ułożone według priorytetu. Kliknij podatność, aby otworzyć alert.'],
      ),
      step(
        '/security-alerts/:id',
        'alert-facts',
        ['Take it on', 'Press [alerts.take], so everyone knows who deals with it and the alert stops escalating.'],
        ['Przejmij go', 'Naciśnij [alerts.take]. Wszyscy zobaczą, kto się tym zajmuje, a alert przestanie być eskalowany.'],
        { roles: editors },
      ),
      step(
        '/security-alerts/:id',
        'alert-sources',
        ['Read what is known', 'Here are the facts from the public sources, the versions with a fix and what is still not known.'],
        ['Przeczytaj, co wiadomo', 'Tu są fakty z publicznych źródeł, wersje z poprawką i to, czego jeszcze nie wiadomo.'],
      ),
      step(
        '/security-alerts/:id',
        'alert-scope',
        [
          'Assess the releases',
          'An alert is not a verdict. Press [assessments.decide] next to each release and say whether the vulnerability really concerns it. A link there leads back to this alert.',
        ],
        [
          'Oceń wydania',
          'Alert to nie wyrok. Naciśnij [assessments.decide] przy każdym wydaniu i napisz, czy podatność naprawdę go dotyczy. Stamtąd link prowadzi z powrotem do alertu.',
        ],
      ),
    ],
  },
  {
    id: 'assessment',
    topic: 'vulnerabilities',
    roles: editors,
    title: { en: 'Assess whether a release is affected', pl: 'Oceń, czy wydanie jest podatne' },
    lead: { en: 'Turn a scanner’s finding into a decision that counts.', pl: 'Zamień wynik skanera w decyzję, która się liczy.' },
    then: 'impact',
    steps: [
      step(
        '/products',
        'products-title',
        ['Open the product', 'Click the product whose release you want to assess.'],
        ['Otwórz produkt', 'Kliknij produkt, którego wydanie chcesz ocenić.'],
      ),
      step(
        '/products/:id',
        'releases-title',
        ['Open the release', 'Each build is assessed on its own, even when two builds carry the same version number.'],
        ['Otwórz wydanie', 'Każdy build ocenia się osobno, nawet gdy dwa mają ten sam numer wersji.'],
      ),
      step(
        '/releases/:id',
        'finding-imports-title',
        [
          'Load a scanner’s report',
          'Choose a file from Trivy, Grype, OSV-Scanner or another tool and press [findings.upload]. Skip this if monitoring has already found the vulnerability.',
        ],
        [
          'Wgraj raport skanera',
          'Wybierz plik z Trivy, Grype, OSV-Scanner lub innego narzędzia i naciśnij [findings.upload]. Pomiń ten krok, jeśli podatność znalazł już monitoring.',
        ],
      ),
      step(
        '/releases/:id',
        'assessments-title',
        [
          'Decide and give the reason',
          'Press [assessments.decide], choose the outcome and write why. “[assessments.outcome.fixed]” needs a reference to evidence. A vulnerability no scanner reported can be typed in below the table.',
        ],
        [
          'Zdecyduj i uzasadnij',
          'Naciśnij [assessments.decide], wybierz wynik i napisz dlaczego. „[assessments.outcome.fixed]” wymaga odwołania do dowodu. Podatność, której nie zgłosił żaden skaner, wpiszesz pod tabelą.',
        ],
      ),
      step(
        '/releases/:id',
        'assessments-title',
        [
          'Have it approved',
          'A saved draft changes nothing yet. It counts once a [role.security-manager] presses [assessments.approve]. From that moment the state of every installation takes it into account.',
        ],
        [
          'Zatwierdź ocenę',
          'Zapisany szkic jeszcze niczego nie zmienia. Liczy się, gdy [role.security-manager] naciśnie [assessments.approve]. Od tej chwili uwzględnia go stan każdej instalacji.',
        ],
      ),
    ],
  },
  {
    id: 'impact',
    topic: 'vulnerabilities',
    title: { en: 'Check which customers are affected', pl: 'Sprawdź, których klientów dotyczy podatność' },
    lead: { en: 'From a CVE number to a list of installations with proof.', pl: 'Od numeru CVE do listy instalacji z dowodami.' },
    then: 'campaign',
    steps: [
      step(
        '/vulnerabilities',
        'impact-filter-title',
        ['Enter the vulnerability', 'Type the CVE number or choose it from the suggestions, then press [exposure.check].'],
        ['Podaj podatność', 'Wpisz numer CVE albo wybierz go z podpowiedzi i naciśnij [exposure.check].'],
      ),
      step(
        '/vulnerabilities',
        'impact-result-title, impact-filter-title',
        [
          'Read the result',
          'Installations of the products it was found in come first; the rest is counted in one line below the list. Click a state to filter. Unknown and out of date do not mean safe: somebody has to measure those installations. "[use.title]" shows where to start: at the installations where the library is loaded.',
        ],
        [
          'Odczytaj wynik',
          'Najpierw są instalacje produktów, w których ją znaleziono, a reszta to jedna linia pod listą. Kliknij stan, aby przefiltrować. „Nieznana” i „dane nieaktualne” nie znaczą „bezpieczna”: te instalacje trzeba zmierzyć. „[use.title]” pokazuje, od kogo zacząć: od instalacji, w których biblioteka jest załadowana.',
        ],
      ),
      step(
        '/installations',
        'dash-list',
        ['Look at one installation', 'Click an installation to see what its state is based on.'],
        ['Zajrzyj do jednej instalacji', 'Kliknij instalację, aby zobaczyć, na czym opiera się jej stan.'],
      ),
      step(
        '/installations/:id',
        'nodes-title',
        [
          'Follow the evidence',
          'Each server shows the release measured on it and until when the measurement is valid. Click the evidence to see the original report and the source it came from.',
        ],
        [
          'Dojdź do dowodu',
          'Przy każdym serwerze widać zmierzone na nim wydanie i to, do kiedy pomiar jest ważny. Kliknij dowód, aby zobaczyć oryginalne zgłoszenie i jego źródło.',
        ],
      ),
    ],
  },
  {
    id: 'known-issue',
    topic: 'vulnerabilities',
    title: { en: 'Handle a known issue', pl: 'Obsłuż znany problem' },
    lead: {
      en: 'Write down a fault of your own product and see which customers have it.',
      pl: 'Zapisz usterkę własnego produktu i zobacz, u których klientów występuje.',
    },
    then: 'campaign',
    steps: [
      step(
        '/known-issues/new',
        'issue-add-description',
        [
          'Describe the fault',
          'Write what the customer sees and whether there is a workaround. If the fault needs a certain database or system, add it as a condition.',
        ],
        [
          'Opisz usterkę',
          'Napisz, co widzi klient i czy da się to obejść. Jeśli usterka występuje tylko z określoną bazą albo systemem, dodaj to jako warunek.',
        ],
        { roles: editors },
      ),
      step(
        '/known-issues',
        'known-issues-list',
        [
          'Look through the known issues',
          'A known issue is a fault of your product, not a vulnerability. The list shows how many installations have each one and how many may have it.',
        ],
        [
          'Przejrzyj znane problemy',
          'Znany problem to usterka Twojego produktu, a nie podatność. Lista pokazuje, w ilu instalacjach każdy z nich występuje, a w ilu może występować.',
        ],
      ),
      step(
        '/known-issues/:id?tab=releases',
        'issue-releases',
        [
          'Say which releases have it',
          'Tick releases, choose what is true of them and how you know. A release without a decision counts as not known. [issues.saveApproved] is for an Administrator or a Security Manager.',
        ],
        [
          'Wskaż wydania, które ją mają',
          'Zaznacz wydania, wybierz, co jest o nich prawdą, i napisz, skąd to wiadomo. Wydanie bez decyzji liczy się jako nieznane. [issues.saveApproved] jest dla administratora albo menedżera bezpieczeństwa.',
        ],
        { roles: editors },
      ),
      step(
        '/known-issues/:id',
        'issue-impact',
        ['See who has it', 'Every installation is in one of four groups, with the reason. Missing data never count as [issues.group.out_of_scope].'],
        [
          'Zobacz, u kogo występuje',
          'Każda instalacja jest w jednej z czterech grup, z podaną przyczyną. Brak danych nigdy nie oznacza [issues.group.out_of_scope].',
        ],
      ),
      step(
        '/known-issues/:id?tab=customers',
        'issue-statements',
        ['Write down what customers say', 'Note who saw the fault and who confirmed that it is gone. Such a report never changes the result by itself.'],
        ['Zapisz, co mówią klienci', 'Zanotuj, kto zauważył usterkę, a kto potwierdził, że zniknęła. Takie zgłoszenie samo nigdy nie zmienia wyniku.'],
        { roles: editors },
      ),
      step(
        '/known-issues/:id',
        'issue-campaign',
        ['Repair it', '[issues.startCampaign] leads the fix through all customers, the same way as with a vulnerability.'],
        ['Napraw ją', '[issues.startCampaign] przeprowadza poprawkę przez wszystkich klientów, tak samo jak przy podatności.'],
        { roles: editors },
      ),
    ],
  },
  {
    id: 'monitoring',
    topic: 'vulnerabilities',
    roles: managers,
    title: { en: 'Look after vulnerability monitoring', pl: 'Dopilnuj monitoringu podatności' },
    lead: {
      en: 'Make sure Aftory reads fresh advisories and decide the unclear matches.',
      pl: 'Upewnij się, że Aftory czyta świeże biuletyny, i rozstrzygnij niejasne dopasowania.',
    },
    then: 'alert',
    steps: [
      step(
        '/settings/vulnerability-sources',
        'monitoring-sources',
        ['Are the sources fresh?', 'Look at the last success of each source. Aftory cannot warn you about something it has not read yet.'],
        ['Czy źródła są świeże?', 'Spójrz na ostatni sukces każdego źródła. Aftory nie ostrzeże przed czymś, czego jeszcze nie przeczytała.'],
      ),
      step(
        '/settings/vulnerability-sources',
        'monitoring-coverage',
        ['What is covered', 'Only releases with an SBOM are watched. If a release is missing here, add its SBOM on the release page.'],
        ['Co jest objęte', 'Obserwowane są tylko wydania z SBOM. Jeśli któregoś brakuje, dodaj jego SBOM na stronie wydania.'],
      ),
      step(
        '/vulnerability-monitoring',
        'monitoring-candidates',
        [
          'Settle the unclear ones',
          'Where the rules could not decide, press [monitoring.review], then confirm the match or dismiss it with a reason. A confirmed match goes on to assessment.',
        ],
        [
          'Rozstrzygnij niejasne',
          'Tam, gdzie reguły nie rozstrzygnęły, naciśnij [monitoring.review], a potem potwierdź dopasowanie albo odrzuć je z powodem. Potwierdzone trafia do oceny.',
        ],
      ),
      step(
        '/exploit-data',
        'exploit-load',
        [
          'Add data about attacks',
          'Upload the KEV catalogue and the EPSS scores, so vulnerabilities used in attacks come first. These files change the order of work, never the state of an installation.',
        ],
        [
          'Dodaj dane o atakach',
          'Wgraj katalog KEV i oceny EPSS, aby podatności używane w atakach były pierwsze. Te pliki zmieniają kolejność pracy, nigdy stan instalacji.',
        ],
        { roles: admin },
      ),
    ],
  },
  {
    id: 'release-documents',
    topic: 'vulnerabilities',
    title: { en: 'Prepare the documents of a release', pl: 'Przygotuj dokumenty wydania' },
    lead: {
      en: 'Exchange VEX files and collect the technical documentation the CRA asks for.',
      pl: 'Wymieniaj pliki VEX i zbierz dokumentację techniczną, której wymaga CRA.',
    },
    steps: [
      step(
        '/products',
        'products-title',
        ['Open the product', 'Click the product whose release you are preparing.'],
        ['Otwórz produkt', 'Kliknij produkt, którego wydanie przygotowujesz.'],
      ),
      step(
        '/products/:id',
        'releases-title',
        ['Open the release', 'Documents belong to one particular build.'],
        ['Otwórz wydanie', 'Dokumenty należą do jednego konkretnego buildu.'],
      ),
      step(
        '/releases/:id?tab=vex',
        'vex-title',
        [
          'Exchange VEX',
          'Download a VEX file to tell a customer which vulnerabilities do not concern this release. Only approved assessments go out. A supplier’s file can be imported here as drafts to approve.',
        ],
        [
          'Wymień VEX',
          'Pobierz plik VEX, aby powiedzieć klientowi, które podatności nie dotyczą tego wydania. Wychodzą tylko zatwierdzone oceny. Plik od dostawcy zaimportujesz tu jako szkice do zatwierdzenia.',
        ],
      ),
      step(
        '/releases/:id?tab=files',
        'techfile-link',
        ['Open the readiness list', 'Follow [techfile.open] to see which documents this release still lacks.'],
        ['Otwórz listę gotowości', 'Wejdź w [techfile.open], aby zobaczyć, których dokumentów brakuje temu wydaniu.'],
      ),
      step(
        '/releases/:id/technical-file',
        'techfile-list',
        ['See what is missing', 'The first table is filled in from data Aftory already has. The second one waits for documents that people add.'],
        ['Zobacz, czego brakuje', 'Pierwsza tabela wypełnia się z danych, które Aftory już ma. Druga czeka na dokumenty dodawane przez ludzi.'],
      ),
      step(
        '/releases/:id/technical-file',
        'techfile-documents',
        [
          'Add a document',
          'Choose what the document is about, attach a file or a link and press [techfile.save]. A change adds a new version and the earlier ones stay.',
        ],
        ['Dodaj dokument', 'Wybierz, czego dotyczy, dołącz plik albo odnośnik i naciśnij [techfile.save]. Zmiana dodaje nową wersję, a wcześniejsze zostają.'],
        { unfold: true, roles: editors },
      ),
      step(
        '/releases/:id/technical-file',
        'techfile-packages',
        [
          'Make the package',
          'Press [techfile.create] to get one ZIP file with everything collected here. Aftory does not judge whether the documents meet the law.',
        ],
        [
          'Zrób paczkę',
          'Naciśnij [techfile.create], aby dostać jeden plik ZIP ze wszystkim, co tu zebrano. Aftory nie ocenia, czy dokumenty spełniają wymagania prawa.',
        ],
        { roles: editors },
      ),
    ],
  },

  {
    id: 'campaign',
    topic: 'planning',
    roles: editors,
    title: { en: 'Run a repair campaign', pl: 'Poprowadź kampanię' },
    lead: {
      en: 'Lead one vulnerability through all customers, from the scope to the tasks.',
      pl: 'Przeprowadź jedną podatność przez wszystkich klientów, od zakresu do zadań.',
    },
    then: 'planner',
    steps: [
      step(
        '/campaigns',
        'campaigns-new',
        [
          'Start the campaign',
          'Choose the product and the vulnerability, name the lead and press [campaigns.create]. All installations of the product come into scope, whatever their state.',
        ],
        [
          'Rozpocznij kampanię',
          'Wybierz produkt i podatność, wskaż prowadzącego i naciśnij [campaigns.create]. W zakres wchodzą wszystkie instalacje produktu, niezależnie od stanu.',
        ],
        { unfold: true },
      ),
      step(
        '/campaigns',
        'campaigns-list',
        ['Open the campaign', 'A new campaign opens by itself. An existing one opens with a click on its title.'],
        ['Otwórz kampanię', 'Nowa kampania otwiera się sama. Istniejącą otworzysz kliknięciem w tytuł.'],
      ),
      step(
        '/campaigns/:id',
        '.campaign-head',
        [
          'Choose the release with the fix',
          'Set the release everyone should move to in [campaign.target]. Only releases with an approved assessment that they are fixed or not affected can be chosen.',
        ],
        [
          'Wybierz wydanie z poprawką',
          'W polu [campaign.target] wskaż wydanie, na które mają przejść wszyscy. Do wyboru są tylko wydania z zatwierdzoną oceną, że są naprawione albo niepodatne.',
        ],
      ),
      step(
        '/campaigns/:id',
        'campaign-scope',
        [
          'Go through the installations',
          'Every installation has its state, the reason and what to do next. The numbers above the list filter it. [campaign.exclude] takes one out, but you have to say why.',
        ],
        [
          'Przejrzyj instalacje',
          'Każda instalacja ma stan, przyczynę i to, co dalej. Liczby nad listą ją filtrują. [campaign.exclude] usuwa instalację z zakresu, ale trzeba podać powód.',
        ],
      ),
      step(
        '/campaigns/:id?tab=tasks',
        'campaign-tasks',
        [
          'Hand out the work',
          'Add a task and name the person responsible. A finished task organises the work, but the state changes only when new evidence arrives.',
        ],
        [
          'Rozdziel pracę',
          'Dodaj zadanie i wskaż odpowiedzialną osobę. Zakończone zadanie porządkuje pracę, ale stan zmienia się dopiero, gdy przyjdzie nowy dowód.',
        ],
      ),
      step(
        '/campaigns/:id?tab=communication',
        'campaign-communications',
        ['Write down what was agreed', 'Note calls, e-mails and update windows here. Nothing is sent to anyone.'],
        ['Zapisuj ustalenia', 'Notuj tu rozmowy, e-maile i okna aktualizacji. Nic nie jest do nikogo wysyłane.'],
      ),
    ],
  },
  {
    id: 'gap-planner',
    topic: 'planning',
    title: { en: 'Close the most gaps in the time you have', pl: 'Zamknij najwięcej luk w czasie, jaki masz' },
    lead: {
      en: 'Set the time and see which checks answer all open campaigns at once.',
      pl: 'Ustaw czas i zobacz, które sprawdzenia odpowiedzą na wszystkie kampanie naraz.',
    },
    then: 'planner',
    steps: [
      step(
        '/planner',
        'gaps-time',
        [
          'Set the time',
          'Move the slider to the time your team has. The curve above it shows how many gaps each extra hour closes, so you see where more time stops paying off.',
        ],
        [
          'Ustaw czas',
          'Przesuń suwak na czas, jaki ma Twój zespół. Krzywa nad nim pokazuje, ile luk zamyka każda kolejna godzina, więc widać, kiedy więcej czasu przestaje się opłacać.',
        ],
      ),
      step(
        '/planner',
        '.gapplan__board',
        [
          'See what goes where',
          'On the left is what to do, on the right the installations that lack data. A lit cable means the plan sends this action there.',
        ],
        [
          'Zobacz, co gdzie trafia',
          'Po lewej jest to, co zrobić, po prawej instalacje, którym brakuje danych. Świecący kabel znaczy, że plan kieruje tam to działanie.',
        ],
      ),
      step(
        '/planner',
        'gaps-steps',
        [
          'Turn it into tasks',
          'This is the plan step by step, with the vulnerabilities each check answers. [plan.approve] above creates the tasks and hands them to their owners.',
        ],
        [
          'Zamień to w zadania',
          'To plan krok po kroku, razem z podatnościami, na które odpowiada każde sprawdzenie. Przycisk [plan.approve] powyżej tworzy zadania i przydziela je opiekunom.',
        ],
      ),
    ],
  },
  {
    id: 'drill',
    topic: 'planning',
    title: { en: 'Run a drill before it happens', pl: 'Zrób próbę, zanim to się stanie' },
    lead: {
      en: 'Suppose a vulnerability in one of your components and see whom it would touch.',
      pl: 'Załóż podatność w jednym ze składników i zobacz, kogo by dotknęła.',
    },
    then: 'gap-planner',
    steps: [
      step(
        '/drill',
        'drill-question',
        [
          'Choose a component',
          'Pick one your releases ship, or search for it. If you like, say from which version it is affected and where it is fixed, then press the button that runs the drill.',
        ],
        [
          'Wybierz składnik',
          'Wskaż składnik z Twoich wydań albo go wyszukaj. Możesz podać, od której wersji jest podatny i gdzie jest naprawiony, a potem naciśnij przycisk, który uruchamia próbę.',
        ],
      ),
      step(
        '/drill',
        'drill-question',
        [
          'Read the answer',
          'Red installations would be affected, amber ones nobody can be sure about, and below is how long it would take to find out. Nothing is saved, so repeat it as often as you like.',
        ],
        [
          'Przeczytaj odpowiedź',
          'Czerwone instalacje byłyby podatne, o bursztynowych nikt nie ma pewności, a niżej widać, ile zajęłoby ustalenie tego. Nic nie jest zapisywane, więc próbę możesz powtarzać do woli.',
        ],
      ),
    ],
  },
  {
    id: 'upgrades',
    topic: 'planning',
    title: { en: 'Check who can move to a new release', pl: 'Sprawdź, kto może przejść na nowe wydanie' },
    lead: {
      en: 'Write down what releases need and see who can move now, who has to do something first and what is not known.',
      pl: 'Zapisz, czego wymagają wydania, i zobacz, kto może przejść od razu, kto musi najpierw coś zrobić, a czego nie wiadomo.',
    },
    then: 'strategies',
    steps: [
      step('/products', 'products-title', ['Open the product', 'Click its name.'], ['Otwórz produkt', 'Kliknij jego nazwę.'], { roles: editors }),
      step(
        '/products/:id?tab=upgrades',
        'policy-requirements',
        [
          'Write down what a release needs',
          'For each release say which database, system or other product it needs. [upgradePolicy.completeCheck] says that nothing is missing from the list.',
        ],
        [
          'Zapisz, czego wymaga wydanie',
          'Dla każdego wydania podaj, jakiej bazy, systemu albo innego produktu wymaga. [upgradePolicy.completeCheck] mówi, że na liście niczego nie brakuje.',
        ],
        { roles: editors },
      ),
      step(
        '/products/:id?tab=upgrades',
        'policy-transitions',
        ['Say which updates are allowed', 'Aftory plans only the transitions you allowed. What is not on the list is not confirmed.'],
        ['Wskaż dozwolone aktualizacje', 'Aftory planuje tylko przejścia, które dopuścisz. Tego, czego nie ma na liście, nie traktuje jako potwierdzonego.'],
        { roles: editors },
      ),
      step(
        '/installations/upgrades',
        'readiness-question',
        [
          'Choose a release',
          'Every installation then gets one result: it can go now, it has to stop on the way or change something first, or data are missing.',
        ],
        [
          'Wybierz wydanie',
          'Każda instalacja dostaje wtedy jeden wynik: może przejść od razu, musi się zatrzymać po drodze albo najpierw coś zmienić, albo brakuje danych.',
        ],
      ),
      step(
        '/customers',
        'customers-title',
        ['Open a customer', 'Click the name of the customer you want to agree the update with.'],
        ['Otwórz klienta', 'Kliknij nazwę klienta, z którym chcesz ustalić aktualizację.'],
        { roles: editors },
      ),
      step(
        '/customers/:id?tab=plans',
        'customer-plans',
        ['Make a plan for the customer', '[plans.create] saves the steps in order. You can download the plan and hand it over; Aftory does not send it.'],
        ['Przygotuj plan dla klienta', '[plans.create] zapisuje kroki w kolejności. Plan możesz pobrać i przekazać, Aftory go nie wysyła.'],
        { roles: editors },
      ),
    ],
  },
  {
    id: 'strategies',
    topic: 'planning',
    title: { en: 'Choose where to release the fix', pl: 'Wybierz, gdzie wydać poprawkę' },
    lead: {
      en: 'Compare releasing the fix only in the newest channel with releasing it in older ones too.',
      pl: 'Porównaj wydanie poprawki tylko w najnowszym kanale z wydaniem jej także w starszych.',
    },
    steps: [
      step(
        '/campaigns',
        'campaigns-list',
        ['Open the campaign', 'Click its title. Before a campaign exists, the same comparison opens from the vulnerability or the known issue.'],
        ['Otwórz kampanię', 'Kliknij jej tytuł. Zanim powstanie kampania, to samo porównanie otworzysz z podatności albo ze znanego problemu.'],
      ),
      step(
        '/campaigns/:id?tab=strategies',
        'strategies-list',
        [
          'Compare',
          'Press [strategy.new], say in which channels the fix can be made and how many hours it takes. What you leave empty is shown as missing, not as zero.',
        ],
        [
          'Porównaj',
          'Naciśnij [strategy.new], podaj, w których kanałach da się zrobić poprawkę i ile to zajmie godzin. To, co zostawisz puste, będzie pokazane jako brak, a nie jako zero.',
        ],
        { roles: editors },
      ),
      step(
        '/campaigns/:id?tab=strategies',
        'strategies-saved, strategies-list',
        [
          'Read the result',
          'For each strategy you see how many installations it reaches, the effort and the time. Aftory recommends one only when it is not worse in any respect.',
        ],
        [
          'Odczytaj wynik',
          'Przy każdej strategii widać, do ilu instalacji dociera, jaki ma nakład i czas. Aftory rekomenduje strategię tylko wtedy, gdy pod żadnym względem nie jest gorsza.',
        ],
      ),
      step(
        '/campaigns/:id?tab=strategies',
        'strategies-saved, strategies-list',
        ['Decide', '[strategy.approve] writes down who chose what and why, and gives installations their target releases. No update is carried out.'],
        [
          'Zdecyduj',
          '[strategy.approve] zapisuje, kto co wybrał i dlaczego, oraz ustawia instalacjom wydania docelowe. Żadna aktualizacja nie jest wykonywana.',
        ],
        { roles: managers },
      ),
      step(
        '/campaigns/:id?tab=strategies',
        'strategies-decision, strategies-list',
        ['Turn the decision into tasks', '[strategy.tasks] shows the tasks first and adds them only when you confirm.'],
        ['Zamień decyzję w zadania', '[strategy.tasks] najpierw pokazuje zadania, a dodaje je dopiero po potwierdzeniu.'],
        { roles: editors },
      ),
    ],
  },
  {
    id: 'planner',
    topic: 'planning',
    roles: editors,
    title: { en: 'Plan how to get the missing data', pl: 'Zaplanuj zebranie brakujących danych' },
    lead: { en: 'Find the least work that brings the missing data.', pl: 'Znajdź najmniejszą pracę, która przyniesie brakujące dane.' },
    then: 'closure',
    steps: [
      step(
        '/settings/actions',
        'planner-catalog',
        [
          'Describe what you can do',
          'Once, for the whole organisation: add the actions your team has at hand, such as reading monitoring or asking the customer, and say how many minutes each one takes.',
        ],
        [
          'Opisz, co możecie zrobić',
          'Raz dla całej organizacji: dodaj działania, które ma Twój zespół, na przykład odczyt monitoringu albo prośbę do klienta, i podaj, ile minut zajmuje każde z nich.',
        ],
      ),
      step(
        '/settings/actions',
        'planner-constraints',
        ['Say what is not allowed', 'If a customer must not be contacted, add a constraint with a reason. The plan will respect it.'],
        ['Zaznacz, czego nie wolno', 'Jeśli z klientem nie wolno się kontaktować, dodaj ograniczenie z powodem. Plan je uwzględni.'],
      ),
      step(
        '/campaigns',
        'campaigns-list',
        ['Open the campaign', 'Click the campaign you want to plan.'],
        ['Otwórz kampanię', 'Kliknij kampanię, dla której robisz plan.'],
      ),
      step(
        '/campaigns/:id?tab=plan',
        'gaps-time',
        ['Set the time', 'This is the gap planner for this one campaign. Move the slider to the time you have and see which installations it answers for.'],
        ['Ustaw czas', 'To planer luk dla tej jednej kampanii. Przesuń suwak na czas, jaki masz, i zobacz, za które instalacje da odpowiedź.'],
      ),
      step(
        '/campaigns/:id?tab=plan',
        'gaps-steps',
        ['Approve the steps', 'If the steps suit you, press [plan.approve] above the list and they become tasks in the campaign.'],
        ['Zatwierdź kroki', 'Jeśli kroki Ci odpowiadają, naciśnij nad listą [plan.approve], a staną się zadaniami kampanii.'],
      ),
    ],
  },
  {
    id: 'closure',
    topic: 'planning',
    roles: managers,
    title: { en: 'Close a campaign with evidence', pl: 'Zamknij kampanię z dowodem' },
    lead: { en: 'See what still blocks it, grant exceptions and keep the report.', pl: 'Zobacz, co jeszcze blokuje, przyznaj wyjątki i zachowaj raport.' },
    then: 'notice',
    steps: [
      step(
        '/campaigns',
        'campaigns-list',
        ['Open the campaign', 'Click the campaign you want to close.'],
        ['Otwórz kampanię', 'Kliknij kampanię, którą chcesz zamknąć.'],
      ),
      step(
        '/campaigns/:id',
        'campaign-scope',
        [
          'See what blocks it',
          'Installations that are affected or still to be checked block the closure. The column with the next step says what each of them needs. Where an update has to wait, grant an exception.',
        ],
        [
          'Zobacz, co blokuje',
          'Zamknięcie blokują instalacje podatne i te do sprawdzenia. Kolumna „Co dalej” mówi, czego potrzebuje każda z nich. Gdzie aktualizacja musi poczekać, przyznaj wyjątek.',
        ],
      ),
      step(
        '/campaigns/:id?tab=exceptions',
        'campaign-exceptions',
        [
          'Accept a risk for a time',
          'When an update has to wait, write the reason and the end date and press [exceptions.grant]. The state of the installation does not change and the report shows the exception separately.',
        ],
        [
          'Zaakceptuj ryzyko na czas',
          'Gdy aktualizacja musi poczekać, podaj powód i datę końca, a potem naciśnij [exceptions.grant]. Stan instalacji się nie zmienia, a raport pokazuje wyjątek osobno.',
        ],
        { unfold: true },
      ),
      step(
        '/campaigns/:id',
        '.campaign-head',
        [
          'Close it',
          'When nothing blocks any more, close the campaign here. If evidence expires or a new installation comes later, the campaign opens again by itself.',
        ],
        ['Zamknij', 'Gdy nic już nie blokuje, zamkniesz kampanię tutaj. Jeśli później dowód wygaśnie albo dojdzie nowa instalacja, kampania sama się otworzy.'],
      ),
      step(
        '/campaigns/:id?tab=reports',
        'campaign-reports',
        ['Keep the report', 'Press [reports.create]. It freezes what the evidence showed at this moment, and you can print it for a customer or an auditor.'],
        ['Zachowaj raport', 'Naciśnij [reports.create]. Raport zamraża to, co w tej chwili pokazywały dowody. Wydrukujesz go dla klienta albo audytora.'],
      ),
    ],
  },
  {
    id: 'campaign-read',
    topic: 'planning',
    title: { en: 'Check how a repair is going', pl: 'Sprawdź, jak idzie naprawa' },
    lead: {
      en: 'For everyone who has to report progress without running the campaign.',
      pl: 'Dla każdego, kto ma mówić o postępach, a sam nie prowadzi kampanii.',
    },
    steps: [
      step(
        '/campaigns',
        'campaigns-list',
        ['Open the campaign', 'The list shows how many installations are in scope, open tasks and the due date. Click a title to open a campaign.'],
        ['Otwórz kampanię', 'Lista pokazuje liczbę instalacji w zakresie, otwarte zadania i termin. Kliknij tytuł, aby otworzyć kampanię.'],
      ),
      step(
        '/campaigns/:id',
        'campaign-scope',
        [
          'How far it is',
          'The numbers above the list say how many installations are fixed, affected, still to be checked or excepted. An exception is an accepted risk, not a repair.',
        ],
        [
          'Jak daleko jest',
          'Liczby nad listą mówią, ile instalacji jest naprawionych, podatnych, do sprawdzenia i z wyjątkiem. Wyjątek to zaakceptowane ryzyko, a nie naprawa.',
        ],
      ),
      step(
        '/campaigns/:id?tab=reports',
        'campaign-reports',
        [
          'Take a report',
          'Saved reports can be downloaded here. The summary next to a report puts it into a few sentences for managers, operators or engineers.',
        ],
        ['Weź raport', 'Tu pobierzesz zapisane raporty. Podsumowanie obok raportu ujmuje go w kilku zdaniach dla zarządu, operatorów albo inżynierów.'],
      ),
    ],
  },

  {
    id: 'customer-scan',
    topic: 'communication',
    roles: editors,
    title: { en: 'Answer a customer’s scan', pl: 'Odpowiedz na skan klienta' },
    lead: {
      en: 'From the customer’s list of vulnerabilities to a reply they can read.',
      pl: 'Od listy podatności przysłanej przez klienta do odpowiedzi, którą przeczyta.',
    },
    steps: [
      step(
        '/customer-scans',
        'scan-form',
        ['Hand the list over', 'Choose the customer and drop their file, or paste the text of the e-mail. Then press [scans.submit].'],
        ['Wgraj listę', 'Wybierz klienta i upuść jego plik albo wklej treść e-maila. Potem naciśnij [scans.submit].'],
        { unfold: true },
      ),
      step('/customer-scans', 'scans-title', ['Open a list', 'Click a list to see the answers.'], ['Otwórz listę', 'Kliknij listę, aby zobaczyć odpowiedzi.']),
      step(
        '/customer-scans/:id',
        'scan-rows-title',
        [
          'Fill the gaps',
          'Every row shows the sentence the customer will read. Where it is still being checked, a link leads to what is missing. You can add a comment to any row.',
        ],
        [
          'Uzupełnij braki',
          'Każda pozycja pokazuje zdanie, które przeczyta klient. Tam, gdzie wciąż sprawdzamy, link prowadzi do tego, czego brakuje. Do każdej pozycji możesz dodać komentarz.',
        ],
      ),
      step(
        '/customer-scans/:id',
        'scan-reply',
        ['Take the reply', 'Choose the language and press [scans.downloadXlsx]. Aftory remembers what the customer was told and shows when an answer changes.'],
        ['Pobierz odpowiedź', 'Wybierz język i naciśnij [scans.downloadXlsx]. Aftory pamięta, co usłyszał klient, i pokazuje, gdy odpowiedź się zmieni.'],
      ),
    ],
  },
  {
    id: 'notice',
    topic: 'communication',
    roles: editors,
    title: { en: 'Send a security notice to customers', pl: 'Wyślij klientom komunikat bezpieczeństwa' },
    lead: {
      en: 'From confirmed contacts to a message that reaches only those concerned.',
      pl: 'Od potwierdzonych kontaktów do wiadomości, która trafia tylko do tych, których dotyczy.',
    },
    then: 'public-advisory',
    steps: [
      step(
        '/customers',
        'customers-title',
        ['Open the customer', 'A notice goes only to confirmed contacts, so start with them. Click a customer.'],
        ['Otwórz klienta', 'Komunikat trafia tylko do potwierdzonych kontaktów, więc zacznij od nich. Kliknij klienta.'],
      ),
      step(
        '/customers/:id?tab=contact',
        'security-contacts',
        [
          'Add and confirm a contact',
          'Enter the address and press [contacts.addSubmit]. Then check with the customer that it is right and press [contacts.confirm]. The confirmation lasts a year.',
        ],
        [
          'Dodaj i potwierdź kontakt',
          'Wpisz adres i naciśnij [contacts.addSubmit]. Potem upewnij się u klienta, że jest właściwy, i naciśnij [contacts.confirm]. Potwierdzenie jest ważne przez rok.',
        ],
        { unfold: true },
      ),
      step(
        '/customer-notices',
        'notices-list',
        [
          'Open or start a notice',
          'Monitoring may have prepared a draft already. If not, unfold [notices.start]. Click a vulnerability in the list to open its notice.',
        ],
        [
          'Otwórz lub rozpocznij komunikat',
          'Szkic mógł już przygotować monitoring. Jeśli nie, rozwiń [notices.start]. Kliknij podatność na liście, aby otworzyć jej komunikat.',
        ],
      ),
      step(
        '/customer-notices/:id',
        'notice-content',
        [
          'Check the text',
          'Read both languages and correct what you need. Every change makes a new revision. The preview below shows exactly what one customer receives.',
        ],
        [
          'Sprawdź treść',
          'Przeczytaj obie wersje językowe i popraw, co trzeba. Każda zmiana tworzy nową wersję. Podgląd poniżej pokazuje dokładnie to, co dostanie jeden klient.',
        ],
      ),
      step(
        '/customer-notices/:id?tab=recipients',
        'notice-recipients',
        [
          'Check who gets it',
          'Recipients come from evidence: customers who are affected, may be affected or still have to be checked. You can leave somebody out or add somebody, with a reason.',
        ],
        [
          'Sprawdź, kto dostanie',
          'Odbiorcy wynikają z dowodów: to klienci podatni, być może podatni i ci, których trzeba jeszcze sprawdzić. Możesz kogoś pominąć albo dodać, podając powód.',
        ],
      ),
      step(
        '/customer-notices/:id',
        'notice-decision',
        [
          'Submit, approve, send',
          'These are three separate decisions. Approval by an administrator or a security manager sends nothing yet. Only [notices.send] does, and only for people named in the sending rules.',
        ],
        [
          'Zgłoś, zaakceptuj, wyślij',
          'To trzy osobne decyzje. Akceptacja administratora lub menedżera bezpieczeństwa jeszcze niczego nie wysyła. Robi to dopiero [notices.send], i tylko u osób wskazanych w zasadach wysyłki.',
        ],
      ),
      step(
        '/customer-notices',
        'notice-settings',
        ['Set the sending rules', 'Choose who may send and whether a second person has to approve.'],
        ['Ustaw zasady wysyłki', 'Wybierz, kto może wysyłać i czy musi zaakceptować druga osoba.'],
        { roles: admin },
      ),
    ],
  },
  {
    id: 'public-advisory',
    topic: 'communication',
    roles: editors,
    title: { en: 'Publish an advisory for everyone', pl: 'Opublikuj komunikat dla wszystkich' },
    lead: {
      en: 'A signed page and a CSAF file for your website, without customer data.',
      pl: 'Podpisana strona i plik CSAF na Twoją witrynę, bez danych klientów.',
    },
    steps: [
      step(
        '/public-advisories/settings',
        'pubadv-settings',
        ['Say who publishes', 'Enter your organisation and the public signing key once. The private key never comes to Aftory.'],
        ['Podaj, kto publikuje', 'Raz wpisz dane organizacji i publiczny klucz podpisu. Klucz prywatny nigdy nie trafia do Aftory.'],
        { roles: admin },
      ),
      step(
        '/public-advisories',
        'pubadv-list',
        [
          'Open the advisory',
          'An advisory starts from an approved customer notice: open that notice and press [pubadv.start]. Those already started are listed here.',
        ],
        [
          'Otwórz komunikat',
          'Komunikat publiczny powstaje z zaakceptowanego komunikatu do klientów: otwórz go i naciśnij [pubadv.start]. Rozpoczęte są na tej liście.',
        ],
      ),
      step(
        '/public-advisories/:id',
        'pubadv-text',
        ['Check the text and versions', 'Anyone will be able to read this. Aftory stops a text that names a customer. Then press [pubadv.save].'],
        ['Sprawdź treść i wersje', 'To będzie mógł przeczytać każdy. Aftory zatrzyma tekst z nazwą klienta. Potem naciśnij [pubadv.save].'],
      ),
      step(
        '/public-advisories/:id?tab=publish',
        'pubadv-publish',
        [
          'Sign and publish',
          'Prepare a version, download the document, sign it on your computer with the command shown, and upload the signature. An administrator or a security manager then publishes it.',
        ],
        [
          'Podpisz i opublikuj',
          'Przygotuj wersję, pobierz dokument, podpisz go na swoim komputerze pokazanym poleceniem i wgraj podpis. Publikuje administrator albo menedżer bezpieczeństwa.',
        ],
      ),
      step(
        '/public-advisories/:id?tab=versions',
        'pubadv-versions',
        [
          'Put the files on your website',
          'Aftory puts nothing on the internet. Download the files of the newest version and place them at the address given in the advisory.',
        ],
        [
          'Umieść pliki na stronie',
          'Aftory niczego nie umieszcza w internecie. Pobierz pliki najnowszej wersji i umieść je pod adresem podanym w komunikacie.',
        ],
      ),
    ],
  },
  {
    id: 'customer-access',
    topic: 'communication',
    roles: editors,
    title: { en: 'Show a customer their own data', pl: 'Pokaż klientowi jego dane' },
    lead: { en: 'A private link, an encrypted file or a printed evidence pack.', pl: 'Prywatny link, zaszyfrowany plik albo pakiet dowodów do druku.' },
    steps: [
      step(
        '/customers',
        'customers-title',
        ['Open the customer', 'Click the customer you want to give the data to.'],
        ['Otwórz klienta', 'Kliknij klienta, któremu chcesz przekazać dane.'],
      ),
      step(
        '/customers/:id?tab=contact',
        'customer-access',
        [
          'Choose the way',
          '[caccess.new] keeps the data up to date and can be revoked. [caccess.file] works without the internet but cannot be taken back. [caccess.preview] shows the customer’s page first.',
        ],
        [
          'Wybierz sposób',
          '[caccess.new] pokazuje aktualne dane i można go odwołać. [caccess.file] działa bez internetu, ale nie da się go cofnąć. [caccess.preview] pokaże najpierw stronę klienta.',
        ],
        { roles: managers },
      ),
      step(
        '/customers/:id/customer-view',
        'cview-installations',
        [
          'See it as the customer does',
          'The customer sees only their own installations and the notices already sent to them. Other customers, drafts and reasons stay with you.',
        ],
        [
          'Zobacz to oczami klienta',
          'Klient widzi tylko swoje instalacje i wysłane do niego komunikaty. Inni klienci, szkice i uzasadnienia zostają u Ciebie.',
        ],
        { roles: managers },
      ),
      step(
        '/customers/:id?tab=contact',
        'customer-packs-title',
        [
          'Make an evidence pack',
          'Press [packs.create] for a document about every campaign that reached this customer: what was checked, with what evidence and until when it holds. It downloads as PDF.',
        ],
        [
          'Utwórz pakiet dowodów',
          'Naciśnij [packs.create], aby dostać dokument o każdej kampanii, która objęła tego klienta: co sprawdzono, jakim dowodem i do kiedy to obowiązuje. Pobierzesz go jako PDF.',
        ],
      ),
    ],
  },
  {
    id: 'intake',
    topic: 'communication',
    roles: managers,
    title: { en: 'Receive a vulnerability report from outside', pl: 'Przyjmij zgłoszenie podatności z zewnątrz' },
    lead: {
      en: 'Give researchers a contact, record their reports and keep the deadlines.',
      pl: 'Daj badaczom kontakt, zapisuj ich zgłoszenia i pilnuj terminów.',
    },
    then: 'cra',
    steps: [
      step(
        '/vulnerability-reports/settings',
        'intake-settings',
        ['Set contacts and deadlines', 'Say where reports should go and how quickly you answer.'],
        ['Ustaw kontakty i terminy', 'Podaj, dokąd wysyłać zgłoszenia i jak szybko odpowiadacie.'],
        { roles: admin },
      ),
      step(
        '/vulnerability-reports/settings',
        'intake-txt, intake-settings',
        ['Publish security.txt', 'Copy this file to your website. Researchers look there first.'],
        ['Opublikuj security.txt', 'Skopiuj ten plik na swoją stronę internetową. Badacze zaglądają tam najpierw.'],
        { roles: admin },
      ),
      step(
        '/vulnerability-reports',
        'intake-open',
        ['Record and open a report', 'Unfold [intake.record] at the top for a report that came by e-mail or phone. Then click a report to open it.'],
        [
          'Zapisz i otwórz zgłoszenie',
          'Rozwiń u góry [intake.record], jeśli zgłoszenie przyszło e-mailem lub telefonicznie. Potem kliknij zgłoszenie, aby je otworzyć.',
        ],
      ),
      step(
        '/vulnerability-reports/:id?tab=decision',
        'intake-step',
        [
          'Record your answer',
          'Aftory writes to nobody. Answer the reporter yourself and record here what you did and when. The deadlines are counted from these steps.',
        ],
        [
          'Zapisz odpowiedź',
          'Aftory do nikogo nie pisze. Odpowiedz osobie zgłaszającej samodzielnie, a tu zapisz, co i kiedy zrobiono. Z tych kroków liczą się terminy.',
        ],
      ),
      step(
        '/vulnerability-reports/:id?tab=decision',
        'intake-accept',
        [
          'Pass it on for assessment',
          'If the report makes sense, choose the product and its releases and press [intake.acceptButton]. Each release gets a finding to assess.',
        ],
        [
          'Przekaż do oceny',
          'Jeśli zgłoszenie ma sens, wybierz produkt i wydania, a potem naciśnij [intake.acceptButton]. Każde wydanie dostanie wynik do oceny.',
        ],
      ),
    ],
  },
  {
    id: 'cra',
    topic: 'communication',
    roles: managers,
    title: { en: 'Keep the CRA reporting deadlines', pl: 'Dotrzymaj terminów zgłoszeń CRA' },
    lead: {
      en: 'What to do when a vulnerability is being exploited or a severe incident happens.',
      pl: 'Co zrobić, gdy podatność jest wykorzystywana albo zdarzył się poważny incydent.',
    },
    steps: [
      step(
        '/cra',
        'cra-new',
        [
          'Open a case',
          'Choose a vulnerability or an incident and enter the moment you learned about it. The deadlines run from that time, so be exact. Then press [cra.openCase].',
        ],
        [
          'Otwórz sprawę',
          'Wybierz podatność albo incydent i podaj chwilę, w której się o tym dowiedzieliście. Od niej biegną terminy, więc podaj ją dokładnie. Potem naciśnij [cra.openCase].',
        ],
      ),
      step(
        '/cra',
        'cra-open',
        ['Open the case page', 'Each case shows its nearest deadline. Click a case.'],
        ['Wejdź do sprawy', 'Każda sprawa pokazuje najbliższy termin. Kliknij sprawę.'],
      ),
      step(
        '/cra/:id',
        'cra-clocks',
        [
          'Watch the deadlines',
          'An early warning is due in 24 hours, a notification in 72 hours, and a final report later. The table says which one comes next.',
        ],
        [
          'Pilnuj terminów',
          'Wczesne ostrzeżenie jest potrzebne w 24 godziny, zgłoszenie w 72 godziny, a sprawozdanie końcowe później. Tabela mówi, co jest następne.',
        ],
      ),
      step(
        '/cra/:id?tab=material',
        'cra-material',
        [
          'Take the ready material',
          'Aftory gathers what it already knows for each field. Copy it with [cra.material.copy], complete it and submit it yourself on the reporting platform.',
        ],
        [
          'Weź gotowy materiał',
          'Aftory zbiera to, co już wie, dla każdego pola. Skopiuj to przyciskiem [cra.material.copy], uzupełnij i samodzielnie złóż na platformie zgłoszeń.',
        ],
      ),
      step(
        '/cra/:id',
        'cra-record',
        ['Record that it was submitted', 'Aftory submits nothing and does not know that you did. Record the step with its time and the reference number.'],
        ['Zapisz, że złożono', 'Aftory niczego nie składa i sama nie wie, że zgłoszenie poszło. Zapisz krok z czasem i numerem referencyjnym.'],
      ),
    ],
  },

  {
    id: 'my-alerts',
    topic: 'organisation',
    title: { en: 'Choose how you are told about alerts', pl: 'Wybierz, jak dowiadujesz się o alertach' },
    lead: { en: 'Confirm your e-mail address or phone number.', pl: 'Potwierdź swój adres e-mail albo numer telefonu.' },
    steps: [
      step(
        '/account/alerts',
        'my-contacts',
        ['Confirm your address', 'Enter an address or a number and press [myAlerts.add]. Type in the code you receive.'],
        ['Potwierdź adres', 'Wpisz adres albo numer i naciśnij [myAlerts.add]. Przepisz otrzymany kod.'],
      ),
      step(
        '/account/alerts',
        'my-prefs',
        ['Choose the channels', 'Tick where you want to be told. Which alerts reach you is decided by the rules an administrator sets.'],
        ['Wybierz kanały', 'Zaznacz, gdzie chcesz dostawać wiadomości. O tym, które alerty do Ciebie trafią, decydują reguły ustawione przez administratora.'],
      ),
    ],
  },
  {
    id: 'teams',
    topic: 'organisation',
    title: { en: 'See and set who is on call', pl: 'Sprawdź i ustaw, kto ma dyżur' },
    lead: { en: 'Departments, their products, turns and stand-ins.', pl: 'Działy, ich produkty, dyżury i zastępstwa.' },
    then: 'alert-rules',
    steps: [
      step(
        '/teams',
        'main',
        ['Find whom to call', 'Every team shows who is on call now and who comes next. The label on the right says how many of its alerts wait for somebody.'],
        ['Znajdź, do kogo dzwonić', 'Każdy zespół pokazuje, kto ma teraz dyżur i kto jest następny. Etykieta po prawej mówi, ile jego alertów czeka na kogoś.'],
      ),
      step(
        '/teams',
        'main',
        [
          'Set up a team',
          'An administrator presses [teams.add], chooses members, products and the order of turns. From then on alerts of these products belong to this team.',
        ],
        [
          'Utwórz zespół',
          'Administrator naciska [teams.add], wybiera członków, produkty i kolejność dyżurów. Od tej chwili alerty tych produktów należą do tego zespołu.',
        ],
      ),
      step(
        '/teams',
        'main',
        ['Plan a stand-in', 'Members of a team press [teams.standIn] when somebody is ill or away. The turn comes back by itself afterwards.'],
        ['Zaplanuj zastępstwo', 'Członkowie zespołu naciskają [teams.standIn], gdy ktoś choruje albo wyjeżdża. Potem dyżur wraca sam.'],
      ),
    ],
  },
  {
    id: 'alert-rules',
    topic: 'organisation',
    roles: admin,
    title: { en: 'Set up who hears about an alert', pl: 'Ustaw, kto dowie się o alercie' },
    lead: {
      en: 'Rules for people, and webhooks for Slack, Teams or your own system.',
      pl: 'Reguły dla ludzi oraz webhooki dla Slacka, Teams albo własnego systemu.',
    },
    then: 'flows',
    steps: [
      step(
        '/administration/alert-rules',
        'rules-list',
        [
          'Add a rule',
          'Press [rules.add]. Say from which priority, for which products, whom to tell and who is next when nobody reacts. Without a rule an alert waits only on its page.',
        ],
        [
          'Dodaj regułę',
          'Naciśnij [rules.add]. Określ, od jakiego priorytetu, dla których produktów, kogo powiadomić i kto jest następny, gdy nikt nie zareaguje. Bez reguły alert czeka tylko na swojej stronie.',
        ],
      ),
      step(
        '/administration/alert-rules',
        'rules-channels',
        ['Check the channels', 'Alerts in the app always work. E-mail and SMS have to be set up first by whoever runs this installation.'],
        ['Sprawdź kanały', 'Alerty w aplikacji działają zawsze. E-mail i SMS musi najpierw ustawić osoba, która utrzymuje tę instalację.'],
      ),
      step(
        '/administration/alert-rules',
        'deadlines',
        [
          'Set deadlines',
          'Say how long you give yourselves to acknowledge, assess and close an alert of each priority. Whoever answers for it is warned before the time runs out.',
        ],
        [
          'Ustal terminy',
          'Określ, ile czasu dajecie sobie na potwierdzenie, ocenę i zamknięcie alertu o danym priorytecie. Odpowiedzialna osoba dostanie ostrzeżenie przed terminem.',
        ],
      ),
      step(
        '/administration/alert-rules',
        'hooks-list',
        [
          'Connect Slack or Teams',
          'Paste the address of the webhook, choose what to send and press [hooks.add]. The address’s host has to be on the list of allowed ones.',
        ],
        ['Podłącz Slacka lub Teams', 'Wklej adres webhooka, wybierz, co wysyłać, i naciśnij [hooks.add]. Host tego adresu musi być na liście dozwolonych.'],
        { unfold: true },
      ),
      step(
        '/administration/alert-rules',
        'hooks-list',
        ['Send a test', 'Press [hooks.test] next to the webhook and look for the message on the other side.'],
        ['Wyślij próbę', 'Naciśnij [hooks.test] przy webhooku i sprawdź, czy wiadomość dotarła.'],
      ),
    ],
  },
  {
    id: 'flows',
    topic: 'organisation',
    roles: admin,
    title: { en: 'Let Aftory act on its own', pl: 'Niech Aftory działa samo' },
    lead: { en: 'When this happens to an alert, do that.', pl: 'Gdy z alertem dzieje się to, zrób tamto.' },
    then: 'my-alerts',
    steps: [
      step(
        '/flows',
        'main',
        [
          'Read a flow',
          'Read it from left to right: when, if, then. A flow reacts only to what happens after it was saved. It never sends anything to customers.',
        ],
        [
          'Przeczytaj przepływ',
          'Czytaj od lewej do prawej: gdy, jeśli, to. Przepływ reaguje tylko na to, co wydarzy się po zapisaniu. Nigdy nie wysyła niczego do klientów.',
        ],
      ),
      step(
        '/flows',
        'main',
        [
          'Add your own',
          'An administrator presses [flows.add] and starts from an example or an empty form. The form says how often the flow would have run in the last 30 days, so you can see whether it is too chatty.',
        ],
        [
          'Dodaj własny',
          'Administrator naciska [flows.add] i zaczyna od przykładu albo od pustego formularza. Formularz mówi, ile razy przepływ uruchomiłby się w ostatnich 30 dniach, więc widać, czy nie będzie zbyt częsty.',
        ],
      ),
      step(
        '/flows',
        'main',
        ['Check what it did', 'Press [flows.history]. Every action says whether it was done, and if it was skipped, why.'],
        ['Sprawdź, co zrobił', 'Naciśnij [flows.history]. Przy każdym działaniu widać, czy zostało zrobione, a jeśli je pominięto, to dlaczego.'],
      ),
    ],
  },
  {
    id: 'mail',
    topic: 'organisation',
    roles: ['administrator'],
    title: { en: 'Set up the mailbox', pl: 'Ustaw skrzynkę pocztową' },
    lead: {
      en: 'Let Aftory e-mail invitations, links for a new password, alerts and customer notices.',
      pl: 'Pozwól Aftory wysyłać e-mailem zaproszenia, linki do nowego hasła, alerty i komunikaty do klientów.',
    },
    steps: [
      step(
        '/administration/mail',
        'mail-title',
        [
          'Give the mail server and the sender',
          'Your mail provider or IT department knows the server name, the user name and the password. [mail.fromAddress] is what recipients see. The password is stored encrypted and never shown again.',
        ],
        [
          'Podaj serwer pocztowy i nadawcę',
          'Nazwę serwera, użytkownika i hasło zna dostawca poczty albo dział IT. [mail.fromAddress] widzą odbiorcy. Hasło jest przechowywane w postaci zaszyfrowanej i nigdy więcej nie jest pokazywane.',
        ],
      ),
      step(
        '/administration/mail',
        'mail-title',
        [
          'Check with a test message',
          'Type your own address in [mail.testTo] and press [mail.save]. Aftory saves the settings only when the server takes the message, and otherwise says what was wrong. See whether it arrived, also among the spam.',
        ],
        [
          'Sprawdź wiadomością próbną',
          'Wpisz swój adres w polu [mail.testTo] i naciśnij [mail.save]. Aftory zapisze ustawienia tylko wtedy, gdy serwer przyjmie wiadomość, a w przeciwnym razie powie, co jest nie tak. Sprawdź, czy dotarła, także w spamie.',
        ],
      ),
    ],
  },

  {
    id: 'api-token',
    topic: 'organisation',
    title: { en: 'Read data with a script', pl: 'Czytaj dane ze skryptu' },
    lead: { en: 'A personal token for a report, a dashboard or a pipeline.', pl: 'Osobisty token do raportu, dashboardu albo pipeline’u.' },
    steps: [
      step(
        '/api-tokens',
        'tokens-new',
        [
          'Issue a token',
          'Name it after its purpose, choose how long it lasts and press [tokens.issue]. Copy it at once, because it is not shown again. It reads only what you may read.',
        ],
        [
          'Wydaj token',
          'Nazwij go zgodnie z przeznaczeniem, wybierz ważność i naciśnij [tokens.issue]. Skopiuj go od razu, bo nie zobaczysz go ponownie. Czyta tylko to, co Ty możesz czytać.',
        ],
      ),
      step(
        '/api-tokens',
        'tokens-use',
        ['Use it', 'Here is a ready example of a call. If a token leaks or is no longer needed, revoke it on this page.'],
        ['Użyj go', 'Tu jest gotowy przykład wywołania. Jeśli token wycieknie albo przestanie być potrzebny, odwołaj go na tej stronie.'],
      ),
    ],
  },
  {
    id: 'ai-assistant',
    topic: 'organisation',
    title: {
      en: 'Connect your AI assistant',
      pl: 'Połącz swojego asystenta AI',
    },
    lead: {
      en: 'Ask about your data in the assistant you already use, such as Claude.',
      pl: 'Pytaj o swoje dane w asystencie, którego już używasz, na przykład w Claude.',
    },
    steps: [
      step(
        '/ai-assistant',
        'assistant-access',
        [
          'See whether it is allowed',
          'An administrator decides here whether assistants may read data and whether they see names. The answers leave Aftory for the company that runs the assistant, so [assistant.mode.names_hidden] is the safer start.',
        ],
        [
          'Sprawdź, czy to dozwolone',
          'Tutaj administrator decyduje, czy asystenci mogą czytać dane i czy widzą nazwy. Odpowiedzi wychodzą z Aftory do firmy, która prowadzi asystenta, dlatego bezpieczniej zacząć od [assistant.mode.names_hidden].',
        ],
      ),
      step(
        '/ai-assistant',
        'assistant-connect, assistant-access',
        [
          'Connect it',
          'When access is on, choose your assistant and press [assistant.issue]. The instructions already contain the address and the key. The key is shown once.',
        ],
        ['Połącz go', 'Gdy dostęp jest włączony, wybierz asystenta i naciśnij [assistant.issue]. Instrukcja zawiera już adres i klucz. Klucz widać tylko raz.'],
      ),
      step(
        '/ai-assistant',
        'assistant-samples',
        ['Ask', 'Here are questions to start with. Every answer comes with links to the records in Aftory, where you can check it.'],
        ['Zapytaj', 'Tu są pytania na początek. Każda odpowiedź ma linki do rekordów w Aftory, gdzie możesz ją sprawdzić.'],
      ),
    ],
  },
  {
    id: 'audit',
    topic: 'organisation',
    roles: managers,
    title: { en: 'Find out who changed what', pl: 'Sprawdź, kto co zmienił' },
    lead: { en: 'The audit trail keeps every change and every refused attempt.', pl: 'Dziennik audytu przechowuje każdą zmianę i każdą odrzuconą próbę.' },
    steps: [
      step(
        '/administration/audit',
        'audit-title',
        [
          'Read the trail',
          'The newest entries come first. Unfold the details to see the record concerned. Nobody can edit or delete an entry, not even an administrator.',
        ],
        [
          'Przejrzyj dziennik',
          'Najnowsze wpisy są pierwsze. Rozwiń szczegóły, aby zobaczyć, którego rekordu dotyczą. Wpisu nie może zmienić ani usunąć nikt, także administrator.',
        ],
      ),
    ],
  },
  {
    id: 'ai',
    topic: 'organisation',
    roles: admin,
    title: { en: 'Decide about help from AI', pl: 'Zdecyduj o pomocy AI' },
    lead: { en: 'It is off by default and everything works without it.', pl: 'Domyślnie jest wyłączone i wszystko działa bez niego.' },
    steps: [
      step(
        '/administration/ai',
        'ai-status',
        ['See whether it is possible', 'Whoever runs this installation has to allow AI first. This section says whether they did.'],
        ['Zobacz, czy to możliwe', 'Najpierw musi pozwolić na AI osoba, która utrzymuje tę instalację. Ta sekcja mówi, czy tak jest.'],
      ),
      step(
        '/administration/ai',
        'ai-settings',
        [
          'Choose the mode and functions',
          'With a local model the data stay on your servers. Tick only the functions you need and press [ai.save]. AI only explains and drafts. It decides nothing and sends nothing.',
        ],
        [
          'Wybierz tryb i funkcje',
          'Przy modelu lokalnym dane zostają na Waszych serwerach. Zaznacz tylko potrzebne funkcje i naciśnij [ai.save]. AI tylko objaśnia i pisze szkice. O niczym nie decyduje i niczego nie wysyła.',
        ],
      ),
      step(
        '/administration/ai',
        'ai-test',
        ['Test it', 'Press [ai.test.run]. The question is invented and holds none of your data.'],
        ['Sprawdź', 'Naciśnij [ai.test.run]. Pytanie jest wymyślone i nie zawiera żadnych Waszych danych.'],
      ),
    ],
  },
  {
    id: 'license',
    topic: 'organisation',
    roles: admin,
    title: { en: 'Check the licence and the version', pl: 'Sprawdź licencję i wersję' },
    lead: { en: 'How many installations you may add and what a new version changed.', pl: 'Ile instalacji możesz dodać i co zmieniła nowa wersja.' },
    steps: [
      step(
        '/administration/license',
        'license-standing',
        [
          'What the licence covers',
          'Compare the active installations with the limit. Reaching the limit only stops adding more. Reading, assessments and reports keep working.',
        ],
        [
          'Co obejmuje licencja',
          'Porównaj aktywne instalacje z limitem. Przekroczenie blokuje tylko dodawanie kolejnych. Odczyt, oceny i raporty działają dalej.',
        ],
      ),
      step(
        '/administration/license',
        'license-key, license-standing',
        [
          'Enter a key',
          'Paste the whole key and press [license.save]. It is checked on this server, without the internet. A version that does not check licences has no field for it.',
        ],
        [
          'Wpisz klucz',
          'Wklej cały klucz i naciśnij [license.save]. Jest sprawdzany na tym serwerze, bez internetu. Wersja, która nie sprawdza licencji, nie ma tego pola.',
        ],
      ),
      step(
        '/about',
        'about-version',
        ['What changed', 'The number of the running version and the list of changes in every release. Give this number when you ask for help.'],
        ['Co się zmieniło', 'Numer działającej wersji i lista zmian w każdym wydaniu. Podaj ten numer, gdy prosisz o pomoc.'],
      ),
    ],
  },
];

const holds = (roles: readonly Role[], wanted?: readonly Role[]) => !wanted || wanted.some((r) => roles.includes(r));

/**
 * The guides somebody with these roles can carry out, each with the steps that are theirs. A person limited to chosen
 * products cannot open the screens of the whole organisation: a guide that starts there is not theirs either (PSCP-149).
 */
export const guidesFor = (roles: readonly Role[], limited = false): Guide[] => {
  const closed = (s: Step | undefined) => limited && !!s && isWholeOrganisation(pathOf(s.at));
  return guides
    .filter((g) => holds(roles, g.roles) && !closed(g.steps[0]))
    .map((g) => ({
      ...g,
      steps: g.steps.filter((s) => holds(roles, s.roles) && !closed(s)),
    }));
};

const patterns = new Map<string, RegExp>();
const pathOf = (address: string) => address.split('?')[0] ?? '';
const tabOf = (address: string) => new URLSearchParams(address.split('?')[1]).get('tab');

/** Whether the address is the page the step is about, on any of its tabs. */
export function isOnScreen(at: string, address: string): boolean {
  const screen = pathOf(at);
  let pattern = patterns.get(screen);
  if (!pattern) {
    pattern = new RegExp(`^${screen.replace(':id', '[0-9a-f-]{36}')}$`, 'i');
    patterns.set(screen, pattern);
  }
  return pattern.test(pathOf(address));
}

/** Whether the address is the page and the tab the step is about. */
export const isAt = (at: string, address: string) => isOnScreen(at, address) && tabOf(at) === tabOf(address);

/** The part of an address that says which screen it is: the path and the tab, without filters. */
export const screenOf = (address: string) => (tabOf(address) ? `${pathOf(address)}?tab=${tabOf(address)}` : pathOf(address));

/** The record at this address, opened on the tab the step is about. */
export const tabbed = (address: string, at: string) => (tabOf(at) === tabOf(address) ? address : screenOf(`${pathOf(address)}?${at.split('?')[1] ?? ''}`));

/** Whether the step needs a record chosen first, so it has no address of its own. */
export const needsRecord = (step: Step) => step.at.includes(':id');

/** A text cut into plain pieces and names of buttons; "{n}" and the like, filled in on the button, are left out. */
export function pieces(text: string, label: (key: string) => string): { text: string; label: boolean }[] {
  return text
    .split(/\[([\w.-]+)\]/)
    .map((part, i) =>
      i % 2
        ? {
            text: label(part)
              .replace(/\s*[({]*\{\w+\}\)?/g, '')
              .replace(/…$/, ''),
            label: true,
          }
        : { text: part, label: false },
    )
    .filter((p) => p.text !== '');
}
