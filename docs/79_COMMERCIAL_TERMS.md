<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 79. Aftory Community i umowy komercyjne: podstawy prawne i wersja 1.0 (PSCP-058)

[← Porównanie z konkurencją](78_COMPETITORS.md) · [Licencjonowanie](14_LICENSING.md) · [CRA](77_CRA_SCOPE.md) · [Decyzje](16_DECISION_RECORD.md) · [Mapa funkcji →](80_FEATURE_MAP.md)

Status: **wersja 1.0, zaakceptowana przez właściciela 2026-12-24.** Umowy i zgłoszenia Community przyjmujemy od pierwszego publicznego wydania Aftory (PSCP-112), bo dopiero wtedy jest co licencjonować i działa polityka zgłoszeń z PSCP-104.

Dokument przygotował Claude na podstawie tekstów ustaw. Nie sprawdzał go prawnik i nie jest poradą prawną (docs/16 §6d).

## 1. Dokumenty

| Dokument | Do czego |
|---|---|
| Aftory Community ([PL](../legal/AFTORY_COMMUNITY.md), [EN](../legal/AFTORY_COMMUNITY.en.md)) | Bezpłatna licencja dla firm do 10 aktywnych instalacji, z prawem do SDK w produktach |
| Umowa komercyjna ([PL](../legal/UMOWA_KOMERCYJNA.md), [EN](../legal/COMMERCIAL_AGREEMENT.en.md)) | Abonament powyżej limitu Community: miesięczny albo roczny z rabatem 20%, ceny w §3a |
| Warunki wkładów ([PL](../legal/WARUNKI_WKLADOW.md), [EN](../legal/CONTRIBUTION_TERMS.en.md)) | Prawa do kodu od innych osób, potrzebne do licencjonowania komercyjnego |
| Regulamin zakupu ([PL](../legal/REGULAMIN_ZAKUPU.md), [EN](../legal/PURCHASE_TERMS.en.md)) | Zakup na stronie (PSCP-114, [docs/110](110_ONLINE_PURCHASE.md)). Przygotowany 2026-12-29, **czeka na akceptację właściciela**; działa od uruchomienia sprzedaży |

Wiążąca jest wersja polska; angielska jest tłumaczeniem. Zmiana treści dostaje nowy numer wersji i datę. Kto przyjął starszą, zostaje przy niej, dopóki nie zaakceptuje nowej.

LICENSE.md pozostaje bez zmian. Community dodaje prawa do PolyForm i żadnych nie odbiera.

## 2. Co mówią przepisy i co z tego wynika

| Przepis | Co mówi | Zapis w umowie |
|---|---|---|
| Prawo autorskie, art. 66 | Bez innego zapisu licencja trwa 5 lat i działa tylko w kraju siedziby licencjobiorcy | Czas nieoznaczony i cały świat zapisane wprost |
| art. 68 | Licencję bezterminową można wypowiedzieć na rok naprzód, na koniec roku, jeśli umowa nie stanowi inaczej. Licencja na ponad 5 lat staje się bezterminowa | „Bez limitu czasu” nie znaczy „na zawsze”. Wypowiedzenie Community: 12 miesięcy |
| art. 41 ust. 2 i 4, art. 67 ust. 1 | Umowa obejmuje tylko wyraźnie wymienione i znane pola eksploatacji | Pola wymienione według art. 74 ust. 4 |
| art. 67 ust. 3 | Bez zapisu licencjobiorca nie może upoważnić nikogo dalej | Osobne prawo do przekazywania SDK klientom. Bez niego wbudowanie SDK w produkt byłoby naruszeniem |
| art. 67 ust. 5 | Forma pisemna jest wymagana tylko dla licencji wyłącznej | Licencje są niewyłączne, wystarczy e-mail |
| art. 53 | Przeniesienie praw wymaga formy pisemnej | Wkłady oparte na licencji, nie na przeniesieniu praw |
| art. 74 ust. 3 | Program stworzony przez pracownika w ramach obowiązków należy do pracodawcy, jeśli umowa nie stanowi inaczej | Oświadczenie autora wkładu o prawach i zgodzie pracodawcy |
| art. 75 ust. 2–3, art. 76 | Kopii zapasowej, badania działania i dekompilacji dla współdziałania nie można zakazać | Wprost zachowane |
| Kodeks cywilny, art. 353¹ | Swoboda umów w granicach ustawy | Podstawa limitu, okresu przejściowego i braku kar |
| art. 473 § 2 | Nie można wyłączyć odpowiedzialności za szkodę umyślną | Wyjątek w obu umowach |
| art. 558 | Rękojmię można wyłączyć między przedsiębiorcami, nie wobec konsumenta i nie przy podstępnym zatajeniu wady | Wyłączona „w zakresie dopuszczalnym przez prawo” |
| art. 385¹, 385⁵, 556⁴ | Osoba prowadząca jednoosobową działalność może mieć ochronę jak konsument, gdy umowa nie ma dla niej charakteru zawodowego | Umowa dotyczy zarządzania własnym oprogramowaniem, czyli działalności zawodowej. Nie wolno uzależniać umowy od oświadczenia klienta w tej sprawie, więc umowa go nie wymaga |
| art. 449¹ i 449⁹ | Odpowiedzialności za produkt niebezpieczny nie można wyłączyć | Wyjątek w obu umowach |
| Dyrektywa (UE) 2024/2853 | Oprogramowanie jest produktem dla produktów wprowadzonych po 9.12.2026. Nie obejmuje mienia używanego wyłącznie zawodowo. Ulga tylko dla niekomercyjnego FOSS | Ryzyko przy Aftory małe, bo używają go firmy, ale nie zerowe. Na 23.12.2026 nie znaleziono ogłoszonej polskiej ustawy wdrażającej; projekt UC163 był w toku |
| CRA, zał. I cz. II pkt 8 | Poprawki bezpieczeństwa są bezpłatne | Nie zależą od limitu ani płatności |

## 3. Przyjęte rozwiązania

| Kwestia | Rozwiązanie |
|---|---|
| Instalacja | Środowisko produkcyjne produktu u klienta. Węzły, środowiska testowe i zapasowe się nie liczą |
| Podmioty powiązane | Cała grupa kapitałowa ma jeden wspólny limit |
| Przekroczenie limitu | 30 dni na informację, 90 dni na umowę albo powrót do limitu, bez kar. Potem Aftory nie pozwala dodać kolejnych instalacji (ADR-034, [docs/91](91_LICENSE_KEY.md)) |
| Odnawianie | Klucz licencji wklejany raz, przedłużenie Aftory pobiera samo; bez internetu ręcznie (ADR-035) |
| Kontrola | Klient sam podaje liczbę instalacji, najwyżej raz w roku. Bez telemetrii |
| Udzielenie Community | E-mail i potwierdzenie. Właściciel wie, kto używa Aftory, co jest też potrzebne do informowania o podatnościach |
| Koniec umowy | 90 dni na eksport. Klienci końcowi zachowują przekazane egzemplarze z SDK |
| Zmiana ceny | E-mail 30 dni wcześniej, od następnego okresu; klient może wtedy odejść bez kosztów (§3b) |
| Okres bez opłat | Pole w karcie zamówienia: brak, 30 dni albo 3 miesiące (§3b) |
| Limit odpowiedzialności | Community: tylko to, czego nie wolno wyłączyć. Komercyjna: do 100% rocznych opłat |

## 3a. Ceny (właściciel, 2026-12-23)

Kwoty netto, plus VAT, jeśli jest należny. Cennik na stronie i tutaj to zaproszenie do zawarcia umowy, a nie oferta (Kodeks cywilny, art. 71). Nie zbadano, ile firmy naprawdę zapłacą.

| Aktywne instalacje | Miesięcznie | Rocznie (−20%) |
|---|---|---|
| do 10 (Community) | 0 zł | 0 zł |
| do 50 | 299 zł | 2870,40 zł |
| do 200 | 799 zł | 7670,40 zł |
| do 1000 | 1999 zł | 19 190,40 zł |
| powyżej 1000 | wycena | wycena |

## 3b. Wnioski z modelu OpenBota (2026-12-23)

Właściciel zgadza się z tymi wnioskami.

OpenBot ma tę samą licencję publiczną (PolyForm Noncommercial) i osobną umowę dla firm. Przychodów tej firmy nie udało się potwierdzić.

| Temat | OpenBot | Aftory |
|---|---|---|
| Za co się płaci | Osoba, która się loguje | Bez zmian: aktywne instalacje (§3a) |
| Zakup | [Stripe](https://openbot.run/terms), subskrypcja miesięczna lub roczna, bez rozmowy | Publiczne ceny i umowa, zakup online do 1000 instalacji, wyżej rozmowa. Do sprawdzenia: czy operator płatności obsłuży właściciela w jego formie prawnej |
| Zmiana ceny | [Od następnego okresu, 30 dni uprzedzenia](https://openbot.run/commercial-license) | To samo |
| Pilnowanie | [Serwer licencji, po 24 h bez połączenia brak nowych logowań](https://openbot.run/commercial-license) | Klucz, który odnawia się sam, a działa też bez internetu (ADR-035) |
| Start | [Licencja dla firm bezpłatna do 1.12.2026](https://coldiq.com/university/openbot/is-openbot-free) (źródło wtórne) | Właściciel zgadza się na okres bez opłat, miesiąc albo kwartał (2026-12-23). Plan: kwartał dla firm, które przyjdą na start, potem 30 dni próby |
| Dodatkowe przychody | [Serwery i kredyty](https://openbot.run/pl/pricing) | Nie teraz: Aftory działa u klienta |

## 3c. Zakup przez internet (przepisy, 2026-12-24)

Do uruchomienia sprzedaży umowę zawiera się e-mailem. Zakup na stronie wymaga więcej, a [docs/110](110_ONLINE_PURCHASE.md) §3 to realizuje. Umowa i regulamin idą w załącznikach jako tekst, nie PDF:

| Przepis | Co mówi | Co z tego wynika |
|---|---|---|
| Ustawa o świadczeniu usług drogą elektroniczną, art. 5 | Usługodawca podaje adres elektroniczny oraz nazwę i adres, a osoba fizyczna imię, nazwisko, miejsce zamieszkania i adres | Strona ze sprzedażą musi pokazać adres właściciela. Ten sam adres wpisuje się w [docs/94](94_SECURITY_INFORMATION.md). **Właściciel wybiera, który adres będzie publiczny** |
| art. 8 | Regulamin udostępniony bezpłatnie przed umową, do zapisania; bez tego nie wiąże. Zawiera zakres usług, wymagania techniczne, zakaz treści bezprawnych, zawieranie i rozwiązywanie umów oraz reklamacje | Dochodzi krótki regulamin sklepu. Umowa komercyjna go nie zastępuje |
| Kodeks cywilny, art. 384 § 4 | Wzorzec elektroniczny trzeba udostępnić przed umową tak, żeby dało się go zachować | PDF umowy przy zamówieniu i w e-mailu z potwierdzeniem |
| art. 384¹ | Nowy wzorzec wiąże w trwającej umowie, gdy został doręczony, a druga strona nie wypowiedziała jej w najbliższym terminie | Zmiana ceny e-mailem 30 dni wcześniej z prawem odejścia mieści się w tej zasadzie |
| art. 66¹ § 2 i 4 | Przed umową informuje się o krokach zakupu, poprawianiu błędów, językach i zapisaniu treści. Nie dotyczy umów przez e-mail; firmy mogą to wyłączyć | Zakup przez e-mail pozostaje najprostszy. Na stronie potrzebny jest ekran podsumowania z możliwością poprawek |
| Ustawa o prawach konsumenta, art. 7aa | Jednoosobowa firma ma część praw konsumenta, w tym odstąpienie, gdy umowa nie ma dla niej charakteru zawodowego. Nie wolno uzależnić zakupu od oświadczenia o charakterze zawodowym | Umowa od początku opisuje użycie zawodowe (§2). Propozycja: uznać odstąpienie w 14 dni każdemu, kto o nie poprosi, zamiast spierać się o wyjątek |
| art. 17 ust. 3 i 4 | Przycisk musi mówić o obowiązku zapłaty, inaczej umowa z konsumentem nie powstaje | Przycisk „Zamawiam i płacę” także przy sprzedaży dla firm |

Zmiany ustaw z 2026 r. sprawdzono: nowelizacja ustawy o usługach elektronicznych (poz. 1296) dotyczy przede wszystkim aktu o usługach cyfrowych i nie zmienia art. 5 i 8, a nowelizacja praw konsumenta (poz. 1353) działa od 27 września 2027 r. Przed uruchomieniem sprzedaży trzeba sprawdzić to jeszcze raz.

## 4. Kto może sprzedawać

Licencji może udzielić osoba fizyczna, bo do niej należą prawa. Sprzedaż jest jednak działalnością zarobkową. Bez rejestracji można ją prowadzić tylko w granicach art. 5 Prawa przedsiębiorców: przychód do 225% minimalnego wynagrodzenia w każdym kwartale i brak działalności gospodarczej przez ostatnie 60 miesięcy. Powyżej potrzebny jest wpis do CEIDG albo spółka. Podatki i ewentualny VAT trzeba ustalić z księgowym przed pierwszą umową płatną; tego dokumentu nie obejmują.

Osoba fizyczna odpowiada całym majątkiem. Limity z umów zmniejszają ryzyko, ale nie działają wobec szkód, których nie wolno wyłączyć. Spółka albo ubezpieczenie OC to osobna decyzja właściciela.

## 5. Co zostało

| Co | Kiedy |
|---|---|
| Adres i strona licencjodawcy w umowie i w [docs/94](94_SECURITY_INFORMATION.md) | Po zakupie domeny |
| Czas pierwszej odpowiedzi i długość okresu bez opłat w karcie zamówienia | Przed pierwszą umową. Dziś uzupełnia się je osobno dla każdej firmy |
| Para kluczy właściciela, bez niej limit nie działa ([docs/91](91_LICENSE_KEY.md) §6) | Przed pierwszym wydaniem |
| Ponowne sprawdzenie przepisów z §3c, konto u operatora i pozostałe kroki z [docs/110](110_ONLINE_PURCHASE.md) §7 | Przed sprzedażą przez internet |

Community jest w paczce wydania po polsku i angielsku. Strona i README opisują Community i ceny tak samo jak §3a.

## 6. Czego nie sprawdzono

- Prawa innych państw niż Polska, także dla klientów zagranicznych.
- Orzecznictwa: analiza opiera się na brzmieniu przepisów.
- Podatków przy sprzedaży przez internet, także klientom z innych państw. Tego, czy operator płatności przyjmie sprzedawcę: rozstrzygnie to weryfikacja konta.

## 7. Źródła (2026-12-23)

- Ustawa o prawie autorskim i prawach pokrewnych, [Dz.U. 2025 poz. 24](https://eli.gov.pl/api/acts/DU/2025/24/text/T/D20250024L.pdf)
- Kodeks cywilny, [Dz.U. 2026 poz. 795](https://api.sejm.gov.pl/eli/acts/DU/2026/795/text/T/D20260795L.pdf)
- Ustawa o świadczeniu usług drogą elektroniczną, [Dz.U. 2024 poz. 1513](https://api.sejm.gov.pl/eli/acts/DU/2024/1513/text.pdf), zmiana [Dz.U. 2026 poz. 1296](https://api.sejm.gov.pl/eli/acts/DU/2026/1296/text.pdf)
- Ustawa o prawach konsumenta, [Dz.U. 2026 poz. 1244](https://api.sejm.gov.pl/eli/acts/DU/2026/1244/text.pdf), zmiana [Dz.U. 2026 poz. 1353](https://api.sejm.gov.pl/eli/acts/DU/2026/1353/text.pdf)
- Prawo przedsiębiorców, [Dz.U. 2026 poz. 1484](https://api.sejm.gov.pl/eli/acts/DU/2026/1484/text/T/D20261484L.pdf)
- Dyrektywa (UE) 2024/2853, [tekst urzędowy](https://eur-lex.europa.eu/eli/dir/2024/2853/oj), czytana w [wersji przyjętej przez Radę i Parlament](https://data.consilium.europa.eu/doc/document/PE-7-2024-INIT/pl/pdf); [stan projektu UC163](https://cooniknuja.pl/projekty-rzadowe/projekt-ustawy-o-zmianie-ustawy-kodeks-cywilny-oraz-ustawy-kodeks-postepowania-cywilnego/) (źródło wtórne)
- Rozporządzenie (UE) 2024/2847: [docs/77](77_CRA_SCOPE.md) §7
