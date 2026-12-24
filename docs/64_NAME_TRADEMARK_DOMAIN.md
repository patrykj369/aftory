<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 64. Nazwa, znak, domena i prawa do assetów (PSCP-073)

[← Design system w aplikacji](63_DESIGN_SYSTEM_UI.md) · [Afi: komponent i materiały social →](65_AFI_SOCIAL.md) · [Brand identity](10_BRAND_IDENTITY.md) · [Rejestr decyzji](16_DECISION_RECORD.md)

Status: sprawdzone 2026-12-17 (o ile nie zaznaczono inaczej, wyniki z tego dnia). To jest przegląd rejestrów publicznych, a nie opinia prawna. Przed zgłoszeniem znaku lub zakupem drogiej domeny warto zlecić wyszukiwanie rzecznikowi patentowemu (obejmuje podobieństwo fonetyczne i wszystkie urzędy). Nic nie zostało zgłoszone, kupione ani zarezerwowane.

## 1. Znaki towarowe: „Aftory”

| Rejestr | Zakres | Zapytanie | Wynik |
|---|---|---|---|
| EUIPO eSearch plus | znaki unijne (EUTM) i rejestracje międzynarodowe ze wskazaniem UE | `aftory` | brak znaku „Aftory”. Dwa trafienia zawierające ciąg: **CRAFTORY** (014894381, słowny, kl. 9, 18, 35, zarejestrowany, Tallinna Nahatöökoda OÜ, wyroby skórzane) i **Art Craftory** (019203204, kl. 19, 40) |
| EUIPO eSearch plus | jw. | `aftora` | brak „Aftora”; jedno trafienie **Craftora** (019162661, kl. 14, biżuteria) |
| UPRP e-Wyszukiwarka | znaki krajowe PL (i inne prawa) | `aftory` | brak znaku; jedyne trafienie to słowo w opisie patentowym z 1929 r. (OCR) |
| USPTO Trademark Search | znaki USA (żywe i martwe) | `aftory` (wordmark) | brak wyników |
| WIPO Global Brand Database | Madryt i urzędy krajowe | `aftory`, `aftora` | brak wyników (sprawdził właściciel 2026-12-23) |
| TMview (EUIPO/TMDN) | urzędy krajowe UE i świata | `aftory`, `aftora` | brak wyników (sprawdził właściciel 2026-12-23) |

Ocena: w sprawdzonych rejestrach nie ma znaku „Aftory” ani identycznego słowa. Najbliższy znak w klasie 9 (oprogramowanie) to CRAFTORY, zarejestrowany dla wyrobów skórzanych i ich sprzedaży; różni się początkiem słowa i branżą, więc ryzyko kolizji oceniam jako niskie, ale to ocena laika. Dla Aftory właściwe klasy to 9 (oprogramowanie do pobrania) i 42 (SaaS, usługi IT).

Do decyzji właściciela: czy i gdzie zgłaszać znak (UPRP lub EUIPO, kl. 9 i 42).

## 2. Nazwy podobne w użyciu (nie rejestry)

- **Aftora** (`aftora-io.pages.dev`): mała firma budująca oprogramowanie i infrastrukturę dla firm technologicznych (hosting, systemy wewnętrzne). Nazwa różni się jedną literą, a branża jest bliska. Brak znaku w EUIPO. To najbliższa kolizja w praktyce: może mylić w wyszukiwarce, warto o niej pamiętać przy wyborze domeny i opisie marki.
- Wyszukiwanie ogólne „Aftory” nie zwraca innych produktów ani firm o tej nazwie.

## 3. Domeny

Sprawdzone przez RDAP rejestrów (Verisign, rdap.org) i DNS (delegacja NS). „Brak delegacji” znaczy, że domena nie działa w DNS; prawie zawsze jest wolna, ale ostatecznie potwierdza to dopiero rejestrator przy zakupie.

| Domena | Stan |
|---|---|
| aftory.com | **zajęta**: zarejestrowana 2022-02-17, wygasa 2027-02-17, serwery nazw rejestratora (`domaincontrol.com`), strona parkingowa. Możliwy odkup na rynku wtórnym albo czekanie na wygaśnięcie, jeśli nie zostanie odnowiona |
| aftory.pl, aftory.com.pl | brak w rejestrze NASK / brak delegacji: prawdopodobnie wolne |
| aftory.dev, aftory.app | RDAP: nie znaleziono: wolne |
| aftory.io, aftory.eu, aftory.de, aftory.co, aftory.sh | brak delegacji (NXDOMAIN): prawdopodobnie wolne |
| aftory.net, aftory.org, aftory.tech, aftory.cloud, aftory.software, aftory.ai | RDAP lub DNS: nie znaleziono: prawdopodobnie wolne |
| getaftory.com | nie znaleziono: prawdopodobnie wolna |

Propozycja (do decyzji właściciela, nic nie kupione): `aftory.dev` albo `aftory.io` jako adres strony i dokumentacji, `aftory.pl` jako ochronna; `aftory.com` tylko jeśli cena odkupu będzie rozsądna. Po wyborze domeny ustawić `SITE_URL` strony (adresy OG) i `AFTORY_PUBLIC_URL` w przykładach.

## 4. Nazwy kont i pakietów

| Miejsce | Stan |
|---|---|
| GitHub | repozytorium `patrykj369/aftory`; istnieje też niezwiązane `Serhsad/aftory`. Organizacji `aftory` nie dało się sprawdzić z tej sesji |
| npm `aftory`, NuGet `aftory`, PyPI `aftory`, Docker Hub `aftory` | wolne (404) |

## 5. Prawa do assetów strony i produktu

| Asset | Źródło | Licencja / prawa | Uwagi |
|---|---|---|---|
| Nazwa, wordmark, Aftermark, Afi Peak (`assets/`) | własne, rysowane w repo | prawa właściciela (osoba fizyczna, docs/16) | sylwetka Afi własna, bez cudzych postaci (ADR-017, ADR-020) |
| Scena 3D strony (`web/site/src/stage/`) i obrazy zapasowe (`web/site/public/stage/`) | własne bryły, shadery i ujęcia, wszystko z kodu | prawa właściciela | bez pobranych modeli, tekstur i HDRI; formy szaf i komputerów ogólne, bez logo i wzoru producenta |
| three.js (rysowanie sceny) | three 0.187.0 | MIT | dodane 2026-12-24; `@types/three` (MIT) tylko do budowania |
| Rendery do mediów społecznościowych i ikona kontaktu (`web/site/render/*.py`) | własne skrypty Blender | prawa właściciela | wszystko budowane z kodu (`render/lib.py`) |
| Inter (strona, aplikacja, PDF) | @fontsource-variable/inter 5.3.0, Inter 4.1 | SIL OFL 1.1 | w NOTICE.md dla PDF; strona hostuje sama, bez Google Fonts |
| Ikony | lucide-react 1.72.0 | ISC | |
| Animacje strony | GSAP 3.15.1 | Standard „No Charge” GSAP License (Webflow, 2025-04-30) | strona to dozwolone użycie; zakazane jest tylko budowanie wizualnych kreatorów animacji konkurujących z Webflow. Licencja własnościowa, nie OSS: nie wolno usuwać not GSAP. Minifikacja je usuwała; od 2026-12-24 build zapisuje noty wszystkich bibliotek w `third-party.txt`, z linkiem na stronie licencji |
| React, React DOM | 19.2.9 | MIT | |
| Kolory, tokeny, teksty | własne | prawa właściciela | |

Noty bibliotek strony (Inter, GSAP, lucide, React, three.js) są w `third-party.txt`, który powstaje przy każdym buildzie strony.

## 6. Wynik zadania

PSCP-073 jest wykonane w zakresie „sprawdzenie rejestrów i zapis wyników”. Otwarte decyzje właściciela (docs/16): zgłoszenie znaku (gdzie, jakie klasy), wybór i zakup domeny.
