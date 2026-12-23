# Collector SDK, Node.js: wynik przebiegu

Przebieg 2026-12-23 17:52 UTC, Unix, Node.js v22.23.5. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).

Zgodne z oczekiwaniem: 20 z 20.

| Krok | Oczekiwane | Rzeczywiste | Zgodne |
|---|---|---|---|
| 0 manifest lab-node-b101 | identical to fixtures/node/releases | identical | tak |
| 0 manifest lab-node-b102 | identical to fixtures/node/releases | identical | tak |
| 0 manifest lab-node-b103 | identical to fixtures/node/releases | identical | tak |
| 0 manifest lab-node-b104 | identical to fixtures/node/releases | identical | tak |
| 6 policy without the method | quarantined, method_not_in_policy | quarantined, method_not_in_policy | tak |
| 6 warning in the application's log | method_not_in_policy | method_not_in_policy | tak |
| 0 evidence policy | collector-sdk-node-v1 added as a new revision | revision 1 | tak |
| 1 start b102 | verified_observation, lab-node-b102 | verified_observation, lab-node-b102 (all_artifacts_match) | tak |
| 1 node evidence | verified_observation, lab-node-b102 | verified_observation, lab-node-b102 | tak |
| 2 heartbeat of three workers | verified_observation, lab-node-b102 | verified_observation, lab-node-b102 (all_artifacts_match); same processStartedAt: yes, 3 events in 25 s | tak |
| 3 swap without restart | review_required, lab-node-b102 | review_required, lab-node-b102 (all_artifacts_match,disk_changed_since_startup); flagged tree:lodash@4.18.1, app answers: Lab app baseline, lodash 4.18.1 | tak |
| 4 restart on the mixed files | unverified, no release | unverified, no release (no_release_matches); app answers: Lab app baseline, lodash 4.17.20 | tak |
| 5 start b103 (label 2.0.1) | verified_observation, lab-node-b103 | verified_observation, lab-node-b103 (all_artifacts_match) | tak |
| 7 start b102 before the reload | verified_observation, lab-node-b102 | verified_observation, lab-node-b102 (all_artifacts_match) | tak |
| 7 new workers with the files of b103 | verified_observation, lab-node-b103 | verified_observation, lab-node-b103 (all_artifacts_match); app answers: Lab app hotfix, lodash 4.17.20 | tak |
| 8 start b102 before the rollback | verified_observation, lab-node-b102 | verified_observation, lab-node-b102 (all_artifacts_match) | tak |
| 8 rollback to b101 | verified_observation, lab-node-b101 | verified_observation, lab-node-b101 (all_artifacts_match) | tak |
| 8 node evidence | verified_observation, lab-node-b101 | verified_observation, lab-node-b101 | tak |
| 9 bundle | verified_observation, lab-node-b104 | verified_observation, lab-node-b104 (all_artifacts_match); artifacts: tree:app | tak |
| 10 opt-out | no observation, app answering | 0 observations, app answering: yes | tak |
