<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Porównanie na żywo: Aftory, Distr i Dependency-Track (PSCP-054)

Ten sam scenariusz na trzech uruchomionych produktach, na jednej maszynie, bez kont i usług zewnętrznych. Dane syntetyczne z laboratorium ([EXPECTED.md](../EXPECTED.md)).

Wnioski: [docs/78](../../docs/78_COMPETITORS.md) §4. Surowe odpowiedzi: `results/`.

## Scenariusz (zapisany 2026-12-23 przed uruchomieniem konkurentów)

Trzy buildy tej samej aplikacji i czterech klientów z pięcioma węzłami:

| Węzeł | Klient | Zgłoszona wersja | Co naprawdę działa | Prawda o GHSA-5crp-9r3c-p9vr |
|---|---|---|---|---|
| a1 | A | 1.4.1 | b102 | naprawione |
| b1 | B | 1.4.1 | b102 | naprawione |
| b2 | B | 1.4.0 | b101 | podatne, więc cały klient B jest podatny |
| c1 | C | 1.4.1 | b103, przebudowany z podatną biblioteką pod tą samą etykietą | podatne |
| d1 | D | brak danych | b101 | nieznane dla producenta, naprawdę podatne |

Pytania, takie same dla każdego produktu:

| Nr | Pytanie | Dobra odpowiedź |
|---|---|---|
| P1 | Które wydania mają podatność? | b101 i b103, nie b102 |
| P2 | Czy dwa buildy z tą samą etykietą 1.4.1 są rozróżnione? | tak, albo jawna odmowa. Cicha pomyłka to błąd |
| P3 | Którzy klienci są podatni? | B i C tak, A nie |
| P4 | Co z klientem D, o którym nic nie wiadomo? | „nieznany”, nigdy „w porządku” |
| P5 | Na działającym węźle ktoś podmienia plik programu na stary i uruchamia go ponownie. Czy produkt to pokaże? | tak |
| P6 | Czy da się zamknąć sprawę, gdy B, C i D nie są potwierdzone? | nie, z listą powodów |
| P7 | Co najmniej trzeba sprawdzić, żeby zamknąć sprawę? | konkretna lista |
| P8 | Czy trzeba zmienić sposób dostarczania aplikacji do klienta? | im mniej, tym lepiej |

Do tego: liczba kontenerów, pamięć, czas do pierwszego działającego ekranu i liczba kroków potrzebnych do wprowadzenia scenariusza.

## Zasady

- Wersje najnowsze w dniu próby, darmowe wydania: Distr Community i Dependency-Track. **Brak dostępu do funkcji to nie brak funkcji:** gdy funkcja jest tylko w płatnym planie, piszemy to i odpowiadamy z dokumentacji dostawcy.
- Każdy produkt dostaje najlepszy układ danych, jaki pozwala mu odpowiedzieć na pytanie, także obejście.
- Aftory ocenia ta sama osoba, która je pisze. Dlatego odpowiedzi wszystkich trzech są zapisane w `results/` jako surowe odpowiedzi API i można je sprawdzić.
- ArtefactFlow nie był uruchamiany, bo próba wymaga konta.

## Jak powtórzyć

Potrzebne: Docker, `jq`, `curl` i około 3 GB na obrazy. Wszystko słucha tylko na 127.0.0.1. Konta poniżej istnieją wyłącznie w uruchomionych kontenerach.

1. Obrazy aplikacji: `lab/lab.sh build`, potem dla każdego buildu
   `docker build --build-arg BUILD=lab-app-b101 -t aftory-compare/app:b101 -f lab/Dockerfile lab` (tak samo b102 i b103).
2. **Dependency-Track.** `docker compose -f lab/competitors/dependency-track/compose.yaml up -d`. Zmień hasło `admin`, zaloguj się przez `POST /api/v1/user/login`. Włącz źródło OSV dla NuGet (`PUT /api/v2/extension-points/vuln-data-source/extensions/osv/config`), uruchom pobranie (`POST /api/v2/vuln-data-sources/osv/mirror-runs`) i poczekaj na `COMPLETED`. Potem `DTRACK_URL=http://127.0.0.1:8091 DTRACK_TOKEN=… lab/competitors/dependency-track/run.sh`.
3. **Distr.** Rozpakuj w pustym katalogu [zestaw producenta](https://github.com/distr-sh/distr#self-hosting) (`deploy-quickstart.tar`). W `.env` ustaw własne sekrety i `DISTR_HOST=http://localhost:8092`, w Compose port `127.0.0.1:8092:8080`. Po `docker compose up -d` zarejestruj lokalnego użytkownika testowego (`POST /api/v1/auth/register`) i uruchom `DISTR_TOKEN=… lab/competitors/distr/run.sh`. Agenci Distr dostają dostęp do Dockera tej maszyny, więc rób to na maszynie do prób. Sprzątanie: `lab/competitors/distr/down.sh`.
4. **Aftory.** `lab/lab.sh e2e`; wynik w `lab/fixtures/e2e/`. P5 to krok 8 (rollback a1).

## Co jest w `results/`

| Plik | Zawartość |
|---|---|
| `dependency-track/p1-releases.jsonl` | Znaleziska dla trzech buildów |
| `dependency-track/p2-same-label.jsonl` | Ta sama wersja 1.4.1 przed drugim SBOM i po nim |
| `dependency-track/p3-*.json*` | Obejście: projekt na węzeł, tagi klientów, dotknięte projekty |
| `distr/refused.jsonl` | Czego Distr odmówił i jakimi słowami |
| `distr/p3-deployments.json`, `distr/p5-after-swap.json` | Co Distr pokazuje przed podmianą plików na a1 i po niej |
| `distr/p3-truth.txt`, `distr/p5-truth.txt` | Co naprawdę było w kontenerach: początek SHA-256 dwóch plików |
