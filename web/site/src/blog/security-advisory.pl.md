---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: jak-napisac-komunikat-bezpieczenstwa-wzor
title: Jak napisać komunikat bezpieczeństwa: gotowy wzór
description: Wzór komunikatu bezpieczeństwa dla producenta oprogramowania, gotowy do skopiowania. Jak podać wersje i wagę, co napisać przed poprawką i kiedy publikować.
---
Poprawka jest gotowa i trzeba powiedzieć o niej klientom. Wiadomość otworzy administrator, który ma jeszcze dwudziestu innych dostawców. Chce wiedzieć, czy sprawa go dotyczy, jak jest poważna i co ma zrobić. Jeśli musi w tym celu doczytać do końca, często odłoży ją na później.

![letter]

## Wzór do skopiowania

Produkt i podatność są zmyślone. Kolejność pól jest ważniejsza niż dokładne słowa.

```text
Orders: użytkownik może odczytać faktury innych firm
ACME-SA-2026-003, opublikowano 29 grudnia 2026

CO ZROBIĆ
Zaktualizuj do 4.2.1 albo 4.1.9.
Jeśli nie możesz dziś, wyłącz eksport faktur: Ustawienia > Moduły > Eksport.

KOGO DOTYCZY
Orders 4.2.0
Orders od 4.0.0 do 4.1.8
Nie dotyczy: 3.x, Orders Cloud

WAGA
Średnia, CVSS 3.1: 6.5
CVSS:3.1/AV:N/AC:L/PR:L/UI:N/S:U/C:H/I:N/A:N
Nie wiemy o atakach z użyciem tej podatności.

CO SIĘ DZIEJE
Zalogowany użytkownik może zmienić numer w adresie eksportu i pobrać fakturę innej firmy. Nie może w ten sposób zmienić ani usunąć faktur.

JAK SPRAWDZIĆ
Wersję pokazuje Pomoc > O programie. W logu eksportu szukaj jednego użytkownika, który pobierał faktury wielu firm.

IDENTYFIKATORY
CVE-2026-XXXXX, CWE-639

PODZIĘKOWANIA
Zgłosiła Anna Przykładowa.

KONTAKT
security@acme.example

HISTORIA
29 grudnia 2026: pierwsza wersja
```

Pola są zgodne z tym, co proponuje [CERT/CC](https://certcc.github.io/CERT-Guide-to-CVD/reference/simple_advisory), ale to, co trzeba zrobić, stoi na samej górze, bo Twój klient ma serwer do zaktualizowania.

## Wersje, których to dotyczy

Z tej części klienci korzystają najczęściej, więc nie może zostawiać wątpliwości.

- Podaj oba końce zakresu. „Przed 4.2.1” nie mówi, czy podatna jest wersja 3.
- Jeśli utrzymujesz kilka gałęzi, podaj naprawioną wersję dla każdej. Klient z 4.1 może nie być w stanie przejść w tym tygodniu na 4.2.
- Napisz, których wersji sprawa **nie** dotyczy. Projekt curl ma na to [osobną linię](https://curl.se/dev/advisory.html) w każdym komunikacie i oszczędza to wielu pytań.
- Jeśli któraś gałąź nie dostanie poprawki, napisz to wprost.

Jeśli wydaliście dwa buildy z tym samym numerem i tylko jeden ma poprawkę, podaj sumę kontrolną albo numer buildu. Inaczej klient zobaczy 4.2.1 i uzna sprawę za zamkniętą.

## Waga

Podaj ocenę CVSS razem z wektorem, czyli długim ciągiem liter. Klient widzi wtedy, skąd wzięła się liczba, i może ją przeliczyć dla swojej sieci. Obliczy ją za Ciebie [kalkulator FIRST](https://www.first.org/cvss/calculator/3.1).

Dodaj jedno zdanie zwykłymi słowami: kto może użyć podatności i co zyska. „Zalogowany użytkownik może czytać faktury innych firm” mówi więcej niż 6.5. Napisz też, czy wiesz o atakach. Jeśli tak, CRA daje Ci [24 godziny na pierwsze zgłoszenie](zgloszenia-cra-24-godziny-72-godziny-14-dni.html).

## Gdy poprawki jeszcze nie ma

Można napisać przed poprawką, jeśli klienci są w stanie się ochronić, na przykład wyłączyć moduł albo zamknąć port. Powiedz, co przestanie wtedy działać i kiedy odezwiesz się znowu. Jeśli nie mogą zrobić nic, publiczny opis pomaga głównie atakującemu. Wyjątkiem jest podatność, która jest już wykorzystywana albo powszechnie znana. Klienci powinni wtedy dowiedzieć się o niej od Ciebie.

## Kto dowiaduje się pierwszy i kiedy publikować

Napisz bezpośrednio do klientów, których sprawa dotyczy, a potem opublikuj ten sam tekst na swojej stronie. Komunikat, który jest tylko na stronie, większość z nich przeoczy.

CRA wymaga, żeby po udostępnieniu poprawki producent opublikował informację o podatności: opis, produkt, którego dotyczy, skutki, wagę i to, co trzeba zrobić. W uzasadnionych przypadkach można poczekać, aż użytkownicy będą mogli zainstalować poprawkę. Do aktualizacji trzeba dołączyć wiadomość o tym, co ma zrobić użytkownik ([załącznik I, część II](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-1/)). Te obowiązki będą stosowane od 11 grudnia 2027.

Do wysłania komunikatu nie potrzebujesz numeru CVE, ale to po nim skanery znajdują podatności. Polski producent, który sam nie nadaje numerów, może poprosić o pomoc [CERT Polska](https://cert.pl/cvd).

## Zanim wyślesz

1. Czy z pierwszego ekranu widać, czy trzeba działać dziś?
2. Czy przeczytał i zrozumiał go ktoś, kto nie naprawiał tego błędu?
3. Czy naprawioną wersję można już pobrać?
4. Czy w tekście nie ma nazwy klienta, wewnętrznego adresu ani gotowego exploita?
5. Kto jutro rano odpisze na pytania?

Gdy coś się zmieni, popraw ten sam komunikat i dopisz linię w jego historii. Drugi komunikat o tej samej podatności wprowadza zamieszanie.

Duzi klienci mogą poprosić także o plik, który wczytają ich narzędzia. To [CSAF](sbom-vex-csaf-co-dac-klientowi.html), a treść jest w nim ta sama.

## Co robi tu Aftory

Aftory przygotowuje szkic z tego, co ma zapisane: podatnych wersji, wersji z poprawką, wagi i listy klientów do powiadomienia. Człowiek go poprawia, zatwierdza i wysyła e-mailem, a każdy klient widzi tylko własne instalacje. Z zatwierdzonego komunikatu można zrobić publiczny, jako stronę i plik CSAF 2.0, podpisać go własnym kluczem i umieścić na swojej stronie.
