<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# Scanner report fixtures (PSCP-088)

Real output of scanners run on the lab-app SBOMs (`lab-app-b101/b102/b103.cdx.json`, CycloneDX 1.6, the same releases as the lab E2E). Files are kept exactly as the tools wrote them. Generated 2026-12-14, docs/57 §5.

| File | Tool | Command |
|---|---|---|
| `trivy-bXXX.json` | Trivy 0.77.0, vulnerability DB updated 2026-12-14 | `trivy sbom --format json lab-app-bXXX.cdx.json` |
| `trivy-bXXX.sarif` | Trivy 0.77.0 | `trivy sbom --format sarif lab-app-bXXX.cdx.json` |
| `trivy-fs-mixed.sarif` | Trivy 0.77.0 | `trivy fs --scanners vuln,misconfig --format sarif lab-app/` (Dockerfile + NuGet `packages.lock.json`) |
| `osv-scanner-bXXX.json` | OSV-Scanner 2.7.1, offline NuGet database 2026-12-14 | `osv-scanner scan source --offline-vulnerabilities --format json -L lab-app-bXXX.cdx.json` (database from `--download-offline-databases`, `OSV_SCANNER_LOCAL_DB_CACHE_DIRECTORY`; the file name must end in `.cdx.json`) |
| `osv-scanner-bXXX.sarif` | OSV-Scanner 2.7.1 | same with `--format sarif` |

Expected: b101 and b103 report CVE-2024-21907 / GHSA-5crp-9r3c-p9vr in Newtonsoft.Json 12.0.3; b102 reports nothing; `trivy-fs-mixed.sarif` has that vulnerability plus two Dockerfile checks (DS-0002, DS-0026), which the import counts as ignored.

Grype is missing: its database host was not reachable when these were made. To add it, run Grype 0.122+ on the same SBOMs and save `grype-bXXX.json` (`grype sbom:lab-app-bXXX.cdx.json -o json`) and `grype-bXXX.sarif` (`-o sarif`) here, then add them to the `InlineData` rows of `ScannerReportsTests` (and replace its hand-written Grype report).
