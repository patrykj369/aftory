<!-- SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0 -->
# OSV advisory fixtures (PSCP-090)

Real OSV records of the NuGet ecosystem, kept byte for byte as the public OSV export served them on 2026-12-19
(`https://osv-vulnerabilities.storage.googleapis.com/NuGet/all.zip`). They come from the
[GitHub Advisory Database](https://github.com/github/advisory-database), published under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) by GitHub, Inc.; the text is unchanged. The SPDX line of this
README covers the README only, not the records.

| File | Why it is here |
|---|---|
| `NuGet/GHSA-5crp-9r3c-p9vr.json` | Newtonsoft.Json < 13.0.1 (CVE-2024-21907): the same vulnerability the scanner fixtures report for the lab app b101/b103 |
| `NuGet/GHSA-hh2w-p6rv-4g7w.json` | System.Text.Json 7.0.0–8.0.3 (CVE-2024-30105), a Microsoft .NET security advisory |
| `NuGet/GHSA-2j93-m82w-73j2.json` | .NET runtime packages `Microsoft.NETCore.App.Runtime.*` 8.0.x < 8.0.32 and others: how .NET runtime advisories reach OSV |
| `NuGet/GHSA-257q-pv89-v3xv.json` | a withdrawn record (duplicate advisory) naming NuGet, npm and RubyGems packages |

Tests copy them into a mirror directory or serve them from a fake feed; no test reaches the network.
