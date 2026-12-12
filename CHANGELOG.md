<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Aftory changelog

Release notes shown in the application (Administration → What's new) and shipped in every release bundle. Each version
has a heading `## <version> (<YYYY-MM-DD>)`, or `## Unreleased` for work not yet in a release, then the items in English
(`### en`) and in Polish (`### pl`), one `- ` line per change, written for the people who use and run Aftory.
`scripts/release.sh <version>` refuses to build a bundle without a dated section for that version. Plain text only:
the application shows it as text, never as HTML. Format and rules: docs/49 §6a.

## Unreleased

### en

- Organisations can give roles by groups from their identity provider (Members → Groups from your identity provider). Without a matching group there is no access; invited members are not affected.
- What's new: the installed version, its upgrade history and these notes are in the application. After an upgrade, administrators see a notice until they dismiss it.

### pl

- Organizacje mogą nadawać role według grup z dostawcy tożsamości (Członkowie → Grupy z dostawcy tożsamości). Bez pasującej grupy nie ma dostępu; członków z zaproszenia to nie zmienia.
- Co nowego: zainstalowana wersja, historia aktualizacji i te notatki są w aplikacji. Po aktualizacji administratorzy widzą komunikat, dopóki go nie zamkną.

## 0.1.0 (2026-12-10)

### en

- First self-hosted release for pilots: products, releases and SBOM import, installed base and CSV import, findings and assessments, evidence from CI/CD and the Collector SDK, exposure per installation, Gap Planner, campaigns with closure reports, fleet view and fleet reports.
- Installation and upgrades with aftoryctl from an offline bundle: backup before every upgrade, automatic rollback, smoke test.
- Row-level security in PostgreSQL, encrypted data-protection keys, append-only evidence and audit trail.

### pl

- Pierwsze wydanie self-hosted dla pilotów: produkty, wydania i import SBOM, baza instalacji i import CSV, ustalenia i oceny, dowody z CI/CD i z Collector SDK, ekspozycja per instalacja, planer luk, kampanie z raportami zamknięcia, widok floty i raporty floty.
- Instalacja i aktualizacje przez aftoryctl z paczki offline: kopia przed każdą aktualizacją, automatyczne cofnięcie, test smoke.
- RLS w PostgreSQL, zaszyfrowane klucze data protection, dowody i audyt tylko do dopisywania.
