<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 70. Komunikaty bezpieczeństwa do klientów: propozycja, kontakty, akceptacja i wysyłka (PSCP-092)

[← Alerty bezpieczeństwa](69_SECURITY_ALERTS.md) · [Specyfikacja docs/64 §4](64_CONTINUOUS_VULNERABILITY_RESPONSE.md) · [Kampanie](31_CAMPAIGNS.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Threat model](47_THREAT_MODEL.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-092, do akceptacji w PR. Realizuje docs/64 §4 (FR-085–087) i kryteria T-VI-05–07.

Gdy monitoring (docs/68) podniesie alert (docs/69), Aftory może przygotować szkic komunikatu do klientów, którzy używają produktu. Szkic to propozycja: ma treść z deterministycznego szablonu, listę klientów z przyczyną włączenia i brakami kontaktów. Do klienta nie trafia nic, dopóki osoba nie zaakceptuje jednej konkretnej wersji, a osoba z listy nadawców osobno nie zleci wysyłki. LLM nie bierze w tym udziału: nie dobiera odbiorców, nie pisze treści i nie wysyła.

Komunikat może też dotyczyć znanego problemu produktu ([docs/114](114_KNOWN_ISSUES.md) §8, PSCP-180). Zaczyna go tylko osoba, ma własny szablon z objawami i obejściem, idzie do kontaktów technicznych i nie ma szkicu AI ani wersji publicznej. Wersje, akceptacja i osobne zlecenie wysyłki są te same.

## 1. Komunikat i jego wersje

Jeden komunikat na parę (produkt, podatność) w organizacji. Każda zmiana treści, decyzji o klientach albo odbiorców to nowa wersja (append-only `communication_revisions`) z hashem SHA-256 treści, decyzji i listy odbiorców. Akceptacja wskazuje numer i hash wersji.

Stany: `draft` → `in_review` → `approved` → `queued` → `sending` → `sent` / `partial_failed` / `failed`. Poza wysyłką: `rejected` (zwrócony z uwagą), `cancelled` (odłożony), `stale` (akceptacja przestała obowiązywać, bo zmienili się odbiorcy).

Monitoring odświeża komunikat przy kolejnym alercie: szkic dostaje nową wersję systemową, zaakceptowany przechodzi w `stale` (`approval_invalidated`), wysyłany nie jest ruszany, a po wysyłce powstaje uzupełnienie (`follow_up`) tylko wtedy, gdy zakres się poszerzył. Ponowna korelacja bez zmian nie tworzy niczego nowego.

## 2. Kontakty bezpieczeństwa klientów

Minimalna ewidencja przy kliencie (klient nie jest tenantem): nazwa, adres, rola (`security`, `technical`, `management`, `other`), język (`en`, `pl`), opcjonalny identyfikator z CRM, stan i potwierdzenie.

- Adres jest szyfrowany (Data Protection, cel `Aftory.Communications.Contact.v1`); w bazie jest też hash do unikalności w obrębie klienta. Pełny adres widzą Administrator, Security Manager i Operator; Viewer widzi podpowiedź `s…@domena`.
- Potwierdzenie robi osoba, z notatką (np. „telefon do klienta”). Zmiana adresu kasuje potwierdzenie. Potwierdzenie jest aktualne przez `Communications:ContactValidityDays` (365 dni).
- `do_not_contact` zapisuje życzenie klienta z notatką; taki kontakt nigdy nie jest odbiorcą. Usunięcie jest miękkie: wcześniejsze dostawy zostają w historii.
- CRM zapisuje kontakty przez to samo API: ten sam `externalId` u klienta aktualizuje kontakt zamiast dodawać drugi.
- Komunikat idzie tylko do kontaktów aktywnych i potwierdzonych w okresie ważności. Brak lub nieaktualny kontakt jest pokazany przy kliencie (`no_contact`, `unverified`, `stale`, `do_not_contact`). Adresu się nie zgaduje i nie wysyła „do wszystkich”.

## 3. Odbiorcy i przyczyny

Lista powstaje z silnika dowodów (Exposure, docs/29) dla każdej nieuruchomionej z eksploatacji instalacji produktu (do 2000; powyżej komunikatu nie da się zaakceptować, nikt nie jest pomijany po cichu).

| Instalacja | Klient |
|---|---|
| `affected` | włączony: `affected` |
| wydanie dopasowane przez monitoring, bez dowodu runtime | włączony: `potentially_affected` |
| brak danych | włączony: `to_verify` (brak danych to nie brak wpływu) |
| `evidence_fixed`, `evidence_not_affected`, `out_of_scope` | wyłączony tylko, gdy żadna jego instalacja nie wymaga działania: `resolved_by_evidence` |

Osoba może pominąć klienta (`excluded_by_person`) albo dodać wyłączonego (`added_by_person`), zawsze z powodem; to nowa wersja. Klienci zarchiwizowani są pomijani.

Gdy od bieżącej wersji zmienią się klienci, instalacje albo kontakty, szczegół pokazuje `scopeChanged` i przycisk „Odśwież odbiorców”; akceptacja i wysyłka są wtedy odrzucane (409).

## 4. Treść

Szablon EN/PL w `Notices` (Domain) wypełniany tylko zweryfikowanymi polami: identyfikator i źródło advisory, ważność i CVSS, KEV, opis, wersje, których dotyczy, wersja z poprawką (z wydania docelowego kampanii albo zatwierdzonej oceny `fixed`), termin kampanii. Brak poprawki albo terminu jest napisany wprost; nic nie jest wymyślane. Treść to zwykły tekst (bez HTML; wpisany znacznik zostaje tekstem). Znaczniki `{{customer}}` i `{{installations}}` są wypełniane osobno dla każdego klienta: klient widzi wyłącznie własne instalacje, które wymagają działania. Walidacja: temat w jednej linii do 200 znaków, treść do 20 000, tylko znane znaczniki.

W polskiej wiadomości waga, środowisko i liczba wersji są po polsku („wysoka”, „produkcja”, „wersje 1.4.0, 1.4.1”), a nie jako kody z bazy (PSCP-123).

Komunikat rozpoczęty przez osobę (z alertu, podatności lub kampanii) bierze opis, wagę i źródło z biuletynu, który monitoring dopasował do wydań produktu pod tym numerem (PSCP-122). Wcześniej miał je tylko komunikat zaproponowany przez monitoring. „Wróć do szablonu” uzupełnia je także w starszym szkicu. Gdy ocena wydania istnieje pod innym numerem tej samej podatności, ekran to pokazuje (`linked`, docs/30), bo tekst „nie ma jeszcze zweryfikowanej poprawki” korzysta tylko z ocen pod numerem komunikatu.

Gdy dwa wydania produktu mają tę samą etykietę wersji (dwa buildy 1.4.1, T-REG-01), przy wersji stoi też identyfikator wydania: „1.4.1 (lab-app-b102)”. Bez tego jeden komunikat mówiłby, że wersja 1.4.1 jest podatna i że trzeba zaktualizować do 1.4.1 (znalezione przy przejściu demo, PSCP-117). Ta sama zasada (`ReleaseLabels`) obowiązuje w widoku klienta (docs/84) i w szkicu zgłoszenia CRA (docs/76). Wydanie z zatwierdzoną oceną `fixed` albo `not_affected` nie trafia na listę podatnych wersji, nawet gdy jego składnik pasuje do advisory. Podatność wpisana ręcznie, bez advisory, nie ma źródła, więc komunikat nic o źródle nie mówi.

Szkic z AI (PSCP-096, [docs/74](74_ADVISORY_ASSISTANT.md) §4): opcjonalny, z tych samych faktów co szablon, bez klientów i kontaktów. Osoba wstawia go do edytora i zapisuje jak każdą zmianę; `PUT /customer-notices/{id}` z `aiTaskId` dopisuje do historii zdarzenie `ai_draft_used` i audyt `customer_notice.ai_draft_used`. Rewizja przechodzi zwykłą akceptację i wysyłkę.

## 5. Akceptacja i wysyłka

- **Zgłoszenie** (`submit`) przez Administratora, Security Managera albo Operatora.
- **Akceptacja** (`approve`) przez Administratora albo Security Managera: numer i hash wersji muszą być bieżące, odbiorcy obliczeni teraz muszą się zgadzać z wersją, musi być przynajmniej jeden kontakt do wysłania (gdy go nie ma, strona komunikatu mówi, co zrobić). Opcja organizacji „druga osoba” (domyślnie wyłączona, zgodnie z decyzją z 2026-12-02 dla ocen) zabrania akceptacji autorowi i zgłaszającemu (403). Akceptacja niczego nie wysyła. Przy akceptacji komunikat łączy się z otwartą kampanią tego produktu i podatności albo tworzy kampanię z akceptującym jako właścicielem.
- **Wysyłka** (`send`) to osobne polecenie osoby z listy nadawców organizacji (Administrator albo Security Manager, lista ustawiana przez Administratora; pusta lista = nikt nie wysyła). Przed utworzeniem dostaw serwer sprawdza jeszcze raz stan, wersję, hash i odbiorców; przy różnicy komunikat przechodzi w `stale` i zwraca 409. Dwa równoczesne kliknięcia dają jedną wysyłkę (blokada wiersza i unikalna dostawa na wersję i kontakt).
- **Dostawa**: jedna wiadomość na kontakt, jeden adresat (bez wspólnego To/CC), w języku kontaktu, z `Message-ID` i opcjonalnym `Reply-To`. Worker przed każdą wiadomością sprawdza stan komunikatu, wersję, aktualność kontaktu i to, czy klient nie został zarchiwizowany. Błędy: chwilowe (4xx, brak połączenia) ponawiane do `Communications:MaxAttempts`, trwałe (5xx) kończą się `failed`, zerwane połączenie w trakcie transferu to `unknown` (nie wiadomo, czy wyszła).
- **Ponowienie** pojedynczej dostawy tylko przez nadawcę; dostawa `unknown` wymaga potwierdzenia „nie dotarła”.
- **Zatrzymanie** (`cancel`) przed wysłaniem odkłada komunikat; w trakcie wysyłki anuluje wiadomości czekające. Wiadomości, która wyszła, nie da się cofnąć.

`sent` oznacza przyjęcie przez serwer pocztowy, nie przeczytanie ani naprawę. Wynik każdej dostawy trafia do rejestru komunikacji kampanii (per instalacja, `RecipientRef` = `contact:{id}`), bez zmiany stanu dowodowego instalacji.

## 6. API i ekrany

| Trasa | Kto |
|---|---|
| `GET /customers/{id}/security-contacts` | każda rola (adres tylko dla Administratora, Security Managera i Operatora) |
| `POST /customers/{id}/security-contacts`, `PUT/DELETE /customer-contacts/{id}`, `POST …/verify`, `POST …/status` | Administrator, Security Manager, Operator |
| `GET /customer-notices`, `GET /customer-notices/{id}`, `GET …/preview?customerId&language` | każda rola |
| `POST /customer-notices`, `PUT /customer-notices/{id}`, `POST …/submit` | Administrator, Security Manager, Operator |
| `POST …/approve`, `…/reject`, `…/send` (202), `…/cancel`, `…/deliveries/{id}/retry` (202) | Administrator, Security Manager (wysyłka i ponowienie: tylko z listy nadawców) |
| `GET /customer-notice-settings` | Administrator, Security Manager, Operator |
| `PUT /customer-notice-settings` (z `revision`) | Administrator |

Kontrakt: `contracts/openapi/aftory-api.v1.yaml` (draft.45). Macierz ról i wyzwalaczy: docs/47 §7.

Ekrany (EN/PL): **Komunikaty do klientów** w grupie Bezpieczeństwo (liczby, lista otwartych i zakończonych, rozpoczęcie szkicu, zasady wysyłki dla Administratora), szczegół (podsumowanie, akceptacja i wysyłka z osobnym potwierdzeniem, zasięg, odbiorcy z przyczynami i decyzjami, podgląd per klient i język, edycja treści, wiadomości, wersje, historia), panel **Kontakty bezpieczeństwa** w szczególe klienta i odnośnik „Przygotuj komunikat” w szczególe alertu i kampanii.

Historia jest append-only: `communication_revisions` i `communication_events` odrzucają UPDATE, DELETE i TRUNCATE; `customer_communications`, `communication_deliveries` i `customer_security_contacts` odrzucają DELETE i TRUNCATE. Wszystkie tabele mają RLS. Audyt: `customer_contact.*`, `customer_notice.*` (bez adresów).

## 7. Konfiguracja (Compose)

Komunikaty idą ze skrzynki organizacji, a bez niej przez serwer pocztowy instalacji (`AFTORY_ALERT_SMTP_*`, [docs/106](106_MAIL.md)). Zmienne poniżej dotyczą tylko serwera instalacji. Bez poczty można przygotować i zaakceptować komunikat, ale nie wysłać.

| Zmienna | Znaczenie |
|---|---|
| `AFTORY_COMMS_FROM` | Nadawca komunikatów; pusty = `AFTORY_ALERT_SMTP_FROM`. |
| `AFTORY_COMMS_REPLY_TO` | Adres odpowiedzi klientów (`Reply-To` i linia „Pytania” w szablonie). Opcjonalny. |
| `AFTORY_COMMS_CONTACT_VALIDITY_DAYS` | Ile dni potwierdzenie kontaktu jest aktualne (365). |

Ustawienia organizacji (nadawcy, druga osoba, propozycje z monitoringu i od jakiego priorytetu) są na ekranie, nie w zmiennych.

## 8. Testy

- `NoticeTests` (integracyjne, Testcontainers PostgreSQL, rekord OSV z lokalnej kopii, korelacja, alerty i zadania jak w workerze, nagrywający serwer SMTP):
  - **T-VI-05:** krytyczne dopasowanie tworzy jeden szkic z monitoringu; obie instalacje bez danych runtime są `to_verify`, nie pominięte; brak kontaktu jest pokazany. Pełna ponowna korelacja i alerty nie tworzą drugiego komunikatu ani wersji. Szkicu nie da się wysłać przez API, przez akceptację ani po restarcie workera: serwer SMTP nie dostaje nic.
  - **T-VI-06, wysyłka:** czterech klientów (podatny build, naprawiony build z potwierdzonym zakresem, brak danych, „nie kontaktować”). Upsert z CRM po `externalId`, Viewer widzi podpowiedzi, druga organizacja z tymi samymi danymi. Potwierdzenie kontaktu zmienia odbiorców (`scopeChanged`), decyzja osoby z powodem. Edycja po akceptacji ją cofa; zmiana języka kontaktu po akceptacji daje 409 i `stale`. Osoba spoza listy nadawców dostaje 403. Dwa równoczesne polecenia dają jedną wysyłkę. Każdy kontakt dostaje jedną wiadomość do jednego adresu, tylko z instalacjami swojego klienta, w swoim języku, z tekstem bez interpretacji HTML. Odmowa serwera dla jednego adresu daje `partial_failed`; ponowienie przez nadawcę dochodzi, nic innego nie jest powtarzane. Rejestr kampanii ma wpis per instalacja, stan dowodowy instalacji bez zmian.
  - **T-VI-07:** zdarzenia od propozycji do wysyłki, wpisy audytu, 404 dla drugiej organizacji na odczyt i każdą akcję, adresy zaszyfrowane w bazie i nieobecne w logach, SQL nie zmienia historii ani nie usuwa komunikatów i dostaw.
  - **T-VI-06, zatrzymanie:** reguła drugiej osoby (autor nie akceptuje), szablon ponownie bez nowej wersji, kontakt wycofany przed wysłaniem kończy dostawę jako anulowaną, edycja w trakcie wysyłki to 409, zatrzymanie anuluje czekające wiadomości.
- `NoticeTemplateTests` (jednostkowe, 24 przypadki): szablon EN/PL tylko z faktów, brak poprawki i terminu napisany wprost, personalizacja per klient, walidacja treści, przyczyny włączenia, decyzje osoby i odcisk odbiorców, normalizacja i podpowiedź adresu.
- Przeglądy: `RouteSecurityTests` (nowe trasy w macierzy docs/47), `CrossTenantSweepTests` (kontakt i komunikat drugiej organizacji), `AppendOnlyInventoryTests`.
- Web: `CustomerNotices.test.tsx`, `SecurityContactsPanel.test.tsx` (z odnośnikiem z alertu i kampanii), nawigacja w `AppShell.test.tsx`.

## 9. Ograniczenia i to, co zostaje

- Prawdziwy serwer SMTP nie był użyty; testy idą przez nagrywający serwer. To implementacja kanału, a nie zwalidowane wsparcie konkretnego dostawcy poczty. Potwierdzić na środowisku organizacji: „Wyślij test” w Moich kanałach alertów (ten sam serwer), potem komunikat do kontaktu wewnętrznego.
- Kontakty dodaje się pojedynczo (ekran albo API z CRM); nie ma importu CSV.
- Potwierdzenie kontaktu jest ręczne (notatka osoby); Aftory nie wysyła klientowi wiadomości weryfikacyjnej.
- Jeden komunikat obejmuje do 2000 instalacji produktu. Większy zakres trzeba podzielić (np. osobne produkty).
- Z zatwierdzonego komunikatu można przygotować komunikat publiczny: [docs/82](82_PUBLIC_ADVISORIES.md).
- Jedynym kanałem do klientów jest e-mail; SMS i webhooki służą tylko alertom wewnętrznym (docs/64 §4).
