# Lab E2E: wynik przebiegu (PSCP-044)

Przebieg 2026-12-08 19:06 UTC, .NET 10.0.15, Unix.
Dependency-Track: nagrane odpowiedzi lab/fixtures/dtrack (serwer 4.14.1). Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 29 z 29.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 import preview | no errors | 0 errors | tak |
| 0 installed base | 4 installations, 5 nodes, topology confirmed | 4 installations, 5 nodes, topology confirmed | tak |
| 0 evidence policy | clock tolerance 20 s as a new revision | revision 1, tolerance 20 s | tak |
| 1 manifest lab-app-b101 | identical to fixtures/releases | identical | tak |
| 1 manifest lab-app-b102 | identical to fixtures/releases | identical | tak |
| 1 manifest lab-app-b103 | identical to fixtures/releases | identical | tak |
| 1 releases | b101, b102, b103 registered | lab-app-b101, lab-app-b102, lab-app-b103 | tak |
| 1 Dependency-Track lab-app-b101 | GHSA-5crp-9r3c-p9vr | GHSA-5crp-9r3c-p9vr | tak |
| 1 Dependency-Track lab-app-b102 | no finding | no finding | tak |
| 1 Dependency-Track lab-app-b103 | GHSA-5crp-9r3c-p9vr | GHSA-5crp-9r3c-p9vr | tak |
| 2 deployments only (T-EV-01) | no installation fixed | a-prod=unknown, b-prod=unknown, c-test=unknown, d-prod=unknown | tak |
| 3 runtime A | a-prod fixed | fixed (all_nodes_resolved); a1 fixed (lab-app-b102, verified_observation) | tak |
| 3 runtime B (partial rollout, b2 on b101) | b-prod affected | affected (node_affected); b1 fixed (lab-app-b102, verified_observation); b2 affected (lab-app-b101, verified_observation) | tak |
| 3 runtime C (b103, not b102, label 1.4.1) | c-test affected | affected (node_affected); c1 affected (lab-app-b103, verified_observation) | tak |
| 3 runtime D (no source) | not fixed/not_affected, gap runtime_observation_missing on d1 | unknown; gaps runtime_observation_missing | tak |
| 4 campaign scope | 4 installations | 4 installations | tak |
| 4 closure refused | 422, blocking b-prod, c-test, d-prod | 422, blocking b-prod, c-test, d-prod | tak |
| 5 pipeline outside scope | refused 403, last denial on the source | exit 1, deployment: Rejected (403); last denial out_of_scope | tak |
| 5 d1 unchanged | no evidence on d1 | runtime_observation_missing | tak |
| 5 Dependency-Track down | sync failed, error in status, findings unchanged | failed; status retrying, error server_error; findings GHSA-5crp-9r3c-p9vr | tak |
| 5 Dependency-Track back | imported | imported | tak |
| 6 b2 files swapped, no restart | not fixed, b2 on review (review_required) | affected (node_affected); b1 fixed (lab-app-b102, verified_observation); b2 affected (lab-app-b101, review_required) | tak |
| 6 b2 restarted on b102 | b-prod fixed | fixed (all_nodes_resolved); b1 fixed (lab-app-b102, verified_observation); b2 fixed (lab-app-b102, verified_observation) | tak |
| 6 c1 restarted on b102, measured | c-test fixed | fixed (all_nodes_resolved); c1 fixed (lab-app-b102, verified_observation) | tak |
| 7 closure | closed_with_exceptions, 3 verified, 1 excepted, D state unchanged | closed_with_exceptions, 3 verified, 1 excepted, D unknown | tak |
| 8 rollback a1 to b101 | a-prod affected | affected (node_affected); a1 affected (lab-app-b101, verified_observation) | tak |
| 8 campaign reopened | reopened on review; history keeps the closure | status reopened by the system (installation_not_resolved), history open->closed_with_exceptions, closed_with_exceptions->reopened | tak |
| 9 campaign report | hash matches; A affected, B and C fixed, D unresolved | hash matches; a-prod=affected, b-prod=fixed, c-test=fixed, d-prod=unknown | tak |
| 9 fleet report | 4 installations, d-prod a gap, never current | 4 installations, gaps d-prod, d-prod freshness missing | tak |
