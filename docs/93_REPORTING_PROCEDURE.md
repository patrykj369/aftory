<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 93. Gdy podatność lub incydent dotyczy samego Aftory (PSCP-104)

[← Ocena ryzyka](92_RISK_ASSESSMENT.md) · [Polityka bezpieczeństwa](../SECURITY.md) · [Zegar zgłoszeń](54_CRA_REPORTING_CLOCK.md) · [CRA: zakres i luki](77_CRA_SCOPE.md) · [Informacje dla użytkownika →](94_SECURITY_INFORMATION.md)

Status: PSCP-104, scalone 2026-12-24. Procedura dla opiekuna Aftory, nie dla użytkowników. Przygotował ją Claude na podstawie tekstu aktu i strony ENISA; nie jest poradą prawną.

Obowiązuje od pierwszego publicznego wydania. Wtedy Aftory może być produktem wprowadzonym do obrotu, a art. 14 CRA stosuje się od 11.09.2026 ([docs/77](77_CRA_SCOPE.md) §2.2).

## 1. Skąd się dowiadujemy

| Źródło | Jak często | Co robić |
|---|---|---|
| Skrzynka z [SECURITY.md](../SECURITY.md) | w każdy dzień roboczy | Potwierdzić odbiór, zapisać czas, przejść do §3 |
| `scripts/check.sh` i `scripts/image-scan.sh` na ostatnim wydaniu | co tydzień i po głośnej podatności | Sprawdzić, czy da się ją wykorzystać w Aftory |
| Użytkownik zgłasza włamanie lub dziwne działanie | od razu | §2, zegar biegnie |

Pierwszy zapis w sprawie to zawsze **data i godzina, kiedy dowiedział się o niej człowiek**. Od tej chwili liczą się terminy. Do prowadzenia sprawy służy samo Aftory (Zgłoszenia CRA, [docs/54](54_CRA_REPORTING_CLOCK.md)) na własnej instalacji właściciela. Bez niej wystarczy tabela z §4 w prywatnym miejscu, nigdy w repozytorium.

## 2. Czy trzeba zgłaszać

| Pytanie | Tak | Nie |
|---|---|---|
| Czy są wiarygodne podstawy, że ktoś **wykorzystał** podatność Aftory w cudzym systemie bez zgody właściciela? | Zgłoszenie „aktywnie wykorzystywana podatność” | Zwykła obsługa, §3 |
| Czy zdarzenie narusza lub może naruszyć ochronę ważnych danych lub funkcji Aftory u użytkowników? | Zgłoszenie „poważny incydent” | dalej |
| Czy ktoś umieścił lub mógł umieścić złośliwy kod w Aftory albo przez Aftory? Na przykład przejęte konto GitHub, podmieniona paczka, ujawniony klucz prywatny | Zgłoszenie „poważny incydent” | Zwykła obsługa |

Sama podatność znaleziona przez badacza, bez śladu wykorzystania, nie uruchamia terminu 24 h. W razie wątpliwości przyjmujemy, że zgłaszać trzeba: wczesne ostrzeżenie można potem uzupełnić.

### Terminy

| Kiedy | Co | Podstawa |
|---|---|---|
| 24 h od uzyskania wiedzy | Wczesne ostrzeżenie | art. 14 ust. 2 lit. a, ust. 4 lit. a |
| 72 h od uzyskania wiedzy | Zgłoszenie z pierwszą oceną i środkami, które użytkownik może zastosować | lit. b |
| 14 dni od dostępnej poprawki (podatność) albo miesiąc od zgłoszenia 72 h (incydent) | Raport końcowy | lit. c |
| bez zbędnej zwłoki | Poinformowanie użytkowników o zagrożeniu i o tym, co mają zrobić | art. 14 ust. 8 |

Terminy biegną też w nocy, w weekend i w święta.

### Gdzie i jak

1. Zgłoszenie składa się przez [Single Reporting Platform](https://portal.cra-srp.enisa.europa.eu) ENISA, do CSIRT kraju głównej siedziby producenta. Dla Polski jest to CSIRT NASK. Formularz jest po angielsku.
2. Potrzebne jest osobiste konto EU Login z włączonym uwierzytelnianiem wieloskładnikowym. **Konto trzeba założyć przed pierwszym wydaniem**, bo w ciągu 24 godzin nie warto walczyć z rejestracją.
3. Samą rejestrację producenta w SRP ENISA zaleca dopiero wtedy, gdy jest co zgłosić. Weryfikacja przez CSIRT może trwać równolegle: do 20 zgłoszeń można złożyć przed jej zakończeniem.
4. Gdy platforma nie działa, trzeba poczekać i złożyć zgłoszenie po jej powrocie. W pilnej sprawie można wcześniej napisać do CSIRT NASK, ale to nie zastępuje zgłoszenia.
5. Zapisać czas złożenia i numer sprawy.

Zastępca: gdy właściciel jest nieosiągalny dłużej niż dobę, zgłoszenia nie złoży nikt. Osoba z dostępem do skrzynki i własnym kontem EU Login usuwa to ryzyko (docs/92, R5).

## 3. Obsługa krok po kroku

1. **Potwierdź** odbiór zgłaszającemu i ustal, czy woli inny kanał.
2. **Odtwórz** na instalacji z danymi syntetycznymi. Zapisz wersje, których to dotyczy.
3. **Oceń**: CVSS, co zyskuje atakujący, czy da się to wykorzystać przy instalacji zgodnej z instrukcją. Sprawdź tabelę z §2 jeszcze raz.
4. **Otwórz szkic komunikatu** na GitHubie (Security, Advisories, New draft). Szkic i prywatna kopia repozytorium nie są publiczne. Poprawki nie wypychaj wcześniej na publiczną gałąź, bo sama zmiana zdradza podatność.
5. **Napraw** w wydaniu poprawkowym `x.y.Z`, bez nowych funkcji, z testem, który bez poprawki nie przechodzi.
6. **Sprawdź**: `scripts/check.sh`, `scripts/image-scan.sh`, `scripts/host-test.sh`.
7. **Wydaj** paczkę, notatkę w `CHANGELOG.md` (EN i PL) i komunikat z numerem CVE. O numer można poprosić przy publikacji komunikatu na GitHubie.
8. **Powiadom** firmy z licencją e-mailem w dniu wydania: czego dotyczy, które wersje, co zrobić, do kiedy. Tekst z §5. Użytkownicy bez umowy dostają komunikat publiczny.
9. **Zamknij**: raport końcowy, jeśli było zgłoszenie, wpis w docs/92 §6 i wniosek, czy trzeba zmienić test lub kontrolę.

Gdy wyciekł **klucz prywatny licencji**, nikt nie traci danych, ale ktoś może wystawiać klucze: nowa para kluczy i wydanie z nowym kluczem publicznym ([docs/91](91_LICENSE_KEY.md) §6). Gdy przejęto **konto GitHub**, najpierw zmiana hasła i odebranie sesji i tokenów, potem usunięcie paczek z niepewnego okresu i komunikat z sumami prawdziwych.

## 4. Co zapisać w sprawie

| Pole | Uwaga |
|---|---|
| Czas uzyskania wiedzy | UTC, oraz skąd |
| Rodzaj | podatność aktywnie wykorzystywana, poważny incydent, zwykła podatność |
| Dotknięte wersje i część produktu | |
| Kraje, w których produkt jest dostępny | Wczesne ostrzeżenie o nie pyta, jeśli są znane |
| Czas i numer: ostrzeżenie, zgłoszenie, raport | |
| Czas poprawki i powiadomienia użytkowników | |
| Decyzja „nie zgłaszamy” i powód | Też zostaje w śladzie |

## 5. Tekst powiadomienia użytkowników

> **Aftory [wersja]: poprawka bezpieczeństwa, zainstaluj do [data]**
>
> W Aftory [wersje od–do] jest podatność [CVE lub GHSA], waga [poziom]. Pozwala ona [co, jednym zdaniem]. [Wiemy, że ktoś ją wykorzystuje. / Nie mamy sygnałów, że ktoś ją wykorzystuje.]
>
> Co zrobić: zainstaluj [wersja] poleceniem `aftoryctl upgrade`. Jeśli nie możesz od razu: [obejście]. Jak sprawdzić, czy ktoś z niej skorzystał: [gdzie patrzeć].
>
> Szczegóły: [adres komunikatu]. Pytania: contact@patrykjablonski.cloud

Wersja angielska idzie razem z polską.

## 6. Przed pierwszym wydaniem

| Co | Kto | Stan |
|---|---|---|
| Konto EU Login z MFA | właściciel | do zrobienia |
| Okres wsparcia w SECURITY.md i docs/94 | właściciel | rok (2026-12-24); miesiąc i rok wpisać w dniu wydania |
| Adres pocztowy i strona w docs/94, skrzynka zgłoszeń w domenie Aftory | właściciel | po zakupie domeny |
| MFA na koncie GitHub i na skrzynce zgłoszeń | właściciel | do sprawdzenia |
| Prywatne zgłoszenia na GitHubie (Settings, Advanced Security, Private vulnerability reporting) jako drugi kanał | właściciel | wyłączone 2026-12-24, do decyzji |
| Zastępca | właściciel | do decyzji |
| Próba na sucho: zmyślona podatność, §2–§5 bez wysyłania czegokolwiek | właściciel, z pomocą | przed wydaniem 1.0 |

## 7. Źródła

- Art. 14 rozporządzenia (UE) 2024/2847: [tekst urzędowy](https://eur-lex.europa.eu/eli/reg/2024/2847/oj), jak w docs/77 §7.
- [FAQ ENISA o Single Reporting Platform](https://www.enisa.europa.eu/topics/product-security/vulnerability-services/eu-incident-response-and-cyber-crisis-management/single-reporting-platform-srp/frequently-asked-questions): konto EU Login z MFA, rejestracja dopiero przy zgłoszeniu, do 20 zgłoszeń przed weryfikacją, postępowanie przy niedostępności, język angielski. Czytano kopię strony z 2026-11-08; przed użyciem sprawdzić ponownie.
