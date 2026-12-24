# 36. Raport kampanii i przegląd (PSCP-035)

[← Zamknięcie kampanii](35_CAMPAIGN_CLOSURE.md) · [Kampanie](31_CAMPAIGNS.md) · [Bezpieczeństwo](07_SECURITY_NFR.md) · [Architektura i API](06_ARCHITECTURE_INTEGRATIONS.md)

Status: zaimplementowane w PSCP-035, do akceptacji w PR. Spełnia:

- **FR-065:** raport CSV, JSON i HTML ze stanem, zakresem, dowodami i niepewnością. Eksport podlega uprawnieniom i audytowi, czas danych i rewizja polityki są jawne, a raport nie twierdzi, że coś jest „ogólnie bezpieczne”.
- **T-CAM-02:** raport ze snapshotem. Nowa instalacja dodana po raporcie zmienia kampanię i przegląd, ale nie zmienia raportu, który już powstał.
- **T-SEC-04:** z raportu nie wychodzą treści obserwacji ani referencja odbiorcy komunikacji. Pobrać raport może każdy członek organizacji, także viewer (decyzja właściciela z 2026-12-09, [docs/47](47_THREAT_MODEL.md) §6), a każde pobranie trafia do audytu.
- **T-SEC-05:** komórki CSV są chronione przed formułami. HTML ma każdą wartość zakodowaną, nie zawiera skryptów ani zasobów zewnętrznych i jest serwowany z polityką CSP `sandbox`.
- Ślad dowodowy: każda instalacja w raporcie wskazuje swoje obserwacje, a każda obserwacja ma źródło, czas, walidację i skrót treści.

## Raport jako migawka

`POST /api/v1/campaigns/{id}/reports` liczy kampanię tak samo jak ekran: stan każdej instalacji, luki, werdykt zamknięcia, wyjątki, komunikację i zadania. Wynik zapisuje jako jeden dokument JSON (`schemaVersion: 1`) razem z jego SHA-256. Tabela `campaign_reports` jest tylko do dopisywania (wyzwalacze bazy). Dokument jest przechowywany jako tekst, a nie `jsonb`, żeby bajty, a więc i skrót, nie zmieniły się po zapisie.

Dokument zawiera:

- **kampanię:** tytuł, status, produkt, podatność, właściciela, termin i wydanie docelowe,
- **podstawę:** czas oceny dowodów, rewizję polityki, rewizję zakresu i algorytm,
- **stałe zdanie** o tym, czego raport nie twierdzi,
- **sumy według stanu**, w tym zera,
- **niepewność:** liczbę instalacji bez wyniku „naprawiona” albo „niepodatna”, liczbę luk z podziałem na przyczyny i liczbę nowych instalacji bez decyzji,
- **instalacje w zakresie:** stan, przyczynę, ważność, werdykt zamknięcia, węzły z wydaniem, luki i identyfikatory dowodów,
- **listy:** instalacje wyłączone z powodem i nowe instalacje,
- **obserwacje:** rodzaj, źródło, węzeł, czas obserwacji i odbioru, metodę, deklarowane wydanie, walidację i skrót treści, bez samej treści,
- **wyjątki** ze statusem,
- **komunikację** bez referencji odbiorcy,
- **zadania**.

Dla każdej instalacji raport zapisuje też ocenę w `report_evaluations` (tylko do dopisywania). `GET /api/v1/evaluations/{id}` zwraca ją z przyczyną, wejściami (obserwacje, oceny wydań, wydania), rewizją polityki i odnośnikiem do raportu. To jest zapisana ocena po identyfikatorze, na którą czekały docs/30 i docs/35. Oceny bieżące dalej liczy się przy odczycie.

## Eksport

`GET /api/v1/campaign-reports/{id}/export?format=json|csv|html&lang=en|pl` tworzy każdy format z zapisanych bajtów, nigdy z bieżących danych:

- **JSON** to zapisany dokument bajt w bajt. Nagłówek `X-Aftory-Report-Sha256` i skrót w metadanych raportu pozwalają sprawdzić kopię poza platformą.
- **CSV** ma jeden wiersz na instalację w zakresie. W każdym wierszu są identyfikator i skrót raportu, rewizje oraz czas oceny.
- **HTML** to strona do druku z tymi samymi sekcjami, skrótem i zdaniem o zakresie twierdzeń.

Przed wydaniem pliku serwer jeszcze raz liczy skrót. Jeśli bajty w bazie nie zgadzają się ze skrótem, zwraca 500 i zapisuje w audycie nieudany eksport. Zwykła zmiana jest i tak zablokowana wyzwalaczem.

## Przegląd

`GET /api/v1/overview` jest stroną startową (docs/04). Pokazuje:

- **Kampanie do zajęcia się:** otwarte i ponownie otwarte oraz zamknięte, których zamknięcie przestało obowiązywać (`reviewRequired`). Kolejność: najpierw do przeglądu, potem ponownie otwarte, potem według liczby podatnych instalacji i terminu. Liczonych jest najwyżej 25 ostatnio zmienionych kampanii, bo każda przelicza cały swój zakres.
- **Wyniki „naprawiona” albo „niepodatna”, które wygasają w ciągu 7 dni.**
- **Źródła:** nieaktywowane, zawieszone albo od 24 godzin bez zdarzenia.
- **Zadania w tle**, które się ponawiają albo wyczerpały próby.

Ekran startowy (PSCP-131) składa z tego listę **Do zrobienia**: nowe alerty bezpieczeństwa (`GET /security-alerts?state=new`), kampanie do przeglądu, instalacje podatne, do sprawdzenia i nowe w każdej kampanii, kampanie gotowe do zamknięcia, wygasające potwierdzenia, źródła i zadania w tle. Każda pozycja ma liczbę, powód i jedno miejsce, do którego prowadzi. Widać osiem pierwszych, reszta otwiera się przyciskiem. Gdy alertów nie da się wczytać, ekran to mówi, zamiast pokazać pustą listę. Interfejs tylko sumuje stany podane przez API.

Wszystko jest liczone przy odczycie. Zamknięte kampanie, których zamknięcie nadal obowiązuje, są tylko policzone.

Stan aktualności wydań, EOL i rozbieżności węzłów z docs/04 przychodzi z przeglądem floty (PSCP-048, [docs/44](44_FLEET_DASHBOARD.md)).

## Uprawnienia

| Działanie | Kto |
|---|---|
| Lista raportów, metadane, zapisana ocena, przegląd | wszyscy członkowie |
| Utworzenie raportu | operator, Security Manager, administrator |
| Pobranie raportu | wszystkie role (od PSCP-050) |

## Ograniczenia

- Raport obejmuje najwyżej 2000 instalacji, czyli limit zakresu kampanii.
- Raporty cykliczne floty i harmonogram: PSCP-049, [docs/45](45_FLEET_REPORTS.md).
- Strona do druku jest po polsku albo angielsku (`lang=pl|en`, domyślnie `en`), słowami zamiast kodów (ADR-036, PSCP-118). Zapisany dokument JSON, jego skrót i CSV są takie same w każdym języku.
