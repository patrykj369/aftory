---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: nowy-plik-na-dysku-stary-kod-w-pamieci
title: Nowy plik jest na dysku. Dlaczego nadal działa stary kod?
description: Co dzieje się z działającym programem w .NET, Javie, PHP, na Linuksie i Windows, gdy ktoś podmieni jego pliki, i dlaczego sprawdzenie pliku na serwerze niewiele mówi o poprawce. Wyniki naszych testów.
---
Klient kopiuje nowe pliki na serwer i odpisuje: zaktualizowane. Plik na dysku ma właściwą wersję i właściwą sumę kontrolną. Proces, który obsługuje żądania, wystartował jednak trzy tygodnie temu i nadal wykonuje stary kod.

Budując Aftory, celowo podmienialiśmy pliki pod działającymi programami i sprawdzaliśmy, co wykonują potem. Wyniki zależą od technologii, ale jedna zasada powtarza się wszędzie: zajrzenie na dysk nie odpowiada na pytanie, co działa.

![disk]

## .NET

Załadowany zestaw zostaje w pamięci do końca procesu. Na Linuksie można podmienić DLL przy działającej aplikacji i nic widocznego się nie stanie. Buildy z różnego kodu mają różne identyfikatory (MVID), więc różnicę łatwo udowodnić: ten w pamięci nadal pochodzi ze starego buildu, ten w pliku z nowego.

## Java

JVM otwiera pliki JAR ze ścieżki klas przy starcie i czyta z nich klasy, gdy są pierwszy raz potrzebne. Po podmianie ścieżka prowadzi do nowego pliku, ale JVM nadal trzyma ten, który otworzyła. Klasa ładowana godzinę później też pochodzi ze starego JAR-a.

## PHP

Tu wiele osób się dziwi, bo PHP podobno widzi zmiany od razu. Domyślnie tak jest: OPcache porównuje datę pliku i kompiluje go ponownie. Są dwa częste wyjątki:

- `opcache.validate_timestamps=0`, popularne ustawienie produkcyjne. Stary kod działa do przeładowania PHP-FPM.
- Nowy plik ma **tę samą datę** co stary. Powtarzalne obrazy kontenerów i archiwa nadają wszystkim plikom jedną stałą datę, więc OPcache nie widzi zmiany. Na dysku leży nowy kod, a na żądania odpowiada stary.

Osobnym przypadkiem są procesy kolejek. Proces PHP, który działa całymi dniami, kompiluje plik raz i więcej do niego nie zagląda.

## C, C++, Go i Rust na Linuksie

Menedżer pakietów zapisuje nowy plik i zmianą nazwy wstawia go na miejsce starego. Działający proces zatrzymuje stary plik: system trzyma go, dopóki nie skończy się ostatni proces, który go używa. Pod `/proc/<pid>/exe` nadal można odczytać program, który naprawdę działa, nawet jeśli ścieżka pokazuje już inny.

Jedno ostrzeżenie. Jeśli nadpiszesz załadowaną bibliotekę przez `cp`, zmieniasz plik, z którego korzysta proces, i program może się przerwać. Bezpieczniej zapisać nowy plik i zmienić mu nazwę.

## Windows

Windows nie pozwala usunąć ani nadpisać działającego programu, ale pozwala zmienić nazwę jego pliku albo całego katalogu. Korzysta z tego wiele programów aktualizujących. Gdy zmieniliśmy nazwę całego katalogu i wstawiliśmy w jego miejsce nowy, każda ścieżka, którą Windows 11 podawał dla procesu, prowadziła do **nowego pliku**, chociaż działał stary. Poprawną odpowiedź dało dopiero pytanie do systemu, czy właśnie ten plik jest załadowany w procesie.

## Co sprawdzać zamiast tego

1. Porównaj czas startu procesu z czasem zmiany plików. Jeśli pliki są nowsze, ktoś musi jeszcze zrestartować aplikację.
2. Pytaj proces, nie dysk. Na początek wystarczy adres z wersją, który czyta identyfikator buildu z pamięci.
3. Porównuj sumę kontrolną z wydaniem, które opublikowałeś, a nie z etykietą wersji. Dwa buildy mogą mieć tę samą etykietę.
4. Powtarzaj sprawdzenie. Powrót do starej wersji za tydzień zmienia odpowiedź. Jak prowadzić taką listę dla wszystkich klientów, opisuje [inny artykuł](jak-sprawdzic-wersje-oprogramowania-u-klientow.html).

Aftory robi to małą biblioteką w Twojej aplikacji. Zgłasza ona sumy kontrolne kodu, który naprawdę został załadowany, i mówi, kiedy pliki na dysku zmieniły się od startu. Taka instalacja dostaje stan „do przeglądu”, a nie „naprawiona”.

Testy zrobiliśmy na Linuksie i na jednym komputerze z Windows 11. Windows Server i IIS jeszcze nie sprawdziliśmy. Szczegóły i ograniczenia dla każdego języka są w [repozytorium](https://github.com/patrykj369/aftory/tree/main/docs).
