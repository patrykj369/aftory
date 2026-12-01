# 19. Rejestr produktów i wydań (PSCP-010)

[← Usługi platformy](18_PLATFORM_SERVICES.md) · [Model domeny](05_DOMAIN_MODEL.md) · [Kontrakty](../contracts/README.md)

Status: zaimplementowane w PSCP-010, do akceptacji w PR. Spełnia FR-010 i FR-011, test T-REG-01.

## Decyzje

| Temat | Decyzja | Uzasadnienie |
|---|---|---|
| Identyfikator produktu | `externalId` producenta, unikalny w tenancie, niezmienny. Nazwę można zmieniać | Integracje i importy dopasowują po identyfikatorze, nigdy po nazwie (contracts/README) |
| Archiwizacja | Status `archived`, nic nie jest kasowane. Zarchiwizowany produkt nie przyjmuje nowych wydań (409), historia i odczyt działają, reaktywacja przywraca rejestrację. Baza odrzuca `DELETE` i `TRUNCATE` na `products` | FR-010 |
| Tożsamość wydania | `releaseExternalId` unikalny w obrębie produktu. Wydanie i jego artefakty są niezmienne: trigger w bazie odrzuca zmianę kolumn tożsamości, usunięcie i `TRUNCATE` | FR-011, ADR-005. Korekta to nowe wydanie, nie nadpisanie |
| Idempotencja | `manifestDigest` = SHA-256 znormalizowanego manifestu (artefakty po nazwie, MVID w jednej postaci, czas w UTC). Ten sam manifest ponownie → 200 i poprzednie wydanie. Ten sam `releaseExternalId` z inną treścią → 409 i wpis audytu `release.rejected` | FR-011. Kolejność kluczy, kolejność artefaktów i strefa czasowa nie zmieniają tożsamości |
| Ten sam zestaw artefaktów | `artifactSetDigest` (same artefakty) unikalny w obrębie produktu: ten sam build pod drugim identyfikatorem → 409 | Dwa wydania o identycznych plikach uniemożliwiłyby jednoznaczne rozpoznanie wydania na węźle (PSCP-022) |
| Etykieta wersji | Tylko informacja. Nie bierze udziału w żadnej decyzji: dwa buildy „1.4.1” to dwa wydania (b102 i b103 z labu) | T-REG-01, wniosek 3 z PSCP-002 |
| Walidacja manifestu | Serwer stosuje reguły `release-manifest.v1` (te same co kontrakt): nieznane pola odrzucane, czas tylko z przesunięciem strefy, nazwy plików bez ścieżek, duplikat nazwy bez względu na wielkość liter odrzucany. Odpowiedź 400 wskazuje pola (najwyżej 50). Limit treści 2 MiB | AGENTS.md: nie ufamy polom serwerowym z payloadu |
| Spójność tenantów w bazie | Klucze obce przez `(tenant_id, id)`: wydanie nie może wskazać produktu innego tenanta nawet przy błędzie aplikacji | ADR-007, T-SEC-01 |
| Indeksy rozpoznania | `release_artifacts` ma indeksy `(tenant_id, mvid)` i `(tenant_id, digest)` | Pod rozpoznanie wydania z obserwacji runtime (PSCP-022) |
| Uprawnienia | Odczyt: wszystkie role. Tworzenie, zmiana nazwy, archiwizacja i rejestracja wydań: Administrator, Security Manager, Operator | docs/07 §1 |

## Interfejs

Produkty są w nawigacji („Products”): lista z filtrem zarchiwizowanych, karta produktu z listą wydań, rejestracja wydania z pliku manifestu i ustawienia (nazwa, archiwizacja z potwierdzeniem). Karta wydania pokazuje tożsamość i wszystkie artefakty z MVID i SHA-256. UI nie oblicza tożsamości: pokazuje odpowiedź serwera, a przy odrzuceniu manifestu listę pól z błędami.

## Poza zakresem PSCP-010

- Import SBOM (CycloneDX 1.6) i rewizje: PSCP-011.
- Rejestracja wydań przez tożsamość integracji (pipeline): PSCP-020/041; dziś rejestruje użytkownik z rolą zapisu.
- Status wydania (np. wycofane) i polityka wsparcia: PSCP-050 i dalej.
