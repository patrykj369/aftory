# Oficjalny schemat CSAF 2.0 (vendored)

Kopie bez zmian, pobrane 2026-12-23:

- `2.0/csaf_json_schema.json` z [OASIS](https://docs.oasis-open.org/csaf/csaf/v2.0/os/schemas/csaf_json_schema.json), standard CSAF 2.0 (OASIS Standard, 2022-11-18). © OASIS Open; kopiowanie dozwolone na zasadach [OASIS IPR Policy](https://www.oasis-open.org/policies-guidelines/ipr/).
- `2.0/cvss-v2.0.json`, `2.0/cvss-v3.0.json`, `2.0/cvss-v3.1.json` z [FIRST](https://www.first.org/cvss/data-representations), do których schemat CSAF się odwołuje. Licencja BSD-3-Clause, pełny tekst w polu `license` każdego pliku.

Nie edytować: zmiana schematu to nowa kopia z oficjalnego źródła i aktualizacja skrótów poniżej.

Używane przez publiczne advisory (PSCP-100, docs/82): serwer sprawdza każdy dokument lokalnie, bez sieci, przed podpisem, a test kontraktu sprawdza przykłady z `contracts/fixtures/csaf/`.

SHA-256 plików:

```
29c114b35b0a30831f1674f2ab8b3ed9b2890cfeaa63b924ac6ed9d70ef44262  2.0/csaf_json_schema.json
cd1a7c0815b7a47dc12fb7dded10622b96d562841f7bc6d2d8765c5d937a28f2  2.0/cvss-v2.0.json
b2b587e5dfa6d9a4be89e25cb593df04f14e7ffbe8fe5b167ceee17b6097d919  2.0/cvss-v3.0.json
77ff3df106e4588e2bb5c9cf0237f962c62d35c5002443c4bf7cc7ca16ee171f  2.0/cvss-v3.1.json
```
