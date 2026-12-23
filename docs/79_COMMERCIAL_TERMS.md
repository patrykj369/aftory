<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 79. Aftory Community i umowy komercyjne: podstawy prawne i projekty (PSCP-058)

[← Porównanie z konkurencją](78_COMPETITORS.md) · [Licencjonowanie](14_LICENSING.md) · [CRA](77_CRA_SCOPE.md) · [Decyzje](16_DECISION_RECORD.md) · [Mapa funkcji →](80_FEATURE_MAP.md)

Status: projekty z 2026-12-23, do akceptacji właściciela. **Nic z tego nie obowiązuje**, dopóki właściciel nie opublikuje wersji 1.0.

Dokument przygotował Claude na podstawie tekstów ustaw. Nie sprawdzał go prawnik i nie jest poradą prawną (docs/16 §6d).

## 1. Projekty

| Dokument | Do czego |
|---|---|
| [Aftory Community](../legal/drafts/AFTORY_COMMUNITY.md) | Bezpłatna licencja dla firm do 10 aktywnych instalacji, z prawem do SDK w produktach |
| [Umowa komercyjna](../legal/drafts/UMOWA_KOMERCYJNA.md) | Abonament powyżej limitu Community: miesięczny albo roczny z rabatem 20%, ceny w §3a |
| [Warunki wkładów](../legal/drafts/WARUNKI_WKLADOW.md) | Prawa do kodu od innych osób, potrzebne do licencjonowania komercyjnego |

LICENSE.md pozostaje bez zmian. Community dodaje prawa do PolyForm i żadnych nie odbiera.

## 2. Co mówią przepisy i co z tego wynika

| Przepis | Co mówi | Zapis w projekcie |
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
| art. 473 § 2 | Nie można wyłączyć odpowiedzialności za szkodę umyślną | Wyjątek w obu projektach |
| art. 558 | Rękojmię można wyłączyć między przedsiębiorcami, nie wobec konsumenta i nie przy podstępnym zatajeniu wady | Wyłączona „w zakresie dopuszczalnym przez prawo” |
| art. 385¹, 385⁵, 556⁴ | Osoba prowadząca jednoosobową działalność może mieć ochronę jak konsument, gdy umowa nie ma dla niej charakteru zawodowego | Umowa dotyczy zarządzania własnym oprogramowaniem, czyli działalności zawodowej. Nie wolno uzależniać umowy od oświadczenia klienta w tej sprawie, więc projekt go nie wymaga |
| art. 449¹ i 449⁹ | Odpowiedzialności za produkt niebezpieczny nie można wyłączyć | Wyjątek w obu projektach |
| Dyrektywa (UE) 2024/2853 | Oprogramowanie jest produktem dla produktów wprowadzonych po 9.12.2026. Nie obejmuje mienia używanego wyłącznie zawodowo. Ulga tylko dla niekomercyjnego FOSS | Ryzyko przy Aftory małe, bo używają go firmy, ale nie zerowe. Na 23.12.2026 nie znaleziono ogłoszonej polskiej ustawy wdrażającej; projekt UC163 był w toku |
| CRA, zał. I cz. II pkt 8 | Poprawki bezpieczeństwa są bezpłatne | Nie zależą od limitu ani płatności |

## 3. Wybory w projekcie

| Kwestia otwarta w docs/14 | Propozycja |
|---|---|
| Instalacja | Środowisko produkcyjne produktu u klienta. Węzły, środowiska testowe i zapasowe się nie liczą |
| Podmioty powiązane | Cała grupa kapitałowa ma jeden wspólny limit |
| Przekroczenie limitu | 30 dni na informację, 90 dni na umowę albo powrót do limitu, bez kar. Potem Aftory nie pozwala dodać kolejnych instalacji (ADR-034, [docs/91](91_LICENSE_KEY.md)) |
| Odnawianie | Klucz licencji wklejany raz, przedłużenie Aftory pobiera samo; bez internetu ręcznie (ADR-035) |
| Kontrola | Klient sam podaje liczbę instalacji, najwyżej raz w roku. Bez telemetrii |
| Udzielenie Community | E-mail i potwierdzenie. Właściciel wie, kto używa Aftory, co jest też potrzebne do informowania o podatnościach |
| Koniec umowy | 90 dni na eksport. Klienci końcowi zachowują przekazane egzemplarze z SDK |
| Limit odpowiedzialności | Community: tylko to, czego nie wolno wyłączyć. Komercyjna: do 100% rocznych opłat |

## 3a. Ceny (właściciel, 2026-12-23)

Kwoty netto. To jeszcze nie oferta: zaczną obowiązywać razem z wersją 1.0 umów. Nie zbadano, ile firmy naprawdę zapłacą.

| Aktywne instalacje | Miesięcznie | Rocznie (−20%) |
|---|---|---|
| do 10 (Community) | 0 zł | 0 zł |
| do 50 | 299 zł | 2870,40 zł |
| do 200 | 799 zł | 7670,40 zł |
| do 1000 | 1999 zł | 19 190,40 zł |
| powyżej 1000 | wycena | wycena |

## 3b. Wnioski z modelu OpenBota (2026-12-23)

Właściciel zgadza się z tymi wnioskami. Zaczną obowiązywać razem z wersją 1.0 umów.

OpenBot ma tę samą licencję publiczną (PolyForm Noncommercial) i osobną umowę dla firm. Przychodów tej firmy nie udało się potwierdzić.

| Temat | OpenBot | Aftory |
|---|---|---|
| Za co się płaci | Osoba, która się loguje | Bez zmian: aktywne instalacje (§3a) |
| Zakup | [Stripe](https://openbot.run/terms), subskrypcja miesięczna lub roczna, bez rozmowy | Publiczne ceny i umowa, zakup online do 1000 instalacji, wyżej rozmowa. Do sprawdzenia: czy operator płatności obsłuży właściciela w jego formie prawnej |
| Zmiana ceny | [Od następnego okresu, 30 dni uprzedzenia](https://openbot.run/commercial-license) | To samo |
| Pilnowanie | [Serwer licencji, po 24 h bez połączenia brak nowych logowań](https://openbot.run/commercial-license) | Klucz, który odnawia się sam, a działa też bez internetu (ADR-035) |
| Start | [Licencja dla firm bezpłatna do 1.12.2026](https://coldiq.com/university/openbot/is-openbot-free) (źródło wtórne) | Właściciel zgadza się na okres bez opłat, miesiąc albo kwartał (2026-12-23). Plan: kwartał dla firm, które przyjdą na start, potem 30 dni próby |
| Dodatkowe przychody | [Serwery i kredyty](https://openbot.run/pl/pricing) | Nie teraz: Aftory działa u klienta |

## 4. Kto może sprzedawać

Licencji może udzielić osoba fizyczna, bo do niej należą prawa. Sprzedaż jest jednak działalnością zarobkową. Bez rejestracji można ją prowadzić tylko w granicach art. 5 Prawa przedsiębiorców: przychód do 225% minimalnego wynagrodzenia w każdym kwartale i brak działalności gospodarczej przez ostatnie 60 miesięcy. Powyżej potrzebny jest wpis do CEIDG albo spółka. Podatki i ewentualny VAT trzeba ustalić z księgowym przed pierwszą umową płatną; tego dokumentu nie obejmują.

Osoba fizyczna odpowiada całym majątkiem. Limity z projektów zmniejszają ryzyko, ale nie działają wobec szkód, których nie wolno wyłączyć. Spółka albo ubezpieczenie OC to osobna decyzja właściciela.

## 5. Zanim cokolwiek zostanie opublikowane

1. Właściciel akceptuje treść i wybory z §3.
2. PSCP-104: polityka zgłoszeń podatności, ocena ryzyka i okres wsparcia, bo licencja Community może uruchomić obowiązki producenta z CRA ([docs/77](77_CRA_SCOPE.md) §2.2).
3. Wersja 1.0 Community trafia do katalogu głównego i do paczki wydania; dochodzi wersja angielska.
4. Strona i README opisują Community dopiero po publikacji. Dziś mówią, że firma potrzebuje osobnej, płatnej licencji.
5. Ceny są ustalone (§3a), ale obowiązują dopiero od publikacji.

## 6. Czego nie sprawdzono

- Prawa innych państw niż Polska, także dla klientów zagranicznych.
- Orzecznictwa; analiza opiera się na brzmieniu przepisów.
- Podatków i obowiązków informacyjnych sprzedaży przez internet.

## 7. Źródła (2026-12-23)

- Ustawa o prawie autorskim i prawach pokrewnych, [Dz.U. 2025 poz. 24](https://eli.gov.pl/api/acts/DU/2025/24/text/T/D20250024L.pdf)
- Kodeks cywilny, [Dz.U. 2026 poz. 795](https://api.sejm.gov.pl/eli/acts/DU/2026/795/text/T/D20260795L.pdf)
- Prawo przedsiębiorców, [Dz.U. 2026 poz. 1484](https://api.sejm.gov.pl/eli/acts/DU/2026/1484/text/T/D20261484L.pdf)
- Dyrektywa (UE) 2024/2853, [tekst urzędowy](https://eur-lex.europa.eu/eli/dir/2024/2853/oj), czytana w [wersji przyjętej przez Radę i Parlament](https://data.consilium.europa.eu/doc/document/PE-7-2024-INIT/pl/pdf); [stan projektu UC163](https://cooniknuja.pl/projekty-rzadowe/projekt-ustawy-o-zmianie-ustawy-kodeks-cywilny-oraz-ustawy-kodeks-postepowania-cywilnego/) (źródło wtórne)
- Rozporządzenie (UE) 2024/2847: [docs/77](77_CRA_SCOPE.md) §7
