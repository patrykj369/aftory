# 47. Threat model i przegląd bezpieczeństwa (PSCP-050)

[← E2E na labie](46_LAB_E2E.md) · [Bezpieczeństwo i NFR](07_SECURITY_NFR.md) · [Testy T-SEC](08_TEST_VALIDATION.md) · [Tożsamość i tenant](17_IDENTITY_TENANCY.md) · [Usługi platformy](18_PLATFORM_SERVICES.md) · [Źródła](25_EVIDENCE_SOURCES.md) · [Runbook i skala →](48_OPERATIONS_RUNBOOK.md)

Status: przegląd wykonany w PSCP-050 na kodzie z `main` po PSCP-044, do akceptacji w PR. Spełnia:

- **T-SEC-01–08** (docs/08): każdy test ma tu wskazany plik, a testy przekrojowe idą po **wszystkich** ścieżkach API, nie po wybranych przykładach.
- **AC PSCP-050:** brak krytycznych luk. Dwie znalezione słabości poprawiono w tym zadaniu (§5). Dwie sprawy ról rozstrzygnął właściciel 2026-12-09 (§6).
- **Przegląd wszystkich ścieżek:** macierz dostępu (§7) i inwentarz blokad historii (§8) są generowane z działającej aplikacji i z bazy. Test pada, gdy kod i ten dokument się rozjadą, więc każda nowa ścieżka albo tabela bez blokady wyjdzie w review.

## 1. Co chronimy

| Zasób | Dlaczego |
|---|---|
| Dane o podatnościach, SBOM, ustalenia i ekspozycja klientów | Ujawnienie mówi atakującemu, który klient ma niezałatany komponent. |
| Dowody runtime i historia (obserwacje, oceny, audyt, raporty) | Podmiana historii daje fałszywe „naprawione” albo zaciera, kto o czym wiedział. |
| Poświadczenia źródeł, osobiste tokeny API, klucze linków klienta i token portalu klienta, klucz Dependency-Track, token Jira, zaproszenia, sesje | Pozwalają podszyć się pod integrację albo użytkownika. |
| Granica organizacji (tenant) | Jedna instancja obsługuje wiele organizacji. Wyciek między nimi to najpoważniejsza klasa błędu. |

## 2. Granice zaufania

1. **Przeglądarka → API.** Cookie `__Host-aftory` (BFF), CSRF dla każdej metody zmieniającej stan, rola sprawdzana na serwerze przy każdej ścieżce. UI tylko ukrywa przyciski, nie decyduje (docs/17).
1a. **Skrypt z osobistym tokenem API → API** (PSCP-087). `Authorization: Bearer aft_pat_…`, przechowywany jako hash, zawsze z datą wygaśnięcia (do 365 dni). Tylko odczyt: tylko ścieżki GET organizacji (kolumna „Token API” w §7), nigdy zarządzanie tokenami ani ścieżki sesji. Działa z bieżącymi rolami właściciela w jednej organizacji; odwołanie członkostwa odwołuje jego tokeny na stałe. Każde użycie i każda odmowa w audycie (docs/56).
1b. **Asystent AI osoby → API** (PSCP-168). Token o zakresie `assistant`, tylko `POST /api/v1/mcp`, tylko gdy administrator to włączył. Odpowiedź opuszcza granicę zaufania Aftory i trafia do dostawcy asystenta (docs/111).
2. **Źródło (CI/CD, Collector SDK, emitter) → API.** Token Bearer per źródło, przechowywany jako hash, z zakresem instalacji lub węzłów i listą dozwolonych rodzajów zdarzeń. `tenant_id`, `source_id`, `verified` i czasy z treści nie są brane na wiarę (docs/25, docs/26). Źródło z rodzajem `installed-base` (PSCP-064) wysyła pliki bazy instalacji; trafiają one do podglądu, który zatwierdza osoba, chyba że Administrator włączył automatyczne zatwierdzanie podglądów bez błędów (docs/62).
3. **API i worker → Dependency-Track, Jira i webhooki.** Jedyne połączenia wychodzące. Dependency-Track: adres z listy dozwolonych, bez przekierowań, klucz zaszyfrowany i nigdy nie zwracany (docs/37). Jira (PSCP-063): adres z listy operatora `Jira:AllowedBaseUrls` (domyślnie pusta), bez przekierowań, token zaszyfrowany i nigdy nie zwracany; do Jira trafia tylko to, o co poprosi osoba (utworzenie zgłoszenia: identyfikator podatności, tytuł zadania, produkt, identyfikator instalacji, bez nazwy klienta), a odpowiedź Jira jest tylko wyświetlana i nie zmienia stanu (docs/61). Webhooki (PSCP-086): tylko z workera, host i port z listy operatora (`AFTORY_WEBHOOK_HOSTS`, domyślnie pusta), https, bez przekierowań, adres i klucz podpisu zaszyfrowane, treść bez nazw i identyfikatorów podatności (docs/55). AI (PSCP-093–095): tylko z workera; adaptery operatora w sieciach z `AFTORY_AI_LOCAL_NETWORKS`, usługi organizacji tylko pod adresami z `AFTORY_AI_EXTERNAL_ENDPOINT_*`, https, adres publiczny po DNS, bez przekierowań i proxy; klucz organizacji zaszyfrowany, odszyfrowany tylko na czas zadania i nigdy nie zwracany; do usługi zewnętrznej trafiają tylko pola kategorii, na które Administrator się zgodził, po redakcji; odpowiedź walidowana i niczego nie zmienia (docs/71–73). Advisory (PSCP-090): tylko z workera, GET całych plików publicznych (OSV, NVD, MSRC, KEV) z hostów z `AFTORY_ADVISORY_HOSTS`, https, bez przekierowań i bez nazwy organizacji, produktu, składnika czy CVE w żądaniu; treść niezaufana, z limitami rozmiaru i sumą kontrolną NVD (docs/68 §4). Licencja (PSCP-113): tylko z workera, raz na dobę, na jeden adres HTTPS zapisany w wydaniu (dziś pusty, więc nic nie wychodzi), tylko numer licencji; odpowiedź działa wyłącznie jako klucz podpisany przez właściciela (docs/91 §4).
4. **Aplikacja → PostgreSQL i storage dokumentów.** Filtr tenanta w aplikacji (fail closed), klucze z `tenant_id`, wyzwalacze odrzucające zmianę historii, pliki adresowane SHA-256 w katalogu organizacji (docs/18). Od PSCP-059 druga bariera w bazie: RLS na każdej tabeli z `tenant_id`, API i worker na rolach `aftory_api` / `aftory_worker`, które nie omijają polityk, klucze data protection zaszyfrowane sekretem spoza bazy (docs/17 §2a).
2a. **Członek wgrywający podpisany raport offline → API** (PSCP-062). Sesja Administratora, Security Managera lub Operatora; o tym, w imieniu którego źródła raport mówi, decyduje klucz publiczny zarejestrowany przez Administratora, a nie wgrywający. Podpis ECDSA P-256 jest sprawdzany przed parsowaniem zdarzenia; klucz prywatny nigdy nie trafia do Aftory (docs/60).
1b. **Osoba bez konta → formularz zgłoszeń podatności** (PSCP-099). Jedyne miejsce, w którym ktoś nieuwierzytelniony zapisuje dane. Domyślnie nie istnieje: musi go dopuścić operator (`AFTORY_PUBLIC_REPORT_FORM`) i włączyć Administrator. Organizację wskazuje losowy klucz w adresie, a nie treść żądania; poza nią formularz niczego nie czyta. Bez cookie, więc bez CSRF; z limitami, bez załączników. Zgłoszenie jest niezaufanym tekstem i samo niczego nie zmienia: ustalenie powstaje dopiero po decyzji osoby (docs/81).
1c. **Worker → portal klienta → klient organizacji** (PSCP-103). Połączenie tylko wychodzące, na jeden adres ustawiony przez operatora; bez portalu nie istnieje. Portal stoi w internecie i jest traktowany jak obcy: dostaje szyfrogram, losowe miejsce i datę końca, a jego odpowiedzi (liczba otwarć, czas) są wskazówką w dopuszczalnym zakresie, nie dowodem. Klient łączy się wyłącznie z portalem. RLS oddziela organizacje, ale nie klientów jednej organizacji, dlatego każde zapytanie widoku zaczyna się od klienta z linku (docs/84).
5. **Infrastruktura klienta.** Aftory nie ma do niej wejścia. Pomiar uruchamia operator klienta (docs/39), SDK tylko wysyła (docs/41).

## 3. Zagrożenia (STRIDE) i kontrole

| Zagrożenie | Kontrola w kodzie | Test |
|---|---|---|
| **S:** podszycie pod użytkownika lub przejęcie sesji | OIDC, cookie HttpOnly/Secure/SameSite, CSRF synchronizer token, limit sesji 12 h | `SessionSecurityTests`, `RouteSecurityTests` (każda ścieżka zapisu bez CSRF = 403) |
| **S:** zgadywanie hasła do konta w Aftory (PSCP-155) | Najmniej 15 znaków i odmowa haseł oczywistych; od 5. błędu z rzędu przerwa 1–15 min, po 100 konto wymaga nowego hasła; limit prób na adres; licznik i blokada w jednym zapisie, więc równoległe próby się nie prześlizną | `LocalAccountTests`, `LocalAccountRulesTests` |
| **I:** sprawdzanie, kto ma konto | Ta sama odpowiedź i ten sam koszt obliczeń dla nieznanego loginu i złego hasła; zablokowane konto odpowiada tak samo | `LocalAccountTests` |
| **I:** skradziona kopia bazy | PBKDF2-HMAC-SHA256 z 600 000 rund i osobną solą, wynik zaszyfrowany kluczem spoza bazy; tokeny linków tylko jako hash | `LocalAccountTests` |
| **E:** administrator jednej organizacji przejmuje konto osoby z innej organizacji przez link do hasła | Odmowa, gdy osoba należy też do innej organizacji: link wypisuje wtedy tylko operator serwera | `LocalAccountTests` |
| **S:** sesja przejęta przed zmianą hasła | Znacznik hasła w sesji sprawdzany przy każdym żądaniu: nowe hasło kończy pozostałe sesje | `LocalAccountTests` |
| **S:** logowanie domenowe: puste hasło jako anonimowe, podstawiony kontroler, znaki zmieniające zapytanie LDAP (PSCP-156) | Puste hasło odrzucane przed wysłaniem; tylko LDAPS ze sprawdzonym certyfikatem; filtry pisane binarnie, bez tekstu do wstrzyknięcia; kto się zalogował, mówi kontroler, a nie wpisany login | `DomainAccountTests` |
| **D:** blokowanie kont Windows przez zgadywanie w Aftory (PSCP-156) | Najwyżej 4 próby na login w 15 minut. Dwa loginy jednej osoby (krótki i z adresem) liczą się razem, gdy domena raz pokaże, że to ta sama osoba; do tego czasu razem najwyżej 8, mniej niż typowe 10. Potem domena nie jest pytana | `DomainAccountTests`, `DomainRulesTests` |
| **E:** przejęcie konta przez połączenie z cudzym kontem domenowym albo przekazaną nazwę (PSCP-156) | Połączenie wymaga obu haseł; tożsamością jest `objectGUID`; bez łączenia po adresie e-mail; konto domenowe z członkostwem nie da się przejąć | `DomainAccountTests` |
| **I/S:** link z zaproszeniem albo do hasła w cudzej skrzynce (PSCP-158) | Jeden link, jedno użycie, termin; nowy link unieważnia poprzedni, wycofanie kończy zaproszenie; token tylko w odpowiedzi i w wiadomości, w bazie SHA-256; wysyłka w audycie. **Zostaje:** kto czyta skrzynkę osoby przed nią, ten może użyć linku | `InvitedPeopleTests` |
| **I:** dane zaproszonej osoby (PSCP-159) | `/auth/invitation` pokazuje je tylko posiadaczowi tokenu (256 bitów), z limitem na adres i jedną odpowiedzią na każdy zły token; po przyjęciu i wycofaniu znikają z zaproszenia | `InvitedPeopleTests`, `RouteSecurityTests` |
| **I:** hasło skrzynki (PSCP-158) | Zaszyfrowane kluczem data protection, nigdy w odpowiedzi ani w audycie; idzie tylko przez STARTTLS ze sprawdzonym certyfikatem; zmiana serwera, portu albo użytkownika wymaga wpisania go ponownie, więc nie da się go wyprowadzić na inny serwer | `InvitedPeopleTests`, `MailRulesTests` |
| **I:** badanie sieci serwera adresem skrzynki (PSCP-158) | Tylko administrator, tylko porty 587, 25 i 2525, lista `AFTORY_MAIL_ALLOWED_HOSTS`, próby w audycie. **Zostaje:** przy pustej liście widać, które adresy odpowiadają na tych portach | `MailRulesTests` |
| **I/E:** członek ograniczony do wybranych produktów dociera do innego przez listę, wyszukiwarkę, raport, eksport, asystenta AI, powiadomienie albo token API (PSCP-149) | Zakres czytany przy każdym żądaniu, ten sam w filtrze EF i w RLS (polityka RESTRICTIVE); każda tabela opisana; ścieżki całej organizacji zamknięte domyślnie; cudzy rekord = 404 jak nieistniejący; odbiorca spoza produktu pomijany. **Zostaje:** 409 przy zajętym identyfikatorze i nazwy zespołów, osób i reguł ([docs/104](104_PRODUCT_PERMISSIONS.md) §6) | `ProductPermissionLeakTests`, `ProductPermissionTests`, `AlertTests`, `RouteSecurityTests` |
| **S/E:** osobisty token API użyty do zapisu, w innej organizacji, po odwołaniu lub wygaśnięciu | Osobny schemat uwierzytelnienia tylko dla `aft_pat_`, strażnik przed endpointem (tylko GET organizacji), organizacja z tokenu, role z członkostwa przy każdym żądaniu, odwołanie razem z członkostwem, audyt każdego użycia | `ApiTokenTests`, `RouteSecurityTests` (token na każdej ścieżce: zapis i sesja = 403, źródła = 401), `ApiTokenRulesTests` |
| **I/E:** asystent AI firmy czyta za dużo, dane wychodzą bez wiedzy administratora, klucz asystenta użyty gdzie indziej, polecenie ukryte w nazwie | Domyślnie wyłączone, włącza administrator; osobny zakres tokenu na jedną ścieżkę; zamknięta lista pytań tylko do odczytu; role, produkty i RLS osoby; nazwy jako kody; limit na minutę, kontrola `Origin`, audyt każdego pytania (docs/111) | `AssistantTests`, `McpServerTests`, `ProductPermissionLeakTests`, `RouteSecurityTests` |
| **S:** podszycie pod źródło, token cofnięty lub spoza zakresu | Token per źródło (hash), zakres, aktywacja, cofnięcie, audyt odmów | `SourceTests`, `IngestTests`, `RouteSecurityTests` (token źródła na ścieżkach ludzi = 401 i odwrotnie) |
| **S/T:** podrobiony, zmieniony lub powtórzony raport offline; przejęty klucz | Podpis nad id klucza i bajtami zdarzenia, klucze per źródło, odmowa przed parsowaniem, idempotencja `eventId`, unieważnienie odbiera dowód wstecz, polityka domyślnie nie liczy raportów offline | `OfflineReportTests`, `OfflineSigningTests`, test kontraktowy koperty |
| **T:** podmiana dowodów, ocen, audytu | Append-only w aplikacji i wyzwalacze w bazie na tabelach z §8, także na bezpośredni SQL | `AuditTests`, `AppendOnlyInventoryTests` (§8, TRUNCATE na każdej tabeli) |
| **D:** zapychanie audytu żądaniami bez ważnego tokenu (PSCP-171) | Pierwsze 10 odmów jednego rodzaju (powód i token) w 10 minut to osobne wpisy, dalsze są liczone i trafiają do jednego wpisu z `more` i `since` (PSCP-171) | `SourceTests` |
| **R:** zaprzeczenie działaniu | Audyt z aktorem, organizacją, obiektem i correlation ID, w tym odmowy CSRF i ingestu | `AuditTests`, `IngestTests` |
| **I:** odczyt danych innej organizacji (IDOR/BOLA) | Tenant z członkostwa, filtr zapytań, 404 jak dla nieistniejącego | `TenantIsolationTests`, `CrossTenantSweepTests` (każda ścieżka z identyfikatorem) |
| **I:** sekrety w logach, w bazie, w eksporcie | Tokeny jako hash, klucz DT i token Jira szyfrowane, brak logowania treści żądań, każde pobranie oryginału w audycie | `CrossTenantSweepTests.Secrets_…`, `DependencyTrackTests`, testy eksportów w modułach |
| **I:** SSRF z konektora albo webhooka | Lista dozwolonych adresów (DT, Jira) i hostów z portem (webhooki) ustalana przez operatora, brak przekierowań, host sprawdzany także przy każdej wysyłce | `DependencyTrackTests` (T-SEC-06), `WebhookTests`, `WebhookRulesTests` |
| **I:** SSRF przez adapter AI (adres organizacji) | Adres usługi organizacji musi być dokładnie jednym z adresów operatora, tylko https; sprawdzany przy zapisie i przy każdym zadaniu; strażnik połączenia po DNS (publiczny dla usług zewnętrznych, sieci operatora dla lokalnych), bez przekierowań | `AiPrivacyTests` (T-AI-05), `AiAdapterTests` |
| **I:** wyciek danych organizacji lub sekretów do usługi AI | Lista pól per kategoria, kategorie tylko lokalne (nazwa produktu), zgoda na kategorie per funkcja i wersję, redakcja sekretów, e-maili i prywatnych IP przed wysłaniem, limit tokenów jako warunek; klucz usługi tylko zaszyfrowany | `AiPrivacyTests` (T-AI-02/06), `UnitTests/AiPrivacyTests` |
| **T/E:** model ogłasza stan bezpieczeństwa albo wykonuje działanie | Model nie ma ścieżki zapisu; walidacja odrzuca pola spoza kształtu, linki spoza kontekstu i twierdzenia o rozstrzygniętym stanie (`state_claim`) | `AiGatewayTests` (T-AI-04), `AiPrivacyTests` (T-AI-09), `AiOutputTests` |
| **T/I:** model wymyśla podatność, wersję, liczbę albo poprawkę, powtarza tekst wstrzyknięty w advisory albo dopisuje adresata | Fakty przy alercie liczone regułami i pokazywane bez AI; odpowiedź z identyfikatorem, liczbą, wersją albo e-mailem spoza danych odrzucana; szkic komunikatu bez klientów i kontaktów w kontekście, trafia do komunikatu tylko jako rewizja zapisana przez osobę, dalej akceptacja i osobna wysyłka (docs/74) | `AdvisoryAssistantTests` (T-AI-07/08), `UnitTests/AdvisoryAssistantTests` |
| **I/E:** pytanie o dane jako droga do cudzych rekordów, SQL albo narzędzi (PSCP-097) | Stały katalog pytań z zamkniętą listą pól; odczyt w sesji osoby z filtrem organizacji i RLS, cudzy rekord = 404; worker sprawdza rolę i buduje kontekst ponownie przed wywołaniem, odczyt odpowiedzi też; model dostaje do 12 wierszy wybranych przez Aftory i nie ma narzędzi; tylko lokalny adapter; pytanie osoby nie trafia do audytu ani logów | `DataAssistantTests` (T-AI-01/04/06), `CrossTenantSweepTests` |
| **T/I:** tekst AI w raportowaniu udaje fakt, zgodność z prawem albo wykonane działanie (PSCP-098) | Podsumowanie, kroki i materiał CRA liczą reguły i widać je bez AI; model dostaje gotowe zdania, cytuje tylko podane elementy, a zmyślona liczba, krok, deklaracja zgodności, bezpieczeństwa lub działania odrzuca tekst; nazwy nie wychodzą na zewnątrz, szkic CRA tylko lokalnie; tekst nie trafia do raportu ani sprawy (docs/76); zdanie z prawdziwymi liczbami może je źle łączyć, więc stoi obok faktów z reguł i przegląda je człowiek | `ReportingAiTests` (T-AI-01/06–09), `ReportingTests` |
| **T:** odpowiedź ukrywa nierozstrzygnięte („wszystko naprawione”) | Wynik `none` tylko przy rozstrzygniętym całym zakresie; liczby zawsze z reguł, obok opisu; `coverage_claim` odrzuca takie zdanie, dopóki coś jest otwarte | `DataAssistantTests` (T-AI-07), `UnitTests/DataAssistantTests` |
| **D:** złośliwe lub ogromne wejście | Limity rozmiaru per ścieżka importu, głębokość JSON, walidacja schematów, rate limit ingestu, joby asynchroniczne | `MaliciousInputTests` (każda ścieżka zapisu), testy importów |
| **D:** zalanie formularza zgłoszeniami (PSCP-099) | Limit na adres (IPv6 po /64) i na organizację (dziennie i nierozstrzygnięte), 64 KiB na żądanie, `submissionId` bez duplikatów, zmiana adresu i dwa wyłączniki. Limit na adres jest w pamięci jednej instancji; atak z wielu adresów wyczerpie limit organizacji, a wtedy zostają pozostałe kontakty | `VulnerabilityReportTests` |
| **I:** zgadywanie formularzy lub organizacji | Klucz 128 bitów, ta sama odpowiedź 404 dla złego, starego i wyłączonego, limit otwarć; po trafnym adresie widać tylko to, co organizacja i tak publikuje | `VulnerabilityReportTests`, `PublicFormOffTests` |
| **T/E:** skrypt, ukryte znaki albo polecenie w treści zgłoszenia | Usunięte znaki sterujące i odwracające kierunek, treść wyświetlana jako tekst, CSP bez skryptów inline, uwaga przy treści; zgłoszenie nie trafia do AI | `VulnerabilityReportTests`, `IntakeTests`, `VulnerabilityReports.test.tsx` |
| **I:** wyciek treści zgłoszenia lub danych osoby zgłaszającej | Tylko Administrator i Security Manager, bez tokenów API; kontakt w osobnej tabeli, możliwy do usunięcia; audyt, logi i webhooki bez treści i danych; adres IP nie jest zapisywany przy zgłoszeniu | `VulnerabilityReportTests`, `RouteSecurityTests` |
| **I:** dane klienta w publicznym komunikacie (PSCP-100) | Tekst początkowy bez zdań do klienta; nazwy klientów, kontaktów i instalacji, e-maile i pola szablonu blokują przygotowanie i publikację; uzasadnienia ocen nie wychodzą. Skrótu ani odmienionej nazwy kontrola nie znajdzie, dlatego osoba potwierdza przeczytanie | `PublicAdvisoryTests` (oba projekty) |
| **S/T:** podrobiony lub zmieniony komunikat publiczny (PSCP-100) | Podpis OpenPGP klucza organizacji nad dokładnymi bajtami, tylko klucz publiczny w bazie, zmianę klucza robi Administrator z wpisem w audycie; publikacja liczy dokument ponownie i podaje jego SHA-256; opublikowane wersje niezmienne w bazie | `PublicAdvisoryTests` (oba projekty), `AppendOnlyInventoryTests` |
| **T/E:** plik dodany do dokumentacji technicznej (PSCP-102) | Lista typów bez HTML, SVG, archiwów i makr, sprawdzenie początku pliku, limit 19 MB; pobranie zawsze jako załącznik `application/octet-stream`; nazwy w ZIP budowane przez Aftory, bez ścieżek z zewnątrz; odnośniki nigdy nie są otwierane. Aftory nie skanuje na złośliwe oprogramowanie i mówi to na ekranie i w paczce | `TechnicalFileTests` (oba projekty) |
| **T/R:** paczka dokumentacji zmieniona po utworzeniu (PSCP-102) | Manifest z SHA-256 każdego pliku, sprawdzany w całości przed wydaniem pierwszego bajtu; wersje dokumentów i paczki niezmienne w bazie; utworzenie i pobranie w audycie. Paczka nie ma podpisu, więc suma nie dowodzi autora | `TechnicalFileTests`, `AppendOnlyInventoryTests` |
| **I:** migawka zawiera dane innego klienta albo innej organizacji (PSCP-103) | Klient i organizacja tylko z wiersza linku; pliki tylko dla wersji potwierdzonych u klienta; migawka powstaje w zakresie organizacji linku; inny klucz dla każdego linku | `CustomerViewTests`, `CrossTenantSweepTests` |
| **I:** klient z linkiem dowiaduje się o podatności przed komunikatem (PSCP-103) | Podatność widać dopiero po wysłanym do niego komunikacie albo opublikowanym advisory o jego produkcie; VEX poza tym mówi tylko „nie dotyczy”; uzasadnienia, dowody i szkice nie wychodzą; podgląd dla członków podaje liczbę wstrzymanych ocen | `CustomerViewTests` |
| **S/I:** link przekazany dalej, przechwycony albo zgadywany (PSCP-103) | Klucz (256 bitów) za znakiem `#`, więc nie trafia do żadnego serwera ani logów; miejsce ma 128 losowych bitów; ważność od 7 do 365 dni, odwołanie, koniec przy archiwizacji klienta; limit żądań na adres. Kto ma działający link, ten czyta widok: strona mówi to przy tworzeniu linku, a drugiego składnika nie ma | `CustomerViewTests`, `CustomerPortalTests`, `viewer.test.tsx` |
| **I/T:** przejęty portal klienta (PSCP-103) | Osobny program bez kodu, bazy i adresu Aftory; ma tylko szyfrogramy i token, którym nic w Aftory się nie otworzy; zmieniony szyfrogram się nie otwiera. **Zostaje:** podmieniona strona może poznać klucze linków otwieranych po włamaniu; postępowanie w docs/84 §8 | `CustomerPortalTests`, `SnapshotSealTests` |
| **D/R:** odwołany link nadal działa, bo portal nie odpowiada (PSCP-103) | Stan „odwoływany” aż do potwierdzenia przez sam portal, ponawianie co minutę, przyczyna na ekranie; portal kończy link sam w dniu wygaśnięcia; spóźniona migawka nie otwiera miejsca ponownie | `CustomerViewTests`, `CustomerPortalTests` |
| **I:** plik klienta trafia do kogoś innego (PSCP-103) | Szyfrowany kodem 120-bitowym, pokazanym raz i przekazywanym inną drogą; eksport w audycie z sumą SHA-256. Pliku nie można odwołać i ekran to mówi | `CustomerViewTests`, `viewer.test.tsx` |
| **E:** podniesienie uprawnień przez rolę | Filtr ról na każdej ścieżce, macierz generowana z kodu | `RouteSecurityTests` (każda rola spoza zestawu ścieżki = 403) |
| **E:** wykonanie polecenia u klienta | Brak takiej zdolności: żadnego `Process.Start`, listenera, ładowania kodu w `src`. Jeden wyjątek, ADR-042: `aftory-connect` uruchamia `dotnet`, `node` i `npm` oraz aplikację programisty na jego własnym komputerze, po jego zgodzie; nazwy są stałe w kodzie i nie zależą od Aftory ani od kodu podłączenia | `ProductCapabilityTests`, `CollectorTests`, `MeasureTests`, docs/40 (T-SEC-08) |
| **T/I:** błąd produktu trafia do dokumentów bezpieczeństwa albo do klienta bez decyzji osoby (PSCP-176–181) | Osobne tabele zamiast wpisu w `vulnerabilities`; do klienta idzie tylko treść wysłanego komunikatu, a wpływ biznesowy, odnośniki i notatki nie są częścią szablonu ani widoku | `KnownIssueTests`, `KnownIssueNoticeTests` |
| **T:** dane o środowisku, oświadczenie klienta albo plan udają dowód (PSCP-181, 182, 187) | Osobne tabele, których silnik ekspozycji nie czyta jako obserwacji; klasa danych liczona na odczycie; zawieszone źródło od razu traci głos | `EnvironmentTests`, `KnownIssueNoticeTests`, `UpgradeTests` |
| **I:** nazwa produktu spoza zakresu osoby przez wymagania i powiązania instalacji (PSCP-188) | API podaje tylko liczbę ukrytych wymagań; powiązanie wyłącznie w obrębie jednego klienta; zapis polityki zachowuje ukryte wpisy | `UpgradeTests`, `ProductPermissionLeakTests` |
| **T:** zatwierdzenie strategii na nieaktualnych danych albo dwa razy (PSCP-192) | Skrót danych i poprzednia decyzja w żądaniu, 409 `data_changed` i `decision_changed`; decyzje tylko do dopisywania | `PatchStrategyTests` |
| **D:** droga liczona dla ogromnej bazy albo cyklu przejść (PSCP-185, 186, 189) | Limit 2000 instalacji podany w wyniku, przeszukiwanie bez powtórzeń, najwyżej 8 strategii | `UpgradePathTests`, `UpgradeTests`, `PatchStrategyTests` |

## 4. Mapa testów T-SEC

| Test | Co sprawdza | Plik |
|---|---|---|
| T-SEC-01 | Wszystkie ścieżki: organizacja B ma rekord każdego rodzaju, administrator A wywołuje każdą ścieżkę z parametrem identyfikatorami B. Żadna nie odpowiada 2xx, żadna nie zwraca identyfikatora ani nazwy B, liczba wierszy B w każdej tabeli z `tenant_id` się nie zmienia | `tests/IntegrationTests/CrossTenantSweepTests.cs`, `TenantIsolationTests.cs`, `IdempotencyAndStorageTests.cs` |
| T-SEC-02 | Token spoza zakresu, cofnięty, nieaktywnego źródła; podmieniona tożsamość węzła; sesja na ścieżkach źródeł; osobisty token API: zapis, inna organizacja, odwołany, wygasły, na każdej ścieżce | `SourceTests.cs`, `IngestTests.cs`, `RouteSecurityTests.cs`, `ApiTokenTests.cs` |
| T-SEC-03 | Inwentarz wyzwalaczy z bazy = §8; TRUNCATE odrzucony na każdej chronionej tabeli; UPDATE/DELETE odrzucone dla audytu i dowodów | `AppendOnlyInventoryTests.cs`, `AuditTests.cs`, testy modułów |
| T-SEC-04 | Przejście przez cały produkt z zapisem logów na poziomie Trace: klucz DT, token Jira, token źródła, token zaproszenia, token CSRF, osobisty token API, klucz linku i kod pliku klienta, klucz podpisu, ścieżka adresu webhooka i klucz usługi AI organizacji (`AiPrivacyTests`) nie występują w żadnym wpisie (z wyjątkami i scope’ami) ani w żadnym wierszu żadnej tabeli. Kontrola pozytywna: znacznik zapisany jawnie jest znajdowany | `CrossTenantSweepTests.cs`, `LogCapture.cs` |
| T-SEC-05 | Każda ścieżka zapisu: zepsuty JSON, zagnieżdżenie 5000, złe typy, formularz zamiast JSON, bajty NUL, połowa znaku, pusta treść. Do tego znak zerowy w adresie, puste elementy list i urwany formularz. Żadna odpowiedź 5xx. HTML w nazwach wraca jako tekst JSON z `nosniff`. CSV z formułami i HTML raportów: testy modułów | `MaliciousInputTests.cs`, `CampaignTests.cs`, `FleetTests.cs`, `InstallationImportTests.cs` |
| T-SEC-06 | Adres spoza listy i przekierowanie w konektorze; host, port, schemat i dane logowania spoza zasad w webhooku | `DependencyTrackTests.cs`, `JiraTests.cs`, `WebhookTests.cs`, `tests/UnitTests/WebhookRulesTests.cs` |
| T-SEC-07 | Atrybuty cookie, brak lub cudzy token CSRF, nieaktywne członkostwo, anonim na każdej ścieżce = 401 | `SessionSecurityTests.cs`, `RouteSecurityTests.cs` |
| T-SEC-08 | Statyczny skan `src`, referencje SDK i narzędzia pomiaru, lista ścieżek źródła | `tests/UnitTests/ProductCapabilityTests.cs`, `CollectorTests.cs`, `MeasureTests.cs`, `IntegrationStatusTests.cs` |

Macierz i inwentarz odświeża `AFTORY_WRITE_DOCS=1 dotnet test tests/IntegrationTests --filter "FullyQualifiedName~RouteSecurityTests|FullyQualifiedName~AppendOnlyInventoryTests"`. Zmianę trzeba przejrzeć w diffie, nie przyjmować w ciemno.

## 5. Znalezione i poprawione

| # | Waga | Znalezisko | Poprawka |
|---|---|---|---|
| F1 | Niska | `GET /campaigns/{id}/plans` z kampanią innej organizacji dawał 200 z pustą listą zamiast 404. Danych nie ujawniał, ale potwierdzał mniej niż inne ścieżki | 404, gdy kampanii nie ma w organizacji, jak wszędzie indziej |
| F2 | Niska | `raw_documents` (metadane oryginałów SBOM, raportów i plików instalacji) nie miały blokady w bazie. Aplikacja ich nie zmienia, ale bezpośredni SQL mógł | Migracja `RawDocumentGuard`: UPDATE, DELETE i TRUNCATE odrzucone jak dla innych dowodów |

Krytycznych luk nie znaleziono: brak dostępu między organizacjami, brak ścieżki bez kontroli roli, brak zapisu bez CSRF, brak sekretu w logach i w bazie, brak 5xx na złośliwe wejście.

## 6. Rozbieżności dokumentacji i ograniczenia

- **Macierz z §7 jest wiążąca** (decyzja właściciela, 2026-12-09). Tabela ról w docs/07 §1 opisuje zamierzenie sprzed implementacji. Tam, gdzie się różnią, obowiązuje macierz, np. administrator zamyka kampanie i przyznaje wyjątki (docs/35). Zmiana roli na ścieżce zmienia macierz i wychodzi w review jako diff tego dokumentu.
- **Viewer eksportuje wszystko, do czego ma dostęp** (decyzja właściciela, 2026-12-09): CSV ekspozycji, oryginały SBOM i raportów ustaleń oraz raporty kampanii i floty. Tworzenie raportów i harmonogramów zostaje przy operatorze, Security Managerze i administratorze. Każde pobranie oryginału i raportu trafia do audytu. Przegląd w PSCP-050 proponował ograniczenie eksportu do operatora wzwyż (docs/07 §1: „nie domyślnie”), ale właściciel je odrzucił.
- **Limit treści na zwykłych ścieżkach JSON** to domyślne 30 MB Kestrela, przed nim nginx z limitem 20 MB. Importy mają własne, mniejsze limity. Dystrybucja self-hosted (docs/49) zostawia te same limity.
- **RLS** włączone w PSCP-059 jako druga bariera za filtrem aplikacji (docs/17 §2a). Sekcje ponad tenantami są wyliczone i przypięte testem `CrossTenantInventoryTests`. Cały zestaw testów integracyjnych, w tym przegląd ścieżek tego dokumentu (`RouteSecurityTests`, `CrossTenantSweepTests`), działa na roli `aftory_api`. RLS chroni przed zapomnianym filtrem, nie przed kodem, który świadomie otworzy sekcję ponad tenantami.
- **Retencja przez kompaktowanie** (decyzja właściciela, 2026-12-09, PSCP-051): `observations`, `observation_recognitions` i `node_evaluations` mają funkcję `reject_change_except_compaction`, która przepuszcza DELETE tylko w transakcji z `aftory.retention = 'compaction'`. Ustawia ją wyłącznie kompaktowanie starszych niż 90 dni powtórzeń (docs/48 §4); UPDATE i TRUNCATE są odrzucane zawsze, a każdy przebieg jest w audycie. Zmiany stanu, pierwszy i ostatni element serii oraz wszystko, na co wskazuje ocena albo raport, zostają.
- **Niezmienność historii** to wyzwalacze bazy i brak takich ścieżek w API. Role runtime nie mają `TRUNCATE` ani prawa do DDL (PSCP-059), ale właściciel bazy może wyzwalacze zdjąć. To nie jest niezmienność kryptograficzna i Aftory jej nie obiecuje.
- **`lab/`** (narzędzia laboratorium, w tym uruchamianie procesów aplikacji testowej) jest poza skanem T-SEC-08, bo nie jest częścią produktu.
- **Platform operator** (dostęp serwisowy, docs/07 §1) nie istnieje w kodzie, więc nie ma czego testować. Wejdzie, jeśli taka rola powstanie.

## 7. Macierz dostępu do ścieżek API

Generowana z `EndpointDataSource` działającej aplikacji. „all roles” = każdy aktywny członek organizacji. „sesja, bez tenanta” = zalogowany użytkownik przed wyborem organizacji. „poświadczenie źródła” = token Bearer źródła. „Token API: odczyt” = ścieżka, którą może wywołać osobisty token API (PSCP-087), nadal tylko z rolami właściciela z kolumny „Dostęp”. „Ograniczony do produktów” = co ścieżka daje osobie z takim ograniczeniem (docs/104).

<!-- route-matrix:begin -->
| Metoda | Ścieżka | Dostęp | Ograniczony do produktów | Token API |
|---|---|---|---|---|
| GET | `/api/v1/actions` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/actions` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/actions/{actionId:guid}` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/actions/{actionId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/actions/{actionId:guid}/revisions` | all roles | nie | odczyt |
| GET | `/api/v1/advisory-matches` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/advisory-matches/{matchId:guid}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/advisory-matches/{matchId:guid}/review` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/advisory-matches/{matchId:guid}/revisions/{revision:int}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/advisory-monitoring` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/advisory-monitoring/check` | administrator, security-manager | nie | — |
| GET | `/api/v1/ai/profiles` | administrator | nie | — |
| POST | `/api/v1/ai/profiles` | administrator | nie | — |
| DELETE | `/api/v1/ai/profiles/{profileId:guid}` | administrator | nie | — |
| PUT | `/api/v1/ai/profiles/{profileId:guid}` | administrator | nie | — |
| PUT | `/api/v1/ai/settings` | administrator | nie | — |
| GET | `/api/v1/ai/status` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/ai/tasks` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/ai/tasks` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/ai/tasks/{taskId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/ai/tasks/{taskId:guid}/cancel` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/alert-flows` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/alert-flows` | administrator | nie | — |
| POST | `/api/v1/alert-flows/preview` | administrator | nie | — |
| DELETE | `/api/v1/alert-flows/{flowId:guid}` | administrator | nie | — |
| PUT | `/api/v1/alert-flows/{flowId:guid}` | administrator | nie | — |
| GET | `/api/v1/alert-flows/{flowId:guid}/runs` | administrator, security-manager | nie | odczyt |
| GET | `/api/v1/alert-rules` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/alert-rules` | administrator | nie | — |
| DELETE | `/api/v1/alert-rules/{ruleId:guid}` | administrator | nie | — |
| PUT | `/api/v1/alert-rules/{ruleId:guid}` | administrator | nie | — |
| GET | `/api/v1/alerting` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/alerting/preferences` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/alerting/preferences` | all roles | w swoich produktach | — |
| GET | `/api/v1/api-tokens` | all roles | w swoich produktach | — |
| POST | `/api/v1/api-tokens` | all roles | w swoich produktach | — |
| POST | `/api/v1/api-tokens/{tokenId:guid}/revoke` | all roles | w swoich produktach | — |
| POST | `/api/v1/assessments/{assessmentId:guid}/approve` | security-manager | w swoich produktach | — |
| GET | `/api/v1/assistant-access` | all roles | w swoich produktach | — |
| PUT | `/api/v1/assistant-access` | administrator | nie | — |
| GET | `/api/v1/auth/csrf` | sesja, bez tenanta | — | — |
| POST | `/api/v1/auth/invitation` | anonimowo | — | — |
| GET | `/api/v1/auth/login` | anonimowo | — | — |
| POST | `/api/v1/auth/logout` | anonimowo | — | — |
| GET | `/api/v1/auth/methods` | anonimowo | — | — |
| POST | `/api/v1/auth/password/register` | anonimowo | — | — |
| POST | `/api/v1/auth/password/reset` | anonimowo | — | — |
| POST | `/api/v1/auth/password/sign-in` | anonimowo | — | — |
| POST | `/api/v1/campaign-exceptions/{exceptionId:guid}/revoke` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/campaign-reports/{reportId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/campaign-reports/{reportId:guid}/export` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/campaign-tasks/{taskId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/campaign-tasks/{taskId:guid}/jira-issue` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/campaign-tasks/{taskId:guid}/jira-link` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/campaigns/{campaignId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/campaigns/{campaignId:guid}/close` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/communications` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/communications` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/coverage` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/exceptions` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/jira-links` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/campaigns/{campaignId:guid}/patch-decisions` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/campaigns/{campaignId:guid}/plans` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/plans` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/remediation-advice` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/reopen` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/reports` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/reports` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/scope-history` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/scope/exclude` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/campaigns/{campaignId:guid}/scope/include` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/campaigns/{campaignId:guid}/scope/target` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/campaigns/{campaignId:guid}/status-history` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/campaigns/{campaignId:guid}/tasks` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/connect-tools` | sesja, bez tenanta | — | — |
| GET | `/api/v1/connect-tools/{platform}` | sesja, bez tenanta | — | — |
| GET | `/api/v1/cra-candidates` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/cra-cases` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/cra-cases` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/cra-cases/{caseId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/cra-cases/{caseId:guid}/report-material/{stage}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/cra-cases/{caseId:guid}/steps` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/customer-access-links/{linkId:guid}/revoke` | administrator, security-manager | nie | — |
| DELETE | `/api/v1/customer-contacts/{contactId:guid}` | administrator, security-manager, operator | nie | — |
| PUT | `/api/v1/customer-contacts/{contactId:guid}` | administrator, security-manager, operator | nie | — |
| POST | `/api/v1/customer-contacts/{contactId:guid}/status` | administrator, security-manager, operator | nie | — |
| POST | `/api/v1/customer-contacts/{contactId:guid}/verify` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customer-notice-settings` | administrator, security-manager, operator | w swoich produktach | odczyt |
| PUT | `/api/v1/customer-notice-settings` | administrator | nie | — |
| GET | `/api/v1/customer-notices` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/customer-notices` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/customer-notices/{noticeId:guid}` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/customer-notices/{noticeId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/customer-notices/{noticeId:guid}/approve` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/customer-notices/{noticeId:guid}/cancel` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/customer-notices/{noticeId:guid}/deliveries/{deliveryId:guid}/retry` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/customer-notices/{noticeId:guid}/preview` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/customer-notices/{noticeId:guid}/reject` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/customer-notices/{noticeId:guid}/send` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/customer-notices/{noticeId:guid}/submit` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/customer-scan-replies/{replyId:guid}/document` | all roles | nie | odczyt |
| GET | `/api/v1/customer-scans` | all roles | nie | odczyt |
| POST | `/api/v1/customer-scans` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customer-scans/changes` | all roles | nie | odczyt |
| DELETE | `/api/v1/customer-scans/{scanId:guid}` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customer-scans/{scanId:guid}` | all roles | nie | odczyt |
| PUT | `/api/v1/customer-scans/{scanId:guid}/notes` | administrator, security-manager, operator | nie | — |
| POST | `/api/v1/customer-scans/{scanId:guid}/replies` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/customers` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers/{customerId:guid}` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/customers/{customerId:guid}` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers/{customerId:guid}/access-links` | all roles | nie | odczyt |
| POST | `/api/v1/customers/{customerId:guid}/access-links` | administrator, security-manager | nie | — |
| POST | `/api/v1/customers/{customerId:guid}/archive` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers/{customerId:guid}/customer-view` | all roles | nie | odczyt |
| POST | `/api/v1/customers/{customerId:guid}/customer-view/export` | administrator, security-manager | nie | — |
| GET | `/api/v1/customers/{customerId:guid}/evidence-packs` | all roles | nie | odczyt |
| POST | `/api/v1/customers/{customerId:guid}/evidence-packs` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers/{customerId:guid}/history` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/customers/{customerId:guid}/reactivate` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers/{customerId:guid}/security-contacts` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/customers/{customerId:guid}/security-contacts` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/customers/{customerId:guid}/upgrade-plans` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/customers/{customerId:guid}/upgrade-plans` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/data-questions/{question}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/dependency-track-mappings/{mappingId:guid}/approve` | administrator, security-manager | nie | — |
| POST | `/api/v1/dependency-track-mappings/{mappingId:guid}/retire` | administrator, security-manager | nie | — |
| POST | `/api/v1/dependency-track-mappings/{mappingId:guid}/sync` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/dependency-track-mappings/{mappingId:guid}/syncs` | administrator, security-manager, operator | nie | odczyt |
| GET | `/api/v1/drill` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/drill/components` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/environment-components` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/environment-components` | administrator, security-manager | nie | — |
| GET | `/api/v1/evaluations/{evaluationId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/evidence-packs/{packId:guid}` | all roles | nie | odczyt |
| GET | `/api/v1/evidence-packs/{packId:guid}/export` | all roles | nie | odczyt |
| GET | `/api/v1/evidence-policy` | administrator, security-manager | w swoich produktach | odczyt |
| PUT | `/api/v1/evidence-policy` | administrator | nie | — |
| GET | `/api/v1/evidence/{evidenceId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/exploit-data` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/exploit-data/epss` | administrator | nie | — |
| GET | `/api/v1/exploit-data/imports/{importId:guid}/document` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/exploit-data/kev` | administrator | nie | — |
| GET | `/api/v1/exposures` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/exposures/export` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/finding-imports/{importId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/finding-imports/{importId:guid}/document` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/fleet` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/fleet-report-schedules` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/fleet-report-schedules` | administrator, security-manager, operator | w swoich produktach | — |
| PUT | `/api/v1/fleet-report-schedules/{scheduleId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/fleet-reports` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/fleet-reports` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/fleet-reports/{reportId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/fleet-reports/{reportId:guid}/export` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/gaps` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/ingest/environment` | poświadczenie źródła (Bearer) | — | — |
| POST | `/api/v1/ingest/events` | poświadczenie źródła (Bearer) | — | — |
| POST | `/api/v1/ingest/events/dry-run` | poświadczenie źródła (Bearer) | — | — |
| GET | `/api/v1/installation-imports` | all roles | nie | odczyt |
| POST | `/api/v1/installation-imports` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/installation-imports/templates/{file}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installation-imports/{importId:guid}` | all roles | nie | odczyt |
| POST | `/api/v1/installation-imports/{importId:guid}/commit` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/installations` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/installations` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/installations/{installationId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}/declared-versions` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/installations/{installationId:guid}/decommission` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}/environment` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/installations/{installationId:guid}/environment` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}/exposure` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installations/{installationId:guid}/fleet` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installations/{installationId:guid}/history` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installations/{installationId:guid}/known-issues` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installations/{installationId:guid}/lifecycle` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installations/{installationId:guid}/links` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/installations/{installationId:guid}/links` | administrator, security-manager, operator | w swoich produktach | — |
| DELETE | `/api/v1/installations/{installationId:guid}/links/{linkId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}/node-evidence` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/installations/{installationId:guid}/nodes` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/installations/{installationId:guid}/nodes` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/installations/{installationId:guid}/reinstate` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}/topology-observations` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/installations/{installationId:guid}/topology-observations` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/installations/{installationId:guid}/upgrade-path` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/integration/installed-base` | poświadczenie źródła (Bearer) | — | — |
| GET | `/api/v1/integration/observations/latest` | poświadczenie źródła (Bearer) | — | — |
| POST | `/api/v1/integration/products/{productExternalId}/releases` | poświadczenie źródła (Bearer) | — | — |
| POST | `/api/v1/integration/products/{productExternalId}/releases/{releaseExternalId}/sbom-imports` | poświadczenie źródła (Bearer) | — | — |
| GET | `/api/v1/integration/source` | poświadczenie źródła (Bearer) | — | — |
| GET | `/api/v1/integrations/dependency-track` | administrator, security-manager, operator | nie | odczyt |
| PATCH | `/api/v1/integrations/dependency-track` | administrator | nie | — |
| PUT | `/api/v1/integrations/dependency-track` | administrator | nie | — |
| GET | `/api/v1/integrations/dependency-track/mappings` | administrator, security-manager, operator | nie | odczyt |
| POST | `/api/v1/integrations/dependency-track/mappings` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/integrations/dependency-track/projects` | administrator, security-manager, operator | nie | odczyt |
| GET | `/api/v1/integrations/jira` | administrator, security-manager, operator | w swoich produktach | odczyt |
| PATCH | `/api/v1/integrations/jira` | administrator | nie | — |
| PUT | `/api/v1/integrations/jira` | administrator | nie | — |
| POST | `/api/v1/integrations/jira/sync` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/integrations/status` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/invitations/accept` | sesja, bez tenanta | — | — |
| GET | `/api/v1/jira-links/{linkId:guid}/history` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/jira-links/{linkId:guid}/unlink` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/jobs/{jobId:guid}` | all roles | nie | odczyt |
| POST | `/api/v1/jobs/{jobId:guid}/retry` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/known-issues` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/known-issues` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/known-issues/{issueId:guid}` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/known-issues/{issueId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/known-issues/{issueId:guid}/approve` | administrator, security-manager | w swoich produktach | — |
| PUT | `/api/v1/known-issues/{issueId:guid}/assessments` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/known-issues/{issueId:guid}/assessments/approve` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/known-issues/{issueId:guid}/assessments/review` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/known-issues/{issueId:guid}/history` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/known-issues/{issueId:guid}/impact` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/known-issues/{issueId:guid}/impact/export` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/known-issues/{issueId:guid}/references` | administrator, security-manager, operator | w swoich produktach | — |
| DELETE | `/api/v1/known-issues/{issueId:guid}/references/{referenceId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/known-issues/{issueId:guid}/releases` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/known-issues/{issueId:guid}/statements` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/known-issues/{issueId:guid}/statements` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/known-issues/{issueId:guid}/withdraw` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/license` | administrator | nie | odczyt |
| PATCH | `/api/v1/license` | administrator | nie | — |
| PUT | `/api/v1/license/key` | administrator | nie | — |
| POST | `/api/v1/mcp` | all roles | w swoich produktach | asystent AI |
| GET | `/api/v1/me` | sesja, bez tenanta | — | — |
| GET | `/api/v1/me/alert-contacts` | sesja, bez tenanta | — | — |
| DELETE | `/api/v1/me/alert-contacts/{channel}` | sesja, bez tenanta | — | — |
| PUT | `/api/v1/me/alert-contacts/{channel}` | sesja, bez tenanta | — | — |
| POST | `/api/v1/me/alert-contacts/{channel}/confirm` | sesja, bez tenanta | — | — |
| POST | `/api/v1/me/alert-contacts/{channel}/test` | sesja, bez tenanta | — | — |
| POST | `/api/v1/me/domain` | sesja, bez tenanta | — | — |
| POST | `/api/v1/me/password` | sesja, bez tenanta | — | — |
| GET | `/api/v1/measurement-tools` | sesja, bez tenanta | — | — |
| GET | `/api/v1/measurement-tools/{platform}` | sesja, bez tenanta | — | — |
| GET | `/api/v1/nodes/{nodeId:guid}` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/nodes/{nodeId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| PUT | `/api/v1/nodes/{nodeId:guid}/declared-version` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/nodes/{nodeId:guid}/decommission` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/nodes/{nodeId:guid}/evidence-state` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/nodes/{nodeId:guid}/reinstate` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/observations/{observationId:guid}/recheck` | administrator | nie | — |
| POST | `/api/v1/offline-keys/{keyId:guid}/retire` | administrator | nie | — |
| POST | `/api/v1/offline-keys/{keyId:guid}/revoke` | administrator | nie | — |
| POST | `/api/v1/offline-reports` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/overview` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/patch-decisions/{decisionId:guid}/tasks` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/patch-strategies` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/patch-strategies` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/patch-strategies/preview` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/patch-strategies/{comparisonId:guid}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/patch-strategies/{comparisonId:guid}/approve` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/patch-strategies/{comparisonId:guid}/export` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/planner` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/planner/approve` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/planning-constraints` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/planning-constraints` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/planning-constraints/{constraintId:guid}/remove` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/plans/{planId:guid}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/plans/{planId:guid}/approve` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/products` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/products` | administrator, security-manager, operator | nie | — |
| GET | `/api/v1/products/{productId:guid}` | all roles | w swoich produktach | odczyt |
| PATCH | `/api/v1/products/{productId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/products/{productId:guid}/archive` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/products/{productId:guid}/lifecycle` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/products/{productId:guid}/lifecycle-policy` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/products/{productId:guid}/lifecycle-policy` | administrator, security-manager | w swoich produktach | — |
| POST | `/api/v1/products/{productId:guid}/reactivate` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/products/{productId:guid}/release-discovery` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/products/{productId:guid}/releases` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/products/{productId:guid}/releases` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/products/{productId:guid}/upgrade-policy` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/products/{productId:guid}/upgrade-policy` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/products/{productId:guid}/upgrade-readiness` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/products/{productId:guid}/upgrade-readiness/export` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/products/{productId:guid}/upgrade-simulations` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/public-advisories` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/public-advisories` | administrator, security-manager, operator | w swoich produktach | — |
| DELETE | `/api/v1/public-advisories/{publicAdvisoryId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/public-advisories/{publicAdvisoryId:guid}` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/public-advisories/{publicAdvisoryId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/public-advisories/{publicAdvisoryId:guid}/prepare` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/public-advisories/{publicAdvisoryId:guid}/prepared/{kind}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/public-advisories/{publicAdvisoryId:guid}/publish` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/public-advisories/{publicAdvisoryId:guid}/versions/{number:int}/{kind}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/public-advisory-settings` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/public-advisory-settings` | administrator | nie | — |
| GET | `/api/v1/public/vulnerability-form/{formKey}` | anonimowo | — | — |
| POST | `/api/v1/public/vulnerability-form/{formKey}` | anonimowo | — | — |
| GET | `/api/v1/releases/{releaseId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/releases/{releaseId:guid}/assessments` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/releases/{releaseId:guid}/assessments/{vulnerabilityId}` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/releases/{releaseId:guid}/assessments/{vulnerabilityId}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/releases/{releaseId:guid}/finding-imports` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/releases/{releaseId:guid}/finding-imports` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/releases/{releaseId:guid}/findings` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/releases/{releaseId:guid}/known-issues` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/releases/{releaseId:guid}/sbom-imports` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/releases/{releaseId:guid}/sbom-imports` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/releases/{releaseId:guid}/sbom-revisions` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/releases/{releaseId:guid}/technical-documents` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/releases/{releaseId:guid}/technical-file` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/releases/{releaseId:guid}/technical-files` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/releases/{releaseId:guid}/vex` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/releases/{releaseId:guid}/vex` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/releases/{releaseId:guid}/vex/imports` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/remediation-advice` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/report-briefs/{subject}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/response-targets` | all roles | w swoich produktach | odczyt |
| PUT | `/api/v1/response-targets` | administrator | nie | — |
| GET | `/api/v1/sbom-revisions/{revisionId:guid}/components` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/sbom-revisions/{revisionId:guid}/document` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/search` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/security-alerts` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/security-alerts/{alertId:guid}` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/security-alerts/{alertId:guid}/acknowledge` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/security-alerts/{alertId:guid}/hand-over` | administrator, security-manager, operator | w swoich produktach | — |
| POST | `/api/v1/security-alerts/{alertId:guid}/resolve` | administrator, security-manager | w swoich produktach | — |
| GET | `/api/v1/sources` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/sources` | administrator | nie | — |
| GET | `/api/v1/sources/{sourceId:guid}` | administrator, security-manager | nie | odczyt |
| PUT | `/api/v1/sources/{sourceId:guid}` | administrator | nie | — |
| POST | `/api/v1/sources/{sourceId:guid}/activate` | administrator | nie | — |
| POST | `/api/v1/sources/{sourceId:guid}/credentials` | administrator | nie | — |
| POST | `/api/v1/sources/{sourceId:guid}/credentials/{credentialId:guid}/revoke` | administrator | nie | — |
| GET | `/api/v1/sources/{sourceId:guid}/health` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/sources/{sourceId:guid}/node-identities` | administrator | nie | — |
| DELETE | `/api/v1/sources/{sourceId:guid}/node-identities/{mappingId:guid}` | administrator | nie | — |
| GET | `/api/v1/sources/{sourceId:guid}/observations` | administrator, security-manager | nie | odczyt |
| GET | `/api/v1/sources/{sourceId:guid}/offline-keys` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/sources/{sourceId:guid}/offline-keys` | administrator | nie | — |
| POST | `/api/v1/sources/{sourceId:guid}/revoke` | administrator | nie | — |
| PUT | `/api/v1/sources/{sourceId:guid}/scope` | administrator | nie | — |
| POST | `/api/v1/sources/{sourceId:guid}/suspend` | administrator | nie | — |
| GET | `/api/v1/system/info` | anonimowo | — | — |
| GET | `/api/v1/system/release-notes` | sesja, bez tenanta | — | — |
| POST | `/api/v1/system/release-notes/seen` | sesja, bez tenanta | — | — |
| GET | `/api/v1/teams` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/teams` | administrator | nie | — |
| DELETE | `/api/v1/teams/{teamId:guid}` | administrator | nie | — |
| PUT | `/api/v1/teams/{teamId:guid}` | administrator | nie | — |
| POST | `/api/v1/teams/{teamId:guid}/substitutes` | administrator, security-manager, operator | w swoich produktach | — |
| DELETE | `/api/v1/teams/{teamId:guid}/substitutes/{substituteId:guid}` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/technical-documents/{technicalDocumentId:guid}/file` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/technical-files/{technicalFileId:guid}/download` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/tenant/audit` | administrator, security-manager | nie | odczyt |
| GET | `/api/v1/tenant/idp-role-mapping` | administrator, security-manager | nie | odczyt |
| PUT | `/api/v1/tenant/idp-role-mapping` | administrator | nie | — |
| GET | `/api/v1/tenant/invitations` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/tenant/invitations` | administrator | nie | — |
| DELETE | `/api/v1/tenant/invitations/{invitationId:guid}` | administrator | nie | — |
| POST | `/api/v1/tenant/invitations/{invitationId:guid}/renew` | administrator | nie | — |
| DELETE | `/api/v1/tenant/mailbox` | administrator | nie | — |
| GET | `/api/v1/tenant/mailbox` | administrator | nie | odczyt |
| PUT | `/api/v1/tenant/mailbox` | administrator | nie | — |
| GET | `/api/v1/tenant/members` | administrator, security-manager | nie | odczyt |
| POST | `/api/v1/tenant/members/{userId:guid}/password-link` | administrator | nie | — |
| PUT | `/api/v1/tenant/members/{userId:guid}/products` | administrator | nie | — |
| POST | `/api/v1/tenant/members/{userId:guid}/revoke` | administrator | nie | — |
| PUT | `/api/v1/tenant/members/{userId:guid}/roles` | administrator | nie | — |
| GET | `/api/v1/upgrade-plans/{upgradePlanId:guid}` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/upgrade-plans/{upgradePlanId:guid}/export` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/upgrade-plans/{upgradePlanId:guid}/tasks` | administrator, security-manager, operator | w swoich produktach | — |
| GET | `/api/v1/vex-imports/{importId:guid}/document` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/vulnerabilities` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/vulnerabilities/{vulnerabilityId}/identity` | all roles | w swoich produktach | odczyt |
| POST | `/api/v1/vulnerabilities/{vulnerabilityId}/identity` | administrator, security-manager | nie | — |
| POST | `/api/v1/vulnerability-identities/{identityId:guid}/revoke` | administrator, security-manager | nie | — |
| GET | `/api/v1/vulnerability-intake` | administrator, security-manager | nie | — |
| PUT | `/api/v1/vulnerability-intake` | administrator | nie | — |
| POST | `/api/v1/vulnerability-intake/form-address` | administrator | nie | — |
| GET | `/api/v1/vulnerability-intake/policy` | administrator, security-manager | nie | — |
| GET | `/api/v1/vulnerability-intake/security-txt` | administrator, security-manager | nie | — |
| GET | `/api/v1/vulnerability-reports` | administrator, security-manager | nie | — |
| POST | `/api/v1/vulnerability-reports` | administrator, security-manager | nie | — |
| GET | `/api/v1/vulnerability-reports/{reportId:guid}` | administrator, security-manager | nie | — |
| POST | `/api/v1/vulnerability-reports/{reportId:guid}/acceptance` | administrator, security-manager | nie | — |
| DELETE | `/api/v1/vulnerability-reports/{reportId:guid}/reporter` | administrator, security-manager | nie | — |
| POST | `/api/v1/vulnerability-reports/{reportId:guid}/steps` | administrator, security-manager | nie | — |
| GET | `/api/v1/waiting` | all roles | w swoich produktach | odczyt |
| GET | `/api/v1/webhooks` | administrator | nie | odczyt |
| POST | `/api/v1/webhooks` | administrator | nie | — |
| DELETE | `/api/v1/webhooks/{webhookId:guid}` | administrator | nie | — |
| PATCH | `/api/v1/webhooks/{webhookId:guid}` | administrator | nie | — |
| GET | `/api/v1/webhooks/{webhookId:guid}/deliveries` | administrator | nie | odczyt |
| POST | `/api/v1/webhooks/{webhookId:guid}/deliveries/{deliveryId:guid}/retry` | administrator | nie | — |
| POST | `/api/v1/webhooks/{webhookId:guid}/secret` | administrator | nie | — |
| POST | `/api/v1/webhooks/{webhookId:guid}/test` | administrator | nie | — |
<!-- route-matrix:end -->

## 8. Inwentarz blokad historii w bazie

Generowany z `pg_trigger` po migracjach. `reject_*` odrzuca operację w całości, `guard_*` pozwala zmieniać pola opisowe, ale nie tożsamość rekordu.

<!-- append-only:begin -->
| Tabela | Funkcja | Poziom | Odrzuca |
|---|---|---|---|
| `advisory_match_events` | `reject_registry_change` | row | UPDATE, DELETE |
| `advisory_match_events` | `reject_registry_change` | statement | TRUNCATE |
| `advisory_matches` | `reject_registry_change` | row | DELETE |
| `advisory_matches` | `reject_registry_change` | statement | TRUNCATE |
| `advisory_revisions` | `reject_registry_change` | row | UPDATE, DELETE |
| `advisory_revisions` | `reject_registry_change` | statement | TRUNCATE |
| `alert_flow_runs` | `reject_registry_change` | row | UPDATE, DELETE |
| `alert_flow_runs` | `reject_registry_change` | statement | TRUNCATE |
| `assessments` | `guard_identity_columns` | row | UPDATE |
| `assessments` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `audit_events` | `reject_audit_change` | row | UPDATE, DELETE |
| `audit_events` | `reject_audit_change` | statement | TRUNCATE |
| `campaign_communications` | `reject_registry_change` | row | UPDATE, DELETE |
| `campaign_communications` | `reject_registry_change` | statement | TRUNCATE |
| `campaign_reports` | `reject_registry_change` | row | UPDATE, DELETE |
| `campaign_reports` | `reject_registry_change` | statement | TRUNCATE |
| `campaign_scope_events` | `reject_registry_change` | row | UPDATE, DELETE |
| `campaign_scope_events` | `reject_registry_change` | statement | TRUNCATE |
| `campaign_status_events` | `reject_registry_change` | row | UPDATE, DELETE |
| `campaign_status_events` | `reject_registry_change` | statement | TRUNCATE |
| `campaigns` | `guard_identity_columns` | row | UPDATE |
| `catalog_action_revisions` | `reject_registry_change` | row | UPDATE, DELETE |
| `catalog_action_revisions` | `reject_registry_change` | statement | TRUNCATE |
| `communication_deliveries` | `reject_registry_change` | row | DELETE |
| `communication_deliveries` | `reject_registry_change` | statement | TRUNCATE |
| `communication_events` | `reject_registry_change` | row | UPDATE, DELETE |
| `communication_events` | `reject_registry_change` | statement | TRUNCATE |
| `communication_revisions` | `reject_registry_change` | row | UPDATE, DELETE |
| `communication_revisions` | `reject_registry_change` | statement | TRUNCATE |
| `company_plans` | `reject_registry_change` | row | UPDATE, DELETE |
| `company_plans` | `reject_registry_change` | statement | TRUNCATE |
| `cra_cases` | `reject_registry_change` | row | UPDATE, DELETE |
| `cra_cases` | `reject_registry_change` | statement | TRUNCATE |
| `cra_steps` | `reject_registry_change` | row | UPDATE, DELETE |
| `cra_steps` | `reject_registry_change` | statement | TRUNCATE |
| `customer_communications` | `guard_identity_columns` | row | UPDATE |
| `customer_communications` | `reject_registry_change` | row | DELETE |
| `customer_communications` | `reject_registry_change` | statement | TRUNCATE |
| `customer_evidence_packs` | `reject_registry_change` | row | UPDATE, DELETE |
| `customer_evidence_packs` | `reject_registry_change` | statement | TRUNCATE |
| `customer_scan_replies` | `reject_registry_change` | row | UPDATE, DELETE |
| `customer_scan_replies` | `reject_registry_change` | statement | TRUNCATE |
| `customer_scans` | `reject_registry_change` | statement | TRUNCATE |
| `customer_security_contacts` | `reject_registry_change` | row | DELETE |
| `customer_security_contacts` | `reject_registry_change` | statement | TRUNCATE |
| `customers` | `guard_identity_columns` | row | UPDATE, DELETE |
| `customers` | `reject_registry_change` | statement | TRUNCATE |
| `dependency_track_mappings` | `guard_identity_columns` | row | UPDATE |
| `dependency_track_syncs` | `reject_registry_change` | row | UPDATE, DELETE |
| `dependency_track_syncs` | `reject_registry_change` | statement | TRUNCATE |
| `environment_components` | `guard_identity_columns` | row | UPDATE |
| `environment_components` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `environment_facts` | `reject_registry_change` | row | UPDATE, DELETE |
| `environment_facts` | `reject_registry_change` | statement | TRUNCATE |
| `evidence_policies` | `reject_registry_change` | row | UPDATE, DELETE |
| `evidence_policies` | `reject_registry_change` | statement | TRUNCATE |
| `exploit_data_imports` | `reject_registry_change` | row | UPDATE, DELETE |
| `exploit_data_imports` | `reject_registry_change` | statement | TRUNCATE |
| `finding_imports` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `finding_observations` | `reject_registry_change` | row | UPDATE, DELETE |
| `finding_observations` | `reject_registry_change` | statement | TRUNCATE |
| `findings` | `guard_identity_columns` | row | UPDATE |
| `findings` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `fleet_evaluations` | `reject_registry_change` | row | UPDATE, DELETE |
| `fleet_evaluations` | `reject_registry_change` | statement | TRUNCATE |
| `fleet_reports` | `reject_registry_change` | row | UPDATE, DELETE |
| `fleet_reports` | `reject_registry_change` | statement | TRUNCATE |
| `idp_role_mappings` | `reject_registry_change` | row | UPDATE, DELETE |
| `idp_role_mappings` | `reject_registry_change` | statement | TRUNCATE |
| `installation_imports` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `installation_links` | `guard_identity_columns` | row | UPDATE |
| `installation_links` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `installations` | `guard_identity_columns` | row | UPDATE, DELETE |
| `installations` | `reject_registry_change` | statement | TRUNCATE |
| `installed_base_events` | `reject_registry_change` | row | UPDATE, DELETE |
| `installed_base_events` | `reject_registry_change` | statement | TRUNCATE |
| `instance_versions` | `reject_registry_change` | row | UPDATE, DELETE |
| `instance_versions` | `reject_registry_change` | statement | TRUNCATE |
| `jira_issue_observations` | `reject_registry_change` | row | UPDATE, DELETE |
| `jira_issue_observations` | `reject_registry_change` | statement | TRUNCATE |
| `jira_links` | `guard_identity_columns` | row | UPDATE |
| `jira_links` | `reject_registry_change` | row | DELETE |
| `jira_links` | `reject_registry_change` | statement | TRUNCATE |
| `known_issue_assessments` | `guard_identity_columns` | row | UPDATE |
| `known_issue_assessments` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `known_issue_references` | `guard_identity_columns` | row | UPDATE |
| `known_issue_references` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `known_issue_revisions` | `guard_identity_columns` | row | UPDATE |
| `known_issue_revisions` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `known_issue_statements` | `reject_registry_change` | row | UPDATE, DELETE |
| `known_issue_statements` | `reject_registry_change` | statement | TRUNCATE |
| `known_issues` | `guard_identity_columns` | row | UPDATE |
| `known_issues` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `license_keys` | `reject_registry_change` | row | UPDATE, DELETE |
| `license_keys` | `reject_registry_change` | statement | TRUNCATE |
| `node_evaluations` | `reject_change_except_compaction` | row | UPDATE, DELETE |
| `node_evaluations` | `reject_registry_change` | statement | TRUNCATE |
| `nodes` | `guard_identity_columns` | row | UPDATE, DELETE |
| `nodes` | `reject_registry_change` | statement | TRUNCATE |
| `observation_recognitions` | `reject_change_except_compaction` | row | UPDATE, DELETE |
| `observation_recognitions` | `reject_registry_change` | statement | TRUNCATE |
| `observations` | `reject_change_except_compaction` | row | UPDATE, DELETE |
| `observations` | `reject_registry_change` | statement | TRUNCATE |
| `offline_report_keys` | `reject_registry_change` | row | DELETE |
| `offline_report_keys` | `reject_registry_change` | statement | TRUNCATE |
| `patch_comparisons` | `reject_registry_change` | row | UPDATE, DELETE |
| `patch_comparisons` | `reject_registry_change` | statement | TRUNCATE |
| `patch_decisions` | `reject_registry_change` | row | UPDATE, DELETE |
| `patch_decisions` | `reject_registry_change` | statement | TRUNCATE |
| `products` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `public_advisories` | `guard_identity_columns` | row | UPDATE |
| `public_advisory_versions` | `reject_registry_change` | row | UPDATE, DELETE |
| `public_advisory_versions` | `reject_registry_change` | statement | TRUNCATE |
| `raw_documents` | `reject_registry_change` | row | UPDATE, DELETE |
| `raw_documents` | `reject_registry_change` | statement | TRUNCATE |
| `release_artifacts` | `reject_registry_change` | row | UPDATE, DELETE |
| `release_artifacts` | `reject_registry_change` | statement | TRUNCATE |
| `release_lifecycle_policies` | `reject_registry_change` | row | UPDATE, DELETE |
| `release_lifecycle_policies` | `reject_registry_change` | statement | TRUNCATE |
| `releases` | `guard_release_identity` | row | UPDATE, DELETE |
| `releases` | `reject_registry_change` | statement | TRUNCATE |
| `report_evaluations` | `reject_registry_change` | row | UPDATE, DELETE |
| `report_evaluations` | `reject_registry_change` | statement | TRUNCATE |
| `sbom_components` | `reject_registry_change` | row | UPDATE, DELETE |
| `sbom_components` | `reject_registry_change` | statement | TRUNCATE |
| `sbom_imports` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `sbom_platform_components` | `reject_registry_change` | row | UPDATE, DELETE |
| `sbom_platform_components` | `reject_registry_change` | statement | TRUNCATE |
| `sbom_platform_reads` | `reject_registry_change` | row | UPDATE, DELETE |
| `sbom_platform_reads` | `reject_registry_change` | statement | TRUNCATE |
| `sbom_revisions` | `reject_registry_change` | row | UPDATE, DELETE |
| `sbom_revisions` | `reject_registry_change` | statement | TRUNCATE |
| `security_alert_events` | `reject_registry_change` | row | UPDATE, DELETE |
| `security_alert_events` | `reject_registry_change` | statement | TRUNCATE |
| `security_alerts` | `guard_identity_columns` | row | UPDATE |
| `security_alerts` | `reject_registry_change` | row | DELETE |
| `security_alerts` | `reject_registry_change` | statement | TRUNCATE |
| `source_credentials` | `guard_identity_columns` | row | UPDATE |
| `source_credentials` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `source_node_identities` | `guard_identity_columns` | row | UPDATE |
| `source_node_identities` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `sources` | `guard_identity_columns` | row | UPDATE |
| `sources` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `technical_documents` | `reject_registry_change` | row | UPDATE, DELETE |
| `technical_documents` | `reject_registry_change` | statement | TRUNCATE |
| `technical_files` | `reject_registry_change` | row | UPDATE, DELETE |
| `technical_files` | `reject_registry_change` | statement | TRUNCATE |
| `topology_observation_nodes` | `reject_registry_change` | row | UPDATE, DELETE |
| `topology_observation_nodes` | `reject_registry_change` | statement | TRUNCATE |
| `topology_observations` | `reject_registry_change` | row | UPDATE, DELETE |
| `topology_observations` | `reject_registry_change` | statement | TRUNCATE |
| `upgrade_plans` | `reject_registry_change` | row | UPDATE, DELETE |
| `upgrade_plans` | `reject_registry_change` | statement | TRUNCATE |
| `upgrade_policies` | `reject_registry_change` | row | UPDATE, DELETE |
| `upgrade_policies` | `reject_registry_change` | statement | TRUNCATE |
| `vex_imports` | `reject_registry_change` | row | UPDATE, DELETE |
| `vex_imports` | `reject_registry_change` | statement | TRUNCATE |
| `vulnerabilities` | `reject_registry_change` | row | UPDATE, DELETE |
| `vulnerabilities` | `reject_registry_change` | statement | TRUNCATE |
| `vulnerability_identities` | `guard_identity_columns` | row | UPDATE |
| `vulnerability_identities` | `reject_registry_change` | row | UPDATE |
| `vulnerability_identities` | `reject_registry_change` | statement | DELETE, TRUNCATE |
| `vulnerability_report_steps` | `reject_registry_change` | row | UPDATE, DELETE |
| `vulnerability_report_steps` | `reject_registry_change` | statement | TRUNCATE |
| `vulnerability_reports` | `reject_registry_change` | row | UPDATE, DELETE |
| `vulnerability_reports` | `reject_registry_change` | statement | TRUNCATE |

85 tabel, 166 wyzwalaczy.
<!-- append-only:end -->
