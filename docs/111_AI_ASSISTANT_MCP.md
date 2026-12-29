<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 111. Asystent AI firmy czyta dane z Aftory (PSCP-168)

[← Zakup subskrypcji online](110_ONLINE_PURCHASE.md) · [Tokeny API](56_API_TOKENS.md) · [Pytania o dane](75_DATA_ASSISTANT.md) · [Prywatność AI](73_AI_PRIVACY.md) · [Decyzje, ADR-045](09_DECISIONS_RISKS.md)

Status: PSCP-168, 2026-12-29. Osoba pyta w asystencie, którego firma już używa, na przykład w Claude: „co jest dziś najpilniejsze?”. Asystent zadaje pytanie Aftory przez Model Context Protocol (MCP) i odpowiada na podstawie tego, co wyliczyły reguły.

- **AC PSCP-168:** tylko odczyt (§4), domyślnie wyłączone i włączane przez administratora (§1), nazwy ukryte, chyba że administrator zdecyduje inaczej (§3), role i produkty osoby obowiązują bez wyjątku (§2), każde pytanie w audycie (§6).

## 1. Kto decyduje

Ustawienia → Asystent AI (`/ai-assistant`). Ekran widzi każdy członek, zmienić ustawienie może tylko administrator, i tylko zalogowany (nie tokenem).

| Tryb | Co wychodzi |
|---|---|
| `off` (domyślny) | Nic. Klucza dla asystenta nie da się nawet wydać, a wydane wcześniej przestają działać od następnego pytania |
| `names_hidden` | Stany, liczby, wersje, daty, identyfikatory podatności. Nazwy jako kody (§3) |
| `names_shown` | To samo z nazwami |

To osobna decyzja od ustawień AI z docs/73. Tam Aftory samo wysyła zapytanie do modelu wybranego przez organizację. Tutaj pyta program osoby, a odpowiedź trafia do firmy, która go prowadzi. Aftory nie widzi, co ten program z nią zrobi, więc ekran mówi o tym przed zapisaniem.

## 2. Klucz połączenia

- To token z docs/56 z osobnym zakresem `assistant`: zawsze wygasa, pokazywany raz, w bazie tylko skrót, odwoływany razem z członkostwem.
- Otwiera **jedną** ścieżkę, `POST /api/v1/mcp`. Zwykły token `read` ani sesja tej ścieżki nie otworzą, więc klucz z ustawień asystenta nie czyta reszty API.
- Działa z bieżącymi rolami i produktami właściciela. Rekord spoza jego produktów (docs/104) dla asystenta nie istnieje.
- Do 60 pytań na minutę na klucz, żądanie do 64 KB. Żądanie z nagłówkiem `Origin` obcej strony dostaje 403.

## 3. Nazwy

W trybie `names_hidden` klient, instalacja, serwer, produkt i kampania są kodami, np. `customer-7KQ2MRTX`. Kod to HMAC nazwy z kluczem organizacji: ten sam w każdej odpowiedzi, nieodwracalny bez klucza. Obok jest link, pod którym osoba po zalogowaniu widzi nazwę.

- Numer wydania zostaje, jeśli jest zwykłym numerem (`2.4.1`, `3.0-rc.2`). Etykieta z jakimkolwiek innym słowem też staje się kodem.
- Pole, którego lista w `AssistantNames` nie zna, nie wychodzi. Nowe pole nic nie wyśle, dopóki ktoś o nim nie zdecyduje.
- W obu trybach sekrety, adresy e-mail i prywatne adresy IP są maskowane jak w docs/73 §3.

**Czego ukrycie nie daje.** Nazwa, którą osoba sama wpisze, trafia do asystenta z jej pytania, a `find_records` potwierdzi, że taki rekord jest i poda jego kod. Identyfikatory rekordów i liczby pozostają widoczne. To pseudonimizacja, nie anonimizacja: dla RODO dane, które prowadzą do osoby, nadal mogą być danymi osobowymi.

## 4. Pytania

| Narzędzie | Odpowiada na |
|---|---|
| `find_records` | Identyfikatory rekordów po fragmencie nazwy, bez względu na wielkość liter i znaki diakrytyczne |
| `what_needs_attention` | Klienci z wersją ocenioną jako podatna, także bez alertu i kampanii; pilne alerty, kampanie, wygasające dowody, nieocenione podatności |
| `affected_customers`, `installation_state`, `stale_evidence`, `fleet_backlog`, `release_assessments`, `campaign_blockers` | Pytania z docs/75, te same usługi co na ekranie |
| `list_vulnerabilities` | Znane podatności i to, co o nich zdecydowano |

Lista jest zamknięta. Żadne narzędzie niczego nie zapisuje, nie wysyła i nie zatwierdza, nie ma też zapytania dowolnego. Odpowiedź ma do 25 wierszy, a liczby obejmują cały zakres. Zawsze podaje, ile pozycji jest nierozstrzygniętych, i mówi asystentowi, że to nie znaczy „bezpieczne”. Brak danych jest nazwany brakiem danych.

## 5. Protokół

Jedno `POST`, jedna odpowiedź JSON, bez sesji i strumienia. Obsługiwane są wersja bezstanowa [2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28) i wcześniejsze zaczynające się od `initialize` (2025-11-25, 2025-06-18, 2025-03-26). Kod: `src/Api/Http/McpServer.cs`; nic nie wie o danych.

**Połączenie** (instrukcja z adresem i kluczem jest na ekranie):

- [Claude Code](https://code.claude.com/docs/en/mcp): `claude mcp add --transport http aftory https://…/api/v1/mcp --header "Authorization: Bearer aft_pat_…"`. Wystarczy, że Aftory widać z komputera osoby.
- [Aplikacja Claude](https://claude.com/docs/connectors/custom/add-unlisted): własny konektor z nagłówkiem `Authorization`. Claude łączy się z internetu, więc Aftory musi mieć publiczny adres HTTPS. W planie firmowym konektor jest wspólny i każdy widzi to, co właściciel klucza.
- Inny program z obsługą MCP przez HTTP i własnym nagłówkiem.

Adres bierze się z `AFTORY_PUBLIC_URL`. Logowania przez OAuth nie ma: wymagałoby serwera autoryzacji w Aftory.

## 6. Audyt

| Zdarzenie | Zawartość |
|---|---|
| `assistant_access.changed` | Kto, z jakiego trybu na jaki |
| `assistant.asked` | Klucz, pytanie, identyfikatory zakresu, czy nazwy były ukryte. **Bez** tekstu wpisanego przez osobę i bez odpowiedzi |
| `api_token.used`, `access.denied` | Jak dla każdego tokenu (docs/56 §5) |

## 7. Ryzyka

| Ryzyko | Co robi Aftory | Co zostaje |
|---|---|---|
| Treść od obcych (np. nazwa) zawiera polecenie dla modelu | Narzędzia tylko czytają, instrukcja każe traktować teksty jako dane, w trybie ukrytym nazw nie ma | Asystent z innymi narzędziami może dać się namówić do czegoś poza Aftory |
| Asystent przekręca odpowiedź | Gotowe zdanie i liczby z reguł, liczba nierozstrzygniętych, link do rekordu | Aftory nie sprawdza, co asystent napisze osobie |
| Klucz wycieka | Jedna ścieżka odczytu, data ważności, odwołanie, wyłączenie dla całej organizacji, audyt | Do odwołania ktoś może pytać w imieniu osoby |

## 8. Testy

- T-MCP-01 do T-MCP-04: `tests/IntegrationTests/AssistantTests.cs`; T-MCP-05: `tests/UnitTests/McpServerTests.cs`.
- `ProductPermissionLeakTests.An_assistant_learns_nothing_of_a_hidden_product`, `RouteSecurityTests.A_key_for_an_assistant_reaches_one_route_and_nobody_else_reaches_that_one`.
- Ekran: `src/Web/src/pages/AiAssistant.test.tsx`.
- Ręcznie, 2026-12-29, na danych wymyślonej firmy: Claude Code 2.1.358 łączy się poleceniem z ekranu (`Connected`), a klient z oficjalnego SDK (`@modelcontextprotocol/sdk` 1.32.3) czyta listę narzędzi i siedem odpowiedzi.

- Windows, 2026-12-29 (PSCP-170), wymyślone dane w osobnej organizacji: Claude Code 2.1.358 łączy się i widzi dziewięć narzędzi. Odpowiedzi narzędzi odczytane osobno. Wyszły dwa braki, oba poprawione: „co najpilniejsze” pomijało klienta z podatną wersją bez alertu i kampanii, a wyszukiwanie nie znajdowało „Świerk” po wpisaniu „swierk”. Gdy żadne wydanie nie jest jeszcze ocenione jako podatne, „co najpilniejsze” mówi, że Aftory tego nie wie, zamiast podawać zero.
- Rozmowa z prawdziwym modelem, 2026-12-29 (PSCP-170): Claude Code 2.1.358, te same wymyślone dane, nazwy ukryte, cztery rozmowy, osiem pytań po polsku. Model sam dobierał narzędzia i użył ośmiu z dziewięciu. Odpowiedzi zgadzały się z wynikami narzędzi: wskazał serwer z podatną wersją, brak pomiaru podał jako „nie wiadomo”, a przy CVE nieznanym Aftory nie odpowiedział „nie”. Odmówił oznaczenia klienta jako naprawionego i wysłania wiadomości. W wynikach narzędzi nie było prawdziwych nazw; model poznał tylko te wpisane w pytaniu. Próba dotyczyła wersji sprzed poprawek PSCP-170.

**Niesprawdzone:** pytanie do modelu o blokady kampanii (`campaign_blockers`), konektor w aplikacji Claude, asystenci innych firm.
