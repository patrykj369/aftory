<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# 97. Wbudowana instrukcja obsługi (PSCP-128)

[← Demo w przeglądarce](96_BROWSER_DEMO.md) · [Design system w aplikacji](63_DESIGN_SYSTEM_UI.md) · [Macierz dostępu](47_THREAT_MODEL.md)

Prośba właściciela z 2026-12-24: klient ma bez problemu wiedzieć, krok po kroku, jak korzystać z całej aplikacji.

## 1. Jak to działa dla użytkownika

- Przycisk **Instrukcja** jest u góry każdego ekranu. Otwiera panel z instrukcjami dla tego ekranu.
- Po wybraniu instrukcji panel otwiera właściwy ekran, obrysowuje sekcję, o której mówi, i rozwija jej formularz. Osoba pracuje na prawdziwych danych, a panel stoi obok.
- Gdy ktoś sam kliknie rekord, o który prosi krok, instrukcja idzie dalej za nim. „Dalej” otwiera pierwszy rekord z listy. Gdy lista jest pusta, panel to mówi i pozwala pominąć kroki, które potrzebują rekordu.
- Kto odejdzie na inny ekran, wraca jednym kliknięciem. Odświeżenie strony nie przerywa instrukcji.
- Strona **Wszystkie instrukcje** (`/guide`) ma ponad 30 instrukcji w siedmiu grupach, wyszukiwarkę i kroki do przeczytania bez uruchamiania.
- Nowa osoba widzi na Przeglądzie jedno zaproszenie do krótkiego oprowadzenia. Odpowiedź „Nie teraz” usuwa je na stałe w tej przeglądarce. „Pierwsze kroki” administratora mają przy każdym punkcie „Pokaż, jak to zrobić”.

## 2. Zasady

| Temat | Decyzja |
|---|---|
| Dane | Instrukcja nie wypełnia pól, nie naciska przycisków zmieniających dane i sama nie wysyła zapytań: robią to tylko otwierane ekrany. Stan bezpieczeństwa liczy tylko silnik |
| Role | Każdy widzi instrukcje i kroki, które może wykonać. To wygoda: uprawnienia sprawdza API (docs/47 §7) |
| Nazwy przycisków | W treści stoi klucz z `messages.ts`, np. `[sbom.upload]`, a na ekranie słowa z przycisku. Zmiana nazwy przycisku zmienia też instrukcję |
| Miejsce na ekranie | Od 1280 px osobna kolumna, więc nic nie zasłania. Węższe okno: karta w rogu. Telefon: arkusz na dole, a wskazana sekcja nad nim |
| Pamięć | Ukończone instrukcje i odpowiedź na zaproszenie w `localStorage`, bieżący krok w `sessionStorage`, osobno dla osoby. Nic nie trafia na serwer, więc inna przeglądarka zaczyna od nowa. Demo nie zapisuje niczego |
| Dostępność | Klawiatura, Escape zamyka panel, fokus wraca na przycisk, zmianę kroku odczytuje czytnik ekranu, bez animacji przy `prefers-reduced-motion` |

## 3. Jak dopisać instrukcję

Treść jest w `src/Web/src/guide/guides.ts`. Krok podaje adres ekranu, `id` nagłówka sekcji oraz tytuł i treść po angielsku i po polsku. `:id` w adresie oznacza rekord, który osoba wybiera w poprzednim kroku, a `?tab=` zakładkę tego rekordu: „Dalej”, „Wstecz” i kliknięcie rekordu otwierają od razu właściwą. Słowa w treści są ze [słownika](98_GLOSSARY.md). Nowa pozycja menu albo Ustawień (`src/Web/src/navigation.ts`) wymaga instrukcji, a zmiana `id` nagłówka poprawki kroku: pilnuje tego `guide.test.tsx`.

Po zmianie treści albo ekranów:

```bash
cd src/Web && npm run check
cd ../../web/site
node scripts/demo.mjs
node scripts/walk-guides.mjs               # około minuty; z nazwą folderu zapisuje obraz każdego kroku
```

`walk-guides.mjs` przechodzi wszystkie instrukcje jako każda z czterech ról i sprawdza, że sekcja kroku istnieje i jest widoczna.

## 4. Ograniczenia

- Panel nie sprawdza, czy zadanie wykonano: „Dalej” działa zawsze, a „Ukończona” znaczy, że ktoś przeszedł wszystkie kroki.
- Automat przechodzi przez instrukcje na danych administratora z demo, ze zmienioną rolą. Pustą organizację sprawdzają testy jednostkowe.
- Konfiguracja serwera (instalacja, kopie, aktualizacje) zostaje w `INSTALL` i `RUNBOOK` w paczce.
- Nie było testu z osobą, która widzi Aftory pierwszy raz, ani z użytkownikiem czytnika ekranu.
