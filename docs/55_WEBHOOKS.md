<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 55. Powiadomienia webhook (PSCP-086)

[← Zegar zgłoszeń CRA](54_CRA_REPORTING_CLOCK.md) · [Decyzje](16_DECISION_RECORD.md) · [Model zagrożeń](47_THREAT_MODEL.md) · [Runbook](48_OPERATIONS_RUNBOOK.md) · [Tokeny API →](56_API_TOKENS.md)

Status: zaimplementowane w PSCP-086 (PR #58).

- **AC PSCP-086:** powiadomienia o alarmach, wygasających dowodach i nowych raportach (§2); opcjonalne, włącza administrator (§1); z serwera klienta, bez usługi dostawcy (§4); podpis HMAC (§3), ponowienia (§3); bez danych wrażliwych w treści (§2); FR-029 bez zmian.
- **FR-029:** raporty nadal leżą w platformie i nic nie jest wysyłane obowiązkowo. Webhook mówi tylko, że raport jest gotowy, i prowadzi do niego; treści raportu nie wysyła.

## 1. Kto i gdzie

- **Administrator organizacji** dodaje, zmienia, wyłącza i usuwa webhooki (Ustawienia → Alerty i powiadomienia, /administration/alert-rules; `/api/v1/webhooks`). Także odczyt jest tylko dla administratora: adres webhooka Slacka czy Teams sam jest poświadczeniem. Macierz tras: docs/47 §7.
- **Operator instalacji** decyduje, dokąd serwer w ogóle może wysyłać: `AFTORY_WEBHOOK_HOSTS` w `.env` (`Webhooks:AllowedHosts`), lista po przecinku, wpis `host`, `host:port` albo `*.domena`. Wpis bez portu dopuszcza tylko port domyślny schematu. Pusta lista (domyślnie) oznacza, że żadnego webhooka nie da się dodać. Przykłady: `hooks.slack.com`, `*.webhook.office.com`, `*.logic.azure.com`, `alerts.firma.lan:8443`. To ta sama zasada co lista serwerów Dependency-Track (docs/37): administrator organizacji nie może kazać serwerowi łączyć się z bazą, adresem metadanych chmury ani inną usługą wewnętrzną.
- Tylko https; zwykły http dopiero po `AFTORY_WEBHOOK_ALLOW_HTTP=true` (odbiorca w sieci wewnętrznej bez TLS). Adres bez nazwy użytkownika, hasła i fragmentu. Przekierowania nie są wykonywane. Host jest sprawdzany przy zapisie i przed każdą wysyłką: usunięty z listy kończy wysyłki jako nieudane, a ekran to pokazuje.
- Do 10 webhooków na organizację (`Webhooks:MaxEndpoints`). Wiadomości linkują do `AFTORY_PUBLIC_URL`; bez niego mają tylko ścieżkę.

## 2. Co jest wysyłane

Każdy webhook subskrybuje tematy:

| Temat | Zdarzenie | Kiedy |
|---|---|---|
| `alerts` | `alert.raised`, `alert.cleared` | Pojawienie się i zniknięcie stanu, raz na zmianę (§2a) |
| `vulnerabilities` | `vulnerability.alert` | Alert bezpieczeństwa z dopasowania advisory: nowy, otwarty ponownie, pilniejszy, w KEV, więcej wydań i eskalacja, ale tylko gdy reguła alertów ma kanał webhook (PSCP-091, [docs/69](69_SECURITY_ALERTS.md)). Treść: priorytet, rodzaj zmiany, etap, rewizja, liczba wydań, link |
| `evidence_expiring` | `evidence.expiring` | Nowe wyniki `fixed`/`not_affected`, których dowód wygasa w ciągu 7 dni, z tych samych kampanii co przegląd (docs/36); jedna wiadomość na przebieg, każdy wynik raz |
| `known_issues` | `known_issue.approved`, `known_issue.returned` | Zatwierdzono znany problem albo zmianę jego treści; kampania o znanym problemie otworzyła się ponownie ([docs/114](114_KNOWN_ISSUES.md)). Treść: identyfikatory i link, bez tytułu, klientów i wersji |
| `reports` | `report.created` | Nowy raport floty (ręczny i cykliczny), raport kampanii, pakiet dowodów klienta; w tej samej transakcji co raport |
| (zawsze) | `webhook.test` | Przycisk „Wyślij wiadomość testową”, także dla wyłączonego webhooka |

**Bez danych wrażliwych.** Treść ma tylko typ, czas, kody, liczby, identyfikatory (UUID) i link. Nie ma nazw klientów, produktów, instalacji ani źródeł, hostów, wersji, identyfikatorów podatności ani treści raportów. Szczegóły widzi osoba po zalogowaniu, zgodnie ze swoją rolą. Test integracyjny sprawdza, że nazwy i identyfikator podatności z danych nie trafiają do wiadomości.

### 2a. Alarmy

Alarmy są per organizacja i wynikają z tych samych widoków co ekrany (stan integracji docs/40, zegar CRA docs/54). Aftory nie wylicza tu żadnego nowego stanu.

| Kod | Ważność | Źródło | Link |
|---|---|---|---|
| `source_silent` | warning | źródło aktywne bez kontaktu ponad 24 h | strona źródła |
| `source_degraded`, `source_quarantining` | warning | źródło, którego zdarzenia są odrzucane albo trafiają do kwarantanny | strona źródła |
| `dependency_track_needs_action` | warning | synchronizacja Dependency-Track wymaga poprawki przez człowieka | Integracje |
| `jobs_dead_lettered` | critical | zadania organizacji, które wyczerpały próby | Przegląd |
| `cra_deadline_soon` | warning | termin CRA (24 h, 72 h, raport końcowy; podatność i incydent) za mniej niż `Webhooks:CraWarningHours` (6 h); przypomnienie, bez „cleared” | sprawa CRA |
| `cra_deadline_missed` | critical | termin CRA minął, a krok nie jest zapisany | sprawa CRA |
| `vulnerability_report_received` | warning | zgłoszenie podatności czeka na decyzję ([docs/81](81_VULNERABILITY_REPORTS.md)); przypomnienie, bez „cleared” | zgłoszenie |
| `vulnerability_report_overdue` | warning | minął termin potwierdzenia (`acknowledgement`) albo decyzji (`decision`) | zgłoszenie |
| `security_txt_expiring` | warning | `security.txt` traci ważność w ciągu 30 dni; przypomnienie, bez „cleared” | ustawienia zgłoszeń |

Alarmy instancji z docs/48 §2 (`worker_silent`, `outbox_lag` i inne) zostają przy monitoringu operatora (`/health/operations`, `aftoryctl status`): to liczby całej instancji, a webhooki należą do organizacji. Webhooki wysyła worker, więc o własnym zatrzymaniu i tak by nie powiadomił.

Worker sprawdza stan co `Webhooks:SweepMinutes` (10 min), jeden worker naraz (`WorkerLocks.Periodic.WebhookSweep`), tylko w organizacjach z włączonym webhookiem. Co już ogłoszono, pamięta `webhook_signals`: stan, który się pojawia, daje jedną wiadomość; ten, który znika, jedną `alert.cleared` (poza przypomnieniami). Gdy nikt nie subskrybuje tematu, pamięć tematu jest czyszczona, żeby późniejsza subskrypcja nie dostała starych „cleared”. Nowy webhook dostaje stany, które pojawią się po jego dodaniu; webhook dodany obok istniejącego nie dostaje alarmów już ogłoszonych.

## 3. Wysyłka, podpis i ponowienia

- Formaty: `generic` (JSON Aftory poniżej), `slack` (`{"text": …}` dla incoming webhook), `teams` (Adaptive Card dla przepływu Teams „When a Teams webhook request is received”). Język tekstu (EN/PL) wybiera się przy webhooku.
- `generic`:

```jsonc
{
  "id": "0193…",                 // id wysyłki, takie samo przy każdej próbie
  "type": "alert.raised",
  "occurredAt": "2026-12-14T10:00:00+00:00",
  "organization": "acme",        // slug organizacji
  "data": { "code": "cra_deadline_missed", "severity": "critical", "subjectType": "cra_case", "subjectId": "…", "stage": "early_warning" },
  "link": "https://aftory.example.com/cra/…",
  "linkPath": "/cra/…",
  "text": "A CRA reporting deadline has passed and the step is not recorded."
}
```

- Nagłówki każdej wysyłki (wszystkie formaty): `X-Aftory-Event`, `X-Aftory-Delivery` (id wysyłki), `X-Aftory-Timestamp` (sekundy Unix), `X-Aftory-Signature: v1=<hex>`, gdzie hex to HMAC-SHA256 kluczem webhooka z tekstu `"{timestamp}.{surowa treść}"`. Odbiorca liczy to samo, porównuje w stałym czasie, odrzuca znacznik starszy niż 5 minut i pomija powtórzone `X-Aftory-Delivery`. Wzorzec: `WebhookSignature.Verify` (src/Domain/Notifications).
- Klucz `whsec_…` (32 losowe bajty) generuje Aftory przy utworzeniu i na „Nowy klucz”; widać go tylko w tej odpowiedzi. Adres i klucz są w bazie zaszyfrowane kluczami data protection (jak klucz API Dependency-Track, docs/17 §2); na ekranie zostaje tylko schemat, host i port.
- Każda wysyłka to zadanie `webhook.deliver` w kolejce workera (docs/18): czas odpowiedzi 10 s, do 8 prób (`Webhooks:MaxAttempts`) z rosnącym odstępem kolejki zadań (10 s, podwajany, najwyżej 15 min). 2xx kończy jako `delivered`. 5xx, 408, 425, 429, brak połączenia i przekroczony czas dają `retrying`. Inne 4xx (np. usunięty webhook Slacka) i ostatnia próba kończą jako `failed`, bez dalszych prób. Wyłączony webhook daje `skipped`. Nieudaną albo pominiętą wysyłkę administrator wysyła ponownie ręcznie (nowy budżet prób, to samo id).
- Z odpowiedzi zapisuje się tylko kod HTTP i krótki opis błędu, nigdy treść.
- Historia: `webhook_deliveries` (stan, próby, ostatnia odpowiedź), zakończone wysyłki starsze niż 90 dni (`Webhooks:DeliveryRetentionDays`) usuwa przebieg workera. To dziennik operacyjny, nie dowód, więc nie jest tylko do dopisywania; usunięcie webhooka usuwa jego dziennik. Zmiany konfiguracji są w audycie: `webhook.created`, `webhook.changed`, `webhook.secret_rotated`, `webhook.removed`, `webhook.test_queued`, `webhook.delivery_retried` (bez ścieżki adresu i bez klucza).

## 4. Ustawienia instalacji

| `.env` | Ustawienie | Domyślnie |
|---|---|---|
| `AFTORY_WEBHOOK_HOSTS` | `Webhooks:AllowedHosts` | puste: webhooki niedostępne |
| `AFTORY_WEBHOOK_ALLOW_HTTP` | `Webhooks:AllowHttp` | `false` |
| `AFTORY_PUBLIC_URL` | `Webhooks:PublicUrl` | adres instalacji z §3 docs/49 |
| — | `Webhooks:SweepMinutes`, `CraWarningHours`, `MaxAttempts`, `TimeoutSeconds`, `MaxEndpoints`, `DeliveryRetentionDays` | 10, 6, 8, 10, 10, 90 |

Webhook wychodzi z kontenera workera. Jeśli sieć instalacji ogranicza ruch wychodzący, trzeba dopuścić te same hosty także w zaporze. Aftory nie używa żadnej usługi pośredniczącej dostawcy.

## 5. Testy

- `tests/UnitTests/WebhookRulesTests.cs`: lista hostów (wieloznaczniki, porty, http, podszywające się domeny), odrzucane adresy, podpowiedź bez ścieżki, podpis (wektor znany, zmiana treści, czasu i klucza, wiek), treść `generic`, Slack i Teams w EN i PL, brak linku bez adresu publicznego.
- `tests/IntegrationTests/WebhookTests.cs`: tylko administrator; adresy spoza listy, http, inny port, dane logowania, adres metadanych → 400; adres i klucz zaszyfrowane w bazie, nigdy w odpowiedzi; audyt; podpis wiadomości testowej sprawdzony kluczem; ponowienia do `failed` po 3 próbach (ustawienie testowe) i ręczne ponowienie; 404 bez ponowień; `report.created` tylko do włączonych subskrybentów, bez nazw, Teams jako Adaptive Card; alarm cichego źródła raz przy pojawieniu i raz przy zniknięciu, czyszczenie pamięci po rezygnacji z tematu.
- `tests/IntegrationTests/PilotTests.cs` (zestaw demo, prawdziwe dowody): wygasający wynik `fixed` klienta A ogłoszony raz, minięty termin CRA jako alarm krytyczny z linkiem do sprawy, bez nazw instalacji i identyfikatora podatności.
- `CrossTenantSweepTests`: webhook, wysyłka i ponowienie innej organizacji → 404 bez zmian; klucz i ścieżka adresu webhooka nie trafiają do logów ani do żadnego wiersza bazy. `RouteSecurityTests`: macierz docs/47.

## 6. Czego nie ma

- E-maila (wymagałby serwera SMTP i osobnej decyzji), SMS-ów i powiadomień push.
- Treści raportów, nazw i szczegółów podatności w wiadomościach (§2).
- Alarmów instancji w webhookach organizacji (§2a).
- Webhooków przychodzących i poleceń z czatu: Aftory tylko wysyła.
