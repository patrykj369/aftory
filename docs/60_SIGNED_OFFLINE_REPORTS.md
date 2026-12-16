<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 60. Podpisane raporty offline (PSCP-062)

[← SPDX i dodatkowe formaty SBOM](59_SBOM_FORMATS.md) · [Pomiar operatora](39_OPERATOR_MEASUREMENT.md) · [Rozpoznanie wydania](27_RELEASE_RECOGNITION.md) · [Silnik węzła](28_NODE_ENGINE.md) · [Kontrakty](../contracts/README.md) · [Adapter Jira i GitHub Actions →](61_JIRA_GITHUB_ACTIONS.md)

Status: zaimplementowane w PSCP-062, PR #63 (merge b8e3e82, 2026-12-16). Spełnia FR-047 (SHOULD): podpisane raporty offline z ochroną przed replay i rejestracją kluczy. Podpis sam nie dowodzi prawdziwości pomiaru, dlatego to polityka dowodów decyduje, czy taki raport w ogóle może rozstrzygać o węźle, i domyślnie nie może.

## 1. Po co

Część serwerów klientów nie ma połączenia z Aftory (strefy odcięte, sieci przemysłowe, szpitale). Do tej pory raport `offline-runtime` był zapisywany i pokazywany, ale zawsze jako `unverified` z powodem `offline_not_authorised`: nie było wiadomo, kto go zrobił. Teraz operator mierzy aplikację tym samym narzędziem co online (`aftory-measure`, docs/39) i podpisuje wynik kluczem, którego część publiczną administrator zarejestrował dla źródła. Członek organizacji przenosi plik i wgrywa go w Aftory.

```
# raz, na komputerze operatora
aftory-measure keygen --out-private site.key --out-public site.pub
# administrator: Integracje → źródło → Klucze raportów offline → wkleja site.pub, dostaje id klucza

# przy każdym pomiarze, na serwerze klienta
aftory-measure --installation <id> --node <id> --pid <pid> --sign-key site.key --key-id <id-klucza> --out report.json
# albo podpisanie gotowego zdarzenia offline-runtime
aftory-measure sign --in event.json --key site.key --key-id <id-klucza> --out report.json

# w Aftory: Raporty offline → wybierz report.json   (albo POST /api/v1/offline-reports)
```

## 2. Format

`contracts/schemas/signed-report.v1.schema.json`:

```json
{ "format": "aftory-signed-report-v1", "keyId": "<uuid>", "algorithm": "ecdsa-p256-sha256",
  "payload": "<base64 bajtów zdarzenia>", "signature": "<base64 64 bajtów r||s>" }
```

- Podpisywane bajty: `"aftory-signed-report-v1\n" + keyId + "\n"` (UTF-8), potem bajty zdarzenia dokładnie tak, jak zostały zapisane. Zdarzenie nie jest kanonizowane ani serializowane ponownie po żadnej stronie.
- Algorytm: ECDSA P-256 z SHA-256, podpis w formie IEEE P1363 (r||s, 64 bajty). Klucz publiczny: PEM SubjectPublicKeyInfo. Klucz prywatny: PEM PKCS#8, plik tworzony z prawami tylko dla właściciela (na Linuksie `0600`), nigdy nadpisywany.
- Payload to zdarzenie ingest v1 rodzaju `offline-runtime` z prefiksem `offline-` w `eventId`; poza rodzajem jest identyczne z pomiarem online (ta sama metoda `operator-process-memory-v1`, te same artefakty i MVID).
- Fixture `contracts/fixtures/signed-report/` wytworzyło prawdziwe narzędzie; test kontraktowy weryfikuje podpis niezależnie, wbudowanym `crypto` Node.js.

## 3. Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Algorytm | Tylko ECDSA P-256/SHA-256; inne krzywe, RSA i klucz prywatny wklejony jako publiczny są odrzucane przy rejestracji | Jeden algorytm bez negocjacji: nie ma czego obniżyć. Wbudowany w .NET, Node i OpenSSL bez dodatkowych pakietów |
| Kontekst podpisu | Format i id klucza są częścią podpisywanych bajtów | Podpisu nie da się przenieść na inny klucz (nawet ten sam klucz zarejestrowany drugi raz) ani na inny format |
| Id klucza | Nadaje Aftory przy rejestracji (UUID); odcisk SHA-256 klucza publicznego jest unikalny w organizacji na zawsze | Klucz, raz unieważniony, nie wróci pod nowym id |
| Kto rejestruje | Administrator, dla źródła, które może wysyłać `offline-runtime` i nie jest odwołane; najwyżej 5 aktywnych kluczy na źródło | Klucz działa w zakresie i na prawach swojego źródła: ten sam zakres węzłów, te same reguły kwarantanny |
| Kto wgrywa | Administrator, Security Manager, Operator (sesja). Viewer i tokeny API nie | Wgranie zapisuje dowód; to praca operacyjna. Uprawnienie do zapisu dowodu daje podpis, nie rola wgrywającego, ale wgrywający jest zapisany przy obserwacji (`submitted_by`) i w audycie |
| Rotacja | „Wycofaj” z okresem przejściowym 0–90 dni (domyślnie 30); do jego końca klucz nadal weryfikuje nowe raporty | Pomiary zrobione przed przełączeniem dotrą z opóźnieniem. Raporty już zapisane pozostają dowodem |
| Unieważnienie | „Unieważnij” z powodem, nieodwracalne: klucz nie weryfikuje niczego, a wszystkie obserwacje, które podpisał, przestają się liczyć (rewizja zaufania źródła +1, `source.trust_changed`, ponowna ocena węzłów) | Przejęty klucz mógł podpisać nieprawdę także wcześniej. Historia zostaje, tylko przestaje być dowodem (append-only) |
| Replay | Idempotencja ingestu (organizacja, źródło, `eventId`): to samo zdarzenie drugi raz → 200 z pierwszym potwierdzeniem, ten sam `eventId` z inną treścią → 409 | Podpis ponownie wysłanego raportu jest ważny, więc ochroną jest jednorazowość zdarzenia, a o świeżości decyduje `observedAt` z polityką ważności |
| Kolejność sprawdzeń | Koperta → klucz istnieje i nie jest unieważniony → okres przejściowy → podpis → dopiero potem parsowanie zdarzenia | Treść niepodpisanego pliku nie dociera do parsera zdarzeń. Odmowa (403 z `reason`) jest audytowana jako `offline_report.refused` ze skrótem pliku, bez treści |
| Czy raport się liczy | Przełącznik polityki dowodów `signedOfflineReports`, domyślnie wyłączony, sprawdzany w chwili oceny (tak jak zaufanie źródła, T-EV-09). Metoda nadal musi być w `runtimeMethods` | FR-047: „tylko dopuszczone źródło i metoda mogą nadać status silnego dowodu”. Włączenie i wyłączenie działa wstecz na wszystkie zapisane raporty, przez nową rewizję polityki |
| Jakość dowodu | Podpisany raport przechodzi zwykłe rozpoznanie wydania (MVID, podmiana bez restartu itd.) i dostaje dodatkowy powód `offline_signature_verified`; niepodpisany zostaje `unverified` z `offline_not_authorised` | Podpis nie poprawia pomiaru; zmienia tylko to, czy wiadomo, kto go zrobił |
| Ponowne sprawdzenie | Obserwacja z kwarantanny podpisana kluczem, który już nie weryfikuje, nie może być „sprawdzona ponownie” (`ingest.recheck_refused`) | Recheck nie może ominąć unieważnienia |
| Klucze w bazie | Tabela `offline_report_keys` z RLS, bez kasowania (wyzwalacz); obserwacja ma albo poświadczenie źródła, albo klucz offline (constraint) | Ślad dowodowy wskazuje zawsze, czym nadawca się uwierzytelnił |

## 4. Czego podpis nie daje

- Nie dowodzi, że pomiar jest prawdziwy: operator z kluczem może podpisać cokolwiek. Dlatego polityka jest domyślnie wyłączona, a włączenie jest decyzją organizacji o zaufaniu do ludzi trzymających klucze i do ich metody.
- Nie dowodzi czasu pomiaru: `observedAt` wpisuje narzędzie na serwerze klienta. Tolerancja czasu z przyszłości (polityka) dalej obowiązuje.
- Raport starszy niż `runtimeValidityHours` (domyślnie 24 h) jest po wgraniu od razu `stale`. Strefy odcięte z rzadkim transportem plików potrzebują dłuższej ważności w polityce albo częstszych pomiarów; Aftory nie wydłuża jej sama dla raportów offline.
- Ochrona klucza prywatnego jest po stronie operatora. Aftory nie generuje i nie przechowuje kluczy prywatnych; `keygen` działa lokalnie i nie ma kodu sieciowego (T-SEC-08).

## 5. Testy

- **Jednostkowe** `OfflineSigningTests` (12): podpis narzędzia weryfikuje się kluczem i id, nie innym kluczem, nie innym id, nie po zmianie bajtu; podpisywane jest tylko `offline-runtime` i tylko kluczem P-256; rejestracja przyjmuje tylko klucz publiczny P-256; zła koperta wskazuje pole; `keygen` tworzy klucz `0600` i nie nadpisuje; `sign` podpisuje plik bajt w bajt; rozpoznanie podpisanego i niepodpisanego raportu. `MeasureTests`: pomiar prawdziwego procesu z `--sign-key` daje kopertę z ważnym zdarzeniem `offline-runtime`; nadal brak referencji sieciowych.
- **Integracyjne** `OfflineReportTests` (4): pełny przepływ (rejestracja, wgranie przez Operatora, rozpoznanie z `offline_signature_verified`, węzeł nie korzysta przy wyłączonej polityce, korzysta po włączeniu, replay 200, inna treść 409, unieważnienie zabiera dowód węzłowi i blokuje nowe raporty, odcisk nie wraca); zmieniony payload, podpis przeniesiony na inny klucz, klucz innej organizacji, zdarzenie `runtime` w kopercie, zły media type; rotacja z okresem i bez; złe klucze, role, limit 5 kluczy, źródło bez `offline-runtime`. Do tego `CrossTenantSweepTests` (trasy kluczy innej organizacji = 404), macierz tras i inwentarz wyzwalaczy w docs/47.
- **Kontrakt:** OpenAPI `1.0.0-draft.40`; schemat koperty; fixture z narzędzia weryfikowany przez Node `crypto`.
- **UI:** `OfflineReports.test.tsx` (wgranie, odmowa po polsku, błędne pola, konflikt), `Sources.test.tsx` (klucze: lista, rejestracja, wycofanie, unieważnienie, Security Manager tylko czyta; przełącznik polityki).

## 6. Poza zakresem

- Klucze sprzętowe (HSM, TPM, karty) i inne algorytmy (Ed25519): koperta ma pole `algorithm`, więc można je dodać bez zmiany formatu.
- Podpisywanie innych rodzajów zdarzeń niż `offline-runtime`.
- Znacznik czasu zaufanej strony trzeciej (RFC 3161) dla `observedAt`.
- Pomiar offline aplikacji JVM: kolektor JVM (docs/58) wysyła tylko na żywo, a `aftory-measure` mierzy procesy .NET.
