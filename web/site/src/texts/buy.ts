// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The purchase page, English and Polish.
import type { Lang } from '../i18n';

const en = {
  title: 'Buy Aftory.',
  description: 'Pick a plan, pay online and get the license key at once.',
  test: 'Test mode. You pay nothing, and the key does not work in a real Aftory.',
  plan: 'Plan', period: 'Billing', upTo: 'up to {n} installations', gone: 'by e-mail only',
  company: 'Company',
  fields: { company: 'Company name', taxId: 'Tax number', taxIdPl: 'NIP (Polish tax number)', street: 'Street and number', postalCode: 'Postal code', city: 'City', country: 'Country', email: 'E-mail for the key and invoices' },
  wrong: { company: 'Enter the company name.', taxId: 'This number is not right. Check the digits.', street: 'Enter the street and number.', postalCode: 'Enter the postal code.', city: 'Enter the city.', country: 'Pick a country.', email: 'Enter one e-mail address.' } as Record<string, string>,
  elsewhere: 'Company from another country?', write: 'Write to us',
  summary: 'Your order', license: 'Aftory, up to {n} active installations', month: 'one month', year: 'one year',
  net: 'Net', vat: 'VAT {x}%', total: 'To pay', noVat: 'No VAT is added.',
  monthly: 'Renews every month. You can end it at any time.', yearly: 'Paid once. It does not renew itself.',
  extends: 'Extends license {x}. The new year starts after the paid one.', extendsNow: 'Extends license {x}.',
  agree: ['I accept the ', 'purchase terms', ' and the ', 'agreement', '.'] as [string, string, string, string, string],
  agreeFirst: 'Accept the terms to order.',
  pay: 'Order and pay', paying: 'Opening the payment page…', after: 'You pay on the payment operator’s page. We do not see your card details.',
  seller: 'Seller', tax: 'Tax number',
  loading: 'Loading…',
  errors: {
    fields: 'Some details need a correction.', price: 'The price has changed. Reload the page to see the current one.', closed: 'This plan cannot be ordered online right now. Write to us and we will settle it by e-mail.',
    not_renewable: 'This license cannot be extended yet.', too_many: 'Too many attempts. Try again in an hour or write to us.', missing: 'We cannot find this order. Check the link from the e-mail.', unavailable: 'Online purchase is not available right now. Try again in a moment or write to us.',
  },
  done: 'Thank you.', waiting: 'Waiting for the payment to be confirmed…', slow: 'The confirmation is taking longer than usual. You can close this page: the key will also come by e-mail.',
  key: 'License key', copy: 'Copy the key', copied: 'Copied', paste: 'In Aftory open Settings, then License, and paste the key. You do this once; Aftory fetches the next one itself.',
  sent: 'We are also sending the key to {x}.',
  facts: { number: 'License', plan: 'Plan', until: 'Paid until', company: 'Company' }, ended: 'This license has ended.',
  manage: 'Change the card or end the subscription', extend: 'Extend for another period', install: 'Install Aftory',
};
type BuyCopy = typeof en;

const pl: BuyCopy = {
  title: 'Kup Aftory.',
  description: 'Wybierz plan, zapłać online i od razu dostań klucz licencji.',
  test: 'Tryb próbny. Nic nie płacisz, a klucz nie działa w prawdziwym Aftory.',
  plan: 'Plan', period: 'Rozliczenie', upTo: 'do {n} instalacji', gone: 'tylko przez e-mail',
  company: 'Firma',
  fields: { company: 'Nazwa firmy', taxId: 'Numer podatkowy', taxIdPl: 'NIP', street: 'Ulica i numer', postalCode: 'Kod pocztowy', city: 'Miejscowość', country: 'Kraj', email: 'E-mail do klucza i faktur' },
  wrong: { company: 'Wpisz nazwę firmy.', taxId: 'Ten numer się nie zgadza. Sprawdź cyfry.', street: 'Wpisz ulicę i numer.', postalCode: 'Wpisz kod pocztowy.', city: 'Wpisz miejscowość.', country: 'Wybierz kraj.', email: 'Wpisz jeden adres e-mail.' },
  elsewhere: 'Firma z innego kraju?', write: 'Napisz do nas',
  summary: 'Twoje zamówienie', license: 'Aftory, do {n} aktywnych instalacji', month: 'jeden miesiąc', year: 'jeden rok',
  net: 'Netto', vat: 'VAT {x}%', total: 'Do zapłaty', noVat: 'Nie doliczamy VAT.',
  monthly: 'Odnawia się co miesiąc. Możesz zakończyć w każdej chwili.', yearly: 'Płacisz raz. Nie odnawia się samo.',
  extends: 'Przedłuża licencję {x}. Nowy rok zacznie się po opłaconym.', extendsNow: 'Przedłuża licencję {x}.',
  agree: ['Akceptuję ', 'regulamin zakupu', ' i ', 'umowę', '.'],
  agreeFirst: 'Zaakceptuj warunki, żeby zamówić.',
  pay: 'Zamawiam i płacę', paying: 'Otwieramy stronę płatności…', after: 'Płacisz na stronie operatora płatności. Nie widzimy danych Twojej karty.',
  seller: 'Sprzedawca', tax: 'NIP',
  loading: 'Wczytywanie…',
  errors: {
    fields: 'Niektóre dane trzeba poprawić.', price: 'Cena się zmieniła. Odśwież stronę, żeby zobaczyć aktualną.', closed: 'Tego planu nie można teraz zamówić online. Napisz do nas, ustalimy to e-mailem.',
    not_renewable: 'Tej licencji nie można jeszcze przedłużyć.', too_many: 'Za dużo prób. Spróbuj za godzinę albo napisz do nas.', missing: 'Nie znajdujemy tego zamówienia. Sprawdź link z e-maila.', unavailable: 'Zakup online teraz nie działa. Spróbuj za chwilę albo napisz do nas.',
  },
  done: 'Dziękujemy.', waiting: 'Czekamy na potwierdzenie płatności…', slow: 'Potwierdzenie trwa dłużej niż zwykle. Możesz zamknąć stronę: klucz przyjdzie też e-mailem.',
  key: 'Klucz licencji', copy: 'Skopiuj klucz', copied: 'Skopiowano', paste: 'W Aftory otwórz Ustawienia, potem Licencja, i wklej klucz. Robisz to raz, a następny Aftory pobierze samo.',
  sent: 'Klucz wysyłamy też na {x}.',
  facts: { number: 'Licencja', plan: 'Plan', until: 'Opłacone do', company: 'Firma' }, ended: 'Ta licencja się skończyła.',
  manage: 'Zmień kartę albo zakończ abonament', extend: 'Przedłuż na kolejny okres', install: 'Zainstaluj Aftory',
};
export const buy: Record<Lang, BuyCopy> = { en, pl };

export const terms: Record<Lang, { title: string; description: string }> = {
  en: { title: 'Purchase terms', description: 'The terms of buying Aftory online: order, payment, license key, refund and complaints.' },
  pl: { title: 'Regulamin zakupu', description: 'Zasady zakupu Aftory przez internet: zamówienie, płatność, klucz licencji, zwrot i reklamacje.' },
};
