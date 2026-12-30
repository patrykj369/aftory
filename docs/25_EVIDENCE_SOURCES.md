# 25. Źródła dowodów, tożsamość węzłów i polityka dowodów (PSCP-020)

[← Oceny wydań](24_ASSESSMENTS.md) · [Model domeny §4](05_DOMAIN_MODEL.md) · [Bezpieczeństwo](07_SECURITY_NFR.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-020 (PR #19). Spełnia FR-040 i T-SEC-02 (token spoza zakresu, cofnięty lub wygasły → odmowa i zapis audytowy). Przyjmowanie zdarzeń opisuje [docs/26](26_INGEST.md).

## Przepływ

1. Administrator rejestruje źródło (kolektor, pipeline, monitoring, inne). Źródło startuje jako **oczekujące**: bez zakresu i bez zaufania.
2. Administrator wybiera dozwolone rodzaje obserwacji (`runtime`, `offline-runtime`, `pipeline`, `download`, `manual`, `change`) i zakres: całe instalacje albo pojedyncze węzły. Rodzaj `installed-base` (PSCP-064) nie jest obserwacją: pozwala wysyłać pliki bazy instalacji z CRM/ITSM (docs/62); źródło z samym tym rodzajem nie potrzebuje zakresu.
3. Aktywacja wymaga co najmniej jednego rodzaju i, gdy jest wśród nich rodzaj obserwacji, zakresu (inaczej 409).
4. Administrator wydaje poświadczenie. Token `aft_src_…` jest pokazany raz; Aftory przechowuje tylko SHA-256 i 12-znakowy prefiks.
5. Integracja wysyła `Authorization: Bearer aft_src_…`. Może sprawdzić swoje uprawnienia przez `GET /api/v1/integration/source` i zobaczyć, co stało się z jej najnowszym zdarzeniem, przez `GET /api/v1/integration/observations/latest`.
6. Gdy źródło nazywa węzeł inaczej niż rejestr (np. identyfikatorem hosta), administrator mapuje tę nazwę na węzeł z zakresu.
7. Stronę „Integracje” widzi Administrator (zarządza) i Security Manager (odczyt).

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Domyślne zaufanie | Nowe źródło jest `pending`: uwierzytelnia się, ale nic nie jest przyjmowane. Bez zakresu nie mówi o żadnym węźle, nawet poprawnie go nazywając | FR-040: nowe źródło niezaufane domyślnie i nie może samo nadać sobie uprawnień |
| Stany | `pending → active ⇄ suspended`, `revoked` końcowy. Wstrzymane: poświadczenia działają (integracja widzi swój stan), obserwacje odrzucane. Odwołane: wszystkie poświadczenia odwołane naraz, ponowna aktywacja niemożliwa | Przejęte poświadczenie wymaga natychmiastowej i nieodwracalnej reakcji (R-06) |
| Uwierzytelnianie integracji | Filtr endpointu, nie schemat ASP.NET. Token źródła nigdy nie robi z żądania zalogowanego użytkownika, a sesja przeglądarki nie działa na endpointach integracji (oba kierunki → 401) | docs/06 §1: ingest używa tożsamości integracji, nie sesji |
| Tenant | Wynika z poświadczenia. Nagłówek `X-Aftory-Tenant` i pola payloadu nie mają znaczenia | docs/06 §4: pole payloadu nie nadaje zaufania |
| Tokeny | 256 losowych bitów, base64url, prefiks `aft_src_` (łatwy do wykrycia przez skanery sekretów). W bazie tylko SHA-256, unikalny w całej platformie, bo wyszukiwany przed ustaleniem tenanta | Wyciek bazy nie ujawnia działających tokenów |
| Rotacja | Najwyżej dwa ważne poświadczenia naraz: wydaj nowe, przełącz integrację, odwołaj stare. Opcjonalna ważność 1–730 dni | Rotacja bez przestoju i bez mnożenia sekretów |
| Odmowy | `integration.denied` w audycie z powodem (`malformed`, `unknown`, `credential_revoked`, `credential_expired`, `source_revoked`) i prefiksem, nigdy z tokenem. Nieznany token zapisuje się bez tenanta. Pierwsze 10 odmów jednego rodzaju (powód i token) w 10 minut to osobne wpisy, dalsze są liczone i trafiają do jednego wpisu z `more` i `since` (PSCP-171) | T-SEC-02 |
| Ostatnie użycie | `last_used_at` i `last_seen_at` zapisywane najwyżej raz na minutę | Kolektor z heartbeatem nie pisze do bazy przy każdym żądaniu |
| Rozpoznanie węzła | Najpierw mapowanie źródła (jego nazwa węzła), potem identyfikatory rejestru (`installationExternalId` + `nodeExternalId`). Wynik: `resolved`, `unmapped`, `mismatch` (mapowanie wskazuje węzeł innej instalacji niż deklarowana) albo `out_of_scope`. Nic nie tworzy mapowań automatycznie | FR-042: nierozpoznany węzeł nie daje potwierdzenia; PSCP-021 kieruje takie zdarzenia do kwarantanny |
| Mapowania | Tylko na węzeł w zakresie źródła; jedna aktywna nazwa na źródło. Usunięcie zostawia wiersz (`removed_at`) | Ślad, kto i kiedy powiązał nazwę z węzłem |
| Wielkość zakresu | Najwyżej 1000 wpisów na źródło, instalacji i pojedynczych serwerów razem (`SourceRegistry.MaxScopeEntries`). Ekran liczy wybrane i nie zapisuje ponad limit. Dla pozostałych instalacji dodaje się kolejne źródło | Jedno przejęte poświadczenie nie obejmuje dowolnie wielu instalacji, a zakres da się przejrzeć |
| Rewizja zaufania | Każda zmiana zakresu, rodzajów, mapowań lub stanu podnosi `trustRevision` i wysyła outbox `source.trust_changed` | T-EV-09: utrata zaufania do źródła wymaga ponownej oceny zależnych wyników (PSCP-023+) |
| Polityka dowodów | Jedna na tenanta, rewizje tylko dopisywane (trigger). Do pierwszego zapisu obowiązuje rewizja 0 z wartościami domyślnymi: ważność runtime 24 h, tolerancja przyszłego czasu 300 s, okno konfliktu 60 min (parametr roboczy z PoC), metody `application-runtime-manifest-v1` i `operator-process-memory-v1` (pomiar operatora, PSCP-042, [docs/39](39_OPERATOR_MEASUREMENT.md)) i `collector-sdk-in-process-v1` (Collector SDK, PSCP-045, [docs/41](41_COLLECTOR_SDK.md)). Zmiana z `If-Match` (428/412) i outbox `policy.changed` | FR-046; progi zaakceptowane przez właściciela 2026-12-02 (docs/16) |
| Niezmienność | Triggery: źródła, poświadczenia i mapowania bez DELETE/TRUNCATE; kolumny tożsamości (hash tokenu, prefiks, źródło, nazwa i węzeł mapowania) bez zmian; polityka bez UPDATE/DELETE | ADR-005 |
| Uprawnienia | Zarządzanie: Administrator. Odczyt: Administrator i Security Manager. Operator i Viewer: brak dostępu | docs/07 §1 |

## Poza zakresem (kolejne zadania)

- Przyjmowanie zdarzeń, kwarantanna, idempotencja `(tenant, source, eventId)`: zrobione w PSCP-021, [docs/26](26_INGEST.md).
- Weryfikacja manifestu runtime i jakości dowodu z użyciem polityki: PSCP-022/023.
- Ustawianie zakresu pojedynczych węzłów jest w API; ekran ustawia całe instalacje i pokazuje pojedyncze węzły.
- Stan źródła (ostatni kontakt, ostatnie przyjęte zdarzenie, ostatnia kwarantanna i odmowa, kroki wdrożenia): zrobione w PSCP-043, [docs/40](40_INTEGRATION_STATUS.md).
- Ograniczanie liczby prób z nieznanym tokenem (rate limiting): przed pierwszym wydaniem, razem z limitami ingestu.

## Testy

- `tests/IntegrationTests/SourceTests.cs`: nowe źródło bez zaufania i aktywacja po zakresie; zakres pojedynczego węzła; tokeny pokazane raz, odwołane i wygasłe → 401 z audytem; token źródła nie działa na endpointach UI i odwrotnie; wstrzymanie i odwołanie; mapowania (spoza zakresu 400, duplikat 409, `mismatch`, zawężenie zakresu, usunięcie); RBAC i izolacja tenantów; walidacja i unikalne nazwy; rewizje polityki (428/412/400, outbox, trigger); triggery przeciw usunięciu i podmianie hasha tokenu.
- `tests/UnitTests/SourceRulesTests.cs`: format i hash tokenu, odrzucanie zniekształconych tokenów, dozwolone rodzaje tylko dla aktywnego źródła, ważność poświadczenia.
- `src/Web/src/pages/Sources.test.tsx`: lista i polityka tylko do odczytu dla Security Managera, nowa rewizja polityki z obsługą 412, odmowa aktywacji bez zakresu, zapis zakresu, token pokazany raz, odwołanie z powodem, widok tylko do odczytu.
