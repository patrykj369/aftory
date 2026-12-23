# 27. Rozpoznanie wydania z manifestu runtime i jakość dowodu (PSCP-022)

[← Przyjmowanie zdarzeń](26_INGEST.md) · [Model domeny §4.2–4.3](05_DOMAIN_MODEL.md) · [Laboratorium](../lab/README.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-022, do akceptacji w PR. Spełnia FR-042 i FR-043 oraz testy T-EV-01 (pobranie, deklaracja, pipeline nie dają dowodu), T-EV-02 (runtime z pasującym manifestem i autoryzacją daje zweryfikowaną obserwację) i T-EV-03 (nieznany hash, hash na dysku bez runtime, brak artefaktu → nigdy zweryfikowane). Część T-EV-02 „fixed tylko dla zatwierdzonej oceny fixed” należy do silnika oceny (PSCP-023).

## Co się dzieje

Każde przyjęte zdarzenie (nie z kwarantanny) dostaje przy przyjęciu, w tej samej transakcji, **rozpoznanie**: które zarejestrowane wydanie działa na węźle i ile ta obserwacja jest warta jako dowód. Rozpoznanie zapisuje się obok zdarzenia, append-only, z nazwą algorytmu (`release-recognition-v1`). Ogłoszenie `evidence.received` w outboxie niesie wydanie i jakość dla PSCP-023.

## Reguła dopasowania

Wydanie R działa na węźle tylko wtedy, gdy **każdy** artefakt R jest załadowany ze swoją tożsamością:

- zestaw .NET: ten sam MVID (lab, wniosek 1: MVID nie zmienia się po podmianie pliku pod działającym procesem);
- plik bez MVID: ten sam SHA-256;
- katalog plików źródłowych (`tree:…`, ADR-033, [docs/85](85_COLLECTOR_SPEC.md) §3.4): ten sam skrót drzewa. Dla rozpoznania to zwykły artefakt bez MVID.

Dodatkowe załadowane pliki nie przeszkadzają. Brak jednego artefaktu albo inna tożsamość wyklucza wydanie. Kandydatami są tylko wydania produktu tej instalacji. Etykieta wersji i `claimedReleaseExternalId` nadawcy nigdy nie decydują (T-REG-01: b102 i b103 to oba „1.4.1”). Gdy pasuje kilka wydań, a jedno zawiera wszystkie pozostałe, wygrywa ono. Gdy pasujące wydania się nie zawierają, wynik to `ambiguous` i żadne nie zostaje wybrane.

## Jakość dowodu

| Jakość | Kiedy | Czy może potwierdzić poprawkę (PSCP-023) |
|---|---|---|
| `verified_observation` | `runtime`, metoda z polityki, wydanie rozpoznane, żaden plik nie zmienił się pod procesem | Tak, jeśli ocena wydania to fixed i obserwacja jest aktualna |
| `review_required` | Wydanie rozpoznane, ale plik podmieniony na dysku bez restartu (`diskChangedSinceStartup`) albo ten sam MVID z inną zawartością pliku niż w wydaniu | Nie, wymaga przeglądu (lab, wniosek 4) |
| `unverified` | `runtime` bez pasującego wydania lub z kilkoma pasującymi; raport `offline-runtime` bez zweryfikowanego podpisu zarejestrowanego klucza (podpisany przechodzi zwykłe rozpoznanie, docs/60) | Nie |
| `not_evidence` | `pipeline`, `download`, `manual`, `change` | Nigdy. `change` posłuży do unieważniania (PSCP-023) |

Powody (`reasons`) są jawne: `all_artifacts_match`, `no_release_matches`, `several_releases_match`, `disk_changed_since_startup`, `digest_differs_from_release`, `digest_unreadable` (tylko informacja: zdecydował MVID), `claimed_release_differs` (tylko informacja), `offline_not_authorised`, `offline_signature_verified` (tylko informacja: podpis zarejestrowanego klucza, PSCP-062), `kind_cannot_confirm_runtime`. Nazwy plików stojących za powodami przeglądu są w `flaggedArtifacts`.

## Decyzje

| Kwestia | Decyzja | Uzasadnienie |
|---|---|---|
| Kiedy rozpoznawać | Synchronicznie przy przyjęciu, w transakcji zdarzenia | Prosty i deterministyczny wynik, widoczny od razu na stronie źródła |
| Wydanie zarejestrowane po obserwacji | Wcześniejsza obserwacja zostaje `unknown`; następny pomiar (kolektor raportuje cyklicznie, ważność 24 h) zostanie rozpoznany. Model pozwala dopisać nowe rozpoznanie tej samej obserwacji (najnowsze się liczy), ale ponowne rozpoznawanie wsteczne zostawiam silnikowi oceny | Nie dodaję zadań w tle, zanim PSCP-023 ustali, które obserwacje są jeszcze istotne |
| Zapytanie o kandydatów | Tylko wydania produktu instalacji, które dzielą z obserwacją choć jeden MVID lub skrót (indeksy z PSCP-010) | Produkt z setkami wydań nie spowalnia przyjmowania |
| Niezmienność | `observation_recognitions`: wyzwalacze blokują UPDATE, DELETE, TRUNCATE; ograniczenie bazy: `verified_observation` tylko przy rozpoznanym wydaniu | FR-041, T-SEC-03 |
| Kwarantanna | Zdarzenia w kwarantannie nie są rozpoznawane | Nie wiadomo, którego węzła dotyczą, albo ich czas jest błędny |
| Runtime .NET | Wersja runtime (`runtime`) nie wchodzi do dopasowania | Lab, wniosek 7; podatności samego .NET to osobna decyzja |

## Podgląd w aplikacji

W sekcji „Odebrane zdarzenia” na stronie źródła każde przyjęte zdarzenie ma znacznik jakości (Zweryfikowany runtime, Do przeglądu, Niezweryfikowane, Nie jest dowodem), rozpoznane wydanie z etykietą i opis powodów z nazwami plików. Zrzuty: `pscp-022-*.png` w plikach projektu.

## Testy

- Jednostkowe (`ReleaseRecognitionTests`, 16) na prawdziwych buildach i pomiarach z laboratorium: a1, b1 → b102; b2 → b101; c1 → b103 mimo etykiety 1.4.1; podmiana bez restartu → do przeglądu z `LabApp.dll`; mieszanka plików po restarcie → unknown; same skróty z dysku → unknown; brak artefaktu → unknown; ten sam MVID z inną zawartością; deklarowane wydanie nie decyduje; offline → niezweryfikowane; pipeline, pobranie, deklaracja, zmiana → nie jest dowodem; wydanie zawarte w większym i dopasowania niezależne.
- Integracyjne (`RecognitionTests`, 5): laboratorium przez API (rejestr wydań, instalacje A–D, źródło, ingest), podmiana i restart, rodzaje, które nie są dowodem, kandydaci tylko z produktu instalacji, brak rozpoznania w kwarantannie i niezmienność w bazie.

## Dalsze kroki

- Silnik węzła, konflikty, TTL i unieważnianie przez `change`: zrobione w PSCP-023, [docs/28](28_NODE_ENGINE.md).
- `GET /evidence/{id}` ze śladem dowodowym: PSCP-025.
- Autoryzowane pochodzenie raportów offline (podpisy, rejestracja kluczy): zrobione w PSCP-062, [docs/60](60_SIGNED_OFFLINE_REPORTS.md).
- Buildy widziane w terenie bez zarejestrowanego wydania (odkrywanie, najbliższe wydanie; rejestruje osoba): zrobione w PSCP-064, [docs/62](62_INSTALLED_BASE_SYNC_RELEASE_DISCOVERY.md).
