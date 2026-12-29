---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: jak-sprawdzic-wersje-oprogramowania-u-klientow
title: Jak sprawdzić, jaką wersję programu ma każdy klient
description: Jak prowadzić ewidencję wersji u klientów, która po roku nadal jest prawdziwa: co zapisywać, cztery sposoby sprawdzenia wersji i czego nie mówi sam numer.
---
W bibliotece, którą dostarczasz, ogłoszono podatność. Ktoś otwiera arkusz z klientami i widzi wersję 4.1 przy firmie, która wiosną przeszła na 4.2, i trzy wiersze ze znakiem zapytania. Następne dwa dni schodzą na telefonach.

Program, który utrzymujesz u siebie, ma jedną wersję i ją znasz. Program instalowany u klientów ma tyle wersji, ile jest serwerów, a większość zmian dzieje się bez Ciebie. Poniżej opisujemy, co wpisalibyśmy do takiej listy i jak dbać, żeby była prawdziwa.

## Co zapisywać

Licz instalacje, nie klientów. Jedna firma może mieć środowisko produkcyjne, testowe i zapasowe, każde w innej wersji i na kilku serwerach.

| Pole | Do czego się przyda |
|---|---|
| Klient i kraj | Do kontaktu. O kraje UE, w których produkt jest dostępny, pyta też wczesne ostrzeżenie według CRA |
| Instalacja i środowisko | Poprawka na produkcji jest pilniejsza niż na środowisku testowym |
| Serwery | Jeden pominięty serwer z czterech to nadal otwarta luka |
| Wersja i identyfikator buildu | Sam numer może nie wystarczyć, o czym niżej |
| Data sprawdzenia i źródło | „4.2.1 według maila z marca” to co innego niż „4.2.1 zmierzone wczoraj” |
| Kontakt do spraw bezpieczeństwa u klienta | Szukanie go w trakcie incydentu trwa najdłużej |

Najczęściej brakuje daty i źródła. Bez nich każdy wiersz wygląda na równie pewny i nie wiadomo, o które zapytać ponownie.

![versions]

## Cztery sposoby na sprawdzenie wersji

**Zapytaj klienta.** Działa wszędzie i nie wymaga kodu. Odpowiedź jest tak dobra, jak wiedza osoby, która jej udziela, i prawdziwa w dniu, w którym padła. Poproś o zrzut okna „O programie” albo wynik polecenia, a nie o numer z pamięci.

**Niech program zgłasza ją sam.** Raz dziennie aplikacja wysyła pod Twój adres swoją wersję, identyfikator buildu i czas startu. Przy wielu klientach to najwygodniejszy sposób. Powiedz klientowi, co jest wysyłane, zapisz to w umowie i pomiń całą resztę, przede wszystkim dane osobowe i zawartość bazy. Część klientów odmówi, a część serwerów nie ma wyjścia do internetu.

**Weź plik.** W zamkniętych sieciach program może zapisać ten sam raport do pliku, który administrator prześle do Ciebie. Podpisz plik, żeby było wiadomo, z której instalacji pochodzi.

**Odczytaj na miejscu.** Jeśli Twoi ludzie mają dostęp do serwera, mogą sprawdzić wersję przy okazji prac serwisowych. Odczytaj ją z działającego procesu, bo [nowy plik na dysku nie oznacza, że działa nowy kod](nowy-plik-na-dysku-stary-kod-w-pamieci.html).

Większość firm kończy z mieszanką tych sposobów. To w porządku, o ile lista mówi, skąd pochodzi który wiersz.

## Dlaczego sam numer wersji nie wystarcza

Dwa różne buildy mogą mieć ten sam numer. Ktoś przebudował 4.2.1 z szybką poprawką dla jednego klienta albo zbudował ją ponownie po zmianie biblioteki. Na liście wyglądają tak samo, a poprawkę ma tylko jeden z nich.

- W .NET buildy z SDK 8 lub nowszego mają domyślnie identyfikator commita dopisany do `InformationalVersion` ([Microsoft](https://learn.microsoft.com/dotnet/core/compatibility/sdk/8.0/source-link)). Wystarczy go pokazać.
- Tag obrazu kontenera można przestawić na inny obraz, a skrótu (digest) nie ([Docker](https://docs.docker.com/dhi/core-concepts/digests/)). Zapisuj skrót.
- W innych technologiach wpisz do programu commit i numer buildu w trakcie budowania i zachowaj SHA-256 każdego opublikowanego pliku.

Wszystko to może zwracać mały adres w aplikacji:

```json
{
  "product": "orders",
  "version": "4.2.1",
  "commit": "8c1f0e2",
  "startedAt": "2026-12-03T06:12:00Z"
}
```

Pokazuj go tylko zalogowanym administratorom. Dokładny numer wersji przydaje się też atakującemu.

## Jak zacząć w tym tygodniu

1. Wypisz instalacje z faktur i zgłoszeń serwisowych, także te, których nie jesteś pewien.
2. Dopisz wersję, datę i źródło. Gdzie nikt nie wie, wpisz „nieznana” i nie zgaduj.
3. Zacznij dzwonić od klientów, których systemy są dostępne z internetu.
4. Dodaj commit i numer buildu do następnego wydania.
5. Ustal, po ilu dniach wiersz uznajesz za nieaktualny, na przykład po 90, i co miesiąc wracaj do takich wierszy.

Lista jest dobra, gdy bez telefonu odpowiada na jedno pytanie: podatność dotyczy wersji od 4.0 do 4.2.0, więc kogo trzeba dziś powiadomić? Następnym krokiem jest sama wiadomość i do niej mamy [wzór komunikatu bezpieczeństwa](jak-napisac-komunikat-bezpieczenstwa-wzor.html).

## Co robi tu Aftory

Aftory to taka lista z dowodem przy każdym wierszu. Klientów, instalacje i serwery dodasz ręcznie albo z pliku Excel. Wersja wpisana ręcznie jest oznaczona jako niepotwierdzona. Potwierdza ją dopiero pomiar: z małej biblioteki w Twojej aplikacji, z podpisanego pliku dla serwerów bez połączenia albo, dla .NET, z narzędzia uruchomionego raz na serwerze. Dowód traci ważność po czasie, który ustalisz, więc stary wiersz przestaje wyglądać na pewny.

Jeśli masz dziesięć instalacji i jedną osobę, która zna je wszystkie, wystarczy arkusz z datą i źródłem.
