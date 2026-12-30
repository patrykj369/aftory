# 07. Bezpieczeństwo, prywatność i wymagania niefunkcjonalne

[← Architektura](06_ARCHITECTURE_INTEGRATIONS.md) · [Walidacja →](08_TEST_VALIDATION.md)

PSCP przetwarza wrażliwe informacje o podatnościach i wersjach produktów. Niewłaściwy status może wywołać przedwczesne zakończenie reakcji na problem. Bezpieczeństwo i poprawność decyzji są wymaganiami MVP, nie rozszerzeniem enterprise.

## 1. Role

| Operacja | Admin | Security Manager | Operator | Viewer | Integration |
|---|---|---|---|---|---|
| Członkostwo, polityki, źródła | Tak | Odczyt | Nie | Nie | Nie |
| Produkty, rejestr instalacji | Tak | Tak | Tak | Odczyt | Tylko przyznany ingest |
| Import dowodów i ustaleń | Tak | Tak | Tak | Nie | Zakres tokenu |
| Akceptacja assessment/wyjątku | Nie domyślnie* | Tak | Nie | Nie | Nie |
| Kampanie i plany | Odczyt | Tak | Operacje, bez wyjątków i verified close | Odczyt | Nie |
| Eksport danych | Tak | Tak | Tylko przyznany zakres | Nie domyślnie | Nie |
| Audyt | Tak | Tak (zakres bezpieczeństwa) | Nie | Nie | Nie |

Tabela opisuje zamierzenie sprzed implementacji. Wiążąca jest generowana z kodu macierz dostępu do każdej ścieżki API w [docs/47](47_THREAT_MODEL.md) §7 (decyzja właściciela z 2026-12-09); rozbieżności z tą tabelą: §6.

\* Administrator może otrzymać oddzielną rolę Security Manager, ale nie przez samą funkcję admina. Role addytywne w obrębie tenanta; wszystkie ścieżki sprawdzają zakres. Platform operator (serwis) oddzielny od administratora tenantowego; brak domyślnego wglądu w dane, dostęp awaryjny czasowy i audytowany.

## 2. Model zagrożeń

| Zagrożenie | Minimalna kontrola | Test |
|---|---|---|
| Cross-tenant IDOR/BOLA | Tenant scope w aplikacji, klucze z tenant_id, izolacja zapytań, RLS jako dodatkowa bariera po sprawdzeniu implementacji | T-SEC-01 |
| Podszycie pod integrację | OIDC dla ludzi, poświadczenia per-source z wąskim zakresem, rotacja i revocation; TLS | T-SEC-02 |
| Fałszywy dowód poprawki | Rejestracja źródła, zakres, manifest runtime, reguły aktualności i zatwierdzeń; brak zaufania do self-declared verified | T-EV-02, T-EV-03 |
| Replay i zdarzenia poza kolejnością | Idempotency key, hash, walidacja czasów, kolejności i scope | T-EV-04 |
| Podmiana historii | Append-only zdarzenia na poziomie aplikacji, uprawnienia DB, audyt i kopie; brak twierdzenia o niezmienności kryptograficznej | T-SEC-03 |
| Wycieki SBOM / danych klientów | TLS, szyfrowanie at rest, RBAC, prywatny storage, redakcja logów i eksportu | T-SEC-04 |
| Złośliwy plik/CSV/JSON | Limity, parser bez wykonywania treści, schema validation, bezpieczny eksport CSV (formula injection), HTML escaping | T-SEC-05 |
| SSRF z konektora | Allowlist hostów i protokołów, ograniczenie sieci, blokada nieuzgodnionych adresów/redirectów | T-SEC-06 |
| DoS przez planner i import | Quoty, paginacja, limity czasu i pamięci, rate limit, bounded queue | T-NFR-01 |
| Przejęcie sesji / CSRF | Bezpieczne cookie, HTTPS, SameSite, CSRF protection, walidacja issuer/audience/nonce | T-SEC-07 |
| Zbyt szeroki dostęp do środowiska klienta | Brak remote execution i przechowywania haseł klientów; pomiar inicjowany w istniejących granicach zaufania | T-SEC-08 |
| Fałszywa pewność przez niepełny zakres | Jawna topologia, dowody węzłowe i ważność, unknown/partial, review_required | T-EV-05 |

Przegląd modelu zagrożeń na kodzie, granice zaufania, mapa testów i znaleziska: [docs/47](47_THREAT_MODEL.md) (PSCP-050). Pomiary NFR-03–08, alarmy, kopie i retencja: [docs/48](48_OPERATIONS_RUNBOOK.md) (PSCP-051).

## 3. Wymagania niefunkcjonalne (cele robocze, nie pomiary)

| ID | Wymaganie | Warunek akceptacji |
|---|---|---|
| NFR-01 | Izolacja i najmniejsze uprawnienia | Wszystkie testy tenant isolation i RBAC; import, job, storage, eksport również objęte kontrolą. |
| NFR-02 | Zgodność decyzji z regułami | Zero fałszywych fixed/verified closure w zatwierdzonym zestawie przypadków; brak obietnicy zerowego ryzyka poza testami. |
| NFR-03 | Skala | Test na 5 tenantach, do 500 instalacji/tenant, 1500 węzłów, 50 wydań i 100 tys. zdarzeń/tenant; cele robocze do pomiaru. |
| NFR-04 | Responsywność | P95 typowych list i szczegółów ≤ 2 s w scenariuszu laboratoryjnym 10 równoległych użytkowników; przy dużym imporcie job asynchroniczny. Udokumentować sprzęt i dane. |
| NFR-05 | Planner | Mały problem do 18 akcji: limit 2 s obliczeń lub jawny fallback; większy (do 1000 luk, 500 akcji): wynik heurystyczny docelowo ≤ 5 s, bez blokowania UI. |
| NFR-06 | Aktualność | Nowe zdarzenia przeliczane docelowo ≤ 60 s w typowym obciążeniu; read-time expiry nie zależy od workera. |
| NFR-07 | Odtwarzanie | Robocze RPO ≤ 24 h, RTO ≤ 8 h, po pomiarze odtwarzania; nie gwarancja SLA. Szyfrowane kopie i procedura restore. |
| NFR-08 | Observability | Logi strukturalne, correlation ID, metryki queue lag, ingest failures, last sync, evaluation duration, planner timeout; alarm i runbook. |
| NFR-09 | Dostępność UX | Nawigacja klawiaturą, czytelne etykiety, kontrast, brak statusów wyłącznie kolorem; test podstawowych przepływów. |
| NFR-10 | Portability | Uruchomienie w udokumentowanym Docker Compose, brak dostawcy cloud w domenie. |
| NFR-11 | Utrzymanie | Powtarzalne testy automatyczne uruchamiane lokalnie, sprawdzone migracje uruchamiane w kontrolowany sposób, opis konfiguracji i API, release notes, SBOM własnego produktu. Dowody kontroli w PR; brak zależności od GitHub Actions/CI/CD projektu na początkowym etapie. |
| NFR-12 | Powtarzalność analiz M6 (planowane) | Wpływ znanego problemu, ścieżka i porównanie strategii dają ten sam wynik i skrót dla tych samych danych, niezależnie od kolejności rekordów i strefy czasowej; bez LLM i bez sieci. |
| NFR-13 | Skala analiz M6 (planowane) | 500 instalacji, 1500 węzłów, 50 wydań, 20 składników, 8 strategii: odczyt p95 ≤ 2 s; przekroczenie limitu jawne, nic nie jest pomijane po cichu. |

## 4. Minimalizacja danych i retencja

Nie zbierać haseł, kluczy klientów, pełnych list procesów, adresów IP ani pełnych konfiguracji hostów, jeśli do identyfikacji wydania nie są konieczne. Pseudonimy i identyfikatory referencyjne dla klientów i węzłów. Wymagać podstawy i zgody organizacyjnej na źródło, zakres i przekazanie informacji; przed wdrożeniem uzgodnić role stron, umowę, hosting, eksport, retencję i obsługę incydentów. Propozycja domyślna do uzgodnienia: surowe payloady 90 dni, zdarzenia i audyt 12 miesięcy, kopie 30 dni; zależności dowodowe muszą pozostać wyjaśnialne lub wynik oznaczony do review. Retencja i usunięcie danych obejmują backup zgodnie z jego cyklem. Nie używać danych pracodawcy ani jego klientów bez zgód i oceny praw IP.

## 5. Warunki pierwszego wydania

Przegląd threat model, testy izolacji i negatywne testy evidence, brak niezaakceptowanych krytycznych luk, test odtworzenia, zatwierdzony zakres danych i źródeł, procedura zgłoszeń bezpieczeństwa i kontakt z operatorem. Nie deklarować certyfikacji CRA lub zgodności z normami. Wymagania regulacyjne dla PSCP jako produktu wymagają odrębnej oceny prawnej.

## 6. Collector SDK i self-hosting: dodatkowe wymagania

Threat model rozszerzyć o podszywanie się pod węzeł, replay, przejęte credential, fałszywy manifest, wyciek przez logi, błędny opt-in i przeciążenie procesu klienta. Scoped token/identyfikacja źródła, rotacja i revocation, TLS, ograniczony payload, idempotencja, walidacja czasu i jawny brak niezależnej atestacji. SDK nie wykonuje poleceń, nie otwiera portu przychodzącego, nie blokuje pracy aplikacji w przypadku awarii sieci; testy przy braku backendu i z ograniczoną pamięcią. OIDC/RBAC, kontrola danych, kopie, aktualizacja, odtworzenie i izolacja obowiązują również przy self-hostingu. Nie obniżać bezpieczeństwa w edycji Community.

## 7. AI & LLM Integration — dodatkowa bramka P0 (ADR-028)

[docs/67 §4](67_AI_LLM_INTEGRATION.md) i FR-088–100 są rozszerzeniem, nie zastąpieniem istniejących zasad. Dodatkowe kontrole i testy:

| ID | Zagrożenie / wymaganie | Kryterium / test |
|---|---|---|
| NFR-AI-01 | Cross-tenant/RBAC i nieautoryzowane działania | Scope przy odczycie, jobie i odpowiedzi, niezależna weryfikacja uprawnień po zmianie; model bez zapisu domeny i narzędzi wykonawczych (T-AI-01/04/09). |
| NFR-AI-02 | Eksfiltracja, SSRF, sekrety i niejawny fallback cloud | Lokalny tryb bez cloud, Disabled bez ruchu, allowlist instancji + zgoda tenanta/celu, redakcja, brak sekretów i surowych danych w logach; test realnego celu i odrzucenia redirect/DNS rebinding (T-AI-02/05/06). |
| NFR-AI-03 | Prompt injection, halucynacje i fałszywy dowód | Niezaufany input/output, ograniczony kontekst, bezpieczny rendering, schema i link validation, unknown, żadnego automatycznego statusu, zgody ani wysyłki, porównanie deterministycznego baseline (T-AI-04/07/08/09). |
| NFR-AI-04 | Brak modelu, DoS lub koszt | Osobne limity puli, timeout/cancellation/retry/circuit breaker, jawne zużycie, brak wpływu na bieżącą pracę core/alertów, test obciążenia i degradacji (T-AI-03/10). |
| NFR-AI-05 | Audyt i retencja | Metadane, model/profil/polityka i źródła, ślad użycia szkicu bez pełnego promptu/wyjścia/sekretu w logach; kontrola retencji i usuwania kopii pomocniczych bez kasowania wymaganej historii (T-AI-01/06/08/09). |

Warunkiem użycia AI na danych organizacji jest akceptacja PSCP-095 z aktualizacją docs/47 (model i macierz RBAC), docs/48/49 (runbook, konfiguracja, opt-out, backup/retencja), testami lokalnymi i aktualną dokumentacją. Funkcje bez AI działają nadal. Ochrona nie jest gwarancją bezbłędności LLM ani deklaracją zgodności prawnej.

## 8. Planowane obszary M6: dodatkowe kontrole (niezaimplementowane)

Dotyczy [docs/114](114_KNOWN_ISSUES.md), [docs/115](115_UPGRADE_INTELLIGENCE.md) i [docs/116](116_PATCH_STRATEGY.md). Przegląd modelu zagrożeń w docs/47 i macierz tras są uzupełniane w PR każdego zadania.

| Zagrożenie | Kontrola |
|---|---|
| Lista starych baz i systemów klientów ułatwia atak | Tylko klucz składnika i wersja; bez hostów, adresów i konfiguracji; eksport w audycie; brak w webhookach |
| Fakt o środowisku podany przez obce źródło | Osobny rodzaj i zakres źródła, kwarantanna, odwołanie zaufania działa od razu przy odczycie |
| Dane ręczne udają dowód | Klasa danych przy każdym wyniku; tylko potwierdzone wyłączają instalację z zakresu znanego problemu |
| Ujawnienie klientowi treści wewnętrznej | Wpływ biznesowy, odnośniki, szacunki i liczba innych klientów nigdy nie wychodzą; widok klienta dopiero po wysłanym komunikacie |
| Wyciek przez produkt zależny albo problem powiązany | Osoba ograniczona do produktów widzi tylko, że coś jest poza jej zakresem |
