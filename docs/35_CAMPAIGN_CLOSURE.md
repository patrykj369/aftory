# 35. Komunikacja, wyjątki, zamknięcie i ponowne otwarcie kampanii (PSCP-034)

[← Ekran planu](34_PLAN_APPROVAL.md) · [Kampanie](31_CAMPAIGNS.md) · [Model domeny §4](05_DOMAIN_MODEL.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-034, do akceptacji w PR. Spełnia:

- **FR-062:** rejestr komunikacji bez wysyłki; wpis nie potwierdza aktualizacji.
- **FR-063:** rozróżnienie zamknięcia zweryfikowanego, zamknięcia z wyjątkami i kampanii otwartej. Wyjątek wymaga uprawnienia, powodu i terminu.
- **FR-064:** automatyczne ponowne otwarcie po zmianie stanu, wygaśnięciu dowodu albo wyjątku lub zmianie zakresu.

Testy: T-CAM-01, oraz T-EV-08 i T-EV-09 w części kampanii.

## Komunikacja

`POST /api/v1/campaigns/{id}/communications` zapisuje, że z klientem rozmawiano o instalacji z zakresu kampanii. Wpis zawiera:

- kanał: e-mail, telefon, zgłoszenie, spotkanie albo inny,
- referencję odbiorcy (rolę albo identyfikator z CRM, bez danych osobowych),
- czas, który nie może być w przyszłości,
- ustalenia.

Wpisy są tylko do dopisywania, co wymuszają wyzwalacze bazy. Aftory niczego nie wysyła. Wpis „klient zaktualizuje w piątek” nie zmienia stanu instalacji; zmienia go dopiero dowód.

## Wyjątki

Wyjątek to zaakceptowane ryzyko dla jednej instalacji w kampanii. Jest decyzją administracyjną, nie oceną techniczną:

- Przyznaje go Security Manager albo administrator, z powodem (co najmniej 10 znaków) i terminem końca (najwyżej 365 dni naprzód). Operator nie może go przyznać.
- Dla instalacji obowiązuje najwyżej jeden wyjątek. Drugi daje 409. Wyjątek wygasły zostaje zastąpiony nowym i pozostaje w historii jako cofnięty z adnotacją.
- Cofnięcie wymaga powodu. Cofnięty wyjątek zostaje na liście.
- Wyjątek nigdy nie zmienia stanu instalacji. Instalacja objęta wyjątkiem dalej jest np. `partial` i tak jest raportowana, osobno od zamknięcia zweryfikowanego.

## Zamknięcie

Szczegóły kampanii zawierają `closure`: z jakim wynikiem można by ją zamknąć teraz, ile instalacji jest zweryfikowanych, ile objętych wyjątkiem, które blokują i czy na decyzję o zakresie czekają nowe instalacje. Sprawdzenie działa na wyniku liczonym przy odczycie (docs/29). Wygasły dowód blokuje więc od razu, nawet zanim worker cokolwiek przeliczy.

Każda instalacja w zakresie dostaje jeden z werdyktów:

- **zweryfikowana:** `fixed` albo `not_affected` z ważnym wynikiem,
- **wyjątek:** nierozstrzygnięta, ale objęta wyjątkiem, który obowiązuje,
- **blokująca:** każda inna.

`POST /api/v1/campaigns/{id}/close` z powodem (Security Manager albo administrator) blokuje kampanię i sprawdza warunki jeszcze raz:

- `verified_closed`, gdy wszystkie instalacje są zweryfikowane i żadna nowa instalacja nie czeka;
- `closed_with_exceptions`, gdy reszta jest objęta wyjątkami;
- `closed_without_scope`, gdy w zakresie nie ma żadnej instalacji, na przykład wszystkie wyłączono. Nic nie zostało zweryfikowane i status to mówi. Pojawienie się instalacji w zakresie otwiera kampanię ponownie, jak przy innych zamknięciach;
- w przeciwnym razie 422 z listą blokujących instalacji i nowych instalacji (T-CAM-01). Częściowa topologia albo `unknown` nigdy nie przechodzi.

Instalacje wyłączone z zakresu z powodem (docs/31) nie blokują. To „zweryfikowane wyłączenie z zakresu” z docs/05 §7.

Każde zamknięcie i ponowne otwarcie dopisuje wpis do `campaign_status_events` (tylko do dopisywania). Wpis zawiera status przed i po, powód, przyczyny, autora (pusty, gdy działa system), rewizję zakresu i polityki oraz migawkę każdej instalacji: stan, przyczynę, ważność, werdykt, wyjątek i obserwacje wejściowe. Migawka mówi, co było wiadomo w tamtej chwili. Nie jest stanem bieżącym.

## Ponowne otwarcie

- **Ręcznie:** `POST /api/v1/campaigns/{id}/reopen` z powodem (operator, Security Manager, administrator). Działa tylko dla zamkniętej kampanii. 409, gdy dla tego produktu i podatności trwa już inna kampania.
- **Automatycznie (FR-064):** zamknięta kampania jest sprawdzana ponownie po zdarzeniach `node.evaluated`, `assessment.approved`, `assessment.review_required`, `installation.scope_changed`, `policy.changed`, `source.trust_changed`, `vulnerability.identity_changed` i `campaign.exception_revoked`, ograniczonych do produktu, gdy zdarzenie go wskazuje. Dodatkowo worker co 5 minut (`Worker:CampaignReviewMinutes`) przegląda zamknięte kampanie wszystkich organizacji. Wyłapuje to wygaśnięcia, których nie ogłasza żadne zdarzenie: ważność dowodu i termin wyjątku.

Kampania wraca do stanu `reopened`, gdy:

- zamknięcie przestało obowiązywać,
- albo kampania była `verified_closed`, a teraz dałoby się ją zamknąć tylko z wyjątkami.

Przyczyny to `installation_not_resolved`, `exception_lapsed` i `new_installation`. Zanim worker zdąży ją otworzyć, odczyt już pokazuje `closure.reviewRequired: true`, więc zamknięta kampania nie wygląda na potwierdzoną po wycofaniu wdrożenia.

Jeśli w międzyczasie powstała nowa kampania dla tego samego produktu i podatności, stara zostaje zamknięta. W audycie trafia wtedy wpis `campaign.review_skipped` z przyczynami, a praca toczy się w nowej kampanii.

## Uprawnienia

| Działanie | Kto |
|---|---|
| Odczyt, historia statusu, lista komunikacji | wszyscy członkowie |
| Wpis komunikacji, ręczne ponowne otwarcie | operator, Security Manager, administrator |
| Zamknięcie, przyznanie i cofnięcie wyjątku | Security Manager, administrator |

Zgodnie z decyzją z 2026-12-02 (docs/24) nie ma zasady czterech oczu: Security Manager może przyznać wyjątek i zamknąć kampanię sam. Każdy krok trafia do audytu.

## Ograniczenia

- Zapisane oceny po identyfikatorze (`GET /evaluations/{id}`) przyszły z raportami w PSCP-035 ([docs/36](36_CAMPAIGN_REPORTS.md)). Stan instalacji w chwili zamknięcia jest w historii statusu.
- Przegląd po zdarzeniu bez wskazanego produktu (polityka, zaufanie do źródła) sprawdza wszystkie zamknięte kampanie organizacji. Przy dużej liczbie kampanii może to wymagać kolejki.
- Ekran nie pozwala zmienić terminu wyjątku. Zmiana to cofnięcie i nowy wyjątek.
