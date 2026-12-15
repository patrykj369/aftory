# Oficjalne schematy CycloneDX (vendored)

Kopie bez zmian z repozytorium [CycloneDX/specification](https://github.com/CycloneDX/specification) (gałęzie `1.6` i `1.7`, katalog `schema/`), pobrane 2026-12-01. Licencja: Apache-2.0 (© OWASP Foundation / Ecma International TC54). Nie edytować: zmiana schematu to nowa kopia z oficjalnego źródła i aktualizacja skrótów poniżej.

Schematy XML (`bom-1.6.xsd`, `bom-1.7.xsd` i ich `spdx.xsd`) z tych samych gałęzi pobrano 2026-12-15 dla importu CycloneDX XML (PSCP-060). Import `schemaLocation` w XSD wskazuje adres URL; serwer go nie pobiera, tylko ładuje `spdx.xsd` z tego katalogu.

Używane przez import SBOM (PSCP-011, FR-012): serwer waliduje dokument lokalnie, bez pobierania czegokolwiek z sieci. Odwołania `spdx.schema.json`, `jsf-0.82.schema.json` i `cryptography-defs.schema.json` rozwiązują się na pliki w tym samym katalogu.

SHA-256 plików:

```
cec528b86a638c8aebb0c326648d40d6f24813e61db4204f47cb82ac93d856a9  1.6/bom-1.6.xsd
325de578eea28fcf02453c904ed0e06007cb61294003e24408a65c9f79c0d148  1.6/spdx.xsd
ff6c982fe6d3641cb250df7a5d5bfdb25dcc24752d3657a948c8b18668f74afe  1.7/bom-1.7.xsd
e2cd6adcf1d723f460ee856be0cf7830f73927a6d40823797a350ae022cdd267  1.7/spdx.xsd
3e92dddbc30cf7f6a02b80f0942b1a4cfd4fb1c26f1dfc4310afa9d613cafb93  1.6/bom-1.6.schema.json
8bae002c25e723db7ee1f26afde680ae1a2b1a8f6b4b4b0fd65dc3becb090aae  1.6/jsf-0.82.schema.json
baa9d3bd1ed57b6751b0887edead6b5063ff53ff7429cf85d476c6c94af0166e  1.6/spdx.schema.json
df472ef4aaf593904c479293723a1a5c191d6672715c93b3c0b5c318f3914221  1.7/bom-1.7.schema.json
018ea7f78b5208ec647cfd10f669cc9c26aba6aceb79c4da7f9c0ef4c99b60de  1.7/cryptography-defs.schema.json
8bae002c25e723db7ee1f26afde680ae1a2b1a8f6b4b4b0fd65dc3becb090aae  1.7/jsf-0.82.schema.json
54a6288292bc6c90b0d3952f5f939f17436fa76704ffe68a46e5b78539c7cc1b  1.7/spdx.schema.json
```
