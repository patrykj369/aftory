<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Kolejność wersji Maven i PyPI (PSCP-152)

Pary wersji i odpowiedź narzędzia danego ekosystemu: `wersja A`, `wersja B`, wynik (-1, 0, 1), rozdzielone tabulatorem. Pary są zmyślone albo to zwykłe numery wersji; nie ma tu cudzego kodu ani danych.

| Plik | Skąd wynik |
|---|---|
| `maven.tsv` | `ComparableVersion` z `maven-artifact` 3.9.11 |
| `pypi.tsv` | `Version` z biblioteki `packaging` 26.3 (PEP 440) |

`AdvisoryRulesTests.Versions_compare_as_the_tools_of_their_ecosystem_do` wymaga zgodności z każdym wierszem. W repozytorium jest losowe 8000 par z każdego zbioru; przy tworzeniu porównano 60 000 par Maven i 30 000 par PyPI, bez różnic.
