<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 77. CRA: zakres, mapa wymagań, luki i plan do 11.12.2027 (PSCP-057)

[← Materiał do zgłoszeń CRA](76_AI_REPORTING.md) · [Zegar zgłoszeń](54_CRA_REPORTING_CLOCK.md) · [Licencjonowanie](14_LICENSING.md) · [Porównanie z konkurencją →](78_COMPETITORS.md)

Status: analiza z 2026-12-23, scalona (PR #82).

**Czym ten dokument jest.** Przygotował go Claude na podstawie tekstu rozporządzenia i wytycznych. Nie sprawdzał go prawnik (decyzja właściciela, [docs/16](16_DECISION_RECORD.md) §6d) i nie jest poradą prawną. Nie deklaruje zgodności ani certyfikacji Aftory ani żadnego produktu klienta. Miejsca, w których ocena jest niepewna, są oznaczone.

## 1. O co chodzi

Rozporządzenie (UE) 2024/2847 (Cyber Resilience Act, CRA) nakłada na producentów produktów z elementami cyfrowymi, także samego oprogramowania, obowiązki dotyczące bezpieczeństwa produktu i obsługi podatności po wydaniu.

| Data | Co obowiązuje | Podstawa |
|---|---|---|
| 11.09.2026 | Zgłaszanie aktywnie wykorzystywanych podatności i poważnych incydentów. Dotyczy też produktów wprowadzonych do obrotu wcześniej | art. 14, art. 69 ust. 3, art. 71 |
| 11.12.2027 | Pozostałe obowiązki. Produkty wprowadzone wcześniej podlegają im dopiero po istotnej modyfikacji | art. 69 ust. 2, art. 71 |

Zgłoszenia składa się przez Single Reporting Platform (SRP) ENISA. Platforma działa od 11.09.2026, nie ma API i w chwili sprawdzenia była tylko po angielsku. Koordynatorem w Polsce jest CSIRT NASK.

## 2. Kogo dotyczy

### 2.1. Klienci Aftory

Aftory jest dla firm, które wydają oprogramowanie instalowane u klientów. Taka firma jest zwykle producentem w rozumieniu art. 3 pkt 13, jeśli udostępnia produkt na rynku UE w ramach działalności handlowej, a produkt łączy się z urządzeniem lub siecią (art. 2 ust. 1). Czysta usługa w przeglądarce zwykle nie wchodzi w zakres. Czy konkretny produkt podlega CRA, ustala jego producent, nie Aftory.

### 2.2. Samo Aftory

| Pytanie | Ocena | Pewność |
|---|---|---|
| Czy Aftory jest produktem z elementami cyfrowymi? | Tak. To oprogramowanie instalowane u użytkownika i komunikujące się przez sieć | wysoka |
| Czy producentem może być osoba fizyczna? | Tak, art. 3 pkt 13 mówi o osobie fizycznej lub prawnej, także gdy produkt jest darmowy | wysoka |
| Czy działa ulga dla wolnego i otwartego oprogramowania? | Nie. Art. 3 pkt 48 wymaga licencji dającej wszystkie prawa do swobodnego użycia, zmiany i rozpowszechniania. PolyForm Noncommercial ogranicza użycie komercyjne | wysoka |
| Czy publiczne repozytorium to już wprowadzenie do obrotu? | Raczej nie, dopóki kod jest w budowie i nie ma wydania. Wytyczne mówią tak o kodzie niedokończonym i o kodzie FOSS, nie wprost o kodzie na licencji takiej jak PolyForm | średnia |
| Co uruchamia obowiązki producenta? | Dostarczenie do używania w ramach działalności handlowej, także bezpłatne (art. 3 pkt 21–22). Ostrożnie przyjmujemy pierwsze publiczne wydanie paczki, a najpóźniej pierwszą licencję dla firmy, płatną albo Community | średnia |

**Zasada projektu:** przed pierwszym publicznym wydaniem Aftory ma być gotowe do art. 14 (PSCP-104). Paczka wersji testowej może być udostępniona na podstawie art. 4 ust. 3 tylko na czas potrzebny do testów i z widoczną informacją, że nie spełnia wymagań.

### 2.3. Kategoria Aftory: ryzyko do pilnowania

Od kategorii zależy, czy producent może sam ocenić zgodność. Załącznik III, klasa I obejmuje systemy SIEM. Rozporządzenie wykonawcze 2025/2392 opisuje je jako produkty, które zbierają dane z wielu źródeł, analizują je i korelują oraz pokazują jako informacje do działania w celach bezpieczeństwa, na przykład do wykrywania zagrożeń, analizy śledczej lub zgodności. Aftory częściowo pasuje do tego opisu.

- **Nasza ocena:** kategoria domyślna. Główną funkcją Aftory jest rejestr wydań i instalacji, weryfikacja, co działa u klienta, i prowadzenie kampanii poprawek. Wytyczne podają podobny przypadek: narzędzie SOAR wykonuje funkcje SIEM, ale jego główna funkcja znacząco je przekracza, więc zasadniczo nie jest SIEM. Pewność średnia.
- **Skutek pomyłki:** produkt klasy I wolno ocenić samodzielnie tylko przy pełnym zastosowaniu norm zharmonizowanych (art. 32 ust. 2), inaczej potrzebna jest jednostka notyfikowana. Norma dla SIEM (EN 304 622) na 8.12.2026 nie miała odniesienia w Dzienniku Urzędowym UE.
- **Co robimy:** opis przeznaczenia w dokumentacji i na stronie ma być zgodny z tą oceną. Nie nazywamy Aftory SIEM ani platformą wykrywania zagrożeń. Ocenę powtarzamy przed 11.12.2027 i przy każdej funkcji, która przesuwa główne przeznaczenie.

## 3. Mapa wymagań

„Aftory daje” oznacza funkcję, która pomaga producentowi, nie spełnienie obowiązku za niego.

| Wymaganie | Podstawa | Co Aftory daje dziś | Luka | Kto odpowiada |
|---|---|---|---|---|
| Ocena ryzyka produktu, aktualizowana w okresie wsparcia | art. 13 ust. 2–4 | Miejsce na dokument i jego wersje przy produkcie lub wydaniu ([docs/83](83_TECHNICAL_FILE.md), PSCP-102) | Samą ocenę pisze producent | Producent |
| SBOM w powszechnym formacie | zał. I cz. II pkt 1 | Import CycloneDX i SPDX per wydanie, rewizje, oryginał ([docs/59](59_SBOM_FORMATS.md)) | Brak: SBOM tworzy build producenta | Producent, dane w Aftory |
| Bez znanych możliwych do wykorzystania podatności przy wprowadzeniu | zał. I cz. I pkt 2 lit. a | Ustalenia, oceny i VEX per wydanie, monitoring OSV, NVD, MSRC, KEV; lista gotowości wydania ([docs/83](83_TECHNICAL_FILE.md), PSCP-102) | Decyzja o wydaniu zostaje przy osobie | Producent |
| Obsługa podatności bez zwłoki i ślad działań | zał. I cz. II pkt 2 | Kampanie, planer, dowód z działającego systemu, kryteria zamknięcia | Brak | Producent |
| Publiczne ujawnienie informacji o naprawionych podatnościach | zał. I cz. II pkt 4 | Zatwierdzany komunikat do klientów ([docs/70](70_CUSTOMER_NOTICES.md)), a z niego podpisany komunikat publiczny w CSAF 2.0 i HTML ([docs/82](82_PUBLIC_ADVISORIES.md), PSCP-100) | Umieszczenie plików na stronie producenta. Komunikat publiczny wymaga komunikatu do klientów z co najmniej jednym kontaktem. CRA nie narzuca formatu; CSAF to nasz wybór | Producent |
| Polityka skoordynowanego ujawniania i punkt kontaktowy | art. 13 ust. 8 i 17, zał. I cz. II pkt 5–6 | Skrzynka zgłoszeń z terminami, tekst `security.txt`, wzór polityki, opcjonalny formularz ([docs/81](81_VULNERABILITY_REPORTS.md)) | Publikacja polityki i kontaktu oraz odpowiedzi zostają przy osobie | Producent |
| Bezpieczna dystrybucja aktualizacji | zał. I cz. II pkt 7 | Nic; Aftory celowo nie dystrybuuje oprogramowania (ADR-002) | Poza zakresem | Producent |
| Poprawki bezpieczeństwa bez zwłoki, bezpłatnie, z informacją dla użytkownika | zał. I cz. II pkt 8 | Komunikaty, kampania, dowód wdrożenia | Brak | Producent |
| Okres wsparcia, co do zasady co najmniej 5 lat, z datą końca podaną przy zakupie | art. 13 ust. 8 i 19 | Koniec wsparcia per wydanie i kanał, wykrywanie EOL u klientów ([docs/42](42_RELEASE_LIFECYCLE.md)) | Data jest też w widoku klienta ([docs/84](84_CUSTOMER_VIEW.md), PSCP-103); podanie jej przy zakupie zostaje poza Aftory | Producent |
| Zgłoszenie aktywnie wykorzystywanej podatności: 24 h, 72 h, raport do 14 dni od środka naprawczego | art. 14 ust. 1–2 | Zegar, ślad i materiał do zgłoszenia ([docs/54](54_CRA_REPORTING_CLOCK.md), [docs/76](76_AI_REPORTING.md)) | Samo złożenie w SRP zostaje przy osobie, bo SRP nie ma API | Producent |
| Zgłoszenie poważnego incydentu: 24 h, 72 h, raport do miesiąca od zgłoszenia | art. 14 ust. 3–5 | Zegar, ślad i materiał do zgłoszenia ([docs/54](54_CRA_REPORTING_CLOCK.md) §1a) | Jak wyżej: składa osoba | Producent |
| Poinformowanie użytkowników | art. 14 ust. 8 | Lista dotkniętych klientów z dowodem, zatwierdzany komunikat | Brak | Producent |
| Dokumentacja techniczna, deklaracja UE, znak CE | art. 13, 28–32, zał. VII | Dokumenty z wersjami, lista braków i paczka ZIP z manifestem ([docs/83](83_TECHNICAL_FILE.md), PSCP-102) | Treść dokumentów i ocena zgodności. Deklaracji Aftory nie wystawia | Producent |

## 4. Aftory jako produkt: czego brakuje

| Obszar | Stan | Do zrobienia przed pierwszym wydaniem |
|---|---|---|
| SBOM | Powstaje w bramce i trafia do paczki | Nic |
| Skan podatności, testy bezpieczeństwa, threat model | W bramce i docs/47; obrazy z paczki skanuje `scripts/image-scan.sh` od PSCP-104 | Nic |
| Kontakt do zgłoszeń i polityka ujawniania | [SECURITY.md](../SECURITY.md) | Akceptacja właściciela |
| Ocena ryzyka w rozumieniu art. 13 | [docs/92](92_RISK_ASSESSMENT.md), pięć ryzyk do prowadzenia | Decyzje właściciela z §5 tego dokumentu |
| Okres wsparcia | Rok od pierwszego wydania (właściciel, 2026-12-24) | Miesiąc i rok w dniu wydania; bez nich `scripts/release.sh` nie zbuduje wersji końcowej. Art. 13 stosuje się od 11.12.2027 i co do zasady wymaga co najmniej 5 lat, więc przed tą datą trzeba okres wydłużyć albo uzasadnić krótszy. Poprawki bezpieczeństwa są bezpłatne także dla Community |
| Procedura na 24 h i konto do zgłoszeń | [docs/93](93_REPORTING_PROCEDURE.md) | Konto EU Login z MFA zakłada właściciel. Producenta w SRP rejestruje się dopiero przy pierwszym zgłoszeniu, tak zaleca ENISA |
| Instrukcja dla użytkownika (zał. II) | [docs/94](94_SECURITY_INFORMATION.md), po polsku i angielsku, w paczce | Adres pocztowy i strona producenta. Instrukcje instalacji i prowadzenia są w paczce po polsku i angielsku od PSCP-115 |
| Ocena zgodności, deklaracja UE, znak CE | Nie dotyczy przed 11.12.2027 | Q3–Q4 2027 |

Za naruszenie obowiązków z załącznika I, art. 13 i 14 grozi do 15 mln euro lub 2,5% światowego obrotu. Mikro- i małe przedsiębiorstwa nie są karane za samo niedotrzymanie terminu 24 h (art. 64 ust. 10).

## 5. Plan do 11.12.2027

Terminy orientacyjne, bez zobowiązania. Zadania z tej listy (PSCP-078) są scalone; w PSCP-104 zostały kroki właściciela.

| Kiedy | Co |
|---|---|
| Przed pierwszym wydaniem | PSCP-104: `SECURITY.md`, ocena ryzyka, procedura zgłoszeń i informacje dla użytkownika (przygotowane 2026-12-24); okres wsparcia: rok; adres, strona i konto EU Login czekają na właściciela |
| Q1 2027 | PSCP-101 poważne incydenty (zrobione 2026-12-23), PSCP-099 przyjmowanie zgłoszeń (zrobione 2026-12-23) |
| Q2 2027 | PSCP-100 publiczne advisory w CSAF (zrobione 2026-12-23), PSCP-102 dokumentacja wydania (zrobione 2026-12-23) |
| Q3 2027 | PSCP-103 widok dla klienta (zrobione 2026-12-23); ponowna ocena kategorii Aftory i stanu norm |
| Q4 2027 | Dokumentacja techniczna Aftory, ocena zgodności, decyzja o deklaracji przed 11.12.2027 |

## 6. Czego nie wolno pisać

- „Aftory zapewnia zgodność z CRA”, „certyfikowane” ani odpowiedników w UI, na stronie i w ofercie.
- Że używanie Aftory jest wymagane przez CRA. Nie jest.
- Że brak wpisu w Aftory oznacza brak obowiązku zgłoszenia.

## 7. Źródła (sprawdzone 2026-12-23)

- Rozporządzenie (UE) 2024/2847: [tekst urzędowy](https://eur-lex.europa.eu/eli/reg/2024/2847/oj). EUR-Lex nie odpowiadał narzędziu, więc artykuły czytano w serwisach powielających tekst: [Springlex](https://www.springlex.eu/en/packages/cra/cra-regulation/) (art. 2, 3, 13, 14, 32, 64, 69, 71) i [LawPlayer](https://lawplayer.com/eu/act/32024R2847) (załącznik I).
- Rozporządzenie wykonawcze (UE) 2025/2392, opisy kategorii: [tekst urzędowy](https://eur-lex.europa.eu/eli/reg_impl/2025/2392/oj/eng), czytane w [LawPlayer](https://lawplayer.com/eu/act/32025R2392).
- Wytyczne Komisji C(2026) 5252, [C/2026/6013](http://data.europa.eu/eli/C/2026/6013/oj). Przeczytano pełny **projekt** wytycznych i [omówienie wersji końcowej](https://cvdportal.com/cra-guidance/c-2026-5252); pełnego tekstu końcowego nie udało się pobrać. Wnioski z §2.2 i §2.3 trzeba z nim porównać.
- Zgłoszenia: [Ministerstwo Cyfryzacji](https://www.gov.pl/web/cyfryzacja/europejska-platforma-zglaszania-podatnosci-i-incydentow-w-ramach-aktu-o-cyberodpornosci), [FAQ SRP ENISA](https://www.enisa.europa.eu/topics/product-security/vulnerability-services/eu-incident-response-and-cyber-crisis-management/single-reporting-platform-srp/frequently-asked-questions).
- Stan norm: [CRA Decoded](https://cra-decoded.com/blog/posts/cra-harmonised-standards-tracker-class-i-self-assessment/) (źródło wtórne, 8.12.2026).
