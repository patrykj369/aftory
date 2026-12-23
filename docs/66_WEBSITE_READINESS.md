<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 66. Strona publiczna: gotowość do publikacji (PSCP-072)

[← Afi: komponent i social](65_AFI_SOCIAL.md) · [Strona marketingowa](12_MARKETING_WEBSITE.md) · [Kierunek wizualny](15_WEBSITE_ART_DIRECTION.md) · [Nazwa, znak i domena](64_NAME_TRADEMARK_DOMAIN.md)

Status: przegląd 2026-12-17. Strona jest gotowa technicznie i treściowo. Publikacja nadal czeka na warunki z §3, które może spełnić tylko właściciel. Nic nie zostało opublikowane.

## 1. Kryteria PSCP-072

| Kryterium | Stan | Dowód |
|---|---|---|
| Uzasadniona architektura informacji | spełnione | docs/12 i docs/15 (historia „poprawka wydana ≠ poprawka działa”, potem produkt, flota, integracje, planer, role, licencja, instalacja, FAQ) |
| Review oryginalności (kompozycja, sekcje, efekty, copy) | spełnione | review w PR #3, #49 i #50; sceny Blender z kodu, bez cudzych układów (ADR-020); copy przepisane w PR #49 na prośbę właściciela |
| Brak generycznego AI slopu | spełnione | zasady w pamięci projektu i docs/12: bez etykiet nad tytułami, chipów, list 01/02, sloganów w parach |
| Akceptacja koncepcji przez właściciela | spełnione | właściciel scalił PR #3 (2026-12-01), #49 i #50 (2026-12-10, 2026-12-12) |
| Test tłumaczeń | spełnione | `Copy` w `web/site/src/i18n.ts`: polska wersja ma typ angielskiej, więc brak klucza nie przejdzie `tsc`; przegląd PL/EN na 5 szerokościach (§2) |
| Dostępność | spełnione, z uwagą | §2: nazwy kontrolek, jeden `h1`, `lang`, obwódka fokusu na każdym elemencie z klawiatury, reduced motion |
| Responsywność | spełnione | §2: 320, 390, 768, 1440, 1920 px w PL i EN; wcześniej 27 rozmiarów od 360 × 740 do 5120 × 1440 (audyt 2026-12-10) |
| Prawdziwe CTA | spełnione do pierwszego wydania | `HAS_RELEASE = false`: przyciski prowadzą do sekcji instalacji z prawdziwymi poleceniami z docs/49; po wydaniu „Pobierz” → GitHub Releases |
| Zatwierdzona licencja | spełnione | PolyForm Noncommercial 1.0.0, strona `license.html` z niezmienionym tekstem |
| Informacje o prywatności | **dodane w tym PR** | stopka: brak ciasteczek, analityki i zasobów z innych serwerów; tylko wybór języka i stan podpowiedzi kontaktu w przeglądarce; logi dostępu serwera |
| Bez kolejnych prototypów HTML | spełnione | |
| Publikacja tylko po zgodzie | czeka | §3 |

## 2. Przegląd 2026-12-17

Lokalny build (`npm run check`: typy, 23 testy, build z prerenderem), podgląd `vite preview`, Playwright: strona główna i licencja, PL i EN, 320 (z reduced motion), 390, 768, 1440 i 1920 px; przewinięcie całej strony, potem 60 kroków Tab.

- Fokus z klawiatury: każdy element ma obwódkę. Nazwy: suwak budżetu i przełącznik w planerze mają etykiety (`label`), reszta ma tekst lub `aria-label`.
- Poprawione: link do oficjalnego tekstu licencji poszerzał stronę licencji na telefonie (320 i 390 px); długi adres łamie się teraz w swoim polu.
- Zaktualizowane fakty: integracje SPDX, VEX, Jira, podpisane raporty offline i CRM/ITSM były opisane jako „planowane”, a działają od PSCP-060–064; dopisane raporty skanerów (Trivy, Grype, OSV-Scanner, SARIF), pomiar Java i webhooki. FAQ o skanerze i stopka (pomiar .NET, Java) też.
- Uwaga, bez zmiany: tabliczki integracji krążą w 3D i na telefonie skrajne tabliczki stoją bokiem przy krawędzi ekranu. To część ruchu orbity, nie ucięta treść; ta sama lista jest tekstem pod sceną.

## 3. Co blokuje publikację

1. Pierwsze wydanie na GitHub Releases (decyzja właściciela z 2026-11-29, AGENTS.md). Repozytorium jest już publiczne, a wydań na dziś jest 0. Po wydaniu ustawić `HAS_RELEASE = true`.
2. Domena (docs/64 §3) i build z `SITE_URL` (adresy OG, `og:url`, canonical).
3. NOTICE.md: nota praw autorskich i kontakt licencyjny. Zrobione 2026-12-23.
4. Znak: WIPO i TMview sprawdzone 2026-12-23, bez wyników; zostaje decyzja o zgłoszeniu (docs/64 §1).
5. Pomiar płynności na prawdziwym GPU (laptop właściciela): ostatni pełny pomiar dotyczył starszej wersji (audyt 2026-12-10).
6. Zgoda właściciela na publikację.

Dlatego PSCP-072 zostaje w TO_DO do publikacji.
