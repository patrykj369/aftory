// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The Product page: real screens of the interface, taken from the demo by scripts/screens.mjs.
import type { Lang } from '../i18n';

export type Screen = 'alert' | 'impact' | 'installation' | 'planner' | 'notice' | 'customer' | 'cra';
type Texts = {
  title: string; description: string; lead: string; open: string; openHere: string; overview: string; end: string; install: string;
  screens: { id: Screen; name: string; text: string }[];
};

export const product: Record<Lang, Texts> = {
  en: {
    title: 'Inside Aftory',
    description: 'Real screens of Aftory and a demo that runs in your browser, with the data of an invented company. No sign-in.',
    lead: 'The real interface with the data of an invented company. The demo runs in your browser, no sign-in.',
    open: 'Open the demo',
    openHere: 'Open in the demo',
    overview: 'Overview: campaigns, installations and evidence that need attention',
    end: 'Click through the rest',
    install: 'Install Aftory',
    screens: [
      { id: 'alert', name: 'A new vulnerability', text: 'The alert ties a published vulnerability to the releases that contain the component.' },
      { id: 'impact', name: 'Who is affected', text: 'Every installation has its own state: affected, fixed, or not enough evidence to tell.' },
      { id: 'installation', name: 'What runs on the servers', text: 'Here one of three servers went back to the old version after the update.' },
      { id: 'planner', name: 'What is still unknown', text: 'The planner works out which actions fill the missing evidence and how many minutes they take.' },
      { id: 'notice', name: 'A message to customers', text: 'It goes to the customers on this list, and only after a person approves the text.' },
      { id: 'customer', name: 'What the customer sees', text: 'Their own installations, the messages they got and the documents of their versions.' },
      { id: 'cra', name: 'CRA deadlines', text: 'An incident with its 24-hour and 72-hour deadlines and the final report.' },
    ],
  },
  pl: {
    title: 'Aftory od środka',
    description: 'Prawdziwe ekrany Aftory i demo, które działa w przeglądarce na danych zmyślonej firmy. Bez logowania.',
    lead: 'Prawdziwy interfejs z danymi zmyślonej firmy. Demo działa w przeglądarce, bez logowania.',
    open: 'Otwórz demo',
    openHere: 'Otwórz w demo',
    overview: 'Przegląd: kampanie, instalacje i dowody, które wymagają uwagi',
    end: 'Przeklikaj resztę',
    install: 'Zainstaluj Aftory',
    screens: [
      { id: 'alert', name: 'Nowa podatność', text: 'Alert łączy opublikowaną podatność z wydaniami, które zawierają ten składnik.' },
      { id: 'impact', name: 'Kogo dotyczy', text: 'Każda instalacja ma swój stan: podatna, naprawiona albo bez wystarczających dowodów.' },
      { id: 'installation', name: 'Co działa na serwerach', text: 'Tu jeden z trzech serwerów po aktualizacji wrócił do starej wersji.' },
      { id: 'planner', name: 'Czego jeszcze nie wiadomo', text: 'Planer wylicza, które działania uzupełnią brakujące dowody i ile zajmą minut.' },
      { id: 'notice', name: 'Wiadomość do klientów', text: 'Trafia do klientów z tej listy, dopiero gdy człowiek zaakceptuje treść.' },
      { id: 'customer', name: 'Co widzi klient', text: 'Swoje instalacje, otrzymane komunikaty i dokumenty swoich wersji.' },
      { id: 'cra', name: 'Terminy CRA', text: 'Incydent z terminami 24 i 72 godzin oraz raportem końcowym.' },
    ],
  },
};
