<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 113. Stan znanych podatności u klientów (PSCP-172)

[← Odpowiedź na skan klienta](112_CUSTOMER_SCANS.md) · [Lista instalacji](44_FLEET_DASHBOARD.md) · [Alerty](69_SECURITY_ALERTS.md) · [Stan instalacji](29_INSTALLATION_EXPOSURE.md) · [Zasady ekranów](63_DESIGN_SYSTEM_UI.md)

Audyt wizualny i UX z 2026-12-30 pokazał, że lista instalacji mówi o aktualizacjach i dowodach, ale nie o tym, czy ktoś jest podatny, a alert o podatności, która nikogo nie dotyczy, stoi na samej górze. Polecenie właściciela z tego samego dnia: „popraw wszystkie wykryte problemy”.

## 1. Stan instalacji

| Kod | Na ekranie | Kiedy |
|---|---|---|
| `affected` | Podatna | Co najmniej jedna podatność ma dla tej instalacji stan „podatna” |
| `undecided` | Do sprawdzenia | Żadna jej nie dotyczy na pewno, ale dla co najmniej jednej brakuje danych, są nieaktualne albo sprzeczne |
| `to_assess` | Do oceny | Wszystko, co ktoś ocenił, jest rozstrzygnięte, ale dla działającej wersji zgłoszono podatność bez oceny |
| `none` | Brak znanych | Wszystko, co zgłoszono albo oceniono dla działających wersji, jest rozstrzygnięte i nic jej nie dotyczy |

Kolejność jest od najgorszego. Klient ma stan swojej najgorszej instalacji, więc jest policzony raz.

- **Nie ma nowej reguły.** Stan każdej podatności liczy ten sam silnik co widok wpływu ([docs/29](29_INSTALLATION_EXPOSURE.md)). `VulnerabilityStandings` tylko zbiera jego wyniki przy odczycie i niczego nie zapisuje.
- **Które podatności.** Te, które osoba oceniła jako podatne w co najmniej jednym wydaniu produktu (także gdy ocena czeka na ponowny przegląd), i te, dla których trwa kampania. Podatności połączone przez osobę liczą się raz, pod głównym numerem.
- **„Brak znanych” nie znaczy „bezpieczna”.** Ekran mówi, ile podatności uwzględniono i że wynik nie dowodzi, że innych nie ma. Brak danych nigdy nie daje tego stanu.
- **Granica.** Najwyżej 200 podatności na produkt, od najnowszych numerów. Reszta jest policzona w `more` i pokazana na ekranie.
- **Takie same decyzje liczą się raz.** Wiele podatności ma te same oceny dla wydań, które działają w danej instalacji. `InstallationExposures.StatesAsync` liczy wtedy stan raz i przypisuje go im wszystkim. Test porównuje ten wynik z liczeniem każdej podatności osobno.

## 2. Gdzie to widać

| Miejsce | Co |
|---|---|
| Przegląd | „Klienci a podatności”: podatni, do sprawdzenia, z podatnością do oceny, bez znanych. Każda liczba prowadzi do listy |
| Instalacje | Grupa liczników „Podatności”, filtr z adresu `?vulnerability=` i kolumna z numerami |
| Klient, instalacja | Kolumna na liście instalacji klienta i panel „Znane podatności” na stronie instalacji |

## 3. Klienci w alertach

Alert ma pole `customers`: ilu klientów jest podatnych, ilu do sprawdzenia i ilu ma produkt. `null` znaczy, że nie policzono: alert na liście jest zamknięty albo produkt ma ponad 5000 instalacji. Wtedy ekran nie pokazuje liczby zamiast zera.

Kolejność `GET /security-alerts`:

1. otwarte przed zamkniętymi,
2. alerty, w których nikt nie jest podatny i nikt nie czeka na sprawdzenie, po pozostałych,
3. priorytet,
4. spóźnione, potem najbliższy termin, potem najnowsza zmiana.

Gdy nikt nie został, alert proponuje zamknięcie z gotowym uzasadnieniem. Zamyka go człowiek. Priorytet alertu się nie zmienia, bo mówi o podatności, a nie o klientach ([docs/69](69_SECURITY_ALERTS.md)).

## 4. API

`GET /api/v1/fleet?vulnerabilities=true` dodaje stan do wierszy i sumy `vulnerabilities` dla całego zakresu. `vulnerability=affected|undecided|to_assess|none` zawęża listę, nigdy sum. Bez pytania pola mają `null`, bo liczenie stanów kosztuje więcej niż reszta odpowiedzi. `GET /api/v1/installations/{id}/fleet` ma ten stan zawsze. Osoba ograniczona do produktów widzi tylko swoje ([docs/104](104_PRODUCT_PERMISSIONS.md)).

## 5. Testy

T-STAND-01 i T-STAND-02: `FleetTests`, `AlertTests`, `Installations.test.tsx`, `Overview.test.tsx`, `SecurityAlerts.test.tsx`.

Pomiar z 2026-12-30 na 2000 instalacji (4000 serwerów, 200 klientów), z jedną oceną i jednym alertem na podatność. Czas od wejścia na ekran do gotowej treści, w sekundach:

| Podatności | Przegląd przed | Przegląd po | Instalacje przed | Instalacje po | Alerty przed | Alerty po |
|---|---|---|---|---|---|---|
| 20 | 1,3 | 1,1 | 1,0 | 0,7 | 0,7 | 0,3 |
| 100 | 5,4 | 0,8 | 3,8 | 0,9 | 2,9 | 0,2 |
| 200 | 9,4 | 0,9 | 6,1 | 0,7 | 6,0 | 0,5 |

„Przed” to pierwsza wersja tego PR, liczona osobno dla każdej podatności. Pojedyncze przebiegi na jednym komputerze, więc liczby pokazują rząd wielkości. Gdy oceny podatności bardzo się różnią między wydaniami, zysk jest mniejszy. Tego przypadku nie mierzono.
