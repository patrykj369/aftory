# 05. Model domenowy i reguły silników

[← Procesy](04_WORKFLOWS_UX.md) · [Architektura →](06_ARCHITECTURE_INTEGRATIONS.md)

## 1. Słownik

Tenant = organizacja producenta korzystająca z PSCP. Customer = klient tego producenta (nie tenant PSCP). Product = własny produkt producenta. Release = niezmienna tożsamość wydania, różna od etykiety wersji. Installation = odrębne środowisko produktu u klienta. Node = logiczny węzeł/instancja, na której działa produkt lub komponent. Evidence = obserwacja stanu lub zdarzenie, ze źródłem i czasem; nie automatycznie dowód wystarczający. Finding = ustalenie ze skanera. Assessment = zatwierdzona ocena wpływu konkretnej podatności na wydanie. Gap = brak informacji potrzebnej do rozstrzygnięcia. Action = potencjalna metoda pozyskania informacji. Campaign = proces koordynacji naprawy i weryfikacji podatności.

## 2. Relacje

```mermaid
erDiagram
    TENANT ||--o{ MEMBERSHIP : has
    TENANT ||--o{ PRODUCT : owns
    TENANT ||--o{ CUSTOMER : owns
    PRODUCT ||--o{ RELEASE : publishes
    RELEASE ||--o{ ARTIFACT : includes
    RELEASE ||--o{ SBOM_REVISION : describes
    CUSTOMER ||--o{ INSTALLATION : hosts
    PRODUCT ||--o{ INSTALLATION : deployed_as
    INSTALLATION ||--o{ NODE : contains
    INSTALLATION ||--o{ TOPOLOGY_OBSERVATION : scope
    NODE ||--o{ EVIDENCE : observed
    SOURCE ||--o{ EVIDENCE : provides
    VULNERABILITY ||--o{ FINDING : reported_by
    VULNERABILITY ||--o{ ASSESSMENT : evaluated
    RELEASE ||--o{ ASSESSMENT : subject
    PRODUCT ||--o{ CAMPAIGN : scopes
    VULNERABILITY ||--o{ CAMPAIGN : addresses
    CAMPAIGN ||--o{ CAMPAIGN_INSTALLATION : includes
    INSTALLATION ||--o{ CAMPAIGN_INSTALLATION : scoped
    CAMPAIGN ||--o{ TASK : coordinates
    CAMPAIGN ||--o{ PLAN : proposes
    PLAN ||--o{ PLAN_ACTION : selects
    CAMPAIGN ||--o{ EXCEPTION : records
```

Każdy obiekt biznesowy zawiera tenant_id; klucze i referencje między zasobami tenantowymi muszą wymuszać tę samą organizację. Identyfikatory wewnętrzne UUID. ID z systemów zewnętrznych unikalne w kontekście `(tenant_id, source_id, external_id, entity_type)`. Nazwa klienta, numer wersji i hostname nie są tożsamością. Timestamp UTC, niezmienne ID zdarzenia, optimistic concurrency dla edytowalnych rekordów. Poniżej model logiczny, nie gotowy DDL.

## 3. Encje i minimalne pola

| Encja | Pola poza id, tenant_id, metadanymi utworzenia |
|---|---|
| Membership | issuer, subject, role, status |
| Product | name, external_ref, status |
| Release | product_id, version_label, build_id, published_at, status |
| Artifact | release_id, logical_name, digest_algorithm, digest, required_for_scope, platform |
| SBOMRevision | release_id, document_digest, format, spec_version, revision, blob_ref, imported_at |
| Customer | display_name/pseudonym, external_ref, status |
| Installation | customer_id, product_id, environment, owner_ref, lifecycle_status |
| Node | installation_id, stable_external_ref, role, lifecycle_status |
| TopologyObservation | installation_id, expected_node_ids, scope_revision, source_id, observed_at, received_at, completeness, approval |
| Source | type, identity_ref, allowed_scopes, trust_policy_id, status, last_success_at |
| Evidence | node_id, source_id, external_event_id, kind, claimed_release_id, observed_artifacts, observed_at, received_at, payload_digest, method, authentication_result, validation_result, change_sequence?, supersedes_id? |
| Vulnerability | namespace, external_identifier, aliases (reviewed) |
| Finding | vulnerability_id, release_id/SBOM_revision_id, component_ref/purl, source_id, severity, observed_at, raw_ref |
| Assessment | release_id, vulnerability_id, outcome, reason, evidence_refs, sbom_revision_id, status, approved_by, approved_at, revision |
| Evaluation | node/installation_id, vulnerability_id, outcome, reason_codes, inputs, policy_revision, evaluated_at, valid_until |
| Gap | evaluation_ref, node_id lub topology_scope, reason, resolution_requirement, status |
| Action | type, owner_ref, target_selector, expected_minutes, allowed_source, permissions, active |
| Plan | campaign_id, input_revision, constraints, objective, solver_mode, expected_minutes, uncovered_gap_ids, approved_at |
| PlanAction | plan_id, action_id, frozen_cost, frozen_coverage |
| Campaign | product_id, vulnerability_id, target_release_id?, owner_ref, due_at, status, scope_revision |
| CampaignInstallation | campaign_id, installation_id, included_at, inclusion_reason, status |
| Task | campaign_id, installation_id?, plan_action_id?, type, owner_ref, status, due_at, result_ref |
| Communication | campaign_id, installation_id, recipient_ref, channel, sent_at, outcome |
| Exception | campaign_id, installation_id, rationale, approver, expires_at, status |
| AuditEvent | actor_ref, action, target_ref, timestamp, correlation_id, outcome, safe_metadata |

## 4. Evidence Engine: zasady normatywne

### 4.1 Oddzielenie trzech osi

- Ocena wydania dla konkretnej podatności: `affected`, `fixed`, `not_affected`, `unknown`. Ocena zaakceptowana przez uprawnionego użytkownika, z uzasadnieniem i aktualną rewizją SBOM; `affected` nie dowodzi wykorzystania podatności.
- Stan dowodu: `verified_observation`, `unverified`, `stale`, `conflict`, `missing`, `invalidated`.
- Stan operacyjny: `affected`, `fixed`, `not_affected`, `pending`, `stale`, `conflict`, `unknown`, `partial`. Osobny status workflow: open/verified_closed/exception_closed/review_required. Nie mieszać z CVSS ani statusem ticketu.

### 4.2 Źródła i poziomy

| Rodzaj | Znaczenie | Może potwierdzić stan runtime? |
|---|---|---|
| runtime | Obserwacja aktywnego procesu/usługi z manifestem wymaganych artefaktów | Tak, po spełnieniu polityki i weryfikacji źródła, tożsamości i zakresu |
| offline-runtime | Raport offline z pomiaru | Tylko po autoryzowanym potwierdzeniu pochodzenia i metody; sam import w MVP nie wystarcza |
| pipeline | Deklaracja wykonania wdrożenia | Nie; sygnalizuje zmianę |
| download | Pobranie artefaktu | Nie |
| manual | Deklaracja człowieka | Nie; może dostarczyć wskazówkę lub udokumentowany wyjątek |
| change | Zmiana, restart zmieniający wydanie, rollback lub niepewna aktualizacja | Nie; invalidacja zależnych obserwacji |

Hash pliku na dysku sam w sobie nie potwierdza aktywnej wersji, szczególnie po podmianie bez restartu. Manifest musi obejmować artefakty istotne dla podatności i powiązanie z uruchomionym procesem/usługą. Jeśli metoda tego nie zapewnia, wynik unverified. Uwierzytelnione źródło nadal może się mylić lub być przejęte: status oznacza potwierdzenie według jawnej polityki, nie kryptograficzną gwarancję prawdziwości runtime.

### 4.3 Algorytm oceny węzła

1. Odrzuć do kwarantanny błędne czasy, nieprawidłowe identyfikatory, nieautoryzowane źródła, duplikaty o innej treści. Zdarzenia przyszłe poza tolerancją nie uczestniczą w ocenie.
2. Ustal obowiązujący zakres artefaktów, ostatnią istotną zmianę i zatwierdzoną politykę. Dowody starsze od zmiany lub niejednoznacznie uporządkowane względem niej nie wystarczają.
3. Wybierz dopuszczalne obserwacje, nieprzeterminowane i obejmujące wymaganą metodę, tożsamość i manifest. Brak → pending/stale/unknown z przyczyną. Valid_until = minimum ważności źródła, obserwacji, polityki i innych zależności.
4. Rozstrzygnij sprzeczności na podstawie udokumentowanej kolejności i zakresu. Współistniejące sprzeczne wiarygodne obserwacje bez potwierdzonej zmiany → conflict. Nie rozstrzygać wyłącznie przez last-write-wins. PoC używał okna 1 h; w MVP to parametr roboczy, nie jedyne kryterium konfliktu.
5. Zidentyfikuj release na podstawie manifestu i tożsamości aktywnych artefaktów; numer wersji to wskazówka. Niezgodny lub niepełny manifest → unknown.
6. Pobierz aktualną zaakceptowaną ocenę podatności dla release. Jeśli jej brak, jest przeterminowana lub wymaga review → unknown. W przeciwnym razie mapuj `fixed`, `not_affected`, `affected`. Gdy osoba potwierdziła, że kilka identyfikatorów to jedna podatność (ADR-038), liczą się ich oceny razem: ocena pod numerem głównym zatwierdzona po połączeniu rozstrzyga, a różne pozostałe oceny → unknown z powodem `assessments_disagree` ([docs/30](30_IMPACT_VIEW.md)).
7. Zapisz wynik pochodny z identyfikatorami wejść, wersją algorytmu/polityki, powodem i ważnością; obliczanie jest deterministyczne dla tych samych danych, czasu i polityki.

### 4.4 Agregacja instalacji

Znany affected węzeł → affected dla instalacji (równocześnie zachowaj wszystkie luki). Jeśli brak affected, niepotwierdzony lub przeterminowany zakres → partial. Następnie dowolny nierozstrzygnięty węzeł → status nadrzędny conflict > unknown > stale > pending i szczegóły wszystkich. Dopiero pełny aktualny zakres i wszystkie wymagane węzły fixed/not_affected pozwalają oznaczyć całość jako fixed (jeśli co najmniej jeden fixed) lub not_affected. Nie traktować braku węzłów jako spełnienia warunku. Decommission potwierdzone osobno, z historią zakresu.

### 4.5 Kampania i ponowne otwarcie

Verified closure tylko jeśli wszystkie objęte instalacje mają aktualne rozstrzygnięcie fixed/not_affected lub zweryfikowane wyłączenie z zakresu. Wyjątek jest odrębną decyzją administracyjną, nie zmienia oceny technicznej. Przy wygaśnięciu, zmianie, utracie zaufania do źródła, zmianie oceny lub nowym zakresie → review_required/open. Historyczny raport zachowuje swój czas. Przy odczycie statusu sprawdź valid_until nawet jeżeli worker jeszcze nie przeliczył danych.

## 5. Evidence Gap Planner

### Model

Luka to atomowy brak danych: identyfikacja runtime, aktualność obserwacji, konflikt, mapowanie wydania, brak oceny, zakres topologii. Akcja może pokryć wiele luk, ale pokrycie oznacza oczekiwaną możliwość pozyskania danych, nie gwarancję rozwiązania. Zbiorczy odczyt monitoringu może np. pokryć pięć luk przy jednym koszcie konfiguracji. Koszt = szacowane minuty pracy osoby/zespołu; czas oczekiwania na klienta osobno jako metadana.

### Optymalizacja

Dla zbioru luk G, akcji A, kosztu c(a), pokrycia C(a) i budżetu B wybierz podzbiór S akcji dopuszczonych przez politykę. Maksymalizuj leksykograficznie: (1) liczbę unikalnych pokrytych luk, (2) minimalizuj sumę kosztów, (3) minimalizuj liczbę akcji, (4) deterministycznie rozstrzygnij remis po ID. Warunek sumy kosztów ≤ B. Bez budżetu minimalizuj koszt przy maksymalnym osiągalnym pokryciu. Nie liczyć tej samej luki wielokrotnie. Nie optymalizować zadań naprawy, jedynie pozyskanie dowodów.

PoC: przeszukiwanie dokładne do 18 akcji, 100 luk. MVP: dokładny solver dla małego zakresu (z twardym limitem czasu), deterministyczny greedy marginal coverage/cost z obsługą kosztu 0 i ewentualną poprawą lokalną dla większego; zwrócić `optimal` jedynie przy dowodzie optimum, w przeciwnym razie `heuristic`. Rozbudowany solver ILP, priorytet ważony ryzykiem i zależności między akcjami są poza MVP. Kampania krytyczna może być wybrana jako osobny zakres, aby nie poświęcać wysokiego ryzyka dla prostych luk.

### Wynik i ograniczenia

Plan przechowuje snapshot wejścia, pokrycie, koszt, ograniczenia, przyczyny wykluczeń, luki niepokryte i wersję solvera. Zatwierdzenie planu nie nadaje żadnego statusu dowodowego. Zadanie zakończone bez dowodu pozostawia lukę. Przy zmianie danych plan wymaga przeliczenia; nie wykonuje zdalnych działań. Koszty i pokrycie są deklaracjami operatora, a nie zmierzoną oszczędnością.

## 8. Rozszerzenie domeny Fleet Intelligence

ReleaseSupportPolicy: tenant_id, product_id, channel, revision, effective_from, support_until per release, recommended_release_id, allowed_release_ids, deadline, approval. FleetEvaluation: node/installation_id, policy_revision, last_observation_ref, evaluated_at, valid_until, support_state, update_state, consistency_state, reason_codes. ReportSchedule/ReportSnapshot: tenant_id, scope, cadence, timezone, next_run_at, policy_revision, evaluated_at, counts, unknown/stale, evidence_refs. Statusy polityki i świeżości są ortogonalne do Assessment/Evaluation podatności; brak danych nie może zostać przekształcony w compliant. Oczekiwane mieszane wersje podczas rolloutu wymagają jawnej polityki z terminem. Rewizje i snapshoty nie nadpisują historii. Zachować FR-040–046 i tenant isolation.

ReleaseSupportPolicy zaimplementowano w PSCP-046 jako `release_lifecycle_policies`: jedna rewizja obejmuje wszystkie kanały produktu (kanały, wsparcie per wydanie, zalecane i dozwolone wydania, termin, wyjątki z datą), zapis przez Administratora albo Security Managera jest zatwierdzeniem, a `support_state` i `update_state` liczy się na odczycie. Instalacja ma opcjonalny `channel`. Szczegóły: [docs/42](42_RELEASE_LIFECYCLE.md). FleetEvaluation zaimplementowano w PSCP-047 jako `fleet_evaluations` (tylko do dopisywania, zapis przy zmianie wyniku, stan bieżący liczony na odczycie): [docs/43](43_FLEET_EVALUATION.md). ReportSchedule/ReportSnapshot zaimplementowano w PSCP-049 jako `fleet_report_schedules` (rewizje, wyłączanie zamiast usuwania) i `fleet_reports` (tylko do dopisywania, dokument z SHA-256): [docs/45](45_FLEET_REPORTS.md).

## 9. Granica pomocniczych danych AI (ADR-028)

Projekt PSCP-093–098 ([docs/67](67_AI_LLM_INTEGRATION.md)): profil dostawcy/polityka AI i rewizja, żądanie z identyfikatorem tenanta i aktora, celem, odnośnikami do autoryzowanych źródeł i szablonem, wykonanie ze stanem i metadanymi, wynik pomocniczy oraz audyt użycia. Nazwy i schemat do zatwierdzenia w PR. Wszystkie są tenant-scoped; nie są Evidence, Finding, Assessment, VEX, statusem instalacji ani zamknięciem kampanii. Dane do modelu stanowią projekcję odczytu, która nie przyznaje nowych uprawnień. Zmiana zakresu/aktualności danych albo uprawnień wymaga ponownego sprawdzenia i może unieważnić szkic; model nie zmienia historii. Zapisanie do istniejącego szkicu raportu/komunikatu odbywa się przez zwykłą autoryzowaną ścieżkę edycji i akceptacji; nie tworzy dowodu. Reguły §4–5 i Fleet Intelligence pozostają deterministyczne, identyczne niezależnie od konfiguracji AI.

## 10. Planowane encje M6 (ADR-047–049, niezaimplementowane)

Nazwy i schemat są propozycją do akceptacji w PR zadań. Wszystkie encje mają `tenant_id` i produkt, historia jest tylko do dopisywania.

| Obszar | Encje | Relacja z istniejącymi |
|---|---|---|
| Znane problemy ([docs/114](114_KNOWN_ISSUES.md)) | KnownIssue, KnownIssueRevision, KnownIssueAssessment, KnownIssueReference, KnownIssueStatement, KnownIssueCondition | Assessment dla pary (problem, wydanie) zasila ten sam silnik §4. Campaign i komunikat mają jeden temat: podatność albo znany problem |
| Ścieżki aktualizacji ([docs/115](115_UPGRADE_INTELLIGENCE.md)) | EnvironmentComponent, EnvironmentFact, UpgradePolicy, UpgradePlan, InstallationLink | Fakty należą do Installation albo Node. Wsparcie i kanały wyłącznie z ReleaseSupportPolicy (§8) |
| Strategia poprawek ([docs/116](116_PATCH_STRATEGY.md)) | PatchStrategyComparison, PatchStrategyDecision | Decyzja wskazuje Campaign. Cel wydania na CampaignInstallation |

Niezmienniki:

1. Znany problem nie jest podatnością i nie pojawia się w Finding, VEX, CSAF, sprawie CRA ani stanie znanych podatności.
2. EnvironmentFact, KnownIssueStatement, UpgradePlan i decyzja o strategii nie są Evidence. Nie zmieniają stanu instalacji ani nie zamykają kampanii.
3. Verified closure z §4.5 obowiązuje bez zmian dla obu tematów.
4. Planer z §5 optymalizuje tylko pozyskanie dowodów. Strategia poprawek go nie rozszerza.
