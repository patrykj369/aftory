<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 56. Tokeny API użytkowników (PSCP-087)

[← Powiadomienia webhook](55_WEBHOOKS.md) · [Tożsamość i tenant](17_IDENTITY_TENANCY.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Decyzje](16_DECISION_RECORD.md) · [Raporty skanerów →](57_SCANNER_REPORTS.md)

Status: zaimplementowane w PSCP-087, PR #59 (merge 3884334, 2026-12-14).

- **AC PSCP-087:** zakres (§2), wygasanie (§1), odwołanie (§4), audyt każdego użycia (§5), trasy w macierzy docs/47 §7 (kolumna „Token API”, generowana z kodu).
- **Na start tylko odczyt.** Zapis przez token, tokeny serwisowe bez osoby i zawężanie tokenu do wybranych ścieżek to osobne decyzje.

## 1. Token

- Format `aft_pat_` + 256 losowych bitów (base64url), razem 51 znaków. Pokazywany raz, w odpowiedzi, która go wydaje. W bazie (`api_tokens`, RLS jak każda tabela organizacji) tylko SHA-256 i prefiks (`aft_pat_` i cztery kolejne znaki), żeby właściciel odróżnił tokeny.
- Wydaje go każdy członek, dla siebie, w organizacji wybranej w aplikacji (Ustawienia → Tokeny API albo `POST /api/v1/api-tokens`). Token należy do jednej organizacji, także gdy właściciel jest członkiem kilku.
- Zawsze wygasa: 7, 30, 90, 180 albo 365 dni, domyślnie 90. Tokenu bez daty ważności nie ma.
- Do 10 aktywnych tokenów na osobę w organizacji (409 przy próbie wydania kolejnego).
- Zarządzanie tokenami (lista, wydanie, odwołanie) wymaga zalogowanej osoby: token nie wydaje tokenów.

## 2. Zakres

Są dwa zakresy. `read` jest opisany tutaj. `assistant` (PSCP-168) otwiera tylko `POST /api/v1/mcp` i wydaje się go, gdy administrator włączył dostęp asystentów AI: [docs/111](111_AI_ASSISTANT_MCP.md). Dla `read` żądanie z `Authorization: Bearer aft_pat_…`:

1. Osobny schemat uwierzytelnienia. Token źródła (`aft_src_`) nigdy do niego nie trafia, a token osobisty na ścieżkach integracji dostaje 401 jak każdy obcy bearer.
2. Strażnik przed endpointem przepuszcza tylko ścieżki **GET organizacji** (z kontrolą roli), bez ścieżek oznaczonych jako tylko dla sesji (tokeny). Wszystko inne, także `GET /api/v1/me`, CSRF i zapisy, kończy się 403 i wpisem `access.denied` z powodem `api_token_read_only`. Lista ścieżek dostępnych dla tokenu to kolumna „Token API” w docs/47 §7.
3. Organizacja wynika z tokenu. Nagłówek `X-Aftory-Tenant` nie jest potrzebny; wskazanie innej organizacji daje 404, jak organizacja, której nie ma.
4. Role to **bieżące** role właściciela w tej organizacji, czytane z członkostwa przy każdym żądaniu (jak dla sesji). Token Viewera czyta to, co Viewer; token administratora nie daje zapisu. Zmiana roli działa od razu.

## 3. Użycie

```
curl -H "Authorization: Bearer aft_pat_…" -H "Accept: application/json" https://aftory.example/api/v1/products
```

Eksporty (CSV ekspozycji, raporty kampanii i floty, pakiety dowodów) są GET, więc token je pobiera, z audytem jak przy sesji. Kontrakt: `apiToken` w `contracts/openapi/aftory-api.v1.yaml` (draft.37).

## 4. Odwołanie

- Właściciel odwołuje swój token, administrator każdy token organizacji (`POST /api/v1/api-tokens/{id}/revoke`). Dla innych cudzy token nie istnieje (404). Odwołanie działa od następnego żądania.
- Odwołanie członkostwa przez administratora albo przez mapowanie grup z IdP (PSCP-080) odwołuje tokeny tej osoby w tej organizacji (`membership_revoked`). Ponowne zaproszenie ich nie przywraca.
- Administrator widzi wszystkie tokeny organizacji z właścicielem, datą wygaśnięcia i ostatnim użyciem (`GET /api/v1/api-tokens?all=true`).

## 5. Audyt

| Zdarzenie | Kiedy |
|---|---|
| `api_token.created` | Wydanie: nazwa, prefiks, zakres, data wygaśnięcia |
| `api_token.used` | **Każde** wpuszczone żądanie: metoda i wzorzec ścieżki (bez parametrów zapytania) |
| `access.denied` | Token na ścieżce zapisu albo sesji (`api_token_read_only`), rola spoza zestawu ścieżki (`missing_role`, jak dla sesji) |
| `api_token.denied` | Token odwołany albo wygasły (w organizacji tokenu), nieznany albo źle zbudowany (bez organizacji). Pierwsze 10 odmów jednego rodzaju (powód i token) w 10 minut to osobne wpisy, dalsze są liczone i trafiają do jednego wpisu z `more` i `since` (PSCP-171) |
| `api_token.revoked` | Odwołanie: przez właściciela, administratora albo z członkostwem |

Sam token nie trafia do audytu, logów ani odpowiedzi poza wydaniem (T-SEC-04 w `CrossTenantSweepTests` szuka go we wszystkich wierszach i logach). `last_used_at` aktualizowane najwyżej raz na minutę; pełną historię ma audyt.

## 6. Testy

- `tests/IntegrationTests/ApiTokenTests.cs`: odczyt z rolami właściciela, odmowa zapisu, ścieżek administratora i sesji, kolejność wpisów audytu, jedna organizacja, odwołany, wygasły, nieznany i zepsuty token (401 z `WWW-Authenticate: Bearer`), odwołanie z członkostwem i brak powrotu po ponownym zaproszeniu, walidacja nazwy, czasu, zakresu, limit 10.
- `RouteSecurityTests.A_personal_api_token_reads_and_nothing_else`: token administratora na **każdej** ścieżce: poza kolumną „Token API” 403 (ludzie) albo 401 (źródła), na ścieżkach z kolumny nigdy 401/403.
- `CrossTenantSweepTests`: odwołanie tokenu innej organizacji = 404, token w żadnym logu ani wierszu.
- `tests/UnitTests/ApiTokenRulesTests.cs`: format, hash, odróżnienie od tokenu źródła, czasy życia.
- `src/Web/src/pages/ApiTokens.test.tsx`: lista bez tokenu, wydanie i jednorazowe pokazanie, odwołanie z potwierdzeniem, widok administratora, limit, PL.
