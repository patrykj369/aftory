---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: zgloszenia-cra-24-godziny-72-godziny-14-dni
title: Co i kiedy trzeba zgłosić według CRA: 24 godziny, 72 godziny, 14 dni
description: Od 11 września 2026 producenci oprogramowania na rynku UE muszą zgłaszać wykorzystywane podatności i poważne incydenty. Co wysłać, w jakim terminie i co przygotować, zanim zegar ruszy.
---
Akt o cyberodporności (CRA) będzie stosowany w całości od 11 grudnia 2027, ale obowiązek zgłoszeń nie czekał. Od 11 września 2026 producent oprogramowania sprzedawanego w UE musi zgłaszać dwie rzeczy: podatność w swoim produkcie, którą ktoś już wykorzystuje, i poważny incydent, który wpływa na bezpieczeństwo produktu ([art. 14](https://www.springlex.eu/en/packages/cra/cra-regulation/article-14/)).

Dotyczy to też produktów wydanych wiele lat temu. Reszta rozporządzenia obejmuje starsze produkty dopiero po istotnej zmianie, ale zgłoszenia obowiązują dla wszystkich ([art. 69](https://www.springlex.eu/en/packages/cra/cra-regulation/article-69/)). Jakie oprogramowanie w ogóle jest takim produktem, opisuje [inny artykuł](czy-cra-dotyczy-saas-on-premise-oprogramowania-na-zamowienie.html).

![clock]

## Wykorzystywana podatność

Podatność jest aktywnie wykorzystywana, gdy są wiarygodne dowody, że ktoś użył jej w systemie bez zgody właściciela ([art. 3 pkt 42](https://www.springlex.eu/en/packages/cra/cra-regulation/article-3/)). Sama wysoka ocena CVSS nie wystarczy, opublikowany exploit też nie.

| Kiedy | Co wysyłasz |
|---|---|
| 24 godziny od chwili, gdy się o niej dowiesz | Wczesne ostrzeżenie, z krajami UE, w których produkt jest dostępny, jeśli je znasz |
| 72 godziny od chwili, gdy się o niej dowiesz | Zgłoszenie: produkt, charakter podatności i ataku, co już zrobiono i co mogą zrobić użytkownicy |
| 14 dni od udostępnienia poprawki lub obejścia | Raport końcowy: opis, waga, skutki, co wiadomo o atakującym, szczegóły poprawki |

Dwa pierwsze terminy liczą się od chwili, gdy producent się dowiedział. Trzeci liczy się od poprawki, więc dopóki jej nie ma, sprawa jest otwarta, a nie spóźniona.

## Poważny incydent

Dwa pierwsze terminy są takie same. Raport końcowy trzeba złożyć w ciągu miesiąca od zgłoszenia 72-godzinnego. Incydent jest poważny, jeśli może osłabić ochronę wrażliwych lub ważnych danych albo funkcji, lub jeśli może wprowadzić złośliwy kod do produktu albo do użytkowników. Dobry przykład to włamanie na serwer, który buduje wydania.

## Dokąd trafiają zgłoszenia

Zgłoszenia składa się w jednym miejscu, na [Single Reporting Platform](https://www.enisa.europa.eu/news/the-cra-single-reporting-platform-is-launched) prowadzonej przez ENISA. Trafiają do ENISA i do zespołu CSIRT z kraju, w którym producent ma główną siedzibę. W Polsce jest to CSIRT NASK.

Osobnym obowiązkiem są użytkownicy. Tym, których sprawa dotyczy, trzeba powiedzieć o podatności lub incydencie i o tym, co mogą zrobić. Rozporządzenie nie podaje tu liczby godzin.

## Co warto mieć przygotowane

Większość pierwszej doby schodzi na pytania, na które można było odpowiedzieć wcześniej:

- Które wydania zawierają podatny komponent? SBOM każdego wydania daje odpowiedź w kilka minut.
- Którzy klienci używają tych wydań i w jakich krajach? O kraje pyta już wczesne ostrzeżenie.
- Kto w firmie decyduje, że sprawę trzeba zgłosić, i kto zastępuje tę osobę w czasie urlopu?
- Kto ma konto na platformie zgłoszeń?
- Kiedy dokładnie się dowiedzieliście? Czas i źródło zapisz od razu, bo od nich zależą oba terminy.

Za niedopełnienie tych obowiązków grozi do 15 mln euro albo 2,5% światowego obrotu. Mikro- i małe firmy nie płacą kary za samo spóźnienie z ostrzeżeniem 24-godzinnym, ale nadal muszą je wysłać ([art. 64](https://www.springlex.eu/en/packages/cra/cra-regulation/article-64/)).

## Co robi tu Aftory

Aftory prowadzi sprawę: kiedy się dowiedzieliście, co i kiedy wysłaliście i ile czasu zostało. Wypisuje dotknięte wydania i klientów z Waszych własnych danych i zbiera materiał do każdego zgłoszenia. Niczego nie wysyła do ENISA ani do CSIRT i nie rozstrzyga, czy sprawę trzeba zgłosić. To zostaje po Waszej stronie.

Tekst opisuje stan prawny z grudnia 2026 i nie jest poradą prawną.
