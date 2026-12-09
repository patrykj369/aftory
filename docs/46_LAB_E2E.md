# 46. E2E całego workflow na labie (PSCP-044)

[← Raporty cykliczne floty](45_FLEET_REPORTS.md) · [Laboratorium](../lab/README.md) · [Oczekiwane wyniki](../lab/EXPECTED.md) · [Testy §2 i T-INT-01](08_TEST_VALIDATION.md) · [Dependency-Track](37_DEPENDENCY_TRACK.md) · [Kontrakt CI/CD](38_CICD_CONTRACT.md) · [Collector SDK](41_COLLECTOR_SDK.md) · [Threat model →](47_THREAT_MODEL.md)

Status: zaimplementowane w PSCP-044, do akceptacji w PR. Spełnia:

- **T-INT-01:** lokalne zdarzenia według kontraktu CI/CD, Dependency-Track i runtime w laboratorium dają pełny przepływ, a błędy synchronizacji są jawne (FR-070–074).
- **AC PSCP-044:** scenariusze aktualizacji, częściowego wdrożenia i rollbacku na prawdziwych buildach i prawdziwych procesach.
- **docs/08 §2:** publikacja wydania, deployment, pomiar runtime dwoma typami źródeł, częściowa aktualizacja, rollback, awaria źródła i jeden scenariusz bez dostępu. Oczekiwane wyniki zapisano przed pierwszym przebiegiem, w osobnym commicie.

## Jak to działa

```bash
lab/lab.sh build    # raz: trzy buildy, manifesty, SBOM
lab/lab.sh e2e      # Linux / macOS / WSL
powershell -ExecutionPolicy Bypass -File lab\lab.ps1 e2e   # Windows
```

Krok `e2e` buduje `aftory-emit`, `aftory-measure` i hook Collector SDK, a potem uruchamia test `LabE2ETests` z `AFTORY_LAB_E2E`. Bez tej zmiennej test nic nie robi, więc `scripts/check.sh` go nie wykonuje: potrzebuje buildów z `lab/out`, których bramka nie tworzy.

| Element | Co jest prawdziwe |
|---|---|
| Aftory | API na Kestrelu pod 127.0.0.1 (losowy port), PostgreSQL 17 w kontenerze, migracje, zadania i outbox. Test opróżnia kolejkę tak jak worker. |
| Logowanie | Sesja z testowego endpointu fabryki testów, ten sam cookie i CSRF co po OIDC. Keycloak nie jest uruchamiany: logowanie sprawdza PSCP-005. |
| Pipeline | `aftory-emit` jako osobny proces: `manifest` z `out/*/publish`, `release`, `sbom`, `deployment`. Token tylko w zmiennej środowiskowej. |
| Dependency-Track | Żywy 4.14.1 z `lab/dtrack.sh`, gdy ustawione są `AFTORY_LAB_DTRACK_URL` i `AFTORY_LAB_DTRACK_KEY`. Bez nich nagrane odpowiedzi tego serwera (`lab/fixtures/dtrack`). Awaria serwera jest symulowana tylko na nagranych odpowiedziach. |
| Runtime | Pięć procesów `LabApp` na tej maszynie (porty 9121–9125, tylko 127.0.0.1). a1, b1 i b2 mają Collector SDK w procesie (hook startowy, heartbeat co 10 s). c1 mierzy operator: `aftory-measure`, potem `aftory-emit event`. d1 działa bez źródła. |
| Wdrożenie | Pliki nowego buildu kładzione obok i przemianowywane, stary plik odsunięty, jak robi to narzędzie wdrożeniowe. Restart to zatrzymanie i ponowny start procesu. |
| Decyzje | Ocena podatności, wyjątek i zamknięcie kampanii przez API jako Security Manager, tak jak w UI. |

Wynik: `lab/fixtures/e2e/<tryb>/results.md` (tabela oczekiwane i rzeczywiste) oraz raport kampanii i raport floty w JSON. Każda rozbieżność kończy test błędem, a tabela i tak jest zapisywana.

## Polityka dowodów w przebiegu

Test zapisuje nową rewizję polityki dowodów z tolerancją zegara 20 s zamiast 300 s. Reguła pozostaje ta sama (docs/28, krok 3): obserwacja w granicach tolerancji od wdrożenia jest `order_ambiguous` i niczego nie potwierdza. Krótsza tolerancja skraca tylko czekanie, żeby przebieg trwał minuty. Pomiar operatora odbywa się co najmniej 25 s po wdrożeniu.

Pierwszy przebieg z domyślnymi 300 s pokazał tę regułę w działaniu. Każdy węzeł zmierzony w ciągu pięciu minut od wdrożenia został `invalidated` (`pending`), a instalacje nie stawały się ani `fixed`, ani `affected`, dopóki nie minęło pięć minut. Dla producenta oznacza to, że pierwsza obserwacja po wdrożeniu, która coś potwierdza, przychodzi najwcześniej po upływie tolerancji. Przy domyślnym heartbeat SDK (15 min) to po prostu następny heartbeat.

## Wyniki

Wszystkie przebiegi 2026-12-08 na Linuksie, .NET 10.0.15, czasy UTC.

| Przebieg | Dependency-Track | Wynik |
|---|---|---|
| 18:35, tolerancja 300 s | nagrany | A, B i C `pending` (`order_ambiguous`) przez pierwsze pięć minut po wdrożeniu, zob. wyżej. Test dostał krótszą tolerancję. |
| 18:47 | nagrany | 27 z 29: dwa sformułowania EXPECTED, opisane niżej |
| 18:52 | nagrany | 29 z 29 |
| 18:53 | żywy 4.14.1 | 28 z 28 (awarii serwera nie symulujemy na żywym) |
| 19:01 | nagrany | 24 z 27: `conflict` po restarcie b2, błąd opisany niżej; przebieg przerwany na kroku 8 |
| 19:06, po poprawce | nagrany | 29 z 29 |
| 19:08, po poprawce | żywy 4.14.1 | 28 z 28 |

Tabele dwóch ostatnich przebiegów: [nagrany](../lab/fixtures/e2e/recorded-dtrack/results.md), [żywy](../lab/fixtures/e2e/live-dtrack/results.md). Obok nich leżą raporty kampanii i floty w JSON.

Dwa sformułowania w EXPECTED okazały się nieprecyzyjne. Test sprawdza to, czego EXPECTED wymaga, a EXPECTED zostaje bez zmian:

1. **Krok 6, b2 po podmianie plików bez restartu.** EXPECTED podaje lukę `evidence_needs_review`. Węzeł jest `review_required`, ale nadal działa b101 z zatwierdzoną oceną `affected`. Według docs/28 taki węzeł jest `affected`, a węzeł `affected` nie ma luk (docs/29). B nie jest `fixed`, a b2 jest na przeglądzie, czyli to, co EXPECTED miał na celu, zachodzi.
2. **Krok 8, ponowne otwarcie.** EXPECTED opisuje „wymaga przeglądu, przegląd otwiera ponownie”. Przegląd wykonał handler zdarzenia `node.evaluated` w chwili, gdy worker przeliczył a1, więc kampania była już `reopened`, zanim zadziałał okresowy sweep (przyczyna `installation_not_resolved`, bez osoby). Historia statusu zachowuje zamknięcie.

## Błąd znaleziony przez E2E i poprawka

Przebieg z 19:01 dał na b2 po restarcie `conflict` zamiast `fixed`. Przyczyna: test restartował b2 tuż po heartbeacie starego procesu (około 0,3 s). Na Linuksie `processStartedAt` może być do 1 s wcześniejszy od rzeczywistego startu, bo czas rozruchu jądra (`btime`) ma pełne sekundy (docs/39). Nowy proces wyglądał więc na uruchomiony przed ostatnią obserwacją starego. Silnik nie widział restartu i uznawał dwa wydania za sprzeczne. Taki `conflict` trwałby przez całe okno konfliktu (60 min). U producenta zdarza się to rzadko, bo heartbeat ma domyślnie 15 min, ale zdarza się naprawdę.

Poprawka w silniku węzła (docs/28): obserwacja **innego, wcześniej uruchomionego** procesu, zrobiona najwyżej 1 s po zgłoszonym starcie nowego, też jest oddzielona restartem. Ten sam proces i proces działający obok nadal dają `conflict`. Dwa nowe testy jednostkowe opisują oba przypadki. Reguła się nie zmienia: restart porządkuje obserwacje, a sprzeczność bez restartu jest konfliktem. Zmienia się tylko uwzględnienie rozdzielczości czasu startu. Zmiana wymaga akceptacji właściciela w PR.

## Czego ten przebieg nie dowodzi

- Procesy Linux na jednej maszynie, nie Windows/IIS ani osobne serwery. `lab.ps1 e2e` uruchamia ten sam scenariusz na Windows; nie był uruchamiany na Windows w tym PR.
- Logowanie OIDC jest zastąpione testowym endpointem sesji (wszystko po zalogowaniu to kod produkcyjny).
- Worker nie jest osobnym procesem. Test wywołuje te same `JobRunner`, `OutboxDispatcher` i `CampaignReviewSweep` co `Aftory.Worker`.
- Pipeline to lokalny emitter kontraktu Azure DevOps, nie prawdziwy Azure DevOps (docs/08 §3: transport zewnętrznego pipeline'u odnotowuje się osobno).
- 5 węzłów i 4 instalacje. Skalę mierzy osobny test (docs/48 §6).
