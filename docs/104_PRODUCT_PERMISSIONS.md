<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 104. Uprawnienia do wybranych produktów (PSCP-149): projekt

[← Tożsamość i tenant](17_IDENTITY_TENANCY.md) · [Threat model](47_THREAT_MODEL.md) · [Zespoły](101_TEAMS_ESCALATION.md)

**Stan: projekt, niezaimplementowany.** Dziś rola obejmuje całą organizację. Zespół mówi, kto odpowiada za produkt i kogo zawiadomić, ale niczego nie ukrywa.

## 1. Cel

Członek z ograniczeniem widzi i zmienia tylko wybrane produkty. Potrzebują tego firmy z podwykonawcami, z działami o osobnej tajemnicy i z klientami, którzy nie mogą wiedzieć o sobie nawzajem.

Obietnica musi być szczelna. Ograniczenie, które ukrywa listę, a przepuszcza ten sam rekord w wyszukiwarce, raporcie albo eksporcie, jest gorsze niż jego brak, bo ktoś mu zaufa. Dlatego nie powstało razem z zespołami.

## 2. Skala

Ze schematu bazy z 2026-12-25: 106 tabel należy do organizacji. 12 ma produkt wprost, 36 dochodzi do niego przez wydanie, instalację, kampanię albo alert, a pozostałe są wspólne (na przykład reguły, webhooki, audyt).

## 3. Proponowane rozwiązanie

1. **Zakres członka.** Tabela `member_products` (organizacja, osoba, produkt). Pusty zakres znaczy „wszystkie produkty”, więc obecne konta działają bez zmian. Administrator nigdy nie ma ograniczenia, bo zarządza zakresem.
2. **Jedno miejsce decyzji.** `MemberContext` ustawia zakres w sesji bazy obok `aftory.tenant_id`. Polityki RLS i filtr zapytań EF sprawdzają go w tabelach z produktem. Tabele pośrednie dostają kolumnę `product_id`, wypełnianą wyzwalaczem z rekordu nadrzędnego, żeby polityka nie musiała łączyć tabel.
3. **Domyślnie zamknięte.** Test przekrojowy wymaga, żeby każda tabela organizacji była opisana jako „ma produkt”, „wspólna” albo „tylko bez ograniczenia”. Nowa tabela bez opisu nie przechodzi testów, tak jak dziś w `CrossTenantInventoryTests`.
4. **Liczby.** Przegląd, liczniki w menu i raporty liczą się z tego samego filtra i mówią „w Twoich produktach”. Zapisany raport całej organizacji jest niedostępny dla osoby z ograniczeniem.
5. **Praca w tle** (korelacja, alerty, przepływy) działa bez ograniczenia. Odbiorca, który nie może zobaczyć produktu, nie dostaje o nim wiadomości, a historia alertu mówi, że go pominięto.
6. **Tokeny API** dziedziczą zakres osoby z chwili użycia, nie z chwili utworzenia.

## 4. Do decyzji właściciela

| Pytanie | Propozycja |
|---|---|
| Klient ma dwa produkty, a osoba widzi jeden. Co widzi? | Klienta i jego instalacje tego produktu, bez wzmianki o reszcie |
| Podatność dotyczy produktów w zakresie i poza nim | Tylko części w zakresie; ekran mówi, że to nie jest cała organizacja |
| Dziennik audytu | Tylko dla osób bez ograniczenia |
| Grupy z IdP | Zakres może wynikać z grupy, tak jak rola (docs/17) |

## 5. Kolejność prac

1. Opis każdej tabeli i test, który go wymaga (bez zmiany działania).
2. Kolumny `product_id`, wyzwalacze, uzupełnienie istniejących danych, polityki RLS.
3. Zakres w `MemberContext`, wszystkie ścieżki API w teście przekrojowym: osoba z ograniczeniem próbuje każdego rekordu spoza zakresu.
4. Ekran członków, zaproszenia, grupy IdP, teksty „w Twoich produktach”.
5. Raporty, eksporty, wyszukiwarka, asystenci AI i tokeny API.

Każdy krok to osobny PR. Funkcja włącza się dopiero po kroku 5.
