---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: czy-cra-dotyczy-saas-on-premise-oprogramowania-na-zamowienie
title: Czy CRA dotyczy SaaS, on-premise i programów na zamówienie?
description: Kiedy akt o cyberodporności (CRA) obejmuje Twoje oprogramowanie: program instalowany u klienta, SaaS, praca na zamówienie i wersje sprzed grudnia 2027.
---
Jeśli klient dostaje od Ciebie program i uruchamia go u siebie, akt o cyberodporności (CRA) najpewniej go obejmuje. Jeśli tylko otwiera Twoją aplikację w przeglądarce, zwykle nie. Cena nie ma znaczenia, podobnie jak to, że sprzedajesz tylko firmom.

| Jak klient dostaje oprogramowanie | Czy CRA je obejmuje |
|---|---|
| Instalator, paczka, obraz kontenera albo aplikacja mobilna, które uruchamia klient | Tak |
| Program u klienta, który potrzebuje usługi na Twoim serwerze | Tak, program i tę usługę |
| Aplikacja używana tylko przez przeglądarkę | Zwykle nie |
| Program napisany dla jednego klienta | Zależy od umowy. Bezpieczniej założyć, że tak |
| Narzędzie napisane na potrzeby własnej firmy | Nie, dopóki nikomu go nie dostarczasz |

![sides]

## Oprogramowanie instalowane u klienta

Rozporządzenie obejmuje „produkty z elementami cyfrowymi”, a więc także samo oprogramowanie. Liczą się dwa warunki. Produkt jest dostarczany na rynek UE w ramach działalności handlowej, odpłatnie lub bezpłatnie ([art. 3](https://www.springlex.eu/en/packages/cra/cra-regulation/article-3/)). A jego zwykłe użycie obejmuje połączenie z urządzeniem lub siecią, także pośrednie ([art. 2](https://www.springlex.eu/en/packages/cra/cra-regulation/article-2/)). Trudno dziś o program dla firm bez takiego połączenia.

Nie ma wyjątku dla B2B, dla małych firm ani dla programów działających w zamkniętej sieci. Poza zakresem są niektóre branże z własnymi przepisami, na przykład wyroby medyczne, pojazdy i lotnictwo, oraz produkty tworzone wyłącznie dla obronności.

Producentem jest ten, kto wprowadza produkt na rynek pod własną nazwą lub znakiem. Jeśli kod pisze podwykonawca, a Ty sprzedajesz program jako swój, obowiązki są po Twojej stronie.

## SaaS i aplikacje w przeglądarce

Wytyczne Komisji z lipca 2026 mówią, że oprogramowanie, które działa zdalnie, a użytkownik ma do niego tylko dostęp, nie jest z tego powodu produktem w rozumieniu CRA ([omówienie Hogan Lovells](https://www.hlc.com/en/publications/eu-cyber-resilience-act-european-commission-publishes-final-cra-guidance), po angielsku). Typowa aplikacja otwierana w przeglądarce zostaje więc poza zakresem.

Zmienia się to, gdy dajesz klientowi coś do zainstalowania: program na komputer, aplikację mobilną, agenta, wtyczkę. Ta część jest produktem. Twój serwer dołącza do niej, jeśli zachodzą dwie rzeczy: zainstalowana część nie wykona bez niego jednej ze swoich funkcji, a oprogramowanie serwera napisaliście sami albo ktoś napisał je na Wasze zlecenie. Rozporządzenie nazywa to zdalnym przetwarzaniem danych.

Gotowa usługa innej firmy, na przykład magazyn plików w chmurze, nie staje się częścią Twojego produktu. Trzeba ją jednak uwzględnić w ocenie ryzyka.

Bycie poza CRA nie oznacza braku obowiązków. Usługi chmurowe średnich i dużych firm podlegają dyrektywie NIS 2, do której odsyła samo rozporządzenie ([motyw 12](https://prighter.com/resources/laws/cyber-resilience-act/recitals/recital-12)).

## Oprogramowanie na zamówienie

To najmniej jasny przypadek. Rozporządzenie nie wyłącza programów na zamówienie, ale ma dla nich dwa wyjątki. Jeśli produkt powstał na potrzeby konkretnego klienta biznesowego i obie strony tak ustaliły w umowie, aktualizacje bezpieczeństwa mogą być płatne, a ustawienia domyślne mogą odbiegać od zasady „bezpieczne od początku” ([załącznik I](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-1/), [motyw 64](https://prighter.com/resources/laws/cyber-resilience-act/recitals/recital-64)). Pozostałe obowiązki zostają.

Sporne jest to, czy wykonawca zawsze jest producentem. [Opracowanie o CRA w zamówieniach publicznych](https://www.gov.pl/attachment/74407f89-f073-470a-9811-ffc4e7b3fa2e) z września 2026 opisuje dwa stanowiska. Według pierwszego wykonawca dostarcza program w ramach działalności handlowej, więc jest producentem. Według drugiego producenta nie ma, bo klient kupuje pełnię praw i nikt nie oferuje programu pod nazwą wykonawcy. Dopóki nie jest to rozstrzygnięte, zapisz w umowie, kto obsługuje podatności, jak długo i na czyj koszt.

Standardowy produkt z kilkoma zmianami dla klienta pozostaje standardowym produktem.

## Wersje sprzedane przed grudniem 2027

Rozporządzenie będzie stosowane w całości od 11 grudnia 2027. Produkty wprowadzone na rynek wcześniej obejmie dopiero po istotnej modyfikacji ([art. 69](https://www.springlex.eu/en/packages/cra/cra-regulation/article-69/)). Dla oprogramowania liczy się dzień, w którym daną wersję pierwszy raz zaoferowano, a nie dzień zakupu przez konkretnego klienta. Według wytycznych poprawka bezpieczeństwa zwykle nią nie jest, a nowa funkcja, która zmienia przeznaczenie produktu, zwykle jest.

Wyjątkiem są zgłoszenia. Od 11 września 2026 producenci muszą zgłaszać wykorzystywane podatności i poważne incydenty, także w starych produktach. Terminy opisuje [osobny artykuł](zgloszenia-cra-24-godziny-72-godziny-14-dni.html).

## Co zrobić, jeśli CRA Cię dotyczy

Najdłuższa lista jest w [artykule 13](https://www.springlex.eu/en/packages/cra/cra-regulation/article-13/) i załączniku I. Małej firmie programistycznej najwięcej czasu zajmą:

- ocena ryzyka produktu, na bieżąco aktualizowana;
- SBOM i sposób obsługi podatności w komponentach, które dostarczasz;
- aktualizacje bezpieczeństwa przez cały okres wsparcia, czyli co najmniej pięć lat, chyba że produkt ma być używany krócej;
- data końca wsparcia, z miesiącem i rokiem, podana przy zakupie;
- kontakt do zgłaszania podatności i opublikowana polityka ich ujawniania;
- dokumentacja techniczna, deklaracja zgodności UE i oznakowanie CE.

## Pięć pytań na początek

1. Które z naszych produktów klient uruchamia na swoim komputerze, serwerze albo telefonie?
2. Które z nich przestają działać, choćby częściowo, gdy nasz serwer jest wyłączony?
3. Pod czyją nazwą są sprzedawane?
4. Które z nich dostaną nowe funkcje po 11 grudnia 2027?
5. Które umowy na oprogramowanie na zamówienie nie mówią nic o aktualizacjach bezpieczeństwa?

Zapisz odpowiedzi osobno dla każdego produktu, z krótkim uzasadnieniem. Jedna firma może mieć produkty po obu stronach granicy.

## Co robi tu Aftory

Aftory nie rozstrzyga, czy CRA Cię dotyczy. Pomaga w tym, co dzieje się po wydaniu: trzyma każde wydanie z jego SBOM i datami wsparcia, pilnuje nowych podatności w komponentach i pokazuje, które instalacje u klientów nadal potrzebują poprawki.

Tekst opisuje stan prawny z grudnia 2026 i nie jest poradą prawną.
