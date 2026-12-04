# 40. Status integracji, retry, kwarantanna, bezpieczny onboarding (PSCP-043)

[← Pomiar operatora](39_OPERATOR_MEASUREMENT.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md) · [Źródła dowodów](25_EVIDENCE_SOURCES.md) · [Ingest](26_INGEST.md) · [Dependency-Track](37_DEPENDENCY_TRACK.md)

Status: zaimplementowane w PSCP-043, do akceptacji w PR. Spełnia:

- **FR-074:** status każdego źródła i każdej synchronizacji Dependency-Track, automatyczne ponowienia, kwarantanna z diagnostyką i ręcznym ponownym sprawdzeniem. Operator widzi ostatni sukces i ostatni błąd.
- **Test awarii źródła:** padający serwer Dependency-Track jest ponawiany z rosnącą przerwą, a znaleziska z ostatniej udanej synchronizacji zostają. Źródło, które milknie albo wysyła tylko zdarzenia z kwarantanny, ma swój stan na ekranie i na przeglądzie. Awaria nigdy nie daje statusu „fixed”: dowody tylko się starzeją.
- **T-SEC-06:** ponowienia idą tym samym klientem co zwykła synchronizacja, z tą samą listą dozwolonych adresów i bez przekierowań (PSCP-040). Nowych połączeń wychodzących nie ma.
- **T-SEC-08:** to, do czego sięga poświadczenie źródła, to krótka, stała lista tras. Każda z nich przyjmuje dane albo zwraca stan samego źródła. Żadna nie daje źródłu, ani nikomu przez nie, niczego do wykonania. Test porównuje tę listę z trasami aplikacji.

## Stan źródła

Liczony na serwerze z zapisanych faktów, przy każdym odczycie: ostatnie wywołanie (`last_seen_at`), obserwacje i odmowy z dziennika audytu (`ingest.denied`, `pipeline.denied`). Okno ma 24 godziny, tak samo jak „milczy” na przeglądzie. Decyduje pierwsza reguła, która pasuje:

| Stan | Kiedy | Wymaga działania |
|---|---|---|
| `revoked` | źródło odwołane | nie |
| `suspended` | źródło zawieszone | tak |
| `not_activated` | źródło czeka na aktywację | tak |
| `awaiting_first_contact` | aktywne, ale żadne poświadczenie nie zostało użyte | tak (przegląd: `never_seen`) |
| `silent` | brak wywołania od ponad 24 h | tak |
| `awaiting_first_event` | wywołało API, ale nie wysłało żadnego zdarzenia | nie |
| `quarantining` | w oknie są zdarzenia, ale wszystkie w kwarantannie | tak |
| `degraded` | część zdarzeń w kwarantannie albo odmowa w oknie | tak |
| `healthy` | reszta | nie |

Do tego liczby przyjętych i zatrzymanych zdarzeń z okna, ostatnie przyjęte zdarzenie, ostatnia kwarantanna z powodami, ostatnia odmowa z powodem oraz kroki wdrożenia: rodzaje, zakres, aktywacja, poświadczenie, pierwszy kontakt, pierwsze zdarzenie, pierwsze przyjęte zdarzenie.

API: `GET /integrations/status` (wszystkie źródła i mapowania Dependency-Track) oraz `GET /sources/{id}/health`. Czyta Administrator i Security Manager, jak resztę ekranu źródeł. Przegląd (`GET /overview`) bierze listę źródeł wymagających działania z tego samego obliczenia, więc doszły tam `quarantining` i `degraded`.

## Ponowienia Dependency-Track

- **Błąd przejściowy** (`timeout`, `unreachable`, `server_error`, `unexpected_response`, `not_analysed`): następna próba po 5 min, potem 10, 20 i tak dalej, najwyżej co interwał synchronizacji. Stan `retrying`.
- **Błąd do naprawienia przez człowieka** (klucz, uprawnienia, projekt, adres, przekierowanie, zbyt duża odpowiedź): bez przyspieszonych prób, następna w zwykłym interwale. Stan `needs_action`.
- Sukces zeruje licznik. Mapowanie przechowuje `consecutive_failures` i `retry_at`; harmonogram bierze mapowanie, gdy minął interwał albo `retry_at`. Klucz zadania zależy od ostatniej synchronizacji, więc jedna awaria daje jedno zadanie ponowienia.
- Nieudana synchronizacja nie zmienia znalezisk: zostają te z ostatniej udanej (PSCP-040). Ekran Dependency-Track pokazuje stan, liczbę porażek z rzędu i czas następnej próby.

## Kwarantanna i ponowne sprawdzenie

Zdarzenie w kwarantannie zostaje na zawsze jako zapis (obserwacje są tylko dopisywane). Gdy powodem była konfiguracja, którą administrator może poprawić, zdarzenie można sprawdzić ponownie:

- **Powody do ponownego sprawdzenia:** `node_unknown` (brak mapowania węzła), `identity_mismatch` (mapowanie wskazywało inną instalację), `method_not_in_policy`. Pozostałe (`observed_in_future`, `process_start_after_observation`, `node_decommissioned`) dotyczą samego zdarzenia: źródło musi wysłać poprawione.
- `POST /observations/{id}/recheck`, tylko Administrator. Zapisany ładunek przechodzi te same kontrole co nowe zdarzenie, z dzisiejszymi mapowaniami i polityką. Źródło musi nadal być aktywne, mieć ten rodzaj i zakres nad węzłem. Inaczej 409 i wpis `ingest.recheck_refused`.
- Gdy przejdzie, zapisywana jest przyjęta kopia: `event_id` = `recheck:{id oryginału}`, `recheck_of` wskazuje oryginał, czas odbioru to chwila sprawdzenia. Dalej jak każde przyjęte zdarzenie: rozpoznanie wydania i przeliczenie węzła. Unikalny indeks (`tenant_id`, `recheck_of`) sprawia, że oryginał przechodzi najwyżej raz; kolejne sprawdzenie zwraca `already_accepted`.
- Każde sprawdzenie trafia do audytu jako `ingest.rechecked` z wynikiem. Wynik `still_quarantined` niczego nie zapisuje.
- Ekran: przycisk „Sprawdź ponownie” przy zdarzeniu, które się kwalifikuje, tylko dla administratora. Kopia ma dopisek, że to przyjęta kopia zdarzenia z kwarantanny.

## Bezpieczny onboarding

`POST /ingest/events/dry-run` z poświadczeniem źródła mówi, co zrobiłby `POST /ingest/events`, i niczego nie zapisuje, nie audytuje ani nie ogłasza. Działa także dla źródła jeszcze nieaktywnego: odpowiada `refusal: source_not_active` i wynikiem, jaki zdarzenie dostanie po aktywacji. Pokazuje rozwiązanie węzła, wynik walidacji z powodami, rozpoznanie wydania i to, czy ten `eventId` już przyszedł (`same` albo `conflict`). Limit zdarzeń na minutę jest ten sam co dla prawdziwego wysyłania.

Z linii poleceń: `aftory-emit event --file event.json --dry-run`. Kod wyjścia 0, gdy zdarzenie zostałoby przyjęte (także „po aktywacji”), 1 przy odmowie albo kwarantannie, więc pipeline może zatrzymać się przed prawdziwą wysyłką.

Szczegóły źródła pokazują kroki wdrożenia, dopóki któregoś brakuje, razem z poleceniem próbnego wysłania.

## Decyzje

- **Stan liczony, nie zapisywany.** Nie ma tabeli statusów, którą trzeba by aktualizować; ten sam zestaw faktów zawsze daje ten sam stan. Koszt to kilka zapytań grupujących przy odczycie, ograniczonych do tenanta.
- **Kopia zamiast zmiany oryginału.** Obserwacje są niezmienne (trigger), a audyt musi pokazać, co przyszło i kiedy zostało uznane. Dlatego ponowne sprawdzenie dopisuje nowe zdarzenie, a nie zmienia wyniku starego.
- **Odmowy z audytu.** Odrzucone zdarzenia nie są obserwacjami (docs/26), więc ostatni błąd 403 bierzemy z wpisu `ingest.denied` w oknie.
- **Milczenie po 24 h**, tak jak domyślna ważność dowodu runtime: po tym czasie dowody ze źródła i tak przestają wystarczać.

## Ograniczenia

- Okno 24 h i progi ponowień są stałe w kodzie, nie w polityce tenanta.
- Ponowne sprawdzenie działa pojedynczo; zbiorczego dla wszystkich zdarzeń z danym powodem nie ma.
- Powiadomień (mail, webhook) o zmianie stanu nie ma; stan widać na ekranie i na przeglądzie.
