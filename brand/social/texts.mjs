// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Ready-to-paste texts for the profiles, posts and ads. guide.mjs checks the
// character limits and writes them into the kit as CZYTAJ-TO.md.
export const REPO = 'https://github.com/patrykj369/aftory';

// files: [path in the kit, what it is, where it goes]; {lang} becomes pl or en
export const profiles = [
  {
    id: 'linkedin', name: 'LinkedIn',
    files: [['linkedin/avatar-400.png', 'Logo strony', 'Strona firmowa → Edytuj stronę → Logo'], ['linkedin/strona-firmowa-tlo-1512x256-{lang}.png', 'Tło strony firmowej', 'Strona firmowa → Edytuj stronę → Zdjęcie w tle'], ['linkedin/profil-osobisty-tlo-1584x396-{lang}.png', 'Tło Twojego profilu osobistego', 'Profil → ołówek na zdjęciu w tle']],
    note: 'Plik tła ma podwójną rozdzielczość. Lewy dolny róg jest pusty, bo przykrywa go logo.',
    bio: { max: 120, label: 'Slogan strony', pl: 'Pokazuje, które instalacje u klientów mają już poprawkę bezpieczeństwa, a których nikt nie potwierdził.', en: 'Shows which customer installations already run a security fix and which ones nobody has confirmed.' },
    about: { max: 2000, label: 'Informacje', pl: 'Aftory to narzędzie dla firm, których oprogramowanie działa u klientów. Zbiera dane z wydań, wdrożeń i działających aplikacji. Przy każdej instalacji pokazuje, czy poprawka bezpieczeństwa naprawdę tam działa, czy tylko została wysłana, czy nikt jeszcze tego nie sprawdził.\n\nInstalujesz je na własnym serwerze z Linuksem i Dockerem, więc dane o wydaniach, klientach i dowodach zostają u Ciebie. Aftory niczego nie uruchamia u klientów i nie przechowuje haseł do ich systemów.\n\nKod jest dostępny na licencji PolyForm Noncommercial 1.0.0. Do użytku niekomercyjnego Aftory jest bezpłatne, a w firmie do 10 aktywnych instalacji po potwierdzeniu e-mailem; powyżej jest publiczny cennik.', en: 'Aftory is a tool for companies whose software is installed at their customers. It collects data from releases, deployments and running applications. For every installation it shows whether a security fix really runs there, was only shipped, or hasn’t been checked by anyone yet.\n\nYou install it on your own server with Linux and Docker, so data about releases, customers and evidence stays with you. Aftory runs nothing at your customers and stores no passwords to their systems.\n\nThe source is available under PolyForm Noncommercial 1.0.0. Aftory is free for noncommercial use, and in a company for up to 10 active installations once confirmed by email; above that there is a public price list.' },
  },
  {
    id: 'x', name: 'X',
    files: [['x/avatar-400.png', 'Zdjęcie profilowe', 'Profil → Edytuj profil'], ['x/naglowek-1500x500-{lang}.png', 'Nagłówek', 'Profil → Edytuj profil']],
    note: 'Tekst stoi wyżej, niż sięga kółko ze zdjęciem profilowym.',
    bio: { max: 160, label: 'Bio', pl: 'Śledzenie poprawek bezpieczeństwa u klientów. Która instalacja ma poprawkę, a której nikt nie sprawdził. Instalujesz na swoim serwerze.', en: 'Tracking security fixes at your customers. Which installations run the fix, and which ones nobody has checked. Runs on your own server.' },
  },
  {
    id: 'facebook', name: 'Facebook',
    files: [['facebook/avatar-720.png', 'Zdjęcie profilowe', 'Strona → ikona aparatu na zdjęciu'], ['facebook/okladka-851x315-{lang}.png', 'Zdjęcie w tle', 'Strona → Edytuj zdjęcie w tle']],
    note: 'Telefon ucina boki okładki, dlatego tekst jest bliżej środka.',
    bio: { max: 101, label: 'Krótki opis', pl: 'Pokazuje, które instalacje u klientów mają już poprawkę bezpieczeństwa.', en: 'Shows which customer installations already run a security fix.' },
  },
  {
    id: 'instagram', name: 'Instagram',
    files: [['instagram/avatar-1080.png', 'Zdjęcie profilowe', 'Profil → Edytuj profil'], ['instagram/wyroznione', 'Okładki wyróżnionych relacji (5 ikon)', 'Wyróżniona relacja → Edytuj → Edytuj okładkę']],
    note: 'Instagram nie ma banera. Siatkę profilu budują posty 1080 × 1350.',
    bio: { max: 150, label: 'Biogram', pl: 'Śledzenie poprawek bezpieczeństwa u klientów.\nInstalujesz na swoim serwerze.\nKod i dokumentacja na GitHubie.', en: 'Tracking security fixes at your customers.\nRuns on your own server.\nSource and docs on GitHub.' },
  },
  {
    id: 'reddit', name: 'Reddit',
    files: [['reddit/avatar-256.png', 'Ikona społeczności', 'Mod Tools → Look and Feel'], ['reddit/baner-komputer-1920x384-{lang}.jpg', 'Baner na komputerze', 'Mod Tools → Look and Feel'], ['reddit/baner-telefon-1600x480.jpg', 'Baner na telefonie', 'Mod Tools → Look and Feel']],
    note: 'Baner na telefon jest bez tekstu, bo aplikacja kładzie na nim nazwę społeczności.',
    bio: { max: 500, label: 'Opis społeczności', pl: 'Rozmowy o Aftory, narzędziu do śledzenia poprawek bezpieczeństwa w oprogramowaniu zainstalowanym u klientów. Pytania o instalację, integracje, pomysły i błędy.', en: 'Everything about Aftory, a self-hosted tool that tracks security fixes in software installed at customers. Questions about setup and integrations, ideas and bug reports.' },
  },
  {
    id: 'discord', name: 'Discord',
    files: [['discord/avatar-512.png', 'Ikona serwera', 'Ustawienia serwera → Profil serwera'], ['discord/baner-serwera-960x540.png', 'Baner serwera', 'Ustawienia serwera → Profil serwera (2. poziom ulepszeń)'], ['discord/tlo-zaproszenia-1920x1080.png', 'Tło zaproszenia', 'Ustawienia serwera → Zaproszenia (1. poziom ulepszeń)'], ['discord/emoji', '8 emoji z minami Afiego', 'Ustawienia serwera → Emoji'], ['discord/naklejki', '8 naklejek z Afim', 'Ustawienia serwera → Naklejki']],
    note: 'Baner i tło zaproszenia odblokowują się dopiero z ulepszeniami serwera. Ikonę i emoji wgrasz od razu, naklejek zmieści się na początek 5.',
    bio: { max: 120, label: 'Opis serwera', pl: 'Pytania, pomysły i nowości o Aftory: śledzeniu poprawek bezpieczeństwa u klientów.', en: 'Questions, ideas and news about Aftory: tracking security fixes at your customers.' },
  },
  {
    id: 'github', name: 'GitHub',
    files: [['github/social-preview-1280x640-{lang}.png', 'Podgląd linku do repozytorium', 'Repozytorium → Settings → General → Social preview'], ['github/readme-baner-1280x426-{lang}.png', 'Baner do README', 'Na górę README.md, jeśli chcesz'], ['github/avatar-500.png', 'Awatar organizacji', 'Tylko gdy założysz organizację Aftory. Zdjęcia na koncie osobistym nie zmieniaj']],
    note: 'Podgląd linku widać wszędzie, gdzie ktoś wklei adres repozytorium, więc warto wgrać go w pierwszej kolejności.',
    bio: { max: 350, label: 'Opis repozytorium', pl: 'Śledzenie poprawek bezpieczeństwa w oprogramowaniu zainstalowanym u klientów. Dowody z działających aplikacji, instalacja na własnym serwerze.', en: 'Track security fixes in software installed at your customers. Evidence from running applications, self-hosted.' },
  },
];

// in the suggested order of publishing; ids match copy.mjs
export const captions = {
  'poprawka-wydana': {
    pl: 'Poprawka bezpieczeństwa wyszła, ticket jest zamknięty. A u ilu klientów ta wersja naprawdę działa?\n\nAftory zbiera dane z wydań, wdrożeń i działających aplikacji. Przy każdej instalacji pokazuje, czy poprawka tam jest, czy tylko została wysłana, czy nikt tego jeszcze nie sprawdził.\n\nInstalujesz je na swoim serwerze. Kod i dokumentacja: ' + REPO,
    en: 'The security fix is out and the ticket is closed. At how many customers does that version really run?\n\nAftory collects data from releases, deployments and running applications. For every installation it shows whether the fix is there, was only shipped, or hasn’t been checked by anyone yet.\n\nYou install it on your own server. Source and docs: ' + REPO,
    x: { pl: 'Poprawka bezpieczeństwa wyszła, ticket jest zamknięty. A u ilu klientów ta wersja naprawdę działa? Aftory pokazuje to dla każdej instalacji osobno. Instalujesz na swoim serwerze: ' + REPO, en: 'The security fix is out and the ticket is closed. At how many customers does that version really run? Aftory shows it for every installation separately, on your own server: ' + REPO },
    alt: { pl: 'Rząd szaf serwerowych na ciemnym tle, na pierwszej siedzi Afi, niebieska maskotka Aftory. Napis: Poprawka wydana. Teraz to udowodnij.', en: 'A row of server racks on a dark background with Afi, Aftory’s blue mascot, on the first one. Text: Fix shipped. Now prove it.' },
  },
  'czterdziesci-dni': {
    pl: 'Jedna poprawka, trzy instalacje i czterdzieści dni.\n\nKlient pobiera instalator, pipeline zgłasza wdrożenie, przychodzi sprawdzenie z działającej aplikacji. Potem ktoś przywraca starą wersję, a jedna stacja robocza milknie. Ticket przez cały ten czas mówi „naprawione”.\n\nJak u Was wygląda czterdziesty dzień po wydaniu poprawki?',
    en: 'One fix, three installations and forty days.\n\nThe customer downloads the installer, the pipeline reports a deployment, a check of the running app comes in. Then someone restores the old version and one workstation goes quiet. All that time the ticket says fixed.\n\nWhat does day forty after a fix look like for you?',
    x: { pl: 'Jedna poprawka, trzy instalacje i czterdzieści dni. Ticket przez cały czas mówi „naprawione”, a na końcu potwierdzona jest jedna instalacja z trzech.\n\nJak u Was wygląda czterdziesty dzień po wydaniu poprawki?', en: 'One fix, three installations and forty days. The ticket says fixed all along, and in the end one installation out of three is confirmed.\n\nWhat does day forty after a fix look like for you?' },
    alt: { pl: 'Karuzela siedmiu plansz: stan trzech instalacji w dniach 0, 2, 5, 9 i 40 po wydaniu poprawki 4.2.1.', en: 'A carousel of seven slides: the state of three installations on days 0, 2, 5, 9 and 40 after the release of fix 4.2.1.' },
  },
  'opublikowana-potwierdzona': {
    pl: 'Dwie liczby, które łatwo pomylić: ile razy poprawkę wysłano i ile razy ktoś sprawdził, że działa.\n\nW tym przykładzie to 3 z 3 i 1 z 3. Aftory pokazuje obie obok siebie.',
    en: 'Two numbers that are easy to mix up: how many times a fix was shipped and how many times someone checked that it runs.\n\nIn this example it’s 3 of 3 and 1 of 3. Aftory shows both side by side.',
    alt: { pl: 'Napis: Opublikowana poprawka 3 z 3, potwierdzona poprawka 1 z 3. W rogu nieufnie patrzący Afi.', en: 'Text: Published fix 3 of 3, verified fix 1 of 3. A doubtful Afi in the corner.' },
  },
  'kazdy-serwer-osobno': {
    pl: 'Klient ma cztery serwery. Jeden potwierdził nową wersję, jeden wrócił do starej, jeden dawno się nie odzywał, a o czwartym nie wiadomo nic.\n\nAftory nie zrobi z tego jednego zielonego znaczka. Każdy serwer ma swój stan, a brak danych zostaje opisany jako „nieznany”.',
    en: 'A customer has four servers. One confirmed the new version, one went back to the old one, one has been quiet for a long time, and nothing is known about the fourth.\n\nAftory won’t turn that into one green tick. Each server has its own state, and missing data is written down as unknown.',
    x: { pl: 'Klient ma cztery serwery. Jeden potwierdził nową wersję, jeden wrócił do starej, jeden dawno milczy, a o czwartym nie wiadomo nic. W Aftory każdy ma swój stan, a brak danych jest opisany jako „nieznany”.', en: 'A customer has four servers. One confirmed the new version, one went back, one has been quiet for long, and nothing is known about the fourth. In Aftory each has its own state, and missing data is written down as unknown.' },
    alt: { pl: 'Moduł wydania 4.2.1 z czterema gniazdami: potwierdzony, podatny, nieaktualny i puste gniazdo opisane jako nieznany.', en: 'The release module of 4.2.1 with four sockets: verified, affected, out of date and an empty one labelled unknown.' },
  },
  'dwa-buildy': {
    pl: 'Ten sam numer wersji, dwa różne buildy. Zdarza się po powtórzonym buildzie albo poprawce wypuszczonej w pośpiechu.\n\nAftory rozpoznaje build po skrócie sha256 i trzyma przy nim SBOM. Dzięki temu wiadomo, który z nich działa u klienta.',
    en: 'The same version number, two different builds. It happens after a repeated build or a fix pushed out in a hurry.\n\nAftory identifies a build by its sha256 digest and keeps its SBOM next to it. So you know which one runs at the customer.',
    alt: { pl: 'Dwa ekrany z wydaniem 4.2.1: build-431 i build-432, z różnymi skrótami sha256.', en: 'Two screens with release 4.2.1: build-431 and build-432, with different sha256 digests.' },
  },
  'skad-ten-stan': {
    pl: '„Skąd wiemy, że to jest naprawione?” Po miesiącu trudno odpowiedzieć z pamięci.\n\nW Aftory przy każdym stanie jest rekord: skąd przyszła informacja, jak ją zebrano, kiedy i jak długo jest ważna. Nowe dane dopisują się do historii i niczego z niej nie usuwają.',
    en: '“How do we know this is fixed?” A month later that’s hard to answer from memory.\n\nIn Aftory every state has a record: where the information came from, how it was collected, when, and how long it counts. New data is added to the history and removes nothing from it.',
    alt: { pl: 'Ekran Aftory z rekordem dowodu: źródło, metoda, zakres, czas obserwacji, build i wynik. Obok skupiony Afi.', en: 'An Aftory screen with an evidence record: source, method, scope, time observed, build and result. A focused Afi beside it.' },
  },
  'kampania-czeka': {
    pl: 'Trzy instalacje z czterech są potwierdzone. Czwarta przysłała tylko wiadomość „zaktualizowaliśmy”.\n\nW Aftory taka kampania zostaje otwarta. Widać, czego brakuje i do kogo zadzwonić.',
    en: 'Three of four installations are confirmed. The fourth only sent a message: “we updated”.\n\nIn Aftory a campaign like this stays open. You can see what is missing and whom to call.',
    alt: { pl: 'Ekran kampanii C-0142: trzy instalacje potwierdzone, jedna nieznana, zamknięcie kampanii zablokowane.', en: 'The screen of campaign C-0142: three installations confirmed, one unknown, closing the campaign is blocked.' },
  },
  'wszystkie-instalacje': {
    pl: 'Część klientów w chmurze, część na własnych serwerach, do tego pojedyncze stacje robocze. Kto dziś ma którą wersję?\n\nAftory trzyma to na jednej liście: wersja, ostatnie wdrożenie i ostatnie sprawdzenie działającej aplikacji. Listę można zacząć od importu z pliku CSV.',
    en: 'Some customers in the cloud, some on their own servers, plus a few single workstations. Who runs which version today?\n\nAftory keeps it in one list: the version, the last deployment and the last check of the running app. You can start the list by importing a CSV file.',
    alt: { pl: 'Szafy serwerowe i stacja robocza z etykietami trzech klientów: potwierdzone, podatne i nieaktualne.', en: 'Server racks and a workstation with labels of three customers: verified, affected and out of date.' },
  },
  'czego-nie-robi': {
    pl: 'Zanim ktoś zapyta: nie, Aftory nie loguje się na serwery Twoich klientów.\n\nOdbiera dane, które mu wyślesz: manifesty, zdarzenia i importy. Nie uruchamia poleceń, nie trzyma haseł do cudzych systemów i nie instaluje poprawek za Ciebie.',
    en: 'Before anyone asks: no, Aftory doesn’t log in to your customers’ servers.\n\nIt takes in the data you send it: manifests, events and imports. It runs no commands, keeps no passwords to other people’s systems and doesn’t install fixes for you.',
    alt: { pl: 'Lista: tylko odczyt, bez haseł klientów, nie łata sam. Obok mrugający Afi.', en: 'A list: read-only, no customer passwords, no automatic patching. A winking Afi beside it.' },
  },
  'za-darmo-do-10': {
    pl: 'Ile kosztuje Aftory? W firmie do 10 aktywnych instalacji nic: wysyłasz e-mail i dostajesz potwierdzenie licencji Community. Powyżej jest publiczny cennik.\n\nDo nauki, testów i prywatnych projektów limitu nie ma. Tak samo dla szkół, fundacji i instytucji publicznych. Kod jest dostępny publicznie na licencji PolyForm Noncommercial 1.0.0.',
    en: 'What does Aftory cost? Nothing in a company with up to 10 active installations: you send an email and get the Community license confirmed. Above that there is a public price list.\n\nFor learning, testing and hobby projects there is no limit. The same goes for schools, charities and public institutions. The source is publicly available under PolyForm Noncommercial 1.0.0.',
    x: { pl: 'Ile kosztuje Aftory? W firmie do 10 aktywnych instalacji nic: wysyłasz e-mail i dostajesz potwierdzenie licencji. Powyżej jest publiczny cennik. Do nauki, testów i prywatnych projektów limitu nie ma.', en: 'What does Aftory cost? Nothing in a company with up to 10 active installations: send an email and get the license confirmed. Above that there is a public price list. For learning, testing and hobby projects there is no limit.' },
    alt: { pl: 'Duże metalowe zero w ciemnym studiu, obok uśmiechnięty Afi. Napis: Za darmo w firmie do 10 instalacji.', en: 'A large metal zero in a dark studio with a smiling Afi beside it. Text: Free in a company for up to 10 installations.' },
  },
};

export const adTexts = {
  udowodnij: { pl: ['Poprawka wydana. Teraz to udowodnij.', 'Aftory pokazuje, które instalacje u klientów mają już poprawkę bezpieczeństwa, a których nikt jeszcze nie potwierdził.'], en: ['Fix shipped. Now prove it.', 'Aftory shows which customer installations already run a security fix and which ones nobody can confirm yet.'] },
  'zamkniety-ticket': { pl: ['Jaka wersja działa u klienta?', 'Zamknięty ticket tego nie mówi. Aftory sprawdza to w działających instalacjach i zapisuje, skąd to wie.'], en: ['Which version runs at the customer?', 'A closed ticket doesn’t say. Aftory checks it in running installations and records how it knows.'] },
  'na-swoim-serwerze': { pl: ['Aftory na Twoim serwerze', 'Dane o wydaniach, klientach i dowodach zostają u Ciebie. Potrzebujesz Linuksa z Dockerem.'], en: ['Aftory on your own server', 'Data about releases, customers and evidence stays with you. You need Linux with Docker.'] },
};
export const adAudience = { udowodnij: 'Najszerszy przekaz, na początek.', 'zamkniety-ticket': 'Dla zespołów product security i wsparcia.', 'na-swoim-serwerze': 'Dla DevOps i administratorów.' };
