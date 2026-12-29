---
# SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
slug: sbom-vex-csaf-co-dac-klientowi
title: SBOM, VEX i CSAF: czego naprawdę potrzebuje klient?
description: Trzy pliki, o które producenci oprogramowania są pytani coraz częściej. Na jakie pytanie odpowiada każdy z nich, jak wygląda, co mówi o nim CRA i od czego zacząć w małym zespole.
---
Dział bezpieczeństwa klienta przysyła ankietę i prosi o SBOM. Tydzień później jego skaner znajduje w nim czterdzieści CVE i pada pytanie, które z nich mają znaczenie. Po poprawce klient chce komunikatu, który wczyta do swojego narzędzia. To trzy różne pytania i do każdego jest inny plik.

![papers]

## SBOM: co jest w środku

SBOM to lista komponentów jednego wydania z ich wersjami. W użyciu są dwa formaty: [CycloneDX](https://cyclonedx.org/) i [SPDX](https://spdx.dev/).

CRA wymaga, żeby producent miał SBOM w powszechnie używanym formacie, który odczyta maszyna, i żeby obejmował on co najmniej bezpośrednie zależności ([załącznik I, część II](https://prighter.com/resources/laws/cyber-resilience-act/articles/annex-i)). Nie wymaga publikowania go. Jeśli zdecydujesz się go udostępnić, musisz podać użytkownikom, gdzie jest ([załącznik II](https://www.springlex.eu/en/packages/cra/cra-regulation/annex-2/)).

Dwie praktyczne uwagi:

- Twórz SBOM w trakcie budowania i trzymaj osobny dla każdego wydania. SBOM zrobiony później z bieżącego kodu opisuje wydanie, którego nikt nie ma.
- Powiąż go z sumą kontrolną buildu, nie tylko z numerem wersji.

## VEX: czy to nas dotyczy

Podatna biblioteka w SBOM nie oznacza jeszcze podatnego produktu. Funkcja może nigdy nie być wywoływana albo być wyłączona. W pliku VEX producent mówi to wprost, dla jednej podatności w jednym wydaniu. Możliwe są cztery odpowiedzi: dotyczy, nie dotyczy, naprawiona, w trakcie analizy. „Nie dotyczy” wymaga uzasadnienia ([minimalne wymagania, CISA](https://cisa.gov/sites/default/files/2023-04/minimum-requirements-for-vex-508c.pdf)).

VEX nie jest jednym formatem. Może to być plik [OpenVEX](https://github.com/openvex/spec), część dokumentu CycloneDX albo profil CSAF. Zapytaj klienta, który z nich czyta jego skaner.

Takie stwierdzenie powinien wydać człowiek. Klienci wyłączają na jego podstawie alerty, więc błędne „nie dotyczy” jest gorsze niż brak odpowiedzi.

## CSAF: co mają zrobić klienci

Komunikat bezpieczeństwa mówi klientom, że podatność istnieje, które wersje ją mają, jak jest poważna i co zrobić. [CSAF 2.0](https://docs.oasis-open.org/csaf/csaf/v2.0/os/csaf-v2.0-os.html) to standard OASIS, dzięki któremu odczyta go też maszyna.

Po wydaniu poprawki CRA wymaga od producenta publicznej informacji o podatności: opisu, produktów, których dotyczy, skutków, wagi i sposobu naprawy. Formatu nie narzuca. Ludziom wystarczy strona internetowa, a do niej mamy [gotowy wzór](jak-napisac-komunikat-bezpieczenstwa-wzor.html). Plik CSAF pomaga klientom, którzy śledzą dziesiątki dostawców.

## Od czego zacząć

1. SBOM z każdego buildu. To jeden krok w pipeline, a od niego zależy cała reszta.
2. Strona z komunikatami bezpieczeństwa i adres do zgłoszeń.
3. VEX dla podatności, o które klienci pytają najczęściej, a nie od razu dla całej listy.
4. CSAF, gdy pierwszy klient poprosi o plik albo gdy komunikatów jest więcej niż kilka w roku.

Żaden z tych plików nie mówi, czy klient zainstalował poprawkę. Do tego potrzebne są dane z działającej instalacji.

Aftory importuje SBOM w obu formatach, importuje i eksportuje OpenVEX i CycloneDX VEX, a z ocen zatwierdzonych przez człowieka przygotowuje komunikaty w CSAF 2.0. Podpisujesz je i publikujesz sam.
